using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using PersonalAutomationTool.Sites.ImcFiorenza.Condivisi;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Pagine
{
    /// <summary>Chi riceve un tipo di mail; il contesto è un <see cref="ElencoDestinatariViewModel"/>.</summary>
    public partial class SchedaDestinatariView : UserControl
    {
        public static readonly DependencyProperty IndicatoreProperty = DependencyProperty.Register(nameof(Indicatore), typeof(IndicatoreOrigine), typeof(SchedaDestinatariView));
        public static readonly DependencyProperty RicaricaCommandProperty = DependencyProperty.Register(nameof(RicaricaCommand), typeof(ICommand), typeof(SchedaDestinatariView));

        public SchedaDestinatariView()
        {
            InitializeComponent();
        }

        /// <summary>Da dove arriva l'elenco: SharePoint o questo PC.</summary>
        public IndicatoreOrigine? Indicatore { get => (IndicatoreOrigine?)GetValue(IndicatoreProperty); set => SetValue(IndicatoreProperty, value); }

        /// <summary>«Ricarica da SharePoint».</summary>
        public ICommand? RicaricaCommand { get => (ICommand?)GetValue(RicaricaCommandProperty); set => SetValue(RicaricaCommandProperty, value); }
    }
}
