using System;
using System.Collections.Generic;
using PersonalAutomationTool.Shell.Siti;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Turni
{
    /// <summary>
    /// I due turni di IMC Fiorenza, come li ha indicati il committente: 1° Turno dalle 09:00 alle 18:00, 2° Turno dalle 22:00
    /// alle 06:00. Le ore fra i due (06:00–09:00 e 18:00–22:00) sono fuori turno. Valori immutabili, letti dal descrittore
    /// del sito e dalla Panoramica.
    /// </summary>
    public static class TurniFiorenza
    {
        /// <summary>1° Turno, 09:00–18:00.</summary>
        public static TurnoSito Primo { get; } = new("1° Turno", new TimeOnly(9, 0), new TimeOnly(18, 0));

        /// <summary>2° Turno, 22:00–06:00: attraversa la mezzanotte.</summary>
        public static TurnoSito Secondo { get; } = new("2° Turno", new TimeOnly(22, 0), new TimeOnly(6, 0));

        /// <summary>I turni nell'ordine in cui si mostrano.</summary>
        public static IReadOnlyList<TurnoSito> Elenco { get; } = [Primo, Secondo];
    }
}
