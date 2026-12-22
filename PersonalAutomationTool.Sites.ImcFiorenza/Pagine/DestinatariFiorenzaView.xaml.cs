using System.Windows;
using System.Windows.Controls;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Pagine
{
    /// <summary>
    /// Sviluppo › Destinatari mail di IMC Fiorenza: da dove viene la rubrica del cantiere e quanti contatti ha. Spiega che i
    /// destinatari per azione di Fiorenza non ci sono ancora e non sono quelli di Milano. Non legge né scrive file.
    /// </summary>
    public partial class DestinatariFiorenzaView : UserControl
    {
        public DestinatariFiorenzaView()
        {
            InitializeComponent();
        }

        /// <summary>Quanti contatti ha adesso la rubrica del cantiere.</summary>
        internal void MostraRubrica(long contatti)
        {
            TxtRubrica.Text = (contatti switch
            {
                0 => "La rubrica di IMC Fiorenza è vuota.",
                1 => "La rubrica di IMC Fiorenza ha 1 contatto.",
                _ => $"La rubrica di IMC Fiorenza ha {contatti} contatti.",
            }) + " Si consulta e si modifica in Database, tabella «indirizzi_email».";
            TxtRubrica.Visibility = Visibility.Visible;
        }
    }
}
