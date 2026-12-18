using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using PersonalAutomationTool.Core.Eventi;

namespace PersonalAutomationTool.Core.Cantieri
{
    /// <summary>
    /// Un servizio in background che appartiene a un solo cantiere (DESIGN_CANTIERI.md §7.3): watcher, timer, ricerche in
    /// Outlook. Parte quando il suo cantiere diventa attivo e si ferma quando lo si lascia, rilasciando ogni file handle.
    /// </summary>
    public interface IServizioCantiere
    {
        /// <summary>Nome per il log degli errori, es. "sorveglianza di LOG &amp; DUMP".</summary>
        string Nome { get; }

        /// <summary>
        /// Avvia il servizio. <paramref name="arresto"/> si annulla quando il cantiere viene lasciato: ogni lavoro in corso
        /// deve controllarlo prima di pubblicare un risultato. Chiamato fuori dal thread UI.
        /// </summary>
        Task AvviaAsync(ContestoCantiere contesto, CancellationToken arresto);

        /// <summary>Ferma il servizio e ne attende la fine; deve essere rapido e non lanciare. Chiamato fuori dal thread UI.</summary>
        Task FermaAsync();
    }

    /// <summary>
    /// Tutto ciò che appartiene a un cantiere mentre il programma è aperto: i suoi percorsi, i suoi servizi in background e
    /// le operazioni in corso. Un contesto non legge mai "il cantiere attivo": conosce solo sé stesso, così un servizio di
    /// Milano non può scrivere nei file di Fiorenza nemmeno durante un cambio (DESIGN_CANTIERI.md §7.3–7.4).
    ///
    /// <para>Thread-safe. <see cref="AttivaAsync"/> e <see cref="SospendiAsync"/> li chiama solo <see cref="CantiereManager"/>.</para>
    /// </summary>
    public sealed class ContestoCantiere
    {
        /// <summary>Oltre questo tempo un servizio che non si ferma viene lasciato andare (e registrato nel log).</summary>
        internal static readonly TimeSpan AttesaMassimaArresto = TimeSpan.FromSeconds(10);

        private readonly Func<ContestoCantiere, IReadOnlyList<IServizioCantiere>> _creaServizi;
        private readonly EventBus _bus;
        private readonly object _lock = new();
        private readonly List<string> _operazioni = [];

        private CancellationTokenSource? _arresto;
        private IReadOnlyList<IServizioCantiere> _serviziAvviati = [];
        private int _attivazioni;

        /// <param name="creaServizi">
        /// I servizi del cantiere, creati di nuovo a ogni attivazione (un servizio fermato non si riavvia). Elenco vuoto
        /// per un cantiere senza servizi: nessun thread, nessun watcher, CPU a riposo 0.
        /// </param>
        public ContestoCantiere(DefinizioneCantiere definizione, PercorsiCantiere percorsi, EventBus bus,
            Func<ContestoCantiere, IReadOnlyList<IServizioCantiere>>? creaServizi = null)
        {
            Definizione = definizione ?? throw new ArgumentNullException(nameof(definizione));
            Percorsi = percorsi ?? throw new ArgumentNullException(nameof(percorsi));
            _bus = bus ?? throw new ArgumentNullException(nameof(bus));
            if (percorsi.Id != definizione.Id)
                throw new ArgumentException($"I percorsi di '{percorsi.Id}' non appartengono al cantiere '{definizione.Id}'.", nameof(percorsi));
            _creaServizi = creaServizi ?? (static _ => []);
        }

        public SiteId Id => Definizione.Id;

        public DefinizioneCantiere Definizione { get; }

        public PercorsiCantiere Percorsi { get; }

        /// <summary>Vero dopo <see cref="AttivaAsync"/> e fino a <see cref="SospendiAsync"/>.</summary>
        public bool Attivo
        {
            get { lock (_lock) return _arresto is not null; }
        }

        /// <summary>
        /// Si annulla quando il cantiere viene lasciato. Fuori dall'attivazione è già annullato: un lavoro partito per un
        /// cantiere sospeso non deve nemmeno cominciare.
        /// </summary>
        public CancellationToken Arresto
        {
            get { lock (_lock) return _arresto?.Token ?? new CancellationToken(canceled: true); }
        }

        /// <summary>
        /// Quante volte il cantiere è stato attivato in questa sessione: 1 al primo ingresso, di più a ogni ritorno. Un
        /// servizio che riparte dopo una sospensione lo usa per riallineare le viste rimaste in memoria.
        /// </summary>
        public int Attivazioni => Volatile.Read(ref _attivazioni);

        /// <summary>I nomi dei servizi avviati, nell'ordine di avvio. Per la diagnostica e i test.</summary>
        public IReadOnlyList<string> ServiziAvviati
        {
            get { lock (_lock) return _serviziAvviati.Select(s => s.Nome).ToList(); }
        }

        /// <summary>
        /// La prima operazione in corso (ZIP, invio in rete, scrittura del report…), o <see langword="null"/>. Finché ce n'è
        /// una, il cantiere non si può lasciare (DESIGN_CANTIERI.md §7.5, passo 1).
        /// </summary>
        public string? OperazioneInCorso
        {
            get { lock (_lock) return _operazioni.Count > 0 ? _operazioni[0] : null; }
        }

        /// <summary>
        /// Segna l'inizio di un'operazione che non va interrotta da un cambio di cantiere; il <c>Dispose</c> del risultato
        /// ne segna la fine (idempotente). Da usare con <c>using</c>.
        /// </summary>
        /// <param name="descrizione">Per il messaggio all'utente, es. "invio degli ZIP in rete".</param>
        public IDisposable IniziaOperazione(string descrizione)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(descrizione);
            lock (_lock) _operazioni.Add(descrizione);
            return new FineOperazione(this, descrizione);
        }

        /// <summary>
        /// Pubblica un evento del cantiere, ma solo se il cantiere è ancora attivo: un risultato arrivato dopo il cambio
        /// viene scartato qui, prima ancora della barriera del bus (<see cref="EventBus.ImpostaBarrieraCantieri"/>).
        /// </summary>
        public bool Pubblica<T>(T evento) where T : class, IEventoDiCantiere
        {
            ArgumentNullException.ThrowIfNull(evento);
            if (evento.SiteId != Id)
                throw new ArgumentException($"Evento del cantiere '{evento.SiteId}' pubblicato dal cantiere '{Id}'.", nameof(evento));
            if (Arresto.IsCancellationRequested) return false;

            _bus.Pubblica(evento);
            return true;
        }

        /// <summary>Crea e avvia i servizi del cantiere. Un servizio che non parte non ferma gli altri. Idempotente.</summary>
        internal async Task AttivaAsync()
        {
            CancellationTokenSource arresto;
            lock (_lock)
            {
                if (_arresto is not null) return;
                arresto = new CancellationTokenSource();
                _arresto = arresto;
                _attivazioni++;
            }

            IReadOnlyList<IServizioCantiere> servizi;
            try
            {
                servizi = _creaServizi(this);
            }
            catch (Exception ex)
            {
                CrashReporter.RegistraAnomalia($"{Definizione.PrefissoNotifiche} servizi del cantiere non creati", ex);
                servizi = [];
            }

            var avviati = new List<IServizioCantiere>(servizi.Count);
            foreach (var servizio in servizi)
            {
                if (arresto.IsCancellationRequested) break;
                try
                {
                    // Sempre fuori dal thread UI: un avvio che legge dal disco non deve bloccare la finestra.
                    await Task.Run(() => servizio.AvviaAsync(this, arresto.Token)).ConfigureAwait(false);
                    avviati.Add(servizio);
                }
                catch (Exception ex)
                {
                    CrashReporter.RegistraAnomalia($"{Definizione.PrefissoNotifiche} avvio di {servizio.Nome} non riuscito", ex);
                }
            }

            lock (_lock)
            {
                if (ReferenceEquals(_arresto, arresto))
                {
                    _serviziAvviati = avviati;
                    return;
                }
            }

            // Sospeso mentre si avviava: i servizi appena partiti vanno fermati subito.
            await FermaServiziAsync(avviati).ConfigureAwait(false);
        }

        /// <summary>
        /// Annulla <see cref="Arresto"/>, poi ferma i servizi in ordine inverso di avvio, ciascuno con un tempo massimo.
        /// Al ritorno nessun servizio del cantiere tiene più watcher, timer o file aperti. Idempotente.
        /// </summary>
        internal async Task SospendiAsync()
        {
            CancellationTokenSource? arresto;
            IReadOnlyList<IServizioCantiere> servizi;
            lock (_lock)
            {
                arresto = _arresto;
                servizi = _serviziAvviati;
                _arresto = null;
                _serviziAvviati = [];
            }

            if (arresto is null) return;

            try
            {
                arresto.Cancel();
            }
            catch (AggregateException ex)
            {
                CrashReporter.RegistraAnomalia($"{Definizione.PrefissoNotifiche} annullamento dei lavori in corso", ex);
            }

            await FermaServiziAsync(servizi).ConfigureAwait(false);
            arresto.Dispose();
        }

        private async Task FermaServiziAsync(IReadOnlyList<IServizioCantiere> servizi)
        {
            for (int i = servizi.Count - 1; i >= 0; i--)
            {
                var servizio = servizi[i];
                try
                {
                    Task arresto = Task.Run(servizio.FermaAsync);
                    if (await Task.WhenAny(arresto, Task.Delay(AttesaMassimaArresto)).ConfigureAwait(false) != arresto)
                    {
                        CrashReporter.RegistraAnomalia(
                            $"{Definizione.PrefissoNotifiche} {servizio.Nome} non si è fermato entro {AttesaMassimaArresto.TotalSeconds:0} s");
                    }
                    else
                    {
                        await arresto.ConfigureAwait(false);
                    }
                }
                catch (Exception ex)
                {
                    CrashReporter.RegistraAnomalia($"{Definizione.PrefissoNotifiche} arresto di {servizio.Nome} non riuscito", ex);
                }
            }
        }

        private sealed class FineOperazione(ContestoCantiere contesto, string descrizione) : IDisposable
        {
            private int _chiusa;

            public void Dispose()
            {
                if (Interlocked.Exchange(ref _chiusa, 1) == 1) return;
                lock (contesto._lock) contesto._operazioni.Remove(descrizione);
            }
        }

        public override string ToString() => Definizione.Etichetta;
    }
}
