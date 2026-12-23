using System;
using System.IO;
using PersonalAutomationTool.Shell.Infrastruttura;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Lavoro
{
    /// <summary>
    /// Si accorge subito se «work», o «Blueprints» dentro di lei, viene eliminata o rinominata: chi l'ha creata la rimette al suo
    /// posto. Segue anche le cartelle dei treni, che stanno accanto a «Blueprints»: l'anteprima di «Nuovo intervento» dice così quali
    /// ci sono già. Solo eventi di Windows sui nomi delle cartelle di quel livello, nessun controllo periodico: a riposo non costa
    /// nulla, e i file di lavoro che cambiano non la svegliano.
    ///
    /// <para>
    /// Una per attivazione, spenta finché non si chiama <see cref="Arma"/>. Durante uno spostamento va fermata: altrimenti
    /// vedrebbe sparire la vecchia cartella che si sta eliminando apposta. Thread-safe.
    /// </para>
    /// </summary>
    public sealed class SorveglianzaWork : IDisposable
    {
        /// <summary>Il silenzio richiesto dopo l'ultimo evento: Esplora file elimina in più passi.</summary>
        internal static readonly TimeSpan Ritardo = TimeSpan.FromMilliseconds(400);

        private readonly CartellaWork _cartella;
        private readonly Action _alCambiamento;
        private readonly Action<string, Exception?> _anomalia;
        private readonly object _lock = new();
        private SorveglianzaCartellaSincronizzata? _sorveglianza;
        private bool _smaltita;

        /// <param name="alCambiamento">«work» o una cartella al suo interno è cambiata: conviene ricontrollare. Su un thread del pool.</param>
        public SorveglianzaWork(CartellaWork cartella, Action alCambiamento, Action<string, Exception?> anomalia)
        {
            _cartella = cartella ?? throw new ArgumentNullException(nameof(cartella));
            _alCambiamento = alCambiamento ?? throw new ArgumentNullException(nameof(alCambiamento));
            _anomalia = anomalia ?? throw new ArgumentNullException(nameof(anomalia));
        }

        /// <summary>Vero fra <see cref="Arma"/> e <see cref="Ferma"/>.</summary>
        public bool Attiva
        {
            get { lock (_lock) return _sorveglianza is not null; }
        }

        /// <summary>
        /// Sorveglia la cartella in uso adesso. Se lo fa già non cambia nulla; dopo <see cref="Dispose"/> non fa niente. Tocca il
        /// disco: fuori dal thread UI.
        /// </summary>
        public void Arma()
        {
            SorveglianzaCartellaSincronizzata sorveglianza;
            lock (_lock)
            {
                if (_smaltita) return;
                sorveglianza = _sorveglianza ??= new SorveglianzaCartellaSincronizzata(
                    interessa: _ => true, _alCambiamento, Ritardo, (contesto, ex) => _anomalia($"Cartella work · {contesto}", ex), NotifyFilters.DirectoryName);
            }
            // Fuori dal lock: su un percorso di rete può durare, e Ferma non deve aspettarla.
            sorveglianza.Sorveglia(_cartella.Percorso);
        }

        /// <summary>Rilascia le due cartelle; <see cref="Arma"/> ricomincia.</summary>
        public void Ferma()
        {
            SorveglianzaCartellaSincronizzata? sorveglianza;
            lock (_lock)
            {
                sorveglianza = _sorveglianza;
                _sorveglianza = null;
            }
            sorveglianza?.Dispose();
        }

        public void Dispose()
        {
            lock (_lock) _smaltita = true;
            Ferma();
        }
    }
}
