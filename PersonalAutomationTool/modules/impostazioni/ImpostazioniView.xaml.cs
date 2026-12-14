using System.Windows;
using System.Windows.Controls;

namespace PersonalAutomationTool.Modules.Impostazioni
{
    /// <summary>
    /// IMPOSTAZIONI (redesign UI). Il contesto è <c>ShellViewModel</c>, impostato da <c>MainWindow</c> alla prima
    /// apertura; la vista sta nella cache come tutte le altre di primo livello.
    /// </summary>
    public partial class ImpostazioniView : UserControl
    {
        public ImpostazioniView()
        {
            InitializeComponent();
        }

        /// <summary>
        /// Lo stesso "Esci definitivamente" del menu dell'icona di notifica (<c>App.EsciDefinitivamente</c>:
        /// <see cref="Application.Shutdown()"/>), dietro conferma: qui è un pulsante fra gli altri, e un clic per
        /// sbaglio spegnerebbe la sorveglianza di LOG &amp; DUMP e delle verifiche senza che nessuno se ne accorga.
        /// </summary>
        private void EsciDefinitivamente_Click(object sender, RoutedEventArgs e)
        {
            var risposta = MessageBox.Show(
                "Chiudere del tutto Personal Automation Tool?\n\n" +
                "Smetterà di sorvegliare LOG & DUMP e le verifiche finché non verrà riaperto.",
                "Esci definitivamente",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question,
                MessageBoxResult.No);

            if (risposta == MessageBoxResult.Yes) Application.Current?.Shutdown();
        }
    }
}
