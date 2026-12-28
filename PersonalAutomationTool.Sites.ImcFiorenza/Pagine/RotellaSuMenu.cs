using System.Windows.Controls;
using System.Windows.Input;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Pagine
{
    /// <summary>
    /// La rotella sopra un menu chiuso fa scorrere la pagina: WPF cambierebbe la voce scelta, e in un documento o in una mail un valore cambiato per
    /// sbaglio non si nota.
    /// </summary>
    internal static class RotellaSuMenu
    {
        /// <param name="pagina">Null se la pagina non scorre: la voce non cambia lo stesso.</param>
        public static void Scorri(object menu, MouseWheelEventArgs e, ScrollViewer? pagina)
        {
            if (menu is not ComboBox { IsDropDownOpen: false }) return;
            e.Handled = true;
            pagina?.ScrollToVerticalOffset(pagina.VerticalOffset - e.Delta / 3.0);
        }
    }
}
