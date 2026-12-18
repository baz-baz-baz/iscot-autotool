using System;
using System.Collections.Generic;
using System.Threading;
using System.Windows;
using System.Windows.Threading;

namespace PersonalAutomationTool.Core.Eventi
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
    /// Bus degli eventi dell'applicazione (§6.1-quinquagies di PROJECT_MEMORY.md): l'unico canale con cui
    /// una variazione — interna (un salvataggio, un'archiviazione) o esterna (un file o un database
    /// modificato da un altro programma) — arriva a tutti i moduli che ne dipendono.
    ///
    /// <para>
    /// <b>Eventi tipizzati, non stringhe.</b> Ogni evento è un <c>record</c> (vedi
    /// <see cref="EventiApplicazione"/>): ci si sottoscrive al tipo, e il compilatore impedisce di
    /// sbagliarne il nome o il contenuto.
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
        /// <summary>Il bus dell'applicazione.</summary>
        public static EventBus Predefinito { get; } = new();

        private readonly object _lock = new();

        /// <summary>
        /// Gestori per tipo di evento. Ogni lista viene sostituita per intero a ogni sottoscrizione o
        /// rilascio (copia in scrittura): chi pubblica la legge senza lock e senza rischio di vederla
        /// cambiare mentre la scorre.
        /// </summary>
        private readonly Dictionary<Type, Sottoscrizione[]> _gestori = new();

        private readonly Action<Action> _eseguiSuThreadUi;

        /// <summary>
        /// La barriera anti-contaminazione dei cantieri (DESIGN_CANTIERI.md §7.4): vero se il cantiere è quello attivo.
        /// Nulla finché nessun <see cref="Cantieri.CantiereManager"/> la imposta (bus dei test): tutto viene consegnato.
        /// </summary>
        private volatile Func<Cantieri.SiteId, bool>? _eCantiereAttivo;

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

            Sottoscrizione[]? gestori;
            lock (_lock)
            {
                _gestori.TryGetValue(typeof(T), out gestori);
            }

            if (gestori == null || gestori.Length == 0) return;

            // Un evento di un cantiere che non è (più) quello attivo non arriva a nessuno.
            if (DiCantiereInattivo(evento)) return;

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
                // Di nuovo al momento della consegna: un evento di Milano accodato un attimo prima del passaggio a
                // Fiorenza arriva al dispatcher dopo, e qui viene scartato.
                if (DiCantiereInattivo(evento)) return;
                foreach (var sottoscrizione in perThreadUi) sottoscrizione.Invoca(evento);
            });
        }

        /// <summary>
        /// Attiva la barriera dei cantieri: da qui in poi un <see cref="Cantieri.IEventoDiCantiere"/> viene consegnato solo
        /// se <paramref name="eCantiereAttivo"/> dice che il suo cantiere è quello attivo, controllato sia alla
        /// pubblicazione sia alla consegna sul thread UI. La imposta <see cref="Cantieri.CantiereManager"/>.
        /// </summary>
        internal void ImpostaBarrieraCantieri(Func<Cantieri.SiteId, bool>? eCantiereAttivo) => _eCantiereAttivo = eCantiereAttivo;

        private bool DiCantiereInattivo(object evento) =>
            evento is Cantieri.IEventoDiCantiere diCantiere && _eCantiereAttivo is { } eAttivo && !eAttivo(diCantiere.SiteId);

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
        }
    }
}
