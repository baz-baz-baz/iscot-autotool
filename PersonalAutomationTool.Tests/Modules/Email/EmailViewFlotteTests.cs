using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using PersonalAutomationTool.Modules.Email;
using PersonalAutomationTool.Modules.Email.Trains;
using Xunit;

namespace PersonalAutomationTool.Tests.Modules.Email
{
    /// <summary>
    /// La griglia delle flotte di EMAIL e la sotto-vista dell'ETR1000 I-F (Sprint 58, PROJECT_MEMORY.md
    /// §6.1-septuagies-bis): ogni flotta tranne la I-F apre direttamente la Chiusura Ticket; la I-F apre la sua
    /// sotto-vista, che ha soltanto "Chiusura Ticket" e "Scadenze Francesi". Le viste vengono costruite e i
    /// pulsanti premuti, senza mostrare finestre: apertura del dialog e navigazione sono sostituite.
    /// </summary>
    public sealed class EmailViewFlotteTests
    {
        private static List<T> Discendenti<T>(DependencyObject radice) where T : DependencyObject
        {
            var trovati = new List<T>();
            foreach (object figlio in LogicalTreeHelper.GetChildren(radice))
            {
                if (figlio is not DependencyObject nodo) continue;
                if (nodo is T cercato) trovati.Add(cercato);
                trovati.AddRange(Discendenti<T>(nodo));
            }
            return trovati;
        }

        private static void Premi(Button pulsante) => pulsante.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, pulsante));

        private static bool HaStileEsplicito(FrameworkElement elemento) =>
            elemento.ReadLocalValue(FrameworkElement.StyleProperty) != DependencyProperty.UnsetValue;

        [Fact]
        public void Griglia_OttoPulsantiFlotta_TuttiConStileEsplicito()
        {
            AmbienteWpfTest.Esegui(() =>
            {
                var vista = new EmailView();
                var pulsanti = Discendenti<Button>(vista);

                Assert.Equal(
                    ["E404P", "ETR700", "ETR1000", "ETR1000 IF", "ETR1001FH", "ETR421", "ETR521", "ETR522"],
                    pulsanti.Select(p => p.Content as string));
                Assert.All(pulsanti, p => Assert.True(HaStileEsplicito(p), $"{p.Content} senza Style esplicito"));
            });
        }

        [Theory]
        [InlineData("E404P", "E404P")]
        [InlineData("ETR700", "ETR700")]
        [InlineData("ETR1000", "ETR1000")]
        [InlineData("ETR1001FH", "ETR1001FH")]
        [InlineData("ETR421", "ETR421")]
        [InlineData("ETR521", "ETR521")]
        [InlineData("ETR522", "ETR522")]
        public void SceltaDellaFlotta_ApreDirettamenteLaChiusuraTicket_SenzaPaginaIntermedia(string pulsante, string trainType)
        {
            AmbienteWpfTest.Esegui(() =>
            {
                var aperte = new List<FlottaEmail>();
                var mostrate = new List<UserControl>();
                var vista = new EmailView { ApriChiusuraTicket = aperte.Add, MostraVista = mostrate.Add };

                Premi(Discendenti<Button>(vista).Single(p => (string)p.Content == pulsante));

                var flotta = Assert.Single(aperte);
                Assert.Equal(trainType, flotta.TrainType);
                Assert.Empty(mostrate);
            });
        }

        [Fact]
        public void Etr1000If_ApreLaSuaSottoVista_NonLaChiusuraTicket()
        {
            AmbienteWpfTest.Esegui(() =>
            {
                var aperte = new List<FlottaEmail>();
                var mostrate = new List<UserControl>();
                var vista = new EmailView { ApriChiusuraTicket = aperte.Add, MostraVista = mostrate.Add };

                Premi(Discendenti<Button>(vista).Single(p => (string)p.Content == "ETR1000 IF"));

                Assert.Empty(aperte);
                Assert.IsType<ETR1000IFView>(Assert.Single(mostrate));
            });
        }

        [Fact]
        public void SottoVistaEtr1000If_SoloChiusuraTicketEScadenzeFrancesi()
        {
            AmbienteWpfTest.Esegui(() =>
            {
                var vista = new ETR1000IFView();
                var azioni = vista.GrigliaAzioni.Children.OfType<Button>().ToList();

                Assert.Equal(["Chiusura Ticket", "Scadenze Francesi"], azioni.Select(p => p.Content as string));
                Assert.All(azioni, p => Assert.True(HaStileEsplicito(p), $"{p.Content} senza Style esplicito"));
                Assert.DoesNotContain(Discendenti<Button>(vista), p => (p.Content as string)?.StartsWith("Scadenza ") == true);
            });
        }

        [Fact]
        public void ApriFlotta_TutteLeFlotteDelCatalogo_GestiteSenzaEccezioni()
        {
            AmbienteWpfTest.Esegui(() =>
            {
                var aperte = new List<FlottaEmail>();
                var mostrate = new List<UserControl>();
                var vista = new EmailView { ApriChiusuraTicket = aperte.Add, MostraVista = mostrate.Add };

                foreach (var flotta in FlotteEmail.Tutte)
                    vista.ApriFlotta(flotta);

                Assert.Equal(FlotteEmail.Tutte.Where(f => f != FlotteEmail.Etr1000If), aperte);
                Assert.Single(mostrate);
            });
        }
    }
}
