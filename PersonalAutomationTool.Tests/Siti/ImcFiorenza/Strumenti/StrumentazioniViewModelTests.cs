using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using PersonalAutomationTool.Shell.Infrastruttura;
using PersonalAutomationTool.Sites.ImcFiorenza;
using PersonalAutomationTool.Sites.ImcFiorenza.Condivisi;
using PersonalAutomationTool.Sites.ImcFiorenza.Dati;
using PersonalAutomationTool.Sites.ImcFiorenza.Pagine;
using PersonalAutomationTool.Sites.ImcFiorenza.Strumenti;
using Xunit;

namespace PersonalAutomationTool.Tests.Siti.ImcFiorenza.Strumenti
{
    /// <summary>Sviluppo › Strumentazioni e la scelta degli strumenti usati in un intervento.</summary>
    public sealed class StrumentazioniViewModelTests : IDisposable
    {
        private static readonly DateOnly Oggi = new(2026, 12, 23);

        private readonly DirectoryInfo _cartella = Directory.CreateTempSubdirectory("PatStrumentazioni_");
        private readonly ArchivioStrumenti _archivio;
        private readonly EventBus _bus = new(azione => azione());
        private readonly List<string> _cambiati = [];
        private readonly List<string> _anomalie = [];
        private string? _dove;
        private bool _conferma = true;

        public StrumentazioniViewModelTests()
        {
            var database = new DatabaseFiorenza(Path.Combine(_cartella.FullName, "imc_fiorenza"));
            database.Prepara();
            _archivio = new ArchivioStrumenti(database);
            _archivio.Salva([
                new Strumento(0, "Generatore di codici", "ABC003", new DateOnly(2027, 4, 8), string.Empty),
                new Strumento(0, "Generatore di codici", "ABC005", new DateOnly(2026, 11, 3), string.Empty),
                new Strumento(0, "Chiave dinamometrica", "24680135", new DateOnly(2027, 1, 10), string.Empty)]);
            _bus.Sottoscrivi<DatiFiorenzaModificati>(e => _cambiati.Add($"{e.Tabella} {e.DaSharePoint}"), Consegna.Immediata);
        }

        public void Dispose() => _cartella.Delete(recursive: true);

        private StrumentazioniViewModel Nuovo() => new(_archivio, new StatoDatiCondivisi(() => null, _ => true), _bus, (contesto, _) => _anomalie.Add(contesto),
            new DialoghiStrumenti(_ => _dove, () => _dove, _ => _conferma), () => Oggi);

        [Fact]
        public void Elenco_TaratureERicerca()
        {
            var vm = Nuovo();

            Assert.Equal("3 strumenti: 1 in regola, 1 in scadenza, 1 con la taratura scaduta", vm.Riepilogo);
            Assert.Equal([StatoTaratura.InScadenza, StatoTaratura.Valida, StatoTaratura.Scaduta], vm.Strumenti.Select(s => s.Stato));

            vm.Ricerca = "abc-OO5";
            Assert.Equal("ABC005", Assert.Single(vm.Strumenti).Seriale);
            vm.Ricerca = "CHIAVE";
            Assert.Equal("24680135", Assert.Single(vm.Strumenti).Seriale);
            vm.Ricerca = "niente";
            Assert.True(vm.Vuoto);
            Assert.Equal("Nessuno strumento corrisponde alla ricerca.", vm.TestoVuoto);
        }

        /// <summary>Con la scheda aperta arriva da SharePoint la taratura rifatta: salvando una nota non torna la scadenza vecchia.</summary>
        [Fact]
        public void Modifica_CambiaSoloCiòCheSiÈScritto()
        {
            var rifatta = new DateOnly(2028, 4, 8);
            var vm = Nuovo();
            vm.ModificaCommand.Execute(vm.Strumenti.Single(s => s.Seriale == "ABC003"));
            var aperto = _archivio.Leggi().Single(s => s.Seriale == "ABC003");
            _archivio.Salva(aperto with { Scadenza = rifatta });

            vm.Note = "in officina";
            vm.SalvaCommand.Execute(null);
            Assert.Equal(("Salvato.", false), (vm.Messaggio, vm.Errore));
            Assert.Equal(aperto with { Scadenza = rifatta, Note = "in officina" }, _archivio.Leggi().Single(s => s.Id == aperto.Id));

            // Una scadenza tolta apposta si toglie.
            vm.ModificaCommand.Execute(vm.Strumenti.Single(s => s.Seriale == "ABC003"));
            vm.Scadenza = "";
            vm.SalvaCommand.Execute(null);
            Assert.Contains("senza scadenza", vm.Messaggio);
            Assert.Null(_archivio.Leggi().Single(s => s.Id == aperto.Id).Scadenza);
        }

        [Fact]
        public void NuovoModificaElimina_OgniVoltaLoDiceAgliAltri()
        {
            var vm = Nuovo();

            vm.NuovoCommand.Execute(null);
            Assert.False(vm.Modificato);
            (vm.Nome, vm.Seriale, vm.Scadenza) = ("Tester", "9001", "31/02/2027");
            Assert.True(vm.Modificato);
            vm.SalvaCommand.Execute(null);
            Assert.True(vm.Errore);
            Assert.Contains("non è una data", vm.Messaggio, StringComparison.Ordinal);
            Assert.True(vm.InModifica); // ciò che si è scritto resta lì

            vm.Scadenza = "28/2/27";
            vm.SalvaCommand.Execute(null);
            Assert.False(vm.InModifica);
            Assert.Equal(["strumenti False"], _cambiati);

            vm.ModificaCommand.Execute(vm.Strumenti.Single(s => s.Seriale == "9001"));
            Assert.Equal("28/02/2027", vm.Scadenza);
            vm.Seriale = "abc005";
            vm.SalvaCommand.Execute(null);
            Assert.Contains("c'è già", vm.Messaggio, StringComparison.Ordinal);
            vm.AnnullaCommand.Execute(null);

            _conferma = false;
            vm.EliminaCommand.Execute(vm.Strumenti.Single(s => s.Seriale == "9001"));
            Assert.Equal(4, vm.Strumenti.Count);
            _conferma = true;
            vm.EliminaCommand.Execute(vm.Strumenti.Single(s => s.Seriale == "9001"));
            Assert.Equal(3, vm.Strumenti.Count);
            Assert.Empty(_anomalie);
        }

        /// <summary>Dai Report arrivano gli strumenti nuovi e le scadenze più recenti; ciò che c'è già resta com'è scritto.</summary>
        [Fact]
        public async Task CercaNeiReport_SiControllaPrimaDiRegistrare()
        {
            _dove = Path.Combine(_cartella.FullName, "report");
            Directory.CreateDirectory(_dove);
            File.WriteAllText(Path.Combine(_dove, "a.csv"),
                """
                Nome;Serial Number;Data di scadenza;Giorno;File
                Generatore;ABC 005;03/11/2027;10/11/2026;uno
                Generatore;ABC 005;03/11/2027;11/11/2026;due
                Generatore;ABC 003;08/04/2026;11/11/2025;tre
                Tester;9001;01/06/2027;11/11/2026;quattro
                """);
            var vm = Nuovo();

            await vm.CercaNeiReportAsync();

            Assert.False(vm.InCorso);
            Assert.Equal(["ABC003 False C'è già", "ABC005 True Scadenza aggiornata, era 03/11/2026", "9001 True Nuovo"], vm.Trovati.Select(t => $"{t.Elemento.Seriale} {t.Cambia} {t.Esito}"));
            Assert.True(vm.Trovati[2].HaAnomalie); // citato una volta sola
            Assert.Contains("9001", Assert.Single(_anomalie, a => a.Contains("una volta sola") && a.Contains("9001")), StringComparison.Ordinal);
            Assert.Equal(3, _archivio.Leggi().Count); // finora non è cambiato nulla

            vm.Trovati[2].Scelto = false;
            vm.RegistraCommand.Execute(null);

            Assert.False(vm.HaTrovati);
            Assert.Equal(3, _archivio.Leggi().Count);
            Assert.Equal(("Generatore di codici", "03/11/2027"), _archivio.Leggi().Where(s => s.Seriale == "ABC005").Select(s => (s.Nome, s.TestoScadenza)).Single());
        }

        [Fact]
        public void Esporta_UnFileCheLaSincronizzazioneAccetta()
        {
            _dove = Path.Combine(_cartella.FullName, "strumenti_fiorenza.db");
            var vm = Nuovo();

            vm.EsportaCommand.Execute(null);

            Assert.False(vm.Errore);
            Assert.Equal(["3"], DatabaseDiProva.Leggi(_dove, "SELECT COUNT(*) FROM strumenti"));
        }

        [Fact]
        public void Scelta_UnClicAggiunge_LAvvisoGuardaIlGiornoDellIntervento()
        {
            var scelta = new SceltaStrumentiViewModel(_archivio.Leggi, (contesto, _) => _anomalie.Add(contesto));
            int cambiata = 0;
            scelta.Cambiata += () => cambiata++;
            scelta.Mostra([], new DateOnly(2026, 11, 3));
            Assert.Equal(3, scelta.Disponibili.Count);
            Assert.False(scelta.HaAvviso);

            scelta.Ricerca = "005";
            scelta.AggiungiCommand.Execute(Assert.Single(scelta.Disponibili));
            Assert.Equal("Generatore di codici ABC005: valida il giorno dell'intervento, fino al 03/11/2026.", scelta.Avviso);
            Assert.False(scelta.HaScaduti);

            scelta.Mostra(scelta.Usati, new DateOnly(2026, 11, 4));
            Assert.True(scelta.HaScaduti);
            Assert.Equal("Generatore di codici ABC005: scaduta il 03/11/2026, prima dell'intervento.", scelta.Avviso);
            scelta.AggiungiCommand.Execute(scelta.Disponibili[0]);
            Assert.Equal(["ABC005", "24680135"], scelta.Usati.Select(s => s.Seriale));
            Assert.False(scelta.SuCommand.CanExecute(scelta.Scelti[0]));
            scelta.SuCommand.Execute(scelta.Scelti[1]);
            Assert.Equal(["24680135", "ABC005"], scelta.Usati.Select(s => s.Seriale));
            scelta.TogliCommand.Execute(scelta.Scelti[1]);

            Assert.False(scelta.HaAvviso);
            Assert.Equal(["ABC003"], scelta.Disponibili.Select(s => s.Seriale)); // tolto, uno scaduto non si ripropone
            scelta.Ricerca = "005";
            Assert.Equal((true, "Quelli che corrispondono alla ricerca avevano la taratura già scaduta il giorno dell'intervento."), (scelta.NessunoDisponibile, scelta.TestoNessuno));
            scelta.Ricerca = "niente";
            Assert.Equal("Nessun altro strumento corrisponde alla ricerca.", scelta.TestoNessuno);
            scelta.Ricerca = "";
            scelta.AggiungiCommand.Execute(scelta.Disponibili[0]);
            Assert.Equal("Gli altri avevano la taratura già scaduta il giorno dell'intervento.", scelta.TestoNessuno);
            scelta.Mostra(scelta.Usati, new DateOnly(2026, 11, 3)); // cambiato il giorno, quel giorno era ancora buono
            Assert.Equal("ABC005", Assert.Single(scelta.Disponibili).Seriale);
            Assert.Equal(5, cambiata);
        }

        /// <summary>Uno strumento tolto dal database dopo l'intervento resta fra quelli usati.</summary>
        [Fact]
        public void Scelta_LElencoCambia_GliUsatiRestano()
        {
            var scelta = new SceltaStrumentiViewModel(_archivio.Leggi, (_, _) => { });
            scelta.Mostra([], Oggi);
            scelta.AggiungiCommand.Execute(scelta.Disponibili[0]);

            foreach (var s in _archivio.Leggi()) _archivio.Elimina(s.Id);
            scelta.Rileggi();

            Assert.Equal("24680135", Assert.Single(scelta.Usati).Seriale);
            Assert.False(scelta.HaStrumenti);
            Assert.Contains("Sviluppo", scelta.TestoNessuno, StringComparison.Ordinal);
        }

        [Fact]
        public void Viste_SiCostruisconoCollegate()
        {
            AmbienteWpfTest.Esegui(() =>
            {
                var vm = Nuovo();
                var scheda = new StrumentazioniView { DataContext = vm };
                scheda.Measure(new Size(1100, 800));
                scheda.Arrange(new Rect(0, 0, 1100, 800));
                scheda.UpdateLayout();
                Assert.Equal(3, scheda.Elenco.Items.Count);
                Assert.Equal(Visibility.Collapsed, scheda.PannelloModifica.Visibility);
                Assert.Equal(vm.Riepilogo, scheda.TxtRiepilogo.Text);
                Assert.Empty(FermateAVuoto(scheda));

                var scelta = new SceltaStrumentiViewModel(_archivio.Leggi, (_, _) => { });
                scelta.Mostra([], new DateOnly(2026, 11, 3));
                scelta.AggiungiCommand.Execute(scelta.Disponibili.Single(s => s.Seriale == "ABC005"));
                scelta.Mostra(scelta.Usati, Oggi); // scelto quando era buono, poi il giorno è cambiato: resta, con l'avviso
                var riquadro = new SceltaStrumentiView { DataContext = scelta };
                riquadro.Measure(new Size(900, 600));
                riquadro.Arrange(new Rect(0, 0, 900, 600));
                riquadro.UpdateLayout();
                Assert.Equal((1, 2), (riquadro.ElencoScelti.Items.Count, riquadro.ElencoDisponibili.Items.Count));
                Assert.Equal(Visibility.Visible, riquadro.PannelloAvviso.Visibility);
                Assert.Empty(FermateAVuoto(riquadro));
            });
        }

        /// <summary>«Sposta su» premuto da tastiera si spegne quando lo strumento arriva in cima: il fuoco resta nell'elenco, e Tab non ricomincia dall'inizio della finestra.</summary>
        [Fact]
        public void Scelta_SpostataConLaTastiera_IlFuocoRestaNellElenco()
        {
            AmbienteWpfTest.Esegui(() =>
            {
                var scelta = new SceltaStrumentiViewModel(_archivio.Leggi, (_, _) => { });
                scelta.Mostra(_archivio.Leggi(), Oggi);
                var riquadro = new SceltaStrumentiView { DataContext = scelta };
                using var sorgente = new HwndSource(new HwndSourceParameters("prova") { WindowStyle = 0, Width = 900, Height = 600 }) { RootVisual = riquadro };
                riquadro.UpdateLayout();
                Assert.True(((UIElement)riquadro.ElencoScelti.ItemContainerGenerator.ContainerFromIndex(1)).MoveFocus(new TraversalRequest(FocusNavigationDirection.First)));
                Assert.Equal("Sposta su", AutomationProperties.GetName((DependencyObject)Keyboard.FocusedElement));
                scelta.SuCommand.Execute(scelta.Scelti[1]);
                Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle); // il pulsante si spegne da solo
                Assert.Same(riquadro.ElencoScelti, Keyboard.FocusedElement);
            });
        }

        /// <summary>Elenchi ed etichette su cui Tab si fermerebbe senza che ci sia niente da premere o da scrivere.</summary>
        private static IEnumerable<string> FermateAVuoto(DependencyObject radice)
        {
            for (int n = 0; n < VisualTreeHelper.GetChildrenCount(radice); n++)
            {
                var figlio = VisualTreeHelper.GetChild(radice, n);
                if (figlio is Control { Focusable: true, IsTabStop: true } c && (c.GetType() == typeof(ItemsControl) || c.GetType() == typeof(ContentControl))) yield return $"{c.GetType().Name} {c.Name}";
                foreach (string altra in FermateAVuoto(figlio)) yield return altra;
            }
        }
    }
}
