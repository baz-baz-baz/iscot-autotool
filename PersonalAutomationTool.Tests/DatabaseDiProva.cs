using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Microsoft.Data.Sqlite;

namespace PersonalAutomationTool.Tests
{
    /// <summary>Crea e legge piccoli database SQLite per i test. Senza pool: nessun handle resta sui file.</summary>
    internal static class DatabaseDiProva
    {
        public static void Esegui(string percorso, params string[] istruzioni)
        {
            if (Path.GetDirectoryName(percorso) is { Length: > 0 } cartella) Directory.CreateDirectory(cartella);
            using var connessione = new SqliteConnection($"Data Source={percorso};Pooling=False");
            connessione.Open();
            foreach (string sql in istruzioni)
            {
                using var comando = connessione.CreateCommand();
                comando.CommandText = sql;
                comando.ExecuteNonQuery();
            }
        }

        /// <summary>Le righe di una SELECT, con le colonne unite da «|» (vuoto per NULL).</summary>
        public static List<string> Leggi(string percorso, string sql)
        {
            using var connessione = new SqliteConnection($"Data Source={percorso};Pooling=False");
            connessione.Open();
            using var comando = connessione.CreateCommand();
            comando.CommandText = sql;
            using var lettore = comando.ExecuteReader();
            var righe = new List<string>();
            while (lettore.Read())
                righe.Add(string.Join("|", Enumerable.Range(0, lettore.FieldCount).Select(c => Convert.ToString(lettore.GetValue(c), CultureInfo.InvariantCulture))));
            return righe;
        }

        /// <summary>
        /// Sostituisce un file come fa un client di sincronizzazione: il nuovo si prepara accanto e prende il posto del vecchio.
        /// </summary>
        public static void Sostituisci(string percorso, Action<string> crea)
        {
            string nuovo = Path.Combine(Path.GetTempPath(), $"PatTests_{Guid.NewGuid():N}.db");
            crea(nuovo);
            Directory.CreateDirectory(Path.GetDirectoryName(percorso)!);
            File.Move(nuovo, percorso, overwrite: true);
        }
    }
}
