using System.Windows;
using System.Windows.Controls;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Pagine
{
    /// <summary>La pagina d'apertura di IMC Fiorenza. Il contesto (<see cref="PanoramicaFiorenzaViewModel"/>) lo imposta il modulo del sito.</summary>
    public partial class PanoramicaFiorenzaView : UserControl
    {
        /// <summary>Sotto questa larghezza le due colonne diventano una.</summary>
        private const double LarghezzaDueColonne = 820;

        public PanoramicaFiorenzaView()
        {
            InitializeComponent();
        }

        private void Pagina_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            bool dueColonne = e.NewSize.Width >= LarghezzaDueColonne;
            ColonnaSpazio.Width = new GridLength(dueColonne ? 14 : 0);
            ColonnaDestra.Width = dueColonne ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
            Grid.SetRow(Destra, dueColonne ? 0 : 1);
            Grid.SetColumn(Destra, dueColonne ? 2 : 0);
        }
    }
}
