using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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
    /// Non thread-safe: la usa solo <see cref="SincronizzazioneSharePoint"/>, un'operazione alla volta.
    /// </para>
    /// </summary>
    internal abstract class FonteTabella(string nome, string nomeFile, string cartellaSnapshot, DatabaseFiorenza database, RegistroAnomalie anomalie)
    {
        internal const string NomeCartellaSnapshot = "condivisi";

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
                DatabaseCondiviso.Esegui(connessione, transazione, $"DELETE FROM {Tabella} WHERE id = $id;", ("$id", locali[chiave].Id));
            foreach (var (chiave, riga) in fusione.DaScrivere)
            {
                // Una cella vuota è NULL, come quando la si svuota in Sviluppo › Database.
                var parametri = riga.Valori.Select((v, i) => ($"$v{i}", v.Length == 0 ? DBNull.Value : (object)v)).ToList();
                if (locali.TryGetValue(chiave, out var attuale))
                {
                    parametri.Add(("$id", attuale.Id));
                    DatabaseCondiviso.Esegui(connessione, transazione,
                        $"UPDATE {Tabella} SET {string.Join(", ", Colonne.Select((c, i) => $"{c} = $v{i}"))} WHERE id = $id;", [.. parametri]);
                }
                else
                {
                    DatabaseCondiviso.Esegui(connessione, transazione,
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
            using var arrivo = DatabaseCondiviso.Apri(copia, SqliteOpenMode.ReadWriteCreate);
            origine.BackupDatabase(arrivo);
        }

        private Dictionary<string, (long Id, RigaDati Riga)> PerChiave(List<(long Id, RigaDati Riga)> righe) =>
            FusioneATreVie.PerChiave(righe, r => Chiave(r.Riga));

        private static Dictionary<string, RigaDati> Valori(Dictionary<string, (long Id, RigaDati Riga)> righe) =>
            righe.ToDictionary(v => v.Key, v => v.Value.Riga, StringComparer.OrdinalIgnoreCase);

        private List<(long Id, RigaDati Riga)> Righe(SqliteConnection connessione, SqliteTransaction? transazione) =>
            DatabaseCondiviso.Righe(connessione, transazione, Tabella, Colonne);

        // ------------------------------------------------------------------ file condiviso

        /// <summary>Legge i byte di un database condiviso e ne controlla ogni riga.</summary>
        /// <exception cref="InvalidDataException">Non è un database, è incompleto, o una riga non è valida.</exception>
        private Dictionary<string, RigaDati> LeggiCondivisa(byte[] contenuto)
        {
            var condivise = new Dictionary<string, RigaDati>(StringComparer.OrdinalIgnoreCase);
            foreach (var (id, grezza) in DatabaseCondiviso.Leggi(contenuto, Tabella, Colonne, cartellaSnapshot))
            {
                var riga = Normalizza(grezza);
                string? difetto = Difetto(riga) ?? (condivise.TryAdd(Chiave(riga), riga) ? null : "ripete una riga già presente");
                if (difetto is not null) throw new InvalidDataException($"tabella «{Tabella}», riga con id {id}: {difetto}");
            }
            return condivise;
        }

        /// <summary>Spazi ai bordi o ripetuti: il report di Fiorenza ne è pieno, e non fanno un software diverso.</summary>
        protected virtual RigaDati Normalizza(RigaDati riga) =>
            new([.. riga.Valori.Select(v => string.Join(' ', v.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)))]);
    }
}
