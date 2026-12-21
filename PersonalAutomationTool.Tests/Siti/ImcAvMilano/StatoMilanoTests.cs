using System;
using System.IO;
using PersonalAutomationTool.Sites.ImcAvMilano.Core;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.Attivita;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.Eventi;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.Profilo;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.RealtimeImc;
using PersonalAutomationTool.Sites.ImcAvMilano.Modules.DestinatariMail;
using PersonalAutomationTool.Sites.ImcAvMilano.Modules.Home;
using PersonalAutomationTool.Shell.Infrastruttura;
using PersonalAutomationTool.Tests.Core;
using Xunit;

namespace PersonalAutomationTool.Tests.Siti.ImcAvMilano
{
    /// <summary>
    /// Tier 1: alla disattivazione di IMC AV Milano il suo stato statico torna com'era prima della prima attivazione
    /// (AUDIT_SITI.md §8, Z6). Nella collezione senza parallelismo: il bus e le istanze uniche di Milano sono dell'intero
    /// processo, e nessun'altra suite deve vederli cambiare sotto di sé.
    /// </summary>
    [Collection(CollezioneStatoGlobaleLogDump.Nome)]
    public sealed class StatoMilanoTests
    {
        [Fact]
        public void Azzera_NuovoBusEIstanzeNuove_NienteResta()
        {
            var bus = BusApplicazione.Predefinito;
            var registro = RegistroAttivita.Predefinito;
            var profilo = ProfiloUtenteCorrente.Predefinito;
            var realtime = StatoRealtimeImc.Predefinito;
            var hitachi = StatoPercorsiHitachi.Predefinito;
            var predefinitiPrecedenti = DestinatariManager.Predefiniti;
            LogDumpPathManager.ImpostaCorrentePerTest(new LogDumpPathManager(
                Path.Combine(CartelleDiProva.Radice, "stato_milano_log_dump.json"), () => @"C:\Users\tecnico\Desktop"));
            DestinatariManager.Predefiniti = DatiDestinatariPredefiniti.Vuoti;
            AnomalieMilano.Attiva(Path.Combine(CartelleDiProva.Radice, "stato_milano_sito"));

            int ricevuti = 0;
            using var sottoscrizione = bus.Sottoscrivi<LogDumpModificato>(_ => ricevuti++, Consegna.Immediata);

            try
            {
                StatoMilano.Azzera();

                // Il bus vecchio è chiuso: le sottoscrizioni rimaste non ricevono più nulla, nemmeno da chi lo tiene ancora.
                Assert.True(bus.Chiuso);
                bus.Pubblica(new LogDumpModificato());
                Assert.Equal(0, ricevuti);

                Assert.NotSame(bus, BusApplicazione.Predefinito);
                Assert.False(BusApplicazione.Predefinito.Chiuso);
                Assert.NotSame(registro, RegistroAttivita.Predefinito);
                Assert.Empty(RegistroAttivita.Predefinito.Recenti);
                Assert.NotSame(profilo, ProfiloUtenteCorrente.Predefinito);
                Assert.NotSame(realtime, StatoRealtimeImc.Predefinito);
                Assert.NotSame(hitachi, StatoPercorsiHitachi.Predefinito);
                Assert.Null(LogDumpPathManager.Corrente);
                Assert.Null(DestinatariManager.Predefiniti);
                Assert.Equal(string.Empty, AppConfig.LogAndDumpFolder);
                // Le anomalie di un lavoro di Milano finito dopo il cambio vanno in crash.log, non nella cartella del sito.
                Assert.Null(AnomalieMilano.Percorso);

                // Chi pubblica dopo il cambio (il watcher di LOG & DUMP fra due attivazioni) usa il bus nuovo.
                Assert.Same(BusApplicazione.Predefinito, AppWatcher.Bus);
            }
            finally
            {
                LogDumpPathManager.ImpostaCorrentePerTest(null);
                DestinatariManager.Predefiniti = predefinitiPrecedenti;
                AnomalieMilano.Azzera();
            }
        }

        [Fact]
        public void Azzera_DueVolte_SenzaErrori()
        {
            StatoMilano.Azzera();
            var bus = BusApplicazione.Predefinito;

            StatoMilano.Azzera();

            Assert.True(bus.Chiuso);
            Assert.False(BusApplicazione.Predefinito.Chiuso);
        }
    }
}
