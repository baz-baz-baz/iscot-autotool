using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using PersonalAutomationTool.Modules.Home;
using Xunit;

namespace PersonalAutomationTool.Tests.Modules.Home
{
    /// <summary>
    /// Smoke test della HOME: l'XAML si carica e i binding si agganciano senza eccezioni (un binding
    /// a due vie su una proprietà di sola lettura emergerebbe solo a runtime), e il riquadro della
    /// cartella LOG &amp; DUMP è il primo elemento in alto a sinistra. La vista viene solo misurata,
    /// mai mostrata.
    /// </summary>
    public sealed class HomeViewLayoutTests
    {
        [Fact]
        public void RiquadroCartellaLogDump_PrimoInAltoASinistra()
        {
            AmbienteWpfTest.Esegui(() =>
            {
                var vista = new HomeView();
                try
                {
                    vista.Measure(new Size(1200, 700));
                    vista.Arrange(new Rect(0, 0, 1200, 700));
                    vista.UpdateLayout();

                    var viewModel = Assert.IsType<HomeViewModel>(vista.DataContext);
                    Assert.NotNull(viewModel.CartellaLogDump);

                    var primaRiga = Discendenti(vista).OfType<WrapPanel>().First();
                    var riquadro = Assert.IsType<Border>(primaRiga.Children[0]);
                    Assert.Same(viewModel.CartellaLogDump, riquadro.DataContext);
                    Assert.Equal(new Point(0, 0), riquadro.TranslatePoint(new Point(0, 0), primaRiga));

                    // Solo i pulsanti con un'etichetta: il template MaterialDesign della casella di
                    // testo contiene un proprio pulsante interno, senza testo.
                    var pulsanti = Discendenti(riquadro).OfType<Button>().Select(b => b.Content).OfType<string>().ToList();
                    Assert.Equal(["Sfoglia...", "Applica / Sposta", "Apri"], pulsanti);

                    // Senza un percorso da applicare il pulsante è disattivato, e deve anche sembrarlo.
                    var applica = Discendenti(riquadro).OfType<Button>().Single(b => Equals(b.Content, "Applica / Sposta"));
                    Assert.False(applica.IsEnabled);
                    Assert.True(applica.Opacity < 1);
                }
                finally
                {
                    vista.Dispose();
                }
            });
        }

        /// <summary>
        /// Regressione: la barra dei pulsanti di "Manutenzioni in sospeso" era una riga rigida, e su
        /// finestre strette gli ultimi pulsanti finivano tagliati fuori dal bordo. Ora va a capo; anche il
        /// riquadro LOG &amp; DUMP, largo 480, si restringe invece di essere tagliato.
        /// </summary>
        [Theory]
        [InlineData(1300)]
        [InlineData(900)]
        [InlineData(700)]
        [InlineData(560)]
        [InlineData(440)]
        public void NessunPulsanteORiquadroEsceDalBordo(int larghezza)
        {
            AmbienteWpfTest.Esegui(() =>
            {
                var vista = new HomeView();
                try
                {
                    vista.Measure(new Size(larghezza, 1200));
                    vista.Arrange(new Rect(0, 0, larghezza, 1200));
                    vista.UpdateLayout();

                    // Pulsanti con un'etichetta (esclusi quelli interni ai modelli dei controlli) e i riquadri in alto.
                    var pulsanti = Discendenti(vista).OfType<Button>().Where(b => b.Content is string).ToList();
                    var primaRiga = Discendenti(vista).OfType<WrapPanel>().First();
                    var elementi = pulsanti.Cast<FrameworkElement>().Concat(primaRiga.Children.OfType<FrameworkElement>()).ToList();
                    Assert.Contains(pulsanti, b => Equals(b.Content, "Annulla ultima rinomina"));

                    foreach (var elemento in elementi)
                    {
                        var basso = elemento.TranslatePoint(new Point(elemento.ActualWidth, elemento.ActualHeight), vista);
                        string nome = (elemento as Button)?.Content as string ?? elemento.GetType().Name;
                        Assert.True(elemento.ActualWidth > 0, $"{nome}: non visibile a {larghezza} px");
                        Assert.True(basso.X <= larghezza - 20 + 0.5, $"{nome}: esce dal bordo destro a {larghezza} px (fino a {basso.X:0})");
                    }

                    if (larghezza >= 1300)
                    {
                        // Con spazio sufficiente la barra resta su una riga sola, com'era.
                        var barra = pulsanti.Where(b => b.Content is "Aggiorna ticket" or "Zip" or "Elimina" or "Annulla ultima rinomina")
                            .Select(b => Math.Round(b.TranslatePoint(new Point(0, 0), vista).Y))
                            .Distinct()
                            .ToList();
                        Assert.Single(barra);
                    }
                }
                finally
                {
                    vista.Dispose();
                }
            });
        }

        private static System.Collections.Generic.IEnumerable<DependencyObject> Discendenti(DependencyObject radice)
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
