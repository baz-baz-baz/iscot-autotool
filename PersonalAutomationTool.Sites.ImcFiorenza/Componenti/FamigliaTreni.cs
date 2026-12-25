using System;
using System.Collections.Generic;
using System.Linq;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Componenti
{
    /// <summary>I treni che montano gli stessi apparati, e hanno quindi lo stesso catalogo. I cataloghi di due famiglie non si mescolano mai.</summary>
    public enum FamigliaTreni
    {
        /// <summary>ETR421 ed ETR522, che nel database e nelle cartelle è l'ETR521-S1.</summary>
        Etr421522,
        Etr521,
    }

    /// <summary>Di quale famiglia è un treno, e come si chiama il suo catalogo. Funzioni pure.</summary>
    public static class Famiglie
    {
        public static IReadOnlyList<FamigliaTreni> Tutte { get; } = [FamigliaTreni.Etr421522, FamigliaTreni.Etr521];

        /// <summary>Come si chiama nel database dei componenti: «ETR_421_522».</summary>
        public static string Codice(this FamigliaTreni famiglia) => famiglia == FamigliaTreni.Etr421522 ? "ETR_421_522" : "ETR_521";

        /// <summary>L'inverso di <see cref="Codice"/>; null se non è un codice.</summary>
        internal static FamigliaTreni? DaCodice(string codice)
        {
            foreach (var famiglia in Tutte)
                if (famiglia.Codice().Equals(codice, StringComparison.OrdinalIgnoreCase)) return famiglia;
            return null;
        }

        /// <summary>Come la chiama chi ci lavora: «421/522».</summary>
        public static string Sigla(this FamigliaTreni famiglia) => famiglia == FamigliaTreni.Etr421522 ? "421/522" : "521";

        /// <summary>«ETR 421/522».</summary>
        public static string Nome(this FamigliaTreni famiglia) => $"ETR {famiglia.Sigla()}";

        /// <summary>Il file Excel del cantiere da cui si ricava il suo catalogo.</summary>
        public static string NomeFile(this FamigliaTreni famiglia) => famiglia == FamigliaTreni.Etr421522 ? "421 - 522.xls" : "521.xls";

        /// <summary>
        /// Dal tipo di treno di un intervento («ETR521-S1»), dal veicolo di una NC («ETR521CAB1FNM») o dal rotabile di un foglio di lavoro
        /// («ETR522 (521-S1) - 017 - Cab1»). Un ETR521 «FNM» o «-S1» è un ETR522. Null se non si capisce: non si tira a indovinare.
        /// </summary>
        public static FamigliaTreni? Di(string? treno)
        {
            string sigla = new([.. (treno ?? string.Empty).Where(char.IsAsciiLetterOrDigit).Select(char.ToUpperInvariant)]);
            if (sigla.StartsWith("ETR", StringComparison.Ordinal)) sigla = sigla[3..];
            return sigla.Length < 3 ? null : sigla[..3] switch
            {
                "421" or "522" => FamigliaTreni.Etr421522,
                "521" => sigla[3..].StartsWith("S1", StringComparison.Ordinal) || sigla.Contains("FNM", StringComparison.Ordinal) ? FamigliaTreni.Etr421522 : FamigliaTreni.Etr521,
                _ => null,
            };
        }
    }
}
