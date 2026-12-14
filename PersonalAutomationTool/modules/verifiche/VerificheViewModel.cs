using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using ClosedXML.Excel;
using Microsoft.Win32;
using PersonalAutomationTool.Core;
using PersonalAutomationTool.Core.Eventi;
using PersonalAutomationTool.Core.Profilo;
using PersonalAutomationTool.Core.RealtimeImc;

namespace PersonalAutomationTool.Modules.Verifiche
{
    /// <summary>
    /// Stato del modulo VERIFICHE e sua sincronizzazione in tempo reale con i file Excel sorgente
    /// (§6.1-quadragies-novies di PROJECT_MEMORY.md).
    ///
    /// <para>
    /// <b>Un'istanza sola, viva dall'avvio dell'applicazione</b> (<see cref="Corrente"/>), non più creata
    /// dalla vista: il monitoraggio deve funzionare anche se la scheda VERIFICHE non è mai stata aperta, o
    /// mentre l'applicazione è nascosta nell'area di notifica — è proprio lì che una notifica serve.
    /// </para>
    ///
    /// <para>
    /// <b>Il percorso di un aggiornamento.</b>
    /// <list type="number">
    /// <item>Un <see cref="FileSystemWatcher"/> su ogni cartella letta segnala creazioni, modifiche,
    /// rinomine e cancellazioni di file <c>*Verifiche*.xlsx</c> (i file di lock <c>~$</c> e i temporanei di
    /// Excel sono scartati). Nessun controllo periodico (§6.1-quinquagies): gli eventi che un watcher può
    /// perdere — buffer esaurito, standby, cartella comparsa dopo l'avvio, radice spostata — hanno ciascuno
    /// il proprio segnale (errore del watcher, ripresa dallo standby, watcher sulla radice, modifica di
    /// <c>paths_config.json</c>).</item>
    /// <item>Un <see cref="Debouncer"/> raccoglie la raffica di eventi di un salvataggio in una sola
    /// ricarica, 500 ms dopo l'ultimo.</item>
    /// <item>La ricarica legge i file fuori dal thread UI, senza mai bloccarli per gli altri
    /// (<see cref="LetturaFileCondivisa"/>: copia in memoria, handle chiuso subito, riprova con backoff).
    /// Le ricariche sono serializzate: una sola alla volta.</item>
    /// <item>Sul thread UI, <see cref="VerificheDiff"/> confronta la lettura con quanto è a video e la
    /// applica senza svuotare le tabelle. Una lettura non attendibile non viene applicata.</item>
    /// <item>Se ci sono variazioni reali: righe nuove in verde, rimosse come barra rossa
    /// (<see cref="EvidenziazioniDisponibili"/>, gestito dalla vista). In ogni caso
    /// <see cref="VerificheAggiornate"/> sul bus: <c>App</c> ne fa la notifica di sistema, PASSAGGIO
    /// CONSEGNE segnala che ci sono verifiche nuove.</item>
    /// </list>
    /// </para>
    /// </summary>
    public class VerificheViewModel : ViewModelBase
    {
        /// <summary>
        /// Cartelle lette per ogni flotta, relative a "Hitachi Group" (il primo segmento viene sostituito
        /// dalla radice trovata da <see cref="HitachiPathResolver"/>, §6.1-quadragies-ter). Unica fonte per
        /// lettura, watcher e controllo di sicurezza: fino alla 2.0.7 i watcher coprivano solo tre di
        /// queste cartelle, e una modifica in ETR1000FH, ETR1000IF o "Interventi ETR700" arrivava solo con
        /// il controllo periodico.
        /// </summary>
        private static readonly (string Flotta, string[] Cartelle)[] CartellePerFlotta =
        [
            ("500", [
                @"Hitachi Group\SSB_SST - Interventi ETR500\Censimento ETR500\Verifiche ETR500",
                @"Hitachi Group\SSB_SST - Interventi ETR500"]),
            ("700", [
                @"Hitachi Group\SSB_SST - INTERVENTI ETR700 ELO BL3",
                @"Hitachi Group\SSB_SST - Interventi ETR700"]),
            ("1000", [
                @"Hitachi Group\SSB_SST - Interventi ETR1000",
                @"Hitachi Group\SSB_SST - Interventi ETR1000FH",
                @"Hitachi Group\SSB_SST - Interventi ETR1000 FH",
                @"Hitachi Group\SSB_SST - Interventi ETR1000IF"]),
        ];

        /// <summary>Silenzio richiesto dopo l'ultimo evento del file system prima di ricaricare.</summary>
        private static readonly TimeSpan RitardoDebounce = TimeSpan.FromMilliseconds(500);

        /// <summary>File di configurazione che può spostare la radice "Hitachi Group" (override manuale).</summary>
        private const string ConfigurazioneRadice = "paths_config.json";

        /// <summary>Attesa prima della lettura che conferma (o smentisce) la scomparsa di tutti i file di una flotta.</summary>
        private static readonly TimeSpan RitardoConferma = TimeSpan.FromSeconds(3);

        /// <summary>
        /// Dopo una "Verifica Eseguita" la ricarica scatenata dal watcher sulla nostra stessa scrittura
        /// arriva con il debounce: per questo intervallo non diventa una notifica. La riga archiviata
        /// diventa comunque barra rossa a video.
        /// </summary>
        private static readonly TimeSpan SilenzioDopoArchiviazione = TimeSpan.FromSeconds(5);

        /// <summary>Durata di un'evidenziazione (verde o barra rossa) una volta che l'utente la può vedere.</summary>
        internal static readonly TimeSpan DurataEvidenziazione = TimeSpan.FromSeconds(6);

        /// <summary>64 KB, il massimo di Windows: una raffica oltre il buffer viene persa (resta il controllo periodico).</summary>
        private const int DimensioneBufferWatcher = 64 * 1024;

        public static VerificheViewModel? Instance { get; private set; }

        /// <summary>
        /// L'istanza del modulo, creata alla prima richiesta. Da chiamare sul thread UI: <c>App</c> lo fa
        /// all'avvio, la vista quando viene costruita.
        /// </summary>
        public static VerificheViewModel Corrente => Instance ?? new VerificheViewModel();

        /// <summary>Dove pubblicare <see cref="VerificheAggiornate"/> e da dove ricevere gli eventi degli altri moduli.</summary>
        private readonly EventBus _bus = EventBus.Predefinito;

        /// <summary>Sottoscrizioni al bus: per la vita dell'applicazione, rilasciate da <see cref="FermaMonitoraggio"/>.</summary>
        private readonly List<IDisposable> _sottoscrizioni = [];

        /// <summary>
        /// Ci sono righe da evidenziare: la vista le prende con <see cref="PrendiEvidenziazioniInSospeso"/>
        /// quando l'utente può vederle. Sollevato sul thread UI.
        /// </summary>
        public event EventHandler? EvidenziazioniDisponibili;

        public ObservableCollection<VerificheModel> VerificheList500 { get; } = [];
        public ObservableCollection<VerificheModel> VerificheList700 { get; } = [];
        public ObservableCollection<VerificheModel> VerificheList1000 { get; } = [];

        /// <summary>Stato del confronto di una flotta. Solo thread UI.</summary>
        private sealed class StatoFlotta
        {
            public bool BaseAcquisita;
            public IReadOnlyList<string> FileSorgente = [];
            public int LettureSenzaFile;
        }

        private readonly Dictionary<string, StatoFlotta> _statoFlotte;

        /// <summary>
        /// Ultimo elenco applicato per flotta, senza barre rosse: è ciò che vedono gli altri moduli
        /// (<see cref="GetVerificheForFleetStatic"/>). Un array per flotta, sostituito per intero: leggibile
        /// da qualunque thread senza toccare le collezioni legate alla UI.
        /// </summary>
        private readonly ConcurrentDictionary<string, VerificheModel[]> _istantanee = new();

        /// <summary>Righe evidenziate che l'utente non ha ancora potuto vedere. Solo thread UI.</summary>
        private readonly List<VerificheModel> _evidenziazioniInSospeso = [];

        private readonly object _lockWatcher = new();
        private readonly Dictionary<string, FileSystemWatcher> _watchers = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Watcher non ricorsivo sulla radice "Hitachi Group", solo per i nomi di cartella: una cartella di
        /// flotta comparsa dopo l'avvio (OneDrive che finisce di sincronizzare) viene presa in carico senza
        /// alcuna scansione periodica.
        /// </summary>
        private FileSystemWatcher? _watcherRadice;

        private readonly Debouncer _debouncer;
        private readonly SemaphoreSlim _unaRicaricaAllaVolta = new(1, 1);

        private int _archiviazioniInCorso;
        private DateTime _notificheSilenziateFinoA = DateTime.MinValue;
        private volatile bool _fermato;

        private bool _isBusy;
        /// <summary>Vero durante l'archiviazione di una verifica: la vista mostra l'overlay di attesa.</summary>
        public bool IsBusy
        {
            get => _isBusy;
            set => SetProperty(ref _isBusy, value);
        }

        private string _statoOperazione = string.Empty;
        public string StatoOperazione
        {
            get => _statoOperazione;
            set => SetProperty(ref _statoOperazione, value);
        }

        /// <summary>L'ultimo tabulato REALTIME IMC ricevuto. Solo thread UI.</summary>
        private TabulatoRealtimeImc? _tabulato;

        /// <summary>Ingressi già segnalati con una notifica in questa sessione. Solo thread UI.</summary>
        private readonly HashSet<string> _ingressiSegnalati = new(StringComparer.Ordinal);

        private string _descrizioneTabulato = string.Empty;
        /// <summary>Di quando è il tabulato confrontato con le verifiche (riga sopra il riassunto).</summary>
        public string DescrizioneTabulato
        {
            get => _descrizioneTabulato;
            private set => SetProperty(ref _descrizioneTabulato, value);
        }

        private bool _tabulatoNonDiOggi;
        /// <summary>Il tabulato non è di oggi: la riga sopra il riassunto lo segnala.</summary>
        public bool TabulatoNonDiOggi
        {
            get => _tabulatoNonDiOggi;
            private set => SetProperty(ref _tabulatoNonDiOggi, value);
        }

        /// <summary>Quanto resta a video l'avviso di "Cancella Realtime" riuscito.</summary>
        private static readonly TimeSpan DurataAvviso = TimeSpan.FromSeconds(4);

        /// <summary>"Cancella Realtime" in corso: il pulsante resta spento. Solo thread UI.</summary>
        private bool _cancellazioneRealtimeInCorso;

        /// <summary>"Aggiorna Realtime" in corso: i due pulsanti del Realtime restano spenti. Solo thread UI.</summary>
        private bool _aggiornamentoRealtimeInCorso;

        /// <summary>Numero dell'ultimo avviso mostrato: un avviso più recente non viene nascosto dal timer di uno vecchio. Solo thread UI.</summary>
        private int _numeroAvviso;

        private string? _avviso;
        /// <summary>Avviso breve in fondo alla vista (es. l'esito di "Cancella Realtime"); <see langword="null"/> se nascosto.</summary>
        public string? Avviso
        {
            get => _avviso;
            private set => SetProperty(ref _avviso, value);
        }

        /// <summary>
        /// "Verifica Eseguita": archivia la riga nel foglio storico, la toglie dal foglio principale
        /// e rinomina il file. Il parametro è la <see cref="VerificheModel"/> della riga.
        /// </summary>
        public System.Windows.Input.ICommand VerificaEseguitaCommand { get; }

        /// <summary>
        /// "Cancella Realtime" (in alto a sinistra): dopo una conferma elimina da LOG &amp; DUMP il PDF del tabulato
        /// REALTIME IMC e il suo registro delle letture, e svuota la colonna TABULATO.
        /// </summary>
        public System.Windows.Input.ICommand CancellaRealtimeCommand { get; }

        /// <summary>
        /// "Aggiorna Realtime" (accanto a "Cancella Realtime"): cerca subito in Outlook l'ultimo REALTIME IMC AV Milano.pdf
        /// e, se è nuovo o manca, lo mette in LOG &amp; DUMP (<see cref="ScaricatoreRealtimeImc"/>). Lo stesso controllo
        /// avviene da solo ogni 30 minuti.
        /// </summary>
        public System.Windows.Input.ICommand AggiornaRealtimeCommand { get; }

        public VerificheViewModel()
        {
            Instance = this;
            _statoFlotte = CartellePerFlotta.ToDictionary(c => c.Flotta, _ => new StatoFlotta());

            VerificaEseguitaCommand = new RelayCommand(
                async param =>
                {
                    // La lambda è di fatto un async void: senza questo try, un errore fuori dal blocco di
                    // archiviazione (verifiche_paths.json illeggibile, dialog, ricaricamento) arrivava al
                    // dispatcher e chiudeva l'applicazione.
                    try
                    {
                        await EseguiVerificaEseguitaAsync(param as VerificheModel);
                    }
                    catch (Exception ex)
                    {
                        IsBusy = false;
                        StatoOperazione = string.Empty;
                        MessageBox.Show($"Errore imprevisto durante \"Verifica Eseguita\":\n{ex.Message}",
                            "Verifica Eseguita", MessageBoxButton.OK, MessageBoxImage.Error);
                    }
                },
                _ => !IsBusy);

            CancellaRealtimeCommand = new RelayCommand(
                async _ =>
                {
                    // Come sopra: è un async void, un errore imprevisto non deve arrivare al dispatcher.
                    try
                    {
                        await CancellaRealtimeAsync();
                    }
                    catch (Exception ex)
                    {
                        CrashReporter.RegistraAnomalia("VERIFICHE: Cancella Realtime non riuscito", ex);
                        MessageBox.Show($"Errore imprevisto durante \"Cancella Realtime\":\n{ex.Message}",
                            "Cancella Realtime", MessageBoxButton.OK, MessageBoxImage.Error);
                    }
                },
                _ => !_cancellazioneRealtimeInCorso && !_aggiornamentoRealtimeInCorso);

            AggiornaRealtimeCommand = new RelayCommand(
                async _ =>
                {
                    // Come sopra: è un async void, un errore imprevisto non deve arrivare al dispatcher.
                    try
                    {
                        await AggiornaRealtimeAsync();
                    }
                    catch (Exception ex)
                    {
                        CrashReporter.RegistraAnomalia("VERIFICHE: Aggiorna Realtime non riuscito", ex);
                        MessageBox.Show($"Errore imprevisto durante \"Aggiorna Realtime\":\n{ex.Message}",
                            "Aggiorna Realtime", MessageBoxButton.OK, MessageBoxImage.Error);
                    }
                },
                _ => !_cancellazioneRealtimeInCorso && !_aggiornamentoRealtimeInCorso);

            _debouncer = new Debouncer(RitardoDebounce, () => _ = RicaricaSenzaEccezioniAsync(),
                ex => CrashReporter.RegistraAnomalia("VERIFICHE: ricarica dopo una modifica dei file non avviata", ex));

            _ = RicaricaSenzaEccezioniAsync();

            // Directory.Exists e la risoluzione della radice Hitachi toccano cartelle OneDrive: mai sul
            // thread UI, tanto meno all'avvio (§3, vincolo 1).
            _ = Task.Run(AssicuraWatchers);

            // Al posto del controllo periodico ogni 60 s (§6.1-quinquagies), un segnale per ciascuna delle
            // situazioni in cui un watcher può non bastare.
            _sottoscrizioni.Add(_bus.Sottoscrivi<FlotteAggiornate>(
                // Il treno mostrato per ETR1000 viene dal database: va riletto. Il confronto non lo
                // considera una variazione (la chiave usa il valore del foglio): nessuna notifica.
                evento => { _ = RicaricaSenzaEccezioniAsync(); }, Consegna.Immediata));
            _sottoscrizioni.Add(_bus.Sottoscrivi<ConfigurazioneModificata>(evento =>
            {
                if (evento.NomeFile.Equals(ConfigurazioneRadice, StringComparison.OrdinalIgnoreCase)) Riconfigura();
            }, Consegna.Immediata));
            _sottoscrizioni.Add(_bus.Sottoscrivi<VisibilitaApplicazioneCambiata>(evento =>
            {
                // L'utente torna all'applicazione: verifica (senza scansioni) che non manchi un watcher, e se
                // nel frattempo è cambiato il giorno lo dice la riga del tabulato.
                if (!evento.InVista) return;
                _ = Task.Run(AssicuraWatchers);
                AggiornaDescrizioneTabulato();
            }));

            // Tabulato REALTIME IMC (§6.1-quinquagies-octies): prima la sottoscrizione, poi l'ultimo già letto, così
            // un tabulato pubblicato nel frattempo non va perso (lo stesso ricevuto due volte viene ignorato).
            // Il costruttore gira sul thread UI.
            _sottoscrizioni.Add(_bus.Sottoscrivi<TabulatoRealtimeImcAggiornato>(evento => ApplicaTabulato(evento.Tabulato)));
            _sottoscrizioni.Add(_bus.Sottoscrivi<TabulatoRealtimeImcCancellato>(_ => TogliTabulato()));
            if (StatoRealtimeImc.Predefinito.Ultimo is { } ultimo) ApplicaTabulato(ultimo);
            else AggiornaDescrizioneTabulato();

            SystemEvents.PowerModeChanged += OnPowerModeChanged;
        }

        // ------------------------------------------------------------------------------------------
        // Confronto con il tabulato REALTIME IMC
        // ------------------------------------------------------------------------------------------

        /// <summary>
        /// Un nuovo tabulato: aggiorna la colonna TABULATO di ogni verifica e, se rispetto al precedente un treno
        /// con verifiche aperte è entrato in cantiere, lo annuncia sul bus (<c>App</c> ne fa la notifica). Il
        /// primo tabulato fa solo da riferimento: i treni entrati prima non diventano avvisi. Thread UI.
        /// </summary>
        private void ApplicaTabulato(TabulatoRealtimeImc nuovo)
        {
            if (_fermato) return;

            var precedente = _tabulato;
            if (precedente is not null && string.Equals(precedente.Impronta, nuovo.Impronta, StringComparison.Ordinal)) return;

            _tabulato = nuovo;
            AggiornaPresenze();
            AggiornaDescrizioneTabulato();
            if (precedente is null) return;

            var ingressi = ConfrontoTabulatoVerifiche.IngressiDaSegnalare(precedente, nuovo, TutteLeVerifiche.Where(v => !v.IsRimossa))
                .Where(i => _ingressiSegnalati.Add(i.Chiave))
                .ToList();
            if (ingressi.Count > 0) _bus.Pubblica(new TreniConVerificheEntrati(ingressi));
        }

        /// <summary>
        /// Il tabulato è stato cancellato ("Cancella Realtime"): colonna TABULATO vuota, etichette del riassunto tolte,
        /// la riga in cima spiega come riempirla di nuovo. Il prossimo tabulato riparte da riferimento, come il primo
        /// della sessione: niente avvisi di ingresso confrontandolo con quello cancellato. Gli ingressi già segnalati
        /// restano ricordati, così lo stesso ingresso non viene annunciato due volte. Thread UI.
        /// </summary>
        private void TogliTabulato()
        {
            if (_fermato) return;

            _tabulato = null;
            AggiornaPresenze();
            AggiornaDescrizioneTabulato();
        }

        /// <summary>
        /// "Cancella Realtime": conferma, eliminazione fuori dal thread UI (<see cref="MonitorRealtimeImc.CancellaTabulatoAsync"/>),
        /// poi un avviso che sparisce da solo se è andata bene, una finestra con file e motivi se qualcosa è rimasto. La
        /// colonna TABULATO si svuota per l'evento <see cref="TabulatoRealtimeImcCancellato"/>, non qui: così vale anche
        /// per chi altro mostra il tabulato.
        /// </summary>
        private async Task CancellaRealtimeAsync()
        {
            if (_cancellazioneRealtimeInCorso) return;

            var risposta = MessageBox.Show(
                "Vuoi eliminare il file PDF Realtime e il relativo file di testo?\n\n" +
                $"• {MonitorRealtimeImc.NomeFile}\n" +
                $"• {RegistroLettureRealtimeImc.NomeFile} (il registro delle letture)\n\n" +
                $"Se ci sono, anche {RegistroLettureRealtimeImc.NomeFilePrecedente} e {CancellazioneRealtimeImc.NomeFileTesto}. " +
                "L'eliminazione è definitiva: i file non vanno nel Cestino.\n\n" +
                "La colonna TABULATO resterà vuota finché non arriva un nuovo PDF.",
                "Cancella Realtime", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
            if (risposta != MessageBoxResult.Yes) return;

            EsitoCancellazioneRealtimeImc esito;
            _cancellazioneRealtimeInCorso = true;
            System.Windows.Input.CommandManager.InvalidateRequerySuggested();
            try
            {
                esito = await MonitorRealtimeImc.CancellaTabulatoAsync(_bus).ConfigureAwait(true);
            }
            finally
            {
                _cancellazioneRealtimeInCorso = false;
                System.Windows.Input.CommandManager.InvalidateRequerySuggested();
            }

            if (esito.Riuscita)
                MostraAvviso(esito.Messaggio);
            else
                MessageBox.Show(esito.Messaggio, "Cancella Realtime", MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        /// <summary>
        /// "Aggiorna Realtime": una verifica su Outlook fuori dal thread UI. Se va bene (anche senza nulla di nuovo) l'esito
        /// compare in fondo alla vista e sparisce da solo; se Outlook non è aperto o la scrittura non riesce, una finestra lo
        /// spiega. Il tabulato nuovo arriva nella colonna TABULATO dal monitor di LOG &amp; DUMP, come sempre.
        /// </summary>
        private async Task AggiornaRealtimeAsync()
        {
            if (_aggiornamentoRealtimeInCorso) return;

            EsitoVerificaRealtimeOutlook esito;
            _aggiornamentoRealtimeInCorso = true;
            System.Windows.Input.CommandManager.InvalidateRequerySuggested();
            try
            {
                esito = await ScaricatoreRealtimeImc.AggiornaOraAsync().ConfigureAwait(true);
            }
            finally
            {
                _aggiornamentoRealtimeInCorso = false;
                System.Windows.Input.CommandManager.InvalidateRequerySuggested();
            }

            if (esito.Riuscita)
                MostraAvviso(esito.Messaggio);
            else
                MessageBox.Show(esito.Messaggio, "Aggiorna Realtime", MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        /// <summary>Mostra <paramref name="testo"/> in fondo alla vista per <see cref="DurataAvviso"/>. Un solo timer, solo mentre l'avviso è visibile. Thread UI.</summary>
        private void MostraAvviso(string testo)
        {
            int numero = ++_numeroAvviso;
            Avviso = testo;
            _ = NascondiAvvisoAsync(numero);
        }

        private async Task NascondiAvvisoAsync(int numero)
        {
            await Task.Delay(DurataAvviso).ConfigureAwait(true);
            if (numero == _numeroAvviso) Avviso = null;
        }

        private IEnumerable<VerificheModel> TutteLeVerifiche => VerificheList500.Concat(VerificheList700).Concat(VerificheList1000);

        /// <summary>La colonna TABULATO di ogni riga. Thread UI.</summary>
        private void AggiornaPresenze() => ConfrontoTabulatoVerifiche.AssegnaPresenze(TutteLeVerifiche, _tabulato);

        private void AggiornaDescrizioneTabulato()
        {
            var (testo, nonDiOggi) = ConfrontoTabulatoVerifiche.DescriviTabulato(_tabulato, DateTime.Now);
            DescrizioneTabulato = testo;
            TabulatoNonDiOggi = nonDiOggi;
        }

        /// <summary>
        /// Ripresa dallo standby o dall'ibernazione: gli eventi del file system durante il sonno della macchina
        /// — e quelli che OneDrive ha prodotto sincronizzando al risveglio prima che i watcher fossero di nuovo
        /// pronti — possono essere persi. Una rilettura completa costa poco e il confronto la rende innocua.
        /// </summary>
        private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
        {
            if (e.Mode != PowerModes.Resume || _fermato) return;

            _ = Task.Run(() =>
            {
                AssicuraWatchers();
                return RicaricaSenzaEccezioniAsync();
            });
        }

        /// <summary>
        /// La radice "Hitachi Group" può essere cambiata (<c>paths_config.json</c>): i watcher sulle cartelle
        /// che non sono più quelle giuste vengono chiusi, quelli nuovi creati, e le tabelle rilette.
        /// </summary>
        private void Riconfigura()
        {
            if (_fermato) return;

            string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var desiderate = new HashSet<string>(CartelleDaSorvegliare(userProfile), StringComparer.OrdinalIgnoreCase);

            var daChiudere = new List<FileSystemWatcher>();
            lock (_lockWatcher)
            {
                foreach (var cartella in _watchers.Keys.Where(k => !desiderate.Contains(k)).ToList())
                {
                    daChiudere.Add(_watchers[cartella]);
                    _watchers.Remove(cartella);
                }

                if (_watcherRadice != null && !string.Equals(_watcherRadice.Path, HitachiPathResolver.ResolveRoot(), StringComparison.OrdinalIgnoreCase))
                {
                    daChiudere.Add(_watcherRadice);
                    _watcherRadice = null;
                }
            }

            foreach (var watcher in daChiudere) ChiudiWatcher(watcher);

            AssicuraWatchers();
            _ = RicaricaSenzaEccezioniAsync();
        }

        private static void ChiudiWatcher(FileSystemWatcher watcher)
        {
            try
            {
                watcher.EnableRaisingEvents = false;
            }
            catch (Exception ex) when (ex is ObjectDisposedException or IOException)
            {
                // Già chiuso o cartella sparita: non c'è più nulla da fermare.
            }
            watcher.Dispose();
        }

        /// <summary>
        /// Verifiche di una flotta per gli altri moduli (PASSAGGIO CONSEGNE). Senza barre rosse. Prima che la
        /// prima lettura sia completata — o se il modulo non è attivo — legge direttamente dal disco, come
        /// faceva prima che il monitoraggio partisse all'avvio.
        /// </summary>
        public static List<VerificheModel> GetVerificheForFleetStatic(string fleetIdentifier)
        {
            if (Instance != null && Instance._istantanee.TryGetValue(fleetIdentifier, out var istantanea))
            {
                return istantanea.ToList();
            }

            if (!CartellePerFlotta.Any(c => c.Flotta == fleetIdentifier)) return [];

            return LeggiFlotta(fleetIdentifier).Righe;
        }

        /// <summary>
        /// Flusso completo di "Verifica Eseguita": chiede il cognome, esegue l'archiviazione fuori
        /// dal thread UI e ricarica le tabelle.
        ///
        /// <para>
        /// <b>Il dialog è aperto qui e non nel servizio</b>, così tutta la parte che tocca il disco
        /// resta senza dipendenze dalla UI e verificabile. L'annullamento o un campo vuoto
        /// interrompono prima di qualunque accesso al file: non viene creato nemmeno il backup.
        /// </para>
        ///
        /// <para>
        /// Per tutta l'archiviazione, e per qualche secondo dopo, le variazioni non diventano notifiche:
        /// la rimozione della riga è opera dell'utente stesso, che la vede comunque come barra rossa.
        /// </para>
        /// </summary>
        private async Task EseguiVerificaEseguitaAsync(VerificheModel? riga)
        {
            if (riga == null || IsBusy) return;

            if (!riga.PuoEssereArchiviata)
            {
                MessageBox.Show(
                    "Non è stato possibile risalire alla riga di origine nel file Excel, quindi " +
                    "l'archiviazione è stata annullata per non rischiare di modificare la riga sbagliata.\n\n" +
                    "Attendere il prossimo aggiornamento automatico dell'elenco e riprovare.",
                    "Verifica Eseguita", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var percorsi = VerifichePathsManager.Risolvi(userProfile, riga.FleetIdentifier);
            if (percorsi == null)
            {
                MessageBox.Show(
                    $"Nessun percorso configurato per la flotta '{riga.FleetIdentifier}' in verifiche_paths.json.",
                    "Verifica Eseguita", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            // Cognome del profilo utente già proposto (barra laterale): modificabile, per chi archivia per un collega.
            var dialog = new CognomeDialog($"Treno {riga.Treno} — Loco {riga.Loco}", ProfiloUtenteCorrente.Predefinito.Profilo.Utente)
            {
                Owner = Application.Current?.MainWindow
            };

            if (dialog.ShowDialog() != true) return;   // annullato o campo vuoto: nessuna modifica

            string cognome = dialog.Cognome;
            var momento = DateTime.Now;

            _archiviazioniInCorso++;
            try
            {
                ArchiviazioneEsito esito;
                try
                {
                    IsBusy = true;
                    StatoOperazione = "Archiviazione della verifica in corso...";

                    // Copia backup, riscrittura del pacchetto OpenXML e rinomina: tutta roba che tocca
                    // cartelle OneDrive, quindi mai sul dispatcher (§3, vincolo 1).
                    esito = await Task.Run(() =>
                        VerificheArchivioService.Archivia(riga, percorsi, cognome, momento))
                        .ConfigureAwait(true);
                }
                catch (Exception ex)
                {
                    esito = new ArchiviazioneEsito(false, $"Errore imprevisto:\n{ex.Message}");
                }
                finally
                {
                    IsBusy = false;
                    StatoOperazione = string.Empty;
                }

                if (esito.Riuscita)
                {
                    Core.Attivita.RegistroAttivita.Predefinito.Registra(Core.Attivita.TipoAttivita.Verifica, "Verifica eseguita",
                        string.IsNullOrWhiteSpace(riga.Loco) ? riga.Treno : $"{riga.Treno} · loco {riga.Loco}");
                    // Ricarica: la riga archiviata diventa barra rossa e sparisce dall'elenco a video.
                    await ReloadAllDataAsync().ConfigureAwait(true);
                    MessageBox.Show(esito.Messaggio, "Verifica Eseguita", MessageBoxButton.OK, MessageBoxImage.Information);
                }
                else
                {
                    MessageBox.Show(esito.Messaggio, "Verifica Eseguita", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
            finally
            {
                _archiviazioniInCorso--;
                _notificheSilenziateFinoA = DateTime.UtcNow + SilenzioDopoArchiviazione;
            }
        }

        private bool NotificheSilenziate => _archiviazioniInCorso > 0 || DateTime.UtcNow < _notificheSilenziateFinoA;

        /// <summary>
        /// Rilegge i file di tutte le flotte e applica le variazioni. Una ricarica alla volta: una
        /// richiesta che arriva durante un'altra aspetta il proprio turno e rilegge da capo, così l'ultima
        /// applicata è sempre la più recente. Il completamento include l'aggiornamento della UI.
        /// </summary>
        public async Task ReloadAllDataAsync()
        {
            if (_fermato) return;

            await _unaRicaricaAllaVolta.WaitAsync().ConfigureAwait(false);
            try
            {
                if (_fermato) return;

                List<LetturaFlotta> letture = await Task.Run(
                    () => CartellePerFlotta.Select(c => LeggiFlotta(c.Flotta)).ToList()).ConfigureAwait(false);

                Dispatcher? dispatcher = Application.Current?.Dispatcher;
                if (dispatcher == null || dispatcher.HasShutdownStarted || _fermato) return;

                await dispatcher.InvokeAsync(() => ApplicaLetture(letture));
            }
            finally
            {
                _unaRicaricaAllaVolta.Release();
            }
        }

        /// <summary>Per le ricariche avviate da timer ed eventi, che nessuno attende: un errore va nel log, non perso.</summary>
        private async Task RicaricaSenzaEccezioniAsync()
        {
            try
            {
                await ReloadAllDataAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                CrashReporter.RegistraAnomalia("VERIFICHE: ricarica dei file non riuscita", ex);
            }
        }

        /// <summary>
        /// Applica le letture alle tabelle. Thread UI. Per ogni flotta: decide se la lettura è
        /// attendibile, la confronta con quanto è a video, aggiorna la tabella senza svuotarla, marca le
        /// righe da evidenziare. Alla prima lettura attendibile (lo stato di partenza) nulla viene
        /// evidenziato né notificato.
        /// </summary>
        private void ApplicaLetture(IReadOnlyList<LetturaFlotta> letture)
        {
            var variazioni = new List<VariazioneFlotta>();
            bool applicata = false;
            bool serveConferma = false;

            foreach (var lettura in letture)
            {
                var stato = _statoFlotte[lettura.Flotta];
                var decisione = VerificheDiff.ValutaLettura(
                    stato.BaseAcquisita, stato.FileSorgente.Count, stato.LettureSenzaFile,
                    lettura.Affidabile, lettura.FileSorgente.Count);

                if (decisione == VerificheDiff.Decisione.Scarta) continue;
                if (decisione == VerificheDiff.Decisione.AttendiConferma)
                {
                    stato.LettureSenzaFile++;
                    serveConferma = true;
                    continue;
                }

                stato.LettureSenzaFile = 0;

                var collezione = CollezioneDi(lettura.Flotta);
                var precedenti = collezione.Where(r => !r.IsRimossa).ToList();
                var esito = VerificheDiff.Confronta(precedenti, lettura.Righe);
                bool primaLettura = !stato.BaseAcquisita;

                // Comparsa e scomparsa mentre l'utente non guardava: nessuna barra rossa per una riga che
                // non ha mai visto in verde.
                var maiViste = esito.Rimosse
                    .Where(r => r.StatoVisivo == StatoVisivoVerifica.Aggiunta && _evidenziazioniInSospeso.Contains(r))
                    .ToHashSet(ReferenceEqualityComparer.Instance);

                VerificheDiff.Applica(collezione, esito, conBarreRosse: !primaLettura);

                stato.BaseAcquisita = true;
                stato.FileSorgente = lettura.FileSorgente;
                _istantanee[lettura.Flotta] = [.. esito.Righe];
                applicata = true;

                if (primaLettura || !esito.HaVariazioni) continue;

                foreach (var riga in esito.Aggiunte) MettiInEvidenza(riga, StatoVisivoVerifica.Aggiunta);
                foreach (var riga in esito.Rimosse)
                {
                    if (maiViste.Contains(riga))
                    {
                        collezione.Remove(riga);
                        _evidenziazioniInSospeso.Remove(riga);
                    }
                    else
                    {
                        MettiInEvidenza(riga, StatoVisivoVerifica.Rimossa);
                    }
                }

                variazioni.Add(new VariazioneFlotta(lettura.Flotta, esito.Aggiunte.Count, esito.Rimosse.Count, lettura.FileSorgente));
            }

            if (serveConferma) _ = RicaricaDopoAsync(RitardoConferma);

            // Righe nuove, o un treno ETR1000 appena risolto dal database: la colonna TABULATO va ricalcolata.
            // Nello stesso passaggio sul thread UI, così una riga nuova non compare mai senza.
            if (applicata) AggiornaPresenze();
            if (!applicata || variazioni.Count == 0) return;

            EvidenziazioniDisponibili?.Invoke(this, EventArgs.Empty);
            _bus.Pubblica(new VerificheAggiornate(new VerificheVariazioni(variazioni), Notificabile: !NotificheSilenziate));
        }

        private async Task RicaricaDopoAsync(TimeSpan ritardo)
        {
            await Task.Delay(ritardo).ConfigureAwait(false);
            await RicaricaSenzaEccezioniAsync().ConfigureAwait(false);
        }

        private void MettiInEvidenza(VerificheModel riga, StatoVisivoVerifica stato)
        {
            riga.StatoVisivo = stato;
            riga.GenerazioneEvidenziazione++;
            if (!_evidenziazioniInSospeso.Contains(riga)) _evidenziazioniInSospeso.Add(riga);
        }

        /// <summary>
        /// Consegna alla vista le righe da evidenziare, nell'ordine in cui sono state marcate, e le toglie
        /// dall'attesa. Thread UI. La vista le chiede solo quando l'utente le può vedere (scheda VERIFICHE
        /// visibile, finestra attiva): un'evidenziazione che si esaurisce mentre la finestra è nascosta
        /// sarebbe persa.
        /// </summary>
        internal IReadOnlyList<VerificheModel> PrendiEvidenziazioniInSospeso()
        {
            var righe = _evidenziazioniInSospeso.ToList();
            _evidenziazioniInSospeso.Clear();
            return righe;
        }

        /// <summary>
        /// Fine di un'evidenziazione avviata dalla vista con la generazione <paramref name="generazione"/>.
        /// La riga verde torna normale, la barra rossa esce dall'elenco. Ignorata se nel frattempo la riga è
        /// stata evidenziata di nuovo (vedi <see cref="VerificheModel.GenerazioneEvidenziazione"/>). Thread UI.
        /// </summary>
        internal void ConcludiEvidenziazione(VerificheModel riga, int generazione)
        {
            if (riga.GenerazioneEvidenziazione != generazione) return;

            if (riga.StatoVisivo == StatoVisivoVerifica.Aggiunta)
            {
                riga.StatoVisivo = StatoVisivoVerifica.Normale;
            }
            else if (riga.StatoVisivo == StatoVisivoVerifica.Rimossa)
            {
                _ = VerificheList500.Remove(riga) || VerificheList700.Remove(riga) || VerificheList1000.Remove(riga);
            }
        }

        private ObservableCollection<VerificheModel> CollezioneDi(string flotta) => flotta switch
        {
            "500" => VerificheList500,
            "700" => VerificheList700,
            "1000" => VerificheList1000,
            _ => throw new ArgumentOutOfRangeException(nameof(flotta), flotta, "Flotta non gestita"),
        };

        // ------------------------------------------------------------------------------------------
        // Sorveglianza dei file: watcher e debounce, nessun controllo periodico
        // ------------------------------------------------------------------------------------------

        /// <summary>
        /// Crea un watcher per ogni cartella sorvegliata che esiste e non ne ha ancora uno, più quello sulla
        /// radice "Hitachi Group". Richiamata quando una cartella può essere comparsa (nuova sottocartella della
        /// radice, ripresa dallo standby, ritorno dell'utente all'applicazione): costa qualche
        /// <c>Directory.Exists</c>, nessuna scansione. Qualunque thread, mai il thread UI.
        /// </summary>
        private void AssicuraWatchers()
        {
            if (_fermato) return;

            AssicuraWatcherRadice();

            string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            foreach (string cartella in CartelleDaSorvegliare(userProfile))
            {
                lock (_lockWatcher)
                {
                    if (_fermato || _watchers.ContainsKey(cartella)) continue;
                }

                if (!Directory.Exists(cartella)) continue;

                try
                {
                    var watcher = new FileSystemWatcher(cartella)
                    {
                        IncludeSubdirectories = true,
                        // Per le rinomine il filtro vale se combacia il nome nuovo O quello vecchio: copre
                        // il salvataggio di Excel (originale → .tmp, temporaneo senza estensione → .xlsx).
                        Filter = "*.xlsx",
                        NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size,
                        InternalBufferSize = DimensioneBufferWatcher
                    };

                    watcher.Changed += OnFileChanged;
                    watcher.Created += OnFileChanged;
                    watcher.Deleted += OnFileChanged;
                    watcher.Renamed += OnFileRenamed;
                    watcher.Error += OnWatcherError;
                    watcher.EnableRaisingEvents = true;

                    lock (_lockWatcher)
                    {
                        if (_fermato || !_watchers.TryAdd(cartella, watcher))
                        {
                            watcher.Dispose();
                        }
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or PlatformNotSupportedException)
                {
                    CrashReporter.RegistraAnomalia($"VERIFICHE: sorveglianza di '{cartella}' non avviata (riprovata al prossimo ritorno all'app)", ex);
                }
            }
        }

        /// <summary>
        /// Watcher non ricorsivo sulla radice "Hitachi Group", sui soli nomi di cartella: una cartella di flotta
        /// che compare o viene rinominata lì sotto fa creare il suo watcher e rileggere le tabelle.
        /// </summary>
        private void AssicuraWatcherRadice()
        {
            string? radice = HitachiPathResolver.ResolveRoot();
            if (radice == null || !Directory.Exists(radice)) return;

            lock (_lockWatcher)
            {
                if (_fermato || _watcherRadice != null) return;
            }

            try
            {
                var watcher = new FileSystemWatcher(radice)
                {
                    IncludeSubdirectories = false,
                    NotifyFilter = NotifyFilters.DirectoryName,
                };
                FileSystemEventHandler cartellaCambiata = (_, _) => _ = Task.Run(() =>
                {
                    AssicuraWatchers();
                    _debouncer.Segnala();
                });
                watcher.Created += cartellaCambiata;
                watcher.Renamed += (s, e) => cartellaCambiata(s, e);
                watcher.Error += OnWatcherError;
                watcher.EnableRaisingEvents = true;

                lock (_lockWatcher)
                {
                    if (_fermato || _watcherRadice != null)
                    {
                        watcher.Dispose();
                        return;
                    }
                    _watcherRadice = watcher;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or PlatformNotSupportedException)
            {
                CrashReporter.RegistraAnomalia($"VERIFICHE: sorveglianza della radice '{radice}' non avviata", ex);
            }
        }

        /// <summary>Tutte le cartelle lette, senza quelle già contenute in un'altra (la sorveglianza è ricorsiva).</summary>
        private static List<string> CartelleDaSorvegliare(string userProfile) =>
            RemoveNestedRoots(CartellePerFlotta
                .SelectMany(c => c.Cartelle)
                .Select(rel => RisolviPercorso(userProfile, rel))
                .Distinct(StringComparer.OrdinalIgnoreCase));

        private void OnFileChanged(object sender, FileSystemEventArgs e)
        {
            if (EFileSorgente(e.FullPath)) _debouncer.Segnala();
        }

        private void OnFileRenamed(object sender, RenamedEventArgs e)
        {
            // Da sorgente a non sorgente (spostato in "OLD", rinominato in .tmp) conta quanto il contrario.
            if (EFileSorgente(e.FullPath) || EFileSorgente(e.OldFullPath)) _debouncer.Segnala();
        }

        private void OnWatcherError(object sender, ErrorEventArgs e)
        {
            // Tipicamente il buffer esaurito da una raffica di eventi: quegli eventi sono persi, quindi si
            // rilegge comunque. Il watcher viene riarmato; se non riparte viene tolto, e lo ricrea
            // AssicuraWatchers al prossimo segnale (ritorno all'app, ripresa dallo standby, cartella nuova).
            CrashReporter.RegistraAnomalia("VERIFICHE: errore di un watcher dei file (eventi persi, ricarico)", e.GetException());
            _debouncer.Segnala();

            if (sender is FileSystemWatcher watcher)
            {
                try
                {
                    watcher.EnableRaisingEvents = false;
                    watcher.EnableRaisingEvents = !_fermato;
                }
                catch (Exception ex) when (ex is IOException or ObjectDisposedException or UnauthorizedAccessException or ArgumentException)
                {
                    lock (_lockWatcher)
                    {
                        string? chiave = _watchers.FirstOrDefault(kv => ReferenceEquals(kv.Value, watcher)).Key;
                        if (chiave != null) _watchers.Remove(chiave);
                        if (ReferenceEquals(_watcherRadice, watcher)) _watcherRadice = null;
                    }
                    watcher.Dispose();
                }
            }
        }

        /// <summary>
        /// Vero per un file che il modulo legge davvero: <c>.xlsx</c>, con "Verifiche" nel nome, fuori dalle
        /// cartelle di archivio (OLD, VECCH…, ARCHIV…) e che non sia un file di lock di Excel (<c>~$…</c>).
        /// Unica definizione per lettura e watcher.
        /// </summary>
        internal static bool EFileSorgente(string? percorso)
        {
            if (string.IsNullOrEmpty(percorso)) return false;

            string nome = Path.GetFileName(percorso);
            return nome.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase) &&
                   !nome.StartsWith("~$", StringComparison.Ordinal) &&
                   nome.Contains("Verifiche", StringComparison.OrdinalIgnoreCase) &&
                   !percorso.Contains("OLD", StringComparison.OrdinalIgnoreCase) &&
                   !percorso.Contains("VECCH", StringComparison.OrdinalIgnoreCase) &&
                   !percorso.Contains("ARCHIV", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Ferma watcher, debounce e sottoscrizioni. Chiamata da <c>App.OnExit</c>; dopo, nessuna ricarica
        /// parte più e nessun evento di sistema tiene in vita questa istanza. Idempotente.
        /// </summary>
        public void FermaMonitoraggio()
        {
            if (_fermato) return;
            _fermato = true;

            // Evento statico di sistema: senza il -= terrebbe in vita il ViewModel e lo chiamerebbe a ogni
            // ripresa dallo standby anche dopo l'arresto.
            SystemEvents.PowerModeChanged -= OnPowerModeChanged;
            foreach (var sottoscrizione in _sottoscrizioni) sottoscrizione.Dispose();
            _sottoscrizioni.Clear();
            _debouncer.Dispose();

            List<FileSystemWatcher> daChiudere;
            lock (_lockWatcher)
            {
                daChiudere = [.. _watchers.Values];
                _watchers.Clear();
                if (_watcherRadice != null) daChiudere.Add(_watcherRadice);
                _watcherRadice = null;
            }

            foreach (var watcher in daChiudere) ChiudiWatcher(watcher);
        }

        // ------------------------------------------------------------------------------------------
        // Lettura dei file
        // ------------------------------------------------------------------------------------------

        /// <summary>
        /// Una lettura dei file di una flotta. <see cref="Affidabile"/> è falso se una cartella non si è
        /// lasciata enumerare o un file non si è lasciato interpretare nemmeno dopo le riprove: in quel
        /// caso <see cref="Righe"/> è incompleto e la lettura non va applicata — altrimenti un file a
        /// metà salvataggio diventerebbe "tutte le verifiche rimosse".
        /// </summary>
        internal sealed record LetturaFlotta(string Flotta, List<VerificheModel> Righe, IReadOnlyList<string> FileSorgente, bool Affidabile);

        /// <summary>
        /// Combina il profilo utente con un percorso relativo che inizia per <c>"Hitachi Group"</c>,
        /// facendo passare la radice da <see cref="HitachiPathResolver"/> invece di assumere sempre
        /// <c>%USERPROFILE%</c> (§6.1-quadragies-ter di PROJECT_MEMORY.md).
        ///
        /// <para>
        /// <b>Il bug che questo corregge.</b> Questo modulo aveva una propria risoluzione dei percorsi,
        /// indipendente da quella condivisa introdotta nello Sprint 37 per <c>HitachiPathsManager</c> e
        /// <c>VerifichePathsManager</c> — le sole due usate da "Verifica Percorsi Hitachi" e da
        /// "Verifica Eseguita". Funzionava solo quando "Hitachi Group" sincronizzava direttamente
        /// sotto il profilo utente: se finiva sotto Desktop (o sotto una cartella OneDrive), l'health
        /// check e l'archiviazione lo trovavano correttamente, ma la lettura, i watcher e il controllo
        /// periodico cercavano ancora nel posto sbagliato — cartella inesistente, <c>Directory.Exists</c>
        /// falso, tabelle vuote, nessun errore visibile.
        /// </para>
        /// </summary>
        private static string RisolviPercorso(string userProfile, string relativePath) =>
            CombinaConRadice(userProfile, HitachiPathResolver.ResolveRoot(), relativePath);

        /// <summary>
        /// Parte pura di <see cref="RisolviPercorso"/>, con la radice già risolta passata come
        /// parametro invece che letta da <see cref="HitachiPathResolver.ResolveRoot"/>: quest'ultima
        /// legge il Desktop e il profilo <b>reali</b> della macchina, quindi non è controllabile in
        /// modo deterministico dai test (stesso motivo per cui <c>HitachiPathResolverTests</c> non
        /// testa <c>ResolveRoot()</c> direttamente). Separata per poter verificare con una radice
        /// sintetica che i percorsi di VERIFICHE seguano davvero la radice risolta.
        /// </summary>
        internal static string CombinaConRadice(string userProfile, string? radiceRisolta, string relativePath) =>
            HitachiPathResolver.CombinaSottoPercorso(userProfile, radiceRisolta, relativePath.Split(Path.DirectorySeparatorChar));

        /// <summary>
        /// Legge le verifiche di una flotta: in ciascuna cartella (senza quelle annidate in un'altra), il
        /// file sorgente più recente. Qualunque thread; tocca il disco.
        /// </summary>
        internal static LetturaFlotta LeggiFlotta(string fleetIdentifier)
        {
            var righe = new List<VerificheModel>();
            var fileSorgente = new List<string>();
            bool affidabile = true;

            try
            {
                string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                var cartelle = CartellePerFlotta.First(c => c.Flotta == fleetIdentifier).Cartelle
                    .Select(rel => RisolviPercorso(userProfile, rel))
                    .Distinct(StringComparer.OrdinalIgnoreCase);

                foreach (var folder in RemoveNestedRoots(cartelle))
                {
                    if (!Directory.Exists(folder)) continue;

                    // UNA sola enumerazione ricorsiva dei file, invece di una enumerazione ricorsiva
                    // di tutte le sottocartelle seguita da una enumerazione di file per ciascuna.
                    // Su OneDrive/SharePoint ogni enumerazione è una chiamata potenzialmente lenta.
                    //
                    // Selezione del file più recente in un'unica passata: la versione ancora
                    // precedente ordinava l'intera lista chiamando File.GetLastWriteTime O(n log n)
                    // volte (una syscall per confronto, molto costosa su cartelle sincronizzate).
                    string? mostRecentFile = null;
                    DateTime mostRecentWrite = DateTime.MinValue;

                    try
                    {
                        foreach (var f in Directory.EnumerateFiles(folder, "*Verifiche*.xlsx", SearchOption.AllDirectories))
                        {
                            if (!EFileSorgente(f)) continue;

                            var write = File.GetLastWriteTime(f);
                            // ">" (non ">=") preserva l'ordinamento stabile dell'implementazione
                            // originale: a parità di data vince il primo file incontrato.
                            if (mostRecentFile == null || write > mostRecentWrite)
                            {
                                mostRecentFile = f;
                                mostRecentWrite = write;
                            }
                        }
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        // Non interrompe le altre radici della stessa flotta, ma rende la lettura non
                        // attendibile: il file "più recente" trovato fin qui potrebbe non esserlo.
                        affidabile = false;
                        CrashReporter.RegistraAnomalia(
                            $"VERIFICHE {fleetIdentifier}: scansione di '{folder}' non riuscita", ex);
                    }

                    if (mostRecentFile != null)
                    {
                        fileSorgente.Add(mostRecentFile);
                        if (!ParseExcelFile(mostRecentFile, fleetIdentifier, righe)) affidabile = false;
                    }
                }
            }
            catch (Exception ex)
            {
                affidabile = false;
                CrashReporter.RegistraAnomalia($"VERIFICHE {fleetIdentifier}: caricamento fallito", ex);
            }

            return new LetturaFlotta(fleetIdentifier, righe, fileSorgente, affidabile);
        }

        /// <summary>
        /// Scarta, fra le radici di ricerca di una flotta, quelle che sono già contenute (come
        /// sottocartella, a qualunque profondità) in un'altra radice della stessa lista.
        ///
        /// <para>
        /// <b>Il bug che questo corregge (segnalato dal committente: le verifiche ETR500 comparivano
        /// duplicate).</b> Per la flotta "500" la lettura cerca in due radici:
        /// <c>Interventi ETR500\Censimento ETR500\Verifiche ETR500</c> (il percorso base) e
        /// <c>Interventi ETR500</c> (aggiunta subito dopo) — ma la seconda è la cartella
        /// <b>madre</b> della prima. La ricerca del file più recente scansiona ricorsivamente
        /// ciascuna radice per conto proprio: sulla radice "madre" la scansione ricorsiva
        /// attraversa comunque la sottocartella "Censimento", trova lì lo stesso identico file
        /// <c>.xlsx</c> già trovato scansionando la radice "figlia", e — se è il file più recente
        /// dell'intero sottoalbero, che è il caso normale, dato che è l'unico report della
        /// cartella — lo seleziona di nuovo come "file più recente" anche per questa seconda radice.
        /// Risultato: <see cref="ParseExcelFile"/> veniva chiamato due volte sullo stesso file, e
        /// ogni riga del foglio finiva due volte nell'elenco.
        /// </para>
        ///
        /// <para>
        /// Le altre due flotte non hanno questo problema: le radici aggiuntive di "1000"
        /// (<c>ETR1000FH</c>, <c>ETR1000 FH</c>, <c>ETR1000IF</c>) e di "700"
        /// (<c>INTERVENTI ETR700 ELO BL3</c>, <c>Interventi ETR700</c>) sono cartelle sorelle, non
        /// annidate l'una nell'altra — verificato qui con un test dedicato, non per ispezione visiva.
        /// La correzione non è quindi un caso speciale per "500": è una deduplicazione generale,
        /// che per costruzione non cambia nulla dove le radici non si annidano.
        /// </para>
        ///
        /// <para>
        /// Non richiede che le cartelle esistano sul disco (la lista può contenere percorsi non
        /// presenti sulla macchina corrente: la lettura li scarta comunque dopo, con
        /// <c>Directory.Exists</c>): il confronto è puramente testuale sui percorsi normalizzati,
        /// il che la rende testabile senza un vero albero di cartelle.
        /// </para>
        /// </summary>
        internal static List<string> RemoveNestedRoots(IEnumerable<string> paths)
        {
            var list = paths.ToList();
            return list.Where(candidate => !list.Any(other =>
                    !string.Equals(other, candidate, StringComparison.OrdinalIgnoreCase) &&
                    IsSubPathOf(candidate, other)))
                .ToList();
        }

        /// <summary>Vero se <paramref name="path"/> è <paramref name="potentialAncestor"/> stesso oppure una sua sottocartella, a qualunque profondità.</summary>
        private static bool IsSubPathOf(string path, string potentialAncestor)
        {
            string normalizedPath = NormalizePath(path);
            string normalizedAncestor = NormalizePath(potentialAncestor);

            return normalizedPath.Equals(normalizedAncestor, StringComparison.OrdinalIgnoreCase) ||
                   normalizedPath.StartsWith(normalizedAncestor + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        }

        private static string NormalizePath(string path) =>
            path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                .Replace(Path.AltDirectorySeparatorChar, Path.DirectorySeparatorChar);

        /// <summary>
        /// Il contenuto del file non si lascia interpretare né in SAX né con ClosedXML. Trattato come
        /// transitorio da <see cref="ParseExcelFile"/>: il caso tipico è un file ancora in scrittura.
        /// </summary>
        private sealed class ContenutoNonInterpretabileException(string percorso, Exception causa)
            : Exception($"Contenuto di '{percorso}' non interpretabile come file Verifiche", causa);

        /// <summary>
        /// Estrae le verifiche da un file Excel e le aggiunge a <paramref name="collection"/>. Restituisce
        /// falso se non ci è riuscito: allora <paramref name="collection"/> non è stata toccata.
        ///
        /// <para>
        /// Il file viene copiato in memoria con l'handle chiuso subito (<see cref="LetturaFileCondivisa"/>,
        /// nessun lock per i colleghi che lo hanno aperto in Excel), poi interpretato da quella copia:
        /// lettura SAX in streaming (<see cref="VerificheExcelReader"/>, intervento 3.4), e se fallisce per
        /// un motivo qualsiasi — formato inatteso, pacchetto OpenXML malformato — il percorso ClosedXML
        /// originale, invariato, sulla stessa copia. Se falliscono entrambi, o il file è momentaneamente
        /// agganciato o assente, si riprova con backoff.
        /// </para>
        /// </summary>
        private static bool ParseExcelFile(string filePath, string fleetIdentifier, List<VerificheModel> collection)
        {
            try
            {
                var righe = LetturaFileCondivisa.LeggiEInterpreta(
                    filePath,
                    copia => InterpretaCopia(copia.ToArray(), filePath, fleetIdentifier),
                    ancheTransitorio: ex => ex is ContenutoNonInterpretabileException);

                collection.AddRange(righe);
                return true;
            }
            catch (Exception ex)
            {
                CrashReporter.RegistraAnomalia(
                    $"VERIFICHE {fleetIdentifier}: '{filePath}' non leggibile dopo {LetturaFileCondivisa.TentativiPredefiniti} tentativi " +
                    "(la tabella resta quella dell'ultima lettura riuscita)", ex);
                return false;
            }
        }

        private static List<VerificheModel> InterpretaCopia(byte[] contenuto, string filePath, string fleetIdentifier)
        {
            try
            {
                using var flusso = new MemoryStream(contenuto, writable: false);
                var risultato = new List<VerificheModel>();
                foreach (var row in VerificheExcelReader.Read(flusso))
                {
                    var model = BuildModel(row.Treno, row.Loco, row.Avaria, fleetIdentifier);
                    // Provenienza della riga: senza file e numero di riga "Verifica Eseguita" non
                    // saprebbe quale workbook aprire né quale riga togliere (vedi VerificheModel).
                    model.SourceFilePath = filePath;
                    model.SourceRowNumber = row.RowNumber;
                    // Valori grezzi del foglio: la guardia anti-riga-sbagliata li confronta con quelli
                    // riletti dal file al momento della scrittura. Treno/Loco del modello non servono
                    // allo scopo, perche per la flotta 1000 Treno viene sostituito dal numero risolto
                    // tramite il database (vedi VerificheModel.SourceTreno).
                    model.SourceTreno = row.Treno;
                    model.SourceLoco = row.Loco;
                    risultato.Add(model);
                }
                return risultato;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Lettura SAX non riuscita su {filePath} ({ex.Message}); ripiego su ClosedXML.");
            }

            try
            {
                using var flusso = new MemoryStream(contenuto, writable: false);
                return ParseExcelFileWithClosedXml(flusso, fleetIdentifier);
            }
            catch (Exception ex)
            {
                throw new ContenutoNonInterpretabileException(filePath, ex);
            }
        }

        /// <summary>
        /// Il treno di una loco, da <c>flotte</c>. Nei fogli la colonna LOCO può nominare le due motrici dello stesso
        /// treno ("161/861", "161-861"), che nel database sono due righe: se la loco intera non c'è si cercano le
        /// parti, e vale solo se portano tutte allo stesso treno (mai un treno indovinato). Senza, la verifica resta
        /// "ETR1000" e non si può confrontare con il tabulato (§6.1-quinquagies-octies).
        /// </summary>
        internal static string? TrenoDaLoco(string loco, Func<string, string?> cerca)
        {
            if (string.IsNullOrWhiteSpace(loco)) return null;
            if (cerca(loco.Trim()) is { Length: > 0 } treno) return treno;

            var parti = loco.Split(['/', '-', ',', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (parti.Length < 2) return null;

            var treni = parti.Select(cerca).ToList();
            return treni.All(t => !string.IsNullOrEmpty(t)) && treni.Distinct(StringComparer.OrdinalIgnoreCase).Count() == 1
                ? treni[0]
                : null;
        }

        /// <summary>
        /// Applica al valore grezzo di una riga le stesse regole di normalizzazione del percorso
        /// originale, comprese la risoluzione del treno da <c>flotte</c> per la sola flotta "1000".
        /// Condivisa fra percorso SAX e percorso ClosedXML, così le due strade non possono divergere.
        /// </summary>
        private static VerificheModel BuildModel(string treno, string loco, string avaria, string fleetIdentifier)
        {
            var model = new VerificheModel
            {
                Treno = treno,
                Loco = loco,
                Avaria = avaria,
                FleetIdentifier = fleetIdentifier
            };

            if (fleetIdentifier == "1000" && !string.IsNullOrWhiteSpace(model.Loco))
            {
                if (model.Treno != null && model.Treno.StartsWith("ETR100"))
                {
                    string? trenoFromDb = TrenoDaLoco(model.Loco, Core.FlotteCache.FindTrenoByLoco);
                    if (!string.IsNullOrEmpty(trenoFromDb))
                    {
                        model.Treno = trenoFromDb;
                    }
                }
            }

            return model;
        }

        /// <summary>
        /// Percorso di ripiego ClosedXML, sulla copia in memoria. Lancia se il contenuto non si apre:
        /// prima l'errore veniva inghiottito e la tabella restava vuota, che ora sarebbe un falso
        /// "tutte le verifiche rimosse".
        /// </summary>
        private static List<VerificheModel> ParseExcelFileWithClosedXml(Stream contenuto, string fleetIdentifier)
        {
            var collection = new List<VerificheModel>();

            using var workbook = new XLWorkbook(contenuto);
            var worksheet = workbook.Worksheet(1);
            var rowsUsed = worksheet.RowsUsed().ToList();
            if (rowsUsed.Count < 2) return collection;

            IXLRow? actualHeaderRow = null;
            int headerRowIndexInList = -1;

            for (int i = 0; i < rowsUsed.Count; i++)
            {
                var r = rowsUsed[i];
                bool hasTreno = false;
                foreach (var cell in r.CellsUsed())
                {
                    if (cell.GetString().Trim().Contains("TRENO", StringComparison.OrdinalIgnoreCase))
                    {
                        hasTreno = true;
                        break;
                    }
                }

                if (hasTreno)
                {
                    actualHeaderRow = r;
                    headerRowIndexInList = i;
                    break;
                }
            }

            if (actualHeaderRow == null)
            {
                actualHeaderRow = rowsUsed[0];
                headerRowIndexInList = 0;
            }

            var dataRows = rowsUsed.Skip(headerRowIndexInList + 1);

            int trenoIdx = -1, locoIdx = -1, avariaIdx = -1;

            foreach (var cell in actualHeaderRow.CellsUsed())
            {
                string headerText = cell.GetString().Trim();
                if (headerText.Contains("TRENO", StringComparison.OrdinalIgnoreCase)) trenoIdx = cell.Address.ColumnNumber;
                else if (headerText.Contains("LOCO", StringComparison.OrdinalIgnoreCase)) locoIdx = cell.Address.ColumnNumber;
                else if (headerText.Contains("AVARIA", StringComparison.OrdinalIgnoreCase) || headerText.Contains("ING/SVI", StringComparison.OrdinalIgnoreCase)) avariaIdx = cell.Address.ColumnNumber;
            }

            if (trenoIdx == -1) trenoIdx = 1;
            if (locoIdx == -1) locoIdx = 2;
            if (avariaIdx == -1) avariaIdx = 3;

            // FlotteCache (core/FlotteCache.cs) tiene l'intera tabella flotte in memoria, quindi
            // qui non serve più né aprire una connessione SQLite né una cache locale per evitare
            // ricerche ripetute: ogni ricerca è già una scansione in memoria.
            foreach (var row in dataRows)
            {
                string treno = row.Cell(trenoIdx).GetString()?.Trim() ?? string.Empty;
                string loco = row.Cell(locoIdx).GetString()?.Trim() ?? string.Empty;
                string avaria = row.Cell(avariaIdx).GetString()?.Trim() ?? string.Empty;

                if (!string.IsNullOrWhiteSpace(treno) || !string.IsNullOrWhiteSpace(loco) || !string.IsNullOrWhiteSpace(avaria))
                {
                    collection.Add(BuildModel(treno, loco, avaria, fleetIdentifier));
                }
            }

            return collection;
        }
    }
}
