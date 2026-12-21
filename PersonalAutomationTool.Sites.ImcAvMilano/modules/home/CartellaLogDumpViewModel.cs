using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using PersonalAutomationTool.Sites.ImcAvMilano.Core;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.Eventi;
using PersonalAutomationTool.Shell.Finestra;
using PersonalAutomationTool.Shell.Infrastruttura;
using PersonalAutomationTool.Sites.ImcAvMilano;

namespace PersonalAutomationTool.Sites.ImcAvMilano.Modules.Home
{
    /// <summary>
    /// Riquadro in alto a sinistra della HOME: mostra dove si trova la cartella LOG &amp; DUMP e
    /// permette di spostarla (<see cref="MigrazioneCartellaLogDump"/>) o di aprirla in Esplora File.
    /// </summary>
    public sealed class CartellaLogDumpViewModel : ViewModelBase, IDisposable
    {
        private readonly Action<bool, string> _impostaAttesa;
        private readonly IDisposable _sottoscrizione;
        private readonly IDisposable _sottoscrizioneModifiche;
        private bool _spostamentoInCorso;

        /// <param name="impostaAttesa">Mostra o nasconde l'overlay di attesa della HOME con un messaggio.</param>
        public CartellaLogDumpViewModel(Action<bool, string> impostaAttesa)
        {
            _impostaAttesa = impostaAttesa ?? throw new ArgumentNullException(nameof(impostaAttesa));

            SfogliaCommand = new RelayCommand(_ => OnSfoglia(), _ => !_spostamentoInCorso);
            ApplicaCommand = new RelayCommand(_ => OnApplica(), _ => PuoApplicare);
            ApriCommand = new RelayCommand(_ => OnApri(), _ => Gestore is not null);

            _sottoscrizione = BusApplicazione.Predefinito.Sottoscrivi<CartellaLogDumpCambiata>(_ => Aggiorna(reimpostaInserimento: true));

            // Un'unità di rete che si scollega fa scattare l'errore del watcher, che pubblica
            // LogDumpModificato: è il momento di ricontrollare se la cartella è ancora raggiungibile.
            _sottoscrizioneModifiche = BusApplicazione.Predefinito.Sottoscrivi<LogDumpModificato>(evento => _ = VerificaRaggiungibileAsync(CartellaAttiva));

            Aggiorna(reimpostaInserimento: true);
        }

        private static LogDumpPathManager? Gestore => LogDumpPathManager.Corrente;

        public ICommand SfogliaCommand { get; }
        public ICommand ApplicaCommand { get; }
        public ICommand ApriCommand { get; }

        private string _cartellaBaseAttuale = string.Empty;
        /// <summary>La cartella che contiene oggi LOG &amp; DUMP.</summary>
        public string CartellaBaseAttuale
        {
            get => _cartellaBaseAttuale;
            private set => SetProperty(ref _cartellaBaseAttuale, value);
        }

        private string _cartellaAttiva = string.Empty;
        /// <summary>La cartella LOG &amp; DUMP in uso.</summary>
        public string CartellaAttiva
        {
            get => _cartellaAttiva;
            private set => SetProperty(ref _cartellaAttiva, value);
        }

        private string _percorsoInserito = string.Empty;
        /// <summary>Cartella base scritta o scelta con "Sfoglia...", non ancora applicata.</summary>
        public string PercorsoInserito
        {
            get => _percorsoInserito;
            set
            {
                if (!SetProperty(ref _percorsoInserito, value ?? string.Empty)) return;
                OnPropertyChanged(nameof(CartellaRisultante));
                OnPropertyChanged(nameof(PuoApplicare));
                CommandManager.InvalidateRequerySuggested();
            }
        }

        /// <summary>Anteprima: dove finirà LOG &amp; DUMP con il percorso inserito.</summary>
        public string CartellaRisultante
        {
            get
            {
                string testo = MigrazioneCartellaLogDump.PulisciInserimento(PercorsoInserito);
                if (testo.Length == 0 || !Path.IsPathFullyQualified(testo)) return "—";
                try
                {
                    return Path.Combine(LogDumpPathManager.Normalizza(testo), LogDumpPathManager.NomeCartella);
                }
                catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
                {
                    return "—";
                }
            }
        }

        /// <summary>"Applica / Sposta" è attivo solo se il percorso inserito è diverso da quello in uso.</summary>
        public bool PuoApplicare
        {
            get
            {
                if (_spostamentoInCorso || Gestore is null) return false;
                string testo = MigrazioneCartellaLogDump.PulisciInserimento(PercorsoInserito);
                if (testo.Length == 0) return false;
                try
                {
                    return !Path.IsPathFullyQualified(testo) || !LogDumpPathManager.StessoPercorso(testo, CartellaBaseAttuale);
                }
                catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
                {
                    return true; // lo spiegherà la validazione al clic
                }
            }
        }

        private string _descrizione = string.Empty;
        /// <summary>Riga informativa: posizione predefinita o personalizzata, oppure cartella non raggiungibile.</summary>
        public string Descrizione
        {
            get => _descrizione;
            private set => SetProperty(ref _descrizione, value);
        }

        private bool _nonRaggiungibile;
        public bool NonRaggiungibile
        {
            get => _nonRaggiungibile;
            private set => SetProperty(ref _nonRaggiungibile, value);
        }

        private void Aggiorna(bool reimpostaInserimento)
        {
            var gestore = Gestore;
            if (gestore is null)
            {
                CartellaBaseAttuale = string.Empty;
                CartellaAttiva = string.Empty;
                Descrizione = string.Empty;
                return;
            }

            CartellaBaseAttuale = gestore.CartellaBase;
            CartellaAttiva = gestore.CartellaLogDump;
            NonRaggiungibile = false;
            Descrizione = DescrizionePosizione(gestore);

            if (reimpostaInserimento)
                PercorsoInserito = CartellaBaseAttuale;

            OnPropertyChanged(nameof(PuoApplicare));
            CommandManager.InvalidateRequerySuggested();

            _ = VerificaRaggiungibileAsync(CartellaAttiva);
        }

        /// <summary>
        /// Controllo di esistenza fuori dal thread UI: su un'unità di rete scollegata può durare
        /// secondi, e la HOME si costruisce all'avvio.
        /// </summary>
        private async Task VerificaRaggiungibileAsync(string cartella)
        {
            var gestore = Gestore;
            if (gestore is null || cartella.Length == 0) return;

            bool raggiungibile;
            try
            {
                // Come il resto del programma: se la cartella manca la si crea, e solo se non è
                // possibile crearla (unità scollegata, permessi) è davvero irraggiungibile.
                raggiungibile = await Task.Run(() =>
                {
                    gestore.GetLogDumpDirectory();
                    return Directory.Exists(cartella);
                });
            }
            catch (Exception)
            {
                raggiungibile = false;
            }

            // Nel frattempo la cartella può essere cambiata: il risultato vale solo per quella controllata.
            if (!string.Equals(cartella, CartellaAttiva, StringComparison.OrdinalIgnoreCase)) return;

            NonRaggiungibile = !raggiungibile;
            Descrizione = raggiungibile
                ? DescrizionePosizione(gestore)
                : "Cartella non raggiungibile: unità scollegata o permessi mancanti.";
        }

        private static string DescrizionePosizione(LogDumpPathManager gestore) =>
            gestore.Personalizzata ? "Posizione personalizzata." : "Posizione predefinita (Desktop).";

        private void OnSfoglia()
        {
            string iniziale = MigrazioneCartellaLogDump.PulisciInserimento(PercorsoInserito);
            var dialogo = new Microsoft.Win32.OpenFolderDialog
            {
                Title = "Scegli dove creare la cartella LOG & DUMP",
                Multiselect = false,
                InitialDirectory = Directory.Exists(iniziale) ? iniziale : CartellaBaseAttuale
            };

            var proprietario = Application.Current?.MainWindow;
            bool? scelta = proprietario is not null ? dialogo.ShowDialog(proprietario) : dialogo.ShowDialog();
            if (scelta == true)
                PercorsoInserito = dialogo.FolderName;
        }

        private async void OnApplica()
        {
            var gestore = Gestore;
            if (gestore is null || _spostamentoInCorso) return;

            // La validazione controlla che la cartella esista: fuori dal thread UI, perché su un
            // percorso di rete irraggiungibile la risposta può arrivare dopo secondi.
            string inserito = PercorsoInserito;
            string baseAttuale = gestore.CartellaBase;
            _spostamentoInCorso = true;
            CommandManager.InvalidateRequerySuggested();
            _impostaAttesa(true, "Verifica della cartella indicata...");
            string? errore;
            try
            {
                errore = await Task.Run(() => MigrazioneCartellaLogDump.Valida(baseAttuale, inserito));
            }
            catch (Exception ex)
            {
                errore = ex.Message;
            }
            finally
            {
                _spostamentoInCorso = false;
                _impostaAttesa(false, string.Empty);
                CommandManager.InvalidateRequerySuggested();
            }

            if (errore is not null)
            {
                MessageBox.Show(errore, "Cartella LOG & DUMP", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            string nuovaBase = LogDumpPathManager.Normalizza(MigrazioneCartellaLogDump.PulisciInserimento(inserito));
            string vecchia = gestore.CartellaLogDump;
            string nuova = Path.Combine(nuovaBase, LogDumpPathManager.NomeCartella);

            var conferma = MessageBox.Show(
                "Spostare la cartella LOG & DUMP?\n\n" +
                $"Da:  {vecchia}\nA:     {nuova}\n\n" +
                "Tutto il contenuto verrà copiato e verificato file per file. Solo se la copia è completa e identica, " +
                "la vecchia cartella LOG & DUMP verrà ELIMINATA DEFINITIVAMENTE (non finisce nel Cestino).\n\n" +
                "Prima di procedere chiudi i file aperti da LOG & DUMP (Excel, PDF, finestre di Esplora File).\n\n" +
                "Procedere?",
                "Sposta LOG & DUMP", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
            if (conferma != MessageBoxResult.Yes) return;

            // Lo spostamento di LOG & DUMP ferma e riavvia i servizi di Milano: nessun cambio di cantiere nel frattempo.
            using var operazione = OperazioniMilano.Segna("spostamento della cartella LOG & DUMP");
            _spostamentoInCorso = true;
            OnPropertyChanged(nameof(PuoApplicare));
            CommandManager.InvalidateRequerySuggested();
            _impostaAttesa(true, "Spostamento di LOG & DUMP in corso...");

            // Tutta la finestra resta bloccata durante lo spostamento, non solo la HOME: da un'altra
            // schermata (CARTELLE, PDF, EXCEL) si potrebbe scrivere nella vecchia cartella mentre viene
            // copiata ed eliminata.
            var finestra = Application.Current?.MainWindow;
            bool finestraAbilitata = finestra?.IsEnabled ?? true;
            if (finestra is not null) finestra.IsEnabled = false;

            // Un messaggio arrivato in ritardo (Progress consegna in modo asincrono) non deve riaprire
            // l'overlay dopo la fine.
            IProgress<string> avanzamento = new Progress<string>(messaggio =>
            {
                if (_spostamentoInCorso) _impostaAttesa(true, messaggio);
            });

            EsitoMigrazioneLogDump esito;
            try
            {
                esito = await Task.Run(() => MigrazioneCartellaLogDump.Esegui(gestore, nuovaBase, OperazioniMigrazioneLogDump.Predefinite, avanzamento));
            }
            catch (Exception ex)
            {
                // Esegui non lancia: questo è solo un paracadute contro un crash dell'applicazione.
                esito = new EsitoMigrazioneLogDump { Errore = ex.Message, VecchiaCartella = vecchia, NuovaCartella = nuova };
            }
            finally
            {
                _spostamentoInCorso = false;
                if (finestra is not null) finestra.IsEnabled = finestraAbilitata;
                _impostaAttesa(false, string.Empty);
                Aggiorna(reimpostaInserimento: true);
            }

            MostraEsito(esito);
        }

        private static void MostraEsito(EsitoMigrazioneLogDump esito)
        {
            if (!esito.Riuscita)
            {
                MessageBox.Show(
                    $"Spostamento non eseguito.\n\n{esito.Errore}\n\nLa cartella LOG & DUMP in uso è rimasta:\n{esito.VecchiaCartella}",
                    "Sposta LOG & DUMP", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            string copiati = $"File copiati e verificati: {esito.FileCopiati} ({MigrazioneCartellaLogDump.FormattaByte(esito.ByteCopiati)}).";

            if (esito.NonEliminati.Count == 0)
            {
                MessageBox.Show(
                    $"Cartella LOG & DUMP spostata in:\n{esito.NuovaCartella}\n\n{copiati}\nLa vecchia cartella è stata eliminata.",
                    "Sposta LOG & DUMP", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            string elenco = string.Join("\n", esito.NonEliminati.Take(10).Select(v => "• " + v));
            if (esito.NonEliminati.Count > 10)
                elenco += $"\n… e altri {esito.NonEliminati.Count - 10}";

            MessageBox.Show(
                $"Cartella LOG & DUMP spostata in:\n{esito.NuovaCartella}\n\n{copiati}\n\n" +
                $"Alcuni elementi della vecchia cartella non sono stati eliminati e sono ancora in:\n{esito.VecchiaCartella}\n\n{elenco}\n\n" +
                "Controllali e, se non servono più, eliminali a mano. Il programma usa già la nuova cartella.",
                "Sposta LOG & DUMP", MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        private void OnApri()
        {
            var gestore = Gestore;
            if (gestore is null) return;

            string cartella = gestore.GetLogDumpDirectory();
            if (!Directory.Exists(cartella))
            {
                MessageBox.Show($"La cartella non è raggiungibile:\n{cartella}", "Cartella LOG & DUMP", MessageBoxButton.OK, MessageBoxImage.Warning);
                Aggiorna(reimpostaInserimento: false);
                return;
            }

            try
            {
                Process.Start(new ProcessStartInfo(cartella) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Impossibile aprire la cartella:\n{ex.Message}", "Cartella LOG & DUMP", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        public void Dispose()
        {
            _sottoscrizione.Dispose();
            _sottoscrizioneModifiche.Dispose();
        }
    }
}
