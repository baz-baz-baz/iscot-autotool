using System.Windows;

namespace PersonalAutomationTool.Sites.ImcAvMilano.Modules.PassaggioConsegne
{
    /// <summary>
    /// Dialog modale mostrato alla pressione di "Genera Mail": chiede lo stato del turno con tre
    /// pulsanti distinti invece di una ComboBox o di radio button, perché la scelta deve essere
    /// immediata e senza possibilità di lasciare un valore implicito selezionato per default.
    ///
    /// <para>
    /// Chiudere la finestra o premere "Annulla" lascia <see cref="StatoSelezionato"/> a <c>null</c> e
    /// <c>DialogResult</c> a <c>false</c>: <see cref="WpfStatoTurnoDialogService"/> lo traduce in un
    /// esito nullo, e <c>PassaggioConsegneViewModel.GeneraMailAsync</c> interrompe l'operazione senza
    /// generare né PDF né bozza.
    /// </para>
    ///
    /// <para>
    /// Con un suggerimento del Realtime (treni con verifiche in arrivo, §6.1-septuagies di PROJECT_MEMORY.md) il dialog
    /// li elenca e "Ci sono attività previste" è già scelta: pulsante predefinito, con il fuoco e il bordo marcato.
    /// Basta Invio; gli altri due restano a un clic.
    /// </para>
    /// </summary>
    public partial class StatoTurnoDialog : Window
    {
        public StatoTurno? StatoSelezionato { get; private set; }

        public StatoTurnoDialog(AttivitaPrevisteRealtime? suggerimento = null)
        {
            InitializeComponent();
            if (suggerimento is not { Treni.Count: > 0 }) return;

            RiquadroRealtime.Visibility = Visibility.Visible;
            TitoloRealtime.Text = suggerimento.Titolo;
            TreniRealtime.ItemsSource = suggerimento.Treni;

            BtnAttivitaPreviste.IsDefault = true;
            BtnAttivitaPreviste.BorderThickness = new Thickness(2);
            BtnAttivitaPreviste.BorderBrush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0xD3, 0x9E, 0x00));
            BtnAttivitaPreviste.Content = "Ci sono attività previste  ✓ suggerito dal Realtime";
            Loaded += (_, _) => BtnAttivitaPreviste.Focus();
        }

        private void NessunaAttivita_Click(object sender, RoutedEventArgs e) => Conferma(StatoTurno.NessunaAttivita);
        private void AttivitaPreviste_Click(object sender, RoutedEventArgs e) => Conferma(StatoTurno.AttivitaPreviste);
        private void AttivitaImminenti_Click(object sender, RoutedEventArgs e) => Conferma(StatoTurno.AttivitaImminentiOInCorso);

        private void Conferma(StatoTurno stato)
        {
            StatoSelezionato = stato;
            DialogResult = true;
            Close();
        }

        private void Annulla_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }
    }
}
