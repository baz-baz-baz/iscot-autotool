using System;
using System.IO;
using System.Linq;
using System.Threading;
using PersonalAutomationTool.Sites.ImcAvMilano.Core;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.Eventi;
using PersonalAutomationTool.Sites.ImcAvMilano.Modules.Home;
using Xunit;
using PersonalAutomationTool.Shell.Infrastruttura;

namespace PersonalAutomationTool.Tests.Core
{
    /// <summary>
    /// Prove che toccano lo stato globale del percorso di LOG &amp; DUMP (<see cref="LogDumpPathManager.Corrente"/>,
    /// <see cref="AppWatcher"/>, <see cref="EventBus.Predefinito"/>): girano da sole, dopo tutte le altre,
    /// così nessun test in parallelo vede un percorso di prova al posto di quello vuoto.
    /// </summary>
    [CollectionDefinition(Nome, DisableParallelization = true)]
    public sealed class CollezioneStatoGlobaleLogDump
    {
        public const string Nome = "Stato globale LOG & DUMP";
    }

    /// <summary>
    /// Integrazione reale dello spostamento di LOG &amp; DUMP: sorveglianza della cartella
    /// (<see cref="AppWatcher"/> con il suo <c>FileSystemWatcher</c>), Event Bus dell'applicazione e
    /// ViewModel della HOME su un thread WPF. Verifica che, senza riavvio, tutto segua la nuova cartella.
    /// Unica sostituzione: lo storico delle rinomine, per non toccare il database di prova copiato accanto ai test.
    /// </summary>
    [Collection(CollezioneStatoGlobaleLogDump.Nome)]
    public sealed class SpostamentoLogDumpIntegrazioneTests : IDisposable
    {
        private static readonly TimeSpan Attesa = TimeSpan.FromSeconds(15);

        private readonly DirectoryInfo _radice = Directory.CreateTempSubdirectory("SpostamentoIntegrazione_");
        private readonly string _desktop;
        private readonly string _nuovaBase;
        private readonly LogDumpPathManager _gestore;
        private readonly EventBus? _busOriginale;

        public SpostamentoLogDumpIntegrazioneTests()
        {
            _desktop = Directory.CreateDirectory(Path.Combine(_radice.FullName, "Desktop")).FullName;
            _nuovaBase = Directory.CreateDirectory(Path.Combine(_radice.FullName, "Dati")).FullName;
            _gestore = new LogDumpPathManager(Path.Combine(_radice.FullName, "appdata", LogDumpPathManager.NomeFileConfigurazione), () => _desktop, TimeSpan.Zero);

            _busOriginale = AppWatcher.BusSostitutivo;
            AppWatcher.BusSostitutivo = null;
            LogDumpPathManager.ImpostaCorrentePerTest(_gestore);
        }

        public void Dispose()
        {
            AppWatcher.Stop();
            AppWatcher.BusSostitutivo = _busOriginale;
            LogDumpPathManager.ImpostaCorrentePerTest(null);
            try { _radice.Delete(recursive: true); } catch { /* pulizia best-effort */ }
        }

        [Fact]
        public void DopoLoSpostamento_HomeWatcherERiquadroUsanoLaNuovaCartella_SenzaRiavvio()
        {
            string vecchia = AppConfig.LogAndDumpFolder;
            string nuova = Path.Combine(_nuovaBase, "LOG & DUMP");
            Assert.Equal(Path.Combine(_desktop, "LOG & DUMP"), vecchia);
            Directory.CreateDirectory(Path.Combine(vecchia, "ETR700 117", "SR1247654 LOG ETR700 117 04.02HR 300526 Rossi"));
            File.WriteAllText(Path.Combine(vecchia, "ETR700 117", "SR1247654 LOG ETR700 117 04.02HR 300526 Rossi", "log.txt"), "log");

            // Avvio come in App.AvviaAsync: sorveglianza sulla cartella risolta da AppConfig.
            AppWatcher.Initialize();

            HomeViewModel? home = null;
            AmbienteWpfTest.Esegui(() => home = new HomeViewModel());
            try
            {
                AttendiSuUi(() => home!.PendingItems.Count == 1 && home.PendingItems[0].Percorso.StartsWith(vecchia, StringComparison.OrdinalIgnoreCase),
                    "la HOME non ha caricato la vecchia cartella");

                var operazioni = OperazioniMigrazioneLogDump.Predefinite with { RimappaStorico = (_, _) => { } };
                var esito = MigrazioneCartellaLogDump.Esegui(_gestore, _nuovaBase, operazioni);

                Assert.True(esito.Riuscita, esito.Errore);
                Assert.True(esito.VecchiaCartellaEliminata);
                Assert.Equal(nuova, AppConfig.LogAndDumpFolder);

                // La HOME si è riallineata da sola (evento LogDumpModificato), con i percorsi nuovi.
                AttendiSuUi(() => home!.PendingItems.Count == 1 && home.PendingItems[0].Percorso.StartsWith(nuova, StringComparison.OrdinalIgnoreCase),
                    "la HOME mostra ancora i percorsi della vecchia cartella");

                // Il riquadro mostra la nuova posizione (evento CartellaLogDumpCambiata).
                AttendiSuUi(() => string.Equals(home!.CartellaLogDump.CartellaAttiva, nuova, StringComparison.OrdinalIgnoreCase),
                    "il riquadro mostra ancora la vecchia cartella");

                // La sorveglianza segue la nuova cartella: una cartella creata lì compare in HOME da sola.
                Directory.CreateDirectory(Path.Combine(nuova, "ETR500 45", "SR1300001 DUMP ETR500 45 011226 Verdi"));
                AttendiSuUi(() => home!.PendingItems.Count == 2,
                    "la sorveglianza non segue la nuova cartella");

                // Nessuno ha ricreato la vecchia cartella.
                Assert.False(Directory.Exists(vecchia));
            }
            finally
            {
                AmbienteWpfTest.Esegui(() => home?.Dispose());
            }
        }

        [Fact]
        public void Riquadro_ApplicaAttivoSoloConUnPercorsoDiverso_EAnteprimaCorretta()
        {
            CartellaLogDumpViewModel? riquadro = null;
            AmbienteWpfTest.Esegui(() => riquadro = new CartellaLogDumpViewModel((_, _) => { }));
            try
            {
                AmbienteWpfTest.Esegui(() =>
                {
                    var r = riquadro!;
                    Assert.Equal(_desktop, r.PercorsoInserito);
                    Assert.False(r.PuoApplicare);

                    r.PercorsoInserito = _desktop + Path.DirectorySeparatorChar;
                    Assert.False(r.PuoApplicare);
                    r.PercorsoInserito = _desktop.ToUpperInvariant();
                    Assert.False(r.PuoApplicare);
                    r.PercorsoInserito = $"  \"{_desktop}\"  ";
                    Assert.False(r.PuoApplicare);

                    r.PercorsoInserito = _nuovaBase;
                    Assert.True(r.PuoApplicare);
                    Assert.Equal(Path.Combine(_nuovaBase, "LOG & DUMP"), r.CartellaRisultante);

                    r.PercorsoInserito = "   ";
                    Assert.False(r.PuoApplicare);
                    Assert.Equal("—", r.CartellaRisultante);

                    r.PercorsoInserito = "relativo";
                    Assert.Equal("—", r.CartellaRisultante);
                });
            }
            finally
            {
                AmbienteWpfTest.Esegui(() => riquadro?.Dispose());
            }
        }

        [Fact]
        public void Riquadro_CartellaNonRaggiungibile_MostraLAvviso()
        {
            // Cartella base che è in realtà un file: LOG & DUMP non può esistere lì.
            string file = Path.Combine(_radice.FullName, "non-una-cartella");
            File.WriteAllText(file, "x");
            LogDumpPathManager.ImpostaCorrentePerTest(new LogDumpPathManager(
                Path.Combine(_radice.FullName, "altra-config.json"), () => file, TimeSpan.Zero));

            CartellaLogDumpViewModel? riquadro = null;
            AmbienteWpfTest.Esegui(() => riquadro = new CartellaLogDumpViewModel((_, _) => { }));
            try
            {
                AttendiSuUi(() => riquadro!.NonRaggiungibile, "il riquadro non segnala la cartella non raggiungibile");
                AmbienteWpfTest.Esegui(() => Assert.Contains("non raggiungibile", riquadro!.Descrizione));
            }
            finally
            {
                AmbienteWpfTest.Esegui(() => riquadro?.Dispose());
            }
        }

        [Fact]
        public void Riquadro_CartellaAssenteMaCreabile_NonEDichiarataIrraggiungibile()
        {
            // Regressione: il controllo guardava solo se la cartella esisteva in quell'istante, e la
            // dichiarava "non raggiungibile" anche quando bastava ricrearla.
            string cartella = Path.Combine(_desktop, "LOG & DUMP");
            if (Directory.Exists(cartella)) Directory.Delete(cartella, recursive: true);

            CartellaLogDumpViewModel? riquadro = null;
            AmbienteWpfTest.Esegui(() => riquadro = new CartellaLogDumpViewModel((_, _) => { }));
            try
            {
                AttendiSuUi(() => Directory.Exists(cartella) && riquadro!.Descrizione.StartsWith("Posizione", StringComparison.Ordinal),
                    "la cartella non è stata ricreata dal controllo");
                Thread.Sleep(200);
                AmbienteWpfTest.Esegui(() =>
                {
                    Assert.False(riquadro!.NonRaggiungibile);
                    Assert.Equal("Posizione predefinita (Desktop).", riquadro.Descrizione);
                });
            }
            finally
            {
                AmbienteWpfTest.Esegui(() => riquadro?.Dispose());
            }
        }

        [Fact]
        public void CartellaEliminataAMano_VieneRicreataAllaLetturaSuccessiva()
        {
            string cartella = AppConfig.LogAndDumpFolder;
            Directory.Delete(cartella);

            Assert.Equal(cartella, AppConfig.LogAndDumpFolder);
            Assert.True(Directory.Exists(cartella));
        }

        private static void AttendiSuUi(Func<bool> condizione, string messaggio)
        {
            var scadenza = DateTime.UtcNow + Attesa;
            while (true)
            {
                bool vera = false;
                AmbienteWpfTest.Esegui(() => vera = condizione());
                if (vera) return;
                if (DateTime.UtcNow > scadenza) Assert.Fail($"Entro {Attesa.TotalSeconds} s: {messaggio}.");
                Thread.Sleep(50);
            }
        }
    }
}
