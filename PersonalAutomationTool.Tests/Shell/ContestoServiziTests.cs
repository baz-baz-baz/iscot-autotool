using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using PersonalAutomationTool.Shell.Infrastruttura;
using PersonalAutomationTool.Shell.Siti;
using Xunit;

namespace PersonalAutomationTool.Tests.Shell
{
    /// <summary>
    /// I servizi in background di un'attivazione (AUDIT_SITI.md §7.3, §7.5): partono in ordine fuori dal thread del chiamante, si
    /// fermano al contrario, e l'arresto aspetta un avvio ancora in corso invece di lasciare servizi accesi.
    /// </summary>
    public sealed class ContestoServiziTests
    {
        private static readonly TimeSpan AttesaMassima = TimeSpan.FromSeconds(10);

        private readonly ConcurrentQueue<string> _diario = new();

        private ServizioSito Servizio(string nome, Func<Task>? avvio = null) => new(nome,
            async (_, _) =>
            {
                if (avvio is not null) await avvio();
                _diario.Enqueue($"avvia {nome}");
            },
            () =>
            {
                _diario.Enqueue($"ferma {nome}");
                return Task.CompletedTask;
            });

        [Fact]
        public async Task Servizi_PartonoInOrdine_ESiFermanoAlContrario()
        {
            var contesto = new ContestoServizi("Sito Alfa", _ => [Servizio("uno"), Servizio("due"), Servizio("tre")]);

            await contesto.AttivaAsync();
            Assert.True(contesto.Attivo);
            Assert.Equal(["uno", "due", "tre"], contesto.ServiziAvviati);

            await contesto.SospendiAsync();

            Assert.False(contesto.Attivo);
            Assert.Empty(contesto.ServiziAvviati);
            Assert.Equal(["avvia uno", "avvia due", "avvia tre", "ferma tre", "ferma due", "ferma uno"], _diario);
        }

        /// <summary>Con il registro del sito, un servizio che non parte finisce nel log del sito (AUDIT_SITI.md §8, Z4).</summary>
        [Fact]
        public async Task ServizioCheNonParte_NelLogDelSito()
        {
            var cartella = Directory.CreateTempSubdirectory("PatTests_contesto_");
            try
            {
                var anomalie = new RegistroAnomalie(cartella.FullName);
                var guasto = new ServizioSito("guasto", (_, _) => throw new InvalidOperationException("avvio impossibile"),
                    () => Task.CompletedTask);
                var contesto = new ContestoServizi("Sito Alfa", _ => [guasto, Servizio("uno")], anomalie);

                await contesto.AttivaAsync();
                Assert.Equal(["uno"], contesto.ServiziAvviati);
                await contesto.SospendiAsync();

                string testo = File.ReadAllText(anomalie.Percorso);
                Assert.Contains("Origine      : [Sito Alfa] avvio di guasto non riuscito", testo);
                Assert.Contains("System.InvalidOperationException: avvio impossibile", testo);
            }
            finally
            {
                cartella.Delete(recursive: true);
            }
        }

        [Fact]
        public async Task Arresto_AnnullatoFuoriDaUnAttivazione()
        {
            var contesto = new ContestoServizi("Sito Alfa");
            Assert.True(contesto.Arresto.IsCancellationRequested);

            await contesto.AttivaAsync();
            CancellationToken token = contesto.Arresto;
            Assert.False(token.IsCancellationRequested);

            await contesto.SospendiAsync();
            Assert.True(token.IsCancellationRequested);
            Assert.True(contesto.Arresto.IsCancellationRequested);
        }

        [Fact]
        public async Task Attivazioni_ContaOgniRipresa_EUnaSecondaChiamataNonRiparte()
        {
            int creazioni = 0;
            var contesto = new ContestoServizi("Sito Alfa", _ =>
            {
                Interlocked.Increment(ref creazioni);
                return [Servizio("uno")];
            });

            await Task.WhenAll(contesto.AttivaAsync(), contesto.AttivaAsync());
            Assert.Equal(1, contesto.Attivazioni);
            Assert.Equal(1, creazioni);

            await contesto.SospendiAsync();
            await contesto.SospendiAsync();
            await contesto.AttivaAsync();

            Assert.Equal(2, contesto.Attivazioni);
            Assert.Equal(2, creazioni);
            await contesto.SospendiAsync();
        }

        [Fact]
        public async Task ServizioCheFallisce_GliAltriPartonoComunque_ESoloQuelliPartitiSiFermano()
        {
            var guasto = new ServizioSito("guasto", (_, _) => throw new InvalidOperationException("cartella assente"),
                () => { _diario.Enqueue("ferma guasto"); return Task.CompletedTask; });
            var contesto = new ContestoServizi("Sito Alfa", _ => [Servizio("uno"), guasto, Servizio("tre")]);

            await contesto.AttivaAsync();
            Assert.Equal(["uno", "tre"], contesto.ServiziAvviati);

            await contesto.SospendiAsync();
            Assert.DoesNotContain("ferma guasto", _diario);
            Assert.Equal(["avvia uno", "avvia tre", "ferma tre", "ferma uno"], _diario);
        }

        [Fact]
        public async Task CreazioneCheFallisce_NessunServizio_ENessunErrore()
        {
            var contesto = new ContestoServizi("Sito Alfa", _ => throw new InvalidOperationException("configurazione rovinata"));

            await contesto.AttivaAsync();

            Assert.True(contesto.Attivo);
            Assert.Empty(contesto.ServiziAvviati);
            await contesto.SospendiAsync();
        }

        /// <summary>
        /// Si lascia il sito mentre il primo servizio sta ancora partendo: l'arresto aspetta, ferma quel servizio, e il
        /// secondo non parte affatto. Nessun watcher resta acceso dopo il cambio di sito.
        /// </summary>
        [Fact]
        public async Task SospendiDuranteLAvvio_AttendeEFermaQuelliPartiti()
        {
            var lento = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var partenza = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var contesto = new ContestoServizi("Sito Alfa", _ =>
            [
                Servizio("lento", async () => { partenza.TrySetResult(); await lento.Task; }),
                Servizio("secondo"),
            ]);

            Task attivazione = contesto.AttivaAsync();
            await partenza.Task.WaitAsync(AttesaMassima);
            Task sospensione = contesto.SospendiAsync();
            Assert.False(sospensione.IsCompleted);

            lento.SetResult();
            await Task.WhenAll(attivazione, sospensione).WaitAsync(AttesaMassima);

            Assert.Equal(["avvia lento", "ferma lento"], _diario);
            Assert.False(contesto.Attivo);
            Assert.Empty(contesto.ServiziAvviati);
        }

        [Fact]
        public async Task Avvio_FuoriDalThreadDelChiamante()
        {
            int threadChiamante = Environment.CurrentManagedThreadId;
            int threadCreazione = -1;
            var contesto = new ContestoServizi("Sito Alfa", _ =>
            {
                threadCreazione = Environment.CurrentManagedThreadId;
                return [];
            });

            // Su un thread con contesto di sincronizzazione a thread singolo, la creazione non deve tornare lì.
            await Task.Factory.StartNew(() =>
            {
                threadChiamante = Environment.CurrentManagedThreadId;
                return contesto.AttivaAsync();
            }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default).Unwrap();

            Assert.NotEqual(threadChiamante, threadCreazione);
            await contesto.SospendiAsync();
        }

        [Fact]
        public void Operazione_InCorsoFinoAllaFine_LaPiuVecchiaPerPrima()
        {
            var contesto = new ContestoServizi("Sito Alfa");
            Assert.Null(contesto.OperazioneInCorso);

            var zip = contesto.IniziaOperazione("archiviazione in ZIP");
            using (contesto.IniziaOperazione("invio in rete"))
            {
                Assert.Equal("archiviazione in ZIP", contesto.OperazioneInCorso);
                zip.Dispose();
                zip.Dispose();
                Assert.Equal("invio in rete", contesto.OperazioneInCorso);
            }

            Assert.Null(contesto.OperazioneInCorso);
        }

        [Fact]
        public void NomeObbligatorio()
        {
            Assert.ThrowsAny<ArgumentException>(() => new ContestoServizi(" "));
            Assert.Equal("Sito Alfa", new ContestoServizi("Sito Alfa").ToString());
        }

        [Fact]
        public async Task ServizioSincrono_AvvioEArresto()
        {
            var righe = new List<string>();
            var contesto = new ContestoServizi("Sito Alfa", _ =>
                [new ServizioSito("sincrono", () => righe.Add("avvio"), () => righe.Add("arresto"))]);

            await contesto.AttivaAsync();
            await contesto.SospendiAsync();

            Assert.Equal(["avvio", "arresto"], righe.ToArray());
        }
    }
}
