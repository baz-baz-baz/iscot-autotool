using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Interventi
{
    /// <summary>
    /// Ciò che dice il nome di un ordine di lavoro del cliente, es. <c>OdL N°=100001234567 ETR 522 (521-S1)-812 CAB2.pdf</c>. Il PDF è una
    /// scansione senza testo: il nome è l'unica cosa che si può leggere.
    ///
    /// <para>Nel numero del treno la prima cifra 8 indica la cabina 2: «812» è il treno 12, cabina 2.</para>
    /// </summary>
    /// <param name="Tipo">Il tipo com'è nel database di Fiorenza.</param>
    /// <param name="Treno">Il numero, senza zeri davanti.</param>
    /// <param name="Cabine">«1», «2» o tutte e due.</param>
    public sealed partial record OrdineDiLavoro(string Avviso, string Tipo, string Treno, IReadOnlyList<string> Cabine)
    {
        /// <summary>Null se il nome non è quello di un ordine di lavoro.</summary>
        public static OrdineDiLavoro? Leggi(string file)
        {
            string nome = Path.GetFileNameWithoutExtension(file);
            var trovato = Nome().Match(nome);
            if (!trovato.Success) return null;

            string flotta = trovato.Groups["flotta"].Value;
            string tipo = flotta == "522" || (flotta == "521" && trovato.Groups["variante"].Value.Contains("S1", StringComparison.OrdinalIgnoreCase))
                ? "ETR521-S1" : $"ETR{flotta}";

            int numero = int.Parse(trovato.Groups["treno"].Value, CultureInfo.InvariantCulture);
            string[] cabine = [.. Cabina().Matches(trovato.Groups["resto"].Value).Select(m => m.Groups[1].Value).Distinct().Order(StringComparer.Ordinal)];
            if (cabine.Length == 0) cabine = [numero >= 800 ? "2" : "1"];
            if (numero >= 800) numero -= 800;
            return numero == 0 ? null : new OrdineDiLavoro(trovato.Groups["avviso"].Value, tipo, numero.ToString(CultureInfo.InvariantCulture), cabine);
        }

        [GeneratedRegex(@"^\s*OdL\b\D*(?<avviso>\d{9,14})\D+?ETR\s*(?<flotta>\d{3})(?<variante>.*?)-\s*(?<treno>\d{2,3})(?!\d)(?<resto>.*)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
        private static partial Regex Nome();

        [GeneratedRegex(@"CAB\D{0,2}([12])(?!\d)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
        private static partial Regex Cabina();
    }
}
