using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using PersonalAutomationTool.Shell.Infrastruttura;

namespace PersonalAutomationTool.Shell.Siti
{
    /// <summary>
    /// Il ciclo di vita dei servizi in background di <b>un</b> sito (AUDIT_SITI.md §4): li avvia in ordine fuori dal thread
    /// UI, li ferma in ordine inverso con un tempo massimo, tiene il token di arresto e le operazioni che un cambio di sito
    /// non deve interrompere. Strumento tecnico della shell: ogni sito ne crea uno suo e non conosce quello degli altri.
    ///
    /// <para>Thread-safe. <see cref="AttivaAsync"/> e <see cref="SospendiAsync"/> li chiama solo il modulo del sito.</para>
    /// </summary>
    public sealed class ContestoServizi
    {
        /// <summary>Oltre questo tempo un servizio che non si ferma viene lasciato andare (e registrato nel log).</summary>
        internal static readonly TimeSpan AttesaMassimaArresto = TimeSpan.FromSeconds(10);

        private readonly Func<ContestoServizi, IReadOnlyList<IServizioSito>> _creaServizi;
        private readonly RegistroAnomalie? _anomalie;
        private readonly object _lock = new();
        private readonly List<string> _operazioni = [];

        private CancellationTokenSource? _arresto;
        private Task<IReadOnlyList<IServizioSito>>? _avvio;
        private IReadOnlyList<IServizioSito> _serviziAvviati = [];
        private int _attivazioni;

        /// <param name="nomeSito">Il nome del sito, come prefisso dei messaggi nel log degli errori.</param>
        /// <param name="creaServizi">
        /// I servizi del sito, creati di nuovo a ogni attivazione (un servizio fermato non si riavvia). Elenco vuoto per un
        /// sito senza servizi: nessun thread, nessun watcher, CPU a riposo.
        /// </param>
        /// <param name="anomalie">
        /// Il registro del sito, dove vanno i servizi che non partono o non si fermano (AUDIT_SITI.md §8, Z4). Senza,
        /// <c>crash.log</c>.
        /// </param>
        public ContestoServizi(string nomeSito, Func<ContestoServizi, IReadOnlyList<IServizioSito>>? creaServizi = null,
                               RegistroAnomalie? anomalie = null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(nomeSito);
            NomeSito = nomeSito;
            _creaServizi = creaServizi ?? (static _ => []);
            _anomalie = anomalie;
        }

        public string NomeSito { get; }

        private string Prefisso => $"[{NomeSito}]";

        private void RegistraAnomalia(string contesto, Exception? eccezione = null)
        {
            if (_anomalie is { } anomalie) anomalie.RegistraAnomalia(contesto, eccezione);
            else CrashReporter.RegistraAnomalia(contesto, eccezione);
        }

        /// <summary>Vero dopo <see cref="AttivaAsync"/> e fino a <see cref="SospendiAsync"/>.</summary>
        public bool Attivo
        {
            get { lock (_lock) return _arresto is not null; }
        }

        /// <summary>
        /// Si annulla quando il sito viene lasciato. Fuori dall'attivazione è già annullato: un lavoro partito per un sito
        /// sospeso non deve nemmeno cominciare.
        /// </summary>
        public CancellationToken Arresto
        {
            get { lock (_lock) return _arresto?.Token ?? new CancellationToken(canceled: true); }
        }

        /// <summary>Quante volte i servizi sono stati attivati: 1 al primo avvio, di più a ogni ripartenza.</summary>
        public int Attivazioni => Volatile.Read(ref _attivazioni);

        /// <summary>I nomi dei servizi avviati, nell'ordine di avvio. Per la diagnostica e i test.</summary>
        public IReadOnlyList<string> ServiziAvviati
        {
            get { lock (_lock) return _serviziAvviati.Select(s => s.Nome).ToList(); }
        }

        /// <summary>
        /// La prima operazione in corso (ZIP, invio in rete, scrittura del report…), o <see langword="null"/>. Finché ce n'è
        /// una, il sito non si può lasciare (AUDIT_SITI.md §7.5).
        /// </summary>
        public string? OperazioneInCorso
        {
            get { lock (_lock) return _operazioni.Count > 0 ? _operazioni[0] : null; }
        }

        /// <summary>
        /// Segna l'inizio di un'operazione che non va interrotta da un cambio di sito; il <c>Dispose</c> del risultato ne
        /// segna la fine (idempotente). Da usare con <c>using</c>.
        /// </summary>
        /// <param name="descrizione">Per il messaggio all'utente, es. "invio degli ZIP in rete".</param>
        public IDisposable IniziaOperazione(string descrizione)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(descrizione);
            lock (_lock) _operazioni.Add(descrizione);
            return new FineOperazione(this, descrizione);
        }

        /// <summary>
        /// Crea e avvia i servizi del sito, uno alla volta e fuori dal thread UI. Un servizio che non parte non ferma gli
        /// altri. Idempotente: una seconda chiamata attende l'avvio già in corso.
        /// </summary>
        public async Task AttivaAsync()
        {
            Task<IReadOnlyList<IServizioSito>> avvio;
            lock (_lock)
            {
                if (_avvio is null)
                {
                    var arresto = new CancellationTokenSource();
                    _arresto = arresto;
                    _attivazioni++;
                    // Il token si legge qui, una volta: dopo SospendiAsync la sorgente è smaltita.
                    _avvio = AvviaServiziAsync(arresto.Token);
                }
                avvio = _avvio;
            }

            await avvio.ConfigureAwait(false);
        }

        private async Task<IReadOnlyList<IServizioSito>> AvviaServiziAsync(CancellationToken arresto)
        {
            // Subito fuori dal thread del chiamante: la creazione dei servizi non deve pesare sulla finestra.
            await Task.Yield();

            IReadOnlyList<IServizioSito> servizi;
            try
            {
                servizi = _creaServizi(this);
            }
            catch (Exception ex)
            {
                RegistraAnomalia($"{Prefisso} servizi del sito non creati", ex);
                servizi = [];
            }

            var avviati = new List<IServizioSito>(servizi.Count);
            foreach (var servizio in servizi)
            {
                if (arresto.IsCancellationRequested) break;
                try
                {
                    // Sempre fuori dal thread UI: un avvio che legge dal disco non deve bloccare la finestra.
                    await Task.Run(() => servizio.AvviaAsync(this, arresto), CancellationToken.None).ConfigureAwait(false);
                    avviati.Add(servizio);
                }
                catch (Exception ex)
                {
                    RegistraAnomalia($"{Prefisso} avvio di {servizio.Nome} non riuscito", ex);
                }
            }

            lock (_lock)
            {
                if (!arresto.IsCancellationRequested) _serviziAvviati = avviati;
            }
            return avviati;
        }

        /// <summary>
        /// Annulla <see cref="Arresto"/>, attende la fine di un avvio ancora in corso, poi ferma i servizi in ordine inverso
        /// di avvio, ciascuno con un tempo massimo. Al ritorno nessun servizio del sito tiene più watcher, timer o file
        /// aperti. Idempotente.
        /// </summary>
        public async Task SospendiAsync()
        {
            CancellationTokenSource? arresto;
            Task<IReadOnlyList<IServizioSito>>? avvio;
            lock (_lock)
            {
                arresto = _arresto;
                avvio = _avvio;
                _arresto = null;
                _avvio = null;
                _serviziAvviati = [];
            }

            if (arresto is null) return;

            try
            {
                arresto.Cancel();
            }
            catch (AggregateException ex)
            {
                RegistraAnomalia($"{Prefisso} annullamento dei lavori in corso", ex);
            }

            // Anche i servizi partiti mentre si chiedeva l'arresto: l'avvio si interrompe al prossimo servizio e dice
            // quali sono già partiti.
            IReadOnlyList<IServizioSito> avviati = [];
            if (avvio is not null)
            {
                try
                {
                    avviati = await avvio.ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    RegistraAnomalia($"{Prefisso} avvio dei servizi interrotto", ex);
                }
            }

            await FermaServiziAsync(avviati).ConfigureAwait(false);
            arresto.Dispose();
        }

        private async Task FermaServiziAsync(IReadOnlyList<IServizioSito> servizi)
        {
            for (int i = servizi.Count - 1; i >= 0; i--)
            {
                var servizio = servizi[i];
                try
                {
                    Task arresto = Task.Run(servizio.FermaAsync);
                    if (await Task.WhenAny(arresto, Task.Delay(AttesaMassimaArresto)).ConfigureAwait(false) != arresto)
                    {
                        RegistraAnomalia(
                            $"{Prefisso} {servizio.Nome} non si è fermato entro {AttesaMassimaArresto.TotalSeconds:0} s");
                    }
                    else
                    {
                        await arresto.ConfigureAwait(false);
                    }
                }
                catch (Exception ex)
                {
                    RegistraAnomalia($"{Prefisso} arresto di {servizio.Nome} non riuscito", ex);
                }
            }
        }

        private sealed class FineOperazione(ContestoServizi contesto, string descrizione) : IDisposable
        {
            private int _chiusa;

            public void Dispose()
            {
                if (Interlocked.Exchange(ref _chiusa, 1) == 1) return;
                lock (contesto._lock) contesto._operazioni.Remove(descrizione);
            }
        }

        public override string ToString() => NomeSito;
    }
}
