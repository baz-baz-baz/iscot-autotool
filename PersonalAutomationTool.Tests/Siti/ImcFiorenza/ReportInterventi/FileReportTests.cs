using System;
using System.Collections.Generic;
using System.Linq;
using PersonalAutomationTool.Sites.ImcFiorenza.ReportInterventi;
using Xunit;

namespace PersonalAutomationTool.Tests.Siti.ImcFiorenza.ReportInterventi
{
    /// <summary>Il file Excel del report letto e scritto senza Excel: cambia soltanto ciò che si scrive.</summary>
    public sealed class FileReportTests
    {
        private const string Foglio = "xl/worksheets/sheet2.xml";

        private static IReadOnlyDictionary<int, IReadOnlyDictionary<string, string>> Riga(int numero, params (string Colonna, string Valore)[] valori) =>
            new Dictionary<int, IReadOnlyDictionary<string, string>> { [numero] = valori.ToDictionary(v => v.Colonna, v => v.Valore) };

        [Fact]
        public void Legge_DateOreTesti_ELUltimaRigaVera()
        {
            var report = new FileReport(ReportDiProva.Crea());
            Assert.Equal(2, report.Ultima); // il numero progressivo e la riga 9, con il solo apparato, non sono interventi
            var riga = report.Riga(2);
            Assert.Equal(("20/12/2026", "Milano Fiorenza", "1249001", "22:30", "01:15", "Eseguire ADR"), (riga["B"], riga["C"], riga["D"], riga["H"], riga["I"], riga["M"]));
            Assert.Equal(("102", "104"), (report.Progressivo(3), report.Progressivo(5)));
        }

        /// <summary>I campi sono le colonne del foglio, con i menu della prima riga libera, ovunque Excel li abbia scritti.</summary>
        [Fact]
        public void Campi_ConIMenuDelFile()
        {
            var report = new FileReport(ReportDiProva.Crea());
            var voci = report.Campi.ToDictionary(c => c.Colonna, c => c.Voci);
            Assert.Equal(("Interventi Service 2026", 26, "B", "AA"), (report.NomeFoglio, report.Campi.Count, report.Campi[0].Colonna, report.Campi[^1].Colonna));
            Assert.Equal(["Data chiamata", "ROTABILE", "Rev.", "TECNICO HRSTS", "Colonna Y"], new[] { "B", "J", "T", "X", "Y" }.Select(c => report.Campi.Single(x => x.Colonna == c).Nome));
            Assert.Equal(["CORRETTIVA CON SOSTITUZIONE", "CORRETTIVA SENZA SOSTITUZIONE", "Manutenzione programmata"], voci["L"]); // non quelle delle righe vecchie
            Assert.Equal(["Si", "No"], voci["O"]);
            Assert.Equal(["Iscot - Neri B", "Altra Ditta - Verdi M", "Iscot - Verdi M."], voci["X"]);
            Assert.Equal((2, 2, 3), (voci["R"].Count, voci["U"].Count, voci["J"].Count));
            Assert.All(new[] { "B", "D", "N", "Q", "Z" }, c => Assert.Empty(voci[c]));
        }

        /// <summary>Le righe nuove prendono l'aspetto di quella sopra; date, ore e numeri sono veri; il resto del file è identico.</summary>
        [Fact]
        public void Scrive_SoloLeRigheIndicate()
        {
            byte[] prima = ReportDiProva.Crea();
            var valori = Riga(3, ("B", "21/12/2026"), ("D", "1250031"), ("H", "22:30"), ("I", "1:15"), ("M", "a <b> & c"), ("Q", "prima riga\r\nseconda"), ("Z", " ")).Concat(Riga(4, ("D", "1250032"))).ToDictionary();
            byte[] dopo = new FileReport(prima).Scrivi(valori);

            var riletto = new FileReport(dopo);
            Assert.Equal(4, riletto.Ultima);
            Assert.Equal(("102", "21/12/2026", "1250031", "22:30", "01:15", "a <b> & c", "prima riga\nseconda", false),
                (riletto.Riga(3)["A"], riletto.Riga(3)["B"], riletto.Riga(3)["D"], riletto.Riga(3)["H"], riletto.Riga(3)["I"], riletto.Riga(3)["M"], riletto.Riga(3)["Q"], riletto.Riga(3).ContainsKey("Z")));
            Assert.Equal(("103", "1250032"), (riletto.Riga(4)["A"], riletto.Riga(4)["D"]));

            // Fra «"/>» e «" />» non c'è differenza: la seconda è come scrive .NET.
            string foglio = ReportDiProva.Parte(dopo, Foglio).Replace(" />", "/>"), com = ReportDiProva.Parte(prima, Foglio);
            Assert.Contains("<c r=\"B3\" s=\"4\"><v>46377</v></c>", foglio);
            Assert.DoesNotContain("ht=\"15\"", foglio); // l'altezza la ricalcola Excel
            int riga2 = com.IndexOf("<row r=\"2\"", StringComparison.Ordinal), riga3 = com.IndexOf("<row r=\"3\"", StringComparison.Ordinal);
            Assert.Contains(com[riga2..riga3], foglio);
            Assert.EndsWith(com[com.IndexOf("</sheetData>", StringComparison.Ordinal)..], foglio);
            Assert.Equal(ReportDiProva.Parte(prima, "xl/worksheets/sheet1.xml"), ReportDiProva.Parte(dopo, "xl/worksheets/sheet1.xml"));
        }

        [Fact]
        public void ValoreVuoto_NonCancella()
        {
            byte[] dopo = new FileReport(ReportDiProva.Crea()).Scrivi(Riga(2, ("K", ""), ("D", "1249002")));
            Assert.Equal(("Treno 17 Cab 1", "1249002"), (new FileReport(dopo).Riga(2)["K"], new FileReport(dopo).Riga(2)["D"]));
        }

        [Fact]
        public void FileSbagliati_DettiConParoleChiare()
        {
            Assert.Contains("non sembra il Report Interventi", Assert.Throws<ErroreReport>(() => new FileReport(ReportDiProva.Crea(foglio: "Foglio1"))).Message);
            Assert.Contains("non sono quelle attese (D «TICKET»", Assert.Throws<ErroreReport>(() => new FileReport(ReportDiProva.Crea(scambiate: true))).Message);
            Assert.Contains("non si legge", Assert.Throws<ErroreReport>(() => new FileReport([1, 2, 3])).Message);
            var conFormula = new FileReport(ReportDiProva.Crea(riga3: "<row r=\"3\"><c r=\"D3\"><f>D2+1</f><v>1249002</v></c></row>"));
            Assert.Contains("contiene una formula", Assert.Throws<ErroreReport>(() => conFormula.Scrivi(Riga(3, ("D", "1250031")))).Message);
        }
    }
}
