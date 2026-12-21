using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Dati
{
    /// <summary>Che cosa si è capito di una cella «VERSIONE SW PRESENTE» del report interventi.</summary>
    internal enum EsitoCodice
    {
        /// <summary>Cella vuota.</summary>
        Vuoto,

        /// <summary>Una versione del catalogo.</summary>
        Valido,

        /// <summary>Un codice che il committente ha escluso: non è mai esistito, è un errore di compilazione.</summary>
        Inesistente,

        /// <summary>Un codice mai visto: non si sceglie alla cieca, si segnala.</summary>
        Sconosciuto,
    }

    /// <summary>Una cella del report letta con <see cref="CatalogoSoftware.Interpreta"/>.</summary>
    /// <param name="Famiglia">Una di <see cref="CatalogoSoftware.Famiglie"/>; null se il codice non è valido.</param>
    /// <param name="Versione">La versione pulita, es. <c>02.02</c>; null se il codice non è valido.</param>
    /// <param name="Refuso">Il suffisso CR è stato incrementato dal trascinamento di Excel (CR3, CR4…).</param>
    /// <param name="Originale">Il testo com'era scritto, senza gli spazi ai bordi.</param>
    internal sealed record CodiceSoftware(EsitoCodice Esito, string? Famiglia, string? Versione, bool Refuso, string Originale);

    /// <summary>
    /// Le famiglie software dei treni di IMC Fiorenza e le loro versioni, dalla più vecchia alla più recente. È l'unico
    /// posto da aggiornare quando esce una versione nuova: finché non è qui, l'import non la sceglie e segnala il treno.
    ///
    /// <para>
    /// <b>ELO</b> e <b>STB REGIONAL</b> sono linee distinte: le versioni si confrontano solo dentro la stessa famiglia. STB
    /// REGIONAL è montato soltanto sugli ETR521 (decisione del committente, 21/12/2026): ogni flotta ha una sola famiglia.
    /// </para>
    /// </summary>
    internal static class CatalogoSoftware
    {
        public const string Elo = "ELO";
        public const string StbRegional = "STB REGIONAL";

        public const string FlottaEtr421 = "ETR421";
        public const string FlottaEtr521S1 = "ETR521-S1";
        public const string FlottaEtr521 = "ETR521";

        /// <summary>Le versioni di ELO, dalla più vecchia. <c>02.02</c> è la <c>ELO_ERTMS_BL3_02.02.B06 CR2</c> del report.</summary>
        private static readonly string[] _versioniElo = ["00.00.0005", "00.00.0008", "00.00.0009", "02.02"];

        /// <summary>Le versioni di STB REGIONAL, dalla più vecchia.</summary>
        private static readonly string[] _versioniStb = ["08.00.0013", "08.00.0015"];

        /// <summary>Compaiono nel report ma non esistono (committente, 21/12/2026).</summary>
        private static readonly string[] _inesistenti = ["00.00.0010", "02.01", "02.01.0003", "02.01.B03"];

        /// <summary>Le scritture della versione 02.02: con o senza la build B06, che il report scrive anche «0006».</summary>
        private static readonly string[] _scritture0202 = ["02.02", "02.02.B06", "02.02.0006"];

        private static readonly Regex _spazi = new(@"[\s_]+", RegexOptions.CultureInvariant);

        private static readonly Regex _codice = new(
            @"^(?<famiglia>ELO|STB)?(?:\s*(?:REGIONAL|SCMT|ERTMS|ETCS|BL3))*\s*(?<numero>\d[\d.]*(?:B\d+)?)\s*(?:CR\s*(?<cr>\d*))?$",
            RegexOptions.CultureInvariant);

        private static readonly Regex _breve = new(@"^\d{1,6}$", RegexOptions.CultureInvariant);

        /// <summary>Le flotte del cantiere, nell'ordine in cui si mostrano.</summary>
        public static IReadOnlyList<string> Flotte { get; } = [FlottaEtr421, FlottaEtr521S1, FlottaEtr521];

        public static IReadOnlyList<string> Famiglie { get; } = [Elo, StbRegional];

        /// <summary>La famiglia montata su una flotta.</summary>
        public static string FamigliaDi(string flotta) => flotta == FlottaEtr521 ? StbRegional : Elo;

        /// <summary>Le versioni di una famiglia, dalla più vecchia alla più recente.</summary>
        public static IReadOnlyList<string> VersioniDi(string famiglia) => famiglia switch
        {
            Elo => _versioniElo,
            StbRegional => _versioniStb,
            _ => throw new ArgumentOutOfRangeException(nameof(famiglia), famiglia, "Famiglia software sconosciuta."),
        };

        /// <summary>La posizione di una versione nella sua famiglia: più alta, più recente. -1 se non è nel catalogo.</summary>
        public static int Livello(string famiglia, string versione)
        {
            var versioni = VersioniDi(famiglia);
            for (int i = 0; i < versioni.Count; i++)
            {
                if (string.Equals(versioni[i], versione, StringComparison.Ordinal)) return i;
            }

            return -1;
        }

        /// <summary>
        /// Legge una cella del report. Non contano maiuscole, spazi doppi e trattini bassi; il suffisso <c>CR</c> e il numero
        /// che lo segue si tolgono sempre: <c>02.02Cr2</c>, <c>02.02CR3</c> e <c>02.02 CR4</c> sono <c>02.02</c>.
        /// </summary>
        public static CodiceSoftware Interpreta(string? cella)
        {
            string originale = cella?.Trim() ?? string.Empty;
            string testo = _spazi.Replace(originale, " ").Trim().ToUpperInvariant();
            if (testo.Length == 0) return new CodiceSoftware(EsitoCodice.Vuoto, null, null, false, originale);

            var trovato = _codice.Match(testo);
            if (!trovato.Success) return Sconosciuto(originale);

            string scritta = trovato.Groups["famiglia"].Value;
            string versione = Normalizza(scritta, trovato.Groups["numero"].Value.TrimEnd('.'));
            // CR2 è la release ufficiale: solo un numero diverso viene dal trascinamento.
            string cr = trovato.Groups["cr"].Value;
            bool refuso = cr.Length > 0 && cr != "2";

            if (Array.IndexOf(_inesistenti, versione) >= 0) return new CodiceSoftware(EsitoCodice.Inesistente, null, null, false, originale);

            string? famiglia = Array.IndexOf(_versioniElo, versione) >= 0 ? Elo
                : Array.IndexOf(_versioniStb, versione) >= 0 ? StbRegional
                : null;
            // «STB 00.00.0009»: la famiglia scritta e quella della versione non vanno d'accordo.
            bool contraddittorio = scritta.Length > 0 && famiglia is not null && !famiglia.StartsWith(scritta, StringComparison.Ordinal);

            return famiglia is null || contraddittorio
                ? Sconosciuto(originale)
                : new CodiceSoftware(EsitoCodice.Valido, famiglia, versione, refuso, originale);
        }

        private static CodiceSoftware Sconosciuto(string originale) => new(EsitoCodice.Sconosciuto, null, null, false, originale);

        /// <summary>
        /// Porta le scritture di una versione a quella del catalogo. La forma breve (<c>ELO 000009</c>, <c>STB REGIONAL 15</c>)
        /// vale solo con la famiglia scritta: da solo, un numero non dice di che linea è.
        /// </summary>
        private static string Normalizza(string famiglia, string numero)
        {
            if (Array.IndexOf(_scritture0202, numero) >= 0) return "02.02";
            if (famiglia.Length == 0 || !_breve.IsMatch(numero)) return numero;

            int progressivo = int.Parse(numero, CultureInfo.InvariantCulture);
            return (famiglia == Elo ? "00.00." : "08.00.") + progressivo.ToString("D4", CultureInfo.InvariantCulture);
        }
    }
}
