using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using PersonalAutomationTool.Sites.ImcFiorenza.Dati;
using PersonalAutomationTool.Sites.ImcFiorenza.Pagine;
using Xunit;

namespace PersonalAutomationTool.Tests.Siti.ImcFiorenza
{
    /// <summary>
    /// La sezione di IMC Fiorenza nelle Impostazioni: il riepilogo del database con singolari e plurali giusti, lo stato
    /// «non disponibile» con il suo motivo, «Apri la cartella», e la vista che si carica nei due stati. Nessun file: la
    /// cartella e il database sono solo testi.
    /// </summary>
    public sealed class ImpostazioniFiorenzaTests
    {
        private const string Cartella = @"C:\Users\tecnico\AppData\Local\iscot-autotool\sites\imc_fiorenza";
        private const string Database = Cartella + @"\database\imc_fiorenza.db";

        [Theory]
        [InlineData(0, 0, 0, "Schema alla versione 1 · nessuna flotta · nessun treno · rubrica vuota")]
        [InlineData(1, 1, 1, "Schema alla versione 1 · 1 flotta · 1 treno · 1 indirizzo in rubrica")]
        [InlineData(3, 42, 7, "Schema alla versione 1 · 3 flotte · 42 treni · 7 indirizzi in rubrica")]
        public void Riepilogo_SingolariEPlurali(long flotte, long treni, long indirizzi, string atteso)
        {
            Assert.Equal(atteso, ImpostazioniFiorenzaViewModel.DescriviStato(new StatoDatabaseFiorenza(1, flotte, treni, indirizzi)));
        }

        [Fact]
        public void ServeLoStatoOppureIlMotivo_NonEntrambiNeNessuno()
        {
            var stato = new StatoDatabaseFiorenza(1, 0, 0, 0);

            Assert.Throws<ArgumentException>(() => new ImpostazioniFiorenzaViewModel(Cartella, Database, stato, "errore"));
            Assert.Throws<ArgumentException>(() => new ImpostazioniFiorenzaViewModel(Cartella, Database, null, null));
            Assert.Throws<ArgumentException>(() => new ImpostazioniFiorenzaViewModel(" ", Database, stato, null));
        }

        [Fact]
        public void ApriCartella_SeNonRiesce_LoDiceSottoIlPulsante()
        {
            var aperte = new List<string>();
            bool riesce = false;
            var vm = new ImpostazioniFiorenzaViewModel(Cartella, Database, new StatoDatabaseFiorenza(1, 0, 0, 0), null,
                cartella => { aperte.Add(cartella); return riesce; });

            vm.ApriCartellaCommand.Execute(null);
            Assert.Equal([Cartella], aperte);
            Assert.Equal($"La cartella di IMC Fiorenza non si è aperta. Si trova in {Cartella}", vm.AvvisoCartella);

            riesce = true;
            vm.ApriCartellaCommand.Execute(null);
            Assert.Null(vm.AvvisoCartella);
        }

        [Fact]
        public void Vista_Pronto_EnonDisponibile()
        {
            AmbienteWpfTest.Esegui(() =>
            {
                var pronta = Carica(new ImpostazioniFiorenzaViewModel(Cartella, Database, new StatoDatabaseFiorenza(1, 2, 0, 0), null));
                Assert.Equal("Pronto", pronta.TxtStato.Text);
                Assert.Equal(Visibility.Visible, pronta.TxtRiepilogo.Visibility);
                Assert.Equal("Schema alla versione 1 · 2 flotte · nessun treno · rubrica vuota", pronta.TxtRiepilogo.Text);
                Assert.Equal(Visibility.Collapsed, pronta.TxtErrore.Visibility);
                Assert.Contains("Database di IMC Fiorenza", Testi(pronta));

                const string Motivo = "Il database non è disponibile: accesso negato. I dettagli sono in C:\\Users\\tecnico\\AppData\\Local\\iscot-autotool\\sites\\imc_fiorenza\\logs\\anomalie.log.";
                var rotta = Carica(new ImpostazioniFiorenzaViewModel(Cartella, Database, null, Motivo));
                Assert.Equal("Non disponibile", rotta.TxtStato.Text);
                Assert.Equal(Visibility.Collapsed, rotta.TxtRiepilogo.Visibility);
                Assert.Equal(Visibility.Visible, rotta.TxtErrore.Visibility);
                Assert.Equal(Motivo, rotta.TxtErrore.Text);
                Assert.True(rotta.BtnApriCartella.IsEnabled);
            });
        }

        private static ImpostazioniFiorenzaView Carica(ImpostazioniFiorenzaViewModel vm)
        {
            var vista = new ImpostazioniFiorenzaView { DataContext = vm };
            vista.Measure(new Size(900, 700));
            vista.Arrange(new Rect(0, 0, 900, 700));
            vista.UpdateLayout();
            return vista;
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
