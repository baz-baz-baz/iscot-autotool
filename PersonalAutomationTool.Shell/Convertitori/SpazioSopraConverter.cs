using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace PersonalAutomationTool.Shell.Convertitori
{
    /// <summary>
    /// Lo spazio in più sopra una voce della barra laterale (<c>VoceNavigazione.SpazioSopra</c>, in pixel) come margine
    /// del suo contenitore: si somma al margine che la voce ha già dal proprio stile.
    /// </summary>
    public sealed class SpazioSopraConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
            value is double spazio && !double.IsNaN(spazio) && !double.IsInfinity(spazio)
                ? new Thickness(0, spazio, 0, 0)
                : new Thickness(0);

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }
}
