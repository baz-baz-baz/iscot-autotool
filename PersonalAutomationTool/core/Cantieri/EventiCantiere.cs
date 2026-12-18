using System;
using PersonalAutomationTool.Core.Eventi;

namespace PersonalAutomationTool.Core.Cantieri
{
    /// <summary>
    /// Un evento che appartiene a un cantiere (DESIGN_CANTIERI.md §7.4): chi lo pubblica dice da quale cantiere viene. Gli
    /// eventi dei database condivisi e della finestra non lo implementano.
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

    /// <summary>La barriera anti-contaminazione dei sottoscrittori (DESIGN_CANTIERI.md §7.4).</summary>
    public static class EventiCantiere
    {
        /// <summary>
        /// Come <see cref="EventBus.Sottoscrivi{T}"/>, ma <paramref name="gestore"/> riceve solo gli eventi del cantiere
        /// attivo <b>nel momento della consegna</b>. La consegna sul thread UI è asincrona: un evento di Milano pubblicato un
        /// attimo prima del passaggio a Fiorenza può arrivare dopo, e qui viene scartato.
        /// </summary>
        public static IDisposable SottoscriviCantiere<T>(this EventBus bus, CantiereManager cantieri, Action<T> gestore,
            Consegna consegna = Consegna.ThreadUi) where T : class, IEventoDiCantiere
        {
            ArgumentNullException.ThrowIfNull(bus);
            ArgumentNullException.ThrowIfNull(cantieri);
            ArgumentNullException.ThrowIfNull(gestore);

            return bus.Sottoscrivi<T>(evento =>
            {
                if (cantieri.EAttivo(evento.SiteId)) gestore(evento);
            }, consegna);
        }

        /// <summary>
        /// Come <see cref="SottoscriviCantiere{T}"/>, ma per un solo cantiere: <paramref name="gestore"/> riceve gli eventi di
        /// <paramref name="cantiere"/> e solo mentre è attivo. Per le viste e i servizi che appartengono a un cantiere.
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
    }
}
