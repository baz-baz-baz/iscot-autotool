using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Componenti
{
    /// <summary>
    /// Il campo con cui si sceglie un apparato dal catalogo; che cosa succede lo decide <see cref="SceltaComponenteViewModel"/>, qui si traducono
    /// tasti, clic e fuoco. L'elenco non prende mai il fuoco: si continua a scrivere mentre è aperto.
    /// </summary>
    public partial class ComponentSearchPicker : UserControl
    {
        private const int RighePagina = 8;

        private Window? _finestra;

        public ComponentSearchPicker()
        {
            InitializeComponent();
            Unloaded += (_, _) => Stacca();
        }

        private SceltaComponenteViewModel? Modello => DataContext as SceltaComponenteViewModel;

        private void OnTasto(object sender, KeyEventArgs e)
        {
            if (Modello is not { } modello) return;
            switch (e.Key)
            {
                case Key.Down: modello.Sposta(1); break;
                case Key.Up: modello.Sposta(-1); break;
                case Key.PageDown when modello.Aperto: modello.Sposta(RighePagina); break;
                case Key.PageUp when modello.Aperto: modello.Sposta(-RighePagina); break;
                case Key.Enter: if (!modello.Conferma()) return; break;
                case Key.Escape: if (!modello.Annulla()) return; break;
                case Key.Tab: modello.Passa(); return; // il fuoco passa oltre da sé
                default: return;
            }
            e.Handled = true;
            if (e.Key is Key.Enter or Key.Escape && sender is TextBox campo) campo.CaretIndex = campo.Text.Length;
        }

        /// <summary>Entrando con la tastiera il testo è selezionato: scrivendo si cerca da capo. Con il campo vuoto si vede subito il catalogo.</summary>
        private void OnFuoco(object sender, KeyboardFocusChangedEventArgs e)
        {
            if (e.OldFocus is DependencyObject prima && Dentro(prima)) return;
            if (sender is TextBox campo && Mouse.LeftButton != MouseButtonState.Pressed) campo.SelectAll();
            if (Modello is { HaTesto: false } modello && e.OldFocus is not null) modello.Apri();
        }

        /// <summary>Si passa ad altro. Non quando è la finestra a perdere il fuoco, perché si sta ancora scrivendo: si chiude solo l'elenco.</summary>
        private void OnFuocoPerso(object sender, KeyboardFocusChangedEventArgs e)
        {
            if (Modello is not { } modello) return;
            if (e.NewFocus is null) modello.Aperto = false;
            else if (e.NewFocus is not DependencyObject nuovo || !Dentro(nuovo)) modello.Lasciato();
        }

        private bool Dentro(DependencyObject? elemento)
        {
            for (; elemento is not null; elemento = (elemento is Visual ? VisualTreeHelper.GetParent(elemento) : null) ?? LogicalTreeHelper.GetParent(elemento))
                if (ReferenceEquals(elemento, this)) return true;
            return false;
        }

        private void OnElenco(object sender, RoutedEventArgs e)
        {
            if (Modello is not { } modello) return;
            if (modello.Aperto)
            {
                modello.Aperto = false;
                return;
            }
            TxtNome.Focus();
            modello.Apri();
        }

        private void OnRigaPremuta(object sender, MouseButtonEventArgs e)
        {
            e.Handled = true;
            if (sender is ListBoxItem { DataContext: VoceComponente voce }) Modello?.ScegliCommand.Execute(voce);
        }

        private void OnRigaAccesa(object sender, SelectionChangedEventArgs e)
        {
            if (LstRisultati.SelectedItem is { } riga) LstRisultati.ScrollIntoView(riga);
        }

        // ------------------------------------------------------------------ elenco aperto

        private void OnTendinaAperta(object? sender, EventArgs e)
        {
            if (LstRisultati.SelectedItem is { } riga) LstRisultati.ScrollIntoView(riga);
            Stacca();
            if (Window.GetWindow(this) is not { } finestra) return;
            _finestra = finestra;
            finestra.PreviewMouseDown += OnMouseFuori;
            finestra.PreviewMouseWheel += OnMouseFuori;
            finestra.LocationChanged += OnFinestraMossa;
            finestra.Deactivated += OnFinestraMossa;
            finestra.SizeChanged += OnFinestraMossa;
        }

        private void OnTendinaChiusa(object? sender, EventArgs e) => Stacca();

        private void Stacca()
        {
            if (_finestra is not { } finestra) return;
            _finestra = null;
            finestra.PreviewMouseDown -= OnMouseFuori;
            finestra.PreviewMouseWheel -= OnMouseFuori;
            finestra.LocationChanged -= OnFinestraMossa;
            finestra.Deactivated -= OnFinestraMossa;
            finestra.SizeChanged -= OnFinestraMossa;
        }

        /// <summary>Un clic o la rotella altrove chiudono l'elenco e vanno dov'erano diretti: con StaysOpen="False" il primo clic andrebbe perso.</summary>
        private void OnMouseFuori(object sender, MouseEventArgs e)
        {
            if (!IsMouseOver && !LstRisultati.IsMouseOver && !Dentro(e.OriginalSource as DependencyObject)) Chiudi();
        }

        private void OnFinestraMossa(object? sender, EventArgs e) => Chiudi();

        private void Chiudi()
        {
            if (Modello is { } modello) modello.Aperto = false;
        }
    }
}
