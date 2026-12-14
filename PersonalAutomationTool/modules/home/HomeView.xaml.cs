using System;
using System.Windows.Controls;

namespace PersonalAutomationTool.Modules.Home
{
    /// <summary>
    /// <see cref="IDisposable"/> perché il suo ViewModel tiene sottoscrizioni al bus degli eventi e il timer
    /// dell'orologio: <c>MainWindow</c> rilascia le viste in cache alla chiusura vera dell'applicazione
    /// (§6.1-quinquagies di PROJECT_MEMORY.md).
    /// </summary>
    public partial class HomeView : UserControl, IDisposable
    {
        public HomeView()
        {
            InitializeComponent();
        }

        /// <summary>
        /// La riga selezionata resta in vista anche quando la seleziona il programma: dalla Panoramica, un clic su un
        /// intervento apre questa pagina con quella cartella già selezionata.
        /// </summary>
        private void Griglia_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (sender is DataGrid griglia && griglia.SelectedItem is { } riga) griglia.ScrollIntoView(riga);
        }

        public void Dispose() => (DataContext as IDisposable)?.Dispose();
    }
}
