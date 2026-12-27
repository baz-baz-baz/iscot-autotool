using System;
using System.Linq;
using PersonalAutomationTool.Sites.ImcFiorenza.Documenti;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Pagine
{
    /// <summary>
    /// La maschera di un orario, «__:__»: cinque posti, i due punti fermi, solo ore da 00 a 23 e minuti da 00 a 59. Dice che cosa resta scritto e
    /// dove va il cursore a ogni tasto; il campo è <see cref="CampoOra"/>. Funzioni pure.
    /// </summary>
    internal static class MascheraOra
    {
        public const string Vuota = "__:__";
        private const char Posto = '_';

        /// <summary>Tutte le cifre ci sono: è un orario.</summary>
        public static bool Intera(string testo) => EMaschera(testo) && !testo.Contains(Posto);

        private static bool EMaschera(string testo) => testo.Length == Vuota.Length && testo[2] == ':' && testo.Where((_, n) => n != 2).All(c => c == Posto || char.IsAsciiDigit(c));

        /// <summary>La maschera di un testo, anche incollato: «8.30», «0830», «8». Null se non è un orario.</summary>
        public static string? Di(string testo)
        {
            testo = testo.Trim();
            if (testo.Length == 0) return Vuota;
            if (EMaschera(testo) && !Intera(testo)) return testo;
            if (testo.Length is 3 or 4 && testo.All(char.IsAsciiDigit)) testo = testo.Insert(testo.Length - 2, ":");
            return DataOra.Ora(testo) is { } ora ? DataOra.Testo(ora) : null;
        }

        /// <summary>
        /// Una cifra al posto del cursore. Una che non può stare lì aiuta: «8» nelle ore è 08, «7» nei minuti è 07, e il cursore passa oltre; se non
        /// può proprio starci («25») non succede nulla.
        /// </summary>
        public static (string Testo, int Cursore) Cifra(string testo, int cursore, char cifra)
        {
            char[] posti = (EMaschera(testo) ? testo : Vuota).ToCharArray();
            if (cursore == 2) cursore = 3;
            switch (cursore)
            {
                case 0 when cifra > '2':
                    (posti[0], posti[1], cursore) = ('0', cifra, 3);
                    break;
                case 0:
                    if (cifra == '2' && posti[1] > '3') posti[1] = Posto;
                    (posti[0], cursore) = (cifra, 1);
                    break;
                case 1:
                    if (posti[0] == Posto) posti[0] = '0';
                    if (posti[0] == '2' && cifra > '3') return (testo, 1);
                    (posti[1], cursore) = (cifra, 3);
                    break;
                case 3 when cifra > '5':
                    (posti[3], posti[4], cursore) = ('0', cifra, 5);
                    break;
                case 3:
                    (posti[3], cursore) = (cifra, 4);
                    break;
                case 4:
                    if (posti[3] == Posto) posti[3] = '0';
                    (posti[4], cursore) = (cifra, 5);
                    break;
                default:
                    return (testo, cursore);
            }
            return (new string(posti), cursore);
        }

        /// <summary>Toglie le cifre fra due posizioni; i due punti restano.</summary>
        public static string Cancella(string testo, int da, int a) => !EMaschera(testo) ? Vuota : new string([.. testo.Select((c, n) => n >= da && n < a && n != 2 ? Posto : c)]);

        /// <summary>Lasciando il campo: «1_:__» è l'una e «12:3_» le 12:30. Senza l'ora non è un orario, e resta vuoto.</summary>
        public static string Completa(string testo)
        {
            if (!EMaschera(testo) || Intera(testo)) return testo;
            string ore = testo[..2].Trim(Posto);
            return ore.Length == 0 ? Vuota : $"{ore.PadLeft(2, '0')}:{testo[3..].Replace(Posto, '0')}";
        }

        /// <summary>Su o giù di uno, le ore o i minuti: dopo le 23 vengono le 00, e l'altra parte non si muove. Da vuoto si parte da 00:00.</summary>
        public static string Sposta(string testo, bool minuti, int passo)
        {
            if (Di(Completa(testo)) is not { } da || da == Vuota) return "00:00";
            int ore = int.Parse(da[..2]), min = int.Parse(da[3..]);
            return minuti ? $"{ore:00}:{(min + passo + 60) % 60:00}" : $"{(ore + passo + 24) % 24:00}:{min:00}";
        }
    }
}
