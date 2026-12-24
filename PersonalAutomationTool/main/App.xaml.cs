using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using PersonalAutomationTool.Composizione;
using PersonalAutomationTool.Shell.Finestra;
using PersonalAutomationTool.Shell.Infrastruttura;
using PersonalAutomationTool.Shell.Notifiche;
using PersonalAutomationTool.Shell.Preferenze;
using PersonalAutomationTool.Shell.Siti;
using PersonalAutomationTool.Shell.Stili;

namespace PersonalAutomationTool;

/// <summary>
/// Interaction logic for App.xaml
/// </summary>
public partial class App : Application
{
    /// <summary>
    /// Tenuto vivo per tutta la durata dell'applicazione: il mutex di sistema che rappresenta si
    /// libera se l'oggetto viene raccolto dal garbage collector, quindi deve restare referenziato
    /// come campo, non come variabile locale di <see cref="OnStartup"/>.
    /// </summary>
    private SingleInstanceGuard? _singleInstanceGuard;

    /// <summary>
    /// Icona nell'area di notifica (§6.1-quadragies-octies di PROJECT_MEMORY.md). Nulla finché
    /// MainWindow non esiste, e se la sua creazione non è riuscita: in quel caso la X chiude
    /// l'applicazione come nelle versioni precedenti.
    /// </summary>
    private TrayIcon? _trayIcon;

    /// <summary>
    /// L'avviso "sono ancora in esecuzione" compare solo la prima volta che la X nasconde la finestra
    /// in una sessione: serve a chi non lo sa ancora, ripeterlo a ogni chiusura sarebbe rumore.
    /// </summary>
    private bool _avvisoBackgroundMostrato;

    private static readonly Uri RisorsaIcona = new("pack://application:,,,/Resources/app_icon.ico");

    /// <summary>All'uscita, il tempo massimo concesso al sito attivo per fermare servizi e pagine (di solito istantaneo).</summary>
    private static readonly TimeSpan AttesaMassimaChiusuraSito = TimeSpan.FromSeconds(3);

    /// <summary>Come sopra, se il sito sta lavorando (un report che si sposta, un archivio): il file che sta scrivendo deve finire.</summary>
    private static readonly TimeSpan AttesaMassimaConLavoroInCorso = TimeSpan.FromSeconds(20);

    /// <summary>La domanda prima di uscire è già a video: un secondo clic sul menu non ne apre un'altra.</summary>
    private bool _domandaUscitaAperta;

    /// <summary>La finestra principale, per fermare il sito attivo all'uscita. Nulla finché non esiste.</summary>
    private MainWindow? _finestraPrincipale;

    public App()
    {
        // Prima istruzione eseguita dall'applicazione: il Main generato da WPF costruisce App prima di
        // InitializeComponent() (i dizionari MaterialDesign di App.xaml) e di Run(). Agganciare qui la
        // rete di sicurezza copre anche un fallimento in quelle fasi, che altrimenti chiuderebbe il
        // processo senza lasciare traccia (§6.1-tricies-semel di PROJECT_MEMORY.md).
        CrashReporter.Attiva(this);
    }

    /// <summary>
    /// Sequenza di avvio: istanza singola → cartelle dati → SQLite nativo → auto-update → MainWindow.
    ///
    /// <para>
    /// <b>Perché App.xaml non ha più <c>StartupUri</c> (Sprint 29, il difetto della 2.0.0).</b> WPF apre
    /// la finestra di <c>StartupUri</c> <b>quando <c>OnStartup</c> ritorna</b>, non dentro
    /// <c>base.OnStartup</c> come assumeva la versione precedente di questo file. Un
    /// <c>async void OnStartup</c> "ritorna" al primo <c>await</c> che non si completa subito: con
    /// l'eseguibile pubblicato (nome file reale → chiamata a GitHub dell'auto-update) MainWindow veniva
    /// quindi costruita <b>durante</b> il controllo aggiornamenti, prima di <c>AppConfig.Initialize()</c> (che allora preparava le cartelle).
    /// Tre conseguenze, tutte verificate sul pacchetto 2.0.0:
    /// <list type="bullet">
    /// <item><c>AppWatcher</c> partiva con la cartella LOG &amp; DUMP vuota, falliva in silenzio, e
    /// l'aggiornamento automatico restava spento per l'intera sessione;</item>
    /// <item>HOME e ogni vista aperta in quei secondi lavoravano su percorsi relativi alla cartella
    /// corrente — la schermata DATABASE apriva <c>modules\database\emails.db</c> creato accanto
    /// all'eseguibile, e lo teneva per tutta la sessione;</item>
    /// <item>la chiusura dello splash azzerava <c>Application.MainWindow</c>, mai più riassegnata: ogni
    /// <c>Application.Current.MainWindow is MainWindow</c> falliva, e i pulsanti treno di EMAIL non
    /// facevano nulla.</item>
    /// </list>
    /// Con l'eseguibile rinominato — lo smoke test dello Sprint 28 — il controllo aggiornamenti ritorna
    /// in modo sincrono e l'ordine risultava giusto per caso: per questo nessuna verifica lo aveva visto.
    /// Ora MainWindow viene creata esplicitamente, in fondo, quando tutto ciò da cui dipende è pronto:
    /// l'ordine non dipende più dai tempi della rete.
    /// </para>
    /// </summary>
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Finché MainWindow non esiste: con il default (OnLastWindowClose), chiudere lo splash — per un
        // momento l'unica finestra aperta — chiuderebbe l'intera applicazione.
        ShutdownMode = ShutdownMode.OnExplicitShutdown;

        try
        {
            await AvviaAsync();
        }
        catch (Exception ex)
        {
            // Qualunque errore dell'avvio (cartella dati non creabile, MainWindow che non si costruisce…)
            // arriverebbe altrimenti al dispatcher da un async void, senza una finestra a cui appoggiarsi.
            CrashReporter.Segnala(ex, "Avvio dell'applicazione (App.OnStartup)", fatale: true);
            _singleInstanceGuard?.Dispose();
            Shutdown(1);
        }
    }

    private async Task AvviaAsync()
    {
        // Pattern istanza singola (§6.1-vicies-bis e §6.1-quadragies-octies di PROJECT_MEMORY.md): prima
        // di qualunque finestra, così una seconda istanza termina senza sfarfallii. La prima istanza, che
        // sia visibile o nascosta nell'area di notifica, riceve la richiesta e riapre la propria finestra.
        _singleInstanceGuard = new SingleInstanceGuard();
        if (!_singleInstanceGuard.IsPrimaryInstance)
        {
            _singleInstanceGuard.ActivateExistingInstance();
            Shutdown();
            return;
        }

        var splash = new UpdateSplashWindow();
        splash.Show();

        try
        {
            // 1. La cartella dati (%LOCALAPPDATA%\iscot-autotool): prima di QUALUNQUE altra cosa (§5.8) e, soprattutto,
            //    prima di qualsiasi await — dopo il primo await l'ordine non sarebbe più garantito. Imposta rifiuta un
            //    percorso relativo, che vorrebbe dire scrivere accanto all'eseguibile.
            CartellaDati.Imposta(CartellaDati.Predefinita);
            System.IO.Directory.CreateDirectory(CartellaDati.Radice);

            // 1-bis. Le preferenze della shell (sito attivo, tema) in global_prefs.json: al primo avvio di questa versione
            //    si ricavano una volta da app_prefs.json e tema.json.
            try
            {
                GlobalPrefsStore.Predefinito.ImportaPreferenzeStoriche();
            }
            catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                // Non bloccante: senza il file si apre il primo sito con il tema chiaro, e la prossima scelta lo ricrea.
                CrashReporter.Segnala(ex, "Preferenze della shell non ricavate da app_prefs.json e tema.json", fatale: false);
            }

            // 2. Motore SQLite nativo, con un fallimento visibile invece che inghiottito più tardi. Prima della migrazione,
            //    che copia e verifica i database di Milano.
            InizializzaSqliteNativo();

            // 2-bis. I dati della versione precedente nelle cartelle dei siti (AUDIT_SITI.md §7.7), prima di attivarne uno:
            //    copie verificate, originali in archivio solo se tutto è riuscito. Un passo non riuscito non ferma l'avvio:
            //    ogni sito lavora con ciò che ha, e al prossimo avvio si riprova.
            try
            {
                MigrazioneSiti.Esegui();
            }
            catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or InvalidOperationException
                                           or ArgumentException or Microsoft.Data.Sqlite.SqliteException)
            {
                CrashReporter.Segnala(ex, "Migrazione dei dati nelle cartelle dei siti", fatale: false);
            }

            // 3. Auto-update zero-click (§6.1-vicies-septies): niente MainWindow finché il controllo — con
            //    timeout breve, mai bloccante oltre pochi secondi — non è concluso.
            bool aggiornamentoAvviato = false;
            try
            {
                aggiornamentoAvviato = await AutoUpdateService.VerificaEAggiornaAsync(new Progress<string>(splash.SetStatus));
            }
            catch
            {
                // Difesa ulteriore anche se AutoUpdateService non dovrebbe mai propagare: un controllo
                // di aggiornamento silenzioso non deve mai impedire l'avvio normale dell'app.
            }

            if (aggiornamentoAvviato)
            {
                // Il nuovo eseguibile è già scaricato e l'helper di sostituzione è già stato avviato:
                // libera subito il mutex, così quando l'helper riavvia il binario aggiornato (dopo aver
                // atteso la fine di QUESTO processo) trova il nome libero e diventa lui l'istanza
                // primaria, invece di attivare una finestra che sta per sparire.
                _singleInstanceGuard.Dispose();
                Shutdown();
                return;
            }
        }
        finally
        {
            splash.Close();
        }

        MouseWheelScrollBehavior.InitializeGlobalMouseWheelHandler();

        // Il tema dell'ultima volta (chiaro o scuro) prima che esista una finestra: nessun lampo di bianco all'apertura.
        GestoreTema.Corrente.ApplicaPreferenza();

        // La finestra della shell, costruita dall'elenco dei siti: barra laterale, barra di stato e pagine vengono dal sito
        // attivo, che parte subito dopo Show (AvviaSitoAsync).
        var finestraPrincipale = new MainWindow(SiteRegistry.Siti, GlobalPrefsStore.Predefinito,
            ShellViewModel.FormattaVersione(typeof(App).Assembly.GetName().Version));
        MainWindow = finestraPrincipale;
        _finestraPrincipale = finestraPrincipale;

        // OnMainWindowClose, non più OnLastWindowClose: la X ora nasconde MainWindow senza chiuderla, e
        // l'applicazione deve terminare quando — e solo quando — MainWindow viene chiusa davvero ("Esci
        // definitivamente", aggiornamento automatico, reset a fabbrica, chiusura della sessione di
        // Windows, "Termina attività"). Con OnLastWindowClose un'altra finestra rimasta aperta terrebbe in
        // vita un processo senza più finestra principale, con un'icona di notifica che non saprebbe più
        // cosa riaprire.
        ShutdownMode = ShutdownMode.OnMainWindowClose;

        _trayIcon = CreaIconaNotifica(finestraPrincipale);
        finestraPrincipale.NascondiAllaChiusura = _trayIcon != null;
        finestraPrincipale.NascostaInBackground += OnFinestraNascostaInBackground;

        // Le notifiche dei siti, già nel centro notifiche con il prefisso del sito: anche come avviso di Windows, che porta
        // con sé la voce del centro (al clic si sa da quale sito viene e che cosa aprire).
        finestraPrincipale.NotificaAggiunta += (_, voce) => _trayIcon?.MostraNotifica(voce.Titolo, voce.Testo, contesto: voce);

        finestraPrincipale.Show();

        // Dopo Show, non prima: una richiesta arrivata mentre l'avvio era ancora in corso (doppio clic
        // ripetuto durante lo splash) resta in attesa nell'evento di sistema e viene consegnata qui, con
        // la finestra già pronta a riceverla. La richiesta arriva su un thread del pool: va riportata
        // sul thread UI.
        _singleInstanceGuard.ListenForActivationRequests(
            () => Dispatcher.InvokeAsync(finestraPrincipale.MostraInPrimoPiano));

        // Il sito attivo (l'ultimo scelto, o il primo dell'elenco): pagine, servizi in background e notifiche sono suoi.
        // Un errore nell'attivazione resta nel log: la cornice mostra ciò che il sito riesce a dare.
        await finestraPrincipale.AvviaSitoAsync();
    }

    /// <summary>
    /// Clic su una notifica di Windows: la stessa voce del centro notifiche diventa letta, poi la finestra apre il punto
    /// giusto (<see cref="MainWindow.ApriDaNotificaAsync"/>, che prima passa al sito della notifica se è un altro) e
    /// torna in primo piano — in quest'ordine, così le evidenziazioni di VERIFICHE partono nell'istante in cui la finestra
    /// diventa attiva, sotto gli occhi dell'utente. L'avviso "ancora attivo" non ha contesto: riapre semplicemente la
    /// finestra.
    /// </summary>
    private static async void OnNotificaCliccata(MainWindow finestraPrincipale, object? contesto)
    {
        try
        {
            if (contesto is Notifica notifica)
            {
                finestraPrincipale.Shell.Notifiche.SegnaLetta(notifica);
                await finestraPrincipale.ApriDaNotificaAsync(notifica);
            }
            finestraPrincipale.MostraInPrimoPiano();
        }
        catch (Exception ex)
        {
            CrashReporter.RegistraAnomalia("Clic su una notifica di Windows non gestito", ex);
        }
    }

    /// <summary>
    /// Crea l'icona nell'area di notifica e la collega alla finestra principale. Un fallimento qui non
    /// deve mai impedire l'avvio: viene registrato, e l'applicazione funziona come nelle versioni
    /// precedenti (la X chiude).
    /// </summary>
    private TrayIcon? CreaIconaNotifica(MainWindow finestraPrincipale)
    {
        try
        {
            var shell = finestraPrincipale.Shell;
            var icona = new TrayIcon(shell.SuggerimentoIcona, RisorsaIcona);

            // Il testo dell'icona segue il sito attivo (come il titolo della finestra) e le sue novità.
            shell.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName is nameof(ShellViewModel.SuggerimentoIcona) or null or "") icona.ImpostaTooltip(shell.SuggerimentoIcona);
            };
            icona.AperturaRichiesta += (_, _) => finestraPrincipale.MostraInPrimoPiano();
            icona.UscitaRichiesta += (_, _) => EsciDefinitivamente();
            icona.NotificaCliccata += (_, e) => OnNotificaCliccata(finestraPrincipale, e.Contesto);
            return icona;
        }
        catch (Exception ex)
        {
            CrashReporter.RegistraAnomalia("Icona nell'area di notifica non creata: la X chiuderà l'applicazione", ex);
            return null;
        }
    }

    private void OnFinestraNascostaInBackground(object? sender, EventArgs e)
    {
        if (_avvisoBackgroundMostrato) return;
        _avvisoBackgroundMostrato = true;

        _trayIcon?.MostraNotifica(
            "Personal Automation Tool è ancora attivo",
            "L'applicazione continua a funzionare in background. Fai clic sulla sua icona accanto all'orologio per riaprirla; " +
            "per chiuderla davvero usa \"Esci definitivamente\" dal menu del tasto destro.");
    }

    /// <summary>
    /// "Esci definitivamente" dal menu dell'icona di notifica: l'unico modo, per l'utente, di terminare
    /// l'applicazione. Se il sito attivo sta lavorando o ha modifiche non salvate chiede conferma; altrimenti esce
    /// subito. Lo spegnimento delle risorse vive in <see cref="OnExit"/>, così è identico per ogni percorso di uscita.
    /// </summary>
    private void EsciDefinitivamente()
    {
        if (_domandaUscitaAperta) return;
        if (_finestraPrincipale is { } finestra && DomandaUscita.Perdite(finestra.Shell.Modulo) is { } perdite)
        {
            _domandaUscitaAperta = true;
            try
            {
                finestra.MostraInPrimoPiano(); // ciò che manca da salvare è lì
                if (MessageBox.Show(DomandaUscita.Testo(perdite, null), "Esci definitivamente", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            }
            finally
            {
                _domandaUscitaAperta = false;
            }
        }
        Shutdown();
    }

    /// <summary>
    /// Carica esplicitamente all'avvio la libreria nativa <c>e_sqlite3</c> (SQLitePCLRaw), estratta dal
    /// bundle single-file. <c>Microsoft.Data.Sqlite</c> lo farebbe da sé alla prima connessione, ma lì un
    /// fallimento (DLL non estratta, bloccata da un antivirus) diventa una
    /// <c>TypeInitializationException</c> dentro un modulo qualsiasi, che <c>DatabaseManager</c> e
    /// <c>FlotteCache</c> inghiottono. Qui il problema compare subito, con il suo nome, nel log.
    /// Non fatale: le funzioni che non usano i database restano utilizzabili.
    /// </summary>
    private static void InizializzaSqliteNativo()
    {
        try
        {
            SQLitePCL.Batteries_V2.Init();

            // Init registra il provider; questa chiamata forza il caricamento reale della DLL nativa.
            _ = SQLitePCL.raw.sqlite3_libversion_number();
        }
        catch (Exception ex)
        {
            CrashReporter.Segnala(ex, "Inizializzazione del motore SQLite nativo (e_sqlite3)", fatale: false);
        }
    }

    /// <summary>
    /// Spegnimento ordinato, comune a ogni percorso di uscita ("Esci definitivamente", aggiornamento
    /// automatico, reset a fabbrica, errore fatale, chiusura della sessione di Windows). Arriva dopo che
    /// WPF ha già chiuso tutte le finestre — e con esse le viste di MainWindow, che hanno rilasciato le
    /// proprie risorse (<c>MainWindow.OnClosed</c>).
    ///
    /// <para>
    /// L'ordine: prima l'icona di notifica (sparisce subito, nessuna icona fantasma accanto all'orologio),
    /// poi il sito attivo — i suoi servizi (watcher, timer, Outlook) e le sue pagine —, poi le connessioni SQLite rimaste
    /// nel pool, per ultimo il mutex di istanza singola — finché non è rilasciato, una nuova istanza avviata in questo
    /// istante si limiterebbe a segnalare questa, che sta uscendo. Ogni passo è isolato: un errore in
    /// uno non deve saltare i successivi.
    /// </para>
    /// </summary>
    protected override void OnExit(ExitEventArgs e)
    {
        EseguiPassoDiChiusura("icona nell'area di notifica", () =>
        {
            _trayIcon?.Dispose();
            _trayIcon = null;
        });
        // Il sito attivo si ferma sul thread UI (le sue pagine sono oggetti WPF), con un tempo massimo: all'uscita non c'è
        // nulla da riprendere, e un servizio lento non deve trattenere il processo.
        EseguiPassoDiChiusura("sito attivo", () =>
        {
            if (_finestraPrincipale is not { } finestra) return;
            var attesa = finestra.Shell.Modulo?.OperazioneInCorso is null ? AttesaMassimaChiusuraSito : AttesaMassimaConLavoroInCorso;
            AttendiSulThreadUi(finestra.Shell.Siti.FermaAsync(), attesa);
        });
        EseguiPassoDiChiusura("connessioni SQLite", Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools);

        base.OnExit(e);

        EseguiPassoDiChiusura("istanza singola", () => _singleInstanceGuard?.Dispose());
    }

    /// <summary>
    /// Fa girare il dispatcher finché <paramref name="compito"/> non finisce, o al più per <paramref name="massimo"/>: le
    /// continuazioni del compito che tornano sul thread UI possono così eseguirsi, senza il blocco reciproco di un Wait.
    /// </summary>
    private static void AttendiSulThreadUi(Task compito, TimeSpan massimo)
    {
        if (compito.IsCompleted) return;

        var dispatcher = Dispatcher.CurrentDispatcher;
        var frame = new DispatcherFrame();
        compito.ContinueWith(_ => frame.Continue = false, TaskScheduler.Default);
        var scadenza = new DispatcherTimer(massimo, DispatcherPriority.Send, (_, _) => frame.Continue = false, dispatcher);
        scadenza.Start();
        try
        {
            Dispatcher.PushFrame(frame);
        }
        finally
        {
            scadenza.Stop();
        }

        if (!compito.IsCompleted)
            CrashReporter.RegistraAnomalia($"Chiusura dell'applicazione: il sito attivo non si è fermato entro {massimo.TotalSeconds:0} s");
    }

    private static void EseguiPassoDiChiusura(string passo, Action azione)
    {
        try
        {
            azione();
        }
        catch (Exception ex)
        {
            CrashReporter.RegistraAnomalia($"Chiusura dell'applicazione: rilascio di {passo} non riuscito", ex);
        }
    }
}
