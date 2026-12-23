using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Media;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Documenti
{
    /// <summary>
    /// L'Arial di Windows, lo stesso carattere della dichiarazione di conformità: le misure per far stare un testo sulla sua riga
    /// e la parte da incorporare nel PDF, così il documento si legge uguale su qualunque PC. Un oggetto per documento.
    /// </summary>
    internal sealed class CarattereArial
    {
        private readonly GlyphTypeface _carattere;
        private readonly SortedDictionary<ushort, int> _usati = [];

        public CarattereArial()
        {
            var arial = new Typeface(new FontFamily("Arial"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
            if (!arial.TryGetGlyphTypeface(out _carattere!) || !_carattere.FamilyNames.Values.Contains("Arial"))
                throw new DocumentoException("Su questo PC manca il carattere Arial, con cui è scritta la dichiarazione di conformità.");
        }

        /// <summary>I caratteri di <paramref name="testo"/> che Arial non ha (es. le faccine).</summary>
        public IReadOnlyList<string> Mancanti(string testo) =>
            [.. testo.EnumerateRunes().Where(r => !_carattere.CharacterToGlyphMap.ContainsKey(r.Value)).Select(r => r.ToString()).Distinct()];

        /// <summary>La larghezza di una riga di testo, in punti.</summary>
        public double Larghezza(string testo, double corpo) =>
            testo.EnumerateRunes().Sum(r => _carattere.CharacterToGlyphMap.TryGetValue(r.Value, out ushort glifo) ? _carattere.AdvanceWidths[glifo] : 0) * corpo;

        /// <summary>Il testo come lo scrive un PDF con questo carattere; i segni usati finiranno in <see cref="Sottoinsieme"/>.</summary>
        public string Codifica(string testo)
        {
            var esadecimale = new StringBuilder("<");
            foreach (var runa in testo.EnumerateRunes())
            {
                ushort glifo = _carattere.CharacterToGlyphMap[runa.Value];
                _usati[glifo] = runa.Value;
                esadecimale.Append(glifo.ToString("X4", CultureInfo.InvariantCulture));
            }
            return esadecimale.Append('>').ToString();
        }

        /// <summary>Il file del carattere, con i soli segni usati.</summary>
        public byte[] Sottoinsieme() => _carattere.ComputeSubset([.. _usati.Keys]);

        /// <summary>Le larghezze dei segni usati, come le vuole la chiave <c>/W</c>.</summary>
        public string Larghezze() => "[" + string.Concat(_usati.Keys.Select(g => $"{g}[{PerMille(_carattere.AdvanceWidths[g])}]")) + "]";

        public int Ascendente => PerMille(_carattere.Baseline);
        public int Discendente => -PerMille(_carattere.Height - _carattere.Baseline);
        public int Maiuscole => PerMille(_carattere.CapsHeight);

        /// <summary>La tabella che permette di cercare e copiare il testo dal PDF.</summary>
        public string TabellaUnicode()
        {
            var testo = new StringBuilder("/CIDInit /ProcSet findresource begin\n12 dict begin\nbegincmap\n")
                .Append("/CIDSystemInfo <</Registry(Adobe)/Ordering(UCS)/Supplement 0>> def\n/CMapName/Adobe-Identity-UCS def\n/CMapType 2 def\n")
                .Append("1 begincodespacerange\n<0000><FFFF>\nendcodespacerange\n");
            foreach (var gruppo in _usati.Chunk(100)) // non più di 100 righe per blocco: lo dice il formato
            {
                testo.Append(CultureInfo.InvariantCulture, $"{gruppo.Length} beginbfchar\n");
                foreach (var (glifo, codice) in gruppo)
                {
                    testo.Append(CultureInfo.InvariantCulture, $"<{glifo:X4}><");
                    foreach (char c in char.ConvertFromUtf32(codice)) testo.Append(((int)c).ToString("X4", CultureInfo.InvariantCulture));
                    testo.Append(">\n");
                }
                testo.Append("endbfchar\n");
            }
            return testo.Append("endcmap\nCMapName currentdict /CMap defineresource pop\nend\nend").ToString();
        }

        private static int PerMille(double valore) => (int)Math.Round(valore * 1000);
    }
}
