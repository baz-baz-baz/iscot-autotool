using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using PersonalAutomationTool.Shell.Infrastruttura;
using PersonalAutomationTool.Shell.Siti;

namespace PersonalAutomationTool.Shell.Finestra
{
    /// <summary>
    /// La scelta del cantiere in alto a sinistra, sotto il nome dell'applicazione (AUDIT_SITI.md §7.5), e ciò che la
    /// cornice ne mostra: sottotitolo e titolo della finestra. Il cambio vero lo fa <see cref="GestoreSiti"/>; qui si tiene
    /// la ComboBox allineata al sito davvero attivo e si spiega all'utente un cambio rifiutato.
    ///
    /// <para>Da usare dal thread UI.</para>
    /// </summary>
    public sealed class SelettoreSito : ViewModelBase, IDisposable
    {
        private readonly GestoreSiti _siti;
        private readonly Action<string> _avvisa;
        private readonly Func<string, bool> _conferma;

        private SiteDescriptor _attivo;
        private SiteDescriptor _selezionato;
        private bool _cambioInCorso;

        /// <param name="avvisa">Mostra all'utente perché il cambio non è avvenuto; per difetto una finestra di messaggio.</param>
        /// <param name="conferma">Chiede se perdere le modifiche non salvate; per difetto una finestra Sì/No.</param>
        public SelettoreSito(GestoreSiti siti, Action<string>? avvisa = null, Func<string, bool>? conferma = null)
        {
            _siti = siti ?? throw new ArgumentNullException(nameof(siti));
            _avvisa = avvisa ?? MostraAvviso;
            _conferma = conferma ?? ChiediConferma;
            _attivo = _selezionato = siti.Attivo;
            _siti.SitoCambiato += Siti_SitoCambiato;
        }

        /// <summary>Il sito attivo è cambiato: la cornice mostra le sue sezioni. Sul thread UI.</summary>
        public event EventHandler? AttivoCambiato;

        /// <summary>Le voci della ComboBox, nell'ordine di registrazione.</summary>
        public IReadOnlyList<SiteDescriptor> Siti => _siti.Siti;

        /// <summary>Il sito attivo.</summary>
        public SiteDescriptor Attivo => _attivo;

        public SiteId Id => _attivo.Id;

        /// <summary>Sotto il nome dell'applicazione, es. <c>Cantiere Nord · Tecnico</c>.</summary>
        public string Sottotitolo => _attivo.Sottotitolo;

        public string TitoloFinestra => _attivo.TitoloFinestra;

        /// <summary>Vero mentre un cambio è in corso: la ComboBox resta disattivata.</summary>
        public bool CambioInCorso
        {
            get => _cambioInCorso;
            private set
            {
                if (SetProperty(ref _cambioInCorso, value)) OnPropertyChanged(nameof(Abilitato));
            }
        }

        /// <summary>La ComboBox si può usare: c'è più di un sito e nessun cambio è in corso.</summary>
        public bool Abilitato => _siti.Siti.Count > 1 && !CambioInCorso;

        /// <summary>
        /// La voce scelta nella ComboBox. Sceglierne un'altra avvia il cambio; se il cambio non avviene, la ComboBox torna
        /// al sito attivo.
        /// </summary>
        public SiteDescriptor Selezionato
        {
            get => _selezionato;
            set
            {
                if (value is null || value == _selezionato) return;
                _selezionato = value;
                OnPropertyChanged();
                _ = CambiaAsync(value.Id);
            }
        }

        /// <summary>
        /// Porta l'applicazione sul sito <paramref name="id"/>: dalla ComboBox, dalla ricerca rapida o dal clic su una
        /// notifica dell'altro sito. Vero se alla fine <paramref name="id"/> è il sito attivo. Un rifiuto (operazione in
        /// corso, altro cambio in corso) viene spiegato all'utente; non lancia.
        /// </summary>
        public async Task<bool> CambiaAsync(SiteId id)
        {
            if (id == _attivo.Id || CambioInCorso)
            {
                bool giaQui = id == _attivo.Id;
                if (!giaQui && CambioInCorso) _avvisa("È già in corso un cambio di cantiere.");
                await RiallineaDopoAsync();
                return giaQui;
            }

            CambioInCorso = true;
            RisultatoCambioSito risultato;
            try
            {
                // Un rifiuto arriva subito, senza attese: si lascia prima finire la scrittura della ComboBox (vedi
                // RiallineaDopoAsync), altrimenti il ritorno al sito precedente non comparirebbe a video.
                await Task.Yield();
                risultato = await _siti.CambiaAsync(id, _conferma);
            }
            catch (Exception ex)
            {
                CrashReporter.RegistraAnomalia($"Siti: cambio verso '{id}' non riuscito", ex);
                risultato = new(EsitoCambioSito.Sconosciuto,
                    "Il cambio di cantiere non è riuscito. Il dettaglio è stato registrato in crash.log.");
            }
            finally
            {
                CambioInCorso = false;
            }

            ImpostaAttivo(_siti.Attivo);
            Riallinea();

            switch (risultato.Esito)
            {
                case EsitoCambioSito.Cambiato:
                    if (!risultato.PreferenzaSalvata)
                    {
                        _avvisa($"Ora sei su {_attivo.Nome}, ma la scelta non si è potuta ricordare: al prossimo avvio " +
                                "il programma potrebbe riaprire l'altro cantiere. Il dettaglio è stato registrato in crash.log.");
                    }
                    return true;
                case EsitoCambioSito.GiaAttivo:
                    return true;
                default:
                    if (risultato.Messaggio is { } messaggio) _avvisa(messaggio);
                    return _attivo.Id == id;
            }
        }

        private void Siti_SitoCambiato(object? sender, EventArgs e) => ImpostaAttivo(_siti.Attivo, sempre: true);

        private void ImpostaAttivo(SiteDescriptor nuovo, bool sempre = false)
        {
            if (nuovo == _attivo && !sempre) return;

            bool cambiato = nuovo != _attivo;
            _attivo = nuovo;
            if (cambiato)
            {
                OnPropertyChanged(nameof(Attivo));
                OnPropertyChanged(nameof(Id));
                OnPropertyChanged(nameof(Sottotitolo));
                OnPropertyChanged(nameof(TitoloFinestra));
            }
            if (!CambioInCorso) Riallinea();
            AttivoCambiato?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>La ComboBox mostra di nuovo il sito attivo (dopo un rifiuto torna al precedente).</summary>
        private void Riallinea()
        {
            _selezionato = _attivo;
            OnPropertyChanged(nameof(Selezionato));
        }

        /// <summary>
        /// Come <see cref="Riallinea"/>, ma dopo che la ComboBox ha finito di scrivere la propria scelta: notificato durante
        /// quella scrittura, il ritorno al valore precedente non arriverebbe a video.
        /// </summary>
        private async Task RiallineaDopoAsync()
        {
            await Task.Yield();
            Riallinea();
        }

        private static Window? Proprietaria() => Application.Current?.MainWindow is { IsVisible: true } finestra ? finestra : null;

        private static void MostraAvviso(string messaggio)
        {
            if (Proprietaria() is { } proprietaria)
                MessageBox.Show(proprietaria, messaggio, "Cambio di cantiere", MessageBoxButton.OK, MessageBoxImage.Information);
            else
                MessageBox.Show(messaggio, "Cambio di cantiere", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private static bool ChiediConferma(string messaggio)
        {
            MessageBoxResult risposta = Proprietaria() is { } proprietaria
                ? MessageBox.Show(proprietaria, messaggio, "Cambio di cantiere", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No)
                : MessageBox.Show(messaggio, "Cambio di cantiere", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
            return risposta == MessageBoxResult.Yes;
        }

        public void Dispose() => _siti.SitoCambiato -= Siti_SitoCambiato;
    }
}
