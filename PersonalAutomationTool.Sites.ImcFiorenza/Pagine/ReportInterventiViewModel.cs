using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;
using PersonalAutomationTool.Shell.Infrastruttura;
using PersonalAutomationTool.Sites.ImcFiorenza.Interventi;
using PersonalAutomationTool.Sites.ImcFiorenza.ReportInterventi;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Pagine
{
    /// <summary>Come si compila un campo del report.</summary>
    public enum TipoCampoReport
    {
        Testo,

        /// <summary>Solo una voce del menu.</summary>
        Scelta,

        /// <summary>Una voce del menu, o altro testo: i componenti sono tanti e non ci sono tutti.</summary>
        SceltaLibera,
    }

    /// <summary>Un campo della nuova riga: una colonna del foglio.</summary>
    public sealed class CampoReportViewModel : ViewModelBase
    {
        private readonly IReadOnlyList<string> _menu;

        internal CampoReportViewModel(ColonnaReport colonna)
        {
            (Colonna, Nome, _menu) = (colonna.Colonna, colonna.Nome, colonna.Voci);
            Imposta(string.Empty, []);
        }

        internal string Colonna { get; }
        public string Nome { get; }
        public bool Importante => Colonne.Importanti.Contains(Colonna);
        public TipoCampoReport Tipo { get; private set; }
        public IReadOnlyList<string> Voci { get; private set; } = [];

        private string _valore = string.Empty;
        public string Valore { get => _valore; set => SetProperty(ref _valore, value ?? string.Empty); }

        /// <summary>Ciò che ci ha messo il programma: finché è uguale, il campo segue i dati dell'intervento.</summary>
        internal string Proposto { get; private set; } = string.Empty;
        internal bool Intatto => Valore == Proposto;

        /// <param name="altre">Voci dell'intervento, prima di quelle del file.</param>
        internal void Imposta(string proposta, IReadOnlyList<string> altre)
        {
            string valore = Colonna == Colonne.Tecnico ? Tecnico(proposta) : _menu.FirstOrDefault(v => Uguali(v, proposta)) ?? proposta;
            // I ticket sono quelli dell'intervento. Una proposta che nel menu non c'è si aggiunge: chiuso, il campo sembrerebbe vuoto.
            string[] voci = [.. (Colonna == Colonne.Ticket ? altre : altre.Concat(_menu)).Append(valore).Where(v => v.Length > 0).Distinct()];
            Tipo = Colonna is Colonne.Descrizione or Colonne.SerialeRimosso or Colonne.SerialeInstallato or Colonne.RevisioneRimossa or Colonne.RevisioneInstallata || (_menu.Count == 0 && altre.Count == 0) ? TipoCampoReport.Testo
                : Colonna is Colonne.LruRimossa or Colonne.LruInstallata ? TipoCampoReport.SceltaLibera : TipoCampoReport.Scelta;
            if (Tipo == TipoCampoReport.Testo) voci = [];
            if (!voci.SequenceEqual(Voci)) Voci = voci;
            OnPropertyChanged(nameof(Tipo));
            OnPropertyChanged(nameof(Voci));
            (_valore, Proposto) = (valore, valore); // dopo le voci: un menu a cui cambiano perde la scelta, e svuota il valore
            OnPropertyChanged(nameof(Valore));
        }

        /// <summary>Lo stesso tecnico nel menu può esserci più volte, una per ditta e con o senza il punto: vince Iscot.</summary>
        private string Tecnico(string proposta)
        {
            static string Persona(string voce) => Semplice(voce[(voce.LastIndexOf('-') + 1)..]);
            return proposta.Length == 0 ? proposta
                : _menu.Where(v => Persona(v) == Persona(proposta)).OrderByDescending(v => v.Contains("Iscot", StringComparison.OrdinalIgnoreCase)).FirstOrDefault() ?? proposta;
        }

        private static bool Uguali(string a, string b) => b.Length > 0 && Semplice(a) == Semplice(b);

        private static string Semplice(string testo) => string.Concat(testo.Where(char.IsLetterOrDigit)).ToUpperInvariant();
    }

    /// <summary>
    /// La scheda «Report Interventi» di un intervento: il file si sposta da SharePoint a «work», ci si scrive una riga nuova e lo si riporta. I campi
    /// sono le colonne del file, con i suoi menu, già riempiti con ciò che l'intervento sa. Nel report si scrive soltanto quando il tecnico preme
    /// «Scrivi nel report». Dal thread UI; il file si tocca fuori.
    /// </summary>
    public sealed class ReportInterventiViewModel : ViewModelBase
    {
        private readonly GestioneReport _report;
        private readonly DialoghiInterventi _dialoghi;
        private readonly Func<string> _tecnico;
        private readonly Func<string, IDisposable> _iniziaOperazione;
        private readonly Action<string, Exception?> _anomalia;
        private readonly Action<string, string, string> _scritto;
        private Intervento? _intervento;
        private IReadOnlyList<RigaReport> _righe = [];
        private RigaReport? _riga;
        private string? _riempitiPer;
        private bool _riempio;
        private Task _lavoro = Task.CompletedTask;

        /// <param name="tecnico">Chi usa il programma: firma il nome del file se nella riga il tecnico manca.</param>
        /// <param name="scritto">Una riga è nel report: id dell'intervento, ticket, dove.</param>
        internal ReportInterventiViewModel(GestioneReport report, DialoghiInterventi dialoghi, Func<string> tecnico, Func<string, IDisposable> iniziaOperazione,
                                           Action<string, Exception?> anomalia, Action<string, string, string> scritto)
        {
            (_report, _dialoghi, _tecnico, _iniziaOperazione, _anomalia, _scritto) = (report, dialoghi, tecnico, iniziaOperazione, anomalia, scritto);
            SpostaReportCommand = new RelayCommand(_ => Avvia("spostamento del report", "Spostamento report in corso...", SpostaAsync), _ => !Occupato && _intervento is not null);
            ScriviReportCommand = new RelayCommand(_ => Avvia("scrittura del report", "Scrittura report in corso...", ScriviAsync), _ => !Occupato && Campi.Count > 0);
            RiportaReportCommand = new RelayCommand(_ => Avvia("ritorno del report", "Ripristino report in corso...", RiportaAsync), _ => !Occupato && File is not null);
            PulisciCampiCommand = new RelayCommand(_ => { foreach (var campo in Campi) campo.Valore = string.Empty; }, _ => !Occupato);
        }

        /// <summary>«Sposta report»: da SharePoint a «work».</summary>
        public ICommand SpostaReportCommand { get; }

        /// <summary>«Scrivi nel report»: una riga nuova sotto l'ultima. I campi restano, per riportare il report o scrivere il ticket dopo.</summary>
        public ICommand ScriviReportCommand { get; }

        /// <summary>«Riporta report»: di nuovo su SharePoint, con il nome aggiornato.</summary>
        public ICommand RiportaReportCommand { get; }

        public ICommand PulisciCampiCommand { get; }

        /// <summary>I campi della nuova riga; vuoto finché il report non è in «work».</summary>
        public ObservableCollection<CampoReportViewModel> Campi { get; } = [];

        private string? _file;
        private string? File
        {
            get => _file;
            set
            {
                _file = value;
                foreach (string proprieta in new[] { nameof(NomeReport), nameof(PosizioneReport) }) OnPropertyChanged(proprieta);
            }
        }

        public string NomeReport => File is null ? "Nessun report caricato" : Path.GetFileName(File);

        public string PosizioneReport => File is null ? "Il report si cerca nella cartella dell'intervento, in work e nella cartella SharePoint." : Path.GetDirectoryName(File) ?? string.Empty;

        private string _errore = string.Empty;
        /// <summary>Il file c'è ma non si legge; vuoto se va tutto bene.</summary>
        public string Errore { get => _errore; private set { if (SetProperty(ref _errore, value)) OnPropertyChanged(nameof(HaErrore)); } }
        public bool HaErrore => Errore.Length > 0;

        private bool _occupato;
        public bool Occupato { get => _occupato; private set { if (SetProperty(ref _occupato, value)) CommandManager.InvalidateRequerySuggested(); } }

        private string _messaggio = string.Empty;
        public string Messaggio { get => _messaggio; private set => SetProperty(ref _messaggio, value); }

        /// <summary>
        /// L'intervento a video, con la scheda aperta: cerca il report già preso e riempie i campi. Lo stesso intervento già a video aggiorna soltanto i
        /// campi che il tecnico non ha toccato. Non sposta e non scrive nulla.
        /// </summary>
        internal async Task MostraAsync(Intervento intervento)
        {
            _intervento = intervento;
            if (Occupato) return; // alla fine il lavoro in corso riempie i campi con l'intervento di adesso
            string? file = await Task.Run(() => _report.Cerca(Cartelle(intervento), File));
            if (Occupato || !ReferenceEquals(intervento, _intervento)) return;
            if (file is null)
            {
                Svuota(file);
                return;
            }
            if (Campi.Count > 0 && Path.GetFileName(file) == Path.GetFileName(File))
            {
                File = file; // se si è spostata «work» il report è lo stesso, e ciò che è scritto nei campi resta
                Riempi(daCapo: _riempitiPer != intervento.Id);
                return;
            }
            (Messaggio, Occupato) = ("Caricamento report in corso...", true);
            try { await CaricaAsync(file); }
            catch (ErroreReport) { } // lo dice la scheda: qui nessuno ha premuto niente
            finally { Occupato = false; }
        }

        /// <summary>Lasciando il sito: ciò che è in corso si attende, perché un file spostato a metà non si può lasciare.</summary>
        internal Task FermaAsync() => _lavoro;

        // ------------------------------------------------------------------ comandi

        private void Avvia(string operazione, string messaggio, Func<Intervento, Task<string>> lavoro)
        {
            if (!Occupato && _intervento is { } intervento) _lavoro = EseguiAsync(operazione, messaggio, () => lavoro(intervento));
        }

        /// <param name="lavoro">Restituisce ciò che dire al tecnico.</param>
        private async Task EseguiAsync(string operazione, string messaggio, Func<Task<string>> lavoro)
        {
            string detto;
            var tono = TonoEsito.Fatto;
            using (_iniziaOperazione(operazione))
            {
                (Messaggio, Occupato) = (messaggio, true);
                try { detto = await lavoro(); }
                catch (ErroreReport ex)
                {
                    _anomalia($"IMC Fiorenza: {operazione}", ex);
                    (detto, tono) = (ex.Message, TonoEsito.Avviso);
                }
                catch (Exception ex)
                {
                    _anomalia($"IMC Fiorenza: {operazione}", ex);
                    (detto, tono) = ($"Si è verificato un errore durante l'operazione:\n{ex.Message}", TonoEsito.Errore);
                }
                finally { Occupato = false; }
            }
            if (Campi.Count > 0 && _riempitiPer != _intervento?.Id) Riempi(daCapo: true); // intanto si è passati a un altro intervento
            _dialoghi.Avvisa(detto, tono);
        }

        private async Task<string> SpostaAsync(Intervento intervento)
        {
            var (file, eraGiaQui) = await Task.Run(() => _report.Sposta(Cartelle(intervento)));
            await CaricaAsync(file);
            return eraGiaQui ? "Il file 'Report Interventi' era già presente in work. I campi sono stati caricati." : "Report spostato e campi caricati con successo!";
        }

        private async Task<string> ScriviAsync(Intervento intervento)
        {
            string file = File!;
            var valori = Campi.ToDictionary(c => c.Colonna, c => c.Valore);
            var (foglio, riga) = await Task.Run(() => _report.Scrivi(file, valori));
            _scritto(intervento.Id, valori[Colonne.Ticket], $"{foglio}, riga {riga}");
            return $"Report salvato e verificato nel foglio «{foglio}», riga {riga}.";
        }

        private async Task<string> RiportaAsync(Intervento intervento)
        {
            string file = File!, scelto = Campi.FirstOrDefault(c => c.Colonna == Colonne.Tecnico)?.Valore ?? string.Empty;
            // Dal menu del file: «Iscot - Rossi M.» firma «Rossi M».
            string tecnico = scelto[(scelto.LastIndexOf('-') + 1)..].Trim().TrimEnd('.') is { Length: > 0 } nome ? nome : _tecnico();
            var (nuovo, altro) = await Task.Run(() => _report.Riporta(file, tecnico));
            Svuota(file: null);
            return $"Report riportato con successo nella cartella d'origine come:\n{nuovo}" +
                (altro is null ? string.Empty : $"\n\nSu SharePoint intanto era comparso anche:\n{altro}\nSentite chi l'ha messo: uno dei due non ha le righe dell'altro.");
        }

        private static IEnumerable<string> Cartelle(Intervento intervento) => intervento.Lavori.Select(intervento.CartellaDi).Distinct();

        // ------------------------------------------------------------------ campi

        /// <exception cref="ErroreReport">Il file non si legge.</exception>
        private async Task CaricaAsync(string file)
        {
            Svuota(file);
            FileReport letto;
            try { letto = await Task.Run(() => _report.Leggi(file)); }
            catch (ErroreReport ex)
            {
                Errore = ex.Message;
                throw;
            }
            foreach (var colonna in letto.Campi)
            {
                var campo = new CampoReportViewModel(colonna);
                campo.PropertyChanged += (_, e) => { if (!_riempio && e.PropertyName == nameof(CampoReportViewModel.Valore)) Scelto(campo); };
                Campi.Add(campo);
            }
            Riempi(daCapo: true);
        }

        /// <summary>Nessun campo, e il report è questo.</summary>
        private void Svuota(string? file)
        {
            Campi.Clear();
            (_riga, _riempitiPer) = (null, null);
            (File, Errore) = (file, string.Empty);
            CommandManager.InvalidateRequerySuggested();
        }

        /// <param name="daCapo">Vero per un altro intervento o un altro file; falso se sono cambiati soltanto i dati dell'intervento.</param>
        private void Riempi(bool daCapo)
        {
            if (_intervento is not { } intervento) return;
            _riempitiPer = intervento.Id;
            _righe = RigaReport.Di(intervento);
            _riga = (daCapo ? null : _righe.FirstOrDefault(r => r.Chiave == _riga?.Chiave)) ?? _righe.FirstOrDefault();
            Metti(Campi.Where(c => daCapo || c.Intatto));
        }

        private void Metti(IEnumerable<CampoReportViewModel> campi)
        {
            if (_riga is not { } riga) return;
            _riempio = true;
            try { foreach (var campo in campi) campo.Imposta(riga[campo.Colonna], VociDi(campo.Colonna, riga)); }
            finally { _riempio = false; }
        }

        /// <summary>I ticket dell'intervento e, se in quello scelto si sono cambiati più apparati, quali.</summary>
        private IReadOnlyList<string> VociDi(string colonna, RigaReport riga) => colonna switch
        {
            Colonne.Ticket => [.. _righe.Select(r => r.Ticket).Where(t => t.Length > 0).Distinct()],
            Colonne.LruRimossa => _righe.Where(r => r.Ticket == riga.Ticket).Select(r => r[colonna]).Where(a => a.Length > 0).Distinct().ToList() is { Count: > 1 } apparati ? apparati : [],
            _ => [],
        };

        /// <summary>Il tecnico ha scelto un altro ticket, o un altro apparato dello stesso ticket: gli altri campi lo seguono.</summary>
        private void Scelto(CampoReportViewModel campo)
        {
            if (campo.Valore.Length == 0) return;
            if (campo.Colonna == Colonne.Ticket && _righe.FirstOrDefault(r => r.Ticket == campo.Valore) is { } ticket)
            {
                _riga = ticket;
                // Un avviso, un'avaria o una descrizione che l'intervento non ha non cancellano ciò che il tecnico ha scritto qui.
                Metti(Campi.Where(c => c == campo || (Colonne.DelTicket.Contains(c.Colonna) && (ticket[c.Colonna].Length > 0 || c.Colonna is not (Colonne.Ordine or Colonne.Avaria or Colonne.Descrizione)))));
            }
            else if (campo.Colonna == Colonne.LruRimossa && _righe.FirstOrDefault(r => r.Ticket == _riga?.Ticket && r.Chiave != _riga?.Chiave && r[campo.Colonna] == campo.Valore) is { } apparato)
            {
                _riga = apparato;
                Metti(Campi.Where(c => Colonne.Apparato.Contains(c.Colonna)));
            }
        }
    }
}
