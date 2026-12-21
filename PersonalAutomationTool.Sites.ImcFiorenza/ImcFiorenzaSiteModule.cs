using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.IO;
using System.Windows;
using Microsoft.Data.Sqlite;
using Microsoft.Win32;
using PersonalAutomationTool.Shell.Finestra;
using PersonalAutomationTool.Shell.Infrastruttura;
using PersonalAutomationTool.Shell.Siti;
using PersonalAutomationTool.Sites.ImcFiorenza.Dati;
using PersonalAutomationTool.Sites.ImcFiorenza.Pagine;

namespace PersonalAutomationTool.Sites.ImcFiorenza
{
    /// <summary>
    /// Il modulo di IMC Fiorenza (AUDIT_SITI.md §7.3): la Panoramica con i turni, il proprio profilo, il proprio database
    /// (<c>sites\imc_fiorenza\database\imc_fiorenza.db</c>, §7.8) con la sua sezione nelle Impostazioni, e la propria pagina
    /// Sviluppo con i treni del cantiere, importati dal report interventi. Non ha servizi in background: con Fiorenza attiva
    /// nessun watcher, nessun timer oltre all'orologio della Panoramica (fermo a finestra nascosta), nessuna ricerca in
    /// Outlook, nessuna connessione aperta sul database fra un'operazione e l'altra. Non usa nulla di IMC AV Milano.
    ///
    /// <para>
    /// Un oggetto per attivazione (<see cref="ISiteModule"/>): ciò che crea in <see cref="AttivaAsync"/> lo rilascia in
    /// <see cref="DisattivaAsync"/>, e tornando a Fiorenza la shell ne crea uno nuovo.
    /// </para>
    /// </summary>
    public sealed class ImcFiorenzaSiteModule : ISiteModule
    {
        /// <summary>La chiave della Panoramica di Fiorenza, l'unica pagina per ora.</summary>
        public const string ChiavePanoramica = "panoramica";

        private const string ChiaveNota = "nota.allestimento";

        private readonly ProfiloFiorenza _profilo = new();
        private readonly SbloccoSviluppoFiorenza _sviluppo = new();

        /// <summary>Il pallino accanto a Impostazioni, acceso se il database non è disponibile.</summary>
        private readonly PuntoStato _avvisoDatabase = new(LivelloStato.Errore, visibile: false);

        private ISiteHost? _host;
        private OrologioCornice? _orologio;
        private PanoramicaFiorenzaViewModel? _panoramica;
        private PanoramicaFiorenzaView? _vistaPanoramica;
        private SviluppoFiorenzaView? _vistaSviluppo;
        private ImpostazioniFiorenzaViewModel? _impostazioni;
        private ImpostazioniFiorenzaView? _vistaImpostazioni;
        private RegistroAnomalie? _anomalie;

        /// <summary>Il database del cantiere, se è pronto; altrimenti il motivo è in <see cref="_impostazioni"/>.</summary>
        private DatabaseFiorenza? _database;
        private DatabaseFiorenzaViewModel? _treni;
        private readonly Func<string?> _scegliReport;
        private bool _disattivato;

        public ImcFiorenzaSiteModule() : this(ScegliReport)
        {
        }

        /// <param name="scegliReport">Chiede il report da importare; null se l'utente rinuncia. Sostituibile nei test, che non aprono finestre.</param>
        internal ImcFiorenzaSiteModule(Func<string?> scegliReport)
        {
            _scegliReport = scegliReport;

            VociNavigazione =
            [
                new VoceNavigazione(TipoVoce.Voce, ChiavePanoramica, "Panoramica", "\uE80A",
                    "IMC Fiorenza: turni di lavoro e cantiere in allestimento", spazioSopra: -1),
                new VoceNavigazione(TipoVoce.Intestazione, "intestazione.lavoro", "LAVORO QUOTIDIANO"),
                new VoceNavigazione(TipoVoce.Nota, ChiaveNota, "Le sezioni di lavoro di IMC Fiorenza arriveranno un po' alla volta."),
            ];

            VociBarraStato =
            [
                new VoceBarraStato(ChiavePanoramica, "Nessun servizio in background", LivelloStato.Spento,
                    "IMC Fiorenza non ha ancora servizi in background: nessuna cartella sorvegliata, nessun controllo della posta"),
            ];

            AvvisiImpostazioni = [_avvisoDatabase];
        }

        public SiteDescriptor Descrittore => SitoImcFiorenza.Descrittore;

        public IReadOnlyList<VoceNavigazione> VociNavigazione { get; }

        public string VoceIniziale => ChiavePanoramica;

        public IReadOnlyList<VoceBarraStato> VociBarraStato { get; }

        /// <summary>Un solo avviso possibile: il database del cantiere non è disponibile.</summary>
        public IReadOnlyList<PuntoStato> AvvisiImpostazioni { get; }

        public int ContatoreBadge => 0;

        public IProfiloSito Profilo => _profilo;

        public ISbloccoSviluppo Sviluppo => _sviluppo;

        public string? LavoroInBackground => null;

        public string? AvvisoUscita => null;

        /// <summary>Un import si lascia finire: il cambio di sito aspetta.</summary>
        public string? OperazioneInCorso => _treni?.InCorso == true ? "import del report interventi" : null;

        public string SegnapostoRicerca => "Cerca una pagina…";

        public Task AttivaAsync(ISiteHost host, CancellationToken annullamento)
        {
            ArgumentNullException.ThrowIfNull(host);
            ObjectDisposedException.ThrowIf(_disattivato, this);
            annullamento.ThrowIfCancellationRequested();

            _host = host;
            _profilo.Carica(host.CartellaSito);
            // Le anomalie di Fiorenza nella sua cartella, mai in quella di Milano (AUDIT_SITI.md §8, Z4).
            _anomalie = new RegistroAnomalie(host.CartellaSito);
            _impostazioni = PreparaDatabase(host.CartellaSito, _anomalie);

            // L'orologio della Panoramica (turno in corso): un aggiornamento al minuto, fermo a finestra nascosta.
            _orologio = new OrologioCornice();
            _orologio.ImpostaInVista(host.FinestraInVista);
            _panoramica = new PanoramicaFiorenzaViewModel(_orologio);
            return Task.CompletedTask;
        }

        public Task DisattivaAsync()
        {
            if (_disattivato) return Task.CompletedTask;
            _disattivato = true;

            _sviluppo.Blocca();
            _vistaSviluppo?.Stacca();
            _vistaSviluppo = null;

            if (_vistaImpostazioni is not null) _vistaImpostazioni.DataContext = null;
            _vistaImpostazioni = null;
            _impostazioni = null;
            if (_treni is not null) _treni.DatiCambiati -= OnTreniCambiati;
            _treni = null;
            _database = null;
            _anomalie = null;

            if (_vistaPanoramica is not null) _vistaPanoramica.DataContext = null;
            _vistaPanoramica = null;
            _panoramica?.Dispose();
            _panoramica = null;
            _orologio?.Dispose();
            _orologio = null;

            _host = null;
            return Task.CompletedTask;
        }

        public ValueTask DisposeAsync() => new(DisattivaAsync());

        public PaginaSito? ApriPagina(string chiave)
        {
            if (chiave != ChiavePanoramica || _panoramica is null) return null;

            _vistaPanoramica ??= new PanoramicaFiorenzaView { DataContext = _panoramica };
            return new PaginaSito(_vistaPanoramica, "Panoramica", VoceEvidenziata: ChiavePanoramica);
        }

        public void PaginaMostrata(string chiave)
        {
            // Nessun contatore da azzerare: Fiorenza non ha ancora novità da segnalare.
        }

        public FrameworkElement CreaPaginaSviluppo()
        {
            ObjectDisposedException.ThrowIf(_disattivato, this);
            if (_vistaSviluppo is not null) return _vistaSviluppo;

            _vistaSviluppo = new SviluppoFiorenzaView { DataContext = _sviluppo };
            if (_database is { } database && _anomalie is { } anomalie)
            {
                _treni = new DatabaseFiorenzaViewModel(database, _scegliReport, (titolo, errore) => anomalie.RegistraAnomalia(titolo, errore));
                _treni.DatiCambiati += OnTreniCambiati;
            }

            _vistaSviluppo.ImpostaDatabase(_treni, _impostazioni?.Errore);
            return _vistaSviluppo;
        }

        private static string? ScegliReport()
        {
            var finestra = new OpenFileDialog
            {
                Title = "Report interventi di IMC Fiorenza",
                Filter = "Report interventi (*.xlsx)|*.xlsx",
                CheckFileExists = true,
            };
            return finestra.ShowDialog() == true ? finestra.FileName : null;
        }

        /// <summary>Dopo un import, il riepilogo nelle Impostazioni dice le righe di adesso.</summary>
        private void OnTreniCambiati()
        {
            if (_database is null || _impostazioni is null) return;
            try
            {
                _impostazioni.Aggiorna(_database.LeggiStato());
            }
            catch (SqliteException ex)
            {
                _anomalie?.RegistraAnomalia("IMC Fiorenza: stato del database non riletto dopo un import", ex);
            }
        }

        /// <summary>Lo stato del database del cantiere; null prima dell'attivazione e dopo la disattivazione.</summary>
        public FrameworkElement? CreaSezioneImpostazioni()
        {
            if (_impostazioni is null) return null;
            return _vistaImpostazioni ??= new ImpostazioniFiorenzaView { DataContext = _impostazioni };
        }

        public string? ModificheNonSalvate() => null;

        public void GestisciClicNotifica(object? contesto)
        {
            // Fiorenza non pubblica ancora notifiche: un clic riporta solo sul cantiere, già fatto dalla shell.
        }

        public IEnumerable<VoceRicerca> VociRicerca()
        {
            const string VaiA = "VAI A";
            var host = _host;
            if (host is null) yield break;

            yield return new VoceRicerca(VaiA, "Panoramica", "\uE80F", () => host.Naviga(ChiavePanoramica));
            yield return new VoceRicerca(VaiA, "Impostazioni", "\uE713", () => host.Naviga(ChiaviShell.Impostazioni));
            yield return new VoceRicerca(VaiA, "Sviluppo (protetto)", "\uE72E", () => host.Naviga(ChiaviShell.Sviluppo));
        }

        public void VisibilitaCambiata(bool inVista) => _orologio?.ImpostaInVista(inVista);

        /// <summary>
        /// Crea il database se manca e ne porta lo schema all'ultima versione. Se non riesce, Fiorenza parte lo stesso: la
        /// sezione delle Impostazioni dice perché, il pallino accanto a Impostazioni si accende e il dettaglio va nel log di
        /// Fiorenza (<c>logs\anomalie.log</c>). Il file non viene mai cancellato né ricreato al posto di uno illeggibile.
        /// </summary>
        private ImpostazioniFiorenzaViewModel PreparaDatabase(string cartellaSito, RegistroAnomalie anomalie)
        {
            var database = new DatabaseFiorenza(cartellaSito);
            try
            {
                database.Prepara();
                var stato = database.LeggiStato();
                _avvisoDatabase.Visibile = false;
                _database = database;
                return new ImpostazioniFiorenzaViewModel(cartellaSito, database.Percorso, stato, errore: null);
            }
            catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                string? dettagli = anomalie.RegistraAnomalia($"IMC Fiorenza: database del cantiere non disponibile ({database.Percorso})", ex);
                string errore = ex is InvalidOperationException
                    ? ex.Message
                    : $"Il database non è disponibile: {ex.Message}" + (dettagli is null ? string.Empty : $" I dettagli sono in {dettagli}.");
                _avvisoDatabase.Suggerimento = "Il database di IMC Fiorenza non è disponibile: il motivo è nelle Impostazioni";
                _avvisoDatabase.Visibile = true;
                return new ImpostazioniFiorenzaViewModel(cartellaSito, database.Percorso, stato: null, errore);
            }
        }
    }
}
