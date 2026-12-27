using System;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Documenti
{
    /// <summary>
    /// La data dell'avaria com'è nel foglio di lavoro, una casella sola: «18/12/2026 - 08:27». La pagina ne fa due campi; qui si divide e si
    /// ricompone, così l'archivio, i documenti e gli interventi di prima restano come sono. Funzioni pure.
    /// </summary>
    /// <param name="Ora">«08:27»; vuota se manca.</param>
    /// <param name="Libero">Il testo intero quando non è una data con la sua ora, scritto a mano prima che i campi fossero due; vuoto se si capisce.</param>
    internal readonly partial record struct MomentoAvaria(DateTime? Giorno, string Ora, string Libero = "")
    {
        public static MomentoAvaria Leggi(string testo)
        {
            testo = testo.Trim();
            if (testo.Length == 0) return new(null, string.Empty);
            if (Forma().Match(testo) is { Success: true } letto)
            {
                var (scritto, scritta) = (letto.Groups["data"], letto.Groups["ora"]);
                var giorno = DataOra.Data(scritto.Value);
                var ora = DataOra.Ora(scritta.Value);
                if (scritto.Success == giorno.HasValue && scritta.Success == ora.HasValue) return new(giorno, ora is { } o ? DataOra.Testo(o) : string.Empty);
            }
            return new(null, string.Empty, testo);
        }

        /// <summary>Come la vuole il foglio di lavoro; con uno solo dei due c'è solo quello.</summary>
        public string Testo => string.Join(" - ", new[] { Giorno?.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) ?? Libero, Ora }.Where(t => t.Length > 0));

        [GeneratedRegex(@"^(?:(?<data>\d{1,2}[/.-]\d{1,2}[/.-]\d{2,4})(?:(?:\s*-\s*|\s+)(?:(?:ore|alle)\s+)?(?<ora>\d{1,2}[:.]\d{2}))?|(?<ora>\d{1,2}:\d{2}))$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
        private static partial Regex Forma();
    }
}
