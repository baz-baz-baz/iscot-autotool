using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using PersonalAutomationTool.Sites.ImcFiorenza.Documenti;
using PersonalAutomationTool.Sites.ImcFiorenza.TimbroFirma;
using PersonalAutomationTool.Tests.Siti.ImcFiorenza.TimbroFirma;
using Xunit;

namespace PersonalAutomationTool.Tests.Siti.ImcFiorenza.Documenti
{
    /// <summary>
    /// Il PDF: l'aggiunta in coda lascia intatto l'originale e si legge con due motori diversi (Windows e PdfPig), e il confronto con
    /// il modello si accorge di ogni punto fuori posto.
    /// </summary>
    public sealed class PdfTests
    {
        private const string Testo = "Prova àèìòù € 123";

        private static byte[] ConAggiunta(out byte[] originale)
        {
            (originale, long indice, int libero) = ModelliFinti.Pdf();
            var arial = new CarattereArial();
            var pdf = new AggiuntaPdf(originale, libero);
            int scritta = pdf.Riserva();
            pdf.Stream(scritta, Encoding.ASCII.GetBytes($"BT /FNuovo 12 Tf 100 500 Td {arial.Codifica(Testo)} Tj ET"));
            pdf.Oggetto(3, $"<</Type/Page/Parent 2 0 R/MediaBox[0 0 595.32 841.92]/Contents[4 0 R {scritta} 0 R]/Resources<</Font<</FNuovo {pdf.Carattere(arial)} 0 R>>>>>>");
            return pdf.Chiudi(indice, "/Root 1 0 R", "00");
        }

        [Fact]
        public void Aggiunta_OriginaleIntatto_TestoLeggibile()
        {
            byte[] pdf = ConAggiunta(out byte[] originale);

            Assert.Equal(originale, pdf[..originale.Length]);
            var lettere = ConfrontoPagine.Lettere(pdf);
            Assert.Equal(Testo.Replace(" ", ""), string.Concat(lettere.Select(l => l.Testo)));
            Assert.InRange(lettere[0].Base, 341.8, 342.0); // 841,92 - 500
        }

        [Fact]
        public void Confronto_SoloIlTestoAggiunto_Diverso()
        {
            byte[] pdf = ConAggiunta(out byte[] originale);
            var (prima, formato, pagine) = ImmaginePdf.Disegna(originale, 900);
            var (dopo, _, _) = ImmaginePdf.Disegna(pdf, 900);

            Assert.Equal(1, pagine);
            Assert.InRange(formato.Width, 595, 595.6);
            Assert.InRange(formato.Height, 841.6, 842.2);
            Assert.Equal(0, ConfrontoPagine.PixelDiversi(prima, prima, formato, []));
            Assert.True(ConfrontoPagine.PixelDiversi(prima, dopo, formato, []) > 50);
            Assert.Equal(0, ConfrontoPagine.PixelDiversi(prima, dopo, formato, [new Rect(98, 325, 130, 25)]));
            Assert.True(ConfrontoPagine.PixelDiversi(prima, dopo, formato, [new Rect(98, 325, 40, 25)]) > 0); // sporge dal campo
        }

        /// <summary>Un solo segno di un punto fuori dai campi basta a fermare il documento.</summary>
        [Fact]
        public void Confronto_UnPuntoFuoriPosto_SiVede()
        {
            var (prima, formato, _) = ImmaginePdf.Disegna(ModelliFinti.Pdf().Pdf, 900);
            var (dopo, _, _) = ImmaginePdf.Disegna(ModelliFinti.Pdf("0 g 400 300 1 1 re f").Pdf, 900);

            Assert.True(ConfrontoPagine.PixelDiversi(prima, dopo, formato, [new Rect(0, 0, 595, 400)]) > 0);
        }

        [Fact]
        public void Contiene_SoloSeTuttoDentro()
        {
            var lettere = ConfrontoPagine.Lettere(ConAggiunta(out _));

            Assert.True(ConfrontoPagine.Contiene(lettere, new Rect(98, 325, 130, 25), Testo));
            Assert.False(ConfrontoPagine.Contiene(lettere, new Rect(98, 325, 40, 25), Testo));  // finisce oltre il bordo
            Assert.False(ConfrontoPagine.Contiene(lettere, new Rect(98, 337, 130, 25), Testo)); // tagliato in alto
            Assert.False(ConfrontoPagine.Contiene(lettere, new Rect(98, 325, 130, 25), Testo + " e altro"));
        }

        /// <summary>
        /// Un'emoji Excel la scrive con un altro carattere, più alto: nella NC la riga cresce e il resto del modulo si sposta. Nessun documento sbagliato, ma si
        /// deve capire che cosa togliere.
        /// </summary>
        [Fact]
        public void Controllo_EmojiCheSpostaIlModulo_SiDiceQualeCampo()
        {
            var (originale, indice, libero) = ModelliFinti.Pdf();
            var pdf = new AggiuntaPdf(originale, libero);
            int scritta = pdf.Riserva(), unicode = pdf.Riserva();
            pdf.Stream(scritta, Encoding.ASCII.GetBytes("BT /FNuovo 12 Tf 100 500 Td (ok A) Tj ET 0 g 400 300 9 9 re f")); // il quadrato è ciò che si è spostato
            pdf.Stream(unicode, Encoding.ASCII.GetBytes("/CIDInit /ProcSet findresource begin 12 dict begin begincmap 1 begincodespacerange <00> <FF> endcodespacerange 3 beginbfchar <41> <D83DDC4D> <6B> <006B> <6F> <006F> endbfchar endcmap end end"));
            pdf.Oggetto(3, $"<</Type/Page/Parent 2 0 R/MediaBox[0 0 595.32 841.92]/Contents[4 0 R {scritta} 0 R]/Resources<</Font<</FNuovo<</Type/Font/Subtype/Type1/BaseFont/Helvetica/ToUnicode {unicode} 0 R>>>>>>>>");
            byte[] compilato = pdf.Chiudi(indice, "/Root 1 0 R", "00");

            var (pagina, formato, _) = ImmaginePdf.Disegna(originale, ConfrontoPagine.Larghezza);
            CampoDocumento[] campi = [new("A7", "Descrizione", TipoCampo.TestoLungo, new Rect(98, 325, 130, 25)), new("D3", "Ticket", TipoCampo.Testo, new Rect(10, 10, 50, 20))];
            var modello = new ModelloAperto("nc.xlsx", originale, "", pagina, formato, campi);
            DocumentoException Errore(string descrizione, byte[] file) =>
                Assert.Throws<DocumentoException>(() => ModuloExcel.Controlla(modello, new Dictionary<string, string> { ["A7"] = descrizione, ["D3"] = "" }, null, file));

            foreach (var errore in new[] { Errore("ok \U0001F44D", compilato), Errore("ok \U0001F44D", originale) }) // si sposta il modulo, o il testo non si rilegge
            {
                Assert.StartsWith("Togli l'emoji da «Descrizione» e riprova", errore.Message);
                Assert.Equal(["A7"], errore.Campi);
            }
            Assert.Contains("punti diversi", Errore("", compilato).Message);
            Assert.Contains("non entra tutto nel riquadro, e il documento non è stato salvato. «Descrizione»: ", Errore("ok", originale).Message);
        }

        /// <summary>Una riga che poggia sul bordo ha le code delle «g» tagliate anche se la sua base è dentro; l'accento di una «È» in prima riga è sempre stato a filo.</summary>
        [Fact]
        public void Intere_SeNessunaLetteraToccaIlBordo()
        {
            ConfrontoPagine.Lettera[] g = [new("g", Sinistra: 10, Destra: 15, Sopra: 5, Base: 12, Sotto: 14, Corpo: 8)];

            Assert.True(ConfrontoPagine.Intere(g, new Rect(0, 0, 50, 14.6)));
            Assert.False(ConfrontoPagine.Intere(g, new Rect(0, 0, 50, 14.2)));
            Assert.True(ConfrontoPagine.Intere(g, new Rect(0, 5.3, 50, 20)));
            Assert.False(ConfrontoPagine.Intere(g, new Rect(0, 5.6, 50, 20)));

            Assert.False(ConfrontoPagine.Sconfinano(g, new Rect(0, 5, 50, 20)));
            Assert.True(ConfrontoPagine.Sconfinano(g, new Rect(0, 5.3, 50, 20)));
            Assert.True(ConfrontoPagine.Sconfinano(g, new Rect(10.3, 0, 50, 20)));
        }

        /// <summary>Il testo di un campo che sborda finisce anche nel riquadro accanto: si nomina solo quello da accorciare.</summary>
        [Fact]
        public void Controllo_TestoCheSborda_NonSiAccusaIlVicino()
        {
            byte[] pdf = ConAggiunta(out byte[] originale);
            var (pagina, formato, _) = ImmaginePdf.Disegna(originale, ConfrontoPagine.Larghezza);
            CampoDocumento[] campi = [new("K18", "Data avaria", TipoCampo.Testo, new Rect(98, 325, 60, 25)), new("H18", "Tipo di intervento", TipoCampo.Testo, new Rect(158, 325, 100, 25))];
            var modello = new ModelloAperto("foglio.xlsm", originale, "", pagina, formato, campi);

            var errore = Assert.Throws<DocumentoException>(() => ModuloExcel.Controlla(modello, new Dictionary<string, string> { ["K18"] = Testo, ["H18"] = "123" }, null, pdf));

            Assert.Equal(["K18"], errore.Campi);
            Assert.DoesNotContain("Tipo di intervento", errore.Message);
        }

        [Fact]
        public void NonUnPdf_ErroreSpiegato() => Assert.Throws<DocumentoException>(() => ImmaginePdf.Disegna([1, 2, 3], 100));

        // ------------------------------------------------------------------
        // La dichiarazione di conformità
        // ------------------------------------------------------------------

        [Fact]
        public void Ddc_CampiDistintiEDentroLaPagina()
        {
            var campi = DichiarazioneConformita.Campi;

            Assert.Equal(20, campi.Select(c => c.Id).Distinct().Count());
            Assert.Equal(20, campi.Count);
            Assert.All(campi, c => Assert.True(new Rect(36, 36, 523, 700).Contains(c.Riquadro), c.Id));
            foreach (var a in campi)
                foreach (var b in campi.Where(b => b != a))
                    Assert.True(Rect.Intersect(a.Riquadro, b.Riquadro) is { IsEmpty: true } or { Width: < 0.5 } or { Height: < 0.5 }, $"{a.Id} e {b.Id} si sovrappongono");
        }

        /// <summary>Incollati da Word, l'a capo manuale (Maiusc+Invio) e la tabulazione non si vedono: su una riga sola sono uno spazio, non un carattere vietato.</summary>
        [Fact]
        public void Ddc_TestoIncollato_ACapoETabulazioneSonoSpazi()
        {
            byte[] modello = Encoding.ASCII.GetBytes("\r128 0 obj<</Contents 203 0 R/Resources<</Font<<>>>>>>endobj");
            byte[] Compila(string nota) => DichiarazioneConformita.Compila(modello, new Dictionary<string, string> { ["note1"] = nota });
            Assert.Equal(Compila("uno due tre"), Compila("uno\vdue\ttre"));
            Assert.Contains("non può contenere", Assert.Throws<DocumentoException>(() => Compila("ok \U0001F44D")).Message);
        }

        [Theory]
        [InlineData("ETR521-045", 100, 12.0)]
        [InlineData("", 100, 12.0)]
        [InlineData("WWWWWWWWWWWWWWWWWWWWWWWWWWWWWWWWWWWWWWWW", 100, null)]
        public void Ddc_IlCorpoSiAdattaAllaRiga(string testo, double spazio, double? atteso) =>
            Assert.Equal(atteso, DichiarazioneConformita.CorpoPer(new CarattereArial(), testo, spazio));

        [Fact]
        public void Ddc_TestoUnPoLungo_PiuPiccoloMaTutto()
        {
            var arial = new CarattereArial();
            const string testo = "Convoglio ETR521-045 bis";
            double corpo = DichiarazioneConformita.CorpoPer(arial, testo, 100)!.Value;

            Assert.InRange(corpo, 7, 11.9);
            Assert.True(arial.Larghezza(testo, corpo) <= 100);
        }

        [Fact]
        public async Task Ddc_ModelloMancanteODiverso_NonSiCompila()
        {
            var cartella = Directory.CreateTempSubdirectory("PatTests_ddc_");
            try
            {
                var ddc = new DichiarazioneConformita();
                Assert.Contains("manca il modulo", (await Assert.ThrowsAsync<DocumentoException>(() => ddc.ApriAsync(cartella.FullName, CancellationToken.None))).Message);

                // Il nome giusto non basta: conta il contenuto.
                File.WriteAllBytes(Path.Combine(cartella.FullName, "Modulo DDC ISCOT_rev.00.pdf"), ModelliFinti.Pdf().Pdf);
                Assert.Contains("Rev. 00", (await Assert.ThrowsAsync<DocumentoException>(() => ddc.ApriAsync(cartella.FullName, CancellationToken.None))).Message);
            }
            finally
            {
                cartella.Delete(recursive: true);
            }
        }

        [Fact]
        public async Task Foglio_ModelloMancanteODiverso_NonSiCompila()
        {
            var cartella = Directory.CreateTempSubdirectory("PatTests_foglio_");
            try
            {
                var foglio = new FoglioLavoro();
                Assert.Contains("manca il foglio", (await Assert.ThrowsAsync<DocumentoException>(() => foglio.ApriAsync(cartella.FullName, CancellationToken.None))).Message);

                File.WriteAllBytes(Path.Combine(cartella.FullName, "altro.xlsm"), ModelliFinti.Xlsm());
                File.WriteAllText(Path.Combine(cartella.FullName, "~$altro.xlsm"), "segnaposto di Excel aperto");
                var errore = await Assert.ThrowsAsync<DocumentoException>(() => foglio.ApriAsync(cartella.FullName, CancellationToken.None));
                Assert.Contains("altro.xlsm", errore.Message);
                Assert.DoesNotContain("~$", errore.Message);
            }
            finally
            {
                cartella.Delete(recursive: true);
            }
        }

        [Theory]
        [InlineData(new[] { "DDC", "ETR521/045", "22-12-2026" }, "DDC ETR521-045 22-12-2026")]
        [InlineData(new[] { "Foglio di lavoro", null, " " }, "Foglio di lavoro")]
        [InlineData(new[] { "Foglio", "a:b*c." }, "Foglio a-b-c")]
        public void NomeFile_SenzaCaratteriVietati(string?[] parti, string atteso) => Assert.Equal(atteso, ModelliBlueprints.NomeFile(parti));

        // ------------------------------------------------------------------
        // I modelli veri, se su questo PC ci sono
        // ------------------------------------------------------------------

        /// <summary>
        /// Con il modulo vero, solo letto: tutti i campi pieni, l'originale intatto in testa al file, ogni testo al suo posto e nessun
        /// punto diverso fuori dai campi. Sui PC senza il modulo non c'è nulla da provare. Il giro del foglio Excel non è qui: avvia Excel.
        /// </summary>
        [Fact]
        public async Task DdcVera_SePresente_IdenticaFuoriDaiCampi()
        {
            string blueprints = Path.Combine(PersonalAutomationTool.Sites.ImcFiorenza.Lavoro.CartellaWork.Desktop(), "work", "Blueprints");
            if (!Directory.Exists(blueprints)) return;
            var ddc = new DichiarazioneConformita();
            ModelloAperto modello;
            try { modello = await ddc.ApriAsync(blueprints, CancellationToken.None); }
            catch (DocumentoException) { return; }

            var valori = modello.Campi.ToDictionary(c => c.Id, c => c.Tipo == TipoCampo.Casella ? CampoDocumento.Spuntata : c.Riquadro.Width < 40 ? "12" : "Àg 1");
            var generato = await ddc.GeneraAsync(modello, valori, TimbroIscot.Vuoto, CancellationToken.None); // lancia se un punto fuori dai campi è diverso

            Assert.Equal(modello.Contenuto, generato.Pdf[..modello.Contenuto.Length]);
            var nuove = ConfrontoPagine.Lettere(generato.Pdf).Skip(ConfrontoPagine.Lettere(modello.Contenuto).Count).ToList();
            foreach (var campo in modello.Campi.Where(c => c.Tipo == TipoCampo.Testo))
                Assert.True(ConfrontoPagine.Contiene(nuove, campo.Riquadro, valori[campo.Id]), campo.Id);

            // Con CID e firma inventati: solo sopra la riga di «Timbro e firma / Referente ISCOT». GeneraAsync lancia se cambia altro.
            var spazio = modello.SpazioTimbro!;
            var firmato = await ddc.GeneraAsync(modello, valori, new TimbroIscot(" ab1234 ", FirmaDiProva.Immagine()), CancellationToken.None);
            Assert.True(ConfrontoPagine.Contiene([.. ConfrontoPagine.Lettere(firmato.Pdf).Where(l => l.Testo != "_")], Rect.Inflate(spazio.Libero, 0, 2), "AB1234"));
            Assert.True(ConfrontoPagine.Disegnato(modello.Pagina, ImmaginePdf.Disegna(firmato.Pdf, ConfrontoPagine.Larghezza).Item1, modello.Formato, FirmaIscot.Disponi(modello, firmato.Timbro).Firma));
        }
    }
}
