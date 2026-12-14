using System;
using System.IO;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using PersonalAutomationTool.Core.Eventi;

namespace PersonalAutomationTool.Core.RealtimeImc
{
    /// <summary>Tempi e limiti dello scaricamento da Outlook; i test li accorciano.</summary>
    internal sealed record OpzioniScaricatoreRealtimeImc
    {
        /// <summary>Prima verifica dopo l'avvio: a finestra già aperta e sorveglianze già partite.</summary>
        public TimeSpan PrimaVerifica { get; init; } = TimeSpan.FromSeconds(20);

        /// <summary>Fra una verifica automatica e la successiva.</summary>
        public TimeSpan Intervallo { get; init; } = TimeSpan.FromMinutes(30);

        /// <summary>Dopo lo spostamento di LOG &amp; DUMP: il tempo che la migrazione notifichi tutti i moduli.</summary>
        public TimeSpan RitardoDopoCambioCartella { get; init; } = TimeSpan.FromSeconds(5);

        /// <summary>Oltre questo tempo una ricerca in Outlook bloccato si considera fallita (il thread resta in attesa da solo).</summary>
        public TimeSpan AttesaMassimaOutlook { get; init; } = TimeSpan.FromMinutes(2);

        /// <summary>Si guardano solo le mail ricevute nelle ultime ore indicate…</summary>
        public TimeSpan Finestra { get; init; } = TimeSpan.FromHours(72);

        /// <summary>…e al massimo questi elementi, dal più recente.</summary>
        public int ElementiMassimi { get; init; } = 100;

        /// <summary>Dove Outlook salva l'allegato prima del confronto: mai direttamente in LOG &amp; DUMP.</summary>
        public string CartellaTemporanea { get; init; } = Path.Combine(Path.GetTempPath(), "iscot-autotool-realtime");

        /// <summary>Sostituzione del PDF in LOG &amp; DUMP agganciato da un altro programma: tentativi e prima attesa.</summary>
        public int TentativiSostituzione { get; init; } = 5;
        public int AttesaInizialeSostituzioneMs { get; init; } = 250;

        public Func<DateTime> Adesso { get; init; } = () => DateTime.Now;
    }

    /// <summary>
    /// Scarica da Outlook il tabulato <c>REALTIME IMC AV Milano.pdf</c> e lo mette in LOG &amp; DUMP quando ne arriva una
    /// versione nuova (§6.1-sexagies-ter di PROJECT_MEMORY.md). Da lì lo legge <see cref="MonitorRealtimeImc"/>, come
    /// un file salvato a mano: questo servizio non tocca né il parser né lo stato del tabulato.
    /// <list type="bullet">
    /// <item><b>Quando</b>: una prima verifica <see cref="OpzioniScaricatoreRealtimeImc.PrimaVerifica"/> dopo l'avvio, poi
    /// ogni <see cref="OpzioniScaricatoreRealtimeImc.Intervallo"/> con un <see cref="PeriodicTimer"/> (nessun thread
    /// occupato fra una verifica e l'altra: CPU a riposo ≈ 0); poco dopo uno spostamento di LOG &amp; DUMP; a richiesta
    /// con "Aggiorna Realtime". Mai due verifiche insieme: quella chiesta mentre un'altra è in corso non parte.</item>
    /// <item><b>Outlook</b>: su un thread STA creato per la sola ricerca (<see cref="ISorgenteRealtimeOutlook"/>), che
    /// termina subito dopo; un Outlook che non risponde entro <see cref="OpzioniScaricatoreRealtimeImc.AttesaMassimaOutlook"/>
    /// non blocca nulla.</item>
    /// <item><b>Deduplica</b>: con i soli metadati della mail (<see cref="DeduplicaRealtimeOutlook"/>), poi con lo SHA-256:
    /// un allegato uguale al PDF già presente non viene riscritto.</item>
    /// <item><b>Scrittura atomica</b>: file temporaneo con un nome che il monitor ignora, nella stessa cartella, poi
    /// sostituzione con una rinomina (<c>MoveFileEx</c>): il monitor vede un'unica rinomina sul nome del tabulato e non
    /// legge mai un PDF a metà. La cartella si chiede a ogni scrittura: dopo uno spostamento si usa subito la nuova.</item>
    /// <item><b>Errori</b>: mai un'eccezione verso l'applicazione; ogni verifica scrive una riga in
    /// <see cref="RegistroRealtimeOutlook"/> e si riprova alla successiva.</item>
    /// </list>
    /// </summary>
    internal sealed class ScaricatoreRealtimeImc : IDisposable
    {
        // ── Istanza dell'applicazione ────────────────────────────────────────────

        private static readonly object _lockIstanza = new();
        private static ScaricatoreRealtimeImc? _istanza;

        /// <summary>
        /// Avvia il servizio dell'applicazione: Outlook vero, LOG &amp; DUMP di <see cref="LogDumpPathManager"/>, archivio e
        /// registro nella cartella dati. Non tocca il disco né Outlook: la prima verifica è fra qualche secondo.
        /// </summary>
        public static void Avvia(EventBus bus)
        {
            ArgumentNullException.ThrowIfNull(bus);
            var servizio = new ScaricatoreRealtimeImc(
                () => LogDumpPathManager.Corrente?.GetLogDumpDirectory(),
                new SorgenteOutlookRealtimeImc(),
                ArchivioRealtimeOutlook.Predefinito(),
                RegistroRealtimeOutlook.Predefinito(),
                bus);

            ScaricatoreRealtimeImc? vecchio;
            lock (_lockIstanza)
            {
                vecchio = _istanza;
                _istanza = servizio;
            }
            vecchio?.Dispose();
            servizio.Avvia();
        }

        public static void Ferma()
        {
            ScaricatoreRealtimeImc? servizio;
            lock (_lockIstanza)
            {
                servizio = _istanza;
                _istanza = null;
            }
            servizio?.Dispose();
        }

        /// <summary>"Aggiorna Realtime": una verifica subito. Si può attendere dal thread UI (il lavoro è altrove).</summary>
        public static Task<EsitoVerificaRealtimeOutlook> AggiornaOraAsync()
        {
            ScaricatoreRealtimeImc? servizio;
            lock (_lockIstanza) servizio = _istanza;
            return servizio is not null
                ? servizio.VerificaAsync(manuale: true)
                : Task.FromResult(new EsitoVerificaRealtimeOutlook(StatoVerificaRealtimeOutlook.Errore,
                    "Lo scaricamento automatico da Outlook non è attivo.", DateTime.Now, Manuale: true));
        }

        /// <summary>Durante lo spostamento di LOG &amp; DUMP (<see cref="OperazioniMigrazioneLogDump"/>): nessuna scrittura nella cartella.</summary>
        internal static void SospendiIstanza()
        {
            ScaricatoreRealtimeImc? servizio;
            lock (_lockIstanza) servizio = _istanza;
            servizio?.Sospendi();
        }

        internal static void RiprendiIstanza()
        {
            ScaricatoreRealtimeImc? servizio;
            lock (_lockIstanza) servizio = _istanza;
            servizio?.Riprendi();
        }

        // ── Servizio ─────────────────────────────────────────────────────────────

        private readonly Func<string?> _risolviCartella;
        private readonly ISorgenteRealtimeOutlook _sorgente;
        private readonly ArchivioRealtimeOutlook _archivio;
        private readonly RegistroRealtimeOutlook _registro;
        private readonly EventBus _bus;
        private readonly OpzioniScaricatoreRealtimeImc _opzioni;

        /// <summary>1 mentre una verifica è in corso (<c>isScanning</c>): la seconda non parte.</summary>
        private int _inCorso;

        /// <summary>Protegge la sola scrittura in LOG &amp; DUMP, così la sospensione può attenderne la fine.</summary>
        private readonly SemaphoreSlim _scrittura = new(1, 1);
        private volatile bool _sospeso;

        private readonly object _lock = new();
        private CancellationTokenSource? _arresto;
        private IDisposable? _sottoscrizione;
        private Thread? _threadOutlook;
        private bool _avviato;
        private bool _disposto;

        /// <summary>Ogni verifica conclusa, in qualunque modo. Per i test.</summary>
        internal event Action<EsitoVerificaRealtimeOutlook>? VerificaConclusa;

        internal ScaricatoreRealtimeImc(
            Func<string?> risolviCartella,
            ISorgenteRealtimeOutlook sorgente,
            ArchivioRealtimeOutlook archivio,
            RegistroRealtimeOutlook registro,
            EventBus bus,
            OpzioniScaricatoreRealtimeImc? opzioni = null)
        {
            _risolviCartella = risolviCartella ?? throw new ArgumentNullException(nameof(risolviCartella));
            _sorgente = sorgente ?? throw new ArgumentNullException(nameof(sorgente));
            _archivio = archivio ?? throw new ArgumentNullException(nameof(archivio));
            _registro = registro ?? throw new ArgumentNullException(nameof(registro));
            _bus = bus ?? throw new ArgumentNullException(nameof(bus));
            _opzioni = opzioni ?? new OpzioniScaricatoreRealtimeImc();
        }

        /// <summary>Avvia il ciclo delle verifiche automatiche e l'ascolto degli spostamenti di LOG &amp; DUMP. Idempotente.</summary>
        internal void Avvia()
        {
            CancellationToken token;
            lock (_lock)
            {
                if (_avviato || _disposto) return;
                _avviato = true;
                _arresto = new CancellationTokenSource();
                token = _arresto.Token;
                _sottoscrizione = _bus.Sottoscrivi<CartellaLogDumpCambiata>(
                    cambio => _ = VerificaDopoCambioCartellaAsync(token), Consegna.Immediata);
            }

            _ = Task.Run(() => CicloAsync(token));
        }

        private async Task CicloAsync(CancellationToken token)
        {
            try
            {
                await Task.Delay(_opzioni.PrimaVerifica, token).ConfigureAwait(false);
                using var timer = new PeriodicTimer(_opzioni.Intervallo);
                do
                {
                    await VerificaAsync(manuale: false).ConfigureAwait(false);
                }
                while (await timer.WaitForNextTickAsync(token).ConfigureAwait(false));
            }
            catch (OperationCanceledException)
            {
                // Chiusura dell'applicazione.
            }
            catch (Exception ex)
            {
                // VerificaAsync non lancia: arrivare qui è un difetto, che ferma solo le verifiche automatiche.
                CrashReporter.RegistraAnomalia("REALTIME IMC: ciclo dello scaricamento da Outlook interrotto", ex);
            }
        }

        private async Task VerificaDopoCambioCartellaAsync(CancellationToken token)
        {
            try
            {
                await Task.Delay(_opzioni.RitardoDopoCambioCartella, token).ConfigureAwait(false);
                await VerificaAsync(manuale: false).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Chiusura dell'applicazione.
            }
        }

        internal void Sospendi()
        {
            _sospeso = true;
            // Una scrittura già iniziata finisce (è questione di millisecondi); le successive vedono la sospensione.
            if (_scrittura.Wait(TimeSpan.FromSeconds(10))) _scrittura.Release();
        }

        internal void Riprendi() => _sospeso = false;

        /// <summary>
        /// Una verifica completa. Non lancia mai; l'esito va nel registro locale e sul bus
        /// (<see cref="VerificaRealtimeOutlookConclusa"/>). Il lavoro gira fuori dal thread chiamante.
        /// </summary>
        internal async Task<EsitoVerificaRealtimeOutlook> VerificaAsync(bool manuale)
        {
            if (Interlocked.CompareExchange(ref _inCorso, 1, 0) != 0)
            {
                return new EsitoVerificaRealtimeOutlook(StatoVerificaRealtimeOutlook.InCorso,
                    "È già in corso una verifica su Outlook: il risultato arriva fra poco.", _opzioni.Adesso(), manuale);
            }

            EsitoVerificaRealtimeOutlook esito;
            try
            {
                esito = await Task.Run(() => VerificaInternaAsync(manuale)).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                CrashReporter.RegistraAnomalia("REALTIME IMC: verifica su Outlook non riuscita", ex);
                esito = Esito(StatoVerificaRealtimeOutlook.Errore, manuale,
                    "Verifica su Outlook non riuscita per un errore imprevisto.", dettaglio: ex.GetType().Name + ": " + ex.Message);
            }
            finally
            {
                Volatile.Write(ref _inCorso, 0);
            }

            _registro.Scrivi(esito);
            _bus.Pubblica(new VerificaRealtimeOutlookConclusa(esito));
            try
            {
                VerificaConclusa?.Invoke(esito);
            }
            catch (Exception ex)
            {
                CrashReporter.RegistraAnomalia("REALTIME IMC: gestore dell'esito della verifica su Outlook non riuscito", ex);
            }
            return esito;
        }

        private async Task<EsitoVerificaRealtimeOutlook> VerificaInternaAsync(bool manuale)
        {
            if (_sospeso) return CartellaInSpostamento(manuale);

            string? cartella = RisolviCartella(out string? errore);
            if (cartella is null)
                return Esito(StatoVerificaRealtimeOutlook.CartellaLogDumpNonDisponibile, manuale,
                    "La cartella LOG & DUMP non è disponibile: si riprova alla prossima verifica.", dettaglio: errore);

            bool filePresente = File.Exists(Path.Combine(cartella, MonitorRealtimeImc.NomeFile));
            DatiRealtimeOutlook dati = _archivio.Carica();
            var parametri = new ParametriRicercaOutlook(
                MonitorRealtimeImc.NomeFile, dati.Sottocartella, _opzioni.Adesso() - _opzioni.Finestra, _opzioni.ElementiMassimi);

            Directory.CreateDirectory(_opzioni.CartellaTemporanea);
            PulisciTemporanei();
            string scaricato = Path.Combine(_opzioni.CartellaTemporanea, $"realtime-{Guid.NewGuid():N}.pdf");
            try
            {
                RicercaOutlook? ricerca = await CercaSuThreadStaAsync(parametri,
                    trovato => DeduplicaRealtimeOutlook.Decidi(trovato, dati.UltimaVersione, filePresente) == DecisioneAllegatoRealtime.Scarica,
                    scaricato).ConfigureAwait(false);

                if (ricerca is null)
                    return Esito(StatoVerificaRealtimeOutlook.OutlookNonDisponibile, manuale,
                        "Outlook non risponde: si riprova alla prossima verifica.",
                        dettaglio: $"nessuna risposta entro {_opzioni.AttesaMassimaOutlook.TotalSeconds:0} s");

                return ricerca.Stato switch
                {
                    StatoRicercaOutlook.OutlookNonDisponibile => Esito(StatoVerificaRealtimeOutlook.OutlookNonDisponibile, manuale,
                        "Outlook non è aperto o non risponde: aprilo per scaricare il Realtime. Si riprova alla prossima verifica.",
                        dettaglio: ricerca.Dettaglio),
                    StatoRicercaOutlook.SoloNuovoOutlook => Esito(StatoVerificaRealtimeOutlook.OutlookNonDisponibile, manuale,
                        "È aperto solo il nuovo Outlook, che non lascia leggere la posta ad altri programmi: per scaricare il Realtime " +
                        "serve Outlook classico aperto. Si riprova alla prossima verifica.",
                        dettaglio: ricerca.Dettaglio),
                    StatoRicercaOutlook.CartellaNonTrovata => Esito(StatoVerificaRealtimeOutlook.CartellaOutlookNonTrovata, manuale,
                        $"In Posta in arrivo non c'è la cartella «{dati.Sottocartella}» indicata in {ArchivioRealtimeOutlook.NomeFile}.",
                        dettaglio: ricerca.Dettaglio),
                    StatoRicercaOutlook.NessunAllegato => Esito(StatoVerificaRealtimeOutlook.NessunAllegato, manuale,
                        $"Nessuna mail delle ultime {_opzioni.Finestra.TotalHours:0} ore con {MonitorRealtimeImc.NomeFile}.",
                        dettaglio: ricerca.Dettaglio),
                    _ when ricerca.Allegato is null => Esito(StatoVerificaRealtimeOutlook.Errore, manuale,
                        "Risposta di Outlook incompleta: si riprova alla prossima verifica.", dettaglio: ricerca.Dettaglio),
                    _ when !ricerca.Salvato => Esito(StatoVerificaRealtimeOutlook.GiaAggiornato, manuale,
                        $"Il Realtime in LOG & DUMP è già l'ultimo arrivato (mail del {DeduplicaRealtimeOutlook.Quando(ricerca.Allegato.Ricevuta)}).",
                        ricerca.Allegato.Ricevuta, ricerca.Dettaglio),
                    _ => Installa(ricerca.Allegato, scaricato, manuale),
                };
            }
            finally
            {
                EliminaSenzaErrori(scaricato);
            }
        }

        /// <summary>
        /// Allegato appena salvato da Outlook in <paramref name="scaricato"/>: controllo che sia un PDF, impronta, confronto
        /// con il PDF presente e, se è diverso, sostituzione atomica in LOG &amp; DUMP.
        /// </summary>
        private EsitoVerificaRealtimeOutlook Installa(AllegatoRealtimeOutlook allegato, string scaricato, bool manuale)
        {
            string quando = DeduplicaRealtimeOutlook.Quando(allegato.Ricevuta);
            byte[] contenuto;
            try
            {
                contenuto = File.ReadAllBytes(scaricato);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return Esito(StatoVerificaRealtimeOutlook.Errore, manuale,
                    "Outlook non ha salvato l'allegato: si riprova alla prossima verifica.", allegato.Ricevuta, ex.Message);
            }

            if (!EPdf(contenuto))
            {
                return Esito(StatoVerificaRealtimeOutlook.Errore, manuale,
                    $"L'allegato della mail del {quando} non è un PDF valido: il Realtime in LOG & DUMP resta quello di prima.",
                    allegato.Ricevuta, $"{contenuto.Length} byte");
            }

            string impronta = Convert.ToHexString(SHA256.HashData(contenuto));
            var versione = new VersioneRealtimeScaricata(allegato.EntryId, allegato.Ricevuta, allegato.Dimensione, impronta, _opzioni.Adesso());

            _scrittura.Wait();
            try
            {
                if (_sospeso) return CartellaInSpostamento(manuale);

                // Di nuovo, sotto il semaforo: se LOG & DUMP è stata spostata durante la ricerca, si scrive nella nuova.
                string? cartella = RisolviCartella(out string? errore);
                if (cartella is null)
                    return Esito(StatoVerificaRealtimeOutlook.CartellaLogDumpNonDisponibile, manuale,
                        "La cartella LOG & DUMP non è disponibile: si riprova alla prossima verifica.", allegato.Ricevuta, errore);

                string destinazione = Path.Combine(cartella, MonitorRealtimeImc.NomeFile);
                if (ImprontaFile(destinazione) == impronta)
                {
                    SalvaVersione(versione);
                    return Esito(StatoVerificaRealtimeOutlook.StessoContenuto, manuale,
                        $"La mail del {quando} contiene lo stesso Realtime già presente in LOG & DUMP: file non riscritto.",
                        allegato.Ricevuta, $"SHA-256 {impronta[..12]}…");
                }

                // Il "~" iniziale e l'estensione diversa: il watcher del monitor (filtrato sul nome esatto) lo ignora e
                // vede solo la rinomina finale. Stessa cartella, quindi stessa unità: la rinomina è atomica.
                string temporaneo = Path.Combine(cartella, "~" + MonitorRealtimeImc.NomeFile + ".scaricamento");
                try
                {
                    File.WriteAllBytes(temporaneo, contenuto);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    EliminaSenzaErrori(temporaneo);
                    return Esito(StatoVerificaRealtimeOutlook.Errore, manuale,
                        "Scrittura in LOG & DUMP non riuscita: si riprova alla prossima verifica.", allegato.Ricevuta, ex.Message);
                }

                try
                {
                    SostituisciConRiprove(temporaneo, destinazione);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    EliminaSenzaErrori(temporaneo);
                    string motivo = EBloccato(ex)
                        ? $"{MonitorRealtimeImc.NomeFile} in LOG & DUMP è aperto in un altro programma: chiudilo, si riprova alla prossima verifica."
                        : "Scrittura in LOG & DUMP non riuscita: si riprova alla prossima verifica.";
                    return Esito(StatoVerificaRealtimeOutlook.Errore, manuale, motivo, allegato.Ricevuta, ex.Message);
                }

                SalvaVersione(versione);
                return Esito(StatoVerificaRealtimeOutlook.Scaricato, manuale,
                    $"Nuovo {MonitorRealtimeImc.NomeFile} scaricato da Outlook (mail del {quando}).",
                    allegato.Ricevuta, $"{contenuto.Length} byte, SHA-256 {impronta[..12]}…");
            }
            finally
            {
                _scrittura.Release();
            }
        }

        /// <summary>
        /// Rinomina <paramref name="temporaneo"/> sopra <paramref name="destinazione"/> (<c>MoveFileEx</c> con sostituzione:
        /// nella stessa cartella è atomica). Se il PDF è aperto in un programma che non concede la cancellazione (un lettore
        /// PDF, la sincronizzazione di OneDrive per un attimo) Windows risponde "accesso negato" o "violazione di
        /// condivisione": si riprova con attese crescenti, poi l'eccezione arriva al chiamante.
        /// </summary>
        private void SostituisciConRiprove(string temporaneo, string destinazione)
        {
            int attesa = _opzioni.AttesaInizialeSostituzioneMs;
            for (int tentativo = 1; ; tentativo++)
            {
                try
                {
                    File.Move(temporaneo, destinazione, overwrite: true);
                    return;
                }
                catch (Exception ex) when (EBloccato(ex) && tentativo < _opzioni.TentativiSostituzione)
                {
                    Thread.Sleep(attesa);
                    attesa *= 2;
                }
            }
        }

        private static bool EBloccato(Exception ex) => ex is UnauthorizedAccessException || FileOperationRetry.IsSharingViolation(ex);

        /// <summary>
        /// Esegue la ricerca su un thread STA creato apposta (in background, priorità bassa). Null se Outlook non risponde
        /// entro il tempo massimo: il thread resta in attesa da solo e, finché non finisce, non se ne apre un altro.
        /// </summary>
        private async Task<RicercaOutlook?> CercaSuThreadStaAsync(
            ParametriRicercaOutlook parametri, Func<AllegatoRealtimeOutlook, bool> daScaricare, string percorsoFile)
        {
            var risultato = new TaskCompletionSource<RicercaOutlook>(TaskCreationOptions.RunContinuationsAsynchronously);
            var thread = new Thread(() =>
            {
                try
                {
                    risultato.TrySetResult(_sorgente.Cerca(parametri, daScaricare, percorsoFile));
                }
                catch (Exception ex)
                {
                    risultato.TrySetException(ex);
                }
            })
            {
                IsBackground = true,
                Name = "Realtime da Outlook (STA)",
                Priority = ThreadPriority.BelowNormal,
            };
            thread.SetApartmentState(ApartmentState.STA);

            lock (_lock)
            {
                if (_threadOutlook is { IsAlive: true })
                    return new RicercaOutlook(StatoRicercaOutlook.OutlookNonDisponibile,
                        Dettaglio: "la ricerca precedente aspetta ancora una risposta da Outlook");
                _threadOutlook = thread;
            }

            thread.Start();
            try
            {
                return await risultato.Task.WaitAsync(_opzioni.AttesaMassimaOutlook).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                return null;
            }
        }

        /// <summary>
        /// Toglie gli allegati rimasti nella cartella temporanea: quelli salvati da una ricerca che Outlook ha completato
        /// dopo il tempo massimo, quando nessuno li aspettava più. Una sola verifica alla volta: nessuno li sta usando.
        /// </summary>
        private void PulisciTemporanei()
        {
            try
            {
                foreach (string file in Directory.EnumerateFiles(_opzioni.CartellaTemporanea, "realtime-*.pdf"))
                    EliminaSenzaErrori(file);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Cartella temporanea non leggibile: i file restano a Windows.
            }
        }

        private string? RisolviCartella(out string? errore)
        {
            try
            {
                string? cartella = _risolviCartella();
                errore = string.IsNullOrWhiteSpace(cartella) ? "percorso non configurato" : null;
                return string.IsNullOrWhiteSpace(cartella) ? null : cartella;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                errore = ex.Message;
                return null;
            }
        }

        /// <summary>SHA-256 del PDF presente in LOG &amp; DUMP; null se manca o non si riesce a leggere (allora si sostituisce).</summary>
        private static string? ImprontaFile(string percorso)
        {
            try
            {
                if (!File.Exists(percorso)) return null;
                using var copia = LetturaFileCondivisa.CopiaInMemoria(percorso);
                return Convert.ToHexString(SHA256.HashData(copia));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return null;
            }
        }

        private void SalvaVersione(VersioneRealtimeScaricata versione)
        {
            try
            {
                _archivio.SalvaUltimaVersione(versione);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Senza archivio la prossima mail uguale viene riscaricata e confrontata: nessun danno, solo lavoro in più.
                _registro.Scrivi(Esito(StatoVerificaRealtimeOutlook.Errore, manuale: false,
                    $"{ArchivioRealtimeOutlook.NomeFile} non aggiornato.", versione.Ricevuta, ex.Message));
            }
        }

        /// <summary>Un PDF comincia con "%PDF-" (eventualmente dopo qualche byte, che i lettori tollerano entro 1 KB).</summary>
        internal static bool EPdf(ReadOnlySpan<byte> contenuto)
        {
            ReadOnlySpan<byte> firma = "%PDF-"u8;
            return contenuto.Length > firma.Length && contenuto[..Math.Min(contenuto.Length, 1024)].IndexOf(firma) >= 0;
        }

        private EsitoVerificaRealtimeOutlook CartellaInSpostamento(bool manuale) =>
            Esito(StatoVerificaRealtimeOutlook.CartellaLogDumpNonDisponibile, manuale,
                "È in corso lo spostamento della cartella LOG & DUMP: si riprova quando è terminato.");

        private EsitoVerificaRealtimeOutlook Esito(
            StatoVerificaRealtimeOutlook stato, bool manuale, string messaggio, DateTime? ricevuta = null, string? dettaglio = null) =>
            new(stato, messaggio, _opzioni.Adesso(), manuale, ricevuta, dettaglio);

        private static void EliminaSenzaErrori(string percorso)
        {
            try
            {
                File.Delete(percorso);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Un temporaneo rimasto si sovrascrive alla prossima verifica (o lo pulisce Windows, in %TEMP%).
            }
        }

        public void Dispose()
        {
            CancellationTokenSource? arresto;
            IDisposable? sottoscrizione;
            lock (_lock)
            {
                if (_disposto) return;
                _disposto = true;
                arresto = _arresto;
                sottoscrizione = _sottoscrizione;
                _arresto = null;
                _sottoscrizione = null;
            }

            sottoscrizione?.Dispose();
            if (arresto is not null)
            {
                arresto.Cancel();
                arresto.Dispose();
            }
        }
    }
}
