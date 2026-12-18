using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using PersonalAutomationTool.Core;
using PersonalAutomationTool.Core.Attivita;
using PersonalAutomationTool.Core.Cantieri;
using PersonalAutomationTool.Core.Eventi;
using PersonalAutomationTool.Core.Profilo;

namespace PersonalAutomationTool.Modules.Cartelle
{
    /// <summary>
    /// NUOVO INTERVENTO (ex CARTELLE): crea in LOG &amp; DUMP le cartelle LOG e DUMP con il nome standard. Dal
    /// redesign (§6.1-septuagies-quater di PROJECT_MEMORY.md) l'anteprima a destra mostra l'albero di ciò che verrà
    /// creato e i controlli; nomi e cartelle madri vengono da <see cref="PianoNuovoIntervento"/>, gli stessi che
    /// usa "Crea cartelle".
    /// </summary>
    public partial class CartelleView : UserControl, IDisposable
    {
        /// <summary>Sotto questa larghezza di pagina l'anteprima va sotto il modulo invece che accanto.</summary>
        private const double LarghezzaDueColonne = 1000;

        private readonly System.Windows.Threading.DispatcherTimer _debounceTimer;

        /// <summary>
        /// Per la vita della vista (in cache per tutta la sessione): l'elenco dei tipi treno deve seguire la
        /// tabella flotte anche mentre la scheda non è aperta. Rilasciata in <see cref="Dispose"/>.
        /// </summary>
        private readonly IDisposable _sottoscrizioneFlotte;

        /// <summary>Per la vita della vista: "Utente" segue il profilo della barra laterale finché non lo si modifica a mano.</summary>
        private readonly IDisposable _sottoscrizioneProfilo;

        /// <summary>Solo mentre la scheda è a video: LOG &amp; DUMP serve solo all'anteprima (cartella madre "esistente").</summary>
        private IDisposable? _sottoscrizioneLogDump;

        /// <summary>Numero dell'ultimo aggiornamento dell'anteprima chiesto: un calcolo superato da uno più recente si scarta.</summary>
        private int _versioneAnteprima;

        public CartelleView()
        {
            InitializeComponent();

            // "Utente" precompilato con il cognome del profilo (barra laterale), sempre modificabile: capita di
            // creare le cartelle per un collega. Prima del Loaded Input_Changed non fa nulla, quindi qui è innocuo.
            TxtUtente.Text = ProfiloUtenteCorrente.Predefinito.Profilo.Utente;
            _sottoscrizioneProfilo = EventBus.Predefinito.Sottoscrivi<ProfiloUtenteCambiato>(evento =>
            {
                if (Precompilazione.NuovoValore(TxtUtente.Text, evento.Precedente.Utente, evento.Nuovo.Utente) is { } nuovo)
                    TxtUtente.Text = nuovo;
            });

            _ = InitializeDatabaseAsync();

            _debounceTimer = new System.Windows.Threading.DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(300)
            };
            _debounceTimer.Tick += DebounceTimer_Tick;

            // §6.1-quinquagies: un tipo aggiunto o rinominato in DATABASE (o con un altro programma) compare
            // qui senza riaprire l'applicazione. Prima l'elenco era letto una volta sola, alla costruzione. Con un altro
            // cantiere attivo la variazione aspetta il ritorno su IMC AV Milano (DESIGN_CANTIERI.md §7.4).
            _sottoscrizioneFlotte = EventBus.Predefinito.SottoscriviDiCantiere<FlotteAggiornate>(SiteId.Milano, evento => { _ = LoadTipiTrenoAsync(); });

            this.Loaded += (s, e) =>
            {
                _sottoscrizioneLogDump ??= EventBus.Predefinito.Sottoscrivi<LogDumpModificato>(_ => UpdatePreviews());
                UpdatePreviews();
            };

            this.Unloaded += (s, e) =>
            {
                _sottoscrizioneLogDump?.Dispose();
                _sottoscrizioneLogDump = null;
            };
        }

        public void Dispose()
        {
            _sottoscrizioneFlotte.Dispose();
            _sottoscrizioneProfilo.Dispose();
            _sottoscrizioneLogDump?.Dispose();
            _debounceTimer.Stop();
        }

        // ------------------------------------------------------------------
        // Disposizione: due colonne se c'è spazio, altrimenti anteprima sotto
        // ------------------------------------------------------------------

        private void Pagina_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            bool dueColonne = e.NewSize.Width >= LarghezzaDueColonne;
            ColonnaSpazio.Width = new GridLength(dueColonne ? 16 : 0);
            ColonnaAnteprima.Width = dueColonne ? new GridLength(390) : new GridLength(0);
            RigaSpazio.Height = new GridLength(dueColonne ? 0 : 16);
            Grid.SetRow(CardAnteprima, dueColonne ? 0 : 2);
            Grid.SetColumn(CardAnteprima, dueColonne ? 2 : 0);
        }

        // ------------------------------------------------------------------
        // Tipi treno (pillole)
        // ------------------------------------------------------------------

        private async System.Threading.Tasks.Task InitializeDatabaseAsync()
        {
            try
            {
                await LoadTipiTrenoAsync();
            }
            catch (Exception ex)
            {
                Application.Current.Dispatcher.Invoke(() => MessageBox.Show($"Errore DB: {ex.Message}", "Errore", MessageBoxButton.OK, MessageBoxImage.Error));
            }
        }

        private async System.Threading.Tasks.Task LoadTipiTrenoAsync()
        {
            // FlotteCache (core/FlotteCache.cs): la tabella flotte viene letta una sola volta e
            // tenuta in memoria invece di aprire una connessione SQLite per ogni ricerca tipo/loco.
            // Il Task.Run resta per non bloccare la UI sul primo caricamento (I/O su disco reale);
            // le letture successive, già in cache, sono comunque immediate.
            var tipi = await System.Threading.Tasks.Task.Run(() => FlotteCache.GetDistinctTipiOrderByName());

            // Richiamata anche a ogni FlotteAggiornate: se l'elenco è lo stesso non si tocca nulla (la
            // scelta resta e non riparte l'anteprima); se cambia, il tipo scelto resta se esiste ancora.
            if (LstTipo.Items.Cast<object>().Select(o => o?.ToString()).SequenceEqual(tipi)) return;

            string? selezionato = LstTipo.SelectedItem?.ToString();
            LstTipo.Items.Clear();
            foreach (var tipo in tipi)
            {
                LstTipo.Items.Add(tipo);
            }

            if (selezionato != null && tipi.Contains(selezionato)) LstTipo.SelectedItem = selezionato;
        }

        private string TipoScelto => LstTipo.SelectedItem?.ToString() ?? "";

        private void LstTipo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            RestartDebounceTimer();
        }

        // ------------------------------------------------------------------
        // Campi
        // ------------------------------------------------------------------

        private void TxtLoco1_TextChanged(object sender, TextChangedEventArgs e)
        {
            RestartDebounceTimer();
        }

        private void Input_Changed(object sender, TextChangedEventArgs e)
        {
            if (!this.IsLoaded) return;
            RestartDebounceTimer();
        }

        private void RestartDebounceTimer()
        {
            if (_debounceTimer != null)
            {
                _debounceTimer.Stop();
                _debounceTimer.Start();
            }
        }

        private void DebounceTimer_Tick(object? sender, EventArgs e)
        {
            _debounceTimer.Stop();
            UpdateSoftwareField();
            UpdatePreviews();
        }

        private void ChkModificaSoftware_Changed(object sender, RoutedEventArgs e)
        {
            if (ChkModificaSoftware.IsChecked == false)
            {
                // Modifica manuale (sbloccata). Il fondo grigio della sola lettura lo decide lo stile
                // CampoSoftware nello XAML, da IsReadOnly.
                if (TxtSoftware != null)
                {
                    TxtSoftware.IsReadOnly = false;
                }
            }
            else
            {
                // Auto da database (bloccata)
                if (TxtSoftware != null)
                {
                    TxtSoftware.IsReadOnly = true;
                }
                UpdateSoftwareField(); // Ricalcola il valore dal DB
            }
        }

        /// <summary>
        /// "LOG" e "DUMP" non si possono spegnere entrambi: spegnerne uno con l'altro già spento riaccende
        /// l'altro, così "Crea cartelle" crea sempre qualcosa. Era la regola di "Non creare LOG" e "Non creare DUMP".
        /// </summary>
        private void ChkLog_Unchecked(object sender, RoutedEventArgs e)
        {
            if (ChkDump != null && ChkDump.IsChecked != true) ChkDump.IsChecked = true;
            UpdatePreviews();
        }

        private void ChkDump_Unchecked(object sender, RoutedEventArgs e)
        {
            if (ChkLog != null && ChkLog.IsChecked != true) ChkLog.IsChecked = true;
            UpdatePreviews();
        }

        private void ChkGenere_Changed(object sender, RoutedEventArgs e) => UpdatePreviews();

        /// <summary>Mostra o nasconde Ticket 2 e Loco 2. Nasconderli li svuota: un valore invisibile non deve creare cartelle.</summary>
        private void BtnSecondaLoco_Click(object sender, RoutedEventArgs e) =>
            MostraSecondaLoco(CampoTicket2.Visibility != Visibility.Visible);

        private void MostraSecondaLoco(bool mostra)
        {
            var visibilita = mostra ? Visibility.Visible : Visibility.Collapsed;
            CampoTicket2.Visibility = visibilita;
            CampoLoco2.Visibility = visibilita;
            IconaSecondaLoco.Text = mostra ? "" : "";
            TestoSecondaLoco.Text = mostra ? "Rimuovi seconda locomotiva" : "Aggiungi seconda locomotiva (doppia motrice, secondo ticket)";

            if (mostra)
            {
                TxtTicket2.Focus();
            }
            else
            {
                TxtTicket2.Text = string.Empty;
                TxtLoco2.Text = string.Empty;
            }
        }

        // ------------------------------------------------------------------
        // Anteprima
        // ------------------------------------------------------------------

        private DatiNuovoIntervento LeggiDati() => new(
            Tipo: TipoScelto,
            Ticket1: TxtTicket1.Text?.Trim() ?? "",
            Loco1: TxtLoco1.Text?.Trim() ?? "",
            Ticket2: TxtTicket2.Text?.Trim() ?? "",
            Loco2: TxtLoco2.Text?.Trim() ?? "",
            Software: TxtSoftware.Text?.Trim() ?? "",
            Utente: TxtUtente.Text?.Trim() ?? "",
            ScadenzaFrancia: TxtScadenzaFrancia.Text?.Trim() ?? "",
            CreaLog: ChkLog.IsChecked == true,
            CreaDump: ChkDump.IsChecked == true,
            Data: DateTime.Now.ToString("ddMMyy"));

        private async void UpdatePreviews()
        {
            if (AlberoAnteprima == null || TxtTicket1 == null) return; // Se l'interfaccia non è ancora inizializzata

            int versione = ++_versioneAnteprima;
            DatiNuovoIntervento dati = LeggiDati();

            string treno1 = await GetTrenoFromDbAsync(dati.Tipo, dati.Loco1);
            string treno2 = dati.Ticket2.Length == 0 ? "" : await GetTrenoFromDbAsync(dati.Tipo, PianoNuovoIntervento.Loco2Effettiva(dati));
            if (versione != _versioneAnteprima) return; // superato da un aggiornamento più recente

            // Nell'albero i campi vuoti diventano segnaposti (‹loco›): un nome con due spazi di fila non si vede.
            var mostrati = dati with
            {
                Tipo = PianoNuovoIntervento.ConSegnaposto(dati.Tipo, "treno"),
                Ticket1 = PianoNuovoIntervento.ConSegnaposto(dati.Ticket1, "ticket"),
                Loco1 = PianoNuovoIntervento.ConSegnaposto(dati.Loco1, "loco"),
                Software = PianoNuovoIntervento.ConSegnaposto(dati.Software, "software"),
                Utente = PianoNuovoIntervento.ConSegnaposto(dati.Utente, "utente"),
            };
            var cartelleMostrate = PianoNuovoIntervento.Cartelle(mostrati, treno1, treno2);
            var cartelleVere = PianoNuovoIntervento.Cartelle(dati, treno1, treno2);

            string baseLogDump = AppConfig.LogAndDumpFolder;
            var righe = new List<RigaAnteprima> { new("LOG & DUMP", 0, "") };
            for (int i = 0; i < cartelleMostrate.Count; i++)
            {
                var madre = cartelleMostrate[i];
                string nomeVero = i < cartelleVere.Count ? cartelleVere[i].Nome : "";
                bool esistente = dati.Tipo.Length > 0 && dati.Loco1.Length > 0 && nomeVero.Length > 0 &&
                                 EsisteCartella(baseLogDump, nomeVero);
                righe.Add(new RigaAnteprima(madre.Nome, 1, "", esistente ? "esistente" : "nuova"));
                righe.AddRange(madre.Sottocartelle.Select(s => new RigaAnteprima(s, 2, "")));
                if (madre.FileScadenza is { } file) righe.Add(new RigaAnteprima(file, 2, ""));
            }

            bool softwareNonTrovato = ChkModificaSoftware.IsChecked == true && dati.Software is "Non trovato" or "Errore";
            int sottocartelle = cartelleVere.Sum(c => c.Sottocartelle.Count);

            AlberoAnteprima.ItemsSource = righe;
            ControlliAnteprima.ItemsSource = PianoNuovoIntervento.Controlli(dati, treno1, softwareNonTrovato, sottocartelle);
        }

        private static bool EsisteCartella(string baseLogDump, string nome)
        {
            try { return Directory.Exists(Path.Combine(baseLogDump, nome)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { return false; }
        }

        private async System.Threading.Tasks.Task<string> GetTrenoFromDbAsync(string tipo, string loco)
        {
            if (string.IsNullOrWhiteSpace(tipo) || string.IsNullOrWhiteSpace(loco)) return "";
            return await System.Threading.Tasks.Task.Run(() =>
            {
                try
                {
                    return FlotteCache.FindTreno(tipo, loco)?.Trim() ?? "";
                }
                catch { }
                return "";
            });
        }

        // ------------------------------------------------------------------
        // Azioni
        // ------------------------------------------------------------------

        private void BtnPulisci_Click(object sender, RoutedEventArgs e)
        {
            // "Utente" torna al valore standard, il cognome del profilo, non al campo vuoto.
            TxtUtente.Text = ProfiloUtenteCorrente.Predefinito.Profilo.Utente;
            TxtTicket1.Text = string.Empty;
            TxtLoco1.Text = string.Empty;
            MostraSecondaLoco(false);
            TxtScadenzaFrancia.Text = string.Empty;
            ChkModificaSoftware.IsChecked = true;
            ChkLog.IsChecked = true;
            ChkDump.IsChecked = true;
            LstTipo.SelectedIndex = -1;
        }

        private async void UpdateSoftwareField()
        {
            if (ChkModificaSoftware != null && ChkModificaSoftware.IsChecked == false)
            {
                // Salta l'aggiornamento automatico se l'utente ha tolto la spunta di autocompletamento
                return;
            }

            if (LstTipo.SelectedItem == null || TxtLoco1 == null || string.IsNullOrWhiteSpace(TxtLoco1.Text) || TxtSoftware == null)
            {
                if (TxtSoftware != null) TxtSoftware.Text = string.Empty;
                return;
            }

            string selectedTipo = TipoScelto;
            string loco1 = TxtLoco1.Text.Trim();

            try
            {
                string softwareValue = await System.Threading.Tasks.Task.Run(() =>
                    FlotteCache.FindSoftware(selectedTipo, loco1) ?? "Non trovato");

                TxtSoftware.Text = softwareValue;
            }
            catch (Exception ex)
            {
                TxtSoftware.Text = "Errore";
                System.Diagnostics.Debug.WriteLine(ex.Message);
            }
        }

        private async void BtnCrea_Click(object sender, RoutedEventArgs e)
        {
            DatiNuovoIntervento dati = LeggiDati();

            if (string.IsNullOrWhiteSpace(dati.Ticket1))
            {
                MessageBox.Show("Inserisci almeno il Ticket 1 per creare le cartelle.", "Avviso", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            try
            {
                string baseLogDump = PersonalAutomationTool.Core.AppConfig.LogAndDumpFolder;

                // Le stesse cartelle dell'anteprima: PianoNuovoIntervento decide nomi e cartelle madri per entrambe.
                string treno1 = await GetTrenoFromDbAsync(dati.Tipo, dati.Loco1);
                string treno2 = string.IsNullOrWhiteSpace(dati.Ticket2) ? "" : await GetTrenoFromDbAsync(dati.Tipo, PianoNuovoIntervento.Loco2Effettiva(dati));
                var cartelle = PianoNuovoIntervento.Cartelle(dati, treno1, treno2);

                await System.Threading.Tasks.Task.Run(() =>
                {
                    foreach (var madre in cartelle)
                    {
                        string cartellaMadre = Path.Combine(baseLogDump, madre.Nome);
                        Directory.CreateDirectory(cartellaMadre);

                        foreach (string sotto in madre.Sottocartelle)
                            Directory.CreateDirectory(Path.Combine(cartellaMadre, sotto));

                        if (madre.FileScadenza is { } file)
                        {
                            string txt = Path.Combine(cartellaMadre, file);
                            if (!File.Exists(txt)) File.WriteAllText(txt, "");
                        }
                    }
                });

                foreach (var madre in cartelle)
                    RegistroAttivita.Predefinito.Registra(TipoAttivita.Cartelle, "Cartelle create", madre.Nome);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Errore durante la creazione delle cartelle: {ex.Message}", "Errore", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                // Le esclusioni valgono solo per la singola creazione: tornano accese entrambe, andata a buon
                // fine o no, così la prossima creazione riparte dal comportamento standard (LOG e DUMP) invece di
                // ripetere un'esclusione dimenticata.
                ChkLog.IsChecked = true;
                ChkDump.IsChecked = true;
                UpdatePreviews();
            }
        }
    }

    /// <summary>Una riga dell'albero dell'anteprima di NUOVO INTERVENTO.</summary>
    /// <param name="Livello">0 = LOG &amp; DUMP, 1 = cartella madre, 2 = sottocartella o file.</param>
    /// <param name="Icona">Glifo di Segoe Fluent Icons.</param>
    /// <param name="Stato">"nuova" o "esistente" per una cartella madre; altrimenti nessuno.</param>
    public sealed record RigaAnteprima(string Testo, int Livello, string Icona, string? Stato = null)
    {
        public Thickness Rientro => new(Livello * 20, 0, 0, 0);
        public bool HaStato => Stato is not null;
        public bool Nuova => Stato == "nuova";
    }
}
