using System;
using System.ComponentModel;
using System.Data;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using Microsoft.Data.Sqlite;
using PersonalAutomationTool.Sites.ImcFiorenza.Dati;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Pagine
{
    /// <summary>
    /// Sviluppo › Database di IMC Fiorenza: si sceglie una tabella, si modificano le celle e si salva. Le modifiche vivono
    /// nella griglia finché non si salvano: aggiungere o eliminare una riga e cambiare tabella le salvano prima, perché
    /// rileggono la griglia dal file; se il salvataggio non riesce ci si ferma lì e non si perde nulla.
    /// </summary>
    public partial class DatabaseFiorenzaView : UserControl
    {
        private EditorTabelle? _editor;
        private Action<string, Exception>? _registraAnomalia;

        /// <summary>La tabella nella griglia. Cambiando la scelta resta quella di prima finché le sue modifiche non sono salve.</summary>
        private string? _tabella;

        /// <summary>Da SharePoint sono arrivate righe che la griglia, con modifiche in corso, non mostra ancora.</summary>
        private bool _daRileggere;

        /// <summary>La scelta la sta cambiando il codice: niente da caricare.</summary>
        private bool _sceltaDalCodice;

        public DatabaseFiorenzaView()
        {
            InitializeComponent();
        }

        /// <summary>Righe aggiunte, tolte o modificate nel file: le Impostazioni rileggono il riepilogo.</summary>
        internal event Action? DatiCambiati;

        /// <summary>Collega la pagina al database e apre la tabella dei treni.</summary>
        /// <param name="registraAnomalia">Dove finisce il dettaglio di un errore: il log del sito.</param>
        internal void Collega(EditorTabelle editor, Action<string, Exception> registraAnomalia)
        {
            _editor = editor ?? throw new ArgumentNullException(nameof(editor));
            _registraAnomalia = registraAnomalia ?? throw new ArgumentNullException(nameof(registraAnomalia));
            TxtPercorsoFile.Text = $"File aperto: {editor.Percorso}";
            Prova("Tabelle non lette", () =>
            {
                CmbTabelle.ItemsSource = editor.Nomi();
                CmbTabelle.SelectedItem = EditorTabelle.Flotte;
            });
        }

        /// <summary>
        /// SharePoint ha cambiato righe del database. La tabella a video si rilegge da sola; se ci sono celle modificate e non
        /// salvate restano com'erano, e si dice che sotto è arrivata una versione nuova.
        /// </summary>
        internal void AggiornataDaSharePoint(string? tabella)
        {
            if (_tabella is not { } aperta || (tabella is not null && tabella != aperta)) return;
            if (HaModifichePendenti())
            {
                _daRileggere = true;
                Mostra("Da SharePoint è arrivata una versione nuova di questa tabella. Le tue modifiche sono ancora qui: salvale, " +
                       "oppure premi «Ricarica Dati» per vedere la versione nuova.", errore: true);
                return;
            }

            if (Rileggi(aperta)) Mostra("Tabella aggiornata da SharePoint.");
        }

        /// <summary>Lasciando il sito: la pagina non tiene più il database.</summary>
        internal void Scollega()
        {
            _editor = null;
            _tabella = null;
            Griglia.ItemsSource = null;
            OrigineDati.DataContext = null;
        }

        /// <summary>Celle modificate e non salvate, o una riga in modifica proprio ora.</summary>
        internal bool HaModifichePendenti() =>
            Dati is { } dati && (dati.GetChanges() is not null || ((IEditableCollectionView)Griglia.Items).IsEditingItem);

        private DataTable? Dati => (Griglia.ItemsSource as DataView)?.Table;

        // ------------------------------------------------------------------ comandi

        private void CmbTabelle_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_sceltaDalCodice || CmbTabelle.SelectedItem is not string scelta || scelta == _tabella) return;

            if (SalvaPendenti() is null)
            {
                // Le modifiche della tabella di prima non si salvano: si resta lì, con il motivo sotto i pulsanti.
                _sceltaDalCodice = true;
                CmbTabelle.SelectedItem = _tabella;
                _sceltaDalCodice = false;
                return;
            }

            TxtEsito.Visibility = Visibility.Collapsed;
            Carica(scelta);
        }

        private void CmbTabelle_PreviewMouseWheel(object sender, MouseWheelEventArgs e) => RotellaSuMenu.Scorri(sender, e, null);

        private void BtnRicarica_Click(object sender, RoutedEventArgs e)
        {
            if (_tabella is null) return;
            Griglia.CancelEdit(DataGridEditingUnit.Row);
            if (Carica(_tabella)) Mostra("Dati riletti dal file.");
        }

        private void BtnNuovaRiga_Click(object sender, RoutedEventArgs e)
        {
            if (_editor is not { } editor || _tabella is not { } tabella || SalvaPendenti() is null) return;

            long chiave = 0;
            if (!Prova("Riga non aggiunta", () => chiave = editor.Aggiungi(tabella)) || !Carica(tabella)) return;
            Griglia.SelectedItem = Griglia.Items.Cast<DataRowView>().FirstOrDefault(r => (long)r[EditorTabelle.Chiave] == chiave);
            if (Griglia.SelectedItem is not null) Griglia.ScrollIntoView(Griglia.SelectedItem);
            Mostra("Riga aggiunta in fondo: compilala e premi «Salva Modifiche».");
            DatiCambiati?.Invoke();
        }

        private void BtnEliminaRiga_Click(object sender, RoutedEventArgs e)
        {
            if (_editor is not { } editor || _tabella is not { } tabella) return;
            if (Griglia.SelectedItem is not DataRowView selezionata)
            {
                Mostra("Seleziona la riga da eliminare.", errore: true);
                return;
            }

            long chiave = (long)selezionata[EditorTabelle.Chiave];
            if (SalvaPendenti(tranne: chiave) is null) return;
            if (!Prova("Riga non eliminata", () => editor.Elimina(tabella, chiave)) || !Carica(tabella)) return;
            Mostra("Riga eliminata.");
            DatiCambiati?.Invoke();
        }

        private void BtnSalva_Click(object sender, RoutedEventArgs e)
        {
            if (SalvaPendenti() is not { } righe || (_daRileggere && !Rileggi(_tabella!))) return;
            Mostra(righe switch { 0 => "Nessuna modifica da salvare.", 1 => "Salvata 1 riga.", _ => $"Salvate {righe} righe." });
        }

        // ------------------------------------------------------------------ lavoro

        private bool Carica(string tabella)
        {
            if (_editor is not { } editor) return false;
            return Prova("Tabella non letta", () =>
            {
                Griglia.ItemsSource = editor.Leggi(tabella).DefaultView;
                _tabella = tabella;
                _daRileggere = false;
            });
        }

        /// <summary>Come <see cref="Carica"/>, tenendo selezionata la stessa riga.</summary>
        private bool Rileggi(string tabella)
        {
            object? selezionata = (Griglia.SelectedItem as DataRowView)?[EditorTabelle.Chiave];
            if (!Carica(tabella)) return false;
            if (selezionata is long chiave)
                Griglia.SelectedItem = Griglia.Items.Cast<DataRowView>().FirstOrDefault(r => (long)r[EditorTabelle.Chiave] == chiave);
            return true;
        }

        /// <summary>Salva ciò che è stato scritto nella griglia.</summary>
        /// <param name="tranne">Una riga che sta per essere eliminata: le sue modifiche si lasciano perdere.</param>
        /// <returns>Le righe salvate; null se non è riuscito, e il motivo è già a video.</returns>
        private int? SalvaPendenti(long? tranne = null)
        {
            if (_editor is not { } editor || Dati is not { } dati) return 0;

            if (tranne is { } chiave)
            {
                Griglia.CancelEdit(DataGridEditingUnit.Row);
                dati.Rows.Cast<DataRow>().FirstOrDefault(r => (long)r[EditorTabelle.Chiave] == chiave)?.RejectChanges();
            }
            else if (!Griglia.CommitEdit(DataGridEditingUnit.Row, exitEditingMode: true))
            {
                Mostra("Una cella contiene un valore non valido (il treno è un numero): correggila o premi Esc.", errore: true);
                return null;
            }

            int righe = 0;
            if (!Prova("Modifiche non salvate", () => righe = editor.Salva(dati))) return null;
            if (righe > 0) DatiCambiati?.Invoke();
            return righe;
        }

        /// <summary>Esegue un'operazione sul database; se non riesce lo dice sotto i pulsanti e registra il dettaglio.</summary>
        private bool Prova(string seNonRiesce, Action azione)
        {
            try
            {
                azione();
                return true;
            }
            catch (SqliteException ex) when (ex.SqliteErrorCode == 19) // SQLITE_CONSTRAINT: un valore da correggere, non un'anomalia
            {
                Mostra($"{seNonRiesce}: {SpiegaVincolo(ex)}", errore: true);
            }
            catch (InvalidDataException ex) // una regola dei treni: anche questo è da correggere
            {
                Mostra($"{seNonRiesce}: {ex.Message}", errore: true);
            }
            catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException)
            {
                _registraAnomalia?.Invoke($"IMC Fiorenza, Sviluppo › Database: {seNonRiesce}", ex);
                Mostra($"{seNonRiesce}: {ex.Message}", errore: true);
            }

            return false;
        }

        private static string SpiegaVincolo(SqliteException ex) => ex.SqliteExtendedErrorCode switch
        {
            2067 => "esiste già una riga con lo stesso tipo e lo stesso treno.", // SQLITE_CONSTRAINT_UNIQUE
            1299 => "tipo e treno non possono restare vuoti.",                   // SQLITE_CONSTRAINT_NOTNULL
            _ => ex.Message,
        };

        private void Mostra(string testo, bool errore = false)
        {
            TxtEsito.Text = testo;
            TxtEsito.SetResourceReference(TextBlock.ForegroundProperty, errore ? "BrushPericolo" : "BrushSuccesso");
            TxtEsito.Visibility = Visibility.Visible;
        }

        // ------------------------------------------------------------------ colonne

        /// <summary>I nomi delle colonne sono quelli del database; la chiave non si modifica e le note prendono lo spazio che resta.</summary>
        private void Griglia_AutoGeneratingColumn(object? sender, DataGridAutoGeneratingColumnEventArgs e)
        {
            // In un'intestazione WPF il trattino basso è il segno del tasto di scelta rapida: sparirebbe.
            e.Column.Header = e.PropertyName.Replace('_', ' ');
            e.Column.IsReadOnly = e.PropertyName == EditorTabelle.Chiave;
            e.Column.Width = e.PropertyName switch
            {
                EditorTabelle.Chiave => new DataGridLength(64),
                "treno" => new DataGridLength(80),
                "tipo" => new DataGridLength(130),
                "software" => new DataGridLength(280),
                _ => new DataGridLength(1, DataGridLengthUnitType.Star),
            };

            if (e.PropertyName == "note" && e.Column is DataGridTextColumn note)
            {
                var stile = new Style(typeof(TextBlock), note.ElementStyle);
                stile.Setters.Add(new Setter(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis));
                stile.Setters.Add(new Setter(ToolTipProperty, new Binding(e.PropertyName)));
                note.ElementStyle = stile;
            }
        }
    }
}
