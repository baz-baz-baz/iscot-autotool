using System;
using System.Windows;
using System.Windows.Controls;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Pagine
{
    /// <summary>
    /// Due elementi: un testo e, alla sua destra, ciò che gli sta accanto (pulsanti, un'etichetta). Con la finestra stretta, quando al testo resterebbero poche
    /// lettere per riga, il secondo va sotto e il testo prende tutta la larghezza.
    /// </summary>
    public sealed class AccantoOSotto : Panel
    {
        private const double MinimoTesto = 160, SpazioAccanto = 12, SpazioSotto = 8;

        private bool _sotto;

        protected override Size MeasureOverride(Size availableSize)
        {
            var (testo, altro) = (InternalChildren[0], InternalChildren[1]);
            testo.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            altro.Measure(new Size(availableSize.Width, double.PositiveInfinity));
            double resto = availableSize.Width - altro.DesiredSize.Width - SpazioAccanto;
            _sotto = resto < Math.Min(testo.DesiredSize.Width, MinimoTesto);
            testo.Measure(new Size(_sotto ? availableSize.Width : resto, double.PositiveInfinity));

            var (primo, secondo) = (testo.DesiredSize, altro.DesiredSize);
            return _sotto
                ? new Size(Math.Max(primo.Width, secondo.Width), primo.Height + SpazioSotto + secondo.Height)
                : new Size(primo.Width + SpazioAccanto + secondo.Width, Math.Max(primo.Height, secondo.Height));
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            var (testo, altro) = (InternalChildren[0], InternalChildren[1]);
            var (primo, secondo) = (testo.DesiredSize, altro.DesiredSize);
            testo.Arrange(_sotto ? new Rect(0, 0, finalSize.Width, primo.Height) : new Rect(0, 0, Math.Max(0, finalSize.Width - secondo.Width - SpazioAccanto), finalSize.Height));
            altro.Arrange(_sotto ? new Rect(0, primo.Height + SpazioSotto, secondo.Width, secondo.Height) : new Rect(Math.Max(0, finalSize.Width - secondo.Width), 0, secondo.Width, finalSize.Height));
            return finalSize;
        }
    }
}
