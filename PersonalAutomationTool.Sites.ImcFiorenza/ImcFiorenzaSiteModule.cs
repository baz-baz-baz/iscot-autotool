using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using Microsoft.Data.Sqlite;
using PersonalAutomationTool.Shell.Finestra;
using PersonalAutomationTool.Shell.Infrastruttura;
using PersonalAutomationTool.Shell.Notifiche;
using PersonalAutomationTool.Shell.Siti;
using PersonalAutomationTool.Sites.ImcFiorenza.Componenti;
using PersonalAutomationTool.Sites.ImcFiorenza.Condivisi;
using PersonalAutomationTool.Sites.ImcFiorenza.Consegne;
using PersonalAutomationTool.Sites.ImcFiorenza.Dati;
using PersonalAutomationTool.Sites.ImcFiorenza.Documenti;
using PersonalAutomationTool.Sites.ImcFiorenza.Interventi;
using PersonalAutomationTool.Sites.ImcFiorenza.Lavoro;
using PersonalAutomationTool.Sites.ImcFiorenza.Pagine;
using PersonalAutomationTool.Sites.ImcFiorenza.Posta;
using PersonalAutomationTool.Sites.ImcFiorenza.ReportInterventi;
using PersonalAutomationTool.Sites.ImcFiorenza.Rete;
using PersonalAutomationTool.Sites.ImcFiorenza.Strumenti;
using PersonalAutomationTool.Sites.ImcFiorenza.TimbroFirma;

namespace PersonalAutomationTool.Sites.ImcFiorenza
{
    /// <summary>
    /// Il modulo di IMC Fiorenza (AUDIT_SITI.md §7.3): la Panoramica con i turni, il proprio profilo, il proprio database
    /// (<c>sites\imc_fiorenza\database\imc_fiorenza.db</c>, §7.8) con la sua sezione nelle Impostazioni, e la propria pagina
    /// Sviluppo con i treni del cantiere e il loro software. La cartella di lavoro è <see cref="CartellaWork"/>, sul Desktop finché
    /// non si sposta, e <see cref="SorveglianzaWork"/> la tiene al suo posto con «Blueprints» dentro. I documenti da compilare,
    /// <see cref="FoglioLavoro"/>, <see cref="DichiarazioneConformita"/> e <see cref="NcManuale"/>, nascono dai modelli in quella cartella.
    ///
    /// <para>
    /// «Nuovo intervento» crea in «work» le cartelle LOG e DUMP di un treno e apre un <see cref="Intervento"/>: da lì in poi i dati si scrivono una
    /// volta sola, e la <see cref="CatenaIntervento"/> ne ricava documenti, archivi, invio in rete e mail «DDC &amp; Report».
    /// A fine turno il «Passaggio consegne» parte dagli stessi interventi. «Consegna materiale» propone i pezzi tolti lì (<see cref="PezziDaNc"/>) e
    /// ci segna quelli consegnati; i suoi destinatari sono per impianto.
    /// </para>
    ///
    /// <para>
    /// Gli apparati sostituiti si scelgono solo dai <see cref="CataloghiComponenti"/>, uno per famiglia di treni, dal database che il cantiere tiene su SharePoint:
    /// si riguarda all'avvio, tornando sulla finestra e aprendo le pagine che li usano.
    /// </para>
    ///
    /// <para>
    /// Un solo servizio in background, la <see cref="SincronizzazioneSharePoint"/> di treni, rubrica, destinatari e strumenti: watcher e nessun controllo
    /// periodico finché SharePoint è raggiungibile. Outlook e la rete si usano solo quando il tecnico lo chiede; nessuna connessione resta aperta
    /// fra un'operazione e l'altra. Eventi, file condivisi, snapshot, connessione e log sono soltanto suoi: non usa nulla di IMC AV Milano.
    /// </para>
    ///
    /// <para>
    /// Un oggetto per attivazione (<see cref="ISiteModule"/>): ciò che crea in <see cref="AttivaAsync"/> lo rilascia in
    /// <see cref="DisattivaAsync"/>, e tornando a Fiorenza la shell ne crea uno nuovo.
    /// </para>
    /// </summary>
    public sealed class ImcFiorenzaSiteModule : ISiteModule
    {
        /// <summary>La chiave della Panoramica di Fiorenza, la pagina d'apertura.</summary>
        public const string ChiavePanoramica = "panoramica";

        /// <summary>La pagina che crea le cartelle LOG e DUMP di un intervento.</summary>
        public const string ChiaveNuovoIntervento = "nuovo";

        /// <summary>Gli interventi cominciati, con i loro documenti e le loro mail.</summary>
        public const string ChiaveInterventi = "interventi";

        /// <summary>La mail di fine turno.</summary>
        public const string ChiaveConsegne = "consegne";

        /// <summary>La mail con cui si consegna il materiale guasto o da reintegrare.</summary>
        public const string ChiaveMateriale = "materiale";

        /// <summary>Le pagine dei documenti da compilare: ci si arriva da un intervento, o dalla ricerca.</summary>
        public const string ChiaveFoglio = "documenti.foglio";
        public const string ChiaveDdc = "documenti.ddc";
        public const string ChiaveNc = "documenti.nc";

        /// <summary>Quanti interventi si possono cercare dalla barra di ricerca: i più recenti.</summary>
        private const int InterventiCercabili = 40;

        private readonly ProfiloFiorenza _profilo = new();
        private readonly SbloccoSviluppoFiorenza _sviluppo = new();

        /// <summary>Il pallino accanto a Impostazioni, acceso se il database non è disponibile.</summary>
        private readonly PuntoStato _avvisoDatabase = new(LivelloStato.Errore, visibile: false);

        /// <summary>Come sopra, per la cartella di lavoro che non si raggiunge.</summary>
        private readonly PuntoStato _avvisoWork = new(LivelloStato.Errore, visibile: false);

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
        private readonly Func<string>? _cartellaReport;
        private readonly Func<string> _desktop;
        private readonly Func<IReadOnlyList<(string Chiave, IDocumento Documento)>> _creaDocumenti;
        private readonly Func<IPosta> _creaPosta;

        /// <summary>«Interventi» nel menu: il numero accanto è quello degli interventi aperti.</summary>
        private readonly VoceNavigazione _voceInterventi = new(TipoVoce.Voce, ChiaveInterventi, "Interventi", "\uE8FD",
            "Gli interventi cominciati: dati e documenti, Report Interventi, mail, LOG e DUMP");
        private ArchivioInterventi? _archivio;
        private InterventiViewModel? _interventi;
        private InterventiView? _vistaInterventi;
        private LogDumpViewModel? _logDump;
        private PassaggioConsegneViewModel? _consegne;
        private PassaggioConsegneView? _vistaConsegne;
        private ConsegnaMaterialeViewModel? _materiale;
        private ConsegnaMaterialeView? _vistaMateriale;
        private FonteDestinatari? _fonteDestinatari;
        private FonteDestinatariConsegna? _fonteConsegna;
        private DestinatariFiorenzaViewModel? _destinatari;
        private DestinatariConsegnaViewModel? _destinatariConsegna;
        private StrumentazioniViewModel? _strumentazioni;
        private CartellaWorkViewModel? _work;
        private CataloghiComponenti? _cataloghi;
        private CataloghiViewModel? _statoCataloghi;
        private TimbroFirmaViewModel? _timbroFirma;
        private NuovoInterventoViewModel? _nuovoIntervento;
        private NuovoInterventoView? _vistaNuovoIntervento;

        /// <summary>Le pagine dei documenti, per chiave: restano in memoria, con ciò che si è scritto, finché il cantiere è attivo.</summary>
        private readonly Dictionary<string, (DocumentoViewModel Modello, DocumentoView? Vista)> _documenti = [];

        /// <summary>Il database del cantiere, se è pronto; altrimenti il motivo è in <see cref="_impostazioni"/>.</summary>
        private DatabaseFiorenza? _database;
        private bool _disattivato;

        public ImcFiorenzaSiteModule() : this(cartellaCondivisa: null, CartellaWork.Desktop)
        {
        }

        /// <param name="cartellaCondivisa">La cartella SharePoint; null per cercarla su questo PC. I test ne indicano una loro.</param>
        /// <param name="desktop">Dove nasce «work» finché non si sceglie un altro posto. I test non usano mai il Desktop vero.</param>
        /// <param name="documenti">I documenti da compilare, per chiave della pagina; null per quelli veri.</param>
        /// <param name="posta">La posta; null per Outlook. I test non aprono mai quello vero.</param>
        /// <param name="cartellaReport">La cartella SharePoint del Report Interventi; null per cercarla su questo PC, o dentro <paramref name="cartellaCondivisa"/> se è indicata:
        /// chi prova il programma non sposta mai il report vero.</param>
        internal ImcFiorenzaSiteModule(Func<string>? cartellaCondivisa, Func<string> desktop, Func<IReadOnlyList<(string Chiave, IDocumento Documento)>>? documenti = null,
                                       Func<IPosta>? posta = null, Func<string>? cartellaReport = null)
        {
            _cartellaReport = cartellaReport ?? (cartellaCondivisa is null ? null : () => Path.Combine(cartellaCondivisa(), "Report"));
            _creaPosta = posta ?? (() => new Outlook());
            _creaDocumenti = documenti ?? (() => [(ChiaveFoglio, new FoglioLavoro()), (ChiaveDdc, new DichiarazioneConformita()), (ChiaveNc, new NcManuale())]);
            _desktop = desktop ?? throw new ArgumentNullException(nameof(desktop));
            _cartellaCondivisa = cartellaCondivisa;
            _condivisi = new StatoDatiCondivisi(() => _sincronizzazione);

            VociNavigazione =
            [
                new VoceNavigazione(TipoVoce.AzionePrincipale, ChiaveNuovoIntervento, "Nuovo intervento", "\uE710",
                    "Crea in work le cartelle LOG e DUMP e comincia un nuovo intervento (Ctrl+N)", "Ctrl N", new KeyGesture(Key.N, ModifierKeys.Control)),
                new VoceNavigazione(TipoVoce.Voce, ChiavePanoramica, "Panoramica", "\uE80A",
                    "IMC Fiorenza: LOG & DUMP, interventi aperti e turni di lavoro", spazioSopra: 9),
                new VoceNavigazione(TipoVoce.Intestazione, "intestazione.lavoro", "LAVORO QUOTIDIANO"),
                _voceInterventi,
                new VoceNavigazione(TipoVoce.Voce, ChiaveConsegne, "Passaggio consegne", "\uE8F1",
                    "La mail di fine turno, già scritta dagli interventi"),
                new VoceNavigazione(TipoVoce.Voce, ChiaveMateriale, "Consegna materiale", "\uE7B8",
                    "La mail per consegnare materiale guasto o da reintegrare"),
            ];

            VociBarraStato = [_condivisi.Treni.Voce, _condivisi.Mail.Voce, _condivisi.Strumenti.Voce];

            AvvisiImpostazioni = [_avvisoDatabase, _avvisoWork];
        }

        public SiteDescriptor Descrittore => SitoImcFiorenza.Descrittore;

        public IReadOnlyList<VoceNavigazione> VociNavigazione { get; }

        public string VoceIniziale => ChiavePanoramica;

        public IReadOnlyList<VoceBarraStato> VociBarraStato { get; }

        /// <summary>Il database del cantiere non è disponibile; la cartella di lavoro non è raggiungibile.</summary>
        public IReadOnlyList<PuntoStato> AvvisiImpostazioni { get; }

        public int ContatoreBadge => 0;

        public IProfiloSito Profilo => _profilo;

        public ISbloccoSviluppo Sviluppo => _sviluppo;

        public string? LavoroInBackground => _database is null
            ? "tenere al suo posto la cartella work"
            : "sorvegliare i dati condivisi su SharePoint e la cartella work";

        /// <summary>Nulla da aggiungere: ciò che andrebbe perso lo dice <see cref="ModificheNonSalvate"/>, che si chiede a ogni uscita.</summary>
        public string? AvvisoUscita => null;

        public string? OperazioneInCorso => _servizi?.OperazioneInCorso;

        public string SegnapostoRicerca => "Cerca una pagina o un intervento…";

        public Task AttivaAsync(ISiteHost host, CancellationToken annullamento)
        {
            ArgumentNullException.ThrowIfNull(host);
            ObjectDisposedException.ThrowIf(_disattivato, this);
            annullamento.ThrowIfCancellationRequested();

            _host = host;
            // Le anomalie di Fiorenza nella sua cartella, mai in quella di Milano (AUDIT_SITI.md §8, Z4).
            _anomalie = new RegistroAnomalie(host.CartellaSito);
            var anomalie = _anomalie;
            _profilo.Carica(host.CartellaSito, (contesto, errore) => anomalie.RegistraAnomalia(contesto, errore));
            var servizi = _servizi = new ContestoServizi(Descrittore.Nome, _ => CreaServizi(host.CartellaSito, anomalie), anomalie);
            // Nasce anche senza database: gli interventi ne hanno bisogno, i dati condivisi no.
            var bus = _bus = new EventBus();
            _work = PreparaWork(host, servizi, anomalie, out var cartella);
            var cataloghi = PreparaCataloghi(host, bus, (contesto, errore) => anomalie.RegistraAnomalia(contesto, errore));
            var documenti = _creaDocumenti();
            foreach (var (chiave, documento) in documenti)
                _documenti[chiave] = (new DocumentoViewModel(documento, cartella, _profilo, servizi.IniziaOperazione, (contesto, errore) => anomalie.RegistraAnomalia(contesto, errore), cataloghi.Di), null);
            _timbroFirma = new TimbroFirmaViewModel(_profilo, TimbroFirmaViewModel.ScegliFileDiWindows, TimbroFirmaViewModel.ConfermaDiWindows, (contesto, errore) => anomalie.RegistraAnomalia(contesto, errore));
            _impostazioni = PreparaDatabase(host.CartellaSito, _work, anomalie);
            var interventi = PreparaInterventi(host, cartella, documenti.ToDictionary(d => d.Chiave, d => d.Documento), servizi, bus, (contesto, errore) => anomalie.RegistraAnomalia(contesto, errore));
            var nuovoIntervento = _nuovoIntervento = new NuovoInterventoViewModel(cartella, _profilo, _database is { } database ? database.LeggiTreni : null,
                servizi.IniziaOperazione, (contesto, errore) => anomalie.RegistraAnomalia(contesto, errore))
            {
                Creato = (intervento, messaggio) =>
                {
                    interventi.Comincia(intervento, messaggio);
                    host.Naviga(ChiaveInterventi);
                },
                ConScansioni = scansioni => _ = interventi.AggiungiFileAsync(scansioni, ordini: true),
            };
            // Una cartella di treno creata o eliminata a mano, o «work» spostata: le pagine dicono subito che cosa esiste già.
            _work.Verificata += (_, _) =>
            {
                _ = nuovoIntervento.AggiornaAnteprimaAsync();
                _ = interventi.AggiornaStatoAsync();
            };

            // L'orologio della Panoramica (turno in corso): un aggiornamento al minuto, fermo a finestra nascosta.
            _orologio = new OrologioCornice();
            _orologio.ImpostaInVista(host.FinestraInVista);
            _panoramica = new PanoramicaFiorenzaViewModel(_orologio)
            {
                Work = _work,
                LogDump = _logDump,
                Interventi = interventi,
                ApriInterventoCommand = new RelayCommand(id => MostraIntervento(id as string)),
                NuovoInterventoCommand = new RelayCommand(_ => host.Naviga(ChiaveNuovoIntervento)),
            };

            if (_database is { } pronto)
            {
                _strumentazioni = new StrumentazioniViewModel(new ArchivioStrumenti(pronto), _condivisi, bus, (contesto, errore) => anomalie.RegistraAnomalia(contesto, errore), DialoghiStrumenti.DiWindows());
                bus.Sottoscrivi<OrigineDatiCambiata>(evento =>
                {
                    _condivisi.Applica(evento);
                    _destinatari?.Rileggi();
                    _destinatariConsegna?.Rileggi();
                    _materiale?.Aggiorna();
                });
                bus.Sottoscrivi<DatiFiorenzaModificati>(OnDatiModificati);
            }
            else
            {
                var locale = _fonteDestinatari!.Stato = _fonteConsegna!.Stato = new StatoFonte(OrigineDati.MemoriaLocale, null, "il database di IMC Fiorenza non è disponibile", []);
                _condivisi.Applica(new OrigineDatiCambiata(StatoFonte.NonDisponibile, StatoFonte.NonDisponibile, LetturaInCorso: false, locale, StatoFonte.NonDisponibile, locale));
            }

            _ = servizi.AttivaAsync(); // non lancia: un avvio non riuscito va nel log del sito
            return Task.CompletedTask;
        }

        /// <summary>
        /// La cartella di lavoro: il percorso è pronto subito, la cartella si crea fuori dal thread UI. Se non è possibile, Fiorenza
        /// parte lo stesso, il pallino accanto a Impostazioni si accende e il riquadro dice perché. Se «work» o «Blueprints»
        /// spariscono mentre il cantiere è aperto, tornano da sole.
        /// </summary>
        private CartellaWorkViewModel PreparaWork(ISiteHost host, ContestoServizi servizi, RegistroAnomalie anomalie, out CartellaWork cartella)
        {
            void Anomalia(string contesto, Exception? errore) => anomalie.RegistraAnomalia(contesto, errore);
            cartella = new CartellaWork(host.CartellaSito, _desktop, Anomalia);
            var dispatcher = host.Dispatcher;
            var sorveglianza = new SorveglianzaWork(cartella, () => dispatcher.BeginInvoke(() => _ = _work?.VerificaAsync()), Anomalia);
            var work = new CartellaWorkViewModel(cartella, servizi.IniziaOperazione, sorveglianza);
            work.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName != nameof(CartellaWorkViewModel.Stato)) return;
                string problema = work.Stato == StatoWork.SenzaBlueprints
                    ? "La cartella Blueprints dentro work non si riesce a creare"
                    : "La cartella work di IMC Fiorenza non è raggiungibile";
                _avvisoWork.Suggerimento = problema;
                _avvisoWork.Visibile = work.Problema;
                if (work.Problema) anomalie.RegistraAnomalia($"{problema} ({work.CartellaAttiva})");
            };
            _ = work.VerificaAsync();
            return work;
        }

        /// <summary>
        /// I cataloghi degli apparati: subito quelli dell'ultima volta, e in background il database su SharePoint, se è cambiato. Non dipendono da quello del cantiere.
        /// </summary>
        private CataloghiComponenti PreparaCataloghi(ISiteHost host, EventBus bus, Action<string, Exception?> anomalia)
        {
            var cataloghi = _cataloghi = new CataloghiComponenti(host.CartellaSito, _cartellaCondivisa ?? new CartellaCondivisa(host.CartellaSito, anomalia).Risolvi, bus, anomalia);
            cataloghi.Carica();
            _statoCataloghi = new CataloghiViewModel(cataloghi, DialoghiCataloghi.DiWindows());
            bus.Sottoscrivi<CataloghiCambiati>(evento =>
            {
                _statoCataloghi?.Applica(evento.Stato);
                foreach (var (modello, _) in _documenti.Values) modello.RileggiCataloghi();
                _materiale?.RileggiCataloghi();
            });
            _ = cataloghi.AggiornaAsync(); // non lancia
            return cataloghi;
        }

        /// <summary>Gli interventi e ciò che se ne ricava: documenti, archivi, invio in rete, mail. Nulla parte da solo.</summary>
        private InterventiViewModel PreparaInterventi(ISiteHost host, CartellaWork cartella, IReadOnlyDictionary<string, IDocumento> documenti, ContestoServizi servizi, EventBus bus,
                                                      Action<string, Exception?> anomalia)
        {
            var dispatcher = host.Dispatcher;
            var destinatari = _fonteDestinatari = new FonteDestinatari(host.CartellaSito, anomalia);
            var posta = _creaPosta();
            _destinatari = new DestinatariFiorenzaViewModel(destinatari, posta, ElencoDestinatariViewModel.ScegliFileDiWindows);
            var consegna = _fonteConsegna = new FonteDestinatariConsegna(host.CartellaSito, anomalia);
            _destinatariConsegna = new DestinatariConsegnaViewModel(consegna, posta, ElencoDestinatariViewModel.ScegliFileDiWindows) { Salvati = () => _materiale?.Aggiorna() };

            var connessione = new ArchivioRete(host.CartellaSito);
            var rete = new LogDumpInRete(connessione, new InvioInRete(host.CartellaSito) { Anomalia = anomalia }, (_, identita) => dispatcher.Invoke(() => ApprovaServer(identita)), anomalia);
            void Configura() => new ConnessioneReteWindow(new ConnessioneReteViewModel(connessione, rete, anomalia,
                domanda => MessageBox.Show(domanda, "LOG e DUMP in rete", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes))
            { Owner = Application.Current?.MainWindow }.ShowDialog();

            var archivio = _archivio = new ArchivioInterventi(host.CartellaSito, bus, anomalia);
            var report = new GestioneReport(_cartellaReport ?? new CartellaCondivisa(host.CartellaSito, anomalia).RisolviReport, cartella, () => DateTime.Now);
            Func<IReadOnlyList<Strumento>> strumenti = _database is { } database ? new ArchivioStrumenti(database).Leggi : () => [];
            var cataloghi = _cataloghi!;
            var catena = new CatenaIntervento(cartella, archivio, _profilo, documenti, cataloghi.Di, rete, destinatari, posta, () => DateTime.Now, anomalia);
            _logDump = new LogDumpViewModel(cartella, rete, servizi.IniziaOperazione, anomalia, (titolo, esiti) => Avvisa(host, titolo, esiti, contesto: null), DialoghiLogDump.DiWindows(Configura));
            var interventi = _interventi = new InterventiViewModel(archivio, catena, report, strumenti, cataloghi.Di, cartella, _profilo, bus, servizi.IniziaOperazione, anomalia, DialoghiInterventi.DiWindows())
            {
                NuovoCommand = new RelayCommand(_ => host.Naviga(ChiaveNuovoIntervento)),
                ConfiguraReteCommand = new RelayCommand(_ => Configura()),
                Correggi = (intervento, documento) => Correggi(host, cartella, catena, intervento, documento),
                Finito = (intervento, esiti) => Avvisa(host, intervento.Titolo, esiti, intervento.Id),
                ApertiCambiati = MostraAperti,
            };
            bus.Sottoscrivi<SalvataggioInterventi>(evento => AvvisaSalvataggio(host, evento.Problema));
            if (archivio.Problema is { } problema) AvvisaSalvataggio(host, problema);
            _consegne = new PassaggioConsegneViewModel(archivio, posta, () => DateTime.Now, servizi.IniziaOperazione, anomalia);
            _materiale = new ConsegnaMaterialeViewModel(new ArchivioConsegna(host.CartellaSito, anomalia), new PezziDaNc(archivio, cartella, _profilo), consegna, cataloghi.Di, posta, () => DateTime.Now, servizi.IniziaOperazione, anomalia, DialoghiConsegna.DiWindows());
            MostraAperti(interventi.NumeroAperti);
            return interventi;
        }

        private static void AvvisaSalvataggio(ISiteHost host, string? problema)
        {
            if (problema is null) host.Notifica("Interventi salvati", "Le modifiche rimaste in sospeso sono state salvate.", "\uE73E", TonoNotifica.Successo, avvisoDiSistema: false);
            else host.Notifica("Interventi non ancora salvati", problema, "\uE7BA", TonoNotifica.Attenzione);
        }

        private void MostraAperti(int aperti) => _voceInterventi.Badge = aperti == 0 ? null : aperti.ToString(CultureInfo.InvariantCulture);

        /// <summary>Un documento di un intervento, nella sua pagina: si salva nella cartella del treno e le correzioni restano nell'intervento.</summary>
        private void Correggi(ISiteHost host, CartellaWork cartella, CatenaIntervento catena, Intervento intervento, DocumentoPrevisto documento)
        {
            if (!_documenti.TryGetValue(documento.Pagina, out var pagina)) return;
            _ = pagina.Modello.CollegaAsync(new CollegamentoDocumento(
                $"{documento.Nome} · {string.Join(" e ", intervento.Lavori.Select(l => $"SR{l.Ticket}"))}", documento.Dati, DocumentiIntervento.Correzioni(intervento, documento),
                Path.Combine(cartella.Percorso, documento.File[0]),
                Firmato: () => DocumentiIntervento.Stato(_archivio?.Trova(intervento.Id) ?? intervento, documento, cartella.Percorso, string.Empty) is StatoDocumento.Firmato or StatoDocumento.FirmatoSuperato,
                Salva: (generato, correzioni) => catena.Salva(intervento.Id, documento, generato, improntaDati: null, correzioni),
                Torna: () => MostraIntervento(intervento.Id))
            {
                Proprio = () => DocumentiIntervento.Suo(_archivio?.Trova(intervento.Id) ?? intervento, _profilo),
                DatiDiAdesso = () => _archivio?.Trova(intervento.Id) is { } adesso ? DocumentiIntervento.Previsti(adesso, _profilo).FirstOrDefault(d => d.Chiave == documento.Chiave)?.Dati : null,
            });
            host.Naviga(documento.Pagina);
        }

        /// <summary>La scheda «Report Interventi» dell'intervento a video.</summary>
        private void MostraReport()
        {
            if (_interventi is { } interventi) interventi.Scheda = SchedaIntervento.Report;
            _host?.Naviga(ChiaveInterventi);
        }

        private void MostraIntervento(string? id)
        {
            if (id is not null) _interventi?.Scegli(id);
            _host?.Naviga(ChiaveInterventi);
        }

        /// <summary>Un server che si presenta per la prima volta, o con un'altra identità. Senza una risposta, no.</summary>
        private static bool ApprovaServer(IdentitaServer identita) => MessageBox.Show(
            (identita.Cambiata
                ? "Il server NON si presenta con l'identità già approvata. Può averla cambiata chi lo gestisce, ma può anche essere un altro computer che si finge il server.\n\n" +
                  $"Prima: {identita.Approvata}\nAdesso: {identita.Impronta}\n\nContinua solo se chi gestisce il server ti conferma il cambio. Fidarsi della nuova identità?"
                : $"È la prima connessione a questo server.\n\n{identita.Tipo}:\n{identita.Impronta}\n\nSe puoi, confronta l'impronta con chi gestisce il server. Fidarsi e continuare?"),
            "LOG e DUMP in rete", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;

        /// <summary>Un lavoro lungo è finito. Con la finestra davanti basta la campanella.</summary>
        private static void Avvisa(ISiteHost host, string titolo, IReadOnlyList<VoceEsito> esiti, string? contesto)
        {
            if (esiti.Count == 0) return;
            var peggiore = esiti.Max(e => e.Tono);
            string testo = string.Join(" · ", esiti.OrderByDescending(e => e.Tono).Select(e => e.Testo).Take(3));
            host.Notifica(titolo, testo, peggiore == TonoEsito.Fatto ? "\uE73E" : "\uE7BA", peggiore == TonoEsito.Fatto ? TonoNotifica.Successo : TonoNotifica.Attenzione, contesto,
                avvisoDiSistema: Application.Current?.MainWindow is not { IsActive: true });
        }

        /// <summary>
        /// La sincronizzazione parte in background: la finestra mostra subito Fiorenza con i dati locali, SharePoint arriva un
        /// istante dopo. Un database che non si apre non ne ha bisogno: non saprebbe dove scrivere.
        /// </summary>
        private IReadOnlyList<IServizioSito> CreaServizi(string cartellaSito, RegistroAnomalie anomalie)
        {
            if (_database is not { } database || _bus is not { } bus) return [];
            return
            [
                new ServizioSito("dati condivisi da SharePoint",
                    avvia: (_, _) =>
                    {
                        var sincronizzazione = SincronizzazioneSharePoint.Crea(bus, cartellaSito, database, anomalie, _cartellaCondivisa, _fonteDestinatari, _fonteConsegna);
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
            ];
        }

        public async Task DisattivaAsync()
        {
            if (_disattivato) return;
            _disattivato = true;

            // Un passo che non riesce non ferma gli altri: per ultimo c'è da scrivere su disco ciò che manca degli interventi.
            var anomalie = _anomalie;
            async Task Passo(string nome, Func<Task> lavoro)
            {
                try { await lavoro(); }
                catch (Exception ex) { anomalie?.RegistraAnomalia($"IMC Fiorenza, chiusura del cantiere: {nome}", ex); }
            }

            // Prima i servizi (watcher, timer, letture in corso) e il bus: da qui in poi nessun evento raggiunge più le pagine,
            // e l'altro cantiere parte a mani libere.
            if (_servizi is { } servizi) await Passo("servizi", servizi.SospendiAsync);
            _servizi = null;
            if (_interventi is { } interventi) await Passo("interventi", interventi.FermaAsync);
            if (_logDump is { } logDump) await Passo("LOG e DUMP", logDump.FermaAsync);
            if (_vistaInterventi is not null) _vistaInterventi.DataContext = null;
            _vistaInterventi = null;
            if (_vistaConsegne is not null) _vistaConsegne.DataContext = null;
            _vistaConsegne = null;
            _consegne = null;
            _materiale?.Conserva();
            if (_vistaMateriale is not null) _vistaMateriale.DataContext = null;
            _vistaMateriale = null;
            _materiale = null;
            // Un modello in apertura si interrompe, e con lui l'Excel che lo sta leggendo.
            foreach (var (modello, vista) in _documenti.Values)
            {
                await Passo("documenti", modello.FermaAsync);
                if (vista is not null) vista.DataContext = null;
            }
            _documenti.Clear();
            _timbroFirma?.Ferma();
            _timbroFirma = null;
            if (_nuovoIntervento is { } nuovoIntervento) await Passo("nuovo intervento", nuovoIntervento.FermaAsync);
            if (_vistaNuovoIntervento is not null) _vistaNuovoIntervento.DataContext = null;
            _vistaNuovoIntervento = null;
            _nuovoIntervento = null;
            if (_work is { } work) await Passo("cartella work", work.FermaAsync);
            if (_cataloghi is { } cataloghi) await Passo("cataloghi dei componenti", cataloghi.FermaAsync);
            // Per ultimo fra chi scrive: ciò che manca va su disco adesso.
            if (_archivio is { } archivio) await Passo("archivio degli interventi", archivio.FermaAsync);
            _bus?.Chiudi();
            _bus = null;
            _interventi = null;
            _logDump = null;
            _archivio = null;
            _destinatari = null;
            _destinatariConsegna = null;
            _strumentazioni?.Ferma();
            _strumentazioni = null;
            _fonteDestinatari = null;
            _fonteConsegna = null;
            _voceInterventi.Badge = null;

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
            _work = null;
            _cataloghi = null;
            _statoCataloghi = null;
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
            if (_documenti.TryGetValue(chiave, out var documento))
            {
                var vista = documento.Vista ?? new DocumentoView { DataContext = documento.Modello };
                _documenti[chiave] = (documento.Modello, vista);
                return new PaginaSito(vista, documento.Modello.Titolo, VoceEvidenziata: ChiaveInterventi);
            }
            if (chiave == ChiaveNuovoIntervento && _nuovoIntervento is not null)
            {
                _vistaNuovoIntervento ??= new NuovoInterventoView { DataContext = _nuovoIntervento };
                // Nessuna voce evidenziata: è l'azione principale, non una sezione.
                return new PaginaSito(_vistaNuovoIntervento, "Nuovo intervento");
            }
            if (chiave == ChiaveInterventi && _interventi is not null)
            {
                _vistaInterventi ??= new InterventiView { DataContext = _interventi };
                return new PaginaSito(_vistaInterventi, "Interventi", VoceEvidenziata: ChiaveInterventi);
            }
            if (chiave == ChiaveConsegne && _consegne is not null)
            {
                _vistaConsegne ??= new PassaggioConsegneView { DataContext = _consegne };
                return new PaginaSito(_vistaConsegne, "Passaggio consegne", VoceEvidenziata: ChiaveConsegne);
            }
            if (chiave == ChiaveMateriale && _materiale is not null)
            {
                _vistaMateriale ??= new ConsegnaMaterialeView { DataContext = _materiale };
                return new PaginaSito(_vistaMateriale, "Consegna materiale", VoceEvidenziata: ChiaveMateriale);
            }
            if (chiave != ChiavePanoramica || _panoramica is null) return null;

            _vistaPanoramica ??= new PanoramicaFiorenzaView { DataContext = _panoramica };
            return new PaginaSito(_vistaPanoramica, "Panoramica", VoceEvidenziata: ChiavePanoramica);
        }

        public void PaginaMostrata(string chiave)
        {
            // Il modello si apre solo quando serve: la prima volta che la sua pagina è a video.
            if (_documenti.TryGetValue(chiave, out var documento)) _ = documento.Modello.MostrataAsync();
            if (chiave is ChiaveInterventi or ChiavePanoramica) _ = _interventi?.AggiornaStatoAsync();
            if (chiave is ChiaveInterventi or ChiaveMateriale || _documenti.ContainsKey(chiave)) _ = _cataloghi?.AggiornaAsync();
            if (chiave == ChiaveConsegne) _consegne?.Aggiorna();
            if (chiave == ChiaveMateriale) _materiale?.Aggiorna();
            // I treni possono essere cambiati anche da un altro programma, e le cartelle in «work» a mano.
            if (chiave == ChiaveNuovoIntervento && _nuovoIntervento is { } nuovoIntervento)
            {
                _ = nuovoIntervento.RileggiTreniAsync();
                _ = nuovoIntervento.AggiornaAnteprimaAsync();
            }
        }

        public FrameworkElement CreaPaginaSviluppo()
        {
            ObjectDisposedException.ThrowIf(_disattivato, this);
            if (_vistaSviluppo is not null) return _vistaSviluppo;

            _vistaSviluppo = new SviluppoFiorenzaView { DataContext = _sviluppo };
            _vistaSviluppo.MostraOrigine(_condivisi);
            _vistaSviluppo.Destinatari.Mostra(_destinatari, _destinatariConsegna);
            _vistaSviluppo.Strumentazioni.DataContext = _strumentazioni;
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

        /// <summary>
        /// Righe cambiate in Sviluppo o arrivate da SharePoint: «Nuovo intervento» rilegge i treni, e per quelle di SharePoint anche le
        /// altre pagine aperte mostrano i dati nuovi, senza riavvio.
        /// </summary>
        private void OnDatiModificati(DatiFiorenzaModificati evento)
        {
            if (evento.Tabella == ArchivioStrumenti.Tabella)
            {
                if (evento.DaSharePoint) _strumentazioni?.Rileggi();
                _interventi?.RileggiStrumenti();
                return;
            }
            _ = _nuovoIntervento?.RileggiTreniAsync();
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
            _ = _cataloghi?.AggiornaAsync();
            return _vistaImpostazioni ??= new ImpostazioniFiorenzaView { DataContext = _impostazioni };
        }

        public string? ModificheNonSalvate()
        {
            string[] modifiche = [.. new[]
            {
                _vistaSviluppo?.ModificheNonSalvate(), _strumentazioni is { Modificato: true } ? "uno strumento non salvato in Sviluppo › Strumentazioni" : null, _destinatari is { Modificati: true } || _destinatariConsegna is { Modificati: true } ? "modifiche non salvate in Sviluppo › Destinatari mail" : null, DocumentiNonSalvati(),
                _consegne is { DaPreparare: true } ? "un passaggio consegne scritto e non ancora aperto in Outlook" : null,
                _archivio is { ModificheARischio: true } ? "modifiche agli interventi che non si riescono a salvare" : null,
                _materiale is { NonSalvata: true } ? "una consegna materiale che non si riesce a salvare" : null,
            }.OfType<string>()];
            return modifiche.Length == 0 ? null : string.Join(" e ", modifiche);
        }

        /// <summary>I documenti compilati e non ancora salvati, es. «dati non salvati nel documento «Foglio di lavoro»»; null se nessuno.</summary>
        private string? DocumentiNonSalvati()
        {
            string[] documenti = [.. _documenti.Values.Select(d => d.Modello.ModificheNonSalvate).OfType<string>()];
            return documenti.Length == 0 ? null : string.Join(" e ", documenti);
        }

        /// <summary>Il contesto è l'id dell'intervento di cui parla la notifica; senza, si torna solo sul cantiere, ed è già fatto.</summary>
        public void GestisciClicNotifica(object? contesto)
        {
            if (contesto is string id) MostraIntervento(id);
        }

        public IEnumerable<VoceRicerca> VociRicerca()
        {
            const string VaiA = "VAI A", Azioni = "AZIONI", Lavori = "INTERVENTI";
            var host = _host;
            if (host is null) yield break;

            yield return new VoceRicerca(VaiA, "Panoramica", "\uE80F", () => host.Naviga(ChiavePanoramica));
            yield return new VoceRicerca(VaiA, "Interventi", "\uE8FD", () => MostraIntervento(null), "Documenti, report, mail, ZIP e rete");
            yield return new VoceRicerca(VaiA, "Passaggio consegne", "\uE8F1", () => host.Naviga(ChiaveConsegne), "La mail di fine turno");
            yield return new VoceRicerca(VaiA, "Consegna materiale", "\uE7B8", () => host.Naviga(ChiaveMateriale), "La mail per materiale guasto o da reintegrare");
            yield return new VoceRicerca(VaiA, "Report Interventi", "\uE9F9", MostraReport, "Sposta, scrivi, riporta");
            yield return new VoceRicerca(VaiA, "Foglio di lavoro", "\uE9F9", () => host.Naviga(ChiaveFoglio), "Compila e genera il PDF");
            yield return new VoceRicerca(VaiA, "Dichiarazione di conformità (DDC)", "\uE73A", () => host.Naviga(ChiaveDdc), "Compila e genera il PDF");
            yield return new VoceRicerca(VaiA, "NC manuale (rapporto di non conformità)", "\uE7BA", () => host.Naviga(ChiaveNc), "Compila e genera il PDF");
            yield return new VoceRicerca(VaiA, "Impostazioni", "\uE713", () => host.Naviga(ChiaviShell.Impostazioni));
            yield return new VoceRicerca(VaiA, "LOG & DUMP (cartella work): cambia posizione", "\uE8B7", () => host.Naviga(ChiavePanoramica));
            yield return new VoceRicerca(VaiA, "Sviluppo (protetto)", "\uE72E", () => host.Naviga(ChiaviShell.Sviluppo));

            yield return new VoceRicerca(Azioni, "Nuovo intervento – crea cartelle LOG e DUMP", "\uE8F4", () => host.Naviga(ChiaveNuovoIntervento), Scorciatoia: "Ctrl N");

            foreach (var intervento in _archivio?.Tutti.Take(InterventiCercabili) ?? [])
                yield return new VoceRicerca(Lavori, $"{intervento.Titolo} · {string.Join(" e ", intervento.Lavori.Select(l => $"SR{l.Ticket}"))}", "\uE8FD", () => MostraIntervento(intervento.Id),
                    $"{intervento.Giorno.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)} · {FaseIntervento.Di(intervento).Testo}");
        }

        public void VisibilitaCambiata(bool inVista)
        {
            _orologio?.ImpostaInVista(inVista);
            if (inVista) _ = _cataloghi?.AggiornaAsync();
            if (!inVista) return;
            _condivisi.Rinfresca();
            _sincronizzazione?.Ricontrolla();
            _materiale?.Aggiorna(); // può essere passata la mezzanotte
            _ = _work?.VerificaAsync();
        }

        /// <summary>
        /// Crea il database se manca e ne porta lo schema all'ultima versione. Se non riesce, Fiorenza parte lo stesso: la
        /// sezione delle Impostazioni dice perché, il pallino accanto a Impostazioni si accende e il dettaglio va nel log di
        /// Fiorenza (<c>logs\anomalie.log</c>). Il file non viene mai cancellato né ricreato al posto di uno illeggibile.
        /// </summary>
        private ImpostazioniFiorenzaViewModel PreparaDatabase(string cartellaSito, CartellaWorkViewModel work, RegistroAnomalie anomalie)
        {
            void Anomalia(string contesto, Exception? causa) => anomalie.RegistraAnomalia(contesto, causa);
            var database = new DatabaseFiorenza(cartellaSito);
            try
            {
                database.Prepara();
                var stato = database.LeggiStato();
                _avvisoDatabase.Visibile = false;
                _database = database;
                return new ImpostazioniFiorenzaViewModel(cartellaSito, database.Percorso, stato, errore: null) { Condivisi = _condivisi, Work = work, Cataloghi = _statoCataloghi, TimbroFirma = _timbroFirma, Anomalia = Anomalia };
            }
            catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                string? dettagli = anomalie.RegistraAnomalia($"IMC Fiorenza: database del cantiere non disponibile ({database.Percorso})", ex);
                string errore = ex is InvalidOperationException
                    ? ex.Message
                    : $"Il database non è disponibile: {ex.Message}" + (dettagli is null ? string.Empty : $" I dettagli sono in {dettagli}.");
                _avvisoDatabase.Suggerimento = "Il database di IMC Fiorenza non è disponibile: il motivo è nelle Impostazioni";
                _avvisoDatabase.Visibile = true;
                return new ImpostazioniFiorenzaViewModel(cartellaSito, database.Percorso, stato: null, errore) { Condivisi = _condivisi, Work = work, Cataloghi = _statoCataloghi, TimbroFirma = _timbroFirma, Anomalia = Anomalia };
            }
        }
    }
}
