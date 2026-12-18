using System;
using System.Text.RegularExpressions;

namespace PersonalAutomationTool.Core.Cantieri
{
    /// <summary>
    /// Identificatore stabile di un cantiere (DESIGN_CANTIERI.md §7.1): <c>imc_av_milano</c> o <c>imc_fiorenza</c>.
    ///
    /// <para>
    /// <b>È anche il nome di una cartella</b> (<c>%LOCALAPPDATA%\iscot-autotool\sites\&lt;id&gt;</c>), quindi accetta solo
    /// lettere minuscole, cifre e trattino basso: un valore letto da un file locale rovinato o modificato a mano non può
    /// mai diventare un percorso come <c>..\..</c>. Quali identificatori esistono davvero lo decide
    /// <see cref="CatalogoCantieri"/>, non questo tipo.
    /// </para>
    /// </summary>
    public readonly partial record struct SiteId
    {
        private readonly string? _valore;

        private SiteId(string valore) => _valore = valore;

        /// <summary>Il valore testuale; stringa vuota per <c>default(SiteId)</c>.</summary>
        public string Valore => _valore ?? string.Empty;

        /// <summary>Vero per <c>default(SiteId)</c>: nessun cantiere.</summary>
        public bool IsVuoto => string.IsNullOrEmpty(_valore);

        /// <summary>IMC AV Milano: il cantiere di sempre, quello predefinito al primo avvio.</summary>
        public static SiteId Milano { get; } = new("imc_av_milano");

        /// <summary>IMC Fiorenza: il secondo cantiere, costruito da zero (DESIGN_CANTIERI.md, revisione 2).</summary>
        public static SiteId Fiorenza { get; } = new("imc_fiorenza");

        /// <summary>
        /// Interpreta <paramref name="testo"/> come identificatore ben formato. Non dice se il cantiere esiste: per quello
        /// c'è <see cref="CatalogoCantieri.Trova(SiteId)"/>.
        /// </summary>
        public static bool TryParse(string? testo, out SiteId id)
        {
            if (testo is not null && FormatoValido().IsMatch(testo))
            {
                id = new SiteId(testo);
                return true;
            }

            id = default;
            return false;
        }

        public override string ToString() => Valore;

        public bool Equals(SiteId altro) => string.Equals(Valore, altro.Valore, StringComparison.Ordinal);

        public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(Valore);

        [GeneratedRegex("^[a-z][a-z0-9_]{1,39}$", RegexOptions.CultureInvariant)]
        private static partial Regex FormatoValido();
    }
}
