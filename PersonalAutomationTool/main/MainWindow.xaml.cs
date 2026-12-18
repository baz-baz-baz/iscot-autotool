using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;

using PersonalAutomationTool.Core;
using PersonalAutomationTool.Core.Cantieri;
using PersonalAutomationTool.Core.Eventi;
using PersonalAutomationTool.Core.Notifiche;
using PersonalAutomationTool.Modules.Home;
using PersonalAutomationTool.Modules.Cartelle;
using PersonalAutomationTool.Modules.Verifiche;
using PersonalAutomationTool.Modules.Impostazioni;
using PersonalAutomationTool.Modules.PassaggioConsegne;
using PersonalAutomationTool.Modules.Sviluppo;
using PersonalAutomationTool.Modules.Panoramica;
using PersonalAutomationTool.Modules.Fiorenza;

namespace PersonalAutomationTool
{
    /// <summary>
    /// Interaction logic for MainWindow.xaml
    /// </summary>
    public partial class MainWindow : Window
    {
        private readonly CacheViste _viste = new();

        private HwndSource? _hwndSource;
        private bool _chiusa;

        /// <summary>
        /// Se vero, la chiusura chiesta dall'utente (X, Alt+F4, "Chiudi" del menu di sistema o della barra
        /// delle applicazioni) <b>nasconde</b> la finestra invece di chiuderla, e l'applicazione resta in
        /// esecuzione nell'area di notifica (§6.1-quadragies-octies di PROJECT_MEMORY.md). La imposta
        /// <c>App</c>, e solo se l'icona di notifica esiste davvero: senza, la finestra nascosta non
        /// sarebbe più raggiungibile dall'utente, e la X torna a chiudere come prima.
        /// </summary>
        public bool NascondiAllaChiusura { get; set; }

        /// <summary>La finestra è appena stata nascosta perché l'utente l'ha chiusa con la X.</summary>
        public event EventHandler? NascostaInBackground;

        public MainWindow()
        {
            InitializeComponent();

            // Il FileSystemWatcher di LOG & DUMP è avviato da App.AvviaAsync, non più qui: questa finestra
            // veniva costruita prima di AppConfig.Initialize() e il watcher non partiva (§6.1-tricies-semel).

            // La cornice (barra laterale, intestazione, barra di stato) mostra dati della HOME — orologio,
            // cartelle in sospeso, cartella LOG & DUMP — quindi parte dalla stessa istanza della vista in cache.
            var home = _viste.Ottieni<HomeView>();
            _shell = new ShellViewModel((HomeViewModel)home.DataContext);
            home.NuovoInterventoRichiesto += (_, _) => ApriNuovoIntervento();
            // Le sottovoci di Interventi seguono la scheda aperta del dettaglio.
            _shell.Home.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(HomeViewModel.SchedaAttiva)) SincronizzaSottovoci();
            };
            DataContext = _shell;

            // La pagina d'apertura legge ciò che cornice, HOME e VERIFICHE sanno già; i suoi pulsanti navigano da qui.
            _panoramica = PanoramicaViewModel.Crea(_shell);
            _panoramica.Richiesta += Panoramica_Richiesta;

            // Il cantiere attivo (DESIGN_CANTIERI.md §7.5): barra laterale, intestazione e barra di stato lo seguono da sole
            // (binding su Cantiere); qui la pagina a video, se nel nuovo cantiere non esiste.
            _panoramicaFiorenza = new PanoramicaFiorenzaViewModel(_shell.Orologio);
            _shell.Cantiere.AttivoCambiato += Cantiere_AttivoCambiato;

            // All'avvio: la Panoramica del cantiere aperto (redesign UI, §6.1-sexagies-septies).
            ApriPaginaIniziale();

            // Ricerca rapida (Ctrl+K o la barra "Cerca" dell'intestazione): le voci si leggono a ogni apertura.
            _ricerca = new RicercaRapida(VociRicerca);
            StratoRicerca.DataContext = _ricerca;
            InputBindings.Add(new KeyBinding(new RelayCommand(_ => ApriRicerca()), Key.K, ModifierKeys.Control));
            PreviewKeyDown += Finestra_PreviewKeyDown;

            // Ctrl+N da qualunque schermata: l'azione più frequente della giornata, di IMC AV Milano.
            InputBindings.Add(new KeyBinding(new RelayCommand(_ => ApriNuovoIntervento(), _ => _shell.Cantiere.EMilano), Key.N, ModifierKeys.Control));

            // Al ritorno da un dialog (impostazioni di rete) o da un altro programma: lo stato della rete non ha
            // un watcher, si rilegge qui (un File.Exists nella cartella dati locale).
            Activated += (_, _) => _shell.AggiornaStatoRete();

            IsVisibleChanged += (_, _) => AnnunciaVisibilita();
            StateChanged += (_, _) => AnnunciaVisibilita();
        }

        private readonly ShellViewModel _shell;
        private readonly PanoramicaViewModel _panoramica;
        private readonly PanoramicaFiorenzaViewModel _panoramicaFiorenza;
        private readonly RicercaRapida _ricerca;

        private bool? _ultimaVisibilitaAnnunciata;

        /// <summary>
        /// Vero se l'utente può vedere la finestra: visibile e non ridotta a icona. Nascosta nell'area di
        /// notifica o ridotta a icona, nulla di ciò che è solo visivo (orologio, animazioni) deve lavorare
        /// (§6.1-quinquagies di PROJECT_MEMORY.md).
        /// </summary>
        public bool InVista => IsVisible && WindowState != WindowState.Minimized;

        /// <summary>
        /// Pubblica <see cref="VisibilitaApplicazioneCambiata"/> a ogni passaggio fra "in vista" e "non in vista"
        /// (una volta sola per passaggio: <c>IsVisibleChanged</c> e <c>StateChanged</c> arrivano spesso in coppia).
        /// </summary>
        private void AnnunciaVisibilita()
        {
            bool inVista = InVista;
            if (_ultimaVisibilitaAnnunciata == inVista) return;

            _ultimaVisibilitaAnnunciata = inVista;
            EventBus.Predefinito.Pubblica(new VisibilitaApplicazioneCambiata(inVista));
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);

            _hwndSource = HwndSource.FromHwnd(new WindowInteropHelper(this).Handle);
            _hwndSource?.AddHook(IntercettaChiusuraUtente);
        }

        /// <summary>
        /// Distingue la chiusura chiesta <b>dall'utente</b> da tutte le altre, intercettando
        /// <c>WM_SYSCOMMAND</c>/<c>SC_CLOSE</c> invece dell'evento <see cref="Window.Closing"/>.
        ///
        /// <para>
        /// <b>Perché non <c>Closing</c> con <c>e.Cancel = true</c>.</b> <c>Closing</c> scatta per
        /// <b>qualunque</b> chiusura: anche per quelle programmatiche che devono davvero terminare il
        /// processo — l'aggiornamento automatico (§6.1-vicies-septies) e il reset a fabbrica
        /// (§6.1-tricies-nonies), che chiamano <c>Application.Shutdown()</c> e affidano a uno script il
        /// riavvio dell'eseguibile solo dopo l'uscita di questo processo; la chiusura della sessione di
        /// Windows; "Termina attività" di Gestione attività. Distinguere lì dentro i casi buoni da quelli
        /// cattivi richiederebbe un flag da impostare in ogni punto che chiude l'app, oggi e in futuro.
        /// <c>SC_CLOSE</c> invece arriva <b>solo</b> dai gesti dell'utente: pulsante X, Alt+F4, "Chiudi"
        /// del menu di sistema, "Chiudi finestra" della barra delle applicazioni. Tutti gli altri percorsi
        /// restano esattamente come prima, senza saperne nulla.
        /// </para>
        /// </summary>
        private IntPtr IntercettaChiusuraUtente(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == NativeMethods.WM_SYSCOMMAND &&
                (wParam.ToInt64() & 0xFFF0) == NativeMethods.SC_CLOSE &&
                NascondiAllaChiusura)
            {
                handled = true;

                // Finestra disabilitata = dialog modale aperto (ShowDialog, MessageBox): nasconderla
                // lascerebbe a video un dialog orfano. Come per qualunque finestra disabilitata, la
                // richiesta viene ignorata finché il dialog non è chiuso.
                if (NativeMethods.IsWindowEnabled(hwnd))
                {
                    NascondiInBackground();
                }
            }

            return IntPtr.Zero;
        }

        /// <summary>
        /// Nasconde la finestra, togliendola anche dalla barra delle applicazioni. Nulla viene fermato:
        /// timer, watcher di LOG &amp; DUMP, viste in cache e il loro stato restano esattamente come sono, e
        /// la finestra torna identica con <see cref="MostraInPrimoPiano"/>.
        /// </summary>
        private void NascondiInBackground()
        {
            Hide();
            NascostaInBackground?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>
        /// Rende la finestra visibile, non ridotta a icona e in primo piano sopra le altre, con il focus.
        /// Chiamata dall'icona di notifica e dalla seconda istanza (tramite <c>App</c>), sempre sul thread UI.
        /// Idempotente: su una finestra già in primo piano non fa nulla di visibile.
        ///
        /// <para>
        /// <b>Ogni passo copre un caso diverso.</b> <see cref="Window.Show"/> la riporta visibile e in
        /// barra delle applicazioni. <c>SW_RESTORE</c> la ripristina se era ridotta a icona, <b>allo stato
        /// che aveva prima</b> (massimizzata, com'è all'avvio). <see cref="Window.Activate"/> e
        /// <c>SetForegroundWindow</c> le danno il focus — possibile perché chi la chiede ha ceduto a
        /// questo processo il diritto di primo piano (la shell per il clic sull'icona, la seconda istanza
        /// con <c>AllowSetForegroundWindow</c>). <c>Topmost</c> acceso e spento la porta in cima allo
        /// z-order anche nel caso residuo in cui Windows rifiutasse comunque il focus; in quel caso, infine,
        /// la barra delle applicazioni lampeggia finché l'utente non la seleziona.
        /// </para>
        /// </summary>
        public void MostraInPrimoPiano()
        {
            if (_chiusa) return;

            if (!IsVisible) Show();

            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            if (WindowState == WindowState.Minimized)
            {
                NativeMethods.ShowWindow(hwnd, NativeMethods.SW_RESTORE);
            }

            Activate();
            Topmost = true;
            Topmost = false;

            if (!NativeMethods.SetForegroundWindow(hwnd))
            {
                var lampeggio = new NativeMethods.FLASHWINFO
                {
                    cbSize = (uint)Marshal.SizeOf<NativeMethods.FLASHWINFO>(),
                    hwnd = hwnd,
                    dwFlags = NativeMethods.FLASHW_ALL | NativeMethods.FLASHW_TIMERNOFG,
                    uCount = uint.MaxValue,
                    dwTimeout = 0
                };
                NativeMethods.FlashWindowEx(ref lampeggio);
            }
        }

        /// <summary>
        /// Fa lampeggiare il pulsante dell'applicazione nella barra delle applicazioni finché l'utente non la
        /// porta in primo piano (<c>FLASHW_TRAY | FLASHW_TIMERNOFG</c>): il segnale nativo di Windows per
        /// "qui c'è qualcosa di nuovo". Non fa nulla se la finestra è già in primo piano, o se è nascosta
        /// nell'area di notifica — lì non c'è alcun pulsante da far lampeggiare, e a segnalare basta la
        /// notifica di sistema (§6.1-quadragies-novies di PROJECT_MEMORY.md).
        /// </summary>
        public void SegnalaInBarra()
        {
            if (_chiusa || !IsVisible || IsActive) return;

            var lampeggio = new NativeMethods.FLASHWINFO
            {
                cbSize = (uint)Marshal.SizeOf<NativeMethods.FLASHWINFO>(),
                hwnd = new WindowInteropHelper(this).Handle,
                dwFlags = NativeMethods.FLASHW_TRAY | NativeMethods.FLASHW_TIMERNOFG,
                uCount = uint.MaxValue,
                dwTimeout = 0
            };
            NativeMethods.FlashWindowEx(ref lampeggio);
        }

        /// <summary>
        /// Apre la scheda VERIFICHE (la stessa istanza di sempre, dalla cache) e la restituisce, così il
        /// chiamante può chiederle di scorrere fino alle variazioni. Non porta in primo piano la finestra:
        /// per quello c'è <see cref="MostraInPrimoPiano"/>.
        /// </summary>
        public VerificheView ApriVerifiche()
        {
            RbVerifiche.IsChecked = true;
            return Mostra<VerificheView>(SezioniShell.Verifiche, "Verifiche");
        }

        /// <summary>
        /// Chiusura vera (uscita dall'applicazione): rilascia le risorse delle viste in cache che ne possiedono —
        /// oggi le sottoscrizioni al bus e la connessione SQLite tenuta aperta da DATABASE, dentro SVILUPPO. Le
        /// viste vivono per tutta la sessione (§5.8), quindi questo è l'unico punto in cui farlo.
        /// </summary>
        protected override void OnClosed(EventArgs e)
        {
            _chiusa = true;
            _hwndSource?.RemoveHook(IntercettaChiusuraUtente);
            _hwndSource = null;

            _viste.Dispose();
            _shell.Cantiere.AttivoCambiato -= Cantiere_AttivoCambiato;
            _panoramicaFiorenza.Dispose();
            _panoramica.Richiesta -= Panoramica_Richiesta;
            _panoramica.Dispose();
            _shell.Dispose();

            base.OnClosed(e);
        }

        /// <summary>
        /// Mostra una vista di primo livello, riutilizzando l'istanza in cache (§2.3, §5.8: ogni vista viene
        /// costruita una sola volta e conserva il proprio stato), e aggiorna titolo e avvisi della cornice.
        /// Chi la chiama ha già selezionato la voce giusta della barra laterale. Se la vista è già quella mostrata
        /// non fa nulla: un clic del mouse arriva due volte, come Checked e come Click (vedi <see cref="Voce_Checked"/>).
        /// </summary>
        private T Mostra<T>(string sezione, string titolo, string percorso = "") where T : UserControl, new()
        {
            T view = _viste.Ottieni<T>();
            if (ReferenceEquals(MainContentControl.Content, view)) return view;
            MainContentControl.Content = view;
            _shell.ImpostaSezione(sezione, titolo, percorso);
            SincronizzaSottovoci(); // lasciando Interventi, le sue sottovoci si spengono
            return view;
        }

        /// <summary>
        /// La pagina Interventi; con <paramref name="scheda"/>, su quella scheda del dettaglio (le sottovoci File e PDF,
        /// Email, Report Excel della barra laterale). Senza, resta la scheda di prima.
        /// </summary>
        private void ApriInterventi(SchedaIntervento? scheda = null)
        {
            RbInterventi.IsChecked = true;
            if (scheda is { } s) _shell.Home.SchedaAttiva = s;
            Mostra<HomeView>(SezioniShell.Interventi, "Interventi");
            SincronizzaSottovoci();
        }

        /// <summary>Vero mentre <see cref="SincronizzaSottovoci"/> spunta le sottovoci: il loro Checked non deve navigare.</summary>
        private bool _sincronizzando;

        /// <summary>
        /// Le sottovoci di Interventi (gruppo a sé) sono accese solo sulla pagina Interventi, quella della scheda aperta:
        /// come nel mockup, la voce Interventi e la sottovoce restano evidenziate insieme. "Archivio e rete" non ha
        /// sottovoce.
        /// </summary>
        private void SincronizzaSottovoci()
        {
            bool suInterventi = MainContentControl.Content is HomeView;
            var scheda = _shell.Home.SchedaAttiva;
            _sincronizzando = true;
            try
            {
                RbPdf.IsChecked = suInterventi && scheda == SchedaIntervento.File;
                RbEmail.IsChecked = suInterventi && scheda == SchedaIntervento.Email;
                RbExcel.IsChecked = suInterventi && scheda == SchedaIntervento.Report;
            }
            finally
            {
                _sincronizzando = false;
            }
        }

        /// <summary>
        /// La pagina d'apertura. Il contesto si imposta prima di mostrarla: la vista dice al ViewModel quando è a video,
        /// e il ViewModel lavora solo allora.
        /// </summary>
        private void ApriPanoramica()
        {
            RbPanoramica.IsChecked = true;
            _viste.Ottieni<PanoramicaView>().DataContext ??= _panoramica;
            Mostra<PanoramicaView>(SezioniShell.Panoramica, "Panoramica");
        }

        /// <summary>La pagina d'apertura di IMC Fiorenza: turni e cantiere in allestimento.</summary>
        private void ApriPanoramicaFiorenza()
        {
            RbPanoramicaFiorenza.IsChecked = true;
            _viste.Ottieni<PanoramicaFiorenzaView>().DataContext ??= _panoramicaFiorenza;
            Mostra<PanoramicaFiorenzaView>(SezioniShell.PanoramicaFiorenza, "Panoramica");
        }

        /// <summary>La pagina d'apertura del cantiere attivo.</summary>
        private void ApriPaginaIniziale()
        {
            if (SezioniShell.Iniziale(_shell.Cantiere.Id) == SezioniShell.PanoramicaFiorenza) ApriPanoramicaFiorenza();
            else ApriPanoramica();
        }

        /// <summary>
        /// Il cantiere attivo è cambiato (ComboBox, ricerca rapida, clic su una notifica dell'altro cantiere): le sezioni della
        /// barra laterale, il sottotitolo e la barra di stato seguono da sole. Qui: Sviluppo mostra i destinatari del nuovo
        /// cantiere, la ricerca aperta (con le voci del vecchio) si chiude, e una pagina che nel nuovo cantiere non esiste
        /// lascia il posto alla sua pagina d'apertura. Impostazioni e Sviluppo restano a video.
        /// </summary>
        private void Cantiere_AttivoCambiato(object? sender, EventArgs e)
        {
            SiteId cantiere = _shell.Cantiere.Id;
            if (_ricerca.Aperta) ChiudiRicerca();
            if (MainContentControl.Content is SviluppoView sviluppo) sviluppo.ImpostaCantiere(cantiere);
            if (!SezioniShell.DisponibileIn(_shell.SezioneCorrente, cantiere)) ApriPaginaIniziale();
        }

        /// <summary>La voce del cantiere nella barra di stato apre la scelta del cantiere, in alto a sinistra.</summary>
        private void CantiereStato_Click(object sender, RoutedEventArgs e)
        {
            if (!CmbCantiere.IsEnabled) return;
            CmbCantiere.Focus();
            CmbCantiere.IsDropDownOpen = true;
        }

        /// <summary>Un pulsante della Panoramica: la stessa pagina che si aprirebbe dalla barra laterale.</summary>
        private void Panoramica_Richiesta(object? sender, RichiestaPanoramica richiesta)
        {
            switch (richiesta.Azione)
            {
                case AzionePanoramica.Interventi:
                    ApriInterventi();
                    break;
                case AzionePanoramica.ApriIntervento:
                    if (richiesta.Argomento is { } percorso) ApriIntervento(percorso);
                    else ApriInterventi();
                    break;
                case AzionePanoramica.NuovoIntervento:
                    ApriNuovoIntervento();
                    break;
                case AzionePanoramica.Verifiche:
                    ApriVerifiche();
                    break;
                case AzionePanoramica.PassaggioConsegne:
                    Nav_PassaggioConsegne(this, new RoutedEventArgs());
                    break;
                case AzionePanoramica.Impostazioni:
                    ApriImpostazioni();
                    break;
                case AzionePanoramica.Profilo:
                    _shell.ApriProfiloCommand.Execute(null);
                    break;
            }
        }

        /// <summary>
        /// "Nuovo intervento" (pulsante in cima alla barra laterale, Ctrl+N): il vecchio modulo CARTELLE. Non è
        /// una voce del gruppo, quindi nessuna voce resta evidenziata.
        /// </summary>
        private void ApriNuovoIntervento()
        {
            if (!_shell.Cantiere.EMilano) return;
            foreach (var voce in new[] { RbPanoramica, RbPanoramicaFiorenza, RbInterventi, RbPdf, RbEmail, RbExcel, RbVerifiche, RbConsegne, RbImpostazioni, RbSviluppo })
                voce.IsChecked = false;
            Mostra<CartelleView>(SezioniShell.NuovoIntervento, "Nuovo intervento", "Interventi");
        }

        /// <summary>
        /// IMPOSTAZIONI lavora sugli stessi oggetti della cornice (profilo, stato della rete) e della HOME
        /// (cartella LOG &amp; DUMP, verifica percorsi, reset): il contesto è <see cref="ShellViewModel"/>.
        /// </summary>
        private void ApriImpostazioni()
        {
            RbImpostazioni.IsChecked = true;
            var vista = Mostra<ImpostazioniView>(SezioniShell.Impostazioni, "Impostazioni");
            vista.DataContext ??= _shell;
        }

        /// <summary>
        /// SVILUPPO (§6.1-septuagies-quater): una pagina come le altre, bloccata finché non si scrive la password. Il
        /// contesto è lo stato di sblocco della cornice, lo stesso che colora il lucchetto della barra laterale.
        /// </summary>
        private void ApriSviluppo()
        {
            RbSviluppo.IsChecked = true;
            var vista = _viste.Ottieni<SviluppoView>();
            vista.DataContext ??= _shell.Sviluppo;
            vista.ImpostaCantiere(_shell.Cantiere.Id);
            Mostra<SviluppoView>(SezioniShell.Sviluppo, "Sviluppo");
        }

        // Click: cliccare la voce già attiva deve funzionare lo stesso — per esempio EMAIL, per tornare alla
        // griglia dei treni da una sotto-vista aperta da TrainViewHelper fuori dalla cache (lì Checked non arriva).
        private void Nav_Panoramica(object sender, RoutedEventArgs e) => ApriPanoramica();
        private void Nav_PanoramicaFiorenza(object sender, RoutedEventArgs e) => ApriPanoramicaFiorenza();
        private void Nav_NuovoIntervento(object sender, RoutedEventArgs e) => ApriNuovoIntervento();
        private void Nav_Interventi(object sender, RoutedEventArgs e) => ApriInterventi();
        private void Nav_Pdf(object sender, RoutedEventArgs e) => ApriInterventi(SchedaIntervento.File);
        private void Nav_Email(object sender, RoutedEventArgs e) => ApriInterventi(SchedaIntervento.Email);
        private void Nav_Excel(object sender, RoutedEventArgs e) => ApriInterventi(SchedaIntervento.Report);
        private void Nav_Verifiche(object sender, RoutedEventArgs e) => ApriVerifiche();
        private void Nav_PassaggioConsegne(object sender, RoutedEventArgs e) { RbConsegne.IsChecked = true; Mostra<PassaggioConsegneView>(SezioniShell.PassaggioConsegne, "Passaggio consegne"); }
        private void Nav_Impostazioni(object sender, RoutedEventArgs e) => ApriImpostazioni();
        private void Nav_Sviluppo(object sender, RoutedEventArgs e) => ApriSviluppo();

        /// <summary>
        /// Checked: una voce selezionata senza clic — dagli strumenti di accessibilità (UI Automation) — apre la
        /// stessa pagina del clic, invece di restare evidenziata sopra la pagina di prima. Con il mouse arrivano sia
        /// Checked sia Click: il secondo trova la vista già mostrata e <see cref="Mostra{T}"/> non fa nulla.
        /// </summary>
        private void Voce_Checked(object sender, RoutedEventArgs e)
        {
            if (_shell is null || _sincronizzando) return; // durante InitializeComponent la cornice non è ancora pronta

            if (sender == RbPanoramica) ApriPanoramica();
            else if (sender == RbPanoramicaFiorenza) ApriPanoramicaFiorenza();
            else if (sender == RbInterventi) ApriInterventi();
            else if (sender == RbPdf) ApriInterventi(SchedaIntervento.File);
            else if (sender == RbEmail) ApriInterventi(SchedaIntervento.Email);
            else if (sender == RbExcel) ApriInterventi(SchedaIntervento.Report);
            else if (sender == RbVerifiche) ApriVerifiche();
            else if (sender == RbConsegne) Nav_PassaggioConsegne(sender, e);
            else if (sender == RbImpostazioni) ApriImpostazioni();
            else if (sender == RbSviluppo) ApriSviluppo();
        }

        // ------------------------------------------------------------------
        // Ricerca rapida (Ctrl+K) e centro notifiche (§6.1-septuagies-quater di PROJECT_MEMORY.md)
        // ------------------------------------------------------------------

        /// <summary>L'elemento che aveva il focus prima della ricerca: lo riprende quando la ricerca si chiude senza scegliere.</summary>
        private IInputElement? _focusPrimaDellaRicerca;

        private void ApriRicerca()
        {
            if (_ricerca.Aperta) { TxtRicerca.SelectAll(); return; }
            _shell.NotificheAperte = false;
            _focusPrimaDellaRicerca = Keyboard.FocusedElement;
            _ricerca.Apri();
            Dispatcher.BeginInvoke(() => TxtRicerca.Focus(), System.Windows.Threading.DispatcherPriority.Input);
        }

        private void ChiudiRicerca()
        {
            _ricerca.Chiudi();
            if (_focusPrimaDellaRicerca is UIElement { IsVisible: true } elemento) elemento.Focus();
            _focusPrimaDellaRicerca = null;
        }

        private void Ricerca_Click(object sender, RoutedEventArgs e) => ApriRicerca();

        private void SfondoRicerca_MouseDown(object sender, MouseButtonEventArgs e) => ChiudiRicerca();

        private void SfondoNotifiche_MouseDown(object sender, MouseButtonEventArgs e) => _shell.NotificheAperte = false;

        /// <summary>Frecce, Invio ed Esc nel campo della ricerca: si sceglie senza lasciare la tastiera.</summary>
        private void TxtRicerca_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            switch (e.Key)
            {
                case Key.Down:
                    _ricerca.Sposta(1);
                    break;
                case Key.Up:
                    _ricerca.Sposta(-1);
                    break;
                case Key.Enter:
                    EseguiDallaRicerca(() => _ricerca.EseguiSelezionata());
                    break;
                case Key.Escape:
                    ChiudiRicerca();
                    break;
                default:
                    return;
            }
            e.Handled = true;
            if (ListaRicerca.SelectedItem is { } scelta) ListaRicerca.ScrollIntoView(scelta);
        }

        private void VoceRicerca_MouseEnter(object sender, MouseEventArgs e)
        {
            if (sender is ListBoxItem riga) riga.IsSelected = true;
        }

        private void VoceRicerca_Click(object sender, MouseButtonEventArgs e)
        {
            if (sender is ListBoxItem { DataContext: VoceRicerca voce })
            {
                e.Handled = true;
                EseguiDallaRicerca(() => _ricerca.Esegui(voce));
            }
        }

        /// <summary>La ricerca si chiude subito; l'azione parte dopo, quando la finestra si è già ridisegnata senza.</summary>
        private void EseguiDallaRicerca(Action esegui)
        {
            _focusPrimaDellaRicerca = null;
            Dispatcher.BeginInvoke(esegui, System.Windows.Threading.DispatcherPriority.Input);
        }

        /// <summary>Esc chiude la ricerca o il pannello delle notifiche, da qualunque punto della finestra.</summary>
        private void Finestra_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Escape) return;
            if (_ricerca.Aperta)
            {
                ChiudiRicerca();
                e.Handled = true;
            }
            else if (_shell.NotificheAperte)
            {
                _shell.NotificheAperte = false;
                e.Handled = true;
            }
        }

        /// <summary>
        /// Le voci della ricerca rapida, lette a ogni apertura, solo del cantiere attivo (DESIGN_CANTIERI.md §7.1). Per IMC AV
        /// Milano: le pagine, le azioni di tutti i giorni, gli interventi aperti e, per ognuno, le scorciatoie verso ciò che
        /// gli manca (Chiusura Ticket per le flotte che hanno la mail, PDF da rinominare). Una scorciatoia apre l'intervento
        /// sulla scheda giusta: rinominare resta un clic dell'utente, dopo aver visto i nuovi nomi. Per IMC Fiorenza: le sue
        /// pagine. In tutti e due, il passaggio all'altro cantiere.
        /// </summary>
        private IEnumerable<VoceRicerca> VociRicerca()
        {
            // In maiuscolo come le intestazioni della barra laterale: WPF non ha un text-transform.
            const string VaiA = "VAI A", Azioni = "AZIONI", Interventi = "INTERVENTI", Rapide = "AZIONI RAPIDE", Cantiere = "CANTIERE";

            if (_shell.Cantiere.EFiorenza)
            {
                yield return new VoceRicerca(VaiA, "Panoramica", "\uE80F", ApriPanoramicaFiorenza);
                yield return new VoceRicerca(VaiA, "Impostazioni", "\uE713", ApriImpostazioni);
                yield return new VoceRicerca(VaiA, "Sviluppo (protetto)", "\uE72E", ApriSviluppo);
                foreach (var voce in VociCambioCantiere(Cantiere)) yield return voce;
                yield break;
            }

            var home = _shell.Home;

            yield return new VoceRicerca(VaiA, "Panoramica", "\uE80F", ApriPanoramica);
            yield return new VoceRicerca(VaiA, "Interventi", "\uE8B7", () => ApriInterventi());
            yield return new VoceRicerca(VaiA, "Verifiche", "\uE9D5", () => ApriVerifiche());
            yield return new VoceRicerca(VaiA, "Passaggio consegne", "\uE8AB", () => Nav_PassaggioConsegne(this, new RoutedEventArgs()));
            yield return new VoceRicerca(VaiA, "Impostazioni", "\uE713", ApriImpostazioni);
            yield return new VoceRicerca(VaiA, "Sviluppo (protetto)", "\uE72E", ApriSviluppo);

            yield return new VoceRicerca(Azioni, "Nuovo intervento – crea cartelle LOG e DUMP", "\uE8F4", ApriNuovoIntervento, Scorciatoia: "Ctrl N");
            yield return new VoceRicerca(Azioni, "Verifica percorsi Hitachi", "\uE83D", () => Esegui(home.VerificaPercorsiCommand));
            yield return new VoceRicerca(Azioni, "Impostazioni connessione di rete", "\uE968", () => Esegui(home.ImpostazioniReteCommand));
            yield return new VoceRicerca(Azioni, "Annulla ultima rinomina", "\uE7A7", () => Esegui(home.AnnullaRinominaCommand));

            foreach (var voce in VociCambioCantiere(Cantiere)) yield return voce;

            var aperti = home.PendingItems.ToList();
            foreach (var voce in aperti)
            {
                string percorso = voce.Percorso;
                yield return new VoceRicerca(Interventi, voce.TipoTreno, "\uE8B7", () => ApriIntervento(percorso), voce.Riassunto);
            }

            foreach (var voce in aperti)
            {
                string percorso = voce.Percorso;
                if (Modules.Email.FlotteEmail.DaCartella(voce.TipoTreno) is not null)
                {
                    yield return new VoceRicerca(Rapide, $"Chiusura Ticket · {voce.TipoTreno}", "\uE715", () =>
                    {
                        if (ApriIntervento(percorso, SchedaIntervento.Email)) Esegui(home.Dettaglio.ChiusuraTicketCommand);
                    });
                }
                if (voce.Passi.Any(p => p.Scheda == SchedaIntervento.File && !p.Fatto && p.Dettaglio.EndsWith("da rinominare", StringComparison.Ordinal)))
                {
                    yield return new VoceRicerca(Rapide, $"PDF da rinominare · {voce.TipoTreno}", "\uE8AC", () => ApriIntervento(percorso, SchedaIntervento.File));
                }
            }
        }

        /// <summary>«Passa a …» per ogni altro cantiere: lo stesso cambio della ComboBox.</summary>
        private IEnumerable<VoceRicerca> VociCambioCantiere(string gruppo)
        {
            foreach (var cantiere in _shell.Cantiere.Cantieri)
            {
                if (cantiere.Id == _shell.Cantiere.Id) continue;
                SiteId id = cantiere.Id;
                yield return new VoceRicerca(gruppo, $"Passa a {cantiere.Etichetta}", "\uE707", () => _ = _shell.Cantiere.CambiaAsync(id));
            }
        }

        private static void Esegui(ICommand comando)
        {
            if (comando.CanExecute(null)) comando.Execute(null);
        }

        /// <summary>Un intervento, dalla Panoramica, dalla ricerca o da una notifica. Falso se la cartella non c'è più.</summary>
        private bool ApriIntervento(string percorso, SchedaIntervento? scheda = null)
        {
            ApriInterventi(scheda);
            return _shell.Home.ApriIntervento(percorso, scheda);
        }

        /// <summary>
        /// Il punto del programma di una notifica, dal centro notifiche o dall'avviso di Windows (tramite <c>App</c>):
        /// VERIFICHE con lo scorrimento fino alle variazioni, VERIFICHE e basta per i treni entrati e il tabulato, la pagina
        /// (e l'intervento) di una <see cref="DestinazioneNotifica"/>. Senza contesto non apre nulla. Non porta in primo
        /// piano la finestra: per quello c'è <see cref="MostraInPrimoPiano"/>.
        /// </summary>
        public void ApriDaNotifica(object? contesto)
        {
            _shell.NotificheAperte = false;
            switch (contesto)
            {
                case VerificheVariazioni:
                    ApriVerifiche().MostraVariazioni();
                    break;
                case TreniConVerificheEntrati or VerificaRealtimeOutlookConclusa:
                    ApriVerifiche();
                    break;
                case DestinazioneNotifica { Sezione: SezioniShell.Interventi } destinazione:
                    if (destinazione.Percorso is { } percorso) ApriIntervento(percorso);
                    else ApriInterventi();
                    break;
                case DestinazioneNotifica { Sezione: SezioniShell.Impostazioni }:
                    ApriImpostazioni();
                    break;
            }
        }

        /// <summary>
        /// Il clic su una notifica, dal centro notifiche o dall'avviso di Windows (tramite <c>App</c>). Una notifica di un altro
        /// cantiere porta prima su quel cantiere (DESIGN_CANTIERI.md §7.9), poi apre il suo punto del programma; se il cambio è
        /// rifiutato (operazione in corso), l'utente ne legge il motivo e la pagina resta quella di prima. Non lancia.
        /// </summary>
        public async Task ApriDaNotificaAsync(Notifica notifica)
        {
            try
            {
                _shell.NotificheAperte = false;
                if (notifica.Cantiere is { } cantiere && cantiere != _shell.Cantiere.Id &&
                    !await _shell.Cantiere.CambiaAsync(cantiere))
                {
                    return;
                }

                ApriDaNotifica(notifica.Contesto);
            }
            catch (Exception ex)
            {
                CrashReporter.RegistraAnomalia("Apertura di una notifica non riuscita", ex);
            }
        }

        private void Notifica_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not FrameworkElement { DataContext: Notifica notifica }) return;
            _shell.Notifiche.SegnaLetta(notifica);
            _ = ApriDaNotificaAsync(notifica);
        }

        /// <summary>Il pannello del profilo si apre con il cursore già nel campo Nome.</summary>
        private void PopupProfilo_Opened(object? sender, EventArgs e)
        {
            Dispatcher.BeginInvoke(() =>
            {
                TxtProfiloNome.Focus();
                TxtProfiloNome.SelectAll();
            }, System.Windows.Threading.DispatcherPriority.Input);
        }

        /// <summary>Invio salva, Esc annulla: il profilo si imposta senza toccare il mouse.</summary>
        private void CampoProfilo_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                _shell.SalvaProfiloCommand.Execute(null);
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                _shell.AnnullaProfiloCommand.Execute(null);
                e.Handled = true;
            }
        }
    }
}
