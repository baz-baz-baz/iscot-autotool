using System;
using System.Threading.Tasks;
using System.Windows;
using System.Collections.Generic;
using PersonalAutomationTool.Core;
using PersonalAutomationTool.Core.Cantieri;
using PersonalAutomationTool.Core.Eventi;
using PersonalAutomationTool.Core.Notifiche;
using PersonalAutomationTool.Core.Sorgenti;
using PersonalAutomationTool.Modules.Verifiche;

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

    /// <summary>All'uscita, il tempo massimo concesso ai servizi del cantiere attivo per chiudersi (di solito istantaneo).</summary>
    private static readonly TimeSpan AttesaMassimaChiusuraCantiere = TimeSpan.FromSeconds(3);

    /// <summary>Sottoscrizioni al bus tenute dall'applicazione stessa, rilasciate in <see cref="OnExit"/>.</summary>
    private readonly List<IDisposable> _sottoscrizioni = [];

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
    /// quindi costruita <b>durante</b> il controllo aggiornamenti, prima di <c>AppConfig.Initialize()</c>.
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
            // 1. Cartelle dati e LOG & DUMP: prima di QUALUNQUE altra cosa (§5.8) e, soprattutto, prima
            //    di qualsiasi await — dopo il primo await l'ordine non sarebbe più garantito. Qui anche la
            //    migrazione dei file di Milano e il cantiere da aprire (DESIGN_CANTIERI.md §7.5–7.6).
            AppConfig.Initialize(ServiziCantieri.Crea);

            // 2. Motore SQLite nativo, con un fallimento visibile invece che inghiottito più tardi.
            InizializzaSqliteNativo();

            // 2-bis. Allineamento forzato della tabella anagrafica master (flotte) al seed incorporato in
            // questa release. Senza questo passo un aggiornamento tramite Auto-Updater lasciava intatto il
            // vecchio train_software.db già presente sul PC del tecnico — EstraiSeedMancanti (sopra, dentro
            // AppConfig.Initialize) scrive un seed solo se il file non esiste ancora. Deve girare dopo l'init
            // nativo di SQLite e prima di qualunque modulo (FlotteCache, DatabaseView) che legga il database.
            try
            {
                PersonalAutomationTool.Modules.Database.DatabaseSeedSyncService.SincronizzaAllAvvio();
            }
            catch (Exception ex)
            {
                CrashReporter.Segnala(ex, "Sincronizzazione seed database (DatabaseSeedSyncService)", fatale: false);
            }

            // 2-ter. Rubrica e destinatari predefiniti dalla cartella SharePoint condivisa (§6.1-sexagies-quinquies):
            // non sono più nell'eseguibile pubblico. In background, mai bloccante: un file OneDrive "solo online"
            // va scaricato, e senza rete il programma usa i dati già presenti sul PC.
            PersonalAutomationTool.Modules.Database.DatiCondivisiSharePoint.AvviaAggiornamento();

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

        // Sorgenti di variazione (§6.1-quinquagies di PROJECT_MEMORY.md), prima di MainWindow: HOME ed EXCEL si
        // sottoscrivono già nei loro costruttori. Di tutti i cantieri: FlotteCache, che ascolta il database e annuncia le
        // variazioni della tabella flotte, e la sorveglianza dei database condivisi. Del solo cantiere attivo: i suoi
        // servizi (per Milano configurazione, LOG & DUMP, tabulato REALTIME IMC, Outlook, VERIFICHE, percorsi Hitachi —
        // ServiziCantieri), che si fermano quando lo si lascia. L'avvio legge dal disco: in background, mai sul thread UI.
        _sottoscrizioni.Add(FlotteCache.Collega(EventBus.Predefinito));
        _ = Task.Run(() =>
        {
            try
            {
                MonitorDatabase.Avvia(AppPaths.DatabaseFolder, EventBus.Predefinito);
            }
            catch (Exception ex)
            {
                CrashReporter.RegistraAnomalia("Avvio della sorveglianza dei database non riuscito", ex);
            }
        });
        _ = AvviaCantiereAttivoAsync();

        // Il tema dell'ultima volta (chiaro o scuro) prima che esista una finestra: nessun lampo di bianco all'apertura.
        GestoreTema.Corrente.ApplicaPreferenza();

        var finestraPrincipale = new MainWindow();
        MainWindow = finestraPrincipale;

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

        finestraPrincipale.Show();

        // Dopo Show, non prima: una richiesta arrivata mentre l'avvio era ancora in corso (doppio clic
        // ripetuto durante lo splash) resta in attesa nell'evento di sistema e viene consegnata qui, con
        // la finestra già pronta a riceverla. La richiesta arriva su un thread del pool: va riportata
        // sul thread UI.
        _singleInstanceGuard.ListenForActivationRequests(
            () => Dispatcher.InvokeAsync(finestraPrincipale.MostraInPrimoPiano));

        // Fire-and-forget: idempotente (CREATE INDEX IF NOT EXISTS) e non deve ritardare
        // l'apertura della finestra principale.
        _ = Task.Run(FlotteCache.EnsureIndices);

        // Le notifiche di VERIFICHE e del Realtime: eventi di IMC AV Milano, che il bus consegna solo mentre Milano è il
        // cantiere attivo (DESIGN_CANTIERI.md §7.4), con il prefisso del cantiere nel titolo (§7.9). Il monitoraggio dei file
        // VERIFICHE parte con i servizi di Milano.
        _sottoscrizioni.Add(EventBus.Predefinito.Sottoscrivi<VerificheAggiornate>(evento =>
        {
            if (evento.DaNotificare is { } variazioni) OnVariazioniVerifiche(finestraPrincipale, evento.SiteId, variazioni);
        }));

        // Treni con verifiche aperte appena entrati in cantiere secondo il tabulato REALTIME IMC
        // (§6.1-quinquagies-octies): stessa notifica cliccabile, stesso lampeggio in barra.
        _sottoscrizioni.Add(EventBus.Predefinito.Sottoscrivi<TreniConVerificheEntrati>(evento =>
        {
            Notifica(evento.SiteId, evento.Titolo, evento.Testo, evento, IconeNotifica.Treno, TonoNotifica.Info);
            finestraPrincipale.SegnalaInBarra();
        }));

        // Nuovo Realtime scaricato da Outlook (lo scaricamento è solo automatico): notifica discreta, senza lampeggio in barra.
        _sottoscrizioni.Add(EventBus.Predefinito.Sottoscrivi<VerificaRealtimeOutlookConclusa>(evento =>
        {
            if (evento.Esito.NuovaVersione)
                Notifica(evento.SiteId, "Realtime aggiornato", evento.Esito.Messaggio, evento, IconeNotifica.Aggiorna, TonoNotifica.Neutro);
        }));

        // Il testo dell'icona accanto all'orologio segue il cantiere attivo, come il titolo della finestra.
        _sottoscrizioni.Add(EventBus.Predefinito.Sottoscrivi<CantiereCambiato>(evento =>
        {
            if (CatalogoCantieri.Trova(evento.A) is { } cantiere) _trayIcon?.ImpostaTooltip(cantiere.TitoloFinestra);
        }));
    }

    /// <summary>
    /// Variazioni reali nei file VERIFICHE: notifica di sistema cliccabile (il contesto ricorda che cosa
    /// aprire) e lampeggio del pulsante in barra delle applicazioni finché l'utente non porta
    /// l'applicazione in primo piano.
    /// </summary>
    private void OnVariazioniVerifiche(MainWindow finestraPrincipale, SiteId cantiere, VerificheVariazioni variazioni)
    {
        Notifica(cantiere, variazioni.Titolo, variazioni.Testo, variazioni, IconeNotifica.Verifiche, TonoNotifica.Primario);
        finestraPrincipale.SegnalaInBarra();
    }

    /// <summary>
    /// Avvia i servizi del cantiere aperto (l'ultimo scelto, o IMC AV Milano al primo avvio). Ogni servizio parte fuori
    /// dal thread UI e un servizio che non parte non ferma gli altri: l'errore va in <c>crash.log</c>.
    /// </summary>
    private static async Task AvviaCantiereAttivoAsync()
    {
        try
        {
            if (Core.Cantieri.CantiereManager.Corrente is { } cantieri) await cantieri.AvviaAsync();
        }
        catch (Exception ex)
        {
            CrashReporter.RegistraAnomalia("Avvio dei servizi del cantiere non riuscito", ex);
        }
    }

    /// <summary>
    /// Notifica di Windows e, la stessa, nel centro notifiche della finestra (la campanella): l'avviso di Windows
    /// sparisce dopo pochi secondi, la voce del centro resta per la sessione. Il titolo ha il prefisso del cantiere
    /// (es. <c>[IMC AV Milano]</c>, DESIGN_CANTIERI.md §7.9). L'avviso di Windows porta con sé la voce del centro: al clic
    /// si sa da quale cantiere viene e che cosa aprire, da una parte come dall'altra.
    /// </summary>
    private void Notifica(SiteId cantiere, string titolo, string testo, object contesto, string icona, TonoNotifica tono)
    {
        var voce = CentroNotifiche.Predefinito.Aggiungi(titolo, testo, icona, tono, contesto, cantiere: cantiere);
        _trayIcon?.MostraNotifica(voce.Titolo, testo, contesto: voce);
    }

    /// <summary>
    /// Clic su una notifica di Windows: la stessa voce del centro notifiche diventa letta, poi la finestra apre il punto
    /// giusto (<see cref="MainWindow.ApriDaNotificaAsync"/>, che prima passa al cantiere della notifica se è un altro) e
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
                CentroNotifiche.Predefinito.SegnaLetta(notifica);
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
            var cantiere = CantiereManager.Corrente?.Definizione ?? CatalogoCantieri.Predefinito;
            var icona = new TrayIcon(cantiere.TitoloFinestra, RisorsaIcona);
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
    /// l'applicazione. Non fa altro che chiedere la chiusura: lo spegnimento delle risorse vive in
    /// <see cref="OnExit"/>, così è identico per ogni percorso di uscita, non solo per questo.
    /// </summary>
    private void EsciDefinitivamente() => Shutdown();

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
    /// poi i watcher dei file (VERIFICHE, LOG &amp; DUMP) con i loro timer, poi le connessioni SQLite rimaste nel pool, per
    /// ultimo il mutex di istanza singola — finché non è rilasciato, una nuova istanza avviata in questo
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
        EseguiPassoDiChiusura("sottoscrizioni agli eventi", () =>
        {
            foreach (var sottoscrizione in _sottoscrizioni) sottoscrizione.Dispose();
            _sottoscrizioni.Clear();
        });
        // I servizi di Milano si rilasciano qui direttamente, senza attese: all'uscita non c'è nulla da riprendere e il
        // thread UI non deve restare bloccato. Sono tutti idempotenti, anche se Milano era già sospeso per un cambio.
        EseguiPassoDiChiusura("sorveglianza dei file VERIFICHE", () => VerificheViewModel.Instance?.FermaMonitoraggio());
        EseguiPassoDiChiusura("sorveglianza dei database", MonitorDatabase.Ferma);
        EseguiPassoDiChiusura("sorveglianza della configurazione", MonitorConfigurazione.Ferma);
        EseguiPassoDiChiusura("scaricamento del Realtime da Outlook", Core.RealtimeImc.ScaricatoreRealtimeImc.Ferma);
        EseguiPassoDiChiusura("sorveglianza del tabulato REALTIME IMC", Core.RealtimeImc.MonitorRealtimeImc.Ferma);
        EseguiPassoDiChiusura("sorveglianza di LOG & DUMP", AppWatcher.Stop);
        // Poi il cantiere attivo: annulla i lavori in corso (es. il controllo dei percorsi Hitachi) e chiude ciò che resta.
        EseguiPassoDiChiusura("servizi del cantiere attivo", () =>
        {
            if (Core.Cantieri.CantiereManager.Corrente is { } cantieri)
                Task.Run(cantieri.FermaAsync).Wait(AttesaMassimaChiusuraCantiere);
        });
        EseguiPassoDiChiusura("connessioni SQLite", Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools);

        base.OnExit(e);

        EseguiPassoDiChiusura("istanza singola", () => _singleInstanceGuard?.Dispose());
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
