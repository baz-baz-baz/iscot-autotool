using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using PersonalAutomationTool.Core;
using PersonalAutomationTool.Core.Cantieri;
using PersonalAutomationTool.Modules.Database;
using PersonalAutomationTool.Modules.DestinatariMail;
using PersonalAutomationTool.Modules.Fiorenza;

namespace PersonalAutomationTool.Modules.Sviluppo
{
    /// <summary>
    /// Pagina SVILUPPO della finestra principale (§6.1-septuagies-quater di PROJECT_MEMORY.md): password, poi
    /// DESTINATARI MAIL e DATABASE in due linguette. Il contesto (<see cref="SbloccoSviluppo"/>) lo imposta
    /// <c>MainWindow</c>.
    ///
    /// <para>
    /// <b>Le viste interne vivono quanto l'applicazione</b>, nella cache di questa pagina, che a sua volta vive nella
    /// cache della finestra: bloccare e sbloccare le ritrova com'erano, modifiche non salvate comprese (la lezione di
    /// §6.1-vicies-octies). Si costruiscono alla prima apertura della loro linguetta: DATABASE apre una connessione
    /// SQLite, e non serve finché nessuno la guarda.
    /// </para>
    ///
    /// <para>
    /// <b>Cantieri</b> (DESIGN_CANTIERI.md §7.7): DATABASE è la stessa per i due cantieri, perché i database sono in comune.
    /// DESTINATARI MAIL è del cantiere attivo: quelli di IMC AV Milano, o la pagina di IMC Fiorenza, che non ne ha ancora.
    /// Il cantiere lo comunica <c>MainWindow</c> con <see cref="ImpostaCantiere"/>.
    /// </para>
    /// </summary>
    public partial class SviluppoView : UserControl, IDisposable
    {
        private readonly CacheViste _viste = new();
        private SbloccoSviluppo? _stato;
        private SiteId _cantiere = SiteId.Milano;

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

        /// <summary>Il cantiere attivo: decide quali destinatari mostra la prima linguetta.</summary>
        public void ImpostaCantiere(SiteId cantiere)
        {
            if (_cantiere == cantiere) return;
            _cantiere = cantiere;
            MostraScheda();
        }

        private void MostraScheda()
        {
            if (_stato is not { Sbloccato: true }) return;
            if (TabDatabase.IsChecked == true)
                AreaSottomodulo.Content = _viste.Ottieni<DatabaseView>();
            else if (_cantiere == SiteId.Milano)
                AreaSottomodulo.Content = _viste.Ottieni<DestinatariMailView>();
            else
                AreaSottomodulo.Content = _viste.Ottieni<DestinatariFiorenzaView>();
        }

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
