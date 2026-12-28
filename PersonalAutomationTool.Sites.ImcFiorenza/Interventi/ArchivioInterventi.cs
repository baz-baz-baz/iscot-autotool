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

    /// <summary>L'archivio degli interventi non si riesce a scrivere, o si scrive di nuovo. Sul bus di Fiorenza.</summary>
    /// <param name="Problema">Che cosa non va, per il tecnico; null quando è tornato tutto a posto.</param>
    public sealed record SalvataggioInterventi(string? Problema);

    /// <summary>
    /// Gli interventi di IMC Fiorenza, in <c>sites\imc_fiorenza\interventi.json</c>. Ogni modifica vale subito in memoria, si annuncia sul bus del
    /// cantiere e si scrive su disco poco dopo, fuori dal thread di chi la fa: scrivendo in un campo non si salva a ogni tasto. Thread-safe.
    ///
    /// <para>
    /// Se il file non si lascia scrivere (lo tiene un altro programma) si riprova finché non riesce, e intanto le modifiche stanno in
    /// <see cref="NomeRecupero"/>: chiudendo il programma non si perdono, all'apertura dopo tornano da lì.
    /// </para>
    ///
    /// <para>Un file illeggibile non si cancella: si mette da parte con un altro nome e si ricomincia da un elenco vuoto.</para>
    /// </summary>
    public sealed class ArchivioInterventi
    {
        public const string NomeFile = "interventi.json";

        /// <summary>Le modifiche che non si sono ancora potute scrivere in <see cref="NomeFile"/>. Di solito non c'è.</summary>
        internal const string NomeRecupero = "interventi_da_recuperare.json";

        /// <summary>Oltre, si tolgono dall'elenco i più vecchi. Cartelle e documenti in «work» restano.</summary>
        internal const int Massimo = 500;

        private const int Versione = 1;
        private static readonly TimeSpan AttesaScrittura = TimeSpan.FromMilliseconds(400);
        private static readonly TimeSpan AttesaMassima = TimeSpan.FromSeconds(20);
        private static readonly JsonSerializerOptions Formato = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

        private readonly string _file;
        private readonly string _recupero;
        private readonly EventBus _bus;
        private readonly Action<string, Exception?> _anomalia;
        private readonly object _lock = new();
        private readonly CancellationTokenSource _arresto = new();
        private IReadOnlyList<Intervento> _interventi;

        /// <summary>Di quelli tolti dall'elenco, dal più recente: solo quali documenti sono i loro.</summary>
        private IReadOnlyList<Intervento> _tolti = [];
        private bool _daScrivere;

        /// <summary>Il file c'è ma non si è potuto né leggere né mettere da parte: non lo si sovrascrive.</summary>
        private bool _intoccabile;
        private Task _scrittura = Task.CompletedTask;

        /// <summary>L'ultima scrittura non è riuscita.</summary>
        private volatile string? _problema;
        private volatile bool _aRischio;

        private sealed record Contenuto(int Versione, IReadOnlyList<Intervento> Interventi, IReadOnlyList<Intervento>? Tolti = null);

        /// <param name="cartellaSito">La cartella di IMC Fiorenza su questo PC.</param>
        public ArchivioInterventi(string cartellaSito, EventBus bus, Action<string, Exception?> anomalia)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(cartellaSito);
            _file = Path.Combine(cartellaSito, NomeFile);
            _recupero = Path.Combine(cartellaSito, NomeRecupero);
            _bus = bus ?? throw new ArgumentNullException(nameof(bus));
            _anomalia = anomalia ?? throw new ArgumentNullException(nameof(anomalia));
            _interventi = Leggi();
            if (Recuperati() is { } recuperati)
            {
                _interventi = recuperati;
                lock (_lock) Programma(); // tornano nel file vero
            }
        }

        /// <summary>Perché le ultime modifiche non sono ancora nel loro file; null se ci sono. Da qualunque thread.</summary>
        public string? Problema => _problema;

        /// <summary>Ci sono modifiche solo in memoria: né nel file né nella copia di sicurezza. Da qualunque thread.</summary>
        public bool ModificheARischio => _aRischio;

        /// <summary>Tutti, dal più recente.</summary>
        public IReadOnlyList<Intervento> Tutti
        {
            get { lock (_lock) return _interventi; }
        }

        /// <summary>
        /// Anche quelli tolti dall'elenco, dopo gli altri. I loro documenti sono ancora in «work», con nomi che un altro lavoro dello stesso giorno può avere: chi li
        /// guarda deve sapere che non sono i suoi.
        /// </summary>
        public IReadOnlyList<Intervento> ConTolti
        {
            get { lock (_lock) return [.. _interventi, .. _tolti]; }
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
                var stesso = _interventi.FirstOrDefault(i => Stesso(i, intervento));
                if (stesso is not null)
                {
                    // Lo stesso lavoro con una cartella in più (es. il DUMP creato dopo), o con un avviso o un OdL che prima mancava. L'impianto resta quello scelto nell'intervento.
                    // Un OdL di un altro avviso no: prenderebbe il numero scritto nell'intervento, che non è il suo.
                    var unito = (stesso with
                    {
                        Cartelle = [.. stesso.Cartelle.Concat(intervento.Cartelle).GroupBy(c => c.Nome, StringComparer.OrdinalIgnoreCase)
                            .Select(g => new CartellaPrevista(g.Key, [.. g.SelectMany(c => c.Sottocartelle).Distinct(StringComparer.OrdinalIgnoreCase)]))],
                        Allegati = [.. stesso.Allegati.Union(intervento.Allegati, StringComparer.OrdinalIgnoreCase)],
                        Lavori = [.. stesso.Lavori.Select(l => intervento.Lavori.First(n => Chiave(n) == Chiave(l)) is var nuovo ? l with
                        {
                            Avviso = l.Avviso.Length > 0 ? l.Avviso : nuovo.Avviso, OrdineDiLavoro = l.OrdineDiLavoro ?? (StessoAvviso(l, nuovo) ? nuovo.OrdineDiLavoro : null), AltriTicket = [.. l.AltriTicket.Union(nuovo.AltriTicket)],
                        } : l)],
                    }).ConOrdineUnico();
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

        /// <summary>Lo stesso lavoro dello stesso giorno: sono un intervento solo.</summary>
        private static bool Stesso(Intervento uno, Intervento altro) => uno.Giorno.Date == altro.Giorno.Date && uno.Tipo == altro.Tipo && Chiavi(uno).SetEquals(Chiavi(altro));

        private static bool StessoAvviso(LavoroCabina uno, LavoroCabina altro) => uno.Avviso.Length == 0 || altro.Avviso.Length == 0 || uno.Avviso.Contains(altro.Avviso, StringComparison.Ordinal);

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
                if (_interventi.FirstOrDefault(i => i.Id == id) is not { } tolto) return;
                _interventi = [.. _interventi.Where(i => i.Id != id)];
                if (tolto.Generati.Count > 0)
                {
                    var suoi = new Intervento { Id = id, Tipo = tolto.Tipo, Giorno = tolto.Giorno, Lavori = [.. tolto.Lavori.Select(l => new LavoroCabina(l.Ticket, l.Treno, l.Cabina, string.Empty) { Bozza = l.Bozza, OrdineDiLavoro = l.OrdineDiLavoro })], Generati = tolto.Generati, Tolto = true };
                    _tolti = [suoi, .. _tolti.Take(Massimo - 1)];
                }
                Programma();
            }
            _bus.Pubblica(new InterventiCambiati(id));
        }

        /// <summary>
        /// Un documento è di un intervento solo, di quello che l'ha scritto per ultimo. Agli altri, anche a quelli tolti dall'elenco, resta il ricordo del loro
        /// (<see cref="DocumentoFatto.Passato"/>): rimesso nella cartella, si riconosce.
        /// </summary>
        /// <param name="documenti">Percorsi dentro «work», come in <see cref="Intervento.Generati"/>.</param>
        internal void SoloDi(string id, IEnumerable<string> documenti)
        {
            var suoi = documenti.ToHashSet(StringComparer.OrdinalIgnoreCase);
            bool Ha(Intervento i) => i.Id != id && i.Generati.Any(g => !g.Value.Passato && suoi.Contains(g.Key));
            Intervento Senza(Intervento i) => !Ha(i) ? i : i with
            {
                Generati = i.Generati.ToDictionary(g => g.Key, g => suoi.Contains(g.Key) ? g.Value with { Passato = true } : g.Value),
            };
            string[] cambiati;
            lock (_lock)
            {
                cambiati = [.. _interventi.Where(Ha).Select(i => i.Id)];
                if (cambiati.Length == 0 && !_tolti.Any(Ha)) return;
                _interventi = [.. _interventi.Select(Senza)];
                _tolti = [.. _tolti.Select(Senza)];
                Programma();
            }
            foreach (string cambiato in cambiati) _bus.Pubblica(new InterventiCambiati(cambiato));
        }

        /// <summary>
        /// Annota che cosa si è visto al posto di un documento di quell'intervento, anche se è tolto dall'elenco (<see cref="DocumentoFatto.ConQuello"/>): di solito è la sua firma, o
        /// una versione di prima. Se poi quel file torna quando il nome è di un altro, si sa di chi era. Non si annuncia: a video non cambia nulla.
        /// </summary>
        /// <param name="di">L'intervento com'era quando si è guardato il file: se intanto quel documento è stato riscritto, vale quello.</param>
        internal void Visto(Intervento di, string documento, string impronta)
        {
            var allora = FileDocumento.Annotato(di, documento);
            Intervento Con(Intervento i) => i.Id != di.Id || FileDocumento.Annotato(i, documento) is not { Passato: false } fatto || !ReferenceEquals(fatto, allora) || ReferenceEquals(fatto.ConQuello(impronta), fatto) ? i : i with
            {
                Generati = i.Generati.ToDictionary(g => g.Key, g => string.Equals(g.Key, documento, StringComparison.OrdinalIgnoreCase) ? fatto.ConQuello(impronta) : g.Value),
            };
            lock (_lock)
            {
                if (_interventi.All(i => ReferenceEquals(Con(i), i)) && _tolti.All(i => ReferenceEquals(Con(i), i))) return;
                (_interventi, _tolti) = ([.. _interventi.Select(Con)], [.. _tolti.Select(Con)]);
                Programma();
            }
        }

        /// <summary>L'OdL di altri interventi è stato messo da parte, per far posto a uno con lo stesso nome: resta il loro, con il nome nuovo.</summary>
        /// <param name="per">L'intervento che ha preso quel nome.</param>
        /// <returns>Di chi era.</returns>
        internal IReadOnlyList<Intervento> OrdineMessoDaParte(Intervento per, string treno, string nome, string daParte)
        {
            bool Quello(string? odl) => string.Equals(odl, nome, StringComparison.OrdinalIgnoreCase);
            Intervento[] altri = [.. Tutti.Where(i => i.Id != per.Id && !Stesso(i, per) && OrdiniInCartella.Ha(i, per.Tipo, treno, nome))];
            foreach (var altro in altri)
                Modifica(altro.Id, i => i with
                {
                    Lavori = [.. i.Lavori.Select(l => l.Treno == treno && Quello(l.OrdineDiLavoro) ? l with { OrdineDiLavoro = daParte } : l)],
                    Allegati = i.Lavori.All(l => l.Treno == treno) ? [.. i.Allegati.Select(a => Quello(a) ? daParte : a)] : i.Allegati,
                });
            return altri;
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
            if (_intoccabile)
            {
                _aRischio = true;
                return;
            }
            _daScrivere = true;
            if (_scrittura.IsCompleted) _scrittura = Task.Run(ScriviAsync);
        }

        private async Task ScriviAsync()
        {
            var attesa = AttesaScrittura;
            while (true)
            {
                try { await Task.Delay(attesa, _arresto.Token).ConfigureAwait(false); }
                catch (OperationCanceledException) { } // si sta chiudendo: subito

                Contenuto contenuto;
                lock (_lock)
                {
                    contenuto = new Contenuto(Versione, _interventi, _tolti);
                    _daScrivere = false;
                }
                bool ultimoGiro = _arresto.IsCancellationRequested;
                byte[] testo = JsonSerializer.SerializeToUtf8Bytes(contenuto, Formato);
                try
                {
                    ScritturaAtomica.Scrivi(_file, testo);
                    attesa = AttesaScrittura;
                    Scritto();
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    bool alSicuro = MettiAlSicuro(testo);
                    NonScritto(ex, alSicuro);
                    attesa = attesa * 2 < AttesaMassima ? attesa * 2 : AttesaMassima;
                    lock (_lock) _daScrivere |= !ultimoGiro; // si riprova; chiudendo il programma, al prossimo avvio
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

        /// <summary>Il file vero è aggiornato: la copia di sicurezza non serve più.</summary>
        private void Scritto()
        {
            try { File.Delete(_recupero); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _anomalia($"IMC Fiorenza: {NomeRecupero} non eliminato", ex); // è più vecchio del file vero: all'avvio si ignora
            }
            _aRischio = false;
            if (_problema is null) return;
            _problema = null;
            _anomalia("IMC Fiorenza: archivio degli interventi scritto di nuovo", null);
            _bus.Pubblica(new SalvataggioInterventi(null));
        }

        private bool MettiAlSicuro(byte[] testo)
        {
            try
            {
                ScritturaAtomica.Scrivi(_recupero, testo);
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _anomalia($"IMC Fiorenza: nemmeno {NomeRecupero} si riesce a scrivere", ex);
                return false;
            }
        }

        /// <summary>Lo si dice una volta, non a ogni tentativo.</summary>
        private void NonScritto(Exception errore, bool alSicuro)
        {
            _aRischio = !alSicuro;
            string problema = alSicuro
                ? "Un altro programma tiene occupato il file degli interventi. Le modifiche sono al sicuro in una copia, e il programma riprova da solo."
                : "Il file degli interventi non si riesce a scrivere: le ultime modifiche ci sono solo finché il programma resta aperto. Il programma riprova da solo.";
            if (_problema == problema) return;
            _problema = problema;
            _anomalia("IMC Fiorenza: archivio degli interventi non scritto, si riprova", errore);
            _bus.Pubblica(new SalvataggioInterventi(problema));
        }

        /// <summary>Le modifiche rimaste fuori dal file vero la volta prima; null se non ce ne sono, o se il file vero è più recente.</summary>
        private IReadOnlyList<Intervento>? Recuperati()
        {
            try
            {
                if (_intoccabile || !File.Exists(_recupero) || (File.Exists(_file) && File.GetLastWriteTimeUtc(_file) > File.GetLastWriteTimeUtc(_recupero))) return null;
                var contenuto = JsonSerializer.Deserialize<Contenuto>(File.ReadAllBytes(_recupero), Formato);
                if (contenuto?.Interventi is not { } interventi || contenuto.Versione > Versione) return null;
                _anomalia("IMC Fiorenza: recuperate le modifiche agli interventi non salvate la volta prima", null);
                return Buoni(interventi, contenuto.Tolti);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
            {
                _anomalia($"IMC Fiorenza: {NomeRecupero} illeggibile", ex);
                return null;
            }
        }

        private IReadOnlyList<Intervento> Buoni(IReadOnlyList<Intervento> interventi, IReadOnlyList<Intervento>? tolti)
        {
            _tolti = [.. (tolti ?? []).Where(i => i.Lavori.Count > 0)];
            return [.. interventi.Where(i => i.Lavori.Count > 0)];
        }

        private IReadOnlyList<Intervento> Leggi()
        {
            try
            {
                if (!File.Exists(_file)) return [];
                byte[] letto = [];
                FileOperationRetry.Execute(() => letto = File.ReadAllBytes(_file), maxAttempts: 4, initialDelayMs: 100); // un antivirus lo tiene per un attimo
                var contenuto = JsonSerializer.Deserialize<Contenuto>(letto, Formato);
                if (contenuto?.Interventi is { } interventi && contenuto.Versione <= Versione) return Buoni(interventi, contenuto.Tolti);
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
                _problema = "Il file degli interventi non si riesce a leggere: ciò che scrivi adesso non verrà salvato. Chiudi gli altri programmi che lo usano, poi riapri questo.";
                _anomalia($"IMC Fiorenza: {NomeFile} non si legge e non si sposta, gli interventi di questa sessione non verranno salvati", ex);
            }
            return [];
        }
    }
}
