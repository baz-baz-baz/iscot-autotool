using System.Threading;

namespace PersonalAutomationTool.Core.RealtimeImc
{
    /// <summary>
    /// L'ultimo tabulato REALTIME IMC letto con successo, a disposizione di tutta l'applicazione.
    ///
    /// <para>
    /// È il complemento dell'evento <see cref="Eventi.TabulatoRealtimeImcAggiornato"/>: l'evento avvisa chi
    /// è già in ascolto, questo stato serve a chi arriva dopo (un modulo aperto più tardi, il confronto con
    /// VERIFICHE al primo calcolo). Il tabulato è immutabile e viene sostituito per intero, o tolto del tutto
    /// da "Cancella Realtime" (<see cref="Svuota"/>), quindi leggerlo da qualunque thread non richiede lock.
    /// </para>
    /// </summary>
    public sealed class StatoRealtimeImc
    {
        /// <summary>Lo stato dell'applicazione, aggiornato da <see cref="MonitorRealtimeImc"/>.</summary>
        public static StatoRealtimeImc Predefinito { get; } = new();

        private TabulatoRealtimeImc? _ultimo;

        /// <summary>
        /// L'ultimo tabulato letto; <see langword="null"/> finché il file non è mai stato letto, o dopo
        /// "Cancella Realtime".
        /// </summary>
        public TabulatoRealtimeImc? Ultimo => Volatile.Read(ref _ultimo);

        internal void Imposta(TabulatoRealtimeImc tabulato) => Volatile.Write(ref _ultimo, tabulato);

        /// <summary>Dimentica l'ultimo tabulato (<see cref="CancellazioneRealtimeImc"/>): <see cref="Ultimo"/> torna vuoto.</summary>
        internal void Svuota() => Volatile.Write(ref _ultimo, null);
    }
}
