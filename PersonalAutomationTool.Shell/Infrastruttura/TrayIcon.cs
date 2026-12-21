using System;
using System.Buffers.Binary;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace PersonalAutomationTool.Shell.Infrastruttura
{
    /// <summary>Argomenti di <see cref="TrayIcon.NotificaCliccata"/>.</summary>
    public sealed class NotificaCliccataEventArgs(object? contesto) : EventArgs
    {
        /// <summary>Il contesto passato a <see cref="TrayIcon.MostraNotifica"/> per la notifica cliccata.</summary>
        public object? Contesto { get; } = contesto;
    }

    /// <summary>
    /// Icona dell'applicazione nell'area di notifica di Windows (in basso a destra, accanto
    /// all'orologio), con il nome del programma come tooltip e un menu contestuale "Apri" /
    /// "Esci definitivamente" (§6.1-quadragies-octies di PROJECT_MEMORY.md).
    ///
    /// <para>
    /// <b>Solo meccanica, nessuna decisione.</b> Questa classe non sa cosa significhi "aprire" o
    /// "uscire": lo segnala con <see cref="AperturaRichiesta"/> e <see cref="UscitaRichiesta"/>, e a
    /// decidere è <c>App</c>, che possiede il ciclo di vita dell'applicazione. Gli eventi vengono
    /// consegnati sul thread UI <b>dopo</b> che la gestione del messaggio di sistema è conclusa, mai
    /// dentro: "Esci definitivamente" distrugge proprio la finestra che sta ricevendo il messaggio, e
    /// farlo dal suo stesso gestore sarebbe una rientranza da evitare.
    /// </para>
    ///
    /// <para>
    /// <b>La finestra che riceve le notifiche è nascosta ma di primo livello, non "message-only".</b>
    /// Una finestra <c>HWND_MESSAGE</c> sarebbe più leggera, ma non riceve i messaggi inviati a tutte
    /// le finestre — e "TaskbarCreated", con cui Explorer annuncia di essere ripartito (crash, riavvio da
    /// Gestione attività, aggiornamento di Windows), è proprio uno di questi. Senza, dopo un riavvio della
    /// shell l'icona sparirebbe per sempre e l'applicazione in background diventerebbe raggiungibile solo
    /// rilanciandola dal Desktop. Serve inoltre una finestra in grado di andare in primo piano per il menu
    /// contestuale (vedi <see cref="MostraMenu"/>).
    /// </para>
    ///
    /// <para>Da usare esclusivamente dal thread UI.</para>
    /// </summary>
    public sealed class TrayIcon : IDisposable
    {
        /// <summary>Identificativo dell'icona presso la shell: con l'handle della finestra la identifica univocamente.</summary>
        private const uint IdIcona = 1;

        /// <summary>Messaggio privato con cui la shell notifica clic e menu sull'icona.</summary>
        private const int WM_TRAYICON = NativeMethods.WM_APP + 1;

        private const int ComandoApri = 1;
        private const int ComandoEsci = 2;

        // Limiti dei campi a lunghezza fissa di NOTIFYICONDATAW, terminatore escluso.
        private const int MaxTooltip = 127;
        private const int MaxTitoloNotifica = 63;
        private const int MaxTestoNotifica = 255;

        private string _tooltip;
        private readonly HwndSource _finestra;
        private readonly uint _wmTaskbarCreated;
        private IntPtr _hIcon;
        private bool _iconaDaDistruggere;
        private bool _registrata;
        private bool _disposto;
        private object? _contestoNotifica;

        /// <summary>Clic o doppio clic sull'icona, selezione da tastiera, oppure "Apri" dal menu.</summary>
        public event EventHandler? AperturaRichiesta;

        /// <summary>"Esci definitivamente" dal menu contestuale.</summary>
        public event EventHandler? UscitaRichiesta;

        /// <summary>
        /// Clic sulla notifica. Porta il contesto passato a <see cref="MostraNotifica"/> per l'ultima
        /// notifica mostrata: Windows non dice quale notifica sia stata cliccata, e una nuova sostituisce
        /// comunque la precedente.
        /// </summary>
        public event EventHandler<NotificaCliccataEventArgs>? NotificaCliccata;

        /// <param name="tooltip">Testo mostrato passando il mouse sull'icona (troncato a 127 caratteri).</param>
        /// <param name="risorsaIcona">URI <c>pack://</c> del file <c>.ico</c> incorporato come risorsa WPF.</param>
        public TrayIcon(string tooltip, Uri risorsaIcona)
        {
            ArgumentNullException.ThrowIfNull(tooltip);
            ArgumentNullException.ThrowIfNull(risorsaIcona);

            _tooltip = Tronca(tooltip, MaxTooltip);

            // WindowStyle = 0: nessun WS_VISIBLE, la finestra non compare mai. WS_EX_TOOLWINDOW la tiene
            // fuori da Alt+Tab e dalla barra delle applicazioni anche nel caso qualcuno la mostrasse.
            const int WS_EX_TOOLWINDOW = 0x00000080;
            _finestra = new HwndSource(new HwndSourceParameters("PersonalAutomationTool.TrayIcon")
            {
                WindowStyle = 0,
                ExtendedWindowStyle = WS_EX_TOOLWINDOW,
                Width = 0,
                Height = 0,
            });
            _finestra.AddHook(WndProc);

            _wmTaskbarCreated = NativeMethods.RegisterWindowMessage("TaskbarCreated");
            if (_wmTaskbarCreated != 0)
            {
                NativeMethods.ChangeWindowMessageFilterEx(_finestra.Handle, _wmTaskbarCreated, NativeMethods.MSGFLT_ALLOW, IntPtr.Zero);
            }

            CaricaIcona(risorsaIcona);
            Registra();
        }

        /// <summary>
        /// Mostra una notifica (il "fumetto", su Windows 10/11 una notifica di sistema) ancorata
        /// all'icona, cliccabile. Rispetta "Non disturbare": in quel caso Windows semplicemente non la mostra.
        /// </summary>
        /// <param name="contesto">
        /// Restituito da <see cref="NotificaCliccata"/> se l'utente fa clic su questa notifica: dice a chi la
        /// gestisce che cosa aprire. <see langword="null"/> per una notifica puramente informativa.
        /// </param>
        public void MostraNotifica(string titolo, string testo, object? contesto = null)
        {
            if (_disposto || !_registrata) return;

            _contestoNotifica = contesto;

            var dati = NuoviDati(NativeMethods.NIF_INFO | NativeMethods.NIF_TIP | NativeMethods.NIF_SHOWTIP);
            dati.szTip = _tooltip;
            dati.szInfoTitle = Tronca(titolo, MaxTitoloNotifica);
            dati.szInfo = Tronca(testo, MaxTestoNotifica);
            dati.dwInfoFlags = NativeMethods.NIIF_INFO | NativeMethods.NIIF_RESPECT_QUIET_TIME;

            NativeMethods.Shell_NotifyIcon(NativeMethods.NIM_MODIFY, ref dati);
        }

        /// <summary>
        /// Cambia il testo mostrato passando il mouse sull'icona (troncato a 127 caratteri): segue il cantiere attivo, es.
        /// <c>Personal Automation Tool — Cantiere Nord</c> (AUDIT_SITI.md §7.5). Vale anche per una nuova registrazione
        /// dopo il riavvio della shell.
        /// </summary>
        public void ImpostaTooltip(string tooltip)
        {
            ArgumentNullException.ThrowIfNull(tooltip);
            _tooltip = Tronca(tooltip, MaxTooltip);
            if (_disposto || !_registrata) return;

            var dati = NuoviDati(NativeMethods.NIF_TIP | NativeMethods.NIF_SHOWTIP);
            dati.szTip = _tooltip;
            NativeMethods.Shell_NotifyIcon(NativeMethods.NIM_MODIFY, ref dati);
        }

        /// <summary>
        /// Registra l'icona presso la shell. Chiamato alla creazione e a ogni "TaskbarCreated".
        ///
        /// <para>
        /// <b>Un fallimento non è definitivo.</b> Il caso tipico è l'avvio automatico all'accesso, con
        /// Explorer non ancora pronto: appena lo sarà invierà "TaskbarCreated" e si riprova da lì. Il
        /// ripiego su <c>NIM_MODIFY</c> copre un difetto noto di <c>Shell_NotifyIcon</c>, che con la shell
        /// sotto carico può restituire errore per timeout pur avendo aggiunto l'icona.
        /// </para>
        /// </summary>
        private void Registra()
        {
            var dati = NuoviDati(NativeMethods.NIF_MESSAGE | NativeMethods.NIF_ICON | NativeMethods.NIF_TIP | NativeMethods.NIF_SHOWTIP);
            dati.uCallbackMessage = WM_TRAYICON;
            dati.hIcon = _hIcon;
            dati.szTip = _tooltip;

            _registrata = NativeMethods.Shell_NotifyIcon(NativeMethods.NIM_ADD, ref dati)
                       || NativeMethods.Shell_NotifyIcon(NativeMethods.NIM_MODIFY, ref dati);

            if (!_registrata)
            {
                CrashReporter.RegistraAnomalia(
                    $"Icona nell'area di notifica non registrata (Shell_NotifyIcon, errore Win32 {Marshal.GetLastWin32Error()}): " +
                    "verrà ritentata al prossimo avvio della shell");
                return;
            }

            dati.uTimeoutOrVersion = NativeMethods.NOTIFYICON_VERSION_4;
            NativeMethods.Shell_NotifyIcon(NativeMethods.NIM_SETVERSION, ref dati);
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == WM_TRAYICON)
            {
                handled = true;

                // NOTIFYICON_VERSION_4: l'evento è nella parola bassa di lParam, le coordinate in wParam.
                long parametro = lParam.ToInt64();
                switch ((int)(parametro & 0xFFFF))
                {
                    case NativeMethods.NIN_SELECT:
                    case NativeMethods.NIN_KEYSELECT:
                    case NativeMethods.WM_LBUTTONDBLCLK:
                        // Un doppio clic produce sia NIN_SELECT sia WM_LBUTTONDBLCLK: è voluto e innocuo,
                        // riaprire una finestra già aperta non fa nulla.
                        Consegna(() => AperturaRichiesta?.Invoke(this, EventArgs.Empty));
                        break;

                    case NativeMethods.WM_CONTEXTMENU:
                        long coordinate = wParam.ToInt64();
                        MostraMenu(x: (short)(coordinate & 0xFFFF), y: (short)((coordinate >> 16) & 0xFFFF));
                        break;

                    case NativeMethods.NIN_BALLOONUSERCLICK:
                        // Il contesto resta valido anche dopo il clic: la stessa notifica, ritrovata nel
                        // Centro notifiche, deve aprire la stessa cosa.
                        object? contesto = _contestoNotifica;
                        Consegna(() => NotificaCliccata?.Invoke(this, new NotificaCliccataEventArgs(contesto)));
                        break;
                }

                return IntPtr.Zero;
            }

            if (_wmTaskbarCreated != 0 && msg == (int)_wmTaskbarCreated && !_disposto)
            {
                // Explorer è ripartito: tutte le icone di notifica sono andate perse con lui.
                Registra();
            }

            return IntPtr.Zero;
        }

        /// <summary>
        /// Menu contestuale nativo di Windows, aperto nel punto indicato dalla shell (sotto il cursore,
        /// oppure accanto all'icona se aperto da tastiera).
        ///
        /// <para>
        /// <b>I due passi attorno a <c>TrackPopupMenuEx</c> non sono superflui</b> (Microsoft KB135788):
        /// senza <c>SetForegroundWindow</c> prima, il menu non si chiuderebbe cliccando altrove e
        /// resterebbe appeso sullo schermo; senza il <c>WM_NULL</c> dopo, la seconda apertura del menu si
        /// chiuderebbe da sola all'istante.
        /// </para>
        /// </summary>
        private void MostraMenu(int x, int y)
        {
            IntPtr menu = NativeMethods.CreatePopupMenu();
            if (menu == IntPtr.Zero) return;

            int comando;
            try
            {
                NativeMethods.AppendMenu(menu, NativeMethods.MF_STRING, ComandoApri, "&Apri");
                NativeMethods.AppendMenu(menu, NativeMethods.MF_SEPARATOR, 0, null);
                NativeMethods.AppendMenu(menu, NativeMethods.MF_STRING, ComandoEsci, "&Esci definitivamente");
                NativeMethods.SetMenuDefaultItem(menu, ComandoApri, fByPos: 0);

                uint allineamento = NativeMethods.GetSystemMetrics(NativeMethods.SM_MENUDROPALIGNMENT) != 0
                    ? NativeMethods.TPM_RIGHTALIGN
                    : NativeMethods.TPM_LEFTALIGN;

                NativeMethods.SetForegroundWindow(_finestra.Handle);
                comando = NativeMethods.TrackPopupMenuEx(menu,
                    NativeMethods.TPM_RETURNCMD | NativeMethods.TPM_NONOTIFY | NativeMethods.TPM_RIGHTBUTTON |
                    NativeMethods.TPM_BOTTOMALIGN | allineamento,
                    x, y, _finestra.Handle, IntPtr.Zero);
                NativeMethods.PostMessage(_finestra.Handle, NativeMethods.WM_NULL, IntPtr.Zero, IntPtr.Zero);
            }
            finally
            {
                NativeMethods.DestroyMenu(menu);
            }

            switch (comando)
            {
                case ComandoApri:
                    Consegna(() => AperturaRichiesta?.Invoke(this, EventArgs.Empty));
                    break;
                case ComandoEsci:
                    Consegna(() => UscitaRichiesta?.Invoke(this, EventArgs.Empty));
                    break;
            }
        }

        /// <summary>Esegue <paramref name="azione"/> sul thread UI, appena concluso il messaggio in corso.</summary>
        private void Consegna(Action azione)
        {
            if (_disposto) return;
            _finestra.Dispatcher.InvokeAsync(() =>
            {
                if (!_disposto) azione();
            });
        }

        /// <summary>
        /// Carica l'icona dell'applicazione dalla risorsa WPF incorporata nell'assembly — la stessa della
        /// barra del titolo, quindi disponibile anche nel pacchetto single-file, dove accanto
        /// all'eseguibile non c'è alcun file <c>.ico</c> — alla dimensione esatta dell'area di notifica
        /// per i DPI correnti. Se qualcosa va storto si ripiega sull'icona generica di sistema: un'icona
        /// sbagliata è un difetto estetico, nessuna icona renderebbe l'applicazione irraggiungibile.
        /// </summary>
        private void CaricaIcona(Uri risorsaIcona)
        {
            int lato = NativeMethods.GetSystemMetrics(NativeMethods.SM_CXSMICON);
            if (lato <= 0) lato = 16;

            try
            {
                var risorsa = Application.GetResourceStream(risorsaIcona);
                if (risorsa != null)
                {
                    byte[] ico;
                    using (Stream flusso = risorsa.Stream)
                    using (var memoria = new MemoryStream())
                    {
                        flusso.CopyTo(memoria);
                        ico = memoria.ToArray();
                    }

                    if (TrovaImmagineMigliore(ico, lato) is { } scelta)
                    {
                        byte[] immagine = ico.AsSpan(scelta.Offset, scelta.Lunghezza).ToArray();
                        IntPtr handle = NativeMethods.CreateIconFromResourceEx(immagine, (uint)immagine.Length, true,
                            NativeMethods.VersioneFormatoIcona, lato, lato, NativeMethods.LR_DEFAULTCOLOR);

                        if (handle != IntPtr.Zero)
                        {
                            _hIcon = handle;
                            _iconaDaDistruggere = true;
                            return;
                        }
                    }
                }

                CrashReporter.RegistraAnomalia($"Icona nell'area di notifica: risorsa '{risorsaIcona}' non utilizzabile, uso l'icona di sistema");
            }
            catch (Exception ex)
            {
                CrashReporter.RegistraAnomalia($"Icona nell'area di notifica: caricamento di '{risorsaIcona}' non riuscito, uso l'icona di sistema", ex);
            }

            _hIcon = NativeMethods.LoadIcon(IntPtr.Zero, NativeMethods.IDI_APPLICATION);
            _iconaDaDistruggere = false;
        }

        /// <summary>
        /// Sceglie, fra le immagini di un file <c>.ico</c>, quella da cui ottenere l'icona di lato
        /// <paramref name="lato"/> con la resa migliore: la più piccola fra quelle grandi almeno quanto
        /// serve (ridurre resta nitido, ingrandire sgrana); se nessuna lo è, la più grande; a parità di
        /// dimensione, quella con più bit di colore. Restituisce posizione e lunghezza dei byte
        /// dell'immagine nel file, oppure <see langword="null"/> se il file non è un <c>.ico</c> valido.
        /// Le voci che dichiarano byte fuori dal file vengono ignorate invece di far fallire tutto.
        /// </summary>
        internal static (int Offset, int Lunghezza)? TrovaImmagineMigliore(ReadOnlySpan<byte> ico, int lato)
        {
            const int DimensioneIntestazione = 6;
            const int DimensioneVoce = 16;

            if (ico.Length < DimensioneIntestazione) return null;

            ushort riservato = BinaryPrimitives.ReadUInt16LittleEndian(ico);
            ushort tipo = BinaryPrimitives.ReadUInt16LittleEndian(ico[2..]);
            ushort numeroImmagini = BinaryPrimitives.ReadUInt16LittleEndian(ico[4..]);
            if (riservato != 0 || tipo != 1 || numeroImmagini == 0) return null;

            (int Offset, int Lunghezza)? migliore = null;
            int latoMigliore = 0;
            int bitMigliore = 0;

            for (int i = 0; i < numeroImmagini; i++)
            {
                int voce = DimensioneIntestazione + i * DimensioneVoce;
                if (voce + DimensioneVoce > ico.Length) break;

                ReadOnlySpan<byte> dati = ico.Slice(voce, DimensioneVoce);
                int larghezza = dati[0] == 0 ? 256 : dati[0];
                int bit = BinaryPrimitives.ReadUInt16LittleEndian(dati[6..]);
                uint lunghezza = BinaryPrimitives.ReadUInt32LittleEndian(dati[8..]);
                uint offset = BinaryPrimitives.ReadUInt32LittleEndian(dati[12..]);

                if (lunghezza == 0 || (ulong)offset + lunghezza > (ulong)ico.Length) continue;

                if (migliore == null || Preferibile(larghezza, bit, latoMigliore, bitMigliore, lato))
                {
                    migliore = ((int)offset, (int)lunghezza);
                    latoMigliore = larghezza;
                    bitMigliore = bit;
                }
            }

            return migliore;
        }

        private static bool Preferibile(int lato, int bit, int latoAttuale, int bitAttuale, int richiesto)
        {
            bool sufficiente = lato >= richiesto;
            bool attualeSufficiente = latoAttuale >= richiesto;
            if (sufficiente != attualeSufficiente) return sufficiente;

            if (lato != latoAttuale) return sufficiente ? lato < latoAttuale : lato > latoAttuale;

            return bit > bitAttuale;
        }

        private NativeMethods.NOTIFYICONDATAW NuoviDati(uint flag) => new()
        {
            cbSize = (uint)Marshal.SizeOf<NativeMethods.NOTIFYICONDATAW>(),
            hWnd = _finestra.Handle,
            uID = IdIcona,
            uFlags = flag,
            szTip = string.Empty,
            szInfo = string.Empty,
            szInfoTitle = string.Empty,
        };

        private static string Tronca(string testo, int massimo) =>
            testo.Length <= massimo ? testo : testo[..massimo];

        /// <summary>
        /// Rimuove l'icona dall'area di notifica e rilascia finestra e icona. Senza questa chiamata
        /// l'icona resterebbe visibile anche a processo terminato — l'"icona fantasma" che sparisce solo
        /// quando l'utente ci passa sopra col mouse. Idempotente.
        /// </summary>
        public void Dispose()
        {
            if (_disposto) return;
            _disposto = true;

            // Anche se la registrazione risultava fallita: per il difetto di timeout descritto in
            // Registra l'icona potrebbe esserci comunque, e cancellarne una inesistente è innocuo.
            var dati = NuoviDati(0);
            NativeMethods.Shell_NotifyIcon(NativeMethods.NIM_DELETE, ref dati);
            _registrata = false;

            _finestra.RemoveHook(WndProc);
            _finestra.Dispose();

            if (_iconaDaDistruggere && _hIcon != IntPtr.Zero)
            {
                NativeMethods.DestroyIcon(_hIcon);
            }

            _hIcon = IntPtr.Zero;
        }
    }
}
