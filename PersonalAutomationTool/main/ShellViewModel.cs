using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Globalization;
using System.ComponentModel;
using System.IO;
using System.Reflection;
using System.Windows.Input;
using PersonalAutomationTool.Core;
using PersonalAutomationTool.Core.Cantieri;
using PersonalAutomationTool.Core.Eventi;
using PersonalAutomationTool.Core.Notifiche;
using PersonalAutomationTool.Core.Profilo;
using PersonalAutomationTool.Core.RealtimeImc;
using PersonalAutomationTool.Modules.Home;
using PersonalAutomationTool.Modules.Home.Rete;
using PersonalAutomationTool.Modules.PassaggioConsegne;
using PersonalAutomationTool.Modules.Sviluppo;
using PersonalAutomationTool.Modules.Verifiche;

namespace PersonalAutomationTool
{
    /// <summary>Colore di una voce di stato: lo traduce in pallino <c>Core.Converters.LivelloStatoBrushConverter</c>.</summary>
    public enum LivelloStato
    {
        Spento,
        Ok,
        Attenzione,
        Errore,
    }

    /// <summary>
    /// Ciò che la cornice di <see cref="MainWindow"/> mostra attorno ai moduli (redesign UI): titolo della
    /// sezione, profilo utente in basso a sinistra, contatori della barra laterale e voci della barra di stato.
    ///
    /// <para>
    /// Non aggiunge sorgenti di dati: ascolta il bus (§6.1-quinquagies di PROJECT_MEMORY.md) e i ViewModel che
    /// esistono già. Ha un proprio orologio (<see cref="OrologioCornice"/>, un risveglio al minuto, fermo quando la
    /// finestra non è in vista), di nessun cantiere: prima l'ora veniva dalla HOME di IMC AV Milano.
    /// </para>
    ///
    /// <para>
    /// <b>Cantieri</b> (DESIGN_CANTIERI.md §7.5): <see cref="Cantiere"/> dice quale cantiere è attivo; il sottotitolo, il
    /// titolo della finestra, il turno in corso e quali sezioni e voci di stato mostrare lo seguono. Le voci di stato di
    /// IMC AV Milano (LOG &amp; DUMP, Verifiche, tabulato, rete) si leggono solo mentre Milano è attivo.
    /// </para>
    /// </summary>
    public sealed class ShellViewModel : ViewModelBase, IDisposable
    {
        private readonly List<IDisposable> _sottoscrizioni = [];
        private readonly ProfiloUtenteCorrente _profiloCorrente;
        private readonly Func<bool> _reteConfigurata;
        private DateTime? _ultimoAggiornamentoVerifiche;

        public ShellViewModel(HomeViewModel home)
            : this(home, ProfiloUtenteCorrente.Predefinito, EventBus.Predefinito,
                   () => ConfigurazioneReteStore.Predefinito().Esiste, cantieri: CantiereManager.Corrente)
        {
        }

        /// <param name="cantieri">Il gestore dei cantieri; nullo nei test che non ne hanno bisogno (resta IMC AV Milano).</param>
        /// <param name="adesso">L'ora per l'orologio della cornice; nei test un orologio finto.</param>
        internal ShellViewModel(HomeViewModel home, ProfiloUtenteCorrente profilo, EventBus bus, Func<bool> reteConfigurata,
                                CentroNotifiche? notifiche = null, StatoPercorsiHitachi? percorsiHitachi = null,
                                CantiereManager? cantieri = null, Func<DateTime>? adesso = null, Action<string>? avvisa = null)
        {
            Home = home;
            Cantiere = new SelettoreCantiere(cantieri, bus, avvisa);
            Orologio = new OrologioCornice(bus, adesso);
            _profiloCorrente = profilo;
            _reteConfigurata = reteConfigurata;

            Versione = FormattaVersione(Assembly.GetExecutingAssembly().GetName().Version);

            ApriProfiloCommand = new RelayCommand(_ => ApriProfilo());
            SalvaProfiloCommand = new RelayCommand(_ => SalvaProfilo());
            AnnullaProfiloCommand = new RelayCommand(_ => PopupProfiloAperto = false);

            Notifiche = notifiche ?? CentroNotifiche.Predefinito;
            PercorsiHitachi = percorsiHitachi ?? StatoPercorsiHitachi.Predefinito;
            ApriNotificheCommand = new RelayCommand(_ => NotificheAperte = !NotificheAperte);
            ChiudiNotificheCommand = new RelayCommand(_ => NotificheAperte = false);
            SegnaTutteLetteCommand = new RelayCommand(_ => Notifiche.SegnaTutteLette());

            _profilo = _profiloCorrente.Profilo;

            Orologio.PropertyChanged += OnOrologioCambiato;
            Cantiere.AttivoCambiato += OnCantiereCambiato;
            Home.CartellaLogDump.PropertyChanged += OnCartellaLogDumpCambiata;
            Home.PendingItems.CollectionChanged += OnInterventiCambiati;

            _sottoscrizioni.Add(bus.Sottoscrivi<ProfiloUtenteCambiato>(e => Profilo = e.Nuovo));
            _sottoscrizioni.Add(bus.Sottoscrivi<VerificheAggiornate>(OnVerificheAggiornate));
            _sottoscrizioni.Add(bus.Sottoscrivi<TabulatoRealtimeImcAggiornato>(_ => AggiornaStatoTabulato()));

            AggiornaStatoLogDump();
            AggiornaStatoTabulato();
            AggiornaStatoRete();
            AggiornaTurno();
        }

        /// <summary>Il ViewModel della HOME: orologio, cartelle in sospeso, cartella LOG &amp; DUMP e comandi di IMPOSTAZIONI.</summary>
        public HomeViewModel Home { get; }

        /// <summary>Pagina SVILUPPO bloccata o sbloccata: la legge anche la voce della barra laterale (lucchetto).</summary>
        public SbloccoSviluppo Sviluppo { get; } = new();

        /// <summary>L'ultima verifica dei percorsi Hitachi: il pallino di Impostazioni e la riga di stato della sua card.</summary>
        public StatoPercorsiHitachi PercorsiHitachi { get; }

        /// <summary>Il cantiere attivo e la sua scelta, sotto il nome dell'applicazione.</summary>
        public SelettoreCantiere Cantiere { get; }

        /// <summary>L'ora dell'intestazione e del turno in corso.</summary>
        public OrologioCornice Orologio { get; }

        /// <summary>Tema chiaro o scuro: il pulsante luna/sole dell'intestazione.</summary>
        public GestoreTema Tema => GestoreTema.Corrente;

        public string Versione { get; }

        // ------------------------------------------------------------------
        // Sezione a video
        // ------------------------------------------------------------------

        private string _titolo = string.Empty;
        public string Titolo
        {
            get => _titolo;
            private set => SetProperty(ref _titolo, value);
        }

        private string _percorso = string.Empty;
        /// <summary>Sezione madre mostrata prima del titolo (es. "Interventi" per "File e PDF"); vuota se non c'è.</summary>
        public string Percorso
        {
            get => _percorso;
            private set
            {
                if (SetProperty(ref _percorso, value)) OnPropertyChanged(nameof(HaPercorso));
            }
        }

        public bool HaPercorso => Percorso.Length > 0;

        private string _sezione = string.Empty;

        /// <summary>La schermata a video, uno dei nomi di <see cref="SezioniShell"/>.</summary>
        public string SezioneCorrente => _sezione;

        /// <summary>
        /// Chiamata da <see cref="MainWindow"/> a ogni cambio di schermata. Aprire VERIFICHE o PASSAGGIO CONSEGNE
        /// spegne i rispettivi avvisi della barra laterale: le novità sono state viste.
        /// </summary>
        public void ImpostaSezione(string sezione, string titolo, string percorso = "")
        {
            _sezione = sezione;
            Titolo = titolo;
            Percorso = percorso;

            if (sezione == SezioniShell.Verifiche) VerificheNuove = 0;
            if (sezione == SezioniShell.PassaggioConsegne) ConsegneDaAggiornare = false;

            // Lasciare SVILUPPO la blocca: la password si chiede a ogni ingresso.
            if (sezione != SezioniShell.Sviluppo) Sviluppo.Blocca();

            AggiornaStatoRete();
        }

        // ------------------------------------------------------------------
        // Profilo utente (riquadro in basso a sinistra)
        // ------------------------------------------------------------------

        private ProfiloUtente _profilo;
        public ProfiloUtente Profilo
        {
            get => _profilo;
            private set
            {
                if (!SetProperty(ref _profilo, value)) return;
                OnPropertyChanged(nameof(NomeVisualizzato));
                OnPropertyChanged(nameof(Iniziali));
                OnPropertyChanged(nameof(ProfiloMancante));
            }
        }

        /// <summary>Vero finché il tecnico non ha scritto il proprio nome: il riquadro lo invita a farlo.</summary>
        public bool ProfiloMancante => Profilo.IsVuoto;

        public string NomeVisualizzato => Profilo.IsVuoto ? "Imposta il tuo nome" : Profilo.NomeCompleto;

        public string Iniziali => Profilo.IsVuoto ? "?" : Profilo.Iniziali;

        private string _turnoInCorso = string.Empty;
        /// <summary>Turno del cantiere attivo che corrisponde all'ora attuale (es. "2° Turno · 14:00–22:00", o "Fuori turno"), sotto il nome.</summary>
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
            ModificaNome = Profilo.Nome;
            ModificaCognome = Profilo.Cognome;
            ErroreProfilo = string.Empty;
            PopupProfiloAperto = true;
        }

        /// <summary>
        /// Salva su disco (<c>profilo_utente.json</c> nella cartella dati): il profilo resta anche dopo aver chiuso
        /// il programma o spento il PC, finché qualcuno non lo cambia qui o fa il reset a fabbrica.
        /// </summary>
        private void SalvaProfilo()
        {
            var profilo = new ProfiloUtente(ModificaNome, ModificaCognome);
            if (profilo.ErroreSalvataggio() is { } errore)
            {
                ErroreProfilo = errore;
                return;
            }

            try
            {
                _profiloCorrente.Imposta(profilo);
                Profilo = _profiloCorrente.Profilo;
                ErroreProfilo = string.Empty;
                PopupProfiloAperto = false;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                ErroreProfilo = $"Impossibile salvare il profilo: {ex.Message}";
            }
        }


        // ------------------------------------------------------------------
        // Centro notifiche (campanella in alto a destra)
        // ------------------------------------------------------------------

        /// <summary>Le notifiche della sessione: le stesse degli avvisi di Windows, che qui restano.</summary>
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
        // Barra laterale: contatori e avvisi
        // ------------------------------------------------------------------

        public int InterventiAperti => Home.PendingItems.Count;

        private int _verificheNuove;
        /// <summary>Righe di verifica comparse da quando il tecnico ha guardato VERIFICHE l'ultima volta.</summary>
        public int VerificheNuove
        {
            get => _verificheNuove;
            private set
            {
                if (SetProperty(ref _verificheNuove, value)) OnPropertyChanged(nameof(HaVerificheNuove));
            }
        }

        public bool HaVerificheNuove => VerificheNuove > 0;

        private bool _consegneDaAggiornare;
        /// <summary>I file VERIFICHE sono cambiati: il rapportino potrebbe essere da riallineare.</summary>
        public bool ConsegneDaAggiornare
        {
            get => _consegneDaAggiornare;
            private set => SetProperty(ref _consegneDaAggiornare, value);
        }

        private void OnVerificheAggiornate(VerificheAggiornate evento)
        {
            _ultimoAggiornamentoVerifiche = DateTime.Now;
            OnPropertyChanged(nameof(TestoVerifiche));

            // Solo le variazioni vere (non la prima lettura all'avvio): le stesse che fanno partire la notifica.
            if (evento.DaNotificare is not { } variazioni) return;

            if (_sezione != SezioniShell.Verifiche && variazioni.TotaleAggiunte > 0)
                VerificheNuove += variazioni.TotaleAggiunte;
            if (_sezione != SezioniShell.PassaggioConsegne)
                ConsegneDaAggiornare = true;
        }

        private void OnInterventiCambiati(object? sender, NotifyCollectionChangedEventArgs e) =>
            OnPropertyChanged(nameof(InterventiAperti));

        // ------------------------------------------------------------------
        // Barra di stato
        // ------------------------------------------------------------------

        private string _testoLogDump = string.Empty;
        public string TestoLogDump { get => _testoLogDump; private set => SetProperty(ref _testoLogDump, value); }

        private LivelloStato _livelloLogDump;
        public LivelloStato LivelloLogDump { get => _livelloLogDump; private set => SetProperty(ref _livelloLogDump, value); }

        public string TestoVerifiche => _ultimoAggiornamentoVerifiche is { } quando
            ? $"Verifiche in tempo reale · agg. {quando.ToString("HH:mm", CultureInfo.InvariantCulture)}"
            : "Verifiche in tempo reale";

        private string _testoTabulato = string.Empty;
        public string TestoTabulato { get => _testoTabulato; private set => SetProperty(ref _testoTabulato, value); }

        private LivelloStato _livelloTabulato;
        public LivelloStato LivelloTabulato { get => _livelloTabulato; private set => SetProperty(ref _livelloTabulato, value); }

        private string _testoRete = string.Empty;
        public string TestoRete { get => _testoRete; private set => SetProperty(ref _testoRete, value); }

        private LivelloStato _livelloRete;
        public LivelloStato LivelloRete { get => _livelloRete; private set => SetProperty(ref _livelloRete, value); }

        private void AggiornaStatoLogDump()
        {
            bool nonRaggiungibile = Home.CartellaLogDump.NonRaggiungibile;
            TestoLogDump = nonRaggiungibile ? "LOG & DUMP non raggiungibile" : "LOG & DUMP sorvegliata";
            LivelloLogDump = nonRaggiungibile ? LivelloStato.Errore : LivelloStato.Ok;
        }

        private void AggiornaStatoTabulato()
        {
            (TestoTabulato, LivelloTabulato) = DescriviTabulato(StatoRealtimeImc.Predefinito.Ultimo?.UltimaModificaFile, DateTime.Now);
        }

        /// <summary>
        /// Rilegge se la connessione "LOG e DUMP in rete" è configurata: un solo <c>File.Exists</c> nella
        /// cartella dati locale. <see cref="MainWindow"/> la chiama al ritorno da un dialog e a ogni cambio di
        /// schermata, perché il file non è sorvegliato da alcun watcher. È un file di IMC AV Milano: con un altro cantiere
        /// attivo non si legge, e si rilegge al ritorno su Milano.
        /// </summary>
        public void AggiornaStatoRete()
        {
            if (!Cantiere.EMilano) return;

            bool configurata;
            try { configurata = _reteConfigurata(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { configurata = false; }

            TestoRete = configurata ? "Rete configurata" : "Rete non configurata";
            LivelloRete = configurata ? LivelloStato.Ok : LivelloStato.Spento;
        }

        /// <summary>Testo e colore della voce del tabulato REALTIME IMC. Funzione pura, per i test.</summary>
        internal static (string Testo, LivelloStato Livello) DescriviTabulato(DateTime? ultimaModifica, DateTime adesso)
        {
            if (ultimaModifica is not { } quando) return ("Tabulato REALTIME assente", LivelloStato.Spento);

            return quando.Date == adesso.Date
                ? ($"Tabulato REALTIME · oggi {quando.ToString("HH:mm", CultureInfo.InvariantCulture)}", LivelloStato.Ok)
                : ($"Tabulato REALTIME · del {quando.ToString("dd/MM", CultureInfo.InvariantCulture)}", LivelloStato.Attenzione);
        }

        /// <summary>
        /// Turno di lavoro dell'ora indicata, fra i tre a rotazione di IMC AV Milano (il Centrale si sovrappone al
        /// 1° e al 2° e non si può dedurre dall'ora). I turni vengono dalla definizione del cantiere
        /// (<see cref="CatalogoCantieri"/>): stesso testo di prima. Funzione pura, per i test. La barra laterale mostra il
        /// turno del cantiere attivo (<see cref="TurnoInCorso"/>).
        /// </summary>
        internal static string DescriviTurno(TimeOnly ora) => CatalogoCantieri.Milano.DescriviTurno(ora);

        internal static string FormattaVersione(Version? versione) =>
            versione is null ? string.Empty : $"v{versione.Major}.{versione.Minor}.{Math.Max(versione.Build, 0)}";

        private void AggiornaTurno() => TurnoInCorso = Cantiere.Attivo.DescriviTurno(TimeOnly.FromDateTime(Orologio.Adesso));

        private void OnOrologioCambiato(object? sender, PropertyChangedEventArgs e)
        {
            // L'orologio della cornice cambia una volta al minuto: il momento giusto per il turno e per il passaggio della
            // mezzanotte del tabulato ("oggi" → "del gg/MM").
            if (e.PropertyName == nameof(OrologioCornice.Ora))
            {
                AggiornaTurno();
                AggiornaStatoTabulato();
            }
        }

        /// <summary>Altro cantiere: i suoi turni, e le voci di stato di Milano rilette al ritorno su Milano.</summary>
        private void OnCantiereCambiato(object? sender, EventArgs e)
        {
            AggiornaTurno();
            AggiornaStatoRete();
        }

        private void OnCartellaLogDumpCambiata(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName is nameof(CartellaLogDumpViewModel.NonRaggiungibile) or null)
                AggiornaStatoLogDump();
        }

        public void Dispose()
        {
            Orologio.PropertyChanged -= OnOrologioCambiato;
            Cantiere.AttivoCambiato -= OnCantiereCambiato;
            Orologio.Dispose();
            Cantiere.Dispose();
            Home.CartellaLogDump.PropertyChanged -= OnCartellaLogDumpCambiata;
            Home.PendingItems.CollectionChanged -= OnInterventiCambiati;
            foreach (var s in _sottoscrizioni) s.Dispose();
            _sottoscrizioni.Clear();
        }
    }

    /// <summary>
    /// Nomi delle schermate per <see cref="ShellViewModel.ImpostaSezione"/>, e di quale cantiere sono (DESIGN_CANTIERI.md
    /// §7.1, §7.7): Impostazioni e Sviluppo ci sono in tutti e due, con il contenuto del cantiere attivo; le altre sono di un
    /// cantiere solo.
    /// </summary>
    public static class SezioniShell
    {
        public const string Panoramica = "panoramica";
        public const string NuovoIntervento = "nuovo";
        public const string Interventi = "interventi";
        public const string Verifiche = "verifiche";
        public const string PassaggioConsegne = "consegne";
        public const string Impostazioni = "impostazioni";
        public const string Sviluppo = "sviluppo";

        /// <summary>La pagina d'apertura di IMC Fiorenza.</summary>
        public const string PanoramicaFiorenza = "fiorenza.panoramica";

        /// <summary>Vero se la schermata <paramref name="sezione"/> esiste nel cantiere <paramref name="cantiere"/>.</summary>
        public static bool DisponibileIn(string sezione, SiteId cantiere) => sezione switch
        {
            Impostazioni or Sviluppo => true,
            Panoramica or NuovoIntervento or Interventi or Verifiche or PassaggioConsegne => cantiere == SiteId.Milano,
            PanoramicaFiorenza => cantiere == SiteId.Fiorenza,
            _ => false,
        };

        /// <summary>La schermata che si apre entrando nel cantiere <paramref name="cantiere"/>.</summary>
        public static string Iniziale(SiteId cantiere) => cantiere == SiteId.Fiorenza ? PanoramicaFiorenza : Panoramica;
    }
}
