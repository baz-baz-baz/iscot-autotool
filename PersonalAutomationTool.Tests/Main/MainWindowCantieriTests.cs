using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using PersonalAutomationTool.Core.Cantieri;
using PersonalAutomationTool.Core.Eventi;
using PersonalAutomationTool.Core.Notifiche;
using PersonalAutomationTool.Modules.Fiorenza;
using PersonalAutomationTool.Modules.Home;
using PersonalAutomationTool.Modules.Impostazioni;
using PersonalAutomationTool.Modules.Verifiche;
using PersonalAutomationTool.Tests.Core;
using Xunit;

namespace PersonalAutomationTool.Tests.Main
{
    /// <summary>
    /// Cambio di cantiere a caldo nella finestra vera (DESIGN_CANTIERI.md §7.5, §7.9): avvio su Fiorenza con le sue sezioni e
    /// il suo titolo, clic su una notifica di Milano che porta prima su Milano, ritorno a Fiorenza dalla ComboBox con la
    /// pagina di Milano che lascia il posto a quella di Fiorenza. La finestra non viene mai mostrata.
    ///
    /// <para>
    /// Il gestore dei cantieri è quello dell'applicazione per tutta la prova (<see cref="CantiereManager.Corrente"/>), con
    /// un bus suo e nessun servizio: per questo la classe sta nella collezione che non gira in parallelo con le altre.
    /// </para>
    /// </summary>
    [Collection(CollezioneStatoGlobaleLogDump.Nome)]
    public sealed class MainWindowCantieriTests : IDisposable
    {
        private static readonly TimeSpan AttesaMassima = TimeSpan.FromSeconds(10);

        private readonly DirectoryInfo _radice = Directory.CreateTempSubdirectory("PatTests_finestraCantieri_");

        public void Dispose()
        {
            AmbienteWpfTest.Esegui(() => VerificheViewModel.Instance?.FermaMonitoraggio());
            CantiereManager.ImpostaCorrentePerTest(null);
            try { _radice.Delete(recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        private CantiereManager CreaGestore(SiteId iniziale)
        {
            var bus = new EventBus(azione => azione());
            var preferenze = new AppPrefsStore(Path.Combine(_radice.FullName, AppPrefsStore.NomeFile));
            if (iniziale != SiteId.Milano) preferenze.SalvaCantiereAttivo(iniziale);
            return new CantiereManager(preferenze, bus, definizione =>
                new ContestoCantiere(definizione, new PercorsiCantiere(_radice.FullName, definizione.Id), bus, _ => []));
        }

        private static async Task AttendiFinoA(Func<bool> condizione)
        {
            var cronometro = Stopwatch.StartNew();
            while (cronometro.Elapsed < AttesaMassima)
            {
                bool vero = false;
                AmbienteWpfTest.Esegui(() => vero = condizione());
                if (vero) return;
                await Task.Delay(25);
            }
            Assert.Fail("Condizione non raggiunta in tempo");
        }

        [Fact]
        public async Task CambioACaldo_SezioniTitoloEPagineDelCantiereAttivo()
        {
            var gestore = CreaGestore(SiteId.Fiorenza);
            CantiereManager.ImpostaCorrentePerTest(gestore);

            MainWindow? finestra = null;
            ShellViewModel? shell = null;
            AmbienteWpfTest.Esegui(() =>
            {
                finestra = new MainWindow();
                shell = (ShellViewModel)finestra.DataContext;
                SmaltisciCodaWpf();
            });

            try
            {
                // 1. Avvio su Fiorenza: le sue sezioni, il suo titolo, la sua Panoramica; nulla di Milano al lavoro.
                AmbienteWpfTest.Esegui(() =>
                {
                    var f = finestra!;
                    Assert.True(shell!.Cantiere.EFiorenza);
                    Assert.Equal("Personal Automation Tool — IMC Fiorenza", f.Title);
                    Assert.Same(CatalogoCantieri.Fiorenza, f.CmbCantiere.SelectedItem);
                    Assert.Equal(Visibility.Collapsed, f.SezioniMilano.Visibility);
                    Assert.Equal(Visibility.Visible, f.SezioniFiorenza.Visibility);
                    Assert.IsType<PanoramicaFiorenzaView>(f.MainContentControl.Content);
                    Assert.True(f.RbPanoramicaFiorenza.IsChecked);
                    Assert.Equal(SezioniShell.PanoramicaFiorenza, shell.SezioneCorrente);
                    Assert.False(ScorciatoiaNuovoIntervento(f).CanExecute(null));
                    Assert.True(VerificheViewModel.Instance!.Sospeso);
                    Assert.Empty(shell.Home.PendingItems);
                    Assert.DoesNotContain("LOG & DUMP", (string)f.TxtInBackground.ToolTip);
                });

                // 2. Clic su una notifica di Milano: prima il cambio, poi la pagina della notifica.
                var notifica = new CentroNotifiche().Aggiungi("Percorsi Hitachi da controllare", "1 avviso", IconeNotifica.Avviso,
                    TonoNotifica.Attenzione, new DestinazioneNotifica(SezioniShell.Impostazioni), cantiere: SiteId.Milano);
                Task apertura = Task.CompletedTask;
                AmbienteWpfTest.Esegui(() => apertura = finestra!.ApriDaNotificaAsync(notifica));
                await apertura.WaitAsync(AttesaMassima);

                AmbienteWpfTest.Esegui(() =>
                {
                    SmaltisciCodaWpf();
                    var f = finestra!;
                    Assert.True(shell!.Cantiere.EMilano);
                    Assert.Equal("Personal Automation Tool — IMC AV Milano", f.Title);
                    Assert.Equal(Visibility.Visible, f.SezioniMilano.Visibility);
                    Assert.Equal(Visibility.Collapsed, f.SezioniFiorenza.Visibility);
                    Assert.IsType<ImpostazioniView>(f.MainContentControl.Content);
                    Assert.True(ScorciatoiaNuovoIntervento(f).CanExecute(null));
                    Assert.Contains("LOG & DUMP", (string)f.TxtInBackground.ToolTip);

                    // Una pagina che esiste solo a Milano, per il passo successivo.
                    f.RbInterventi.IsChecked = true;
                    Assert.IsType<HomeView>(f.MainContentControl.Content);
                });
                Assert.Equal(SiteId.Milano, new AppPrefsStore(Path.Combine(_radice.FullName, AppPrefsStore.NomeFile)).LeggiCantiereAttivo().Id);

                // 3. Ritorno a Fiorenza dalla ComboBox: Interventi non esiste lì, si apre la sua Panoramica.
                AmbienteWpfTest.Esegui(() => finestra!.CmbCantiere.SelectedItem = CatalogoCantieri.Fiorenza);
                await AttendiFinoA(() => shell!.Cantiere.EFiorenza && !shell.Cantiere.CambioInCorso);

                AmbienteWpfTest.Esegui(() =>
                {
                    SmaltisciCodaWpf();
                    var f = finestra!;
                    Assert.IsType<PanoramicaFiorenzaView>(f.MainContentControl.Content);
                    Assert.True(f.RbPanoramicaFiorenza.IsChecked);
                    Assert.Same(CatalogoCantieri.Fiorenza, f.CmbCantiere.SelectedItem);
                    Assert.Equal("Personal Automation Tool — IMC Fiorenza", f.Title);
                    Assert.Equal("IMC Fiorenza · Tecnico SSB", shell!.Cantiere.Sottotitolo);
                });
            }
            finally
            {
                AmbienteWpfTest.Esegui(() => finestra?.Close());
            }
        }

        /// <summary>
        /// Lascia lavorare WPF prima delle verifiche: i binding di una finestra appena costruita (es. il titolo) si
        /// agganciano con priorità DataBind, dopo le chiamate dei test; nel programma accade prima che la finestra si mostri.
        /// </summary>
        private static void SmaltisciCodaWpf() =>
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);

        /// <summary>Il comando di Ctrl+N fra le scorciatoie della finestra.</summary>
        private static ICommand ScorciatoiaNuovoIntervento(Window finestra) =>
            finestra.InputBindings.OfType<KeyBinding>().Single(k => k.Key == Key.N && k.Modifiers == ModifierKeys.Control).Command;
    }
}
