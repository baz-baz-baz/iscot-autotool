using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.Data.Sqlite;
using PersonalAutomationTool.Shell.Infrastruttura;
using PersonalAutomationTool.Sites.ImcFiorenza.Dati;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Condivisi
{
    /// <summary>Una riga come testo, colonna per colonna (vuoto per NULL): due righe con gli stessi valori sono uguali.</summary>
    internal readonly struct RigaDati(string[] valori) : IEquatable<RigaDati>
    {
        public string[] Valori { get; } = valori;

        public bool Equals(RigaDati altra) => Valori.AsSpan().SequenceEqual(altra.Valori);
        public override bool Equals(object? obj) => obj is RigaDati altra && Equals(altra);
        public override int GetHashCode() => Valori.Aggregate(17, HashCode.Combine);
    }

    /// <summary>
    /// Un file della cartella condivisa e la tabella del database di Fiorenza che alimenta. Lo valida per intero, lo fonde
    /// nella tabella senza perdere le righe modificate a mano, e ne tiene uno <b>snapshot</b>: gli ultimi byte validi
    /// ricevuti, in <c>sites\imc_fiorenza\condivisi\</c>. Lo snapshot è il termine di paragone che distingue «SharePoint è
    /// cambiato» da «qualcuno ha modificato qui», e la copia da cui ripartire se il database va ricreato.
    ///
    /// <para>
    /// Il file condiviso non si apre mai dov'è: i byte già in memoria diventano un file di lavoro locale, aperto in sola
    /// lettura e subito eliminato. Non thread-safe: la usa solo <see cref="SincronizzazioneSharePoint"/>, un'operazione alla volta.
    /// </para>
    /// </summary>
    internal abstract class FonteTabella(string nome, string nomeFile, string cartellaSnapshot, DatabaseFiorenza database, RegistroAnomalie anomalie)
    {
        internal const string NomeCartellaSnapshot = "condivisi";

        private static readonly byte[] IntestazioneSqlite = Encoding.ASCII.GetBytes("SQLite format 3\0");

        private Dictionary<string, RigaDati>? _base;

        /// <summary>Per il log e per i messaggi, es. <c>Treni</c>.</summary>
        public string Nome { get; } = nome;

        /// <summary>Il file nella cartella condivisa.</summary>
        public string NomeFile { get; } = nomeFile;

        /// <summary>L'impronta dell'ultimo contenuto applicato; null se non se n'è ancora applicato nessuno.</summary>
        public string? Impronta { get; private set; }

        /// <summary>L'ultima volta che SharePoint è stato letto, anche in un avvio precedente; null se mai.</summary>
        public DateTime? UltimaLettura { get; private set; }

        public StatoFonte Stato { get; set; } = StatoFonte.Iniziale;

        public LettoreFileSincronizzato Lettore { get; init; } = new();

        public abstract string Tabella { get; }

        /// <summary>
        /// Vero se nella cartella condivisa il file può non esserci ancora: non è un guasto, e quando qualcuno lo metterà lo dirà il watcher.
        /// </summary>
        public virtual bool PuoMancare => false;

        /// <summary>Le colonne, senza <c>id</c>.</summary>
        protected abstract IReadOnlyList<string> Colonne { get; }

        /// <summary>Ciò che identifica una riga, leggibile anche nell'elenco delle modifiche locali.</summary>
        protected abstract string Chiave(RigaDati riga);

        /// <summary>Che cosa non va in una riga condivisa; null se è valida. Senza riportare indirizzi: finisce nel log.</summary>
        protected abstract string? Difetto(RigaDati riga);

        /// <summary>Le righe valide ma da far vedere a qualcuno, ognuna con il perché. Non fermano nulla.</summary>
        protected virtual IReadOnlyList<string> Strane(IEnumerable<RigaDati> righe) => [];

        /// <summary>Le righe con cui nasce il database: ancora uguali a quelle, non le ha toccate nessuno. Null se nasce vuoto.</summary>
        protected virtual IEnumerable<RigaDati>? RigheIniziali() => null;

        private string PercorsoSnapshot => Path.Combine(cartellaSnapshot, NomeFile);

        // ------------------------------------------------------------------ operazioni

        /// <summary>Nessuna riga nel database del cantiere: si riempie anche se SharePoint non è cambiato.</summary>
        public bool LocaleVuota()
        {
            using var connessione = database.ApriConnessione();
            return Righe(connessione, null).Count == 0;
        }

        /// <summary>
        /// All'attivazione: l'ultima versione ricevuta da SharePoint, se c'è. Torna nel database se questo è stato ricreato, così
        /// anche senza rete si riparte dagli ultimi dati buoni. Uno snapshot rovinato si ignora.
        /// </summary>
        /// <returns>Vero se ha scritto nel database.</returns>
        public bool CaricaSnapshot()
        {
            try
            {
                if (!File.Exists(PercorsoSnapshot)) return false;
                byte[] contenuto = File.ReadAllBytes(PercorsoSnapshot);
                bool scritto = false;
                if (LocaleRicreata()) scritto = Applica(contenuto, vinceSharePoint: false);
                else _base = LeggiCondivisa(contenuto);
                Impronta = ContenutoLetto.CalcolaImpronta(contenuto);
                UltimaLettura = File.GetLastWriteTime(PercorsoSnapshot);
                return scritto;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or SqliteException)
            {
                anomalie.RegistraAnomalia($"Dati condivisi · {Nome}: snapshot locale illeggibile, si riparte da SharePoint", ex);
                return false;
            }
        }

        /// <summary>
        /// Valida una versione letta da SharePoint, la fonde nel database e ne aggiorna lo snapshot. O riesce per intero o il
        /// database resta com'era.
        /// </summary>
        /// <returns>Vero se nel database è cambiato qualcosa.</returns>
        /// <exception cref="InvalidDataException">Il contenuto non è valido: il messaggio dice che cosa non va.</exception>
        /// <exception cref="SqliteException">Il database del cantiere non si è potuto scrivere.</exception>
        public bool Accetta(ContenutoLetto contenuto, bool vinceSharePoint)
        {
            bool cambiato = Applica(contenuto.Byte, vinceSharePoint);
            Impronta = contenuto.Impronta;

            try
            {
                ScritturaAtomica.Scrivi(PercorsoSnapshot, contenuto.Byte);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // I dati ci sono già: senza snapshot nuovo, al prossimo avvio il confronto riparte da quello di prima.
                anomalie.RegistraAnomalia($"Dati condivisi · {Nome}: snapshot locale non scritto", ex);
            }
            return cambiato;
        }

        /// <summary>SharePoint è stato appena letto: lo ricorda la data dello snapshot, che vale anche al prossimo avvio.</summary>
        public void SegnaLettura()
        {
            UltimaLettura = DateTime.Now;
            try
            {
                if (File.Exists(PercorsoSnapshot)) File.SetLastWriteTime(PercorsoSnapshot, UltimaLettura.Value);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                anomalie.RegistraAnomalia($"Dati condivisi · {Nome}: ora della lettura non ricordata", ex);
            }
        }

        /// <summary>Le righe in uso su questo PC valide ma strane (<see cref="Strane"/>).</summary>
        public IReadOnlyList<string> DaControllare()
        {
            using var connessione = database.ApriConnessione();
            return Strane(Righe(connessione, null).Select(r => r.Riga));
        }

        /// <summary>Le righe che differiscono dall'ultima versione di SharePoint; vuoto se non se ne conosce ancora una.</summary>
        public IReadOnlyList<string> ModificheLocali()
        {
            if (_base is not { } condivise) return [];
            using var connessione = database.ApriConnessione();
            return Differenze(Valori(PerChiave(Righe(connessione, null))), condivise);
        }

        /// <summary>Vuota, o con le sole righe di partenza: nessuno ci ha ancora scritto.</summary>
        private bool LocaleRicreata()
        {
            using var connessione = database.ApriConnessione();
            var locali = Valori(PerChiave(Righe(connessione, null)));
            return locali.Count == 0 || (BaseIniziale() is { } iniziale && Differenze(locali, iniziale).Count == 0);
        }

        private Dictionary<string, RigaDati>? BaseIniziale() =>
            RigheIniziali() is { } righe ? FusioneATreVie.PerChiave(righe, Chiave) : null;

        private static List<string> Differenze(Dictionary<string, RigaDati> locali, Dictionary<string, RigaDati> altre)
        {
            var confronto = FusioneATreVie.Fondi(null, locali, altre);
            return [.. confronto.ModificheLocali.Concat(confronto.DaScrivere.Keys).Order(StringComparer.CurrentCultureIgnoreCase)];
        }

        private bool Applica(byte[] contenuto, bool vinceSharePoint)
        {
            var condivise = LeggiCondivisa(contenuto);

            using var connessione = database.ApriConnessione();
            using var transazione = connessione.BeginTransaction(deferred: false);
            var locali = PerChiave(Righe(connessione, transazione));
            var baseComune = locali.Count == 0 ? null : _base ?? BaseIniziale();
            var fusione = FusioneATreVie.Fondi(baseComune, Valori(locali), condivise, vinceSharePoint);

            if (vinceSharePoint && locali.Count > 0 && fusione.Cambia) Backup();

            foreach (string chiave in fusione.DaTogliere)
                Esegui(connessione, transazione, $"DELETE FROM {Tabella} WHERE id = $id;", ("$id", locali[chiave].Id));
            foreach (var (chiave, riga) in fusione.DaScrivere)
            {
                // Una cella vuota è NULL, come quando la si svuota in Sviluppo › Database.
                var parametri = riga.Valori.Select((v, i) => ($"$v{i}", v.Length == 0 ? DBNull.Value : (object)v)).ToList();
                if (locali.TryGetValue(chiave, out var attuale))
                {
                    parametri.Add(("$id", attuale.Id));
                    Esegui(connessione, transazione,
                        $"UPDATE {Tabella} SET {string.Join(", ", Colonne.Select((c, i) => $"{c} = $v{i}"))} WHERE id = $id;", [.. parametri]);
                }
                else
                {
                    Esegui(connessione, transazione,
                        $"INSERT INTO {Tabella} ({string.Join(", ", Colonne)}) VALUES ({string.Join(", ", Colonne.Select((_, i) => $"$v{i}"))});",
                        [.. parametri]);
                }
            }

            if (fusione.Cambia) transazione.Commit();
            _base = condivise;
            return fusione.Cambia;
        }

        // ------------------------------------------------------------------ database del cantiere

        /// <summary>Le modifiche a mano che si stanno per buttare restano in una copia accanto al database.</summary>
        private void Backup()
        {
            string copia = Path.Combine(database.Cartella,
                $"{Path.GetFileNameWithoutExtension(DatabaseFiorenza.NomeFile)}_backup_{DateTime.Now:yyyyMMddHHmmss}.db");
            using var origine = database.ApriConnessione();
            using var arrivo = Apri(copia, SqliteOpenMode.ReadWriteCreate);
            origine.BackupDatabase(arrivo);
        }

        private Dictionary<string, (long Id, RigaDati Riga)> PerChiave(List<(long Id, RigaDati Riga)> righe) =>
            FusioneATreVie.PerChiave(righe, r => Chiave(r.Riga));

        private static Dictionary<string, RigaDati> Valori(Dictionary<string, (long Id, RigaDati Riga)> righe) =>
            righe.ToDictionary(v => v.Key, v => v.Value.Riga, StringComparer.OrdinalIgnoreCase);

        private List<(long Id, RigaDati Riga)> Righe(SqliteConnection connessione, SqliteTransaction? transazione)
        {
            using var comando = connessione.CreateCommand();
            comando.Transaction = transazione;
            comando.CommandText = $"SELECT id, {string.Join(", ", Colonne)} FROM {Tabella} ORDER BY id;";
            using var lettore = comando.ExecuteReader();
            var righe = new List<(long, RigaDati)>();
            while (lettore.Read())
            {
                // I tipi di SQLite sono dinamici: la stessa colonna può avere numeri e testi.
                var valori = Enumerable.Range(1, Colonne.Count)
                    .Select(c => lettore.IsDBNull(c) ? string.Empty : Convert.ToString(lettore.GetValue(c), CultureInfo.InvariantCulture) ?? string.Empty);
                righe.Add((lettore.GetInt64(0), new RigaDati([.. valori])));
            }
            return righe;
        }

        // ------------------------------------------------------------------ file condiviso

        /// <summary>Apre i byte di un database SQLite, controlla che sia integro e con lo schema atteso, e ne legge le righe.</summary>
        /// <exception cref="InvalidDataException">Non è un database, è incompleto, o una riga non è valida.</exception>
        private Dictionary<string, RigaDati> LeggiCondivisa(byte[] contenuto)
        {
            VerificaIntestazione(contenuto);

            // Un database in modalità WAL non si apre in sola lettura senza i suoi file collaterali: la copia di lavoro, che è
            // solo da leggere, si dichiara in modalità classica (byte 18 e 19 dell'intestazione).
            byte[] copia = [.. contenuto];
            copia[18] = copia[19] = 1;

            string lavoro = Path.Combine(cartellaSnapshot, $"{NomeFile}.{Guid.NewGuid():N}.tmp");
            try
            {
                Directory.CreateDirectory(cartellaSnapshot);
                File.WriteAllBytes(lavoro, copia);
                using var connessione = Apri(lavoro, SqliteOpenMode.ReadOnly);

                if (!Testi(connessione, "PRAGMA quick_check(1);").SequenceEqual(["ok"])) throw new InvalidDataException("il database è danneggiato");

                var presenti = Testi(connessione, $"SELECT name FROM pragma_table_info('{Tabella}');");
                if (presenti.Count == 0) throw new InvalidDataException($"manca la tabella «{Tabella}»");
                if (Colonne.Prepend("id").FirstOrDefault(c => !presenti.Contains(c, StringComparer.OrdinalIgnoreCase)) is { } mancante)
                    throw new InvalidDataException($"nella tabella «{Tabella}» manca la colonna «{mancante}»");

                var righe = Righe(connessione, null);
                if (righe.Count == 0) throw new InvalidDataException($"la tabella «{Tabella}» è vuota");

                var condivise = new Dictionary<string, RigaDati>(StringComparer.OrdinalIgnoreCase);
                foreach (var (id, grezza) in righe)
                {
                    var riga = Normalizza(grezza);
                    string? difetto = Difetto(riga) ?? (condivise.TryAdd(Chiave(riga), riga) ? null : "ripete una riga già presente");
                    if (difetto is not null) throw new InvalidDataException($"tabella «{Tabella}», riga con id {id}: {difetto}");
                }
                return condivise;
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

        /// <summary>Spazi ai bordi o ripetuti: il report di Fiorenza ne è pieno, e non fanno un software diverso.</summary>
        protected virtual RigaDati Normalizza(RigaDati riga) =>
            new([.. riga.Valori.Select(v => string.Join(' ', v.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)))]);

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

        // ------------------------------------------------------------------ SQLite

        /// <summary>Senza pool: chiusa la connessione, nessun handle resta sul file.</summary>
        private static SqliteConnection Apri(string percorso, SqliteOpenMode modo)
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

        private static List<string> Testi(SqliteConnection connessione, string sql)
        {
            using var comando = connessione.CreateCommand();
            comando.CommandText = sql;
            using var lettore = comando.ExecuteReader();
            var testi = new List<string>();
            while (lettore.Read()) testi.Add(lettore.GetString(0));
            return testi;
        }

        private static void Esegui(SqliteConnection connessione, SqliteTransaction transazione, string sql, params (string Nome, object Valore)[] parametri)
        {
            using var comando = connessione.CreateCommand();
            comando.Transaction = transazione;
            comando.CommandText = sql;
            foreach (var (nome, valore) in parametri) comando.Parameters.AddWithValue(nome, valore);
            comando.ExecuteNonQuery();
        }
    }
}
