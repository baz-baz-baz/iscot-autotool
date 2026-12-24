using System;
using System.Collections.Generic;
using System.Globalization;
using PersonalAutomationTool.Sites.ImcAvMilano.Modules.Strumentazioni;

namespace PersonalAutomationTool.Sites.ImcAvMilano.Core.Condivisi
{
    /// <summary>
    /// Gli strumenti di misura di Milano: la tabella <c>strumenti</c> di <c>strumenti_milano.db</c>, uno per numero di serie. Il file condiviso può
    /// non esserci ancora, o essere vuoto: Milano parte senza strumenti. Una scadenza può mancare, ma se c'è dev'essere una data vera.
    /// </summary>
    internal sealed class FonteStrumenti(string cartellaSnapshot, string percorsoLocale)
        : FonteTabella("Strumenti", CartellaCondivisa.NomeStrumenti, cartellaSnapshot, percorsoLocale)
    {
        public override bool PuoMancare => true;

        protected override bool AmmetteVuota => true;

        protected override string Tabella => ArchivioStrumenti.Tabella;

        protected override IReadOnlyList<string> Colonne => ArchivioStrumenti.Colonne;

        protected override string SqlCreazione => ArchivioStrumenti.SqlCreazione;

        protected override string Chiave(RigaDati riga) => Strumento.ChiaveDi(riga.Valori[1]);

        protected override string? Difetto(RigaDati riga)
        {
            if (riga.Valori[0].Trim().Length == 0) return "manca il nome dello strumento";
            if (Chiave(riga).Length == 0) return "manca il numero di serie";
            string scadenza = riga.Valori[2];
            return scadenza.Length == 0 || DateOnly.TryParseExact(scadenza, Strumento.FormatoArchivio, CultureInfo.InvariantCulture, DateTimeStyles.None, out _)
                ? null
                : $"la scadenza «{scadenza}» non è una data scritta come 2027-04-08";
        }
    }
}
