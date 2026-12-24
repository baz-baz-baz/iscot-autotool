using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PersonalAutomationTool.Sites.ImcFiorenza.Strumenti;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;
using Xunit;

namespace PersonalAutomationTool.Tests.Siti.ImcFiorenza.Strumenti
{
    /// <summary>Dai Report agli strumenti: la lettura dei PDF e le regole con cui molte citazioni diventano uno strumento. Dati inventati.</summary>
    public sealed class ImportazioneStrumentiTests : IDisposable
    {
        private readonly DirectoryInfo _cartella = Directory.CreateTempSubdirectory("PatImporta_");

        public void Dispose() => _cartella.Delete(recursive: true);

        private static IEnumerable<Citazione> Cita(string nome, string seriale, string scadenza, int volte = 1, string giorno = "01/10/2026") =>
            Enumerable.Range(0, volte).Select(n => new Citazione(nome, seriale, scadenza, Strumento.LeggiData(giorno), $"doc{n}.pdf"));

        private static StrumentoConsolidato Unico(params IEnumerable<Citazione>[] citazioni) => Assert.Single(ConsolidaStrumenti.Consolida(citazioni.SelectMany(c => c)).Strumenti);

        // ------------------------------------------------------------------ regole

        [Fact]
        public void Scadenza_LaPiuRecenteFraLeConfermate()
        {
            var esito = Unico(Cita("Gen. di cod. RSC", "ABC 003", "27/03/2026", 5, "01/02/2026"), Cita("Generatore codici", "ABC003", "08/04/2027", 9));

            Assert.Equal(("Generatore di codici RSC", "ABC003", "08/04/2027"), (esito.Strumento.Nome, esito.Strumento.Seriale, esito.Strumento.TestoScadenza));
            Assert.Equal(["scadenza 27/03/2026 5 volte: superata da quella più recente"], esito.Anomalie);
        }

        /// <summary>Un anno scritto male non deve far passare per valido uno strumento scaduto.</summary>
        [Fact]
        public void Scadenza_UnaDataPiuLontanaMaScrittaDiRado_Scartata()
        {
            var esito = Unico(Cita("Generatore", "ABC005", "03/11/2026", 40), Cita("Generatore", "ABC005", "03/11/2027"));

            Assert.Equal("03/11/2026", esito.Strumento.TestoScadenza);
            Assert.Equal(["scadenza 03/11/2027 1 volta: più lontana ma non confermata, scartata"], esito.Anomalie);
        }

        /// <summary>La taratura appena rinnovata è ancora in pochi documenti, ma in tutti gli ultimi.</summary>
        [Fact]
        public void Scadenza_TaraturaAppenaRinnovata_ContanoIDocumentiDaAllora()
        {
            var esito = Unico(Cita("Generatore", "ABC005", "03/11/2026", 40, "01/06/2026"), Cita("Generatore", "ABC005", "02/11/2027", 2, "10/11/2026"));

            Assert.Equal("02/11/2027", esito.Strumento.TestoScadenza);
        }

        [Fact]
        public void Scadenza_MancanteOIllegibile_SiSegnala()
        {
            var esito = Unico(Cita("Tester", "9001", ""), Cita("Tester", "9001", "boh"));

            Assert.Null(esito.Strumento.Scadenza);
            Assert.Equal(["scadenza mancante 1 volta", "scadenza illeggibile «boh» 1 volta"], esito.Anomalie);
        }

        [Fact]
        public void Seriale_ScrittoMaleOColModello_VaConQuelloGiusto()
        {
            var esito = Unico(Cita("Chiave dinamometrica Beta 123/4", "24680135", "16/07/2027", 9), Cita("Chiave dinanometrica", "24680131", "16/07/2027"),
                Cita("Chiave din.", "123/4", "16/07/2027"));

            Assert.Equal(("Chiave dinamometrica Beta 123/4", "24680135", 11), (esito.Strumento.Nome, esito.Strumento.Seriale, esito.Citazioni.Count));
            Assert.Equal(["numero di serie scritto «24680131» 1 volta", "numero di serie scritto «123/4» 1 volta"], esito.Anomalie.Order(StringComparer.Ordinal).Reverse());
        }

        [Fact]
        public void Seriale_IlModelloSenzaBarra_NonDiventaUnAltroStrumento()
        {
            var esito = Unico(Cita("Chiave dinamometrica ABC-12D34", "ZZ015771", "23/10/2026", 5), Cita("Chiave dinamometrica", "ABC-12D34", "23/10/2026"));

            Assert.Equal(("Chiave dinamometrica ABC-12D34", "ZZ015771"), (esito.Strumento.Nome, esito.Strumento.Seriale));
        }

        [Fact]
        public void Seriale_NumeriBreviDellaStessaSerie_RestanoDistinti()
        {
            var esito = ConsolidaStrumenti.Consolida([.. Cita("Generatore", "ABC003", "08/04/2027", 9), .. Cita("Generatore", "ABC005", "03/11/2026", 2), .. Cita("Generatore", "", "03/11/2026")]);

            Assert.Equal(["ABC003", "ABC005"], esito.Strumenti.Select(s => s.Strumento.Seriale));
            Assert.Contains("senza numero di serie", Assert.Single(esito.Scartate), StringComparison.Ordinal);
        }

        [Fact]
        public void StessoTipoEStessaScadenza_DueNumeri_SiSegnala()
        {
            var esito = ConsolidaStrumenti.Consolida([.. Cita("Simgit", "QQ 004", "19/09/2027", 2), .. Cita("Simgit", "WER22500092", "19/09/2027", 2)]);

            Assert.All(esito.Strumenti, s => Assert.Contains("forse è lo stesso strumento", Assert.Single(s.Anomalie), StringComparison.Ordinal));
        }

        // ------------------------------------------------------------------ lettura

        /// <summary>Un foglio di lavoro con la sola parte che interessa: le etichette stampate e ciò che ci si scrive accanto.</summary>
        private static byte[] Foglio(params (string Nome, string Seriale, string Scadenza)[] strumenti)
        {
            var pdf = new PdfDocumentBuilder();
            var carattere = pdf.AddStandard14Font(Standard14Font.Helvetica);
            var pagina = pdf.AddPage(PageSize.A4);
            void Scrivi(string testo, double x, double y) { if (testo.Length > 0) pagina.AddText(testo, 9, new PdfPoint(x, y), carattere); }
            Scrivi("Sostituito 111111 il 01/01/2020", 40, 460);
            Scrivi("EVENTUALI STRUMENTI UTILIZZATI", 40, 420);
            for (int r = 0; r < 2; r++)
            {
                double y = 400 - 24 * r;
                Scrivi("Tipo:", 40, y);
                Scrivi("Numero di serie:", 260, y);
                Scrivi("Data Scadenza:", 430, y);
                if (r >= strumenti.Length) continue;
                Scrivi(strumenti[r].Nome, 80, y);
                Scrivi(strumenti[r].Seriale, 345, y);
                Scrivi(strumenti[r].Scadenza, 505, y);
            }
            Scrivi("NOTE AGGIUNTIVE 222222", 40, 340);
            return pdf.Build();
        }

        private void Metti(string nome, byte[] contenuto) => File.WriteAllBytes(Path.Combine(_cartella.FullName, nome), contenuto);

        [Fact]
        public void Leggi_PdfCsvEScansioni_SenzaToccareIFile()
        {
            Metti("Report ETR421-001 Cab1 IMC Camnago 221226 Rossi M.pdf", Foglio(("Generatore di codici", "ABC 003", "08/04/2027"), ("Chiave", "77", "")));
            Metti("Report vuoto.pdf", Foglio());
            var bianca = new PdfDocumentBuilder();
            bianca.AddPage(PageSize.A4);
            Metti("scansione.pdf", bianca.Build());
            Metti("rovinato.pdf", [1, 2, 3]);
            File.WriteAllText(Path.Combine(_cartella.FullName, "letti_a_mano.csv"), LettoreStrumenti.IntestazioneCsv + "\nSimgit;QQ 001;17/09/2026;05/05/2026;scansione.pdf\n");
            var prima = _cartella.GetFiles().Select(f => (f.Name, f.Length, f.LastWriteTimeUtc)).ToList();

            var esito = LettoreStrumenti.Leggi(_cartella.FullName);

            var giorno = new DateOnly(2026, 12, 22);
            Assert.Equal(
                [new Citazione("Simgit", "QQ 001", "17/09/2026", new DateOnly(2026, 5, 5), "scansione.pdf"),
                 new Citazione("Generatore di codici", "ABC 003", "08/04/2027", giorno, "Report ETR421-001 Cab1 IMC Camnago 221226 Rossi M.pdf"),
                 new Citazione("Chiave", "77", "", giorno, "Report ETR421-001 Cab1 IMC Camnago 221226 Rossi M.pdf")],
                esito.Citazioni);
            Assert.Equal((2, "scansione.pdf"), (esito.Letti, Assert.Single(esito.SenzaTesto)));
            Assert.StartsWith("rovinato.pdf: ", Assert.Single(esito.Errori), StringComparison.Ordinal);
            Assert.Equal(prima, _cartella.GetFiles().Select(f => (f.Name, f.Length, f.LastWriteTimeUtc)));
        }
    }
}
