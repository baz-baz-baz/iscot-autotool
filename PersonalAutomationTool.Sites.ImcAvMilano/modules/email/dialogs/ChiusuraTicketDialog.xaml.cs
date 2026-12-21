using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using PersonalAutomationTool.Sites.ImcAvMilano.Modules.Email.Trains;
using PersonalAutomationTool.Sites.ImcAvMilano.Core;

namespace PersonalAutomationTool.Sites.ImcAvMilano.Modules.Email.Dialogs
{
    public class TicketInputModel : INotifyPropertyChanged
    {
        private string _selectedLoco = string.Empty;
        public string SelectedLoco
        {
            get => _selectedLoco;
            set { _selectedLoco = value; OnPropertyChanged(nameof(SelectedLoco)); }
        }

        private ObservableCollection<string> _availableLocos = [];
        public ObservableCollection<string> AvailableLocos
        {
            get => _availableLocos;
            set { _availableLocos = value; OnPropertyChanged(nameof(AvailableLocos)); }
        }

        private string _avviso = string.Empty;
        public string Avviso
        {
            get => _avviso;
            set { _avviso = value; OnPropertyChanged(nameof(Avviso)); }
        }

        private string _dataOra = string.Empty;
        public string DataOra
        {
            get => _dataOra;
            set { _dataOra = value; OnPropertyChanged(nameof(DataOra)); }
        }

        private string _avaria = string.Empty;
        public string Avaria
        {
            get => _avaria;
            set { _avaria = value; OnPropertyChanged(nameof(Avaria)); }
        }

        private string _intervento = string.Empty;
        public string Intervento
        {
            get => _intervento;
            set { _intervento = value; OnPropertyChanged(nameof(Intervento)); }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
        protected virtual void OnPropertyChanged(string propertyName)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }

    public class LocoGroupModel : INotifyPropertyChanged
    {
        private string _groupLocoName = string.Empty;
        public string GroupLocoName
        {
            get => _groupLocoName;
            set { _groupLocoName = value; OnPropertyChanged(nameof(GroupLocoName)); }
        }

        private bool _isCopyFromFirstVisible = false;
        public bool IsCopyFromFirstVisible
        {
            get => _isCopyFromFirstVisible;
            set { _isCopyFromFirstVisible = value; OnPropertyChanged(nameof(IsCopyFromFirstVisible)); }
        }

        private ObservableCollection<TicketInputModel> _inputs = [];
        public ObservableCollection<TicketInputModel> Inputs
        {
            get => _inputs;
            set { _inputs = value; OnPropertyChanged(nameof(Inputs)); }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
        protected virtual void OnPropertyChanged(string propertyName)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }

    public partial class ChiusuraTicketDialog : Window
    {
        [System.Text.RegularExpressions.GeneratedRegex(@"\b\d{6}\b")]
        private static partial System.Text.RegularExpressions.Regex SixDigitsRegex();

        [System.Text.RegularExpressions.GeneratedRegex(@"\bBISTANDARD\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase)]
        private static partial System.Text.RegularExpressions.Regex BistandardRegex();

        public ObservableCollection<LocoGroupModel> LocoGroups { get; set; } = [];
        public ObservableCollection<string> TrainShortcuts { get; set; } = [];

        /// <summary>
        /// Macro della colonna "Avaria Segnalata": i testi delle scadenze della sola flotta aperta
        /// (<see cref="CatalogoMacroAvaria.PerFlotta"/>, PROJECT_MEMORY.md §6.1-septuagies-bis e §6.1-septuagies-quater).
        /// </summary>
        public ObservableCollection<MacroAvaria> AvariaShortcuts { get; } = [];

        public string TipoInterventoSelezionato { get; private set; } = string.Empty;

        // Cartella e prefisso ND si possono cambiare dall'intestazione: non più readonly.
        private string _cartella;
        private readonly string _trainType;
        private bool _isNd;
        private readonly string _actionType;

        /// <summary>La flotta di EMAIL a cui appartiene <see cref="_trainType"/>; null per un tipo sconosciuto (intestazione nascosta).</summary>
        private readonly FlottaEmail? _flotta;

        /// <summary>Falso durante la costruzione: la ComboBox delle cartelle cambia selezione mentre viene riempita.</summary>
        private bool _inizializzato;

        /// <summary>Vero mentre si rimette la cartella precedente dopo un "No" al cambio cartella.</summary>
        private bool _ripristinoCartella;

        public ChiusuraTicketDialog(string cartella = "", string trainType = "", bool isNd = false, string actionType = "Chiusura Ticket")
            : this(cartella, trainType, isNd, actionType, ShortcutsManager.GetShortcutsForTrain)
        {
        }

        /// <summary>
        /// Apertura diretta dalla griglia delle flotte: nessuna cartella indicata, quindi viene scelta la più recente
        /// della flotta; prefisso ND spento, come nelle vecchie sotto-viste all'apertura.
        /// </summary>
        internal ChiusuraTicketDialog(FlottaEmail flotta)
            : this(flotta, ShortcutsManager.GetShortcutsForTrain)
        {
        }

        internal ChiusuraTicketDialog(FlottaEmail flotta, Func<string, List<string>> leggiScorciatoie)
            : this(string.Empty, flotta.TrainType, false, FlotteEmail.AzioneChiusuraTicket, leggiScorciatoie)
        {
        }

        /// <param name="leggiScorciatoie">
        /// Nomi delle macro di "Descrizione Intervento" per treno: <see cref="ShortcutsManager.GetShortcutsForTrain"/>
        /// nell'applicazione; nei test un elenco fisso, per non leggere né creare il vero <c>shortcuts.json</c>.
        /// </param>
        internal ChiusuraTicketDialog(string cartella, string trainType, bool isNd, string actionType, Func<string, List<string>> leggiScorciatoie)
        {
            InitializeComponent();
            _trainType = trainType;
            _isNd = isNd;
            _actionType = actionType;
            _flotta = FlotteEmail.DaTrainType(trainType);
            _cartella = PreparaIntestazione(cartella, isNd);

            LoadCacheOrPopulate(_cartella);

            DataContext = this;
            PopulateShortcuts(trainType, leggiScorciatoie);
            PopulateAvariaShortcuts();
            _inizializzato = true;
        }

        /// <summary>Cartella di LOG &amp; DUMP su cui lavora la finestra in questo momento.</summary>
        internal string CartellaSelezionata => _cartella;

        /// <summary>Stato attuale del prefisso ND dell'oggetto.</summary>
        internal bool PrefissoNd => _isNd;

        /// <summary>
        /// Riempie l'intestazione per la flotta: cartelle della flotta con la più recente selezionata (o quella
        /// passata dalla sotto-vista ETR1000 I-F), interruttore ND solo dove esisteva. Restituisce la cartella scelta.
        /// </summary>
        private string PreparaIntestazione(string cartella, bool isNd)
        {
            if (_flotta is null)
            {
                PnlIntestazione.Visibility = Visibility.Collapsed;
                return cartella;
            }

            PnlIntestazione.Visibility = Visibility.Visible;
            TxtFlotta.Text = $"Chiusura Ticket {_flotta.Etichetta}";
            TrainViewHelper.LoadCartelle(CmbCartella, _flotta);

            if (!string.IsNullOrWhiteSpace(cartella))
            {
                var nomi = (CmbCartella.ItemsSource as IEnumerable<string>)?.ToList() ?? [];
                if (!nomi.Contains(cartella, StringComparer.OrdinalIgnoreCase))
                {
                    nomi.Insert(0, cartella);
                    CmbCartella.ItemsSource = nomi;
                }
                CmbCartella.SelectedItem = nomi.First(n => n.Equals(cartella, StringComparison.OrdinalIgnoreCase));
            }

            PnlPrefissoNd.Visibility = _flotta.HaPrefissoNd ? Visibility.Visible : Visibility.Collapsed;
            ChkPrefissoNd.IsChecked = isNd;
            TrainViewHelper.SetNdCheckboxState(TxtPrefissoNd, isNd);

            return CmbCartella.SelectedItem as string ?? cartella;
        }

        private void LoadCacheOrPopulate(string cartella)
        {
            if (_actionType == "Log Dump")
            {
                try
                {
                    string baseLogDump = PersonalAutomationTool.Sites.ImcAvMilano.Core.AppConfig.LogAndDumpFolder;
                    string fullPath = Path.Combine(baseLogDump, cartella);
                    string cacheFile = Path.Combine(fullPath, "info_ticket.json");

                    if (File.Exists(cacheFile))
                    {
                        string json = File.ReadAllText(cacheFile);
                        var cachedGroups = JsonSerializer.Deserialize<ObservableCollection<LocoGroupModel>>(json);
                        if (cachedGroups != null && cachedGroups.Count > 0)
                        {
                            LocoGroups = cachedGroups;
                            return;
                        }
                    }
                }
                catch { }
            }
            
            PopulateLocos(cartella);
        }

        private void PopulateShortcuts(string trainType, Func<string, List<string>> leggiScorciatoie)
        {
            var shortcuts = leggiScorciatoie(trainType);
            TrainShortcuts.Clear();
            foreach (var s in shortcuts)
            {
                TrainShortcuts.Add(s);
            }
        }

        /// <summary>Le macro di "Avaria Segnalata" della sola flotta aperta; nessuna, e la sezione sparisce.</summary>
        private void PopulateAvariaShortcuts()
        {
            AvariaShortcuts.Clear();
            foreach (var macro in CatalogoMacroAvaria.PerFlotta(_flotta))
            {
                AvariaShortcuts.Add(macro);
            }
            SezioneMacroAvaria.Visibility = AvariaShortcuts.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        /// <summary>
        /// Cambio di cartella dall'intestazione: le locomotive dipendono dalla cartella, quindi i riquadri vengono
        /// ricostruiti. Se il tecnico ha già scritto qualcosa, prima si chiede conferma; con "No" torna la cartella
        /// di prima e non si perde nulla.
        /// </summary>
        private void CmbCartella_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_inizializzato || _ripristinoCartella) return;

            string nuova = CmbCartella.SelectedItem as string ?? string.Empty;
            if (nuova == _cartella) return;

            if (HaDatiInseriti(LocoGroups) &&
                MessageBox.Show("Cambiando cartella, i dati già inseriti in questa finestra andranno persi.\nContinuare?",
                    "Cambio cartella", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            {
                _ripristinoCartella = true;
                try { CmbCartella.SelectedItem = _cartella; }
                finally { _ripristinoCartella = false; }
                return;
            }

            CambiaCartella(nuova);
        }

        /// <summary>Lavora su un'altra cartella: riquadri ricostruiti dalle sue locomotive.</summary>
        internal void CambiaCartella(string cartella)
        {
            _cartella = cartella;
            LocoGroups.Clear();
            PopulateLocos(cartella);
        }

        /// <summary>Vero se in almeno un riquadro c'è un campo compilato (spazi esclusi).</summary>
        internal static bool HaDatiInseriti(IEnumerable<LocoGroupModel> gruppi) =>
            gruppi.SelectMany(g => g.Inputs).Any(i =>
                !string.IsNullOrWhiteSpace(i.Avviso) ||
                !string.IsNullOrWhiteSpace(i.DataOra) ||
                !string.IsNullOrWhiteSpace(i.Avaria) ||
                !string.IsNullOrWhiteSpace(i.Intervento));

        private void ChkPrefissoNd_Checked(object sender, RoutedEventArgs e)
        {
            _isNd = true;
            TrainViewHelper.SetNdCheckboxState(TxtPrefissoNd, true);
        }

        private void ChkPrefissoNd_Unchecked(object sender, RoutedEventArgs e)
        {
            _isNd = false;
            TrainViewHelper.SetNdCheckboxState(TxtPrefissoNd, false);
        }

        private void PopulateLocos(string cartella)
        {
            var locos = new HashSet<string>();

            try
            {
                if (!string.IsNullOrWhiteSpace(cartella))
                {
                    string baseLogDump = PersonalAutomationTool.Sites.ImcAvMilano.Core.AppConfig.LogAndDumpFolder;
                    string fullPath = Path.Combine(baseLogDump, cartella);

                    if (Directory.Exists(fullPath))
                    {
                        var subDirs = Directory.GetDirectories(fullPath);
                        foreach (var dir in subDirs)
                        {
                            string dirName = Path.GetFileName(dir);
                            if (dirName.Contains(" LOG "))
                            {
                                var parts = dirName.Split(" LOG ", StringSplitOptions.None);
                                if (parts.Length > 1)
                                {
                                    var subParts = parts[1].Split(' ', StringSplitOptions.RemoveEmptyEntries);
                                    if (subParts.Length >= 3)
                                    {
                                        int locoIndex = 2;
                                        // If train is "ETR1000 I-F" or "ETR1000 FH", the loco is shifted by one
                                        if (subParts[1].Equals("I-F", StringComparison.OrdinalIgnoreCase) || subParts[1].Equals("FH", StringComparison.OrdinalIgnoreCase))
                                        {
                                            locoIndex = 3;
                                        }

                                        // If date is missing after LOG, train might be at index 0
                                        if (!SixDigitsRegex().IsMatch(subParts[0]))
                                        {
                                            locoIndex--;
                                        }

                                        if (locoIndex < subParts.Length)
                                        {
                                            string locoString = subParts[locoIndex];
                                            var splittedLocos = locoString.Split('-', StringSplitOptions.RemoveEmptyEntries);
                                            foreach (var s in splittedLocos)
                                            {
                                                string cleanLoco = s.Trim();
                                                cleanLoco = BistandardRegex().Replace(cleanLoco, "").Trim();
                                                if (cleanLoco.Contains(' '))
                                                {
                                                    cleanLoco = cleanLoco.Split(' ', StringSplitOptions.RemoveEmptyEntries)[0];
                                                }
                                                if (!string.IsNullOrEmpty(cleanLoco))
                                                {
                                                    locos.Add(cleanLoco);
                                                }
                                            }
                                        }
                                    }
                                }
                            }
                        }
                    }

                    if (locos.Count == 0)
                    {
                        var parts = cartella.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                        var dateMatch = SixDigitsRegex().Match(cartella);
                        string trainNumber = "";
                        
                        if (dateMatch.Success)
                        {
                            int dateIndex = Array.IndexOf(parts, dateMatch.Value);
                            int locoStartIndex = 1;
                            if (parts.Length > 1 && (parts[1].Equals("I-F", StringComparison.OrdinalIgnoreCase) || parts[1].Equals("FH", StringComparison.OrdinalIgnoreCase)))
                                locoStartIndex = 2;
                            
                            if (dateIndex > locoStartIndex)
                            {
                                trainNumber = string.Join(" ", parts.Skip(locoStartIndex).Take(dateIndex - locoStartIndex));
                            }
                        }
                        else 
                        {
                            int locoStartIndex = 1;
                            if (parts.Length > 1 && (parts[1].Equals("I-F", StringComparison.OrdinalIgnoreCase) || parts[1].Equals("FH", StringComparison.OrdinalIgnoreCase)))
                                locoStartIndex = 2;
                            if (parts.Length > locoStartIndex)
                                trainNumber = parts[locoStartIndex];
                        }
                        
                        if (!string.IsNullOrEmpty(trainNumber))
                        {
                            if (trainNumber.Contains('-'))
                            {
                                var splitted = trainNumber.Split('-');
                                foreach (var s in splitted) 
                                {
                                    string cleanLoco = s.Trim();
                                    if (cleanLoco.Contains(' '))
                                    {
                                        cleanLoco = cleanLoco.Split(' ', StringSplitOptions.RemoveEmptyEntries)[0];
                                    }
                                    if (!string.IsNullOrEmpty(cleanLoco)) locos.Add(cleanLoco);
                                }
                            }
                            else
                            {
                                string cleanLoco = trainNumber.Trim();
                                if (cleanLoco.Contains(' '))
                                {
                                    cleanLoco = cleanLoco.Split(' ', StringSplitOptions.RemoveEmptyEntries)[0];
                                }
                                if (!string.IsNullOrEmpty(cleanLoco)) locos.Add(cleanLoco);
                            }
                        }
                    }
                }
            }
            catch (Exception) { }

            var list = locos.ToList();
            list.Sort();

            if (list.Count > 0)
            {
                bool isFirst = true;
                foreach (var loco in list)
                {
                    var group = new LocoGroupModel { 
                        GroupLocoName = loco,
                        IsCopyFromFirstVisible = !isFirst
                    };
                    isFirst = false;
                    var model = new TicketInputModel
                    {
                        AvailableLocos = new ObservableCollection<string>(list),
                        SelectedLoco = loco
                    };
                    group.Inputs.Add(model);
                    LocoGroups.Add(group);
                }
            }
            else
            {
                var group = new LocoGroupModel { GroupLocoName = "Sconosciuta" };
                group.Inputs.Add(new TicketInputModel
                {
                    AvailableLocos = []
                });
                LocoGroups.Add(group);
            }
        }

        private void BtnAddSpecificSection_Click(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement element && element.DataContext is LocoGroupModel groupModel)
            {
                var firstInput = groupModel.Inputs.FirstOrDefault();
                var newModel = new TicketInputModel
                {
                    AvailableLocos = firstInput?.AvailableLocos ?? [],
                    SelectedLoco = groupModel.GroupLocoName
                };
                groupModel.Inputs.Add(newModel);
            }
        }

        private void BtnCopyFromFirst_Click(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement element && element.DataContext is LocoGroupModel currentGroup)
            {
                var firstGroup = LocoGroups.FirstOrDefault();
                if (firstGroup != null && firstGroup != currentGroup)
                {
                    currentGroup.Inputs.Clear();
                    foreach (var input in firstGroup.Inputs)
                    {
                        var newModel = new TicketInputModel
                        {
                            AvailableLocos = input.AvailableLocos,
                            SelectedLoco = currentGroup.GroupLocoName,
                            Avviso = input.Avviso,
                            DataOra = input.DataOra,
                            Avaria = input.Avaria,
                            Intervento = input.Intervento
                        };
                        currentGroup.Inputs.Add(newModel);
                    }
                }
            }
        }

        private static readonly HashSet<string> _standardTrainTypes = new(StringComparer.OrdinalIgnoreCase)
            { "ETR1000", "ETR1000IF", "ETR1001FH" };

        private static string GetMacroText(string macroName, string trainType)
        {
            if (trainType == "E404P")
            {
                return macroName switch
                {
                    "Nulla Riscontrato" => "Dai controlli statici effettuati non si riscontrano anomalie al SSB. Eseguite prove con esito positivo come da check-list allegata.",
                    "Nulla Riscontrato Dati" => "Dai controlli statici effettuati non si riscontrano anomalie al SSB. Eseguito scarico dati diagnostici per analisi da parte dell'ingegneria. Eseguite prove con esito positivo come da check-list allegata.",
                    "Sost. Componente" => "Dai controlli Statici effettuati si rende necessaria la sostituzione XXX. Dopo la sostituzione non emergono ulteriori anomalie al SSB. Eseguito scarico dati per analisi da parte dell'ingegneria HR-STS. Eseguite prove con esito positivo come da Check List allegata",
                    "SIM-GIT" => "Dai controlli statici effettuati non si riscontrano anomalie al SSB. Eseguiti controlli con SIM-GIT con esito positivo. Eseguiti controlli con esito positivo come da Checklist allegata",
                    "SIM-GIT con Dati" => "Dai controlli statici effettuati non si riscontrano anomalie al SSB. Eseguiti controlli con SIM-GIT con esito positivo. Eseguito scarico dati diagnostici per ingegneria.  Eseguiti controlli con esito positivo come da Checklist allegata.",
                    _ => macroName
                };
            }

            // ETR700, ETR1000, ETR1000IF, ETR1001FH condividono lo stesso testo
            if (trainType == "ETR700" || _standardTrainTypes.Contains(trainType))
            {
                return macroName switch
                {
                    "Nulla Riscontrato" => "Dai controlli statici effettuati non si riscontrano anomalie al SSB. Con riferimento al SSB il treno è conforme all'esercizio commerciale",
                    "Nulla Riscontrato Dati" => "Dai controlli statici effettuati non si riscontrano anomalie al SSB. Eseguito scarico dati. Con riferimento al SSB, il treno è conforme all'esercizio commerciale.",
                    "Sost. Componente" => "Dai controlli Statici effettuati si rende necessaria la sostituzione XXX. Dopo la sostituzione non emergono ulteriori anomalie al SSB. Eseguito scarico dati. Con riferimento al SSB, il treno è conforme all'esercizio commerciale.",
                    "SIM-GIT" => "Dai controlli statici effettuati non si riscontrano anomalie al SSB. Eseguiti controlli con SIM-GIT con esito positivo. Con riferimento al SSB il treno è conforme all'esercizio commerciale.",
                    "SIM-GIT con Dati" => "Dai controlli statici effettuati non si riscontrano anomalie al SSB. Eseguiti controlli con SIM-GIT con esito positivo. Eseguito scarico dati diagnostici per ingegneria. Con ferimento al SSB il treno è conforme all'esercizio commerciale.",
                    _ => macroName
                };
            }

            return macroName;
        }

        private void BtnInserisciIntervento_Click(object sender, RoutedEventArgs e)
        {
            // Il bottone ora ha come DataContext direttamente la stringa (grazie all'ItemsControl)
            string textToInsert = "";
            if (sender is Button btn)
            {
                if (btn.Tag is string t)
                {
                    textToInsert = t;
                }
                else if (btn.DataContext is string d)
                {
                    textToInsert = GetMacroText(d, _trainType);
                }
            }

            if (!string.IsNullOrEmpty(textToInsert))
            {
                if (System.Windows.Input.Keyboard.FocusedElement is TextBox focusedElement && focusedElement.Tag is string tagString && tagString.Contains(TagCasellaIntervento))
                {
                    InserisciNellaCasella(focusedElement, textToInsert);
                }
                else
                {
                    MessageBox.Show("Seleziona prima la casella di testo 'Descrizione Intervento' in cui vuoi inserire il testo.", "Attenzione", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            }
        }

        // Le caselle si riconoscono dal testo d'esempio (Tag) dello XAML, come da sempre per "Descrizione Intervento".
        internal const string TagCasellaIntervento = "Dettagli intervento";
        internal const string TagCasellaAvaria = "Descrizione avaria";

        /// <summary>
        /// Macro di "Avaria Segnalata" (Sprint 58, PROJECT_MEMORY.md §6.1-septuagies-bis): stesso meccanismo delle
        /// macro di "Descrizione Intervento" — il testo entra alla posizione del cursore della casella "Avaria
        /// Segnalata" attiva; senza una casella attiva, avviso. Poi, se la "Descrizione Intervento" dello stesso
        /// riquadro è vuota, la completa con il testo che il vecchio pulsante di scadenza scriveva lì.
        /// </summary>
        private void BtnInserisciAvaria_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button { DataContext: MacroAvaria macro }) return;

            if (System.Windows.Input.Keyboard.FocusedElement is TextBox casella && casella.Tag is string tag && tag.Contains(TagCasellaAvaria))
            {
                InserisciNellaCasella(casella, macro.TestoAvaria);
                if (casella.DataContext is TicketInputModel riquadro)
                {
                    CatalogoMacroAvaria.CompletaIntervento(riquadro, macro);
                }
            }
            else
            {
                MessageBox.Show("Seleziona prima la casella di testo 'Avaria Segnalata' in cui vuoi inserire il testo.", "Attenzione", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        /// <summary>Inserisce il testo di una macro nella casella, alla posizione del cursore (<see cref="InserimentoMacro"/>).</summary>
        private static void InserisciNellaCasella(TextBox casella, string testo)
        {
            var (nuovoTesto, cursore) = InserimentoMacro.Inserisci(casella.Text, casella.SelectionStart, testo);
            casella.Text = nuovoTesto;
            casella.SelectionStart = cursore;
            casella.Focus();
        }

        private void BtnRemoveSection_Click(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement element && element.DataContext is TicketInputModel inputModel)
            {
                foreach (var group in LocoGroups.ToList())
                {
                    if (group.Inputs.Remove(inputModel))
                    {
                        // Se era l'ultimo riquadro per questa locomotiva, eliminiamo l'intera riga
                        if (group.Inputs.Count == 0)
                        {
                            LocoGroups.Remove(group);
                        }
                        break;
                    }
                }
            }
        }

        private void InnerScrollViewer_PreviewMouseWheel(object sender, System.Windows.Input.MouseWheelEventArgs e)
        {
            if (sender is System.Windows.Controls.ScrollViewer scv)
            {
                if (System.Windows.Input.Keyboard.Modifiers == System.Windows.Input.ModifierKeys.Shift)
                {
                    scv.ScrollToHorizontalOffset(scv.HorizontalOffset - e.Delta);
                    e.Handled = true;
                    return;
                }

                if (scv.ScrollableWidth > 0)
                {
                    // Se andiamo verso sinistra (Delta > 0) e siamo già all'inizio, facciamo scroll verticale
                    if (e.Delta > 0 && scv.HorizontalOffset == 0)
                    {
                        BubbleScroll(scv, e);
                        return;
                    }
                    // Se andiamo verso destra (Delta < 0) e siamo già alla fine, facciamo scroll verticale
                    if (e.Delta < 0 && scv.HorizontalOffset >= scv.ScrollableWidth)
                    {
                        BubbleScroll(scv, e);
                        return;
                    }

                    // Altrimenti trasformiamo lo scroll verticale in orizzontale
                    // Molto comodo per scorrere tra gli avvisi usando la rotellina classica o le gesture verticali
                    scv.ScrollToHorizontalOffset(scv.HorizontalOffset - e.Delta);
                    e.Handled = true;
                }
                else
                {
                    // Nessuno spazio orizzontale, scroll verticale classico
                    BubbleScroll(scv, e);
                }
            }
        }

        private static void BubbleScroll(System.Windows.Controls.ScrollViewer scv, System.Windows.Input.MouseWheelEventArgs e)
        {
            e.Handled = true;
            var eventArg = new System.Windows.Input.MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta)
            {
                RoutedEvent = UIElement.MouseWheelEvent,
                Source = scv
            };
            var parent = ((FrameworkElement)scv).Parent as UIElement;
            parent?.RaiseEvent(eventArg);
        }

        private void BtnConferma_Click(object sender, RoutedEventArgs e)
        {
            SaveCache();
            PersonalAutomationTool.Sites.ImcAvMilano.Modules.Email.EmailService.GenerateChiusuraTicketEmail(_cartella, _trainType, LocoGroups, _isNd, _actionType);
            DialogResult = true;
            Close();
        }

        public void SaveCache()
        {
            try
            {
                string baseLogDump = PersonalAutomationTool.Sites.ImcAvMilano.Core.AppConfig.LogAndDumpFolder;
                string fullPath = Path.Combine(baseLogDump, _cartella);
                string cacheFile = Path.Combine(fullPath, "info_ticket.json");

                string json = JsonSerializer.Serialize(LocoGroups);
                File.WriteAllText(cacheFile, json);
            }
            catch { }
        }

        private void BtnAnnulla_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }
    }
}
