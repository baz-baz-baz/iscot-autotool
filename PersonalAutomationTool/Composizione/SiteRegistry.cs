using System.Collections.Generic;
using PersonalAutomationTool.Shell.Siti;
using PersonalAutomationTool.Sites.ImcAvMilano;
using PersonalAutomationTool.Sites.ImcFiorenza;

namespace PersonalAutomationTool.Composizione
{
    /// <summary>
    /// L'unico punto che conosce tutti i siti (AUDIT_SITI.md §7.1): l'elenco che la shell mostra nella ComboBox, nell'ordine
    /// in cui compaiono. Il primo è il predefinito al primo avvio. Aggiungere un cantiere vuol dire aggiungere qui la sua
    /// registrazione, e nient'altro fuori dalla sua cartella.
    /// </summary>
    public static class SiteRegistry
    {
        public static IReadOnlyList<RegistrazioneSito> Siti { get; } =
        [
            new RegistrazioneSito(SitoImcAvMilano.Descrittore, () => new ImcAvMilanoSiteModule()),
            new RegistrazioneSito(SitoImcFiorenza.Descrittore, () => new ImcFiorenzaSiteModule()),
        ];
    }
}
