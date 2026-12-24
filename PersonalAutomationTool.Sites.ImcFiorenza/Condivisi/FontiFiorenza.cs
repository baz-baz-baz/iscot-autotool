using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using PersonalAutomationTool.Shell.Infrastruttura;
using PersonalAutomationTool.Sites.ImcFiorenza.Dati;
using PersonalAutomationTool.Sites.ImcFiorenza.Strumenti;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Condivisi
{
    /// <summary>
    /// I treni di Fiorenza: la tabella <c>flotte</c>, una riga per treno. Un file che viola <see cref="RegoleTreni"/> non è di Fiorenza, o è
    /// sbagliato: si rifiuta per intero.
    /// </summary>
    internal sealed class FonteTreni(string cartellaSnapshot, DatabaseFiorenza database, RegistroAnomalie anomalie)
        : FonteTabella("Treni", CartellaCondivisa.NomeTreni, cartellaSnapshot, database, anomalie)
    {
        public override string Tabella => EditorTabelle.Flotte;

        protected override IReadOnlyList<string> Colonne { get; } = ["tipo", "treno", "software", "note"];

        protected override string Chiave(RigaDati riga) => $"{riga.Valori[0]} {riga.Valori[1]}";

        protected override IEnumerable<RigaDati> RigheIniziali() => DatabaseFiorenza.TreniIniziali()
            .Select(t => new RigaDati([t.Tipo, t.Treno.ToString(CultureInfo.InvariantCulture), t.Software, string.Empty]));

        /// <summary>«015» e «15» sono lo stesso treno: senza questo sembrerebbe tolto uno e aggiunto un altro.</summary>
        protected override RigaDati Normalizza(RigaDati riga)
        {
            var pulita = base.Normalizza(riga);
            pulita.Valori[1] = RegoleTreni.Numero(pulita.Valori[1]);
            return pulita;
        }

        protected override string? Difetto(RigaDati riga) => RegoleTreni.Difetto(riga.Valori[0], riga.Valori[1], riga.Valori[2]);

        protected override IReadOnlyList<string> Strane(IEnumerable<RigaDati> righe) =>
            RegoleTreni.DaControllare(righe.Select(r => (r.Valori[0], r.Valori[1], r.Valori[2])));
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

    /// <summary>
    /// Gli strumenti di misura di Fiorenza: la tabella <c>strumenti</c>, uno per numero di serie. Una scadenza può mancare, ma se c'è dev'essere
    /// una data vera: finisce nei documenti.
    /// </summary>
    internal sealed class FonteStrumenti(string cartellaSnapshot, DatabaseFiorenza database, RegistroAnomalie anomalie)
        : FonteTabella("Strumenti", CartellaCondivisa.NomeStrumenti, cartellaSnapshot, database, anomalie)
    {
        public override string Tabella => ArchivioStrumenti.Tabella;

        public override bool PuoMancare => true;

        protected override IReadOnlyList<string> Colonne => ArchivioStrumenti.Colonne;

        protected override string Chiave(RigaDati riga) => Strumento.ChiaveDi(riga.Valori[1]);

        protected override string? Difetto(RigaDati riga)
        {
            if (riga.Valori[0].Length == 0) return "manca il nome dello strumento";
            if (Chiave(riga).Length == 0) return "manca il numero di serie";
            string scadenza = riga.Valori[2];
            return scadenza.Length == 0 || DateOnly.TryParseExact(scadenza, Strumento.FormatoArchivio, CultureInfo.InvariantCulture, DateTimeStyles.None, out _)
                ? null
                : $"la scadenza «{scadenza}» non è una data scritta come 2027-04-08";
        }
    }
}
