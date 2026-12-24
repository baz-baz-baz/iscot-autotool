using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Microsoft.Data.Sqlite;
using PersonalAutomationTool.Shell.Infrastruttura;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.Condivisi;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.Percorsi;

namespace PersonalAutomationTool.Sites.ImcAvMilano.Modules.Strumentazioni
{
    /// <summary>
    /// Gli strumenti di IMC AV Milano: la tabella <c>strumenti</c> di <c>strumenti_milano.db</c>, che
    /// <see cref="SincronizzazioneSharePoint"/> tiene uguale al file con lo stesso nome nella cartella condivisa. Nasce vuota: gli strumenti li
    /// scrive chi gestisce Milano. Una connessione per operazione. Thread-safe.
    /// </summary>
    internal sealed class ArchivioStrumenti(string percorso)
    {
        public const string Tabella = "strumenti";

        /// <summary>Le colonne, senza <c>id</c>: le stesse nella copia locale e nel file condiviso.</summary>
        public static IReadOnlyList<string> Colonne { get; } = ["nome", "serial_number", "data_scadenza", "note"];

        /// <summary>L'indice è una rete di sicurezza: il doppione si riconosce già prima di scrivere, con <see cref="Strumento.ChiaveDi"/>.</summary>
        internal const string SqlCreazione =
            """
            CREATE TABLE IF NOT EXISTS strumenti (
                id            INTEGER PRIMARY KEY AUTOINCREMENT,
                nome          TEXT NOT NULL,
                serial_number TEXT NOT NULL,
                data_scadenza TEXT,              -- ultimo giorno di validità della taratura, yyyy-MM-dd
                note          TEXT
            );
            CREATE UNIQUE INDEX IF NOT EXISTS strumenti_seriale ON strumenti (UPPER(REPLACE(REPLACE(serial_number, ' ', ''), '-', '')));
            """;

        /// <summary>Quello di Milano, nella cartella dei suoi database.</summary>
        public static ArchivioStrumenti DiMilano() => new(PercorsiMilano.DatabaseFile(CartellaCondivisa.NomeStrumenti));

        /// <summary>Tutti, per nome e numero di serie.</summary>
        public IReadOnlyList<Strumento> Leggi()
        {
            if (!File.Exists(percorso)) return []; // leggere non crea il file
            using var connessione = Apri();
            return Leggi(connessione, null);
        }

        /// <summary>Aggiunge uno strumento (Id 0) o ne cambia uno.</summary>
        /// <returns>Lo strumento com'è adesso nel database.</returns>
        /// <exception cref="InvalidDataException">Un dato manca o il numero di serie è già di un altro strumento: il messaggio è per l'utente.</exception>
        public Strumento Salva(Strumento strumento) => Salva([strumento])[0];

        /// <summary>Come <see cref="Salva(Strumento)"/>, per più strumenti: tutti o nessuno.</summary>
        public IReadOnlyList<Strumento> Salva(IReadOnlyList<Strumento> strumenti)
        {
            using var connessione = Apri();
            using var transazione = connessione.BeginTransaction(deferred: false);
            var presenti = Leggi(connessione, transazione).ToDictionary(s => s.Id);
            var salvati = new List<Strumento>();
            foreach (var grezzo in strumenti)
            {
                var s = grezzo with { Nome = Pulisci(grezzo.Nome), Seriale = Pulisci(grezzo.Seriale), Note = Pulisci(grezzo.Note) };
                if (s.Nome.Length == 0) throw new InvalidDataException("Scrivi il nome dello strumento");
                if (s.Chiave.Length == 0) throw new InvalidDataException("Scrivi il numero di serie");
                if (presenti.Values.FirstOrDefault(p => p.Id != s.Id && p.Chiave == s.Chiave) is { } doppio)
                    throw new InvalidDataException($"Il numero di serie {s.Seriale} c'è già: è «{doppio.Nome}» ({doppio.Seriale})");
                s = s with { Id = Scrivi(connessione, transazione, s) };
                presenti[s.Id] = s;
                salvati.Add(s);
            }
            transazione.Commit();
            return salvati;
        }

        /// <returns>Falso se non c'era già più.</returns>
        public bool Elimina(long id)
        {
            using var connessione = Apri();
            using var comando = connessione.CreateCommand();
            comando.CommandText = $"DELETE FROM {Tabella} WHERE id = $id;";
            comando.Parameters.AddWithValue("$id", id);
            return comando.ExecuteNonQuery() > 0;
        }

        /// <summary>
        /// Il file da mettere nella cartella condivisa: un database con la sola tabella degli strumenti. Si scrive per intero o per niente;
        /// il programma non lo mette mai da sé su SharePoint.
        /// </summary>
        public void Esporta(string destinazione) => ScritturaAtomica.Scrivi(destinazione, CreaFile(Leggi()));

        internal static byte[] CreaFile(IReadOnlyList<Strumento> strumenti)
        {
            string lavoro = Path.Combine(Path.GetTempPath(), $"strumenti_{Guid.NewGuid():N}.tmp");
            try
            {
                using (var connessione = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = lavoro, Pooling = false }.ToString()))
                {
                    connessione.Open();
                    using var transazione = connessione.BeginTransaction();
                    using (var comando = connessione.CreateCommand())
                    {
                        comando.Transaction = transazione;
                        comando.CommandText = SqlCreazione;
                        comando.ExecuteNonQuery();
                    }
                    foreach (var s in strumenti) Scrivi(connessione, transazione, s with { Id = 0 });
                    transazione.Commit();
                }
                return File.ReadAllBytes(lavoro);
            }
            finally
            {
                File.Delete(lavoro);
            }
        }

        /// <summary>Senza pool: chiusa la connessione, nessun handle resta sul file. La tabella si crea se manca.</summary>
        private SqliteConnection Apri()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(percorso)!);
            var connessione = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = percorso, Pooling = false, DefaultTimeout = 5 }.ToString());
            try
            {
                connessione.Open();
                using var comando = connessione.CreateCommand();
                comando.CommandText = SqlCreazione;
                comando.ExecuteNonQuery();
                return connessione;
            }
            catch
            {
                connessione.Dispose();
                throw;
            }
        }

        private static List<Strumento> Leggi(SqliteConnection connessione, SqliteTransaction? transazione)
        {
            using var comando = connessione.CreateCommand();
            comando.Transaction = transazione;
            comando.CommandText = $"SELECT id, {string.Join(", ", Colonne)} FROM {Tabella} ORDER BY nome COLLATE NOCASE, serial_number COLLATE NOCASE;";
            using var lettore = comando.ExecuteReader();
            string Testo(int c) => lettore.IsDBNull(c) ? string.Empty : Convert.ToString(lettore.GetValue(c), CultureInfo.InvariantCulture)!;
            var strumenti = new List<Strumento>();
            while (lettore.Read()) strumenti.Add(new Strumento(lettore.GetInt64(0), Testo(1), Testo(2), Strumento.LeggiData(Testo(3)), Testo(4)));
            return strumenti;
        }

        private static long Scrivi(SqliteConnection connessione, SqliteTransaction transazione, Strumento s)
        {
            using var comando = connessione.CreateCommand();
            comando.Transaction = transazione;
            comando.CommandText = s.Id == 0
                ? $"INSERT INTO {Tabella} ({string.Join(", ", Colonne)}) VALUES ($nome, $seriale, $scadenza, $note) RETURNING id;"
                : $"UPDATE {Tabella} SET nome = $nome, serial_number = $seriale, data_scadenza = $scadenza, note = $note WHERE id = $id RETURNING id;";
            comando.Parameters.AddWithValue("$nome", s.Nome);
            comando.Parameters.AddWithValue("$seriale", s.Seriale);
            comando.Parameters.AddWithValue("$scadenza", s.Scadenza is { } scadenza ? scadenza.ToString(Strumento.FormatoArchivio, CultureInfo.InvariantCulture) : DBNull.Value);
            comando.Parameters.AddWithValue("$note", s.Note.Length == 0 ? DBNull.Value : s.Note);
            comando.Parameters.AddWithValue("$id", s.Id);
            return comando.ExecuteScalar() as long? ?? throw new InvalidDataException($"«{s.Nome}» ({s.Seriale}) non c'è più: qualcuno l'ha eliminato intanto");
        }

        private static string Pulisci(string? testo) => string.Join(' ', (testo ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }
}
