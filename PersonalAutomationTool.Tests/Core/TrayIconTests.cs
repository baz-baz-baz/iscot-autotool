using System;
using System.Buffers.Binary;
using System.IO;
using Xunit;
using PersonalAutomationTool.Sites.ImcAvMilano.Core;
using PersonalAutomationTool.Shell.Infrastruttura;

namespace PersonalAutomationTool.Tests.Core
{
    /// <summary>
    /// Tier 1: la scelta dell'immagine di un file <c>.ico</c> da cui <see cref="TrayIcon"/> ricava l'icona
    /// dell'area di notifica (§6.1-quadragies-octies di PROJECT_MEMORY.md) — l'unica parte di quella
    /// classe che non parla con la shell di Windows. Il resto (registrazione dell'icona, menu, notifiche)
    /// è Tier 3 come <c>SingleInstanceGuard.ActivateExistingInstance</c>: verificato sull'app reale.
    /// </summary>
    public sealed class TrayIconTests
    {
        /// <summary>
        /// Costruisce un <c>.ico</c> sintetico: intestazione, una voce per immagine, poi i byte di ogni
        /// immagine (riempiti con il proprio lato, così il test può riconoscere quale è stata scelta).
        /// </summary>
        private static byte[] CreaIco(params (int Lato, int Bit)[] immagini)
        {
            const int Intestazione = 6;
            const int Voce = 16;
            const int LunghezzaImmagine = 8;

            var ico = new byte[Intestazione + immagini.Length * (Voce + LunghezzaImmagine)];
            BinaryPrimitives.WriteUInt16LittleEndian(ico.AsSpan(2), 1);
            BinaryPrimitives.WriteUInt16LittleEndian(ico.AsSpan(4), (ushort)immagini.Length);

            int offsetDati = Intestazione + immagini.Length * Voce;
            for (int i = 0; i < immagini.Length; i++)
            {
                (int lato, int bit) = immagini[i];
                Span<byte> voce = ico.AsSpan(Intestazione + i * Voce, Voce);
                voce[0] = (byte)(lato >= 256 ? 0 : lato);
                voce[1] = (byte)(lato >= 256 ? 0 : lato);
                BinaryPrimitives.WriteUInt16LittleEndian(voce[4..], 1);
                BinaryPrimitives.WriteUInt16LittleEndian(voce[6..], (ushort)bit);
                BinaryPrimitives.WriteUInt32LittleEndian(voce[8..], LunghezzaImmagine);
                BinaryPrimitives.WriteUInt32LittleEndian(voce[12..], (uint)(offsetDati + i * LunghezzaImmagine));

                ico.AsSpan(offsetDati + i * LunghezzaImmagine, LunghezzaImmagine).Fill((byte)(lato & 0xFF));
            }

            return ico;
        }

        private static int LatoScelto(byte[] ico, int richiesto)
        {
            var scelta = TrayIcon.TrovaImmagineMigliore(ico, richiesto);
            Assert.NotNull(scelta);
            Assert.Equal(8, scelta.Value.Lunghezza);
            return ico[scelta.Value.Offset];
        }

        [Fact]
        public void DimensioneEsatta_VieneScelta()
        {
            byte[] ico = CreaIco((256, 32), (48, 32), (32, 32), (16, 32));

            Assert.Equal(16, LatoScelto(ico, 16));
            Assert.Equal(32, LatoScelto(ico, 32));
        }

        [Fact]
        public void SenzaDimensioneEsatta_SceglieLaPiuPiccolaFraLeSufficienti()
        {
            // 150% di scala: l'area di notifica vuole 24 px. Ridurre la 32 resta nitido, ingrandire la 16 no.
            byte[] ico = CreaIco((16, 32), (256, 32), (32, 32), (48, 32));

            Assert.Equal(32, LatoScelto(ico, 24));
        }

        [Fact]
        public void NessunaSufficiente_SceglieLaPiuGrande()
        {
            byte[] ico = CreaIco((16, 32), (48, 32), (32, 32));

            Assert.Equal(48, LatoScelto(ico, 64));
        }

        [Fact]
        public void LatoDichiaratoZero_ValeDuecentocinquantasei()
        {
            // Nel formato .ico un lato di 256 px si scrive 0: non deve essere letto come "la più piccola".
            byte[] ico = CreaIco((256, 32), (48, 32));

            var scelta = TrayIcon.TrovaImmagineMigliore(ico, 200);

            Assert.NotNull(scelta);
            Assert.Equal(0, ico[scelta.Value.Offset]); // 256 & 0xFF
        }

        [Fact]
        public void APariDimensione_VinceLaProfonditaDiColoreMaggiore()
        {
            byte[] ico = CreaIco((16, 8), (16, 32), (16, 4));

            var scelta = TrayIcon.TrovaImmagineMigliore(ico, 16);

            Assert.NotNull(scelta);
            // I dati della seconda immagine (16 px, 32 bit) iniziano dopo intestazione, 3 voci e la prima immagine.
            Assert.Equal(6 + 3 * 16 + 8, scelta.Value.Offset);
        }

        [Fact]
        public void VoceConDatiFuoriDalFile_VieneIgnorata()
        {
            byte[] ico = CreaIco((16, 32), (32, 32));
            // La voce della 16 px dichiara un offset oltre la fine del file.
            BinaryPrimitives.WriteUInt32LittleEndian(ico.AsSpan(6 + 12), (uint)ico.Length);

            Assert.Equal(32, LatoScelto(ico, 16));
        }

        [Theory]
        [InlineData(new byte[0])]
        [InlineData(new byte[] { 0, 0, 1, 0 })]               // troncato prima del numero di immagini
        [InlineData(new byte[] { 0, 0, 2, 0, 1, 0 })]         // tipo 2 = cursore, non icona
        [InlineData(new byte[] { 0, 0, 1, 0, 0, 0 })]         // zero immagini
        [InlineData(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A })] // un PNG, non un .ico
        public void FileNonValido_RestituisceNull(byte[] ico)
        {
            Assert.Null(TrayIcon.TrovaImmagineMigliore(ico, 16));
        }

        [Fact]
        public void IconaRealeDellApplicazione_HaUnImmagineUtilizzabilePerOgniScalaComune()
        {
            // L'icona vera, letta dalle risorse WPF dell'assembly — esattamente i byte che TrayIcon carica a
            // runtime con pack://application:,,,/Resources/app_icon.ico. Se un giorno venisse sostituita con
            // un file senza taglie piccole, o tolta dalle <Resource>, lo si saprebbe da qui.
            byte[] ico = LeggiRisorsaWpf("resources/app_icon.ico");

            foreach (int lato in new[] { 16, 20, 24, 32 })
            {
                var scelta = TrayIcon.TrovaImmagineMigliore(ico, lato);
                Assert.NotNull(scelta);
                Assert.InRange(scelta.Value.Offset + scelta.Value.Lunghezza, 1, ico.Length);
            }
        }

        /// <summary>
        /// Le risorse <c>&lt;Resource&gt;</c> di un progetto WPF finiscono tutte in un unico
        /// <c>{Assembly}.g.resources</c>, con chiavi in minuscolo e il percorso relativo come nome.
        /// </summary>
        private static byte[] LeggiRisorsaWpf(string chiave)
        {
            // L'icona è dell'eseguibile (pack://application:,,,/…), non della shell che ospita TrayIcon.
            var assembly = typeof(PersonalAutomationTool.App).Assembly;
            using Stream? contenitore = assembly.GetManifestResourceStream(assembly.GetName().Name + ".g.resources");
            Assert.NotNull(contenitore);

            using var lettore = new System.Resources.ResourceReader(contenitore);
            foreach (System.Collections.DictionaryEntry voce in lettore)
            {
                if ((string)voce.Key != chiave) continue;

                using var flusso = Assert.IsAssignableFrom<Stream>(voce.Value);
                using var memoria = new MemoryStream();
                flusso.CopyTo(memoria);
                return memoria.ToArray();
            }

            throw new Xunit.Sdk.XunitException($"Risorsa WPF '{chiave}' non trovata nell'assembly");
        }
    }
}
