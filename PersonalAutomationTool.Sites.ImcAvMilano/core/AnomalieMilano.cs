using System;
using PersonalAutomationTool.Shell.Infrastruttura;

namespace PersonalAutomationTool.Sites.ImcAvMilano.Core
{
    /// <summary>
    /// Le anomalie gestite e le tracce diagnostiche di IMC AV Milano (AUDIT_SITI.md §8, Z4). Mentre Milano è attivo vanno in
    /// <c>sites\imc_av_milano\logs\anomalie.log</c>, separate da quelle di ogni altro sito.
    ///
    /// <para>
    /// Fuori da un'attivazione (la migrazione all'avvio, un lavoro di Milano che finisce dopo il cambio di sito, un test che
    /// usa un servizio da solo) vanno in <c>crash.log</c>, come prima: un'anomalia non si perde mai. Il registro si accende
    /// per primo in <c>ImcAvMilanoSiteModule.AttivaAsync</c> e si spegne per ultimo in <see cref="StatoMilano.Azzera"/>.
    /// </para>
    ///
    /// <para>Thread-safe: si chiama da qualunque thread, anche da un watcher o da un timer.</para>
    /// </summary>
    internal static class AnomalieMilano
    {
        private static volatile RegistroAnomalie? _registro;

        /// <summary>Il file delle anomalie di Milano mentre è attivo; <c>null</c> fuori da un'attivazione.</summary>
        internal static string? Percorso => _registro?.Percorso;

        /// <summary>Da <c>AttivaAsync</c>, prima di qualunque lavoro: da qui le anomalie vanno nella cartella del sito.</summary>
        /// <returns>Il registro, da passare a chi registra per conto di Milano (i servizi del sito).</returns>
        internal static RegistroAnomalie Attiva(string cartellaSito)
        {
            var registro = new RegistroAnomalie(cartellaSito);
            _registro = registro;
            return registro;
        }

        /// <summary>Da <see cref="StatoMilano.Azzera"/>, a servizi già fermi: da qui le anomalie tornano in <c>crash.log</c>.</summary>
        internal static void Azzera() => _registro = null;

        /// <summary>Un problema già gestito che non deve passare inosservato.</summary>
        internal static void Registra(string contesto, Exception? eccezione = null)
        {
            if (_registro is { } registro) registro.RegistraAnomalia(contesto, eccezione);
            else CrashReporter.RegistraAnomalia(contesto, eccezione);
        }

        /// <summary>La traccia di un'operazione riuscita (es. dove il Report Interventi ha scritto).</summary>
        internal static void RegistraDiagnostica(string contesto)
        {
            if (_registro is { } registro) registro.RegistraDiagnostica(contesto);
            else CrashReporter.RegistraDiagnostica(contesto);
        }
    }
}
