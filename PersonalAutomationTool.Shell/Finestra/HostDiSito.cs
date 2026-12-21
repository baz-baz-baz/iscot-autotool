using System;
using System.Windows.Threading;
using PersonalAutomationTool.Shell.Infrastruttura;
using PersonalAutomationTool.Shell.Notifiche;
using PersonalAutomationTool.Shell.Siti;

namespace PersonalAutomationTool.Shell.Finestra
{
    /// <summary>Ciò che la finestra principale fa per conto del sito attivo: lo usa <see cref="HostDiSito"/>.</summary>
    internal interface ICorniceSito
    {
        Dispatcher Dispatcher { get; }
        /// <summary>Vero mentre la finestra è in vista; leggibile da qualunque thread (valore già calcolato).</summary>
        bool InVistaDaQualunqueThread { get; }
        void AggiungiNotifica(SiteDescriptor sito, string titolo, string testo, string icona, TonoNotifica tono, object? contesto,
                              bool avvisoDiSistema);
        void ApriVoce(string chiave);
        void RileggiStatoSito();
        void SegnalaInBarra();
    }

    /// <summary>
    /// L'<see cref="ISiteHost"/> di un'attivazione: inoltra alla finestra le richieste del sito finché il sito è attivo.
    /// Smaltito quando il sito viene lasciato: da lì ogni chiamata del modulo vecchio (un lavoro finito in ritardo, una
    /// notifica già in coda) viene ignorata, così non tocca la cornice del sito successivo. Thread-safe.
    /// </summary>
    internal sealed class HostDiSito : ISiteHost, IDisposable
    {
        private readonly SiteDescriptor _sito;
        private readonly ICorniceSito _cornice;
        private volatile bool _spento;

        public HostDiSito(SiteDescriptor sito, ICorniceSito cornice)
        {
            _sito = sito ?? throw new ArgumentNullException(nameof(sito));
            _cornice = cornice ?? throw new ArgumentNullException(nameof(cornice));
            CartellaSito = CartellaDati.CartellaSito(sito.Id);
        }

        public string CartellaSito { get; }

        public Dispatcher Dispatcher => _cornice.Dispatcher;

        public bool FinestraInVista => !_spento && _cornice.InVistaDaQualunqueThread;

        /// <summary>Vero dopo <see cref="Dispose"/>: il sito è stato lasciato.</summary>
        public bool Spento => _spento;

        public void Notifica(string titolo, string testo, string icona, TonoNotifica tono = TonoNotifica.Info, object? contesto = null,
                             bool avvisoDiSistema = true)
        {
            if (_spento) return;
            _cornice.Dispatcher.InvokeAsync(() =>
            {
                if (!_spento) _cornice.AggiungiNotifica(_sito, titolo, testo, icona, tono, contesto, avvisoDiSistema);
            });
        }

        public void Naviga(string chiave)
        {
            if (_spento) return;
            SulThreadUi(() => _cornice.ApriVoce(chiave));
        }

        public void StatoCambiato()
        {
            if (_spento) return;
            SulThreadUi(_cornice.RileggiStatoSito);
        }

        public void SegnalaInBarra()
        {
            if (_spento) return;
            SulThreadUi(_cornice.SegnalaInBarra);
        }

        /// <summary>Subito se si è già sul thread UI, altrimenti in coda: e in coda si ricontrolla che il sito sia ancora attivo.</summary>
        private void SulThreadUi(Action azione)
        {
            if (_cornice.Dispatcher.CheckAccess())
            {
                azione();
                return;
            }

            _cornice.Dispatcher.InvokeAsync(() =>
            {
                if (!_spento) azione();
            });
        }

        public void Dispose() => _spento = true;
    }
}
