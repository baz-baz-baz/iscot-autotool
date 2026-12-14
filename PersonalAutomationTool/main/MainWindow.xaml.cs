using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;

using PersonalAutomationTool.Core;
using PersonalAutomationTool.Core.Eventi;
using PersonalAutomationTool.Modules.Home;
using PersonalAutomationTool.Modules.Cartelle;
using PersonalAutomationTool.Modules.Pdf;
using PersonalAutomationTool.Modules.Email;
using PersonalAutomationTool.Modules.Excel;
using PersonalAutomationTool.Modules.Verifiche;
using PersonalAutomationTool.Modules.Impostazioni;
using PersonalAutomationTool.Modules.PassaggioConsegne;
using PersonalAutomationTool.Modules.Sviluppo;
using PersonalAutomationTool.Modules.Panoramica;

namespace PersonalAutomationTool
{
    /// <summary>
    /// Interaction logic for MainWindow.xaml
    /// </summary>
    public partial class MainWindow : Window
    {
        private readonly CacheViste _viste = new();

        /// <summary>
        /// Viste di SVILUPPO (DESTINATARI MAIL, DATABASE): vivono quanto l'applicazione, non quanto la finestra
        /// che le mostra — vedi <see cref="SviluppoWindow"/>.
        /// </summary>
        private readonly CacheViste _visteSviluppo = new();

        private readonly ModuloSviluppo _sviluppo;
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

            _sviluppo = new ModuloSviluppo(
                autentica: () => new PasswordSviluppoDialog { Owner = this }.ShowDialog() == true,
                creaFinestra: () => new SviluppoWindow(_visteSviluppo));

            // La cornice (barra laterale, intestazione, barra di stato) mostra dati della HOME — orologio,
            // cartelle in sospeso, cartella LOG & DUMP — quindi parte dalla stessa istanza della vista in cache.
            var home = _viste.Ottieni<HomeView>();
            _shell = new ShellViewModel((HomeViewModel)home.DataContext);
            DataContext = _shell;

            // La pagina d'apertura legge ciò che cornice, HOME e VERIFICHE sanno già; i suoi pulsanti navigano da qui.
            _panoramica = PanoramicaViewModel.Crea(_shell);
            _panoramica.Richiesta += Panoramica_Richiesta;

            // All'avvio: la Panoramica (redesign UI, §6.1-sexagies-septies).
            ApriPanoramica();

            // Ctrl+N da qualunque schermata: l'azione più frequente della giornata.
            InputBindings.Add(new KeyBinding(new RelayCommand(_ => ApriNuovoIntervento()), Key.N, ModifierKeys.Control));

            // Al ritorno da un dialog (impostazioni di rete) o da un altro programma: lo stato della rete non ha
            // un watcher, si rilegge qui (un File.Exists nella cartella dati locale).
            Activated += (_, _) => _shell.AggiornaStatoRete();

            IsVisibleChanged += (_, _) => AnnunciaVisibilita();
            StateChanged += (_, _) => AnnunciaVisibilita();
        }

        private readonly ShellViewModel _shell;
        private readonly PanoramicaViewModel _panoramica;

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
        /// Chiusura vera (uscita dall'applicazione): chiude la finestra SVILUPPO, se aperta, e rilascia le
        /// risorse delle viste in cache che ne possiedono — oggi le sottoscrizioni al bus e la connessione
        /// SQLite tenuta aperta da DATABASE. Le viste vivono per tutta la sessione (§5.8), quindi questo è
        /// l'unico punto in cui farlo. Prima la finestra, poi le viste che sta mostrando.
        /// </summary>
        protected override void OnClosed(EventArgs e)
        {
            _chiusa = true;
            _hwndSource?.RemoveHook(IntercettaChiusuraUtente);
            _hwndSource = null;

            _sviluppo.Dispose();
            _visteSviluppo.Dispose();
            _viste.Dispose();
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
            return view;
        }

        private void ApriInterventi()
        {
            RbInterventi.IsChecked = true;
            Mostra<HomeView>(SezioniShell.Interventi, "Interventi in corso");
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

        /// <summary>Un pulsante della Panoramica: la stessa pagina che si aprirebbe dalla barra laterale.</summary>
        private void Panoramica_Richiesta(object? sender, RichiestaPanoramica richiesta)
        {
            switch (richiesta.Azione)
            {
                case AzionePanoramica.Interventi:
                    ApriInterventi();
                    break;
                case AzionePanoramica.ApriIntervento:
                    ApriInterventi();
                    var home = _shell.Home;
                    var riga = home.PendingItems.FirstOrDefault(p => string.Equals(p.Percorso, richiesta.Argomento, StringComparison.OrdinalIgnoreCase));
                    if (riga is not null) home.SelectedItem = riga;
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
            foreach (var voce in new[] { RbPanoramica, RbInterventi, RbPdf, RbEmail, RbExcel, RbVerifiche, RbConsegne, RbImpostazioni })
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

        // Click: cliccare la voce già attiva deve funzionare lo stesso — per esempio EMAIL, per tornare alla
        // griglia dei treni da una sotto-vista aperta da TrainViewHelper fuori dalla cache (lì Checked non arriva).
        private void Nav_Panoramica(object sender, RoutedEventArgs e) => ApriPanoramica();
        private void Nav_NuovoIntervento(object sender, RoutedEventArgs e) => ApriNuovoIntervento();
        private void Nav_Interventi(object sender, RoutedEventArgs e) => ApriInterventi();
        private void Nav_Pdf(object sender, RoutedEventArgs e) { RbPdf.IsChecked = true; Mostra<PdfView>(SezioniShell.FilePdf, "File e PDF", "Interventi"); }
        private void Nav_Email(object sender, RoutedEventArgs e) { RbEmail.IsChecked = true; Mostra<EmailView>(SezioniShell.Email, "Email", "Interventi"); }
        private void Nav_Excel(object sender, RoutedEventArgs e) { RbExcel.IsChecked = true; Mostra<ExcelView>(SezioniShell.ReportExcel, "Report Excel", "Interventi"); }
        private void Nav_Verifiche(object sender, RoutedEventArgs e) => ApriVerifiche();
        private void Nav_PassaggioConsegne(object sender, RoutedEventArgs e) { RbConsegne.IsChecked = true; Mostra<PassaggioConsegneView>(SezioniShell.PassaggioConsegne, "Passaggio consegne"); }
        private void Nav_Impostazioni(object sender, RoutedEventArgs e) => ApriImpostazioni();

        /// <summary>
        /// Checked: una voce selezionata senza clic — dagli strumenti di accessibilità (UI Automation) — apre la
        /// stessa pagina del clic, invece di restare evidenziata sopra la pagina di prima. Con il mouse arrivano sia
        /// Checked sia Click: il secondo trova la vista già mostrata e <see cref="Mostra{T}"/> non fa nulla.
        /// </summary>
        private void Voce_Checked(object sender, RoutedEventArgs e)
        {
            if (_shell is null) return; // durante InitializeComponent la cornice non è ancora pronta

            if (sender == RbPanoramica) ApriPanoramica();
            else if (sender == RbInterventi) ApriInterventi();
            else if (sender == RbPdf) Nav_Pdf(sender, e);
            else if (sender == RbEmail) Nav_Email(sender, e);
            else if (sender == RbExcel) Nav_Excel(sender, e);
            else if (sender == RbVerifiche) ApriVerifiche();
            else if (sender == RbConsegne) Nav_PassaggioConsegne(sender, e);
            else if (sender == RbImpostazioni) ApriImpostazioni();
        }

        /// <summary>Password, poi finestra dedicata (o quella già aperta, in primo piano): <see cref="ModuloSviluppo"/>.</summary>
        private void Apri_Sviluppo(object sender, RoutedEventArgs e) => _sviluppo.Apri();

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
