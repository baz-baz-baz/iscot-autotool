using System;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PersonalAutomationTool.Sites.ImcFiorenza.TimbroFirma;

namespace PersonalAutomationTool.Tests.Siti.ImcFiorenza.TimbroFirma
{
    /// <summary>Una firma inventata: uno scarabocchio blu su fondo trasparente, con tanto margine attorno. Mai una firma vera nel repository.</summary>
    internal static class FirmaDiProva
    {
        /// <summary>Il PNG di uno scarabocchio di <paramref name="larghezza"/> x <paramref name="altezza"/> punti dentro un margine vuoto.</summary>
        public static byte[] Png(int larghezza = 300, int altezza = 100, int margine = 60, Color? sfondo = null)
        {
            var disegno = new DrawingVisual();
            using (var tela = disegno.RenderOpen())
            {
                if (sfondo is { } colore) tela.DrawRectangle(new SolidColorBrush(colore), null, new Rect(0, 0, larghezza + 2 * margine, altezza + 2 * margine));
                double x = margine + 4, y = margine + 4, l = larghezza - 8, a = altezza - 8;
                var tratto = new StreamGeometry();
                using (var penna = tratto.Open())
                {
                    penna.BeginFigure(new Point(x, y + a), isFilled: false, isClosed: false);
                    penna.BezierTo(new Point(x + l * 0.2, y - a * 0.33), new Point(x + l * 0.25, y + a * 1.33), new Point(x + l * 0.5, y + a * 0.4), isStroked: true, isSmoothJoin: true);
                    penna.BezierTo(new Point(x + l * 0.7, y - a * 0.2), new Point(x + l * 0.7, y + a * 1.2), new Point(x + l, y), isStroked: true, isSmoothJoin: true);
                }
                tela.DrawGeometry(null, new Pen(new SolidColorBrush(Color.FromRgb(20, 40, 160)), 6), tratto);
            }
            var immagine = new RenderTargetBitmap(larghezza + 2 * margine, altezza + 2 * margine, 96, 96, PixelFormats.Pbgra32);
            immagine.Render(disegno);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(immagine));
            using var file = new MemoryStream();
            png.Save(file);
            return file.ToArray();
        }

        public static ImmagineFirma Immagine(int larghezza = 300, int altezza = 100) => ImmagineFirma.Leggi(Png(larghezza, altezza));
    }
}
