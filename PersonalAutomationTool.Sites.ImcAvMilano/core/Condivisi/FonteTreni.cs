using System;
using System.Collections.Generic;
using System.IO;
using System.Globalization;
using PersonalAutomationTool.Sites.ImcAvMilano.Modules.Database;

namespace PersonalAutomationTool.Sites.ImcAvMilano.Core.Condivisi
{
    /// <summary>
    /// I treni di Milano: la tabella <c>flotte</c> di <c>train_software.db</c>. Lo storico delle rinomine, che sta nello stesso
    /// file locale, non viaggia su SharePoint e non viene toccato.
    /// </summary>
    internal sealed class FonteTreni(string cartellaSnapshot, string percorsoLocale, Action treniCambiati)
        : FonteTabella("Treni", CartellaCondivisa.NomeTreni, cartellaSnapshot, percorsoLocale)
    {
        protected override string Tabella => "flotte";

        protected override IReadOnlyList<string> Colonne { get; } = ["tipo", "treno", "loco", "software"];

        protected override string SqlCreazione =>
            "CREATE TABLE IF NOT EXISTS flotte (id INTEGER PRIMARY KEY AUTOINCREMENT, tipo TEXT NOT NULL, treno INTEGER NOT NULL, " +
            "loco INTEGER NOT NULL, software TEXT NOT NULL);";

        protected override string Chiave(RigaDati riga) => $"{riga.Valori[0]} {riga.Valori[2]}";

        protected override string? Difetto(RigaDati riga)
        {
            string[] v = riga.Valori;
            if (string.IsNullOrWhiteSpace(v[0])) return "manca il tipo";
            if (!Positivo(v[1])) return $"il treno «{v[1]}» non è un numero valido";
            if (!Positivo(v[2])) return $"la loco «{v[2]}» non è un numero valido";
            return string.IsNullOrWhiteSpace(v[3]) ? "manca il software" : null;
        }

        /// <summary>
        /// Senza snapshot una riga ancora uguale al seed del programma non l'ha toccata nessuno: su un PC nuovo SharePoint la
        /// aggiorna, invece di scambiarla per una modifica fatta a mano.
        /// </summary>
        protected override IReadOnlyDictionary<string, RigaDati>? BaseIniziale()
        {
            using Stream? seed = typeof(FonteTreni).Assembly.GetManifestResourceStream(DatabaseSeedSyncService.RisorsaTreni);
            if (seed is null) return null;
            using var memoria = new MemoryStream();
            seed.CopyTo(memoria);
            return LeggiCondivisa(memoria.ToArray()).Righe;
        }

        protected override void DopoScrittura() => treniCambiati();

        private static bool Positivo(string testo) => int.TryParse(testo, NumberStyles.None, CultureInfo.InvariantCulture, out int n) && n > 0;
    }
}
