using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using PersonalAutomationTool.Core.Eventi;
using PersonalAutomationTool.Core.Profilo;
using PersonalAutomationTool.Modules.Home;
using PersonalAutomationTool.Modules.Impostazioni;
using Xunit;

namespace PersonalAutomationTool.Tests.Modules.Impostazioni
{
    /// <summary>
    /// Smoke test di IMPOSTAZIONI (redesign UI): l'XAML si carica, i binding attraverso <c>Shell.Home</c> arrivano
    /// agli stessi comandi di prima, e il riquadro della cartella LOG &amp; DUMP — che stava in alto a sinistra
    /// nella HOME — è qui, con i suoi tre pulsanti. La vista viene solo misurata, mai mostrata.
    /// </summary>
    public sealed class ImpostazioniViewLayoutTests : IDisposable
    {
        private readonly DirectoryInfo _radice = Directory.CreateTempSubdirectory("Impostazioni_");

        public void Dispose()
        {
            try { _radice.Delete(recursive: true); } catch { }
        }

        [Fact]
        public void RiquadroCartellaLogDump_ConISuoiPulsanti()
        {
            Esegui((vista, shell) =>
            {
                var cartella = shell.Home.CartellaLogDump;
                Assert.NotNull(cartella);

                // Il primo elemento legato alla cartella LOG & DUMP, scendendo dall'alto, è il riquadro esterno.
                var riquadro = Discendenti(vista).OfType<Border>().First(b => ReferenceEquals(b.DataContext, cartella));
                var pulsanti = Discendenti(riquadro).OfType<Button>().Where(b => Etichetta(b) is not null).ToList();
                Assert.Equal(["Sfoglia…", "Apri in Esplora file", "Applica e sposta…"], pulsanti.Select(Etichetta));

                // Senza un percorso da applicare il pulsante è disattivato, e deve anche sembrarlo.
                var applica = pulsanti.Single(b => Etichetta(b) == "Applica e sposta…");
                Assert.False(applica.IsEnabled);
                Assert.True(applica.Opacity < 1);
            });
        }

        [Fact]
        public void IComandiSonoGliStessiDellaHomeEDellaCornice()
        {
            Esegui((vista, shell) =>
            {
                var pulsanti = Discendenti(vista).OfType<Button>().Where(b => Etichetta(b) is not null).ToList();
                Button Pulsante(string etichetta) => pulsanti.First(b => Etichetta(b) == etichetta);

                Assert.Same(shell.ApriProfiloCommand, pulsanti.Where(b => Etichetta(b) == "Modifica…").ElementAt(0).Command);
                Assert.Same(shell.Home.ImpostazioniReteCommand, pulsanti.Where(b => Etichetta(b) == "Modifica…").ElementAt(1).Command);
                Assert.Same(shell.Home.VerificaPercorsiCommand, Pulsante("Verifica percorsi").Command);
                Assert.Same(shell.Home.ResetFabbricaCommand, Pulsante("Reset a fabbrica…").Command);
                Assert.Contains(pulsanti, b => Etichetta(b) == "Esci definitivamente");
            });
        }

        private void Esegui(Action<ImpostazioniView, ShellViewModel> verifica)
        {
            AmbienteWpfTest.Esegui(() =>
            {
                var home = new HomeView();
                var bus = new EventBus(azione => azione());
                var profilo = new ProfiloUtenteCorrente(new ProfiloUtenteStore(Path.Combine(_radice.FullName, ProfiloUtenteStore.NomeFile)), bus);
                var shell = new ShellViewModel((HomeViewModel)home.DataContext, profilo, bus, () => false);
                try
                {
                    var vista = new ImpostazioniView { DataContext = shell };
                    vista.Measure(new Size(1100, 1400));
                    vista.Arrange(new Rect(0, 0, 1100, 1400));
                    vista.UpdateLayout();

                    verifica(vista, shell);
                }
                finally
                {
                    shell.Dispose();
                    home.Dispose();
                }
            });
        }

        /// <summary>Testo di un pulsante: il contenuto stesso, o l'ultimo testo accanto all'icona.</summary>
        private static string? Etichetta(Button pulsante) => pulsante.Content switch
        {
            string testo => testo,
            Panel pannello => pannello.Children.OfType<TextBlock>().LastOrDefault()?.Text,
            _ => null
        };

        private static IEnumerable<DependencyObject> Discendenti(DependencyObject radice)
        {
            int figli = VisualTreeHelper.GetChildrenCount(radice);
            for (int i = 0; i < figli; i++)
            {
                var figlio = VisualTreeHelper.GetChild(radice, i);
                yield return figlio;
                foreach (var discendente in Discendenti(figlio))
                    yield return discendente;
            }
        }
    }
}
