using System;
using System.Windows;
using System.Windows.Input;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Pagine
{
    /// <summary>La finestra della connessione di «LOG e DUMP in rete». Esc la chiude senza salvare.</summary>
    public partial class ConnessioneReteWindow : Window
    {
        private readonly ConnessioneReteViewModel _modello;

        public ConnessioneReteWindow(ConnessioneReteViewModel modello)
        {
            _modello = modello ?? throw new ArgumentNullException(nameof(modello));
            InitializeComponent();
            DataContext = modello;
            // PasswordBox non si lega ai dati: si copia a mano, nei due versi.
            TxtPassword.Password = modello.Password;
            modello.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(ConnessioneReteViewModel.Password) && TxtPassword.Password != modello.Password) TxtPassword.Password = modello.Password;
            };
            modello.Chiudi += (_, _) => Close();
            Loaded += (_, _) => TxtHost.Focus();
        }

        private void CmbProtocollo_PreviewMouseWheel(object sender, MouseWheelEventArgs e) => RotellaSuMenu.Scorri(sender, e, null);

        private void TxtPassword_PasswordChanged(object sender, RoutedEventArgs e) => _modello.Password = TxtPassword.Password;

        protected override void OnPreviewKeyDown(KeyEventArgs e)
        {
            base.OnPreviewKeyDown(e);
            if (e.Key == Key.Escape && !CmbProtocollo.IsDropDownOpen) Close();
        }
    }
}
