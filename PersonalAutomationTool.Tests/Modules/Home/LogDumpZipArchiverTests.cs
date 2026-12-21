using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using PersonalAutomationTool.Sites.ImcAvMilano.Modules.Home;
using Xunit;

namespace PersonalAutomationTool.Tests.Modules.Home
{
    /// <summary>
    /// <see cref="LogDumpZipArchiver"/>: logica del pulsante "Zip" della HOME. Il pulsante archiviava
    /// ogni sottocartella della cartella madre, comprese cartelle di appoggio come
    /// <c>"ETR1000-117"</c>; ora solo le cartelle <c>SR{ticket} LOG|DUMP ...</c>.
    /// </summary>
    public sealed class LogDumpZipArchiverTests : IDisposable
    {
        private readonly string _cartella;

        public LogDumpZipArchiverTests()
        {
            _cartella = Path.Combine(Path.GetTempPath(), "PatTests_LogDumpZip_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_cartella);
        }

        public void Dispose()
        {
            try { Directory.Delete(_cartella, recursive: true); } catch { /* pulizia best-effort */ }
        }

        [Theory]
        [InlineData("SR1266760 DUMP ETR1000 117 04.03HR 011226 Rossi")]
        [InlineData("SR1266760 LOG ETR1000 117 04.03HR 011226 Rossi")]
        [InlineData("SR1266763 LOG ETR1000 817 04.03HR 011226 Rossi")]
        [InlineData("sr1266760 log ETR1000 117")]
        [InlineData("Sr1266760 Dump ETR1000 117")]
        [InlineData("SR1266760  LOG ETR1000 117")]
        [InlineData("SR1266760 LOG")]
        // Qualunque ticket, treno, loco, software, data e utente: conta solo il prefisso.
        [InlineData("SR1247654 LOG ETR700 117 04.02HR 300526 Verdi")]
        [InlineData("SR9 DUMP E404P 627 300526 Bianchi")]
        [InlineData("SR1300001 DUMP ETR500 45 011226 Verdi")]
        [InlineData("SR1300002 LOG ETR1000 I-F 3 05.01 011226 Neri")]
        [InlineData("SR1300003 LOG ETR1001FH 12 011226 Gialli")]
        public void IsCartellaSrLogDump_RiconosceLeCartelleSrDiLogEDump(string nome) =>
            Assert.True(LogDumpZipArchiver.IsCartellaSrLogDump(nome));

        [Theory]
        [InlineData("ETR1000-117")]
        [InlineData("ETR1000-817")]
        [InlineData("ETR1000 117")]
        [InlineData("SR1266760")]
        [InlineData("SR1266760 ETR1000 117")]
        [InlineData("SR1266760 LOGS ETR1000 117")]
        [InlineData("SR1266760 DUMPS ETR1000 117")]
        [InlineData("SRABC LOG ETR1000 117")]
        [InlineData("SR LOG ETR1000 117")]
        [InlineData("1266760 LOG ETR1000 117")]
        [InlineData(" SR1266760 LOG ETR1000 117")]
        [InlineData("Copia di SR1266760 LOG ETR1000 117")]
        // Cartelle di treno/servizio di qualunque flotta.
        [InlineData("ETR111 117")]
        [InlineData("ETR700-12")]
        [InlineData("E404P_627")]
        [InlineData("ETR500 45")]
        [InlineData("117")]
        [InlineData("LOG")]
        [InlineData("DUMP ETR1000 117")]
        [InlineData("Foto")]
        [InlineData("")]
        [InlineData(null)]
        public void IsCartellaSrLogDump_EscludeTutteLeAltreCartelle(string? nome) =>
            Assert.False(LogDumpZipArchiver.IsCartellaSrLogDump(nome));

        [Fact]
        public void TrovaCartelleDaArchiviare_SelezionaSoloLeCartelleSr_ComeNelloScenarioSegnalato()
        {
            // Contenuto reale della cartella madre segnalata dal committente.
            string[] sr =
            [
                "SR1266760 DUMP ETR1000 117 04.03HR 011226 Rossi",
                "SR1266760 LOG ETR1000 117 04.03HR 011226 Rossi",
                "SR1266763 DUMP ETR1000 817 04.03HR 011226 Rossi",
                "SR1266763 LOG ETR1000 817 04.03HR 011226 Rossi",
            ];
            foreach (var nome in sr.Concat(["ETR1000-117", "ETR1000-817"]))
            {
                Directory.CreateDirectory(Path.Combine(_cartella, nome));
            }
            File.WriteAllText(Path.Combine(_cartella, "ETR1000-117.zip"), "x");
            File.WriteAllText(Path.Combine(_cartella, sr[0] + ".zip"), "x");

            var trovate = LogDumpZipArchiver.TrovaCartelleDaArchiviare(_cartella)
                .Select(Path.GetFileName)
                .ToArray();

            Assert.Equal(sr, trovate);
        }

        [Fact]
        public void TrovaCartelleDaArchiviare_FunzionaConQualsiasiTrenoETicket()
        {
            // Nomi diversi da quelli della segnalazione: il filtro è un pattern, non un elenco.
            string[] sr =
            [
                "SR1247654 DUMP ETR700 117 04.02HR 300526 Verdi",
                "SR1247654 LOG ETR700 117 04.02HR 300526 Verdi",
                "SR1300001 LOG E404P 627 011226 Bianchi",
            ];
            string[] altre = ["ETR700-117", "ETR111 117", "E404P_627", "Foto", "Documenti"];
            foreach (var nome in sr.Concat(altre))
            {
                Directory.CreateDirectory(Path.Combine(_cartella, nome));
            }

            var trovate = LogDumpZipArchiver.TrovaCartelleDaArchiviare(_cartella)
                .Select(Path.GetFileName)
                .ToArray();

            Assert.Equal(sr, trovate);
        }

        [Fact]
        public void TrovaCartelleDaArchiviare_NessunaCartellaSr_RestituisceElencoVuoto()
        {
            Directory.CreateDirectory(Path.Combine(_cartella, "ETR1000-117"));
            Directory.CreateDirectory(Path.Combine(_cartella, "ETR1000-817"));
            File.WriteAllText(Path.Combine(_cartella, "SR1266760 LOG ETR1000 117.zip"), "x");

            Assert.Empty(LogDumpZipArchiver.TrovaCartelleDaArchiviare(_cartella));
        }

        [Fact]
        public void PercorsoArchivio_StessaCartellaMadreConEstensioneZip()
        {
            string sorgente = Path.Combine(_cartella, "SR1266760 LOG ETR1000 117 04.03HR 011226 Rossi");

            Assert.Equal(sorgente + ".zip", LogDumpZipArchiver.PercorsoArchivio(sorgente));
        }

        [Fact]
        public void CreaArchivio_ProduceLeStesseVociDiZipFileCreateFromDirectory()
        {
            string sorgente = Path.Combine(_cartella, "SR1266760 LOG ETR1000 117");
            Directory.CreateDirectory(Path.Combine(sorgente, "sub", "annidata"));
            Directory.CreateDirectory(Path.Combine(sorgente, "vuota"));
            File.WriteAllText(Path.Combine(sorgente, "radice.txt"), "radice");
            File.WriteAllText(Path.Combine(sorgente, "sub", "a.log"), "contenuto a");
            File.WriteAllBytes(Path.Combine(sorgente, "sub", "annidata", "b.bin"), Enumerable.Range(0, 5000).Select(i => (byte)i).ToArray());

            string atteso = Path.Combine(_cartella, "atteso.zip");
            string ottenuto = Path.Combine(_cartella, "ottenuto.zip");
            ZipFile.CreateFromDirectory(sorgente, atteso);
            LogDumpZipArchiver.CreaArchivio(sorgente, ottenuto);

            using var zipAtteso = ZipFile.OpenRead(atteso);
            using var zipOttenuto = ZipFile.OpenRead(ottenuto);

            var vociAttese = zipAtteso.Entries.OrderBy(e => e.FullName, StringComparer.Ordinal).ToList();
            var vociOttenute = zipOttenuto.Entries.OrderBy(e => e.FullName, StringComparer.Ordinal).ToList();

            Assert.Equal(vociAttese.Select(e => e.FullName), vociOttenute.Select(e => e.FullName));
            Assert.Contains("vuota/", vociOttenute.Select(e => e.FullName));
            Assert.Contains("sub/annidata/b.bin", vociOttenute.Select(e => e.FullName));

            for (int i = 0; i < vociAttese.Count; i++)
            {
                Assert.Equal(vociAttese[i].LastWriteTime, vociOttenute[i].LastWriteTime);
                Assert.Equal(Leggi(vociAttese[i]), Leggi(vociOttenute[i]));
            }
        }

        [Fact]
        public void CreaArchivio_LeggeUnFileAncoraApertoInScritturaDaUnAltroProcesso()
        {
            string sorgente = Path.Combine(_cartella, "SR1266760 DUMP ETR1000 117");
            Directory.CreateDirectory(sorgente);
            string fileInScrittura = Path.Combine(sorgente, "dump.bin");

            // Simula lo strumento di scarico che tiene il file aperto in scrittura, condividendolo
            // in lettura/scrittura: ZipFile.CreateFromDirectory (FileShare.Read) qui fallisce.
            using var scrittore = new FileStream(fileInScrittura, FileMode.Create, FileAccess.ReadWrite, FileShare.ReadWrite);
            scrittore.Write([1, 2, 3, 4]);
            scrittore.Flush();

            string zipPath = LogDumpZipArchiver.PercorsoArchivio(sorgente);
            Assert.ThrowsAny<IOException>(() => ZipFile.CreateFromDirectory(sorgente, Path.Combine(_cartella, "standard.zip")));

            LogDumpZipArchiver.CreaArchivio(sorgente, zipPath);

            // Lo scrittore non è stato disturbato: può continuare a scrivere.
            scrittore.Write([5]);
            scrittore.Flush();

            using var zip = ZipFile.OpenRead(zipPath);
            var voce = Assert.Single(zip.Entries);
            Assert.Equal("dump.bin", voce.FullName);
            Assert.Equal(new byte[] { 1, 2, 3, 4 }, Leggi(voce));
        }

        [Fact]
        public void CreaArchivio_FileBloccatoInEsclusiva_NonLasciaZipNeFileTemporanei()
        {
            string sorgente = Path.Combine(_cartella, "SR1266760 LOG ETR1000 117");
            Directory.CreateDirectory(sorgente);
            File.WriteAllText(Path.Combine(sorgente, "a.txt"), "a");
            string bloccato = Path.Combine(sorgente, "b.txt");
            File.WriteAllText(bloccato, "b");

            string zipPath = LogDumpZipArchiver.PercorsoArchivio(sorgente);

            using (new FileStream(bloccato, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                Assert.ThrowsAny<IOException>(() => LogDumpZipArchiver.CreaArchivio(sorgente, zipPath));
            }

            Assert.False(File.Exists(zipPath));
            Assert.False(File.Exists(zipPath + LogDumpZipArchiver.SuffissoTemporaneo));
        }

        [Fact]
        public void CreaArchivio_ZipGiaEsistente_NonLoSovrascrive()
        {
            string sorgente = Path.Combine(_cartella, "SR1266760 LOG ETR1000 117");
            Directory.CreateDirectory(sorgente);
            File.WriteAllText(Path.Combine(sorgente, "a.txt"), "a");
            string zipPath = LogDumpZipArchiver.PercorsoArchivio(sorgente);
            File.WriteAllText(zipPath, "esistente");

            Assert.ThrowsAny<IOException>(() => LogDumpZipArchiver.CreaArchivio(sorgente, zipPath));

            Assert.Equal("esistente", File.ReadAllText(zipPath));
            Assert.False(File.Exists(zipPath + LogDumpZipArchiver.SuffissoTemporaneo));
        }

        private static byte[] Leggi(ZipArchiveEntry voce)
        {
            using var stream = voce.Open();
            using var buffer = new MemoryStream();
            stream.CopyTo(buffer);
            return buffer.ToArray();
        }
    }
}
