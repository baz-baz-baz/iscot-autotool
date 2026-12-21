using System;
using System.Threading;
using PersonalAutomationTool.Shell.Siti;

namespace PersonalAutomationTool.Sites.ImcAvMilano
{
    /// <summary>
    /// L'identità di IMC AV Milano (AUDIT_SITI.md §7.3): il cantiere di sempre, quello predefinito al primo avvio. La
    /// dichiara il sito stesso; la shell la mostra nella scelta del cantiere, nel titolo, nel turno e nelle notifiche.
    /// </summary>
    public static class SitoImcAvMilano
    {
        /// <summary>Identificatore stabile: nome della cartella <c>sites\imc_av_milano</c> e valore in <c>global_prefs.json</c>.</summary>
        public static SiteId Id { get; } = SiteId.Da("imc_av_milano");

        public static SiteDescriptor Descrittore { get; } = new(
            Id,
            "IMC AV Milano",
            "Tecnico SSB",
            [
                new TurnoSito("1° Turno", new TimeOnly(6, 0), new TimeOnly(14, 0)),
                new TurnoSito("2° Turno", new TimeOnly(14, 0), new TimeOnly(22, 0)),
                new TurnoSito("3° Turno", new TimeOnly(22, 0), new TimeOnly(6, 0)),
            ],
            [
                "• destinatari mail configurati",
                "• scorciatoie, percorsi Hitachi e Verifiche",
                "• database locali (flotte, rubrica)",
                "• storico delle rinomine",
            ]);
    }

    /// <summary>
    /// Le operazioni di IMC AV Milano che un cambio di cantiere non deve interrompere (ZIP, invio in rete, scrittura del
    /// report, rinomina, spostamento di LOG &amp; DUMP…): finché ce n'è una, la shell rifiuta di lasciare Milano. Le segna il
    /// contesto dei servizi dell'attivazione in corso; fuori da un'attivazione (test, Milano non attivo) non fa nulla.
    /// Thread-safe.
    /// </summary>
    public static class OperazioniMilano
    {
        private static ContestoServizi? _contesto;

        /// <summary>
        /// Segna l'inizio di un'operazione; il <c>Dispose</c> del risultato ne segna la fine. Da usare con <c>using</c>.
        /// </summary>
        /// <param name="descrizione">Per il messaggio all'utente, es. "invio dei LOG e DUMP in rete".</param>
        public static IDisposable Segna(string descrizione) =>
            Volatile.Read(ref _contesto)?.IniziaOperazione(descrizione) ?? NessunaOperazione.Istanza;

        /// <summary>All'attivazione di Milano il contesto dei suoi servizi; alla disattivazione <see langword="null"/>.</summary>
        internal static void Imposta(ContestoServizi? contesto) => Volatile.Write(ref _contesto, contesto);

        private sealed class NessunaOperazione : IDisposable
        {
            public static NessunaOperazione Istanza { get; } = new();
            public void Dispose() { }
        }
    }
}
