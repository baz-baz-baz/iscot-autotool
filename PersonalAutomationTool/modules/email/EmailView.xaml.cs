using System;
using System.Windows;
using System.Windows.Controls;
using PersonalAutomationTool.Modules.Email.Trains;

namespace PersonalAutomationTool.Modules.Email
{
    /// <summary>
    /// Griglia delle flotte del modulo EMAIL. Dallo Sprint 58 (PROJECT_MEMORY.md §6.1-septuagies-bis) scegliere
    /// una flotta apre direttamente la "Chiusura Ticket", senza la pagina intermedia con i pulsanti d'azione e di
    /// scadenza; fa eccezione l'ETR1000 I-F, che apre la propria sotto-vista con "Chiusura Ticket" e "Scadenze
    /// Francesi".
    /// </summary>
    public partial class EmailView : UserControl
    {
        public EmailView()
        {
            InitializeComponent();
        }

        /// <summary>Apre la Chiusura Ticket di una flotta. Sostituibile nei test, dove una finestra modale non si può mostrare.</summary>
        internal Action<FlottaEmail> ApriChiusuraTicket { get; set; } = TrainViewHelper.ApriChiusuraTicket;

        /// <summary>Mostra una sotto-vista al posto della griglia. Sostituibile nei test.</summary>
        internal Action<UserControl> MostraVista { get; set; } = NavigateTo;

        private void Nav_E404P(object sender, RoutedEventArgs e) => ApriFlotta(FlotteEmail.E404P);
        private void Nav_ETR700(object sender, RoutedEventArgs e) => ApriFlotta(FlotteEmail.Etr700);
        private void Nav_ETR1000(object sender, RoutedEventArgs e) => ApriFlotta(FlotteEmail.Etr1000);
        private void Nav_ETR1000IF(object sender, RoutedEventArgs e) => ApriFlotta(FlotteEmail.Etr1000If);
        private void Nav_ETR1000FH(object sender, RoutedEventArgs e) => ApriFlotta(FlotteEmail.Etr1001Fh);
        private void Nav_ETR421(object sender, RoutedEventArgs e) => ApriFlotta(FlotteEmail.Etr421);
        private void Nav_ETR521(object sender, RoutedEventArgs e) => ApriFlotta(FlotteEmail.Etr521);
        private void Nav_ETR522(object sender, RoutedEventArgs e) => ApriFlotta(FlotteEmail.Etr522);

        /// <summary>
        /// Una flotta senza azioni proprie apre subito la Chiusura Ticket; l'ETR1000 I-F, l'unica con azioni
        /// (<see cref="FlottaEmail.Azioni"/>), apre la sua sotto-vista.
        /// </summary>
        internal void ApriFlotta(FlottaEmail flotta)
        {
            if (flotta.ApreDirettamenteChiusuraTicket)
            {
                ApriChiusuraTicket(flotta);
                return;
            }

            if (flotta == FlotteEmail.Etr1000If)
            {
                MostraVista(new ETR1000IFView());
                return;
            }

            throw new InvalidOperationException($"Nessuna sotto-vista per la flotta {flotta.Etichetta}.");
        }

        private static void NavigateTo(UserControl view)
        {
            if (Application.Current.MainWindow is MainWindow mainWindow)
            {
                mainWindow.MainContentControl.Content = view;
            }
        }
    }
}
