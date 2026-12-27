using System;
using System.Globalization;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Documenti
{
    /// <summary>
    /// Le date e le ore delle celle Excel che le vogliono vere: nel file va un numero, e a scriverlo in lettere («mercoledì 23 dicembre
    /// 2026») ci pensa il formato della cella. Qui si passa da ciò che scrive chi compila al numero, e a come Excel lo mostrerà.
    /// </summary>
    internal static class DataOra
    {
        /// <summary>Il giorno zero di Excel, giusto per ogni data dal marzo 1900 in poi.</summary>
        private static readonly DateTime GiornoZero = new(1899, 12, 30);

        private static readonly string[] FormatiData = ["d/M/yyyy", "d/M/yy", "d-M-yyyy", "d-M-yy", "d.M.yyyy", "d.M.yy", "ddMMyyyy", "ddMMyy"];
        private static readonly string[] FormatiOra = ["H:mm", "H.mm", "%H"];

        /// <summary>Il numero che Excel tiene nella cella; null se il testo non è una data (o un'ora) o non si capisce quale.</summary>
        public static double? Numero(TipoCampo tipo, string testo) => tipo switch
        {
            TipoCampo.Data => (Data(testo) - GiornoZero)?.TotalDays,
            TipoCampo.Ora => Ora(testo)?.TotalDays,
            _ => throw new ArgumentOutOfRangeException(nameof(tipo)),
        };

        /// <summary>Il testo come lo mostrano le celle del modulo: la data per esteso, l'ora come 1:30. Null se non si capisce.</summary>
        public static string? Riscrivi(TipoCampo tipo, string testo) => tipo switch
        {
            TipoCampo.Data => Data(testo)?.ToString(CultureInfo.CurrentCulture.DateTimeFormat.LongDatePattern, CultureInfo.CurrentCulture),
            TipoCampo.Ora => Ora(testo) is { } ora ? $"{ora.Hours}:{ora.Minutes:00}" : null,
            _ => throw new ArgumentOutOfRangeException(nameof(tipo)),
        };

        public static DateTime? Data(string testo)
        {
            testo = testo.Trim();
            var cultura = CultureInfo.CurrentCulture;
            bool letta = DateTime.TryParseExact(testo, FormatiData, CultureInfo.InvariantCulture, DateTimeStyles.None, out var data)
                         || DateTime.TryParseExact(testo, [cultura.DateTimeFormat.LongDatePattern, "d MMMM yyyy"], cultura, DateTimeStyles.None, out data);
            // Un anno sbagliato di battitura («0226») è una data per il calendario, non per un intervento.
            return letta && data.Year is >= 2000 and < 2100 ? data : null;
        }

        /// <summary>Ore e minuti, fino a 23:59 come accetta la cella del modulo.</summary>
        public static TimeSpan? Ora(string testo) =>
            DateTime.TryParseExact(testo.Trim(), FormatiOra, CultureInfo.InvariantCulture, DateTimeStyles.NoCurrentDateDefault, out var ora) ? ora.TimeOfDay : null;

        /// <summary>Ore e minuti come sull'orologio: «08:05».</summary>
        public static string Testo(TimeSpan ora) => $"{(int)ora.TotalHours:00}:{ora.Minutes:00}";
    }
}
