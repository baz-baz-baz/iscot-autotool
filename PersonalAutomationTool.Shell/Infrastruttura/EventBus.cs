using System;
using System.Collections.Generic;
using System.Threading;
using System.Windows;
using System.Windows.Threading;

namespace PersonalAutomationTool.Shell.Infrastruttura
{
    /// <summary>Dove un gestore riceve l'evento.</summary>
    public enum Consegna
    {
        /// <summary>
        /// Sul thread UI, in coda al dispatcher: il gestore può toccare controlli e collezioni legate alla
        /// UI. È il caso normale per viste e ViewModel.
        /// </summary>
        ThreadUi,

        /// <summary>
        /// Sul thread di chi pubblica, subito: per i servizi senza UI (cache, sorgenti di dati) che non
        /// devono passare dal dispatcher né dipendere da una finestra.
        /// </summary>
        Immediata,
    }

    /// <summary>
    /// Bus degli eventi (§6.1-quinquagies di PROJECT_MEMORY.md): il canale con cui una variazione — interna (un
    /// salvataggio, un'archiviazione) o esterna (un file o un database modificato da un altro programma) — arriva a tutti
    /// i moduli che ne dipendono.
    ///
    /// <para>
    /// <b>Uno per proprietario, mai globale</b> (AUDIT_SITI.md §2). Questa classe è uno strumento tecnico della shell:
    /// ogni sito crea il proprio bus, e due siti non si scambiano mai un evento. <see cref="Chiudi"/> spegne un bus
    /// quando il suo proprietario si ferma: da lì nessuna consegna, nemmeno quelle già in coda.
    /// </para>
    ///
    /// <para>
    /// <b>Eventi tipizzati, non stringhe.</b> Ogni evento è un <c>record</c>: ci si sottoscrive al tipo, e il
    /// compilatore impedisce di sbagliarne il nome o il contenuto.
    /// </para>
    ///
    /// <para>
    /// <b>Sottoscrizione = oggetto da rilasciare.</b> <see cref="Sottoscrivi{T}"/> restituisce un
    /// <see cref="IDisposable"/>: chi si sottoscrive per un tempo limitato (una vista che va e viene, un
    /// dialog) lo rilascia, e da quel momento non riceve più nulla — nemmeno le consegne già in coda al
    /// dispatcher. È la differenza con gli eventi statici <c>event Action</c> usati prima, dove un
    /// <c>-=</c> dimenticato teneva in vita la vista per sempre e la faceva lavorare a vuoto.
    /// </para>
    ///
    /// <para>
    /// <b>Un gestore che fallisce non ferma gli altri</b> e non chiude l'applicazione: l'eccezione finisce
    /// in <c>crash.log</c>. Pubblicare è sicuro da qualunque thread e non blocca mai chi pubblica (la
    /// consegna sul thread UI è asincrona).
    /// </para>
    ///
    /// <para>
    /// <b>Nessun accorpamento qui.</b> Le raffiche si accorpano alla sorgente (debounce dei watcher, firma
    /// del contenuto prima di pubblicare): un evento che arriva sul bus rappresenta già una variazione
    /// reale, una sola volta. Il bus non ha timer e non consuma nulla finché nessuno pubblica.
    /// </para>
    /// </summary>
    public sealed class EventBus
    {
        private readonly object _lock = new();

        /// <summary>
        /// Gestori per tipo di evento. Ogni lista viene sostituita per intero a ogni sottoscrizione o
        /// rilascio (copia in scrittura): chi pubblica la legge senza lock e senza rischio di vederla
        /// cambiare mentre la scorre.
        /// </summary>
        private readonly Dictionary<Type, Sottoscrizione[]> _gestori = new();

        private readonly Action<Action> _eseguiSuThreadUi;

        /// <summary>Vero dopo <see cref="Chiudi"/>: nessuna sottoscrizione nuova, nessuna consegna.</summary>
        private volatile bool _chiuso;

        /// <param name="eseguiSuThreadUi">
        /// Come portare un'azione sul thread UI. Il valore predefinito usa il dispatcher dell'applicazione
        /// (e, senza applicazione — nei test — esegue subito). I test lo sostituiscono per non dipendere da WPF.
        /// </param>
        public EventBus(Action<Action>? eseguiSuThreadUi = null)
        {
            _eseguiSuThreadUi = eseguiSuThreadUi ?? EseguiSuDispatcherWpf;
        }

        /// <summary>
        /// Registra <paramref name="gestore"/> per gli eventi di tipo <typeparamref name="T"/>.
        /// </summary>
        /// <returns>La sottoscrizione: <c>Dispose</c> la rilascia. Idempotente.</returns>
        public IDisposable Sottoscrivi<T>(Action<T> gestore, Consegna consegna = Consegna.ThreadUi) where T : class
        {
            ArgumentNullException.ThrowIfNull(gestore);
            if (_chiuso) return NessunaSottoscrizione.Istanza;

            var sottoscrizione = new Sottoscrizione(this, typeof(T), evento => gestore((T)evento), consegna,
                $"{gestore.Method.DeclaringType?.Name}.{gestore.Method.Name}");

            lock (_lock)
            {
                _gestori.TryGetValue(typeof(T), out var attuali);
                attuali ??= [];
                var nuovi = new Sottoscrizione[attuali.Length + 1];
                attuali.CopyTo(nuovi, 0);
                nuovi[^1] = sottoscrizione;
                _gestori[typeof(T)] = nuovi;
            }

            return sottoscrizione;
        }

        /// <summary>
        /// Consegna <paramref name="evento"/> a tutti i gestori del suo tipo. Da qualunque thread; non attende
        /// i gestori sul thread UI.
        /// </summary>
        public void Pubblica<T>(T evento) where T : class
        {
            ArgumentNullException.ThrowIfNull(evento);
            if (_chiuso) return;

            Sottoscrizione[]? gestori;
            lock (_lock)
            {
                _gestori.TryGetValue(typeof(T), out gestori);
            }

            if (gestori == null || gestori.Length == 0) return;

            List<Sottoscrizione>? perThreadUi = null;
            foreach (var sottoscrizione in gestori)
            {
                if (sottoscrizione.Consegna == Consegna.Immediata)
                {
                    sottoscrizione.Invoca(evento);
                }
                else
                {
                    (perThreadUi ??= []).Add(sottoscrizione);
                }
            }

            if (perThreadUi == null) return;

            // Un solo passaggio dal dispatcher per tutti i gestori UI dello stesso evento.
            _eseguiSuThreadUi(() =>
            {
                // Di nuovo al momento della consegna: un evento accodato un attimo prima della chiusura del bus (il suo
                // sito è stato lasciato) arriva al dispatcher dopo, e qui viene scartato.
                if (_chiuso) return;
                foreach (var sottoscrizione in perThreadUi) sottoscrizione.Invoca(evento);
            });
        }

        /// <summary>Vero dopo <see cref="Chiudi"/>.</summary>
        public bool Chiuso => _chiuso;

        /// <summary>
        /// Spegne il bus quando il suo proprietario si ferma (un sito lasciato): rilascia tutte le sottoscrizioni e scarta
        /// ogni pubblicazione successiva, comprese le consegne già in coda al dispatcher. Idempotente, da qualunque thread.
        /// </summary>
        public void Chiudi()
        {
            _chiuso = true;
            Sottoscrizione[] tutte;
            lock (_lock)
            {
                tutte = [.. _gestori.Values.SelectMany(g => g)];
                _gestori.Clear();
            }
            foreach (var sottoscrizione in tutte) sottoscrizione.Disattiva();
        }

        /// <summary>Numero di gestori registrati per <typeparamref name="T"/>: per i test e la diagnostica delle perdite.</summary>
        internal int ContaSottoscrizioni<T>() where T : class
        {
            lock (_lock)
            {
                return _gestori.TryGetValue(typeof(T), out var gestori) ? gestori.Length : 0;
            }
        }

        private void Rimuovi(Sottoscrizione sottoscrizione)
        {
            lock (_lock)
            {
                if (!_gestori.TryGetValue(sottoscrizione.Tipo, out var attuali)) return;

                int indice = Array.IndexOf(attuali, sottoscrizione);
                if (indice < 0) return;

                if (attuali.Length == 1)
                {
                    _gestori.Remove(sottoscrizione.Tipo);
                    return;
                }

                var nuovi = new Sottoscrizione[attuali.Length - 1];
                Array.Copy(attuali, 0, nuovi, 0, indice);
                Array.Copy(attuali, indice + 1, nuovi, indice, attuali.Length - indice - 1);
                _gestori[sottoscrizione.Tipo] = nuovi;
            }
        }

        /// <summary>
        /// Consegna sul dispatcher WPF, se c'è ed è vivo. Senza applicazione (test, avvio non ancora
        /// completato) esegue subito; ad applicazione in chiusura scarta: non c'è più nessuno da aggiornare.
        /// </summary>
        private static void EseguiSuDispatcherWpf(Action azione)
        {
            Dispatcher? dispatcher = Application.Current?.Dispatcher;
            if (dispatcher == null)
            {
                azione();
                return;
            }

            if (dispatcher.HasShutdownStarted) return;

            // In coda anche se chi pubblica è già sul thread UI: non si ritrova i gestori eseguiti a metà
            // della propria operazione (es. dentro un gestore di CollectionChanged).
            dispatcher.InvokeAsync(azione);
        }

        private sealed class Sottoscrizione(EventBus bus, Type tipo, Action<object> gestore, Consegna consegna, string descrizione)
            : IDisposable
        {
            private int _attiva = 1;

            public Type Tipo { get; } = tipo;

            public Consegna Consegna { get; } = consegna;

            public void Invoca(object evento)
            {
                // Rilasciata dopo la pubblicazione ma prima della consegna (tipico per il thread UI): niente.
                if (Volatile.Read(ref _attiva) == 0) return;

                try
                {
                    gestore(evento);
                }
                catch (Exception ex)
                {
                    CrashReporter.RegistraAnomalia(
                        $"Evento {evento.GetType().Name}: gestore {descrizione} non riuscito", ex);
                }
            }

            public void Dispose()
            {
                if (Interlocked.Exchange(ref _attiva, 0) == 0) return;
                bus.Rimuovi(this);
            }

            /// <summary>Spenta dalla chiusura del bus: già tolta dall'elenco.</summary>
            public void Disattiva() => Volatile.Write(ref _attiva, 0);
        }

        /// <summary>Ciò che restituisce un bus già chiuso: non c'è nulla da rilasciare.</summary>
        private sealed class NessunaSottoscrizione : IDisposable
        {
            public static NessunaSottoscrizione Istanza { get; } = new();
            public void Dispose() { }
        }
    }
}
