using System.Linq;
using System.Text;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Documenti
{
    /// <summary>Ciò che un testo scritto a mano, o incollato da Word e da Outlook, porta con sé senza che si veda, prima che entri in un documento o in una mail.</summary>
    internal static class TestoIncollato
    {
        /// <summary>Un solo modo di andare a capo, compreso quello manuale di Word (Maiusc+Invio, U+000B), che <see cref="string.ReplaceLineEndings(string)"/> non conosce.</summary>
        public static string ACapo(string testo, string con = "\n") => testo.Replace('\v', '\n').ReplaceLineEndings(con);

        /// <summary>
        /// Il testo per una cella di Excel: una tabulazione, che stampata sarebbe un riquadro, diventa uno spazio; gli altri caratteri di controllo, e quelli che in
        /// XML non possono stare, con cui il file non si aprirebbe, si tolgono. Mezza emoji (un testo tagliato a metà) diventa il segno di carattere sconosciuto.
        /// </summary>
        public static string PerCella(string testo) => string.Concat(ACapo(testo).Replace('\t', ' ').EnumerateRunes().Where(r => r.Value == '\n' || !(Rune.IsControl(r) || r.Value is 0xFFFE or 0xFFFF)));
    }
}
