using System.Windows;
using System.Windows.Controls;

namespace PersonalAutomationTool.Sites.ImcAvMilano.Modules.Panoramica
{
    /// <summary>
    /// PANORAMICA: la pagina d'apertura (§6.1-sexagies-septies di PROJECT_MEMORY.md). Il contesto,
    /// <see cref="PanoramicaViewModel"/>, lo imposta <c>MainWindow</c>. Qui solo due cose: dire al ViewModel se la pagina
    /// è a video (lavora solo allora) e adattare la disposizione alla larghezza.
    /// </summary>
    public partial class PanoramicaView : UserControl
    {
        /// <summary>Sotto questa larghezza le due colonne del corpo diventano una.</summary>
        internal const double SogliaUnaColonna = 1100;

        /// <summary>Sotto questa larghezza gli indicatori vanno su due righe.</summary>
        internal const double SogliaIndicatoriSuDueRighe = 960;

        /// <summary>Sotto questa larghezza i pulsanti dell'intestazione vanno sotto il saluto e la colonna Ticket sparisce.</summary>
        internal const double SogliaStretta = 760;

        public PanoramicaView()
        {
            InitializeComponent();
            IsVisibleChanged += (_, _) => AnnunciaVisibilita();
            DataContextChanged += (_, _) => AnnunciaVisibilita();
            SizeChanged += (_, e) => Adatta(e.NewSize.Width);
            Adatta(SogliaUnaColonna);
        }

        private void AnnunciaVisibilita()
        {
            if (DataContext is PanoramicaViewModel vm) vm.InVista = IsVisible;
        }

        /// <summary>
        /// Disposizione per <paramref name="larghezza"/>: due colonne o una, indicatori su una riga o due, pulsanti
        /// dell'intestazione accanto al saluto o sotto. Nessun pulsante deve uscire dal bordo
        /// (<c>PanoramicaViewLayoutTests</c>).
        /// </summary>
        internal void Adatta(double larghezza)
        {
            bool unaColonna = larghezza < SogliaUnaColonna;
            Grid.SetColumn(PannelloDestro, unaColonna ? 0 : 1);
            Grid.SetRow(PannelloDestro, unaColonna ? 1 : 0);
            ColonnaDestra.Width = unaColonna ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
            PannelloSinistro.Margin = unaColonna ? new Thickness(0) : new Thickness(0, 0, 8, 0);
            PannelloDestro.Margin = unaColonna ? new Thickness(0) : new Thickness(8, 0, 0, 0);

            GrigliaIndicatori.Columns = larghezza < SogliaIndicatoriSuDueRighe ? 2 : 4;

            bool stretta = larghezza < SogliaStretta;
            DockPanel.SetDock(AzioniIntestazione, stretta ? Dock.Bottom : Dock.Right);
            AzioniIntestazione.Margin = stretta ? new Thickness(0, 12, 0, 0) : new Thickness(16, 0, 0, 0);
            Resources["LarghezzaColonnaTicket"] = stretta ? new GridLength(0) : new GridLength(150);
            Resources["VisibilitaColonnaTicket"] = stretta ? Visibility.Collapsed : Visibility.Visible;
        }
    }
}
