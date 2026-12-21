using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using PersonalAutomationTool.Sites.ImcAvMilano.Core;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.Eventi;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.Sorgenti;
using Xunit;
using PersonalAutomationTool.Shell.Infrastruttura;
using PersonalAutomationTool.Shell.Siti;
using PersonalAutomationTool.Sites.ImcAvMilano;

namespace PersonalAutomationTool.Tests.Core.Sorgenti
{
    /// <summary>
    /// Tier 2, con <see cref="FileSystemWatcher"/> e SQLite reali su una cartella temporanea: la sorveglianza
    /// di database e configurazione (§6.1-quinquagies di PROJECT_MEMORY.md). Cosa conta: una modifica vera
    /// produce <b>un</b> evento, una scrittura identica o un file solo "toccato" non ne produce.
    ///
    /// <para>
    /// I due monitor sono statici: la classe sta nella collection del log degli errori (serializzata) e li
    /// ferma in <c>Dispose</c>.
    /// </para>
    /// </summary>
    [Collection("CrashReporterLog")]
    public sealed class MonitorTests : IDisposable
    {
        private static readonly TimeSpan AttesaMassima = TimeSpan.FromSeconds(10);

        /// <summary>Oltre il debounce (300 ms): basta a far emergere eventi tardivi o doppi.</summary>
        private static readonly TimeSpan OltreIlDebounce = TimeSpan.FromSeconds(1.2);

        private readonly DirectoryInfo _cartella = Directory.CreateTempSubdirectory("PatTests_Monitor_");
        private readonly string _logErrori;
        private readonly EventBus _bus = new(azione => azione());
        private readonly ConcurrentQueue<object> _eventi = new();

        public MonitorTests()
        {
            _logErrori = Path.Combine(_cartella.FullName, "crash.log");
            CrashReporter.PercorsoLogSostitutivo = _logErrori;
            _bus.Sottoscrivi<DatabaseModificato>(_eventi.Enqueue, Consegna.Immediata);
            _bus.Sottoscrivi<ConfigurazioneModificata>(_eventi.Enqueue, Consegna.Immediata);
        }

        public void Dispose()
        {
            MonitorDatabase.Ferma();
            MonitorConfigurazione.Ferma();
            CrashReporter.PercorsoLogSostitutivo = null;
            SqliteConnection.ClearAllPools();
            try { _cartella.Delete(recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        private string CreaDatabase(string nome)
        {
            string percorso = Path.Combine(_cartella.FullName, nome);
            Esegui(percorso, "CREATE TABLE flotte (tipo TEXT, loco TEXT); INSERT INTO flotte VALUES ('ETR700', '12');");
            return percorso;
        }

        private static void Esegui(string percorso, string sql)
        {
            using var connessione = new SqliteConnection($"Data Source={percorso};Pooling=False");
            connessione.Open();
            using var comando = connessione.CreateCommand();
            comando.CommandText = sql;
            comando.ExecuteNonQuery();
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

        // ------------------------------------------------------------------------------------------
        // Database
        // ------------------------------------------------------------------------------------------

        [Theory]
        [InlineData("train_software.db", "train_software.db")]
        [InlineData("train_software.db-wal", "train_software.db")]
        [InlineData("emails.db-journal", "emails.db")]
        [InlineData("EMAILS.DB-SHM", "EMAILS.DB")]
        [InlineData("note.txt", null)]
        [InlineData("backup.db.bak", null)]
        public void ChiaveLogicaDatabase_RiconduceIFileCollateraliAlDatabase(string nome, string? atteso) =>
            Assert.Equal(atteso, MonitorDatabase.ChiaveLogica(nome));

        [Fact]
        public void FirmaDatabase_CambiaConUnaScritturaNonConUnaLettura()
        {
            string percorso = CreaDatabase("train_software.db");
            string? prima = MonitorDatabase.Firma(percorso);

            using (var connessione = new SqliteConnection($"Data Source={percorso};Pooling=False"))
            {
                connessione.Open();
                using var lettura = connessione.CreateCommand();
                lettura.CommandText = "SELECT COUNT(*) FROM flotte";
                lettura.ExecuteScalar();
            }
            Assert.Equal(prima, MonitorDatabase.Firma(percorso));

            Esegui(percorso, "UPDATE flotte SET loco = '13'");
            Assert.NotEqual(prima, MonitorDatabase.Firma(percorso));
        }

        [Fact]
        public void FirmaDatabase_ModalitaWal_CambiaAncheDopoIlCheckpoint()
        {
            // Il caso reale di train_software.db: in WAL il contatore dell'intestazione non si muove, e alla
            // chiusura dell'ultima connessione il -wal viene riversato nel file e cancellato. Una firma basata
            // su contatore, dimensione e -wal restava identica: nessun evento. Trovato sull'app reale.
            string percorso = CreaDatabase("train_software.db");
            Esegui(percorso, "PRAGMA journal_mode=WAL;");
            string? prima = MonitorDatabase.Firma(percorso);

            Esegui(percorso, "INSERT INTO flotte VALUES ('ZZ PROVA', '1')");

            Assert.False(File.Exists(percorso + "-wal"));
            Assert.NotEqual(prima, MonitorDatabase.Firma(percorso));
        }

        [Fact]
        public async Task MonitorDatabase_ModalitaWal_ModificaDaUnAltroProgramma_Evento()
        {
            string percorso = CreaDatabase("train_software.db");
            Esegui(percorso, "PRAGMA journal_mode=WAL;");
            MonitorDatabase.Avvia(_cartella.FullName, _bus);

            Esegui(percorso, "INSERT INTO flotte VALUES ('ZZ PROVA', '1')");

            Assert.True(await AttendiFinoA(() => _eventi.OfType<DatabaseModificato>().Any(e => e.NomeFile == "train_software.db")));
        }

        [Fact]
        public void FirmaDatabase_Assente() =>
            Assert.Equal("assente", MonitorDatabase.Firma(Path.Combine(_cartella.FullName, "non-esiste.db")));

        [Fact]
        public async Task MonitorDatabase_ModificaDaUnAltroProgramma_UnSoloEvento()
        {
            string percorso = CreaDatabase("train_software.db");
            MonitorDatabase.Avvia(_cartella.FullName, _bus);

            // Una raffica: tre transazioni ravvicinate, come un salvataggio di DB Browser.
            for (int i = 0; i < 3; i++) Esegui(percorso, $"INSERT INTO flotte VALUES ('ETR1000', '{i}')");

            Assert.True(await AttendiFinoA(() => !_eventi.IsEmpty));
            await Task.Delay(OltreIlDebounce);

            var evento = Assert.IsType<DatabaseModificato>(Assert.Single(_eventi));
            Assert.Equal("train_software.db", evento.NomeFile);
        }

        [Fact]
        public async Task MonitorDatabase_FileSoloToccato_NessunEvento()
        {
            // Antivirus, backup, indicizzatore: la data cambia, i dati no.
            string percorso = CreaDatabase("emails.db");
            MonitorDatabase.Avvia(_cartella.FullName, _bus);

            File.SetLastWriteTimeUtc(percorso, DateTime.UtcNow.AddMinutes(1));
            await Task.Delay(OltreIlDebounce);

            Assert.Empty(_eventi);
        }

        [Fact]
        public async Task MonitorDatabase_DatabaseNuovo_Segnalato()
        {
            MonitorDatabase.Avvia(_cartella.FullName, _bus);

            CreaDatabase("nuovo.db");

            Assert.True(await AttendiFinoA(() => _eventi.OfType<DatabaseModificato>().Any(e => e.NomeFile == "nuovo.db")));
        }

        [Fact]
        public async Task MonitorDatabase_DopoFerma_NessunEvento()
        {
            string percorso = CreaDatabase("train_software.db");
            MonitorDatabase.Avvia(_cartella.FullName, _bus);
            MonitorDatabase.Ferma();

            Esegui(percorso, "DELETE FROM flotte");
            await Task.Delay(OltreIlDebounce);

            Assert.Empty(_eventi);
        }

        // ------------------------------------------------------------------------------------------
        // Configurazione
        // ------------------------------------------------------------------------------------------

        [Theory]
        [InlineData("destinatari.json", "destinatari.json")]
        [InlineData("~$destinatari.json", null)]
        [InlineData("destinatari.json.tmp", null)]
        [InlineData("crash.log", null)]
        public void ChiaveLogicaConfigurazione_SoloJson(string nome, string? atteso) =>
            Assert.Equal(atteso, MonitorConfigurazione.ChiaveLogica(nome));

        [Fact]
        public async Task MonitorConfigurazione_ContenutoCambiato_Evento_RiscritturaIdentica_Niente()
        {
            string percorso = Path.Combine(_cartella.FullName, "destinatari.json");
            File.WriteAllText(percorso, "[]");
            MonitorConfigurazione.Avvia(_cartella.FullName, SitoImcAvMilano.Id, _bus);

            File.WriteAllText(percorso, "[]");           // stesso contenuto: nulla
            await Task.Delay(OltreIlDebounce);
            Assert.Empty(_eventi);

            File.WriteAllText(percorso, "[{\"TrainName\":\"ETR700\"}]");
            Assert.True(await AttendiFinoA(() => !_eventi.IsEmpty));
            await Task.Delay(OltreIlDebounce);

            var evento = Assert.IsType<ConfigurazioneModificata>(Assert.Single(_eventi));
            Assert.Equal(SitoImcAvMilano.Id, evento.SiteId);
            Assert.Equal("destinatari.json", evento.NomeFile);
        }

        [Fact]
        public async Task MonitorConfigurazione_FileCancellato_Evento()
        {
            string percorso = Path.Combine(_cartella.FullName, "shortcuts.json");
            File.WriteAllText(percorso, "[]");
            MonitorConfigurazione.Avvia(_cartella.FullName, SitoImcAvMilano.Id, _bus);

            File.Delete(percorso);

            Assert.True(await AttendiFinoA(() => _eventi.OfType<ConfigurazioneModificata>().Any(e => e.NomeFile == "shortcuts.json")));
        }

        [Fact]
        public async Task MonitorConfigurazione_FileNonJson_Ignorati()
        {
            MonitorConfigurazione.Avvia(_cartella.FullName, SitoImcAvMilano.Id, _bus);

            File.WriteAllText(Path.Combine(_cartella.FullName, "note.txt"), "x");
            File.WriteAllText(Path.Combine(_cartella.FullName, "~$destinatari.json"), "x");
            await Task.Delay(OltreIlDebounce);

            Assert.Empty(_eventi);
        }
    }
}
