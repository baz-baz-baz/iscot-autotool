using System;
using System.Globalization;
using System.Text;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Posta
{
    /// <summary>L'HTML nella forma che Windows vuole negli appunti: un'intestazione che dice, in byte, dove comincia e dove finisce il testo.</summary>
    internal static class AppuntiHtml
    {
        private const string Apre = "<html><body><!--StartFragment-->", Chiude = "<!--EndFragment--></body></html>";

        public static string Prepara(string frammento)
        {
            static string Testa(int htmlDa, int htmlA, int da, int a) => string.Create(CultureInfo.InvariantCulture,
                $"Version:0.9\r\nStartHTML:{htmlDa:D10}\r\nEndHTML:{htmlA:D10}\r\nStartFragment:{da:D10}\r\nEndFragment:{a:D10}\r\n");

            ArgumentNullException.ThrowIfNull(frammento);
            int testa = Testa(0, 0, 0, 0).Length, inizio = testa + Apre.Length, fine = inizio + Encoding.UTF8.GetByteCount(frammento);
            return $"{Testa(testa, fine + Chiude.Length, inizio, fine)}{Apre}{frammento}{Chiude}";
        }
    }
}
