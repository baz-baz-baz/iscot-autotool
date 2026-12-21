using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;

namespace PersonalAutomationTool.Sites.ImcAvMilano.Core.Converters
{
    /// <summary>
    /// Colore di una flotta (il quadratino accanto al treno, come nel mockup) dal tipo o dal nome di una cartella madre:
    /// "ETR700", "ETR1000 I-F", "E404P 21"… Colori di <see cref="ColoriFlotte"/>; per una flotta sconosciuta il grigio del
    /// tema (<c>BrushPuntoSpento</c>).
    /// </summary>
    public sealed class ColoreFlottaConverter : IValueConverter
    {
        /// <summary>La chiave del colore (<see cref="ColoriFlotte.PerChiave"/>). Funzione pura, per i test.</summary>
        public static string ChiaveRisorsa(string? nome)
        {
            // Solo lettere e cifre, maiuscole: "ETR1000 I-F 07" → "ETR1000IF07".
            var compatto = new System.Text.StringBuilder();
            foreach (char c in nome ?? string.Empty)
                if (char.IsLetterOrDigit(c)) compatto.Append(char.ToUpperInvariant(c));
            string n = compatto.ToString();

            // Dal più specifico al più generico: "ETR1000IF" e "ETR1000FH" iniziano anche con "ETR1000".
            if (n.StartsWith("ETR1000IF", StringComparison.Ordinal)) return "BrushFlottaEtr1000If";
            if (n.StartsWith("ETR1001FH", StringComparison.Ordinal) || n.StartsWith("ETR1000FH", StringComparison.Ordinal)) return "BrushFlottaEtr1001Fh";
            if (n.StartsWith("ETR1000", StringComparison.Ordinal)) return "BrushFlottaEtr1000";
            if (n.StartsWith("ETR700", StringComparison.Ordinal)) return "BrushFlottaEtr700";
            if (n.StartsWith("E404P", StringComparison.Ordinal) || n.StartsWith("ETR500", StringComparison.Ordinal)) return "BrushFlottaE404P";
            if (n.StartsWith("ETR421", StringComparison.Ordinal)) return "BrushFlottaEtr421";
            if (n.StartsWith("ETR521", StringComparison.Ordinal)) return "BrushFlottaEtr521";
            if (n.StartsWith("ETR522", StringComparison.Ordinal)) return "BrushFlottaEtr522";
            return "BrushPuntoSpento";
        }

        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            string chiave = ChiaveRisorsa(value as string);
            return ColoriFlotte.PerChiave(chiave) ?? Application.Current?.TryFindResource(chiave) as Brush ?? Brushes.Gray;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }
}
