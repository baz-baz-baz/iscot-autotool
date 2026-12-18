using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using PersonalAutomationTool.Core;
using PersonalAutomationTool.Core.Cantieri;
using PersonalAutomationTool.Core.Eventi;
using PersonalAutomationTool.Core.Sorgenti;
using PersonalAutomationTool.Modules.Verifiche;
using Xunit;

namespace PersonalAutomationTool.Tests.Core.Cantieri
{
    /// <summary>
    /// Tier 2: il cambio di cantiere a caldo con i servizi veri di IMC AV Milano (DESIGN_CANTIERI.md §7.3–7.5). Con
    /// Fiorenza attiva nessun watcher di Milano resta aperto e nessun evento di Milano arriva; al ritorno su Milano la
    /// sorveglianza riparte e le viste vengono riallineate. Stato globale (AppWatcher, LogDumpPathManager,
    /// MonitorConfigurazione): nella collezione non parallela di LOG &amp; DUMP.
    /// </summary>
    [Collection(CollezioneStatoGlobaleLogDump.Nome)]
    public sealed class CambioCantiereServiziMilanoTests : IDisposable
    {
        private static readonly TimeSpan AttesaMassima = TimeSpan.FromSeconds(10);
        private static readonly TimeSpan OltreIlDebounce = TimeSpan.FromSeconds(1.5);

        private readonly DirectoryInfo _radice = Directory.CreateTempSubdirectory("PatTests_cambioCantiere_");
        private readonly string _desktop;
        private readonly string _logDump;
        private readonly EventBus _bus = new(azione => azione());
        private readonly EventBus _busOriginaleWatcher;
        private readonly ConcurrentQueue<object> _eventi = new();
        private readonly IDisposable[] _sottoscrizioni;

        public CambioCantiereServiziMilanoTests()
        {
            _desktop = Directory.CreateDirectory(Path.Combine(_radice.FullName, "Desktop")).FullName;
            var gestoreLogDump = new LogDumpPathManager(
                Path.Combine(_radice.FullName, "dati", LogDumpPathManager.NomeFileConfigurazione), () => _desktop, TimeSpan.Zero);
            LogDumpPathManager.ImpostaCorrentePerTest(gestoreLogDump);
            _logDump = gestoreLogDump.GetLogDumpDirectory();

            _busOriginaleWatcher = AppWatcher.Bus;
            AppWatcher.Bus = _bus;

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
            AppWatcher.Bus = _busOriginaleWatcher;
            LogDumpPathManager.ImpostaCorrentePerTest(null);
            CantiereManager.ImpostaCorrentePerTest(null);
            try { _radice.Delete(recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        /// <summary>Gestore con i servizi veri di Milano che non toccano Outlook né SharePoint: configurazione e LOG &amp; DUMP.</summary>
        private CantiereManager CreaGestore(SiteId iniziale)
        {
            var preferenze = new AppPrefsStore(Path.Combine(_radice.FullName, "dati", AppPrefsStore.NomeFile));
            if (iniziale != SiteId.Milano) preferenze.SalvaCantiereAttivo(iniziale);

            return new CantiereManager(preferenze, _bus, definizione =>
                new ContestoCantiere(definizione, new PercorsiCantiere(Path.Combine(_radice.FullName, "dati"), definizione.Id), _bus,
                    contesto => contesto.Id == SiteId.Milano ? ServiziCantieri.Milano(_bus).Take(2).ToList() : []));
        }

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
        public void Catalogo_FiorenzaSenzaServiziMilanoQuelliDiSempre()
        {
            var fiorenza = new ContestoCantiere(CatalogoCantieri.Fiorenza, new PercorsiCantiere(_radice.FullName, SiteId.Fiorenza), _bus);
            var milano = new ContestoCantiere(CatalogoCantieri.Milano, new PercorsiCantiere(_radice.FullName, SiteId.Milano), _bus);

            Assert.Empty(ServiziCantieri.Crea(fiorenza));
            Assert.Equal(
                [
                    "sorveglianza della configurazione",
                    "sorveglianza di LOG & DUMP",
                    "sorveglianza del tabulato REALTIME IMC",
                    "scaricamento del Realtime da Outlook",
                    "sorveglianza dei file VERIFICHE",
                    "controllo dei percorsi Hitachi",
                ],
                ServiziCantieri.Crea(milano).Select(s => s.Nome));
        }

        [Fact]
        public async Task CambioAFiorenza_NessunWatcherDiMilanoERitornoConRiallineamento()
        {
            var gestore = CreaGestore(SiteId.Milano);
            string cartellaMilano = gestore.Attivo.Percorsi.AssicuraCartella();
            string destinatari = Path.Combine(cartellaMilano, "destinatari.json");
            File.WriteAllText(destinatari, "[]");
            await gestore.AvviaAsync();

            // Milano attivo: LOG & DUMP e configurazione sorvegliati.
            Directory.CreateDirectory(Path.Combine(_logDump, "ETR700 117"));
            Assert.True(await AttendiFinoA(() => _eventi.OfType<LogDumpModificato>().Any()), "LOG & DUMP non sorvegliata");
            File.WriteAllText(destinatari, "[{\"TrainName\":\"ETR700\"}]");
            Assert.True(await AttendiFinoA(() => _eventi.OfType<ConfigurazioneModificata>()
                .Any(e => e.SiteId == SiteId.Milano && e.NomeFile == "destinatari.json")), "configurazione non sorvegliata");

            Assert.Equal(EsitoCambioCantiere.Cambiato, (await gestore.CambiaAsync(SiteId.Fiorenza)).Esito);
            await Task.Delay(OltreIlDebounce);
            SvuotaEventi();

            // Fiorenza attiva: nulla di Milano si muove, e LOG & DUMP non è trattenuta da nessun watcher.
            Directory.CreateDirectory(Path.Combine(_logDump, "ETR700 118"));
            File.WriteAllText(destinatari, "[{\"TrainName\":\"ETR1000\"}]");
            await Task.Delay(OltreIlDebounce);
            Assert.Empty(_eventi);
            Assert.Empty(gestore.Contesto(SiteId.Milano).ServiziAvviati);
            Directory.Delete(_logDump, recursive: true);
            Assert.False(Directory.Exists(_logDump));
            Directory.CreateDirectory(_logDump);

            // Ritorno su Milano: le viste rileggono LOG & DUMP subito, poi la sorveglianza riprende.
            Assert.Equal(EsitoCambioCantiere.Cambiato, (await gestore.CambiaAsync(SiteId.Milano)).Esito);
            Assert.True(await AttendiFinoA(() => _eventi.OfType<LogDumpModificato>().Any()), "nessun riallineamento al ritorno");
            await Task.Delay(OltreIlDebounce);
            SvuotaEventi();
            Directory.CreateDirectory(Path.Combine(_logDump, "ETR700 119"));
            Assert.True(await AttendiFinoA(() => _eventi.OfType<LogDumpModificato>().Any()), "sorveglianza non ripartita");

            await gestore.FermaAsync();
        }

        [Fact]
        public async Task AvvioSuFiorenza_NessunServizioDiMilano()
        {
            var gestore = CreaGestore(SiteId.Fiorenza);

            await gestore.AvviaAsync();
            Directory.CreateDirectory(Path.Combine(_logDump, "ETR700 117"));
            await Task.Delay(OltreIlDebounce);

            Assert.Equal(SiteId.Fiorenza, gestore.Attivo.Id);
            Assert.Empty(gestore.Attivo.ServiziAvviati);
            Assert.Equal(0, gestore.Contesto(SiteId.Milano).Attivazioni);
            Assert.Empty(_eventi);
            Assert.False(Directory.Exists(gestore.Contesto(SiteId.Milano).Percorsi.Cartella));
        }

        [Fact]
        public async Task OperazioneDiMilanoInCorso_CambioRifiutatoEServiziIntatti()
        {
            var gestore = CreaGestore(SiteId.Milano);
            CantiereManager.ImpostaCorrentePerTest(gestore);
            await gestore.AvviaAsync();

            using (CantiereManager.SegnaOperazione(SiteId.Milano, "archiviazione in ZIP"))
            {
                var rifiutato = await gestore.CambiaAsync(SiteId.Fiorenza);
                Assert.Equal(EsitoCambioCantiere.OperazioneInCorso, rifiutato.Esito);
                Assert.Equal("In IMC AV Milano è in corso: archiviazione in ZIP. Attendi che finisca, poi passa a IMC Fiorenza.", rifiutato.Messaggio);
            }

            Assert.Equal(["sorveglianza della configurazione", "sorveglianza di LOG & DUMP"], gestore.Attivo.ServiziAvviati);
            Assert.Equal(EsitoCambioCantiere.Cambiato, (await gestore.CambiaAsync(SiteId.Fiorenza)).Esito);
            await gestore.FermaAsync();
        }

        [Fact]
        public void SegnaOperazione_SenzaGestoreNonFaNulla()
        {
            CantiereManager.ImpostaCorrentePerTest(null);
            using var operazione = CantiereManager.SegnaOperazione(SiteId.Milano, "scrittura del report");
            Assert.NotNull(operazione);
        }

        [Fact]
        public async Task Verifiche_CreataConFiorenzaAttiva_NasceSospesaSenzaLeggereNulla()
        {
            var gestore = CreaGestore(SiteId.Fiorenza);
            CantiereManager.ImpostaCorrentePerTest(gestore);

            VerificheViewModel? verifiche = null;
            AmbienteWpfTest.Esegui(() => verifiche = new VerificheViewModel());
            try
            {
                Assert.True(verifiche!.Sospeso);
                await Task.Delay(OltreIlDebounce);
                Assert.Equal(0, verifiche.WatcherAperti);
                Assert.Empty(verifiche.VerificheList500);
            }
            finally
            {
                AmbienteWpfTest.Esegui(() => verifiche?.FermaMonitoraggio());
            }
        }
    }
}
