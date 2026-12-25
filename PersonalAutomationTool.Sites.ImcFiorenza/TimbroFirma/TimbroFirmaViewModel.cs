using System;
using System.ComponentModel;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using PersonalAutomationTool.Shell.Infrastruttura;

namespace PersonalAutomationTool.Sites.ImcFiorenza.TimbroFirma
{
    /// <summary>
    /// «Timbro e Firma (ISCOT)» nelle Impostazioni: il CID, che è quello del profilo, e la firma in PNG. Tutto resta nella cartella del sito, su
    /// questo PC. Dal thread UI.
    /// </summary>
    public sealed class TimbroFirmaViewModel : ViewModelBase
    {
        private readonly ProfiloFiorenza _profilo;
        private readonly Func<string?> _scegliFile;
        private readonly Func<string, bool> _conferma;
        private readonly Action<string, Exception?> _anomalia;

        /// <param name="scegliFile">Chiede il PNG; null se si annulla.</param>
        /// <param name="conferma">Una domanda Sì/No.</param>
        internal TimbroFirmaViewModel(ProfiloFiorenza profilo, Func<string?> scegliFile, Func<string, bool> conferma, Action<string, Exception?> anomalia)
        {
            (_profilo, _scegliFile, _conferma, _anomalia) = (profilo, scegliFile, conferma, anomalia);
            CaricaCommand = new RelayCommand(_ => _ = CaricaAsync(), _ => !InCorso);
            RimuoviCommand = new RelayCommand(_ => Rimuovi(), _ => !InCorso && Rimuovibile);
            _profilo.PropertyChanged += OnProfiloCambiato;
        }

        /// <summary>In stampatello maiuscolo, comunque lo si scriva: si salva appena si lascia il campo.</summary>
        public string Cid
        {
            get => _profilo.Cid;
            set
            {
                string cid = TimbroIscot.Maiuscolo(value);
                if (cid != _profilo.Cid) Esito(_profilo.Salva(_profilo.Nome, _profilo.Cognome, cid), cid.Length == 0 ? "CID tolto." : $"CID salvato: {cid}.");
                OnPropertyChanged(); // anche se è lo stesso: nel campo restano gli spazi appena scritti
            }
        }

        public ICommand CaricaCommand { get; }
        public ICommand RimuoviCommand { get; }

        /// <summary>La firma com'è salvata, senza i margini vuoti; null se non c'è.</summary>
        public BitmapSource? Anteprima => _profilo.Timbro.Firma?.Immagine;

        public bool HaFirma => Anteprima is not null;
        public string Stato => HaFirma ? "Firma caricata" : "Nessuna firma caricata";

        /// <summary>La firma salvata non si legge più; vuoto se va tutto bene.</summary>
        public string Problema => _profilo.ProblemaFirma ?? string.Empty;
        public bool HaProblema => Problema.Length > 0;

        /// <summary>C'è una copia da eliminare, anche se non si legge più.</summary>
        public bool Rimuovibile => HaFirma || HaProblema;

        /// <summary>Che cosa manca ancora perché i documenti escano completi; vuoto se nulla.</summary>
        public string Manca => HaProblema ? string.Empty : _profilo.Timbro switch
        {
            { Cid.Length: 0, Firma: null } => "Finché mancano, il riquadro «Timbro e Firma» dei documenti resta vuoto.",
            { Cid.Length: 0 } => "Manca il CID: nei documenti andrà solo la firma.",
            { Firma: null } => "Manca la firma: nei documenti andrà solo il CID, e la DDC resterà da firmare a mano.",
            _ => string.Empty,
        };
        public bool HaManca => Manca.Length > 0;

        private string _messaggio = string.Empty;
        /// <summary>L'esito dell'ultima azione; vuoto per nessuno.</summary>
        public string Messaggio { get => _messaggio; private set { if (SetProperty(ref _messaggio, value)) OnPropertyChanged(nameof(HaMessaggio)); } }
        public bool HaMessaggio => Messaggio.Length > 0;

        private bool _errore;
        public bool Errore { get => _errore; private set => SetProperty(ref _errore, value); }

        private bool _inCorso;
        public bool InCorso { get => _inCorso; private set { if (SetProperty(ref _inCorso, value)) CommandManager.InvalidateRequerySuggested(); } }

        internal async Task CaricaAsync()
        {
            if (InCorso || _scegliFile() is not { } percorso) return;
            InCorso = true;
            try
            {
                var firma = await Task.Run(() => ImmagineFirma.DaFile(percorso));
                Esito(_profilo.SalvaFirma(firma), "Firma caricata. La copia è su questo PC: il file originale non serve più.");
            }
            catch (InvalidDataException ex)
            {
                Esito($"Firma non caricata. {ex.Message}", string.Empty);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _anomalia("IMC Fiorenza: firma non caricata", ex);
                Esito($"Il file non si riesce a leggere: {ex.Message}", string.Empty);
            }
            finally
            {
                InCorso = false;
            }
        }

        private void Rimuovi()
        {
            if (!_conferma("Rimuovere la firma da questo PC? I documenti nuovi avranno solo il CID. Quelli già fatti non cambiano.")) return;
            Esito(_profilo.TogliFirma(), "Firma rimossa da questo PC.");
        }

        private void Esito(string? errore, string fatto)
        {
            Errore = errore is not null;
            Messaggio = errore ?? fatto;
            AggiornaTutto();
        }

        private void OnProfiloCambiato(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName is nameof(ProfiloFiorenza.Cid) or nameof(ProfiloFiorenza.Timbro)) AggiornaTutto();
        }

        private void AggiornaTutto()
        {
            foreach (string proprieta in new[] { nameof(Cid), nameof(Anteprima), nameof(HaFirma), nameof(Stato), nameof(Problema), nameof(HaProblema), nameof(Rimuovibile), nameof(Manca), nameof(HaManca) })
                OnPropertyChanged(proprieta);
            CommandManager.InvalidateRequerySuggested();
        }

        /// <summary>Il sito si chiude: il profilo non la avvisa più.</summary>
        internal void Ferma() => _profilo.PropertyChanged -= OnProfiloCambiato;

        internal static string? ScegliFileDiWindows()
        {
            var dialogo = new Microsoft.Win32.OpenFileDialog { Title = "Scegli la tua firma", Filter = "Immagine PNG (*.png)|*.png", CheckFileExists = true };
            bool? scelta = Application.Current?.MainWindow is { } finestra ? dialogo.ShowDialog(finestra) : dialogo.ShowDialog();
            return scelta == true ? dialogo.FileName : null;
        }

        internal static bool ConfermaDiWindows(string domanda) =>
            MessageBox.Show(domanda, TimbroIscot.Sezione, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;
    }
}
