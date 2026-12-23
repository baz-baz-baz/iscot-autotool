using System.Windows;
using System.Windows.Controls;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Pagine
{
    /// <summary>
    /// Il riquadro «Cartella work» nelle Impostazioni di IMC Fiorenza. Il contesto è un <see cref="CartellaWorkViewModel"/>; senza,
    /// il riquadro non si vede. Ogni volta che compare ricontrolla la cartella: può essere stata eliminata, o il disco scollegato.
    /// </summary>
    public partial class CartellaWorkView : UserControl
    {
        public CartellaWorkView()
        {
            InitializeComponent();
            Visibility = Visibility.Collapsed;
            DataContextChanged += (_, _) => Visibility = DataContext is CartellaWorkViewModel ? Visibility.Visible : Visibility.Collapsed;
            IsVisibleChanged += (_, e) =>
            {
                if (e.NewValue is true && DataContext is CartellaWorkViewModel work) _ = work.VerificaAsync();
            };
        }
    }
}
