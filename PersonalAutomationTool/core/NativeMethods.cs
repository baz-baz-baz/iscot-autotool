using System;
using System.Runtime.InteropServices;

namespace PersonalAutomationTool.Core
{
    /// <summary>
    /// Funzioni Win32 P/Invoke dell'applicazione. Tre chiamanti, ciascuno con il proprio gruppo:
    /// <list type="bullet">
    /// <item>la gestione della finestra principale — istanza singola (§6.1-vicies-bis di PROJECT_MEMORY.md)
    /// ed esecuzione in background (§6.1-quadragies-octies): <see cref="SingleInstanceGuard"/> e
    /// <c>MainWindow</c>;</item>
    /// <item>l'icona nell'area di notifica di Windows, con il suo menu contestuale: <see cref="TrayIcon"/>;</item>
    /// <item>l'aggancio a un Outlook già aperto, senza mai avviarlo (§6.1-sexagies-ter):
    /// <see cref="RealtimeImc.SorgenteOutlookRealtimeImc"/>.</item>
    /// </list>
    ///
    /// <para>
    /// Nome della classe per convenzione .NET (CA1060/CA5392): un metodo P/Invoke va dichiarato in
    /// una classe chiamata <c>NativeMethods</c>, <c>SafeNativeMethods</c> o <c>UnsafeNativeMethods</c>,
    /// non sparso nelle classi che lo usano — rende visibile a colpo d'occhio, e agli analyzer di
    /// sicurezza, dove finisce ogni superficie non gestita dell'applicazione. Solo dichiarazioni pure
    /// qui dentro: nessuna logica applicativa, nessuna gestione d'errore — quella vive nei chiamanti.
    /// </para>
    ///
    /// <para>
    /// <b>Compatibilità con la distribuzione stand-alone (§6.1-duodevicies).</b> Tutte le funzioni
    /// sono in <c>user32.dll</c>, <c>shell32.dll</c>, <c>ole32.dll</c> e <c>oleaut32.dll</c>, componenti di sistema presenti su ogni
    /// installazione Windows: non vengono estratte dal bundle <c>PublishSingleFile</c> né toccate da
    /// <c>PublishReadyToRun</c>, e non introducono alcuna dipendenza aggiuntiva da distribuire insieme
    /// all'eseguibile. È anche il motivo per cui l'icona nell'area di notifica non usa
    /// <c>System.Windows.Forms.NotifyIcon</c>: abilitare WinForms accanto a WPF aggiungerebbe al
    /// pacchetto un secondo framework UI intero, per una funzione che sono quattro chiamate di sistema.
    /// </para>
    /// </summary>
    internal static class NativeMethods
    {
        // ------------------------------------------------------------------------------------------
        // Messaggi di finestra
        // ------------------------------------------------------------------------------------------

        internal const int WM_NULL = 0x0000;
        internal const int WM_CONTEXTMENU = 0x007B;
        internal const int WM_SYSCOMMAND = 0x0112;
        internal const int WM_LBUTTONDBLCLK = 0x0203;
        internal const int WM_USER = 0x0400;
        internal const int WM_APP = 0x8000;

        /// <summary>
        /// Valore di <c>wParam</c> di <see cref="WM_SYSCOMMAND"/> per la chiusura chiesta dall'utente:
        /// pulsante X, Alt+F4, "Chiudi" del menu di sistema e "Chiudi finestra" della barra delle
        /// applicazioni passano tutti da qui. Va confrontato con <c>wParam &amp; 0xFFF0</c>: i quattro bit
        /// bassi sono riservati al sistema.
        /// </summary>
        internal const int SC_CLOSE = 0xF060;

        // ------------------------------------------------------------------------------------------
        // Finestra principale: ripristino, primo piano, segnale di attenzione
        // ------------------------------------------------------------------------------------------

        /// <summary>
        /// Valore di <c>nCmdShow</c> per <see cref="ShowWindow"/>: ripristina una finestra ridotta a
        /// icona <b>allo stato che aveva prima</b> — massimizzata se lo era, a differenza di
        /// <c>WindowState = Normal</c> di WPF, che la riporterebbe sempre alla dimensione normale.
        /// </summary>
        internal const int SW_RESTORE = 9;

        /// <summary>Lampeggia sia il bordo della finestra sia il pulsante in barra delle applicazioni.</summary>
        internal const uint FLASHW_ALL = 0x00000003;

        /// <summary>Lampeggia solo il pulsante in barra delle applicazioni (segnalazione discreta di "c'è qualcosa da vedere").</summary>
        internal const uint FLASHW_TRAY = 0x00000002;

        /// <summary>Continua a lampeggiare finché la finestra non ottiene il focus, invece di un numero fisso di volte.</summary>
        internal const uint FLASHW_TIMERNOFG = 0x0000000C;

        /// <summary>Argomento di <see cref="AllowSetForegroundWindow"/>: il diritto va a qualunque processo.</summary>
        internal const int ASFW_ANY = -1;

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        /// <summary>
        /// Porta la finestra in primo piano e le assegna il focus di tastiera. Windows può rifiutare
        /// la richiesta (regole anti-furto-focus, attive quando il processo chiamante non ha ricevuto
        /// input recente dall'utente): il chiamante deve trattare un esito <see langword="false"/>
        /// come "prova con un altro segnale", non come un errore da segnalare.
        /// </summary>
        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool SetForegroundWindow(IntPtr hWnd);

        /// <summary>
        /// Cede ad altri processi il diritto di portare in primo piano una propria finestra. Può farlo
        /// solo un processo che quel diritto lo ha già — tipicamente quello appena avviato dall'utente con
        /// un doppio clic, che Windows considera "in primo piano" finché l'utente non interagisce con
        /// altro. È il meccanismo <b>documentato</b> con cui una seconda istanza consente alla prima,
        /// ferma in background, di riapparire sopra le altre finestre.
        /// </summary>
        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool AllowSetForegroundWindow(int dwProcessId);

        /// <summary>
        /// Falso se la finestra è disabilitata: è lo stato in cui WPF mette la finestra proprietaria
        /// mentre è aperto un dialog modale (<c>ShowDialog</c>, <c>MessageBox</c>).
        /// </summary>
        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool IsWindowEnabled(IntPtr hWnd);

        /// <summary>
        /// Ripiego per quando <see cref="SetForegroundWindow"/> viene rifiutata: fa lampeggiare la
        /// finestra in barra delle applicazioni, un segnale visibile che Windows non nega mai.
        /// </summary>
        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool FlashWindowEx(ref FLASHWINFO pwfi);

        [StructLayout(LayoutKind.Sequential)]
        internal struct FLASHWINFO
        {
            internal uint cbSize;
            internal IntPtr hwnd;
            internal uint dwFlags;
            internal uint uCount;
            internal uint dwTimeout;
        }

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool PostMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        // ------------------------------------------------------------------------------------------
        // COM: un'applicazione già in esecuzione (Outlook), dalla Running Object Table
        // ------------------------------------------------------------------------------------------

        /// <summary>Esito di <see cref="GetActiveObject"/> quando l'applicazione non è in esecuzione (o non è nella ROT).</summary>
        internal const int MK_E_UNAVAILABLE = unchecked((int)0x800401E3);

        /// <summary>Il CLSID registrato per un ProgID (es. <c>Outlook.Application</c>). Legge solo il registro: non avvia nulla.</summary>
        [DllImport("ole32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        internal static extern int CLSIDFromProgID(string lpszProgID, out Guid pclsid);

        /// <summary>
        /// L'istanza già in esecuzione di una classe COM, se c'è. A differenza di <c>Activator.CreateInstance</c>
        /// non avvia mai il programma. È il <c>Marshal.GetActiveObject</c> del .NET Framework, che .NET non ha più.
        /// </summary>
        [DllImport("oleaut32.dll", ExactSpelling = true)]
        internal static extern int GetActiveObject(ref Guid rclsid, IntPtr pvReserved, [MarshalAs(UnmanagedType.IUnknown)] out object? ppunk);

        // ------------------------------------------------------------------------------------------
        // Messaggio "TaskbarCreated": la shell è (ri)partita e ha perso tutte le icone di notifica
        // ------------------------------------------------------------------------------------------

        /// <summary>Azione di <see cref="ChangeWindowMessageFilterEx"/>: accetta il messaggio.</summary>
        internal const uint MSGFLT_ALLOW = 1;

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        internal static extern uint RegisterWindowMessage(string lpString);

        /// <summary>
        /// Lascia passare un messaggio attraverso il filtro UIPI. Serve solo se l'applicazione gira con
        /// privilegi elevati: senza, il "TaskbarCreated" inviato da Explorer (non elevato) verrebbe
        /// scartato in silenzio, e dopo un riavvio della shell l'icona non tornerebbe più.
        /// </summary>
        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool ChangeWindowMessageFilterEx(IntPtr hwnd, uint message, uint action, IntPtr pChangeFilterStruct);

        // ------------------------------------------------------------------------------------------
        // Metriche di sistema
        // ------------------------------------------------------------------------------------------

        /// <summary>Lato in pixel di un'icona piccola (16 a 100%, 24 a 150%, 32 a 200%): la taglia dell'area di notifica.</summary>
        internal const int SM_CXSMICON = 49;

        /// <summary>Diverso da zero se i menu a comparsa vanno allineati a destra del punto di apertura (lingue RTL, tablet).</summary>
        internal const int SM_MENUDROPALIGNMENT = 40;

        [DllImport("user32.dll")]
        internal static extern int GetSystemMetrics(int nIndex);

        // ------------------------------------------------------------------------------------------
        // Menu contestuale dell'icona di notifica
        // ------------------------------------------------------------------------------------------

        internal const uint MF_STRING = 0x00000000;
        internal const uint MF_SEPARATOR = 0x00000800;

        internal const uint TPM_LEFTALIGN = 0x0000;
        internal const uint TPM_RIGHTBUTTON = 0x0002;
        internal const uint TPM_RIGHTALIGN = 0x0008;
        internal const uint TPM_BOTTOMALIGN = 0x0020;
        internal const uint TPM_NONOTIFY = 0x0080;
        internal const uint TPM_RETURNCMD = 0x0100;

        [DllImport("user32.dll", SetLastError = true)]
        internal static extern IntPtr CreatePopupMenu();

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool AppendMenu(IntPtr hMenu, uint uFlags, nuint uIDNewItem, string? lpNewItem);

        /// <summary>Voce predefinita del menu, mostrata in grassetto: per convenzione di Windows è l'azione del doppio clic.</summary>
        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool SetMenuDefaultItem(IntPtr hMenu, uint uItem, uint fByPos);

        /// <summary>
        /// Con <see cref="TPM_RETURNCMD"/> restituisce l'identificativo della voce scelta, oppure 0 se il
        /// menu è stato chiuso senza scegliere nulla.
        /// </summary>
        [DllImport("user32.dll", SetLastError = true)]
        internal static extern int TrackPopupMenuEx(IntPtr hMenu, uint uFlags, int x, int y, IntPtr hwnd, IntPtr lptpm);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool DestroyMenu(IntPtr hMenu);

        // ------------------------------------------------------------------------------------------
        // Icone
        // ------------------------------------------------------------------------------------------

        /// <summary>Versione del formato immagine da passare a <see cref="CreateIconFromResourceEx"/>: sempre questa.</summary>
        internal const uint VersioneFormatoIcona = 0x00030000;

        internal const uint LR_DEFAULTCOLOR = 0x00000000;

        /// <summary>Icona generica di sistema (<c>IDI_APPLICATION</c>): ripiego se l'icona dell'app non si carica.</summary>
        internal static readonly IntPtr IDI_APPLICATION = new(32512);

        /// <summary>
        /// Crea un'icona da una singola immagine di un file <c>.ico</c> (BMP o PNG), alla dimensione
        /// richiesta. L'handle restituito va rilasciato con <see cref="DestroyIcon"/>.
        /// </summary>
        [DllImport("user32.dll", SetLastError = true)]
        internal static extern IntPtr CreateIconFromResourceEx(byte[] presbits, uint dwResSize,
            [MarshalAs(UnmanagedType.Bool)] bool fIcon, uint dwVer, int cxDesired, int cyDesired, uint flags);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool DestroyIcon(IntPtr hIcon);

        /// <summary>Con <c>hInstance</c> nullo restituisce un'icona di sistema condivisa: <b>non</b> va distrutta.</summary>
        [DllImport("user32.dll", SetLastError = true)]
        internal static extern IntPtr LoadIcon(IntPtr hInstance, IntPtr lpIconName);

        // ------------------------------------------------------------------------------------------
        // Area di notifica (Shell_NotifyIcon)
        // ------------------------------------------------------------------------------------------

        internal const uint NIM_ADD = 0x00000000;
        internal const uint NIM_MODIFY = 0x00000001;
        internal const uint NIM_DELETE = 0x00000002;
        internal const uint NIM_SETVERSION = 0x00000004;

        internal const uint NIF_MESSAGE = 0x00000001;
        internal const uint NIF_ICON = 0x00000002;
        internal const uint NIF_TIP = 0x00000004;
        internal const uint NIF_INFO = 0x00000010;

        /// <summary>
        /// Con <see cref="NOTIFYICON_VERSION_4"/> la shell sopprime il tooltip standard (presume che l'app
        /// ne disegni uno proprio): questo flag lo riattiva.
        /// </summary>
        internal const uint NIF_SHOWTIP = 0x00000080;

        internal const uint NIIF_INFO = 0x00000001;

        /// <summary>Non mostra il fumetto se l'utente è in "Non disturbare" o in una presentazione a schermo intero.</summary>
        internal const uint NIIF_RESPECT_QUIET_TIME = 0x00000080;

        /// <summary>
        /// Comportamento moderno dell'icona (Vista e successivi): clic sinistro e tastiera arrivano come
        /// <see cref="NIN_SELECT"/>/<see cref="NIN_KEYSELECT"/>, il menu (tasto destro, Maiusc+F10, tasto
        /// Menu) come <see cref="WM_CONTEXTMENU"/>, e le coordinate in <c>wParam</c>.
        /// </summary>
        internal const uint NOTIFYICON_VERSION_4 = 4;

        /// <summary>Clic sinistro sull'icona (rilascio del pulsante).</summary>
        internal const int NIN_SELECT = WM_USER + 0;

        /// <summary>Icona selezionata da tastiera (Win+B, frecce, Invio o Spazio).</summary>
        internal const int NIN_KEYSELECT = WM_USER + 1;

        /// <summary>
        /// L'utente ha fatto clic sulla notifica a fumetto (su Windows 10/11, sulla notifica di sistema che
        /// la rappresenta). Non dice <i>quale</i> notifica: vale per l'ultima mostrata.
        /// </summary>
        internal const int NIN_BALLOONUSERCLICK = WM_USER + 5;

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool Shell_NotifyIcon(uint dwMessage, ref NOTIFYICONDATAW lpData);

        /// <summary>
        /// <c>NOTIFYICONDATAW</c> nella sua forma completa (Vista e successivi). <c>cbSize</c> va
        /// valorizzato con <c>Marshal.SizeOf</c>: è da lì che la shell capisce quale versione della
        /// struttura riceve. I campi stringa hanno lunghezza fissa e includono il terminatore.
        /// </summary>
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        internal struct NOTIFYICONDATAW
        {
            internal uint cbSize;
            internal IntPtr hWnd;
            internal uint uID;
            internal uint uFlags;
            internal uint uCallbackMessage;
            internal IntPtr hIcon;

            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            internal string szTip;

            internal uint dwState;
            internal uint dwStateMask;

            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
            internal string szInfo;

            /// <summary>Unione <c>uTimeout</c>/<c>uVersion</c>: con <see cref="NIM_SETVERSION"/> è la versione.</summary>
            internal uint uTimeoutOrVersion;

            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
            internal string szInfoTitle;

            internal uint dwInfoFlags;
            internal Guid guidItem;
            internal IntPtr hBalloonIcon;
        }
    }
}
