using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.Eventi;
using PersonalAutomationTool.Sites.ImcAvMilano.Modules.Verifiche;
using PersonalAutomationTool.Shell.Infrastruttura;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.Percorsi;

namespace PersonalAutomationTool.Sites.ImcAvMilano.Core.RealtimeImc
{
    /// <summary>Tempi e limiti dello scaricamento da Outlook; i test li accorciano.</summary>
    internal sealed record OpzioniScaricatoreRealtimeImc
    {
        /// <summary>Prima verifica dopo l'avvio: a finestra già aperta e sorveglianze già partite.</summary>
        public TimeSpan PrimaVerifica { get; init; } = TimeSpan.FromSeconds(20);

        /// <summary>Fra una verifica automatica e la successiva.</summary>
        public TimeSpan Intervallo { get; init; } = TimeSpan.FromMinutes(30);

        /// <summary>
        /// Dopo una verifica che non ha trovato il Realtime, fino alla successiva: ogni quanto guardare le cartelle aperte
        /// nelle finestre di Outlook (il gruppo in cui arriva, appena l'utente lo apre). Una manciata di chiamate a Outlook.
        /// </summary>
        public TimeSpan IntervalloCartelleAperte { get; init; } = TimeSpan.FromMinutes(2);

        /// <summary>Dopo lo spostamento di LOG &amp; DUMP: il tempo che la migrazione notifichi tutti i moduli.</summary>
        public TimeSpan RitardoDopoCambioCartella { get; init; } = TimeSpan.FromSeconds(5);

        /// <summary>Oltre questo tempo una ricerca in Outlook bloccato si considera fallita (il thread resta in attesa da solo).</summary>
        public TimeSpan AttesaMassimaOutlook { get; init; } = TimeSpan.FromMinutes(2);

        /// <summary>Si guardano solo le mail ricevute nelle ultime ore indicate…</summary>
        public TimeSpan Finestra { get; init; } = TimeSpan.FromHours(72);

        /// <summary>…e al massimo questi elementi, dal più recente.</summary>
        public int ElementiMassimi { get; init; } = 100;

        /// <summary>
        /// Dove Outlook salva l'allegato prima del confronto: mai direttamente in LOG &amp; DUMP. Nei file di lavoro di
        /// IMC AV Milano (<c>sites\imc_av_milano\temp\realtime</c>, AUDIT_SITI.md §7.6), non nel temporaneo di Windows.
        /// </summary>
        public string CartellaTemporanea { get; init; } = Path.Combine(PercorsiMilano.TempFolder, "realtime");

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
    /// <item><b>Quando</b>: solo da sé, senza pulsanti (§6.1-sexagies-octies). Una prima verifica
    /// <see cref="OpzioniScaricatoreRealtimeImc.PrimaVerifica"/> dopo l'avvio, poi ogni
    /// <see cref="OpzioniScaricatoreRealtimeImc.Intervallo"/> (nessun thread occupato fra una verifica e l'altra: CPU a
    /// riposo ≈ 0); poco dopo uno spostamento di LOG &amp; DUMP. Se una verifica non trova il Realtime, fino alla successiva
    /// si dà un'occhiata alle cartelle aperte in Outlook ogni <see cref="OpzioniScaricatoreRealtimeImc.IntervalloCartelleAperte"/>:
    /// così un gruppo appena aperto dall'utente viene imparato subito. Mai due verifiche insieme.</item>
    /// <item><b>Mai cancellato</b>: se Outlook non ha niente di nuovo, è chiuso o non risponde, il Realtime già in LOG &amp;
    /// DUMP resta com'è; lo sostituisce solo una versione nuova e valida.</item>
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

        /// <summary>1 mentre una verifica (o un'occhiata alle cartelle aperte) è in corso (<c>isScanning</c>): la seconda non parte.</summary>
        private int _inCorso;

        /// <summary>
        /// Cartelle aperte in Outlook già guardate senza trovarci il Realtime, per non riguardarle a ogni occhiata. Si
        /// svuota a ogni verifica completa: nel frattempo in un gruppo può essere arrivato.
        /// </summary>
        private readonly ConcurrentDictionary<string, byte> _cartelleGuardate = new(StringComparer.OrdinalIgnoreCase);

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
                while (true)
                {
                    var esito = await VerificaAsync().ConfigureAwait(false);
                    await AttendiProssimaVerificaAsync(esito, token).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException)
            {
                // Chiusura dell'applicazione.
            }
            catch (Exception ex)
            {
                // VerificaAsync non lancia: arrivare qui è un difetto, che ferma solo le verifiche automatiche.
                AnomalieMilano.Registra("REALTIME IMC: ciclo dello scaricamento da Outlook interrotto", ex);
            }
        }

        /// <summary>
        /// Fino alla prossima verifica: <see cref="OpzioniScaricatoreRealtimeImc.Intervallo"/>. Se l'ultima non ha trovato il
        /// Realtime, nel frattempo ogni <see cref="OpzioniScaricatoreRealtimeImc.IntervalloCartelleAperte"/> si guardano le
        /// cartelle aperte in Outlook: appena il Realtime compare in una nuova (l'utente ha aperto il gruppo in cui
        /// arriva), la si ricorda e la verifica parte subito. Fra un'attesa e l'altra nessun thread resta occupato.
        /// </summary>
        private async Task AttendiProssimaVerificaAsync(EsitoVerificaRealtimeOutlook esito, CancellationToken token)
        {
            bool guardaCartelleAperte = esito.Stato == StatoVerificaRealtimeOutlook.NessunAllegato &&
                _opzioni.IntervalloCartelleAperte > TimeSpan.Zero && _opzioni.IntervalloCartelleAperte < _opzioni.Intervallo;
            if (!guardaCartelleAperte)
            {
                await Task.Delay(_opzioni.Intervallo, token).ConfigureAwait(false);
                return;
            }

            TimeSpan resto = _opzioni.Intervallo;
            while (resto > TimeSpan.Zero)
            {
                TimeSpan pausa = resto < _opzioni.IntervalloCartelleAperte ? resto : _opzioni.IntervalloCartelleAperte;
                await Task.Delay(pausa, token).ConfigureAwait(false);
                resto -= pausa;
                if (resto > TimeSpan.Zero && await GuardaCartelleAperteAsync().ConfigureAwait(false)) return;
            }
        }

        /// <summary>
        /// Un'occhiata alle cartelle aperte nelle finestre di Outlook (<see cref="ISorgenteRealtimeOutlook.CercaCartelleAperte"/>).
        /// Vero se ne ha trovata, e ricordata, una nuova con il Realtime. Non parte durante una verifica e non lancia mai.
        /// </summary>
        internal async Task<bool> GuardaCartelleAperteAsync()
        {
            if (_sospeso || Interlocked.CompareExchange(ref _inCorso, 1, 0) != 0) return false;
            try
            {
                var parametri = Parametri(_archivio.Carica());
                // Le cartelle ricordate le guarda già ogni verifica; le altre una volta sola fino alla verifica successiva.
                Func<CartellaOutlook, bool> daGuardare = cartella =>
                    !parametri.CartelleRicordate.Any(r => r.Stessa(cartella)) &&
                    _cartelleGuardate.TryAdd(cartella.StoreId + "|" + cartella.EntryId, 0);

                var (stato, trovate) = await SuThreadStaAsync(() => _sorgente.CercaCartelleAperte(parametri, daGuardare)).ConfigureAwait(false);
                if (stato != EsitoThreadSta.Concluso || trovate is not { Count: > 0 }) return false;
                return RicordaCartelle(trovate, []);
            }
            catch (Exception ex)
            {
                AnomalieMilano.Registra("REALTIME IMC: occhiata alle cartelle aperte in Outlook non riuscita", ex);
                return false;
            }
            finally
            {
                Volatile.Write(ref _inCorso, 0);
            }
        }

        private ParametriRicercaOutlook Parametri(DatiRealtimeOutlook dati) =>
            new(MonitorRealtimeImc.NomeFile, _opzioni.Adesso() - _opzioni.Finestra, _opzioni.ElementiMassimi)
            {
                CartelleRicordate = dati.Cartelle,
            };

        /// <summary>Aggiorna le cartelle ricordate; vero se ne è stata aggiunta almeno una. Un archivio non scrivibile non ferma nulla.</summary>
        private bool RicordaCartelle(IReadOnlyList<CartellaOutlook> scoperte, IReadOnlyList<CartellaOutlook> sparite)
        {
            if (scoperte.Count == 0 && sparite.Count == 0) return false;
            try
            {
                return _archivio.AggiornaCartelle(scoperte, sparite) && scoperte.Count > 0;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _registro.Scrivi(Esito(StatoVerificaRealtimeOutlook.Errore,
                    $"{ArchivioRealtimeOutlook.NomeFile} non aggiornato con le cartelle dei gruppi.", dettaglio: ex.Message));
                return false;
            }
        }

        private async Task VerificaDopoCambioCartellaAsync(CancellationToken token)
        {
            try
            {
                await Task.Delay(_opzioni.RitardoDopoCambioCartella, token).ConfigureAwait(false);
                await VerificaAsync().ConfigureAwait(false);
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
        internal async Task<EsitoVerificaRealtimeOutlook> VerificaAsync()
        {
            if (Interlocked.CompareExchange(ref _inCorso, 1, 0) != 0)
            {
                return new EsitoVerificaRealtimeOutlook(StatoVerificaRealtimeOutlook.InCorso,
                    "È già in corso una verifica su Outlook: il risultato arriva fra poco.", _opzioni.Adesso());
            }

            EsitoVerificaRealtimeOutlook esito;
            try
            {
                esito = await Task.Run(VerificaInternaAsync).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                AnomalieMilano.Registra("REALTIME IMC: verifica su Outlook non riuscita", ex);
                esito = Esito(StatoVerificaRealtimeOutlook.Errore,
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
                AnomalieMilano.Registra("REALTIME IMC: gestore dell'esito della verifica su Outlook non riuscito", ex);
            }
            return esito;
        }

        private async Task<EsitoVerificaRealtimeOutlook> VerificaInternaAsync()
        {
            if (_sospeso) return CartellaInSpostamento();

            string? cartella = RisolviCartella(out string? errore);
            if (cartella is null)
                return Esito(StatoVerificaRealtimeOutlook.CartellaLogDumpNonDisponibile,
                    "La cartella LOG & DUMP non è disponibile: si riprova alla prossima verifica.", dettaglio: errore);

            bool filePresente = File.Exists(Path.Combine(cartella, MonitorRealtimeImc.NomeFile));
            DatiRealtimeOutlook dati = _archivio.Carica();
            var parametri = Parametri(dati);
            _cartelleGuardate.Clear();

            Directory.CreateDirectory(_opzioni.CartellaTemporanea);
            PulisciTemporanei();
            string scaricato = Path.Combine(_opzioni.CartellaTemporanea, $"realtime-{Guid.NewGuid():N}.pdf");
            bool richiesto = false;
            try
            {
                var (stato, ricerca) = await SuThreadStaAsync(() => _sorgente.Cerca(parametri,
                    trovato => richiesto = DeduplicaRealtimeOutlook.Decidi(trovato, dati.UltimaVersione, filePresente) == DecisioneAllegatoRealtime.Scarica,
                    scaricato)).ConfigureAwait(false);

                if (stato == EsitoThreadSta.Occupato)
                    return Esito(StatoVerificaRealtimeOutlook.OutlookNonDisponibile,
                        "Outlook non risponde: si riprova alla prossima verifica.",
                        dettaglio: "la ricerca precedente aspetta ancora una risposta da Outlook");
                if (ricerca is null)
                    return Esito(StatoVerificaRealtimeOutlook.OutlookNonDisponibile,
                        "Outlook non risponde: si riprova alla prossima verifica.",
                        dettaglio: $"nessuna risposta entro {_opzioni.AttesaMassimaOutlook.TotalSeconds:0} s");

                RicordaCartelle(ricerca.Scoperte, ricerca.Sparite);

                return ricerca.Stato switch
                {
                    StatoRicercaOutlook.OutlookNonDisponibile => Esito(StatoVerificaRealtimeOutlook.OutlookNonDisponibile,
                        "Outlook non è aperto o non risponde: aprilo per scaricare il Realtime. Si riprova alla prossima verifica.",
                        dettaglio: ricerca.Dettaglio),
                    StatoRicercaOutlook.SoloNuovoOutlook => Esito(StatoVerificaRealtimeOutlook.OutlookNonDisponibile,
                        "È aperto solo il nuovo Outlook, che non lascia leggere la posta ad altri programmi: per scaricare il Realtime " +
                        "serve Outlook classico aperto. Si riprova alla prossima verifica.",
                        dettaglio: ricerca.Dettaglio),
                    StatoRicercaOutlook.NessunAllegato => Esito(StatoVerificaRealtimeOutlook.NessunAllegato,
                        $"Nessuna mail delle ultime {_opzioni.Finestra.TotalHours:0} ore con {MonitorRealtimeImc.NomeFile} in Outlook. " +
                        "Se arriva in un gruppo, basta aprire il gruppo in Outlook: il programma lo ricorda e da lì in poi lo controlla da solo.",
                        dettaglio: ricerca.Dettaglio),
                    _ when ricerca.Allegato is null => Esito(StatoVerificaRealtimeOutlook.Errore,
                        "Risposta di Outlook incompleta: si riprova alla prossima verifica.", dettaglio: ricerca.Dettaglio),
                    _ when !ricerca.Salvato && richiesto => Esito(StatoVerificaRealtimeOutlook.Errore,
                        $"La mail del {DeduplicaRealtimeOutlook.Quando(ricerca.Allegato.Ricevuta)} non si è lasciata salvare: si riprova alla prossima verifica.",
                        ricerca.Allegato.Ricevuta, ricerca.Dettaglio),
                    _ when !ricerca.Salvato => Esito(StatoVerificaRealtimeOutlook.GiaAggiornato,
                        $"Il Realtime in LOG & DUMP è già l'ultimo arrivato (mail del {DeduplicaRealtimeOutlook.Quando(ricerca.Allegato.Ricevuta)}).",
                        ricerca.Allegato.Ricevuta, ricerca.Dettaglio),
                    _ => Installa(ricerca.Allegato, scaricato, ricerca.Dettaglio),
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
        private EsitoVerificaRealtimeOutlook Installa(AllegatoRealtimeOutlook allegato, string scaricato, string? provenienza)
        {
            string quando = DeduplicaRealtimeOutlook.Quando(allegato.Ricevuta);
            byte[] contenuto;
            try
            {
                contenuto = File.ReadAllBytes(scaricato);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return Esito(StatoVerificaRealtimeOutlook.Errore,
                    "Outlook non ha salvato l'allegato: si riprova alla prossima verifica.", allegato.Ricevuta, ex.Message);
            }

            if (!EPdf(contenuto))
            {
                return Esito(StatoVerificaRealtimeOutlook.Errore,
                    $"L'allegato della mail del {quando} non è un PDF valido: il Realtime in LOG & DUMP resta quello di prima.",
                    allegato.Ricevuta, $"{contenuto.Length} byte");
            }

            string impronta = Convert.ToHexString(SHA256.HashData(contenuto));
            var versione = new VersioneRealtimeScaricata(allegato.EntryId, allegato.Ricevuta, allegato.Dimensione, impronta, _opzioni.Adesso());

            _scrittura.Wait();
            try
            {
                if (_sospeso) return CartellaInSpostamento();

                // Di nuovo, sotto il semaforo: se LOG & DUMP è stata spostata durante la ricerca, si scrive nella nuova.
                string? cartella = RisolviCartella(out string? errore);
                if (cartella is null)
                    return Esito(StatoVerificaRealtimeOutlook.CartellaLogDumpNonDisponibile,
                        "La cartella LOG & DUMP non è disponibile: si riprova alla prossima verifica.", allegato.Ricevuta, errore);

                string destinazione = Path.Combine(cartella, MonitorRealtimeImc.NomeFile);
                if (ImprontaFile(destinazione) == impronta)
                {
                    SalvaVersione(versione);
                    return Esito(StatoVerificaRealtimeOutlook.StessoContenuto,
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
                    return Esito(StatoVerificaRealtimeOutlook.Errore,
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
                    return Esito(StatoVerificaRealtimeOutlook.Errore, motivo, allegato.Ricevuta, ex.Message);
                }

                SalvaVersione(versione);
                return Esito(StatoVerificaRealtimeOutlook.Scaricato,
                    $"Nuovo {MonitorRealtimeImc.NomeFile} scaricato da Outlook (mail del {quando}).",
                    allegato.Ricevuta, $"{provenienza}; {contenuto.Length} byte, SHA-256 {impronta[..12]}…");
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

        private enum EsitoThreadSta
        {
            Concluso,

            /// <summary>Il thread di una ricerca precedente aspetta ancora Outlook: non se ne apre un secondo.</summary>
            Occupato,

            /// <summary>Outlook non ha risposto entro il tempo massimo: il thread resta in attesa da solo.</summary>
            Scaduto,
        }

        /// <summary>
        /// Esegue <paramref name="lavoro"/> su un thread STA creato apposta (in background, priorità bassa), che finisce
        /// subito dopo. Se Outlook non risponde entro il tempo massimo il thread resta in attesa da solo e, finché non
        /// finisce, non se ne apre un altro.
        /// </summary>
        private async Task<(EsitoThreadSta Stato, T? Risultato)> SuThreadStaAsync<T>(Func<T> lavoro) where T : class
        {
            var risultato = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            var thread = new Thread(() =>
            {
                try
                {
                    risultato.TrySetResult(lavoro());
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
                if (_threadOutlook is { IsAlive: true }) return (EsitoThreadSta.Occupato, null);
                _threadOutlook = thread;
            }

            thread.Start();
            try
            {
                return (EsitoThreadSta.Concluso, await risultato.Task.WaitAsync(_opzioni.AttesaMassimaOutlook).ConfigureAwait(false));
            }
            catch (TimeoutException)
            {
                return (EsitoThreadSta.Scaduto, null);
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
                _registro.Scrivi(Esito(StatoVerificaRealtimeOutlook.Errore,
                    $"{ArchivioRealtimeOutlook.NomeFile} non aggiornato.", versione.Ricevuta, ex.Message));
            }
        }

        /// <summary>Un PDF comincia con "%PDF-" (eventualmente dopo qualche byte, che i lettori tollerano entro 1 KB).</summary>
        internal static bool EPdf(ReadOnlySpan<byte> contenuto)
        {
            ReadOnlySpan<byte> firma = "%PDF-"u8;
            return contenuto.Length > firma.Length && contenuto[..Math.Min(contenuto.Length, 1024)].IndexOf(firma) >= 0;
        }

        private EsitoVerificaRealtimeOutlook CartellaInSpostamento() =>
            Esito(StatoVerificaRealtimeOutlook.CartellaLogDumpNonDisponibile,
                "È in corso lo spostamento della cartella LOG & DUMP: si riprova quando è terminato.");

        private EsitoVerificaRealtimeOutlook Esito(
            StatoVerificaRealtimeOutlook stato, string messaggio, DateTime? ricevuta = null, string? dettaglio = null) =>
            new(stato, messaggio, _opzioni.Adesso(), ricevuta, dettaglio);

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
