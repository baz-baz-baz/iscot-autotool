using System;
using System.Buffers.Binary;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PersonalAutomationTool.Sites.ImcFiorenza.TimbroFirma
{
    /// <summary>
    /// La firma del tecnico, da un file PNG. Si legge solo un PNG vero e intero; il resto è un errore con il suo motivo. Resta l'inchiostro:
    /// i margini trasparenti o bianchi si tolgono, perché la firma non esca minuscola, e con loro ciò che il file dice di sé (autore, luogo,
    /// programma), che non deve finire nei documenti. Le proporzioni non cambiano mai. Immutabile: si usa da qualunque thread.
    /// </summary>
    public sealed class ImmagineFirma
    {
        private const long GrandezzaMassima = 15 * 1024 * 1024;
        private const long PixelMassimi = 30_000_000;

        /// <summary>Nei documenti la firma è larga pochi centimetri: oltre, i punti in più non si vedono nemmeno in stampa.</summary>
        internal const int LatoMassimo = 1600;

        private static ReadOnlySpan<byte> Inizio => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

        private readonly byte[] _pixel;

        private ImmagineFirma(byte[] pixel, int larghezza, int altezza)
        {
            (_pixel, Larghezza, Altezza) = (pixel, larghezza, altezza);
            var immagine = BitmapSource.Create(larghezza, altezza, 96, 96, PixelFormats.Bgra32, null, pixel, larghezza * 4);
            immagine.Freeze();
            Immagine = immagine;

            var codificatore = new PngBitmapEncoder();
            codificatore.Frames.Add(BitmapFrame.Create(immagine));
            using var file = new MemoryStream();
            codificatore.Save(file);
            Png = file.ToArray();

            // Dai punti e non dal file: due versioni di Windows possono comprimere lo stesso disegno in modo diverso.
            using var impronta = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            impronta.AppendData(BitConverter.GetBytes(larghezza));
            impronta.AppendData(pixel);
            Impronta = Convert.ToHexString(impronta.GetHashAndReset());
        }

        /// <summary>La firma pulita, com'è salvata su questo PC e com'è nei file Excel.</summary>
        public byte[] Png { get; }

        public BitmapSource Immagine { get; }

        public int Larghezza { get; }
        public int Altezza { get; }

        /// <summary>Larghezza diviso altezza.</summary>
        public double Proporzioni => (double)Larghezza / Altezza;

        /// <summary>Cambia solo se cambia il disegno.</summary>
        public string Impronta { get; }

        /// <summary>I colori, tre byte per punto dall'alto: rosso, verde, blu.</summary>
        internal byte[] Colori()
        {
            var colori = new byte[Larghezza * Altezza * 3];
            for (int da = 0, a = 0; da < _pixel.Length; da += 4, a += 3)
                (colori[a], colori[a + 1], colori[a + 2]) = (_pixel[da + 2], _pixel[da + 1], _pixel[da]);
            return colori;
        }

        /// <summary>Quanto ogni punto copre ciò che ha sotto, un byte per punto: è la trasparenza del PNG.</summary>
        internal byte[] Copertura()
        {
            var copertura = new byte[Larghezza * Altezza];
            for (int i = 0; i < copertura.Length; i++) copertura[i] = _pixel[i * 4 + 3];
            return copertura;
        }

        /// <summary>Il file scelto dal tecnico, letto senza bloccarlo. Tocca il disco: fuori dal thread UI.</summary>
        /// <exception cref="InvalidDataException">Non è un PNG valido: il messaggio è da mostrare così com'è.</exception>
        /// <exception cref="IOException">Non si legge.</exception>
        /// <exception cref="UnauthorizedAccessException">Non si legge.</exception>
        public static ImmagineFirma DaFile(string percorso)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(percorso);
            if (!string.Equals(Path.GetExtension(percorso), ".png", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("La firma dev'essere un file .png.");
            using var file = new FileStream(percorso, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (file.Length > GrandezzaMassima) throw new InvalidDataException("Il file è troppo grande per una firma: al massimo 15 MB.");
            var contenuto = new byte[file.Length];
            file.ReadExactly(contenuto);
            return Leggi(contenuto);
        }

        /// <inheritdoc cref="DaFile"/>
        public static ImmagineFirma Leggi(byte[] contenuto)
        {
            ArgumentNullException.ThrowIfNull(contenuto);
            var (larghezza, altezza) = Struttura(contenuto);
            if (larghezza <= 0 || altezza <= 0 || (long)larghezza * altezza > PixelMassimi)
                throw new InvalidDataException("L'immagine è troppo grande per una firma: al massimo 30 milioni di punti.");
            try
            {
                var fotogramma = BitmapFrame.Create(new MemoryStream(contenuto), BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad);
                return Pulisci(Punti(fotogramma), fotogramma.PixelWidth, fotogramma.PixelHeight);
            }
            catch (Exception ex) when (ex is FileFormatException or NotSupportedException or ArgumentException or OverflowException or COMException or IOException)
            {
                throw new InvalidDataException(Rovinato, ex);
            }
        }

        private const string Rovinato = "Il file PNG è rovinato o incompleto: salvalo di nuovo e riprova.";

        /// <summary>
        /// Percorre il file blocco per blocco, controllando la somma di ciascuno. Windows un PNG tagliato a metà lo disegna lo stesso, senza dirlo:
        /// in un documento uscirebbe mezza firma.
        /// </summary>
        private static (int Larghezza, int Altezza) Struttura(ReadOnlySpan<byte> png)
        {
            if (!png.StartsWith(Inizio)) throw new InvalidDataException("Il file non è un'immagine PNG, anche se il nome finisce con .png.");
            (int, int) misure = default;
            bool disegno = false;
            for (int posto = Inizio.Length; png.Length - posto >= 12;)
            {
                uint lunghezza = BinaryPrimitives.ReadUInt32BigEndian(png[posto..]);
                if (lunghezza > png.Length - posto - 12) break;
                var blocco = png.Slice(posto + 4, (int)lunghezza + 4); // nome e contenuto
                if (Somma(blocco) != BinaryPrimitives.ReadUInt32BigEndian(png[(posto + 8 + (int)lunghezza)..])) break;

                if (blocco.StartsWith("IHDR"u8) && lunghezza == 13) misure = (BinaryPrimitives.ReadInt32BigEndian(blocco[4..]), BinaryPrimitives.ReadInt32BigEndian(blocco[8..]));
                else if (blocco.StartsWith("IDAT"u8)) disegno = true;
                else if (blocco.StartsWith("IEND"u8) && disegno && misure != default) return misure;
                posto += 12 + (int)lunghezza;
            }
            throw new InvalidDataException(Rovinato);
        }

        /// <summary>Il CRC-32 dei blocchi di un PNG.</summary>
        private static uint Somma(ReadOnlySpan<byte> dati)
        {
            uint somma = uint.MaxValue;
            foreach (byte b in dati) somma = Resti[(byte)(somma ^ b)] ^ (somma >> 8);
            return ~somma;
        }

        private static readonly uint[] Resti = CreaResti();

        private static uint[] CreaResti()
        {
            var resti = new uint[256];
            for (uint i = 0; i < resti.Length; i++)
            {
                uint resto = i;
                for (int bit = 0; bit < 8; bit++) resto = (resto & 1) == 0 ? resto >> 1 : 0xEDB88320 ^ (resto >> 1);
                resti[i] = resto;
            }
            return resti;
        }

        private static byte[] Punti(BitmapSource immagine)
        {
            if (immagine.Format != PixelFormats.Bgra32) immagine = new FormatConvertedBitmap(immagine, PixelFormats.Bgra32, null, 0);
            var pixel = new byte[immagine.PixelWidth * 4 * immagine.PixelHeight];
            immagine.CopyPixels(pixel, immagine.PixelWidth * 4, 0);
            return pixel;
        }

        private static ImmagineFirma Pulisci(byte[] pixel, int larghezza, int altezza)
        {
            int sinistra = larghezza, destra = -1, sopra = altezza, sotto = -1;
            for (int y = 0; y < altezza; y++)
                for (int x = 0; x < larghezza; x++)
                {
                    if (!SiVede(pixel, (y * larghezza + x) * 4)) continue;
                    (sinistra, destra) = (Math.Min(sinistra, x), Math.Max(destra, x));
                    (sopra, sotto) = (Math.Min(sopra, y), y);
                }
            if (destra < 0) throw new InvalidDataException("L'immagine è vuota: è tutta trasparente o bianca.");

            var ritaglio = new Int32Rect(sinistra, sopra, destra - sinistra + 1, sotto - sopra + 1);
            int lato = Math.Max(ritaglio.Width, ritaglio.Height);
            if (ritaglio.Width == larghezza && ritaglio.Height == altezza && lato <= LatoMassimo) return new ImmagineFirma(pixel, larghezza, altezza);

            BitmapSource pulita = new CroppedBitmap(BitmapSource.Create(larghezza, altezza, 96, 96, PixelFormats.Bgra32, null, pixel, larghezza * 4), ritaglio);
            if (lato > LatoMassimo)
            {
                // Colori già moltiplicati per la trasparenza: rimpicciolendo, il bordo dell'inchiostro non prende il colore dei punti invisibili.
                double scala = (double)LatoMassimo / lato;
                pulita = new TransformedBitmap(new FormatConvertedBitmap(pulita, PixelFormats.Pbgra32, null, 0), new ScaleTransform(scala, scala));
            }
            return new ImmagineFirma(Punti(pulita), pulita.PixelWidth, pulita.PixelHeight);
        }

        /// <summary>Sul foglio bianco si vedrebbe: non è trasparente e non è bianco.</summary>
        private static bool SiVede(byte[] pixel, int i)
        {
            const int Soglia = 8;
            int copertura = pixel[i + 3];
            return copertura > Soglia && (255 - Math.Min(pixel[i], Math.Min(pixel[i + 1], pixel[i + 2]))) * copertura / 255 > Soglia;
        }
    }
}
