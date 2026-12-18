using System;
using System.IO;
using System.Linq;
using PersonalAutomationTool.Core;
using PersonalAutomationTool.Core.Cantieri;
using Xunit;

namespace PersonalAutomationTool.Tests.Core.Cantieri
{
    /// <summary>
    /// Tier 2: la migrazione dello stato di sempre nella cartella di IMC AV Milano (DESIGN_CANTIERI.md §7.6). Ogni test
    /// lavora su una radice dati temporanea propria; le anomalie finiscono in un <c>crash.log</c> di prova.
    /// </summary>
    [Collection("CrashReporterLog")]
    public sealed class MigrazioneCantieriTests : IDisposable
    {
        private readonly string _radice = Path.Combine(Path.GetTempPath(), $"PatTests_migrazione_{Guid.NewGuid():N}");
        private readonly string _logErrori = Path.Combine(Path.GetTempPath(), $"PatTests_migrazione_{Guid.NewGuid():N}.log");
        private readonly string _milano;

        public MigrazioneCantieriTests()
        {
            Directory.CreateDirectory(_radice);
            _milano = PercorsiCantiere.CartellaDi(_radice, SiteId.Milano);
            CrashReporter.PercorsoLogSostitutivo = _logErrori;
        }

        public void Dispose()
        {
            CrashReporter.PercorsoLogSostitutivo = null;
            try { if (Directory.Exists(_radice)) Directory.Delete(_radice, true); } catch (IOException) { }
            try { File.Delete(_logErrori); } catch (IOException) { }
        }

        private void ScriviInRadice(string nome, string contenuto) => File.WriteAllText(Path.Combine(_radice, nome), contenuto);

        private EsitoMigrazioneCantieri Esegui() =>
            MigrazioneCantieri.Esegui(_radice, _milano, MigrazioneCantieri.FileDiMilano, TimeSpan.Zero);

        [Fact]
        public void PrimoAvvio_CopiaVerificataSenzaToccareGliOriginali()
        {
            ScriviInRadice("destinatari.json", "{\"ETR700\": {\"Nulla Riscontrato\": \"tecnico@example.com\"}}");
            ScriviInRadice("log_dump_path.json", "{\"CartellaBase\": \"C:\\\\Users\\\\tecnico\\\\Desktop\"}");
            File.WriteAllBytes(Path.Combine(_radice, "network_config.dat"), [0x01, 0x00, 0xFF, 0x7F]);

            var esito = Esegui();

            Assert.True(esito.Completa);
            Assert.False(esito.GiaEseguita);
            Assert.Empty(esito.RimastiInRadice);
            foreach (string nome in new[] { "destinatari.json", "log_dump_path.json", "network_config.dat" })
            {
                byte[] originale = File.ReadAllBytes(Path.Combine(_radice, nome));
                Assert.Equal(originale, File.ReadAllBytes(Path.Combine(_milano, nome)));
                Assert.Equal(StatoFileMigrato.Copiato, esito.File.Single(f => f.Nome == nome).Stato);
            }
            Assert.Equal(StatoFileMigrato.AssenteInOrigine, esito.File.Single(f => f.Nome == "shortcuts.json").Stato);
            Assert.False(File.Exists(Path.Combine(_milano, "shortcuts.json")));
            Assert.True(File.Exists(Path.Combine(_milano, MigrazioneCantieri.NomeMarcatore)));
        }

        [Fact]
        public void FileGiaNelCantiere_MaiSovrascritto()
        {
            Directory.CreateDirectory(_milano);
            ScriviInRadice("shortcuts.json", "vecchio");
            File.WriteAllText(Path.Combine(_milano, "shortcuts.json"), "più recente");

            var esito = Esegui();

            Assert.Equal("più recente", File.ReadAllText(Path.Combine(_milano, "shortcuts.json")));
            Assert.Equal(StatoFileMigrato.GiaPresente, esito.File.Single(f => f.Nome == "shortcuts.json").Stato);
            Assert.True(esito.Completa);
        }

        [Fact]
        public void FileGlobali_RestanoSoloAllaRadice()
        {
            ScriviInRadice("profilo_utente.json", "{\"Nome\": \"Mario\", \"Cognome\": \"Bianchi\"}");
            ScriviInRadice("tema.json", "{\"scuro\": true}");
            ScriviInRadice("crash.log", "vecchie anomalie");

            Esegui();

            Assert.False(File.Exists(Path.Combine(_milano, "profilo_utente.json")));
            Assert.False(File.Exists(Path.Combine(_milano, "tema.json")));
            Assert.False(File.Exists(Path.Combine(_milano, "crash.log")));
            Assert.False(Directory.Exists(PercorsiCantiere.CartellaDi(_radice, SiteId.Fiorenza)));
        }

        [Fact]
        public void MigrazioneCompleta_UnaVoltaSola()
        {
            ScriviInRadice("destinatari.json", "prima");
            Assert.True(Esegui().Completa);

            // Un file comparso alla radice dopo la migrazione non è più affare suo.
            ScriviInRadice("hitachi_paths.json", "dopo");
            var seconda = Esegui();

            Assert.True(seconda.GiaEseguita);
            Assert.Empty(seconda.File);
            Assert.False(File.Exists(Path.Combine(_milano, "hitachi_paths.json")));
        }

        [Fact]
        public void FileBloccato_RestaInRadiceNessunMarcatoreERitentaAlProssimoAvvio()
        {
            ScriviInRadice("destinatari.json", "dati veri");
            ScriviInRadice("shortcuts.json", "scorciatoie");

            EsitoMigrazioneCantieri esito;
            using (new FileStream(Path.Combine(_radice, "destinatari.json"), FileMode.Open, FileAccess.Read, FileShare.None))
            {
                esito = Esegui();
            }

            Assert.False(esito.Completa);
            Assert.Equal(["destinatari.json"], esito.RimastiInRadice);
            Assert.False(File.Exists(Path.Combine(_milano, "destinatari.json")));
            Assert.Equal("scorciatoie", File.ReadAllText(Path.Combine(_milano, "shortcuts.json")));
            Assert.False(File.Exists(Path.Combine(_milano, MigrazioneCantieri.NomeMarcatore)));
            Assert.Contains("destinatari.json", File.ReadAllText(_logErrori));

            // Nessun temporaneo di copia lasciato in giro.
            Assert.DoesNotContain(Directory.GetFiles(_milano), f => f.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase));

            var ritentata = Esegui();

            Assert.True(ritentata.Completa);
            Assert.Equal("dati veri", File.ReadAllText(Path.Combine(_milano, "destinatari.json")));
            Assert.Equal(StatoFileMigrato.GiaPresente, ritentata.File.Single(f => f.Nome == "shortcuts.json").Stato);
            Assert.True(File.Exists(Path.Combine(_milano, MigrazioneCantieri.NomeMarcatore)));
        }

        [Fact]
        public void RadiceVuota_MigrazioneCompletaSenzaFile()
        {
            var esito = Esegui();

            Assert.True(esito.Completa);
            Assert.All(esito.File, f => Assert.Equal(StatoFileMigrato.AssenteInOrigine, f.Stato));
            Assert.Equal([MigrazioneCantieri.NomeMarcatore], Directory.GetFiles(_milano).Select(Path.GetFileName));
        }

        [Fact]
        public void Elenco_ContieneTuttiIFileDiMilanoENessunoGlobale()
        {
            Assert.Contains("log_dump_path.json", MigrazioneCantieri.FileDiMilano);
            Assert.Contains("destinatari.json", MigrazioneCantieri.FileDiMilano);
            Assert.Contains("network_config.dat", MigrazioneCantieri.FileDiMilano);
            Assert.Contains("realtime_outlook.json", MigrazioneCantieri.FileDiMilano);
            Assert.DoesNotContain("profilo_utente.json", MigrazioneCantieri.FileDiMilano);
            Assert.DoesNotContain("tema.json", MigrazioneCantieri.FileDiMilano);
            Assert.DoesNotContain(MigrazioneCantieri.FileDiMilano, n => n.EndsWith(".db", StringComparison.OrdinalIgnoreCase));
            Assert.All(MigrazioneCantieri.FileDiMilano, n => Assert.Equal(n, Path.GetFileName(n)));
        }
    }
}
