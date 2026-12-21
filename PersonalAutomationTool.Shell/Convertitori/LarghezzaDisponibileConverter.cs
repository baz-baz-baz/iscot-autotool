using System;
using System.Globalization;
using System.Windows.Data;

namespace PersonalAutomationTool.Shell.Convertitori
{
    /// <summary>
    /// Larghezza disponibile meno un margine (<c>ConverterParameter</c>, in pixel), da usare come
    /// <c>MaxWidth</c> di un elemento a larghezza fissa dentro un <c>WrapPanel</c>: in WPF
    /// <c>MaxWidth</c> prevale su <c>Width</c>, quindi l'elemento resta della sua larghezza finché c'è
    /// spazio e si restringe solo su finestre più strette, invece di essere tagliato.
    /// Finché la larghezza non è nota (0, prima del primo layout) non pone alcun limite.
    /// </summary>
    public sealed class LarghezzaDisponibileConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is not double larghezza || larghezza <= 0 || double.IsNaN(larghezza))
                return double.PositiveInfinity;

            double margine = parameter is string testo && double.TryParse(testo, NumberStyles.Float, CultureInfo.InvariantCulture, out double m) ? m : 0;
            return Math.Max(0, larghezza - margine);
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }
}
