using System.Threading;

namespace PersonalAutomationTool.Sites.ImcAvMilano.Core.RealtimeImc
{
    /// <summary>
    /// L'ultimo tabulato REALTIME IMC letto con successo, a disposizione di tutta l'applicazione.
    ///
    /// <para>
    /// È il complemento dell'evento <see cref="Eventi.TabulatoRealtimeImcAggiornato"/>: l'evento avvisa chi
    /// è già in ascolto, questo stato serve a chi arriva dopo (un modulo aperto più tardi, il confronto con
    /// VERIFICHE al primo calcolo). Il tabulato è immutabile e viene sostituito per intero e mai tolto: un
    /// Realtime già letto resta finché non ne arriva uno nuovo. Leggerlo da qualunque thread non richiede lock.
    /// </para>
    /// </summary>
    public sealed class StatoRealtimeImc
    {
        /// <summary>Lo stato dell'applicazione, aggiornato da <see cref="MonitorRealtimeImc"/>.</summary>
        public static StatoRealtimeImc Predefinito { get; private set; } = new();

        /// <summary>Alla disattivazione di Milano: nessun tabulato resta in memoria.</summary>
        internal static void Azzera() => Predefinito = new StatoRealtimeImc();

        private TabulatoRealtimeImc? _ultimo;

        /// <summary>
        /// L'ultimo tabulato letto; <see langword="null"/> finché il file non è mai stato letto.
        /// </summary>
        public TabulatoRealtimeImc? Ultimo => Volatile.Read(ref _ultimo);

        internal void Imposta(TabulatoRealtimeImc tabulato) => Volatile.Write(ref _ultimo, tabulato);
    }
}
