using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PersonalAutomationTool.Sites.ImcFiorenza.Documenti;
using PersonalAutomationTool.Sites.ImcFiorenza.TimbroFirma;
using PersonalAutomationTool.Tests.Siti.ImcFiorenza.Documenti;
using Xunit;

namespace PersonalAutomationTool.Tests.Siti.ImcFiorenza.TimbroFirma
{
    /// <summary>CID e firma vanno solo nel riquadro di ISCOT, uno di fianco all'altra, senza deformare né uscire dal posto.</summary>
    public sealed class FirmaIscotTests
    {
        private static readonly Rect Sinistra = new(10, 100, 100, 30), Destra = new(110, 100, 100, 30);

        private static IReadOnlyList<ConfrontoPagine.Lettera> Pagina(params (string Testo, Rect Dove)[] scritte) =>
            [.. scritte.SelectMany(s => s.Testo.Select((c, i) => new ConfrontoPagine.Lettera(c.ToString(), s.Dove.X + 2 + i * 2, s.Dove.X + 4 + i * 2, s.Dove.Y + 4, s.Dove.Y + 12, s.Dove.Y + 12, 8)))];

        // ------------------------------------------------------------------
        // CID
        // ------------------------------------------------------------------

        [Theory]
        [InlineData("  ab1234  ", "AB1234")]
        [InlineData("ab  12\t34", "AB 12 34")]
        [InlineData("è1", "È1")]
        [InlineData(null, "")]
        public void Cid_SempreInMaiuscoloESenzaSpaziEsterni(string? scritto, string atteso) => Assert.Equal(atteso, new TimbroIscot(scritto, null).Cid);

        [Fact]
        public void Avviso_DiceCheCosaManca()
        {
            var firma = FirmaDiProva.Immagine();
            Assert.Null(new TimbroIscot("ab1234", firma).Avviso);
            Assert.StartsWith("Firma PNG non configurata", new TimbroIscot("ab1234", null).Avviso);
            Assert.StartsWith("CID non impostato in Impostazioni", new TimbroIscot(" ", firma).Avviso);
            Assert.Contains("resta vuoto", TimbroIscot.Vuoto.Avviso);

            // Cambia con il CID e con la firma, non con il modo di scriverli.
            Assert.Equal("", TimbroIscot.Vuoto.Impronta);
            Assert.Equal(new TimbroIscot(" ab1234", firma).Impronta, new TimbroIscot("AB1234", ImmagineFirma.Leggi(firma.Png)).Impronta);
            Assert.Equal(4, new[] { TimbroIscot.Vuoto, new("AB1234", null), new(null, firma), new("AB1234", firma) }.Select(t => t.Impronta).Distinct().Count());
        }

        // ------------------------------------------------------------------
        // La guardia
        // ------------------------------------------------------------------

        [Fact]
        public void Guardia_AccettaSoloIscot()
        {
            FirmaIscot.Verifica(Pagina(("ISCOT", Sinistra), ("Timbro e Firma:", Destra)), Sinistra, Destra);
            FirmaIscot.Verifica(Pagina(("Timbro e firma Referente ISCOT", Destra)), Destra, Destra); // la DDC le ha insieme
        }

        [Theory]
        [InlineData("HR-STS:", "Timbro e Firma:", "HR-STS")]
        [InlineData("HR STS", "Timbro e Firma:", "HR-STS")]
        [InlineData("ISCOT", "Timbro e Firma Hitachi Rail", "Hitachi")]
        [InlineData("ISCOT / HITACHI", "Timbro e Firma:", "Hitachi")]
        [InlineData("Per il Cliente", "Timbro e Firma:", "cliente")]
        [InlineData("ISCOT", "Per il Cliente: Timbro e Firma", "cliente")]
        [InlineData("Trenitalia", "Timbro e Firma:", "ISCOT")]
        [InlineData("ISCOT", "Note:", "ISCOT")]
        [InlineData("", "", "ISCOT")]
        public void Guardia_RifiutaOgniAltroRiquadro(string etichetta, string riquadro, string nominato)
        {
            var errore = Assert.Throws<DocumentoException>(() => FirmaIscot.Verifica(Pagina((etichetta, Sinistra), (riquadro, Destra)), Sinistra, Destra));
            Assert.StartsWith("CID e firma non inseriti", errore.Message);
            Assert.Contains(nominato, errore.Message);
        }

        [Fact]
        public void Guardia_NonPiuAffiancati_Rifiutati()
        {
            var sotto = Destra with { Y = 140 };
            Assert.Throws<DocumentoException>(() => FirmaIscot.Verifica(Pagina(("ISCOT", Sinistra), ("Timbro e Firma:", sotto)), Sinistra, sotto));
        }

        // ------------------------------------------------------------------
        // La disposizione
        // ------------------------------------------------------------------

        private static ModelloAperto Modello(bool sopraUnaRiga, double larghezza = 160, double altezza = 22)
        {
            var bianco = BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgr32, null, new byte[4], 4);
            bianco.Freeze();
            var libero = new Rect(300, 600, larghezza, altezza);
            return new ModelloAperto("modello.pdf", [], "", bianco, new Size(595, 842), []) { SpazioTimbro = new SpazioTimbro(libero, libero.Bottom - 2, "Arial", 10, Grassetto: false) { SopraUnaRiga = sopraUnaRiga } };
        }

        [Theory]
        [InlineData(300, 100, false)]
        [InlineData(300, 100, true)]
        [InlineData(100, 300, false)] // alta e stretta
        [InlineData(100, 300, true)]
        [InlineData(1500, 60, false)] // larghissima
        [InlineData(1500, 60, true)]
        public void Disposizione_FirmaDiFiancoAlCid_DentroIlPosto_ConLeSueProporzioni(int larghezza, int altezza, bool sopraUnaRiga)
        {
            var modello = Modello(sopraUnaRiga);
            var libero = modello.SpazioTimbro!.Libero;
            var firma = FirmaDiProva.Immagine(larghezza, altezza);

            var posa = FirmaIscot.Disponi(modello, new TimbroIscot("ab1234", firma));

            Assert.True(posa.Cid.Width > 0);
            Assert.True(posa.Firma.Left > posa.Cid.Right, "la firma copre il CID");
            Assert.True(posa.Cid.Left >= libero.Left - 0.01 && posa.Firma.Right <= libero.Right + 0.01, "fuori dal riquadro di ISCOT");
            Assert.True(posa.Firma.Top >= libero.Top - 0.01 && posa.Firma.Bottom <= libero.Bottom + 0.01, "fuori dal riquadro di ISCOT");
            Assert.Equal(firma.Proporzioni, posa.Firma.Width / posa.Firma.Height, 6);
            Assert.True(Math.Abs(posa.Firma.Height - libero.Height) < 0.01 || Math.Abs(posa.Firma.Right - libero.Right) < 0.01, "poteva essere più grande");
        }

        [Fact]
        public void Disposizione_SoloCid_SoloFirma_ENulla()
        {
            var modello = Modello(sopraUnaRiga: false);
            Assert.Equal(0, FirmaIscot.Disponi(modello, new TimbroIscot("ab1234", null)).Firma.Width);
            var posa = FirmaIscot.Disponi(modello, new TimbroIscot(null, FirmaDiProva.Immagine()));
            Assert.Equal((0, 300), (posa.Cid.Width, posa.Firma.Left)); // senza CID la firma ne prende il posto
            Assert.Single(posa.Toccati);

            Assert.Contains("troppo lungo", Assert.Throws<DocumentoException>(() => FirmaIscot.Disponi(Modello(false, larghezza: 50), new TimbroIscot("ABCDEF1234", FirmaDiProva.Immagine()))).Message);
            var ignoto = Modello(false) with { SpazioTimbro = null, ProblemaTimbro = "motivo" };
            Assert.Equal("motivo", Assert.Throws<DocumentoException>(() => FirmaIscot.Disponi(ignoto, new TimbroIscot("ab1234", null))).Message);
        }

        // ------------------------------------------------------------------
        // Nel foglio Excel
        // ------------------------------------------------------------------

        private const string Disegni = "http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing", Pacchetto = "http://schemas.openxmlformats.org/package/2006/";

        /// <summary>Un foglio con in fondo i riquadri del cliente e di ISCOT, e il logo fra i disegni.</summary>
        private static byte[] Foglio(params (string Cella, string Testo)[] scritte)
        {
            static byte[] Testo(string t) => new UTF8Encoding(false).GetBytes(t);
            var parti = ModelliFinti.Parti();
            string righe = string.Concat(scritte.GroupBy(s => s.Cella[1..]).Select(r => $"<row r=\"{r.Key}\">{string.Concat(r.Select(s => $"<c r=\"{s.Cella}\" t=\"inlineStr\"><is><t>{s.Testo}</t></is></c>"))}</row>"));
            string foglio = Encoding.UTF8.GetString(parti["xl/worksheets/sheet1.xml"]).Replace("</sheetData>", righe + "</sheetData>").Replace("</mergeCells>", "<mergeCell ref=\"H54:L54\"/></mergeCells>")
                .Replace("<legacyDrawing", "<drawing r:id=\"rId9\"/><legacyDrawing");
            parti["xl/worksheets/sheet1.xml"] = Testo(foglio);
            parti["xl/worksheets/_rels/sheet1.xml.rels"] = Testo(Encoding.UTF8.GetString(parti["xl/worksheets/_rels/sheet1.xml.rels"]).Replace("</Relationships>", "<Relationship Id=\"rId9\" Type=\"x\" Target=\"../drawings/drawing1.xml\"/></Relationships>"));
            parti["xl/drawings/drawing1.xml"] = Testo($"<xdr:wsDr xmlns:xdr=\"{Disegni}\"><xdr:oneCellAnchor><xdr:pic><xdr:nvPicPr><xdr:cNvPr id=\"41\" name=\"Logo\"/></xdr:nvPicPr></xdr:pic></xdr:oneCellAnchor></xdr:wsDr>");
            parti["xl/drawings/_rels/drawing1.xml.rels"] = Testo($"<Relationships xmlns=\"{Pacchetto}relationships\"><Relationship Id=\"rId1\" Type=\"x\" Target=\"../media/image1.jpeg\"/></Relationships>");
            parti["[Content_Types].xml"] = Testo($"<Types xmlns=\"{Pacchetto}content-types\"><Default Extension=\"jpeg\" ContentType=\"image/jpeg\"/></Types>");
            return ModelliFinti.Xlsm(parti);
        }

        private static readonly SchemaModulo Schema = new("foglio", "Modulo", "A1:L54", ".xlsm") { Celle = [], Etichette = new Dictionary<string, string>(), ConTimbro = true };

        [Fact]
        public void Foglio_IlRiquadroSiCercaDalleParole()
        {
            (string, string) hr = ("B53", "Per il Cliente: HR-STS"), cliente = ("H53", "Per il Cliente"), iscot = ("B54", "ISCOT"), timbro = ("H54", "Timbro e Firma: ");

            Assert.Equal(("B54", "H54:L54"), Schema.CelleTimbro(new CartellaExcel(Foglio(hr, cliente, iscot, timbro))));
            Assert.Null(Schema.CelleTimbro(new CartellaExcel(Foglio(hr, cliente, timbro)))); // nessun ISCOT
            Assert.Null(Schema.CelleTimbro(new CartellaExcel(Foglio(("B53", "ISCOT"), ("B54", "HR-STS"), timbro)))); // sulla riga di un altro
            Assert.Null(Schema.CelleTimbro(new CartellaExcel(Foglio(("B53", "ISCOT"), ("H53", "Timbro e Firma"), iscot, timbro)))); // due: quale?
        }

        [Fact]
        public void Foglio_LImmagineSiAggiunge_IlRestoRestaComEra()
        {
            byte[] modello = Foglio(("B54", "ISCOT"), ("H54", "Timbro e Firma: "));
            var firma = FirmaDiProva.Immagine();

            byte[] firmato = new CartellaExcel(modello).Compila("Modulo", new Dictionary<string, string>(), new Dictionary<CartellaExcel.Menu, int>(), immagine: (firma.Png, new PostoSulFoglio(8, 10, 53, 2, 90, 30)));

            var prima = ModelliFinti.Estrai(modello);
            var dopo = ModelliFinti.Estrai(firmato);
            Assert.Equal(["xl/media/firma_iscot.png"], dopo.Keys.Except(prima.Keys));
            Assert.Equal(["[Content_Types].xml", "xl/drawings/_rels/drawing1.xml.rels", "xl/drawings/drawing1.xml"], prima.Keys.Where(k => !prima[k].AsSpan().SequenceEqual(dopo[k])).Order(StringComparer.Ordinal));
            Assert.Equal(firma.Png, dopo["xl/media/firma_iscot.png"]);

            string disegno = Encoding.UTF8.GetString(dopo["xl/drawings/drawing1.xml"]);
            Assert.Contains("name=\"Logo\"", disegno);
            var ancora = System.Xml.Linq.XDocument.Parse(disegno).Root!.Elements().Last();
            System.Xml.Linq.XNamespace d = Disegni;
            Assert.Equal(("8", "127000", "53", "25400"), ((string)ancora.Element(d + "from")!.Element(d + "col")!, (string)ancora.Element(d + "from")!.Element(d + "colOff")!, (string)ancora.Element(d + "from")!.Element(d + "row")!, (string)ancora.Element(d + "from")!.Element(d + "rowOff")!));
            Assert.Equal(("1143000", "381000"), ((string?)ancora.Element(d + "ext")!.Attribute("cx"), (string?)ancora.Element(d + "ext")!.Attribute("cy")));
            Assert.Equal("42", (string?)ancora.Descendants(d + "cNvPr").Single().Attribute("id")); // il numero dopo quello del logo
            Assert.Contains("Extension=\"png\"", Encoding.UTF8.GetString(dopo["[Content_Types].xml"]));

            // Si riparte sempre dal modello: su un foglio già firmato una seconda firma non si mette.
            Assert.Throws<InvalidDataException>(() => new CartellaExcel(firmato).Compila("Modulo", new Dictionary<string, string>(), new Dictionary<CartellaExcel.Menu, int>(), immagine: (firma.Png, new PostoSulFoglio(8, 10, 53, 2, 90, 30))));
        }

        /// <summary>La firma aggiunta a un PDF si vede e resta trasparente: sotto si continua a vedere la pagina.</summary>
        [Fact]
        public void Pdf_LaFirmaRestaTrasparente()
        {
            var (modello, indice, libero) = ModelliFinti.Pdf(); // un rettangolo grigio a 50,700 largo 200 e alto 60
            var firma = FirmaDiProva.Immagine();
            var pdf = new AggiuntaPdf(modello, libero);
            int immagine = pdf.Immagine(firma), dopo = pdf.Riserva();
            pdf.Stream(dopo, Encoding.ASCII.GetBytes("q 120 0 0 40 60 710 cm /F Do Q"));
            pdf.Oggetto(3, $"<</Type/Page/Parent 2 0 R/MediaBox[0 0 595.32 841.92]/Contents[4 0 R {dopo} 0 R]/Resources<</XObject<</F {immagine} 0 R>>>>>>");

            var (pagina, formato, _) = ImmaginePdf.Disegna(pdf.Chiudi(indice, "/Root 1 0 R", "00"), ConfrontoPagine.Larghezza);

            double k = pagina.PixelWidth / formato.Width;
            var zona = new Int32Rect((int)(60 * k), (int)((formato.Height - 750) * k), (int)(120 * k), (int)(40 * k));
            var punti = new byte[zona.Width * zona.Height * 4];
            pagina.CopyPixels(zona, punti, zona.Width * 4, 0);
            var colori = Enumerable.Range(0, punti.Length / 4).Select(i => (R: punti[i * 4 + 2], G: punti[i * 4 + 1], B: punti[i * 4])).ToList();
            Assert.Contains(colori, c => c.B > 120 && c.R < 60); // l'inchiostro blu
            Assert.True(colori.Count(c => c.R is > 195 and < 212 && c.R == c.B) > colori.Count / 2, "il grigio della pagina non si vede attraverso la firma");
            Assert.DoesNotContain(colori, c => c is { R: > 240, G: > 240, B: > 240 }); // nessun fondo bianco
        }
    }
}
