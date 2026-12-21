using System;
using System.Collections.ObjectModel;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.Eventi;
using PersonalAutomationTool.Sites.ImcAvMilano.Core;
using PersonalAutomationTool.Shell.Siti;
using PersonalAutomationTool.Sites.ImcAvMilano;

namespace PersonalAutomationTool.Sites.ImcAvMilano.Modules.DestinatariMail
{
    /// <summary>
    /// Configurazione dei destinatari delle mail per treno e azione (<c>destinatari.json</c>).
    ///
    /// <para>
    /// <b>Sempre allineata al file</b> (§6.1-quinquagies di PROJECT_MEMORY.md): se <c>destinatari.json</c>
    /// cambia fuori da questa schermata — modificato a mano, sostituito da una copia, migrato dal codice —
    /// la schermata lo ricarica da sola. Mai sopra modifiche non ancora salvate: in quel caso compare un
    /// avviso con la scelta fra salvare le proprie o ricaricare quelle del file.
    /// </para>
    /// </summary>
    public partial class DestinatariMailView : UserControl, IDisposable
    {
        private const string NomeFileConfigurazione = "destinatari.json";

        public ObservableCollection<TrainConfig> TrainConfigs { get; set; }

        /// <summary>
        /// Il contenuto corrispondente a ciò che è a video senza modifiche dell'utente: quello caricato o
        /// salvato per ultimo. Se la serializzazione di <see cref="TrainConfigs"/> ne differisce, l'utente ha
        /// modifiche non salvate.
        /// </summary>
        private string _contenutoDiRiferimento;

        private readonly IDisposable _sottoscrizione;

        public DestinatariMailView()
        {
            InitializeComponent();
            TrainConfigs = DestinatariManager.LoadConfig();
            _contenutoDiRiferimento = Serializza(TrainConfigs);
            this.DataContext = this;

            _sottoscrizione = BusApplicazione.Predefinito.Sottoscrivi<ConfigurazioneModificata>(evento =>
            {
                // destinatari.json di IMC AV Milano: ogni altro sito ha il suo, con altri treni.
                if (evento.SiteId == SitoImcAvMilano.Id &&
                    evento.NomeFile.Equals(NomeFileConfigurazione, StringComparison.OrdinalIgnoreCase)) AllineaAlFile();
            });
        }

        public void Dispose() => _sottoscrizione.Dispose();

        private static string Serializza(ObservableCollection<TrainConfig> configurazione) =>
            JsonSerializer.Serialize(configurazione);

        /// <summary>
        /// Il file è cambiato. Tre casi: è identico a ciò che è a video (tipicamente il salvataggio appena
        /// fatto da qui, che torna come evento) e non si fa nulla; l'utente non ha modifiche in sospeso e la
        /// schermata si ricarica; l'utente ha modifiche in sospeso e compare l'avviso.
        /// </summary>
        private void AllineaAlFile()
        {
            var daFile = DestinatariManager.LoadConfig();
            string contenutoFile = Serializza(daFile);
            string contenutoAVideo = Serializza(TrainConfigs);

            if (contenutoFile == contenutoAVideo)
            {
                _contenutoDiRiferimento = contenutoFile;
                AvvisoModificaEsterna.Visibility = Visibility.Collapsed;
                return;
            }

            if (contenutoAVideo != _contenutoDiRiferimento)
            {
                AvvisoModificaEsterna.Visibility = Visibility.Visible;
                return;
            }

            SostituisciConFile(daFile, contenutoFile);
        }

        private void SostituisciConFile(ObservableCollection<TrainConfig> daFile, string contenutoFile)
        {
            TrainConfigs.Clear();
            foreach (var treno in daFile) TrainConfigs.Add(treno);
            _contenutoDiRiferimento = contenutoFile;
            AvvisoModificaEsterna.Visibility = Visibility.Collapsed;
        }

        private void RicaricaDalFile_Click(object sender, RoutedEventArgs e)
        {
            var daFile = DestinatariManager.LoadConfig();
            SostituisciConFile(daFile, Serializza(daFile));
        }

        private void BtnSalva_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                DestinatariManager.SaveConfig(TrainConfigs);
                _contenutoDiRiferimento = Serializza(TrainConfigs);
                AvvisoModificaEsterna.Visibility = Visibility.Collapsed;
                // MessageBox.Show("Modifiche ai destinatari salvate con successo!", "Salvataggio", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (System.Exception ex)
            {
                MessageBox.Show($"Errore durante il salvataggio: {ex.Message}", "Errore", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
        private void BtnApriRubrica_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.DataContext is EmailActionConfig actionConfig)
            {
                var dialog = new RubricaDialog
                {
                    Owner = Window.GetWindow(this)
                };

                if (dialog.ShowDialog() == true)
                {
                    string selectedEmails = dialog.GetSelectedEmails();
                    if (!string.IsNullOrEmpty(selectedEmails))
                    {
                        string tag = btn.Tag?.ToString() ?? "";
                        if (tag == "To")
                        {
                            string current = actionConfig.ToRecipients;
                            actionConfig.ToRecipients = string.IsNullOrEmpty(current) ? selectedEmails : current + "; " + selectedEmails;
                        }
                        else if (tag == "Cc")
                        {
                            string current = actionConfig.CcRecipients;
                            actionConfig.CcRecipients = string.IsNullOrEmpty(current) ? selectedEmails : current + "; " + selectedEmails;
                        }
                    }
                }
            }
        }
    }
}
