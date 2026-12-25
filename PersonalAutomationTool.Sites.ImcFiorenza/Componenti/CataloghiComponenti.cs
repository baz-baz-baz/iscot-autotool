using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using PersonalAutomationTool.Shell.Infrastruttura;
using PersonalAutomationTool.Sites.ImcFiorenza.Condivisi;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Componenti
{
    /// <summary>Da dove vengono i cataloghi in uso.</summary>
    public enum ProvenienzaCataloghi
    {
        /// <summary>Non ci sono: il database non si è mai letto su questo PC.</summary>
        Nessuna,

        /// <summary>L'ultima versione ricevuta: adesso SharePoint non si legge, o il database non c'è o non è valido.</summary>
        CopiaLocale,
        SharePoint,
    }

    /// <summary>I cataloghi in un certo istante. Immutabile.</summary>
    /// <param name="Cataloghi">Uno per famiglia di treni; vuoto se non si sono mai letti.</param>
    /// <param name="ModificatoUtc">La data del database; null se non c'è.</param>
    /// <param name="Problema">Perché non si usa quello su SharePoint; null se lo si usa.</param>
    public sealed record StatoCataloghi(IReadOnlyDictionary<FamigliaTreni, CatalogoComponenti> Cataloghi, ProvenienzaCataloghi Provenienza, DateTime? ModificatoUtc = null, string? Problema = null)
    {
        public static StatoCataloghi Vuoto { get; } = new(new Dictionary<FamigliaTreni, CatalogoComponenti>(), ProvenienzaCataloghi.Nessuna);
    }

    /// <summary>I cataloghi, o da dove vengono, sono cambiati. Sul bus di Fiorenza.</summary>
    public sealed record CataloghiCambiati(StatoCataloghi Stato);

    /// <summary>
    /// I cataloghi degli apparati, uno per famiglia di treni e mai insieme: chi cerca un apparato dice sempre di quale famiglia. Vengono da
    /// <c>componenti_fiorenza.db</c> nella cartella SharePoint del cantiere, che il programma legge soltanto.
    ///
    /// <para>
    /// Si legge da una copia in memoria, senza bloccarlo, e solo se è cambiato (data e dimensione, poi SHA-256). Se non si può usare resta l'ultima
    /// versione buona, che è anche in <c>sites\imc_fiorenza\cataloghi\</c>. Nessuna sorveglianza continua: si riguarda all'avvio, tornando sulla finestra e
    /// aprendo le pagine che ne hanno bisogno. Non dipende dal database del cantiere.
    /// </para>
    ///
    /// <para>Thread-safe; ogni lettura da SharePoint è fuori dal thread di chi chiama.</para>
    /// </summary>
    internal sealed class CataloghiComponenti(string cartellaSito, Func<string> cartellaCondivisa, EventBus bus, Action<string, Exception?> anomalia)
    {
        private const string Nome = CartellaCondivisa.NomeComponenti;

        private readonly string _cartella = Path.Combine(cartellaSito, "cataloghi");
        private readonly SemaphoreSlim _uno = new(1, 1);
        private readonly CancellationTokenSource _arresto = new();
        private readonly LettoreFileSincronizzato _lettore = new();
        private volatile StatoCataloghi _stato = StatoCataloghi.Vuoto;

        /// <summary>SHA-256 dei cataloghi in uso.</summary>
        private string? _impronta;

        /// <summary>L'ultimo file guardato, buono o no: finché è lo stesso non si riapre.</summary>
        private (string Percorso, DateTime ModificatoUtc, long Lunghezza)? _guardato;

        internal string CopiaLocale => Path.Combine(_cartella, Nome);

        public StatoCataloghi Stato => _stato;

        /// <summary>Il catalogo di una famiglia; null se non c'è ancora. Non tocca il disco.</summary>
        public CatalogoComponenti? Di(FamigliaTreni famiglia) => _stato.Cataloghi.GetValueOrDefault(famiglia);

        /// <summary>La copia locale, subito: è un file piccolo. Il resto arriva con <see cref="AggiornaAsync"/>.</summary>
        public void Carica()
        {
            try
            {
                if (!File.Exists(CopiaLocale)) return;
                byte[] contenuto = File.ReadAllBytes(CopiaLocale);
                _stato = new StatoCataloghi(DatabaseComponenti.Leggi(contenuto, _cartella), ProvenienzaCataloghi.CopiaLocale, File.GetLastWriteTimeUtc(CopiaLocale));
                _impronta = ContenutoLetto.CalcolaImpronta(contenuto);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                anomalia("IMC Fiorenza: copia locale dei cataloghi dei componenti illeggibile, si riparte da SharePoint", ex);
            }
        }

        /// <summary>Riguarda il database su SharePoint e lo rilegge se è cambiato. Non lancia.</summary>
        /// <param name="rileggi">Anche se sembra uguale: l'ha chiesto l'utente.</param>
        public async Task AggiornaAsync(bool rileggi = false)
        {
            try
            {
                await _uno.WaitAsync(_arresto.Token).ConfigureAwait(false);
                try { await Task.Run(() => LeggiAsync(rileggi, _arresto.Token), _arresto.Token).ConfigureAwait(false); }
                finally { _uno.Release(); }
            }
            catch (OperationCanceledException) when (_arresto.IsCancellationRequested)
            {
                // Il sito si sta chiudendo: resta ciò che c'era.
            }
            catch (Exception ex)
            {
                anomalia("IMC Fiorenza: cataloghi dei componenti non aggiornati", ex);
                Ripiega(ex.Message);
            }
        }

        /// <summary>Lasciando il sito: la lettura in corso si interrompe e si attende.</summary>
        public async Task FermaAsync()
        {
            _arresto.Cancel();
            await _uno.WaitAsync().ConfigureAwait(false);
            _uno.Release();
        }

        private async Task LeggiAsync(bool rileggi, CancellationToken arresto)
        {
            string percorso = Path.Combine(cartellaCondivisa(), Nome);
            var file = Guarda(percorso);
            if (!rileggi && file is not null && file == _guardato) return;
            _guardato = null;

            var esito = await _lettore.LeggiAsync(percorso, arresto).ConfigureAwait(false);
            arresto.ThrowIfCancellationRequested();
            if (esito.Contenuto is not { } contenuto)
            {
                Ripiega(esito.Motivo == MotivoNonLetto.FileMancante ? $"«{Nome}» non è nella cartella SharePoint"
                    : $"«{Nome}» non si legge da SharePoint: {EsitoLettura.Descrivi(esito.Motivo ?? MotivoNonLetto.ErroreDiLettura)}");
                return;
            }

            try
            {
                var cataloghi = contenuto.Impronta == _impronta ? _stato.Cataloghi : DatabaseComponenti.Leggi(contenuto.Byte, _cartella);
                bool daSalvare = contenuto.Impronta != _impronta || contenuto.ModificatoUtc != _stato.ModificatoUtc;
                (_impronta, _guardato) = (contenuto.Impronta, file);
                Mostra(new StatoCataloghi(cataloghi, ProvenienzaCataloghi.SharePoint, contenuto.ModificatoUtc));
                if (daSalvare) Salva(contenuto);
            }
            catch (InvalidDataException ex)
            {
                _guardato = file; // rovinato finché non cambia; un errore del disco, invece, si riprova
                string motivo = $"«{Nome}» su SharePoint non è valido: {ex.Message}";
                if (_stato.Problema != motivo) anomalia($"IMC Fiorenza: {motivo}", ex);
                Ripiega(motivo);
            }
        }

        private static (string, DateTime, long)? Guarda(string percorso)
        {
            try
            {
                var file = new FileInfo(percorso);
                return file.Exists ? (file.FullName, file.LastWriteTimeUtc, file.Length) : null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                return null; // il perché lo dirà la lettura
            }
        }

        /// <summary>La copia locale ha la data del database da cui viene.</summary>
        private void Salva(ContenutoLetto contenuto)
        {
            try
            {
                Directory.CreateDirectory(_cartella);
                ScritturaAtomica.Scrivi(CopiaLocale, contenuto.Byte);
                File.SetLastWriteTimeUtc(CopiaLocale, contenuto.ModificatoUtc);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                anomalia("IMC Fiorenza: copia locale dei cataloghi dei componenti non salvata", ex); // in memoria ci sono: si riprova al prossimo cambiamento
            }
        }

        /// <summary>Restano i cataloghi di prima, se ci sono.</summary>
        private void Ripiega(string motivo) =>
            Mostra(_stato with { Provenienza = _stato.Cataloghi.Count == 0 ? ProvenienzaCataloghi.Nessuna : ProvenienzaCataloghi.CopiaLocale, Problema = motivo });

        private void Mostra(StatoCataloghi stato)
        {
            if (stato == _stato) return;
            _stato = stato;
            bus.Pubblica(new CataloghiCambiati(stato));
        }
    }
}
