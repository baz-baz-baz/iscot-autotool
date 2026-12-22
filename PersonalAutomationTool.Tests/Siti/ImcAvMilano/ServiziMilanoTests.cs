using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Threading;
using PersonalAutomationTool.Sites.ImcAvMilano.Core;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.Eventi;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.Percorsi;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.Sorgenti;
using PersonalAutomationTool.Shell.Infrastruttura;
using PersonalAutomationTool.Shell.Siti;
using PersonalAutomationTool.Sites.ImcAvMilano;
using PersonalAutomationTool.Tests.Core;
using Xunit;

namespace PersonalAutomationTool.Tests.Siti.ImcAvMilano
{
    /// <summary>
    /// Tier 2: i servizi veri di IMC AV Milano lasciando il sito e tornandoci (AUDIT_SITI.md §4, §7.5). Sospesi, nessun
    /// watcher di Milano resta aperto e nessun evento di Milano arriva; alla ripresa la sorveglianza riparte e le viste
    /// vengono riallineate. Solo configurazione e LOG &amp; DUMP: niente Outlook né file VERIFICHE. Stato globale
    /// (AppWatcher, LogDumpPathManager, MonitorConfigurazione): nella collezione non parallela di LOG &amp; DUMP.
    /// </summary>
    [Collection(CollezioneStatoGlobaleLogDump.Nome)]
    public sealed class ServiziMilanoTests : IDisposable
    {
        private static readonly TimeSpan AttesaMassima = TimeSpan.FromSeconds(10);
        private static readonly TimeSpan OltreIlDebounce = TimeSpan.FromSeconds(1.5);
        private static readonly string[] ServiziProvati = ["sorveglianza della configurazione", "sorveglianza di LOG & DUMP"];

        private readonly DirectoryInfo _radice = Directory.CreateTempSubdirectory("PatTests_serviziMilano_");
        private readonly string _logDump;
        private readonly EventBus _bus = new(azione => azione());
        private readonly EventBus? _busOriginaleWatcher;
        private readonly ConcurrentQueue<object> _eventi = new();
        private readonly IDisposable[] _sottoscrizioni;

        public ServiziMilanoTests()
        {
            string desktop = Directory.CreateDirectory(Path.Combine(_radice.FullName, "Desktop")).FullName;
            var gestoreLogDump = new LogDumpPathManager(
                Path.Combine(_radice.FullName, "dati", LogDumpPathManager.NomeFileConfigurazione), () => desktop, TimeSpan.Zero);
            LogDumpPathManager.ImpostaCorrentePerTest(gestoreLogDump);
            _logDump = gestoreLogDump.GetLogDumpDirectory();

            _busOriginaleWatcher = AppWatcher.BusSostitutivo;
            AppWatcher.BusSostitutivo = _bus;

            _sottoscrizioni =
            [
                _bus.Sottoscrivi<LogDumpModificato>(_eventi.Enqueue, Consegna.Immediata),
                _bus.Sottoscrivi<ConfigurazioneModificata>(_eventi.Enqueue, Consegna.Immediata),
            ];
        }

        public void Dispose()
        {
            foreach (var sottoscrizione in _sottoscrizioni) sottoscrizione.Dispose();
            AppWatcher.Stop();
            MonitorConfigurazione.Ferma();
            AppWatcher.BusSostitutivo = _busOriginaleWatcher;
            LogDumpPathManager.ImpostaCorrentePerTest(null);
            try { _radice.Delete(recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        private ContestoServizi CreaContesto() => new(SitoImcAvMilano.Descrittore.Nome, contesto =>
            ServiziMilano.Crea(contesto, _bus, new HostSpento(_radice.FullName, Dispatcher.CurrentDispatcher))
                .Where(s => ServiziProvati.Contains(s.Nome))
                .ToList());

        private static async Task<bool> AttendiFinoA(Func<bool> condizione)
        {
            var cronometro = Stopwatch.StartNew();
            while (cronometro.Elapsed < AttesaMassima)
            {
                if (condizione()) return true;
                await Task.Delay(25);
            }
            return condizione();
        }

        private void SvuotaEventi()
        {
            while (_eventi.TryDequeue(out _)) { }
        }

        [Fact]
        public void Elenco_IServiziDiMilano_InOrdine()
        {
            var contesto = new ContestoServizi(SitoImcAvMilano.Descrittore.Nome);

            var servizi = ServiziMilano.Crea(contesto, _bus, new HostSpento(_radice.FullName, Dispatcher.CurrentDispatcher));

            Assert.Equal(
                [
                    "sorveglianza dei database",
                    "sorveglianza della configurazione",
                    "dati condivisi da SharePoint",
                    "sorveglianza di LOG & DUMP",
                    "sorveglianza del tabulato REALTIME IMC",
                    "scaricamento del Realtime da Outlook",
                    "sorveglianza dei file VERIFICHE",
                    "controllo dei percorsi Hitachi",
                ],
                servizi.Select(s => s.Nome));
        }

        [Fact]
        public async Task Sospesi_NessunWatcherDiMilano_ERipresaConRiallineamento()
        {
            string cartellaMilano = PercorsiMilano.AssicuraCartella();
            string destinatari = Path.Combine(cartellaMilano, "destinatari.json");
            File.WriteAllText(destinatari, "[]");
            var contesto = CreaContesto();
            await contesto.AttivaAsync();

            try
            {
                // Milano attivo: LOG & DUMP e configurazione sorvegliati.
                Assert.Equal(ServiziProvati, contesto.ServiziAvviati);
                Directory.CreateDirectory(Path.Combine(_logDump, "ETR700 117"));
                Assert.True(await AttendiFinoA(() => _eventi.OfType<LogDumpModificato>().Any()), "LOG & DUMP non sorvegliata");
                File.WriteAllText(destinatari, "[{\"TrainName\":\"ETR700\"}]");
                Assert.True(await AttendiFinoA(() => _eventi.OfType<ConfigurazioneModificata>()
                    .Any(e => e.SiteId == SitoImcAvMilano.Id && e.NomeFile == "destinatari.json")), "configurazione non sorvegliata");

                await contesto.SospendiAsync();
                await Task.Delay(OltreIlDebounce);
                SvuotaEventi();

                // Un altro sito attivo: nulla di Milano si muove, e LOG & DUMP non è trattenuta da nessun watcher.
                Directory.CreateDirectory(Path.Combine(_logDump, "ETR700 118"));
                File.WriteAllText(destinatari, "[{\"TrainName\":\"ETR1000\"}]");
                await Task.Delay(OltreIlDebounce);
                Assert.Empty(_eventi);
                Assert.Empty(contesto.ServiziAvviati);
                Directory.Delete(_logDump, recursive: true);
                Assert.False(Directory.Exists(_logDump));
                Directory.CreateDirectory(_logDump);

                // Ritorno su Milano: le viste rileggono LOG & DUMP subito, poi la sorveglianza riprende.
                await contesto.AttivaAsync();
                Assert.Equal(2, contesto.Attivazioni);
                Assert.True(await AttendiFinoA(() => _eventi.OfType<LogDumpModificato>().Any()), "nessun riallineamento al ritorno");
                await Task.Delay(OltreIlDebounce);
                SvuotaEventi();
                Directory.CreateDirectory(Path.Combine(_logDump, "ETR700 119"));
                Assert.True(await AttendiFinoA(() => _eventi.OfType<LogDumpModificato>().Any()), "sorveglianza non ripartita");
            }
            finally
            {
                await contesto.SospendiAsync();
            }
        }

        /// <summary>Fuori da un'attivazione di Milano un'operazione segnata non trattiene nulla: nessun cambio da rifiutare.</summary>
        [Fact]
        public void SegnaOperazione_SenzaMilanoAttivoNonFaNulla()
        {
            using var operazione = OperazioniMilano.Segna("scrittura del report");
            Assert.NotNull(operazione);
        }
    }
}
