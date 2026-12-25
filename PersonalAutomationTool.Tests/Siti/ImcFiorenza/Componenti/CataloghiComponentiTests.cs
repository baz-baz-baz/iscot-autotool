using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using PersonalAutomationTool.Shell.Infrastruttura;
using PersonalAutomationTool.Sites.ImcFiorenza.Componenti;
using Xunit;

namespace PersonalAutomationTool.Tests.Siti.ImcFiorenza.Componenti
{
    /// <summary>Da dove vengono i cataloghi, quando si rileggono e che cosa resta se i file mancano. Tutto in una cartella temporanea.</summary>
    public sealed class CataloghiComponentiTests : IDisposable
    {
        private readonly DirectoryInfo _radice = Directory.CreateTempSubdirectory("PatTests_cataloghi_");
        private readonly ConcurrentQueue<StatoCatalogo> _cambiati = new();
        private readonly ConcurrentQueue<string> _anomalie = new();
        private readonly EventBus _bus = new(azione => azione());

        public CataloghiComponentiTests() => _bus.Sottoscrivi<CatalogoCambiato>(e => _cambiati.Enqueue(e.Stato));

        public void Dispose()
        {
            try { _radice.Delete(recursive: true); } catch (IOException) { }
        }

        private string Cartella(string nome) => Directory.CreateDirectory(Path.Combine(_radice.FullName, nome)).FullName;
        private string SharePoint => Cartella("SharePoint");
        private string Download => Cartella("Download");

        private CataloghiComponenti Crea()
        {
            var cataloghi = new CataloghiComponenti(Cartella("sito"), () => SharePoint, () => Download, _bus, (contesto, _) => _anomalie.Enqueue(contesto));
            cataloghi.Carica();
            return cataloghi;
        }

        private static string Metti(string cartella, string nome, string treno, string apparato, string pn = "P.1")
        {
            string file = Path.Combine(cartella, nome);
            File.WriteAllBytes(file, ScrittoreXls.Scrivi(ScrittoreXls.Export(treno, [(apparato, pn)]), cifrato: true));
            return file;
        }

        private static string Metti522(string cartella, string apparato, string nome = "421 - 522.xls") => Metti(cartella, nome, "ETR521CAB1FNM_001", apparato);
        private static string Metti521(string cartella, string apparato, string nome = "521.xls") => Metti(cartella, nome, "ETR521CAB1TN_001", apparato);

        private static string? Apparato(CataloghiComponenti cataloghi, FamigliaTreni famiglia) => cataloghi.Di(famiglia)?.Voci.Single(v => !v.Speciale).Nome;

        [Fact]
        public async Task OgniFamiglia_IlSuoFile_ELaSuaCopiaLocale()
        {
            Metti522(Download, "ALFA");
            Metti521(Download, "BETA");
            var cataloghi = Crea();
            Assert.Null(cataloghi.Di(FamigliaTreni.Etr521));

            await cataloghi.AggiornaAsync();
            Assert.Equal(("ALFA", "BETA"), (Apparato(cataloghi, FamigliaTreni.Etr421522), Apparato(cataloghi, FamigliaTreni.Etr521)));
            Assert.Equal((2, ProvenienzaCatalogo.Download), (_cambiati.Count, cataloghi.Stato(FamigliaTreni.Etr521).Provenienza));

            string locale = Path.Combine(Cartella("sito"), "cataloghi");
            Assert.Equal(["catalogo_etr_421_522.json", "catalogo_etr_521.json"], Directory.GetFiles(locale).Select(Path.GetFileName).Order());
            string testo = await File.ReadAllTextAsync(Path.Combine(locale, "catalogo_etr_521.json"));
            Assert.Contains("\"trainGroup\": \"ETR_521\"", testo);
            Assert.Contains("\"searchKey\": \"beta p.1\"", testo);
            Assert.DoesNotContain("MATRICOLA", testo);
            Assert.DoesNotContain("ALFA", testo);

            // Senza più i file, un altro avvio trova la copia locale, e dice che è quella.
            Directory.Delete(Download, recursive: true);
            var dopo = Crea();
            Assert.Equal("ALFA", Apparato(dopo, FamigliaTreni.Etr421522));
            await dopo.AggiornaAsync();
            Assert.Equal(("ALFA", ProvenienzaCatalogo.CopiaLocale), (Apparato(dopo, FamigliaTreni.Etr421522), dopo.Stato(FamigliaTreni.Etr421522).Provenienza));
            Assert.Empty(_anomalie);
        }

        [Fact]
        public async Task SharePoint_PrimaDiDownload_IlPiuRecente()
        {
            Metti521(Download, "DOWNLOAD");
            string vecchio = Metti521(SharePoint, "VECCHIO"), nuovo = Metti521(SharePoint, "NUOVO", "521 (1).xls");
            File.SetLastWriteTimeUtc(vecchio, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));
            Metti521(SharePoint, "ESTRANEO", "copia di 521 vecchia.xls");
            var cataloghi = Crea();
            await cataloghi.AggiornaAsync();
            Assert.Equal(("NUOVO", ProvenienzaCatalogo.SharePoint), (Apparato(cataloghi, FamigliaTreni.Etr521), cataloghi.Stato(FamigliaTreni.Etr521).Provenienza));

            File.Delete(vecchio);
            File.Delete(nuovo);
            await cataloghi.AggiornaAsync();
            Assert.Equal("DOWNLOAD", Apparato(cataloghi, FamigliaTreni.Etr521));
        }

        [Fact]
        public async Task FileAggiornato_AggiornaSoloIlSuoCatalogo()
        {
            Metti522(SharePoint, "ALFA");
            string file = Metti521(SharePoint, "BETA");
            var cataloghi = Crea();
            await cataloghi.AggiornaAsync();
            var (alfa, beta) = (cataloghi.Di(FamigliaTreni.Etr421522), cataloghi.Di(FamigliaTreni.Etr521));

            // Solo la data: l'impronta è la stessa, e il catalogo non cambia.
            File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddHours(1));
            await cataloghi.AggiornaAsync();
            await cataloghi.AggiornaAsync(rileggi: true);
            Assert.Same(beta, cataloghi.Di(FamigliaTreni.Etr521));

            Metti521(SharePoint, "GAMMA NUOVO");
            File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddHours(2));
            await cataloghi.AggiornaAsync();
            Assert.Equal("GAMMA NUOVO", Apparato(cataloghi, FamigliaTreni.Etr521));
            Assert.Same(alfa, cataloghi.Di(FamigliaTreni.Etr421522));
            Assert.Equal(3, _cambiati.Count);
        }

        /// <summary>Il file di un treno con il nome dell'altro: non si usa, si dice, e l'altro catalogo non se ne accorge.</summary>
        [Fact]
        public async Task FileScambiati_SiRifiutano()
        {
            Metti521(SharePoint, "BETA", "421 - 522.xls");
            Metti521(SharePoint, "BETA");
            var cataloghi = Crea();
            await cataloghi.AggiornaAsync();
            Assert.Null(cataloghi.Di(FamigliaTreni.Etr421522));
            Assert.Contains("il file è di un ETR 521", cataloghi.Stato(FamigliaTreni.Etr421522).Problema);
            Assert.Equal(("BETA", null), (Apparato(cataloghi, FamigliaTreni.Etr521), cataloghi.Stato(FamigliaTreni.Etr521).Problema));

            await cataloghi.AggiornaAsync();
            Assert.Single(_anomalie); // si scrive nel log una volta sola

            Metti522(Download, "ALFA"); // quello buono vince, ma il problema resta scritto
            await cataloghi.AggiornaAsync();
            Assert.Equal("ALFA", Apparato(cataloghi, FamigliaTreni.Etr421522));
            Assert.NotNull(cataloghi.Stato(FamigliaTreni.Etr421522).Problema);
        }

        [Fact]
        public async Task SceltoAMano_VinceEResta()
        {
            Metti521(SharePoint, "BETA");
            string mio = Metti521(Cartella("altrove"), "MIO", "qualunque nome.xls"), sbagliato = Metti522(Cartella("altrove"), "ALFA");
            var cataloghi = Crea();
            await cataloghi.AggiornaAsync();

            Assert.Contains("il file è di un ETR 421/522", await cataloghi.ScegliAsync(FamigliaTreni.Etr521, sbagliato));
            Assert.Equal("il file non c'è", await cataloghi.ScegliAsync(FamigliaTreni.Etr521, mio + "x"));
            Assert.Equal(("BETA", null), (Apparato(cataloghi, FamigliaTreni.Etr521), cataloghi.Stato(FamigliaTreni.Etr521).Scelto));

            Assert.Null(await cataloghi.ScegliAsync(FamigliaTreni.Etr521, mio));
            var dopo = Crea();
            await dopo.AggiornaAsync();
            Assert.Equal(("MIO", ProvenienzaCatalogo.SceltoAMano, mio), (Apparato(dopo, FamigliaTreni.Etr521), dopo.Stato(FamigliaTreni.Etr521).Provenienza, dopo.Stato(FamigliaTreni.Etr521).Scelto));

            await dopo.TogliSceltaAsync(FamigliaTreni.Etr521);
            Assert.Equal(("BETA", null), (Apparato(dopo, FamigliaTreni.Etr521), dopo.Stato(FamigliaTreni.Etr521).Scelto));
        }

        /// <summary>Gli originali si leggono soltanto: anche mentre Excel li tiene aperti, e senza cambiarli.</summary>
        [Fact]
        public async Task Originali_LettiSenzaBloccarliNeCambiarli()
        {
            string file = Metti521(SharePoint, "BETA");
            byte[] prima = await File.ReadAllBytesAsync(file);
            var data = File.GetLastWriteTimeUtc(file);
            using (new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete))
            {
                var cataloghi = Crea();
                await cataloghi.AggiornaAsync();
                Assert.Equal("BETA", Apparato(cataloghi, FamigliaTreni.Etr521));
            }
            Assert.Equal(prima, await File.ReadAllBytesAsync(file));
            Assert.Equal((data, 1), (File.GetLastWriteTimeUtc(file), Directory.GetFiles(SharePoint).Length));
            using var esclusivo = new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None); // nessuno lo tiene più aperto
        }

        /// <summary>Una copia locale con dentro voci dell'altro treno, o rovinata, non si usa.</summary>
        [Fact]
        public async Task CopiaLocale_DellAltroTreno_NonSiUsa()
        {
            Metti522(SharePoint, "ALFA");
            Metti521(SharePoint, "BETA");
            await Crea().AggiornaAsync();
            var archivio = new ArchivioCataloghi(Cartella("sito"), (contesto, _) => _anomalie.Enqueue(contesto));

            File.Copy(archivio.File(FamigliaTreni.Etr521), archivio.File(FamigliaTreni.Etr421522), overwrite: true);
            Assert.Null(archivio.Carica(FamigliaTreni.Etr421522));
            Assert.Contains("voci di un altro treno", Assert.Single(_anomalie));
            await File.WriteAllTextAsync(archivio.File(FamigliaTreni.Etr521), "{ rovinato");
            Assert.Null(archivio.Carica(FamigliaTreni.Etr521));
        }

        /// <summary>Una copia locale ricavata con le regole di prima non si usa: il catalogo si rifà dal file, anche se il file è lo stesso.</summary>
        [Fact]
        public async Task CopiaLocale_DiUnaVersionePrecedente_SiRifa()
        {
            Metti521(SharePoint, "BETA");
            await Crea().AggiornaAsync();
            string locale = new ArchivioCataloghi(Cartella("sito"), (_, _) => { }).File(FamigliaTreni.Etr521), testo = await File.ReadAllTextAsync(locale);
            await File.WriteAllTextAsync(locale, testo.Replace($"\"versione\": {EstrattoreCatalogo.Versione}", "\"versione\": 1").Replace("P.1", "P.VECCHIO"));

            var cataloghi = Crea();
            Assert.Null(cataloghi.Di(FamigliaTreni.Etr521));
            await cataloghi.AggiornaAsync();
            Assert.Equal("P.1", cataloghi.Di(FamigliaTreni.Etr521)!.PerNome("BETA")!.Pn);
            Assert.Equal(testo.Split("\"voci\"")[1], (await File.ReadAllTextAsync(locale)).Split("\"voci\"")[1]);
        }

        [Fact]
        public async Task PiuRichiesteInsieme_ELasciandoIlSito()
        {
            Metti522(SharePoint, "ALFA");
            Metti521(SharePoint, "BETA");
            var cataloghi = Crea();
            await Task.WhenAll(Enumerable.Range(0, 20).Select(n => Task.Run(() => cataloghi.AggiornaAsync(rileggi: n % 3 == 0))));
            Assert.Equal((2, "BETA"), (_cambiati.Count, Apparato(cataloghi, FamigliaTreni.Etr521)));

            await cataloghi.FermaAsync();
            Metti521(SharePoint, "DOPO");
            await cataloghi.AggiornaAsync(rileggi: true); // non lancia, e non legge più nulla
            Assert.Equal("BETA", Apparato(cataloghi, FamigliaTreni.Etr521));
        }

        [Theory]
        [InlineData("421 - 522.xls", true, false)]
        [InlineData("421-522 (2).XLS", true, false)]
        [InlineData("ETR 521.xls", false, true)]
        [InlineData("521.xls", false, true)]
        [InlineData("521.xlsx", false, false)]
        [InlineData("522.xls", false, false)]
        [InlineData("~$521.xls", false, false)]
        public void Nomi_DeiFile(string nome, bool etr421522, bool etr521) =>
            Assert.Equal((etr421522, etr521), (CataloghiComponenti.Nomi(FamigliaTreni.Etr421522).IsMatch(nome), CataloghiComponenti.Nomi(FamigliaTreni.Etr521).IsMatch(nome)));

        [Fact]
        public async Task Impostazioni_DiconoDaDoveViene_ECheCosaNonVa()
        {
            string buono = Metti521(Cartella("altrove"), "BETA", "scelto.xls"), sbagliato = Metti522(Cartella("altrove"), "ALFA");
            string? scelto = null;
            var cataloghi = Crea();
            var vm = new CataloghiViewModel(cataloghi, _ => scelto);
            _bus.Sottoscrivi<CatalogoCambiato>(e => vm.Applica(e.Stato));
            var riga = vm.Famiglie[1];
            Assert.Equal(("Catalogo ETR 521", "Non c'è ancora", false), (riga.Titolo, riga.Contenuto, riga.HaCatalogo));
            Assert.Contains("«521.xls»", riga.Provenienza);

            await riga.ScegliAsync(); // annullato
            Assert.False(riga.HaProblema);
            scelto = sbagliato;
            await riga.ScegliAsync();
            Assert.StartsWith("File non usato: «421 - 522.xls» non è adatto al catalogo ETR 521", riga.Problema);

            scelto = buono;
            await riga.ScegliAsync();
            Assert.Equal(("1 apparati", false, true), (riga.Contenuto, riga.HaProblema, riga.Scelto));
            Assert.Contains("«scelto.xls»", riga.Provenienza);
            Assert.EndsWith("scelto a mano", riga.Provenienza);

            await riga.CercaDaSeAsync();
            Assert.False(riga.Scelto);
            Assert.Contains("copia salvata su questo PC", riga.Provenienza); // il file scelto non è in una cartella in cui si cerca
            Metti522(SharePoint, "ALFA");
            await vm.RileggiAsync();
            Assert.EndsWith("dalla cartella SharePoint", vm.Famiglie[0].Provenienza);
        }
    }
}
