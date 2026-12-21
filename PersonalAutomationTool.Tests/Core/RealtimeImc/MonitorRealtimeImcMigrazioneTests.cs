using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;
using PersonalAutomationTool.Sites.ImcAvMilano.Core;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.Eventi;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.RealtimeImc;
using Xunit;
using PersonalAutomationTool.Shell.Infrastruttura;

namespace PersonalAutomationTool.Tests.Core.RealtimeImc
{
    /// <summary>
    /// Integrazione con lo spostamento reale di LOG &amp; DUMP (<see cref="MigrazioneCartellaLogDump"/> con le
    /// operazioni predefinite): il monitor dell'applicazione, avviato come in <c>App</c>, viene sospeso
    /// prima della copia, lascia eliminare la vecchia cartella e riparte da solo sulla nuova, senza
    /// ripubblicare il tabulato copiato. Uniche sostituzioni: lo storico delle rinomine (database di prova)
    /// e la notifica, sul bus del test invece che su quello dell'applicazione.
    /// </summary>
    [Collection(CollezioneStatoGlobaleLogDump.Nome)]
    public sealed class MonitorRealtimeImcMigrazioneTests : IDisposable
    {
        private static readonly TimeSpan AttesaMassima = TimeSpan.FromSeconds(15);

        private readonly DirectoryInfo _radice = Directory.CreateTempSubdirectory("PatTests_RealtimeMigrazione_");
        private readonly string _desktop;
        private readonly string _nuovaBase;
        private readonly LogDumpPathManager _gestore;
        private readonly EventBus? _busOriginaleAppWatcher;
        private readonly EventBus _bus = new(azione => azione());
        private readonly ConcurrentQueue<TabulatoRealtimeImcAggiornato> _eventi = new();

        public MonitorRealtimeImcMigrazioneTests()
        {
            CrashReporter.PercorsoLogSostitutivo = Path.Combine(_radice.FullName, "crash.log");
            _desktop = Directory.CreateDirectory(Path.Combine(_radice.FullName, "Desktop")).FullName;
            _nuovaBase = Directory.CreateDirectory(Path.Combine(_radice.FullName, "Dati")).FullName;
            _gestore = new LogDumpPathManager(
                Path.Combine(_radice.FullName, "appdata", LogDumpPathManager.NomeFileConfigurazione), () => _desktop, TimeSpan.Zero);

            _busOriginaleAppWatcher = AppWatcher.BusSostitutivo;
            AppWatcher.BusSostitutivo = _bus;
            LogDumpPathManager.ImpostaCorrentePerTest(_gestore);
            _bus.Sottoscrivi<TabulatoRealtimeImcAggiornato>(_eventi.Enqueue, Consegna.Immediata);
        }

        public void Dispose()
        {
            MonitorRealtimeImc.Ferma();
            AppWatcher.Stop();
            AppWatcher.BusSostitutivo = _busOriginaleAppWatcher;
            LogDumpPathManager.ImpostaCorrentePerTest(null);
            CrashReporter.PercorsoLogSostitutivo = null;
            try { _radice.Delete(recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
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

        private static string Impronta(byte[] dati) => Convert.ToHexString(SHA256.HashData(dati));

        [Fact]
        public async Task SpostamentoDiLogDump_MonitorRilasciaLaVecchiaCartellaESegueLaNuova()
        {
            string vecchia = _gestore.GetLogDumpDirectory();
            string nuova = Path.Combine(_nuovaBase, "LOG & DUMP");
            Assert.Equal(Path.Combine(_desktop, "LOG & DUMP"), vecchia);
            byte[] primo = TabulatoPdfFinto.Esempio().Crea();
            File.WriteAllBytes(Path.Combine(vecchia, MonitorRealtimeImc.NomeFile), primo);

            // Avvio come in App: cartella chiesta a LogDumpPathManager.Corrente, mai passata a mano.
            AppWatcher.Initialize(vecchia);
            MonitorRealtimeImc.Avvia(_bus);
            Assert.True(await AttendiFinoA(() => _eventi.Count == 1), "il tabulato non è stato letto all'avvio");
            Assert.Equal(vecchia, MonitorRealtimeImc.IstanzaCorrente()!.CartellaSorvegliata);

            var operazioni = OperazioniMigrazioneLogDump.Predefinite with
            {
                RimappaStorico = (_, _) => { },
                NotificaCambio = (da, a) => _bus.Pubblica(new CartellaLogDumpCambiata(da, a)),
            };
            var esito = MigrazioneCartellaLogDump.Esegui(_gestore, _nuovaBase, operazioni);

            // Il watcher sul tabulato non ha impedito l'eliminazione della vecchia cartella.
            Assert.True(esito.Riuscita, esito.Errore);
            Assert.True(esito.VecchiaCartellaEliminata);
            Assert.True(await AttendiFinoA(() => string.Equals(
                    MonitorRealtimeImc.IstanzaCorrente()?.CartellaSorvegliata, nuova, StringComparison.OrdinalIgnoreCase)),
                "il monitor non sorveglia la nuova cartella");

            // Il tabulato copiato è lo stesso già letto: nessun evento doppio (oltre il debounce reale di 600 ms).
            await Task.Delay(TimeSpan.FromSeconds(1.5));
            Assert.Single(_eventi);
            Assert.Equal(primo, File.ReadAllBytes(Path.Combine(nuova, MonitorRealtimeImc.NomeFile)));

            // Una nuova versione nella nuova cartella arriva fino allo stato dell'applicazione.
            byte[] secondo = TabulatoPdfFinto.Esempio().Ingresso("9961", "1000-040", "17:30", "", "", "", "").Crea();
            File.WriteAllBytes(Path.Combine(nuova, MonitorRealtimeImc.NomeFile), secondo);

            Assert.True(await AttendiFinoA(() => _eventi.Count == 2), "la nuova cartella non è sorvegliata");
            Assert.Equal(Impronta(secondo), _eventi.Last().Tabulato.Impronta);
            Assert.Equal(Impronta(secondo), StatoRealtimeImc.Predefinito.Ultimo?.Impronta);
            Assert.Equal(2, File.ReadAllLines(Path.Combine(nuova, RegistroLettureRealtimeImc.NomeFile)).Length);
            Assert.False(Directory.Exists(vecchia), "qualcuno ha ricreato la vecchia cartella");
        }
    }
}
