using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using PersonalAutomationTool.Shell.Infrastruttura;
using PersonalAutomationTool.Sites.ImcFiorenza.Documenti;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Interventi
{
    /// <summary>Un intervento è nato, è cambiato o è stato tolto. Sul bus di Fiorenza.</summary>
    public sealed record InterventiCambiati(string Id);

    /// <summary>
    /// Gli interventi di IMC Fiorenza, in <c>sites\imc_fiorenza\interventi.json</c>. Ogni modifica vale subito in memoria, si annuncia sul bus del
    /// cantiere e si scrive su disco poco dopo, fuori dal thread di chi la fa: scrivendo in un campo non si salva a ogni tasto. Thread-safe.
    ///
    /// <para>Un file illeggibile non si cancella: si mette da parte con un altro nome e si ricomincia da un elenco vuoto.</para>
    /// </summary>
    public sealed class ArchivioInterventi
    {
        public const string NomeFile = "interventi.json";

        /// <summary>Oltre, si tolgono dall'elenco i più vecchi. Cartelle e documenti in «work» restano.</summary>
        internal const int Massimo = 500;

        private const int Versione = 1;
        private static readonly TimeSpan AttesaScrittura = TimeSpan.FromMilliseconds(400);
        private static readonly JsonSerializerOptions Formato = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

        private readonly string _file;
        private readonly EventBus _bus;
        private readonly Action<string, Exception?> _anomalia;
        private readonly object _lock = new();
        private readonly CancellationTokenSource _arresto = new();
        private IReadOnlyList<Intervento> _interventi;
        private bool _daScrivere;

        /// <summary>Il file c'è ma non si è potuto né leggere né mettere da parte: non lo si sovrascrive.</summary>
        private bool _intoccabile;
        private Task _scrittura = Task.CompletedTask;

        private sealed record Contenuto(int Versione, IReadOnlyList<Intervento> Interventi);

        /// <param name="cartellaSito">La cartella di IMC Fiorenza su questo PC.</param>
        public ArchivioInterventi(string cartellaSito, EventBus bus, Action<string, Exception?> anomalia)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(cartellaSito);
            _file = Path.Combine(cartellaSito, NomeFile);
            _bus = bus ?? throw new ArgumentNullException(nameof(bus));
            _anomalia = anomalia ?? throw new ArgumentNullException(nameof(anomalia));
            _interventi = Leggi();
        }

        /// <summary>Tutti, dal più recente.</summary>
        public IReadOnlyList<Intervento> Tutti
        {
            get { lock (_lock) return _interventi; }
        }

        public Intervento? Trova(string id) => Tutti.FirstOrDefault(i => i.Id == id);

        /// <summary>
        /// Aggiunge un intervento in cima. Se ce n'è già uno per le stesse cartelle, cioè per lo stesso lavoro dello stesso giorno, resta quello:
        /// ciò che ci si era già scritto non si perde.
        /// </summary>
        /// <returns>L'intervento in archivio.</returns>
        public Intervento Aggiungi(Intervento intervento)
        {
            ArgumentNullException.ThrowIfNull(intervento);
            lock (_lock)
            {
                var stesso = _interventi.FirstOrDefault(i => i.Giorno.Date == intervento.Giorno.Date && i.Tipo == intervento.Tipo && Chiavi(i).SetEquals(Chiavi(intervento)));
                if (stesso is not null)
                {
                    // Lo stesso lavoro con una cartella in più (es. il DUMP creato dopo), o con un avviso che prima mancava.
                    var unito = stesso with
                    {
                        Impianto = intervento.Impianto,
                        Cartelle = [.. stesso.Cartelle.Concat(intervento.Cartelle).GroupBy(c => c.Nome, StringComparer.OrdinalIgnoreCase)
                            .Select(g => new CartellaPrevista(g.Key, [.. g.SelectMany(c => c.Sottocartelle).Distinct(StringComparer.OrdinalIgnoreCase)]))],
                        Lavori = [.. stesso.Lavori.Select(l => intervento.Lavori.First(n => Chiave(n) == Chiave(l)) is var nuovo && l.Avviso.Length > 0 && !nuovo.AltriTicket.Except(l.AltriTicket).Any() ? l
                            : l with { Avviso = l.Avviso.Length > 0 ? l.Avviso : nuovo.Avviso, AltriTicket = [.. l.AltriTicket.Union(nuovo.AltriTicket)] })],
                    };
                    _interventi = [unito, .. _interventi.Where(i => i.Id != stesso.Id)];
                    intervento = unito;
                }
                else
                {
                    if (_interventi.FirstOrDefault(i => i.Tecnico == intervento.Tecnico) is { } ultimo) intervento = intervento with { Abituali = Precompilazione.DaRicordare(ultimo) };
                    _interventi = [intervento, .. _interventi.Take(Massimo - 1)];
                }
                Programma();
            }
            _bus.Pubblica(new InterventiCambiati(intervento.Id));
            return intervento;
        }

        private static HashSet<string> Chiavi(Intervento i) => [.. i.Lavori.Select(Chiave)];

        private static string Chiave(LavoroCabina l) => $"{l.Ticket}|{l.Treno}|{l.Cabina}";

        /// <summary>Modifica un intervento; null se non c'è più. La funzione riceve sempre la versione più recente.</summary>
        public Intervento? Modifica(string id, Func<Intervento, Intervento> modifica)
        {
            ArgumentNullException.ThrowIfNull(modifica);
            Intervento nuovo;
            lock (_lock)
            {
                if (_interventi.FirstOrDefault(i => i.Id == id) is not { } attuale) return null;
                nuovo = modifica(attuale);
                if (ReferenceEquals(nuovo, attuale)) return attuale;
                _interventi = [.. _interventi.Select(i => i.Id == id ? nuovo : i)];
                Programma();
            }
            _bus.Pubblica(new InterventiCambiati(id));
            return nuovo;
        }

        /// <summary>Toglie un intervento dall'elenco. In «work» non si cancella nulla.</summary>
        public void Togli(string id)
        {
            lock (_lock)
            {
                if (_interventi.All(i => i.Id != id)) return;
                _interventi = [.. _interventi.Where(i => i.Id != id)];
                Programma();
            }
            _bus.Pubblica(new InterventiCambiati(id));
        }

        /// <summary>Scrive subito ciò che manca e lo attende. Lasciando il sito, o chiudendo il programma.</summary>
        public Task FermaAsync()
        {
            _arresto.Cancel();
            lock (_lock) return _scrittura;
        }

        // ------------------------------------------------------------------ disco

        /// <summary>Dentro il lock.</summary>
        private void Programma()
        {
            if (_intoccabile) return;
            _daScrivere = true;
            if (_scrittura.IsCompleted) _scrittura = Task.Run(ScriviAsync);
        }

        private async Task ScriviAsync()
        {
            while (true)
            {
                try { await Task.Delay(AttesaScrittura, _arresto.Token).ConfigureAwait(false); }
                catch (OperationCanceledException) { } // si sta chiudendo: subito

                Contenuto contenuto;
                lock (_lock)
                {
                    contenuto = new Contenuto(Versione, _interventi);
                    _daScrivere = false;
                }
                try
                {
                    ScritturaAtomica.Scrivi(_file, JsonSerializer.SerializeToUtf8Bytes(contenuto, Formato));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    _anomalia("IMC Fiorenza: archivio degli interventi non scritto", ex);
                }

                lock (_lock)
                {
                    if (_daScrivere) continue;
                    // Dentro il lock: chi modifica da qui in poi deve far ripartire la scrittura.
                    _scrittura = Task.CompletedTask;
                    return;
                }
            }
        }

        private IReadOnlyList<Intervento> Leggi()
        {
            try
            {
                if (!File.Exists(_file)) return [];
                var contenuto = JsonSerializer.Deserialize<Contenuto>(File.ReadAllBytes(_file), Formato);
                if (contenuto?.Interventi is { } interventi && contenuto.Versione <= Versione) return [.. interventi.Where(i => i.Lavori.Count > 0)];
                _anomalia($"IMC Fiorenza: {NomeFile} è di una versione che questo programma non conosce", null);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
            {
                _anomalia($"IMC Fiorenza: {NomeFile} illeggibile, si riparte da un elenco vuoto", ex);
            }

            try { File.Move(_file, Path.ChangeExtension(_file, $".illeggibile_{DateTime.Now:yyyyMMddHHmmss}.json")); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _intoccabile = true;
                _anomalia($"IMC Fiorenza: {NomeFile} non si legge e non si sposta, gli interventi di questa sessione non verranno salvati", ex);
            }
            return [];
        }
    }
}
