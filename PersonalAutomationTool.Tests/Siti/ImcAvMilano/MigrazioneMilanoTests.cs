using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Data.Sqlite;
using PersonalAutomationTool.Shell.Infrastruttura;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.Migrazione;
using Xunit;

namespace PersonalAutomationTool.Tests.Siti.ImcAvMilano
{
    /// <summary>
    /// Tier 2: la migrazione dei dati di IMC AV Milano nella cartella del sito (AUDIT_SITI.md §7.7). Ogni test lavora su
    /// cartelle temporanee proprie (radice dei dati, cartella del sito, cartella della 2.0.0) e passa dall'overload che non
    /// tocca lo stato di <c>PercorsiMilano</c>; le anomalie finiscono in un <c>crash.log</c> di prova.
    /// </summary>
    [Collection("CrashReporterLog")]
    public sealed class MigrazioneMilanoTests : IDisposable
    {
        private readonly string _base = Path.Combine(Path.GetTempPath(), $"PatTests_migrazione_{Guid.NewGuid():N}");
        private readonly string _logErrori = Path.Combine(Path.GetTempPath(), $"PatTests_migrazione_{Guid.NewGuid():N}.log");
        private readonly string _radice;
        private readonly string _sito;
        private readonly string _legacy;

        public MigrazioneMilanoTests()
        {
            _radice = Path.Combine(_base, "iscot-autotool");
            _sito = Path.Combine(_radice, "sites", "imc_av_milano");
            _legacy = Path.Combine(_base, "PersonalAutomationTool");
            Directory.CreateDirectory(_radice);
            CrashReporter.PercorsoLogSostitutivo = _logErrori;
        }

        public void Dispose()
        {
            CrashReporter.PercorsoLogSostitutivo = null;
            SqliteConnection.ClearAllPools();
            try { if (Directory.Exists(_base)) Directory.Delete(_base, true); } catch (IOException) { }
            try { File.Delete(_logErrori); } catch (IOException) { }
        }

        private EsitoMigrazioneMilano Esegui() => MigrazioneMilano.Esegui(_radice, _sito, [_radice, _legacy], TimeSpan.Zero);

        // ------------------------------------------------------------------
        // Configurazioni, registri, profilo
        // ------------------------------------------------------------------

        [Fact]
        public void PrimoAvvio_CopiaVerificataSenzaToccareGliOriginali()
        {
            Scrivi(_radice, "destinatari.json", "{\"ETR700\": {\"Nulla Riscontrato\": \"tecnico@example.com\"}}");
            Scrivi(_radice, "log_dump_path.json", "{\"CartellaBase\": \"C:\\\\Users\\\\tecnico\\\\Desktop\"}");
            Scrivi(_radice, "profilo_utente.json", "{\"nome\": \"Mario\", \"cognome\": \"Bianchi\"}");
            File.WriteAllBytes(Path.Combine(_radice, "network_config.dat"), [0x01, 0x00, 0xFF, 0x7F]);

            var esito = Esegui();

            Assert.True(esito.Completa);
            Assert.False(esito.GiaEseguita);
            Assert.Empty(esito.RimastiInRadice);
            foreach (string nome in new[] { "destinatari.json", "log_dump_path.json", "profilo_utente.json", "network_config.dat" })
            {
                Assert.Equal(File.ReadAllBytes(Path.Combine(_radice, nome)), File.ReadAllBytes(Path.Combine(_sito, nome)));
                var file = esito.File.Single(f => f.Relativo == nome);
                Assert.Equal(StatoFileMigrato.Copiato, file.Stato);
                Assert.StartsWith("SHA-256 ", file.Verifica);
            }
            Assert.Equal(StatoFileMigrato.AssenteInOrigine, esito.File.Single(f => f.Relativo == "shortcuts.json").Stato);
            Assert.False(File.Exists(Path.Combine(_sito, "shortcuts.json")));
            Assert.True(File.Exists(Path.Combine(_sito, MigrazioneMilano.NomeMarcatore)));
        }

        [Fact]
        public void FileGiaNelSito_MaiSovrascritto()
        {
            Scrivi(_radice, "shortcuts.json", "vecchio");
            Scrivi(_sito, "shortcuts.json", "più recente");

            var esito = Esegui();

            Assert.Equal("più recente", File.ReadAllText(Path.Combine(_sito, "shortcuts.json")));
            Assert.Equal(StatoFileMigrato.GiaPresente, esito.File.Single(f => f.Relativo == "shortcuts.json").Stato);
            Assert.True(esito.Completa);
        }

        [Fact]
        public void FileDellaShell_RestanoAllaRadice()
        {
            Scrivi(_radice, "global_prefs.json", "{\"SchemaVersion\": 2}");
            Scrivi(_radice, "app_prefs.json", "{\"CantiereAttivo\": \"imc_av_milano\"}");
            Scrivi(_radice, "tema.json", "{\"scuro\": true}");
            Scrivi(_radice, "crash.log", "vecchie anomalie");

            var esito = Esegui();

            foreach (string nome in new[] { "global_prefs.json", "app_prefs.json", "tema.json", "crash.log" })
            {
                Assert.False(File.Exists(Path.Combine(_sito, nome)), nome);
                Assert.DoesNotContain(Path.Combine(_radice, nome), esito.OriginaliDaArchiviare);
            }
        }

        [Fact]
        public void FileBloccato_RestaInUsoDovE_SenzaMarcatore_ERitentaAlProssimoAvvio()
        {
            Scrivi(_radice, "destinatari.json", "dati veri");
            Scrivi(_radice, "shortcuts.json", "scorciatoie");

            EsitoMigrazioneMilano esito;
            using (new FileStream(Path.Combine(_radice, "destinatari.json"), FileMode.Open, FileAccess.Read, FileShare.None))
            {
                esito = Esegui();
            }

            Assert.False(esito.Completa);
            Assert.Empty(esito.OriginaliDaArchiviare);
            Assert.Equal(Path.Combine(_radice, "destinatari.json"), esito.RimastiInRadice["destinatari.json"]);
            Assert.False(File.Exists(Path.Combine(_sito, "destinatari.json")));
            Assert.Equal("scorciatoie", File.ReadAllText(Path.Combine(_sito, "shortcuts.json")));
            Assert.False(File.Exists(Path.Combine(_sito, MigrazioneMilano.NomeMarcatore)));
            Assert.Contains("destinatari.json", File.ReadAllText(_logErrori));
            AssertNessunTemporaneo();

            var ritentata = Esegui();

            Assert.True(ritentata.Completa);
            Assert.Equal("dati veri", File.ReadAllText(Path.Combine(_sito, "destinatari.json")));
            Assert.Equal(StatoFileMigrato.GiaPresente, ritentata.File.Single(f => f.Relativo == "shortcuts.json").Stato);
            Assert.True(File.Exists(Path.Combine(_sito, MigrazioneMilano.NomeMarcatore)));
        }

        [Fact]
        public void RadiceVuota_MigrazioneCompletaSenzaFile()
        {
            var esito = Esegui();

            Assert.True(esito.Completa);
            Assert.All(esito.File, f => Assert.Equal(StatoFileMigrato.AssenteInOrigine, f.Stato));
            Assert.Empty(esito.OriginaliDaArchiviare);
            Assert.Equal([MigrazioneMilano.NomeMarcatore], Directory.GetFiles(_sito).Select(Path.GetFileName));
        }

        // ------------------------------------------------------------------
        // Database
        // ------------------------------------------------------------------

        [Fact]
        public void Database_CopiatiConLApiDiBackup_StesseRigheEIntegrita()
        {
            string treni = CreaDatabase(Path.Combine(_radice, "modules", "database", "train_software.db"), righe: 40, wal: true);
            string rubrica = CreaDatabase(Path.Combine(_radice, "modules", "database", "emails.db"), righe: 7, wal: false);

            var esito = Esegui();

            Assert.True(esito.Completa);
            foreach (var (originale, nome, righe) in new[] { (treni, "train_software.db", 40L), (rubrica, "emails.db", 7L) })
            {
                string copia = Path.Combine(_sito, "database", nome);
                Assert.Equal(righe, ContaRighe(copia, "flotte"));
                Assert.Equal(1L, ContaRighe(copia, "renamer_log"));
                Assert.Equal(righe, ContaRighe(originale, "flotte"));

                var file = esito.File.Single(f => f.Relativo == Path.Combine("database", nome));
                Assert.Equal(StatoFileMigrato.Copiato, file.Stato);
                Assert.Equal(originale, file.Origine);
                Assert.StartsWith("integrity_check ok, 2 tabelle", file.Verifica);
            }
            AssertNessunTemporaneo();
        }

        [Fact]
        public void Database_LeRigheAncoraNelWalArrivanoNellaCopia()
        {
            string originale = Path.Combine(_radice, "modules", "database", "train_software.db");
            CreaDatabase(originale, righe: 3, wal: true);

            // Una connessione aperta con il checkpoint automatico spento: le righe nuove restano nel -wal.
            using var aperta = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = originale, Pooling = false }.ToString());
            aperta.Open();
            Sql(aperta, "PRAGMA wal_autocheckpoint = 0;");
            for (int i = 0; i < 5; i++) Sql(aperta, $"INSERT INTO flotte (tipo, treno) VALUES ('ETR700', 'wal-{i}');");
            Assert.True(new FileInfo(originale + "-wal").Length > 0);

            var esito = Esegui();

            Assert.True(esito.Completa);
            Assert.Equal(8L, ContaRighe(Path.Combine(_sito, "database", "train_software.db"), "flotte"));
        }

        [Fact]
        public void DatabaseIlleggibile_NonCopiato_RestaInUsoDovE()
        {
            string rotto = Path.Combine(_radice, "modules", "database", "emails.db");
            Directory.CreateDirectory(Path.GetDirectoryName(rotto)!);
            File.WriteAllText(rotto, "questo non è un database SQLite, ma un file di testo abbastanza lungo da non sembrare vuoto");

            var esito = Esegui();

            Assert.False(esito.Completa);
            Assert.Equal(rotto, esito.RimastiInRadice[Path.Combine("database", "emails.db")]);
            Assert.False(File.Exists(Path.Combine(_sito, "database", "emails.db")));
            Assert.False(File.Exists(Path.Combine(_sito, MigrazioneMilano.NomeMarcatore)));
            AssertNessunTemporaneo();
        }

        [Fact]
        public void BackupStorici_CopiatiBytePerByteConImpronta()
        {
            string cartellaDb = Path.Combine(_radice, "modules", "database");
            CreaDatabase(Path.Combine(cartellaDb, "train_software_backup_v0_20260914145305.db"), righe: 2, wal: false);
            File.WriteAllBytes(Path.Combine(cartellaDb, "emails_backup_v1_20261129195119.db"), [0x53, 0x51, 0x4C, 0x00, 0x2A]);

            var esito = Esegui();

            Assert.True(esito.Completa);
            foreach (string nome in new[] { "train_software_backup_v0_20260914145305.db", "emails_backup_v1_20261129195119.db" })
            {
                Assert.Equal(File.ReadAllBytes(Path.Combine(cartellaDb, nome)), File.ReadAllBytes(Path.Combine(_sito, "database", nome)));
                Assert.StartsWith("SHA-256 ", esito.File.Single(f => f.Relativo == Path.Combine("database", nome)).Verifica);
            }
        }

        // ------------------------------------------------------------------
        // Versioni precedenti, marcatore e archivio
        // ------------------------------------------------------------------

        [Fact]
        public void Versione200_SeLaRadiceNonHaIlFile_SiPrendeDaLiSenzaToccarlo()
        {
            Scrivi(_legacy, "destinatari.json", "INDIRIZZI VERI DEL TECNICO");
            CreaDatabase(Path.Combine(_legacy, "modules", "database", "train_software.db"), righe: 5, wal: false);
            Scrivi(_radice, "shortcuts.json", "dalla radice");
            Scrivi(_legacy, "shortcuts.json", "copia vecchia della 2.0.0");

            var esito = Esegui();

            Assert.True(esito.Completa);
            Assert.Equal("INDIRIZZI VERI DEL TECNICO", File.ReadAllText(Path.Combine(_sito, "destinatari.json")));
            Assert.Equal("dalla radice", File.ReadAllText(Path.Combine(_sito, "shortcuts.json")));
            Assert.Equal(5L, ContaRighe(Path.Combine(_sito, "database", "train_software.db"), "flotte"));

            // La cartella della 2.0.0 non si tocca e non finisce mai in archivio.
            Assert.Equal("INDIRIZZI VERI DEL TECNICO", File.ReadAllText(Path.Combine(_legacy, "destinatari.json")));
            Assert.DoesNotContain(esito.OriginaliDaArchiviare, f => f.StartsWith(_legacy, StringComparison.OrdinalIgnoreCase));
            Assert.Equal([Path.Combine(_radice, "shortcuts.json")], esito.OriginaliDaArchiviare);
        }

        [Fact]
        public void OriginaliDaArchiviare_RadiceSoltanto_ConIFileDiContornoEGliAvanziDiTemp()
        {
            string cartellaDb = Path.Combine(_radice, "modules", "database");
            CreaDatabase(Path.Combine(cartellaDb, "train_software.db"), righe: 1, wal: false);
            File.WriteAllBytes(Path.Combine(cartellaDb, "train_software.db-shm"), new byte[32]);
            CreaDatabase(Path.Combine(cartellaDb, "train_software_backup_v0_20260914145305.db"), righe: 1, wal: false);
            Scrivi(_radice, "destinatari.json", "x");
            Scrivi(Path.Combine(_radice, "temp"), "report_temp_0123.xlsx", "avanzo");
            Scrivi(_radice, "crash.log", "resta");

            var esito = Esegui();

            Assert.True(esito.Completa);
            var attesi = new[]
            {
                Path.Combine(_radice, "destinatari.json"),
                Path.Combine(cartellaDb, "train_software.db"),
                Path.Combine(cartellaDb, "train_software.db-shm"),
                Path.Combine(cartellaDb, "train_software_backup_v0_20260914145305.db"),
                Path.Combine(_radice, "temp", "report_temp_0123.xlsx"),
            };
            Assert.Equal(attesi.Order(StringComparer.OrdinalIgnoreCase), esito.OriginaliDaArchiviare.Order(StringComparer.OrdinalIgnoreCase));
            Assert.All(esito.OriginaliDaArchiviare, f => Assert.True(File.Exists(f), f));
        }

        [Fact]
        public void MarcatoreDellaVersione1_LaMigrazioneRipartePerProfiloEDatabase()
        {
            // Il Blocco 2 aveva già portato i JSON nel sito, con il marcatore della versione 1.
            Scrivi(_sito, "destinatari.json", "già nel sito");
            Scrivi(_sito, MigrazioneMilano.NomeMarcatore, "{\"Versione\": 1}");
            Scrivi(_radice, "destinatari.json", "copia rimasta alla radice");
            Scrivi(_radice, "profilo_utente.json", "{\"nome\": \"Mario\"}");
            CreaDatabase(Path.Combine(_radice, "modules", "database", "train_software.db"), righe: 4, wal: true);

            var esito = Esegui();

            Assert.False(esito.GiaEseguita);
            Assert.True(esito.Completa);
            Assert.Equal("già nel sito", File.ReadAllText(Path.Combine(_sito, "destinatari.json")));
            Assert.True(File.Exists(Path.Combine(_sito, "profilo_utente.json")));
            Assert.Equal(4L, ContaRighe(Path.Combine(_sito, "database", "train_software.db"), "flotte"));
            Assert.Contains("\"Versione\": 2", File.ReadAllText(Path.Combine(_sito, MigrazioneMilano.NomeMarcatore)));
        }

        [Fact]
        public void MigrazioneCompleta_PoiSoloControlli_EGliOriginaliRestanoDaArchiviare()
        {
            Scrivi(_radice, "destinatari.json", "prima");
            Assert.True(Esegui().Completa);

            // Un file comparso alla radice dopo la migrazione non è più affare suo.
            Scrivi(_radice, "hitachi_paths.json", "dopo");
            var seconda = Esegui();

            Assert.True(seconda.GiaEseguita);
            Assert.Empty(seconda.File);
            Assert.False(File.Exists(Path.Combine(_sito, "hitachi_paths.json")));
            // Un avvio precedente che non ha potuto archiviare: si riprova, ma solo per ciò che ha la sua copia.
            Assert.Equal([Path.Combine(_radice, "destinatari.json")], seconda.OriginaliDaArchiviare);
        }

        [Fact]
        public void Elenco_ContieneIFileDiMilanoENessunoDellaShell()
        {
            Assert.Contains("log_dump_path.json", MigrazioneMilano.FileDiMilano);
            Assert.Contains("destinatari.json", MigrazioneMilano.FileDiMilano);
            Assert.Contains("network_config.dat", MigrazioneMilano.FileDiMilano);
            Assert.Contains("realtime_outlook.json", MigrazioneMilano.FileDiMilano);
            Assert.Contains("profilo_utente.json", MigrazioneMilano.FileDiMilano);
            foreach (string dellaShell in new[] { "tema.json", "app_prefs.json", "global_prefs.json", "crash.log" })
                Assert.DoesNotContain(dellaShell, MigrazioneMilano.FileDiMilano);
            Assert.DoesNotContain(MigrazioneMilano.FileDiMilano, n => n.EndsWith(".db", StringComparison.OrdinalIgnoreCase));
            Assert.All(MigrazioneMilano.FileDiMilano, n => Assert.Equal(n, Path.GetFileName(n)));
            Assert.Equal(["train_software.db", "emails.db"], MigrazioneMilano.DatabaseDiMilano);
        }

        // ------------------------------------------------------------------
        // Supporto
        // ------------------------------------------------------------------

        private static void Scrivi(string cartella, string nome, string contenuto)
        {
            Directory.CreateDirectory(cartella);
            File.WriteAllText(Path.Combine(cartella, nome), contenuto);
        }

        private void AssertNessunTemporaneo()
        {
            if (!Directory.Exists(_sito)) return;
            Assert.DoesNotContain(Directory.EnumerateFiles(_sito, "*", SearchOption.AllDirectories),
                f => f.Contains(".migrazione-", StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>Un database come quelli di Milano: <c>flotte</c> con <paramref name="righe"/> righe e una riga di storico.</summary>
        private static string CreaDatabase(string percorso, int righe, bool wal)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(percorso)!);
            using var connessione = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = percorso, Pooling = false }.ToString());
            connessione.Open();
            if (wal) Sql(connessione, "PRAGMA journal_mode = WAL;");
            Sql(connessione, "CREATE TABLE flotte (id INTEGER PRIMARY KEY, tipo TEXT NOT NULL, treno TEXT NOT NULL);");
            Sql(connessione, "CREATE TABLE renamer_log (id INTEGER PRIMARY KEY, vecchio TEXT, nuovo TEXT);");
            for (int i = 0; i < righe; i++) Sql(connessione, $"INSERT INTO flotte (tipo, treno) VALUES ('ETR700', 'T{i:000}');");
            Sql(connessione, "INSERT INTO renamer_log (vecchio, nuovo) VALUES ('a.pdf', 'b.pdf');");
            return percorso;
        }

        private static void Sql(SqliteConnection connessione, string sql)
        {
            using var comando = connessione.CreateCommand();
            comando.CommandText = sql;
            comando.ExecuteNonQuery();
        }

        private static long ContaRighe(string percorso, string tabella)
        {
            using var connessione = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = percorso, Mode = SqliteOpenMode.ReadOnly, Pooling = false,
            }.ToString());
            connessione.Open();
            using var comando = connessione.CreateCommand();
            comando.CommandText = $"SELECT COUNT(*) FROM {tabella};";
            return (long)comando.ExecuteScalar()!;
        }
    }
}
