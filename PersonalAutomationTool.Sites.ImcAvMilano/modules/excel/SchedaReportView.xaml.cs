using System;
using System.Windows.Controls;

namespace PersonalAutomationTool.Sites.ImcAvMilano.Modules.Excel
{
    /// <summary>
    /// La scheda "Report Excel" del dettaglio di Interventi (§6.1-septuagies-quater di PROJECT_MEMORY.md).
    /// <see cref="IDisposable"/> perché il suo ViewModel tiene sottoscrizioni al bus degli eventi: la rilascia la pagina
    /// Interventi quando viene rilasciata.
    /// </summary>
    public partial class SchedaReportView : UserControl, IDisposable
    {
        private readonly ExcelViewModel _vm = new();

        public SchedaReportView()
        {
            InitializeComponent();
            DataContext = _vm;
        }

        /// <summary>Il report dell'intervento <paramref name="nomeCartella"/> (cartella madre in LOG &amp; DUMP); null per nessuno.</summary>
        public void MostraIntervento(string? nomeCartella) => _vm.MostraIntervento(nomeCartella);

        public void Dispose() => _vm.Dispose();
    }
}
