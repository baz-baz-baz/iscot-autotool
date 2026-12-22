using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using PersonalAutomationTool.Shell.Infrastruttura;
using Xunit;

namespace PersonalAutomationTool.Tests.Shell
{
    /// <summary>Lettura di un file sincronizzato: mai un'eccezione, sempre il motivo esatto, e nessun handle dimenticato.</summary>
    public sealed class LettoreFileSincronizzatoTests : IDisposable
    {
        private readonly DirectoryInfo _cartella = Directory.CreateTempSubdirectory("PatTests_lettore_");
        private string Percorso => Path.Combine(_cartella.FullName, "dati.bin");

        public void Dispose()
        {
            try { _cartella.Delete(recursive: true); } catch (IOException) { }
        }

        [Fact]
        public async Task Letto_ByteEImpronta_ENessunHandleResta()
        {
            File.WriteAllText(Percorso, "abc");

            var esito = await new LettoreFileSincronizzato().LeggiAsync(Percorso);

            Assert.Null(esito.Motivo);
            Assert.Equal("abc", Encoding.UTF8.GetString(esito.Contenuto!.Byte));
            Assert.Equal("BA7816BF8F01CFEA414140DE5DAE2223B00361A396177A9CB410FF61F20015AD", esito.Contenuto.Impronta);
            using var esclusivo = new FileStream(Percorso, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        }

        [Fact]
        public async Task ApertoDaUnAltroProgramma_SiLeggeLoStesso()
        {
            File.WriteAllText(Percorso, "abc");
            using var altro = new FileStream(Percorso, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete);

            Assert.NotNull((await new LettoreFileSincronizzato().LeggiAsync(Percorso)).Contenuto);
        }

        [Fact]
        public async Task BloccatoInEsclusiva_RiprovaEPoiLoDice()
        {
            File.WriteAllText(Percorso, "abc");
            var lettore = new LettoreFileSincronizzato();
            using (new FileStream(Percorso, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                Assert.Equal(MotivoNonLetto.FileBloccato, (await lettore.LeggiAsync(Percorso)).Motivo);

            // Bloccato solo per un attimo: la lettura riesce da sola.
            var blocco = new FileStream(Percorso, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            var lettura = lettore.LeggiAsync(Percorso);
            await Task.Delay(150);
            blocco.Dispose();
            Assert.NotNull((await lettura).Contenuto);
        }

        [Fact]
        public async Task Mancante_CartellaMancante_Vuoto()
        {
            var lettore = new LettoreFileSincronizzato();

            Assert.Equal(MotivoNonLetto.FileMancante, (await lettore.LeggiAsync(Percorso)).Motivo);
            Assert.Equal(MotivoNonLetto.PercorsoMancante, (await lettore.LeggiAsync(Path.Combine(_cartella.FullName, "no", "dati.bin"))).Motivo);
            File.WriteAllBytes(Percorso, []);
            Assert.Equal(MotivoNonLetto.FileVuoto, (await lettore.LeggiAsync(Percorso)).Motivo);
        }

        [Theory]
        [InlineData(32, false, MotivoNonLetto.FileBloccato)]
        [InlineData(33, false, MotivoNonLetto.FileBloccato)]
        [InlineData(206, false, MotivoNonLetto.PercorsoTroppoLungo)]
        [InlineData(362, false, MotivoNonLetto.SoloCloud)] // il client di sincronizzazione non è in esecuzione
        [InlineData(395, false, MotivoNonLetto.SoloCloud)]
        [InlineData(59, true, MotivoNonLetto.SoloCloud)]   // errore di rete su un segnaposto
        [InlineData(59, false, MotivoNonLetto.ErroreDiLettura)]
        public void Classifica_CodiciDiWindows(int codice, bool soloOnline, MotivoNonLetto atteso) =>
            Assert.Equal(atteso, LettoreFileSincronizzato.Classifica(new IOException("prova", unchecked((int)0x80070000) | codice), soloOnline));

        [Fact]
        public void Classifica_AccessoNegatoEPercorsoTroppoLungo()
        {
            Assert.Equal(MotivoNonLetto.AccessoNegato, LettoreFileSincronizzato.Classifica(new UnauthorizedAccessException(), false));
            Assert.Equal(MotivoNonLetto.PercorsoTroppoLungo, LettoreFileSincronizzato.Classifica(new PathTooLongException(), false));
        }

        /// <summary>Un file «solo online» senza rete resta appeso: ci si arrende in tempo, e la richiesta dopo non ne apre un altro.</summary>
        [Fact]
        public async Task Appeso_TempoScaduto_SenzaAccumulareLetture()
        {
            int aperture = 0;
            var sblocca = new TaskCompletionSource<ContenutoLetto>();
            var lettore = new LettoreFileSincronizzato(TimeSpan.FromMilliseconds(100), (_, _) =>
            {
                Interlocked.Increment(ref aperture);
                return sblocca.Task; // ignora l'annullamento, come l'apertura di un file
            });

            Assert.Equal(MotivoNonLetto.TempoScaduto, (await lettore.LeggiAsync(Percorso)).Motivo);
            Assert.Equal(MotivoNonLetto.TempoScaduto, (await lettore.LeggiAsync(Percorso)).Motivo);
            Assert.Equal(1, aperture);

            sblocca.SetResult(new ContenutoLetto([1], "X", DateTime.UtcNow));
            Assert.True(await Attesa.FinoA(() => lettore.LeggiAsync(Percorso).Result.Contenuto is not null));
        }

        [Fact]
        public async Task Annullata_SiFermaSubito()
        {
            using var arresto = new CancellationTokenSource(50);
            var lettore = new LettoreFileSincronizzato(null, async (_, annullamento) =>
            {
                await Task.Delay(Timeout.Infinite, annullamento);
                throw new InvalidOperationException();
            });

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => lettore.LeggiAsync(Percorso, arresto.Token));
        }
    }
}
