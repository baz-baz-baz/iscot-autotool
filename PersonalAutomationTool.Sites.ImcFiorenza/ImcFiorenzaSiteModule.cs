using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.IO;
using System.Windows;
using Microsoft.Data.Sqlite;
using PersonalAutomationTool.Shell.Finestra;
using PersonalAutomationTool.Shell.Infrastruttura;
using PersonalAutomationTool.Shell.Siti;
using PersonalAutomationTool.Sites.ImcFiorenza.Condivisi;
using PersonalAutomationTool.Sites.ImcFiorenza.Dati;
using PersonalAutomationTool.Sites.ImcFiorenza.Pagine;

namespace PersonalAutomationTool.Sites.ImcFiorenza
{
    /// <summary>
    /// Il modulo di IMC Fiorenza (AUDIT_SITI.md §7.3): la Panoramica con i turni, il proprio profilo, il proprio database
    /// (<c>sites\imc_fiorenza\database\imc_fiorenza.db</c>, §7.8) con la sua sezione nelle Impostazioni, e la propria pagina
    /// Sviluppo con i treni del cantiere e il loro software. Un solo servizio in background, la
    /// <see cref="SincronizzazioneSharePoint"/> di treni e rubrica: watcher e nessun controllo periodico finché SharePoint è
    /// raggiungibile. Nessuna ricerca in Outlook, nessuna connessione aperta sul database fra un'operazione e l'altra. Eventi,
    /// file condivisi, snapshot e log sono soltanto suoi: non usa nulla di IMC AV Milano.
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

        /// <summary>Gli eventi di questa attivazione: nessun altro cantiere li pubblica o li riceve.</summary>
        private EventBus? _bus;
        private ContestoServizi? _servizi;
        private volatile SincronizzazioneSharePoint? _sincronizzazione;
        private readonly StatoDatiCondivisi _condivisi;
        private readonly Func<string>? _cartellaCondivisa;

        /// <summary>Il database del cantiere, se è pronto; altrimenti il motivo è in <see cref="_impostazioni"/>.</summary>
        private DatabaseFiorenza? _database;
        private bool _disattivato;

        public ImcFiorenzaSiteModule() : this(cartellaCondivisa: null)
        {
        }

        /// <param name="cartellaCondivisa">La cartella SharePoint; null per cercarla su questo PC. I test ne indicano una loro.</param>
        internal ImcFiorenzaSiteModule(Func<string>? cartellaCondivisa)
        {
            _cartellaCondivisa = cartellaCondivisa;
            _condivisi = new StatoDatiCondivisi(() => _sincronizzazione);

            VociNavigazione =
            [
                new VoceNavigazione(TipoVoce.Voce, ChiavePanoramica, "Panoramica", "\uE80A",
                    "IMC Fiorenza: turni di lavoro e cantiere in allestimento", spazioSopra: -1),
                new VoceNavigazione(TipoVoce.Intestazione, "intestazione.lavoro", "LAVORO QUOTIDIANO"),
                new VoceNavigazione(TipoVoce.Nota, ChiaveNota, "Le sezioni di lavoro di IMC Fiorenza arriveranno un po' alla volta."),
            ];

            VociBarraStato = [_condivisi.Treni.Voce, _condivisi.Mail.Voce];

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

        public string? LavoroInBackground => _database is null ? null : "sorvegliare i dati condivisi su SharePoint";

        public string? AvvisoUscita => null;

        public string? OperazioneInCorso => _servizi?.OperazioneInCorso;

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

            if (_database is { } database) AvviaServizi(host.CartellaSito, database, _anomalie);
            else _condivisi.Applica(new OrigineDatiCambiata(StatoFonte.NonDisponibile, StatoFonte.NonDisponibile, LetturaInCorso: false));
            return Task.CompletedTask;
        }

        /// <summary>
        /// La sincronizzazione parte in background: la finestra mostra subito Fiorenza con i dati locali, SharePoint arriva un
        /// istante dopo. Un database che non si apre non ne ha bisogno: non saprebbe dove scrivere.
        /// </summary>
        private void AvviaServizi(string cartellaSito, DatabaseFiorenza database, RegistroAnomalie anomalie)
        {
            var bus = _bus = new EventBus();
            bus.Sottoscrivi<OrigineDatiCambiata>(_condivisi.Applica);
            bus.Sottoscrivi<DatiFiorenzaModificati>(OnDatiModificati);

            _servizi = new ContestoServizi(Descrittore.Nome, _ =>
            [
                new ServizioSito("dati condivisi da SharePoint",
                    avvia: (_, _) =>
                    {
                        var sincronizzazione = SincronizzazioneSharePoint.Crea(bus, cartellaSito, database, anomalie, _cartellaCondivisa);
                        _sincronizzazione = sincronizzazione;
                        sincronizzazione.Avvia();
                        return Task.CompletedTask;
                    },
                    ferma: () =>
                    {
                        var sincronizzazione = _sincronizzazione;
                        _sincronizzazione = null;
                        return sincronizzazione?.FermaAsync() ?? Task.CompletedTask;
                    }),
            ], anomalie);
            _ = _servizi.AttivaAsync(); // non lancia: un avvio non riuscito va nel log del sito
        }

        public async Task DisattivaAsync()
        {
            if (_disattivato) return;
            _disattivato = true;

            // Prima i servizi (watcher, timer, letture in corso) e il bus: da qui in poi nessun evento raggiunge più le pagine,
            // e l'altro cantiere parte a mani libere.
            if (_servizi is { } servizi) await servizi.SospendiAsync();
            _servizi = null;
            _bus?.Chiudi();
            _bus = null;

            _sviluppo.Blocca();
            if (_vistaSviluppo is not null)
            {
                _vistaSviluppo.Database.DatiCambiati -= OnDatiCambiati;
                _vistaSviluppo.Stacca();
                _vistaSviluppo = null;
            }

            if (_vistaImpostazioni is not null) _vistaImpostazioni.DataContext = null;
            _vistaImpostazioni = null;
            _impostazioni = null;
            _database = null;
            _anomalie = null;

            if (_vistaPanoramica is not null) _vistaPanoramica.DataContext = null;
            _vistaPanoramica = null;
            _panoramica?.Dispose();
            _panoramica = null;
            _orologio?.Dispose();
            _orologio = null;

            _host = null;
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
            _vistaSviluppo.MostraOrigine(_condivisi);
            if (_database is { } database && _anomalie is { } anomalie)
            {
                _vistaSviluppo.Database.Collega(new EditorTabelle(database), (titolo, errore) => anomalie.RegistraAnomalia(titolo, errore));
                _vistaSviluppo.Database.DatiCambiati += OnDatiCambiati;
                if (_impostazioni?.Stato is { } stato) _vistaSviluppo.Destinatari.MostraRubrica(stato.IndirizziEmail);
            }
            else
            {
                _vistaSviluppo.DatabaseAssente(_impostazioni?.Errore ?? "Il database di IMC Fiorenza non è disponibile.");
            }

            return _vistaSviluppo;
        }

        /// <summary>Una modifica in Sviluppo › Database: la sincronizzazione ricalcola che cosa differisce da SharePoint.</summary>
        private void OnDatiCambiati()
        {
            RileggiStato();
            _bus?.Pubblica(new DatiFiorenzaModificati(Tabella: null, DaSharePoint: false));
        }

        /// <summary>Righe arrivate da SharePoint: le pagine aperte mostrano i dati nuovi senza riavvio.</summary>
        private void OnDatiModificati(DatiFiorenzaModificati evento)
        {
            if (!evento.DaSharePoint) return;
            RileggiStato();
            _vistaSviluppo?.Database.AggiornataDaSharePoint(evento.Tabella);
        }

        /// <summary>Il riepilogo nelle Impostazioni e il numero di contatti dicono le righe di adesso.</summary>
        private void RileggiStato()
        {
            if (_database is null || _impostazioni is null) return;
            try
            {
                var stato = _database.LeggiStato();
                _impostazioni.Aggiorna(stato);
                _vistaSviluppo?.Destinatari.MostraRubrica(stato.IndirizziEmail);
            }
            catch (SqliteException ex)
            {
                _anomalie?.RegistraAnomalia("IMC Fiorenza: stato del database non riletto dopo una modifica", ex);
            }
        }

        /// <summary>Lo stato del database del cantiere; null prima dell'attivazione e dopo la disattivazione.</summary>
        public FrameworkElement? CreaSezioneImpostazioni()
        {
            if (_impostazioni is null) return null;
            return _vistaImpostazioni ??= new ImpostazioniFiorenzaView { DataContext = _impostazioni };
        }

        public string? ModificheNonSalvate() => _vistaSviluppo?.ModificheNonSalvate();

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

        public void VisibilitaCambiata(bool inVista)
        {
            _orologio?.ImpostaInVista(inVista);
            if (inVista) _sincronizzazione?.Ricontrolla();
        }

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
                return new ImpostazioniFiorenzaViewModel(cartellaSito, database.Percorso, stato, errore: null) { Condivisi = _condivisi };
            }
            catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                string? dettagli = anomalie.RegistraAnomalia($"IMC Fiorenza: database del cantiere non disponibile ({database.Percorso})", ex);
                string errore = ex is InvalidOperationException
                    ? ex.Message
                    : $"Il database non è disponibile: {ex.Message}" + (dettagli is null ? string.Empty : $" I dettagli sono in {dettagli}.");
                _avvisoDatabase.Suggerimento = "Il database di IMC Fiorenza non è disponibile: il motivo è nelle Impostazioni";
                _avvisoDatabase.Visibile = true;
                return new ImpostazioniFiorenzaViewModel(cartellaSito, database.Percorso, stato: null, errore) { Condivisi = _condivisi };
            }
        }
    }
}
