using System.Windows.Controls;
using System.Windows.Input;

namespace PersonalAutomationTool.Sites.ImcFiorenza.TimbroFirma
{
    /// <summary>La scheda «Timbro e Firma (ISCOT)» delle Impostazioni. Il contesto è <see cref="TimbroFirmaViewModel"/>.</summary>
    public partial class TimbroFirmaView : UserControl
    {
        public TimbroFirmaView() => InitializeComponent();

        /// <summary>Invio salva il CID, come lasciando il campo.</summary>
        private void TxtCid_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Enter) return;
            TxtCid.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
            e.Handled = true;
        }
    }
}
