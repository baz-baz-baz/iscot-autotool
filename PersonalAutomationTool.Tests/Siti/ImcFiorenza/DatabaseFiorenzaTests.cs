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
    /// Il database di IMC Fiorenza (AUDIT_SITI.md §7.8): la versione sta in <c>user_version</c>, i passi dello schema si
    /// applicano in transazione, i database delle versioni precedenti si aggiornano senza perdere le correzioni dell'utente
    /// e nessun handle resta aperto sul file. Cartella temporanea, nessun dato di IMC AV Milano.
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
        public void Prepara_FileNuovo_ITreniCiSonoGiaELaRubricaEVuota()
        {
            var database = Nuovo();

            Assert.Equal(0, database.Prepara());

            Assert.Equal(Path.Combine(_cartellaSito.FullName, "database", "imc_fiorenza.db"), database.Percorso);
            Assert.True(File.Exists(database.Percorso));
            Assert.Equal(new StatoDatabaseFiorenza(5, 3, 130, 0), database.LeggiStato());
            Assert.Equal(5, DatabaseFiorenza.VersioneCorrente);

            using var connessione = database.ApriConnessione();
            Assert.Equal(["flotte", "indirizzi_email", "strumenti"], Tabelle(connessione));
            Assert.Equal(["id", "tipo", "treno", "software", "note"], Colonne(connessione, "flotte"));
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
                Inserisci(connessione, "INSERT INTO flotte (tipo, treno) VALUES ('ETR700', 1) RETURNING id;");
                Inserisci(connessione, "INSERT INTO indirizzi_email (nome, email) VALUES ('Mario Rossi', 'mario.rossi@example.com') RETURNING id;");
            }

            Assert.Equal(DatabaseFiorenza.VersioneCorrente, Nuovo().Prepara());

            Assert.Equal(new StatoDatabaseFiorenza(DatabaseFiorenza.VersioneCorrente, 4, 131, 1), database.LeggiStato());
        }

        // ------------------------------------------------------------------ vincoli

        [Fact]
        public void Treno_TipoENumeroObbligatoriEUnici()
        {
            var database = Nuovo();
            database.Prepara();
            using var connessione = database.ApriConnessione();

            Assert.Equal(1L, Scalare(connessione, "PRAGMA foreign_keys;"));
            Inserisci(connessione, "INSERT INTO flotte (tipo, treno) VALUES ('ETR700', 15) RETURNING id;");
            foreach (string valori in new[] { "('ETR700', 15)", "(NULL, 16)", "('ETR700', NULL)" })
            {
                var errore = Assert.Throws<SqliteException>(() => Inserisci(connessione, $"INSERT INTO flotte (tipo, treno) VALUES {valori} RETURNING id;"));
                Assert.Equal(19, errore.SqliteErrorCode); // SQLITE_CONSTRAINT
            }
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

        /// <summary>Il database vuoto della versione 1, già sulle macchine: arrivano i treni, la rubrica resta.</summary>
        [Fact]
        public void Aggiornamento_DallaVersione1_ArrivanoITreni()
        {
            var database = Nuovo();
            database.Prepara(SoloIlPrimo);
            using (var connessione = database.ApriConnessione())
                Inserisci(connessione, "INSERT INTO indirizzi_email (nome, email) VALUES ('Mario Rossi', 'mario.rossi@example.com') RETURNING id;");

            Assert.Equal(1, database.Prepara());

            Assert.Equal(new StatoDatabaseFiorenza(DatabaseFiorenza.VersioneCorrente, 3, 130, 1), database.LeggiStato());
        }

        /// <summary>
        /// Il database della versione 2, riempito con l'import del report: i suoi treni restano, con la versione confermata a
        /// mano se c'è, scritta per esteso.
        /// </summary>
        [Fact]
        public void Aggiornamento_DallaVersione2_ConservaITreniELeVerificheAMano()
        {
            var database = Nuovo();
            database.Prepara([.. DatabaseFiorenza.Schema.Take(2)]);
            using (var connessione = database.ApriConnessione())
            {
                Scalare(connessione, """
                    INSERT INTO importazioni (id, eseguita_il, nome_file, impronta, righe_lette, treni) VALUES (1, '2026-12-21T16:00:00', 'r.xlsx', 'x', 9, 2);
                    INSERT INTO flotte (id, nome) VALUES (1, 'ETR421'), (2, 'ETR521');
                    INSERT INTO treni (id, flotta_id, numero) VALUES (1, 1, '42'), (2, 2, '24');
                    INSERT INTO software_treno (treno_id, famiglia, versione_report, valore_originale, riga_report, descrizione, versione_verificata, verificata_il, importazione_id)
                    VALUES (1, 'ELO', '02.02', 'x', 2, 'd', '00.00.0009', '2026-12-21T16:30:00', 1),
                           (2, 'STB REGIONAL', '08.00.0013', 'x', 4, 'd', NULL, NULL, 1);
                    """);
            }

            Assert.Equal(2, database.Prepara());

            Assert.Equal(["ETR421 42 ELO 00.00.0009 -", "ETR521 24 STB 08.00.0013 -"], Treni(database));
            using var dopo = database.ApriConnessione();
            Assert.Equal(["flotte", "indirizzi_email", "strumenti"], Tabelle(dopo));
        }

        /// <summary>
        /// Il database della versione 3, con il software in due colonne e le note del programma: il software diventa quello del
        /// report, le note dell'utente e le sue correzioni restano, un treno che ha eliminato non torna.
        /// </summary>
        [Fact]
        public void Aggiornamento_DallaVersione3_UnaColonnaSolaENoteDelProgrammaTolte()
        {
            var database = Nuovo();
            database.Prepara([.. DatabaseFiorenza.Schema.Take(3)]);
            using (var connessione = database.ApriConnessione())
            {
                Scalare(connessione, """
                    INSERT INTO flotte (id, tipo, treno, software_elo, software_stb_regional, note) VALUES
                        (1, 'ETR421', 15, '02.02', NULL, 'DA VERIFICARE: Dopo l''ultima riga 02.02 ce ne sono 12.'),
                        (2, 'ETR421', 18, '00.00.0009', NULL, 'Nel report «ELO 00.00.0009», riga 4833 del 30/08/2026.'),
                        (5, 'ETR521', 24, NULL, '08.00.0015', 'visto a bordo'),
                        (6, 'ETR421', 19, 'ELO 00.00.0008', NULL, NULL),
                        (7, 'ETR421', 20, NULL, NULL, NULL);
                    """);
            }

            Assert.Equal(3, database.Prepara());

            Assert.Equal(
                [
                    "ETR421 15 ELO_ERTMS_BL3_02.02.B06 CR2 -",
                    "ETR421 18 ELO 00.00.0009 -",
                    "ETR521 24 STB 08.00.0015 visto a bordo",
                    "ETR421 19 ELO 00.00.0008 -",
                    "ETR421 20 - -",
                ], Treni(database));
            using var dopo = database.ApriConnessione();
            Assert.Equal("1,2,5,6,7", Scalare(dopo, "SELECT group_concat(id) FROM (SELECT id FROM flotte ORDER BY id);"));
        }

        private static List<string> Treni(DatabaseFiorenza database)
        {
            using var connessione = database.ApriConnessione();
            using var comando = connessione.CreateCommand();
            comando.CommandText = "SELECT tipo || ' ' || treno || ' ' || COALESCE(software, '-') || ' ' || COALESCE(note, '-') FROM flotte ORDER BY id;";
            using var lettore = comando.ExecuteReader();
            var treni = new List<string>();
            while (lettore.Read()) treni.Add(lettore.GetString(0));
            return treni;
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
                Inserisci(connessione, "INSERT INTO flotte (tipo, treno) VALUES ('ETR700', 1) RETURNING id;");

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
            Assert.Equal(new StatoDatabaseFiorenza(DatabaseFiorenza.VersioneCorrente, 3, 130, 0), Nuovo().LeggiStato());
        }

        /// <summary>I treni per «Nuovo intervento»: in ordine, il software com'è scritto, vuoto se manca, le righe senza tipo saltate.</summary>
        [Fact]
        public void LeggiTreni_InOrdine_SoftwareVuotoSeManca()
        {
            var database = Nuovo();
            database.Prepara();
            Assert.Equal(130, database.LeggiTreni().Count);
            Assert.Contains(new TrenoFiorenza("ETR521", 24, "STB 08.00.0015"), database.LeggiTreni());

            using (var connessione = database.ApriConnessione())
                Scalare(connessione, "DELETE FROM flotte; INSERT INTO flotte (tipo, treno, software) VALUES ('ETR521', 3, NULL), (' ETR421 ', 20, ' ELO 1 '), ('ETR421', 3, ''), ('  ', 1, 'x');");

            Assert.Equal([new("ETR421", 3, ""), new("ETR421", 20, "ELO 1"), new("ETR521", 3, "")], database.LeggiTreni());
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
