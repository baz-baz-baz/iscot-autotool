using System;
using System.IO;
using System.Linq;
using Microsoft.Data.Sqlite;
using PersonalAutomationTool.Composizione;
using PersonalAutomationTool.Shell.Infrastruttura;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.Migrazione;
using PersonalAutomationTool.Sites.ImcFiorenza;
using Xunit;

namespace PersonalAutomationTool.Tests.Composizione
{
    /// <summary>
    /// Tier 2: la migrazione dei dati nelle cartelle dei siti, orchestrata dall'eseguibile (AUDIT_SITI.md §7.7). Su una
    /// cartella dati di prova come quella di un PC in uso con la versione precedente: Milano riceve i suoi file, Fiorenza
    /// il profilo, e gli originali vanno in archivio solo se entrambi i passi sono riusciti. Nessuna riga persa.
    /// </summary>
    [Collection("CrashReporterLog")]
    public sealed class MigrazioneSitiTests : IDisposable
    {
        private static readonly DateTime Adesso = new(2026, 12, 19, 8, 30, 0);

        private readonly string _base = Path.Combine(Path.GetTempPath(), $"PatTests_siti_{Guid.NewGuid():N}");
        private readonly string _logErrori = Path.Combine(Path.GetTempPath(), $"PatTests_siti_{Guid.NewGuid():N}.log");
        private readonly string _radice;
        private readonly string _milano;
        private readonly string _fiorenza;

        public MigrazioneSitiTests()
        {
            _radice = Path.Combine(_base, "iscot-autotool");
            _milano = Path.Combine(_radice, "sites", "imc_av_milano");
            _fiorenza = Path.Combine(_radice, "sites", "imc_fiorenza");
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

        private string Archivio => Path.Combine(_radice, MigrazioneSiti.NomeCartellaArchivio, "2026-12-19_08-30-00");

        private EsitoMigrazioneSiti Esegui(Func<string, bool>? migraFiorenza = null) =>
            MigrazioneSiti.Esegui(_radice,
                radice => MigrazioneMilano.Esegui(radice, _milano, [radice], TimeSpan.Zero),
                migraFiorenza ?? (radice => MigrazioneFiorenza.Esegui(radice, _fiorenza)),
                Adesso);

        /// <summary>La radice di un PC con la versione 2.0.16: configurazioni, profilo, preferenze, database e backup.</summary>
        private void PreparaRadiceDellaVersionePrecedente()
        {
            Scrivi("destinatari.json", "{\"ETR700\": {\"Nulla Riscontrato\": \"tecnico@example.com\"}}");
            Scrivi("profilo_utente.json", "{\"nome\": \"Mario\", \"cognome\": \"Bianchi\"}");
            Scrivi("app_prefs.json", "{\"CantiereAttivo\": \"imc_av_milano\"}");
            Scrivi("global_prefs.json", "{\"SchemaVersion\": 2, \"ActiveSiteId\": \"imc_av_milano\"}");
            Scrivi("crash.log", "anomalie di prima");
            Scrivi(@"temp\report_temp_0123.xlsx", "avanzo");
            CreaDatabase(@"modules\database\train_software.db", righe: 278);
            CreaDatabase(@"modules\database\emails.db", righe: 31);
            CreaDatabase(@"modules\database\train_software_backup_v0_20260914145305.db", righe: 228);
        }

        [Fact]
        public void TuttoRiuscito_OgniSitoHaIlSuo_EGliOriginaliVannoInArchivio()
        {
            PreparaRadiceDellaVersionePrecedente();

            var esito = Esegui();

            Assert.True(esito.Completa);
            Assert.Equal(Archivio, esito.CartellaArchivio);

            // Milano: righe identiche, nella sua cartella.
            Assert.Equal(278L, ContaFlotte(Path.Combine(_milano, "database", "train_software.db")));
            Assert.Equal(31L, ContaFlotte(Path.Combine(_milano, "database", "emails.db")));
            Assert.Equal(228L, ContaFlotte(Path.Combine(_milano, "database", "train_software_backup_v0_20260914145305.db")));
            Assert.True(File.Exists(Path.Combine(_milano, "destinatari.json")));
            Assert.True(File.Exists(Path.Combine(_milano, "profilo_utente.json")));

            // Fiorenza: solo il profilo, uguale a quello di Milano.
            Assert.Equal(File.ReadAllText(Path.Combine(_milano, "profilo_utente.json")), File.ReadAllText(Path.Combine(_fiorenza, "profilo_utente.json")));
            Assert.Equal(["profilo_utente.json"], Directory.GetFiles(_fiorenza).Select(Path.GetFileName));

            // L'archivio ha gli originali con il loro percorso relativo; le righe ci sono ancora.
            Assert.Equal(278L, ContaFlotte(Path.Combine(Archivio, "modules", "database", "train_software.db")));
            foreach (string relativo in new[] { "destinatari.json", "profilo_utente.json", "app_prefs.json", @"temp\report_temp_0123.xlsx" })
                Assert.True(File.Exists(Path.Combine(Archivio, relativo)), relativo);
            Assert.Equal(7, esito.Archiviati); // 6 di Milano (2 JSON, 2 database, 1 backup, 1 avanzo di temp) e app_prefs.json

            // Alla radice resta solo ciò che è della shell, più le cartelle dei siti e l'archivio.
            Assert.Equal(["crash.log", "global_prefs.json"], Directory.GetFiles(_radice).Select(Path.GetFileName).Order());
            Assert.Equal([MigrazioneSiti.NomeCartellaArchivio, "sites"], Directory.GetDirectories(_radice).Select(Path.GetFileName).Order());
        }

        [Fact]
        public void SecondoAvvio_NienteDaFare()
        {
            PreparaRadiceDellaVersionePrecedente();
            Assert.True(Esegui().Completa);

            var seconda = Esegui();

            Assert.True(seconda.Completa);
            Assert.Equal(0, seconda.Archiviati);
            Assert.Null(seconda.CartellaArchivio);
        }

        [Fact]
        public void FiorenzaNonRiuscita_NessunOriginaleSiSposta_PoiSiRiprova()
        {
            PreparaRadiceDellaVersionePrecedente();

            var esito = Esegui(migraFiorenza: _ => false);

            Assert.False(esito.Completa);
            Assert.Equal(0, esito.Archiviati);
            Assert.False(Directory.Exists(Path.Combine(_radice, MigrazioneSiti.NomeCartellaArchivio)));
            Assert.True(File.Exists(Path.Combine(_radice, "profilo_utente.json")));
            Assert.True(File.Exists(Path.Combine(_radice, "modules", "database", "train_software.db")));

            // Al prossimo avvio Milano risulta già migrato, Fiorenza riesce: ora l'archivio si fa.
            var ritentata = Esegui();

            Assert.True(ritentata.Completa);
            Assert.True(File.Exists(Path.Combine(_fiorenza, "profilo_utente.json")));
            Assert.True(File.Exists(Path.Combine(Archivio, "profilo_utente.json")));
            Assert.False(File.Exists(Path.Combine(_radice, "modules", "database", "train_software.db")));
        }

        [Fact]
        public void DatabaseBloccato_MilanoIncompleta_NessunOriginaleSiSposta()
        {
            PreparaRadiceDellaVersionePrecedente();

            EsitoMigrazioneSiti esito;
            using (new FileStream(Path.Combine(_radice, "modules", "database", "emails.db"), FileMode.Open, FileAccess.Read, FileShare.None))
            {
                esito = Esegui();
            }

            Assert.False(esito.Completa);
            Assert.False(Directory.Exists(Path.Combine(_radice, MigrazioneSiti.NomeCartellaArchivio)));
            Assert.Equal(31L, ContaFlotte(Path.Combine(_radice, "modules", "database", "emails.db")));
            Assert.False(File.Exists(Path.Combine(_milano, "database", "emails.db")));
        }

        [Fact]
        public void PreferenzeDellaShell_InArchivioSoloSeGlobalPrefsEsiste()
        {
            Scrivi("app_prefs.json", "{\"CantiereAttivo\": \"imc_av_milano\"}");
            Scrivi("tema.json", "{\"scuro\": false}");

            var esito = Esegui();

            Assert.True(esito.Completa);
            Assert.True(File.Exists(Path.Combine(_radice, "app_prefs.json")));
            Assert.True(File.Exists(Path.Combine(_radice, "tema.json")));
        }

        [Fact]
        public void Archivia_RifiutaUnFileFuoriDallaCartellaDati()
        {
            string fuori = Path.Combine(_base, "fuori.json");
            File.WriteAllText(fuori, "x");

            Assert.Throws<ArgumentException>(() => MigrazioneSiti.Archivia(_radice, [fuori], Archivio));
            Assert.True(File.Exists(fuori));
        }

        [Fact]
        public void Fiorenza_ProfiloGiaPresente_MaiSovrascritto()
        {
            Scrivi("profilo_utente.json", "{\"nome\": \"Mario\"}");
            Directory.CreateDirectory(_fiorenza);
            File.WriteAllText(Path.Combine(_fiorenza, "profilo_utente.json"), "{\"nome\": \"Lucia\"}");

            Assert.True(MigrazioneFiorenza.Esegui(_radice, _fiorenza));

            Assert.Equal("{\"nome\": \"Lucia\"}", File.ReadAllText(Path.Combine(_fiorenza, "profilo_utente.json")));
        }

        [Fact]
        public void Fiorenza_SenzaProfiloDaCopiare_NasceVuota()
        {
            Assert.True(MigrazioneFiorenza.Esegui(_radice, _fiorenza));

            Assert.False(Directory.Exists(_fiorenza));
        }

        [Fact]
        public void Fiorenza_ProfiloBloccato_NonRiuscita()
        {
            Scrivi("profilo_utente.json", "{\"nome\": \"Mario\"}");

            using (new FileStream(Path.Combine(_radice, "profilo_utente.json"), FileMode.Open, FileAccess.Read, FileShare.None))
            {
                Assert.False(MigrazioneFiorenza.Esegui(_radice, _fiorenza));
            }

            Assert.False(File.Exists(Path.Combine(_fiorenza, "profilo_utente.json")));
            Assert.Empty(Directory.GetFiles(_fiorenza));
        }

        // ------------------------------------------------------------------
        // Supporto
        // ------------------------------------------------------------------

        private void Scrivi(string relativo, string contenuto)
        {
            string percorso = Path.Combine(_radice, relativo);
            Directory.CreateDirectory(Path.GetDirectoryName(percorso)!);
            File.WriteAllText(percorso, contenuto);
        }

        private void CreaDatabase(string relativo, int righe)
        {
            string percorso = Path.Combine(_radice, relativo);
            Directory.CreateDirectory(Path.GetDirectoryName(percorso)!);
            using var connessione = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = percorso, Pooling = false }.ToString());
            connessione.Open();
            using var transazione = connessione.BeginTransaction();
            using (var comando = connessione.CreateCommand())
            {
                comando.CommandText = "CREATE TABLE flotte (id INTEGER PRIMARY KEY, tipo TEXT NOT NULL, treno TEXT NOT NULL);";
                comando.ExecuteNonQuery();
            }
            for (int i = 0; i < righe; i++)
            {
                using var comando = connessione.CreateCommand();
                comando.CommandText = "INSERT INTO flotte (tipo, treno) VALUES ('ETR700', $treno);";
                comando.Parameters.AddWithValue("$treno", $"T{i:000}");
                comando.ExecuteNonQuery();
            }
            transazione.Commit();
        }

        private static long ContaFlotte(string percorso)
        {
            using var connessione = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = percorso, Mode = SqliteOpenMode.ReadOnly, Pooling = false,
            }.ToString());
            connessione.Open();
            using var comando = connessione.CreateCommand();
            comando.CommandText = "SELECT COUNT(*) FROM flotte;";
            return (long)comando.ExecuteScalar()!;
        }
    }
}
