using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using PersonalAutomationTool.Shell.Infrastruttura;
using PersonalAutomationTool.Sites.ImcFiorenza.Componenti;
using PersonalAutomationTool.Sites.ImcFiorenza.Condivisi;
using Xunit;

namespace PersonalAutomationTool.Tests.Siti.ImcFiorenza.Componenti
{
    /// <summary>Il database dei componenti: che cosa contiene, quando si rilegge, che cosa resta se manca e come se ne fa uno nuovo. Tutto in una cartella temporanea.</summary>
    public sealed class CataloghiComponentiTests : IDisposable
    {
        private readonly DirectoryInfo _radice = Directory.CreateTempSubdirectory("PatTests_cataloghi_");
        private readonly ConcurrentQueue<StatoCataloghi> _cambiati = new();
        private readonly ConcurrentQueue<string> _anomalie = new();
        private readonly EventBus _bus = new(azione => azione());

        public CataloghiComponentiTests() => _bus.Sottoscrivi<CataloghiCambiati>(e => _cambiati.Enqueue(e.Stato));

        public void Dispose()
        {
            try { _radice.Delete(recursive: true); } catch (IOException) { }
        }

        private string Cartella(string nome) => Directory.CreateDirectory(Path.Combine(_radice.FullName, nome)).FullName;
        private string SharePoint => Cartella("SharePoint");
        private string Condiviso => Path.Combine(SharePoint, "componenti_fiorenza.db");
        private string Locale => Path.Combine(Cartella("sito"), "cataloghi", "componenti_fiorenza.db");

        private CataloghiComponenti Crea()
        {
            var cataloghi = new CataloghiComponenti(Cartella("sito"), () => SharePoint, _bus, (contesto, _) => _anomalie.Enqueue(contesto));
            cataloghi.Carica();
            return cataloghi;
        }

        private static byte[] Database(string alfa, string beta) =>
            DatabaseComponenti.Crea([CataloghiDiProva.Crea(FamigliaTreni.Etr421522, (alfa, "A.1")), CataloghiDiProva.Crea(FamigliaTreni.Etr521, (beta, "B.1"))]);

        /// <summary>Un database scritto a mano, con ciò che il programma non scriverebbe.</summary>
        private static byte[] AMano(string ddl, params string[] righe) => DatabaseCondiviso.Crea(ddl, (connessione, transazione) =>
        {
            foreach (string riga in righe) DatabaseCondiviso.Esegui(connessione, transazione, $"INSERT INTO componenti (famiglia, nome, part_number) VALUES ({riga});");
        });

        private const string SenzaVincoli = "CREATE TABLE componenti (id INTEGER PRIMARY KEY, famiglia TEXT, nome TEXT, part_number TEXT);";

        private void Metti(byte[] contenuto, int ore = 0)
        {
            File.WriteAllBytes(Condiviso, contenuto);
            File.SetLastWriteTimeUtc(Condiviso, new DateTime(2026, 12, 25, 12, 0, 0, DateTimeKind.Utc).AddHours(ore));
        }

        private static string? Apparato(CataloghiComponenti cataloghi, FamigliaTreni famiglia) => cataloghi.Di(famiglia)?.Voci.Single().Nome;

        /// <summary>Tutto ciò che serve torna com'era: famiglie, ordine, spazi doppi, accenti, voci senza pezzo.</summary>
        [Fact]
        public void Database_AndataERitorno()
        {
            var primo = CataloghiDiProva.Crea(FamigliaTreni.Etr421522, ("NULLA RISCONTRATO", "###"), ("QUADRO  ÈLITE", "QE.100"), ("PIASTRA R", "2/77"), ("PIASTRA N", "2/77"));
            byte[] file = DatabaseComponenti.Crea([CataloghiDiProva.Etr521, primo]);
            var letti = DatabaseComponenti.Leggi(file, Cartella("lavoro"));

            Assert.Equal(primo.Voci, letti[FamigliaTreni.Etr421522].Voci);
            Assert.Equal(CataloghiDiProva.Etr521.Voci, letti[FamigliaTreni.Etr521].Voci);
            Assert.Equal(3, letti[FamigliaTreni.Etr421522].Apparati);
            Assert.Empty(Directory.GetFiles(Cartella("lavoro")));
        }

        [Fact]
        public void Database_Sbagliato_SiRifiutaPerIntero_EDicePerche()
        {
            string Motivo(byte[] file) => Assert.Throws<InvalidDataException>(() => DatabaseComponenti.Leggi(file, Cartella("lavoro"))).Message;
            const string Alfa = "'ETR_421_522', 'ALFA', 'A.1'", Beta = "'ETR_521', 'BETA', 'B.1'";

            Assert.Equal("BETA", DatabaseComponenti.Leggi(AMano(SenzaVincoli, Alfa, Beta), Cartella("lavoro"))[FamigliaTreni.Etr521].Voci.Single().Nome);
            Assert.Equal("manca il catalogo ETR 521", Motivo(AMano(SenzaVincoli, Alfa)));
            Assert.Equal("manca il catalogo ETR 521", Motivo(AMano(SenzaVincoli, Alfa, "'ETR_521', 'CABLAGGIO', '###'")));
            Assert.Contains("riga con id 3: «ETR500» non è una famiglia di treni", Motivo(AMano(SenzaVincoli, Alfa, Beta, "'ETR500', 'X', 'X.1'")));
            Assert.Contains("riga con id 3: manca il nome", Motivo(AMano(SenzaVincoli, Alfa, Beta, "'ETR_521', ' ', 'X.1'")));
            Assert.Contains("riga con id 3: «X» non ha part number", Motivo(AMano(SenzaVincoli, Alfa, Beta, "'ETR_521', 'X', NULL")));
            Assert.Contains("riga con id 3: «beta» è già nel catalogo ETR 521", Motivo(AMano(SenzaVincoli, Alfa, Beta, "'ETR_521', 'beta', 'B.2'")));
            Assert.Equal("la tabella «componenti» è vuota", Motivo(AMano(SenzaVincoli)));
            Assert.Equal("manca la tabella «componenti»", Motivo(AMano("CREATE TABLE altro (id INTEGER);")));
            Assert.Equal("nella tabella «componenti» manca la colonna «part_number»", Motivo(AMano("CREATE TABLE componenti (id INTEGER PRIMARY KEY, famiglia TEXT, nome TEXT);")));
            Assert.Equal("non è un database SQLite", Motivo(Encoding.UTF8.GetBytes(new string('x', 5000))));
            Assert.StartsWith("file incompleto", Motivo(Database("ALFA", "BETA")[..5000]));
        }

        [Fact]
        public async Task DaSharePoint_ConLaCopiaLocale()
        {
            Metti(Database("ALFA", "BETA"));
            var cataloghi = Crea();
            Assert.Equal((null, ProvenienzaCataloghi.Nessuna), (cataloghi.Di(FamigliaTreni.Etr521), cataloghi.Stato.Provenienza));

            await cataloghi.AggiornaAsync();
            Assert.Equal(("ALFA", "BETA"), (Apparato(cataloghi, FamigliaTreni.Etr421522), Apparato(cataloghi, FamigliaTreni.Etr521)));
            Assert.Equal((ProvenienzaCataloghi.SharePoint, null, 1), (cataloghi.Stato.Provenienza, cataloghi.Stato.Problema, _cambiati.Count));
            Assert.Equal(await File.ReadAllBytesAsync(Condiviso), await File.ReadAllBytesAsync(Locale));

            // Senza più il file, un altro avvio trova la copia locale, e dice che è quella.
            File.Delete(Condiviso);
            var dopo = Crea();
            Assert.Equal("ALFA", Apparato(dopo, FamigliaTreni.Etr421522));
            await dopo.AggiornaAsync();
            Assert.Equal(("ALFA", ProvenienzaCataloghi.CopiaLocale, cataloghi.Stato.ModificatoUtc), (Apparato(dopo, FamigliaTreni.Etr421522), dopo.Stato.Provenienza, dopo.Stato.ModificatoUtc));
            Assert.Equal("«componenti_fiorenza.db» non è nella cartella SharePoint", dopo.Stato.Problema);
            Assert.Empty(_anomalie);
        }

        /// <summary>I file Excel nella cartella condivisa, o altrove, non si guardano più.</summary>
        [Fact]
        public async Task SoloIlDatabase_MaiGliExcel()
        {
            File.WriteAllBytes(Path.Combine(SharePoint, "521.xls"), ScrittoreXls.Scrivi(ScrittoreXls.Export("ETR521CAB1TN_001", [("BETA", "B.1")])));
            var cataloghi = Crea();
            await cataloghi.AggiornaAsync(rileggi: true);
            Assert.Equal((ProvenienzaCataloghi.Nessuna, 0), (cataloghi.Stato.Provenienza, cataloghi.Stato.Cataloghi.Count));
        }

        [Fact]
        public async Task DatabaseAggiornato_SiRilegge_UgualeNo()
        {
            Metti(Database("ALFA", "BETA"));
            var cataloghi = Crea();
            await cataloghi.AggiornaAsync();
            var alfa = cataloghi.Di(FamigliaTreni.Etr421522);
            await cataloghi.AggiornaAsync();
            await cataloghi.AggiornaAsync(rileggi: true);
            Assert.Single(_cambiati);

            // Solo la data: l'impronta è la stessa, e i cataloghi sono gli stessi oggetti.
            File.SetLastWriteTimeUtc(Condiviso, new DateTime(2026, 12, 26, 9, 0, 0, DateTimeKind.Utc));
            await cataloghi.AggiornaAsync();
            Assert.Same(alfa, cataloghi.Di(FamigliaTreni.Etr421522));
            Assert.Equal((File.GetLastWriteTimeUtc(Condiviso), File.GetLastWriteTimeUtc(Condiviso)), (cataloghi.Stato.ModificatoUtc, File.GetLastWriteTimeUtc(Locale)));

            Metti(Database("ALFA", "GAMMA NUOVO"), ore: 48);
            await cataloghi.AggiornaAsync();
            Assert.Equal("GAMMA NUOVO", Apparato(cataloghi, FamigliaTreni.Etr521));
            Assert.Equal("GAMMA NUOVO", Apparato(Crea(), FamigliaTreni.Etr521));
        }

        /// <summary>Un database rovinato non toglie i cataloghi buoni, neanche quelli sul disco.</summary>
        [Fact]
        public async Task DatabaseNonValido_RestanoQuelliDiPrima()
        {
            Metti(Database("ALFA", "BETA"));
            var cataloghi = Crea();
            await cataloghi.AggiornaAsync();
            Metti(AMano(SenzaVincoli, "'ETR_521', 'ALTRO', 'X.1'"), ore: 1);
            await cataloghi.AggiornaAsync();
            await cataloghi.AggiornaAsync();
            await cataloghi.AggiornaAsync(rileggi: true);

            Assert.Equal(("BETA", ProvenienzaCataloghi.CopiaLocale), (Apparato(cataloghi, FamigliaTreni.Etr521), cataloghi.Stato.Provenienza));
            Assert.Equal("«componenti_fiorenza.db» su SharePoint non è valido: manca il catalogo ETR 421/522", cataloghi.Stato.Problema);
            Assert.Single(_anomalie); // si scrive nel log una volta sola
            Assert.Equal("BETA", Apparato(Crea(), FamigliaTreni.Etr521));

            Metti(Database("ALFA", "BETA"), ore: 2);
            await cataloghi.AggiornaAsync();
            Assert.Equal((ProvenienzaCataloghi.SharePoint, null), (cataloghi.Stato.Provenienza, cataloghi.Stato.Problema));
        }

        /// <summary>Un errore del disco di questo PC passa: il database è buono, e la volta dopo si rilegge anche se non è cambiato.</summary>
        [Fact]
        public async Task ErroreDelDisco_SiRiprova()
        {
            Metti(Database("ALFA", "BETA"));
            string cartella = Path.GetDirectoryName(Locale)!;
            await File.WriteAllTextAsync(cartella, "un file al posto della cartella");
            var cataloghi = Crea();
            await cataloghi.AggiornaAsync();
            Assert.Equal((null, true), (cataloghi.Di(FamigliaTreni.Etr521), cataloghi.Stato.Problema is not null));

            File.Delete(cartella);
            await cataloghi.AggiornaAsync();
            Assert.Equal(("BETA", null), (Apparato(cataloghi, FamigliaTreni.Etr521), cataloghi.Stato.Problema));
        }

        [Fact]
        public async Task CopiaLocaleRovinata_SiRiparteDaSharePoint()
        {
            Metti(Database("ALFA", "BETA"));
            await Crea().AggiornaAsync();
            await File.WriteAllTextAsync(Locale, "rovinato");
            var cataloghi = Crea();
            Assert.Equal((null, 1), (cataloghi.Di(FamigliaTreni.Etr521), _anomalie.Count));
            await cataloghi.AggiornaAsync();
            Assert.Equal("BETA", Apparato(cataloghi, FamigliaTreni.Etr521));
            Assert.Equal(await File.ReadAllBytesAsync(Condiviso), await File.ReadAllBytesAsync(Locale));
        }

        /// <summary>Il file condiviso si legge soltanto: anche mentre un altro programma lo tiene aperto, e senza cambiarlo.</summary>
        [Fact]
        public async Task Originale_LettoSenzaBloccarloNeCambiarlo()
        {
            byte[] prima = Database("ALFA", "BETA");
            Metti(prima);
            var data = File.GetLastWriteTimeUtc(Condiviso);
            using (new FileStream(Condiviso, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete))
            {
                var cataloghi = Crea();
                await cataloghi.AggiornaAsync();
                Assert.Equal("BETA", Apparato(cataloghi, FamigliaTreni.Etr521));
            }
            Assert.Equal(prima, await File.ReadAllBytesAsync(Condiviso));
            Assert.Equal((data, 1), (File.GetLastWriteTimeUtc(Condiviso), Directory.GetFiles(SharePoint).Length));
            using var esclusivo = new FileStream(Condiviso, FileMode.Open, FileAccess.ReadWrite, FileShare.None); // nessuno lo tiene più aperto
        }

        [Fact]
        public async Task PiuRichiesteInsieme_ELasciandoIlSito()
        {
            Metti(Database("ALFA", "BETA"));
            var cataloghi = Crea();
            await Task.WhenAll(Enumerable.Range(0, 20).Select(n => Task.Run(() => cataloghi.AggiornaAsync(rileggi: n % 3 == 0))));
            Assert.Equal((1, "BETA"), (_cambiati.Count, Apparato(cataloghi, FamigliaTreni.Etr521)));

            await cataloghi.FermaAsync();
            Metti(Database("ALFA", "DOPO"), ore: 1);
            await cataloghi.AggiornaAsync(rileggi: true); // non lancia, e non legge più nulla
            Assert.Equal("BETA", Apparato(cataloghi, FamigliaTreni.Etr521));
        }

        [Fact]
        public async Task Impostazioni_DiconoDaDoveVengono_ECheCosaNonVa()
        {
            var cataloghi = Crea();
            var vm = new CataloghiViewModel(cataloghi, new DialoghiCataloghi(() => null, _ => null));
            _bus.Sottoscrivi<CataloghiCambiati>(e => vm.Applica(e.Stato));
            Assert.Equal([new("Catalogo ETR 421/522", "non c'è ancora", false), new("Catalogo ETR 521", "non c'è ancora", false)], vm.Righe);
            Assert.Equal("Arrivano da «componenti_fiorenza.db», nella cartella SharePoint del cantiere", vm.Provenienza);

            Metti(Database("ALFA", "BETA"));
            await vm.RileggiAsync();
            Assert.Equal(new RigaCatalogo("Catalogo ETR 521", "1 apparati", true), vm.Righe[1]);
            Assert.Equal(("Dalla cartella SharePoint: «componenti_fiorenza.db» del 25/12/2026", false), (vm.Provenienza, vm.HaProblema));

            File.Delete(Condiviso);
            await vm.RileggiAsync();
            Assert.Equal(("Dalla copia su questo PC: «componenti_fiorenza.db» del 25/12/2026", true), (vm.Provenienza, vm.HaProblema));
        }

        /// <summary>«Crea da Excel»: conta il treno scritto nel file, non il nome; un treno di cui non si sceglie il file resta com'è.</summary>
        [Fact]
        public async Task CreaDaExcel_IlDatabaseDaMettereSuSharePoint()
        {
            string Excel(string nome, string treno, params (string, string)[] apparati)
            {
                string file = Path.Combine(Cartella("excel"), nome);
                File.WriteAllBytes(file, ScrittoreXls.Scrivi(ScrittoreXls.Export(treno, apparati), cifrato: true));
                return file;
            }
            string primo = Excel("qualunque nome.xls", "ETR521CAB1FNM_001", ("ALFA", "A.1"), ("SENZA CODICE", "")), secondo = Excel("521.xls", "ETR521CAB1TN_001", ("BETA", "B.1")),
                   nuovo = Excel("521 nuovo.xls", "ETR521CAB1TN_002", ("GAMMA", "G.1")), rovinato = Path.Combine(Cartella("excel"), "rovinato.xls"), uscita = Path.Combine(Cartella("uscita"), "componenti_fiorenza.db");
            await File.WriteAllTextAsync(rovinato, "x");

            string[]? scelti = null;
            string? dove = uscita, proposto = null;
            var cataloghi = Crea();
            var vm = new CataloghiViewModel(cataloghi, new DialoghiCataloghi(() => scelti, nome => { proposto = nome; return dove; }));
            async Task<string> Prova(params string[] file)
            {
                scelti = file;
                await vm.CreaAsync();
                Assert.False(vm.InCorso);
                return vm.Messaggio;
            }

            await vm.CreaAsync(); // annullato
            Assert.False(vm.HaMessaggio);
            Assert.Equal("Database non creato: manca il catalogo ETR 521: scegli anche «521.xls»", await Prova(primo));
            Assert.Equal("Database non creato: più di un file è del catalogo ETR 521: scegline uno", await Prova(primo, secondo, nuovo));
            Assert.StartsWith("Database non creato: «rovinato.xls»: ", await Prova(primo, rovinato));
            Assert.True(vm.Errore);
            Assert.Equal((null, 0), (proposto, Directory.GetFiles(Cartella("uscita")).Length));

            string messaggio = await Prova(secondo, primo);
            Assert.StartsWith($"Creato in {uscita}: ETR 421/522 1 apparati, ETR 521 1 apparati. Mettilo nella cartella condivisa con il nome «componenti_fiorenza.db»", messaggio);
            Assert.EndsWith("«SENZA CODICE» non ha PN: non si può scegliere", messaggio);
            Assert.Equal((false, "componenti_fiorenza.db"), (vm.Errore, proposto));
            byte[] creato = await File.ReadAllBytesAsync(uscita);
            Assert.DoesNotContain("MATRICOLA", Encoding.Latin1.GetString(creato)); // i numeri di serie degli Excel non passano

            Metti(creato);
            await vm.RileggiAsync();
            Assert.Equal(["NULLA RISCONTRATO", "CABLAGGIO", "ALFA"], cataloghi.Di(FamigliaTreni.Etr421522)!.Voci.Select(v => v.Nome));

            await Prova(nuovo); // solo il 521: il 421/522 resta quello in uso
            var letti = DatabaseComponenti.Leggi(await File.ReadAllBytesAsync(uscita), Cartella("lavoro"));
            Assert.Equal(("ALFA", "GAMMA"), (letti[FamigliaTreni.Etr421522].Voci[^1].Nome, letti[FamigliaTreni.Etr521].Voci[^1].Nome));

            dove = null; // annullato al momento di salvare
            Assert.Equal(string.Empty, await Prova(primo, secondo));
        }

        /// <summary>Il database vero del cantiere, se questo PC lo raggiunge: in sola lettura.</summary>
        [Fact]
        public async Task DatabaseVero_SeRaggiungibile_LettoInSolaLettura()
        {
            string cartella = new CartellaCondivisa(Cartella("sito"), (_, _) => { }).Risolvi();
            if (!File.Exists(Path.Combine(cartella, CartellaCondivisa.NomeComponenti))) return;
            var cataloghi = new CataloghiComponenti(Cartella("sito"), () => cartella, _bus, (contesto, _) => _anomalie.Enqueue(contesto));
            await cataloghi.AggiornaAsync();
            if (cataloghi.Stato.Problema?.Contains(EsitoLettura.Descrivi(MotivoNonLetto.SoloCloud), StringComparison.Ordinal) == true) return;
            Assert.Equal((ProvenienzaCataloghi.SharePoint, null), (cataloghi.Stato.Provenienza, cataloghi.Stato.Problema));
            Assert.All(Famiglie.Tutte, f => Assert.True(cataloghi.Di(f)!.Apparati > 20));
        }
    }
}
