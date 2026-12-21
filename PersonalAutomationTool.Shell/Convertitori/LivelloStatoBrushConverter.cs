using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using PersonalAutomationTool.Shell.Siti;

namespace PersonalAutomationTool.Shell.Convertitori
{
    /// <summary>
    /// Colore del pallino di una voce di stato (barra in basso, IMPOSTAZIONI): verde, arancio, rosso o grigio,
    /// presi dal tema (<c>core/Stili/Tema.xaml</c>). Accetta <see cref="LivelloStato"/>.
    /// </summary>
    public sealed class LivelloStatoBrushConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            string chiave = value is LivelloStato livello
                ? livello switch
                {
                    LivelloStato.Ok => "BrushPuntoOk",
                    LivelloStato.Attenzione => "BrushPuntoAttenzione",
                    LivelloStato.Errore => "BrushPuntoErrore",
                    _ => "BrushPuntoSpento",
                }
                : "BrushPuntoSpento";

            return Application.Current?.TryFindResource(chiave) as Brush ?? Brushes.Gray;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }
}
