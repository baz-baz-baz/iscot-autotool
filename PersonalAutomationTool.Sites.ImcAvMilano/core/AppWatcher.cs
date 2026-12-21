using System;
using System.IO;
using System.Threading.Tasks;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.Eventi;
using PersonalAutomationTool.Shell.Infrastruttura;

namespace PersonalAutomationTool.Sites.ImcAvMilano.Core
{
    /// <summary>
    /// Aggiornamento in tempo reale dei moduli che mostrano il contenuto di <c>LOG &amp; DUMP</c> (HOME,
    /// CARTELLE, PDF, EXCEL — §2.5 di PROJECT_MEMORY.md): un solo <see cref="FileSystemWatcher"/>
    /// ricorsivo, eventi raggruppati da un <see cref="Debouncer"/>, pubblicati come
    /// <see cref="LogDumpModificato"/> sul bus dell'applicazione (§6.1-quinquagies).
    ///
    /// <para>
    /// <b>Sprint 29 (§6.1-tricies-semel): perché nella 2.0.0 l'aggiornamento automatico non funzionava.</b>
    /// <c>Initialize</c> veniva chiamato dal costruttore di MainWindow, che nel pacchetto distribuito
    /// veniva costruita <b>prima</b> di <c>AppConfig.Initialize()</c> (vedi <c>App.OnStartup</c>). La
    /// cartella risultava quindi una stringa vuota, <c>Directory.CreateDirectory("")</c> lanciava, e il
    /// <c>catch</c> scriveva solo su <c>Debug</c>: nessun watcher, per tutta la sessione, senza alcun
    /// segno visibile. Da qui le tre regole di questa versione: una cartella vuota è un errore di
    /// programmazione e fa fallire subito l'avvio; ogni altro problema del watcher finisce nel log degli
    /// errori (<see cref="AnomalieMilano"/>); un watcher in errore si ricrea da solo.
    /// </para>
    /// </summary>
    public static class AppWatcher
    {
        /// <summary>
        /// Finestra di raggruppamento degli eventi (erano 300 ms). Dà a Excel, OneDrive e SharePoint il
        /// tempo di completare la scrittura — tipicamente file temporaneo, rinomina, rimozione — prima
        /// che i moduli rileggano la cartella.
        /// </summary>
        private static readonly TimeSpan RitardoDebounce = TimeSpan.FromMilliseconds(500);

        /// <summary>Attesa prima di ricreare un watcher andato in errore.</summary>
        private static readonly TimeSpan RitardoRiavvio = TimeSpan.FromSeconds(2);

        /// <summary>
        /// 64 KB, il massimo consentito da Windows (il default è 8 KB): una raffica di eventi — la copia
        /// di una cartella di log con migliaia di file — oltre il buffer viene persa (§6.5).
        /// </summary>
        private const int DimensioneBufferEventi = 64 * 1024;

        private static readonly object _lock = new();
        private static FileSystemWatcher? _watcher;
        private static Debouncer? _debouncer;
        private static string? _cartella;

        /// <summary>Dove pubblicare <see cref="LogDumpModificato"/>: <see cref="BusSostitutivo"/>, o il bus di Milano.</summary>
        internal static EventBus Bus => Volatile.Read(ref _busSostitutivo) ?? BusApplicazione.Predefinito;

        /// <summary>
        /// Solo per i test: un bus che consegna senza dispatcher WPF. <see langword="null"/> (sempre, in produzione) vuol dire
        /// il bus dell'attivazione in corso di Milano, letto a ogni notifica: dopo un cambio di sito è quello nuovo.
        /// </summary>
        internal static EventBus? BusSostitutivo
        {
            get => Volatile.Read(ref _busSostitutivo);
            set => Volatile.Write(ref _busSostitutivo, value);
        }
        private static EventBus? _busSostitutivo;

        /// <summary>Avvia la sorveglianza di <see cref="AppConfig.LogAndDumpFolder"/>.</summary>
        /// <exception cref="InvalidOperationException">Se <c>AppConfig.Initialize()</c> non è ancora stato chiamato.</exception>
        public static void Initialize() => Initialize(AppConfig.LogAndDumpFolder);

        internal static void Initialize(string cartella)
        {
            if (string.IsNullOrWhiteSpace(cartella))
            {
                // Esattamente il difetto della 2.0.0: fallire qui, rumorosamente, invece di spegnere
                // l'aggiornamento automatico in silenzio.
                throw new InvalidOperationException(
                    "AppWatcher: la cartella LOG & DUMP non è ancora stata risolta. " +
                    "AppConfig.Initialize() deve essere chiamato prima (PROJECT_MEMORY.md §5.8).");
            }

            lock (_lock)
            {
                FermaWatcher();
                _cartella = cartella;
                _debouncer ??= new Debouncer(RitardoDebounce, NotificaSottoscrittori,
                    ex => AnomalieMilano.Registra("AppWatcher: notifica di aggiornamento non riuscita", ex));
                AvviaWatcher();
            }
        }

        /// <summary>Ferma la sorveglianza e rilascia watcher e timer. Idempotente.</summary>
        public static void Stop()
        {
            lock (_lock)
            {
                FermaWatcher();
                _debouncer?.Dispose();
                _debouncer = null;
                _cartella = null;
            }
        }

        /// <summary>Da chiamare sotto <see cref="_lock"/>.</summary>
        private static void AvviaWatcher()
        {
            if (_cartella == null) return;

            try
            {
                if (!Directory.Exists(_cartella))
                {
                    Directory.CreateDirectory(_cartella);
                }

                var watcher = new FileSystemWatcher(_cartella)
                {
                    // Solo nomi di file e cartelle: sono gli unici filtri che producono Created, Deleted e
                    // Renamed, i soli eventi sottoscritti. LastWrite e CreationTime (presenti fino alla
                    // 2.0.0) generavano record "Changed" mai letti, che occupavano comunque il buffer
                    // interno e ne anticipavano l'esaurimento durante la copia dei log.
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName,
                    IncludeSubdirectories = true,
                    InternalBufferSize = DimensioneBufferEventi
                };

                watcher.Created += OnEvento;
                watcher.Deleted += OnEvento;
                watcher.Renamed += OnEvento;
                watcher.Error += OnErrore;
                watcher.EnableRaisingEvents = true;

                _watcher = watcher;
            }
            catch (Exception ex)
            {
                AnomalieMilano.Registra(
                    $"AppWatcher: impossibile sorvegliare '{_cartella}', aggiornamento automatico non attivo", ex);
            }
        }

        /// <summary>Da chiamare sotto <see cref="_lock"/>.</summary>
        private static void FermaWatcher()
        {
            if (_watcher == null) return;

            try
            {
                _watcher.EnableRaisingEvents = false;
                _watcher.Dispose();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"AppWatcher: rilascio del watcher non riuscito: {ex.Message}");
            }
            finally
            {
                _watcher = null;
            }
        }

        private static void OnEvento(object sender, FileSystemEventArgs e) => _debouncer?.Segnala();

        private static void OnErrore(object sender, ErrorEventArgs e)
        {
            // Due cause tipiche: buffer interno esaurito da una raffica (InternalBufferOverflowException)
            // o cartella non più raggiungibile (OneDrive in pausa, Desktop reindirizzato). In entrambi i
            // casi degli eventi sono andati persi e il watcher può aver smesso di notificare: si
            // ricaricano comunque i moduli e si ricrea il watcher.
            AnomalieMilano.Registra("AppWatcher: errore del FileSystemWatcher, riavvio in corso", e.GetException());
            _debouncer?.Segnala();
            _ = RiavviaAsync(sender as FileSystemWatcher);
        }

        private static async Task RiavviaAsync(FileSystemWatcher? watcherInErrore)
        {
            await Task.Delay(RitardoRiavvio).ConfigureAwait(false);

            lock (_lock)
            {
                // Nel frattempo Stop() o una nuova Initialize() hanno già sostituito il watcher.
                if (_cartella == null || !ReferenceEquals(_watcher, watcherInErrore)) return;

                FermaWatcher();
                AvviaWatcher();
            }
        }

        /// <summary>
        /// Una raffica di eventi su disco, già accorpata dal debounce, diventa un solo
        /// <see cref="LogDumpModificato"/>. Isolamento dei gestori (uno che fallisce non ferma gli altri e
        /// finisce in <c>crash.log</c>) e consegna sul thread UI li garantisce il bus.
        /// </summary>
        private static void NotificaSottoscrittori() => Bus.Pubblica(new LogDumpModificato());
    }
}
