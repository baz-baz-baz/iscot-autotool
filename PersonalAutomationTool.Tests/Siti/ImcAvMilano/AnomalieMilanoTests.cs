using System;
using System.IO;
using PersonalAutomationTool.Shell.Infrastruttura;
using PersonalAutomationTool.Sites.ImcAvMilano.Core;
using PersonalAutomationTool.Tests.Core;
using Xunit;

namespace PersonalAutomationTool.Tests.Siti.ImcAvMilano
{
    /// <summary>
    /// Dove vanno le anomalie di IMC AV Milano (AUDIT_SITI.md §8, Z4): nel log del sito mentre è attivo, in <c>crash.log</c>
    /// prima e dopo. Nella collezione senza parallelismo: il registro di Milano è dell'intero processo, e acceso
    /// raccoglierebbe le anomalie dei test di Milano che girano insieme.
    /// </summary>
    [Collection(CollezioneStatoGlobaleLogDump.Nome)]
    public sealed class AnomalieMilanoTests : IDisposable
    {
        private readonly DirectoryInfo _radice = Directory.CreateTempSubdirectory("PatTests_anomalie_milano_");
        private readonly string _crashLog;
        private readonly string _cartellaSito;

        public AnomalieMilanoTests()
        {
            _crashLog = Path.Combine(_radice.FullName, "crash.log");
            _cartellaSito = Path.Combine(_radice.FullName, "sites", "imc_av_milano");
            Directory.CreateDirectory(_cartellaSito);
            CrashReporter.PercorsoLogSostitutivo = _crashLog;
        }

        public void Dispose()
        {
            AnomalieMilano.Azzera();
            CrashReporter.PercorsoLogSostitutivo = null;
            try { _radice.Delete(recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        private string LogDelSito => Path.Combine(_cartellaSito, "logs", "anomalie.log");

        [Fact]
        public void FuoriDaUnAttivazione_InCrashLog()
        {
            Assert.Null(AnomalieMilano.Percorso);

            AnomalieMilano.Registra("IMC AV Milano: prima dell'attivazione", new IOException("prova"));
            AnomalieMilano.RegistraDiagnostica("IMC AV Milano: traccia prima dell'attivazione");

            string testo = File.ReadAllText(_crashLog);
            Assert.Contains("Origine      : IMC AV Milano: prima dell'attivazione", testo);
            Assert.Contains("Origine      : IMC AV Milano: traccia prima dell'attivazione", testo);
            Assert.False(File.Exists(LogDelSito));
        }

        [Fact]
        public void Attivo_NelLogDelSito_PoiDiNuovoInCrashLog()
        {
            var registro = AnomalieMilano.Attiva(_cartellaSito);
            Assert.Equal(LogDelSito, registro.Percorso);
            Assert.Equal(LogDelSito, AnomalieMilano.Percorso);

            AnomalieMilano.Registra("IMC AV Milano: durante l'attivazione", new IOException("prova"));
            AnomalieMilano.RegistraDiagnostica("IMC AV Milano: Report Interventi, riga 12");

            string delSito = File.ReadAllText(LogDelSito);
            Assert.Contains("Origine      : IMC AV Milano: durante l'attivazione", delSito);
            Assert.Contains("|  DIAGNOSTICA", delSito);
            Assert.Contains("Origine      : IMC AV Milano: Report Interventi, riga 12", delSito);
            Assert.False(File.Exists(_crashLog));

            AnomalieMilano.Azzera();
            AnomalieMilano.Registra("IMC AV Milano: dopo il cambio di sito");

            Assert.Contains("Origine      : IMC AV Milano: dopo il cambio di sito", File.ReadAllText(_crashLog));
            Assert.DoesNotContain("dopo il cambio di sito", File.ReadAllText(LogDelSito));
        }
    }
}
