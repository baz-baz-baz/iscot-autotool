using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using PersonalAutomationTool.Core.Cantieri;
using PersonalAutomationTool.Core.Eventi;
using PersonalAutomationTool.Core.Profilo;
using PersonalAutomationTool.Modules.DestinatariMail;
using PersonalAutomationTool.Modules.Fiorenza;
using PersonalAutomationTool.Modules.Home;
using PersonalAutomationTool.Modules.Impostazioni;
using PersonalAutomationTool.Modules.Sviluppo;
using Xunit;

namespace PersonalAutomationTool.Tests.Main
{
    /// <summary>
    /// La cornice con i cantieri (DESIGN_CANTIERI.md §7.5, §7.7, §7.10): il turno è quello del cantiere attivo, le voci di
    /// stato di Milano non leggono nulla con Fiorenza attiva, Impostazioni e Sviluppo mostrano solo ciò che è del cantiere
    /// attivo, e quali pagine esistono in quale cantiere.
    /// </summary>
    public sealed class CorniceCantieriTests : IDisposable
    {
        private static readonly TimeSpan AttesaMassima = TimeSpan.FromSeconds(10);

        private readonly string _cartella = Path.Combine(Path.GetTempPath(), $"PatTests_corniceCantieri_{Guid.NewGuid():N}");

        public void Dispose()
        {
            try { if (Directory.Exists(_cartella)) Directory.Delete(_cartella, true); } catch (IOException) { }
        }

        private CantiereManager CreaGestore(SiteId iniziale)
        {
            var bus = new EventBus(azione => azione());
            var preferenze = new AppPrefsStore(Path.Combine(_cartella, AppPrefsStore.NomeFile));
            if (iniziale != SiteId.Milano) preferenze.SalvaCantiereAttivo(iniziale);
            return new CantiereManager(preferenze, bus, definizione =>
                new ContestoCantiere(definizione, new PercorsiCantiere(_cartella, definizione.Id), bus, _ => []));
        }

        private ProfiloUtenteCorrente Profilo(EventBus bus) =>
            new(new ProfiloUtenteStore(Path.Combine(_cartella, ProfiloUtenteStore.NomeFile)), bus);

        [Theory]
        [InlineData(SezioniShell.Panoramica, true, false)]
        [InlineData(SezioniShell.NuovoIntervento, true, false)]
        [InlineData(SezioniShell.Interventi, true, false)]
        [InlineData(SezioniShell.Verifiche, true, false)]
        [InlineData(SezioniShell.PassaggioConsegne, true, false)]
        [InlineData(SezioniShell.PanoramicaFiorenza, false, true)]
        [InlineData(SezioniShell.Impostazioni, true, true)]
        [InlineData(SezioniShell.Sviluppo, true, true)]
        [InlineData("", false, false)]
        public void Sezioni_DiQualeCantiere(string sezione, bool milano, bool fiorenza)
        {
            Assert.Equal(milano, SezioniShell.DisponibileIn(sezione, SiteId.Milano));
            Assert.Equal(fiorenza, SezioniShell.DisponibileIn(sezione, SiteId.Fiorenza));
        }

        [Fact]
        public void Sezioni_PaginaDApertura()
        {
            Assert.Equal(SezioniShell.Panoramica, SezioniShell.Iniziale(SiteId.Milano));
            Assert.Equal(SezioniShell.PanoramicaFiorenza, SezioniShell.Iniziale(SiteId.Fiorenza));
        }

        /// <summary>
        /// Con Fiorenza attiva: turni di Fiorenza (anche "Fuori turno") e il file della rete di Milano mai letto. Al ritorno su
        /// Milano: turni di Milano e voce della rete riletta.
        /// </summary>
        [Fact]
        public async Task Turno_DelCantiereAttivo_EReteLettaSoloConMilano()
        {
            var gestore = CreaGestore(SiteId.Fiorenza);
            var ora = new DateTime(2026, 12, 18, 10, 0, 0);
            int letture = 0;
            HomeView? home = null;
            ShellViewModel? shell = null;
            AmbienteWpfTest.Esegui(() =>
            {
                home = new HomeView();
                var bus = new EventBus(azione => azione());
                shell = new ShellViewModel((HomeViewModel)home.DataContext, Profilo(bus), bus, () => { letture++; return true; },
                    cantieri: gestore, adesso: () => ora, avvisa: _ => { });
            });
            try
            {
                AmbienteWpfTest.Esegui(() =>
                {
                    Assert.Equal("1° Turno · 09:00–18:00", shell!.TurnoInCorso);
                    Assert.Equal(0, letture);
                    Assert.Equal(string.Empty, shell.TestoRete);

                    ora = new DateTime(2026, 12, 18, 19, 0, 0);
                    shell.Orologio.Aggiorna();
                    Assert.Equal("Fuori turno", shell.TurnoInCorso);

                    shell.ImpostaSezione(SezioniShell.Impostazioni, "Impostazioni");
                    Assert.Equal(0, letture);
                });

                Task<bool> cambio = Task.FromResult(false);
                AmbienteWpfTest.Esegui(() => cambio = shell!.Cantiere.CambiaAsync(SiteId.Milano));
                Assert.True(await cambio.WaitAsync(AttesaMassima));

                AmbienteWpfTest.Esegui(() =>
                {
                    Assert.Equal("2° Turno · 14:00–22:00", shell!.TurnoInCorso);
                    Assert.Equal(1, letture);
                    Assert.Equal("Rete configurata", shell.TestoRete);
                });
            }
            finally
            {
                AmbienteWpfTest.Esegui(() =>
                {
                    shell?.Dispose();
                    home?.Dispose();
                });
            }
        }

        [Fact]
        public void Impostazioni_QuelleDiMilanoSoloConMilanoAttivo()
        {
            var gestore = CreaGestore(SiteId.Fiorenza);
            AmbienteWpfTest.Esegui(() =>
            {
                var home = new HomeView();
                var bus = new EventBus(azione => azione());
                var conFiorenza = new ShellViewModel((HomeViewModel)home.DataContext, Profilo(bus), bus, () => false,
                    cantieri: gestore, avvisa: _ => { });
                var conMilano = new ShellViewModel((HomeViewModel)home.DataContext, Profilo(bus), bus, () => false);
                try
                {
                    var vistaFiorenza = Misura(new ImpostazioniView { DataContext = conFiorenza });
                    var vistaMilano = Misura(new ImpostazioniView { DataContext = conMilano });

                    Assert.Equal(Visibility.Collapsed, vistaFiorenza.ImpostazioniMilano.Visibility);
                    Assert.Equal(Visibility.Visible, vistaMilano.ImpostazioniMilano.Visibility);
                }
                finally
                {
                    conFiorenza.Dispose();
                    conMilano.Dispose();
                    home.Dispose();
                }
            });
        }

        /// <summary>Sviluppo: la linguetta Destinatari mail è del cantiere attivo; Fiorenza non vede quelli di Milano.</summary>
        [Fact]
        public void Sviluppo_DestinatariDelCantiereAttivo()
        {
            AmbienteWpfTest.Esegui(() =>
            {
                var stato = new SbloccoSviluppo();
                var vista = new SviluppoView { DataContext = stato };
                try
                {
                    Assert.True(stato.Sblocca("12345"));

                    vista.ImpostaCantiere(SiteId.Fiorenza);
                    Assert.IsType<DestinatariFiorenzaView>(vista.AreaSottomodulo.Content);

                    vista.ImpostaCantiere(SiteId.Milano);
                    Assert.IsType<DestinatariMailView>(vista.AreaSottomodulo.Content);
                }
                finally
                {
                    vista.Dispose();
                }
            });
        }

        private static T Misura<T>(T vista) where T : FrameworkElement
        {
            vista.Measure(new Size(1100, 1400));
            vista.Arrange(new Rect(0, 0, 1100, 1400));
            vista.UpdateLayout();
            return vista;
        }
    }
}
