using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Microsoft.Data.Sqlite;
using PersonalAutomationTool.Sites.ImcAvMilano.Modules.Database;
using Xunit;
using PersonalAutomationTool.Sites.ImcAvMilano.Modules.Verifiche;

namespace PersonalAutomationTool.Tests.Modules.Database
{
    /// <summary>
    /// Tier 2 (file <c>.db</c> reali su disco): copre il fix per cui un aggiornamento tramite
    /// Auto-Updater lasciava intatto il vecchio <c>train_software.db</c>/<c>emails.db</c> già presente
    /// sul PC del tecnico, perché <see cref="DatabaseSeedSyncService.EstraiSeedMancanti"/>
    /// scrive un seed solo se il file non esiste ancora. <see cref="DatabaseSeedSyncService"/> aggiunge
    /// il passo mancante: un database locale con <c>PRAGMA user_version</c> più basso del seed viene
    /// allineato — solo sulle tabelle anagrafica master, mai su quelle di storico locale.
    ///
    /// <para>
    /// Nella collezione del log degli errori: un seed che non si trova si registra come anomalia, e in parallelo finirebbe
    /// nel log che un'altra classe ha dirottato per controllarlo.
    /// </para>
    /// </summary>
    [Collection("CrashReporterLog")]
    public sealed class DatabaseSeedSyncServiceTests : IDisposable
    {
        private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("SeedSync_");

        public void Dispose()
        {
            try { _root.Delete(recursive: true); } catch { /* best-effort cleanup */ }
        }

        private string PathFor(string name) => Path.Combine(_root.FullName, name);

        private static void Exec(string dbPath, params string[] statements)
        {
            using var conn = new SqliteConnection($"Data Source={dbPath};");
            conn.Open();
            foreach (string sql in statements)
            {
                using var cmd = new SqliteCommand(sql, conn);
                cmd.ExecuteNonQuery();
            }
            SqliteConnection.ClearPool(conn);
        }

        private static int LeggiUserVersion(string dbPath)
        {
            using var conn = new SqliteConnection($"Data Source={dbPath};Mode=ReadOnly;");
            conn.Open();
            using var cmd = new SqliteCommand("PRAGMA user_version;", conn);
            var result = (long)cmd.ExecuteScalar()!;
            SqliteConnection.ClearPool(conn);
            return (int)result;
        }

        private static List<(string Nome, string Email)> LeggiIndirizzi(string dbPath)
        {
            var risultato = new List<(string, string)>();
            using var conn = new SqliteConnection($"Data Source={dbPath};Mode=ReadOnly;");
            conn.Open();
            using var cmd = new SqliteCommand("SELECT nome, email FROM indirizzi_email ORDER BY id;", conn);
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
                risultato.Add((reader.GetString(0), reader.GetString(1)));
            SqliteConnection.ClearPool(conn);
            return risultato;
        }

        /// <summary>
        /// Lo scenario descritto nel bug: un vecchio <c>emails.db</c> locale, con destinatari mail
        /// obsoleti/mancanti rispetto al seed della nuova release, viene allineato dopo la
        /// sincronizzazione — sia i valori cambiati sia le nuove righe arrivano dal seed.
        /// </summary>
        [Fact]
        public void UnDatabaseLocaleConDestinatariObsoleti_DopoLaSincronizzazioneRifletteIlSeed()
        {
            string locale = PathFor("emails.db");
            string seed = PathFor("emails_seed.db");

            Exec(locale,
                "CREATE TABLE indirizzi_email (id INTEGER PRIMARY KEY, nome TEXT, email TEXT, categoria TEXT)",
                "INSERT INTO indirizzi_email (id, nome, email, categoria) VALUES (1, 'Mario Rossi', 'mario.vecchio@example.com', 'Generale')",
                "PRAGMA user_version = 0;");

            Exec(seed,
                "CREATE TABLE indirizzi_email (id INTEGER PRIMARY KEY, nome TEXT, email TEXT, categoria TEXT)",
                "INSERT INTO indirizzi_email (id, nome, email, categoria) VALUES (1, 'Mario Rossi', 'mario.rossi@example.com', 'Generale')",
                "INSERT INTO indirizzi_email (id, nome, email, categoria) VALUES (2, 'Nuovo Destinatario', 'nuovo@example.com', 'Ticket')",
                "PRAGMA user_version = 1;");

            var esito = DatabaseSeedSyncService.SincronizzaSeNecessario(locale, seed, ["indirizzi_email"]);

            Assert.Equal(EsitoSincronizzazioneSeed.Eseguita, esito.Esito);
            Assert.Equal(0, esito.VersioneLocale);
            Assert.Equal(1, esito.VersioneSeed);
            Assert.Equal(2, esito.RigheSincronizzate["indirizzi_email"]);

            var indirizzi = LeggiIndirizzi(locale);
            Assert.Equal(2, indirizzi.Count);
            Assert.Contains(("Mario Rossi", "mario.rossi@example.com"), indirizzi);
            Assert.Contains(("Nuovo Destinatario", "nuovo@example.com"), indirizzi);
            Assert.DoesNotContain(indirizzi, i => i.Email == "mario.vecchio@example.com");

            Assert.Equal(1, LeggiUserVersion(locale));
        }

        [Fact]
        public void VersioneLocaleGiaAllineata_NonModificaNulla()
        {
            string locale = PathFor("emails.db");
            string seed = PathFor("emails_seed.db");

            Exec(locale,
                "CREATE TABLE indirizzi_email (id INTEGER PRIMARY KEY, nome TEXT, email TEXT, categoria TEXT)",
                "INSERT INTO indirizzi_email (id, nome, email, categoria) VALUES (1, 'Invariato', 'invariato@example.com', 'Generale')",
                "PRAGMA user_version = 1;");

            Exec(seed,
                "CREATE TABLE indirizzi_email (id INTEGER PRIMARY KEY, nome TEXT, email TEXT, categoria TEXT)",
                "INSERT INTO indirizzi_email (id, nome, email, categoria) VALUES (1, 'Diverso Nel Seed', 'diverso@example.com', 'Generale')",
                "PRAGMA user_version = 1;");

            var esito = DatabaseSeedSyncService.SincronizzaSeNecessario(locale, seed, ["indirizzi_email"]);

            Assert.Equal(EsitoSincronizzazioneSeed.NonNecessaria, esito.Esito);
            var indirizzi = LeggiIndirizzi(locale);
            Assert.Equal("Invariato", Assert.Single(indirizzi).Nome);
        }

        [Fact]
        public void VersioneLocalePiuAltaDelSeed_NonRegredisce()
        {
            // Non dovrebbe accadere in produzione (il seed di una release è sempre >= al precedente),
            // ma la sincronizzazione non deve mai "tornare indietro" se capita.
            string locale = PathFor("emails.db");
            string seed = PathFor("emails_seed.db");

            Exec(locale,
                "CREATE TABLE indirizzi_email (id INTEGER PRIMARY KEY, nome TEXT, email TEXT, categoria TEXT)",
                "PRAGMA user_version = 5;");
            Exec(seed,
                "CREATE TABLE indirizzi_email (id INTEGER PRIMARY KEY, nome TEXT, email TEXT, categoria TEXT)",
                "PRAGMA user_version = 1;");

            var esito = DatabaseSeedSyncService.SincronizzaSeNecessario(locale, seed, ["indirizzi_email"]);

            Assert.Equal(EsitoSincronizzazioneSeed.NonNecessaria, esito.Esito);
            Assert.Equal(5, LeggiUserVersion(locale));
        }

        /// <summary>
        /// Il cuore della garanzia "chirurgica": la sincronizzazione tocca solo le tabelle anagrafica
        /// master indicate, mai lo storico locale dell'operatore (renamer_log) né le sue configurazioni
        /// (renamer_config) — anche quando vivono nello stesso file .db.
        /// </summary>
        [Fact]
        public void TabelleDiStoricoLocale_RestanoInalterateDopoLaSincronizzazione()
        {
            string locale = PathFor("train_software.db");
            string seed = PathFor("train_software_seed.db");

            Exec(locale,
                "CREATE TABLE flotte (id INTEGER PRIMARY KEY, tipo TEXT, loco TEXT)",
                "INSERT INTO flotte (id, tipo, loco) VALUES (1, 'VECCHIO', '100')",
                "CREATE TABLE renamer_log (id INTEGER PRIMARY KEY, old_path TEXT, new_path TEXT)",
                "INSERT INTO renamer_log (id, old_path, new_path) VALUES (1, 'a.pdf', 'b.pdf')",
                "CREATE TABLE renamer_config (id INTEGER PRIMARY KEY, template TEXT)",
                "INSERT INTO renamer_config (id, template) VALUES (1, 'template del tecnico')",
                "PRAGMA user_version = 0;");

            Exec(seed,
                "CREATE TABLE flotte (id INTEGER PRIMARY KEY, tipo TEXT, loco TEXT)",
                "INSERT INTO flotte (id, tipo, loco) VALUES (1, 'NUOVO', '200')",
                "INSERT INTO flotte (id, tipo, loco) VALUES (2, 'NUOVO2', '201')",
                "PRAGMA user_version = 1;");

            var esito = DatabaseSeedSyncService.SincronizzaSeNecessario(locale, seed, ["flotte"]);

            Assert.Equal(EsitoSincronizzazioneSeed.Eseguita, esito.Esito);

            using var conn = new SqliteConnection($"Data Source={locale};Mode=ReadOnly;");
            conn.Open();

            using (var cmd = new SqliteCommand("SELECT tipo FROM flotte ORDER BY id;", conn))
            using (var reader = cmd.ExecuteReader())
            {
                Assert.True(reader.Read());
                Assert.Equal("NUOVO", reader.GetString(0));
                Assert.True(reader.Read());
                Assert.Equal("NUOVO2", reader.GetString(0));
                Assert.False(reader.Read());
            }

            using (var cmd = new SqliteCommand("SELECT old_path, new_path FROM renamer_log;", conn))
            using (var reader = cmd.ExecuteReader())
            {
                Assert.True(reader.Read());
                Assert.Equal("a.pdf", reader.GetString(0));
                Assert.Equal("b.pdf", reader.GetString(1));
            }

            using (var cmd = new SqliteCommand("SELECT template FROM renamer_config;", conn))
            using (var reader = cmd.ExecuteReader())
            {
                Assert.True(reader.Read());
                Assert.Equal("template del tecnico", reader.GetString(0));
            }

            SqliteConnection.ClearPool(conn);
        }

        [Fact]
        public void EseguitaLaSincronizzazione_ProducUnFileDiBackupConLaVersionePrecedente()
        {
            string locale = PathFor("emails.db");
            string seed = PathFor("emails_seed.db");

            Exec(locale,
                "CREATE TABLE indirizzi_email (id INTEGER PRIMARY KEY, nome TEXT, email TEXT, categoria TEXT)",
                "INSERT INTO indirizzi_email (id, nome, email, categoria) VALUES (1, 'X', 'x@example.com', 'Y')",
                "PRAGMA user_version = 0;");
            Exec(seed,
                "CREATE TABLE indirizzi_email (id INTEGER PRIMARY KEY, nome TEXT, email TEXT, categoria TEXT)",
                "PRAGMA user_version = 1;");

            DatabaseSeedSyncService.SincronizzaSeNecessario(locale, seed, ["indirizzi_email"]);

            var backup = _root.GetFiles("emails_backup_v0_*.db");
            Assert.Single(backup);
        }

        [Fact]
        public void DopoLaSincronizzazione_LaConnessioneVieneRilasciataEIlFilePuoEssereSpostato()
        {
            // Stessa garanzia di DatabaseManagerLockTests, applicata al percorso di sincronizzazione:
            // un handle rimasto aperto lascerebbe il .db "in uso" per il resto dell'avvio.
            string locale = PathFor("emails.db");
            string seed = PathFor("emails_seed.db");

            Exec(locale,
                "CREATE TABLE indirizzi_email (id INTEGER PRIMARY KEY, nome TEXT, email TEXT, categoria TEXT)",
                "PRAGMA user_version = 0;");
            Exec(seed,
                "CREATE TABLE indirizzi_email (id INTEGER PRIMARY KEY, nome TEXT, email TEXT, categoria TEXT)",
                "INSERT INTO indirizzi_email (id, nome, email, categoria) VALUES (1, 'X', 'x@example.com', 'Y')",
                "PRAGMA user_version = 1;");

            DatabaseSeedSyncService.SincronizzaSeNecessario(locale, seed, ["indirizzi_email"]);

            string spostato = PathFor("emails_spostato.db");
            File.Move(locale, spostato);
            Assert.True(File.Exists(spostato));
        }

        [Fact]
        public void NessunoDeiDueFile_LaSincronizzazioneNonFaNulla()
        {
            string locale = PathFor("non_esiste.db");
            string seed = PathFor("nemmeno_questo.db");

            var esito = DatabaseSeedSyncService.SincronizzaSeNecessario(locale, seed, ["indirizzi_email"]);

            Assert.Equal(EsitoSincronizzazioneSeed.NonNecessaria, esito.Esito);
        }

        /// <summary>
        /// Verifica il percorso usato all'attivazione di IMC AV Milano: estrazione dal seed
        /// incorporato nell'assembly reale (non un file temporaneo preparato a mano), confronto
        /// versione e sincronizzazione — usando le stesse risorse incorporate della produzione
        /// (<see cref="DatabaseSeedSyncService.SeedIncorporati"/>).
        /// </summary>
        [Fact]
        public void SincronizzaDaRisorsaIncorporata_UsaIlSeedRealeDellAssembly()
        {
            // La rubrica non è più un seed incorporato (arriva da SharePoint, §6.1-sexagies-quinquies): il percorso
            // reale si verifica con train_software.db, l'unico seed dell'assembly.
            Assembly assembly = typeof(DatabaseSeedSyncService).Assembly;
            string locale = PathFor("train_software.db");
            using (Stream seed = assembly.GetManifestResourceStream("Seed.train_software.db")!)
            using (FileStream file = File.Create(locale))
            {
                seed.CopyTo(file);
            }

            // Una copia locale "vecchia": stessa struttura, flotte vuota, mai versionata.
            Exec(locale, "DELETE FROM flotte;", "PRAGMA user_version = 0;");

            var esito = DatabaseSeedSyncService.SincronizzaDaRisorsaIncorporata(
                locale, assembly, "Seed.train_software.db", ["flotte"]);

            Assert.Equal(EsitoSincronizzazioneSeed.Eseguita, esito.Esito);
            Assert.True(esito.VersioneSeed >= 1);
            Assert.True(esito.RigheSincronizzate["flotte"] > 0);

            // Il temporaneo usato per l'ATTACH non deve restare sul disco dopo la sincronizzazione.
            var residui = Directory.GetFiles(Path.GetTempPath(), "train_software.db.seed-*");
            Assert.Empty(residui);
        }

        [Fact]
        public void PreparaDatabase_CopreTuttiIFileRegistratiInTabelleMasterPerFile()
        {
            // SeedIncorporati è la fonte dei file gestiti: se un domani si aggiunge un altro .db seed senza registrare le
            // sue tabelle master, questo test lo segnala invece di lasciarlo ignorato da PreparaDatabase.
            foreach (var (nomeFile, _) in DatabaseSeedSyncService.SeedIncorporati)
            {
                Assert.True(
                    nomeFile is "train_software.db",
                    $"'{nomeFile}' è un seed incorporato non ancora coperto da DatabaseSeedSyncService.");
                Assert.Equal(nomeFile, Path.GetFileName(nomeFile));
            }
        }

        [Fact]
        public void ISeedIncorporatiSonoPresentiNellAssemblyDiMilano()
        {
            // Protegge l'allineamento fra LogicalName nel .csproj di Milano e SeedIncorporati.
            string[] risorse = typeof(DatabaseSeedSyncService).Assembly.GetManifestResourceNames();

            foreach (var (_, risorsa) in DatabaseSeedSyncService.SeedIncorporati)
            {
                Assert.Contains(risorsa, risorse);
            }
        }

        [Fact]
        public void LaRubricaNonEUnSeedIncorporato()
        {
            // La rubrica contiene indirizzi reali e arriva da SharePoint (§6.1-sexagies-quinquies): mai nell'eseguibile.
            Assert.DoesNotContain(DatabaseSeedSyncService.SeedIncorporati, s => s.NomeFile.Equals("emails.db", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(typeof(DatabaseSeedSyncService).Assembly.GetManifestResourceNames(),
                r => r.Contains("emails", StringComparison.OrdinalIgnoreCase) || r.Contains("destinatari", StringComparison.OrdinalIgnoreCase));
        }

        [Fact]
        public void EstraiSeedMancanti_ScriveIlSeedDoveManca()
        {
            string arrivo = Path.Combine(_root.FullName, "database", "train_software.db");

            int estratti = DatabaseSeedSyncService.EstraiSeedMancanti(
                typeof(DatabaseSeedSyncService).Assembly, [(arrivo, "Seed.train_software.db")]);

            Assert.Equal(1, estratti);
            using (var stream = File.OpenRead(arrivo))
            {
                var intestazione = new byte[16];
                Assert.Equal(16, stream.Read(intestazione, 0, 16));
                Assert.Equal("SQLite format 3\0", System.Text.Encoding.ASCII.GetString(intestazione));
            }
            Assert.DoesNotContain(Directory.EnumerateFiles(_root.FullName, "*", SearchOption.AllDirectories), p => p.EndsWith(".seed-tmp", StringComparison.Ordinal));
        }

        [Fact]
        public void EstraiSeedMancanti_NonSovrascriveUnDatabaseEsistente()
        {
            // Anche un database rimasto alla vecchia radice dopo una migrazione non riuscita: PercorsiMilano.DatabaseFile
            // restituisce il suo percorso, che esiste, e il seed non lo tocca.
            string arrivo = PathFor("train_software.db");
            File.WriteAllText(arrivo, "FLOTTE DEL TECNICO");

            int estratti = DatabaseSeedSyncService.EstraiSeedMancanti(
                typeof(DatabaseSeedSyncService).Assembly, [(arrivo, "Seed.train_software.db")]);

            Assert.Equal(0, estratti);
            Assert.Equal("FLOTTE DEL TECNICO", File.ReadAllText(arrivo));
        }

        [Fact]
        public void EstraiSeedMancanti_UnaRisorsaInesistenteVieneSaltataSenzaLasciareFile()
        {
            int estratti = DatabaseSeedSyncService.EstraiSeedMancanti(
                typeof(DatabaseSeedSyncService).Assembly, [(PathFor(@"database\fantasma.db"), "Seed.non_esiste.db")]);

            Assert.Equal(0, estratti);
            Assert.Empty(Directory.EnumerateFiles(_root.FullName, "*", SearchOption.AllDirectories));
        }
    }
}
