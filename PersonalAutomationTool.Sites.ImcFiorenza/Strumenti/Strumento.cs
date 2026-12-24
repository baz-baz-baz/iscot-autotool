using System;
using System.Globalization;
using System.Linq;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Strumenti
{
    /// <summary>Come sta la taratura di uno strumento in un certo giorno.</summary>
    public enum StatoTaratura
    {
        Valida,
        /// <summary>Scade entro <see cref="Strumento.GiorniDiPreavviso"/> giorni.</summary>
        InScadenza,
        Scaduta,
        /// <summary>La data non si conosce.</summary>
        SenzaScadenza,
    }

    /// <summary>Uno strumento di misura tarato del cantiere di Fiorenza: una riga della tabella <c>strumenti</c>. Immutabile.</summary>
    /// <param name="Id">La chiave nel database; 0 se non c'è ancora.</param>
    /// <param name="Seriale">Come si legge sullo strumento e come finisce nei documenti. Unico: vedi <see cref="Chiave"/>.</param>
    /// <param name="Scadenza">L'ultimo giorno di validità della taratura.</param>
    public sealed record Strumento(long Id, string Nome, string Seriale, DateOnly? Scadenza, string Note)
    {
        public const int GiorniDiPreavviso = 30;

        /// <summary>Come si mostra e si scrive nei documenti.</summary>
        public const string FormatoData = "dd/MM/yyyy";

        /// <summary>Come sta nel database e nel file condiviso.</summary>
        internal const string FormatoArchivio = "yyyy-MM-dd";

        private static readonly string[] Formati = [FormatoData, "d/M/yyyy", "dd/MM/yy", "d/M/yy", FormatoArchivio];

        [System.Text.Json.Serialization.JsonIgnore]
        public string Chiave => ChiaveDi(Seriale);

        [System.Text.Json.Serialization.JsonIgnore]
        public string TestoScadenza => Scadenza?.ToString(FormatoData, CultureInfo.InvariantCulture) ?? string.Empty;

        /// <summary>
        /// Il numero di serie senza ciò che cambia da chi lo scrive: maiuscole, spazi, trattini, la O al posto dello zero e la I al posto
        /// dell'uno. «ABC 005», «abc-005» e «ABCOO5» sono lo stesso strumento.
        /// </summary>
        public static string ChiaveDi(string? seriale) =>
            string.Concat((seriale ?? string.Empty).ToUpperInvariant().Where(char.IsAsciiLetterOrDigit)).Replace('O', '0').Replace('I', '1');

        public StatoTaratura Stato(DateOnly giorno) => StatoDi(Scadenza, giorno);

        public static StatoTaratura StatoDi(DateOnly? scadenza, DateOnly giorno) => scadenza switch
        {
            null => StatoTaratura.SenzaScadenza,
            { } fino when fino < giorno => StatoTaratura.Scaduta,
            { } fino when fino <= giorno.AddDays(GiorniDiPreavviso) => StatoTaratura.InScadenza,
            _ => StatoTaratura.Valida,
        };

        /// <summary>«Valida fino al 08/04/2027», «Scade fra 12 giorni», «Scaduta da 50 giorni».</summary>
        public static string Descrivi(DateOnly? scadenza, DateOnly giorno)
        {
            if (scadenza is not { } fino) return "Scadenza non indicata";
            int giorni = fino.DayNumber - giorno.DayNumber;
            return StatoDi(scadenza, giorno) switch
            {
                StatoTaratura.Scaduta => giorni == -1 ? "Scaduta da ieri" : $"Scaduta da {-giorni} giorni",
                StatoTaratura.InScadenza => giorni switch { 0 => "Scade oggi", 1 => "Scade domani", _ => $"Scade fra {giorni} giorni" },
                _ => $"Valida fino al {fino.ToString(FormatoData, CultureInfo.InvariantCulture)}",
            };
        }

        /// <summary>
        /// Come <see cref="Descrivi"/>, per un lavoro che può essere di un altro giorno: solo date, mai «oggi» o «fra 12 giorni», che si
        /// leggerebbero a partire da adesso.
        /// </summary>
        public static string DescriviPerIntervento(DateOnly? scadenza, DateOnly intervento)
        {
            if (scadenza is not { } fino) return "Scadenza non indicata";
            string data = fino.ToString(FormatoData, CultureInfo.InvariantCulture);
            return StatoDi(scadenza, intervento) switch
            {
                StatoTaratura.Scaduta => $"Scaduta il {data}, prima dell'intervento",
                StatoTaratura.InScadenza => $"Valida il giorno dell'intervento, fino al {data}",
                _ => $"Valida fino al {data}",
            };
        }

        /// <summary>Una data scritta come nei documenti (anche con punti o trattini, anche con l'anno di due cifre); null se non si capisce.</summary>
        public static DateOnly? LeggiData(string? testo)
        {
            string pulito = (testo ?? string.Empty).Trim();
            if (DateOnly.TryParseExact(pulito, FormatoArchivio, CultureInfo.InvariantCulture, DateTimeStyles.None, out var archivio)) return archivio;
            return DateOnly.TryParseExact(pulito.Replace('.', '/').Replace('-', '/').Replace(" ", string.Empty, StringComparison.Ordinal), Formati,
                CultureInfo.InvariantCulture, DateTimeStyles.None, out var data) ? data : null;
        }
    }
}
