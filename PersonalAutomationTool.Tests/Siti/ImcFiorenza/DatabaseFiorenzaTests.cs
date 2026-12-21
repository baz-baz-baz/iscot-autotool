using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using PersonalAutomationTool.Sites.ImcFiorenza.Dati;
using Xunit;

namespace PersonalAutomationTool.Tests.Siti.ImcFiorenza
{
    /// <summary>
    /// Il database di IMC Fiorenza (AUDIT_SITI.md §7.8): nasce vuoto con lo schema minimo, la versione sta in
    /// <c>user_version</c>, i passi dello schema si applicano in transazione, le chiavi esterne sono attive e nessun handle
    /// resta aperto sul file. Cartella temporanea, nessun dato di IMC AV Milano.
    /// </summary>
    public sealed class DatabaseFiorenzaTests : IDisposable
    {
        private readonly DirectoryInfo _cartellaSito = Directory.CreateTempSubdirectory("PatTests_dbfiorenza_");

        public void Dispose()
        {
            try { _cartellaSito.Delete(recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        private DatabaseFiorenza Nuovo() => new(_cartellaSito.FullName);

        private static readonly PassoSchema[] SoloIlPrimo = [DatabaseFiorenza.Schema[0]];

        // ------------------------------------------------------------------ schema

        [Fact]
        public void Prepara_FileNuovo_SchemaVuotoAllaVersioneCorrente()
        {
            var database = Nuovo();

            Assert.Equal(0, database.Prepara());

            Assert.Equal(Path.Combine(_cartellaSito.FullName, "database", "imc_fiorenza.db"), database.Percorso);
            Assert.True(File.Exists(database.Percorso));
            Assert.Equal(2, DatabaseFiorenza.VersioneCorrente);

            var stato = database.LeggiStato();
            Assert.Equal(new StatoDatabaseFiorenza(2, 0, 0, 0), stato);
            Assert.True(stato.Vuoto);

            using var connessione = database.ApriConnessione();
            Assert.Equal(["flotte", "importazioni", "indirizzi_email", "righe_escluse", "software_treno", "treni"], Tabelle(connessione));
            // Lo schema nuovo, non quello di Milano (tipo, treno, loco, software).
            Assert.Equal(["id", "nome", "descrizione"], Colonne(connessione, "flotte"));
            Assert.Equal(["id", "flotta_id", "numero", "note"], Colonne(connessione, "treni"));
            Assert.Equal(["id", "nome", "email", "categoria"], Colonne(connessione, "indirizzi_email"));
        }

        [Fact]
        public void Schema_VersioniDa1SenzaBuchi()
        {
            Assert.Equal(Enumerable.Range(1, DatabaseFiorenza.Schema.Count), DatabaseFiorenza.Schema.Select(p => p.Versione));
            Assert.Equal(DatabaseFiorenza.Schema.Count, DatabaseFiorenza.VersioneCorrente);
            Assert.All(DatabaseFiorenza.Schema, p => Assert.False(string.IsNullOrWhiteSpace(p.Descrizione)));
        }

        [Fact]
        public void Prepara_DueVolte_NonCambiaNullaEConservaIDati()
        {
            var database = Nuovo();
            database.Prepara();
            using (var connessione = database.ApriConnessione())
            {
                long flotta = Inserisci(connessione, "INSERT INTO flotte (nome) VALUES ('Flotta A') RETURNING id;");
                Inserisci(connessione, $"INSERT INTO treni (flotta_id, numero) VALUES ({flotta}, 'F12') RETURNING id;");
                Inserisci(connessione, "INSERT INTO indirizzi_email (nome, email) VALUES ('Mario Rossi', 'mario.rossi@example.com') RETURNING id;");
            }

            Assert.Equal(DatabaseFiorenza.VersioneCorrente, Nuovo().Prepara());

            Assert.Equal(new StatoDatabaseFiorenza(DatabaseFiorenza.VersioneCorrente, 1, 1, 1), database.LeggiStato());
        }

        // ------------------------------------------------------------------ vincoli

        [Fact]
        public void ChiaviEsterne_AttiveAOgniConnessione_UnTrenoSenzaFlottaVieneRifiutato()
        {
            var database = Nuovo();
            database.Prepara();
            using var connessione = database.ApriConnessione();

            Assert.Equal(1L, Scalare(connessione, "PRAGMA foreign_keys;"));
            var errore = Assert.Throws<SqliteException>(() =>
                Inserisci(connessione, "INSERT INTO treni (flotta_id, numero) VALUES (99, 'F12') RETURNING id;"));
            Assert.Equal(19, errore.SqliteErrorCode); // SQLITE_CONSTRAINT
            Assert.Equal(0L, Scalare(connessione, "SELECT COUNT(*) FROM treni;"));
        }

        [Fact]
        public void Treni_StessoNumero_RifiutatoNellaStessaFlotta_AmmessoInUnAltra()
        {
            var database = Nuovo();
            database.Prepara();
            using var connessione = database.ApriConnessione();
            long a = Inserisci(connessione, "INSERT INTO flotte (nome) VALUES ('Flotta A') RETURNING id;");
            long b = Inserisci(connessione, "INSERT INTO flotte (nome) VALUES ('Flotta B') RETURNING id;");

            Inserisci(connessione, $"INSERT INTO treni (flotta_id, numero) VALUES ({a}, 'F12') RETURNING id;");
            Inserisci(connessione, $"INSERT INTO treni (flotta_id, numero) VALUES ({b}, 'F12') RETURNING id;");
            Assert.Throws<SqliteException>(() => Inserisci(connessione, $"INSERT INTO treni (flotta_id, numero) VALUES ({a}, 'F12') RETURNING id;"));
            Assert.Throws<SqliteException>(() => Inserisci(connessione, "INSERT INTO flotte (nome) VALUES ('Flotta A') RETURNING id;"));
        }

        // ------------------------------------------------------------------ versioni

        [Fact]
        public void Aggiornamento_DallaVersione1Alla2_ConservaIDati()
        {
            var database = Nuovo();
            database.Prepara(SoloIlPrimo);
            using (var connessione = database.ApriConnessione())
                Inserisci(connessione, "INSERT INTO flotte (nome) VALUES ('Flotta A') RETURNING id;");

            PassoSchema[] dueVersioni = [.. SoloIlPrimo, new PassoSchema(2, "Colore della flotta", "ALTER TABLE flotte ADD COLUMN colore TEXT;")];
            Assert.Equal(1, database.Prepara(dueVersioni));

            using var dopo = database.ApriConnessione();
            Assert.Equal(2L, Scalare(dopo, "PRAGMA user_version;"));
            Assert.Equal(["id", "nome", "descrizione", "colore"], Colonne(dopo, "flotte"));
            Assert.Equal("Flotta A", Scalare(dopo, "SELECT nome FROM flotte;"));
        }

        /// <summary>Il database già sulle macchine (versione 1) passa allo schema con il software senza perdere nulla.</summary>
        [Fact]
        public void Aggiornamento_DalloSchemaInizialeAQuelloCorrente_ConservaIDati()
        {
            var database = Nuovo();
            database.Prepara(SoloIlPrimo);
            using (var connessione = database.ApriConnessione())
            {
                long flotta = Inserisci(connessione, "INSERT INTO flotte (nome) VALUES ('ETR421') RETURNING id;");
                Inserisci(connessione, $"INSERT INTO treni (flotta_id, numero, note) VALUES ({flotta}, '15', 'nota') RETURNING id;");
            }

            Assert.Equal(1, database.Prepara());

            Assert.Equal(new StatoDatabaseFiorenza(DatabaseFiorenza.VersioneCorrente, 1, 1, 0), database.LeggiStato());
            using var dopo = database.ApriConnessione();
            Assert.Equal("nota", Scalare(dopo, "SELECT note FROM treni WHERE numero = '15';"));
            Assert.Equal(0L, Scalare(dopo, "SELECT COUNT(*) FROM software_treno;"));
        }

        [Fact]
        public void PassoCheFallisce_SuUnDatabaseEsistente_NonCambiaNulla()
        {
            var database = Nuovo();
            database.Prepara(SoloIlPrimo);

            PassoSchema[] rotto = [.. SoloIlPrimo, new PassoSchema(2, "Rotto", "CREATE TABLE prova (a TEXT); QUESTO NON È SQL;")];
            Assert.Throws<SqliteException>(() => database.Prepara(rotto));

            using var connessione = database.ApriConnessione();
            Assert.Equal(1L, Scalare(connessione, "PRAGMA user_version;"));
            Assert.DoesNotContain("prova", Tabelle(connessione));
        }

        [Fact]
        public void PassoCheFallisce_SuUnFileNuovo_NessunPassoApplicato()
        {
            var database = Nuovo();

            PassoSchema[] rotto = [.. SoloIlPrimo, new PassoSchema(2, "Rotto", "QUESTO NON È SQL;")];
            Assert.Throws<SqliteException>(() => database.Prepara(rotto));

            using var connessione = database.ApriConnessione();
            Assert.Equal(0L, Scalare(connessione, "PRAGMA user_version;"));
            Assert.Empty(Tabelle(connessione));
        }

        [Fact]
        public void VersionePiuRecente_EccezioneEFileIntatto()
        {
            var database = Nuovo();
            database.Prepara();
            using (var connessione = database.ApriConnessione()) Scalare(connessione, "PRAGMA user_version = 7;");
            string prima = Impronta(database.Percorso);

            var errore = Assert.Throws<InvalidOperationException>(() => database.Prepara());

            Assert.Contains("versione 7", errore.Message);
            Assert.Contains("aggiorna Personal Automation Tool", errore.Message);
            Assert.Equal(prima, Impronta(database.Percorso));
        }

        [Fact]
        public void FileCheNonEUnDatabase_EccezioneEFileIntatto()
        {
            var database = Nuovo();
            Directory.CreateDirectory(database.Cartella);
            File.WriteAllText(database.Percorso, "questo non è un database SQLite, e non va cancellato");
            string prima = Impronta(database.Percorso);

            Assert.Throws<SqliteException>(() => database.Prepara());

            Assert.Equal(prima, Impronta(database.Percorso));
        }

        [Fact]
        public void SequenzaConUnBuco_Rifiutata()
        {
            PassoSchema[] conBuco = [.. SoloIlPrimo, new PassoSchema(3, "Salta la 2", "SELECT 1;")];

            Assert.Throws<ArgumentException>(() => Nuovo().Prepara(conBuco));
            Assert.False(Directory.Exists(Path.Combine(_cartellaSito.FullName, DatabaseFiorenza.NomeCartella)));
        }

        // ------------------------------------------------------------------ connessioni e thread

        /// <summary>Senza pool: chiusa l'ultima connessione il file si può cancellare, e non restano file di contorno.</summary>
        [Fact]
        public void DopoLeOperazioni_NessunHandleAperto()
        {
            var database = Nuovo();
            database.Prepara();
            database.LeggiStato();
            using (var connessione = database.ApriConnessione())
                Inserisci(connessione, "INSERT INTO flotte (nome) VALUES ('Flotta A') RETURNING id;");

            Assert.Equal([DatabaseFiorenza.NomeFile], Directory.GetFiles(database.Cartella).Select(Path.GetFileName));
            File.Delete(database.Percorso);
            Assert.False(File.Exists(database.Percorso));
        }

        /// <summary>Più preparazioni insieme, da oggetti diversi: lo schema si applica una volta sola.</summary>
        [Fact]
        public async Task PreparazioniContemporanee_SchemaApplicatoUnaVolta()
        {
            using var via = new ManualResetEventSlim();
            var compiti = Enumerable.Range(0, 6).Select(_ => Task.Run(() =>
            {
                via.Wait();
                return Nuovo().Prepara();
            })).ToList();

            via.Set();
            int[] versioniPrima = await Task.WhenAll(compiti);

            Assert.Equal(1, versioniPrima.Count(v => v == 0));
            Assert.Equal(versioniPrima.Length - 1, versioniPrima.Count(v => v == DatabaseFiorenza.VersioneCorrente));
            Assert.Equal(new StatoDatabaseFiorenza(DatabaseFiorenza.VersioneCorrente, 0, 0, 0), Nuovo().LeggiStato());
        }

        [Fact]
        public void Costruttore_PercorsoRelativo_Rifiutato()
        {
            Assert.Throws<ArgumentException>(() => new DatabaseFiorenza(@"sites\imc_fiorenza"));
            Assert.Throws<ArgumentException>(() => new DatabaseFiorenza(" "));
        }

        // ------------------------------------------------------------------ aiuti

        private static List<string> Tabelle(SqliteConnection connessione)
        {
            using var comando = connessione.CreateCommand();
            comando.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table' AND name NOT LIKE 'sqlite_%' ORDER BY name;";
            using var lettore = comando.ExecuteReader();
            var nomi = new List<string>();
            while (lettore.Read()) nomi.Add(lettore.GetString(0));
            return nomi;
        }

        private static List<string> Colonne(SqliteConnection connessione, string tabella)
        {
            using var comando = connessione.CreateCommand();
            comando.CommandText = $"SELECT name FROM pragma_table_info('{tabella}') ORDER BY cid;";
            using var lettore = comando.ExecuteReader();
            var nomi = new List<string>();
            while (lettore.Read()) nomi.Add(lettore.GetString(0));
            return nomi;
        }

        private static object? Scalare(SqliteConnection connessione, string sql)
        {
            using var comando = connessione.CreateCommand();
            comando.CommandText = sql;
            return comando.ExecuteScalar();
        }

        private static long Inserisci(SqliteConnection connessione, string sql) => (long)Scalare(connessione, sql)!;

        private static string Impronta(string percorso) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(percorso)));
    }
}
