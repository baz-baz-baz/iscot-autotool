using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using PersonalAutomationTool.Modules.Home;
using Xunit;

namespace PersonalAutomationTool.Tests.Modules.Home
{
    /// <summary>
    /// Smoke test della schermata "Interventi in corso" (era HOME): l'XAML si carica e i binding si agganciano
    /// senza eccezioni (un binding a due vie su una proprietà di sola lettura emergerebbe solo a runtime). La
    /// vista viene solo misurata, mai mostrata. Il riquadro della cartella LOG &amp; DUMP, che era qui in alto a
    /// sinistra, ora sta in IMPOSTAZIONI: vedi <c>ImpostazioniViewLayoutTests</c>.
    /// </summary>
    public sealed class HomeViewLayoutTests
    {
        [Fact]
        public void TitoloInAltoESoloIlLavoroSugliInterventi()
        {
            AmbienteWpfTest.Esegui(() =>
            {
                var vista = new HomeView();
                try
                {
                    vista.Measure(new Size(1200, 700));
                    vista.Arrange(new Rect(0, 0, 1200, 700));
                    vista.UpdateLayout();

                    Assert.IsType<HomeViewModel>(vista.DataContext);
                    Assert.Equal("Interventi in corso", Discendenti(vista).OfType<TextBlock>().First().Text);

                    // Spostati in IMPOSTAZIONI: qui non devono più comparire.
                    var etichette = Discendenti(vista).OfType<Button>().Select(Etichetta).ToList();
                    Assert.DoesNotContain(etichette, e => e is not null && (e.Contains("Reset") || e.Contains("Percorsi") || e.Contains("Sfoglia")));

                    // Tutte le azioni sulla riga selezionata restano.
                    foreach (string azione in new[] { "Aggiorna ticket", "Aggiorna data", "Zip", "LOG e DUMP in rete", "Annulla ultima rinomina", "Elimina" })
                        Assert.Contains(azione, etichette);
                }
                finally
                {
                    vista.Dispose();
                }
            });
        }

        /// <summary>
        /// Regressione: la barra dei pulsanti di "Manutenzioni in sospeso" era una riga rigida, e su finestre
        /// strette gli ultimi pulsanti finivano tagliati fuori dal bordo. Ora va a capo. Con la barra laterale
        /// (236) e la larghezza minima della finestra (1000) la vista non scende sotto 764: 560 resta come margine
        /// per caratteri ingranditi o ridimensionamenti di Windows.
        /// </summary>
        [Theory]
        [InlineData(1300)]
        [InlineData(1000)]
        [InlineData(764)]
        [InlineData(560)]
        public void NessunPulsanteOGruppoEsceDalBordo(int larghezza)
        {
            AmbienteWpfTest.Esegui(() =>
            {
                var vista = new HomeView();
                try
                {
                    vista.Measure(new Size(larghezza, 1200));
                    vista.Arrange(new Rect(0, 0, larghezza, 1200));
                    vista.UpdateLayout();

                    // Pulsanti con un'etichetta (esclusi quelli interni ai modelli dei controlli) e i gruppi della barra.
                    var pulsanti = Discendenti(vista).OfType<Button>().Where(b => Etichetta(b) is not null).ToList();
                    var barra = Discendenti(vista).OfType<WrapPanel>().First();
                    var elementi = pulsanti.Cast<FrameworkElement>().Concat(barra.Children.OfType<FrameworkElement>()).ToList();
                    Assert.Contains(pulsanti, b => Etichetta(b) == "Annulla ultima rinomina");

                    foreach (var elemento in elementi)
                    {
                        var basso = elemento.TranslatePoint(new Point(elemento.ActualWidth, elemento.ActualHeight), vista);
                        string nome = (elemento as Button) is { } b ? Etichetta(b)! : elemento.GetType().Name;
                        Assert.True(elemento.ActualWidth > 0, $"{nome}: non visibile a {larghezza} px");
                        Assert.True(basso.X <= larghezza - 28 + 0.5, $"{nome}: esce dal bordo destro a {larghezza} px (fino a {basso.X:0})");
                    }

                    if (larghezza >= 1300)
                    {
                        // Con spazio sufficiente la barra resta su una riga sola. Il centro e non il bordo alto: il
                        // gruppo "Cambio ticket" ha le caselle di testo ed è un poco più alto degli altri.
                        var centri = pulsanti.Where(b => Etichetta(b) is "Aggiorna ticket" or "Zip" or "Elimina" or "Annulla ultima rinomina")
                            .ToDictionary(b => Etichetta(b)!, b => b.TranslatePoint(new Point(0, b.ActualHeight / 2), vista).Y);
                        Assert.True(centri.Values.Max() - centri.Values.Min() < 1,
                            string.Join(", ", centri.Select(c => $"{c.Key} a {c.Value:0.#}")));
                    }
                }
                finally
                {
                    vista.Dispose();
                }
            });
        }

        /// <summary>Testo di un pulsante: il contenuto stesso, o l'ultimo testo accanto all'icona.</summary>
        private static string? Etichetta(Button pulsante) => pulsante.Content switch
        {
            string testo => testo,
            Panel pannello => pannello.Children.OfType<TextBlock>().LastOrDefault()?.Text,
            TextBlock icona => icona.Text,
            _ => null
        };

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
