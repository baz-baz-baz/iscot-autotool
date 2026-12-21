using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.Attivita;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.Profilo;
using PersonalAutomationTool.Sites.ImcAvMilano.Modules.Panoramica;
using Xunit;

namespace PersonalAutomationTool.Tests.Modules.Panoramica
{
    /// <summary>
    /// La pagina della Panoramica con dati finti: l'XAML si carica, i binding si agganciano, e a nessuna larghezza un
    /// pulsante esce dal bordo. Con la barra laterale (236) e la finestra minima (1000) la vista non scende sotto 764;
    /// 560 resta come margine, come in <c>HomeViewLayoutTests</c>.
    /// </summary>
    public sealed class PanoramicaViewLayoutTests
    {
        private const double MargineDestro = 28;

        private static PanoramicaView Vista(double larghezza, out PanoramicaDiProva dati)
        {
            dati = new PanoramicaDiProva();
            dati.ConsegneDaAggiornare = true;
            dati.Profilo = ProfiloUtente.Vuoto;
            dati.Interventi.Add(new InterventoInSospeso("ETR1000 I-F 84 con un nome di cartella molto lungo", @"C:\LD\lungo", "01/03/2026", 13, null));
            dati.Registro.Registra(TipoAttivita.Cartelle, "Cartelle create", "ETR700 117");
            dati.Registro.Registra(TipoAttivita.Pdf, "3 PDF rinominati", "ETR700 117");

            var vista = new PanoramicaView { DataContext = dati.Vm };
            // Non è a video (la vista non viene mai mostrata): il calcolo si chiede a mano.
            _ = dati.Vm.AggiornaAsync();

            // Due passaggi: il primo fa scattare SizeChanged, che sceglie la disposizione; il secondo la applica.
            for (int i = 0; i < 2; i++)
            {
                vista.Measure(new Size(larghezza, 2400));
                vista.Arrange(new Rect(0, 0, larghezza, 2400));
                vista.UpdateLayout();
            }
            return vista;
        }

        [Theory]
        [InlineData(1300)]
        [InlineData(1100)]
        [InlineData(1000)]
        [InlineData(764)]
        [InlineData(560)]
        public void NessunPulsanteEsceDalBordo(int larghezza)
        {
            AmbienteWpfTest.Esegui(() =>
            {
                var vista = Vista(larghezza, out var dati);

                var pulsanti = Discendenti(vista).OfType<ButtonBase>().Where(b => b.IsVisible || b.ActualWidth > 0).ToList();
                Assert.True(pulsanti.Count >= 4 + 2 + dati.Vm.DaFare.Count + dati.Vm.Interventi.Count,
                    $"Pulsanti trovati: {pulsanti.Count}");

                foreach (var pulsante in pulsanti)
                {
                    var basso = pulsante.TranslatePoint(new Point(pulsante.ActualWidth, pulsante.ActualHeight), vista);
                    Assert.True(pulsante.ActualWidth > 0, $"{Descrivi(pulsante)}: non visibile a {larghezza} px");
                    Assert.True(basso.X <= larghezza - MargineDestro + 0.5,
                        $"{Descrivi(pulsante)}: esce dal bordo destro a {larghezza} px (fino a {basso.X:0})");
                }

                // In ogni riga della tabella degli interventi tutte le colonne stanno nella riga: la freccia in fondo
                // non esce (alla larghezza minima a due colonne le colonne a stella hanno solo il loro minimo).
                var righe = pulsanti.OfType<Button>().Where(b => b.Content is Grid).ToList();
                Assert.Equal(dati.Vm.Interventi.Count, righe.Count);
                foreach (var riga in righe)
                {
                    var freccia = Discendenti(riga).OfType<TextBlock>().Last(t => t.Text == "\uE76C");
                    double fineFreccia = freccia.TranslatePoint(new Point(freccia.ActualWidth, 0), riga).X;
                    Assert.True(fineFreccia <= riga.ActualWidth + 0.5, $"Riga {Descrivi(riga)}: la freccia esce a {larghezza} px ({fineFreccia:0} > {riga.ActualWidth:0})");
                }

                // I testi dei dati arrivano a video.
                var testi = Discendenti(vista).OfType<TextBlock>().Select(t => t.Text).ToList();
                Assert.Contains("Buongiorno", testi);
                Assert.Contains("Da fare adesso", testi);
                Assert.Contains("ETR1000 I-F 84 con un nome di cartella molto lungo", testi);
                Assert.Contains("ETR700 31", testi);
                Assert.Contains("IN CANTIERE", testi);
            });
        }

        [Theory]
        [InlineData(1300, false, 4, true)]
        [InlineData(1000, true, 4, true)]
        [InlineData(764, true, 2, true)]
        [InlineData(560, true, 2, false)]
        public void Disposizione_SecondoLaLarghezza(int larghezza, bool unaColonna, int indicatoriPerRiga, bool colonnaTicket)
        {
            AmbienteWpfTest.Esegui(() =>
            {
                var vista = Vista(larghezza, out _);

                var destro = (FrameworkElement)vista.FindName("PannelloDestro");
                var sinistro = (FrameworkElement)vista.FindName("PannelloSinistro");
                var origineDestro = destro.TranslatePoint(new Point(0, 0), vista);
                var origineSinistro = sinistro.TranslatePoint(new Point(0, 0), vista);
                Assert.Equal(unaColonna, origineDestro.Y > origineSinistro.Y + sinistro.ActualHeight - 1);

                Assert.Equal(indicatoriPerRiga, ((UniformGrid)vista.FindName("GrigliaIndicatori")).Columns);

                var ticket = Discendenti(vista).OfType<TextBlock>().First(t => t.Text == "TICKET");
                Assert.Equal(colonnaTicket, ticket.Visibility == Visibility.Visible);
            });
        }

        private static string Descrivi(ButtonBase pulsante) =>
            pulsante.Content switch
            {
                string testo => testo,
                Panel pannello => string.Join(" ", Discendenti(pannello).OfType<TextBlock>().Select(t => t.Text)),
                _ => pulsante.ToolTip?.ToString() ?? pulsante.GetType().Name,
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
