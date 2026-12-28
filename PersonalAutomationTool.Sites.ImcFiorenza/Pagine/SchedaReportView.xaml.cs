using System.Windows.Controls;
using System.Windows.Input;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Pagine
{
    /// <summary>La scheda «Report Interventi» di un intervento. Il contesto è <see cref="ReportInterventiViewModel"/>.</summary>
    public partial class SchedaReportView : UserControl
    {
        public SchedaReportView() => InitializeComponent();

        /// <summary>A scorrere è il riquadro della pagina «Interventi» in cui sta la scheda.</summary>
        private void OnRotellaSuMenu(object sender, MouseWheelEventArgs e) => RotellaSuMenu.Scorri(sender, e, Parent as ScrollViewer);
    }
}
