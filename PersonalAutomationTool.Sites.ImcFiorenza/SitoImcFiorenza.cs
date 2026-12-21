using PersonalAutomationTool.Shell.Siti;
using PersonalAutomationTool.Sites.ImcFiorenza.Turni;

namespace PersonalAutomationTool.Sites.ImcFiorenza
{
    /// <summary>
    /// L'identità di IMC Fiorenza (AUDIT_SITI.md §7.3): un cantiere con un modo di lavorare suo, costruito un po' alla
    /// volta. Non condivide nulla con IMC AV Milano: né dati, né impostazioni, né profilo, né servizi.
    /// </summary>
    public static class SitoImcFiorenza
    {
        /// <summary>Identificatore stabile: nome della cartella <c>sites\imc_fiorenza</c> e valore in <c>global_prefs.json</c>.</summary>
        public static SiteId Id { get; } = SiteId.Da("imc_fiorenza");

        /// <summary>I due turni di <see cref="TurniFiorenza"/>.</summary>
        public static SiteDescriptor Descrittore { get; } = new(
            Id,
            "IMC Fiorenza",
            "Tecnico SSB",
            TurniFiorenza.Elenco,
            []);
    }
}
