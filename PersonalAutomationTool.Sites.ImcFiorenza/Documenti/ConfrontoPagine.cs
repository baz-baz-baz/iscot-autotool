using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Media.Imaging;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Documenti
{
    /// <summary>
    /// Il controllo di ogni documento prima di consegnarlo: fuori dai campi compilati la pagina dev'essere identica a quella del
    /// modello, pixel per pixel, e ogni testo scritto deve comparire per intero dentro il suo riquadro.
    /// </summary>
    internal static class ConfrontoPagine
    {
        /// <summary>I pixel in larghezza delle immagini confrontate: circa 220 per pollice su un A4.</summary>
        public const int Larghezza = 1800;

        /// <summary>Quanto un testo può sporgere dal riquadro, in punti: lo spessore di un bordo.</summary>
        private const double Tolleranza = 0.75;

        /// <summary>Conta i pixel diversi fuori dai <paramref name="esclusi"/> (in punti).</summary>
        public static int PixelDiversi(BitmapSource modello, BitmapSource documento, Size formato, IEnumerable<Rect> esclusi)
        {
            int larghezza = modello.PixelWidth, altezza = modello.PixelHeight;
            if (documento.PixelWidth != larghezza || documento.PixelHeight != altezza) return larghezza * altezza;

            var a = new uint[larghezza * altezza];
            var b = new uint[larghezza * altezza];
            modello.CopyPixels(a, larghezza * 4, 0);
            documento.CopyPixels(b, larghezza * 4, 0);

            double sx = larghezza / formato.Width, sy = altezza / formato.Height;
            foreach (var riquadro in esclusi)
            {
                int da = Math.Clamp((int)Math.Floor(riquadro.Left * sx), 0, larghezza), a2 = Math.Clamp((int)Math.Ceiling(riquadro.Right * sx), 0, larghezza);
                int sopra = Math.Clamp((int)Math.Floor(riquadro.Top * sy), 0, altezza), sotto = Math.Clamp((int)Math.Ceiling(riquadro.Bottom * sy), 0, altezza);
                for (int y = sopra; y < sotto; y++) Array.Copy(a, y * larghezza + da, b, y * larghezza + da, a2 - da);
            }

            int diversi = 0;
            for (int i = 0; i < a.Length; i++)
                if (((a[i] ^ b[i]) & 0xFFFFFF) != 0) diversi++;
            return diversi;
        }

        /// <summary>Dentro <paramref name="riquadro"/> (in punti) il documento ha qualcosa che nel modello non c'è.</summary>
        public static bool Disegnato(BitmapSource modello, BitmapSource documento, Size formato, Rect riquadro)
        {
            double sx = modello.PixelWidth / formato.Width, sy = modello.PixelHeight / formato.Height;
            var zona = new Int32Rect((int)(riquadro.X * sx), (int)(riquadro.Y * sy), Math.Max(1, (int)(riquadro.Width * sx)), Math.Max(1, (int)(riquadro.Height * sy)));
            uint[] Punti(BitmapSource pagina)
            {
                var punti = new uint[zona.Width * zona.Height];
                pagina.CopyPixels(zona, punti, zona.Width * 4, 0);
                return punti;
            }
            return !Punti(modello).AsSpan().SequenceEqual(Punti(documento));
        }

        /// <summary>Legge le lettere della prima pagina di un PDF.</summary>
        public static IReadOnlyList<Lettera> Lettere(byte[] pdf)
        {
            using var documento = PdfDocument.Open(pdf);
            Page pagina = documento.GetPage(1);
            double altezza = pagina.Height;
            return
            [
                .. pagina.Letters.Where(l => !string.IsNullOrWhiteSpace(l.Value)).Select(l => new Lettera(
                    l.Value,
                    Sinistra: Math.Min(l.StartBaseLine.X, l.EndBaseLine.X),
                    Destra: Math.Max(l.StartBaseLine.X, l.EndBaseLine.X),
                    Sopra: altezza - Math.Max(l.BoundingBox.Top, l.StartBaseLine.Y),
                    Base: altezza - l.StartBaseLine.Y,
                    Sotto: altezza - Math.Min(l.BoundingBox.Bottom, l.StartBaseLine.Y),
                    Corpo: l.PointSize)),
            ];
        }

        /// <summary>Vero se <paramref name="testo"/> si legge tutto dentro <paramref name="riquadro"/>, spazi a parte.</summary>
        /// <param name="conAltro">Vale anche se nel riquadro c'è dell'altro, prima o dopo.</param>
        public static bool Contiene(IReadOnlyList<Lettera> lettere, Rect riquadro, string testo, bool conAltro = false)
        {
            string scritto = SenzaSpazi(string.Concat(Dentro(lettere, riquadro).Select(l => l.Testo))), atteso = SenzaSpazi(testo);
            return conAltro ? scritto.Contains(atteso, StringComparison.Ordinal) : string.Equals(scritto, atteso, StringComparison.Ordinal);
        }

        /// <summary>Quanto dista dal bordo del riquadro la sua linea, che è disegnata a cavallo, in punti: più in basso una lettera esce tagliata.</summary>
        public const double Bordo = 0.5;

        /// <summary>Quanto una lettera può superare il riquadro in alto, in punti: l'accento di una «È» nella prima riga, che il modulo ha sempre avuto a filo del bordo.</summary>
        private const double Accento = 0.4;

        /// <summary>Vero se nessuna lettera di <paramref name="riquadro"/> è tagliata dai suoi bordi: la riga di base può starci, e le code di una «g» no.</summary>
        public static bool Intere(IReadOnlyList<Lettera> lettere, Rect riquadro) =>
            Dentro(lettere, riquadro).All(l => l.Sopra >= riquadro.Top - Accento && l.Sotto <= riquadro.Bottom - Bordo);

        /// <summary>Vero se una lettera di <paramref name="riquadro"/> ne esce, anche di un soffio, e quindi può coprire una linea del modulo.</summary>
        public static bool Sconfinano(IReadOnlyList<Lettera> lettere, Rect riquadro) =>
            Dentro(lettere, riquadro).Any(l => l.Sopra < riquadro.Top || l.Sotto > riquadro.Bottom || l.Sinistra < riquadro.Left || l.Destra > riquadro.Right);

        /// <summary>Le lettere che stanno per intero in <paramref name="riquadro"/>.</summary>
        public static IEnumerable<Lettera> Dentro(IReadOnlyList<Lettera> lettere, Rect riquadro)
        {
            var dentro = Rect.Inflate(riquadro, Tolleranza, Tolleranza);
            return lettere.Where(l => l.Sinistra >= dentro.Left && l.Destra <= dentro.Right && l.Sopra >= dentro.Top && l.Base <= dentro.Bottom);
        }

        private static string SenzaSpazi(string testo) =>
            string.Concat(testo.Normalize(NormalizationForm.FormKC).Where(c => !char.IsWhiteSpace(c) && CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.Format));

        /// <summary>Una lettera del PDF e dove cade, in punti dall'angolo in alto a sinistra.</summary>
        /// <param name="Sotto">Dove finisce davvero: più in basso della riga per una «g» o una virgola.</param>
        /// <param name="Corpo">L'altezza del carattere, in punti.</param>
        internal sealed record Lettera(string Testo, double Sinistra, double Destra, double Sopra, double Base, double Sotto, double Corpo);
    }
}
