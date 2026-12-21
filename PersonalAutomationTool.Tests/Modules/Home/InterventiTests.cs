using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using PersonalAutomationTool.Sites.ImcAvMilano.Modules.Email;
using PersonalAutomationTool.Sites.ImcAvMilano.Modules.Excel;
using PersonalAutomationTool.Sites.ImcAvMilano.Modules.Home;
using Xunit;

namespace PersonalAutomationTool.Tests.Modules.Home
{
    /// <summary>
    /// La pagina Interventi a pannello unico (§6.1-septuagies-quater di PROJECT_MEMORY.md): che cosa ricava dai nomi su
    /// disco (flotta, ticket, loco…), la ricerca della lista, la flotta di EMAIL e la sezione del report di una cartella,
    /// e il dettaglio letto da una cartella vera in una directory temporanea.
    /// </summary>
    public sealed class InterventiTests
    {
        private static readonly string[] NessunTipoNoto = [];

        // ------------------------------------------------------------------
        // Flotta di EMAIL e sezione del report dalla cartella madre
        // ------------------------------------------------------------------

        [Theory]
        [InlineData("E404P 34", "E404P")]
        [InlineData("ETR700 21", "ETR700")]
        [InlineData("ETR1000 117", "ETR1000")]
        [InlineData("ETR1000 I-F 63", "ETR1000IF")]
        [InlineData("ETR1000IF 5", "ETR1000IF")]
        [InlineData("ETR1000 FH 2", "ETR1001FH")]
        [InlineData("ETR1001FH 12", "ETR1001FH")]
        [InlineData("ETR421 3", "ETR421")]
        [InlineData("etr522 1", "ETR522")]
        public void FlottaEmail_DallaCartellaMadre(string cartella, string trainType) =>
            Assert.Equal(trainType, FlotteEmail.DaCartella(cartella)?.TrainType);

        [Theory]
        [InlineData("")]
        [InlineData(null)]
        [InlineData("Report Interventi")]
        [InlineData("XYZ 1")]
        public void FlottaEmail_CartellaSconosciuta_Nessuna(string? cartella) =>
            Assert.Null(FlotteEmail.DaCartella(cartella));

        [Theory]
        [InlineData("E404P 34", "E404P")]
        [InlineData("ETR700 21", "ETR700")]
        [InlineData("ETR1000 117", "ETR1000 / 1000FH")]
        [InlineData("ETR1001FH 3", "ETR1000 / 1000FH")]
        [InlineData("ETR1000 I-F 63", "ETR1000 I-F")]
        [InlineData("ETR1000IF 5", "ETR1000 I-F")]
        public void SezioneReport_DallaCartellaMadre(string cartella, string sezione) =>
            Assert.Equal(sezione, ExcelViewModel.SezionePerCartella(cartella));

        [Theory]
        [InlineData("ETR421 3")]
        [InlineData("ETR521 1")]
        [InlineData(null)]
        public void SezioneReport_FlottaSenzaReport_Nessuna(string? cartella) =>
            Assert.Null(ExcelViewModel.SezionePerCartella(cartella));

        // ------------------------------------------------------------------
        // Dati dai nomi delle sottocartelle
        // ------------------------------------------------------------------

        [Fact]
        public void DatiIntervento_DueMotrici_TicketELocoNellOrdine()
        {
            var dati = DatiIntervento.DaNomi(
            [
                "SR1250032 LOG ETR700 22 5.1.4 121226 Rossi",
                "SR1250031 DUMP ETR700 21 5.1.4 121226 Rossi",
                "SR1250031 LOG ETR700 21 5.1.4 121226 Rossi",
                "SR1250032 DUMP ETR700 22 5.1.4 121226 Rossi",
                "Appunti",
            ], NessunTipoNoto);

            Assert.Equal("ETR700", dati.Flotta);
            Assert.Equal(["SR1250031", "SR1250032"], dati.Ticket);
            Assert.Equal(["21", "22"], dati.Loco);
            Assert.Equal("5.1.4", dati.Software);
            Assert.Equal("Rossi", dati.Tecnico);
            Assert.Equal("12/12/2026", dati.DataTesto);
            Assert.Equal("SR1250031 · SR1250032", dati.TicketTesto);
        }

        [Fact]
        public void DatiIntervento_TicketSegnaposto_NonContato()
        {
            var dati = DatiIntervento.DaNomi(["SRX LOG E404P 634 3.2 011226 Bianchi", "SRX DUMP E404P 634 3.2 011226 Bianchi"], NessunTipoNoto);

            Assert.Empty(dati.Ticket);
            Assert.Equal("—", dati.TicketTesto);
            Assert.Equal(["634"], dati.Loco);
        }

        [Fact]
        public void DatiIntervento_NessunNomeRiconosciuto_Vuoti()
        {
            var dati = DatiIntervento.DaNomi(["Appunti", "foto"], NessunTipoNoto);

            Assert.Equal(DatiIntervento.Vuoti, dati);
            Assert.Equal("—", dati.LocoTesto);
            Assert.Equal("—", dati.DataTesto);
        }

        [Fact]
        public void DatiIntervento_UgualiPerContenuto()
        {
            string[] nomi = ["SR1 LOG ETR700 21 5.1.4 121226 Rossi"];
            Assert.Equal(DatiIntervento.DaNomi(nomi, NessunTipoNoto), DatiIntervento.DaNomi(nomi, NessunTipoNoto));
        }

        // ------------------------------------------------------------------
        // Ricerca e filtro della lista
        // ------------------------------------------------------------------

        private static PendingMaintenanceModel Voce(string nome, params string[] sottocartelle) => new()
        {
            TipoTreno = nome,
            Dati = DatiIntervento.DaNomi(sottocartelle, NessunTipoNoto),
        };

        [Theory]
        [InlineData("", true)]
        [InlineData("etr700", true)]
        [InlineData("1250031", true)]
        [InlineData("sr1250031", true)]
        [InlineData("22", true)]
        [InlineData("700 22", true)]
        [InlineData("E404P", false)]
        [InlineData("700 99", false)]
        public void Ricerca_NomeTicketLoco(string testo, bool attesa)
        {
            var voce = Voce("ETR700 21", "SR1250031 LOG ETR700 22 5.1.4 121226 Rossi");
            Assert.Equal(attesa, HomeViewModel.Corrisponde(voce, testo, flotta: null));
        }

        [Fact]
        public void FiltroFlotta_DalTipoOppureDalNomeDellaCartella()
        {
            var conSottocartelle = Voce("ETR700 21", "SR1 LOG ETR700 21 5.1.4 121226 Rossi");
            var senza = Voce("E404P 34", "Appunti");

            Assert.True(HomeViewModel.Corrisponde(conSottocartelle, "", "ETR700"));
            Assert.False(HomeViewModel.Corrisponde(conSottocartelle, "", "E404P"));
            Assert.Equal("E404P", senza.Flotta);
            Assert.True(HomeViewModel.Corrisponde(senza, "", "e404p"));
        }

        [Theory]
        [InlineData("Cartelle", SchedaIntervento.File)]
        [InlineData("PDF rinominati", SchedaIntervento.File)]
        [InlineData("Email", SchedaIntervento.Email)]
        [InlineData("Archivio ZIP", SchedaIntervento.Archivio)]
        [InlineData("Inviato in rete", SchedaIntervento.Archivio)]
        public void OgniPasso_PortaAllaSuaScheda(string passo, SchedaIntervento scheda) =>
            Assert.Equal(scheda, PassoVista.SchedaDi(passo));

        // ------------------------------------------------------------------
        // Dettaglio letto da una cartella vera
        // ------------------------------------------------------------------

        private sealed class CartellaTemporanea : IDisposable
        {
            public string Percorso { get; } = Path.Combine(Path.GetTempPath(), "PAT-interventi-" + Guid.NewGuid().ToString("N"), "ETR700 21");

            public CartellaTemporanea() => Directory.CreateDirectory(Percorso);

            public void Cartella(string nome) => Directory.CreateDirectory(Path.Combine(Percorso, nome));

            public void File(string nome, int byteTotali = 10) => System.IO.File.WriteAllBytes(Path.Combine(Percorso, nome), new byte[byteTotali]);

            public void Dispose()
            {
                try { Directory.Delete(Path.GetDirectoryName(Percorso)!, recursive: true); }
                catch (IOException) { }
            }
        }

        private static DettaglioIntervento Dettaglio(params string[] sulServer) =>
            new((_, _) => { }, () => new HashSet<string>(sulServer, StringComparer.OrdinalIgnoreCase), () => false);

        [Fact]
        public async Task Dettaglio_SottocartelleZipEFile()
        {
            using var cartella = new CartellaTemporanea();
            cartella.Cartella("SR1250031 LOG ETR700 21 5.1.4 121226 Rossi");
            cartella.Cartella("SR1250031 DUMP ETR700 21 5.1.4 121226 Rossi");
            cartella.Cartella("Foto");
            cartella.File("SR1250031 LOG ETR700 21 5.1.4 121226 Rossi.zip", 2048);
            cartella.File("SR1250031 DUMP ETR700 21 5.1.4 121226 Rossi.zip", 4096);
            cartella.File("info_ticket.json");

            var dettaglio = Dettaglio(sulServer: "SR1250031 LOG ETR700 21 5.1.4 121226 Rossi.zip");
            await dettaglio.CaricaAsync(new PendingMaintenanceModel { TipoTreno = "ETR700 21", Percorso = cartella.Percorso });

            Assert.True(dettaglio.HaVoce);
            var stati = dettaglio.Sottocartelle.ToDictionary(s => s.Nome, s => s.Stato);
            Assert.Equal(StatoArchivio.Esclusa, stati["Foto"]);
            Assert.Equal(StatoArchivio.InRete, stati["SR1250031 LOG ETR700 21 5.1.4 121226 Rossi"]);
            Assert.Equal(StatoArchivio.ZipCreato, stati["SR1250031 DUMP ETR700 21 5.1.4 121226 Rossi"]);
            Assert.Equal(0, dettaglio.ZipDaCreare);
            Assert.Equal(1, dettaglio.ZipDaInviare);
            Assert.Equal("Invia 1 ZIP", dettaglio.TestoInviaZip);
            Assert.True(dettaglio.DatiTicketCompilati);
            Assert.Equal("info_ticket.json", Assert.Single(dettaglio.AltriFile).Nome);
            Assert.True(dettaglio.NessunPdf);
            Assert.Equal("Email per ETR700", dettaglio.TitoloEmail);
            Assert.False(dettaglio.HaScadenzeFrancesi);
        }

        [Fact]
        public async Task Dettaglio_NomiDeiPdf_SeguonoNcEPrefissoNd()
        {
            using var cartella = new CartellaTemporanea();
            cartella.Cartella("SR1250031 LOG ETR700 21 5.1.4 121226 Rossi");
            cartella.File("scansione.pdf");
            cartella.File("non conformita.pdf");

            var dettaglio = Dettaglio();
            await dettaglio.CaricaAsync(new PendingMaintenanceModel { TipoTreno = "ETR700 21", Percorso = cartella.Percorso });
            var scansione = dettaglio.Pdf.Single(p => p.Nome == "scansione.pdf");
            var nc = dettaglio.Pdf.Single(p => p.Nome == "non conformita.pdf");

            // Due PDF non NC: FL e NdL.
            Assert.True(dettaglio.PuoRinominare);
            Assert.Equal(2, dettaglio.PdfDaRinominare);

            nc.IsNc = true;
            Assert.Equal("FL SR1250031 ETR700 21 IMC AV Milano 121226 Rossi.pdf", scansione.NuovoNome);
            Assert.Equal("NC SR1250031 ETR700 21 IMC AV Milano 121226 Rossi.pdf", nc.NuovoNome);

            dettaglio.PrefissoNd = true;
            Assert.Equal("ND FL SR1250031 ETR700 21 IMC AV Milano 121226 Rossi.pdf", scansione.NuovoNome);

            // Ricaricare lo stesso intervento conserva NC e ND; un altro intervento li azzera.
            await dettaglio.RicaricaAsync();
            Assert.True(dettaglio.Pdf.Single(p => p.Nome == "non conformita.pdf").IsNc);
            Assert.True(dettaglio.PrefissoNd);
        }

        [Fact]
        public async Task Dettaglio_TroppiPdf_Avviso_NienteRinomina()
        {
            using var cartella = new CartellaTemporanea();
            cartella.Cartella("SR1250031 LOG ETR700 21 5.1.4 121226 Rossi");
            cartella.File("a.pdf");
            cartella.File("b.pdf");
            cartella.File("c.pdf");

            var dettaglio = Dettaglio();
            await dettaglio.CaricaAsync(new PendingMaintenanceModel { TipoTreno = "ETR700 21", Percorso = cartella.Percorso });

            Assert.True(dettaglio.HaAvvisoPdf);
            Assert.False(dettaglio.PuoRinominare);
            Assert.All(dettaglio.Pdf, p => Assert.False(p.HaNuovoNome));
        }

        [Fact]
        public async Task Dettaglio_NessunIntervento_Vuoto()
        {
            var dettaglio = Dettaglio();
            await dettaglio.CaricaAsync(null);

            Assert.False(dettaglio.HaVoce);
            Assert.Empty(dettaglio.Sottocartelle);
            Assert.False(dettaglio.HaEmail);
        }

        [Fact]
        public void Dettaglio_Etr1000If_HaLeScadenzeFrancesi()
        {
            var dettaglio = Dettaglio();
            _ = dettaglio.CaricaAsync(new PendingMaintenanceModel { TipoTreno = "ETR1000 I-F 63", Percorso = Path.Combine(Path.GetTempPath(), "PAT-inesistente-" + Guid.NewGuid()) });

            Assert.True(dettaglio.HaScadenzeFrancesi);
            Assert.True(dettaglio.HaPrefissoNdEmail);
        }

        [Theory]
        [InlineData(500, "500 byte")]
        [InlineData(2048, "2 KB")]
        [InlineData(5 * 1024 * 1024 + 300 * 1024, "5,3 MB")]
        public void Dimensione_ComeEsploraFile(long byteTotali, string attesa)
        {
            var cultura = System.Globalization.CultureInfo.CurrentCulture;
            System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("it-IT");
            try
            {
                Assert.Equal(attesa, DettaglioIntervento.Dimensione(byteTotali));
            }
            finally
            {
                System.Globalization.CultureInfo.CurrentCulture = cultura;
            }
        }
    }
}
