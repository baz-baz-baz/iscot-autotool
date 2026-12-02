using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using PersonalAutomationTool.Core.Eventi;

namespace PersonalAutomationTool.Core.RealtimeImc
{
    /// <summary>Come si è conclusa un'elaborazione del tabulato. Per la diagnostica e i test.</summary>
    internal enum EsitoElaborazioneRealtimeImc
    {
        /// <summary>Contenuto nuovo: stato aggiornato, evento pubblicato, riga nel registro.</summary>
        Pubblicato,

        /// <summary>Stessa impronta dell'ultimo file elaborato: nulla da fare.</summary>
        Invariato,

        /// <summary>Il file non c'è (ancora, o non più): resta valido l'ultimo tabulato letto.</summary>
        FileAssente,

        /// <summary>Il PDF si apre ma non contiene le tabelle: segnalato una volta per contenuto.</summary>
        NonRiconosciuto,

        /// <summary>Lettura fallita anche dopo le riprove, su un file fermo: si riproverà al prossimo evento del file.</summary>
        Fallito,

        /// <summary>
        /// Il file è cambiato fra un tentativo e l'altro (una copia lenta, un salvataggio in corso): non è un
        /// errore e non si segnala. Ogni modifica ha già riarmato il debounce, quindi la lettura ripartirà da sola
        /// quando il file sarà fermo.
        /// </summary>
        InScrittura,

        /// <summary>Sorveglianza sospesa (spostamento di LOG &amp; DUMP in corso) o chiusa.</summary>
        Sospeso,
    }

    /// <summary>Tempi e dipendenze del monitor; i test li accorciano.</summary>
    internal sealed record OpzioniMonitorRealtimeImc
    {
        /// <summary>Silenzio dopo l'ultimo evento prima di leggere: un salvataggio produce una raffica di eventi.</summary>
        public TimeSpan Ritardo { get; init; } = TimeSpan.FromMilliseconds(600);

        /// <summary>Tentativi di lettura complessivi, il primo compreso.</summary>
        public int Tentativi { get; init; } = 5;

        /// <summary>Attesa fra un tentativo e il successivo (asincrona: nessun thread resta bloccato).</summary>
        public TimeSpan AttesaTraTentativi { get; init; } = TimeSpan.FromMilliseconds(300);

        public Func<DateTimeOffset> Adesso { get; init; } = () => DateTimeOffset.Now;

        /// <summary>Scrivere la riga di ogni lettura nel registro accanto al PDF.</summary>
        public bool ScriviRegistro { get; init; } = true;
    }

    /// <summary>
    /// Sorveglia <c>LOG &amp; DUMP\REALTIME IMC AV Milano.pdf</c> e, a ogni nuova versione, ne estrae il
    /// tabulato, lo mette in <see cref="StatoRealtimeImc"/> e pubblica
    /// <see cref="TabulatoRealtimeImcAggiornato"/> (§6.1-quinquagies-sexies di PROJECT_MEMORY.md).
    ///
    /// <para>
    /// <b>La cartella non è mai scritta nel codice.</b> Si chiede ogni volta a <see cref="LogDumpPathManager"/>
    /// (<c>GetLogDumpDirectory</c>, che ricrea anche la cartella se manca). Quando l'utente sposta LOG &amp;
    /// DUMP, l'evento <see cref="CartellaLogDumpCambiata"/> fa chiudere la sorveglianza della vecchia
    /// cartella, aprire quella della nuova e controllare subito se il file c'è già. In più, durante lo
    /// spostamento, <see cref="MigrazioneCartellaLogDump"/> sospende questo monitor insieme ad
    /// <see cref="AppWatcher"/>: un watcher aperto sulla vecchia cartella ne impedirebbe l'eliminazione.
    /// </para>
    ///
    /// <para>
    /// <b>Zero polling.</b> A riposo c'è solo un <see cref="FileSystemWatcher"/> in attesa nel sistema
    /// operativo, filtrato sul nome del tabulato (eventi Created, Changed, Renamed: Outlook e Windows
    /// sovrascrivono il file in modi diversi). Nessun timer periodico: l'unico timer è il debounce, che
    /// si arma solo dopo un evento.
    /// </para>
    ///
    /// <para>
    /// <b>Lettura.</b> Dopo <see cref="OpzioniMonitorRealtimeImc.Ritardo"/> di silenzio il file viene copiato in
    /// memoria con la condivisione più ampia (<see cref="LetturaFileCondivisa"/>: chi lo sta scrivendo non
    /// riceve mai "file in uso"). Un file ancora agganciato o a metà scrittura (PDF troncato, illeggibile)
    /// si riprova dopo una breve attesa asincrona. L'impronta SHA-256 dei byte ferma subito un file uguale
    /// all'ultimo già elaborato: un doppio evento non ricalcola nulla. Il monitor non sposta né cancella mai il
    /// file: chi lo produce lo sovrascrive sempre con lo stesso nome. Solo l'utente lo elimina, con "Cancella
    /// Realtime" (<see cref="CancellaTabulatoAsync"/>).
    /// </para>
    ///
    /// <para>
    /// Le elaborazioni sono serializzate: una nuova versione che arriva durante la lettura della
    /// precedente viene letta subito dopo, mai in parallelo.
    /// </para>
    /// </summary>
    public sealed class MonitorRealtimeImc : IDisposable
    {
        /// <summary>Il nome del tabulato, sempre questo. Il confronto ignora maiuscole e minuscole.</summary>
        public const string NomeFile = "REALTIME IMC AV Milano.pdf";

        // ── Istanza dell'applicazione ────────────────────────────────────────────

        private static readonly object _lockIstanza = new();
        private static MonitorRealtimeImc? _istanza;

        /// <summary>
        /// Avvia il monitor dell'applicazione sulla cartella LOG &amp; DUMP di <see cref="LogDumpPathManager.Corrente"/>.
        /// Tocca il disco: da chiamare fuori dal thread UI, dopo <c>AppConfig.Initialize()</c>.
        /// </summary>
        public static void Avvia(EventBus bus)
        {
            ArgumentNullException.ThrowIfNull(bus);

            var monitor = new MonitorRealtimeImc(
                () => LogDumpPathManager.Corrente?.GetLogDumpDirectory(), bus, StatoRealtimeImc.Predefinito);

            lock (_lockIstanza)
            {
                _istanza?.Dispose();
                _istanza = monitor;
            }

            monitor.Avvia();
        }

        /// <summary>Ferma il monitor dell'applicazione. Idempotente.</summary>
        public static void Ferma()
        {
            lock (_lockIstanza)
            {
                _istanza?.Dispose();
                _istanza = null;
            }
        }

        /// <summary>Per <see cref="MigrazioneCartellaLogDump"/>: rilascia la vecchia cartella. Senza monitor attivo non fa nulla.</summary>
        internal static void SospendiIstanza() => IstanzaCorrente()?.Sospendi();

        /// <summary>Per <see cref="MigrazioneCartellaLogDump"/>: torna a sorvegliare la cartella attuale. Senza monitor attivo non fa nulla.</summary>
        internal static void RiprendiIstanza() => IstanzaCorrente()?.Riprendi();

        internal static MonitorRealtimeImc? IstanzaCorrente()
        {
            lock (_lockIstanza) return _istanza;
        }

        /// <summary>
        /// "Cancella Realtime": elimina da LOG &amp; DUMP il tabulato e i suoi file di testo e toglie il tabulato
        /// dall'applicazione (<see cref="CancellazioneRealtimeImc"/>). Passa dal monitor dell'applicazione, che prima
        /// lascia finire una lettura in corso; senza monitor attivo agisce sulla cartella LOG &amp; DUMP attuale e
        /// sullo stato dell'applicazione. Gira su un thread del pool: si può attendere dal thread UI.
        /// </summary>
        public static Task<EsitoCancellazioneRealtimeImc> CancellaTabulatoAsync(EventBus bus)
        {
            ArgumentNullException.ThrowIfNull(bus);

            var monitor = IstanzaCorrente();
            if (monitor is not null) return Task.Run(() => monitor.CancellaAsync());

            return Task.Run(() => CancellazioneRealtimeImc.CancellaAsync(
                RisolviSenzaEccezioni(() => LogDumpPathManager.Corrente?.GetLogDumpDirectory()),
                StatoRealtimeImc.Predefinito, bus));
        }

        private static string? RisolviSenzaEccezioni(Func<string?> risolviCartella)
        {
            try
            {
                return risolviCartella();
            }
            catch (Exception ex)
            {
                CrashReporter.RegistraAnomalia("REALTIME IMC: cartella LOG & DUMP non risolta", ex);
                return null;
            }
        }

        // ── Monitor ──────────────────────────────────────────────────────────────

        private readonly Func<string?> _risolviCartella;
        private readonly EventBus _bus;
        private readonly StatoRealtimeImc _stato;
        private readonly OpzioniMonitorRealtimeImc _opzioni;
        private readonly Debouncer _debouncer;

        /// <summary>Una elaborazione (o una cancellazione) alla volta; protegge anche le impronte qui sotto.</summary>
        private readonly SemaphoreSlim _elaborazione = new(1, 1);
        private string? _ultimaImpronta;
        private string? _ultimaImprontaNonRiconosciuta;

        private readonly object _lock = new();
        private FileSystemWatcher? _watcher;
        private string? _cartella;
        private bool _sospeso;
        private bool _disposto;
        private IDisposable? _sottoscrizione;

        /// <summary>Ogni elaborazione conclusa, con il suo esito. Su un thread del pool. Per i test e la diagnostica.</summary>
        internal event Action<EsitoElaborazioneRealtimeImc>? ElaborazioneConclusa;

        /// <param name="risolviCartella">
        /// La cartella LOG &amp; DUMP attuale. Nell'applicazione è <c>LogDumpPathManager.GetLogDumpDirectory</c>;
        /// chiamata a ogni avvio o ripresa della sorveglianza, mai memorizzata una volta per tutte.
        /// </param>
        internal MonitorRealtimeImc(Func<string?> risolviCartella, EventBus bus, StatoRealtimeImc stato, OpzioniMonitorRealtimeImc? opzioni = null)
        {
            _risolviCartella = risolviCartella ?? throw new ArgumentNullException(nameof(risolviCartella));
            _bus = bus ?? throw new ArgumentNullException(nameof(bus));
            _stato = stato ?? throw new ArgumentNullException(nameof(stato));
            _opzioni = opzioni ?? new OpzioniMonitorRealtimeImc();
            _debouncer = new Debouncer(_opzioni.Ritardo, AvviaElaborazione,
                ex => CrashReporter.RegistraAnomalia("REALTIME IMC: avvio della lettura non riuscito", ex));
        }

        /// <summary>La cartella sorvegliata in questo momento; <see langword="null"/> se sospesa o non disponibile.</summary>
        internal string? CartellaSorvegliata
        {
            get { lock (_lock) return _watcher is null ? null : _cartella; }
        }

        /// <summary>
        /// Si mette in ascolto dei cambi di cartella, apre la sorveglianza e controlla subito il file. Tocca il
        /// disco: fuori dal thread UI.
        /// </summary>
        internal void Avvia()
        {
            var sottoscrizione = _bus.Sottoscrivi<CartellaLogDumpCambiata>(
                _ => Task.Run(Riprendi), Consegna.Immediata);

            lock (_lock)
            {
                if (_disposto)
                {
                    sottoscrizione.Dispose();
                    return;
                }
                _sottoscrizione = sottoscrizione;
            }

            Riprendi();
        }

        /// <summary>
        /// Chiude la sorveglianza e rilascia la cartella, poi attende la fine di una lettura già in corso
        /// (al massimo qualche secondo): finché è sospeso, il monitor non scrive nulla nella cartella.
        /// </summary>
        internal void Sospendi()
        {
            FileSystemWatcher? vecchio;
            lock (_lock)
            {
                _sospeso = true;
                vecchio = _watcher;
                _watcher = null;
            }

            Chiudi(vecchio);

            if (_elaborazione.Wait(TimeSpan.FromSeconds(10)))
                _elaborazione.Release();
        }

        /// <summary>
        /// Chiede la cartella attuale, la sorveglia (chiudendo la precedente, se diversa) e controlla subito
        /// se il file c'è già. Idempotente: sulla stessa cartella non riapre nulla.
        /// </summary>
        internal void Riprendi()
        {
            string? cartella;
            try
            {
                cartella = _risolviCartella();
            }
            catch (Exception ex)
            {
                CrashReporter.RegistraAnomalia("REALTIME IMC: cartella LOG & DUMP non risolta", ex);
                return;
            }

            FileSystemWatcher? vecchio = null;
            lock (_lock)
            {
                if (_disposto) return;
                _sospeso = false;

                bool giaSorvegliata = _watcher is not null && cartella is not null &&
                                      LogDumpPathManager.StessoPercorso(_cartella!, cartella);
                if (!giaSorvegliata)
                {
                    vecchio = _watcher;
                    _watcher = null;
                    _cartella = cartella;
                    if (!string.IsNullOrWhiteSpace(cartella))
                        _watcher = CreaWatcher(cartella);
                }
            }

            Chiudi(vecchio);

            // Subito, senza debounce: il file può essere già lì.
            AvviaElaborazione();
        }

        /// <summary>
        /// Watcher filtrato sul nome del tabulato. Il filtro di Windows ignora già maiuscole e minuscole; per
        /// le rinomine viene consegnato anche se cambia solo il vecchio nome, quindi il nome si ricontrolla.
        /// Chiamato sotto <see cref="_lock"/>.
        /// </summary>
        private FileSystemWatcher? CreaWatcher(string cartella)
        {
            try
            {
                var watcher = new FileSystemWatcher(cartella, NomeFile)
                {
                    IncludeSubdirectories = false,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.CreationTime,
                };
                watcher.Created += OnEvento;
                watcher.Changed += OnEvento;
                watcher.Renamed += OnEvento;
                watcher.Error += OnErrore;
                watcher.EnableRaisingEvents = true;
                return watcher;
            }
            catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or PlatformNotSupportedException)
            {
                // Cartella che non esiste e non si è potuta creare (unità scollegata): si riprova al prossimo
                // cambio di cartella o al prossimo avvio. Nessun tentativo periodico.
                CrashReporter.RegistraAnomalia($"REALTIME IMC: impossibile sorvegliare '{cartella}'", ex);
                return null;
            }
        }

        private static void Chiudi(FileSystemWatcher? watcher)
        {
            if (watcher is null) return;
            try
            {
                watcher.EnableRaisingEvents = false;
            }
            catch (Exception ex) when (ex is ObjectDisposedException or IOException)
            {
                // Già chiuso o cartella sparita: va comunque rilasciato qui sotto.
            }
            watcher.Dispose();
        }

        private void OnEvento(object sender, FileSystemEventArgs e)
        {
            if (!DalWatcherAttuale(sender)) return;

            // Created e Changed portano il nome del file, Renamed il nome nuovo: conta solo se è il tabulato.
            if (string.Equals(Path.GetFileName(e.Name), NomeFile, StringComparison.OrdinalIgnoreCase))
                _debouncer.Segnala();
        }

        private void OnErrore(object sender, ErrorEventArgs e)
        {
            if (!DalWatcherAttuale(sender)) return;

            string? cartella;
            lock (_lock)
            {
                cartella = _cartella;
                if (!ReferenceEquals(sender, _watcher)) return;
                _watcher = null;
            }
            Chiudi(sender as FileSystemWatcher);

            // Buffer esaurito o cartella sparita: gli eventi persi non si ricostruiscono. Si riapre la
            // sorveglianza (ricreando la cartella, se serve) e si rilegge il file.
            if (cartella is not null && Directory.Exists(cartella))
                CrashReporter.RegistraAnomalia($"REALTIME IMC: errore della sorveglianza su '{cartella}', la riapro", e.GetException());

            Task.Run(Riprendi);
        }

        private bool DalWatcherAttuale(object sender)
        {
            lock (_lock) return !_disposto && !_sospeso && ReferenceEquals(sender, _watcher);
        }

        // ── Elaborazione ─────────────────────────────────────────────────────────

        private void AvviaElaborazione() => _ = ElaboraAsync();

        /// <summary>Legge il tabulato se è cambiato. Non lancia mai: l'esito va a <see cref="ElaborazioneConclusa"/>.</summary>
        internal async Task<EsitoElaborazioneRealtimeImc> ElaboraAsync()
        {
            EsitoElaborazioneRealtimeImc esito;
            await _elaborazione.WaitAsync().ConfigureAwait(false);
            try
            {
                esito = await ElaboraInternoAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                esito = EsitoElaborazioneRealtimeImc.Fallito;
                CrashReporter.RegistraAnomalia("REALTIME IMC: lettura del tabulato non riuscita", ex);
                ScriviRegistro(RegistroLettureRealtimeImc.RigaErrore(_opzioni.Adesso(), NomeFile, ex, _stato.Ultimo));
            }
            finally
            {
                _elaborazione.Release();
            }

            try
            {
                ElaborazioneConclusa?.Invoke(esito);
            }
            catch (Exception ex)
            {
                CrashReporter.RegistraAnomalia("REALTIME IMC: gestore dell'esito non riuscito", ex);
            }
            return esito;
        }

        /// <summary>Chiamato con <see cref="_elaborazione"/> acquisito.</summary>
        private async Task<EsitoElaborazioneRealtimeImc> ElaboraInternoAsync()
        {
            string? cartella;
            lock (_lock)
            {
                if (_disposto || _sospeso) return EsitoElaborazioneRealtimeImc.Sospeso;
                cartella = _cartella;
            }

            string? percorso = cartella is null ? null : TrovaFile(cartella);
            if (percorso is null) return EsitoElaborazioneRealtimeImc.FileAssente;

            // Com'era il file a ogni tentativo: se cambia, qualcuno lo sta ancora scrivendo. I metadati si leggono
            // anche quando il contenuto è bloccato; l'impronta solo quando la copia riesce.
            var impronteViste = new HashSet<string>(StringComparer.Ordinal);
            var metadatiVisti = new HashSet<string>(StringComparer.Ordinal);
            bool StaCambiando() => impronteViste.Count > 1 || metadatiVisti.Count > 1;

            string? improntaSenzaTabelle = null;
            for (int tentativo = 1; ; tentativo++)
            {
                if (Metadati(percorso) is { } metadati) metadatiVisti.Add(metadati);
                try
                {
                    byte[] dati;
                    using (var copia = LetturaFileCondivisa.CopiaInMemoria(percorso))
                        dati = copia.ToArray();
                    DateTime ultimaModifica = File.GetLastWriteTime(percorso);

                    string impronta = Convert.ToHexString(SHA256.HashData(dati));
                    impronteViste.Add(impronta);
                    if (impronta == _ultimaImpronta || impronta == _ultimaImprontaNonRiconosciuta)
                        return EsitoElaborazioneRealtimeImc.Invariato;

                    ContenutoTabulatoRealtimeImc contenuto;
                    try
                    {
                        contenuto = ParserTabulatoRealtimeImc.Interpreta(dati);
                    }
                    catch (TabulatoNonRiconosciutoException) when (tentativo < _opzioni.Tentativi && impronta != improntaSenzaTabelle)
                    {
                        // Un PDF ancora in scrittura può aprirsi senza le pagine finali. Si rilegge: solo se i
                        // byte restano identici il file è davvero di un altro formato.
                        improntaSenzaTabelle = impronta;
                        await Task.Delay(_opzioni.AttesaTraTentativi).ConfigureAwait(false);
                        continue;
                    }
                    catch (TabulatoNonRiconosciutoException) when (StaCambiando())
                    {
                        // Tentativi finiti mentre il file cambiava ancora: lo rilegge il prossimo evento.
                        return EsitoElaborazioneRealtimeImc.InScrittura;
                    }
                    catch (TabulatoNonRiconosciutoException ex)
                    {
                        // Stesso contenuto, stesso esito: lo si segnala una volta sola.
                        _ultimaImprontaNonRiconosciuta = impronta;
                        CrashReporter.RegistraAnomalia($"REALTIME IMC: '{Path.GetFileName(percorso)}' non ha il formato atteso", ex);
                        ScriviRegistro(RegistroLettureRealtimeImc.RigaErrore(_opzioni.Adesso(), Path.GetFileName(percorso), ex, _stato.Ultimo));
                        return EsitoElaborazioneRealtimeImc.NonRiconosciuto;
                    }

                    var tabulato = new TabulatoRealtimeImc
                    {
                        NomeFile = Path.GetFileName(percorso),
                        Impronta = impronta,
                        UltimaModificaFile = ultimaModifica,
                        LettoAlle = _opzioni.Adesso(),
                        Righe = contenuto.Righe,
                        Annotazioni = contenuto.Annotazioni,
                    };

                    // Sospeso durante la lettura (spostamento di LOG & DUMP iniziato): non si scrive nella
                    // cartella che si sta copiando. L'impronta non viene memorizzata, quindi alla ripresa il
                    // file si rilegge da capo.
                    lock (_lock)
                    {
                        if (_disposto || _sospeso) return EsitoElaborazioneRealtimeImc.Sospeso;
                    }

                    _ultimaImpronta = impronta;
                    _ultimaImprontaNonRiconosciuta = null;
                    _stato.Imposta(tabulato);
                    _bus.Pubblica(new TabulatoRealtimeImcAggiornato(tabulato));
                    ScriviRegistro(RegistroLettureRealtimeImc.RigaLettura(tabulato));
                    return EsitoElaborazioneRealtimeImc.Pubblicato;
                }
                catch (Exception ex) when (tentativo < _opzioni.Tentativi && DaRiprovare(ex))
                {
                    await Task.Delay(_opzioni.AttesaTraTentativi).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
                {
                    // Sparito fra un tentativo e l'altro e non più tornato: resta valido l'ultimo tabulato.
                    return EsitoElaborazioneRealtimeImc.FileAssente;
                }
                catch (Exception ex) when (DaRiprovare(ex) && StaCambiando())
                {
                    // PDF incompleto o agganciato, ma ancora in movimento: una copia lenta, non un errore. Niente
                    // registro né anomalia; la prossima modifica (già avvenuta) fa ripartire la lettura.
                    return EsitoElaborazioneRealtimeImc.InScrittura;
                }
            }
        }

        /// <summary>Dimensione e ora di modifica, leggibili anche se il contenuto è bloccato; <see langword="null"/> se il file non c'è.</summary>
        private static string? Metadati(string percorso)
        {
            try
            {
                var info = new FileInfo(percorso);
                return info.Exists ? $"{info.Length}|{info.LastWriteTimeUtc.Ticks}" : null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return null;
            }
        }

        /// <summary>
        /// Vero per ciò che passa aspettando: file agganciato da chi lo scrive, assente per un istante fra
        /// due rinomine, oppure PDF incompleto che la libreria non riesce ad aprire. Non passano da soli un
        /// accesso negato o una cartella che non c'è più.
        /// </summary>
        private static bool DaRiprovare(Exception ex) =>
            ex is not (UnauthorizedAccessException or DirectoryNotFoundException or TabulatoNonRiconosciutoException or OutOfMemoryException);

        /// <summary>Il tabulato nella cartella, con il nome scritto come sul disco; <see langword="null"/> se non c'è.</summary>
        internal static string? TrovaFile(string cartella)
        {
            try
            {
                foreach (string file in Directory.EnumerateFiles(cartella, NomeFile, SearchOption.TopDirectoryOnly))
                {
                    if (string.Equals(Path.GetFileName(file), NomeFile, StringComparison.OrdinalIgnoreCase))
                        return file;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                // Cartella sparita o irraggiungibile: come un file assente.
            }
            return null;
        }

        // ── Cancella Realtime ────────────────────────────────────────────────────

        /// <summary>
        /// Elimina i file del Realtime (<see cref="CancellazioneRealtimeImc"/>) in mezzo alle elaborazioni, mai durante
        /// una: con <see cref="_elaborazione"/> acquisito il PDF non è aperto dal parser e il registro non viene
        /// scritto. Se il tabulato viene tolto, si dimenticano anche le impronte: lo stesso PDF rimesso nella cartella
        /// sarà letto come nuovo. Durante lo spostamento di LOG &amp; DUMP non tocca nulla.
        /// </summary>
        internal async Task<EsitoCancellazioneRealtimeImc> CancellaAsync(
            int tentativi = CancellazioneRealtimeImc.TentativiEliminazione,
            int attesaInizialeMs = CancellazioneRealtimeImc.AttesaInizialeMs)
        {
            await _elaborazione.WaitAsync().ConfigureAwait(false);
            try
            {
                lock (_lock)
                {
                    if (_disposto)
                        return new EsitoCancellazioneRealtimeImc { Impedimento = "La sorveglianza del Realtime è chiusa: nessun file è stato eliminato." };
                    if (_sospeso)
                        return new EsitoCancellazioneRealtimeImc { Impedimento = "È in corso lo spostamento della cartella LOG & DUMP: riprova quando è terminato. Nessun file è stato eliminato." };
                }

                return await CancellazioneRealtimeImc.CancellaAsync(
                    RisolviSenzaEccezioni(_risolviCartella), _stato, _bus, DimenticaImpronte, tentativi, attesaInizialeMs).ConfigureAwait(false);
            }
            finally
            {
                _elaborazione.Release();
            }
        }

        /// <summary>Chiamato con <see cref="_elaborazione"/> acquisito.</summary>
        private void DimenticaImpronte()
        {
            _ultimaImpronta = null;
            _ultimaImprontaNonRiconosciuta = null;
        }

        private void ScriviRegistro(string riga)
        {
            if (!_opzioni.ScriviRegistro) return;

            string? cartella;
            lock (_lock)
            {
                if (_disposto || _sospeso) return;
                cartella = _cartella;
            }
            if (cartella is not null) RegistroLettureRealtimeImc.Scrivi(cartella, riga);
        }

        public void Dispose()
        {
            FileSystemWatcher? watcher;
            IDisposable? sottoscrizione;
            lock (_lock)
            {
                if (_disposto) return;
                _disposto = true;
                watcher = _watcher;
                _watcher = null;
                sottoscrizione = _sottoscrizione;
                _sottoscrizione = null;
            }

            sottoscrizione?.Dispose();
            Chiudi(watcher);
            _debouncer.Dispose();
        }
    }
}
