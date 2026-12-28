using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using PersonalAutomationTool.Shell.Infrastruttura;
using PersonalAutomationTool.Sites.ImcFiorenza.Lavoro;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Pagine
{
    /// <summary>
    /// Ciò che il riquadro «Cartella work» chiede a Windows: messaggi, scelta di una cartella, Esplora file. A parte, così i test
    /// provano tutto il giro senza finestre.
    /// </summary>
    /// <param name="Messaggio">Testo, icona e se è una domanda Sì/No; vero se l'utente ha risposto Sì.</param>
    /// <param name="ScegliCartella">Dalla cartella iniziale a quella scelta; null se l'utente annulla.</param>
    /// <param name="Apri">Apre la cartella in Esplora file; null se si è aperta, altrimenti il motivo.</param>
    internal sealed record DialoghiWork(
        Func<string, MessageBoxImage, bool, bool> Messaggio,
        Func<string, string?> ScegliCartella,
        Func<string, string?> Apri)
    {
        private const string Titolo = "Cartella work";

        public static DialoghiWork DiWindows() => new(
            Messaggio: (testo, icona, domanda) =>
                MessageBox.Show(testo, Titolo, domanda ? MessageBoxButton.YesNo : MessageBoxButton.OK, icona,
                    domanda ? MessageBoxResult.No : MessageBoxResult.OK) == MessageBoxResult.Yes,
            ScegliCartella: iniziale =>
            {
                var dialogo = new Microsoft.Win32.OpenFolderDialog
                {
                    Title = "Scegli dove creare la cartella work",
                    Multiselect = false,
                    InitialDirectory = iniziale
                };
                bool? scelta = Application.Current?.MainWindow is { } finestra ? dialogo.ShowDialog(finestra) : dialogo.ShowDialog();
                return scelta == true ? dialogo.FolderName : null;
            },
            Apri: cartella =>
            {
                try
                {
                    using var processo = Process.Start(new ProcessStartInfo(cartella) { UseShellExecute = true });
                    return null;
                }
                catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException)
                {
                    return ex.Message;
                }
            });
    }

    /// <summary>
    /// Il riquadro «Cartella work» nelle Impostazioni di IMC Fiorenza: dov'è la cartella di lavoro, se è raggiungibile, e i
    /// comandi per aprirla o spostarla (<see cref="SpostamentoWork"/>). Vive quanto l'attivazione del sito: è lui che crea «work» e
    /// «Blueprints» all'avvio e le ricrea se mancano. Dal thread UI; ogni accesso al disco avviene fuori.
    /// </summary>
    public sealed class CartellaWorkViewModel : ViewModelBase
    {
        private static readonly TimeSpan AttesaMassimaArresto = TimeSpan.FromSeconds(2);

        private readonly CartellaWork _cartella;
        private readonly Func<string, IDisposable> _iniziaOperazione;
        private readonly DialoghiWork _dialoghi;
        private readonly SorveglianzaWork? _sorveglianza;

        /// <summary>L'ultima verifica avviata: uno spostamento la attende, così non ricrea la cartella che si sta eliminando.</summary>
        private Task _verifica = Task.CompletedTask;

        private bool _fermato;

        /// <param name="iniziaOperazione">Segna uno spostamento in corso: finché dura, il cantiere non si può lasciare.</param>
        /// <param name="sorveglianza">Avvisa se le cartelle spariscono; da qui si arma, si ferma per uno spostamento e si smaltisce.</param>
        public CartellaWorkViewModel(CartellaWork cartella, Func<string, IDisposable> iniziaOperazione, SorveglianzaWork? sorveglianza)
            : this(cartella, iniziaOperazione, DialoghiWork.DiWindows(), sorveglianza)
        {
        }

        internal CartellaWorkViewModel(CartellaWork cartella, Func<string, IDisposable> iniziaOperazione, DialoghiWork dialoghi,
                                       SorveglianzaWork? sorveglianza = null)
        {
            _sorveglianza = sorveglianza;
            _cartella = cartella ?? throw new ArgumentNullException(nameof(cartella));
            _iniziaOperazione = iniziaOperazione ?? throw new ArgumentNullException(nameof(iniziaOperazione));
            _dialoghi = dialoghi ?? throw new ArgumentNullException(nameof(dialoghi));
            _percorsoInserito = cartella.CartellaBase;
            _descrizione = DescrizionePosizione();

            SfogliaCommand = new RelayCommand(_ => Sfoglia(), _ => !InCorso);
            ApplicaCommand = new RelayCommand(_ => _ = ApplicaAsync(), _ => PuoApplicare);
            ApriCommand = new RelayCommand(_ => _ = ApriAsync(), _ => !InCorso);
        }

        /// <summary>Una verifica è finita: «work», o le cartelle al suo interno, possono essere cambiate. Dal thread UI.</summary>
        public event EventHandler? Verificata;

        public ICommand SfogliaCommand { get; }
        public ICommand ApplicaCommand { get; }
        public ICommand ApriCommand { get; }

        /// <summary>La cartella «work» in uso.</summary>
        public string CartellaAttiva => _cartella.Percorso;

        private string _percorsoInserito;
        /// <summary>La cartella base scritta o scelta con «Sfoglia…», non ancora applicata.</summary>
        public string PercorsoInserito
        {
            get => _percorsoInserito;
            set
            {
                if (!SetProperty(ref _percorsoInserito, value ?? string.Empty)) return;
                OnPropertyChanged(nameof(CartellaRisultante));
                AggiornaComandi();
            }
        }

        /// <summary>Anteprima: dove finirà «work» con il percorso inserito.</summary>
        public string CartellaRisultante
        {
            get
            {
                string testo = SpostamentoWork.PulisciInserimento(PercorsoInserito);
                if (testo.Length == 0 || !Path.IsPathFullyQualified(testo)) return "—";
                try
                {
                    return Path.Combine(CartellaWork.Normalizza(testo), CartellaWork.NomeCartella);
                }
                catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
                {
                    return "—";
                }
            }
        }

        /// <summary>«Applica e sposta» è attivo solo se il percorso inserito è diverso da quello in uso.</summary>
        public bool PuoApplicare
        {
            get
            {
                string testo = SpostamentoWork.PulisciInserimento(PercorsoInserito);
                if (InCorso || testo.Length == 0) return false;
                try
                {
                    return !Path.IsPathFullyQualified(testo) || !CartellaWork.StessoPercorso(testo, _cartella.CartellaBase);
                }
                catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
                {
                    return true; // lo spiegherà la validazione al clic
                }
            }
        }

        private string _descrizione;
        /// <summary>Posizione predefinita o scelta dall'utente, oppure cartella non raggiungibile.</summary>
        public string Descrizione
        {
            get => _descrizione;
            private set => SetProperty(ref _descrizione, value);
        }

        private StatoWork _stato;
        /// <summary>L'esito dell'ultima verifica; prima della prima, si presume che la cartella ci sia.</summary>
        public StatoWork Stato
        {
            get => _stato;
            private set
            {
                if (!SetProperty(ref _stato, value)) return;
                OnPropertyChanged(nameof(Problema));
                OnPropertyChanged(nameof(EtichettaStato));
            }
        }

        /// <summary>Manca «work» o «Blueprints», e non si riesce a crearla.</summary>
        public bool Problema => Stato != StatoWork.Pronta;

        /// <summary>Il testo del bollino.</summary>
        public string EtichettaStato => Stato switch
        {
            StatoWork.Pronta => "Raggiungibile",
            StatoWork.SenzaBlueprints => "Manca Blueprints",
            _ => "Non raggiungibile",
        };

        private bool _inCorso;
        /// <summary>Una verifica o uno spostamento chiesto dall'utente è in corso: la pagina mostra l'attesa.</summary>
        public bool InCorso
        {
            get => _inCorso;
            private set
            {
                if (SetProperty(ref _inCorso, value)) AggiornaComandi();
            }
        }

        private string _avanzamento = string.Empty;
        /// <summary>Che cosa sta succedendo, mentre <see cref="InCorso"/>.</summary>
        public string Avanzamento
        {
            get => _avanzamento;
            private set => SetProperty(ref _avanzamento, value);
        }

        private void AggiornaComandi()
        {
            OnPropertyChanged(nameof(PuoApplicare));
            CommandManager.InvalidateRequerySuggested();
        }

        /// <summary>
        /// Crea «work» e «Blueprints» se mancano e aggiorna lo stato mostrato. All'attivazione del sito, appena una delle due
        /// sparisce, quando si apre la pagina e quando la finestra torna in vista. Non fa nulla durante uno spostamento, che alla fine verifica da sé.
        /// </summary>
        public Task VerificaAsync() => InCorso || _fermato ? Task.CompletedTask : _verifica = VerificaOraAsync();

        private async Task VerificaOraAsync()
        {
            string controllata = CartellaAttiva;
            var stato = await Task.Run(() =>
            {
                var esito = _cartella.Assicura();
                if (_sorveglianza is null) return esito;
                bool eraAttiva = _sorveglianza.Attiva;
                _sorveglianza.Arma();
                // Appena accesa: ciò che è sparito un attimo prima non ha dato nessun evento.
                return eraAttiva ? esito : _cartella.Assicura();
            });
            // Nel frattempo la cartella può essere cambiata: il risultato vale solo per quella controllata.
            if (_fermato || !string.Equals(controllata, CartellaAttiva, StringComparison.OrdinalIgnoreCase)) return;

            Stato = stato;
            Descrizione = stato switch
            {
                StatoWork.Pronta => DescrizionePosizione(),
                StatoWork.SenzaBlueprints => "Dentro work manca la cartella Blueprints e non si riesce a crearla: controlla che non ci sia un file con lo stesso nome.",
                _ => "Cartella non raggiungibile: unità scollegata o permessi mancanti.",
            };
            Verificata?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>
        /// Il cantiere si lascia: la sorveglianza si spegne, nessuna verifica parte più, e quella in corso si attende (uno spostamento in corso, invece,
        /// impedisce già di lasciarlo). Su un percorso di rete che non risponde l'attesa è limitata: il lavoro rimasto finisce da
        /// sé e il suo risultato si scarta.
        /// </summary>
        internal Task FermaAsync()
        {
            _fermato = true;
            _sorveglianza?.Dispose();
            return _verifica.IsCompleted ? Task.CompletedTask : Task.WhenAny(_verifica, Task.Delay(AttesaMassimaArresto));
        }

        private string DescrizionePosizione() =>
            _cartella.Personalizzata ? "Posizione personalizzata." : "Posizione predefinita (Desktop).";

        private void Sfoglia()
        {
            string iniziale = SpostamentoWork.PulisciInserimento(PercorsoInserito);
            if (_dialoghi.ScegliCartella(Directory.Exists(iniziale) ? iniziale : _cartella.CartellaBase) is { } scelta)
                PercorsoInserito = scelta;
        }

        internal async Task ApriAsync()
        {
            await VerificaAsync();
            if (Stato == StatoWork.NonRaggiungibile)
                _dialoghi.Messaggio($"La cartella non è raggiungibile:\n{CartellaAttiva}", MessageBoxImage.Warning, false);
            else if (_dialoghi.Apri(CartellaAttiva) is { } motivo)
                _dialoghi.Messaggio($"Impossibile aprire la cartella:\n{motivo}", MessageBoxImage.Error, false);
        }

        /// <summary>Controlla il percorso inserito, chiede conferma e sposta la cartella, con l'esito a video.</summary>
        internal async Task ApplicaAsync()
        {
            if (!PuoApplicare) return;

            string inserito = PercorsoInserito;
            string vecchia = CartellaAttiva;
            string nuova = CartellaRisultante;

            // Fuori dal thread UI: su un percorso di rete irraggiungibile la risposta può arrivare dopo secondi.
            Avanzamento = "Verifica della cartella indicata...";
            InCorso = true;
            string? errore;
            bool giaPresente = false;
            try
            {
                await _verifica;
                (errore, giaPresente) = await Task.Run(() =>
                    (SpostamentoWork.Valida(_cartella.CartellaBase, inserito), Directory.Exists(nuova)));
            }
            catch (Exception ex)
            {
                errore = ex.Message;
            }
            finally
            {
                InCorso = false;
            }

            if (errore is not null)
            {
                _dialoghi.Messaggio(errore, MessageBoxImage.Warning, false);
                return;
            }

            string unione = giaPresente
                ? "Nella nuova posizione c'è già una cartella «work»: i contenuti verranno uniti, senza sovrascrivere nulla.\n\n"
                : string.Empty;
            bool conferma = _dialoghi.Messaggio(
                "Spostare la cartella work?\n\n" +
                $"Da:  {vecchia}\nA:     {nuova}\n\n" + unione +
                "Tutto il contenuto verrà copiato e verificato file per file. Solo se la copia è completa e identica, " +
                "la vecchia cartella work verrà ELIMINATA DEFINITIVAMENTE (non finisce nel Cestino).\n\n" +
                "Prima di procedere chiudi i file aperti da work (Excel, PDF, finestre di Esplora File).\n\n" +
                "Procedere?", MessageBoxImage.Warning, true);
            if (!conferma) return;

            using var operazione = _iniziaOperazione("spostamento della cartella work");
            Avanzamento = "Spostamento della cartella work in corso...";
            InCorso = true;

            // Tutta la finestra resta bloccata, non solo questa pagina: nessuno deve scrivere nella vecchia cartella mentre viene
            // copiata ed eliminata.
            var finestra = Application.Current?.MainWindow;
            bool finestraAbilitata = finestra?.IsEnabled ?? true;
            if (finestra is not null) finestra.IsEnabled = false;

            IProgress<string> avanzamento = new Progress<string>(messaggio => Avanzamento = messaggio);
            EsitoSpostamentoWork esito;
            try
            {
                await _verifica;
                esito = await Task.Run(() =>
                {
                    _sorveglianza?.Ferma(); // la vecchia cartella sta per sparire apposta; la verifica finale riaccende
                    return SpostamentoWork.Esegui(_cartella, inserito, avanzamento);
                });
            }
            catch (Exception ex)
            {
                // Esegui non lancia: è solo un paracadute contro un crash dell'applicazione.
                esito = new EsitoSpostamentoWork { Errore = ex.Message, VecchiaCartella = vecchia, NuovaCartella = nuova };
            }
            finally
            {
                if (finestra is not null) finestra.IsEnabled = finestraAbilitata;
                InCorso = false;
            }

            OnPropertyChanged(nameof(CartellaAttiva));
            if (esito.Riuscita) PercorsoInserito = _cartella.CartellaBase;
            AggiornaComandi();
            await VerificaAsync();
            MostraEsito(esito);
        }

        private void MostraEsito(EsitoSpostamentoWork esito)
        {
            if (!esito.Riuscita)
            {
                _dialoghi.Messaggio($"Spostamento non eseguito.\n\n{esito.Errore}\n\nLa cartella work in uso è rimasta:\n{esito.VecchiaCartella}",
                    MessageBoxImage.Error, false);
                return;
            }

            if (!esito.VecchiaCartellaTrovata)
            {
                _dialoghi.Messaggio($"Da ora la cartella work è:\n{esito.NuovaCartella}\n\n" +
                                    $"La vecchia non c'è o non si raggiunge, quindi non è stato copiato né eliminato nulla:\n{esito.VecchiaCartella}\n\n" +
                                    "Se era su un'unità scollegata, il suo contenuto è ancora lì.", MessageBoxImage.Warning, false);
                return;
            }

            string fatto = $"Cartella work spostata in:\n{esito.NuovaCartella}\n\n" +
                           $"File copiati e verificati: {esito.FileCopiati} ({SpostamentoWork.FormattaByte(esito.ByteCopiati)}).";
            if (esito.NonEliminati.Count == 0)
            {
                _dialoghi.Messaggio($"{fatto}\nLa vecchia cartella è stata eliminata.", MessageBoxImage.Information, false);
                return;
            }

            string elenco = string.Join("\n", esito.NonEliminati.Take(10).Select(v => "• " + v));
            if (esito.NonEliminati.Count > 10) elenco += $"\n… e altri {esito.NonEliminati.Count - 10}";
            _dialoghi.Messaggio(
                $"{fatto}\n\nAlcuni elementi della vecchia cartella non sono stati eliminati e sono ancora in:\n{esito.VecchiaCartella}\n\n{elenco}\n\n" +
                "Controllali e, se non servono più, eliminali a mano. Il programma usa già la nuova cartella.",
                MessageBoxImage.Warning, false);
        }
    }
}
