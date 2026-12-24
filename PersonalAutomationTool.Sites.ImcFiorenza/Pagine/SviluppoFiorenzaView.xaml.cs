using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using PersonalAutomationTool.Sites.ImcFiorenza.Condivisi;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Pagine
{
    /// <summary>
    /// La pagina Sviluppo di IMC Fiorenza: bloccata finché non si scrive la password di Fiorenza, poi il database dei treni, gli
    /// strumenti di misura e i destinatari mail del cantiere. Lasciare la pagina, o nascondere la finestra, la blocca. Il contesto è <see cref="SbloccoSviluppoFiorenza"/>.
    /// </summary>
    public partial class SviluppoFiorenzaView : UserControl
    {
        private SbloccoSviluppoFiorenza? _stato;

        public SviluppoFiorenzaView()
        {
            InitializeComponent();

            DataContextChanged += (_, e) =>
            {
                if (_stato is not null) _stato.PropertyChanged -= Stato_PropertyChanged;
                _stato = e.NewValue as SbloccoSviluppoFiorenza;
                if (_stato is not null) _stato.PropertyChanged += Stato_PropertyChanged;
                AggiornaContenuto();
            };

            // La password si chiede a ogni ingresso.
            IsVisibleChanged += (_, e) =>
            {
                if (e.NewValue is false) _stato?.Blocca();
                else if (_stato is { Sbloccato: false }) MettiFocusPassword();
            };
        }

        private void Stato_PropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(SbloccoSviluppoFiorenza.Sbloccato)) AggiornaContenuto();
        }

        private void AggiornaContenuto()
        {
            if (_stato is { Sbloccato: true }) return;

            TxtPassword.Clear();
            if (IsVisible) MettiFocusPassword();
        }

        private void MettiFocusPassword() =>
            Dispatcher.BeginInvoke(() => TxtPassword.Focus(), DispatcherPriority.Input);

        private void Sblocca_Click(object sender, RoutedEventArgs e) => ProvaSblocco();

        private void TxtPassword_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            ProvaSblocco();
        }

        private void ProvaSblocco()
        {
            if (_stato is null) return;
            if (_stato.Sblocca(TxtPassword.Password)) return;

            TxtPassword.Clear();
            TxtPassword.Focus();
        }

        private void TxtPassword_PasswordChanged(object sender, RoutedEventArgs e)
        {
            if (TxtPassword.Password.Length > 0) _stato?.DimenticaErrore();
        }

        /// <summary>Da dove vengono treni e mail, in cima a tutte e due le schede.</summary>
        internal void MostraOrigine(StatoDatiCondivisi condivisi)
        {
            Database.OrigineDati.DataContext = condivisi;
            Destinatari.OrigineDati.DataContext = condivisi;
        }

        /// <summary>Il database del cantiere non è disponibile: al posto della tabella, il motivo.</summary>
        internal void DatabaseAssente(string motivo)
        {
            Database.Visibility = Visibility.Collapsed;
            PannelloDatabaseAssente.Visibility = Visibility.Visible;
            TxtDatabaseAssente.Text = motivo;
            Strumentazioni.Visibility = Visibility.Collapsed;
        }

        /// <summary>Ciò che andrebbe perso lasciando IMC Fiorenza: le celle modificate e non salvate di Database. Null se nulla.</summary>
        internal string? ModificheNonSalvate() =>
            Database.HaModifichePendenti() ? "modifiche non salvate in Sviluppo › Database" : null;

        /// <summary>Lasciando il sito: i contesti si staccano, la pagina non tiene più vivo lo stato di sblocco.</summary>
        internal void Stacca()
        {
            Database.Scollega();
            Destinatari.OrigineDati.DataContext = null;
            Destinatari.DataContext = null;
            Strumentazioni.DataContext = null;
            if (_stato is not null) _stato.PropertyChanged -= Stato_PropertyChanged;
            _stato = null;
            DataContext = null;
        }
    }
}
