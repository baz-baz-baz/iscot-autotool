using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Pagine
{
    /// <summary>La pagina «Nuovo intervento»; il contesto è <see cref="NuovoInterventoViewModel"/>.</summary>
    public partial class NuovoInterventoView : UserControl
    {
        /// <summary>Sotto questa larghezza di pagina l'anteprima va sotto il modulo invece che accanto.</summary>
        private const double LarghezzaDueColonne = 1000;

        public NuovoInterventoView()
        {
            InitializeComponent();
        }

        private void Pagina_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            bool dueColonne = e.NewSize.Width >= LarghezzaDueColonne;
            ColonnaSpazio.Width = new GridLength(dueColonne ? 20 : 0);
            ColonnaAnteprima.Width = new GridLength(dueColonne ? Math.Clamp(Math.Round(e.NewSize.Width * 0.31), 390, 480) : 0);
            RigaSpazio.Height = new GridLength(dueColonne ? 0 : 20);
            Grid.SetRow(CardAnteprima, dueColonne ? 0 : 2);
            Grid.SetColumn(CardAnteprima, dueColonne ? 2 : 0);
        }

        /// <summary>Un ordine di lavoro lasciato ovunque sulla pagina, anche sopra un campo.</summary>
        private void Pagina_DragOver(object sender, DragEventArgs e) => FileLasciati.Accetta(e);

        private void Pagina_Drop(object sender, DragEventArgs e)
        {
            if (FileLasciati.Prendi(e) is { Count: > 0 } file) (DataContext as NuovoInterventoViewModel)?.CompilaDaOrdini(file);
        }

        /// <summary>Aperti i campi del secondo ticket, il cursore è già nel primo. Il clic arriva prima del comando che li mostra.</summary>
        private void SecondoTicket_Click(object sender, RoutedEventArgs e) =>
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => { if (TxtTicket2.IsVisible) TxtTicket2.Focus(); });
    }
}
