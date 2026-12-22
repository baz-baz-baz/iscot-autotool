using System.Windows.Controls;

namespace PersonalAutomationTool.Sites.ImcAvMilano.Core.Condivisi
{
    /// <summary>L'origine di treni e mail nelle pagine di Sviluppo di Milano. Mostra <see cref="StatoDatiCondivisi.Predefinito"/>.</summary>
    public partial class OrigineDatiView : UserControl
    {
        public OrigineDatiView()
        {
            InitializeComponent();
            // Esplicito: la pagina che la ospita può avere un contesto suo.
            DataContext = StatoDatiCondivisi.Predefinito;
        }

        /// <summary>
        /// Falso fuori da Sviluppo: le modifiche locali si vedono, ma buttarle resta un comando dell'area protetta. Si imposta una
        /// volta sola, nello XAML della pagina.
        /// </summary>
        public bool ConSostituzione
        {
            get => LinkTreni.Parent is not null;
            set
            {
                if (value) return;
                TxtModificheTreni.Inlines.Remove(LinkTreni);
                TxtModificheMail.Inlines.Remove(LinkMail);
            }
        }
    }
}
