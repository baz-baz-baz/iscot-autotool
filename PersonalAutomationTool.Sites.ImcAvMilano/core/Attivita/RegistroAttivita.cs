using System;
using System.Collections.Generic;
using System.Linq;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.Eventi;
using PersonalAutomationTool.Shell.Infrastruttura;

namespace PersonalAutomationTool.Sites.ImcAvMilano.Core.Attivita
{
    /// <summary>Che cosa è stato fatto: decide l'icona in "Attività recenti" della Panoramica.</summary>
    public enum TipoAttivita
    {
        Cartelle,
        Pdf,
        Email,
        Report,
        Zip,
        Rete,
        Rinomina,
        Annullamento,
        Eliminazione,
        Verifica,
        Consegne,
        Tabulato,
        Verifiche,
        Ingresso,
    }

    /// <summary>
    /// Un'operazione riuscita in questa sessione, es. "Cartelle create" su "ETR1000 56".
    /// </summary>
    /// <param name="Testo">Che cosa è successo, breve: "2 PDF rinominati".</param>
    /// <param name="Oggetto">Su che cosa, in grassetto dopo il testo; vuoto se non c'è.</param>
    public sealed record Attivita(DateTime Quando, TipoAttivita Tipo, string Testo, string Oggetto);

    /// <summary>
    /// Evento del bus: <see cref="RegistroAttivita"/> ha registrato una nuova attività. La Panoramica la aggiunge in
    /// cima ad "Attività recenti".
    /// </summary>
    public sealed record AttivitaRegistrata(Attivita Attivita);

    /// <summary>
    /// Le operazioni riuscite di questa sessione (§6.1-sexagies-septies di PROJECT_MEMORY.md), per "Attività recenti"
    /// della Panoramica. Solo in memoria: niente file, niente dati personali. Chiusa l'applicazione, si riparte da zero,
    /// come dice il titolo del riquadro.
    ///
    /// <para>
    /// Lo chiamano i moduli nel punto in cui un'operazione è <b>riuscita</b> (dopo la scrittura su disco, dopo l'apertura
    /// della bozza in Outlook), mai prima: un errore non deve comparire come fatto. Sicuro da qualunque thread.
    /// </para>
    /// </summary>
    public sealed class RegistroAttivita
    {
        /// <summary>Quante attività restano: le più vecchie escono dal fondo.</summary>
        public const int Massimo = 8;

        private readonly object _lock = new();
        private readonly LinkedList<Attivita> _attivita = new();
        private readonly EventBus _bus;
        private readonly Func<DateTime> _adesso;

        public RegistroAttivita(EventBus bus, Func<DateTime>? adesso = null)
        {
            ArgumentNullException.ThrowIfNull(bus);
            _bus = bus;
            _adesso = adesso ?? (() => DateTime.Now);
        }

        private static RegistroAttivita _predefinito = new(BusApplicazione.Predefinito);

        /// <summary>Il registro dell'attivazione in corso di IMC AV Milano, sul suo bus.</summary>
        public static RegistroAttivita Predefinito => Volatile.Read(ref _predefinito);

        /// <summary>Alla disattivazione di Milano, dopo <see cref="BusApplicazione.Rinnova"/>: un registro vuoto sul bus nuovo.</summary>
        internal static void Rinnova() => Volatile.Write(ref _predefinito, new RegistroAttivita(BusApplicazione.Predefinito));

        /// <summary>Le attività registrate, dalla più recente.</summary>
        public IReadOnlyList<Attivita> Recenti
        {
            get
            {
                lock (_lock) return _attivita.ToList();
            }
        }

        /// <summary>
        /// Registra un'operazione riuscita e la annuncia sul bus. Testo vuoto: non registra nulla.
        /// </summary>
        public void Registra(TipoAttivita tipo, string testo, string? oggetto = null)
        {
            if (string.IsNullOrWhiteSpace(testo)) return;

            var attivita = new Attivita(_adesso(), tipo, testo.Trim(), oggetto?.Trim() ?? string.Empty);
            lock (_lock)
            {
                _attivita.AddFirst(attivita);
                while (_attivita.Count > Massimo) _attivita.RemoveLast();
            }
            _bus.Pubblica(new AttivitaRegistrata(attivita));
        }
    }
}
