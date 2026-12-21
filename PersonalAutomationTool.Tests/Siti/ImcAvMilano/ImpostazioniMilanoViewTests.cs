using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.Profilo;
using PersonalAutomationTool.Sites.ImcAvMilano.Modules.Home;
using PersonalAutomationTool.Shell.Finestra;
using PersonalAutomationTool.Shell.Infrastruttura;
using PersonalAutomationTool.Sites.ImcAvMilano;
using PersonalAutomationTool.Tests.Shell;
using Xunit;

namespace PersonalAutomationTool.Tests.Siti.ImcAvMilano
{
    /// <summary>
    /// La sezione di IMC AV Milano in IMPOSTAZIONI: l'XAML si carica, i binding attraverso <c>Home</c> arrivano agli
    /// stessi comandi di prima, e il riquadro della cartella LOG &amp; DUMP è qui con i suoi tre pulsanti. La vista viene
    /// solo misurata, mai mostrata.
    /// </summary>
    public sealed class ImpostazioniMilanoViewTests : IDisposable
    {
        private readonly DirectoryInfo _radice = Directory.CreateTempSubdirectory("PatTests_impostazioniMilano_");

        public void Dispose()
        {
            try { _radice.Delete(recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        [Fact]
        public void RiquadroCartellaLogDump_ConISuoiPulsanti()
        {
            Esegui((vista, cornice) =>
            {
                var cartella = cornice.Home.CartellaLogDump;
                Assert.NotNull(cartella);

                // Il primo elemento legato alla cartella LOG & DUMP, scendendo dall'alto, è il riquadro esterno.
                var riquadro = ImpostazioniViewTests.Discendenti(vista).OfType<Border>().First(b => ReferenceEquals(b.DataContext, cartella));
                var pulsanti = ImpostazioniViewTests.Discendenti(riquadro).OfType<Button>()
                    .Where(b => ImpostazioniViewTests.Etichetta(b) is not null).ToList();
                Assert.Equal(["Sfoglia…", "Apri in Esplora file", "Applica e sposta…"], pulsanti.Select(ImpostazioniViewTests.Etichetta));

                // Senza un percorso da applicare il pulsante è disattivato, e deve anche sembrarlo.
                var applica = pulsanti.Single(b => ImpostazioniViewTests.Etichetta(b) == "Applica e sposta…");
                Assert.False(applica.IsEnabled);
                Assert.True(applica.Opacity < 1);
            });
        }

        [Fact]
        public void IComandiSonoQuelliDellaHome()
        {
            Esegui((vista, cornice) =>
            {
                var pulsanti = ImpostazioniViewTests.Discendenti(vista).OfType<Button>()
                    .Where(b => ImpostazioniViewTests.Etichetta(b) is not null).ToList();

                Assert.Same(cornice.Home.ImpostazioniReteCommand, pulsanti.Single(b => ImpostazioniViewTests.Etichetta(b) == "Modifica…").Command);
                Assert.Same(cornice.Home.VerificaPercorsiCommand, pulsanti.Single(b => ImpostazioniViewTests.Etichetta(b) == "Verifica percorsi").Command);

                // Profilo, reset e uscita sono della shell, non di Milano.
                Assert.DoesNotContain(pulsanti, b => ImpostazioniViewTests.Etichetta(b) is "Reset a fabbrica…" or "Esci definitivamente");
            });
        }

        private void Esegui(Action<ImpostazioniMilanoView, CorniceMilano> verifica)
        {
            AmbienteWpfTest.Esegui(() =>
            {
                var home = new HomeView();
                var bus = new EventBus(azione => azione());
                var profilo = new ProfiloUtenteCorrente(new ProfiloUtenteStore(Path.Combine(_radice.FullName, ProfiloUtenteStore.NomeFile)), bus);
                using var orologio = new OrologioCornice();
                var cornice = new CorniceMilano((HomeViewModel)home.DataContext, profilo, bus, () => false, new StatoPercorsiHitachi(), orologio);
                try
                {
                    var vista = new ImpostazioniMilanoView { DataContext = cornice };
                    vista.Measure(new Size(1100, 1400));
                    vista.Arrange(new Rect(0, 0, 1100, 1400));
                    vista.UpdateLayout();

                    verifica(vista, cornice);
                }
                finally
                {
                    cornice.Dispose();
                    home.Dispose();
                }
            });
        }
    }
}
