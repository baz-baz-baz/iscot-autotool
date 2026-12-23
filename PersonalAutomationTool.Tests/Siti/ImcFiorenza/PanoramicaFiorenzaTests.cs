using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Xunit;
using PersonalAutomationTool.Shell.Siti;
using PersonalAutomationTool.Sites.ImcFiorenza;
using PersonalAutomationTool.Sites.ImcFiorenza.Pagine;

namespace PersonalAutomationTool.Tests.Siti.ImcFiorenza
{
    /// <summary>
    /// La pagina d'apertura di IMC Fiorenza (AUDIT_SITI.md §7.2): i due turni con quello in corso acceso, il "fuori
    /// turno" ricavato dagli orari, e le due pagine di Fiorenza che si caricano senza errori.
    /// </summary>
    public sealed class PanoramicaFiorenzaTests
    {
        private static PanoramicaFiorenzaViewModel Crea() => new(SitoImcFiorenza.Descrittore, orologio: null);

        /// <summary>Un sito con turni che coprono le 24 ore, senza prenderlo da un altro sito vero.</summary>
        private static readonly SiteDescriptor TreTurni = new(SiteId.Da("sito_tre_turni"), "Tre turni", "Ruolo",
            [
                new TurnoSito("Mattina", new TimeOnly(6, 0), new TimeOnly(14, 0)),
                new TurnoSito("Pomeriggio", new TimeOnly(14, 0), new TimeOnly(22, 0)),
                new TurnoSito("Notte", new TimeOnly(22, 0), new TimeOnly(6, 0)),
            ],
            []);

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
                PanoramicaFiorenzaViewModel.DescriviFuoriTurno(SitoImcFiorenza.Descrittore));

            // Turni che coprono le 24 ore: nessun intervallo scoperto.
            Assert.Empty(PanoramicaFiorenzaViewModel.IntervalliFuoriTurno(TreTurni));
            Assert.Equal(string.Empty, PanoramicaFiorenzaViewModel.DescriviFuoriTurno(TreTurni));
        }

        [Fact]
        public void FuoriTurno_IntervalloACavalloDellaMezzanotte()
        {
            var solo = new SiteDescriptor(SitoImcFiorenza.Id, "Prova", "Ruolo",
                [new TurnoSito("Giorno", new TimeOnly(8, 0), new TimeOnly(20, 0))], []);

            Assert.Equal([(new TimeOnly(20, 0), new TimeOnly(8, 0))], PanoramicaFiorenzaViewModel.IntervalliFuoriTurno(solo));
        }

        /// <summary>La cartella di lavoro resta in alto a sinistra; nella finestra stretta il resto le va sotto.</summary>
        [Theory]
        [InlineData(1100, 0, 2)]
        [InlineData(700, 1, 0)]
        public void Colonne_SecondoLaLarghezza(double larghezza, int riga, int colonna) => AmbienteWpfTest.Esegui(() =>
        {
            var vista = new PanoramicaFiorenzaView { DataContext = Crea() };
            for (int giro = 0; giro < 2; giro++)
            {
                vista.Measure(new Size(larghezza, 900));
                vista.Arrange(new Rect(0, 0, larghezza, 900));
                vista.UpdateLayout();
            }

            Assert.Equal((riga, colonna), (System.Windows.Controls.Grid.GetRow(vista.Destra), System.Windows.Controls.Grid.GetColumn(vista.Destra)));
            Assert.InRange(vista.Destra.ActualWidth, 1, larghezza);
            Assert.InRange(vista.SchedaWork.TranslatePoint(new Point(0, 0), vista).X, 0, 60);
        });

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
                Assert.Contains("Separato da IMC AV Milano", testi);
                Assert.DoesNotContain(testi, t => t.Contains("allestimento", StringComparison.OrdinalIgnoreCase));
                // Senza un modulo dietro, le schede che gli servono non si vedono.
                Assert.All(new[] { panoramica.SchedaWork, (FrameworkElement)panoramica.SchedaLogDump, panoramica.SchedaInterventi, destinatari.SchedaDestinatari },
                    s => Assert.Equal(Visibility.Collapsed, s.Visibility));
                Assert.Contains("Tecnico SSB · 1° Turno · 09:00–18:00", testi);
                destinatari.MostraRubrica(2);
                Assert.Contains("La rubrica di IMC Fiorenza ha 2 contatti", destinatari.TxtRubrica.Text);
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
