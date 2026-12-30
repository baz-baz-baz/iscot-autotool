using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using PersonalAutomationTool.Sites.ImcFiorenza.Documenti;
using Xunit;

namespace PersonalAutomationTool.Tests.Siti.ImcFiorenza.Documenti
{
    /// <summary>La compilazione del foglio Excel: cambiano solo le celle e le voci indicate, ogni altro byte è quello del modello.</summary>
    public sealed class CartellaExcelTests
    {
        private static readonly Dictionary<CartellaExcel.Menu, int> NessunaScelta = [];

        private static string Foglio(byte[] xlsm) => Encoding.UTF8.GetString(ModelliFinti.Estrai(xlsm)["xl/worksheets/sheet1.xml"]);

        [Fact]
        public void Legge_CelleUnioniEMenu()
        {
            var excel = new CartellaExcel(ModelliFinti.Xlsm());

            Assert.Equal("Etichetta", excel.Celle("Modulo")["A1"]);
            Assert.Equal("Valore iniziale", excel.Celle("Modulo")["B1"]); // testo formattato a pezzi
            Assert.False(excel.Celle("Modulo").ContainsKey("C1"));
            Assert.Equal(["B1:C1"], excel.Unioni("Modulo"));
            var menu = Assert.Single(excel.MenuATendina("Modulo"));
            Assert.Equal(("B10", 1), (menu.Cella, menu.Scelta));
            Assert.Equal(["", "GARANZIA", "EXTRA"], menu.Voci);
        }

        [Fact]
        public void Compila_SenzaValori_FileIdenticoAlModello()
        {
            byte[] modello = ModelliFinti.Xlsm();
            var excel = new CartellaExcel(modello);

            Assert.Equal(modello, excel.Compila("Modulo", new Dictionary<string, string>(), excel.MenuATendina("Modulo").ToDictionary(m => m, m => m.Scelta)));
        }

        [Fact]
        public void Compila_CambiaSoloIlFoglioEIlMenu()
        {
            var excel = new CartellaExcel(ModelliFinti.Xlsm());
            var menu = excel.MenuATendina("Modulo").Single();

            byte[] compilato = excel.Compila("Modulo", new Dictionary<string, string> { ["C1"] = "nuovo" }, new Dictionary<CartellaExcel.Menu, int> { [menu] = 2 });

            var prima = ModelliFinti.Parti();
            var dopo = ModelliFinti.Estrai(compilato);
            Assert.Equal(prima.Keys.Order(), dopo.Keys.Order());
            Assert.Equal(["xl/ctrlProps/ctrlProp1.xml", "xl/drawings/vmlDrawing1.vml", "xl/worksheets/sheet1.xml"],
                prima.Keys.Where(k => !prima[k].AsSpan().SequenceEqual(dopo[k])).Order());

            // Nel foglio, a parte quella cella, non è cambiato un carattere: stile compreso.
            Assert.Equal(Encoding.UTF8.GetString(prima["xl/worksheets/sheet1.xml"]).Replace("<c r=\"C1\" s=\"7\"/>",
                "<c r=\"C1\" s=\"7\" t=\"inlineStr\"><is><t xml:space=\"preserve\">nuovo</t></is></c>"), Foglio(compilato));
            Assert.Contains("sel=\"3\" val=\"0\"", Encoding.UTF8.GetString(dopo["xl/ctrlProps/ctrlProp1.xml"]));
            Assert.Contains("s1252\"><x:Sel>3</x:Sel></v:shape><v:shape id=\"_x0000_s1299\"><x:Sel>2</x:Sel>", Encoding.UTF8.GetString(dopo["xl/drawings/vmlDrawing1.vml"]));
            Assert.Equal(2, new CartellaExcel(compilato).MenuATendina("Modulo").Single().Scelta);
        }

        [Theory]
        [InlineData("a < b & \"c\" > 'd'")]
        [InlineData("=1+1")]
        [InlineData("prima\nseconda")]
        [InlineData("  spazi  ")]
        [InlineData("è così: 100 €")]
        public void Compila_IlTestoTornaUguale(string testo)
        {
            var excel = new CartellaExcel(ModelliFinti.Xlsm());

            Assert.Equal(testo, new CartellaExcel(excel.Compila("Modulo", new Dictionary<string, string> { ["B1"] = testo }, NessunaScelta)).Celle("Modulo")["B1"]);
        }

        private const string Stili = "<styleSheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><fonts count=\"2\" x14ac:knownFonts=\"1\"><font><sz val=\"10\"/><name val=\"Arial\"/></font><font><b/><sz val=\"8\"/><name val=\"Tahoma\"/></font></fonts>" +
            "<cellStyleXfs count=\"1\"><xf numFmtId=\"0\" fontId=\"0\"/></cellStyleXfs><cellXfs count=\"10\">" +
            "<xf fontId=\"0\"/><xf fontId=\"0\"/><xf fontId=\"0\"/><xf fontId=\"0\"/><xf fontId=\"0\"/><xf fontId=\"0\"/><xf fontId=\"0\"/>" +
            "<xf numFmtId=\"0\" fontId=\"1\" borderId=\"4\" applyFont=\"1\"><alignment horizontal=\"center\" wrapText=\"0\"/><protection locked=\"0\"/></xf><xf fontId=\"0\"/><xf fontId=\"1\"/></cellXfs></styleSheet>";

        /// <summary>Un testo lungo rimpicciolisce solo la sua cella: gli stili del modello restano tutti, e quello nuovo è una copia in coda.</summary>
        [Fact]
        public void Compila_Adattata_CambiaSoloQuellaCella()
        {
            var parti = ModelliFinti.Parti();
            parti["xl/styles.xml"] = Encoding.UTF8.GetBytes(Stili);
            var excel = new CartellaExcel(ModelliFinti.Xlsm(parti));
            var testi = new Dictionary<string, string> { ["B1"] = "un nome lungo" };

            var senza = ModelliFinti.Estrai(excel.Compila("Modulo", testi, NessunaScelta, adattamenti: new Dictionary<string, Adattamento>()));
            var con = ModelliFinti.Estrai(excel.Compila("Modulo", testi, NessunaScelta, adattamenti: new Dictionary<string, Adattamento> { ["B1"] = new(3, ACapo: true), ["B10"] = new(0, ACapo: true) }));

            Assert.Equal(parti["xl/styles.xml"], senza["xl/styles.xml"]); // un testo che ci sta esce come è sempre uscito
            Assert.Equal(["xl/styles.xml", "xl/worksheets/sheet1.xml"], senza.Keys.Where(k => !senza[k].AsSpan().SequenceEqual(con[k])).Order());
            Assert.Equal(Encoding.UTF8.GetString(senza["xl/worksheets/sheet1.xml"]).Replace("<c r=\"B1\" s=\"7\"", "<c r=\"B1\" s=\"10\"").Replace("<c r=\"B10\" s=\"9\"", "<c r=\"B10\" s=\"11\""),
                Encoding.UTF8.GetString(con["xl/worksheets/sheet1.xml"]));
            Assert.Equal(Stili.Replace("<fonts count=\"2\"", "<fonts count=\"3\"").Replace("</fonts>", "<font><b/><sz val=\"6.5\"/><name val=\"Tahoma\"/></font></fonts>")
                .Replace("<cellXfs count=\"10\"", "<cellXfs count=\"12\"").Replace("</cellXfs>",
                    "<xf numFmtId=\"0\" fontId=\"2\" borderId=\"4\" applyFont=\"1\" applyAlignment=\"1\"><alignment horizontal=\"center\" wrapText=\"1\"/><protection locked=\"0\"/></xf>" +
                    "<xf fontId=\"1\" applyAlignment=\"1\"><alignment wrapText=\"1\"/></xf></cellXfs>"),
                Encoding.UTF8.GetString(con["xl/styles.xml"]));
        }

        /// <summary>Incollati da Word: l'a capo manuale (Maiusc+Invio) resta un a capo, e una tabulazione, che Excel stampa come un riquadro, è uno spazio.</summary>
        [Fact]
        public void Compila_ACapoDiWordETabulazione_LeParoleNonSiAttaccano()
        {
            var excel = new CartellaExcel(ModelliFinti.Xlsm());

            Assert.Equal("Riga uno\nRiga due tre", new CartellaExcel(excel.Compila("Modulo", new Dictionary<string, string> { ["B1"] = "Riga uno\vRiga due\ttre" }, NessunaScelta)).Celle("Modulo")["B1"]);
        }

        /// <summary>Excel leggerebbe <c>_x0041_</c> come «A», e un carattere di controllo renderebbe il file illeggibile.</summary>
        [Fact]
        public void Compila_CodiciDiExcelEControlliInnocui()
        {
            var excel = new CartellaExcel(ModelliFinti.Xlsm());

            string foglio = Foglio(excel.Compila("Modulo", new Dictionary<string, string> { ["C1"] = "_x0041_ a\u0001b _x" }, NessunaScelta));

            Assert.Contains(">_x005F_x0041_ ab _x</t>", foglio);
        }

        [Fact]
        public void Compila_CellaSvuotata_RestaLoStile()
        {
            var excel = new CartellaExcel(ModelliFinti.Xlsm());

            Assert.Contains("<c r=\"B1\" s=\"7\"/>", Foglio(excel.Compila("Modulo", new Dictionary<string, string> { ["B1"] = "" }, NessunaScelta)));
        }

        /// <summary>Una data è un numero vero con lo stile del modello: a scriverla per esteso è Excel, e chi apre il file può farci i conti.</summary>
        [Fact]
        public void Compila_NumeroVero_NonTesto()
        {
            var excel = new CartellaExcel(ModelliFinti.Xlsm());

            byte[] compilato = excel.Compila("Modulo", new Dictionary<string, string>(), NessunaScelta, new Dictionary<string, double> { ["B1"] = 46379, ["C1"] = 0.0625 });

            Assert.Contains("<c r=\"B1\" s=\"7\" t=\"n\"><v>46379</v></c><c r=\"C1\" s=\"7\" t=\"n\"><v>0.0625</v></c>", Foglio(compilato)); // anche dove c'era un testo
        }

        /// <summary>Una cella può prendere l'aspetto di un'altra: cambia solo il suo stile, non il contenuto né l'altra cella.</summary>
        [Fact]
        public void Compila_StileDiUnAltraCella()
        {
            var excel = new CartellaExcel(ModelliFinti.Xlsm());
            byte[] Con(string cella, string altra, Dictionary<string, string>? celle = null) =>
                excel.Compila("Modulo", celle ?? [], NessunaScelta, stili: new Dictionary<string, string> { [cella] = altra });

            Assert.Equal(Foglio(ModelliFinti.Xlsm()).Replace("<c r=\"B1\" s=\"7\"", "<c r=\"B1\" s=\"3\""), Foglio(Con("B1", "A1")));
            Assert.Contains("<c r=\"C1\" s=\"3\"/>", Foglio(Con("C1", "A1")));
            Assert.Contains("<c r=\"C1\" s=\"3\" t=\"inlineStr\"><is>", Foglio(Con("C1", "A1", new() { ["C1"] = "nuovo" })));
            Assert.Contains("<c r=\"B10\" s=\"1\"/>", Foglio(Con("B10", "B100"))); // B10 non è l'inizio di B100
            Assert.Throws<InvalidDataException>(() => Con("Z9", "A1"));
        }

        [Fact]
        public void Compila_CellaCheNonCe_Errore()
        {
            var excel = new CartellaExcel(ModelliFinti.Xlsm());

            Assert.Throws<InvalidDataException>(() => excel.Compila("Modulo", new Dictionary<string, string> { ["Z9"] = "x" }, NessunaScelta));
        }

        [Theory]
        [InlineData(new byte[] { 1, 2, 3 })]
        [InlineData(new byte[0])]
        public void NonUnFileExcel_Errore(byte[] contenuto) => Assert.Throws<InvalidDataException>(() => new CartellaExcel(contenuto));

        [Fact]
        public void AltroFileExcel_NonEIlFoglioDiLavoro() =>
            Assert.Contains("E1", FoglioLavoro.Schema.Differenza(new CartellaExcel(ModelliFinti.Xlsm())));
    }
}
