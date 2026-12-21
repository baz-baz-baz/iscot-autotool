using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using PersonalAutomationTool.Sites.ImcFiorenza.Dati;
using PersonalAutomationTool.Sites.ImcFiorenza.Pagine;
using Xunit;
using static PersonalAutomationTool.Tests.Siti.ImcFiorenza.ReportDiProva;

namespace PersonalAutomationTool.Tests.Siti.ImcFiorenza
{
    /// <summary>Sviluppo › Database di IMC Fiorenza: import, filtri, verifica di un treno, errori detti a video, e la vista.</summary>
    public sealed class DatabaseFiorenzaViewTests : IDisposable
    {
        private readonly DirectoryInfo _cartella = Directory.CreateTempSubdirectory("PatTests_vistafiorenza_");
        private readonly DatabaseFiorenza _database;
        private readonly List<string> _anomalie = [];
        private string? _file;

        public DatabaseFiorenzaViewTests()
        {
            _database = new DatabaseFiorenza(_cartella.FullName);
            _database.Prepara();
        }

        public void Dispose()
        {
            try { _cartella.Delete(recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        private DatabaseFiorenzaViewModel Nuovo() => new(_database, () => _file, (titolo, _) => _anomalie.Add(titolo));

        private string FileDiProva() => SuFile(_cartella.FullName, "report.xlsx",
            ("01/02/2026", "ETR421", "Treno 15 Cab 1", Elo0202), ("02/02/2026", "ETR421", "Treno 15 Cab 2", Elo0202),
            ("03/02/2026", "ETR421", "Treno 42 Cab 1", Elo0202), ("04/02/2026", "ETR421", "Treno 42 Cab 2", "ELO 00.00.0009"),
            ("05/02/2026", "ETR521", "Treno 24 Cab 1", "STB 08.00.0015"), ("05/02/2026", "ETR521", "Treno 24 Cab 2", "STB 08.00.0015"),
            ("06/02/2026", "ETR621", "Treno 24 Cab 2", "ELO 00.00.0009"));

        [Fact]
        public async Task Importa_RiempieLaTabellaEAvvisa()
        {
            var vm = Nuovo();
            int cambiati = 0;
            vm.DatiCambiati += () => cambiati++;
            Assert.StartsWith("Nessun report importato", vm.UltimoImport);

            await vm.ImportaAsync(); // l'utente rinuncia a scegliere il file
            Assert.Null(vm.Messaggio);

            _file = FileDiProva();
            await vm.ImportaAsync();

            Assert.False(vm.InCorso);
            Assert.False(vm.MessaggioDiErrore);
            Assert.Equal("Import riuscito. Righe lette: 7; treni: 3 (nuovi: 3, con versione cambiata: 0); righe non usate: 1.", vm.Messaggio);
            Assert.Equal(1, cambiati);
            Assert.Equal([("ETR421", "15", "02.02", "—"), ("ETR421", "42", "02.02", "—"), ("ETR521", "24", "—", "08.00.0015")],
                vm.Righe.Select(r => (r.Flotta, r.Treno, r.Elo, r.StbRegional)));
            Assert.Equal("3 treni · 1 da verificare", vm.Conteggio);
            Assert.Contains("report.xlsx", vm.UltimoImport);
            Assert.DoesNotContain(_cartella.FullName, vm.UltimoImport);

            vm.MostraEscluse = true;
            Assert.Equal("1 riga del report non usata", vm.Conteggio);
        }

        [Fact]
        public async Task Filtri()
        {
            _file = FileDiProva();
            var vm = Nuovo();
            await vm.ImportaAsync();

            vm.FlottaScelta = "ETR521";
            Assert.Equal(["24"], vm.Righe.Select(r => r.Treno));
            vm.FlottaScelta = DatabaseFiorenzaViewModel.TutteLeFlotte;
            vm.SoloDaVerificare = true;
            Assert.Equal(["42"], vm.Righe.Select(r => r.Treno));
            vm.SoloDaVerificare = false;
            vm.TestoCercato = "etr421 15";
            Assert.Equal(["15"], vm.Righe.Select(r => r.Treno));
        }

        [Fact]
        public async Task VerificaDiUnTreno_ERitorno()
        {
            _file = FileDiProva();
            var vm = Nuovo();
            await vm.ImportaAsync();
            Assert.False(vm.VerificaCommand.CanExecute(null));

            vm.Selezionato = vm.Righe.Single(r => r.Treno == "42");
            Assert.Equal(["00.00.0005", "00.00.0008", "00.00.0009", "02.02"], vm.VersioniPossibili);
            Assert.Equal("02.02", vm.VersioneScelta);
            Assert.False(vm.AnnullaVerificaCommand.CanExecute(null));

            vm.VersioneScelta = "00.00.0009";
            vm.VerificaCommand.Execute(null);

            Assert.Equal("ETR421 42: 00.00.0009 confermato.", vm.Messaggio);
            Assert.Equal(("42", "00.00.0009", "Verificato"), (vm.Selezionato!.Treno, vm.Selezionato.Elo, vm.Selezionato.Stato));
            Assert.EndsWith(": 00.00.0009. L'import aveva scelto 02.02.", vm.DescrizioneVerifica);
            Assert.Equal("3 treni", vm.Conteggio);

            vm.AnnullaVerificaCommand.Execute(null);
            Assert.Equal(("02.02", "Da verificare"), (vm.Selezionato!.Elo, vm.Selezionato.Stato));
        }

        [Fact]
        public async Task ImportNonRiuscito_LoDiceENonPerdeNulla()
        {
            _file = FileDiProva();
            var vm = Nuovo();
            await vm.ImportaAsync();

            _file = Path.Combine(_cartella.FullName, "finto.xlsx");
            File.WriteAllText(_file, "non è Excel");
            await vm.ImportaAsync();

            Assert.True(vm.MessaggioDiErrore);
            Assert.EndsWith("Il database non è stato modificato.", vm.Messaggio);
            Assert.Empty(_anomalie); // un file sbagliato non è un'anomalia
            Assert.Equal(3, vm.Righe.Count);

            _file = Path.Combine(_cartella.FullName, "cartella che non c'è", "report.xlsx");
            await vm.ImportaAsync();
            Assert.StartsWith("Import non riuscito: ", vm.Messaggio);
            Assert.Single(_anomalie);
        }

        [Fact]
        public void Descrivi_ConRetrocessiEAssenti()
        {
            var esito = new EsitoImportazione("r.xlsx", 10, 2, 0, 1, 3, ["ETR421 42 (02.02 → 00.00.0009)"], ["ETR421 17"]);

            Assert.Equal("Import riuscito. Righe lette: 10; treni: 2 (nuovi: 0, con versione cambiata: 1); righe non usate: 3. " +
                         "Attenzione, versione più vecchia di prima: ETR421 42 (02.02 → 00.00.0009). Non compaiono nel file e restano com'erano: ETR421 17.",
                DatabaseFiorenzaViewModel.Descrivi(esito));
        }

        [Fact]
        public void Vista_TreniSelezioneERigheNonUsate()
        {
            new ArchivioSoftware(_database).Importa(FileDiProva());

            AmbienteWpfTest.Esegui(() =>
            {
                var vm = Nuovo();
                var sblocco = new SbloccoSviluppoFiorenza();
                var pagina = new SviluppoFiorenzaView { DataContext = sblocco };
                pagina.ImpostaDatabase(vm, null);
                Assert.True(sblocco.Sblocca("12345"));
                Disponi(pagina);

                var vista = pagina.Database;
                Assert.Equal(Visibility.Visible, vista.Visibility);
                Assert.Equal(3, vista.GrigliaTreni.Items.Count);
                Assert.Equal(Visibility.Collapsed, vista.PannelloTreno.Visibility);

                vista.GrigliaTreni.SelectedIndex = 1;
                Disponi(pagina);
                Assert.Equal("42", vm.Selezionato!.Treno);
                Assert.Equal(Visibility.Visible, vista.PannelloTreno.Visibility);
                Assert.Equal(Visibility.Visible, vista.TxtAvviso.Visibility);
                Assert.Equal("02.02", vista.CmbVersione.SelectedItem);

                vm.MostraEscluse = true;
                Disponi(pagina);
                Assert.Equal(Visibility.Collapsed, vista.GrigliaTreni.Visibility);
                Assert.Single(vista.GrigliaEscluse.Items);
                Assert.Equal(Visibility.Collapsed, vista.PannelloTreno.Visibility);
            });
        }

        [Fact]
        public void Vista_DatabaseNonDisponibile_DiceIlMotivo()
        {
            AmbienteWpfTest.Esegui(() =>
            {
                var pagina = new SviluppoFiorenzaView();
                pagina.ImpostaDatabase(null, "Il database non è disponibile: accesso negato.");

                Assert.Equal(Visibility.Collapsed, pagina.Database.Visibility);
                Assert.Equal(Visibility.Visible, pagina.PannelloDatabaseAssente.Visibility);
                Assert.Equal("Il database non è disponibile: accesso negato.", pagina.TxtDatabaseAssente.Text);
            });
        }

        private static void Disponi(FrameworkElement vista)
        {
            vista.Measure(new Size(1200, 800));
            vista.Arrange(new Rect(0, 0, 1200, 800));
            vista.UpdateLayout();
        }
    }
}
