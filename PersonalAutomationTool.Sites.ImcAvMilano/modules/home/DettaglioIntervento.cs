using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;
using PersonalAutomationTool.Sites.ImcAvMilano.Core;
using PersonalAutomationTool.Sites.ImcAvMilano.Modules.Email;
using PersonalAutomationTool.Sites.ImcAvMilano.Modules.Email.Trains;
using PersonalAutomationTool.Sites.ImcAvMilano.Modules.Pdf;
using PersonalAutomationTool.Sites.ImcAvMilano.Modules.Pdf.Models;
using PersonalAutomationTool.Sites.ImcAvMilano.Modules.Home.Rete;
using PersonalAutomationTool.Shell.Infrastruttura;

namespace PersonalAutomationTool.Sites.ImcAvMilano.Modules.Home
{
    /// <summary>Le schede del dettaglio di un intervento, nell'ordine in cui compaiono.</summary>
    public enum SchedaIntervento
    {
        File = 0,
        Email = 1,
        Report = 2,
        Archivio = 3,
    }

    /// <summary>A che punto è l'archiviazione di una sottocartella.</summary>
    public enum StatoArchivio
    {
        /// <summary>Non è una cartella SR LOG/DUMP: lo ZIP non la comprende.</summary>
        Esclusa,
        DaArchiviare,
        ZipCreato,
        InRete,
    }

    public sealed record RigaSottocartella(string Nome, string Dettaglio, StatoArchivio Stato);

    /// <param name="Icona">Glifo Segoe Fluent Icons.</param>
    public sealed record RigaFileIntervento(string Nome, string Descrizione, string Icona);

    public sealed record RigaZip(string Nome, string Dimensione, bool SulServer);

    /// <summary>Un PDF della cartella madre, con il nome che riceverà e l'interruttore NC.</summary>
    public sealed class RigaPdf(string nome, string percorso, string dimensione, bool nc, Action<RigaPdf> ncCambiato) : ViewModelBase
    {
        public string Nome { get; } = nome;
        public string Percorso { get; } = percorso;
        public string Dimensione { get; } = dimensione;

        private bool _isNc = nc;
        /// <summary>Non conformità: il PDF prende il prefisso NC.</summary>
        public bool IsNc
        {
            get => _isNc;
            set
            {
                if (SetProperty(ref _isNc, value)) ncCambiato(this);
            }
        }

        private string _nuovoNome = string.Empty;
        /// <summary>Il nome dopo la rinomina; vuoto se non cambia o se il piano non è realizzabile.</summary>
        public string NuovoNome
        {
            get => _nuovoNome;
            set
            {
                if (SetProperty(ref _nuovoNome, value)) OnPropertyChanged(nameof(HaNuovoNome));
            }
        }

        public bool HaNuovoNome => NuovoNome.Length > 0;
    }

    /// <summary>
    /// Il dettaglio dell'intervento scelto nella pagina Interventi (§6.1-septuagies-quater di PROJECT_MEMORY.md): ciò
    /// che le quattro schede mostrano — sottocartelle e file, PDF con i nomi che riceveranno, email della flotta, report,
    /// archivi ZIP — e le azioni che non erano già della pagina (rinomina PDF, email, apri e copia percorso). Le letture
    /// su disco avvengono fuori dal thread UI; i nomi dei PDF si ricalcolano a ogni NC o ND senza rileggere nulla.
    /// </summary>
    public sealed class DettaglioIntervento : ViewModelBase
    {
        /// <summary>Lo stato della cartella letto da disco: nomi, dimensioni, pagine dei PDF.</summary>
        private sealed record Lettura(
            IReadOnlyList<(string Nome, string Percorso, int Elementi, bool Sr)> Cartelle,
            IReadOnlyList<(string Nome, string Percorso, long Byte)> File,
            IReadOnlySet<string> SulServer,
            bool ReteConfigurata);

        private readonly Action<bool, string> _attesa;
        private readonly Func<IReadOnlySet<string>> _leggiSulServer;
        private readonly Func<bool> _reteConfigurata;

        /// <summary>Pagine dei PDF già contati, per percorso e data di modifica: aprirli costa.</summary>
        private readonly Dictionary<(string Percorso, DateTime Modifica), int> _pagine = [];

        /// <summary>I PDF segnati NC dall'utente in questo intervento; si azzerano cambiando intervento.</summary>
        private readonly HashSet<string> _nc = new(StringComparer.OrdinalIgnoreCase);

        private Lettura? _lettura;
        private int _versione;

        /// <param name="attesa">Mostra o nasconde la barra d'attesa della pagina, con il messaggio.</param>
        public DettaglioIntervento(Action<bool, string> attesa)
            : this(attesa,
                   () => Rete.CaricamentoReteLog.Predefinito().LeggiNomiSulServer(),
                   () => Rete.ConfigurazioneReteStore.Predefinito().Esiste)
        {
        }

        internal DettaglioIntervento(Action<bool, string> attesa, Func<IReadOnlySet<string>> leggiSulServer, Func<bool> reteConfigurata)
        {
            _attesa = attesa;
            _leggiSulServer = leggiSulServer;
            _reteConfigurata = reteConfigurata;

            RinominaPdfCommand = new RelayCommand(_ => _ = RinominaPdfAsync(), _ => PuoRinominare);
            ApriCartellaCommand = new RelayCommand(_ => ApriCartella(), _ => Voce is not null);
            CopiaPercorsoCommand = new RelayCommand(_ => CopiaPercorso(), _ => Voce is not null);
            ChiusuraTicketCommand = new RelayCommand(_ => ApriChiusuraTicket(), _ => FlottaEmail is not null);
            ScadenzeFrancesiCommand = new RelayCommand(_ => ApriScadenzeFrancesi(), _ => HaScadenzeFrancesi);
        }

        public ICommand RinominaPdfCommand { get; }
        public ICommand ApriCartellaCommand { get; }
        public ICommand CopiaPercorsoCommand { get; }
        public ICommand ChiusuraTicketCommand { get; }
        public ICommand ScadenzeFrancesiCommand { get; }

        private PendingMaintenanceModel? _voce;
        /// <summary>L'intervento mostrato; null se nessuno è selezionato.</summary>
        public PendingMaintenanceModel? Voce
        {
            get => _voce;
            private set
            {
                if (!SetProperty(ref _voce, value)) return;
                OnPropertyChanged(nameof(HaVoce));
            }
        }

        public bool HaVoce => Voce is not null;

        // ------------------------------------------------------------------
        // File e PDF
        // ------------------------------------------------------------------

        private IReadOnlyList<RigaSottocartella> _sottocartelle = [];
        public IReadOnlyList<RigaSottocartella> Sottocartelle { get => _sottocartelle; private set => SetProperty(ref _sottocartelle, value); }

        private IReadOnlyList<RigaFileIntervento> _altriFile = [];
        /// <summary>File della cartella madre che non sono PDF né ZIP: info_ticket.json, scadenza, report.</summary>
        public IReadOnlyList<RigaFileIntervento> AltriFile { get => _altriFile; private set => SetProperty(ref _altriFile, value); }

        private IReadOnlyList<RigaPdf> _pdf = [];
        public IReadOnlyList<RigaPdf> Pdf
        {
            get => _pdf;
            private set
            {
                if (!SetProperty(ref _pdf, value)) return;
                OnPropertyChanged(nameof(NessunPdf));
            }
        }

        public bool NessunPdf => Pdf.Count == 0;

        private bool _prefissoNd;
        /// <summary>"ND FL …" invece di "FL …" nei PDF, e "Prefisso ND" nell'oggetto delle email.</summary>
        public bool PrefissoNd
        {
            get => _prefissoNd;
            set
            {
                if (SetProperty(ref _prefissoNd, value)) AggiornaPiano();
            }
        }

        private PdfRenamePlan? _piano;

        private string _avvisoPdf = string.Empty;
        /// <summary>Perché i PDF non si possono rinominare così come sono (troppi PDF non NC, nessuna cartella LOG…).</summary>
        public string AvvisoPdf
        {
            get => _avvisoPdf;
            private set
            {
                if (SetProperty(ref _avvisoPdf, value)) OnPropertyChanged(nameof(HaAvvisoPdf));
            }
        }

        public bool HaAvvisoPdf => AvvisoPdf.Length > 0;

        private int _pdfDaRinominare;
        /// <summary>Quanti PDF la rinomina cambierebbe: il numero sulla linguetta "File e PDF".</summary>
        public int PdfDaRinominare { get => _pdfDaRinominare; private set => SetProperty(ref _pdfDaRinominare, value); }

        private bool _pdfGiaRinominati;
        /// <summary>Ci sono PDF e hanno già tutti il nome giusto.</summary>
        public bool PdfGiaRinominati { get => _pdfGiaRinominati; private set => SetProperty(ref _pdfGiaRinominati, value); }

        public bool PuoRinominare => _piano is { Outcome: PdfRenameOutcome.Ready } && Voce is not null;

        // ------------------------------------------------------------------
        // Email
        // ------------------------------------------------------------------

        private FlottaEmail? _flottaEmail;
        /// <summary>La flotta di EMAIL a cui appartiene la cartella; null se nessuna la riconosce.</summary>
        internal FlottaEmail? FlottaEmail
        {
            get => _flottaEmail;
            private set
            {
                if (!SetProperty(ref _flottaEmail, value)) return;
                OnPropertyChanged(nameof(HaEmail));
                OnPropertyChanged(nameof(TitoloEmail));
                OnPropertyChanged(nameof(HaScadenzeFrancesi));
                OnPropertyChanged(nameof(HaPrefissoNdEmail));
            }
        }

        public bool HaEmail => FlottaEmail is not null;

        public string TitoloEmail => FlottaEmail is null ? "Email" : $"Email per {FlottaEmail.Etichetta}";

        /// <summary>Solo l'ETR1000 I-F ha le Scadenze Francesi.</summary>
        public bool HaScadenzeFrancesi => FlottaEmail?.Azioni.Contains(FlotteEmail.AzioneScadenzeFrancesi) == true;

        /// <summary>La flotta offre "Prefisso ND" nell'oggetto della mail.</summary>
        public bool HaPrefissoNdEmail => FlottaEmail?.HaPrefissoNd == true;

        private bool _datiTicketCompilati;
        /// <summary>info_ticket.json c'è: la Chiusura Ticket è già stata compilata.</summary>
        public bool DatiTicketCompilati { get => _datiTicketCompilati; private set => SetProperty(ref _datiTicketCompilati, value); }

        // ------------------------------------------------------------------
        // Archivio e rete
        // ------------------------------------------------------------------

        private IReadOnlyList<RigaZip> _zip = [];
        /// <summary>Gli .zip della cartella madre, con lo stato sul server secondo il registro degli invii.</summary>
        public IReadOnlyList<RigaZip> Zip
        {
            get => _zip;
            private set
            {
                if (!SetProperty(ref _zip, value)) return;
                OnPropertyChanged(nameof(NessunoZip));
            }
        }

        public bool NessunoZip => Zip.Count == 0;

        private int _zipDaCreare;
        public int ZipDaCreare
        {
            get => _zipDaCreare;
            private set
            {
                if (!SetProperty(ref _zipDaCreare, value)) return;
                OnPropertyChanged(nameof(TestoCreaZip));
            }
        }

        public string TestoCreaZip => ZipDaCreare switch { 0 => "Tutto archiviato", 1 => "Crea 1 ZIP", _ => $"Crea {ZipDaCreare} ZIP" };

        private int _zipDaInviare;
        public int ZipDaInviare
        {
            get => _zipDaInviare;
            private set
            {
                if (!SetProperty(ref _zipDaInviare, value)) return;
                OnPropertyChanged(nameof(TestoInviaZip));
                OnPropertyChanged(nameof(DaArchiviareOInviare));
            }
        }

        public string TestoInviaZip => ZipDaInviare switch { 0 => "Niente da inviare", 1 => "Invia 1 ZIP", _ => $"Invia {ZipDaInviare} ZIP" };

        /// <summary>Il numero sulla linguetta "Archivio e rete": cartelle ancora da comprimere più ZIP da inviare.</summary>
        public int DaArchiviareOInviare => ZipDaCreare + ZipDaInviare;

        private bool _reteConfigurataAdesso;
        /// <summary>La connessione "LOG e DUMP in rete" è impostata su questo PC.</summary>
        public bool ReteConfigurata { get => _reteConfigurataAdesso; private set => SetProperty(ref _reteConfigurataAdesso, value); }

        // ------------------------------------------------------------------
        // Caricamento
        // ------------------------------------------------------------------

        /// <summary>
        /// Mostra un intervento: lo stesso già a video viene solo riletto, uno diverso azzera NC e ND. Le letture di
        /// un caricamento superato da uno più recente vengono scartate.
        /// </summary>
        public async Task CaricaAsync(PendingMaintenanceModel? voce)
        {
            bool stesso = voce is not null && Voce is not null
                          && string.Equals(voce.Percorso, Voce.Percorso, StringComparison.OrdinalIgnoreCase);
            if (!stesso)
            {
                _nc.Clear();
                _prefissoNd = false;
                OnPropertyChanged(nameof(PrefissoNd));
                _lettura = null;
                _piano = null;
                Svuota();
            }
            Voce = voce;
            FlottaEmail = FlotteEmail.DaCartella(voce?.TipoTreno);

            int versione = ++_versione;
            if (voce is null) return;

            Lettura? lettura;
            try
            {
                string percorso = voce.Percorso;
                lettura = await Task.Run(() => Leggi(percorso));
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Interventi: dettaglio non leggibile: {ex.Message}");
                lettura = null;
            }

            if (versione != _versione) return;
            _lettura = lettura;
            Applica();
        }

        /// <summary>Rilegge l'intervento a video, per esempio dopo una modifica su disco.</summary>
        public Task RicaricaAsync() => CaricaAsync(Voce);

        private void Svuota()
        {
            Sottocartelle = [];
            AltriFile = [];
            Pdf = [];
            Zip = [];
            AvvisoPdf = string.Empty;
            PdfDaRinominare = 0;
            PdfGiaRinominati = false;
            ZipDaCreare = 0;
            ZipDaInviare = 0;
            DatiTicketCompilati = false;
        }

        /// <summary>Fuori dal thread UI: tutto ciò che serve alle schede, pagine dei PDF comprese (con la cache).</summary>
        private Lettura? Leggi(string percorso)
        {
            if (!Directory.Exists(percorso)) return null;

            var cartelle = new DirectoryInfo(percorso).GetDirectories()
                .OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase)
                .Select(d => (d.Name, d.FullName, ContaElementi(d.FullName), LogDumpZipArchiver.IsCartellaSrLogDump(d.Name)))
                .ToList();
            var file = new DirectoryInfo(percorso).GetFiles()
                .OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase)
                .Select(f => (f.Name, f.FullName, f.Length))
                .ToList();

            foreach (var (_, pdf, _) in file.Where(f => EstensioneE(f.Name, ".pdf")))
            {
                var chiave = (pdf, File.GetLastWriteTimeUtc(pdf));
                bool presente;
                lock (_pagine) presente = _pagine.ContainsKey(chiave);
                if (presente) continue;
                int pagine = RinominaPdf.ContaPagine(pdf);
                lock (_pagine) _pagine[chiave] = pagine;
            }

            bool rete;
            try { rete = _reteConfigurata(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { rete = false; }

            return new Lettura(cartelle, file, _leggiSulServer(), rete);
        }

        private static int ContaElementi(string cartella)
        {
            try { return Directory.EnumerateFileSystemEntries(cartella).Count(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return 0; }
        }

        private static bool EstensioneE(string nome, string estensione) =>
            string.Equals(Path.GetExtension(nome), estensione, StringComparison.OrdinalIgnoreCase);

        /// <summary>Riempie le schede dall'ultima lettura.</summary>
        private void Applica()
        {
            var lettura = _lettura;
            if (lettura is null)
            {
                Svuota();
                return;
            }

            var nomiFile = new HashSet<string>(lettura.File.Select(f => f.Nome), StringComparer.OrdinalIgnoreCase);

            Sottocartelle = lettura.Cartelle.Select(c =>
            {
                string zip = c.Nome + ".zip";
                var stato = !c.Sr ? StatoArchivio.Esclusa
                    : !nomiFile.Contains(zip) ? StatoArchivio.DaArchiviare
                    : lettura.SulServer.Contains(zip) ? StatoArchivio.InRete
                    : StatoArchivio.ZipCreato;
                return new RigaSottocartella(c.Nome, c.Elementi == 1 ? "1 elemento" : $"{c.Elementi} elementi", stato);
            }).ToList();

            AltriFile = lettura.File
                .Where(f => !EstensioneE(f.Nome, ".pdf") && !EstensioneE(f.Nome, ".zip"))
                .Select(f => DescriviFile(f.Nome, f.Byte))
                .ToList();
            DatiTicketCompilati = nomiFile.Contains("info_ticket.json");

            // NC rimasti su PDF che non ci sono più: si dimenticano.
            _nc.IntersectWith(lettura.File.Select(f => f.Percorso));
            Pdf = lettura.File
                .Where(f => EstensioneE(f.Nome, ".pdf"))
                .Select(f => new RigaPdf(f.Nome, f.Percorso, Dimensione(f.Byte), _nc.Contains(f.Percorso), NcCambiato))
                .ToList();

            Zip = lettura.File
                .Where(f => EstensioneE(f.Nome, ".zip"))
                .Select(f => new RigaZip(f.Nome, Dimensione(f.Byte), lettura.SulServer.Contains(f.Nome)))
                .ToList();
            ZipDaCreare = Sottocartelle.Count(s => s.Stato == StatoArchivio.DaArchiviare);
            ZipDaInviare = Zip.Count(z => !z.SulServer);
            ReteConfigurata = lettura.ReteConfigurata;

            AggiornaPiano();
        }

        private void NcCambiato(RigaPdf riga)
        {
            if (riga.IsNc) _nc.Add(riga.Percorso);
            else _nc.Remove(riga.Percorso);
            AggiornaPiano();
        }

        /// <summary>
        /// Ricalcola i nuovi nomi con <see cref="PdfRenamePlanner"/>, la stessa funzione che poi rinomina: quello che si
        /// vede è quello che succede. Nessun accesso al disco: le pagine sono già contate.
        /// </summary>
        private void AggiornaPiano()
        {
            var lettura = _lettura;
            if (lettura is null || Voce is null || Pdf.Count == 0)
            {
                _piano = null;
                foreach (var riga in Pdf) riga.NuovoNome = string.Empty;
                AvvisoPdf = string.Empty;
                PdfDaRinominare = 0;
                PdfGiaRinominati = false;
                return;
            }

            var card = new TrainCardModel { Title = Voce.TipoTreno, FullPath = Voce.Percorso, IsND = PrefissoNd };
            foreach (var c in lettura.Cartelle)
                card.Children.Add(new FolderItemModel { Name = c.Nome, FullPath = c.Percorso, IsDirectory = true });
            foreach (var f in lettura.File)
            {
                card.Children.Add(new FolderItemModel
                {
                    Name = f.Nome,
                    FullPath = f.Percorso,
                    Extension = Path.GetExtension(f.Nome).ToLowerInvariant(),
                    IsNC = _nc.Contains(f.Percorso),
                });
            }

            _piano = PdfRenamePlanner.CreatePlan(card, RinominaPdf.TipiNoti(), Pagine);

            var nuovi = _piano.MoveOperations.ToDictionary(m => m.OldPath, m => Path.GetFileName(m.NewPath), StringComparer.OrdinalIgnoreCase);
            foreach (var riga in Pdf)
                riga.NuovoNome = nuovi.TryGetValue(riga.Percorso, out var nuovo) ? nuovo : string.Empty;

            AvvisoPdf = _piano.Outcome == PdfRenameOutcome.Error ? _piano.ErrorMessage ?? "I PDF non si possono rinominare." : string.Empty;
            PdfDaRinominare = nuovi.Count;
            PdfGiaRinominati = _piano.Outcome == PdfRenameOutcome.NothingToDo;
            OnPropertyChanged(nameof(PuoRinominare));
            // Il pulsante "Rinomina PDF" si riaccende subito, senza aspettare un movimento del mouse. Solo sul thread
            // della UI: fuori (nei test) CommandManager creerebbe un dispatcher per il thread del pool.
            if (System.Windows.Application.Current?.Dispatcher.CheckAccess() == true) CommandManager.InvalidateRequerySuggested();
        }

        private int Pagine(string percorso)
        {
            DateTime modifica;
            try { modifica = File.GetLastWriteTimeUtc(percorso); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return int.MaxValue; }
            lock (_pagine) return _pagine.TryGetValue((percorso, modifica), out int pagine) ? pagine : int.MaxValue;
        }

        private static RigaFileIntervento DescriviFile(string nome, long dimensione)
        {
            if (nome.Equals("info_ticket.json", StringComparison.OrdinalIgnoreCase))
                return new RigaFileIntervento(nome, "Dati della Chiusura Ticket", "");
            if (EstensioneE(nome, ".txt"))
                return new RigaFileIntervento(nome, "Scadenza Francia", "");
            if (nome.StartsWith("Report Interventi", StringComparison.OrdinalIgnoreCase))
                return new RigaFileIntervento(nome, "Report Interventi preso in carico · " + Dimensione(dimensione), "");
            return new RigaFileIntervento(nome, Dimensione(dimensione), "");
        }

        /// <summary>"820 KB", "4,2 MB": come Esplora file, arrotondato.</summary>
        internal static string Dimensione(long byteTotali) => byteTotali switch
        {
            < 1024 => $"{byteTotali} byte",
            < 1024 * 1024 => $"{Math.Max(1, byteTotali / 1024)} KB",
            < 1024L * 1024 * 1024 => $"{byteTotali / (1024.0 * 1024):0.#} MB",
            _ => $"{byteTotali / (1024.0 * 1024 * 1024):0.##} GB",
        };

        // ------------------------------------------------------------------
        // Azioni
        // ------------------------------------------------------------------

        private async Task RinominaPdfAsync()
        {
            var piano = _piano;
            var voce = Voce;
            if (piano is not { Outcome: PdfRenameOutcome.Ready } || voce is null) return;

            _attesa(true, "Rinomina dei PDF in corso...");
            try
            {
                var progresso = new Progress<(int Fatti, int Totale)>(p => _attesa(true, $"Rinomina in corso ({p.Fatti} di {p.Totale})..."));
                IProgress<(int, int)> avanzamento = progresso;
                await Task.Run(() => RinominaPdf.Esegui(piano, voce.TipoTreno, (fatti, totale) => avanzamento.Report((fatti, totale))));
                // I PDF hanno nomi nuovi: gli NC segnati sui vecchi percorsi non valgono più.
                _nc.Clear();
            }
            catch (Exception ex)
            {
                System.Windows.MessageBox.Show($"Errore durante la rinomina: {ex.Message}", "Errore",
                    System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Error);
            }
            finally
            {
                _attesa(false, string.Empty);
            }

            await RicaricaAsync();
        }

        private void ApriCartella()
        {
            if (Voce is null) return;
            if (!Directory.Exists(Voce.Percorso))
            {
                System.Windows.MessageBox.Show("Cartella non trovata.", "Errore", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Error);
                return;
            }
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo { FileName = Voce.Percorso, UseShellExecute = true });
            }
            catch (Exception ex)
            {
                System.Windows.MessageBox.Show($"Impossibile aprire la cartella:\n{ex.Message}", "Errore", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Error);
            }
        }

        private void CopiaPercorso()
        {
            if (Voce is null) return;
            try
            {
                System.Windows.Clipboard.SetText(Voce.Percorso);
            }
            catch (System.Runtime.InteropServices.COMException ex)
            {
                // Appunti occupati da un altro programma: niente da fare, l'utente riprova.
                System.Diagnostics.Debug.WriteLine($"Appunti non disponibili: {ex.Message}");
            }
        }

        private void ApriChiusuraTicket()
        {
            if (Voce is null || FlottaEmail is null) return;
            TrainViewHelper.OpenChiusuraTicketDialog(Voce.TipoTreno, FlottaEmail.TrainType, PrefissoNd && FlottaEmail.HaPrefissoNd);
            _ = RicaricaAsync(); // info_ticket.json appena scritto
        }

        private void ApriScadenzeFrancesi()
        {
            if (Voce is null || FlottaEmail is null) return;
            TrainViewHelper.ApriScadenzeFrancesi(Voce.TipoTreno, FlottaEmail.TrainType, PrefissoNd && FlottaEmail.HaPrefissoNd);
        }
    }
}
