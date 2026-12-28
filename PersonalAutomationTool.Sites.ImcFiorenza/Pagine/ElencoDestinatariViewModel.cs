using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using PersonalAutomationTool.Shell.Infrastruttura;
using PersonalAutomationTool.Sites.ImcFiorenza.Condivisi;
using PersonalAutomationTool.Sites.ImcFiorenza.Posta;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Pagine
{
    /// <summary>
    /// Sviluppo › Destinatari mail: una scheda, cioè chi riceve un tipo di mail, in A e in CC. Quelli del file su SharePoint si vedono soltanto: si cambiano
    /// lì. Finché su SharePoint il file non c'è si scrivono qui, o si prendono dall'ultima mail inviata, e si esporta il file da metterci. Il
    /// programma non scrive mai su SharePoint. Ogni tipo di mail ha la sua scheda, il suo file e le sue persone. Dal thread UI.
    /// </summary>
    public abstract class ElencoDestinatariViewModel : ViewModelBase
    {
        private readonly FonteFile _fonte;
        private readonly Func<string, string?> _scegliFile;

        /// <summary>Scritti e non ancora salvati, per impianto: passando a un altro restano.</summary>
        private readonly Dictionary<string, (string A, string Cc)> _scritti = [];

        /// <param name="scegliFile">Dal nome proposto al file da scrivere; null se l'utente annulla.</param>
        /// <param name="impianti">Gli impianti con un elenco loro; vuoto se l'elenco è uno solo.</param>
        private protected ElencoDestinatariViewModel(FonteFile fonte, IPosta posta, Func<string, string?> scegliFile, IReadOnlyList<string> impianti)
        {
            (_fonte, Posta, _scegliFile, Impianti) = (fonte, posta, scegliFile, impianti);
            _impianto = impianti.Count == 0 ? string.Empty : impianti[0];
            SalvaCommand = new RelayCommand(_ => Salva(), _ => Modificabili && Modificati && !InCorso);
            UltimaMailCommand = new RelayCommand(_ => _ = PrendiDaUltimaMailAsync(), _ => Modificabili && !InCorso);
            EsportaCommand = new RelayCommand(_ => Esporta(), _ => !Vuoti);
        }

        internal static string? ScegliFileDiWindows(string nome)
        {
            var dialogo = new Microsoft.Win32.SaveFileDialog { Title = "Esporta il file per SharePoint", FileName = nome, DefaultExt = ".json", Filter = "Destinatari (*.json)|*.json", OverwritePrompt = true };
            bool? scelta = Application.Current?.MainWindow is { } finestra ? dialogo.ShowDialog(finestra) : dialogo.ShowDialog();
            return scelta == true ? dialogo.FileName : null;
        }

        // ------------------------------------------------------------------ ciò che cambia da una scheda all'altra

        public abstract string Titolo { get; }

        /// <summary>Come si chiama la mail nella Posta inviata: «DDC &amp; Report».</summary>
        public abstract string NomeMail { get; }

        /// <summary>Quelli in uso per un impianto, senza ciò che si sta scrivendo.</summary>
        private protected abstract DestinatariMail InUso(string impianto);

        /// <exception cref="InvalidDataException">Non validi: il messaggio dice perché.</exception>
        /// <exception cref="IOException">Non salvati.</exception>
        /// <exception cref="UnauthorizedAccessException">Non salvati.</exception>
        private protected abstract void Scrivi(IReadOnlyDictionary<string, DestinatariMail> nuovi);

        private protected abstract Task<DestinatariMail?> UltimiAsync(string impianto);

        private protected abstract bool Vuoti { get; }

        private protected abstract byte[] File();

        private protected IPosta Posta { get; }

        /// <summary>L'elenco di questo PC è cambiato: chi lo usa lo rilegge.</summary>
        internal Action? Salvati { get; init; }

        /// <summary>Una riga in più sull'impianto scelto; vuota se non c'è nulla da dire.</summary>
        public virtual string NotaImpianto => string.Empty;

        // ------------------------------------------------------------------ a video

        public ICommand SalvaCommand { get; }
        public ICommand UltimaMailCommand { get; }
        public ICommand EsportaCommand { get; }

        public IReadOnlyList<string> Impianti { get; }
        public bool HaImpianti => Impianti.Count > 0;

        private string _impianto;
        /// <summary>Quello di cui si vedono i destinatari.</summary>
        public string Impianto
        {
            get => _impianto;
            set
            {
                if (value is null || !SetProperty(ref _impianto, value)) return;
                Di(string.Empty, errore: false);
                MostraElenco();
            }
        }

        private (string A, string Cc) Testo => _scritti.TryGetValue(Impianto, out var scritti) ? scritti : GiaSalvati;

        private (string A, string Cc) GiaSalvati => Righe(InUso(Impianto));

        private static (string A, string Cc) Righe(DestinatariMail destinatari) => (string.Join(Environment.NewLine, destinatari.A), string.Join(Environment.NewLine, destinatari.Cc));

        /// <summary>Uno per riga.</summary>
        public string A { get => Testo.A; set => Scritto((value ?? string.Empty, Cc)); }

        public string Cc { get => Testo.Cc; set => Scritto((A, value ?? string.Empty)); }

        private void Scritto((string A, string Cc) nuovo)
        {
            if (nuovo == Testo) return;
            if (nuovo == GiaSalvati) _scritti.Remove(Impianto);
            else _scritti[Impianto] = nuovo;
            MostraElenco();
        }

        /// <summary>Scritti e non ancora salvati.</summary>
        public bool Modificati => _scritti.Count > 0;

        /// <summary>Non arrivano da SharePoint: qui si possono scrivere.</summary>
        public bool Modificabili => _fonte.Stato.Origine != OrigineDati.SharePoint;

        public string Spiegazione => Modificabili
            ? $"Su SharePoint non c'è un file «{_fonte.File}» leggibile: valgono questi, salvati su questo PC. Per darli a tutti, esporta il file e mettilo nella cartella condivisa: da quel momento comanda quello."
            : $"Arrivano da «{_fonte.File}» nella cartella condivisa: si cambiano lì, e qui si aggiornano da soli.";

        private bool _inCorso;
        public bool InCorso { get => _inCorso; private set { if (SetProperty(ref _inCorso, value)) CommandManager.InvalidateRequerySuggested(); } }

        private string _messaggio = string.Empty;
        public string Messaggio { get => _messaggio; private set { if (SetProperty(ref _messaggio, value)) OnPropertyChanged(nameof(HaMessaggio)); } }
        public bool HaMessaggio => Messaggio.Length > 0;

        private bool _errore;
        public bool Errore { get => _errore; private set => SetProperty(ref _errore, value); }

        /// <summary>SharePoint è stato riletto: ciò che si sta scrivendo resta, se si può ancora salvare.</summary>
        internal void Rileggi()
        {
            if (!Modificabili) _scritti.Clear();
            MostraElenco();
        }

        private void MostraElenco()
        {
            foreach (string nome in new[] { nameof(A), nameof(Cc), nameof(Modificati), nameof(Modificabili), nameof(Spiegazione), nameof(NotaImpianto) }) OnPropertyChanged(nome);
            CommandManager.InvalidateRequerySuggested();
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
                Scrivi(_scritti.ToDictionary(s => s.Key, s => new DestinatariMail(DestinatariMail.Elenco(s.Value.A), DestinatariMail.Elenco(s.Value.Cc))));
                _scritti.Clear();
                MostraElenco();
                Di("Salvati su questo PC.", errore: false);
                Salvati?.Invoke();
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
            {
                Di($"Non salvati: {ex.Message.TrimEnd('.')}.", errore: true);
            }
        }

        internal async Task PrendiDaUltimaMailAsync()
        {
            string impianto = Impianto, perImpianto = HaImpianti ? $" per {impianto}" : string.Empty;
            InCorso = true;
            Di($"Cerco l'ultima «{NomeMail}»{perImpianto} nella Posta inviata…", errore: false);
            try
            {
                var trovati = await UltimiAsync(impianto);
                if (impianto != Impianto) return; // intanto si è passati a un altro
                if (trovati is null)
                {
                    Di($"Nella Posta inviata non c'è nessuna mail «{NomeMail}»{perImpianto}.", errore: true);
                    return;
                }
                if (Righe(trovati) == GiaSalvati)
                {
                    _scritti.Remove(impianto);
                    MostraElenco();
                    Di($"Nell'ultima «{NomeMail}» inviata{perImpianto} c'erano già questi destinatari.", errore: false);
                    return;
                }
                Scritto(Righe(trovati));
                Di($"Presi dall'ultima «{NomeMail}» inviata: controllali e premi «Salva su questo PC».", errore: false);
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
            if (Modificati) // il file ha gli elenchi salvati: su SharePoint darebbe a tutti quelli di prima
            {
                Di($"Non esportato: ci sono modifiche non salvate{(HaImpianti ? $" ({string.Join(", ", _scritti.Keys)})" : string.Empty)}. Premi prima «Salva su questo PC».", errore: true);
                return;
            }
            if (_scegliFile(_fonte.File) is not { } file) return;
            try
            {
                ScritturaAtomica.Scrivi(file, File());
                Di($"Esportato in {file}. Mettilo nella cartella condivisa con il nome «{_fonte.File}».", errore: false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Di($"Non esportato: {ex.Message}", errore: true);
            }
        }
    }

    /// <summary>Chi riceve le «DDC &amp; Report»: un elenco solo, per tutti gli impianti.</summary>
    public sealed class DestinatariFiorenzaViewModel : ElencoDestinatariViewModel
    {
        private readonly FonteDestinatari _fonte;

        internal DestinatariFiorenzaViewModel(FonteDestinatari fonte, IPosta posta, Func<string, string?> scegliFile) : base(fonte, posta, scegliFile, []) => _fonte = fonte;

        public override string Titolo => "Destinatari delle mail «DDC & Report»";
        public override string NomeMail => "DDC & Report";
        private protected override bool Vuoti => _fonte.Attuali.Vuoti;
        private protected override DestinatariMail InUso(string impianto) => _fonte.Attuali;
        private protected override void Scrivi(IReadOnlyDictionary<string, DestinatariMail> nuovi) => _fonte.SalvaQui(nuovi.Values.Single());
        private protected override Task<DestinatariMail?> UltimiAsync(string impianto) => Posta.UltimiDestinatariAsync();
        private protected override byte[] File() => _fonte.Attuali.Scrivi();
    }

    /// <summary>Chi riceve le «Consegna materiale»: un elenco per impianto.</summary>
    public sealed class DestinatariConsegnaViewModel : ElencoDestinatariViewModel
    {
        private readonly FonteDestinatariConsegna _fonte;

        internal DestinatariConsegnaViewModel(FonteDestinatariConsegna fonte, IPosta posta, Func<string, string?> scegliFile) : base(fonte, posta, scegliFile, Interventi.Impianti.Tutti) => _fonte = fonte;

        public override string Titolo => "Destinatari delle mail «Consegna materiale»";
        public override string NomeMail => "Consegna…";
        public override string NotaImpianto
        {
            get
            {
                if (!_fonte.Attuali.Suoi(Impianto).Vuoti) return string.Empty;
                string finche = Modificabili ? "finché non li salvi" : $"finché non si aggiungono a «{_fonte.File}» nella cartella condivisa";
                return _fonte.Attuali.DaFiorenza(Impianto) ? $"{Impianto} non ha destinatari suoi: {finche}, le sue mail partono da quelli di {Interventi.Impianti.Fiorenza}, con un avviso."
                    : $"{Impianto} non ha ancora destinatari: {finche}, vanno scritti a mano in ogni mail.";
            }
        }
        private protected override bool Vuoti => _fonte.Attuali.Vuoti;
        private protected override DestinatariMail InUso(string impianto) => _fonte.Attuali.Suoi(impianto);
        private protected override void Scrivi(IReadOnlyDictionary<string, DestinatariMail> nuovi) => _fonte.SalvaQui(nuovi.Aggregate(_fonte.Attuali, (tutti, n) => tutti.Con(n.Key, n.Value)));
        private protected override Task<DestinatariMail?> UltimiAsync(string impianto) => Posta.UltimaConsegnaAsync(impianto);
        private protected override byte[] File() => _fonte.Attuali.Scrivi();
    }
}
