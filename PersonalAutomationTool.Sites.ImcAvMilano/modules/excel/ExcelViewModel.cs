using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Input;
using ClosedXML.Excel;
using PersonalAutomationTool.Sites.ImcAvMilano.Core;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.Eventi;
using PersonalAutomationTool.Sites.ImcAvMilano.Modules.Email.Dialogs;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.Attivita;
using PersonalAutomationTool.Shell.Infrastruttura;
using PersonalAutomationTool.Sites.ImcAvMilano;

namespace PersonalAutomationTool.Sites.ImcAvMilano.Modules.Excel
{
    public partial class ExcelViewModel : ViewModelBase, IDisposable
    {
        private static readonly char[] TechNameSeparators = [' ', '-', '_'];
        private static readonly char[] SwVersionSeparators = [' ', '_'];

        /// <summary>
        /// Campi evidenziati in giallo nel form. Era un array allocato dentro il ciclo sulle colonne
        /// (una nuova istanza per ognuna delle ~26 colonne, a ogni caricamento del report).
        /// </summary>
        private static readonly string[] ImportantKeywords = [
            "DATA CHIAMATA", "SITO INTERVENTO", "SITO", "TICKET", "N. ODL", "Cliente",
            "DATA INTERVENTO", "Inizio", "Fine", "ROTABILE", "SN", "LOCO",
            "Tipologia", "AVARIA SEGNALATA", "CATEGORIA AVARIA", "Scarico Dati",
            "Descrizione intervento effettuato", "TECNICO ASTS", "VERSIONE SW", "TECNICO HRSTS", "SW Installato"
        ];

        public List<string> Trains { get; } =
        [
            "E404P",
            "ETR700",
            "ETR1000 / 1000FH",
            "ETR1000 I-F"
        ];

        private string? _selectedTrain;
        public string? SelectedTrain
        {
            get => _selectedTrain;
            set
            {
                if (SetProperty(ref _selectedTrain, value))
                {
                    UpdateFolders();
                }
            }
        }

        public ObservableCollection<string> AvailableFolders { get; } = [];

        private string? _selectedFolder;
        public string? SelectedFolder
        {
            get => _selectedFolder;
            set
            {
                if (SetProperty(ref _selectedFolder, value) && !_caricamentoSospeso)
                {
                    _ = CheckAndLoadExistingReportAsync();
                }
            }
        }

        public ObservableCollection<ExcelFieldViewModel> FormFields { get; } = [];

        public ICommand SpostaReportCommand { get; }
        public ICommand ScriviReportCommand { get; }
        public ICommand RiportaReportCommand { get; }
        public ICommand PulisciCampiCommand { get; }

        private bool _isLoading;
        public bool IsLoading
        {
            get => _isLoading;
            set => SetProperty(ref _isLoading, value);
        }

        private string _loadingMessage = "Caricamento...";
        public string LoadingMessage
        {
            get => _loadingMessage;
            set => SetProperty(ref _loadingMessage, value);
        }

        private string? _reportCorrente;

        /// <summary>Il Report Interventi caricato; ogni cambio aggiorna nome e posizione mostrati dalla scheda.</summary>
        private string? ReportCorrente
        {
            get => _reportCorrente;
            set
            {
                if (!SetProperty(ref _reportCorrente, value)) return;
                OnPropertyChanged(nameof(NomeReport));
                OnPropertyChanged(nameof(PosizioneReport));
                OnPropertyChanged(nameof(HaReport));
            }
        }

        /// <summary>Nome del file del report caricato, o un invito a sceglierne uno.</summary>
        public string NomeReport => ReportCorrente is null ? "Nessun report caricato" : Path.GetFileName(ReportCorrente);

        /// <summary>Dove si trova il report caricato.</summary>
        public string PosizioneReport => ReportCorrente is null
            ? "Il report si cerca nella cartella dell'intervento, in LOG & DUMP e nella cartella Hitachi."
            : Path.GetDirectoryName(ReportCorrente) ?? string.Empty;

        public bool HaReport => ReportCorrente is not null;

        // ------------------------------------------------------------------
        // Scheda "Report Excel" di Interventi (§6.1-septuagies-quater di PROJECT_MEMORY.md)
        // ------------------------------------------------------------------

        /// <summary>Vero mentre <see cref="MostraIntervento"/> cambia sezione: il report si legge una volta sola, dopo.</summary>
        private bool _caricamentoSospeso;

        private bool _sezioneDisponibile = true;
        /// <summary>La flotta dell'intervento ha un Report Interventi (non ETR421, ETR521, ETR522).</summary>
        public bool SezioneDisponibile { get => _sezioneDisponibile; private set => SetProperty(ref _sezioneDisponibile, value); }

        /// <summary>La sezione del report (una di <see cref="Trains"/>) di una cartella madre; null se nessuna.</summary>
        internal static string? SezionePerCartella(string? nomeCartella)
        {
            if (string.IsNullOrWhiteSpace(nomeCartella)) return null;
            string[] sezioni = ["E404P", "ETR700", "ETR1000 I-F", "ETR1000 / 1000FH"];
            return sezioni.FirstOrDefault(s => MatchesTrain(nomeCartella, s));
        }

        /// <summary>
        /// Mostra il report dell'intervento scelto in Interventi: sezione e cartella dall'intervento, con una sola
        /// lettura del report. Lo stesso intervento già a video non rilegge nulla.
        /// </summary>
        public void MostraIntervento(string? nomeCartella)
        {
            string? sezione = SezionePerCartella(nomeCartella);
            SezioneDisponibile = sezione is not null;
            if (sezione is null)
            {
                _caricamentoSospeso = true;
                try
                {
                    SelectedTrain = null;
                    SelectedFolder = null;
                }
                finally { _caricamentoSospeso = false; }
                FormFields.Clear();
                ReportCorrente = null;
                return;
            }

            if (SelectedTrain == sezione && SelectedFolder == nomeCartella) return;

            _caricamentoSospeso = true;
            try { SelectedTrain = sezione; }
            finally { _caricamentoSospeso = false; }

            if (SelectedFolder == nomeCartella) _ = CheckAndLoadExistingReportAsync();
            else SelectedFolder = nomeCartella;
        }

        /// <summary>
        /// Vero mentre è in corso un'operazione che scrive o sposta il file del report
        /// (<c>Scrivi report</c>, <c>Sposta report</c>, <c>Riporta report</c>). Blocca
        /// <see cref="CheckAndLoadExistingReportAsync"/>, che altrimenti — su un evento di
        /// <c>AppWatcher</c>, che scatta anche per modifiche non correlate in <c>LOG &amp; DUMP</c> —
        /// riaprirebbe in lettura proprio il file che stiamo spostando.
        /// <para>
        /// Copriva in origine il solo "Scrivi report" (da cui il nome precedente
        /// <c>_isWritingReport</c>): "Riporta report" restava scoperto, ed è lì che si manifestava
        /// l'errore intermittente di file in uso.
        /// </para>
        /// </summary>
        private bool _isReportFileOperationInProgress = false;

        public ExcelViewModel()
        {
            // Nessuna sezione scelta in partenza: la sceglie l'intervento aperto in Interventi (MostraIntervento). La vista
            // nasce con la pagina Interventi, all'avvio, e scegliere qui la prima sezione aprirebbe un report in Excel.

            SpostaReportCommand = new RelayCommand(ExecuteSpostaReport, CanExecuteSpostaReport);
            ScriviReportCommand = new RelayCommand(ExecuteScriviReport, CanExecuteScriviReport);
            RiportaReportCommand = new RelayCommand(ExecuteRiportaReport, CanExecuteRiportaReport);
            PulisciCampiCommand = new RelayCommand(ExecutePulisciCampi);

            // Variazioni di LOG & DUMP dal bus (§6.1-quinquagies): rilasciata in Dispose.
            _sottoscrizioneLogDump = BusApplicazione.Predefinito.Sottoscrivi<LogDumpModificato>(_ => AppWatcher_OnLogDumpFolderChanged());

            // LOG & DUMP spostata dalla HOME: il report aperto è ancora indicato con il percorso vecchio,
            // che non esiste più. Le cartelle hanno gli stessi nomi, quindi UpdateFolders da solo non se ne
            // accorgerebbe: il percorso viene riportato nella nuova posizione.
            _sottoscrizioneCartellaSpostata = BusApplicazione.Predefinito.Sottoscrivi<CartellaLogDumpCambiata>(OnCartellaLogDumpCambiata);
        }

        private readonly IDisposable _sottoscrizioneLogDump;
        private readonly IDisposable _sottoscrizioneCartellaSpostata;

        private void OnCartellaLogDumpCambiata(CartellaLogDumpCambiata cambio)
        {
            string? attuale = ReportCorrente;
            string? rimappato = attuale is null ? null : LogDumpPathManager.Rimappa(attuale, cambio.VecchiaCartella, cambio.NuovaCartella);

            if (rimappato is not null && File.Exists(rimappato))
            {
                // Stesso file, nuova posizione: si aggiorna solo il percorso, senza ricaricare il
                // modulo (i campi compilati e non ancora scritti nel report restano).
                ReportCorrente = rimappato;
            }
            else if (rimappato is not null)
            {
                // Il report non è arrivato nella nuova cartella: lo si cerca da capo.
                ReportCorrente = null;
                _ = CheckAndLoadExistingReportAsync();
            }
            // rimappato nullo: nessun report aperto, o report fuori da LOG & DUMP (percorso ancora valido).

            UpdateFolders();
        }

        private bool CanExecuteSpostaReport(object? parameter)
        {
            return SelectedTrain == "ETR700" || SelectedTrain == "E404P" || SelectedTrain == "ETR1000 / 1000FH" || SelectedTrain == "ETR1000 I-F";
        }

        private async void ExecuteSpostaReport(object? parameter)
        {
            // Operazione su file di IMC AV Milano: finché non finisce, il cantiere non si cambia (AUDIT_SITI.md §7.5).
            using var operazione = OperazioniMilano.Segna("spostamento del report");

            // Stessa guardia di "Riporta report": anche qui si copia e si sposta il file del report
            // fra una cartella sincronizzata e LOG & DUMP, quindi un ricaricamento concorrente
            // scatenato da AppWatcher lo terrebbe aperto durante lo spostamento.
            _isReportFileOperationInProgress = true;

            IsLoading = true;
            LoadingMessage = "Spostamento report in corso...";
            try
            {
                string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

                // Cartella base letta da hitachi_paths.json invece che duplicata qui e in
                // ExecuteRiportaReport: se SharePoint rinomina una cartella, basta modificare il
                // JSON, non ricompilare l'app.
                string? hitachiDir = Core.HitachiPathsManager.GetHitachiDir(userProfile, SelectedTrain);
                if (hitachiDir == null)
                {
                    return;
                }

                // La struttura di targetFolder (con/senza anno, profondità diversa da treno a treno)
                // vive in HitachiPathsManager.GetReportOldFolder, non più qui: da quando anche
                // PathHealthCheckService deve conoscere questi stessi percorsi (§6.1-undevicies di
                // PROJECT_MEMORY.md), duplicarla rischiava di farla divergere in silenzio.
                string? targetFolder = Core.HitachiPathsManager.GetReportOldFolder(userProfile, SelectedTrain, DateTime.Now.Year);
                if (targetFolder == null)
                {
                    return;
                }

                if (!Directory.Exists(hitachiDir))
                {
                    IsLoading = false;
                    MessageBox.Show("Cartella Hitachi non trovata:\n" + hitachiDir, "Errore", MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
                }

                string? originalFile = null;
                string? movedFile = null;
                bool alreadyInLogDump = false;
                string? currentSelectedFolder = SelectedFolder;
                string? currentSelectedTrain = SelectedTrain;

                await Task.Run(() => 
                {
                    var files = Directory.GetFiles(hitachiDir, "Report Interventi*.xls*")
                        .Select(f => new FileInfo(f))
                        .OrderByDescending(fi => fi.LastWriteTime)
                        .Select(fi => fi.FullName)
                        .ToArray();
                    if (files.Length == 0)
                    {
                        string searchDir = string.IsNullOrEmpty(currentSelectedFolder) ? AppConfig.LogAndDumpFolder : Path.Combine(AppConfig.LogAndDumpFolder, currentSelectedFolder);
                        if (Directory.Exists(searchDir))
                        {
                            var existingFiles = Directory.GetFiles(searchDir, "Report Interventi*.xls*")
                                .Where(f => MatchesTrain(f, currentSelectedTrain))
                                .Select(f => new FileInfo(f))
                                .OrderByDescending(fi => fi.LastWriteTime)
                                .Select(fi => fi.FullName)
                                .ToArray();
                            if (existingFiles.Length > 0)
                            {
                                originalFile = existingFiles[0];
                                alreadyInLogDump = true;
                                return;
                            }
                        }
                    }
                    else
                    {
                        originalFile = files[0];
                        string fileName = Path.GetFileName(originalFile);

                        if (!Directory.Exists(targetFolder)) Directory.CreateDirectory(targetFolder);

                        string copyDestination = Path.Combine(targetFolder, fileName);
                        movedFile = Path.Combine(AppConfig.LogAndDumpFolder, fileName);

                        // Riprova su violazione di condivisione: l'origine è la cartella Hitachi
                        // sincronizzata, dove il client di sync può agganciare il file per brevi
                        // istanti. Variante sincrona perché siamo già dentro un Task.Run.
                        string source = originalFile;

                        // L'archivio in OLD è una COPIA: il file attivo resta al suo posto finché lo
                        // spostamento vero e proprio non è concluso.
                        PersonalAutomationTool.Shell.Infrastruttura.FileOperationRetry.Execute(() => File.Copy(source, copyDestination, true));

                        // Copia + verifica + eliminazione, mai File.Move: fra la cartella SharePoint e
                        // LOG & DUMP non deve esistere un istante in cui il report non sta da nessuna
                        // parte (§6.1-tricies-septies).
                        PersonalAutomationTool.Shell.Infrastruttura.FileOperationRetry.MoveSafely(source, movedFile);
                    }
                });

                if (originalFile == null)
                {
                    IsLoading = false;
                    await Task.Delay(100);
                    MessageBox.Show("File 'Report Interventi' non trovato nella cartella Hitachi né in LOG & DUMP:\n" + hitachiDir, "Attenzione", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                if (alreadyInLogDump)
                {
                    await LoadExcelFieldsAsync(originalFile);
                    await AutoFillReportFieldsAsync();
                    IsLoading = false;
                    await Task.Delay(100);
                    MessageBox.Show("Il file 'Report Interventi' era già presente in LOG & DUMP. I campi sono stati caricati.", "Info", MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }

                if (movedFile != null)
                {
                    await LoadExcelFieldsAsync(movedFile);
                    await AutoFillReportFieldsAsync();
                    IsLoading = false;
                    await Task.Delay(100);
                    MessageBox.Show("Report spostato e campi caricati con successo!", "Successo", MessageBoxButton.OK, MessageBoxImage.Information);
                }
            }
            catch (Exception ex) when (PersonalAutomationTool.Shell.Infrastruttura.FileOperationRetry.IsSharingViolation(ex))
            {
                IsLoading = false;
                await Task.Delay(100);
                MessageBox.Show(
                    PersonalAutomationTool.Shell.Infrastruttura.FileOperationRetry.BuildDiagnosticMessage(ReportCorrente ?? "Report Interventi", ex),
                    "File in uso", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            catch (Exception ex)
            {
                IsLoading = false;
                await Task.Delay(100);
                MessageBox.Show($"Si è verificato un errore durante l'operazione:\n{ex.Message}", "Errore", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                _isReportFileOperationInProgress = false;
                IsLoading = false;
            }
        }

        private async Task LoadExcelFieldsAsync(string filePath)
        {
            try
            {
                ReportCorrente = filePath;

                var fields = await Task.Run(() => 
                {
                    var result = new List<ExcelFieldViewModel>();
                    // FileShare.Delete oltre a ReadWrite: senza di esso, finché questo stream resta
                    // aperto Windows rifiuta qualunque rinomina o spostamento del file, perché
                    // File.Move richiede sul file di origine il diritto di eliminazione. Era la causa
                    // dell'errore intermittente su "Riporta report": un ricaricamento scatenato da
                    // AppWatcher poteva tenere il report aperto proprio mentre lo si spostava.
                    using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    using var workbook = new XLWorkbook(fs);
                    var worksheet = workbook.Worksheets.FirstOrDefault();
                    if (worksheet == null) return result;

                    string currentTrain = SelectedTrain ?? "";
                    int maxCol = currentTrain == "ETR1000 I-F" ? 24 : 27;

                    // Le convalide dati di tipo "lista" vengono raccolte UNA volta sola: prima la
                    // collezione worksheet.DataValidations veniva rienumerata da capo per ognuna
                    // delle ~26 colonne. L'ordine sorgente è preservato, quindi le opzioni
                    // risultanti sono identiche.
                    var listValidations = worksheet.DataValidations
                        .Where(dv => dv.AllowedValues == XLAllowedValues.List)
                        .ToList();

                    // Colonne da B a X o AA
                    for (int col = 2; col <= maxCol; col++)
                    {
                        var headerCell = worksheet.Cell(1, col); // Assumiamo intestazioni su riga 1
                        string fieldName = headerCell.GetString();

                        if (string.IsNullOrWhiteSpace(fieldName))
                        {
                            fieldName = $"Colonna {worksheet.Column(col).ColumnLetter()}";
                        }
                        else
                        {
                            fieldName = fieldName.Replace("\r\n", " ").Replace("\r", " ").Replace("\n", " ");
                            if (fieldName.Contains("TECNICO HRSTS", StringComparison.OrdinalIgnoreCase) || fieldName.Contains("subappalto", StringComparison.OrdinalIgnoreCase))
                            {
                                fieldName = "TECNICO HRSTS";
                            }
                        }

                        if (fieldName == "Colonna T" || fieldName == "Colonna W" || fieldName == "Colonna R" || fieldName == "Colonna U")
                        {
                            fieldName = "Rev.";
                        }
                        else if (fieldName == "Colonna Y")
                        {
                            fieldName = "Tecnico Cliente";
                        }
                        else if (fieldName == "Colonna Z")
                        {
                            fieldName = "NOTE";
                        }
                        else if (fieldName == "Colonna AA")
                        {
                            fieldName = "SW Installato";
                        }

                        var fieldViewModel = new ExcelFieldViewModel
                        {
                            FieldName = fieldName
                        };

                        // Cerca tutte le Data Validation applicate a questa colonna
                        var columnValidations = listValidations
                            .Where(dv => dv.Ranges.Any(r => r.RangeAddress.FirstAddress.ColumnNumber <= col && r.RangeAddress.LastAddress.ColumnNumber >= col))
                            .ToList();

                        if (columnValidations.Count > 0)
                        {
                            fieldViewModel.IsComboBox = true;
                            var allOptions = new HashSet<string>();

                            foreach (var validation in columnValidations)
                            {
                                string listValue = validation.Value;
                                if (string.IsNullOrEmpty(listValue)) continue;

                                string formula = listValue.StartsWith('=') ? listValue[1..] : listValue;
                                IXLRange? range = null;

                                try
                                {
                                    // 1. Cerca nei Named Ranges globali
                                    var namedRange = workbook.DefinedNames.FirstOrDefault(n => n.Name.Equals(formula, StringComparison.OrdinalIgnoreCase));
                                    // 2. Cerca nei Named Ranges del foglio
                                    var wsNamedRange = worksheet.DefinedNames.FirstOrDefault(n => n.Name.Equals(formula, StringComparison.OrdinalIgnoreCase));

                                    if (namedRange != null)
                                    {
                                        range = namedRange.Ranges.FirstOrDefault();
                                    }
                                    else if (wsNamedRange != null)
                                    {
                                        range = wsNamedRange.Ranges.FirstOrDefault();
                                    }
                                    else if (formula.Contains('!'))
                                    {
                                        // Riferimento ad un altro foglio
                                        var parts = formula.Split('!');
                                        string sheetName = parts[0].Trim('\'');
                                        string address = parts[1];
                                        if (workbook.TryGetWorksheet(sheetName, out var targetSheet))
                                        {
                                            range = targetSheet.Range(address);
                                        }
                                    }
                                    else if (formula.Contains(':'))
                                    {
                                        // Riferimento nello stesso foglio
                                        range = worksheet.Range(formula);
                                    }
                                }
                                catch
                                {
                                    range = null;
                                }

                                if (range != null)
                                {
                                    foreach (var c in range.CellsUsed())
                                    {
                                        string val = c.GetString();
                                        if (!string.IsNullOrWhiteSpace(val))
                                        {
                                            val = val.Trim();
                                            if (!val.StartsWith('#') && !val.StartsWith('='))
                                            {
                                                allOptions.Add(val);
                                            }
                                        }
                                    }
                                }
                                else
                                {
                                    // Lista esplicita CSV
                                    var opts = listValue.Trim('"').Split([',', ';'], StringSplitOptions.RemoveEmptyEntries).Select(s => s.Trim());
                                    foreach (var o in opts)
                                    {
                                        if (!o.StartsWith('#') && !o.StartsWith('='))
                                        {
                                            allOptions.Add(o);
                                        }
                                    }
                                }
                            }

                            fieldViewModel.Options = [.. allOptions];
                        }

                        // Forza campi specifici ad essere sempre una TextBox (non ComboBox) 
                        // anche se nel file Excel originale c'è una convalida dati, per permettere l'autocompilazione libera.
                        if (fieldName.Contains("Descrizione intervento effettuato", StringComparison.OrdinalIgnoreCase) || 
                            fieldName.Contains("LRU", StringComparison.OrdinalIgnoreCase) ||
                            fieldName.Equals("Rev.", StringComparison.OrdinalIgnoreCase))
                        {
                            fieldViewModel.IsComboBox = false;
                            fieldViewModel.Options = [];
                        }

                        // I blocchi per flotta qui sotto NON coprono più il report ETR1000/ETR1001FH:
                        // le sue liste stanno tutte in ReportOptionsCatalog, applicato in fondo al
                        // ciclo. Qui resta il comportamento delle altre flotte, invariato.
                        bool isEtr1000Report = currentTrain == ReportOptionsCatalog.Etr1000Report;

                        if (!isEtr1000Report &&
                            (fieldName.Equals("Cliente", StringComparison.OrdinalIgnoreCase) || fieldName.Contains("Cliente", StringComparison.OrdinalIgnoreCase)))
                        {
                            fieldViewModel.IsComboBox = true;
                            fieldViewModel.Options = ["Hitachi", "Trenitalia"];
                        }

                        if (!isEtr1000Report && fieldName.Contains("Sito", StringComparison.OrdinalIgnoreCase))
                        {
                            fieldViewModel.IsComboBox = true;
                            fieldViewModel.Options = ["Pistoia", "Napoli Gianturco", "Milano Martesana", "Roma S.Lorenzo", "Piacenza", "Firenze", "OMC ETR Vicenza", "IMC AV Mestre"];
                        }

                        if (fieldName.Contains("TECNICO", StringComparison.OrdinalIgnoreCase) && !fieldName.Contains("Cliente", StringComparison.OrdinalIgnoreCase))
                        {
                            if (fieldViewModel.Options != null && fieldViewModel.Options.Count > 0)
                            {
                                fieldViewModel.Options = [.. fieldViewModel.Options
                                    .Where(opt => !opt.StartsWith('#') 
                                               && !SoftwareVersionRegex().IsMatch(opt) 
                                               && !opt.Contains("ELO BL", StringComparison.OrdinalIgnoreCase))];
                            }
                        }

                        if (fieldName.Contains("Tipologia", StringComparison.OrdinalIgnoreCase))
                        {
                            fieldViewModel.IsComboBox = true;
                            if (SelectedTrain == "E404P" || SelectedTrain == "ETR1000 I-F")
                            {
                                fieldViewModel.Options = ["Mis", "Extragaranzia", "Upgrade", "Man Programmata", "Man Predittiva", "Controlli Remoto", "Nulla Riscontrato", "Correttiva con sostit", "Correttiva senza sostit"];
                            }
                            else
                            {
                                fieldViewModel.Options = ["Assistenza", "Mis", "Extragaranzia", "Supporto", "Semestrale", "Annuale", "Upgrade"];
                            }
                        }

                        if (fieldName.Contains("Categoria", StringComparison.OrdinalIgnoreCase) && fieldName.Contains("Avaria", StringComparison.OrdinalIgnoreCase))
                        {
                            fieldViewModel.IsComboBox = true;
                            if (SelectedTrain == "E404P")
                            {
                                fieldViewModel.Options = ["Oscuram Monitor", "Verifica", "Catena Radio", "Catena Vigilante", "Catena RSDD", "JRU", "Data Logger", "RIML", "Odometria", "Perdita Rid. SSB", "Altro"];
                            }
                            else if (SelectedTrain == "ETR1000 I-F")
                            {
                                fieldViewModel.Options = ["Oscuram Monitor", "Verifica", "Catena Radio", "Catena Vigilante", "Catena RSDD", "JRU DIS", "Data Logger", "RIML", "Odometria", "Perdita Rid. SSB", "Altro"];
                            }
                            else
                            {
                                fieldViewModel.Options = ["Oscuram Monitor", "Verifica", "Catena Radio", "Catena Vigilante", "Catena RSDD", "JRU", "Data Logger", "Nulla di Riscontrato", "RIML", "Odometria", "Perdita Rid. SSB", "Altro"];
                            }
                        }

                        if (fieldName.Contains("Versione", StringComparison.OrdinalIgnoreCase) && fieldName.Contains("SW", StringComparison.OrdinalIgnoreCase))
                        {
                            fieldViewModel.IsComboBox = true;
                            if (SelectedTrain == "E404P")
                            {
                                fieldViewModel.Options = ["04.00.34CR", "04.00.35A1", "04.00.35HR", "04.00.36HR", "04.01.0002HR", "04.02.0007HR"];
                            }
                            else
                            {
                                fieldViewModel.Options = ["04.01.0002HR", "04.02.0007HR", "04.04.0003HR", "02.02.0004_ELO_BL3", "02.02.0006_ELO_BL3", "02.02.0007_ELO_BL3"];
                            }
                        }

                        // Report ETR1000/ETR1001FH: le opzioni ammesse sono quelle del catalogo, e
                        // sostituiscono qualunque cosa sia stata ricavata sopra. Le convalide dati di
                        // questo file sono stratificate su anni (cinque liste diverse solo per
                        // "Materiale Fornito", applicate a intervalli di righe differenti) e unirle
                        // produceva menu con voci non più valide. Vedi ReportOptionsCatalog.
                        var opzioniCanoniche = ReportOptionsCatalog.GetOptions(currentTrain, fieldName);
                        if (opzioniCanoniche != null)
                        {
                            fieldViewModel.IsComboBox = true;
                            fieldViewModel.Options = [.. opzioniCanoniche];

                            // "Descrizione LRU" (103 componenti) resta digitabile con ricerca
                            // testuale: le altre otto liste di ReportOptionsCatalog restano chiuse,
                            // per non vanificare il vincolo "solo queste voci" appena introdotto.
                            fieldViewModel.IsEditableComboBox = ReportOptionsCatalog.IsSearchableComponentField(fieldName);
                        }

                        fieldViewModel.IsImportant = ImportantKeywords.Any(k =>
                            (k == "SN" || k == "LOCO" || k == "Cliente") ? fieldName.Equals(k, StringComparison.OrdinalIgnoreCase)
                                                                         : fieldName.Contains(k, StringComparison.OrdinalIgnoreCase));

                        result.Add(fieldViewModel);
                    }
                    return result;
                });

                FormFields.Clear();
                foreach (var f in fields) FormFields.Add(f);
            }
            catch (Exception ex)
            {
                IsLoading = false;
                MessageBox.Show($"Errore durante la lettura del file Excel:\n{ex.Message}", "Errore Excel", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private async Task CheckAndLoadExistingReportAsync()
        {
            try
            {
                if (_isReportFileOperationInProgress) return;
                IsLoading = true;
                LoadingMessage = "Caricamento report in corso...";
                FormFields.Clear();
                if (string.IsNullOrEmpty(SelectedTrain)) return;

                string searchDir = string.IsNullOrEmpty(SelectedFolder) 
                    ? AppConfig.LogAndDumpFolder 
                    : Path.Combine(AppConfig.LogAndDumpFolder, SelectedFolder);
                string? currentTrain = SelectedTrain;

                string? foundFile = await Task.Run(() => 
                {
                    if (Directory.Exists(searchDir))
                    {
                        var existingFiles = Directory.GetFiles(searchDir, "Report Interventi*.xls*")
                            .Where(f => MatchesTrain(f, currentTrain))
                            .Select(f => new FileInfo(f))
                            .OrderByDescending(fi => fi.LastWriteTime)
                            .Select(fi => fi.FullName)
                            .ToArray();
                        if (existingFiles.Length > 0) return existingFiles[0];
                    }

                    if (Directory.Exists(AppConfig.LogAndDumpFolder))
                    {
                        var rootFiles = Directory.GetFiles(AppConfig.LogAndDumpFolder, "Report Interventi*.xls*")
                            .Where(f => MatchesTrain(f, currentTrain))
                            .Select(f => new FileInfo(f))
                            .OrderByDescending(fi => fi.LastWriteTime)
                            .Select(fi => fi.FullName)
                            .ToArray();
                        if (rootFiles.Length > 0) return rootFiles[0];
                    }
                    return null;
                });

                if (foundFile != null)
                {
                    await LoadExcelFieldsAsync(foundFile);
                }
                
                await AutoFillReportFieldsAsync();
            }
            catch (Exception)
            {
                // Ignora silenziosamente errori nel caricamento automatico
            }
            finally
            {
                IsLoading = false;
            }
        }

        private async Task AutoFillReportFieldsAsync()
        {
            if (FormFields.Count == 0 || string.IsNullOrEmpty(SelectedFolder)) return;

            string folderPath = Path.Combine(AppConfig.LogAndDumpFolder, SelectedFolder);
            if (!Directory.Exists(folderPath)) return;

            string folderName = new DirectoryInfo(folderPath).Name;
            var formDict = new Dictionary<string, ExcelFieldViewModel>(StringComparer.OrdinalIgnoreCase);
            foreach (var f in FormFields)
            {
                string key = f.FieldName.Trim();
                if (!formDict.ContainsKey(key))
                {
                    formDict[key] = f;
                }
            }

            string currentTrain = SelectedTrain ?? "";

            await Task.Run(() => 
            {
                // Estrazione nomi sottocartelle
                string allSubfolderNames = "";
            // Il tipo di treno REALE scritto nei nomi delle sottocartelle. Non coincide con
            // SelectedTrain: la voce "ETR1000 / 1000FH" copre due flotte distinte (ETR1000 ed
            // ETR1001FH) che condividono lo stesso Report Interventi — ma non sono lo stesso
            // rotabile, e il campo ROTABILE del report deve riportare quello vero.
            string? actualTrainType = null;
            try
            {
                var subDirs = Directory.GetDirectories(folderPath);
                var subNames = subDirs.Select(Path.GetFileName).Where(n => n != null).Select(n => n!).ToList();
                allSubfolderNames = string.Join(" ", subNames);
                actualTrainType = ExcelFolderParser.ResolveActualTrainType(subNames, Core.FlotteCache.GetDistinctTipiOrderByLengthDesc());
            }
            catch { }

            string combinedSearchString = folderName + " " + allSubfolderNames;

            // Cliente
            if (formDict.TryGetValue("Cliente", out var clienteField))
            {
                string targetCliente = currentTrain == "E404P" ? "Trenitalia" : "Hitachi";

                if (clienteField.IsComboBox)
                {
                    var match = clienteField.Options.FirstOrDefault(o => o.Contains(targetCliente, StringComparison.OrdinalIgnoreCase));
                    if (match != null) clienteField.FieldValue = match;
                    else clienteField.FieldValue = targetCliente;
                }
                else
                {
                    clienteField.FieldValue = targetCliente;
                }
            }

            // Data Chiamata e Data Intervento
            string folderDate = "";
            try
            {
                var subDirs = Directory.GetDirectories(folderPath);
                foreach (var subDir in subDirs)
                {
                    string subName = Path.GetFileName(subDir);
                    var subDateMatch = FolderDateRegex().Match(subName);
                    if (subDateMatch.Success)
                    {
                        folderDate = $"{subDateMatch.Groups[1].Value}/{subDateMatch.Groups[2].Value}/20{subDateMatch.Groups[3].Value}";
                        break;
                    }
                }
            }
            catch { }

            if (string.IsNullOrEmpty(folderDate))
            {
                var dateMatch = FolderDateRegex().Match(folderName);
                if (dateMatch.Success)
                {
                    folderDate = $"{dateMatch.Groups[1].Value}/{dateMatch.Groups[2].Value}/20{dateMatch.Groups[3].Value}";
                }
                else
                {
                    folderDate = Directory.GetCreationTime(folderPath).ToString("dd/MM/yyyy");
                }
            }

            if (formDict.TryGetValue("DATA CHIAMATA", out var dataChiamata)) dataChiamata.FieldValue = folderDate;
            if (formDict.TryGetValue("DATA INTERVENTO", out var dataIntervento)) dataIntervento.FieldValue = folderDate;

            // Sito Intervento / Sito
            if (formDict.TryGetValue("SITO INTERVENTO", out var sito) || formDict.TryGetValue("SITO", out sito))
            {
                sito.FieldValue = "Milano Martesana";
            }

            // (Ticket ASTS extraction is moved down to be handled together with info_ticket.json)

            // Rotabile
            if (!string.IsNullOrEmpty(SelectedTrain) && formDict.TryGetValue("ROTABILE", out var rotabileField))
            {
                if (rotabileField.IsComboBox)
                {
                    // Prima scelta: l'opzione che corrisponde al treno REALE della cartella. Sotto la
                    // voce "ETR1000 / 1000FH" una cartella ETR1001FH otteneva prima il rotabile
                    // "ETR1000", perché la selezione partiva dall'etichetta. Restituisce null se il
                    // foglio non distingue la variante: in quel caso valgono i criteri di prima.
                    string? matchingOption = ExcelFolderParser.SelectRotabileOption(rotabileField.Options, actualTrainType);

                    if (matchingOption == null && SelectedTrain == "ETR1000 / 1000FH")
                    {
                        matchingOption = rotabileField.Options.FirstOrDefault(o => o.Contains("ETR 1000", StringComparison.OrdinalIgnoreCase) || o.Contains("ETR1000", StringComparison.OrdinalIgnoreCase));
                    }
                    else if (matchingOption == null && SelectedTrain == "ETR1000 I-F")
                    {
                        matchingOption = rotabileField.Options.FirstOrDefault(o => (o.Contains("1000", StringComparison.OrdinalIgnoreCase) && (o.Contains("IF", StringComparison.OrdinalIgnoreCase) || o.Contains("I-F", StringComparison.OrdinalIgnoreCase) || o.Contains("ITA", StringComparison.OrdinalIgnoreCase))) || o.Contains("Italia", StringComparison.OrdinalIgnoreCase) || o.Contains("Francia", StringComparison.OrdinalIgnoreCase));
                        matchingOption ??= rotabileField.Options.FirstOrDefault(o => o.Contains("ETR 1000", StringComparison.OrdinalIgnoreCase) || o.Contains("ETR1000", StringComparison.OrdinalIgnoreCase));
                    }

                    matchingOption ??= rotabileField.Options.FirstOrDefault(o => o.Contains(SelectedTrain, StringComparison.OrdinalIgnoreCase));

                    if (matchingOption != null) rotabileField.FieldValue = matchingOption;
                    else rotabileField.FieldValue = actualTrainType ?? SelectedTrain;
                }
                else
                {
                    // Campo libero: scrivere l'etichetta significherebbe scrivere "ETR1000 / 1000FH"
                    // con lo slash, che non è il nome di nessun rotabile.
                    rotabileField.FieldValue = actualTrainType ?? SelectedTrain;
                }
            }

            // Tecnico & SW
            var techField = FormFields.FirstOrDefault(f => f.FieldName.Contains("TECNICO", StringComparison.OrdinalIgnoreCase) && (f.FieldName.Contains("ASTS", StringComparison.OrdinalIgnoreCase) || f.FieldName.Contains("STS", StringComparison.OrdinalIgnoreCase)));
            if (techField != null && techField.IsComboBox)
            {
                string normSearch = combinedSearchString.Replace(" ", "").Replace("_", "").Replace(".", "").ToLower();
                
                string bestTech = "";
                int maxTechScore = 0;
                
                foreach (var opt in techField.Options)
                {
                    string cleanOpt = TechPrefixRegex().Replace(opt, "").Replace(".", "");
                    var nameParts = cleanOpt.Split(TechNameSeparators, StringSplitOptions.RemoveEmptyEntries)
                                            .Where(p => p.Length >= 3).ToList();
                    
                    int score = 0;
                    foreach(var part in nameParts)
                    {
                        if (normSearch.Contains(part, StringComparison.OrdinalIgnoreCase))
                        {
                            score += part.Length;
                        }
                    }
                    
                    string solidName = string.Join("", nameParts).ToLower();
                    if (solidName.Length >= 4 && normSearch.Contains(solidName))
                    {
                        score += solidName.Length * 2;
                    }

                    if (opt.Contains("Iscot", StringComparison.OrdinalIgnoreCase))
                    {
                        score += 1; // Dai priorità a Iscot a parità di nome
                    }

                    if (score > maxTechScore && score > 0)
                    {
                        maxTechScore = score;
                        bestTech = opt;
                    }
                }
                
                if (maxTechScore > 0)
                {
                    techField.FieldValue = bestTech;
                }
            }

            if (!formDict.TryGetValue("VERSIONE SW PRESENTE", out var swField))
            {
                formDict.TryGetValue("SW Installato", out swField);
            }

            if (swField != null && swField.IsComboBox)
            {
                if (SelectedTrain == "ETR1000 I-F")
                {
                    var optBi = swField.Options?.FirstOrDefault(o => o.Contains("Bi-Standard", StringComparison.OrdinalIgnoreCase) || o.Contains("KVB", StringComparison.OrdinalIgnoreCase));
                    if (optBi != null)
                    {
                        swField.FieldValue = optBi;
                    }
                }
                // Regola esplicita per 02.02CR3
                else if (combinedSearchString.Contains("02.02CR3", StringComparison.OrdinalIgnoreCase) && swField.Options != null)
                {
                    var opt6 = swField.Options.FirstOrDefault(o => o.Contains("02.02.0006", StringComparison.OrdinalIgnoreCase));
                    if (opt6 != null)
                    {
                        swField.FieldValue = opt6;
                    }
                }
                else
                {
                    var folderWords = combinedSearchString.Split(SwVersionSeparators, StringSplitOptions.RemoveEmptyEntries)
                                      .Where(w => w.Contains('.') || w.Contains("CR", StringComparison.OrdinalIgnoreCase) || w.Contains("HR", StringComparison.OrdinalIgnoreCase) || w.Contains("A1", StringComparison.OrdinalIgnoreCase) || w.Any(char.IsDigit)).ToList();

                    string bestMatch = "";
                    int maxScore = 0;

                    foreach (var opt in swField.Options ?? Enumerable.Empty<string>())
                    {
                        int score = 0;
                        foreach (var fw in folderWords)
                        {
                            if (fw.Length < 3) continue;
                            
                            var subParts = CrRegex().Split(fw);
                            foreach(var sp in subParts)
                            {
                                if (sp.Length >= 2 && opt.Contains(sp, StringComparison.OrdinalIgnoreCase))
                                {
                                    score += sp.Length;
                                }
                            }
                        }
                        if (score > maxScore)
                        {
                            maxScore = score;
                            bestMatch = opt;
                        }
                    }
                    if (maxScore > 0)
                    {
                        swField.FieldValue = bestMatch;
                    }
                }
            }

            // --- GESTIONE COMBINATA TICKET ASTS E INFO_TICKET.JSON ---
            
            if (!formDict.TryGetValue("SN", out var snField))
            {
                formDict.TryGetValue("LOCO", out snField);
            }
            formDict.TryGetValue("N. ODL Trenitalia", out var odlField);
            var ticketAstsField = FormFields.FirstOrDefault(f => f.FieldName.Equals("TICKET", StringComparison.OrdinalIgnoreCase) || (f.FieldName.Contains("TICKET", StringComparison.OrdinalIgnoreCase) && (f.FieldName.Contains("ASTS", StringComparison.OrdinalIgnoreCase) || f.FieldName.Contains("STS", StringComparison.OrdinalIgnoreCase))));


            formDict.TryGetValue("AVARIA SEGNALATA", out var avariaField);
            formDict.TryGetValue("DESCRIZIONE INTERVENTO EFFETTUATO", out var interventoField);

            var ticketLocoMap = new Dictionary<string, string>(); 
            var ticketsList = new List<string>();
            try
            {
                var subDirs = Directory.GetDirectories(folderPath);

                // Il pattern dipende solo da SelectedTrain, costante per tutto il ciclo: costruirlo
                // e ricercarlo nella cache statica di Regex a ogni sottocartella era lavoro sprecato.
                // Costruito ora sui token che compaiono davvero su disco, non sull'etichetta della
                // ComboBox: vedi ExcelFolderParser per il difetto che questo corregge.
                var locoRegex = ExcelFolderParser.BuildLocoRegex(SelectedTrain, minDigits: 3);

                // I `tipo` noti servono a LogDumpFolderName.TryParse per distinguere un tipo composto
                // ("ETR1000 I-F") dal suo prefisso ("ETR1000"). Siamo già dentro un Task.Run, quindi
                // l'eventuale lettura del database non tocca il thread UI.
                var knownTypes = Core.FlotteCache.GetDistinctTipiOrderByLengthDesc();

                foreach(var subDir in subDirs)
                {
                    string subName = Path.GetFileName(subDir);

                    // Percorso primario: il parser condiviso della grammatica LOG/DUMP, che localizza
                    // ticket e loco per posizione e non dipende dall'etichetta UI selezionata.
                    var parsed = ExcelFolderParser.TryExtractTicketAndLoco(subName, knownTypes);

                    string ticket = parsed?.Ticket ?? "";
                    if (ticket.Length == 0)
                    {
                        var ticketMatch = TicketSrRegex().Match(subName);
                        if (ticketMatch.Success) ticket = ticketMatch.Groups[1].Value;
                        else {
                            var standaloneTicketMatch = StandaloneTicketRegex().Match(subName);
                            if (standaloneTicketMatch.Success && !standaloneTicketMatch.Value.StartsWith("202"))
                                ticket = standaloneTicketMatch.Value;
                        }
                    }

                    string loco = parsed?.Loco ?? "";
                    if (loco.Length == 0)
                    {
                        var locoMatch = locoRegex?.Match(subName);
                        if (locoMatch is { Success: true }) loco = locoMatch.Groups[1].Value;
                        else
                        {
                            var standaloneLocoMatch = StandaloneLocoRegex().Match(subName);
                            if (standaloneLocoMatch.Success && !standaloneLocoMatch.Value.StartsWith("202") && standaloneLocoMatch.Value != ticket)
                                loco = standaloneLocoMatch.Value;
                        }
                    }

                    if (!string.IsNullOrEmpty(ticket))
                    {
                        if (!ticketsList.Contains(ticket)) ticketsList.Add(ticket);
                        if (!string.IsNullOrEmpty(loco) && !ticketLocoMap.ContainsKey(ticket))
                            ticketLocoMap[ticket] = loco;
                    }
                }
            }
            catch { }

            if (ticketsList.Count == 0)
            {
                var ticketMatch = TicketSrRegex().Match(combinedSearchString);
                if (ticketMatch.Success) ticketsList.Add(ticketMatch.Groups[1].Value);
                else
                {
                    var standaloneTicketMatch = StandaloneTicketRegex().Match(combinedSearchString);
                    if (standaloneTicketMatch.Success && !standaloneTicketMatch.Value.StartsWith("202"))
                        ticketsList.Add(standaloneTicketMatch.Value);
                }
            }



            string jsonPath = Path.Combine(folderPath, "info_ticket.json");
            var allInputsWithLoco = new List<(LocoGroupModel Group, TicketInputModel Input)>();
            bool infoTicketLoaded = false;
            
            if (File.Exists(jsonPath))
            {
                try
                {
                    string json = File.ReadAllText(jsonPath);
                    var groups = JsonSerializer.Deserialize<ObservableCollection<LocoGroupModel>>(json);
                    if (groups != null)
                    {
                        foreach (var g in groups)
                        {
                            if (g.Inputs != null)
                            {
                                foreach (var i in g.Inputs)
                                {
                                    if (!string.IsNullOrWhiteSpace(i.Avviso) || !string.IsNullOrWhiteSpace(i.Avaria) || !string.IsNullOrWhiteSpace(i.Intervento))
                                    {
                                        allInputsWithLoco.Add((g, i));
                                    }
                                }
                            }
                        }
                    }
                }
                catch { }
            }

            bool isUpdating = false;
            void AggiornaCampi(string? ticketSelezionato)
            {
                if (isUpdating || string.IsNullOrWhiteSpace(ticketSelezionato)) return;
                isUpdating = true;
                
                string? targetLoco = null;
                if (ticketLocoMap.TryGetValue(ticketSelezionato, out var l))
                {
                    targetLoco = l;
                }
                
                if (targetLoco != null)
                {
                    if (snField != null) snField.FieldValue = targetLoco;
                    
                    var ticketsForLoco = ticketsList.Where(t => ticketLocoMap.ContainsKey(t) && ticketLocoMap[t] == targetLoco).ToList();
                    int ticketIndex = ticketsForLoco.IndexOf(ticketSelezionato);
                    if (ticketIndex < 0) ticketIndex = 0;
                    
                    var inputsForLoco = allInputsWithLoco.Where(x => x.Group.GroupLocoName == targetLoco).ToList();
                    if (inputsForLoco.Count > 0)
                    {
                        var infoMatch = ticketIndex < inputsForLoco.Count ? inputsForLoco[ticketIndex] : inputsForLoco.Last();
                        if (infoMatch.Group != null && infoMatch.Input != null)
                        {
                            if (avariaField != null && !string.IsNullOrWhiteSpace(infoMatch.Input.Avaria)) avariaField.FieldValue = infoMatch.Input.Avaria;
                            if (interventoField != null && !string.IsNullOrWhiteSpace(infoMatch.Input.Intervento)) interventoField.FieldValue = infoMatch.Input.Intervento;
                            if (odlField != null && !string.IsNullOrWhiteSpace(infoMatch.Input.Avviso)) odlField.FieldValue = infoMatch.Input.Avviso;
                        }
                    }
                }
                
                isUpdating = false;
            }

            if (ticketsList.Count > 0 && ticketAstsField != null)
            {
                infoTicketLoaded = true; // Segnaliamo come caricato per evitare il vecchio fallback
                
                ticketAstsField.IsComboBox = true;
                ticketAstsField.Options = ticketsList;
                ticketAstsField.FieldValue = ticketsList[0];
                
                AggiornaCampi(ticketAstsField.FieldValue);
                
                ticketAstsField.PropertyChanged += (s, e) =>
                {
                    if (e.PropertyName == nameof(ExcelFieldViewModel.FieldValue))
                    {
                        AggiornaCampi(ticketAstsField.FieldValue);
                    }
                };
            }
            else if (allInputsWithLoco.Count > 0)
            {
                infoTicketLoaded = true;
                var first = allInputsWithLoco[0];
                if (snField != null) snField.FieldValue = first.Group.GroupLocoName;
                if (odlField != null) odlField.FieldValue = first.Input.Avviso;
                if (avariaField != null) avariaField.FieldValue = first.Input.Avaria;
                if (interventoField != null) interventoField.FieldValue = first.Input.Intervento;
            }

            if (!infoTicketLoaded)
            {
                // Fallback for SN: cerca nel nome della cartella e nelle sottocartelle
                if (snField != null)
                {
                    var snField2 = snField;
                    bool found = false;
                    
                    // 1. Cerca il nome treno + 2/4 cifre (es. ETR700 101). Come sopra, i token
                    // cercati sono quelli reali su disco e non l'etichetta della ComboBox.
                    var snMatch = ExcelFolderParser.BuildLocoRegex(SelectedTrain, minDigits: 2)?.Match(combinedSearchString);
                    if (snMatch is { Success: true })
                    {
                        snField2.FieldValue = snMatch.Groups[1].Value;
                        found = true;
                    }
                    
                    // 2. Verifica con le opzioni del menu a tendina o cerca altri numeri validi
                    if (!found || (snField2.Options != null && snField2.Options.Count > 0 && !snField2.Options.Contains(snField2.FieldValue)))
                    {
                        var allMatches = StandaloneLocoRegex().Matches(combinedSearchString);
                        foreach (Match m in allMatches)
                        {
                            if (snField2.Options != null && snField2.Options.Contains(m.Value))
                            {
                                snField2.FieldValue = m.Value;
                                found = true;
                                break;
                            }
                        }
                        
                        if (!found)
                        {
                            foreach (Match m in allMatches)
                            {
                                if (!m.Value.StartsWith("202")) // Evita di confondere l'anno con la loco
                                {
                                    snField2.FieldValue = m.Value;
                                    break;
                                }
                            }
                        }
                    }
                }
            }

            // Scarico Dati Locale
            if (formDict.TryGetValue("Scarico Dati Locale", out var scaricoField))
            {
                bool hasLogs = false;
                if (SelectedTrain == "ETR1000 I-F")
                {
                    hasLogs = true;
                }
                else
                {
                    try
                    {
                        // Prima venivano costruiti DUE DirectoryInfo per ogni cartella (uno per
                        // ciascun Contains) e l'elenco completo dei file veniva materializzato in
                        // un array solo per controllarne la lunghezza. Ora si usa Path.GetFileName
                        // e si esce al primo file trovato, senza enumerare l'intero sottoalbero.
                        var allDirs = Directory.GetDirectories(folderPath, "*", SearchOption.TopDirectoryOnly);

                        foreach (var ldDir in allDirs)
                        {
                            string ldName = Path.GetFileName(ldDir);
                            if (!ldName.Contains("LOG", StringComparison.OrdinalIgnoreCase) &&
                                !ldName.Contains("DUMP", StringComparison.OrdinalIgnoreCase))
                            {
                                continue;
                            }

                            if (Directory.EnumerateFiles(ldDir, "*", SearchOption.AllDirectories).Any())
                            {
                                hasLogs = true;
                                break;
                            }
                        }
                    }
                    catch { }
                }
                
                if (scaricoField.IsComboBox)
                {
                    string val = hasLogs ? "Sì" : "No";
                    var matchingOpt = scaricoField.Options.FirstOrDefault(o => string.Equals(o, val, StringComparison.OrdinalIgnoreCase) || string.Equals(o, val.Replace("ì", "i"), StringComparison.OrdinalIgnoreCase));
                    if (matchingOpt != null) scaricoField.FieldValue = matchingOpt;
                    else scaricoField.FieldValue = val;
                }
                else
                {
                    scaricoField.FieldValue = hasLogs ? "Sì" : "No";
                }
            }
            });
        }

        private void AppWatcher_OnLogDumpFolderChanged()
        {
            // Re-evaluates folders since something changed in LOG & DUMP
            UpdateFolders();
        }

        private void UpdateFolders()
        {
            if (string.IsNullOrWhiteSpace(SelectedTrain))
            {
                AvailableFolders.Clear();
                return;
            }

            try
            {
                string logPath = AppConfig.LogAndDumpFolder;
                if (!Directory.Exists(logPath))
                {
                    AvailableFolders.Clear();
                    return;
                }

                // La lista viene prima calcolata a parte, poi confrontata con quella corrente.
                // Motivo: AvailableFolders.Clear() svuota l'ItemsSource della ComboBox, che azzera
                // SelectedFolder; questo faceva partire CheckAndLoadExistingReportAsync una prima
                // volta con folder null e una seconda volta subito dopo con la nuova selezione,
                // cioè DUE aperture complete del workbook Excel per ogni singolo evento del
                // FileSystemWatcher su LOG & DUMP (che scatta anche per modifiche nelle
                // sottocartelle, del tutto irrilevanti per l'elenco di primo livello).
                var directories = Directory.GetDirectories(logPath);
                var newFolders = new List<string>(directories.Length);

                foreach (var dir in directories)
                {
                    var dirName = Path.GetFileName(dir);
                    if (string.IsNullOrEmpty(dirName)) continue;

                    if (MatchesTrain(dirName, SelectedTrain))
                    {
                        newFolders.Add(dirName);
                    }
                }

                // Se l'elenco è invariato e la selezione è già quella che verrebbe riapplicata,
                // il ciclo Clear/riempi/riseleziona terminerebbe esattamente nello stesso stato:
                // lo si salta per intero.
                // La cartella scelta resta scelta finché esiste (la sceglie l'intervento aperto in Interventi):
                // solo se è sparita si passa alla prima.
                string? daSelezionare = SelectedFolder is not null && newFolders.Contains(SelectedFolder)
                    ? SelectedFolder
                    : newFolders.FirstOrDefault();
                if (FoldersUnchanged(newFolders) && SelectedFolder == daSelezionare)
                {
                    return;
                }

                AvailableFolders.Clear();
                foreach (var name in newFolders)
                {
                    AvailableFolders.Add(name);
                }

                SelectedFolder = daSelezionare;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error updating folders: {ex.Message}");
            }
        }

        private bool FoldersUnchanged(List<string> candidate)
        {
            if (AvailableFolders.Count != candidate.Count) return false;
            for (int i = 0; i < candidate.Count; i++)
            {
                if (!string.Equals(AvailableFolders[i], candidate[i], StringComparison.Ordinal))
                    return false;
            }
            return true;
        }

        private bool CanExecuteScriviReport(object? parameter)
        {
            return !string.IsNullOrEmpty(ReportCorrente) && File.Exists(ReportCorrente);
        }

        private async void ExecuteScriviReport(object? parameter)
        {
            // Operazione su file di IMC AV Milano: finché non finisce, il cantiere non si cambia (AUDIT_SITI.md §7.5).
            using var operazione = OperazioniMilano.Segna("scrittura del report");

            if (string.IsNullOrEmpty(ReportCorrente) || !File.Exists(ReportCorrente))
            {
                MessageBox.Show("Nessun file Excel caricato.", "Errore", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            IsLoading = true;
            LoadingMessage = "Scrittura report in corso...";
            try
            {
                _isReportFileOperationInProgress = true;
                // Colonne del report a partire dalla B (indice 2), nell'ordine dei campi del form.
                var valuesByColumn = new Dictionary<int, string?>();
                for (int i = 0; i < FormFields.Count; i++)
                {
                    valuesByColumn[i + 2] = FormFields[i].FieldValue;
                }

                string reportPath = ReportCorrente;

                // Risolto per nome esatto, mai per posizione: il foglio Interventi non è sempre la
                // prima scheda del workbook (ETR500 ed ETR1000 I-F hanno un foglio grafico o
                // "Foglio1" prima), e scrivere sul "primo foglio" aveva finito per scrivere
                // nell'"istruzioni". Vedi ReportSheetNames e ReportInterventiWriter.GetWorksheetPartByName.
                string sheetName = ReportSheetNames.GetInterventiSheetName(SelectedTrain);

                // Individuazione della riga e scrittura, entrambe in streaming sul solo <sheetData>
                // del foglio (ReportInterventiWriter). Sostituiscono, dallo Sprint 22, due letture
                // complete del workbook: la scansione con ClosedXML per ricavare la riga di
                // destinazione (5.694 ms e 1.436 MB misurati sul report ETR1000 reale) e l'intero
                // percorso Excel Interop — avvio di EXCEL.EXE, apertura del file, scrittura cella per
                // cella via COM, Save() e pulizia del processo. Vedi PROJECT_MEMORY.md §6.1-vicies-quater.
                //
                // NB: nessun ConfigureAwait(false) su questa await. La continuazione tocca IsLoading e
                // apre una MessageBox: deve tornare sul thread della UI. Ciò che serve alla reattività
                // — tenere l'I/O fuori dal dispatcher — è già garantito dal Task.Run.
                var esito = await Task.Run(() =>
                {
                    // Colonne chiave che qualificano una riga come compilata: Data chiamata (B), Sito (C),
                    // Ticket (D), Data intervento (G). La riga conta come occupata solo se una di queste
                    // ha un valore VERO — non basta che la cella esista, vedi ReportInterventiWriter.
                    int lastFilled = ReportInterventiWriter.FindLastFilledRow(reportPath, sheetName, [2, 3, 4, 7]);

                    // Con il foglio privo di dati si riparte dalla riga 2, sotto le intestazioni.
                    int row = Math.Max(lastFilled, 1) + 1;

                    // WriteRow rilegge la riga dal file salvato e fallisce se non contiene ciò che
                    // doveva: da qui in poi "salvato" significa "verificato".
                    return ReportInterventiWriter.WriteRow(reportPath, sheetName, row, valuesByColumn);
                });

                // Traccia nel log di Milano (logs\anomalie.log): foglio, riga, contenuto prima e dopo. Senza questa, un
                // "ha scritto nel posto sbagliato" dal campo non è ricostruibile (§6.1-tricies-septies).
                AnomalieMilano.RegistraDiagnostica(
                    $"EXCEL / Scrivi report — flotta '{SelectedTrain}', file '{reportPath}'{Environment.NewLine}{esito.ToLogEntry()}");

                IsLoading = false;
                await Task.Delay(100);
                Core.Attivita.RegistroAttivita.Predefinito.Registra(Core.Attivita.TipoAttivita.Report, "Report Interventi scritto",
                    $"{esito.SheetName}, riga {esito.RowNumber}");
                MessageBox.Show($"Report salvato e verificato nel foglio «{esito.SheetName}», riga {esito.RowNumber}.",
                    "Successo", MessageBoxButton.OK, MessageBoxImage.Information);
                    
                // (I campi non vengono puliti automaticamente qui per permettere il 'Riporta Report')
            }
            catch (IOException ioEx)
            {
                IsLoading = false;
                await Task.Delay(100);
                MessageBox.Show($"Impossibile salvare il report perché il file Excel è attualmente aperto. Chiudi Excel e riprova.\n\nDettaglio: {ioEx.Message}", "File Aperto", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            catch (Exception ex)
            {
                IsLoading = false;
                await Task.Delay(100);
                MessageBox.Show($"Errore durante il salvataggio nel file Excel:\n{ex.Message}\n{ex.StackTrace}", "Errore", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                _isReportFileOperationInProgress = false;
                IsLoading = false;
            }
        }

        private bool CanExecuteRiportaReport(object? parameter)
        {
            return !string.IsNullOrEmpty(ReportCorrente) && File.Exists(ReportCorrente) && (SelectedTrain == "ETR700" || SelectedTrain == "E404P" || SelectedTrain == "ETR1000 / 1000FH" || SelectedTrain == "ETR1000 I-F");
        }

        private async void ExecuteRiportaReport(object? parameter)
        {
            // Operazione su file di IMC AV Milano: finché non finisce, il cantiere non si cambia (AUDIT_SITI.md §7.5).
            using var operazione = OperazioniMilano.Segna("ripristino del report");

            try
            {
                if (string.IsNullOrEmpty(ReportCorrente) || !File.Exists(ReportCorrente))
                {
                    MessageBox.Show("Nessun file Excel caricato.", "Errore", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                // Impedisce ad AppWatcher di far riaprire in lettura il report proprio mentre lo
                // stiamo spostando: è la condizione di gara che rendeva l'errore intermittente.
                _isReportFileOperationInProgress = true;

                IsLoading = true;
                LoadingMessage = "Ripristino report in corso...";

                // Trova il tecnico selezionato
                var techField = FormFields.FirstOrDefault(f => f.FieldName.Contains("TECNICO", StringComparison.OrdinalIgnoreCase) && (f.FieldName.Contains("ASTS", StringComparison.OrdinalIgnoreCase) || f.FieldName.Contains("STS", StringComparison.OrdinalIgnoreCase)));
                string technician = techField?.FieldValue ?? "Tecnico";
                
                // Pulisci il nome del tecnico
                string cleanTech = technician;
                if (string.IsNullOrWhiteSpace(cleanTech)) 
                {
                    cleanTech = "Tecnico";
                }
                else
                {
                    if (cleanTech.Contains('-'))
                    {
                        cleanTech = cleanTech.Split('-').Last().Trim();
                    }
                    
                    // Se l'ultima parola è di un solo carattere (es. l'iniziale del nome), la rimuoviamo per avere solo il cognome
                    var parts = cleanTech.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length > 1 && parts.Last().Length == 1)
                    {
                        cleanTech = string.Join(" ", parts.Take(parts.Length - 1));
                    }
                }

                string currentDateTime = DateTime.Now.ToString("ddMMyy HH_mm");
                
                string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

                string? hitachiDir = Core.HitachiPathsManager.GetHitachiDir(userProfile, SelectedTrain);
                if (hitachiDir == null)
                {
                    return;
                }

                string trainPrefix;
                if (SelectedTrain == "ETR700")
                {
                    trainPrefix = "ETR700";
                }
                else if (SelectedTrain == "E404P")
                {
                    trainPrefix = "ETR500";
                }
                else if (SelectedTrain == "ETR1000 / 1000FH")
                {
                    trainPrefix = "ETR1000";
                }
                else if (SelectedTrain == "ETR1000 I-F")
                {
                    trainPrefix = "ETR1000 Italia_Francia";
                }
                else
                {
                    return;
                }

                string newFileName = $"Report Interventi {trainPrefix} {currentDateTime} {cleanTech}{Path.GetExtension(ReportCorrente)}";

                if (!Directory.Exists(hitachiDir))
                {
                    IsLoading = false;
                    await Task.Delay(100);
                    MessageBox.Show("Cartella d'origine Hitachi non trovata:\n" + hitachiDir, "Errore", MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
                }

                string destinationPath = Path.Combine(hitachiDir, newFileName);
                string sourcePath = ReportCorrente;

                // Riprova su violazione di condivisione con backoff esponenziale: la destinazione è
                // una cartella sincronizzata, dove il client OneDrive/SharePoint può agganciare il
                // file per centinaia di millisecondi. Un solo tentativo falliva, il successivo riesce.
                IProgress<(int Attempt, int DelayMs)> retryProgress = new Progress<(int Attempt, int DelayMs)>(p =>
                    LoadingMessage = $"File temporaneamente in uso, nuovo tentativo {p.Attempt + 1} di {PersonalAutomationTool.Shell.Infrastruttura.FileOperationRetry.DefaultMaxAttempts}...");

                // Copia + verifica + eliminazione dell'origine, mai File.Move: con overwrite:true il
                // Move rimuove l'origine come parte dell'operazione, e se la scrittura sulla cartella
                // sincronizzata fallisce a metà il report non è più né in LOG & DUMP né su SharePoint.
                // È il "file scomparso" segnalato dal committente (§6.1-tricies-septies).
                await PersonalAutomationTool.Shell.Infrastruttura.FileOperationRetry.MoveSafelyAsync(
                    sourcePath, destinationPath,
                    onRetry: (attempt, delayMs) => retryProgress.Report((attempt, delayMs)));

                IsLoading = false;
                await Task.Delay(100);
                MessageBox.Show($"Report riportato con successo nella cartella d'origine come:\n{newFileName}", "Successo", MessageBoxButton.OK, MessageBoxImage.Information);

                ReportCorrente = null;
                FormFields.Clear();
            }
            catch (Exception ex) when (PersonalAutomationTool.Shell.Infrastruttura.FileOperationRetry.IsSharingViolation(ex))
            {
                // Diagnostica specifica: dice quale file è bloccato e cosa fare, invece del solo
                // messaggio di sistema ("Impossibile accedere al file perché è utilizzato da un
                // altro processo"), che non indica né il file né una via d'uscita.
                IsLoading = false;
                await Task.Delay(100);
                MessageBox.Show(
                    PersonalAutomationTool.Shell.Infrastruttura.FileOperationRetry.BuildDiagnosticMessage(ReportCorrente ?? string.Empty, ex),
                    "File in uso", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            catch (Exception ex)
            {
                IsLoading = false;
                await Task.Delay(100);
                MessageBox.Show($"Si è verificato un errore durante l'operazione:\n{ex.Message}", "Errore", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                _isReportFileOperationInProgress = false;
                IsLoading = false;
            }
        }

        private void ExecutePulisciCampi(object? parameter)
        {
            foreach (var field in FormFields)
            {
                field.FieldValue = string.Empty;
            }
        }

        /// <summary>
        /// Decide se il <b>nome di un file "Report Interventi"</b> appartiene alla flotta selezionata
        /// nella ComboBox del modulo EXCEL. Attenzione: opera sui nomi dei <i>report</i>, non sui nomi
        /// di sottocartella LOG/DUMP — quelli passano da <see cref="ExcelFolderParser"/>, che ha una
        /// grammatica diversa (§5.3 di PROJECT_MEMORY.md).
        /// <para>
        /// <c>internal</c> (era <c>private</c>) per consentire a <c>PersonalAutomationTool.Tests</c> di
        /// chiamarla direttamente via <c>InternalsVisibleTo</c>, stesso trattamento di
        /// <c>HomeViewModel.NormalizeTicketPrefix</c> ed <c>EmailService.BuildHtmlBody</c>. La
        /// copertura arriva da <c>ExcelViewModelMatchesTrainTests</c>, che ha sostituito le asserzioni
        /// dell'harness manuale <c>TestClosedXML</c> rimosso nello Sprint 11 (§6.1-terdecies).
        /// </para>
        /// </summary>
        internal static bool MatchesTrain(string name, string? trainType)
        {
            if (string.IsNullOrEmpty(trainType)) return false;

            string fileName = Path.GetFileName(name);

            if (trainType == "E404P")
            {
                return fileName.Contains("ETR500", StringComparison.OrdinalIgnoreCase) || 
                       fileName.Contains("E404P", StringComparison.OrdinalIgnoreCase);
            }
            if (trainType == "ETR1000 / 1000FH")
            {
                return (fileName.Contains("ETR1000", StringComparison.OrdinalIgnoreCase) || 
                        fileName.Contains("1001", StringComparison.OrdinalIgnoreCase) || 
                        fileName.Contains("1000FH", StringComparison.OrdinalIgnoreCase)) &&
                       !fileName.Contains("Italia", StringComparison.OrdinalIgnoreCase) &&
                       !fileName.Contains("Francia", StringComparison.OrdinalIgnoreCase) &&
                       !fileName.Contains("ITA-FRA", StringComparison.OrdinalIgnoreCase) &&
                       !fileName.Contains("1000IF", StringComparison.OrdinalIgnoreCase) &&
                       !fileName.Contains("I-F", StringComparison.OrdinalIgnoreCase);
            }
            if (trainType == "ETR1000 I-F")
            {
                return fileName.Contains("1000IF", StringComparison.OrdinalIgnoreCase) || 
                       fileName.Contains("Italia", StringComparison.OrdinalIgnoreCase) || 
                       fileName.Contains("Francia", StringComparison.OrdinalIgnoreCase) || 
                       fileName.Contains("ITA-FRA", StringComparison.OrdinalIgnoreCase) || 
                       fileName.Contains("I-F", StringComparison.OrdinalIgnoreCase);
            }
            return fileName.Contains(trainType, StringComparison.OrdinalIgnoreCase);
        }

        public void Dispose()
        {
            _sottoscrizioneLogDump.Dispose();
            _sottoscrizioneCartellaSpostata.Dispose();
            GC.SuppressFinalize(this);
        }

        [GeneratedRegex(@"\b(\d{2})(\d{2})(\d{2})\b")]
        private static partial Regex FolderDateRegex();

        [GeneratedRegex(@"^(IsMan|Sub|ASTS|Hitachi|Man|TEC)[\s\-]*", RegexOptions.IgnoreCase)]
        private static partial Regex TechPrefixRegex();

        [GeneratedRegex(@"(?=CR|HR|A1)", RegexOptions.IgnoreCase)]
        private static partial Regex CrRegex();

        [GeneratedRegex(@"SR[-_\s]*([0-9]+)", RegexOptions.IgnoreCase)]
        private static partial Regex TicketSrRegex();

        [GeneratedRegex(@"\b\d{7,8}\b")]
        private static partial Regex StandaloneTicketRegex();

        [GeneratedRegex(@"\b\d{2,4}\b")]
        private static partial Regex StandaloneLocoRegex();

        [GeneratedRegex(@"^\d{2}\.\d{2}")]
        private static partial Regex SoftwareVersionRegex();
    }
}
