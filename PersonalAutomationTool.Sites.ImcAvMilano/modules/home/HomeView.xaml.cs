using System;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace PersonalAutomationTool.Sites.ImcAvMilano.Modules.Home
{
    /// <summary>
    /// La pagina Interventi a pannello unico (§6.1-septuagies-quater di PROJECT_MEMORY.md): lista a sinistra, dettaglio
    /// con quattro schede a destra. <see cref="IDisposable"/> perché il suo ViewModel tiene sottoscrizioni al bus e il
    /// timer dell'orologio, e la scheda Report Excel le sue: <c>MainWindow</c> rilascia le viste in cache alla chiusura
    /// vera dell'applicazione (§6.1-quinquagies).
    /// </summary>
    public partial class HomeView : UserControl, IDisposable
    {
        public HomeView()
        {
            InitializeComponent();
            if (DataContext is HomeViewModel vm) vm.PropertyChanged += Vm_PropertyChanged;
            SizeChanged += (_, e) => Disponi(e.NewSize.Width < LarghezzaStretta);
        }

        /// <summary>Sotto questa larghezza (la finestra al minimo, o quasi) la pagina si stringe.</summary>
        internal const double LarghezzaStretta = 1000;

        private bool? _stretta;

        /// <summary>
        /// Pagina stretta: lista più sottile, pulsanti dell'intestazione e dei PDF sotto il testo invece che accanto,
        /// linguette senza icona, le due card di "Archivio e rete" una sotto l'altra. Così niente esce dal bordo e il
        /// titolo dell'intervento resta leggibile.
        /// </summary>
        private void Disponi(bool stretta)
        {
            if (_stretta == stretta) return;
            _stretta = stretta;

            ColonnaLista.Width = new GridLength(stretta ? 250 : 330);

            DockPanel.SetDock(AzioniIntestazione, stretta ? Dock.Bottom : Dock.Right);
            AzioniIntestazione.HorizontalAlignment = stretta ? HorizontalAlignment.Left : HorizontalAlignment.Stretch;
            AzioniIntestazione.Margin = stretta ? new Thickness(0, 12, 0, 0) : new Thickness(12, 0, 0, 0);

            DockPanel.SetDock(AzioniPdf, stretta ? Dock.Bottom : Dock.Right);
            AzioniPdf.HorizontalAlignment = stretta ? HorizontalAlignment.Left : HorizontalAlignment.Stretch;
            AzioniPdf.Margin = stretta ? new Thickness(0, 12, 0, 0) : new Thickness(12, 0, 0, 0);

            Resources["VisibilitaIconeSchede"] = stretta ? Visibility.Collapsed : Visibility.Visible;
            Resources["VisibilitaTestiPassi"] = stretta ? Visibility.Collapsed : Visibility.Visible;
            foreach (var scheda in Schede.Items.OfType<TabItem>())
            {
                if (stretta)
                {
                    scheda.Padding = new Thickness(8, 9, 8, 9);
                    scheda.FontSize = 12.5;
                }
                else
                {
                    scheda.ClearValue(PaddingProperty);
                    scheda.ClearValue(FontSizeProperty);
                }
            }

            Grid.SetColumnSpan(CardZip, stretta ? 3 : 1);
            Grid.SetRow(CardRete, stretta ? 1 : 0);
            Grid.SetColumn(CardRete, stretta ? 0 : 2);
            Grid.SetColumnSpan(CardRete, stretta ? 3 : 1);
            CardRete.Margin = stretta ? new Thickness(0, 14, 0, 0) : new Thickness(0);
        }

        /// <summary>"Nuovo intervento" dell'intestazione: lo apre la finestra, che sa dove si trova la pagina.</summary>
        public event EventHandler? NuovoInterventoRichiesto;

        private HomeViewModel? Vm => DataContext as HomeViewModel;

        private void Vm_PropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            switch (e.PropertyName)
            {
                case nameof(HomeViewModel.SelectedItem):
                    ScorrimentoDettaglio.ScrollToTop();
                    AggiornaReport();
                    break;
                case nameof(HomeViewModel.SchedaAttiva):
                    AggiornaReport();
                    break;
                case nameof(HomeViewModel.CambioTicketAperto) when Vm?.CambioTicketAperto == true:
                    Dispatcher.BeginInvoke(() => TxtTicket1.Focus(), System.Windows.Threading.DispatcherPriority.Input);
                    break;
            }
        }

        /// <summary>
        /// Il report si legge solo con la scheda Report Excel aperta: aprirlo costa (Excel legge il file), e chi lavora sui
        /// PDF o sulle email non ne ha bisogno.
        /// </summary>
        private void AggiornaReport()
        {
            if (Vm is { SchedaAttiva: SchedaIntervento.Report } vm)
                SchedaReport.MostraIntervento(vm.SelectedItem?.TipoTreno);
        }

        /// <summary>
        /// La voce selezionata resta in vista anche quando la seleziona il programma: dalla Panoramica, un clic su un
        /// intervento apre questa pagina con quell'intervento già aperto.
        /// </summary>
        private void Lista_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (sender is ListBox lista && lista.SelectedItem is { } voce) lista.ScrollIntoView(voce);
        }

        /// <summary>Il menu "Modifica" sotto il suo pulsante, con i comandi della pagina.</summary>
        private void Modifica_Click(object sender, RoutedEventArgs e)
        {
            MenuModifica.DataContext = DataContext;
            MenuModifica.PlacementTarget = BtnModifica;
            MenuModifica.Placement = PlacementMode.Bottom;
            MenuModifica.IsOpen = true;
        }

        private void NuovoIntervento_Click(object sender, RoutedEventArgs e) => NuovoInterventoRichiesto?.Invoke(this, EventArgs.Empty);

        public void Dispose()
        {
            if (Vm is { } vm)
            {
                vm.PropertyChanged -= Vm_PropertyChanged;
                vm.Dispose();
            }
            SchedaReport.Dispose();
        }
    }
}
