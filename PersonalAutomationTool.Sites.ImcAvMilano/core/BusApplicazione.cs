using System.Threading;
using PersonalAutomationTool.Shell.Infrastruttura;

namespace PersonalAutomationTool.Sites.ImcAvMilano.Core
{
    /// <summary>
    /// Il bus degli eventi di IMC AV Milano (§6.1-quinquagies di PROJECT_MEMORY.md). È di Milano soltanto: la shell e
    /// gli altri siti non lo vedono nemmeno, perché vive nell'assembly di Milano (AUDIT_SITI.md §2). Un bus per attivazione:
    /// alla disattivazione del sito si chiude (<see cref="Rinnova"/>), e con lui ogni sottoscrizione rimasta, e la volta
    /// dopo Milano riparte da un bus vuoto.
    /// </summary>
    public static class BusApplicazione
    {
        private static EventBus _predefinito = new();

        /// <summary>Il bus dell'attivazione in corso di Milano.</summary>
        public static EventBus Predefinito => Volatile.Read(ref _predefinito);

        /// <summary>
        /// Alla disattivazione di Milano: chiude il bus in uso (sottoscrizioni rilasciate, consegne in coda scartate) e ne
        /// prepara uno nuovo per la prossima attivazione.
        /// </summary>
        internal static void Rinnova() => Interlocked.Exchange(ref _predefinito, new EventBus()).Chiudi();
    }
}
