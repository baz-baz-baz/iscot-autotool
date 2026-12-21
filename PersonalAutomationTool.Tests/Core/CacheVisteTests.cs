using System;
using System.IO;
using PersonalAutomationTool.Sites.ImcAvMilano.Core;
using Xunit;
using PersonalAutomationTool.Shell.Infrastruttura;

namespace PersonalAutomationTool.Tests.Core
{
    /// <summary>
    /// Tier 1: la cache delle viste di <c>MainWindow</c> e di SVILUPPO (§2.3 e §5.8 di PROJECT_MEMORY.md).
    /// Collection condivisa con gli altri test che dirottano <see cref="CrashReporter.PercorsoLogSostitutivo"/>:
    /// uno di questi provoca volutamente un'anomalia.
    /// </summary>
    [Collection("CrashReporterLog")]
    public sealed class CacheVisteTests : IDisposable
    {
        private readonly string _logErrori =
            Path.Combine(Path.GetTempPath(), "PatTests_CacheViste_" + Guid.NewGuid().ToString("N") + ".log");

        public CacheVisteTests() => CrashReporter.PercorsoLogSostitutivo = _logErrori;

        public void Dispose()
        {
            CrashReporter.PercorsoLogSostitutivo = null;
            if (File.Exists(_logErrori)) File.Delete(_logErrori);
        }

        private sealed class VistaSemplice
        {
        }

        private sealed class VistaConRisorse : IDisposable
        {
            public int Rilasci { get; private set; }

            public void Dispose() => Rilasci++;
        }

        private sealed class VistaCheFallisce : IDisposable
        {
            public void Dispose() => throw new InvalidOperationException("rilascio non riuscito");
        }

        [Fact]
        public void StessoTipo_StessaIstanza()
        {
            using var cache = new CacheViste();

            Assert.Same(cache.Ottieni<VistaConRisorse>(), cache.Ottieni<VistaConRisorse>());
        }

        [Fact]
        public void DueCache_NonCondividonoLeViste()
        {
            using var principale = new CacheViste();
            using var sviluppo = new CacheViste();

            Assert.NotSame(principale.Ottieni<VistaConRisorse>(), sviluppo.Ottieni<VistaConRisorse>());
        }

        [Fact]
        public void Dispose_RilasciaLeRisorseUnaVoltaSola()
        {
            var cache = new CacheViste();
            cache.Ottieni<VistaSemplice>();
            var vista = cache.Ottieni<VistaConRisorse>();

            cache.Dispose();
            cache.Dispose();

            Assert.Equal(1, vista.Rilasci);
        }

        [Fact]
        public void Dispose_UnaVistaCheFallisce_NonFermaLeAltre()
        {
            var cache = new CacheViste();
            cache.Ottieni<VistaCheFallisce>();
            var vista = cache.Ottieni<VistaConRisorse>();

            cache.Dispose();

            Assert.Equal(1, vista.Rilasci);
            Assert.Contains(nameof(VistaCheFallisce), File.ReadAllText(_logErrori));
        }
    }
}
