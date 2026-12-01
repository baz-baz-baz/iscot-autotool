using System.Windows;

namespace PersonalAutomationTool.Modules.Sviluppo
{
    /// <summary>
    /// Dialog modale che chiede la password del modulo SVILUPPO. <c>ShowDialog()</c> restituisce vero solo
    /// con la password corretta: con quella sbagliata il dialog resta aperto, segnala l'errore e si prepara
    /// a un nuovo tentativo.
    /// </summary>
    public partial class PasswordSviluppoDialog : Window
    {
        public PasswordSviluppoDialog()
        {
            InitializeComponent();
            Loaded += (_, _) => TxtPassword.Focus();
        }

        private void Conferma_Click(object sender, RoutedEventArgs e)
        {
            if (AccessoSviluppo.Verifica(TxtPassword.Password))
            {
                DialogResult = true;
                return;
            }

            TxtPassword.Clear();
            TxtErrore.Visibility = Visibility.Visible;
            TxtPassword.Focus();
        }

        /// <summary>L'errore sparisce appena si digita di nuovo, non quando la casella viene svuotata dopo un tentativo.</summary>
        private void TxtPassword_PasswordChanged(object sender, RoutedEventArgs e)
        {
            if (TxtPassword.Password.Length > 0) TxtErrore.Visibility = Visibility.Collapsed;
        }
    }
}
