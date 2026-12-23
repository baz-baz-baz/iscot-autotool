using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Windows.Input;
using PersonalAutomationTool.Shell.Infrastruttura;
using PersonalAutomationTool.Shell.Notifiche;
using PersonalAutomationTool.Shell.Siti;
using PersonalAutomationTool.Shell.Stili;

namespace PersonalAutomationTool.Shell.Finestra
{
    /// <summary>
    /// Ciò che la cornice di <see cref="MainWindow"/> mostra attorno alle pagine (AUDIT_SITI.md §7.1): il sito attivo e la
    /// sua scelta, il titolo della pagina, il profilo in basso a sinistra, le voci della barra laterale e della barra di
    /// stato, l'orologio, il tema e il centro notifiche.
    ///
    /// <para>
    /// <b>Neutrale.</b> Non conosce nessun dominio: voci, contatori, profilo e testi li dà il modulo del sito attivo
    /// (<see cref="ISiteModule"/>), e a ogni cambio di sito si rileggono tutti. Ha un proprio orologio
    /// (<see cref="OrologioCornice"/>, un risveglio al minuto, fermo quando la finestra non è in vista), di nessun sito.
    /// </para>
    ///
    /// <para>Da usare dal thread UI.</para>
    /// </summary>
    public sealed class ShellViewModel : ViewModelBase, IDisposable
    {
        private IProfiloSito? _profiloAscoltato;

        /// <param name="siti">Il gestore dei siti, con i siti registrati dall'eseguibile.</param>
        /// <param name="versione">La versione dell'eseguibile (es. <c>v2.0.16</c>), in basso a destra.</param>
        /// <param name="avvisa">Mostra un cambio di sito rifiutato; per difetto una finestra di messaggio.</param>
        /// <param name="conferma">Chiede se perdere le modifiche non salvate; per difetto una finestra Sì/No.</param>
        /// <param name="adesso">L'ora per l'orologio della cornice; nei test un orologio finto.</param>
        public ShellViewModel(GestoreSiti siti, string versione, CentroNotifiche? notifiche = null, GestoreTema? tema = null,
                              Action<string>? avvisa = null, Func<string, bool>? conferma = null, Func<DateTime>? adesso = null)
        {
            Siti = siti ?? throw new ArgumentNullException(nameof(siti));
            Versione = versione ?? string.Empty;
            Sito = new SelettoreSito(siti, avvisa, conferma);
            Orologio = new OrologioCornice(adesso);
            Notifiche = notifiche ?? new CentroNotifiche();
            Tema = tema ?? GestoreTema.Corrente;

            ApriProfiloCommand = new RelayCommand(_ => ApriProfilo(), _ => Profilo is not null);
            SalvaProfiloCommand = new RelayCommand(_ => SalvaProfilo());
            AnnullaProfiloCommand = new RelayCommand(_ => PopupProfiloAperto = false);
            ApriNotificheCommand = new RelayCommand(_ => NotificheAperte = !NotificheAperte);
            ChiudiNotificheCommand = new RelayCommand(_ => NotificheAperte = false);
            SegnaTutteLetteCommand = new RelayCommand(_ => Notifiche.SegnaTutteLette());

            Orologio.PropertyChanged += OnOrologioCambiato;
            Siti.SitoCambiato += OnSitoCambiato;
            Sito.PropertyChanged += OnSelettoreCambiato;
            RileggiSito();
        }

        /// <summary>Il gestore dei siti: il modulo attivo e il cambio di sito.</summary>
        public GestoreSiti Siti { get; }

        /// <summary>Il sito attivo e la sua scelta, sotto il nome dell'applicazione.</summary>
        public SelettoreSito Sito { get; }

        /// <summary>Il modulo del sito attivo; nullo prima dell'avvio e durante un cambio.</summary>
        public ISiteModule? Modulo => Siti.Modulo;

        /// <summary>L'ora dell'intestazione e del turno in corso.</summary>
        public OrologioCornice Orologio { get; }

        /// <summary>Tema chiaro o scuro: il pulsante luna/sole dell'intestazione.</summary>
        public GestoreTema Tema { get; }

        public string Versione { get; }

        /// <summary>Es. <c>v2.0.16</c> per la versione 2.0.16.0; vuoto se manca.</summary>
        public static string FormattaVersione(Version? versione) =>
            versione is null ? string.Empty : $"v{versione.Major}.{versione.Minor}.{Math.Max(versione.Build, 0)}";

        // ------------------------------------------------------------------
        // Ciò che dà il sito attivo
        // ------------------------------------------------------------------

        private IReadOnlyList<VoceNavigazione> _vociNavigazione = [];
        /// <summary>Le voci della barra laterale del sito attivo.</summary>
        public IReadOnlyList<VoceNavigazione> VociNavigazione
        {
            get => _vociNavigazione;
            private set => SetProperty(ref _vociNavigazione, value);
        }

        private IReadOnlyList<VoceBarraStato> _vociBarraStato = [];
        /// <summary>Le voci della barra di stato del sito attivo, dopo il suo nome.</summary>
        public IReadOnlyList<VoceBarraStato> VociBarraStato
        {
            get => _vociBarraStato;
            private set => SetProperty(ref _vociBarraStato, value);
        }

        private IReadOnlyList<PuntoStato> _avvisiImpostazioni = [];
        /// <summary>I pallini accanto alla voce Impostazioni.</summary>
        public IReadOnlyList<PuntoStato> AvvisiImpostazioni
        {
            get => _avvisiImpostazioni;
            private set => SetProperty(ref _avvisiImpostazioni, value);
        }

        private IProfiloSito? _profilo;
        /// <summary>Il profilo di chi lavora nel sito attivo.</summary>
        public IProfiloSito? Profilo
        {
            get => _profilo;
            private set
            {
                if (!SetProperty(ref _profilo, value)) return;
                OnProfiloCambiato();
            }
        }

        private ISbloccoSviluppo? _sviluppo;
        /// <summary>La pagina Sviluppo del sito attivo, bloccata o sbloccata: la legge il lucchetto della barra laterale.</summary>
        public ISbloccoSviluppo? Sviluppo
        {
            get => _sviluppo;
            private set => SetProperty(ref _sviluppo, value);
        }

        private string _segnapostoRicerca = "Cerca…";
        public string SegnapostoRicerca
        {
            get => _segnapostoRicerca;
            private set
            {
                if (SetProperty(ref _segnapostoRicerca, value)) OnPropertyChanged(nameof(SuggerimentoRicerca));
            }
        }

        public string SuggerimentoRicerca => $"{SegnapostoRicerca} (Ctrl+K)";

        private string? _lavoroInBackground;
        /// <summary>Che cosa resta al lavoro con la finestra nascosta; null se nulla.</summary>
        public string? LavoroInBackground
        {
            get => _lavoroInBackground;
            private set
            {
                if (!SetProperty(ref _lavoroInBackground, value)) return;
                OnPropertyChanged(nameof(SuggerimentoInBackground));
                OnPropertyChanged(nameof(DescrizioneApplicazione));
                OnPropertyChanged(nameof(SuggerimentoEsci));
            }
        }

        /// <summary>Il suggerimento di «In background con la X», in basso a destra.</summary>
        public string SuggerimentoInBackground => LavoroInBackground is { } lavoro
            ? $"La X nasconde la finestra nell'area di notifica: il programma continua a {lavoro}. Per chiuderlo davvero: «Esci definitivamente» (icona vicino all'orologio, o Impostazioni)."
            : "La X nasconde la finestra nell'area di notifica: il programma resta aperto. Per chiuderlo davvero: «Esci definitivamente» (icona vicino all'orologio, o Impostazioni).";

        /// <summary>Il testo della scheda «Applicazione» delle Impostazioni.</summary>
        public string DescrizioneApplicazione => LavoroInBackground is { } lavoro
            ? $"La X nasconde la finestra vicino all'orologio: il programma continua a {lavoro}, e si riapre con un clic sulla sua icona. Gli aggiornamenti si installano da soli all'avvio."
            : "La X nasconde la finestra vicino all'orologio: il programma resta aperto e si riapre con un clic sulla sua icona. Gli aggiornamenti si installano da soli all'avvio.";

        /// <summary>Il suggerimento di «Esci definitivamente».</summary>
        public string SuggerimentoEsci => LavoroInBackground is { } lavoro
            ? $"Chiude del tutto il programma: smette di {lavoro}"
            : "Chiude del tutto il programma";

        private int _contatoreBadge;
        /// <summary>Le novità del sito attivo, nel suggerimento dell'icona accanto all'orologio.</summary>
        public int ContatoreBadge
        {
            get => _contatoreBadge;
            private set
            {
                if (SetProperty(ref _contatoreBadge, value)) OnPropertyChanged(nameof(SuggerimentoIcona));
            }
        }

        /// <summary>
        /// Il titolo della finestra: <c>Personal Automation Tool — Cantiere Nord</c>, e mentre la pagina Sviluppo è a video
        /// <c>Personal Automation Tool — Sviluppo — Cantiere Nord</c> (AUDIT_SITI.md §8, Z2): chi guarda la barra delle applicazioni
        /// vede di quale sito è lo Sviluppo aperto.
        /// </summary>
        public string TitoloFinestra => _pagina == ChiaviShell.Sviluppo
            ? $"{SiteDescriptor.NomeApplicazione} — Sviluppo — {Sito.Attivo.Nome}"
            : Sito.TitoloFinestra;

        /// <summary>Il testo dell'icona accanto all'orologio: il titolo della finestra, più le novità se ce ne sono.</summary>
        public string SuggerimentoIcona => ContatoreBadge > 0
            ? $"{Sito.TitoloFinestra} · {ContatoreBadge.ToString(CultureInfo.InvariantCulture)} novità"
            : Sito.TitoloFinestra;

        /// <summary>
        /// Rilegge dal modulo ciò che non è osservabile da solo (contatore, lavoro in background, testi): dopo
        /// <see cref="ISiteHost.StatoCambiato"/> e a ogni cambio di sito.
        /// </summary>
        public void RileggiStato()
        {
            var modulo = Modulo;
            ContatoreBadge = Leggi(() => modulo?.ContatoreBadge ?? 0, 0);
            LavoroInBackground = Leggi(() => modulo?.LavoroInBackground, null);
            SegnapostoRicerca = Leggi(() => modulo?.SegnapostoRicerca, null) ?? "Cerca…";
        }

        private T Leggi<T>(Func<T> lettura, T predefinito)
        {
            try
            {
                return lettura();
            }
            catch (Exception ex)
            {
                CrashReporter.RegistraAnomalia($"Siti: stato di {Sito.Attivo.Nome} non letto", ex);
                return predefinito;
            }
        }

        private void RileggiSito()
        {
            var modulo = Modulo;
            VociNavigazione = Leggi(() => modulo?.VociNavigazione, null) ?? [];
            VociBarraStato = Leggi(() => modulo?.VociBarraStato, null) ?? [];
            AvvisiImpostazioni = Leggi(() => modulo?.AvvisiImpostazioni, null) ?? [];
            Profilo = Leggi(() => modulo?.Profilo, null);
            Sviluppo = Leggi(() => modulo?.Sviluppo, null);
            RileggiStato();
            AggiornaTurno();
            OnPropertyChanged(nameof(Modulo));
            OnPropertyChanged(nameof(SuggerimentoIcona));
            OnPropertyChanged(nameof(TitoloFinestra));
            CommandManager.InvalidateRequerySuggested();
        }

        private void OnSitoCambiato(object? sender, EventArgs e)
        {
            PopupProfiloAperto = false;
            NotificheAperte = false;
            RileggiSito();
        }

        // ------------------------------------------------------------------
        // Pagina a video
        // ------------------------------------------------------------------

        private string _titolo = string.Empty;
        public string Titolo
        {
            get => _titolo;
            private set => SetProperty(ref _titolo, value);
        }

        private string _percorso = string.Empty;
        /// <summary>Sezione madre mostrata prima del titolo (es. "Interventi" per una scheda); vuota se non c'è.</summary>
        public string Percorso
        {
            get => _percorso;
            private set
            {
                if (SetProperty(ref _percorso, value)) OnPropertyChanged(nameof(HaPercorso));
            }
        }

        public bool HaPercorso => Percorso.Length > 0;

        private string _pagina = string.Empty;

        /// <summary>La chiave della pagina a video: di una voce del sito, o di <see cref="ChiaviShell"/>.</summary>
        public string PaginaCorrente => _pagina;

        /// <summary>
        /// Chiamata da <see cref="MainWindow"/> a ogni cambio di pagina: titolo e percorso dell'intestazione, voce evidenziata
        /// nella barra laterale. Lasciare Sviluppo la blocca: la password si chiede a ogni ingresso.
        /// </summary>
        public void ImpostaPagina(string chiave, string titolo, string percorso = "", string? voceEvidenziata = null)
        {
            _pagina = chiave ?? string.Empty;
            Titolo = titolo ?? string.Empty;
            Percorso = percorso ?? string.Empty;

            foreach (var voce in VociNavigazione.Where(v => v.Tipo == TipoVoce.Voce))
                voce.Selezionata = voceEvidenziata is not null && voce.Chiave == voceEvidenziata;

            if (_pagina != ChiaviShell.Sviluppo) Sviluppo?.Blocca();
            OnPropertyChanged(nameof(TitoloFinestra));
        }

        /// <summary>Nessuna pagina: fra un sito e l'altro.</summary>
        public void AzzeraPagina()
        {
            _pagina = string.Empty;
            Titolo = string.Empty;
            Percorso = string.Empty;
            OnPropertyChanged(nameof(TitoloFinestra));
        }

        // ------------------------------------------------------------------
        // Profilo (riquadro in basso a sinistra)
        // ------------------------------------------------------------------

        /// <summary>Vero finché il tecnico non ha scritto il proprio nome: il riquadro lo invita a farlo.</summary>
        public bool ProfiloMancante => Profilo?.Vuoto ?? true;

        public string NomeVisualizzato => Profilo is { Vuoto: false } profilo ? profilo.NomeCompleto : "Imposta il tuo nome";

        /// <summary>Il nome seguito dal CID, se c'è: «Mario Rossi · CID 12345». Per la scheda delle Impostazioni.</summary>
        public string NomeECid => Profilo is { Vuoto: false, Cid.Length: > 0 } profilo ? $"{NomeVisualizzato} · CID {profilo.Cid}" : NomeVisualizzato;

        public string Iniziali => Profilo is { Vuoto: false } profilo ? profilo.Iniziali : "?";

        private void OnProfiloCambiato()
        {
            if (_profiloAscoltato is not null) _profiloAscoltato.PropertyChanged -= OnProfiloModificato;
            _profiloAscoltato = Profilo;
            if (_profiloAscoltato is not null) _profiloAscoltato.PropertyChanged += OnProfiloModificato;
            AnnunciaProfilo();
        }

        private void OnProfiloModificato(object? sender, PropertyChangedEventArgs e) => AnnunciaProfilo();

        private void AnnunciaProfilo()
        {
            OnPropertyChanged(nameof(ProfiloMancante));
            OnPropertyChanged(nameof(NomeVisualizzato));
            OnPropertyChanged(nameof(NomeECid));
            OnPropertyChanged(nameof(Iniziali));
        }

        private string _turnoInCorso = string.Empty;
        /// <summary>Turno del sito attivo che corrisponde all'ora attuale (es. "2° Turno · 22:00–06:00", o "Fuori turno"), sotto il nome.</summary>
        public string TurnoInCorso
        {
            get => _turnoInCorso;
            private set => SetProperty(ref _turnoInCorso, value);
        }

        private bool _popupProfiloAperto;
        public bool PopupProfiloAperto
        {
            get => _popupProfiloAperto;
            set => SetProperty(ref _popupProfiloAperto, value);
        }

        private string _modificaNome = string.Empty;
        public string ModificaNome
        {
            get => _modificaNome;
            set => SetProperty(ref _modificaNome, value);
        }

        private string _modificaCognome = string.Empty;
        public string ModificaCognome
        {
            get => _modificaCognome;
            set => SetProperty(ref _modificaCognome, value);
        }

        private string _modificaCid = string.Empty;
        public string ModificaCid
        {
            get => _modificaCid;
            set => SetProperty(ref _modificaCid, value);
        }

        private string _erroreProfilo = string.Empty;
        public string ErroreProfilo
        {
            get => _erroreProfilo;
            private set => SetProperty(ref _erroreProfilo, value);
        }

        public ICommand ApriProfiloCommand { get; }
        public ICommand SalvaProfiloCommand { get; }
        public ICommand AnnullaProfiloCommand { get; }

        private void ApriProfilo()
        {
            if (Profilo is not { } profilo) return;
            ModificaNome = profilo.Nome;
            ModificaCognome = profilo.Cognome;
            ModificaCid = profilo.Cid;
            ErroreProfilo = string.Empty;
            PopupProfiloAperto = true;
        }

        /// <summary>Salva il profilo nel file del sito attivo: resta anche dopo aver chiuso il programma o spento il PC.</summary>
        private void SalvaProfilo()
        {
            if (Profilo is not { } profilo) return;
            if (profilo.Salva(ModificaNome, ModificaCognome, ModificaCid) is { } errore)
            {
                ErroreProfilo = errore;
                return;
            }

            ErroreProfilo = string.Empty;
            PopupProfiloAperto = false;
            AnnunciaProfilo();
        }

        // ------------------------------------------------------------------
        // Centro notifiche (campanella in alto a destra)
        // ------------------------------------------------------------------

        /// <summary>Le notifiche della sessione, di tutti i siti, ciascuna con il prefisso del suo.</summary>
        public CentroNotifiche Notifiche { get; }

        private bool _notificheAperte;
        /// <summary>Il pannello delle notifiche, a destra sopra la pagina.</summary>
        public bool NotificheAperte
        {
            get => _notificheAperte;
            set => SetProperty(ref _notificheAperte, value);
        }

        public ICommand ApriNotificheCommand { get; }
        public ICommand ChiudiNotificheCommand { get; }
        public ICommand SegnaTutteLetteCommand { get; }

        // ------------------------------------------------------------------
        // Orologio e turno
        // ------------------------------------------------------------------

        private void AggiornaTurno() => TurnoInCorso = Sito.Attivo.DescriviTurno(TimeOnly.FromDateTime(Orologio.Adesso));

        private void OnOrologioCambiato(object? sender, PropertyChangedEventArgs e)
        {
            // L'orologio della cornice cambia una volta al minuto: il momento giusto per il turno.
            if (e.PropertyName == nameof(OrologioCornice.Ora)) AggiornaTurno();
        }

        private void OnSelettoreCambiato(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(SelettoreSito.TitoloFinestra)) OnPropertyChanged(nameof(TitoloFinestra));
        }

        public void Dispose()
        {
            Sito.PropertyChanged -= OnSelettoreCambiato;
            Orologio.PropertyChanged -= OnOrologioCambiato;
            Siti.SitoCambiato -= OnSitoCambiato;
            if (_profiloAscoltato is not null) _profiloAscoltato.PropertyChanged -= OnProfiloModificato;
            _profiloAscoltato = null;
            Orologio.Dispose();
            Sito.Dispose();
        }
    }
}
