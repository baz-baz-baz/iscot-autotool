using System;
using System.Windows;
using System.Windows.Controls;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Pagine
{
    /// <summary>
    /// La pagina «Interventi»; il contesto è <see cref="InterventiViewModel"/>. Tornando sulla finestra, per esempio dopo aver firmato la DDC in un
    /// altro programma, riguarda che cosa c'è nella cartella del treno: nessun controllo a intervalli.
    /// </summary>
    public partial class InterventiView : UserControl
    {
        private Window? _finestra;

        public InterventiView()
        {
            InitializeComponent();
            Loaded += (_, _) =>
            {
                if (_finestra is not null || Window.GetWindow(this) is not { } finestra) return;
                _finestra = finestra;
                finestra.Activated += Finestra_Activated;
            };
            Unloaded += (_, _) =>
            {
                if (_finestra is not null) _finestra.Activated -= Finestra_Activated;
                _finestra = null;
            };
        }

        /// <summary>Quale intervento è a video lo dice solo la riga accesa: scelto dalla Panoramica o da una notifica, la si porta in vista.</summary>
        private void Interventi_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (LstInterventi.SelectedItem is { } scelto) LstInterventi.ScrollIntoView(scelto);
        }

        private void Finestra_Activated(object? sender, EventArgs e) => _ = (DataContext as InterventiViewModel)?.AggiornaStatoAsync();

        private void Pagina_DragOver(object sender, DragEventArgs e) => FileLasciati.Accetta(e);

        private void Pagina_Drop(object sender, DragEventArgs e)
        {
            if (FileLasciati.Prendi(e) is { Count: > 0 } file) _ = (DataContext as InterventiViewModel)?.AggiungiFileAsync(file);
        }
    }
}
