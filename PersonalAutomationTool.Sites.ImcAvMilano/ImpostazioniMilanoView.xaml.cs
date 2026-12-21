using System.Windows.Controls;

namespace PersonalAutomationTool.Sites.ImcAvMilano
{
    /// <summary>
    /// La sezione di IMC AV Milano nella pagina Impostazioni della shell. Il contesto (<see cref="CorniceMilano"/>) lo
    /// imposta il modulo del sito; la sezione si crea di nuovo a ogni apertura delle Impostazioni.
    /// </summary>
    public partial class ImpostazioniMilanoView : UserControl
    {
        public ImpostazioniMilanoView()
        {
            InitializeComponent();
        }
    }
}
