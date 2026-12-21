using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using PersonalAutomationTool.Shell.Infrastruttura;
using Xunit;

namespace PersonalAutomationTool.Tests.Shell
{
    /// <summary>
    /// Il log delle anomalie di un sito (AUDIT_SITI.md §8, Z4): <c>sites\&lt;id&gt;\logs\anomalie.log</c>, nel formato di
    /// <c>crash.log</c>, con <c>crash.log</c> come riserva quando il file del sito non è scrivibile. Nella collezione del log
    /// degli errori perché dirotta <see cref="CrashReporter.PercorsoLogSostitutivo"/>.
    /// </summary>
    [Collection("CrashReporterLog")]
    public sealed class RegistroAnomalieTests : IDisposable
    {
        private readonly DirectoryInfo _radice = Directory.CreateTempSubdirectory("PatTests_registro_");
        private readonly string _crashLog;

        public RegistroAnomalieTests()
        {
            _crashLog = Path.Combine(_radice.FullName, "crash.log");
            CrashReporter.PercorsoLogSostitutivo = _crashLog;
        }

        public void Dispose()
        {
            CrashReporter.PercorsoLogSostitutivo = null;
            try { _radice.Delete(recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        private string CartellaSito(string id)
        {
            string cartella = Path.Combine(_radice.FullName, "sites", id);
            Directory.CreateDirectory(cartella);
            return cartella;
        }

        [Fact]
        public void Anomalia_NelLogDelSito_ConLIntestazioneDiCrashLog()
        {
            string cartella = CartellaSito("sito_alfa");
            var registro = new RegistroAnomalie(cartella);
            string atteso = Path.Combine(cartella, "logs", "anomalie.log");
            Assert.Equal(atteso, registro.Percorso);
            Assert.False(Directory.Exists(Path.Combine(cartella, "logs")));

            string? scritto = registro.RegistraAnomalia("Sito Alfa: lettura non riuscita", new IOException("file in uso"));

            Assert.Equal(atteso, scritto);
            string testo = File.ReadAllText(atteso);
            Assert.Contains("|  ANOMALIA GESTITA", testo);
            Assert.Contains("Origine      : Sito Alfa: lettura non riuscita", testo);
            Assert.Contains("System.IO.IOException: file in uso", testo);
            Assert.False(File.Exists(_crashLog));
        }

        [Fact]
        public void Diagnostica_NelLogDelSito()
        {
            var registro = new RegistroAnomalie(CartellaSito("sito_alfa"));

            registro.RegistraDiagnostica("Sito Alfa: riga 12 scritta");

            string testo = File.ReadAllText(registro.Percorso);
            Assert.Contains("|  DIAGNOSTICA", testo);
            Assert.Contains("(nessuna eccezione associata)", testo);
        }

        [Fact]
        public void DueSiti_DueFileSeparati()
        {
            var alfa = new RegistroAnomalie(CartellaSito("sito_alfa"));
            var beta = new RegistroAnomalie(CartellaSito("sito_beta"));

            alfa.RegistraAnomalia("solo di Alfa");
            beta.RegistraAnomalia("solo di Beta");

            Assert.NotEqual(alfa.Percorso, beta.Percorso);
            Assert.Contains("solo di Alfa", File.ReadAllText(alfa.Percorso));
            Assert.DoesNotContain("solo di Beta", File.ReadAllText(alfa.Percorso));
            Assert.Contains("solo di Beta", File.ReadAllText(beta.Percorso));
            Assert.DoesNotContain("solo di Alfa", File.ReadAllText(beta.Percorso));
        }

        [Fact]
        public void LogDelSitoNonScrivibile_LaVoceVaInCrashLog()
        {
            string cartella = CartellaSito("sito_alfa");
            // Un file al posto della cartella logs: il log del sito non si può creare.
            File.WriteAllText(Path.Combine(cartella, RegistroAnomalie.NomeCartella), "non è una cartella");
            var registro = new RegistroAnomalie(cartella);

            string? scritto = registro.RegistraAnomalia("Sito Alfa: guasto", new InvalidOperationException("prova"));

            Assert.Equal(_crashLog, scritto);
            string testo = File.ReadAllText(_crashLog);
            Assert.Contains($"Origine      : Sito Alfa: guasto (il log del sito non è scrivibile: {registro.Percorso})", testo);
            Assert.Contains("System.InvalidOperationException: prova", testo);
        }

        [Fact]
        public void OltreUnMegabyte_RuotaInAnomalieOld()
        {
            var registro = new RegistroAnomalie(CartellaSito("sito_alfa"));
            Directory.CreateDirectory(Path.GetDirectoryName(registro.Percorso)!);
            File.WriteAllText(registro.Percorso, new string('x', 1024 * 1024 + 1));

            registro.RegistraAnomalia("dopo la rotazione");

            string vecchio = Path.Combine(Path.GetDirectoryName(registro.Percorso)!, "anomalie.old.log");
            Assert.Equal(1024 * 1024 + 1, new FileInfo(vecchio).Length);
            Assert.Contains("dopo la rotazione", File.ReadAllText(registro.Percorso));
            Assert.True(new FileInfo(registro.Percorso).Length < 64 * 1024);
        }

        [Fact]
        public async Task DaPiuThread_NessunaVocePersaNeMescolata()
        {
            var registro = new RegistroAnomalie(CartellaSito("sito_alfa"));

            await Task.WhenAll(Enumerable.Range(0, 8).Select(t => Task.Run(() =>
            {
                for (int i = 0; i < 25; i++) registro.RegistraAnomalia($"voce {t}-{i}");
            })));

            string testo = File.ReadAllText(registro.Percorso);
            Assert.Equal(200, Regex.Matches(testo, @"\|  ANOMALIA GESTITA").Count);
            for (int t = 0; t < 8; t++)
                for (int i = 0; i < 25; i++)
                    Assert.Contains($"Origine      : voce {t}-{i}{Environment.NewLine}", testo);
        }

        [Theory]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData(@"sites\sito_alfa")]
        public void CartellaVuotaORelativa_Rifiutata(string cartella)
        {
            Assert.ThrowsAny<ArgumentException>(() => new RegistroAnomalie(cartella));
        }
    }
}
