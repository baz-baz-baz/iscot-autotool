using System;
using System.Globalization;

namespace PersonalAutomationTool.Core.Cantieri
{
    /// <summary>
    /// Un turno di lavoro di un cantiere (DESIGN_CANTIERI.md §7.10), dall'ora <see cref="Inizio"/> inclusa all'ora
    /// <see cref="Fine"/> esclusa. Un turno con la fine prima dell'inizio attraversa la mezzanotte: il 22:00–06:00 vale
    /// per le 23:30 e per le 05:59, non per le 06:00. Immutabile, senza stato: funzione pura, condivisibile fra thread.
    /// </summary>
    /// <param name="Nome">Es. <c>1° Turno</c>.</param>
    public sealed record TurnoCantiere(string Nome, TimeOnly Inizio, TimeOnly Fine)
    {
        /// <summary>Vero se <paramref name="ora"/> cade nel turno. Un turno con inizio uguale alla fine è vuoto.</summary>
        public bool Contiene(TimeOnly ora) =>
            Inizio <= Fine
                ? ora >= Inizio && ora < Fine
                : ora >= Inizio || ora < Fine;

        /// <summary>Es. <c>09:00–18:00</c>.</summary>
        public string Orario =>
            $"{Inizio.ToString("HH:mm", CultureInfo.InvariantCulture)}–{Fine.ToString("HH:mm", CultureInfo.InvariantCulture)}";

        /// <summary>Es. <c>1° Turno · 09:00–18:00</c>: il testo della barra laterale.</summary>
        public string Descrizione => $"{Nome} · {Orario}";
    }
}
