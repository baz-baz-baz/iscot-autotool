using System;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.Eventi;
using PersonalAutomationTool.Shell.Infrastruttura;

namespace PersonalAutomationTool.Sites.ImcAvMilano.Core.Profilo
{
    /// <summary>
    /// Il profilo è cambiato (salvato dalla barra laterale o da IMPOSTAZIONI). Chi ha campi precompilati li
    /// riallinea con <see cref="Precompilazione.NuovoValore"/>, che lascia stare quelli modificati a mano.
    /// </summary>
    public sealed record ProfiloUtenteCambiato(ProfiloUtente Precedente, ProfiloUtente Nuovo);

    /// <summary>
    /// Il profilo del tecnico in IMC AV Milano (<c>profilo_utente.json</c> nella cartella del sito). Si legge da disco alla
    /// prima richiesta dell'attivazione e ogni modifica viene salvata e annunciata sul bus con <see cref="ProfiloUtenteCambiato"/>.
    /// </summary>
    public sealed class ProfiloUtenteCorrente
    {
        private static readonly object _lockPredefinito = new();
        private static ProfiloUtenteCorrente? _predefinito;

        /// <summary>L'istanza dell'attivazione in corso: file nella cartella di Milano, annunci sul suo bus.</summary>
        public static ProfiloUtenteCorrente Predefinito
        {
            get
            {
                lock (_lockPredefinito)
                    return _predefinito ??= new ProfiloUtenteCorrente(ProfiloUtenteStore.Predefinito(), BusApplicazione.Predefinito);
            }
        }

        /// <summary>Alla disattivazione di Milano: la prossima attivazione rilegge il file e annuncia sul bus nuovo.</summary>
        internal static void Azzera()
        {
            lock (_lockPredefinito) _predefinito = null;
        }

        private readonly ProfiloUtenteStore _store;
        private readonly EventBus? _bus;
        private readonly object _lock = new();
        private ProfiloUtente? _profilo;

        /// <param name="bus"><see langword="null"/> nei test che non si occupano degli annunci.</param>
        public ProfiloUtenteCorrente(ProfiloUtenteStore store, EventBus? bus)
        {
            ArgumentNullException.ThrowIfNull(store);
            _store = store;
            _bus = bus;
        }

        /// <summary>Profilo attuale, letto da disco la prima volta. Mai <see langword="null"/>.</summary>
        public ProfiloUtente Profilo
        {
            get
            {
                lock (_lock)
                {
                    return _profilo ??= _store.Carica();
                }
            }
        }

        /// <summary>
        /// Salva e rende attivo <paramref name="nuovo"/> (normalizzato). Se non cambia nulla non scrive né
        /// annuncia. Un errore di scrittura arriva al chiamante e lascia in uso il profilo precedente.
        /// </summary>
        /// <returns>Vero se il profilo è cambiato.</returns>
        public bool Imposta(ProfiloUtente nuovo)
        {
            ArgumentNullException.ThrowIfNull(nuovo);
            ProfiloUtente pulito = nuovo.Normalizzato();
            ProfiloUtente precedente;

            lock (_lock)
            {
                precedente = _profilo ??= _store.Carica();
                if (precedente == pulito) return false;

                _store.Salva(pulito);
                _profilo = pulito;
            }

            _bus?.Pubblica(new ProfiloUtenteCambiato(precedente, pulito));
            return true;
        }
    }
}
