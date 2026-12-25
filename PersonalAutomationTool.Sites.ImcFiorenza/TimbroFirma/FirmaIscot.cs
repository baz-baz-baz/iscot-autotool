using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PersonalAutomationTool.Sites.ImcFiorenza.Documenti;

namespace PersonalAutomationTool.Sites.ImcFiorenza.TimbroFirma
{
    /// <summary>Il posto per CID e firma dentro il riquadro di ISCOT, in punti dall'angolo in alto a sinistra della pagina.</summary>
    /// <param name="Libero">Dove si può scrivere: senza l'etichetta, i bordi e le righe del modulo.</param>
    /// <param name="Base">La linea su cui poggia il CID.</param>
    /// <param name="Carattere">Il carattere del CID: lo stesso del modulo.</param>
    public sealed record SpazioTimbro(Rect Libero, double Base, string Carattere, double Corpo, bool Grassetto)
    {
        /// <summary>CID e firma al centro, sopra una riga; altrimenti di seguito all'etichetta.</summary>
        public bool SopraUnaRiga { get; init; }

        /// <summary>Dalla pagina al foglio Excel, per i documenti che nascono da lì.</summary>
        internal Func<Rect, PostoSulFoglio>? SulFoglio { get; init; }
    }

    /// <summary>Dove poggia un'immagine su un foglio Excel: una cella, da zero, e quanto dista dal suo angolo in alto a sinistra. In punti.</summary>
    internal sealed record PostoSulFoglio(int Colonna, double DaSinistra, int Riga, double DallAlto, double Larghezza, double Altezza);

    /// <summary>CID e firma messi al loro posto, uno di fianco all'altra.</summary>
    /// <param name="Cid">Il riquadro del testo; largo zero senza CID.</param>
    /// <param name="Firma">Il riquadro dell'immagine; largo zero senza firma.</param>
    public sealed record PosaTimbro(SpazioTimbro Spazio, TimbroIscot Timbro, Rect Cid, Rect Firma)
    {
        public FontWeight Peso => Spazio.Grassetto ? FontWeights.Bold : FontWeights.Normal;

        /// <summary>Tutto ciò che il timbro può cambiare nella pagina.</summary>
        internal IEnumerable<Rect> Toccati => new[] { Cid, Firma }.Where(r => r.Width > 0).Select(r => Rect.Inflate(r, 1, 1));
    }

    /// <summary>
    /// CID e firma nei documenti, uguale per il foglio di lavoro (il Report della mail) e per la dichiarazione di conformità. Si firma soltanto il
    /// riquadro «Timbro e Firma» di <b>ISCOT</b>: prima di scrivere lo si riconosce dalle parole che ha sulla pagina, dopo si controlla ciò che ne è
    /// uscito. Un riquadro di HR-STS, di Hitachi o del cliente è un errore, mai una firma. Funzioni pure.
    /// </summary>
    internal static class FirmaIscot
    {
        /// <summary>Fra il CID e la firma, in punti.</summary>
        private const double Distacco = 6;

        /// <summary>Sotto questa larghezza una firma non si riconosce più.</summary>
        private const double LarghezzaMinima = 30;

        /// <summary>Senza spazi e punteggiatura, come si confrontano le scritte: il riquadro di uno di questi non si firma mai.</summary>
        private static readonly string[] Altri = ["HITACHI", "HRSTS", "CLIENTE"];

        /// <summary>La guardia: lancia se il riquadro da firmare non è quello di ISCOT.</summary>
        /// <param name="pagina">Le lettere del modello vuoto.</param>
        /// <param name="etichetta">Dove il modulo dice «ISCOT»; lo stesso <paramref name="riquadro"/> se le due scritte stanno insieme.</param>
        /// <param name="riquadro">Dove il modulo chiede «Timbro e Firma».</param>
        /// <exception cref="DocumentoException">Il riquadro è di un altro, o non si riconosce.</exception>
        public static void Verifica(IReadOnlyList<ConfrontoPagine.Lettera> pagina, Rect etichetta, Rect riquadro)
        {
            string Scritte(Rect dove) => string.Concat(ConfrontoPagine.Dentro(pagina, dove).Where(l => l.Testo.All(char.IsLetterOrDigit)).Select(l => l.Testo)).ToUpperInvariant();
            string chi = Scritte(etichetta), cosa = Scritte(riquadro);

            if (Altri.FirstOrDefault(a => chi.Contains(a, StringComparison.Ordinal) || cosa.Contains(a, StringComparison.Ordinal)) is { } altro)
                throw Rifiuto($"il riquadro da firmare è di {(altro == "HRSTS" ? "HR-STS" : altro == "CLIENTE" ? "un cliente" : "Hitachi")}, non di ISCOT");
            if (!chi.Contains("ISCOT", StringComparison.Ordinal) || !cosa.Contains("TIMBROEFIRMA", StringComparison.Ordinal))
                throw Rifiuto("accanto a «ISCOT» non c'è il riquadro «Timbro e Firma»");
            if (etichetta != riquadro && (Math.Abs(etichetta.Right - riquadro.Left) > 2 || Math.Abs(etichetta.Top - riquadro.Top) > 2 || Math.Abs(etichetta.Bottom - riquadro.Bottom) > 2))
                throw Rifiuto("il riquadro «Timbro e Firma» non è più di fianco a «ISCOT»");
        }

        internal static DocumentoException Rifiuto(string motivo) =>
            new($"CID e firma non inseriti: nel modello in Blueprints {motivo}. Si firma solo il riquadro di ISCOT: controlla il modello.");

        /// <summary>
        /// Mette il CID e, di fianco, la firma: grande quanto permette il posto, con le sue proporzioni.
        /// </summary>
        /// <exception cref="DocumentoException">Il modello non ha un riquadro di ISCOT riconosciuto, o il CID non lascia posto.</exception>
        public static PosaTimbro Disponi(ModelloAperto modello, TimbroIscot timbro)
        {
            if (modello.SpazioTimbro is not { } spazio) throw new DocumentoException(modello.ProblemaTimbro ?? Rifiuto("il riquadro «Timbro e Firma» di ISCOT non si riconosce").Message);

            var libero = spazio.Libero;
            var testo = Misura(spazio, timbro.Cid);
            double cid = testo.WidthIncludingTrailingWhitespace;
            double distacco = cid > 0 && timbro.Firma is not null ? Distacco : 0, resta = libero.Width - cid - distacco;
            if (resta < (timbro.Firma is null ? 0 : LarghezzaMinima))
                throw new DocumentoException($"Il CID «{timbro.Cid}» è troppo lungo per il riquadro «Timbro e Firma»: accorcialo in Impostazioni, «{TimbroIscot.Sezione}».");

            double altezza = timbro.Firma is { } firma ? Math.Min(libero.Height, resta / firma.Proporzioni) : 0, larghezza = altezza * (timbro.Firma?.Proporzioni ?? 0);
            double x = libero.X + (spazio.SopraUnaRiga ? (resta - larghezza) / 2 : 0);
            double y = spazio.SopraUnaRiga ? libero.Bottom - altezza : libero.Y + (libero.Height - altezza) / 2;
            return new PosaTimbro(spazio, timbro, new Rect(x, spazio.Base - testo.Baseline, cid, testo.Height), new Rect(x + cid + distacco, y, larghezza, altezza));
        }

        /// <summary>Quanto è largo un testo nel carattere del riquadro, spazi compresi.</summary>
        public static double Larghezza(SpazioTimbro spazio, string testo) => Misura(spazio, testo).WidthIncludingTrailingWhitespace;

        private static FormattedText Misura(SpazioTimbro spazio, string testo) => new(testo, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            new Typeface(new FontFamily(spazio.Carattere), FontStyles.Normal, spazio.Grassetto ? FontWeights.Bold : FontWeights.Normal, FontStretches.Normal), spazio.Corpo, Brushes.Black, pixelsPerDip: 1);

        /// <summary>
        /// Il documento finito: il CID si legge tutto nel riquadro di ISCOT, la firma si vede e non lo copre. Che il resto della pagina, HR-STS e
        /// Hitachi compresi, sia rimasto identico al modello lo dice il confronto dei punti, che esclude solo <see cref="PosaTimbro.Toccati"/>.
        /// </summary>
        public static void Controlla(ModelloAperto modello, PosaTimbro posa, byte[] pdf, BitmapSource pagina)
        {
            var scritte = ConfrontoPagine.Dentro(ConfrontoPagine.Lettere(pdf), Rect.Union(posa.Spazio.Libero, posa.Cid)).Where(l => l.Testo != "_").ToList(); // la riga del modulo
            if (string.Concat(scritte.Select(l => l.Testo)) != posa.Timbro.Cid.Replace(" ", string.Empty, StringComparison.Ordinal))
                throw new DocumentoException($"Il CID non si legge per intero nel riquadro «Timbro e Firma» di ISCOT: il documento non è stato salvato.");
            if (posa.Timbro.Firma is null) return;
            if (scritte.Any(l => l.Destra > posa.Firma.Left) || !ConfrontoPagine.Disegnato(modello.Pagina, pagina, modello.Formato, posa.Firma))
                throw new DocumentoException("La firma non è uscita bene di fianco al CID: il documento non è stato salvato.");
        }
    }
}
