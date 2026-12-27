using System.Windows;
using System.Windows.Controls;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Pagine
{
    /// <summary>
    /// Sviluppo › Destinatari mail di IMC Fiorenza: chi riceve le «DDC &amp; Report» e chi le «Consegna materiale», in due schede separate, e quanti contatti
    /// ha la rubrica del cantiere. I destinatari di Milano sono altri, e qui non compaiono.
    /// </summary>
    public partial class DestinatariFiorenzaView : UserControl
    {
        public DestinatariFiorenzaView()
        {
            InitializeComponent();
        }

        /// <summary>Le due schede; null per toglierle, lasciando il sito.</summary>
        internal void Mostra(DestinatariFiorenzaViewModel? ddc, DestinatariConsegnaViewModel? consegna)
        {
            SchedaDestinatari.DataContext = ddc;
            SchedaConsegna.DataContext = consegna;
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
            SchedaRubrica.Visibility = Visibility.Visible;
        }
    }
}
