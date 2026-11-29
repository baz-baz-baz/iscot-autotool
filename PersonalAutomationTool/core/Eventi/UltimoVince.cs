using System;
using System.Threading;
using System.Threading.Tasks;

namespace PersonalAutomationTool.Core.Eventi
{
    /// <summary>
    /// Esegue un lavoro asincrono in modo che vinca sempre l'<b>ultima</b> richiesta (§6.1-quinquagies di
    /// PROJECT_MEMORY.md): una nuova richiesta annulla quella ancora in corso tramite il suo
    /// <see cref="CancellationToken"/>, e il lavoro annullato non applica il proprio risultato.
    ///
    /// <para>
    /// <b>Il problema che risolve.</b> Due eventi ravvicinati (una cartella creata e subito rinominata, un
    /// database salvato due volte) facevano partire due ricaricamenti in parallelo: la scansione più lenta,
    /// quella partita per prima, poteva finire per ultima e sovrascrivere a video lo stato più recente con
    /// uno vecchio, e intanto il lavoro doppio raddoppiava I/O e CPU. Qui il primo viene annullato.
    /// </para>
    ///
    /// <para>
    /// Il lavoro deve controllare il token prima di applicare il risultato (tipicamente dopo l'
    /// <c>await</c> della parte in background). Un'eccezione diversa dall'annullamento finisce in
    /// <c>crash.log</c>: chi richiede non attende mai e non riceve eccezioni.
    /// </para>
    /// </summary>
    public sealed class UltimoVince : IDisposable
    {
        private readonly string _contesto;
        private readonly object _lock = new();
        private CancellationTokenSource? _corrente;
        private bool _disposto;

        /// <param name="contesto">Descrizione per il log degli errori, es. "HOME: elenco LOG &amp; DUMP".</param>
        public UltimoVince(string contesto)
        {
            _contesto = contesto;
        }

        /// <summary>
        /// Annulla il lavoro in corso, se c'è, e avvia <paramref name="lavoro"/>. Il task restituito si
        /// completa quando il lavoro finisce, è annullato o fallisce: non lancia mai.
        /// </summary>
        public Task Avvia(Func<CancellationToken, Task> lavoro)
        {
            ArgumentNullException.ThrowIfNull(lavoro);

            CancellationTokenSource sorgente;
            lock (_lock)
            {
                if (_disposto) return Task.CompletedTask;

                // Solo annullato, non eliminato: il lavoro precedente può ancora usare il proprio token
                // (passarlo a Task.Run, a Task.Delay) mentre si accorge dell'annullamento. Lo elimina lui,
                // quando finisce.
                _corrente?.Cancel();
                sorgente = new CancellationTokenSource();
                _corrente = sorgente;
            }

            return EseguiAsync(lavoro, sorgente);
        }

        private async Task EseguiAsync(Func<CancellationToken, Task> lavoro, CancellationTokenSource sorgente)
        {
            CancellationToken token = sorgente.Token;
            try
            {
                await lavoro(token);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                // Superato da una richiesta più recente: è il comportamento voluto.
            }
            catch (Exception ex)
            {
                CrashReporter.RegistraAnomalia($"{_contesto}: aggiornamento non riuscito", ex);
            }
            finally
            {
                lock (_lock)
                {
                    if (ReferenceEquals(_corrente, sorgente)) _corrente = null;
                    sorgente.Dispose();
                }
            }
        }

        /// <summary>Annulla il lavoro in corso e rifiuta i successivi. Idempotente.</summary>
        public void Dispose()
        {
            lock (_lock)
            {
                if (_disposto) return;
                _disposto = true;
                _corrente?.Cancel();
                _corrente = null;
            }
        }
    }
}
