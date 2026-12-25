using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using PersonalAutomationTool.Sites.ImcFiorenza.Documenti;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Pagine
{
    /// <summary>La pagina in cui si compila un documento; tutto ciò che fa è in <see cref="DocumentoViewModel"/>.</summary>
    public partial class DocumentoView : UserControl
    {
        public DocumentoView()
        {
            InitializeComponent();
        }

        /// <summary>Passando a un altro campo o a un pulsante; non quando è la finestra a perdere il fuoco, perché si sta ancora scrivendo.</summary>
        private void OnCampoLasciato(object sender, KeyboardFocusChangedEventArgs e)
        {
            if (e.NewFocus is not null && sender is TextBox { DataContext: CampoViewModel campo }) (DataContext as DocumentoViewModel)?.Lasciato(campo);
        }

        /// <summary>
        /// La rotella sopra un menu chiuso fa scorrere la pagina: WPF cambierebbe la voce scelta, e su questi documenti un valore
        /// cambiato per sbaglio non si nota.
        /// </summary>
        private void OnRotellaSuMenu(object sender, MouseWheelEventArgs e)
        {
            if (sender is not ComboBox { IsDropDownOpen: false }) return;
            e.Handled = true;
            Scorrimento.ScrollToVerticalOffset(Scorrimento.VerticalOffset - e.Delta / 3.0);
        }
    }

    /// <summary>Il controllo con cui si compila un campo, secondo il suo tipo.</summary>
    public sealed class SceltaModelloCampo : DataTemplateSelector
    {
        public DataTemplate? Testo { get; set; }
        public DataTemplate? Casella { get; set; }
        public DataTemplate? Menu { get; set; }

        public override DataTemplate? SelectTemplate(object item, DependencyObject container) => (item as CampoViewModel)?.Campo.Tipo switch
        {
            TipoCampo.Casella => Casella,
            TipoCampo.Scelta => Menu,
            _ => Testo,
        };
    }
}
