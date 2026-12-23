using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Shell;

namespace PersonalAutomationTool.Avvio
{
    /// <summary>Il primo avvio: scarica il programma, dice a che punto è e lo apre. Se non riesce, dice perché e permette di riprovare.</summary>
    internal sealed partial class FinestraScaricamento : Window
    {
        private const double Megabyte = 1024 * 1024;

        private readonly Installazione _installazione;
        private readonly CancellationTokenSource _chiusura = new();
        private int _decimi = -1;

        public FinestraScaricamento(Installazione installazione)
        {
            InitializeComponent();
            _installazione = installazione;
            Loaded += async (_, _) => await ScaricaEApriAsync();
            Closing += (_, _) => _chiusura.Cancel();
        }

        private async void Riprova_Click(object sender, RoutedEventArgs e) => await ScaricaEApriAsync();

        private void Chiudi_Click(object sender, RoutedEventArgs e) => Close();

        private async Task ScaricaEApriAsync()
        {
            Mostra("Scarico il programma", "Succede solo la prima volta su questo PC. Poi si aggiorna da solo.", "Annulla", TaskbarItemProgressState.Indeterminate);
            try
            {
                await Task.Run(() => _installazione.ScaricaAsync(Avanza, _chiusura.Token));

                Mostra("Apro il programma", "La prima apertura richiede qualche secondo in più.", null, TaskbarItemProgressState.Indeterminate);
                using Process? programma = Programma.Apri(_installazione.Eseguibile);
                // Finché il programma non è pronto questa finestra resta: altrimenti per alcuni secondi non si vedrebbe nulla.
                if (programma is not null) await Task.Run(() => AttendiPronto(programma));
                Close();
            }
            catch (OperationCanceledException)
            {
                // La finestra si sta chiudendo.
            }
            catch (ErroreInstallazione ex)
            {
                MostraErrore("Download non riuscito", ex.Message);
            }
            catch (Win32Exception ex)
            {
                MostraErrore("Il programma è scaricato, ma non si apre", ex.Message + "\n" + _installazione.Eseguibile);
            }
        }

        private static void AttendiPronto(Process programma)
        {
            try { programma.WaitForInputIdle(60_000); }
            catch (InvalidOperationException) { /* già chiuso: non c'è altro da aspettare */ }
        }

        /// <summary>Dal thread del download; la finestra si aggiorna a passi di un millesimo, non a ogni blocco letto.</summary>
        private void Avanza(long scaricati, long totali)
        {
            int decimi = (int)(scaricati * 1000 / totali);
            if (Interlocked.Exchange(ref _decimi, decimi) == decimi) return;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                Barra.IsIndeterminate = false;
                BarraApplicazioni.ProgressState = TaskbarItemProgressState.Normal;
                Barra.Value = BarraApplicazioni.ProgressValue = decimi / 1000d;
                Quantita.Text = $"{scaricati / Megabyte:0} di {totali / Megabyte:0} MB";
            }));
        }

        private void Mostra(string titolo, string testo, string? chiudi, TaskbarItemProgressState stato)
        {
            _decimi = -1;
            Titolo.Text = titolo;
            Testo.Text = testo;
            Quantita.Text = string.Empty;
            Barra.Visibility = Quantita.Visibility = Visibility.Visible;
            Barra.IsIndeterminate = true;
            BarraApplicazioni.ProgressState = stato;
            Riprova.Visibility = Visibility.Collapsed;
            Chiudi.Visibility = chiudi is null ? Visibility.Collapsed : Visibility.Visible;
            Chiudi.Content = chiudi;
        }

        private void MostraErrore(string titolo, string testo)
        {
            Mostra(titolo, testo, "Chiudi", TaskbarItemProgressState.Error);
            BarraApplicazioni.ProgressValue = 1;
            Barra.IsIndeterminate = false;
            Barra.Visibility = Quantita.Visibility = Visibility.Collapsed;
            Riprova.Visibility = Visibility.Visible;
            Riprova.Focus();
        }
    }
}
