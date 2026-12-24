using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.Data.Sqlite;
using PersonalAutomationTool.Shell.Infrastruttura;

namespace PersonalAutomationTool.Sites.ImcAvMilano.Core.Condivisi
{
    /// <summary>Una riga come testo, colonna per colonna: due righe con gli stessi valori sono uguali.</summary>
    internal readonly struct RigaDati(string[] valori) : IEquatable<RigaDati>
    {
        public string[] Valori { get; } = valori;

        public bool Equals(RigaDati altra) => Valori.AsSpan().SequenceEqual(altra.Valori);
        public override bool Equals(object? obj) => obj is RigaDati altra && Equals(altra);
        public override int GetHashCode() => Valori.Aggregate(17, HashCode.Combine);
    }

    /// <summary>
    /// Una <see cref="FonteCondivisa"/> che è una tabella SQLite. Il database condiviso non si apre mai dov'è: i byte già in
    /// memoria diventano un file di lavoro locale, aperto in sola lettura e subito eliminato. Nella copia locale si scrivono
    /// solo le righe cambiate, in una transazione: le altre tabelle dello stesso file non vengono nemmeno nominate.
    /// </summary>
    internal abstract class FonteTabella(string nome, string nomeFile, string cartellaSnapshot, string percorsoLocale)
        : FonteCondivisa(nome, nomeFile, cartellaSnapshot)
    {
        private static readonly byte[] IntestazioneSqlite = Encoding.ASCII.GetBytes("SQLite format 3\0");

        private Dictionary<string, RigaDati>? _base;

        protected abstract string Tabella { get; }

        /// <summary>Vero se la tabella condivisa può non avere righe; altrimenti vuota vuol dire che il file è sbagliato.</summary>
        protected virtual bool AmmetteVuota => false;

        /// <summary>Le colonne, senza <c>id</c>.</summary>
        protected abstract IReadOnlyList<string> Colonne { get; }

        /// <summary>L'istruzione <c>CREATE TABLE IF NOT EXISTS</c> per una copia locale che non c'è ancora.</summary>
        protected abstract string SqlCreazione { get; }

        /// <summary>Ciò che identifica una riga, leggibile anche nell'elenco delle modifiche locali.</summary>
        protected abstract string Chiave(RigaDati riga);

        /// <summary>Che cosa non va in una riga condivisa; null se è valida. Senza riportare indirizzi: finisce nel log.</summary>
        protected abstract string? Difetto(RigaDati riga);

        /// <summary>Il termine di paragone quando non c'è ancora uno snapshot; null se non ne esiste uno.</summary>
        protected virtual IReadOnlyDictionary<string, RigaDati>? BaseIniziale() => null;

        /// <summary>Dopo una scrittura riuscita nella copia locale.</summary>
        protected virtual void DopoScrittura()
        {
        }

        public override bool LocaleVuota()
        {
            if (!File.Exists(percorsoLocale)) return true;
            try
            {
                using var connessione = Apri(percorsoLocale, SqliteOpenMode.ReadWrite);
                // Uguale all'ultima versione condivisa, se anche quella è vuota: non c'è nulla da riempire.
                return Righe(connessione, null).Count == 0 && _base is not { Count: 0 };
            }
            catch (SqliteException ex)
            {
                // 1, SQLITE_ERROR: la tabella non c'è. Altro (bloccata, illeggibile): non si può dire che sia vuota.
                return ex.SqliteErrorCode == 1;
            }
        }

        /// <summary>Vuota, o con le sole righe di partenza del programma: nessuno ci ha ancora scritto.</summary>
        protected override bool LocaleRicreata()
        {
            if (LocaleVuota()) return true;
            if (BaseIniziale() is not { } iniziale) return false;
            using var connessione = Apri(percorsoLocale, SqliteOpenMode.ReadWrite);
            var locali = Valori(PerChiave(Righe(connessione, null)));
            return !FusioneATreVie.Fondi(null, locali, iniziale).DifferenzeInOrdine().Any();
        }

        protected override void Ricorda(byte[] contenuto) => _base = LeggiCondivisa(contenuto).Righe;

        public override IReadOnlyList<string> ModificheLocali()
        {
            if (_base is not { } condivise || !File.Exists(percorsoLocale)) return [];
            using var connessione = Apri(percorsoLocale, SqliteOpenMode.ReadWrite);
            var locali = Valori(PerChiave(Righe(connessione, null)));
            return FusioneATreVie.Fondi(null, locali, condivise).DifferenzeInOrdine();
        }

        protected override void Applica(byte[] contenuto, bool vinceSharePoint)
        {
            var (condivise, versioneCondivisa) = LeggiCondivisa(contenuto);

            Directory.CreateDirectory(Path.GetDirectoryName(percorsoLocale)!);
            bool cambiata;
            using (var connessione = Apri(percorsoLocale, SqliteOpenMode.ReadWriteCreate))
            {
                Esegui(connessione, null, SqlCreazione);
                using var transazione = connessione.BeginTransaction(deferred: false);
                int versioneLocale = Convert.ToInt32(Scalare(connessione, transazione, "PRAGMA user_version;"), CultureInfo.InvariantCulture);
                var locali = PerChiave(Righe(connessione, transazione));

                // Senza snapshot (primo giro con questa versione del programma) vale ancora la regola di prima: un numero di
                // versione più alto su SharePoint sostituisce tutta la tabella.
                bool vince = vinceSharePoint || (_base is null && versioneLocale < versioneCondivisa);
                var baseComune = locali.Count == 0 ? null : _base ?? BaseIniziale();
                var fusione = FusioneATreVie.Fondi(baseComune, Valori(locali), condivise, vince);

                if (vince && locali.Count > 0 && fusione.Cambia) Backup(versioneLocale);

                foreach (string chiave in fusione.DaTogliere)
                    Esegui(connessione, transazione, $"DELETE FROM {Tabella} WHERE id = $id;", ("$id", locali[chiave].Id));
                foreach (var (chiave, riga) in fusione.DaScrivere)
                {
                    var parametri = riga.Valori.Select((v, i) => ($"$v{i}", (object)v)).ToList();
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

                // Un intero letto da un file già validato: PRAGMA non accetta parametri.
                bool avanza = versioneLocale < versioneCondivisa;
                if (avanza) Esegui(connessione, transazione, $"PRAGMA user_version = {versioneCondivisa};");

                cambiata = fusione.Cambia;
                if (cambiata || avanza) transazione.Commit();
            }

            _base = condivise;
            if (cambiata) DopoScrittura();
        }

        // ------------------------------------------------------------------ copia locale

        /// <summary>Le modifiche a mano che si stanno per buttare restano in una copia accanto al database.</summary>
        private void Backup(int versione)
        {
            string copia = Path.Combine(Path.GetDirectoryName(percorsoLocale)!,
                $"{Path.GetFileNameWithoutExtension(percorsoLocale)}_backup_v{versione}_{DateTime.Now:yyyyMMddHHmmss}.db");

            // Un'altra connessione: legge ciò che c'era prima della transazione in corso, -wal compreso.
            using var origine = Apri(percorsoLocale, SqliteOpenMode.ReadOnly);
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

        // ------------------------------------------------------------------ copia condivisa

        /// <summary>Apre i byte di un database SQLite, controlla che sia integro e con lo schema atteso, e ne legge le righe.</summary>
        /// <exception cref="InvalidDataException">Non è un database, è incompleto, o una riga non è valida.</exception>
        protected (Dictionary<string, RigaDati> Righe, int Versione) LeggiCondivisa(byte[] contenuto)
        {
            VerificaIntestazione(contenuto);

            // Un database in modalità WAL non si apre in sola lettura senza i suoi file collaterali: la copia di lavoro, che è
            // solo da leggere, si dichiara in modalità classica (byte 18 e 19 dell'intestazione).
            byte[] copia = [.. contenuto];
            copia[18] = copia[19] = 1;

            string lavoro = Path.Combine(CartellaSnapshot, $"{NomeFile}.{Guid.NewGuid():N}.tmp");
            try
            {
                Directory.CreateDirectory(CartellaSnapshot);
                File.WriteAllBytes(lavoro, copia);
                using var connessione = Apri(lavoro, SqliteOpenMode.ReadOnly);

                if (Scalare(connessione, null, "PRAGMA quick_check(1);") as string is not "ok")
                    throw new InvalidDataException("il database è danneggiato");

                var presenti = NomiColonne(connessione);
                if (presenti.Count == 0) throw new InvalidDataException($"manca la tabella «{Tabella}»");
                if (Colonne.Prepend("id").FirstOrDefault(c => !presenti.Contains(c)) is { } mancante)
                    throw new InvalidDataException($"nella tabella «{Tabella}» manca la colonna «{mancante}»");

                var righe = Righe(connessione, null);
                if (righe.Count == 0 && !AmmetteVuota) throw new InvalidDataException($"la tabella «{Tabella}» è vuota");

                var condivise = new Dictionary<string, RigaDati>(StringComparer.OrdinalIgnoreCase);
                foreach (var (id, riga) in righe)
                {
                    string? difetto = Difetto(riga) ?? (condivise.TryAdd(Chiave(riga), riga) ? null : "ripete una riga già presente");
                    if (difetto is not null) throw new InvalidDataException($"tabella «{Tabella}», riga con id {id}: {difetto}");
                }

                return (condivise, Convert.ToInt32(Scalare(connessione, null, "PRAGMA user_version;"), CultureInfo.InvariantCulture));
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

        private HashSet<string> NomiColonne(SqliteConnection connessione)
        {
            using var comando = connessione.CreateCommand();
            comando.CommandText = $"SELECT name FROM pragma_table_info('{Tabella}');";
            using var lettore = comando.ExecuteReader();
            var nomi = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            while (lettore.Read()) nomi.Add(lettore.GetString(0));
            return nomi;
        }

        // ------------------------------------------------------------------ SQLite

        /// <summary>Senza pool: chiusa la connessione, nessun handle resta sul file.</summary>
        private static SqliteConnection Apri(string percorso, SqliteOpenMode modo)
        {
            var connessione = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = percorso, Mode = modo, Pooling = false, DefaultTimeout = 5,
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

        private static void Esegui(SqliteConnection connessione, SqliteTransaction? transazione, string sql, params (string Nome, object Valore)[] parametri)
        {
            using var comando = connessione.CreateCommand();
            comando.Transaction = transazione;
            comando.CommandText = sql;
            foreach (var (nome, valore) in parametri) comando.Parameters.AddWithValue(nome, valore);
            comando.ExecuteNonQuery();
        }

        private static object? Scalare(SqliteConnection connessione, SqliteTransaction? transazione, string sql)
        {
            using var comando = connessione.CreateCommand();
            comando.Transaction = transazione;
            comando.CommandText = sql;
            return comando.ExecuteScalar();
        }
    }

    internal static class EstensioniFusione
    {
        /// <summary>
        /// Di un confronto senza base: tutte le voci diverse, comprese quelle che SharePoint ha e la copia locale no (tolte a mano).
        /// </summary>
        public static IReadOnlyList<string> DifferenzeInOrdine<TValore>(this EsitoFusione<string, TValore> confronto) =>
            [.. confronto.ModificheLocali.Concat(confronto.DaScrivere.Keys).Order(StringComparer.CurrentCultureIgnoreCase)];
    }
}
