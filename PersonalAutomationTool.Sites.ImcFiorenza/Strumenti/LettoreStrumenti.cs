using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Strumenti
{
    /// <summary>Ciò che si è trovato in una cartella di Report.</summary>
    /// <param name="Letti">I documenti in cui la sezione degli strumenti si legge, compilata o no.</param>
    /// <param name="SenzaTesto">Le scansioni: si leggono a occhio e si riportano nel file <c>.csv</c>.</param>
    internal sealed record EsitoLetturaStrumenti(IReadOnlyList<Citazione> Citazioni, int Letti, IReadOnlyList<string> SenzaTesto, IReadOnlyList<string> Errori);

    /// <summary>
    /// L'importazione ripetibile degli strumenti: legge una cartella di Report già firmati (i PDF allegati alle mail «DDC &amp; Report») e ne ricava le
    /// citazioni, da dare a <see cref="ConsolidaStrumenti"/>. In sola lettura: i file si aprono in condivisione e non si toccano.
    ///
    /// <para>
    /// Dei PDF si legge la sezione «EVENTUALI STRUMENTI UTILIZZATI» del foglio di lavoro, colonna per colonna dalla posizione delle parole. Ciò che è scritto
    /// a mano su una scansione si riporta in un file <c>.csv</c> nella stessa cartella: <c>Nome;Serial Number;Data di scadenza;Giorno;File</c>.
    /// </para>
    /// </summary>
    internal static partial class LettoreStrumenti
    {
        internal const string IntestazioneCsv = "Nome;Serial Number;Data di scadenza;Giorno;File";

        public static EsitoLetturaStrumenti Leggi(string cartella, CancellationToken annullamento = default)
        {
            var citazioni = new List<Citazione>();
            var senzaTesto = new List<string>();
            var errori = new List<string>();
            int letti = 0;
            foreach (string file in Directory.EnumerateFiles(cartella).Order(StringComparer.OrdinalIgnoreCase))
            {
                annullamento.ThrowIfCancellationRequested();
                string nome = Path.GetFileName(file);
                try
                {
                    if (file.EndsWith(".csv", StringComparison.OrdinalIgnoreCase))
                    {
                        citazioni.AddRange(DaCsv(Encoding.UTF8.GetString(Contenuto(file))));
                    }
                    else if (file.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase))
                    {
                        if (DaPdf(Contenuto(file), nome) is { } trovate) { letti++; citazioni.AddRange(trovate); }
                        else senzaTesto.Add(nome);
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
                {
                    errori.Add($"{nome}: {ex.Message}"); // un PDF rovinato non ferma gli altri
                }
            }
            return new EsitoLetturaStrumenti(citazioni, letti, senzaTesto, errori);
        }

        private static byte[] Contenuto(string file)
        {
            using var flusso = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var memoria = new MemoryStream();
            flusso.CopyTo(memoria);
            return memoria.ToArray();
        }

        internal static IEnumerable<Citazione> DaCsv(string testo) =>
            testo.TrimStart('\uFEFF').Split('\n').Select(r => r.Trim()).Where(r => r.Length > 0 && !r.StartsWith("Nome;", StringComparison.OrdinalIgnoreCase))
                .Select(r => r.Split(';')).Where(c => c.Length >= 3)
                .Select(c => new Citazione(c[0].Trim(), c[1].Trim(), c[2].Trim(), Strumento.LeggiData(c.ElementAtOrDefault(3)), c.ElementAtOrDefault(4)?.Trim() ?? "letto a mano"));

        /// <returns>Le righe compilate della sezione, forse nessuna; null se il PDF non ha testo o non è un foglio di lavoro.</returns>
        internal static IReadOnlyList<Citazione>? DaPdf(byte[] pdf, string nomeFile)
        {
            using var documento = PdfDocument.Open(pdf);
            bool trovata = false;
            var citazioni = new List<Citazione>();
            foreach (Page pagina in documento.GetPages())
            {
                var parole = pagina.GetWords().ToList();
                if (parole.FirstOrDefault(p => p.Text.Equals("STRUMENTI", StringComparison.OrdinalIgnoreCase)) is not { } titolo) continue;
                trovata = true;
                double sopra = Centro(titolo) - titolo.BoundingBox.Height / 2;
                double sotto = parole.Where(p => p.Text.Equals("AGGIUNTIVE", StringComparison.OrdinalIgnoreCase) && Centro(p) < sopra).Select(p => p.BoundingBox.Top).DefaultIfEmpty(0).Max();
                var sezione = parole.Where(p => Centro(p) < sopra && Centro(p) > sotto).ToList();

                // Ogni «Tipo:» è una riga; le altre due etichette ne fissano le colonne. Un testo su due linee sta a cavallo dell'etichetta.
                var righe = sezione.Where(p => p.Text.StartsWith("Tipo", StringComparison.OrdinalIgnoreCase)).OrderByDescending(Centro).ToList();
                var numeri = Etichetta(sezione, "Numero", "serie");
                var date = Etichetta(sezione, "Data", "Scadenza");
                if (righe.Count == 0 || numeri is null || date is null) continue;
                var valori = sezione.Where(p => !DiEtichetta(p, righe, numeri.Value, date.Value)).ToList();
                for (int r = 0; r < righe.Count; r++)
                {
                    int riga = r;
                    var sue = valori.Where(v => Enumerable.Range(0, righe.Count).MinBy(n => Math.Abs(Centro(righe[n]) - Centro(v))) == riga).ToList();
                    string Colonna(double da, double a) => string.Join(' ', sue.Where(v => Mezzo(v) > da && Mezzo(v) < a).OrderByDescending(v => Math.Round(Centro(v) / 4)).ThenBy(v => v.BoundingBox.Left).Select(v => v.Text)).Trim();
                    string nome = Colonna(righe[r].BoundingBox.Right, numeri.Value.Da), seriale = Colonna(numeri.Value.A, date.Value.Da), scadenza = Colonna(date.Value.A, double.MaxValue);
                    if (nome.Length + seriale.Length + scadenza.Length > 0) citazioni.Add(new Citazione(nome, seriale, scadenza, Giorno(nomeFile), nomeFile));
                }
            }
            return trovata ? citazioni : null;
        }

        private static double Centro(Word p) => (p.BoundingBox.Top + p.BoundingBox.Bottom) / 2;
        private static double Mezzo(Word p) => (p.BoundingBox.Left + p.BoundingBox.Right) / 2;

        private static (double Da, double A)? Etichetta(List<Word> sezione, string prima, string ultima)
        {
            var inizio = sezione.FirstOrDefault(p => p.Text.StartsWith(prima, StringComparison.OrdinalIgnoreCase));
            var fine = sezione.FirstOrDefault(p => p.Text.StartsWith(ultima, StringComparison.OrdinalIgnoreCase));
            return inizio is null || fine is null ? null : (inizio.BoundingBox.Left, fine.BoundingBox.Right);
        }

        private static bool DiEtichetta(Word p, List<Word> righe, (double Da, double A) numeri, (double Da, double A) date) =>
            righe.Contains(p) || (Mezzo(p) >= numeri.Da && Mezzo(p) <= numeri.A) || (Mezzo(p) >= date.Da && Mezzo(p) <= date.A);

        /// <summary>«Report ETR522-017 Cab1 IMC Camnago 221226 Rossi M.pdf»: il giorno sono le sei cifre isolate.</summary>
        internal static DateOnly? Giorno(string nomeFile)
        {
            foreach (Match m in SeiCifre().Matches(nomeFile))
                if (DateOnly.TryParseExact(m.Value, "ddMMyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var giorno)) return giorno;
            return null;
        }

        [GeneratedRegex(@"(?<!\d)\d{6}(?!\d)")]
        private static partial Regex SeiCifre();
    }
}
