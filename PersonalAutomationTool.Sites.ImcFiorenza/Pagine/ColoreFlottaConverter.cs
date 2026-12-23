using System;
using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Pagine
{
    /// <summary>
    /// Il quadratino colorato accanto a un tipo di treno di IMC Fiorenza: solo un segno per riconoscerlo, uguale nel tema chiaro e in
    /// quello scuro. Un tipo nuovo, che qui non ha un colore, è grigio.
    /// </summary>
    public sealed class ColoreFlottaConverter : IValueConverter
    {
        private static readonly Brush Etr421 = Crea(0xD1, 0x9A, 0x3A);
        private static readonly Brush Etr521 = Crea(0x3F, 0xA7, 0xA0);
        private static readonly Brush Etr521S1 = Crea(0x8B, 0x6F, 0xD8);
        private static readonly Brush Altro = Crea(0x94, 0xA3, 0xB8);

        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value switch
        {
            "ETR421" => Etr421,
            "ETR521" => Etr521,
            "ETR521-S1" => Etr521S1,
            _ => Altro,
        };

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();

        private static SolidColorBrush Crea(byte rosso, byte verde, byte blu)
        {
            var pennello = new SolidColorBrush(Color.FromRgb(rosso, verde, blu));
            pennello.Freeze();
            return pennello;
        }
    }
}
