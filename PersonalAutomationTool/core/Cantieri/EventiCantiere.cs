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
    }
}
