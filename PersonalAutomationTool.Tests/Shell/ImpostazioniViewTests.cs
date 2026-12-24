using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using PersonalAutomationTool.Composizione;
using PersonalAutomationTool.Shell.Finestra;
using PersonalAutomationTool.Shell.Notifiche;
using PersonalAutomationTool.Shell.Preferenze;
using PersonalAutomationTool.Shell.Siti;
using PersonalAutomationTool.Shell.Stili;
using Xunit;

namespace PersonalAutomationTool.Tests.Shell
{
    /// <summary>
    /// IMPOSTAZIONI della shell (AUDIT_SITI.md §7.2): profilo, tema, reset a fabbrica e uscita sono della shell; tutto il
    /// resto è la sezione del sito attivo, che la shell ospita senza conoscerla. La vista viene solo misurata.
    /// </summary>
    public sealed class ImpostazioniViewTests : IDisposable
    {
        private readonly DirectoryInfo _cartella = Directory.CreateTempSubdirectory("PatTests_impostazioni_");

        public void Dispose()
        {
            try { _cartella.Delete(recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        [Fact]
        public void PulsantiDellaShell_ESezioneDelSito()
        {
            AmbienteWpfTest.Esegui(() =>
            {
                var preferenze = new GlobalPrefsStore(() => Path.Combine(_cartella.FullName, GlobalPrefsStore.NomeFile));
                var gestore = new GestoreSiti([new RegistrazioneSito(SitiDiProva.Alfa, () => new ModuloDiProva(SitiDiProva.Alfa, new Diario()))],
                    preferenze, SitiDiProva.Host);
                using var shell = new ShellViewModel(gestore, "v0.0.0", new CentroNotifiche(), new GestoreTema(preferenze));
                Assert.True(gestore.AvviaAsync().IsCompletedSuccessfully);
                try
                {
                    var vista = new ImpostazioniView { DataContext = shell };
                    vista.SezioneSito.Content = gestore.Modulo!.CreaSezioneImpostazioni();
                    Misura(vista);

                    var pulsanti = Discendenti(vista).OfType<Button>().Where(b => Etichetta(b) is not null).ToList();
                    Assert.Same(shell.ApriProfiloCommand, pulsanti.Single(b => Etichetta(b) == "Modifica…").Command);
                    Assert.Contains(pulsanti, b => Etichetta(b) == "Reset a fabbrica…");
                    Assert.Contains(pulsanti, b => Etichetta(b) == "Esci definitivamente");

                    var testi = Discendenti(vista).OfType<TextBlock>().Select(t => t.Text).ToList();
                    Assert.Contains("Impostazioni di Sito Alfa", testi);
                    Assert.DoesNotContain(testi, t => t.Contains("LOG & DUMP") || t.Contains("Hitachi"));
                }
                finally
                {
                    Assert.True(gestore.FermaAsync().IsCompletedSuccessfully);
                }
            });
        }

        [Fact]
        public void Uscita_ConESenzaLavoroDelSito()
        {
            Assert.Equal("Chiudere del tutto Personal Automation Tool?", DomandaUscita.Testo(null, null));
            Assert.Equal("Chiudere del tutto Personal Automation Tool?\n\nSmetterà di sorvegliare la cartella.",
                DomandaUscita.Testo(null, "Smetterà di sorvegliare la cartella."));
            Assert.Equal("Chiudere del tutto Personal Automation Tool?\n\nUna perdita.\n\nSmetterà di sorvegliare la cartella.",
                DomandaUscita.Testo("Una perdita.", "Smetterà di sorvegliare la cartella."));
        }

        /// <summary>Il reset a fabbrica elenca i dati locali di ogni sito che ne ha, col nome del sito se sono più d'uno.</summary>
        [Fact]
        public void ResetAFabbrica_DatiDiOgniSito()
        {
            var conDati = new SiteDescriptor(SiteId.Da("sito_con_dati"), "Sito con dati", "Ruolo", [], ["• profilo del tecnico"]);
            var altro = new SiteDescriptor(SiteId.Da("sito_altro"), "Sito altro", "Ruolo", [], ["• rubrica"]);

            string uno = ImpostazioniView.TestoResetFabbrica([conDati, SitiDiProva.Beta]);
            string due = ImpostazioniView.TestoResetFabbrica([conDati, altro]);

            Assert.StartsWith("Verranno rimossi tutti i dati locali di questa applicazione:\n\n• profilo del tecnico\n\n", uno);
            Assert.DoesNotContain("Sito con dati", uno);
            Assert.Contains("Sito con dati\n• profilo del tecnico\n\nSito altro\n• rubrica\n\n", due);
            Assert.EndsWith("Procedere?", due);

            // I siti veri: i dati di Milano compaiono, e il testo resta quello di sempre per chi lavora solo lì.
            string vero = ImpostazioniView.TestoResetFabbrica(SiteRegistry.Siti.Select(s => s.Descrittore).ToList());
            Assert.DoesNotContain("IMC Fiorenza", vero);
        }

        private static void Misura(FrameworkElement vista)
        {
            vista.Measure(new Size(1100, 1400));
            vista.Arrange(new Rect(0, 0, 1100, 1400));
            vista.UpdateLayout();
        }

        /// <summary>Testo di un pulsante: il contenuto stesso, o l'ultimo testo accanto all'icona.</summary>
        internal static string? Etichetta(Button pulsante) => pulsante.Content switch
        {
            string testo => testo,
            Panel pannello => pannello.Children.OfType<TextBlock>().LastOrDefault()?.Text,
            _ => null
        };

        internal static IEnumerable<DependencyObject> Discendenti(DependencyObject radice)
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
