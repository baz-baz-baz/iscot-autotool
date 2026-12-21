using System.Windows.Media;

namespace PersonalAutomationTool.Sites.ImcAvMilano.Core.Converters
{
    /// <summary>
    /// Il colore di riconoscimento di ogni flotta di IMC AV Milano (il quadratino "fdot" del mockup): solo un segno accanto
    /// al nome, mai lo sfondo di un pulsante intero. Uguali nel tema chiaro e in quello scuro.
    ///
    /// <para>
    /// Stanno qui e non nel tema della shell (AUDIT_SITI.md §7.9): le flotte sono di Milano, e la shell non conosce nessun
    /// dominio. Pennelli congelati: valori costanti, non stato del sito.
    /// </para>
    /// </summary>
    public static class ColoriFlotte
    {
        public static readonly Brush E404P = Crea(0x94, 0xA3, 0xB8);
        public static readonly Brush Etr700 = Crea(0x7C, 0xB3, 0x42);
        public static readonly Brush Etr1000 = Crea(0x4F, 0x8F, 0xDB);
        public static readonly Brush Etr1000If = Crea(0xE5, 0x67, 0x7A);
        public static readonly Brush Etr1001Fh = Crea(0x8B, 0x6F, 0xD8);
        public static readonly Brush Etr421 = Crea(0xD1, 0x9A, 0x3A);
        public static readonly Brush Etr521 = Crea(0x3F, 0xA7, 0xA0);
        public static readonly Brush Etr522 = Crea(0xC7, 0x7D, 0xBA);

        /// <summary>Il colore per una chiave di <see cref="ColoreFlottaConverter.ChiaveRisorsa"/>; null per una flotta sconosciuta.</summary>
        internal static Brush? PerChiave(string chiave) => chiave switch
        {
            "BrushFlottaE404P" => E404P,
            "BrushFlottaEtr700" => Etr700,
            "BrushFlottaEtr1000" => Etr1000,
            "BrushFlottaEtr1000If" => Etr1000If,
            "BrushFlottaEtr1001Fh" => Etr1001Fh,
            "BrushFlottaEtr421" => Etr421,
            "BrushFlottaEtr521" => Etr521,
            "BrushFlottaEtr522" => Etr522,
            _ => null,
        };

        private static SolidColorBrush Crea(byte rosso, byte verde, byte blu)
        {
            var pennello = new SolidColorBrush(Color.FromRgb(rosso, verde, blu));
            pennello.Freeze();
            return pennello;
        }
    }
}
