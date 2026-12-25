using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using PersonalAutomationTool.Sites.ImcFiorenza.TimbroFirma;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Documenti
{
    /// <summary>
    /// Aggiunge scritte sopra una pagina di un PDF senza toccarne un byte: ciò che è nuovo va in coda al file, come prevede il
    /// formato («incremental update», ISO 32000 §7.5.6). L'originale resta quindi intero dentro il documento compilato.
    /// </summary>
    internal sealed class AggiuntaPdf
    {
        private readonly byte[] _originale;
        private readonly MemoryStream _uscita = new();
        private readonly SortedDictionary<int, long> _posizioni = [];
        private int _prossimo;

        /// <param name="primoLibero">Il primo numero di oggetto libero: la chiave <c>/Size</c> dell'originale.</param>
        public AggiuntaPdf(byte[] originale, int primoLibero)
        {
            _originale = originale;
            _prossimo = primoLibero;
            _uscita.Write(originale);
            Scrivi("\n");
        }

        public int Riserva() => _prossimo++;

        public void Oggetto(int numero, string contenuto)
        {
            _posizioni[numero] = _uscita.Position;
            Scrivi($"{numero} 0 obj\n{contenuto}\nendobj\n");
        }

        /// <param name="chiavi">Le voci del dizionario oltre a lunghezza e compressione, es. <c>/Length1 1234</c>.</param>
        public void Stream(int numero, byte[] dati, string chiavi = "")
        {
            using var compressi = new MemoryStream();
            using (var zlib = new ZLibStream(compressi, CompressionLevel.Optimal, leaveOpen: true)) zlib.Write(dati);
            StreamGrezzo(numero, compressi.ToArray(), $"{chiavi}/Filter/FlateDecode");
        }

        /// <summary>Incorpora il carattere, con i soli segni usati, e restituisce il numero dell'oggetto da nominare nella pagina.</summary>
        public int Carattere(CarattereArial arial)
        {
            byte[] file = arial.Sottoinsieme();
            int tipo0 = Riserva(), cid = Riserva(), descrittore = Riserva(), dati = Riserva(), unicode = Riserva();
            // Sei lettere davanti al nome segnano un carattere incorporato in parte: qui dipendono dal contenuto.
            string sigla = new([.. SHA256.HashData(file).Take(6).Select(b => (char)('A' + b % 26))]);
            string nome = $"{sigla}+ArialMT";

            Oggetto(tipo0, $"<</Type/Font/Subtype/Type0/BaseFont/{nome}/Encoding/Identity-H/DescendantFonts[{cid} 0 R]/ToUnicode {unicode} 0 R>>");
            Oggetto(cid, $"<</Type/Font/Subtype/CIDFontType2/BaseFont/{nome}/CIDSystemInfo<</Registry(Adobe)/Ordering(Identity)/Supplement 0>>" +
                         $"/CIDToGIDMap/Identity/DW 1000/W{arial.Larghezze()}/FontDescriptor {descrittore} 0 R>>");
            Oggetto(descrittore, $"<</Type/FontDescriptor/FontName/{nome}/Flags 32/FontBBox[-665 -325 2000 1040]/ItalicAngle 0" +
                                 $"/Ascent {arial.Ascendente}/Descent {arial.Discendente}/CapHeight {arial.Maiuscole}/StemV 88/FontFile2 {dati} 0 R>>");
            Stream(dati, file, $"/Length1 {file.Length}");
            Stream(unicode, Encoding.ASCII.GetBytes(arial.TabellaUnicode()));
            return tipo0;
        }

        /// <summary>Incorpora un'immagine con la sua trasparenza e restituisce il numero dell'oggetto da nominare nella pagina.</summary>
        public int Immagine(ImmagineFirma immagine)
        {
            int disegno = Riserva(), trasparenza = Riserva();
            string misure = $"/Type/XObject/Subtype/Image/Width {immagine.Larghezza}/Height {immagine.Altezza}/BitsPerComponent 8";
            Stream(disegno, immagine.Colori(), $"{misure}/ColorSpace/DeviceRGB/SMask {trasparenza} 0 R");
            Stream(trasparenza, immagine.Copertura(), $"{misure}/ColorSpace/DeviceGray");
            return disegno;
        }

        /// <summary>Chiude il file con l'indice degli oggetti nuovi, che rimanda a quello dell'originale.</summary>
        /// <param name="indicePrecedente">La posizione dell'indice dell'originale (<c>startxref</c>).</param>
        /// <param name="radice">I riferimenti dell'originale, es. <c>/Root 1 0 R/Info 2 0 R</c>.</param>
        /// <param name="identificativo">La prima metà di <c>/ID</c>, che non cambia mai nella vita di un documento.</param>
        public byte[] Chiudi(long indicePrecedente, string radice, string identificativo)
        {
            int indice = Riserva();
            long posizione = _uscita.Position;
            _posizioni[indice] = posizione;

            // Una riga per oggetto: tipo (1 byte), posizione (4), generazione (1).
            var righe = new MemoryStream();
            var sezioni = new StringBuilder();
            int inizio = -1, precedente = -2, quanti = 0;
            foreach (var (numero, dove) in _posizioni)
            {
                if (numero != precedente + 1)
                {
                    if (quanti > 0) sezioni.Append(CultureInfo.InvariantCulture, $"{inizio} {quanti} ");
                    (inizio, quanti) = (numero, 0);
                }
                quanti++;
                precedente = numero;
                righe.Write([1, (byte)(dove >> 24), (byte)(dove >> 16), (byte)(dove >> 8), (byte)dove, 0]);
            }
            sezioni.Append(CultureInfo.InvariantCulture, $"{inizio} {quanti}");

            string nuovo = Convert.ToHexString(MD5.HashData(_uscita.ToArray()));
            StreamGrezzo(indice, righe.ToArray(),
                $"/Type/XRef/Size {indice + 1}/W[1 4 1]/Index[{sezioni}]/Prev {indicePrecedente}{radice}/ID[<{identificativo}><{nuovo}>]");
            Scrivi($"startxref\n{posizione}\n%%EOF\n");

            byte[] finale = _uscita.ToArray();
            if (!finale.AsSpan(0, _originale.Length).SequenceEqual(_originale))
                throw new InvalidOperationException("Il modello è cambiato durante la compilazione.");
            return finale;
        }

        /// <summary>Un numero come lo vuole il PDF: punto decimale, mai la notazione esponenziale.</summary>
        public static string Numero(double valore) => valore.ToString("0.###", CultureInfo.InvariantCulture);

        private void StreamGrezzo(int numero, byte[] dati, string chiavi)
        {
            _posizioni[numero] = _uscita.Position;
            Scrivi($"{numero} 0 obj\n<<{chiavi}/Length {dati.Length}>>\nstream\n");
            _uscita.Write(dati);
            Scrivi("\nendstream\nendobj\n");
        }

        private void Scrivi(string testo) => _uscita.Write(Encoding.Latin1.GetBytes(testo));
    }
}
