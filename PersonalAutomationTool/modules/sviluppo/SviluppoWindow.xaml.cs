using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using PersonalAutomationTool.Core;
using PersonalAutomationTool.Modules.Database;
using PersonalAutomationTool.Modules.DestinatariMail;

namespace PersonalAutomationTool.Modules.Sviluppo
{
    /// <summary>
    /// Finestra del modulo SVILUPPO: DESTINATARI MAIL e DATABASE, e nient'altro. La apre
    /// <see cref="ModuloSviluppo"/>, dopo la password.
    ///
    /// <para>
    /// <b>La finestra va e viene, le viste no.</b> Le viste arrivano dalla cache passata al costruttore, che
    /// vive quanto l'applicazione: chiudere questa finestra le stacca senza distruggerle, e riaprirla le
    /// ritrova com'erano, modifiche non salvate comprese. È lo stesso ciclo di vita che avevano in
    /// <c>MainWindow</c> (§5.8 di PROJECT_MEMORY.md): legarle alla finestra avrebbe fatto perdere in silenzio
    /// ciò che l'utente stava digitando, la lezione di §6.1-vicies-octies.
    /// </para>
    ///
    /// <para>
    /// <b>Nessun <c>Owner</c>.</b> Una finestra posseduta resterebbe sempre sopra quella principale e si
    /// ridurrebbe a icona con lei; questa è indipendente, con il suo pulsante in barra delle applicazioni.
    /// </para>
    /// </summary>
    public partial class SviluppoWindow : Window, IFinestraSviluppo
    {
        private readonly CacheViste _viste;

        public SviluppoWindow(CacheViste viste)
        {
            _viste = viste;
            InitializeComponent();

            NavigateTo<DestinatariMailView>();
        }

        public void MostraInPrimoPiano()
        {
            if (WindowState == WindowState.Minimized)
            {
                // Non WindowState = Normal: SW_RESTORE la riporta allo stato che aveva prima (massimizzata).
                NativeMethods.ShowWindow(new WindowInteropHelper(this).Handle, NativeMethods.SW_RESTORE);
            }

            Activate();
        }

        /// <summary>
        /// Stacca la vista a video: resta viva nella cache, e un elemento WPF può stare in una sola finestra.
        /// </summary>
        protected override void OnClosed(EventArgs e)
        {
            AreaSottomodulo.Content = null;
            base.OnClosed(e);
        }

        private void NavigateTo<T>() where T : UserControl, new() => AreaSottomodulo.Content = _viste.Ottieni<T>();

        private void Nav_DestinatariMail(object sender, RoutedEventArgs e) => NavigateTo<DestinatariMailView>();
        private void Nav_Database(object sender, RoutedEventArgs e) => NavigateTo<DatabaseView>();
    }
}
