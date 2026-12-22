using System.Windows;
using System.Windows.Controls;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Condivisi
{
    /// <summary>L'origine di treni e mail nelle pagine di Fiorenza. Il contesto è uno <see cref="StatoDatiCondivisi"/>.</summary>
    public partial class OrigineDatiView : UserControl
    {
        public OrigineDatiView()
        {
            InitializeComponent();
            Visibility = Visibility.Collapsed;
            DataContextChanged += (_, _) => Visibility = DataContext is StatoDatiCondivisi ? Visibility.Visible : Visibility.Collapsed;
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
