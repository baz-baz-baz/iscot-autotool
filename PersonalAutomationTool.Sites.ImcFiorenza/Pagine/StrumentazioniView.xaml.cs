using System.Windows.Controls;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Pagine
{
    /// <summary>Sviluppo › Strumentazioni di IMC Fiorenza. Il contesto è <see cref="StrumentazioniViewModel"/>.</summary>
    public partial class StrumentazioniView : UserControl
    {
        public StrumentazioniView()
        {
            InitializeComponent();
            // Mentre la scheda era altrove può essere passato un giorno: le scadenze si ricalcolano quando torna a video.
            IsVisibleChanged += (_, e) => { if (e.NewValue is true) (DataContext as StrumentazioniViewModel)?.Rileggi(); };
        }
    }
}
