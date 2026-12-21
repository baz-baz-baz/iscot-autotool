using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using PersonalAutomationTool.Shell.Infrastruttura;
using PersonalAutomationTool.Shell.Notifiche;
using PersonalAutomationTool.Shell.Preferenze;
using PersonalAutomationTool.Shell.Siti;

namespace PersonalAutomationTool.Shell.Finestra
{
    /// <summary>
    /// La finestra principale (AUDIT_SITI.md §7.1): una cornice neutrale — barra laterale, intestazione, barra di stato,
    /// centro notifiche, ricerca rapida — riempita dal sito attivo. Le voci della barra laterale, le pagine e le voci di
    /// stato le dà il modulo del sito (<see cref="ISiteModule"/>); a ogni cambio di sito la finestra butta via le pagine del
    /// sito lasciato e apre la pagina iniziale del nuovo. Non conosce nessun sito in particolare.
    /// </summary>
    public partial class MainWindow : Window, ICorniceSito
    {
        private readonly ShellViewModel _shell;
        private readonly RicercaRapida _ricerca;
        private readonly List<KeyBinding> _scorciatoieSito = [];

        private HwndSource? _hwndSource;
        private ImpostazioniView? _impostazioni;
        private bool _chiusa;
        private bool _navigando;
        private bool? _ultimaVisibilitaAnnunciata;
        private volatile bool _inVista;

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

        /// <summary>Una notifica entrata nel centro notifiche che va mostrata anche come avviso di Windows (da <c>App</c>).</summary>
        public event EventHandler<Notifica>? NotificaAggiunta;

        /// <param name="siti">I siti registrati dall'eseguibile, nell'ordine della ComboBox.</param>
        /// <param name="preferenze">Dove si legge e si ricorda l'ultimo sito scelto.</param>
        /// <param name="versione">La versione dell'eseguibile, in basso a destra.</param>
        public MainWindow(IReadOnlyList<RegistrazioneSito> siti, GlobalPrefsStore preferenze, string versione)
            : this(siti, preferenze, gestore => new ShellViewModel(gestore, versione))
        {
        }

        /// <param name="creaCornice">Crea il ViewModel della cornice sul gestore dei siti; nei test con notifiche, tema e ora finti.</param>
        internal MainWindow(IReadOnlyList<RegistrazioneSito> siti, GlobalPrefsStore preferenze, Func<GestoreSiti, ShellViewModel> creaCornice)
        {
            ArgumentNullException.ThrowIfNull(creaCornice);
            InitializeComponent();

            var gestore = new GestoreSiti(siti, preferenze, sito => new HostDiSito(sito, this));
            _shell = creaCornice(gestore);
            DataContext = _shell;
            _shell.Siti.SitoCambiato += Siti_SitoCambiato;
            _shell.Sito.PropertyChanged += Sito_PropertyChanged;

            // Ricerca rapida (Ctrl+K o la barra "Cerca" dell'intestazione): le voci si leggono a ogni apertura.
            _ricerca = new RicercaRapida(VociRicerca);
            StratoRicerca.DataContext = _ricerca;
            InputBindings.Add(new KeyBinding(new RelayCommand(_ => ApriRicerca()), Key.K, ModifierKeys.Control));
            PreviewKeyDown += Finestra_PreviewKeyDown;

            IsVisibleChanged += (_, _) => AnnunciaVisibilita();
            StateChanged += (_, _) => AnnunciaVisibilita();
        }

        /// <summary>Il ViewModel della cornice: sito attivo, titolo, profilo, notifiche.</summary>
        public ShellViewModel Shell => _shell;

        /// <summary>
        /// Attiva il sito scelto (l'ultimo, o il primo registrato) e ne apre la pagina iniziale. Una volta sola, dopo la
        /// creazione della finestra.
        /// </summary>
        public Task AvviaSitoAsync() => _shell.Siti.AvviaAsync();

        // ------------------------------------------------------------------
        // Visibilità, chiusura con la X, primo piano
        // ------------------------------------------------------------------

        /// <summary>
        /// Vero se l'utente può vedere la finestra: visibile e non ridotta a icona. Nascosta nell'area di
        /// notifica o ridotta a icona, nulla di ciò che è solo visivo (orologio, animazioni) deve lavorare
        /// (§6.1-quinquagies di PROJECT_MEMORY.md).
        /// </summary>
        public bool InVista => IsVisible && WindowState != WindowState.Minimized;

        bool ICorniceSito.InVistaDaQualunqueThread => _inVista;

        /// <summary>
        /// A ogni passaggio fra "in vista" e "non in vista" (una volta sola per passaggio: <c>IsVisibleChanged</c> e
        /// <c>StateChanged</c> arrivano spesso in coppia) lo dice all'orologio della cornice e al sito attivo.
        /// </summary>
        private void AnnunciaVisibilita()
        {
            bool inVista = InVista;
            if (_ultimaVisibilitaAnnunciata == inVista) return;

            _ultimaVisibilitaAnnunciata = inVista;
            _inVista = inVista;
            _shell.Orologio.ImpostaInVista(inVista);
            try
            {
                _shell.Modulo?.VisibilitaCambiata(inVista);
            }
            catch (Exception ex)
            {
                CrashReporter.RegistraAnomalia($"Siti: visibilità non comunicata a {_shell.Sito.Attivo.Nome}", ex);
            }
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
        /// Nasconde la finestra, togliendola anche dalla barra delle applicazioni. Nulla viene fermato: i servizi del sito
        /// attivo e le sue pagine restano esattamente come sono, e la finestra torna identica con
        /// <see cref="MostraInPrimoPiano"/>.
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
        /// Chiusura vera (uscita dall'applicazione): la cornice smette di seguire il sito. Il sito attivo lo ferma
        /// <c>App</c>, con <see cref="GestoreSiti.FermaAsync"/>.
        /// </summary>
        protected override void OnClosed(EventArgs e)
        {
            _chiusa = true;
            _hwndSource?.RemoveHook(IntercettaChiusuraUtente);
            _hwndSource = null;

            _shell.Siti.SitoCambiato -= Siti_SitoCambiato;
            _shell.Sito.PropertyChanged -= Sito_PropertyChanged;
            _shell.Dispose();

            base.OnClosed(e);
        }

        // ------------------------------------------------------------------
        // Sito attivo e pagine
        // ------------------------------------------------------------------

        /// <summary>
        /// Mentre un sito si ferma, la sua pagina resta a video ma non risponde più: i suoi oggetti stanno per essere
        /// smaltiti. Se il cambio viene rifiutato (operazione in corso, modifiche da tenere) torna subito utilizzabile.
        /// </summary>
        private void Sito_PropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName is nameof(SelettoreSito.CambioInCorso) or null or "")
                MainContentControl.IsEnabled = !_shell.Sito.CambioInCorso;
        }

        /// <summary>
        /// Il sito attivo è cambiato (o è appena partito): nessuna pagina del sito lasciato resta a video né in memoria della
        /// cornice, la ricerca aperta (con le voci del vecchio) si chiude, le scorciatoie da tastiera diventano quelle del
        /// nuovo, e si apre la sua pagina iniziale. Barra laterale, intestazione e barra di stato seguono da sole.
        /// </summary>
        private void Siti_SitoCambiato(object? sender, EventArgs e)
        {
            if (_ricerca.Aperta) ChiudiRicerca();
            MainContentControl.Content = null;
            if (_impostazioni is not null) _impostazioni.SezioneSito.Content = null;
            RbImpostazioni.IsChecked = false;
            RbSviluppo.IsChecked = false;
            _shell.AzzeraPagina();
            RicostruisciScorciatoie();

            if (_shell.Modulo is { } modulo) ApriVoce(Leggi(() => modulo.VoceIniziale, string.Empty));
        }

        /// <summary>
        /// Apre la pagina <paramref name="chiave"/>: una della shell (<see cref="ChiaviShell"/>) o una del sito attivo. Il sito
        /// viene interpellato a ogni clic, anche sulla pagina già a video. Una chiave che il sito non conosce non fa nulla.
        /// </summary>
        public void ApriVoce(string chiave)
        {
            if (_chiusa || string.IsNullOrEmpty(chiave) || _shell.Modulo is not { } modulo) return;

            bool eraInNavigazione = _navigando;
            _navigando = true;
            try
            {
                switch (chiave)
                {
                    case ChiaviShell.Impostazioni:
                        ApriImpostazioni(modulo);
                        break;
                    case ChiaviShell.Sviluppo:
                        ApriSviluppo(modulo);
                        break;
                    case ChiaviShell.Profilo:
                        _shell.ApriProfiloCommand.Execute(null);
                        break;
                    default:
                        if (Leggi(() => modulo.ApriPagina(chiave), null) is not { } pagina) return;
                        RbImpostazioni.IsChecked = false;
                        RbSviluppo.IsChecked = false;
                        Mostra(pagina.Contenuto, chiave, pagina.Titolo, pagina.Percorso, pagina.VoceEvidenziata);
                        break;
                }
            }
            finally
            {
                _navigando = eraInNavigazione;
            }
        }

        private void ApriImpostazioni(ISiteModule modulo)
        {
            RbImpostazioni.IsChecked = true;
            _impostazioni ??= new ImpostazioniView { DataContext = _shell };
            _impostazioni.SezioneSito.Content = Leggi(modulo.CreaSezioneImpostazioni, null);
            Mostra(_impostazioni, ChiaviShell.Impostazioni, "Impostazioni");
        }

        private void ApriSviluppo(ISiteModule modulo)
        {
            if (Leggi(modulo.CreaPaginaSviluppo, null) is not { } pagina) return;
            RbSviluppo.IsChecked = true;
            // Il titolo dice di quale sito è: ogni sito ha la propria pagina Sviluppo, con la propria password.
            Mostra(pagina, ChiaviShell.Sviluppo, $"Sviluppo — {_shell.Sito.Attivo.Nome}");
        }

        /// <summary>
        /// Mette <paramref name="contenuto"/> nell'area centrale (se non c'è già: un clic del mouse arriva due volte, come
        /// Checked e come Click), aggiorna intestazione e voce evidenziata, e lo dice al sito.
        /// </summary>
        private void Mostra(FrameworkElement contenuto, string chiave, string titolo, string percorso = "", string? voceEvidenziata = null)
        {
            if (!ReferenceEquals(MainContentControl.Content, contenuto)) MainContentControl.Content = contenuto;
            _shell.ImpostaPagina(chiave, titolo, percorso, voceEvidenziata);
            if (_shell.Modulo is { } modulo)
            {
                try
                {
                    modulo.PaginaMostrata(chiave);
                }
                catch (Exception ex)
                {
                    CrashReporter.RegistraAnomalia($"Siti: pagina '{chiave}' non comunicata a {_shell.Sito.Attivo.Nome}", ex);
                }
            }
        }

        /// <summary>Le scorciatoie da tastiera delle voci del sito attivo (es. Ctrl+N): quelle del sito lasciato si tolgono.</summary>
        private void RicostruisciScorciatoie()
        {
            foreach (var scorciatoia in _scorciatoieSito) InputBindings.Remove(scorciatoia);
            _scorciatoieSito.Clear();

            foreach (var voce in _shell.VociNavigazione.Where(v => v.Gesto is not null && v.Cliccabile))
            {
                string chiave = voce.Chiave;
                var scorciatoia = new KeyBinding(new RelayCommand(_ => ApriVoce(chiave), _ => voce.Visibile), voce.Gesto!);
                _scorciatoieSito.Add(scorciatoia);
                InputBindings.Add(scorciatoia);
            }
        }

        /// <summary>
        /// Click: cliccare la voce già attiva deve funzionare lo stesso (il sito può riportare la pagina al punto di
        /// partenza, es. una sotto-vista aperta fuori dalla pagina).
        /// </summary>
        private void Voce_Click(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement { DataContext: VoceNavigazione { Cliccabile: true } voce }) ApriVoce(voce.Chiave);
        }

        /// <summary>
        /// Checked: una voce selezionata senza clic — dagli strumenti di accessibilità (UI Automation) — apre la stessa
        /// pagina del clic, invece di restare evidenziata sopra la pagina di prima. Non quando a spuntarla è la cornice o il
        /// sito stesso (navigazione in corso, o pagina già a video).
        /// </summary>
        private void Voce_Checked(object sender, RoutedEventArgs e)
        {
            if (_shell is null || _navigando) return; // durante InitializeComponent la cornice non è ancora pronta
            if (sender is FrameworkElement { DataContext: VoceNavigazione { Cliccabile: true } voce } && voce.Chiave != _shell.PaginaCorrente)
                ApriVoce(voce.Chiave);
        }

        private void Nav_Impostazioni(object sender, RoutedEventArgs e) => ApriVoce(ChiaviShell.Impostazioni);

        private void Nav_Sviluppo(object sender, RoutedEventArgs e) => ApriVoce(ChiaviShell.Sviluppo);

        private void VoceFissa_Checked(object sender, RoutedEventArgs e)
        {
            if (_shell is null || _navigando) return;
            if (sender == RbImpostazioni && _shell.PaginaCorrente != ChiaviShell.Impostazioni) ApriVoce(ChiaviShell.Impostazioni);
            else if (sender == RbSviluppo && _shell.PaginaCorrente != ChiaviShell.Sviluppo) ApriVoce(ChiaviShell.Sviluppo);
        }

        /// <summary>Una voce della barra di stato: la pagina dove si interviene.</summary>
        private void VoceStato_Click(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement { DataContext: VoceBarraStato voce }) ApriVoce(voce.Destinazione);
        }

        /// <summary>La voce del sito nella barra di stato apre la scelta del cantiere, in alto a sinistra.</summary>
        private void SitoStato_Click(object sender, RoutedEventArgs e)
        {
            if (!CmbSito.IsEnabled) return;
            CmbSito.Focus();
            CmbSito.IsDropDownOpen = true;
        }

        private T Leggi<T>(Func<T> lettura, T predefinito)
        {
            try
            {
                return lettura();
            }
            catch (Exception ex)
            {
                CrashReporter.RegistraAnomalia($"Siti: richiesta a {_shell.Sito.Attivo.Nome} non riuscita", ex);
                return predefinito;
            }
        }

        // ------------------------------------------------------------------
        // ICorniceSito: ciò che il sito chiede alla finestra, tramite HostDiSito
        // ------------------------------------------------------------------

        void ICorniceSito.AggiungiNotifica(SiteDescriptor sito, string titolo, string testo, string icona, TonoNotifica tono, object? contesto,
                                           bool avvisoDiSistema)
        {
            var voce = _shell.Notifiche.Aggiungi(titolo, testo, icona, tono, contesto, sito: sito);
            if (avvisoDiSistema) NotificaAggiunta?.Invoke(this, voce);
        }

        void ICorniceSito.RileggiStatoSito() => _shell.RileggiStato();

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
            Dispatcher.BeginInvoke(() => TxtRicerca.Focus(), DispatcherPriority.Input);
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
            Dispatcher.BeginInvoke(esegui, DispatcherPriority.Input);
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
        /// Le voci della ricerca rapida, lette a ogni apertura: quelle del sito attivo (le sue pagine, azioni ed elementi),
        /// poi il passaggio a ogni altro sito.
        /// </summary>
        internal IEnumerable<VoceRicerca> VociRicerca()
        {
            // In maiuscolo come le intestazioni della barra laterale: WPF non ha un text-transform.
            const string Cantiere = "CANTIERE";

            var voci = new List<VoceRicerca>();
            if (_shell.Modulo is { } modulo) voci.AddRange(Leggi(() => modulo.VociRicerca().ToList(), []));

            foreach (var sito in _shell.Sito.Siti)
            {
                if (sito.Id == _shell.Sito.Id) continue;
                SiteId id = sito.Id;
                voci.Add(new VoceRicerca(Cantiere, $"Passa a {sito.Nome}", "\uE707", () => _ = _shell.Sito.CambiaAsync(id)));
            }
            return voci;
        }

        /// <summary>
        /// Il punto del programma di una notifica del sito attivo, dal centro notifiche o dall'avviso di Windows (tramite
        /// <c>App</c>): una pagina della shell, o ciò che decide il sito. Non porta in primo piano la finestra: per quello c'è
        /// <see cref="MostraInPrimoPiano"/>.
        /// </summary>
        public void ApriDaNotifica(object? contesto)
        {
            _shell.NotificheAperte = false;
            if (contesto is DestinazioneNotifica { Sezione: var sezione } && ChiaviShell.Riservata(sezione))
            {
                ApriVoce(sezione);
                return;
            }

            if (_shell.Modulo is not { } modulo) return;
            try
            {
                modulo.GestisciClicNotifica(contesto);
            }
            catch (Exception ex)
            {
                CrashReporter.RegistraAnomalia($"Siti: notifica non aperta da {_shell.Sito.Attivo.Nome}", ex);
            }
        }

        /// <summary>
        /// Il clic su una notifica, dal centro notifiche o dall'avviso di Windows (tramite <c>App</c>). Una notifica di un altro
        /// sito porta prima su quel sito, poi apre il suo punto del programma; se il cambio è rifiutato (operazione in corso),
        /// l'utente ne legge il motivo e la pagina resta quella di prima. Non lancia.
        /// </summary>
        public async Task ApriDaNotificaAsync(Notifica notifica)
        {
            try
            {
                _shell.NotificheAperte = false;
                if (notifica.Sito is { } sito && sito != _shell.Sito.Id && !await _shell.Sito.CambiaAsync(sito))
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
            }, DispatcherPriority.Input);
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
