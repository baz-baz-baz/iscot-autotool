using System;
using PersonalAutomationTool.Core.Eventi;

namespace PersonalAutomationTool.Core.Cantieri
{
    /// <summary>
    /// Un evento che appartiene a un cantiere (DESIGN_CANTIERI.md §7.4): dice da quale cantiere viene. Il bus non lo
    /// consegna quando quel cantiere non è attivo (<see cref="EventBus.ImpostaBarrieraCantieri"/>). Gli eventi dei
    /// database condivisi e della finestra non lo implementano.
    /// </summary>
    public interface IEventoDiCantiere
    {
        SiteId SiteId { get; }
    }

    /// <summary>
    /// Il cantiere attivo è cambiato: il precedente è già sospeso (servizi fermi, file rilasciati), il nuovo è quello di
    /// <see cref="CantiereManager.Attivo"/> e i suoi servizi stanno partendo. Evento globale, senza cantiere di origine.
    /// </summary>
    public sealed record CantiereCambiato(SiteId Da, SiteId A);

    /// <summary>Sottoscrizioni legate a un cantiere.</summary>
    public static class EventiCantiere
    {
        /// <summary>
        /// Come <see cref="EventBus.Sottoscrivi{T}"/>, ma <paramref name="gestore"/> riceve solo gli eventi di
        /// <paramref name="cantiere"/>, e solo mentre è il cantiere attivo (controllato al momento della consegna). Per un
        /// tipo di evento che più cantieri pubblicano, come <see cref="ConfigurazioneModificata"/>: la barriera del bus
        /// scarta già gli eventi dei cantieri inattivi, questa scarta anche quelli del cantiere attivo quando non è il
        /// proprio (una vista di Milano rimasta in memoria non reagisce ai file di Fiorenza).
        /// </summary>
        public static IDisposable SottoscriviPer<T>(this EventBus bus, CantiereManager cantieri, SiteId cantiere, Action<T> gestore,
            Consegna consegna = Consegna.ThreadUi) where T : class, IEventoDiCantiere
        {
            ArgumentNullException.ThrowIfNull(bus);
            ArgumentNullException.ThrowIfNull(cantieri);
            ArgumentNullException.ThrowIfNull(gestore);

            return bus.Sottoscrivi<T>(evento =>
            {
                if (evento.SiteId == cantiere && cantieri.EAttivo(cantiere)) gestore(evento);
            }, consegna);
        }

        /// <summary>
        /// Per una vista di <paramref name="cantiere"/> che ascolta un evento <b>globale</b> (dei database condivisi, come
        /// <see cref="FlotteAggiornate"/>): mentre il suo cantiere è attivo l'evento arriva subito; mentre non lo è viene
        /// tenuto da parte, e il più recente arriva una volta sola quando si torna a quel cantiere. Così una vista di Milano
        /// rimasta in memoria non rilegge i propri file mentre si lavora su Fiorenza, e al ritorno è comunque aggiornata.
        ///
        /// <para>
        /// Il cantiere attivo si legge a ogni evento da <paramref name="cantieri"/> o, se nullo, da
        /// <see cref="CantiereManager.Corrente"/>; senza alcun gestore (test, fase di design) l'evento arriva sempre.
        /// Adatto a eventi che dicono "qualcosa è cambiato, rileggi", non a quelli che portano una differenza da applicare
        /// in sequenza: di quelli tenuti da parte resta solo l'ultimo.
        /// </para>
        /// </summary>
        public static IDisposable SottoscriviDiCantiere<T>(this EventBus bus, SiteId cantiere, Action<T> gestore,
            Consegna consegna = Consegna.ThreadUi, CantiereManager? cantieri = null) where T : class
        {
            ArgumentNullException.ThrowIfNull(bus);
            ArgumentNullException.ThrowIfNull(gestore);

            var rinviato = new EventoRinviato<T>();

            IDisposable evento = bus.Sottoscrivi<T>(e =>
            {
                if ((cantieri ?? CantiereManager.Corrente) is not { } gestoreCantieri || gestoreCantieri.EAttivo(cantiere))
                {
                    rinviato.Scarta();
                    gestore(e);
                }
                else
                {
                    rinviato.Tieni(e);
                }
            }, consegna);

            IDisposable ritorno = bus.Sottoscrivi<CantiereCambiato>(cambio =>
            {
                if (cambio.A == cantiere && rinviato.Prendi() is { } inAttesa) gestore(inAttesa);
            }, consegna);

            return new Sottoscrizioni(evento, ritorno);
        }

        /// <summary>L'ultimo evento arrivato mentre il cantiere non era attivo. Thread-safe.</summary>
        private sealed class EventoRinviato<T> where T : class
        {
            private T? _evento;

            public void Tieni(T evento) => System.Threading.Volatile.Write(ref _evento, evento);

            public void Scarta() => System.Threading.Volatile.Write(ref _evento, null);

            public T? Prendi() => System.Threading.Interlocked.Exchange(ref _evento, null);
        }

        private sealed class Sottoscrizioni(params IDisposable[] sottoscrizioni) : IDisposable
        {
            public void Dispose()
            {
                foreach (var sottoscrizione in sottoscrizioni) sottoscrizione.Dispose();
            }
        }
    }
}
