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

        public void Dispose() => (DataContext as IDisposable)?.Dispose();
    }
}
