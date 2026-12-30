using System;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Documenti
{
    /// <summary>Come cambia una cella perché il suo testo ci stia: il resto del suo stile, e tutte le altre, restano quelli del modello.</summary>
    /// <param name="Passi">Di quanti mezzi punti si rimpicciolisce il carattere; 0 per lasciarlo com'è.</param>
    /// <param name="ACapo">Il testo va a capo da solo, anche se nel modello quella cella non lo fa.</param>
    internal readonly record struct Adattamento(int Passi, bool ACapo);

    /// <summary>
    /// Far stare un testo nel suo riquadro senza toglierne nulla. Il riquadro non si allarga: il modulo ha valore legale e sta su una pagina sola, e una riga
    /// più alta sposterebbe tutto il resto. Prima si va a capo fra una parola e l'altra, poi si rimpicciolisce il carattere di mezzo punto alla volta, e solo
    /// quando nemmeno così basta si spezza una parola. Funzioni pure.
    ///
    /// <para>Sono stime: dicono da dove cominciare e che cosa mostrare mentre si scrive. A decidere è sempre il PDF fatto da Excel.</para>
    /// </summary>
    internal static partial class AdattamentoTesto
    {
        /// <summary>
        /// Il carattere più piccolo, in punti di Excel: stampata, una minuscola è alta poco più di 0,9 mm, come nelle etichette più piccole. Sotto, il documento non si
        /// legge più. È anche quello con cui nel riquadro di uno strumento stanno tre righe.
        /// </summary>
        public const double CorpoMinimo = 5;

        /// <summary>Di quanto si rimpicciolisce ogni volta, in punti di Excel.</summary>
        public const double Passo = 0.5;

        /// <summary>Quanto Excel lascia vuoto fra i bordi e il testo, in tutto, in punti.</summary>
        private const double Margine = 3;

        /// <summary>Quanto Excel lascia fra una riga e l'altra oltre all'altezza del carattere, in punti: misurato sui PDF dei due moduli, a ogni grandezza.</summary>
        private const double Interlinea = 1;

        /// <summary>La parte di riga vuota sopra le maiuscole, rispetto al corpo: quando il testo è centrato può finire oltre il bordo.</summary>
        private const double VuotoSopra = 0.27;

        /// <summary>Quanti passi ci sono fra un carattere del modello, in punti di Excel, e il più piccolo.</summary>
        public static int Passi(double corpoDelModello) => Math.Max(0, (int)Math.Floor((corpoDelModello - CorpoMinimo) / Passo + 1e-6));

        /// <summary>L'altezza del carattere sulla pagina con quell'adattamento.</summary>
        public static double Corpo(CampoDocumento campo, Adattamento adattamento) => campo.Corpo - adattamento.Passi * campo.Passo;

        /// <summary>Il primo adattamento con cui il testo ci sta, dal più vicino al modello; null se non ci sta nemmeno con il carattere più piccolo.</summary>
        public static Adattamento? Per(CampoDocumento campo, string testo)
        {
            var modello = new Adattamento(0, campo.ACapo);
            if (Entra(campo, testo, modello)) return modello;

            string compatto = Compatta(testo);
            var passi = Enumerable.Range(0, campo.Passi + 1).ToList();
            foreach (int p in passi)
            {
                if (Entra(campo, compatto, new(p, campo.ACapo), paroleIntere: true)) return new(p, campo.ACapo);
                if (SiPuoAndareACapo(campo) && Entra(campo, compatto, new(p, ACapo: true), paroleIntere: true)) return new(p, ACapo: true);
            }
            if (!SiPuoAndareACapo(campo)) return null;
            foreach (int p in passi)
                if (Entra(campo, compatto, new(p, ACapo: true))) return new(p, ACapo: true);
            return null;
        }

        /// <summary>L'adattamento da provare quando con <paramref name="adesso"/> Excel ha tagliato il testo; null se non ce ne sono altri.</summary>
        /// <param name="adesso">Null la prima volta: si comincia dalla stima.</param>
        public static Adattamento? Prossimo(CampoDocumento campo, string testo, Adattamento? adesso)
        {
            var minimo = new Adattamento(campo.Passi, SiPuoAndareACapo(campo));
            if (adesso is null && (Per(campo, testo) ?? minimo) is var stima && stima != new Adattamento(0, campo.ACapo)) return stima;
            int passi = (adesso?.Passi ?? 0) + 1;
            return passi <= campo.Passi ? new Adattamento(passi, SiPuoAndareACapo(campo)) : null;
        }

        /// <summary>Una data o un'ora sono numeri: Excel non li manda a capo.</summary>
        private static bool SiPuoAndareACapo(CampoDocumento campo) => campo.ACapo || campo.Tipo is TipoCampo.Testo or TipoCampo.TestoLungo;

        /// <summary>Il testo senza gli spazi che occupano posto e non dicono nulla: quelli doppi, quelli a fine riga, e più di una riga vuota di seguito.</summary>
        public static string Compatta(string testo) => RigheVuote().Replace(FineRiga().Replace(SpaziDoppi().Replace(testo, " "), "\n"), "\n\n").Trim();

        /// <summary>
        /// Di quanto il testo è troppo lungo con il carattere più piccolo, e che cosa fare, da dire a chi compila: senza il nome del campo. Se dalle misure
        /// ci starebbe, ma Excel non lo stampa per intero, la causa è un'altra e si dice quella.
        /// </summary>
        public static string Eccedenza(CampoDocumento campo, string testo)
        {
            string compatto = Compatta(testo);
            var minimo = new Adattamento(campo.Passi, SiPuoAndareACapo(campo));
            if (Entra(campo, compatto, minimo)) return "non ci sta per poco nemmeno con il carattere più piccolo. Togli qualche parola, o i simboli insoliti se ce ne sono";

            // Quanto se ne può tenere: più testo non occupa mai meno posto.
            int tenuti = 0, troppi = compatto.Length;
            while (troppi - tenuti > 1)
            {
                int meta = (tenuti + troppi) / 2;
                if (Entra(campo, compatto[..meta], minimo)) tenuti = meta;
                else troppi = meta;
            }
            int caratteri = compatto.Length - tenuti;
            string daTogliere = caratteri == 1 ? "almeno un carattere" : $"almeno {caratteri} caratteri";
            if (!minimo.ACapo) return $"togli {daTogliere} su {compatto.Length}";

            int occupate = Righe(campo, compatto, minimo), posto = 1;
            while (posto < occupate && Altezza(campo, minimo, posto + 1) <= campo.Riquadro.Height - ConfrontoPagine.Bordo) posto++;
            int diTroppo = Math.Max(1, occupate - posto);
            string righe = $"anche con il carattere più piccolo occupa {(occupate == 1 ? "una riga" : $"{occupate} righe")} e il riquadro ne tiene {posto}, {(diTroppo == 1 ? "una" : diTroppo)} di troppo";
            return $"{righe}. Togli {daTogliere} su {compatto.Length}{(compatto.Contains('\n') ? ", o vai a capo meno volte" : string.Empty)}";
        }

        /// <summary>Quanto sono alte sulla pagina tante righe, dalla cima delle lettere alla fine dell'ultima.</summary>
        private static double Altezza(CampoDocumento campo, Adattamento adattamento, int righe)
        {
            double altezza = righe * Misura(campo, "X", adattamento).Height + (righe - 1) * Interlinea;
            return campo.Verticale == VerticalAlignment.Top ? altezza : altezza - VuotoSopra * Corpo(campo, adattamento);
        }

        private static int Righe(CampoDocumento campo, string testo, Adattamento adattamento) =>
            (int)Math.Round(Misura(campo, testo, adattamento).Height / Misura(campo, "X", adattamento).Height);

        /// <param name="paroleIntere">Nessuna parola è più larga del riquadro, e quindi spezzata.</param>
        private static bool Entra(CampoDocumento campo, string testo, Adattamento adattamento, bool paroleIntere = false)
        {
            var scritto = Misura(campo, testo, adattamento);
            double larghezza = adattamento.ACapo ? campo.Riquadro.Width - Margine : campo.Riquadro.Width;
            return Altezza(campo, adattamento, Righe(campo, testo, adattamento)) <= campo.Riquadro.Height - ConfrontoPagine.Bordo
                && (adattamento.ACapo ? !paroleIntere || scritto.MinWidth <= larghezza : scritto.WidthIncludingTrailingWhitespace <= larghezza);
        }

        private static FormattedText Misura(CampoDocumento campo, string testo, Adattamento adattamento)
        {
            var carattere = new Typeface(new FontFamily(campo.Carattere), FontStyles.Normal, campo.Grassetto ? FontWeights.Bold : FontWeights.Normal, FontStretches.Normal);
            var scritto = new FormattedText(testo, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, carattere, Corpo(campo, adattamento), Brushes.Black, pixelsPerDip: 1);
            if (adattamento.ACapo) scritto.MaxTextWidth = Math.Max(1, campo.Riquadro.Width - Margine);
            return scritto;
        }

        [GeneratedRegex(@"[^\S\n]{2,}")]
        private static partial Regex SpaziDoppi();

        [GeneratedRegex(@"[^\S\n]+\n")]
        private static partial Regex FineRiga();

        [GeneratedRegex(@"\n{3,}")]
        private static partial Regex RigheVuote();
    }
}
