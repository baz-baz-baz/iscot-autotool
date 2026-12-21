using System;
using System.IO;
using System.Threading;

namespace PersonalAutomationTool.Shell.Infrastruttura
{
    /// <summary>
    /// Pattern istanza singola: impedisce che l'applicazione si apra due volte e, quando l'utente la
    /// riavvia (icona sul Desktop, menu Start, doppio clic sull'eseguibile) mentre è già in esecuzione —
    /// visibile o nascosta nell'area di notifica — chiede all'istanza esistente di riaprire e portare in
    /// primo piano la propria finestra (§6.1-vicies-bis e §6.1-quadragies-octies di PROJECT_MEMORY.md).
    ///
    /// <para>
    /// <b>Due oggetti di sistema con nome, ciascuno con un solo compito.</b>
    /// <list type="bullet">
    /// <item>Un <see cref="Mutex"/> decide <i>chi</i> è l'istanza primaria. È l'unico meccanismo comune
    /// per cui il sistema operativo stesso garantisce l'atomicità "chi arriva prima vince": un file di
    /// lock lascia una finestra fra "controlla se esiste" e "crealo" in cui due istanze potrebbero
    /// passare entrambe.</item>
    /// <item>Un <see cref="EventWaitHandle"/> è il canale con cui la seconda istanza <i>sveglia</i> la
    /// prima. Fino alla 2.0.7 la seconda istanza cercava direttamente la finestra della prima tramite
    /// <c>Process.MainWindowHandle</c>; da quando la X nasconde la finestra nell'area di notifica invece
    /// di chiuderla, quel valore è <c>IntPtr.Zero</c> proprio nel caso più comune (Windows considera
    /// "finestra principale" solo una finestra visibile), e la riattivazione non avrebbe trovato nulla.
    /// L'evento non ha questo problema: la prima istanza lo ascolta per tutta la sua vita, qualunque sia
    /// lo stato della finestra, ed è lei — non un processo estraneo — a riaprirla.</item>
    /// </list>
    /// </para>
    ///
    /// <para>
    /// <b>Perché un evento e non una named pipe.</b> Il messaggio da trasmettere è uno solo e non ha
    /// contenuto ("fatti vedere"): un evento auto-reset è esattamente questo, senza protocollo, senza
    /// serializzazione, senza un server da tenere in ascolto su un thread dedicato, senza timeout di
    /// connessione da gestire. E ha una proprietà che una pipe non ha gratis: un segnale arrivato
    /// <b>prima</b> che la prima istanza inizi ad ascoltare (es. l'utente fa doppio clic una seconda volta
    /// mentre la prima è ancora sullo splash del controllo aggiornamenti) resta memorizzato nell'evento
    /// e viene consegnato appena l'ascolto parte, invece di andare perso.
    /// </para>
    ///
    /// <para>
    /// <b>L'evento viene creato <i>prima</i> del mutex, da entrambe le istanze.</b> Così chiunque trovi il
    /// mutex già preso ha la garanzia che l'evento esista già, creato dall'istanza primaria prima di
    /// prendere il mutex: non c'è un istante in cui la seconda istanza segnala un evento che la prima
    /// non ha ancora aperto (e che sparirebbe con la chiusura della seconda, l'ultima a tenerlo aperto).
    /// </para>
    ///
    /// <para>
    /// <b><c>Local\</c>, non <c>Global\</c>.</b> <c>Global\</c> renderebbe gli oggetti visibili a tutte le
    /// sessioni della macchina (utile solo su un server Terminal Services con più utenti connessi
    /// contemporaneamente) e in ambienti con criteri di sicurezza più stretti può sollevare
    /// <c>UnauthorizedAccessException</c> se un'istanza gira elevata e l'altra no. Questa applicazione
    /// gira su workstation d'officina con un tecnico per macchina, una sessione desktop alla volta
    /// (§3 di PROJECT_MEMORY.md): <c>Local\</c> — l'ambito è comunque quello dell'intera sessione di
    /// accesso, non del solo processo — copre esattamente il caso reale senza il rischio di
    /// <c>Global\</c>. I nomi sono fissi — un GUID generato una volta sola e scritto qui, non
    /// <c>Guid.NewGuid()</c> a runtime, che darebbe un nome diverso a ogni avvio.
    /// </para>
    /// </summary>
    public sealed class SingleInstanceGuard : IDisposable
    {
        private const string MutexName =
            @"Local\PersonalAutomationTool_SingleInstance_435588cb-eb87-4942-8d6a-5bb8a8f7672c";

        /// <summary>
        /// Suffisso del nome dell'evento di attivazione, derivato da quello del mutex. Deve essere
        /// diverso: mutex ed eventi condividono lo stesso spazio dei nomi del kernel, e aprire con lo
        /// stesso nome un oggetto di tipo diverso fallisce.
        /// </summary>
        internal const string SuffissoEventoAttivazione = "_Attivazione";

        private readonly object _lock = new();
        private Mutex? _mutex;
        private EventWaitHandle? _eventoAttivazione;
        private RegisteredWaitHandle? _ascolto;
        private bool _disposto;

        /// <summary>
        /// Vero se questo processo ha ottenuto il controllo esclusivo del mutex, cioè è la prima (e
        /// per ora unica) istanza. Se falso, un'altra istanza è già in esecuzione: il chiamante deve
        /// attivarla con <see cref="ActivateExistingInstance"/> e terminare senza proseguire l'avvio.
        /// </summary>
        public bool IsPrimaryInstance { get; }

        /// <summary>Costruttore di produzione: usa il nome fisso reale dell'applicazione.</summary>
        public SingleInstanceGuard() : this(MutexName)
        {
        }

        /// <summary>
        /// Accetta un nome di mutex esplicito solo per essere testabile senza collidere con
        /// un'istanza reale dell'applicazione eventualmente in esecuzione sulla stessa macchina —
        /// stesso trattamento già riservato a <c>RenamerLog</c> per lo stesso motivo. Nessun altro
        /// cambiamento di comportamento rispetto al costruttore di produzione.
        /// </summary>
        internal SingleInstanceGuard(string mutexName)
        {
            // 1. Prima l'evento (vedi il commento della classe sul perché dell'ordine). "Crea o apri":
            //    la stessa chiamata va bene sia per la primaria sia per la secondaria.
            try
            {
                _eventoAttivazione = new EventWaitHandle(false, EventResetMode.AutoReset,
                    mutexName + SuffissoEventoAttivazione);
            }
            catch (Exception ex) when (ex is WaitHandleCannotBeOpenedException or UnauthorizedAccessException or IOException)
            {
                // Non deve mai impedire l'avvio: senza evento resta valido il blocco delle istanze
                // multiple (il mutex), si perde solo la riattivazione della finestra esistente.
                _eventoAttivazione = null;
                CrashReporter.RegistraAnomalia("Istanza singola: evento di attivazione non creato", ex);
            }

            // 2. Poi il mutex, che decide chi è la primaria.
            try
            {
                _mutex = new Mutex(initiallyOwned: true, mutexName, out bool createdNew);
                IsPrimaryInstance = createdNew;
            }
            catch (AbandonedMutexException)
            {
                // L'istanza precedente deteneva il mutex ed è terminata senza rilasciarlo (crash,
                // terminazione da Task Manager, mancanza di corrente...). L'eccezione è solo un
                // avviso: concede comunque a questo processo la proprietà del mutex, quindi si
                // procede esattamente come se lo avesse creato lui — è di fatto l'unica istanza viva,
                // e la finestra dell'istanza precedente non esiste più da attivare.
                IsPrimaryInstance = true;
            }
        }

        /// <summary>
        /// Chiede all'istanza già in esecuzione di riaprire e portare in primo piano la propria finestra,
        /// ovunque si trovi (visibile, ridotta a icona, nascosta nell'area di notifica). Da chiamare solo
        /// quando <see cref="IsPrimaryInstance"/> è falso, <b>prima</b> di terminare questo processo.
        ///
        /// <para>
        /// <b>Il diritto al primo piano viene ceduto prima del segnale.</b> Windows impedisce a un
        /// processo in background di portare una propria finestra sopra quella in uso (regole
        /// anti-furto-focus): senza questo passo la prima istanza riuscirebbe solo a far lampeggiare la
        /// barra delle applicazioni. Questo processo invece, appena avviato dall'utente, quel diritto lo
        /// ha — e <see cref="NativeMethods.AllowSetForegroundWindow"/> è il modo documentato per passarlo.
        /// <see cref="NativeMethods.ASFW_ANY"/> perché il PID della prima istanza qui non è noto; il
        /// diritto vale comunque una sola volta e decade al primo input dell'utente.
        /// </para>
        /// </summary>
        /// <exception cref="InvalidOperationException">Se chiamato sull'istanza primaria.</exception>
        public void ActivateExistingInstance()
        {
            if (IsPrimaryInstance)
            {
                throw new InvalidOperationException(
                    "ActivateExistingInstance va chiamato solo da un'istanza secondaria.");
            }

            lock (_lock)
            {
                if (_disposto || _eventoAttivazione == null) return;

                NativeMethods.AllowSetForegroundWindow(NativeMethods.ASFW_ANY);
                _eventoAttivazione.Set();
            }
        }

        /// <summary>
        /// Avvia, sull'istanza primaria, l'ascolto delle richieste di attivazione inviate dalle istanze
        /// successive con <see cref="ActivateExistingInstance"/>. <paramref name="onActivationRequested"/>
        /// viene eseguita su un thread del pool, <b>non</b> sul thread UI: il chiamante deve consegnarla al
        /// dispatcher. Una richiesta arrivata prima di questa chiamata non va persa: viene consegnata
        /// subito. Più richieste ravvicinate possono essere consegnate come una sola.
        /// </summary>
        /// <exception cref="InvalidOperationException">Se chiamato su un'istanza secondaria, o due volte.</exception>
        /// <exception cref="ObjectDisposedException">Se la guardia è già stata rilasciata.</exception>
        public void ListenForActivationRequests(Action onActivationRequested)
        {
            ArgumentNullException.ThrowIfNull(onActivationRequested);

            if (!IsPrimaryInstance)
            {
                throw new InvalidOperationException(
                    "Solo l'istanza primaria può ascoltare le richieste di attivazione.");
            }

            lock (_lock)
            {
                ObjectDisposedException.ThrowIf(_disposto, this);
                if (_ascolto != null)
                {
                    throw new InvalidOperationException("L'ascolto delle richieste di attivazione è già avviato.");
                }

                if (_eventoAttivazione == null) return;

                // Nessun thread dedicato: il pool di sistema attende l'evento insieme a tutti gli altri
                // handle registrati, senza costo finché il segnale non arriva.
                _ascolto = ThreadPool.RegisterWaitForSingleObject(
                    _eventoAttivazione,
                    (_, _) => ConsegnaRichiesta(onActivationRequested),
                    state: null,
                    millisecondsTimeOutInterval: Timeout.Infinite,
                    executeOnlyOnce: false);
            }
        }

        /// <summary>
        /// Un'eccezione qui, su un thread del pool, terminerebbe l'intero processo: la richiesta di
        /// riattivazione non vale tanto. Finisce nel log degli errori, l'applicazione resta viva.
        /// </summary>
        private static void ConsegnaRichiesta(Action onActivationRequested)
        {
            try
            {
                onActivationRequested();
            }
            catch (Exception ex)
            {
                CrashReporter.RegistraAnomalia("Istanza singola: richiesta di attivazione non gestita", ex);
            }
        }

        /// <summary>
        /// Ferma l'ascolto, rilascia il mutex se questa istanza lo possiede, poi elimina entrambi gli
        /// oggetti. Da chiamare in <c>App.OnExit</c>: senza un rilascio esplicito il mutex si libera
        /// comunque quando il processo termina, ma solo dopo che il sistema operativo se ne accorge — con
        /// <c>ReleaseMutex</c> esplicito la finestra in cui una nuova istanza potrebbe trovarlo ancora
        /// occupato per un'uscita in corso si riduce a zero. Idempotente.
        /// </summary>
        public void Dispose()
        {
            lock (_lock)
            {
                if (_disposto) return;
                _disposto = true;

                // Per primo: da qui nessuna nuova richiesta deve raggiungere un'applicazione in chiusura.
                _ascolto?.Unregister(null);
                _ascolto = null;

                if (_mutex != null)
                {
                    try
                    {
                        if (IsPrimaryInstance) _mutex.ReleaseMutex();
                    }
                    catch (Exception ex)
                    {
                        System.Diagnostics.Debug.WriteLine($"Rilascio del mutex di istanza singola non riuscito: {ex.Message}");
                    }
                    finally
                    {
                        _mutex.Dispose();
                        _mutex = null;
                    }
                }

                _eventoAttivazione?.Dispose();
                _eventoAttivazione = null;
            }
        }
    }
}
