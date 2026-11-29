using System;
using System.Windows.Controls;

namespace PersonalAutomationTool.Modules.Excel
{
    /// <summary>
    /// <see cref="IDisposable"/> perché il suo ViewModel tiene una sottoscrizione al bus degli eventi:
    /// <c>MainWindow</c> rilascia le viste in cache alla chiusura vera dell'applicazione
    /// (§6.1-quinquagies di PROJECT_MEMORY.md).
    /// </summary>
    public partial class ExcelView : UserControl, IDisposable
    {
        public ExcelView()
        {
            InitializeComponent();
            this.DataContext = new ExcelViewModel();
        }

        public void Dispose() => (DataContext as IDisposable)?.Dispose();
    }
}
