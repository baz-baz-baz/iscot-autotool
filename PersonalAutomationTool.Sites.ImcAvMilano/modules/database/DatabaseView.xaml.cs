using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.Condivisi;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.Eventi;
using PersonalAutomationTool.Sites.ImcAvMilano.Core;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.Percorsi;

namespace PersonalAutomationTool.Sites.ImcAvMilano.Modules.Database
{
    /// <summary>
    /// <see cref="IDisposable"/> perché è l'unica vista che tiene una connessione SQLite aperta per tutta
    /// la sessione (<see cref="_dbManager"/>): <c>MainWindow</c> la rilascia alla chiusura vera
    /// dell'applicazione (non a quella della finestra SVILUPPO che la mostra), invece di lasciarla al
    /// sistema operativo alla morte del processo.
    /// </summary>
    public partial class DatabaseView : UserControl, IDisposable
    {
        private DatabaseManager? _dbManager;
        private string? _dbPath;
        private string _dbDirectory = "";
        private bool _isInitializing = true;

        /// <summary>
        /// Nome della tabella attualmente legata a <see cref="MainDataGrid"/>.ItemsSource. Non è lo
        /// stesso di <c>CmbTables.SelectedItem</c>: quando un evento di selezione della ComboBox
        /// scatta, <c>SelectedItem</c> riflette già la NUOVA scelta dell'utente, mentre questo campo
        /// resta sulla tabella VECCHIA finché <see cref="LoadDataForTable"/> non la aggiorna — è
        /// quello che serve a <see cref="SalvaModifichePendenti"/> per sapere su quale tabella
        /// scrivere l'UPDATE prima che la griglia venga sostituita.
        /// </summary>
        private string? _tabellaCorrenteInGriglia;

        /// <summary>Variazioni dei database, da qui o da un altro programma (§6.1-quinquagies). Rilasciata in <see cref="Dispose"/>.</summary>
        private readonly IDisposable _sottoscrizioneDatabase;

        public DatabaseView()
        {
            InitializeComponent();
            InitializeDatabase();
            _sottoscrizioneDatabase = BusApplicazione.Predefinito.Sottoscrivi<DatabaseModificato>(OnDatabaseModificato);
        }

        /// <summary>
        /// Chiude la connessione al database aperto. Le modifiche di cella non ancora salvate restano
        /// non salvate, come lo erano già chiudendo l'applicazione con la X prima di questa versione:
        /// salvare in silenzio all'uscita sarebbe un cambio di comportamento non richiesto.
        /// </summary>
        public void Dispose()
        {
            _sottoscrizioneDatabase.Dispose();
            _dbManager?.Dispose();
            _dbManager = null;
        }

        /// <summary>
        /// Un database è cambiato (§6.1-quinquagies): DB Browser, un'altra schermata, un'altra copia dell'app.
        /// Se è quello a video, la griglia si riallinea da sola — <b>mai</b> sopra modifiche non ancora
        /// salvate (la lezione di §6.1-vicies-octies: dati digitati e persi senza avviso). In quel caso
        /// compare un avviso e la scelta resta all'utente: "Salva Modifiche" o "Ricarica Dati", come sempre.
        /// </summary>
        private void OnDatabaseModificato(DatabaseModificato evento)
        {
            AggiornaElencoDatabase();

            if (_dbManager == null || _dbPath == null || _tabellaCorrenteInGriglia == null) return;
            if (!Path.GetFileName(_dbPath).Equals(evento.NomeFile, StringComparison.OrdinalIgnoreCase)) return;

            if (HaModifichePendenti())
            {
                TxtPercorsoFile.Text =
                    $"File aperto: {_dbPath}\n" +
                    "⚠ Il database è stato modificato da un altro programma. Le tue modifiche non salvate sono ancora qui: " +
                    "\"Salva Modifiche\" le scrive, \"Ricarica Dati\" le scarta e mostra la versione aggiornata.";
                return;
            }

            RiallineaGriglia();
        }

        /// <summary>Celle modificate e non salvate, o una riga in modifica proprio ora.</summary>
        internal bool HaModifichePendenti()
        {
            if (MainDataGrid.ItemsSource is not System.Data.DataView vista || vista.Table == null) return false;

            var modificabile = (System.ComponentModel.IEditableCollectionView)MainDataGrid.Items;
            return vista.Table.GetChanges() != null || modificabile.IsEditingItem || modificabile.IsAddingNew;
        }

        /// <summary>
        /// Rilegge la tabella a video e la sostituisce solo se il contenuto è diverso: un salvataggio fatto da
        /// questa stessa schermata torna qui come evento, e non deve far saltare la griglia. Se cambia,
        /// selezione e scorrimento restano dove l'utente li aveva lasciati.
        /// </summary>
        private void RiallineaGriglia()
        {
            var nuova = _dbManager!.ExecuteQuery($"SELECT * FROM {_tabellaCorrenteInGriglia};");
            TxtPercorsoFile.Text = $"File aperto: {_dbPath}";

            if (MainDataGrid.ItemsSource is System.Data.DataView attuale && attuale.Table != null &&
                StessoContenuto(attuale.Table, nuova))
            {
                return;
            }

            ScrollViewer? scorrimento = TrovaDiscendente<ScrollViewer>(MainDataGrid);
            double verticale = scorrimento?.VerticalOffset ?? 0;
            double orizzontale = scorrimento?.HorizontalOffset ?? 0;
            int selezionata = MainDataGrid.SelectedIndex;

            MainDataGrid.ItemsSource = nuova.DefaultView;

            Dispatcher.InvokeAsync(() =>
            {
                if (selezionata >= 0 && selezionata < MainDataGrid.Items.Count) MainDataGrid.SelectedIndex = selezionata;
                scorrimento?.ScrollToVerticalOffset(verticale);
                scorrimento?.ScrollToHorizontalOffset(orizzontale);
            }, System.Windows.Threading.DispatcherPriority.Loaded);
        }

        /// <summary>Stesse colonne, stesse righe, stessi valori, nello stesso ordine.</summary>
        internal static bool StessoContenuto(System.Data.DataTable a, System.Data.DataTable b)
        {
            if (a.Columns.Count != b.Columns.Count || a.Rows.Count != b.Rows.Count) return false;

            for (int c = 0; c < a.Columns.Count; c++)
            {
                if (a.Columns[c].ColumnName != b.Columns[c].ColumnName) return false;
            }

            for (int r = 0; r < a.Rows.Count; r++)
            {
                var rigaA = a.Rows[r];
                var rigaB = b.Rows[r];
                if (rigaA.RowState == System.Data.DataRowState.Deleted) return false;

                for (int c = 0; c < a.Columns.Count; c++)
                {
                    if (!Equals(rigaA[c], rigaB[c])) return false;
                }
            }

            return true;
        }

        private static T? TrovaDiscendente<T>(DependencyObject radice) where T : DependencyObject
        {
            for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(radice); i++)
            {
                var figlio = System.Windows.Media.VisualTreeHelper.GetChild(radice, i);
                if (figlio is T trovato) return trovato;
                if (TrovaDiscendente<T>(figlio) is { } nelSottoalbero) return nelSottoalbero;
            }
            return null;
        }

        /// <summary>
        /// Un database comparso o sparito nella cartella (un file copiato lì, un reset): l'elenco si aggiorna
        /// senza cambiare la selezione e senza far ripartire il caricamento della tabella.
        /// </summary>
        private void AggiornaElencoDatabase()
        {
            if (!Directory.Exists(_dbDirectory)) return;

            var nomi = DatabaseModificabili();
            if (CmbDatabases.Items.Cast<object>().Select(o => o?.ToString()).SequenceEqual(nomi)) return;

            string? selezionato = CmbDatabases.SelectedItem?.ToString();
            _isInitializing = true;
            try
            {
                CmbDatabases.Items.Clear();
                foreach (var nome in nomi) CmbDatabases.Items.Add(nome);
                if (selezionato != null && nomi.Contains(selezionato)) CmbDatabases.SelectedItem = selezionato;
            }
            finally
            {
                _isInitializing = false;
            }
        }

        private void InitializeDatabase()
        {
            try
            {
                _dbDirectory = PercorsiMilano.DatabaseFolder;
                if (!Directory.Exists(_dbDirectory))
                {
                    Directory.CreateDirectory(_dbDirectory);
                }

                // Ensure the emails.db database exists with a table
                EnsureEmailsDatabase();

                LoadDatabases();
                _isInitializing = false;
                
                if (CmbDatabases.Items.Count > 0)
                {
                    CmbDatabases.SelectedIndex = 0;
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Errore nell'inizializzazione del database: {ex.Message}", "Errore", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void EnsureEmailsDatabase()
        {
            try
            {
                string emailsDbPath = Path.Combine(_dbDirectory, "emails.db");
                using var tempManager = new DatabaseManager(emailsDbPath);
                tempManager.ExecuteNonQuery("CREATE TABLE IF NOT EXISTS indirizzi_email (id INTEGER PRIMARY KEY AUTOINCREMENT, nome TEXT, email TEXT, categoria TEXT)");
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("Errore creazione emails.db: " + ex.Message);
            }
        }

        /// <summary>I database della cartella. Gli strumenti no: hanno la loro scheda, che controlla numeri di serie e date.</summary>
        private List<string> DatabaseModificabili() =>
            [.. Directory.GetFiles(_dbDirectory, "*.db").Select(f => Path.GetFileName(f)).Where(n => !n.Equals(CartellaCondivisa.NomeStrumenti, StringComparison.OrdinalIgnoreCase))];

        private void LoadDatabases()
        {
            CmbDatabases.Items.Clear();
            if (Directory.Exists(_dbDirectory))
            {
                foreach (string nome in DatabaseModificabili()) CmbDatabases.Items.Add(nome);
            }
        }

        private void CmbDatabases_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isInitializing || CmbDatabases.SelectedItem == null) return;

            // Sul _dbManager VECCHIO, prima di sostituirlo: senza questo, modifiche di cella non
            // ancora salvate sul database che si sta abbandonando andrebbero perse in silenzio.
            SalvaModifichePendenti();

            string selectedDb = CmbDatabases.SelectedItem.ToString()!;
            _dbPath = Path.Combine(_dbDirectory, selectedDb);
            TxtPercorsoFile.Text = $"File aperto: {_dbPath}";

            _dbManager?.Dispose();
            _dbManager = new DatabaseManager(_dbPath);

            LoadTables();
        }

        private void LoadTables()
        {
            if (_dbManager == null) return;
            
            CmbTables.Items.Clear();
            var tables = _dbManager.GetTableNames();
            foreach (var t in tables)
            {
                CmbTables.Items.Add(t);
            }

            if (CmbTables.Items.Count > 0)
            {
                CmbTables.SelectedIndex = 0;
            }
            else
            {
                MainDataGrid.ItemsSource = null;
                _tabellaCorrenteInGriglia = null;
            }
        }

        private void CmbTables_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isInitializing || CmbTables.SelectedItem == null) return;

            // Sulla tabella VECCHIA (CmbTables.SelectedItem è già quella nuova a questo punto):
            // stessa ragione di CmbDatabases_SelectionChanged, prima di sostituire la griglia.
            SalvaModifichePendenti();

            string selectedTable = CmbTables.SelectedItem.ToString()!;
            LoadDataForTable(selectedTable);
        }

        private void LoadDataForTable(string tableName)
        {
            if (_dbManager == null) return;
            string query = $"SELECT * FROM {tableName};";
            var data = _dbManager.ExecuteQuery(query);
            MainDataGrid.ItemsSource = data.DefaultView;
            _tabellaCorrenteInGriglia = tableName;
        }

        private void BtnReload_Click(object sender, RoutedEventArgs e)
        {
            if (CmbTables.SelectedItem != null)
            {
                LoadDataForTable(CmbTables.SelectedItem.ToString()!);
                if (_dbPath != null) TxtPercorsoFile.Text = $"File aperto: {_dbPath}"; // via l'eventuale avviso di modifica esterna
            }
        }

        private void BtnAddRow_Click(object sender, RoutedEventArgs e)
        {
            if (_dbManager == null || CmbTables.SelectedItem == null) return;
            string tableName = CmbTables.SelectedItem.ToString()!;

            // Senza questo: aggiungere una riga ricarica subito la griglia da disco (sotto, dopo
            // l'INSERT) e le modifiche di cella non ancora salvate sulla riga aggiunta in
            // precedenza sparirebbero senza preavviso — il bug per cui una serie di "Nuova Riga"
            // consecutivi perdeva tutte le righe tranne l'ultima salvata esplicitamente.
            SalvaModifichePendenti();

            try
            {
                string primaryKeyCol = "";
                if (MainDataGrid.ItemsSource is System.Data.DataView dataView && dataView.Table != null)
                {
                    primaryKeyCol = dataView.Table.Columns.Contains("id") ? "id" :
                                    (dataView.Table.Columns.Contains("file_sig") ? "file_sig" : "");
                }

                if (string.IsNullOrEmpty(primaryKeyCol))
                {
                    MessageBox.Show("Modifica non supportata: Impossibile determinare la chiave primaria.", "Errore", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                string query = "";
                if (tableName == "flotte")
                    query = "INSERT INTO flotte (tipo, treno, loco, software) VALUES ('Nuovo', 0, 0, 'Da definire')";
                else if (tableName == "renamer_config")
                    query = "INSERT INTO renamer_config (template) VALUES ('Nuovo Template')";
                else if (tableName == "renamer_queue")
                    query = "INSERT INTO renamer_queue (file_sig, current_path, proposed_name, state, last_template, added_at) VALUES ('" + Guid.NewGuid().ToString()[..8] + "', 'Percorso', 'Nuovo', 'pending', '', '" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "')";
                else if (tableName == "renamer_log")
                    query = "INSERT INTO renamer_log (ts, file_sig, old_path, new_path, template, result) VALUES ('" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "', 'sig', 'old', 'new', 'temp', 'ok')";
                else if (tableName == "indirizzi_email")
                    query = "INSERT INTO indirizzi_email (nome, email, categoria) VALUES ('Nuovo Contatto', 'email@esempio.com', 'Generale')";
                else
                    query = $"INSERT INTO {tableName} DEFAULT VALUES";

                if (_dbManager.ExecuteNonQuery(query) > 0)
                {
                    LoadDataForTable(tableName); 
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Errore durante l'inserimento: {ex.Message}", "Errore", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void BtnDeleteRow_Click(object sender, RoutedEventArgs e)
        {
            if (MainDataGrid.SelectedItem == null || CmbTables.SelectedItem == null)
            {
                MessageBox.Show("Seleziona una riga da eliminare.", "Errore", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (_dbManager == null) return;
            string tableName = CmbTables.SelectedItem.ToString()!;

            // Stessa ragione di BtnAddRow_Click: eliminare una riga ricarica la griglia da disco,
            // che altrimenti butterebbe via le modifiche non salvate delle righe rimaste.
            SalvaModifichePendenti();

            try
            {
                if (MainDataGrid.SelectedItem is System.Data.DataRowView rowView)
                {
                    string primaryKeyCol = rowView.Row.Table.Columns.Contains("id") ? "id" :
                                         (rowView.Row.Table.Columns.Contains("file_sig") ? "file_sig" : "");

                    if (string.IsNullOrEmpty(primaryKeyCol))
                    {
                        MessageBox.Show("Nessuna chiave primaria identificata per questa riga.", "Errore", MessageBoxButton.OK, MessageBoxImage.Error);
                        return;
                    }

                    string primaryKeyValue = rowView[primaryKeyCol].ToString() ?? "";
                    string query = $"DELETE FROM {tableName} WHERE {primaryKeyCol} = @Id";

                    var param = new System.Collections.Generic.Dictionary<string, object?> { { "@Id", primaryKeyValue } };

                    if (_dbManager.ExecuteNonQuery(query, param) > 0)
                    {
                        LoadDataForTable(tableName); 
                    }
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Errore in eliminazione: {ex.Message}", "Errore", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }


        private void BtnSaveChanges_Click(object sender, RoutedEventArgs e) => SalvaModifichePendenti();

        /// <summary>
        /// Scrive su disco, con una <c>UPDATE</c> per riga, le modifiche di cella non ancora salvate
        /// della tabella attualmente legata a <see cref="MainDataGrid"/> — quella indicata da
        /// <see cref="_tabellaCorrenteInGriglia"/>, non necessariamente <c>CmbTables.SelectedItem</c>
        /// (vedi il commento sul campo). Nessun'operazione se non ci sono modifiche pendenti.
        ///
        /// <para>
        /// <b>Perché esiste come metodo a parte, richiamato anche fuori da "Salva Modifiche".</b>
        /// Prima di questa correzione, "Nuova Riga"/"Elimina Riga"/cambio tabella/cambio database
        /// chiamavano tutti <see cref="LoadDataForTable"/> subito dopo la propria operazione,
        /// sostituendo <see cref="MainDataGrid"/>.ItemsSource con una <c>DataTable</c> fresca da
        /// disco. Le modifiche digitate nelle celle vivono solo in quella <c>DataTable</c> in
        /// memoria finché non si preme esplicitamente "Salva Modifiche": la sostituzione le buttava
        /// via in silenzio, senza alcun avviso. Effetto osservato: aggiungere una ventina di treni
        /// con "Nuova Riga", compilarne i campi e passare al successivo prima di salvare cancellava
        /// ogni volta i dati appena digitati sulla riga precedente — l'unico segno lasciato è stato
        /// il contatore <c>sqlite_sequence</c> della tabella, avanzato ben oltre le righe realmente
        /// presenti. Richiamare questo metodo PRIMA di ogni azione che invoca
        /// <see cref="LoadDataForTable"/> rende quella sostituzione sicura: le modifiche pendenti
        /// sono già su disco quando la griglia viene ricaricata.
        /// </para>
        /// </summary>
        private void SalvaModifichePendenti()
        {
            if (_dbManager == null || _tabellaCorrenteInGriglia == null) return;

            try
            {
                if (MainDataGrid.ItemsSource is not System.Data.DataView dataView) return;

                var dataTable = dataView.Table;
                if (dataTable == null) return;

                var modifiedRows = dataTable.GetChanges(System.Data.DataRowState.Modified);
                if (modifiedRows != null)
                {
                    string primaryKeyCol = modifiedRows.Columns.Contains("id") ? "id" :
                                         (modifiedRows.Columns.Contains("file_sig") ? "file_sig" : "");

                    if (string.IsNullOrEmpty(primaryKeyCol))
                    {
                        MessageBox.Show("Modifica non supportata per tabelle senza chiave primaria nota.", "Errore", MessageBoxButton.OK, MessageBoxImage.Warning);
                        return;
                    }

                    foreach (System.Data.DataRow row in modifiedRows.Rows)
                    {
                        var updates = new System.Collections.Generic.List<string>();
                        var parameters = new System.Collections.Generic.Dictionary<string, object?>();

                        string pkValue = row[primaryKeyCol, System.Data.DataRowVersion.Original].ToString() ?? "";
                        parameters.Add("@PK", pkValue);

                        foreach (System.Data.DataColumn col in modifiedRows.Columns)
                        {
                            if (col.ColumnName != primaryKeyCol)
                            {
                                string paramName = $"@{col.ColumnName}";
                                updates.Add($"{col.ColumnName} = {paramName}");
                                parameters.Add(paramName, row[col] ?? DBNull.Value);
                            }
                        }

                        string updateQuery = $"UPDATE {_tabellaCorrenteInGriglia} SET {string.Join(", ", updates)} WHERE {primaryKeyCol} = @PK";
                        _dbManager.ExecuteNonQuery(updateQuery, parameters);
                    }
                }

                dataTable.AcceptChanges();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Errore durante il salvataggio: {ex.Message}", "Errore", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }
}
