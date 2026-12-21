using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.Percorsi;
using PersonalAutomationTool.Sites.ImcAvMilano.Modules.Database;
using PersonalAutomationTool.Sites.ImcAvMilano.Core;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.Eventi;
using PersonalAutomationTool.Shell.Infrastruttura;

namespace PersonalAutomationTool.Sites.ImcAvMilano.Modules.DestinatariMail
{
    public class RubricaContact : System.ComponentModel.INotifyPropertyChanged
    {
        private bool _isSelected;
        public bool IsSelected
        {
            get => _isSelected;
            set { _isSelected = value; OnPropertyChanged(nameof(IsSelected)); }
        }
        public string Nome { get; set; } = string.Empty;
        public string Email { get; set; } = string.Empty;
        public string Categoria { get; set; } = string.Empty;

        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
        protected void OnPropertyChanged(string name) => PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(name));
    }

    public partial class RubricaDialog : Window
    {
        public ObservableCollection<RubricaContact> Contacts { get; set; } = new();

        private const string NomeDatabase = "emails.db";

        /// <summary>Per la durata del dialog: rilasciata alla chiusura (§6.1-quinquagies di PROJECT_MEMORY.md).</summary>
        private readonly IDisposable _sottoscrizione;

        public RubricaDialog()
        {
            InitializeComponent();
            LoadContactsFromDatabase();
            ContactsGrid.ItemsSource = Contacts;

            // Un contatto aggiunto in DATABASE o da un altro programma mentre il dialog è aperto compare
            // subito; i contatti già spuntati restano spuntati.
            _sottoscrizione = PersonalAutomationTool.Sites.ImcAvMilano.Core.BusApplicazione.Predefinito
                .Sottoscrivi<PersonalAutomationTool.Sites.ImcAvMilano.Core.Eventi.DatabaseModificato>(evento =>
                {
                    if (evento.NomeFile.Equals(NomeDatabase, StringComparison.OrdinalIgnoreCase)) RiallineaContatti();
                });
            Closed += (_, _) => _sottoscrizione.Dispose();
        }

        private static List<RubricaContact> LeggiContatti()
        {
            string dbPath = PercorsiMilano.DatabaseFile(NomeDatabase);
            if (!File.Exists(dbPath)) return [];

            using var dbManager = new DatabaseManager(dbPath);
            return dbManager.Query("SELECT nome, email, categoria FROM indirizzi_email", static reader => new RubricaContact
            {
                Nome = reader.IsDBNull(0) ? "" : reader.GetValue(0)?.ToString() ?? "",
                Email = reader.IsDBNull(1) ? "" : reader.GetValue(1)?.ToString() ?? "",
                Categoria = reader.IsDBNull(2) ? "" : reader.GetValue(2)?.ToString() ?? ""
            });
        }

        private void LoadContactsFromDatabase()
        {
            try
            {
                foreach (var contact in LeggiContatti())
                {
                    Contacts.Add(contact);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Errore caricamento rubrica: {ex.Message}", "Errore", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        /// <summary>
        /// Aggiornamento incrementale: un contatto invariato resta la stessa riga (con la sua spunta), uno
        /// modificato è sostituito, uno nuovo compare al suo posto. Un errore qui non interrompe il lavoro con
        /// un MessageBox: la rubrica resta quella già a video.
        /// </summary>
        private void RiallineaContatti()
        {
            try
            {
                PersonalAutomationTool.Shell.Infrastruttura.SincronizzazioneCollezione.Applica(
                    Contacts, LeggiContatti(), c => (c.Nome, c.Email, c.Categoria));
            }
            catch (Exception ex)
            {
                AnomalieMilano.Registra("Rubrica: aggiornamento dopo una modifica di emails.db non riuscito", ex);
            }
        }

        public string GetSelectedEmails()
        {
            var selected = new List<string>();
            foreach (var contact in Contacts)
            {
                if (contact.IsSelected && !string.IsNullOrWhiteSpace(contact.Email))
                {
                    selected.Add(contact.Email);
                }
            }
            return string.Join("; ", selected);
        }

        private void BtnConferma_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = true;
            Close();
        }

        private void BtnAnnulla_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }

        private void SearchTextBox_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
        {
            if (ContactsGrid.ItemsSource != null)
            {
                var view = System.Windows.Data.CollectionViewSource.GetDefaultView(ContactsGrid.ItemsSource);
                if (view != null)
                {
                    string filterText = SearchTextBox.Text.Trim().ToLower();
                    if (string.IsNullOrEmpty(filterText))
                    {
                        view.Filter = null;
                    }
                    else
                    {
                        view.Filter = item =>
                        {
                            if (item is RubricaContact contact)
                            {
                                return (contact.Nome?.ToLower().Contains(filterText) == true) ||
                                       (contact.Email?.ToLower().Contains(filterText) == true) ||
                                       (contact.Categoria?.ToLower().Contains(filterText) == true);
                            }
                            return false;
                        };
                    }
                }
            }
        }
    }
}
