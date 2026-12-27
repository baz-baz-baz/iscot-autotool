using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using PersonalAutomationTool.Sites.ImcFiorenza.Componenti;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Pagine
{
    /// <summary>La pagina «Consegna materiale»; il contesto è <see cref="ConsegnaMaterialeViewModel"/>.</summary>
    public partial class ConsegnaMaterialeView : UserControl
    {
        /// <summary>Sotto questa larghezza di pagina l'anteprima va sotto il modulo invece che accanto.</summary>
        private const double LarghezzaDueColonne = 1000;

        private bool _dueColonne = true;

        public ConsegnaMaterialeView()
        {
            InitializeComponent();
            DataContextChanged += (_, e) =>
            {
                if (e.OldValue is ConsegnaMaterialeViewModel prima) prima.Aggiunta -= Riga_Aggiunta;
                if (e.NewValue is ConsegnaMaterialeViewModel adesso) adesso.Aggiunta += Riga_Aggiunta;
            };
            // Si passa a un'altra pagina: ciò che si è scritto va su disco.
            IsVisibleChanged += (_, e) => { if (e.NewValue is false) (DataContext as ConsegnaMaterialeViewModel)?.Conserva(); };
            CardAnteprima.SizeChanged += (_, _) => SeguiScorrimento(); // cresce senza che la pagina cambi misura
        }

        private void Pagina_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            _dueColonne = e.NewSize.Width >= LarghezzaDueColonne;
            ColonnaSpazio.Width = new GridLength(_dueColonne ? 20 : 0);
            ColonnaAnteprima.Width = new GridLength(_dueColonne ? Math.Clamp(Math.Round(e.NewSize.Width * 0.36), 390, 560) : 0);
            Grid.SetRow(CardAnteprima, _dueColonne ? 0 : 1);
            Grid.SetColumn(CardAnteprima, _dueColonne ? 2 : 0);
            SeguiScorrimento();
        }

        private void Pagina_ScrollChanged(object sender, ScrollChangedEventArgs e)
        {
            if (ReferenceEquals(e.OriginalSource, Scorrimento)) SeguiScorrimento();
        }

        private void Riprendi_Click(object sender, RoutedEventArgs e)
        {
            (MenuRiprendi.DataContext, MenuRiprendi.PlacementTarget, MenuRiprendi.Placement) = (DataContext, BtnRiprendi, PlacementMode.Bottom);
            MenuRiprendi.IsOpen = true;
        }

        /// <summary>L'anteprima resta in vista mentre si scende lungo il modulo, senza uscirne in fondo.</summary>
        private void SeguiScorrimento()
        {
            const double Margine = 12;
            double inizio = Modulo.TranslatePoint(default, Pagina).Y + Pagina.Margin.Top;
            Spostamento.Y = _dueColonne ? Math.Clamp(Scorrimento.VerticalOffset - inizio + Margine, 0, Math.Max(0, Modulo.ActualHeight - CardAnteprima.ActualHeight)) : 0;
        }

        /// <summary>Il cursore va nella riga nuova: sul nome, o sul S/N se il resto arriva dal catalogo.</summary>
        private void Riga_Aggiunta(RigaMaterialeViewModel riga, bool dalCatalogo) => Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            if (ElencoRighe.ItemContainerGenerator.ContainerFromItem(riga) is ContentPresenter { ContentTemplate: { } modello } riquadro)
                (modello.FindName(dalCatalogo ? "TxtSn" : "TxtNome", riquadro) as TextBox)?.Focus();
        });

        private void OnRotellaSuMenu(object sender, MouseWheelEventArgs e) => RotellaSuMenu.Scorri(sender, e, Scorrimento);

        /// <summary>
        /// Si sceglie l'altro catalogo mentre si sta cercando: il cursore resta nel campo, e lo stesso testo si cerca lì. Lasciandolo, il testo si perderebbe, o
        /// diventerebbe un pezzo del catalogo di prima.
        /// </summary>
        private void OnCatalogoPremuto(object sender, MouseButtonEventArgs e)
        {
            if (DataContext is not ConsegnaMaterialeViewModel { Catalogo.HaTesto: true } vm || e.OriginalSource is not DependencyObject premuto ||
                ItemsControl.ContainerFromElement(LstFamiglie, premuto) is not ListBoxItem { DataContext: Opzione<FamigliaTreni> famiglia }) return;
            vm.Famiglia = famiglia;
            e.Handled = true;
        }

        /// <summary>Allegati lasciati ovunque sulla pagina, anche sopra un campo.</summary>
        private void Pagina_DragOver(object sender, DragEventArgs e)
        {
            if (DataContext is ConsegnaMaterialeViewModel { Modificabile: true }) FileLasciati.Accetta(e);
            else (e.Effects, e.Handled) = (DragDropEffects.None, true);
        }

        private void Pagina_Drop(object sender, DragEventArgs e)
        {
            if (DataContext is ConsegnaMaterialeViewModel { Modificabile: true } vm && FileLasciati.Prendi(e) is { Count: > 0 } file) vm.Allega(file);
        }

        /// <summary>Tolto un pezzo, sotto il puntatore c'è il pulsante di quello dopo: il secondo clic di un doppio clic non deve toglierlo.</summary>
        private void OnGiaConsegnatoPremuto(object sender, MouseButtonEventArgs e) => e.Handled = e.ClickCount > 1;
    }
}
