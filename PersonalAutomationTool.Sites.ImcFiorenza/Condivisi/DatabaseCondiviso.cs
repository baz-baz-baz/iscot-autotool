using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.Data.Sqlite;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Condivisi
{
    /// <summary>
    /// I database della cartella condivisa come file: leggerne i byte e crearne uno nuovo. Il file condiviso non si apre mai dov'è: i suoi byte, già in
    /// memoria, diventano un file di lavoro locale, aperto in sola lettura e subito eliminato.
    /// </summary>
    internal static class DatabaseCondiviso
    {
        private static readonly byte[] IntestazioneSqlite = Encoding.ASCII.GetBytes("SQLite format 3\0");

        /// <summary>Controlla che i byte siano un database integro e con lo schema atteso, e ne legge le righe così come sono scritte.</summary>
        /// <param name="colonne">Quelle da leggere, senza <c>id</c>.</param>
        /// <param name="cartellaLavoro">Dove sta, per un attimo, il file di lavoro (<c>*.tmp</c>).</param>
        /// <exception cref="InvalidDataException">Non è un database, è incompleto, o la tabella non è quella.</exception>
        public static List<(long Id, RigaDati Riga)> Leggi(byte[] contenuto, string tabella, IReadOnlyList<string> colonne, string cartellaLavoro)
        {
            VerificaIntestazione(contenuto);

            // Un database in modalità WAL non si apre in sola lettura senza i suoi file collaterali: la copia di lavoro, che è
            // solo da leggere, si dichiara in modalità classica (byte 18 e 19 dell'intestazione).
            byte[] copia = [.. contenuto];
            copia[18] = copia[19] = 1;

            string lavoro = Path.Combine(cartellaLavoro, $"{tabella}.{Guid.NewGuid():N}.tmp");
            try
            {
                Directory.CreateDirectory(cartellaLavoro);
                File.WriteAllBytes(lavoro, copia);
                using var connessione = Apri(lavoro, SqliteOpenMode.ReadOnly);

                if (!Testi(connessione, "PRAGMA quick_check(1);").SequenceEqual(["ok"])) throw new InvalidDataException("il database è danneggiato");

                var presenti = Testi(connessione, $"SELECT name FROM pragma_table_info('{tabella}');");
                if (presenti.Count == 0) throw new InvalidDataException($"manca la tabella «{tabella}»");
                if (colonne.Prepend("id").FirstOrDefault(c => !presenti.Contains(c, StringComparer.OrdinalIgnoreCase)) is { } mancante)
                    throw new InvalidDataException($"nella tabella «{tabella}» manca la colonna «{mancante}»");

                var righe = Righe(connessione, null, tabella, colonne);
                return righe.Count > 0 ? righe : throw new InvalidDataException($"la tabella «{tabella}» è vuota");
            }
            catch (SqliteException ex)
            {
                throw new InvalidDataException($"database illeggibile ({ex.Message})", ex);
            }
            finally
            {
                try { File.Delete(lavoro); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
        }

        /// <summary>I byte di un database nuovo, da mettere nella cartella condivisa.</summary>
        /// <param name="ddl">Le sue tabelle.</param>
        public static byte[] Crea(string ddl, Action<SqliteConnection, SqliteTransaction> riempi)
        {
            string lavoro = Path.Combine(Path.GetTempPath(), $"condiviso_{Guid.NewGuid():N}.tmp");
            try
            {
                using (var connessione = Apri(lavoro, SqliteOpenMode.ReadWriteCreate))
                using (var transazione = connessione.BeginTransaction())
                {
                    Esegui(connessione, transazione, ddl);
                    riempi(connessione, transazione);
                    transazione.Commit();
                }
                return File.ReadAllBytes(lavoro);
            }
            finally
            {
                File.Delete(lavoro);
            }
        }

        /// <summary>Tutte le righe, in ordine di <c>id</c>.</summary>
        public static List<(long Id, RigaDati Riga)> Righe(SqliteConnection connessione, SqliteTransaction? transazione, string tabella, IReadOnlyList<string> colonne)
        {
            using var comando = connessione.CreateCommand();
            comando.Transaction = transazione;
            comando.CommandText = $"SELECT id, {string.Join(", ", colonne)} FROM {tabella} ORDER BY id;";
            using var lettore = comando.ExecuteReader();
            var righe = new List<(long, RigaDati)>();
            while (lettore.Read())
            {
                // I tipi di SQLite sono dinamici: la stessa colonna può avere numeri e testi.
                var valori = Enumerable.Range(1, colonne.Count)
                    .Select(c => lettore.IsDBNull(c) ? string.Empty : Convert.ToString(lettore.GetValue(c), CultureInfo.InvariantCulture) ?? string.Empty);
                righe.Add((lettore.GetInt64(0), new RigaDati([.. valori])));
            }
            return righe;
        }

        /// <summary>Senza pool: chiusa la connessione, nessun handle resta sul file.</summary>
        public static SqliteConnection Apri(string percorso, SqliteOpenMode modo)
        {
            var connessione = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = percorso, Mode = modo, Pooling = false }.ToString());
            try
            {
                connessione.Open();
                return connessione;
            }
            catch
            {
                connessione.Dispose();
                throw;
            }
        }

        public static void Esegui(SqliteConnection connessione, SqliteTransaction transazione, string sql, params (string Nome, object Valore)[] parametri)
        {
            using var comando = connessione.CreateCommand();
            comando.Transaction = transazione;
            comando.CommandText = sql;
            foreach (var (nome, valore) in parametri) comando.Parameters.AddWithValue(nome, valore);
            comando.ExecuteNonQuery();
        }

        /// <summary>Un file troncato (sincronizzazione a metà) dichiara più pagine di quante ne contenga.</summary>
        private static void VerificaIntestazione(byte[] contenuto)
        {
            if (contenuto.Length < 100 || !contenuto.AsSpan(0, IntestazioneSqlite.Length).SequenceEqual(IntestazioneSqlite))
                throw new InvalidDataException("non è un database SQLite");

            // Il numero di pagine vale solo se scritto insieme all'ultima modifica (contatori ai byte 24 e 92 uguali).
            if (!contenuto.AsSpan(24, 4).SequenceEqual(contenuto.AsSpan(92, 4))) return;
            int pagina = BinaryPrimitives.ReadUInt16BigEndian(contenuto.AsSpan(16));
            if (pagina == 1) pagina = 65536;
            long atteso = (long)pagina * BinaryPrimitives.ReadUInt32BigEndian(contenuto.AsSpan(28));
            if (contenuto.Length < atteso) throw new InvalidDataException($"file incompleto: {contenuto.Length} byte su {atteso}");
        }

        private static List<string> Testi(SqliteConnection connessione, string sql)
        {
            using var comando = connessione.CreateCommand();
            comando.CommandText = sql;
            using var lettore = comando.ExecuteReader();
            var testi = new List<string>();
            while (lettore.Read()) testi.Add(lettore.GetString(0));
            return testi;
        }
    }
}
