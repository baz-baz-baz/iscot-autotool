using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;
using Microsoft.Data.Sqlite;
using PersonalAutomationTool.Shell.Infrastruttura;
using PersonalAutomationTool.Sites.ImcFiorenza.Dati;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Pagine
{
    /// <summary>Un treno nella tabella di Sviluppo › Database.</summary>
    public sealed class RigaTrenoFiorenza(TrenoRegistrato treno)
    {
        /// <summary>Al posto di una versione che il treno non ha.</summary>
        internal const string Assente = "—";

        internal TrenoRegistrato Registrato { get; } = treno;

        public string Flotta => Registrato.Flotta;
        public string Treno => Registrato.Numero;
        public string Elo => VersioneDi(CatalogoSoftware.Elo);
        public string StbRegional => VersioneDi(CatalogoSoftware.StbRegional);
        public int? RigaReport => Registrato.Software?.RigaReport;
        public DateOnly? DataReport => Registrato.Software?.DataReport;
        public string Descrizione => Registrato.Software?.Descrizione ?? "Nessuna versione software nel report.";
        public string? Avviso => Registrato.Software?.Avviso;
        public bool DaVerificare => Registrato.Software?.DaVerificare == true;
        public bool Verificato => !DaVerificare && Registrato.Software?.VerificataIl is not null;

        /// <summary>L'avviso se c'è, altrimenti il perché della scelta: il testo della colonna Note.</summary>
        public string Note => Avviso ?? Descrizione;

        public string Stato => DaVerificare ? "Da verificare" : Verificato ? "Verificato" : "Dal report";

        internal bool Contiene(string testo) =>
            $"{Flotta} {Treno}".Contains(testo, StringComparison.OrdinalIgnoreCase) ||
            Elo.Contains(testo, StringComparison.OrdinalIgnoreCase) ||
            StbRegional.Contains(testo, StringComparison.OrdinalIgnoreCase) ||
            Descrizione.Contains(testo, StringComparison.OrdinalIgnoreCase);

        private string VersioneDi(string famiglia) =>
            Registrato.Software is { } software && software.Famiglia == famiglia ? software.Versione : Assente;
    }

    /// <summary>
    /// Sviluppo › Database di IMC Fiorenza: i treni del cantiere con il loro software, l'import del report interventi e la
    /// verifica a mano dei treni dubbi. Legge e scrive solo <c>imc_fiorenza.db</c>. Dal thread UI; l'import gira in
    /// background e intanto il modulo trattiene il cambio di sito (<see cref="InCorso"/>).
    /// </summary>
    public sealed class DatabaseFiorenzaViewModel : ViewModelBase
    {
        internal const string TutteLeFlotte = "Tutte le flotte";

        private readonly ArchivioSoftware _archivio;
        private readonly Func<string?> _scegliReport;
        private readonly Action<string, Exception> _registraAnomalia;

        private List<RigaTrenoFiorenza> _tutte = [];

        /// <param name="scegliReport">Chiede all'utente il file da importare; null se rinuncia.</param>
        /// <param name="registraAnomalia">Dove finisce il dettaglio di un errore: il log del sito.</param>
        internal DatabaseFiorenzaViewModel(DatabaseFiorenza database, Func<string?> scegliReport, Action<string, Exception> registraAnomalia)
        {
            ArgumentNullException.ThrowIfNull(database);
            _archivio = new ArchivioSoftware(database);
            _scegliReport = scegliReport ?? throw new ArgumentNullException(nameof(scegliReport));
            _registraAnomalia = registraAnomalia ?? throw new ArgumentNullException(nameof(registraAnomalia));
            PercorsoDatabase = database.Percorso;

            ImportaCommand = new RelayCommand(async _ => await ImportaAsync(), _ => !InCorso);
            VerificaCommand = new RelayCommand(_ => Verifica(), _ => !InCorso && Selezionato?.Registrato.Software is not null && VersioneScelta is not null);
            AnnullaVerificaCommand = new RelayCommand(_ => AnnullaVerifica(), _ => !InCorso && Selezionato?.Registrato.Software?.VerificataIl is not null);
            Ricarica();
        }

        /// <summary>I dati sono cambiati (un import riuscito): le Impostazioni rileggono il riepilogo del database.</summary>
        internal event Action? DatiCambiati;

        public string PercorsoDatabase { get; }

        public ICommand ImportaCommand { get; }

        /// <summary>«Conferma versione»: vale <see cref="VersioneScelta"/>, e il treno non è più da verificare.</summary>
        public ICommand VerificaCommand { get; }

        /// <summary>«Torna alla scelta del report».</summary>
        public ICommand AnnullaVerificaCommand { get; }

        // ------------------------------------------------------------------ tabella

        private IReadOnlyList<RigaTrenoFiorenza> _righe = [];
        /// <summary>I treni che passano i filtri.</summary>
        public IReadOnlyList<RigaTrenoFiorenza> Righe
        {
            get => _righe;
            private set
            {
                if (SetProperty(ref _righe, value)) OnPropertyChanged(nameof(Conteggio));
            }
        }

        private IReadOnlyList<RigaEsclusa> _righeEscluse = [];
        /// <summary>Le righe del report che l'ultimo import non ha usato.</summary>
        public IReadOnlyList<RigaEsclusa> RigheEscluse
        {
            get => _righeEscluse;
            private set => SetProperty(ref _righeEscluse, value);
        }

        private bool _mostraEscluse;
        /// <summary>Nella tabella ci sono le righe escluse al posto dei treni.</summary>
        public bool MostraEscluse
        {
            get => _mostraEscluse;
            set
            {
                if (SetProperty(ref _mostraEscluse, value)) OnPropertyChanged(nameof(Conteggio));
            }
        }

        public IReadOnlyList<string> Flotte { get; } = [TutteLeFlotte, .. CatalogoSoftware.Flotte];

        private string _flottaScelta = TutteLeFlotte;
        public string FlottaScelta
        {
            get => _flottaScelta;
            set
            {
                if (SetProperty(ref _flottaScelta, value ?? TutteLeFlotte)) Filtra();
            }
        }

        private string _testoCercato = string.Empty;
        public string TestoCercato
        {
            get => _testoCercato;
            set
            {
                if (SetProperty(ref _testoCercato, value ?? string.Empty)) Filtra();
            }
        }

        private bool _soloDaVerificare;
        public bool SoloDaVerificare
        {
            get => _soloDaVerificare;
            set
            {
                if (SetProperty(ref _soloDaVerificare, value)) Filtra();
            }
        }

        /// <summary>Es. <c>130 treni · 37 da verificare</c>, o le righe escluse se si guardano quelle.</summary>
        public string Conteggio
        {
            get
            {
                if (MostraEscluse) return RigheEscluse.Count == 1 ? "1 riga del report non usata" : $"{RigheEscluse.Count} righe del report non usate";
                int dubbi = Righe.Count(r => r.DaVerificare);
                return (Righe.Count == 1 ? "1 treno" : $"{Righe.Count} treni") + (dubbi == 0 ? string.Empty : $" · {dubbi} da verificare");
            }
        }

        private string _ultimoImport = string.Empty;
        public string UltimoImport
        {
            get => _ultimoImport;
            private set => SetProperty(ref _ultimoImport, value);
        }

        // ------------------------------------------------------------------ treno selezionato

        private RigaTrenoFiorenza? _selezionato;
        public RigaTrenoFiorenza? Selezionato
        {
            get => _selezionato;
            set
            {
                if (!SetProperty(ref _selezionato, value)) return;
                VersioniPossibili = value?.Registrato.Software is { } software ? CatalogoSoftware.VersioniDi(software.Famiglia) : [];
                VersioneScelta = value?.Registrato.Software?.Versione;
                OnPropertyChanged(nameof(VersioniPossibili));
                OnPropertyChanged(nameof(DescrizioneVerifica));
            }
        }

        public IReadOnlyList<string> VersioniPossibili { get; private set; } = [];

        private string? _versioneScelta;
        public string? VersioneScelta
        {
            get => _versioneScelta;
            set => SetProperty(ref _versioneScelta, value);
        }

        /// <summary>Es. <c>Verificato a mano il 21/12/2026 alle 15:40: 00.00.0009. L'import aveva scelto 02.02.</c>; vuoto se non lo è.</summary>
        public string DescrizioneVerifica
        {
            get
            {
                if (Selezionato?.Registrato.Software is not { VerificataIl: DateTime quando } software) return string.Empty;
                string testo = $"Verificato a mano il {quando.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)} alle {quando.ToString("HH:mm", CultureInfo.InvariantCulture)}: {software.Versione}.";
                return software.Versione == software.VersioneReport ? testo : testo + $" L'import aveva scelto {software.VersioneReport}.";
            }
        }

        // ------------------------------------------------------------------ messaggi

        private bool _inCorso;
        /// <summary>Un import è in corso.</summary>
        public bool InCorso
        {
            get => _inCorso;
            private set
            {
                if (SetProperty(ref _inCorso, value)) CommandManager.InvalidateRequerySuggested();
            }
        }

        private string? _messaggio;
        /// <summary>L'esito dell'ultima azione; null se non c'è nulla da dire.</summary>
        public string? Messaggio
        {
            get => _messaggio;
            private set => SetProperty(ref _messaggio, value);
        }

        private bool _messaggioDiErrore;
        public bool MessaggioDiErrore
        {
            get => _messaggioDiErrore;
            private set => SetProperty(ref _messaggioDiErrore, value);
        }

        // ------------------------------------------------------------------ azioni

        internal async Task ImportaAsync()
        {
            if (InCorso || _scegliReport() is not { } percorso) return;

            InCorso = true;
            Messaggio = null;
            try
            {
                var esito = await Task.Run(() => _archivio.Importa(percorso));
                MostraEscluse = false;
                Ricarica();
                Mostra(Descrivi(esito));
                DatiCambiati?.Invoke();
            }
            catch (ReportNonValidoException ex)
            {
                Mostra(ex.Message + " Il database non è stato modificato.", errore: true);
            }
            catch (Exception ex) when (ErroreDiFileODatabase(ex))
            {
                _registraAnomalia("IMC Fiorenza: import del report interventi non riuscito", ex);
                Mostra($"Import non riuscito: {ex.Message} Il database non è stato modificato.", errore: true);
            }
            finally
            {
                InCorso = false;
            }
        }

        private void Verifica()
        {
            if (Selezionato?.Registrato.Software is not { } software || VersioneScelta is not { } versione) return;
            string treno = $"{Selezionato.Flotta} {Selezionato.Treno}";
            Scrivi(() => _archivio.Verifica(software, versione), $"{treno}: {versione} confermato.");
        }

        private void AnnullaVerifica()
        {
            if (Selezionato?.Registrato.Software is not { } software) return;
            Scrivi(() => _archivio.AnnullaVerifica(software), $"{Selezionato.Flotta} {Selezionato.Treno}: vale di nuovo la scelta del report, {software.VersioneReport}.");
        }

        private void Scrivi(Action azione, string riuscita)
        {
            try
            {
                azione();
            }
            catch (Exception ex) when (ErroreDiFileODatabase(ex) || ex is InvalidOperationException)
            {
                _registraAnomalia("IMC Fiorenza: verifica del software di un treno non salvata", ex);
                Mostra($"Modifica non salvata: {ex.Message}", errore: true);
                return;
            }

            if (Ricarica()) Mostra(riuscita);
        }

        /// <summary>Rilegge il database tenendo filtri e treno selezionato. Falso se non ci riesce: il motivo è in <see cref="Messaggio"/>.</summary>
        internal bool Ricarica()
        {
            long? selezionato = Selezionato?.Registrato.Id;
            try
            {
                _tutte = _archivio.LeggiTreni().Select(t => new RigaTrenoFiorenza(t)).ToList();
                RigheEscluse = _archivio.LeggiRigheEscluse();
                UltimoImport = DescriviUltimo(_archivio.LeggiUltimaImportazione());
            }
            catch (Exception ex) when (ErroreDiFileODatabase(ex))
            {
                _registraAnomalia("IMC Fiorenza: treni del cantiere non letti", ex);
                Mostra($"Il database non si legge: {ex.Message}", errore: true);
                return false;
            }

            Filtra(selezionato);
            return true;
        }

        private void Filtra() => Filtra(Selezionato?.Registrato.Id);

        private void Filtra(long? selezionato)
        {
            string cercato = TestoCercato.Trim();
            Righe = _tutte
                .Where(r => FlottaScelta == TutteLeFlotte || r.Flotta == FlottaScelta)
                .Where(r => !SoloDaVerificare || r.DaVerificare)
                .Where(r => cercato.Length == 0 || r.Contiene(cercato))
                .ToList();
            Selezionato = Righe.FirstOrDefault(r => r.Registrato.Id == selezionato);
        }

        private void Mostra(string testo, bool errore = false)
        {
            MessaggioDiErrore = errore;
            Messaggio = testo;
        }

        private static bool ErroreDiFileODatabase(Exception ex) => ex is SqliteException or IOException or UnauthorizedAccessException;

        internal static string DescriviUltimo(ImportazioneRegistrata? ultima) => ultima is null
            ? "Nessun report importato: i treni arrivano dal file «Report Interventi Treno Rock…»."
            : $"Ultimo import: {ultima.EseguitaIl.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture)} · {ultima.NomeFile} · {ultima.RigheLette} righe, {ultima.Treni} treni";

        /// <summary>L'esito di un import, in una o più frasi. Funzione pura, per i test.</summary>
        internal static string Descrivi(EsitoImportazione esito)
        {
            string testo = $"Import riuscito. Righe lette: {esito.RigheLette}; treni: {esito.Treni} (nuovi: {esito.Nuovi}, con versione cambiata: {esito.Cambiati}); " +
                           $"righe non usate: {esito.RigheEscluse}.";
            if (esito.Retrocessi.Count > 0) testo += $" Attenzione, versione più vecchia di prima: {string.Join(", ", esito.Retrocessi)}.";
            if (esito.NonNelReport.Count > 0) testo += $" Non compaiono nel file e restano com'erano: {string.Join(", ", esito.NonNelReport)}.";
            return testo;
        }
    }
}
