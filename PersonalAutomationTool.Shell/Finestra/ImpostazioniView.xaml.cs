using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using PersonalAutomationTool.Shell.Infrastruttura;
using PersonalAutomationTool.Shell.Siti;

namespace PersonalAutomationTool.Shell.Finestra
{
    /// <summary>
    /// IMPOSTAZIONI: la pagina della shell (profilo del sito attivo, applicazione, zona pericolosa) con in mezzo la sezione
    /// del sito attivo (<see cref="SezioneSito"/>). Il contesto è <see cref="ShellViewModel"/>, impostato da
    /// <see cref="MainWindow"/>; la sezione del sito la rimette la finestra a ogni apertura.
    /// </summary>
    public partial class ImpostazioniView : UserControl
    {
        public ImpostazioniView()
        {
            InitializeComponent();
        }

        private ShellViewModel? Shell => DataContext as ShellViewModel;

        /// <summary>
        /// Lo stesso "Esci definitivamente" del menu dell'icona di notifica (<see cref="Application.Shutdown()"/>), dietro
        /// conferma: qui è un pulsante fra gli altri, e un clic per sbaglio spegnerebbe ciò che il sito attivo fa in
        /// background senza che nessuno se ne accorga. Che cosa si ferma lo dice il sito.
        /// </summary>
        private void EsciDefinitivamente_Click(object sender, RoutedEventArgs e)
        {
            var risposta = MessageBox.Show(
                TestoUscita(LeggiAvvisoUscita()),
                "Esci definitivamente",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question,
                MessageBoxResult.No);

            if (risposta == MessageBoxResult.Yes) Application.Current?.Shutdown();
        }

        /// <summary>La domanda di «Esci definitivamente», con ciò che il sito attivo smette di fare. Funzione pura, per i test.</summary>
        internal static string TestoUscita(string? avvisoSito) =>
            string.IsNullOrWhiteSpace(avvisoSito)
                ? "Chiudere del tutto Personal Automation Tool?"
                : "Chiudere del tutto Personal Automation Tool?\n\n" + avvisoSito;

        private string? LeggiAvvisoUscita()
        {
            try
            {
                return Shell?.Modulo?.AvvisoUscita;
            }
            catch (Exception ex)
            {
                CrashReporter.RegistraAnomalia("Siti: avviso di uscita non letto", ex);
                return null;
            }
        }

        /// <summary>
        /// Reset a fabbrica (AUDIT_SITI.md §8, Z7: resta della shell): sposta da parte l'intera cartella dati, quindi i dati
        /// di tutti i cantieri, e riavvia come al primo avvio su un PC nuovo. La conferma elenca che cosa ogni cantiere
        /// tiene sul PC, come lo dichiara il cantiere stesso.
        /// </summary>
        private void ResetFabbrica_Click(object sender, RoutedEventArgs e)
        {
            var conferma = MessageBox.Show(
                TestoResetFabbrica(Shell?.Sito.Siti ?? []),
                "Reset a fabbrica",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning,
                MessageBoxResult.No);

            if (conferma != MessageBoxResult.Yes) return;

            try
            {
                FactoryResetService.AvviaReset();
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    $"Reset a fabbrica non eseguito:\n{ex.Message}\n\nNessun dato è stato modificato.",
                    "Errore",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
                return;
            }

            // L'uscita ferma il sito attivo e ne rilascia i file prima che l'helper sposti la cartella dati.
            Application.Current?.Shutdown();
        }

        /// <summary>
        /// La conferma del reset: i dati locali di ogni cantiere (con il nome del cantiere solo se ce n'è più d'uno), poi
        /// che cosa succede. Funzione pura, per i test.
        /// </summary>
        internal static string TestoResetFabbrica(IReadOnlyList<SiteDescriptor> siti)
        {
            var testo = new StringBuilder("Verranno rimossi tutti i dati locali di questa applicazione:\n\n");
            var conDati = siti.Where(s => s.DatiLocali.Count > 0).ToList();
            bool conNome = conDati.Count > 1;
            foreach (var sito in conDati)
            {
                if (conNome) testo.Append(sito.Nome).Append('\n');
                foreach (var riga in sito.DatiLocali) testo.Append(riga).Append('\n');
                testo.Append('\n');
            }

            testo.Append("L'applicazione si chiuderà e si riaprirà come al primo avvio su un PC nuovo, con i dati ")
                 .Append("predefiniti di questa versione.\n\n")
                 .Append("La cartella attuale non viene cancellata: resta come copia di sicurezza datata, accanto a quella dati.\n\n")
                 .Append("Procedere?");
            return testo.ToString();
        }
    }
}
