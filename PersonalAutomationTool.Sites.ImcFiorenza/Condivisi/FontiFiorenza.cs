using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using PersonalAutomationTool.Shell.Infrastruttura;
using PersonalAutomationTool.Sites.ImcFiorenza.Dati;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Condivisi
{
    /// <summary>
    /// I treni di Fiorenza: la tabella <c>flotte</c>, una riga per treno. Regole del cantiere: solo ETR421, ETR521-S1 ed ETR521;
    /// STB Regional soltanto sugli ETR521, ELO soltanto sugli altri due. Un file che le viola non è di Fiorenza, o è sbagliato:
    /// si rifiuta per intero.
    /// </summary>
    internal sealed class FonteTreni(string cartellaSnapshot, DatabaseFiorenza database, RegistroAnomalie anomalie)
        : FonteTabella("Treni", CartellaCondivisa.NomeTreni, cartellaSnapshot, database, anomalie)
    {
        private const string SoloStb = "ETR521";
        private static readonly string[] Flotte = ["ETR421", "ETR521-S1", SoloStb];

        public override string Tabella => EditorTabelle.Flotte;

        protected override IReadOnlyList<string> Colonne { get; } = ["tipo", "treno", "software", "note"];

        protected override string Chiave(RigaDati riga) => $"{riga.Valori[0]} {riga.Valori[1]}";

        protected override IEnumerable<RigaDati> RigheIniziali() => DatabaseFiorenza.TreniIniziali()
            .Select(t => new RigaDati([t.Tipo, t.Treno.ToString(CultureInfo.InvariantCulture), t.Software, string.Empty]));

        protected override string? Difetto(RigaDati riga)
        {
            string tipo = riga.Valori[0], treno = riga.Valori[1], software = riga.Valori[2];
            if (!Flotte.Contains(tipo, StringComparer.Ordinal)) return $"«{tipo}» non è una flotta di IMC Fiorenza";
            if (!int.TryParse(treno, NumberStyles.None, CultureInfo.InvariantCulture, out int numero) || numero < 1)
                return $"il treno «{treno}» non è un numero valido";
            if (software.StartsWith("STB", StringComparison.OrdinalIgnoreCase) && tipo != SoloStb) return $"software STB su un {tipo}";
            if (software.StartsWith("ELO", StringComparison.OrdinalIgnoreCase) && tipo == SoloStb) return $"software ELO su un {tipo}";
            return null;
        }
    }

    /// <summary>La rubrica di Fiorenza: la tabella <c>indirizzi_email</c>, un contatto per indirizzo.</summary>
    internal sealed class FonteRubrica(string cartellaSnapshot, DatabaseFiorenza database, RegistroAnomalie anomalie)
        : FonteTabella("Rubrica", CartellaCondivisa.NomeRubrica, cartellaSnapshot, database, anomalie)
    {
        public override string Tabella => EditorTabelle.Rubrica;

        protected override IReadOnlyList<string> Colonne { get; } = ["nome", "email", "categoria"];

        protected override string Chiave(RigaDati riga) => riga.Valori[1].Trim();

        protected override string? Difetto(RigaDati riga) => EIndirizzo(riga.Valori[1]) ? null : "l'indirizzo email manca o non è valido";

        /// <summary>Un controllo di forma, non di esistenza: qualcosa, una chiocciola, un dominio con il punto, niente spazi.</summary>
        internal static bool EIndirizzo(string testo)
        {
            int chiocciola = testo.IndexOf('@', StringComparison.Ordinal);
            return chiocciola > 0 && chiocciola == testo.LastIndexOf('@') && testo.LastIndexOf('.') > chiocciola + 1 &&
                   !testo.EndsWith('.') && !testo.Any(c => char.IsWhiteSpace(c) || c == ';');
        }
    }
}
