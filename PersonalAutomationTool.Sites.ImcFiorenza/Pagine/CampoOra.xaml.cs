using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Pagine
{
    /// <summary>
    /// Un orario «HH:MM» sulle 24 ore, uguale per tutti quelli della pagina «Interventi». <see cref="Ora"/> cambia appena l'orario è intero, o quando
    /// il campo si svuota: chi sta scrivendo non passa mai un orario a metà. Le regole sono in <see cref="MascheraOra"/>.
    /// </summary>
    public partial class CampoOra : UserControl
    {
        public static readonly DependencyProperty OraProperty = DependencyProperty.Register(nameof(Ora), typeof(string), typeof(CampoOra),
            new FrameworkPropertyMetadata(string.Empty, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (d, _) => ((CampoOra)d).Mostra()) { DefaultUpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged });

        public static readonly DependencyProperty ModificabileProperty = DependencyProperty.Register(nameof(Modificabile), typeof(bool), typeof(CampoOra), new PropertyMetadata(true));

        public CampoOra()
        {
            InitializeComponent();
            Mostra();
        }

        /// <summary>«08:30»; vuota se non c'è.</summary>
        public string Ora { get => (string)GetValue(OraProperty); set => SetValue(OraProperty, value); }

        /// <summary>Falso quando il valore lo calcola il programma: si legge soltanto.</summary>
        public bool Modificabile { get => (bool)GetValue(ModificabileProperty); set => SetValue(ModificabileProperty, value); }

        /// <summary>Un orario di prima che non si capisce si vede com'è, finché non se ne scrive uno.</summary>
        private void Mostra()
        {
            string testo = MascheraOra.Di(Ora ?? string.Empty) ?? Ora!;
            if (Casella.Text != testo) Casella.Text = testo;
        }

        private void Scrivi(string testo, int cursore, int selezionati = 0)
        {
            Casella.Text = testo;
            Casella.Select(cursore, selezionati);
            Passa(testo);
        }

        private void Passa(string testo)
        {
            if (testo == MascheraOra.Vuota) testo = string.Empty;
            else if (!MascheraOra.Intera(testo)) return;
            if (testo != (MascheraOra.Di(Ora ?? string.Empty) is { } attuale && attuale != MascheraOra.Vuota ? attuale : Ora)) SetCurrentValue(OraProperty, testo);
        }

        /// <summary>Le cifre selezionate si tolgono; il cursore resta dove cominciavano.</summary>
        private (string Testo, int Cursore) SenzaSelezione() => Casella.SelectionLength == 0 ? (Casella.Text, Casella.CaretIndex)
            : (MascheraOra.Cancella(Casella.Text, Casella.SelectionStart, Casella.SelectionStart + Casella.SelectionLength), Casella.SelectionStart);

        private void OnTesto(object sender, TextCompositionEventArgs e)
        {
            e.Handled = true;
            if (!Modificabile) return;
            foreach (char c in e.Text)
            {
                if (char.IsAsciiDigit(c))
                {
                    var (testo, cursore) = SenzaSelezione();
                    (testo, cursore) = MascheraOra.Cifra(testo, cursore, c);
                    Scrivi(testo, cursore);
                }
                else if (c is ':' or '.' or ',' && Casella.SelectionStart <= 2 && MascheraOra.Completa(Casella.Text) is var ore && ore != MascheraOra.Vuota)
                    Scrivi(ore[..3] + Casella.Text[3..], 3); // «8:» e «1:» sono le ore: si passa ai minuti
            }
        }

        private void OnTasto(object sender, KeyEventArgs e)
        {
            if (!Modificabile) return;
            var (testo, cursore) = SenzaSelezione();
            switch (e.Key)
            {
                case Key.Up:
                    Sposta(1);
                    break;
                case Key.Down:
                    Sposta(-1);
                    break;
                case Key.Back or Key.Delete when Casella.SelectionLength > 0:
                    Scrivi(testo, cursore);
                    break;
                case Key.Back when cursore > 0:
                    cursore = cursore == 3 ? 1 : cursore - 1;
                    Scrivi(MascheraOra.Cancella(testo, cursore, cursore + 1), cursore);
                    break;
                case Key.Delete when cursore < 5:
                    if (cursore == 2) cursore = 3;
                    Scrivi(MascheraOra.Cancella(testo, cursore, cursore + 1), cursore);
                    break;
                case Key.Space or Key.Back or Key.Delete:
                    break;
                default:
                    return;
            }
            e.Handled = true;
        }

        /// <summary>La parte regolata resta selezionata, come nell'orologio di Windows.</summary>
        private void Sposta(int passo)
        {
            bool minuti = Casella.SelectionStart > 2;
            Scrivi(MascheraOra.Sposta(Casella.Text, minuti, passo), minuti ? 3 : 0, 2);
        }

        private void OnSu(object sender, RoutedEventArgs e) => DalPulsante(1);

        private void OnGiu(object sender, RoutedEventArgs e) => DalPulsante(-1);

        private void DalPulsante(int passo)
        {
            if (!Casella.IsKeyboardFocused) Casella.Focus();
            Sposta(passo);
        }

        /// <summary>Il primo clic seleziona tutto, come arrivando con Tab: si scrive subito l'orario nuovo. Il secondo mette il cursore.</summary>
        private void OnClic(object sender, MouseButtonEventArgs e)
        {
            if (Casella.IsKeyboardFocusWithin || !Modificabile) return;
            Casella.Focus();
            e.Handled = true;
        }

        private void OnFuoco(object sender, KeyboardFocusChangedEventArgs e) => Casella.SelectAll();

        private void OnFuocoPerso(object sender, KeyboardFocusChangedEventArgs e)
        {
            if (!Modificabile) return;
            string testo = MascheraOra.Completa(Casella.Text);
            if (testo != Casella.Text) Casella.Text = testo;
            Passa(testo);
        }

        private void OnComando(object sender, ExecutedRoutedEventArgs e)
        {
            if (e.Command != ApplicationCommands.Cut || !Modificabile) return;
            Casella.Copy();
            var (testo, cursore) = SenzaSelezione();
            Scrivi(testo, cursore);
            e.Handled = true;
        }

        private void OnIncolla(object sender, DataObjectPastingEventArgs e)
        {
            e.CancelCommand();
            if (Modificabile && e.DataObject.GetData(DataFormats.UnicodeText) is string testo && MascheraOra.Di(testo) is { } ora && MascheraOra.Intera(ora)) Scrivi(ora, 5);
        }
    }
}
