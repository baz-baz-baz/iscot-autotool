using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Data.Sqlite;
using PersonalAutomationTool.Sites.ImcFiorenza.Strumenti;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Dati
{
    /// <summary>Un passo dello schema: porta il database dalla versione precedente a <see cref="Versione"/>.</summary>
    /// <param name="Versione">Il valore di <c>PRAGMA user_version</c> dopo il passo: 1, 2, 3… senza buchi.</param>
    /// <param name="Descrizione">Che cosa aggiunge, per chi legge il codice.</param>
    /// <param name="Sql">Le istruzioni, eseguite nella stessa transazione che aggiorna la versione.</param>
    internal sealed record PassoSchema(int Versione, string Descrizione, string Sql);

    /// <summary>A che versione è lo schema, quanti tipi di treno, quanti treni e quanti contatti in rubrica.</summary>
    public sealed record StatoDatabaseFiorenza(int Versione, long Flotte, long Treni, long IndirizziEmail);

    /// <summary>
    /// Il database di IMC Fiorenza (AUDIT_SITI.md §7.8): <c>sites\imc_fiorenza\database\imc_fiorenza.db</c>, soltanto suo.
    /// Tre tabelle: <c>flotte</c>, una riga per treno con il suo software, la rubrica <c>indirizzi_email</c> e gli <c>strumenti</c>. Nasce alla prima
    /// attivazione con i treni di Fiorenza già dentro (<c>Dati/flotte_iniziali.sql</c>) e la rubrica vuota; nulla viene da IMC AV
    /// Milano. Da lì in poi i dati sono dell'utente, che li modifica in Sviluppo › Database (<see cref="EditorTabelle"/>).
    ///
    /// <para>
    /// <b>Versioni.</b> La versione dello schema sta in <c>PRAGMA user_version</c>; <see cref="Schema"/> elenca i passi
    /// numerati. <see cref="Prepara"/> applica quelli che mancano, ciascuno nella stessa transazione che aggiorna la versione:
    /// se un passo fallisce, il file resta com'era. Per aggiungere una colonna quando serve si aggiunge un passo in fondo,
    /// mai si modifica uno già distribuito.
    /// </para>
    ///
    /// <para>
    /// <b>Connessioni.</b> Una per operazione, senza pool: chiusa l'ultima, nessun handle resta aperto sul file, e lasciando
    /// Fiorenza non c'è nulla da rilasciare. Ognuna ha <c>PRAGMA foreign_keys = ON</c>. Thread-safe: <see cref="Prepara"/> è serializzato, il resto lo serializza SQLite.
    /// </para>
    /// </summary>
    public sealed class DatabaseFiorenza
    {
        /// <summary>La sottocartella del sito con il database.</summary>
        public const string NomeCartella = "database";

        /// <summary>Il nome del file.</summary>
        public const string NomeFile = "imc_fiorenza.db";

        /// <summary>I passi dello schema, in ordine. Il primo è lo schema iniziale del §7.8.</summary>
        internal static IReadOnlyList<PassoSchema> Schema { get; } =
        [
            new PassoSchema(1, "Schema iniziale: flotte, treni e rubrica di IMC Fiorenza",
                """
                CREATE TABLE flotte (
                    id          INTEGER PRIMARY KEY AUTOINCREMENT,
                    nome        TEXT NOT NULL UNIQUE,
                    descrizione TEXT
                );
                CREATE TABLE treni (
                    id        INTEGER PRIMARY KEY AUTOINCREMENT,
                    flotta_id INTEGER NOT NULL REFERENCES flotte(id),
                    numero    TEXT NOT NULL,
                    note      TEXT,
                    UNIQUE (flotta_id, numero)
                );
                CREATE TABLE indirizzi_email (
                    id        INTEGER PRIMARY KEY AUTOINCREMENT,
                    nome      TEXT,
                    email     TEXT,
                    categoria TEXT
                );
                """),
            new PassoSchema(2, "Software dei treni: la versione corrente di ogni famiglia, il perché della scelta e gli import del report",
                """
                CREATE TABLE importazioni (
                    id            INTEGER PRIMARY KEY AUTOINCREMENT,
                    eseguita_il   TEXT NOT NULL,       -- ora locale, yyyy-MM-ddTHH:mm:ss
                    nome_file     TEXT NOT NULL,       -- solo il nome, mai il percorso
                    impronta      TEXT NOT NULL,       -- SHA-256 del file
                    righe_lette   INTEGER NOT NULL,
                    treni         INTEGER NOT NULL
                );
                CREATE TABLE righe_escluse (
                    id              INTEGER PRIMARY KEY AUTOINCREMENT,
                    importazione_id INTEGER NOT NULL REFERENCES importazioni(id) ON DELETE CASCADE,
                    riga            INTEGER NOT NULL,
                    flotta          TEXT NOT NULL,
                    treno           TEXT NOT NULL,
                    valore          TEXT NOT NULL,
                    motivo          TEXT NOT NULL
                );
                -- Una riga per treno e famiglia. Una famiglia che il treno non ha è una riga che manca, mai un valore inventato.
                CREATE TABLE software_treno (
                    id                  INTEGER PRIMARY KEY AUTOINCREMENT,
                    treno_id            INTEGER NOT NULL REFERENCES treni(id) ON DELETE CASCADE,
                    famiglia            TEXT NOT NULL,
                    versione_report     TEXT NOT NULL,  -- scelta dall'import
                    valore_originale    TEXT NOT NULL,  -- la cella del report, com'era scritta
                    riga_report         INTEGER NOT NULL,
                    data_report         TEXT,           -- yyyy-MM-dd
                    descrizione         TEXT NOT NULL,  -- perché quella versione
                    motivo_verifica     TEXT,           -- perché l'import ha un dubbio
                    versione_verificata TEXT,           -- decisa dall'utente: vince sull'import e gli import dopo non la toccano
                    verificata_il       TEXT,
                    avviso_verifica     TEXT,           -- il report, dopo la verifica, indica una versione più recente
                    importazione_id     INTEGER NOT NULL REFERENCES importazioni(id),
                    versione            TEXT GENERATED ALWAYS AS (COALESCE(versione_verificata, versione_report)) VIRTUAL,
                    da_verificare       INTEGER GENERATED ALWAYS AS
                        (CASE WHEN versione_verificata IS NULL THEN motivo_verifica IS NOT NULL ELSE avviso_verifica IS NOT NULL END) VIRTUAL,
                    UNIQUE (treno_id, famiglia),
                    CHECK ((versione_verificata IS NULL) = (verificata_il IS NULL))
                );
                """),
            new PassoSchema(3, "La flotta in una tabella sola, una riga per treno; via le tabelle dell'import",
                """
                CREATE TEMP TABLE precedenti AS
                    SELECT f.nome AS tipo, CAST(t.numero AS INTEGER) AS treno,
                           MAX(CASE WHEN s.famiglia = 'ELO' THEN s.versione END) AS elo,
                           MAX(CASE WHEN s.famiglia = 'STB REGIONAL' THEN s.versione END) AS stb,
                           t.note AS note
                    FROM treni t JOIN flotte f ON f.id = t.flotta_id LEFT JOIN software_treno s ON s.treno_id = t.id
                    GROUP BY t.id;
                DROP TABLE software_treno;
                DROP TABLE righe_escluse;
                DROP TABLE importazioni;
                DROP TABLE treni;
                DROP TABLE flotte;

                CREATE TABLE flotte (
                    id                    INTEGER PRIMARY KEY AUTOINCREMENT,
                    tipo                  TEXT NOT NULL,     -- ETR421, ETR521-S1, ETR521
                    treno                 INTEGER NOT NULL,
                    software_elo          TEXT,
                    software_stb_regional TEXT,
                    note                  TEXT,
                    UNIQUE (tipo, treno)
                );
                INSERT INTO flotte (tipo, treno, software_elo, software_stb_regional, note)
                    SELECT tipo, treno, elo, stb, note FROM precedenti;
                DROP TABLE precedenti;
                """),
            new PassoSchema(4, "Il software in una colonna sola, scritto com'è nel report interventi; i treni di Fiorenza già compilati",
                """
                -- Un database che ha già i treni li tiene, con il software scritto per esteso; le note che aveva messo il
                -- programma si tolgono, quelle dell'utente restano.
                CREATE TEMP TABLE precedenti AS
                    SELECT id, tipo, treno,
                           CASE WHEN software_elo = '02.02' THEN 'ELO_ERTMS_BL3_02.02.B06 CR2'
                                WHEN software_elo GLOB '[0-9]*' THEN 'ELO ' || software_elo
                                WHEN software_elo IS NULL AND software_stb_regional GLOB '[0-9]*' THEN 'STB ' || software_stb_regional
                                ELSE COALESCE(software_elo, software_stb_regional) END AS software,
                           CASE WHEN note LIKE 'DA VERIFICARE:%' OR note LIKE 'Nel report «%' THEN NULL ELSE note END AS note
                    FROM flotte;
                DROP TABLE flotte;

                CREATE TABLE flotte (
                    id       INTEGER PRIMARY KEY AUTOINCREMENT,
                    tipo     TEXT NOT NULL,     -- ETR421, ETR521-S1, ETR521
                    treno    INTEGER NOT NULL,
                    software TEXT,              -- com'è nella colonna SW del report: «ELO 00.00.0009»
                    note     TEXT,
                    UNIQUE (tipo, treno)
                );
                INSERT INTO flotte (id, tipo, treno, software, note)
                    SELECT id, tipo, treno, software, note FROM precedenti ORDER BY id;

                """ + DatiIniziali() + """

                DROP TABLE precedenti;
                """),
            new PassoSchema(5, "Gli strumenti di misura del cantiere, con la scadenza della taratura", ArchivioStrumenti.Ddl),
        ];

        /// <summary>I treni di Fiorenza con il loro software: <c>Dati/flotte_iniziali.sql</c>, incorporato nell'assembly.</summary>
        private static string DatiIniziali()
        {
            const string Risorsa = "ImcFiorenza.flotte_iniziali.sql";
            using var contenuto = typeof(DatabaseFiorenza).Assembly.GetManifestResourceStream(Risorsa)
                ?? throw new InvalidOperationException($"Nell'assembly di IMC Fiorenza manca la risorsa {Risorsa}.");
            using var lettore = new StreamReader(contenuto);
            return lettore.ReadToEnd();
        }

        /// <summary>
        /// I treni con cui nasce un database nuovo: lo schema applicato in memoria, senza toccare il disco. Chi confronta il
        /// database con la copia condivisa riconosce così le righe che nessuno ha ancora modificato.
        /// </summary>
        internal static IReadOnlyList<(string Tipo, long Treno, string Software)> TreniIniziali()
        {
            using var connessione = new SqliteConnection("Data Source=:memory:;Pooling=False");
            connessione.Open();
            using var transazione = connessione.BeginTransaction();
            foreach (var passo in Schema) Esegui(connessione, transazione, passo.Sql);

            using var comando = connessione.CreateCommand();
            comando.Transaction = transazione;
            comando.CommandText = "SELECT tipo, treno, COALESCE(software, '') FROM flotte ORDER BY id;";
            using var lettore = comando.ExecuteReader();
            var treni = new List<(string, long, string)>();
            while (lettore.Read()) treni.Add((lettore.GetString(0), lettore.GetInt64(1), lettore.GetString(2)));
            return treni;
        }

        /// <summary>La versione a cui <see cref="Prepara"/> porta lo schema.</summary>
        public static int VersioneCorrente => Schema[^1].Versione;

        private readonly object _preparazione = new();

        /// <param name="cartellaSito">La cartella di IMC Fiorenza, percorso assoluto (<c>ISiteHost.CartellaSito</c>).</param>
        public DatabaseFiorenza(string cartellaSito)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(cartellaSito);
            if (!Path.IsPathFullyQualified(cartellaSito))
                throw new ArgumentException($"La cartella del sito deve essere un percorso assoluto: '{cartellaSito}'.", nameof(cartellaSito));

            Cartella = Path.Combine(cartellaSito, NomeCartella);
            Percorso = Path.Combine(Cartella, NomeFile);
        }

        /// <summary>La cartella del database.</summary>
        public string Cartella { get; }

        /// <summary>Il file del database.</summary>
        public string Percorso { get; }

        /// <summary>
        /// Crea cartella e file se mancano e porta lo schema a <see cref="VersioneCorrente"/>. Rifatto su un database già
        /// pronto non cambia nulla.
        /// </summary>
        /// <returns>La versione che il file aveva prima (0 se è appena nato).</returns>
        /// <exception cref="InvalidOperationException">
        /// Il file è a una versione più recente di questa applicazione: non viene toccato.
        /// </exception>
        /// <exception cref="SqliteException">Il file non è un database SQLite, o non si può scrivere.</exception>
        /// <exception cref="IOException">La cartella non si può creare.</exception>
        /// <exception cref="UnauthorizedAccessException">La cartella non si può creare.</exception>
        public int Prepara() => Prepara(Schema);

        /// <summary><see cref="Prepara()"/> con i passi indicati: i test provano così un aggiornamento e un passo che fallisce.</summary>
        internal int Prepara(IReadOnlyList<PassoSchema> schema)
        {
            ArgumentNullException.ThrowIfNull(schema);
            VerificaSequenza(schema);
            int ultima = schema.Count == 0 ? 0 : schema[^1].Versione;

            lock (_preparazione)
            {
                Directory.CreateDirectory(Cartella);
                using var connessione = Apri(SqliteOpenMode.ReadWriteCreate);

                // BEGIN IMMEDIATE: la versione si rilegge con il blocco in scrittura già preso, così due preparazioni
                // contemporanee (anche da due processi) non applicano due volte lo stesso passo.
                using var transazione = connessione.BeginTransaction(deferred: false);
                int versione = LeggiVersione(connessione, transazione);
                if (versione > ultima)
                {
                    throw new InvalidOperationException(
                        $"Il database di IMC Fiorenza è alla versione {versione}, più recente di questa applicazione (che arriva alla " +
                        $"{ultima}): aggiorna Personal Automation Tool. Il file non è stato modificato.");
                }

                foreach (var passo in schema)
                {
                    if (passo.Versione <= versione) continue;
                    Esegui(connessione, transazione, passo.Sql);
                    // Un intero scelto qui, non un dato: PRAGMA non accetta parametri.
                    Esegui(connessione, transazione, $"PRAGMA user_version = {passo.Versione};");
                }

                transazione.Commit();
                return versione;
            }
        }

        /// <summary>
        /// Una connessione aperta, in lettura e scrittura, con le chiavi esterne attive. Il database deve essere già stato
        /// preparato. Chi la riceve la chiude.
        /// </summary>
        public SqliteConnection ApriConnessione() => Apri(SqliteOpenMode.ReadWrite);

        /// <summary>Versione dello schema, treni e contatti, in sola lettura. Il database deve essere già stato preparato.</summary>
        public StatoDatabaseFiorenza LeggiStato()
        {
            using var connessione = Apri(SqliteOpenMode.ReadOnly);
            return new StatoDatabaseFiorenza(
                LeggiVersione(connessione, null),
                Conta(connessione, "SELECT COUNT(DISTINCT tipo) FROM flotte;"),
                Conta(connessione, "SELECT COUNT(*) FROM flotte;"),
                Conta(connessione, "SELECT COUNT(*) FROM indirizzi_email;"));
        }

        /// <summary>Tutti i treni, per tipo e numero, in sola lettura. Il database deve essere già stato preparato.</summary>
        public IReadOnlyList<TrenoFiorenza> LeggiTreni()
        {
            using var connessione = Apri(SqliteOpenMode.ReadOnly);
            using var comando = connessione.CreateCommand();
            comando.CommandText = "SELECT TRIM(tipo), treno, TRIM(COALESCE(software, '')) FROM flotte WHERE TRIM(tipo) <> '' ORDER BY 1, 2;";
            using var lettore = comando.ExecuteReader();
            var treni = new List<TrenoFiorenza>();
            while (lettore.Read()) treni.Add(new TrenoFiorenza(lettore.GetString(0), lettore.GetInt64(1), lettore.GetString(2)));
            return treni;
        }

        private SqliteConnection Apri(SqliteOpenMode modo)
        {
            var connessione = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = Percorso,
                Mode = modo,
                Pooling = false,
                ForeignKeys = true,
            }.ToString());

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

        private static int LeggiVersione(SqliteConnection connessione, SqliteTransaction? transazione)
        {
            using var comando = connessione.CreateCommand();
            comando.Transaction = transazione;
            comando.CommandText = "PRAGMA user_version;";
            return Convert.ToInt32(comando.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
        }

        private static void Esegui(SqliteConnection connessione, SqliteTransaction transazione, string sql)
        {
            using var comando = connessione.CreateCommand();
            comando.Transaction = transazione;
            comando.CommandText = sql;
            comando.ExecuteNonQuery();
        }

        private static long Conta(SqliteConnection connessione, string sql)
        {
            using var comando = connessione.CreateCommand();
            comando.CommandText = sql;
            return Convert.ToInt64(comando.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
        }

        /// <summary>I passi vanno da 1 in su, uno alla volta: una versione saltata o ripetuta è un errore di chi scrive il codice.</summary>
        private static void VerificaSequenza(IReadOnlyList<PassoSchema> schema)
        {
            for (int i = 0; i < schema.Count; i++)
            {
                if (schema[i].Versione != i + 1)
                    throw new ArgumentException($"Il passo {i + 1} dello schema ha versione {schema[i].Versione}: le versioni vanno da 1 in su, senza buchi.", nameof(schema));
            }
        }
    }
}
