using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using PersonalAutomationTool.Core.Cantieri;
using PersonalAutomationTool.Modules.Fiorenza;
using Xunit;

namespace PersonalAutomationTool.Tests.Modules.Fiorenza
{
    /// <summary>
    /// La pagina d'apertura di IMC Fiorenza (DESIGN_CANTIERI.md §7.7): i due turni con quello in corso acceso, il "fuori
    /// turno" ricavato dagli orari, e le due pagine di Fiorenza che si caricano senza errori.
    /// </summary>
    public sealed class PanoramicaFiorenzaTests
    {
        private static PanoramicaFiorenzaViewModel Crea() => new(CatalogoCantieri.Fiorenza, orologio: null);

        [Theory]
        [InlineData(9, 0, "1° Turno", "1° Turno · 09:00–18:00")]
        [InlineData(17, 59, "1° Turno", "1° Turno · 09:00–18:00")]
        [InlineData(22, 0, "2° Turno", "2° Turno · 22:00–06:00")]
        [InlineData(5, 59, "2° Turno", "2° Turno · 22:00–06:00")]
        public void Turno_InCorsoAcceso(int ore, int minuti, string nome, string descrizione)
        {
            var vm = Crea();

            vm.Aggiorna(new TimeOnly(ore, minuti));

            Assert.Equal([nome], vm.Turni.Where(t => t.InCorso).Select(t => t.Nome));
            Assert.False(vm.FuoriTurno);
            Assert.Equal(descrizione, vm.TurnoInCorso);
            Assert.Equal($"Tecnico SSB · {descrizione}", vm.Sottotitolo);
        }

        [Theory]
        [InlineData(6, 0)]
        [InlineData(8, 59)]
        [InlineData(18, 0)]
        [InlineData(21, 59)]
        public void FuoriTurno_NessunTurnoAcceso(int ore, int minuti)
        {
            var vm = Crea();

            vm.Aggiorna(new TimeOnly(ore, minuti));

            Assert.DoesNotContain(vm.Turni, t => t.InCorso);
            Assert.True(vm.FuoriTurno);
            Assert.Equal("Fuori turno", vm.TurnoInCorso);
        }

        [Fact]
        public void Turni_QuelliDiFiorenzaInOrdine()
        {
            var vm = Crea();

            Assert.Equal("IMC Fiorenza", vm.Etichetta);
            Assert.Equal(["1° Turno 09:00–18:00", "2° Turno 22:00–06:00"], vm.Turni.Select(t => $"{t.Nome} {t.Orario}"));
        }

        [Fact]
        public void FuoriTurno_RicavatoDagliOrari()
        {
            Assert.Equal("Adesso nessun turno è in corso: si è fuori turno dalle 06:00 alle 09:00 e dalle 18:00 alle 22:00.",
                PanoramicaFiorenzaViewModel.DescriviFuoriTurno(CatalogoCantieri.Fiorenza));

            // I turni di Milano coprono le 24 ore: nessun intervallo scoperto.
            Assert.Empty(PanoramicaFiorenzaViewModel.IntervalliFuoriTurno(CatalogoCantieri.Milano));
            Assert.Equal(string.Empty, PanoramicaFiorenzaViewModel.DescriviFuoriTurno(CatalogoCantieri.Milano));
        }

        [Fact]
        public void FuoriTurno_IntervalloACavalloDellaMezzanotte()
        {
            var solo = new DefinizioneCantiere(SiteId.Fiorenza, "Prova",
                [new TurnoCantiere("Giorno", new TimeOnly(8, 0), new TimeOnly(20, 0))]);

            Assert.Equal([(new TimeOnly(20, 0), new TimeOnly(8, 0))], PanoramicaFiorenzaViewModel.IntervalliFuoriTurno(solo));
        }

        [Fact]
        public void PagineDiFiorenza_SiCaricano()
        {
            AmbienteWpfTest.Esegui(() =>
            {
                var vm = Crea();
                vm.Aggiorna(new TimeOnly(10, 0));
                var panoramica = new PanoramicaFiorenzaView { DataContext = vm };
                var destinatari = new DestinatariFiorenzaView();
                foreach (FrameworkElement vista in new FrameworkElement[] { panoramica, destinatari })
                {
                    vista.Measure(new Size(1100, 900));
                    vista.Arrange(new Rect(0, 0, 1100, 900));
                    vista.UpdateLayout();
                }

                var testi = Testi(panoramica);
                Assert.Contains("IMC Fiorenza", testi);
                Assert.Contains("Cantiere in allestimento", testi);
                Assert.Contains("Tecnico SSB · 1° Turno · 09:00–18:00", testi);
                Assert.Contains("Destinatari mail di IMC Fiorenza", Testi(destinatari));
            });
        }

        private static List<string> Testi(DependencyObject radice) =>
            Discendenti(radice).OfType<TextBlock>().Select(t => t.Text).ToList();

        private static IEnumerable<DependencyObject> Discendenti(DependencyObject radice)
        {
            int figli = VisualTreeHelper.GetChildrenCount(radice);
            for (int i = 0; i < figli; i++)
            {
                var figlio = VisualTreeHelper.GetChild(radice, i);
                yield return figlio;
                foreach (var discendente in Discendenti(figlio)) yield return discendente;
            }
        }
    }
}
