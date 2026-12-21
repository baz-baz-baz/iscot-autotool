using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace PersonalAutomationTool.Sites.ImcAvMilano.Modules.Home.Rete
{
    /// <summary>
    /// Finestra di configurazione in stile FileZilla per il pulsante "LOG e DUMP in rete":
    /// protocollo, host, porta (vuota = standard), tipo di accesso, utente e password.
    /// <para>
    /// Tutti i campi nascono vuoti: i valori arrivano solo dall'utente e vengono salvati con
    /// <see cref="ConfigurazioneReteStore"/> (file locale cifrato), mai nel programma.
    /// "Testa connessione" esegue login, elenco della directory iniziale e disconnessione, senza
    /// scrivere nulla sul server.
    /// </para>
    /// </summary>
    public partial class ImpostazioniReteDialog : Window
    {
        private readonly ConfigurazioneReteStore _store;

        /// <summary>Configurazione salvata al momento dell'apertura (o dell'ultimo salvataggio).</summary>
        private ConfigurazioneRete? _salvata;

        /// <summary>Impronta approvata durante un test, valida solo per lo stesso server (<see cref="ConfigurazioneRete.ChiaveServer"/>).</summary>
        private (string ChiaveServer, string Impronta)? _improntaApprovataNelTest;

        public ImpostazioniReteDialog(ConfigurazioneReteStore store, string? avviso = null)
        {
            InitializeComponent();
            _store = store ?? throw new ArgumentNullException(nameof(store));

            CmbProtocollo.ItemsSource = Enum.GetValues<ProtocolloRete>()
                .Select(p => new KeyValuePair<ProtocolloRete, string>(p, ConfigurazioneRete.Etichetta(p)))
                .ToList();

            if (_store.TryCarica(out var salvata, out var errore))
            {
                _salvata = salvata;
            }
            else if (errore is not null)
            {
                avviso = avviso is null ? errore : $"{avviso}\n{errore}";
            }

            MostraAvviso(avviso);
            Compila(_salvata ?? new ConfigurazioneRete());
        }

        private void MostraAvviso(string? avviso)
        {
            TxtAvviso.Text = avviso ?? string.Empty;
            PannelloAvviso.Visibility = string.IsNullOrWhiteSpace(avviso) ? Visibility.Collapsed : Visibility.Visible;
        }

        private void Compila(ConfigurazioneRete configurazione)
        {
            CmbProtocollo.SelectedValue = configurazione.Protocollo;
            TxtHost.Text = configurazione.Host;
            TxtPorta.Text = configurazione.Porta?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
            CmbTipoAccesso.SelectedIndex = 0;
            TxtUtente.Text = configurazione.Utente;
            PwdPassword.Password = configurazione.Password;
            AggiornaSuggerimenti();
        }

        private ProtocolloRete ProtocolloSelezionato =>
            CmbProtocollo.SelectedValue is ProtocolloRete protocollo ? protocollo : ProtocolloRete.Sftp;

        /// <summary>Configurazione dai campi, con l'impronta già approvata solo se riguarda lo stesso server.</summary>
        private ConfigurazioneRete LeggiCampi()
        {
            int? porta = null;
            string testoPorta = TxtPorta.Text.Trim();
            if (testoPorta.Length > 0)
            {
                // -1 fa fallire ConfigurazioneRete.Valida() con il messaggio sulla porta.
                porta = int.TryParse(testoPorta, NumberStyles.None, CultureInfo.InvariantCulture, out int numero) ? numero : -1;
            }

            var configurazione = new ConfigurazioneRete
            {
                Protocollo = ProtocolloSelezionato,
                Host = TxtHost.Text.Trim(),
                Porta = porta,
                Utente = TxtUtente.Text.Trim(),
                Password = PwdPassword.Password
            };

            string? impronta = null;
            if (_improntaApprovataNelTest is { } approvata && approvata.ChiaveServer == configurazione.ChiaveServer)
                impronta = approvata.Impronta;
            else if (_salvata is not null && _salvata.ChiaveServer == configurazione.ChiaveServer)
                impronta = _salvata.ImprontaServer;

            return configurazione with { ImprontaServer = impronta };
        }

        private void AggiornaSuggerimenti()
        {
            if (TxtSuggerimentoPorta is null || TxtAvvisoFtp is null) return; // durante InitializeComponent

            ProtocolloRete protocollo = ProtocolloSelezionato;
            TxtSuggerimentoPorta.Text = $"Porta vuota = standard del protocollo ({ConfigurazioneRete.PortaPredefinita(protocollo)})";
            TxtAvvisoFtp.Visibility = protocollo == ProtocolloRete.Ftp ? Visibility.Visible : Visibility.Collapsed;
        }

        private void CmbProtocollo_SelectionChanged(object sender, SelectionChangedEventArgs e) => AggiornaSuggerimenti();

        private void TxtPorta_PreviewTextInput(object sender, TextCompositionEventArgs e) =>
            e.Handled = !e.Text.All(char.IsAsciiDigit);

        private void TxtPorta_Pasting(object sender, DataObjectPastingEventArgs e)
        {
            if (e.DataObject.GetData(typeof(string)) is not string testo || !testo.Trim().All(char.IsAsciiDigit))
                e.CancelCommand();
        }

        private void BtnSalva_Click(object sender, RoutedEventArgs e)
        {
            ConfigurazioneRete configurazione = LeggiCampi();
            string? errore = configurazione.Valida();
            if (errore is not null)
            {
                MessageBox.Show(this, errore, "Dati mancanti", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            try
            {
                _store.Salva(configurazione);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, $"Impossibile salvare le impostazioni:\n{ex.Message}", "Errore", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            _salvata = configurazione;
            MessageBox.Show(this, "Impostazioni salvate solo su questo PC.", "Salvataggio completato", MessageBoxButton.OK, MessageBoxImage.Information);
            DialogResult = true;
        }

        private async void BtnTesta_Click(object sender, RoutedEventArgs e)
        {
            ConfigurazioneRete configurazione = LeggiCampi();
            string? errore = configurazione.Valida();
            if (errore is not null)
            {
                MessageBox.Show(this, errore, "Dati mancanti", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var servizio = new CaricamentoReteService(CaricamentoReteLog.Predefinito());

            // Chiamata dal thread della connessione: la domanda va posta sul thread dell'interfaccia.
            bool Approva(IdentitaServer identita) => Dispatcher.Invoke(() =>
            {
                bool approvata = ApprovazioneIdentitaServer.Chiedi(this, configurazione, identita);
                if (approvata)
                    _improntaApprovataNelTest = (configurazione.ChiaveServer, identita.Impronta);
                return approvata;
            });

            Overlay.IsBusy = true;
            EsitoTestConnessione esito;
            try
            {
                esito = await Task.Run(() => servizio.TestaConnessione(configurazione, Approva));
            }
            finally
            {
                Overlay.IsBusy = false;
            }

            if (esito.Riuscito)
            {
                string salvataggio = _improntaApprovataNelTest is not null && _salvata?.ImprontaServer != _improntaApprovataNelTest.Value.Impronta
                    ? "\n\nPremere \"Salva localmente\" per ricordare anche l'identità del server appena approvata."
                    : string.Empty;

                MessageBox.Show(this,
                    $"Connessione riuscita.\n\nCartella iniziale: {esito.DirectoryIniziale}\nElementi presenti: {esito.ElementiPresenti}\n\n" +
                    $"Nessun file è stato scritto sul server.{salvataggio}",
                    "Test connessione", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            else
            {
                MessageBox.Show(this, $"Connessione non riuscita:\n{esito.Errore}", "Test connessione", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void BtnCancella_Click(object sender, RoutedEventArgs e)
        {
            var conferma = MessageBox.Show(this,
                "Eliminare le impostazioni di connessione salvate su questo PC?\n\n" +
                "Viene cancellato solo il file locale: sul server non viene modificato nulla.",
                "Cancella dati salvati", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
            if (conferma != MessageBoxResult.Yes) return;

            try
            {
                _store.Cancella();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, $"Impossibile eliminare le impostazioni:\n{ex.Message}", "Errore", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            _salvata = null;
            _improntaApprovataNelTest = null;
            Compila(new ConfigurazioneRete());
            MostraAvviso(null);
            MessageBox.Show(this, "Impostazioni di connessione eliminate da questo PC.", "Cancella dati salvati", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private void BtnChiudi_Click(object sender, RoutedEventArgs e) => Close();
    }
}
