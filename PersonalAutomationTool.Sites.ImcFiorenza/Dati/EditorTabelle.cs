using System;
using System.Collections.Generic;
using System.Data;
using System.Globalization;
using System.IO;
using System.Linq;
using Microsoft.Data.Sqlite;
using PersonalAutomationTool.Sites.ImcFiorenza.Strumenti;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Dati
{
    /// <summary>
    /// Legge e modifica le tabelle del database di IMC Fiorenza per Sviluppo › Database: una tabella alla volta, in una
    /// <see cref="DataTable"/> che la griglia modifica e che <see cref="Salva"/> riscrive in una sola transazione. Una
    /// connessione per operazione: fra un'operazione e l'altra il file è libero.
    ///
    /// <para>
    /// I nomi di tabelle e colonne finiscono nel testo SQL: vengono sempre dallo schema del file (<see cref="Nomi"/>), mai da
    /// ciò che scrive l'utente. I valori passano da parametri.
    /// </para>
    /// </summary>
    internal sealed class EditorTabelle(DatabaseFiorenza database)
    {
        /// <summary>La tabella dei treni, la prima che la pagina apre.</summary>
        public const string Flotte = "flotte";

        /// <summary>La rubrica.</summary>
        public const string Rubrica = "indirizzi_email";

        /// <summary>La chiave di ogni tabella: la assegna SQLite, non si modifica.</summary>
        public const string Chiave = "id";

        private readonly DatabaseFiorenza _database = database ?? throw new ArgumentNullException(nameof(database));

        public string Percorso => _database.Percorso;

        /// <summary>
        /// Le tabelle da modificare qui, in ordine alfabetico: <c>flotte</c>, <c>indirizzi_email</c>. Gli strumenti no: hanno la loro scheda,
        /// che controlla numeri di serie e scadenze.
        /// </summary>
        public IReadOnlyList<string> Nomi()
        {
            using var connessione = _database.ApriConnessione();
            using var comando = connessione.CreateCommand();
            comando.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table' AND name NOT LIKE 'sqlite_%' ORDER BY name;";
            using var lettore = comando.ExecuteReader();
            var nomi = new List<string>();
            while (lettore.Read()) nomi.Add(lettore.GetString(0));
            nomi.Remove(ArchivioStrumenti.Tabella);
            return nomi;
        }

        /// <summary>Tutte le righe di una tabella, nell'ordine in cui sono state aggiunte.</summary>
        public DataTable Leggi(string tabella)
        {
            Controlla(tabella);
            using var connessione = _database.ApriConnessione();
            using var comando = connessione.CreateCommand();
            comando.CommandText = $"SELECT * FROM \"{tabella}\" ORDER BY {Chiave};";
            using var lettore = comando.ExecuteReader();

            // Le colonne a mano e non con DataTable.Load: quello porta con sé i vincoli del file, e una riga lasciata a metà
            // darebbe errore mentre si scrive invece che al salvataggio, dove si può spiegare.
            var dati = new DataTable(tabella) { Locale = CultureInfo.InvariantCulture };
            for (int c = 0; c < lettore.FieldCount; c++)
                dati.Columns.Add(lettore.GetName(c), lettore.GetDataTypeName(c) == "INTEGER" ? typeof(long) : typeof(string));

            var valori = new object[lettore.FieldCount];
            while (lettore.Read())
            {
                lettore.GetValues(valori);
                dati.Rows.Add(valori);
            }

            dati.AcceptChanges();
            return dati;
        }

        /// <summary>
        /// Scrive le celle modificate, tutte o nessuna, e le segna come salvate. Una cella svuotata diventa NULL: il treno non
        /// ha quel software. Le altre celle della riga non si toccano: intanto può averle aggiornate SharePoint.
        /// </summary>
        /// <returns>Quante righe ha scritto.</returns>
        /// <exception cref="InvalidDataException">Un treno che viola <see cref="RegoleTreni"/>, o una riga che non c'è più: non si è scritto nulla.</exception>
        /// <exception cref="SqliteException">
        /// Un vincolo non rispettato o il file non scrivibile: il file resta com'era e le modifiche restano in <paramref name="dati"/>.
        /// </exception>
        public int Salva(DataTable dati)
        {
            ArgumentNullException.ThrowIfNull(dati);
            var modificate = dati.Rows.Cast<DataRow>().Where(r => r.RowState == DataRowState.Modified).ToList();
            if (modificate.Count == 0) return 0;

            Controlla(dati.TableName);
            if (dati.TableName == Flotte) modificate.ForEach(riga => ControllaTreno(c => riga[c]));
            var colonne = dati.Columns.Cast<DataColumn>().Select(c => c.ColumnName).Where(c => c != Chiave).ToList();
            using var connessione = _database.ApriConnessione();
            using var transazione = connessione.BeginTransaction();
            int scritte = 0;
            foreach (var riga in modificate)
            {
                var cambiate = colonne.Where(c => !Valore(riga[c]).Equals(Valore(riga[c, DataRowVersion.Original]))).ToList();
                if (cambiate.Count == 0) continue;
                using var comando = connessione.CreateCommand();
                comando.Transaction = transazione;
                comando.CommandText =
                    $"UPDATE \"{dati.TableName}\" SET {string.Join(", ", cambiate.Select((c, i) => $"\"{c}\" = $v{i}"))} WHERE {Chiave} = $chiave RETURNING *;";
                for (int i = 0; i < cambiate.Count; i++) comando.Parameters.AddWithValue($"$v{i}", Valore(riga[cambiate[i]]));
                comando.Parameters.AddWithValue("$chiave", riga[Chiave, DataRowVersion.Original]);
                using var scritta = comando.ExecuteReader();
                if (!scritta.Read())
                    throw new InvalidDataException($"la riga «{string.Join(' ', colonne.Take(2).Select(c => riga[c, DataRowVersion.Original]))}» non c'è più, intanto è stata tolta: selezionala e premi «Elimina Riga», oppure «Ricarica Dati» per ripartire dal file.");
                // Le altre celle possono essere cambiate: vale la riga che ne viene, non quella che si vede.
                if (dati.TableName == Flotte) ControllaTreno(c => scritta[c], " (arrivato intanto: premi «Ricarica Dati» per vederlo)");
                scritte++;
            }

            transazione.Commit();
            dati.AcceptChanges();
            return scritte;
        }

        /// <summary>Aggiunge una riga da compilare e ne restituisce la chiave.</summary>
        public long Aggiungi(string tabella)
        {
            Controlla(tabella);
            return (long)Esegui(tabella switch
            {
                // Il numero cambia a ogni riga nuova: due treni con lo stesso tipo e numero non possono esistere.
                Flotte => "INSERT INTO flotte (tipo, treno) SELECT 'Nuovo', COALESCE(MAX(treno), 0) + 1 FROM flotte WHERE tipo = 'Nuovo' RETURNING id;",
                Rubrica => "INSERT INTO indirizzi_email (nome, email, categoria) VALUES ('Nuovo contatto', 'email@example.com', 'Generale') RETURNING id;",
                _ => $"INSERT INTO \"{tabella}\" DEFAULT VALUES RETURNING {Chiave};",
            })!;
        }

        /// <summary>Elimina una riga. Falso se non c'era già più.</summary>
        public bool Elimina(string tabella, long chiave)
        {
            Controlla(tabella);
            return Esegui($"DELETE FROM \"{tabella}\" WHERE {Chiave} = $chiave RETURNING {Chiave};", chiave) is not null;
        }

        private object? Esegui(string sql, long? chiave = null)
        {
            using var connessione = _database.ApriConnessione();
            using var comando = connessione.CreateCommand();
            comando.CommandText = sql;
            if (chiave is { } valore) comando.Parameters.AddWithValue("$chiave", valore);
            return comando.ExecuteScalar();
        }

        /// <summary>Solo per le righe modificate, come il salvataggio: una riga appena aggiunta e ancora da compilare non impedisce di salvare le altre.</summary>
        /// <param name="nota">Che cosa aggiungere al motivo.</param>
        private static void ControllaTreno(Func<string, object> cella, string nota = "")
        {
            string Testo(string colonna) => (Convert.ToString(cella(colonna), CultureInfo.InvariantCulture) ?? string.Empty).Trim();
            var (tipo, treno) = (Testo("tipo"), Testo("treno"));
            if (tipo.Length == 0 || treno.Length == 0) return; // lo dice già il vincolo della tabella
            if (RegoleTreni.Difetto(tipo, treno, Testo("software")) is { } difetto) throw new InvalidDataException($"riga «{tipo} {treno}», {difetto}{nota}.");
        }

        private static object Valore(object cella) => cella switch
        {
            string testo when string.IsNullOrWhiteSpace(testo) => DBNull.Value,
            string testo => testo.Trim(),
            _ => cella,
        };

        private void Controlla(string tabella)
        {
            if (!Nomi().Contains(tabella, StringComparer.Ordinal))
                throw new ArgumentException($"Il database di IMC Fiorenza non ha la tabella '{tabella}'.", nameof(tabella));
        }
    }
}
