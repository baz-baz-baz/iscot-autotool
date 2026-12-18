using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using PersonalAutomationTool.Core;
using PersonalAutomationTool.Core.Cantieri;
using PersonalAutomationTool.Core.Eventi;

namespace PersonalAutomationTool
{
    /// <summary>
    /// La scelta del cantiere in alto a sinistra, sotto il nome dell'applicazione (DESIGN_CANTIERI.md §7.5), e ciò che la
    /// cornice ne mostra: sottotitolo, titolo della finestra, sezioni di quale cantiere. Il cambio vero lo fa
    /// <see cref="CantiereManager"/>; qui si tiene la ComboBox allineata al cantiere davvero attivo e si spiega all'utente un
    /// cambio rifiutato (operazione in corso).
    ///
    /// <para>
    /// Da usare dal thread UI. Senza gestore dei cantieri (test, fase di design) mostra IMC AV Milano e non permette di
    /// cambiare.
    /// </para>
    /// </summary>
    public sealed class SelettoreCantiere : ViewModelBase, IDisposable
    {
        private readonly CantiereManager? _cantieri;
        private readonly Action<string> _avvisa;
        private readonly IDisposable _sottoscrizione;

        private DefinizioneCantiere _attivo;
        private DefinizioneCantiere _selezionato;
        private bool _cambioInCorso;

        /// <param name="avvisa">Mostra all'utente perché il cambio non è avvenuto; per difetto una finestra di messaggio.</param>
        public SelettoreCantiere(CantiereManager? cantieri, EventBus bus, Action<string>? avvisa = null)
        {
            ArgumentNullException.ThrowIfNull(bus);

            _cantieri = cantieri;
            _avvisa = avvisa ?? MostraAvviso;
            _attivo = _selezionato = cantieri?.Definizione ?? CatalogoCantieri.Predefinito;

            // Chiunque cambi cantiere, la cornice lo segue (il bus consegna sul thread UI).
            _sottoscrizione = bus.Sottoscrivi<CantiereCambiato>(evento =>
            {
                if (CatalogoCantieri.Trova(evento.A) is { } nuovo) ImpostaAttivo(nuovo);
            });
        }

        /// <summary>Il cantiere attivo è cambiato: la cornice mostra le sue sezioni. Sul thread UI.</summary>
        public event EventHandler? AttivoCambiato;

        /// <summary>Le voci della ComboBox, nell'ordine del catalogo.</summary>
        public IReadOnlyList<DefinizioneCantiere> Cantieri => CatalogoCantieri.Tutti;

        /// <summary>Il cantiere attivo.</summary>
        public DefinizioneCantiere Attivo => _attivo;

        public SiteId Id => _attivo.Id;

        public bool EMilano => _attivo.Id == SiteId.Milano;

        public bool EFiorenza => _attivo.Id == SiteId.Fiorenza;

        /// <summary>Sotto il nome dell'applicazione, es. <c>IMC Fiorenza · Tecnico SSB</c>.</summary>
        public string Sottotitolo => _attivo.Sottotitolo;

        public string TitoloFinestra => _attivo.TitoloFinestra;

        /// <summary>Vero mentre un cambio è in corso: la ComboBox resta disattivata (§7.5, passo 0).</summary>
        public bool CambioInCorso
        {
            get => _cambioInCorso;
            private set
            {
                if (SetProperty(ref _cambioInCorso, value)) OnPropertyChanged(nameof(Abilitato));
            }
        }

        /// <summary>La ComboBox si può usare: c'è un gestore dei cantieri e nessun cambio è in corso.</summary>
        public bool Abilitato => _cantieri is not null && !CambioInCorso;

        /// <summary>
        /// La voce scelta nella ComboBox. Sceglierne un'altra avvia il cambio; se il cambio non avviene, la ComboBox torna
        /// al cantiere attivo.
        /// </summary>
        public DefinizioneCantiere Selezionato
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
        /// Porta l'applicazione sul cantiere <paramref name="id"/>: dalla ComboBox, dalla ricerca rapida o dal clic su una
        /// notifica dell'altro cantiere. Vero se alla fine <paramref name="id"/> è il cantiere attivo. Un rifiuto
        /// (operazione in corso, altro cambio in corso) viene spiegato all'utente; non lancia.
        /// </summary>
        public async Task<bool> CambiaAsync(SiteId id)
        {
            if (_cantieri is null || id == _attivo.Id || CambioInCorso)
            {
                bool giaQui = id == _attivo.Id;
                if (!giaQui && CambioInCorso) _avvisa("È già in corso un cambio di cantiere.");
                await RiallineaDopoAsync();
                return giaQui;
            }

            CambioInCorso = true;
            RisultatoCambioCantiere risultato;
            try
            {
                // Un rifiuto arriva subito, senza attese: si lascia prima finire la scrittura della ComboBox (vedi
                // RiallineaDopoAsync), altrimenti il ritorno al cantiere precedente non comparirebbe a video.
                await Task.Yield();
                risultato = await _cantieri.CambiaAsync(id);
            }
            catch (Exception ex)
            {
                CrashReporter.RegistraAnomalia($"Cantieri: cambio verso '{id}' non riuscito", ex);
                risultato = new(EsitoCambioCantiere.Sconosciuto,
                    "Il cambio di cantiere non è riuscito. Il dettaglio è stato registrato in crash.log.");
            }
            finally
            {
                CambioInCorso = false;
            }

            ImpostaAttivo(_cantieri.Definizione);
            Riallinea();

            switch (risultato.Esito)
            {
                case EsitoCambioCantiere.Cambiato:
                    if (!risultato.PreferenzaSalvata)
                    {
                        _avvisa($"Ora sei su {_attivo.Etichetta}, ma la scelta non si è potuta ricordare: al prossimo avvio " +
                                "il programma potrebbe riaprire l'altro cantiere. Il dettaglio è stato registrato in crash.log.");
                    }
                    return true;
                case EsitoCambioCantiere.GiaAttivo:
                    return true;
                default:
                    if (risultato.Messaggio is { } messaggio) _avvisa(messaggio);
                    return _attivo.Id == id;
            }
        }

        private void ImpostaAttivo(DefinizioneCantiere nuovo)
        {
            if (nuovo == _attivo) return;

            _attivo = nuovo;
            OnPropertyChanged(nameof(Attivo));
            OnPropertyChanged(nameof(Id));
            OnPropertyChanged(nameof(EMilano));
            OnPropertyChanged(nameof(EFiorenza));
            OnPropertyChanged(nameof(Sottotitolo));
            OnPropertyChanged(nameof(TitoloFinestra));
            if (!CambioInCorso) Riallinea();
            AttivoCambiato?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>La ComboBox mostra di nuovo il cantiere attivo (dopo un rifiuto torna al precedente).</summary>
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

        private static void MostraAvviso(string messaggio)
        {
            Window? proprietaria = Application.Current?.MainWindow is { IsVisible: true } finestra ? finestra : null;
            if (proprietaria is null)
                MessageBox.Show(messaggio, "Cambio di cantiere", MessageBoxButton.OK, MessageBoxImage.Information);
            else
                MessageBox.Show(proprietaria, messaggio, "Cambio di cantiere", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        public void Dispose() => _sottoscrizione.Dispose();
    }
}
