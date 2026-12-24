using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Dati
{
    /// <summary>
    /// Che cosa può esserci nella tabella dei treni: le flotte del cantiere, STB Regional soltanto sugli ETR521 ed ELO soltanto sugli altri
    /// due. Le stesse regole per il file condiviso e per ciò che si scrive a mano in Sviluppo › Database.
    /// </summary>
    internal static partial class RegoleTreni
    {
        private const string SoloStb = "ETR521";

        /// <summary>Su quanti treni dev'esserci una versione perché sia quella solita.</summary>
        private const int TreniDellaVersioneSolita = 3;

        private static readonly string[] Flotte = ["ETR421", "ETR521-S1", SoloStb];

        [GeneratedRegex(@"^(?<inizio>.*?)(?<numero>\d{1,9})$", RegexOptions.CultureInvariant)]
        private static partial Regex NumeroFinale();

        /// <summary>Il numero del treno senza zeri davanti; com'era se non è un numero.</summary>
        public static string Numero(string treno) =>
            int.TryParse(treno, NumberStyles.None, CultureInfo.InvariantCulture, out int numero) ? numero.ToString(CultureInfo.InvariantCulture) : treno;

        /// <summary>Che cosa non va in un treno; null se va bene. Il software può mancare: ci pensa <see cref="DaControllare"/>.</summary>
        public static string? Difetto(string tipo, string treno, string software)
        {
            if (!Flotte.Contains(tipo, StringComparer.Ordinal)) return $"«{tipo}» non è una flotta di IMC Fiorenza (sono {string.Join(", ", Flotte)})";
            if (!int.TryParse(treno, NumberStyles.None, CultureInfo.InvariantCulture, out int numero) || numero < 1) return $"il treno «{treno}» non è un numero valido";
            if (software.StartsWith("STB", StringComparison.OrdinalIgnoreCase) && tipo != SoloStb) return $"software STB su un {tipo}";
            if (software.StartsWith("ELO", StringComparison.OrdinalIgnoreCase) && tipo == SoloStb) return $"software ELO su un {tipo}";
            return null;
        }

        /// <summary>
        /// Treni validi ma strani, da far vedere a qualcuno: senza software, o con una versione che ha un treno solo e differisce da quella solita
        /// per il numero finale più alto. Trascinando una cella Excel fa proprio così, «CR2» diventa CR3, CR4…; però può anche essere il
        /// primo treno aggiornato davvero, perciò si segnala e non si corregge.
        /// </summary>
        public static IReadOnlyList<string> DaControllare(IEnumerable<(string Tipo, string Treno, string Software)> treni)
        {
            var tutti = treni.ToList();
            var strani = tutti.Where(t => string.IsNullOrWhiteSpace(t.Software)).Select(t => $"{t.Tipo} {t.Treno} senza software").ToList();

            var versioni = tutti.Select(t => (Treno: t, Numero: NumeroFinale().Match(t.Software.Trim()))).Where(v => v.Numero.Success)
                .GroupBy(v => v.Numero.Groups["inizio"].Value, StringComparer.OrdinalIgnoreCase);
            foreach (var famiglia in versioni)
            {
                var perNumero = famiglia.GroupBy(v => int.Parse(v.Numero.Groups["numero"].Value, CultureInfo.InvariantCulture)).ToList();
                var solita = perNumero.MaxBy(g => g.Count())!;
                if (solita.Count() < TreniDellaVersioneSolita) continue;
                strani.AddRange(perNumero.Where(g => g.Key > solita.Key && g.Count() == 1).Select(g => g.Single().Treno)
                    .Select(t => $"{t.Tipo} {t.Treno} è l'unico con «{t.Software}», gli altri hanno «{solita.First().Treno.Software}»"));
            }
            return strani;
        }
    }
}
