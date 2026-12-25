using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PersonalAutomationTool.Sites.ImcFiorenza.TimbroFirma;
using Xunit;

namespace PersonalAutomationTool.Tests.Siti.ImcFiorenza.TimbroFirma
{
    /// <summary>La firma scelta dal tecnico: si accetta solo un PNG vero e intero, e se ne tolgono i margini senza deformarla.</summary>
    public sealed class ImmagineFirmaTests : IDisposable
    {
        private readonly DirectoryInfo _cartella = Directory.CreateTempSubdirectory("PatTests_firma_");

        public void Dispose() => _cartella.Delete(recursive: true);

        private string File(string nome, byte[] contenuto)
        {
            string percorso = Path.Combine(_cartella.FullName, nome);
            System.IO.File.WriteAllBytes(percorso, contenuto);
            return percorso;
        }

        private static string Rifiuto(Func<ImmagineFirma> leggi) => Assert.Throws<InvalidDataException>(leggi).Message;

        [Fact]
        public void MarginiVuoti_ViaSenzaDeformare_EConLaTrasparenza()
        {
            var firma = ImmagineFirma.DaFile(File("firma.PNG", FirmaDiProva.Png(300, 100, margine: 200))); // 700 x 500 con i margini

            Assert.InRange(firma.Larghezza, 280, 310);
            Assert.InRange(firma.Altezza, 80, 120);
            Assert.Contains(firma.Copertura(), c => c == 0);
            Assert.Contains(firma.Copertura(), c => c == 255);
            Assert.True(firma.Immagine.IsFrozen); // si usa da ogni thread

            // Con più o meno margine la firma è la stessa; salvata e riletta non cambia più.
            Assert.Equal(firma.Impronta, ImmagineFirma.Leggi(FirmaDiProva.Png(300, 100, margine: 40)).Impronta);
            Assert.Equal(firma.Impronta, ImmagineFirma.Leggi(firma.Png).Impronta);
            Assert.NotEqual(firma.Impronta, FirmaDiProva.Immagine(320, 100).Impronta);
        }

        /// <summary>Una scansione ha il fondo bianco e non trasparente: i margini sono vuoti lo stesso.</summary>
        [Fact]
        public void FondoBianco_MarginiViaLoStesso()
        {
            var firma = ImmagineFirma.Leggi(FirmaDiProva.Png(300, 100, 200, Colors.White));
            Assert.InRange(firma.Larghezza, 280, 310);
            Assert.InRange(firma.Altezza, 80, 120);
        }

        [Fact]
        public void FirmaEnorme_RimpicciolitaInProporzione()
        {
            var firma = ImmagineFirma.Leggi(FirmaDiProva.Png(4000, 1000, 20));
            Assert.Equal(ImmagineFirma.LatoMassimo, firma.Larghezza);
            Assert.InRange(firma.Proporzioni, 3.7, 4.3);
        }

        [Fact]
        public void NonUnPng_Rifiutato()
        {
            Assert.Contains(".png", Rifiuto(() => ImmagineFirma.DaFile(File("firma.jpg", FirmaDiProva.Png()))));
            Assert.Contains("non è un'immagine PNG", Rifiuto(() => ImmagineFirma.DaFile(File("rinominata.png", [0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3, 4, 5, 6, 7, 8]))));
            Assert.Contains("non è un'immagine PNG", Rifiuto(() => ImmagineFirma.DaFile(File("vuota.png", []))));
        }

        /// <summary>Windows un PNG tagliato lo disegna lo stesso: nel documento uscirebbe mezza firma.</summary>
        [Fact]
        public void PngRovinato_Rifiutato()
        {
            byte[] intero = FirmaDiProva.Png(), tagliato = intero[..(intero.Length / 2)], cambiato = [.. intero];
            cambiato[intero.Length / 2] ^= 0xFF;

            Assert.Contains("rovinato", Rifiuto(() => ImmagineFirma.Leggi(tagliato)));
            Assert.Contains("rovinato", Rifiuto(() => ImmagineFirma.Leggi(cambiato)));
            Assert.Contains("rovinato", Rifiuto(() => ImmagineFirma.Leggi(intero[..^12]))); // manca solo la fine
            Assert.Contains("rovinato", Rifiuto(() => ImmagineFirma.Leggi(intero[..8])));
        }

        [Fact]
        public void PngVuoto_Rifiutato()
        {
            foreach (var colore in new[] { Colors.Transparent, Colors.White })
            {
                var pixel = Enumerable.Repeat(new[] { colore.B, colore.G, colore.R, colore.A }, 100).SelectMany(p => p).ToArray();
                var png = new PngBitmapEncoder();
                png.Frames.Add(BitmapFrame.Create(BitmapSource.Create(10, 10, 96, 96, PixelFormats.Bgra32, null, pixel, 40)));
                using var file = new MemoryStream();
                png.Save(file);
                Assert.Contains("vuota", Rifiuto(() => ImmagineFirma.Leggi(file.ToArray())));
            }
        }

        /// <summary>Nel file salvato resta solo il disegno: né autore, né programma, né data.</summary>
        [Fact]
        public void SalvandolaRestaSoloIlDisegno()
        {
            byte[] png = FirmaDiProva.Png();
            byte[] nota = [.. "tEXt"u8, .. "Author\0Nome Inventato"u8];
            byte[] blocco = [.. BitConverter.GetBytes(nota.Length - 4).Reverse(), .. nota, .. BitConverter.GetBytes(Crc(nota)).Reverse()];
            byte[] conNota = [.. png[..33], .. blocco, .. png[33..]]; // dopo l'intestazione
            Assert.Contains("Nome Inventato", Encoding.Latin1.GetString(conNota));

            Assert.DoesNotContain("Nome Inventato", Encoding.Latin1.GetString(ImmagineFirma.Leggi(conNota).Png));
        }

        private static uint Crc(byte[] dati)
        {
            uint somma = uint.MaxValue;
            foreach (byte b in dati)
            {
                somma ^= b;
                for (int i = 0; i < 8; i++) somma = (somma & 1) == 0 ? somma >> 1 : 0xEDB88320 ^ (somma >> 1);
            }
            return ~somma;
        }
    }
}
