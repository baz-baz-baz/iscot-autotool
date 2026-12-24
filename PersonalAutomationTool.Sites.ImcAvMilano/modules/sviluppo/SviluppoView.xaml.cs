using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using PersonalAutomationTool.Sites.ImcAvMilano.Core;
using PersonalAutomationTool.Sites.ImcAvMilano.Modules.Database;
using PersonalAutomationTool.Sites.ImcAvMilano.Modules.DestinatariMail;
using PersonalAutomationTool.Sites.ImcAvMilano.Modules.Strumentazioni;
using PersonalAutomationTool.Shell.Infrastruttura;

namespace PersonalAutomationTool.Sites.ImcAvMilano.Modules.Sviluppo
{
    /// <summary>
    /// Pagina SVILUPPO della finestra principale (§6.1-septuagies-quater di PROJECT_MEMORY.md): password, poi
    /// DESTINATARI MAIL, DATABASE e STRUMENTAZIONI di IMC AV Milano in tre linguette. Il contesto (<see cref="SbloccoSviluppo"/>) lo imposta
    /// il modulo del sito.
    ///
    /// <para>
    /// <b>Le viste interne vivono quanto l'attivazione di IMC AV Milano</b>, nella cache di questa pagina, che a sua volta
    /// vive nella cache del modulo del sito: bloccare e sbloccare le ritrova com'erano, modifiche non salvate comprese (la
    /// lezione di §6.1-vicies-octies). Lasciando Milano la shell chiede conferma se ce ne sono. Si costruiscono alla prima apertura della loro linguetta: DATABASE apre una connessione
    /// SQLite, e non serve finché nessuno la guarda.
    /// </para>
    /// </summary>
    public partial class SviluppoView : UserControl, IDisposable
    {
        private readonly CacheViste _viste = new();
        private SbloccoSviluppo? _stato;

        public SviluppoView()
        {
            InitializeComponent();

            DataContextChanged += (_, e) =>
            {
                if (_stato is not null) _stato.PropertyChanged -= Stato_PropertyChanged;
                _stato = e.NewValue as SbloccoSviluppo;
                if (_stato is not null) _stato.PropertyChanged += Stato_PropertyChanged;
                AggiornaContenuto();
            };

            // Lasciare la pagina, o nascondere la finestra nell'area di notifica, la blocca: la password si chiede a
            // ogni ingresso. Le modifiche non salvate restano nelle viste in cache.
            IsVisibleChanged += (_, e) =>
            {
                if (e.NewValue is false) _stato?.Blocca();
                else if (_stato is { Sbloccato: false }) MettiFocusPassword();
            };
        }

        private void Stato_PropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(SbloccoSviluppo.Sbloccato)) AggiornaContenuto();
        }

        /// <summary>Sbloccata: la vista della linguetta scelta. Bloccata: campo vuoto e cursore pronto.</summary>
        private void AggiornaContenuto()
        {
            if (_stato is { Sbloccato: true })
            {
                MostraScheda();
                return;
            }

            TxtPassword.Clear();
            if (IsVisible) MettiFocusPassword();
        }

        private void MostraScheda()
        {
            if (_stato is not { Sbloccato: true }) return;
            if (TabDatabase.IsChecked == true)
                AreaSottomodulo.Content = _viste.Ottieni<DatabaseView>();
            else if (TabStrumentazioni.IsChecked == true)
                AreaSottomodulo.Content = _viste.Ottieni<StrumentazioniView>();
            else
                AreaSottomodulo.Content = _viste.Ottieni<DestinatariMailView>();
        }

        /// <summary>
        /// Ciò che andrebbe perso lasciando IMC AV Milano: le celle modificate e non salvate di DATABASE e lo strumento aperto in
        /// STRUMENTAZIONI, se le linguette sono state aperte. Null se nulla.
        /// </summary>
        internal string? ModificheNonSalvate() =>
            _viste.Trova<DatabaseView>() is { } database && database.HaModifichePendenti()
                ? "modifiche non salvate in Sviluppo › Database"
                : _viste.Trova<StrumentazioniView>() is { Modificato: true } ? "uno strumento non salvato in Sviluppo › Strumentazioni" : null;

        private void MettiFocusPassword() =>
            Dispatcher.BeginInvoke(() => TxtPassword.Focus(), DispatcherPriority.Input);

        private void Scheda_Checked(object sender, RoutedEventArgs e)
        {
            // Durante InitializeComponent la prima linguetta nasce già scelta, prima che l'area esista.
            if (AreaSottomodulo is null) return;
            MostraScheda();
        }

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

        /// <summary>L'errore sparisce appena si digita di nuovo, non quando la casella viene svuotata dopo un tentativo.</summary>
        private void TxtPassword_PasswordChanged(object sender, RoutedEventArgs e)
        {
            if (TxtPassword.Password.Length > 0) _stato?.DimenticaErrore();
        }

        /// <summary>Alla chiusura vera dell'applicazione: rilascia le viste interne (connessione SQLite di DATABASE).</summary>
        public void Dispose()
        {
            if (_stato is not null) _stato.PropertyChanged -= Stato_PropertyChanged;
            AreaSottomodulo.Content = null;
            _viste.Dispose();
        }
    }
}
