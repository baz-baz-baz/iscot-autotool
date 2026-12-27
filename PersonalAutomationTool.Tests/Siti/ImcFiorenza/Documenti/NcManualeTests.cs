using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using PersonalAutomationTool.Sites.ImcFiorenza.Documenti;
using PersonalAutomationTool.Sites.ImcFiorenza.Interventi;
using PersonalAutomationTool.Sites.ImcFiorenza.Lavoro;
using PersonalAutomationTool.Sites.ImcFiorenza.TimbroFirma;
using PersonalAutomationTool.Tests.Siti.ImcFiorenza.Interventi;
using Xunit;

namespace PersonalAutomationTool.Tests.Siti.ImcFiorenza.Documenti
{
    /// <summary>
    /// Il rapporto di non conformità: come si riconosce il modello, che cosa resta e che cosa si svuota, e le date e le ore che Excel
    /// vuole vere. Il giro completo non è qui perché avvia Excel (PROJECT_MEMORY.md §6.1-octogies-quater).
    /// </summary>
    public sealed class NcManualeTests : IDisposable
    {
        private readonly DirectoryInfo _cartella = Directory.CreateTempSubdirectory("PatTests_nc_");
        private readonly CultureInfo _cultura = CultureInfo.CurrentCulture;
        private readonly NcManuale _nc = new();

        public NcManualeTests() => CultureInfo.CurrentCulture = new CultureInfo("it-IT", useUserOverride: false);

        public void Dispose()
        {
            CultureInfo.CurrentCulture = _cultura;
            _cartella.Delete(recursive: true);
        }

        /// <summary>Un file con la struttura del modulo e un intervento di esempio inventato.</summary>
        private static byte[] ModelloFinto(string titolo = "RAPPORTO DI NON CONFORMITA' DI CANTIERE", bool unito = true)
        {
            var schema = NcManuale.Schema;
            var testi = schema.Etichette.ToDictionary();
            testi["C1"] = titolo;
            foreach (var cella in schema.Celle) testi[cella.Id] = cella.Prefisso.Length > 0 ? cella.Prefisso : "esempio";
            var righe = testi.GroupBy(t => int.Parse(t.Key[1..], CultureInfo.InvariantCulture)).OrderBy(r => r.Key).Select(r =>
                $"<row r=\"{r.Key}\">" + string.Concat(r.OrderBy(t => t.Key).Select(t => $"<c r=\"{t.Key}\" t=\"inlineStr\"><is><t xml:space=\"preserve\">{t.Value}</t></is></c>")) + "</row>");
            string unioni = unito ? string.Concat(schema.Celle.Where(c => c.Intervallo.Contains(':')).Select(c => $"<mergeCell ref=\"{c.Intervallo}\"/>")) : string.Empty;

            const string principale = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
            var parti = ModelliFinti.Parti();
            parti["xl/workbook.xml"] = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(parti["xl/workbook.xml"]).Replace("\"Modulo\"", $"\"{schema.Foglio}\""));
            parti["xl/worksheets/sheet1.xml"] = Encoding.UTF8.GetBytes($"<worksheet xmlns=\"{principale}\"><sheetData>{string.Concat(righe)}</sheetData><mergeCells>{unioni}</mergeCells></worksheet>");
            return ModelliFinti.Xlsm(parti);
        }

        private static CampoDocumento Campo(string id)
        {
            var cella = NcManuale.Schema.Celle.Single(c => c.Id == id);
            return new CampoDocumento(cella.Id, cella.Etichetta, cella.Tipo, new Rect(0, 0, 100, 20));
        }

        [Fact]
        public void Modello_RiconosciutoDallaStruttura()
        {
            Assert.Null(NcManuale.Schema.Differenza(new CartellaExcel(ModelloFinto())));
            Assert.True(SchemaModulo.StessaEtichetta("TICKET: ", "Ticket")); // il modulo più recente
            Assert.False(SchemaModulo.StessaEtichetta("Ticket 2", "Ticket"));
            Assert.Contains("C1", NcManuale.Schema.Differenza(new CartellaExcel(ModelloFinto(titolo: "ALTRO RAPPORTO"))));
            Assert.Contains("non sono unite", NcManuale.Schema.Differenza(new CartellaExcel(ModelloFinto(unito: false))));
            Assert.Contains("manca il foglio", NcManuale.Schema.Differenza(new CartellaExcel(ModelliFinti.Xlsm())));
            Assert.Contains("manca il foglio", FoglioLavoro.Schema.Differenza(new CartellaExcel(ModelloFinto()))); // i due moduli non si confondono
        }

        [Fact]
        public async Task ModelloMancanteDiversoODoppio_NonSiCompila()
        {
            async Task<string> Motivo() => (await Assert.ThrowsAsync<DocumentoException>(() => _nc.ApriAsync(_cartella.FullName, CancellationToken.None))).Message;
            void Metti(string nome, byte[] file) => File.WriteAllBytes(Path.Combine(_cartella.FullName, nome), file);

            Metti("foglio di lavoro.xlsm", ModelloFinto()); // l'altro modulo: ha un'altra estensione
            Assert.Contains("manca il rapporto di non conformità", await Motivo());

            Metti("altro.xlsx", ModelliFinti.Xlsm());
            Assert.Contains("altro.xlsx", await Motivo());

            Metti("NC manuale.xlsx", ModelloFinto());
            Metti("NC manuale - copia.xlsx", ModelloFinto());
            string doppio = await Motivo();
            Assert.Contains("più di un rapporto", doppio);
            Assert.Contains("NC manuale - copia.xlsx", doppio);
        }

        /// <summary>Del rapporto di esempio restano solo le voci uguali per tutti gli interventi: niente numeri di serie vecchi in un documento nuovo.</summary>
        [Fact]
        public void Campi_LEsempioDelModelloNonResta()
        {
            var celle = NcManuale.Schema.Celle;

            Assert.Equal(16, celle.Select(c => c.Id).Distinct().Count());
            Assert.Equal(["F1", "C3", "C5", "A11"], celle.Where(c => !c.Esempio).Select(c => c.Id));
            Assert.Empty(celle.Select(c => c.Id).Intersect(NcManuale.Schema.Etichette.Keys));
            Assert.Equal("D5", celle.Single(c => c.DalProfilo is not null).Id);
        }

        /// <summary>Il Part Number si centra come il resto della riga; nessun altro stile del modello si tocca.</summary>
        [Fact]
        public void PartNumber_CentratoComeLaRiga()
        {
            Assert.Equal([new("C11", "F11")], NcManuale.Schema.Stili);
            Assert.Empty(FoglioLavoro.Schema.Stili);
        }

        /// <summary>«N.» è una scritta del modulo che divide la cella con il numero: si aggiunge da sola e non si può cancellare.</summary>
        [Theory]
        [InlineData("", "N.")]
        [InlineData("N.", "N.")]
        [InlineData("12", "N. 12")]
        [InlineData("N. 12", "N. 12")]
        [InlineData("n.12", "N. 12")]
        public void NumeroDelRapporto_LaScrittaResta(string scritto, string atteso) => Assert.Equal(atteso, _nc.Riscrivi(Campo("F1"), scritto));

        [Theory]
        [InlineData("23/12/2026")]
        [InlineData("23/12/26")]
        [InlineData(" 23-12-2026 ")]
        [InlineData("23.12.26")]
        [InlineData("231226")]
        [InlineData("23 dicembre 2026")]
        [InlineData("mercoledì 23 dicembre 2026")]
        public void Data_PerEsteso(string scritta)
        {
            Assert.Equal("mercoledì 23 dicembre 2026", _nc.Riscrivi(Campo("A5"), scritta));
            Assert.Equal(46379, DataOra.Numero(TipoCampo.Data, scritta));
        }

        [Theory]
        [InlineData("31/02/2026")]
        [InlineData("domani")]
        [InlineData("23/12")]
        [InlineData("23/12/0226")]
        [InlineData("lunedì 23 dicembre 2026")] // era un mercoledì: o è sbagliato il giorno o il numero
        public void Data_CheNonSiCapisce(string scritta)
        {
            Assert.Null(_nc.Riscrivi(Campo("A5"), scritta));
            Assert.Null(DataOra.Numero(TipoCampo.Data, scritta));
        }

        [Theory]
        [InlineData("1:30", "1:30", 0.0625)]
        [InlineData("01.30", "1:30", 0.0625)]
        [InlineData("6", "6:00", 0.25)]
        [InlineData("0:00", "0:00", 0)]
        [InlineData("12:00", "12:00", 0.5)]
        public void Ora_InOreEMinuti(string scritta, string attesa, double numero)
        {
            Assert.Equal(attesa, _nc.Riscrivi(Campo("A3"), scritta));
            Assert.Equal(numero, DataOra.Numero(TipoCampo.Ora, scritta));
        }

        [Theory]
        [InlineData("24:00")]
        [InlineData("1:75")]
        [InlineData("1,5")] // un'ora e mezza o un'ora e cinque?
        [InlineData("90 min")]
        public void Ora_CheNonSiCapisce(string scritta) => Assert.Null(_nc.Riscrivi(Campo("A3"), scritta));

        [Fact]
        public void DataEOra_VuoteRestanoVuote()
        {
            Assert.Equal("", _nc.Riscrivi(Campo("A5"), " "));
            Assert.Equal("", _nc.Riscrivi(Campo("A3"), ""));
        }

        /// <summary>Ciò che non si capisce ferma il documento prima ancora di avviare Excel, e dice come scriverlo.</summary>
        [Fact]
        public async Task Genera_DataSbagliata_SiFermaSubito()
        {
            var modello = new ModelloAperto("nc.xlsx", [], "", null!, new Size(842, 595), [Campo("A3"), Campo("A5"), Campo("D3")]);

            var errore = await Assert.ThrowsAsync<DocumentoException>(() =>
                _nc.GeneraAsync(modello, new Dictionary<string, string> { ["A3"] = "1:30", ["A5"] = "31/02/2026" }, TimbroIscot.Vuoto, CancellationToken.None));

            Assert.Equal(["A5"], errore.Campi);
            Assert.Contains("23/12/2026", errore.Message);
        }

        [Fact]
        public void NomeProposto_VeicoloNumeroEData()
        {
            Assert.Equal("NC manuale ETR421CAB1FNM 015 23-12-2026", _nc.NomeProposto(new Dictionary<string, string>
                { ["E3"] = "ETR421CAB1FNM", ["F3"] = "015", ["A5"] = "mercoledì 23 dicembre 2026" }));
            Assert.Equal("NC manuale", _nc.NomeProposto(new Dictionary<string, string>()));
        }

        /// <summary>
        /// Un apparato scelto dal catalogo arriva nelle sue celle del file Excel, lettera per lettera; del modello non cambia nient'altro: né le altre
        /// celle, né gli stili, il logo, i menu e le macro.
        /// </summary>
        [Fact]
        public void Apparato_NelleCelleEsatte_ENientAltro()
        {
            byte[] modello = ModelloFinto();
            var i = InterventoDiProva.Crea("1");
            i = i with { Lavori = [i.Lavori[0] with { Sostituzioni = [new("QUADRO  ÈLITE & <24V>", "2/563062", "111", "222", "03")] }] };
            var (nc, dove) = (Precompilazione.Nc(i, i.Lavori[0], 0), NcManuale.Apparati.Righe.Single());
            var scritte = dove.Tutti.ToDictionary(c => c, c => nc[c]);
            Assert.Equal(["QUADRO  ÈLITE & <24V>", "2/563062", "111", "222", "03"], scritte.Values);

            byte[] file = new CartellaExcel(modello).Compila(NcManuale.Schema.Foglio, scritte, new Dictionary<CartellaExcel.Menu, int>());

            var (prima, dopo) = (new CartellaExcel(modello).Celle(NcManuale.Schema.Foglio), new CartellaExcel(file).Celle(NcManuale.Schema.Foglio));
            Assert.Equal(prima.Keys, dopo.Keys);
            Assert.All(dopo, c => Assert.Equal(scritte.GetValueOrDefault(c.Key, prima[c.Key]), c.Value));
            var (parti, nuove) = (ModelliFinti.Estrai(modello), ModelliFinti.Estrai(file));
            Assert.Equal(["xl/worksheets/sheet1.xml"], parti.Keys.Where(p => !parti[p].SequenceEqual(nuove[p])));
        }

        /// <summary>I modelli veri, se su questo PC ci sono, solo letti: il programma deve riconoscerli.</summary>
        [Theory]
        [InlineData("*.xlsx")]
        [InlineData("*.xlsm")]
        public void ModelliVeri_SePresenti_UnoSoloERiconosciuto(string filtro)
        {
            string blueprints = Path.Combine(CartellaWork.Desktop(), "work", "Blueprints");
            if (!Directory.Exists(blueprints)) return;
            var file = ModelliBlueprints.Leggi(blueprints, filtro, CancellationToken.None);
            if (file.Count == 0) return;

            var schema = filtro == "*.xlsx" ? NcManuale.Schema : FoglioLavoro.Schema;
            var modello = Assert.Single(file, f => schema.Differenza(new CartellaExcel(f.Contenuto)) is null);
            if (schema != FoglioLavoro.Schema) return;

            // Una voce scritta diversamente dal menu non si potrebbe scegliere, e nel Report resterebbe quella del modello.
            var menu = new CartellaExcel(modello.Contenuto).MenuATendina(schema.Foglio).Single(m => m.Cella == "B18").Voci.Select(v => v.Trim());
            Assert.Empty(new[] { "ELO 00.00.0009", "ELO_ERTMS_BL3_02.02.B06 CR2", "STB 08.00.0015", "" }.Select(Precompilazione.Sottosistema).Except(menu));
        }
    }
}
