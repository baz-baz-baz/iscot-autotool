using System;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace PersonalAutomationTool.Sites.ImcFiorenza.TimbroFirma
{
    /// <summary>
    /// Ciò che va nel riquadro «Timbro e Firma» di ISCOT: il CID del tecnico, sempre in maiuscolo, e la sua firma. Immutabile: chi genera un
    /// documento ne usa uno dall'inizio alla fine, anche se intanto cambiano le Impostazioni.
    /// </summary>
    public sealed partial class TimbroIscot
    {
        /// <summary>Il nome della sezione nelle Impostazioni.</summary>
        internal const string Sezione = "Timbro e Firma (ISCOT)";

        public TimbroIscot(string? cid, ImmagineFirma? firma) => (Cid, Firma) = (Maiuscolo(cid), firma);

        /// <summary>Niente da scrivere: il riquadro resta com'è nel modello.</summary>
        public static TimbroIscot Vuoto { get; } = new(null, null);

        public string Cid { get; }
        public ImmagineFirma? Firma { get; }

        public bool Assente => Cid.Length == 0 && Firma is null;

        /// <summary>Cambia se cambiano il CID o la firma; vuota se non c'è niente. Del CID resta solo l'impronta.</summary>
        public string Impronta => Assente ? string.Empty : Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{Cid}\0{Firma?.Impronta}")));

        /// <summary>Che cosa manca, da dire prima di generare un documento; null se c'è tutto. Non ferma nulla.</summary>
        public string? Avviso => (Cid.Length > 0, Firma is not null) switch
        {
            (true, true) => null,
            (true, false) => $"Firma PNG non configurata: nel riquadro «Timbro e Firma» va solo il CID. Si carica in Impostazioni, «{Sezione}».",
            (false, true) => $"CID non impostato in Impostazioni, «{Sezione}»: nel riquadro «Timbro e Firma» va solo la firma.",
            _ => $"CID e firma PNG non impostati in Impostazioni, «{Sezione}»: il riquadro «Timbro e Firma» resta vuoto.",
        };

        /// <summary>Un CID come va scritto: senza spazi attorno e in stampatello maiuscolo.</summary>
        internal static string Maiuscolo(string? cid) => string.IsNullOrWhiteSpace(cid) ? string.Empty : Spazi().Replace(cid.Trim(), " ").ToUpperInvariant();

        [GeneratedRegex(@"\s+")]
        private static partial Regex Spazi();
    }
}
