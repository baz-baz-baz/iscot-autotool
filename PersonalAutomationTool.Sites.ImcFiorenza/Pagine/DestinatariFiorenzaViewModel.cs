using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using PersonalAutomationTool.Shell.Infrastruttura;
using PersonalAutomationTool.Sites.ImcFiorenza.Condivisi;
using PersonalAutomationTool.Sites.ImcFiorenza.Posta;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Pagine
{
    /// <summary>
    /// Sviluppo › Destinatari mail: chi riceve le «DDC &amp; Report», in A e in CC. Quelli del file su SharePoint si vedono soltanto: si cambiano
    /// lì. Finché su SharePoint il file non c'è si scrivono qui, o si prendono dall'ultima mail inviata, e si esporta il file da metterci. Il
    /// programma non scrive mai su SharePoint. Dal thread UI.
    /// </summary>
    public sealed class DestinatariFiorenzaViewModel : ViewModelBase
    {
        private readonly FonteDestinatari _fonte;
        private readonly IPosta _posta;
        private readonly Func<string, string?> _scegliFile;

        /// <param name="scegliFile">Dal nome proposto al file da scrivere; null se l'utente annulla.</param>
        internal DestinatariFiorenzaViewModel(FonteDestinatari fonte, IPosta posta, Func<string, string?> scegliFile)
        {
            (_fonte, _posta, _scegliFile) = (fonte, posta, scegliFile);
            SalvaCommand = new RelayCommand(_ => Salva(), _ => Modificabili && Modificati && !InCorso);
            UltimaMailCommand = new RelayCommand(_ => _ = PrendiDaUltimaMailAsync(), _ => Modificabili && !InCorso);
            EsportaCommand = new RelayCommand(_ => Esporta(), _ => !_fonte.Attuali.Vuoti);
            Rileggi();
        }

        internal static string? ScegliFileDiWindows(string nome)
        {
            var dialogo = new Microsoft.Win32.SaveFileDialog { Title = "Esporta il file per SharePoint", FileName = nome, DefaultExt = ".json", Filter = "Destinatari (*.json)|*.json", OverwritePrompt = true };
            bool? scelta = Application.Current?.MainWindow is { } finestra ? dialogo.ShowDialog(finestra) : dialogo.ShowDialog();
            return scelta == true ? dialogo.FileName : null;
        }

        public ICommand SalvaCommand { get; }
        public ICommand UltimaMailCommand { get; }
        public ICommand EsportaCommand { get; }

        private string _a = string.Empty;
        /// <summary>Uno per riga.</summary>
        public string A { get => _a; set { if (SetProperty(ref _a, value ?? string.Empty)) Modificati = true; } }

        private string _cc = string.Empty;
        public string Cc { get => _cc; set { if (SetProperty(ref _cc, value ?? string.Empty)) Modificati = true; } }

        private bool _modificati;
        /// <summary>Scritti e non ancora salvati.</summary>
        public bool Modificati { get => _modificati; private set { if (SetProperty(ref _modificati, value)) CommandManager.InvalidateRequerySuggested(); } }

        /// <summary>Non arrivano da SharePoint: qui si possono scrivere.</summary>
        public bool Modificabili => _fonte.Stato.Origine != OrigineDati.SharePoint;

        public string Spiegazione => Modificabili
            ? $"Su SharePoint non c'è un file «{FonteDestinatari.NomeFile}» leggibile: valgono questi, salvati su questo PC. Per darli a tutti, esporta il file e mettilo nella cartella condivisa: da quel momento comanda quello."
            : $"Arrivano da «{FonteDestinatari.NomeFile}» nella cartella condivisa: si cambiano lì, e qui si aggiornano da soli.";

        private bool _inCorso;
        public bool InCorso { get => _inCorso; private set { if (SetProperty(ref _inCorso, value)) CommandManager.InvalidateRequerySuggested(); } }

        private string _messaggio = string.Empty;
        public string Messaggio { get => _messaggio; private set { if (SetProperty(ref _messaggio, value)) OnPropertyChanged(nameof(HaMessaggio)); } }
        public bool HaMessaggio => Messaggio.Length > 0;

        private bool _errore;
        public bool Errore { get => _errore; private set => SetProperty(ref _errore, value); }

        /// <summary>SharePoint è stato riletto, o la catena ha trovato i destinatari da sé: ciò che si sta scrivendo resta, se si può ancora salvare.</summary>
        internal void Rileggi()
        {
            if (!Modificati || !Modificabili)
            {
                Mostra(_fonte.Attuali);
                Modificati = false;
            }
            OnPropertyChanged(nameof(Modificabili));
            OnPropertyChanged(nameof(Spiegazione));
            CommandManager.InvalidateRequerySuggested();
        }

        private void Mostra(DestinatariMail destinatari)
        {
            A = string.Join(Environment.NewLine, destinatari.A);
            Cc = string.Join(Environment.NewLine, destinatari.Cc);
        }

        private void Di(string messaggio, bool errore)
        {
            Errore = errore;
            Messaggio = messaggio;
        }

        private void Salva()
        {
            try
            {
                _fonte.SalvaQui(new DestinatariMail(DestinatariMail.Elenco(A), DestinatariMail.Elenco(Cc)));
                Modificati = false;
                Rileggi();
                Di("Salvati su questo PC.", errore: false);
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
            {
                Di($"Non salvati: {ex.Message}.", errore: true);
            }
        }

        internal async Task PrendiDaUltimaMailAsync()
        {
            InCorso = true;
            Di("Cerco l'ultima «DDC & Report» nella Posta inviata…", errore: false);
            try
            {
                if (await _posta.UltimiDestinatariAsync() is not { } trovati)
                {
                    Di("Nella Posta inviata non c'è nessuna mail «DDC & Report».", errore: true);
                    return;
                }
                Mostra(trovati);
                Di("Presi dall'ultima «DDC & Report» inviata: controllali e premi «Salva su questo PC».", errore: false);
            }
            catch (PostaException ex)
            {
                Di(ex.Message, errore: true);
            }
            finally
            {
                InCorso = false;
            }
        }

        private void Esporta()
        {
            if (_scegliFile(FonteDestinatari.NomeFile) is not { } file) return;
            try
            {
                ScritturaAtomica.Scrivi(file, _fonte.Attuali.Scrivi());
                Di($"Esportato in {file}. Mettilo nella cartella condivisa con il nome «{FonteDestinatari.NomeFile}».", errore: false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Di($"Non esportato: {ex.Message}", errore: true);
            }
        }
    }
}
