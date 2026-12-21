using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using PersonalAutomationTool.Sites.ImcAvMilano.Modules.Home;
using Xunit;

namespace PersonalAutomationTool.Tests.Modules.Home
{
    /// <summary>
    /// Smoke test della pagina Interventi a pannello unico (§6.1-septuagies-quater di PROJECT_MEMORY.md): l'XAML si
    /// carica e i binding si agganciano senza eccezioni (un binding a due vie su una proprietà di sola lettura emergerebbe
    /// solo a runtime). La vista viene solo misurata, mai mostrata. Il riquadro della cartella LOG &amp; DUMP, "Verifica
    /// percorsi" e "Reset a fabbrica" stanno in IMPOSTAZIONI: vedi <c>ImpostazioniViewLayoutTests</c>.
    /// </summary>
    public sealed class HomeViewLayoutTests
    {
        [Fact]
        public void TitoloAzioniESchedeDelDettaglio()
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
                    Assert.Contains(Discendenti(vista).OfType<TextBlock>(), t => t.Text == "Interventi" && t.FontSize >= 20);

                    var etichette = Discendenti(vista).OfType<Button>().Select(Etichetta).ToList();
                    Assert.Contains("Annulla ultima rinomina", etichette);
                    Assert.Contains("Nuovo intervento", etichette);
                    // Spostati in IMPOSTAZIONI: qui non devono più comparire.
                    Assert.DoesNotContain(etichette, e => e is not null && (e.Contains("Reset") || e.Contains("Percorsi") || e.Contains("Sfoglia")));

                    // Le quattro schede che hanno preso il posto delle pagine PDF, EMAIL e REPORT EXCEL.
                    var schede = Assert.IsType<TabControl>(vista.FindName("Schede"));
                    Assert.Equal(["File e PDF", "Email", "Report Excel", "Archivio e rete"],
                        schede.Items.OfType<TabItem>().Select(t => (t.Header as Panel)?.Children.OfType<TextBlock>().ElementAt(1).Text));

                    // I comandi di sempre della vecchia HOME restano, nel dettaglio e nel menu "Modifica".
                    var menu = Assert.IsType<ContextMenu>(vista.FindName("MenuModifica"));
                    Assert.Equal(["Cambia numero ticket…", "Porta la data a oggi…", "Annulla ultima rinomina", "Elimina intervento…"],
                        menu.Items.OfType<MenuItem>().Select(m => m.Header as string));
                    foreach (string nome in new[] { "BtnCreaZip", "BtnInviaRete", "BtnElimina", "BtnRinominaPdf", "BtnChiusuraTicket", "BtnScadenzeFrancesi" })
                        Assert.IsType<Button>(vista.FindName(nome));
                }
                finally
                {
                    vista.Dispose();
                }
            });
        }

        /// <summary>
        /// Con la barra laterale (236) e la larghezza minima della finestra (1000) la vista non scende sotto 764: nessun
        /// pulsante visibile deve uscire dal bordo destro, a nessuna larghezza fino a quella.
        /// </summary>
        [Theory]
        [InlineData(1300)]
        [InlineData(1000)]
        [InlineData(764)]
        public void NessunPulsanteEsceDalBordo(int larghezza)
        {
            AmbienteWpfTest.Esegui(() =>
            {
                var vista = new HomeView();
                try
                {
                    vista.Measure(new Size(larghezza, 900));
                    vista.Arrange(new Rect(0, 0, larghezza, 900));
                    vista.UpdateLayout();

                    var pulsanti = Discendenti(vista).OfType<Button>()
                        .Where(b => Etichetta(b) is not null && b.ActualWidth > 0)
                        .ToList();
                    Assert.Contains(pulsanti, b => Etichetta(b) == "Nuovo intervento");

                    foreach (var pulsante in pulsanti)
                    {
                        var basso = pulsante.TranslatePoint(new Point(pulsante.ActualWidth, pulsante.ActualHeight), vista);
                        Assert.True(basso.X <= larghezza - 28 + 0.5, $"{Etichetta(pulsante)}: esce dal bordo destro a {larghezza} px (fino a {basso.X:0})");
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
