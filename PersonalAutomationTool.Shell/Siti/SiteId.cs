using System;
using System.Text.RegularExpressions;

namespace PersonalAutomationTool.Shell.Siti
{
    /// <summary>
    /// Identificatore stabile di un sito (cantiere), es. <c>cantiere_nord</c> (AUDIT_SITI.md §7.3). La shell non sa quali
    /// siti esistono: li conosce solo l'eseguibile, in <c>SiteRegistry</c>; ogni sito dichiara il proprio.
    ///
    /// <para>
    /// <b>È anche il nome di una cartella</b> (<c>%LOCALAPPDATA%\iscot-autotool\sites\&lt;id&gt;</c>), quindi accetta solo
    /// lettere minuscole, cifre e trattino basso: un valore letto da un file locale rovinato o modificato a mano non può
    /// mai diventare un percorso come <c>..\..</c>. Quali identificatori esistono davvero lo decide
    /// <see cref="GestoreSiti"/> con i siti registrati, non questo tipo.
    /// </para>
    /// </summary>
    public readonly partial record struct SiteId
    {
        private readonly string? _valore;

        private SiteId(string valore) => _valore = valore;

        /// <summary>Il valore testuale; stringa vuota per <c>default(SiteId)</c>.</summary>
        public string Valore => _valore ?? string.Empty;

        /// <summary>Vero per <c>default(SiteId)</c>: nessun sito.</summary>
        public bool IsVuoto => string.IsNullOrEmpty(_valore);

        /// <summary>
        /// L'identificatore <paramref name="valore"/>, scritto nel codice di un sito: un valore mal formato è un errore di
        /// programmazione.
        /// </summary>
        public static SiteId Da(string valore) =>
            TryParse(valore, out var id) ? id : throw new ArgumentException($"Identificatore di sito non valido: '{valore}'.", nameof(valore));

        /// <summary>
        /// Interpreta <paramref name="testo"/> come identificatore ben formato. Non dice se il sito esiste: per quello
        /// c'è <see cref="GestoreSiti.Trova(SiteId)"/>.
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
