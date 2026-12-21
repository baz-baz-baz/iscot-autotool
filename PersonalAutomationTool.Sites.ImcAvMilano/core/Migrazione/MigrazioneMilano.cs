using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using Microsoft.Data.Sqlite;
using PersonalAutomationTool.Shell.Infrastruttura;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.Percorsi;

namespace PersonalAutomationTool.Sites.ImcAvMilano.Core.Migrazione
{
    /// <summary>Che cosa è successo a un file durante la migrazione.</summary>
    public enum StatoFileMigrato
    {
        /// <summary>Copiato nella cartella del sito e verificato (SHA-256, o integrità e righe per un database).</summary>
        Copiato,
        /// <summary>Esisteva già nella cartella del sito: lasciato com'è (mai sovrascritto), è il più recente.</summary>
        GiaPresente,
        /// <summary>Non esisteva in nessuna origine: niente da copiare (es. rete mai configurata).</summary>
        AssenteInOrigine,
        /// <summary>Copia non riuscita: per questa sessione resta in uso l'originale, si ritenta al prossimo avvio.</summary>
        NonRiuscito,
    }

    /// <param name="Relativo">Il percorso nella cartella del sito, es. <c>destinatari.json</c> o <c>database\emails.db</c>.</param>
    /// <param name="Origine">Il file copiato, o che sarebbe stato copiato; nullo se non esisteva da nessuna parte.</param>
    /// <param name="Verifica">Come si è verificata la copia: l'impronta SHA-256, o integrità e righe del database.</param>
    public sealed record FileMigrato(string Relativo, StatoFileMigrato Stato, string? Origine = null, string? Verifica = null, string? Errore = null);

    /// <param name="GiaEseguita">La migrazione era già completa da un avvio precedente: non è stato toccato nulla.</param>
    /// <param name="Completa">Ogni file è nella cartella del sito (o non esisteva).</param>
    /// <param name="OriginaliDaArchiviare">
    /// Gli originali nella vecchia radice la cui copia nel sito è al suo posto: si possono spostare in archivio. Vuoto se la
    /// migrazione non è completa o era già stata eseguita.
    /// </param>
    public sealed record EsitoMigrazioneMilano(bool GiaEseguita, bool Completa, IReadOnlyList<FileMigrato> File, IReadOnlyList<string> OriginaliDaArchiviare)
    {
        /// <summary>
        /// I file non copiati che per questa sessione restano in uso dove sono: percorso relativo al sito → originale
        /// (<see cref="PercorsiMilano.FileRimastiInRadice"/>).
        /// </summary>
        public IReadOnlyDictionary<string, string> RimastiInRadice =>
            File.Where(f => f.Stato == StatoFileMigrato.NonRiuscito && f.Origine is not null)
                .ToDictionary(f => f.Relativo, f => f.Origine!, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Porta lo stato di sempre di IMC AV Milano nella cartella del sito (AUDIT_SITI.md §7.7): configurazioni, registri,
    /// profilo e database, dalla radice di <c>%LOCALAPPDATA%\iscot-autotool</c> (e, se ci sono ancora, dalle cartelle delle
    /// versioni più vecchie) a <c>sites\imc_av_milano\</c>.
    ///
    /// <list type="bullet">
    /// <item><b>Copia verificata.</b> Su un temporaneo nella cartella di arrivo, poi una rinomina: un'interruzione non lascia
    /// mai un file a metà con il nome definitivo. Un file si confronta con l'originale per impronta SHA-256. Un database si
    /// copia con l'API di backup di SQLite, che include le pagine ancora nel <c>-wal</c>. Sulla copia: <c>integrity_check</c>
    /// e lo stesso numero di righe in ogni tabella.</item>
    /// <item><b>Mai sovrascrivere.</b> Un file già presente nel sito è il più recente e resta com'è.</item>
    /// <item><b>Nessuna cancellazione.</b> Questa classe non tocca gli originali: li elenca in
    /// <see cref="EsitoMigrazioneMilano.OriginaliDaArchiviare"/>, e chi la chiama li sposta in archivio solo se anche il
    /// resto della migrazione dei siti è riuscito.</item>
    /// <item><b>Una volta sola.</b> Il marcatore <see cref="NomeMarcatore"/> con <see cref="Versione"/> si scrive solo a
    /// migrazione completa; da lì ogni avvio costa un solo controllo. Se un file non si copia, per questa sessione resta in
    /// uso l'originale (<see cref="PercorsiMilano.FileRimastiInRadice"/>) e al prossimo avvio si riprova.</item>
    /// </list>
    ///
    /// <para>
    /// Il seed di <c>train_software.db</c> non è qui: lo scrive il sito quando si attiva e non trova un database
    /// (<c>DatabaseSeedSyncService.PreparaDatabase</c>), dopo la migrazione, così non prende mai il posto del database vero.
    /// </para>
    /// </summary>
    public static class MigrazioneMilano
    {
        /// <summary>Marcatore di migrazione completa, nella cartella del sito.</summary>
        public const string NomeMarcatore = ".migrazione.json";

        /// <summary>
        /// Versione della migrazione registrata nel marcatore. 1: solo le configurazioni (prima separazione dei cantieri).
        /// 2: anche profilo e database. Un marcatore più vecchio fa ripartire la migrazione, che salta ciò che c'è già.
        /// </summary>
        internal const int Versione = 2;

        /// <summary>Dove stavano i database prima dei siti, rispetto alla radice della cartella dati.</summary>
        internal const string CartellaDatabaseStorica = @"modules\database";

        /// <summary>
        /// Dove stavano i file di lavoro (copie del Report Interventi) prima dei siti. Non si copiano: sono avanzi di
        /// salvataggi interrotti, e finiscono in archivio con gli altri originali, recuperabili a mano.
        /// </summary>
        internal const string CartellaTempStorica = "temp";

        /// <summary>Configurazioni, registri (con quelli ruotati) e profilo del tecnico: nomi semplici, alla radice.</summary>
        internal static readonly string[] FileDiMilano =
        [
            "log_dump_path.json",
            "destinatari.json",
            "shortcuts.json",
            "hitachi_paths.json",
            "verifiche_paths.json",
            "paths_config.json",
            "network_config.dat",
            "network_upload.log",
            "network_upload.log.1",
            "realtime_outlook.json",
            "realtime_outlook.log",
            "realtime_outlook.old.log",
            "profilo_utente.json",
        ];

        /// <summary>I database di Milano (AUDIT_SITI.md §3.3). Solo il percorso cambia: nessuna riga e nessuna colonna.</summary>
        internal static readonly string[] DatabaseDiMilano = ["train_software.db", "emails.db"];

        private const int Tentativi = 3;

        /// <summary>
        /// Esegue la migrazione dalla radice <paramref name="radiceDati"/> alla cartella del sito. Cerca gli originali anche
        /// nelle cartelle delle versioni precedenti alla 2.0.1 (dati in <c>%APPDATA%\PersonalAutomationTool</c> o accanto
        /// all'eseguibile). Non lancia per problemi di file: li riporta nell'esito. All'avvio, prima di attivare un sito.
        /// </summary>
        public static EsitoMigrazioneMilano Esegui(string radiceDati)
        {
            var origini = new List<string> { radiceDati };
            foreach (string vecchia in new[] { CartellaDati.Legacy, AppContext.BaseDirectory })
            {
                // Una cartella relativa (cartella speciale di Windows non risolvibile) verrebbe cercata nella cartella
                // corrente, dove non c'è nulla da migrare.
                if (Path.IsPathFullyQualified(vecchia)) origini.Add(vecchia);
            }
            var esito = Esegui(radiceDati, PercorsiMilano.Cartella, origini, attesaTraTentativi: TimeSpan.FromMilliseconds(200));
            PercorsiMilano.ImpostaRimastiInRadice(esito.RimastiInRadice);
            return esito;
        }

        /// <param name="origini">
        /// Le cartelle in cui cercare ogni originale, in ordine: la prima è la radice dei dati, l'unica i cui file finiscono
        /// fra quelli da archiviare. Le altre (versioni vecchie) non vengono mai toccate.
        /// </param>
        /// <remarks>Non tocca lo stato di <see cref="PercorsiMilano"/>: lo fa l'overload pubblico, con l'esito.</remarks>
        internal static EsitoMigrazioneMilano Esegui(string radiceDati, string cartellaSito, IReadOnlyList<string> origini, TimeSpan attesaTraTentativi)
        {
            ArgumentNullException.ThrowIfNull(origini);
            if (origini.Count == 0 || !string.Equals(origini[0], radiceDati, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("La prima origine dev'essere la radice dei dati.", nameof(origini));

            string marcatore = Path.Combine(cartellaSito, NomeMarcatore);
            if (LeggiVersioneMarcatore(marcatore) >= Versione)
            {
                // Gli originali ancora alla radice si possono archiviare anche ora: se un avvio precedente non ha potuto
                // (un altro passo della migrazione dei siti non era riuscito), ci si riprova a ogni avvio.
                return new EsitoMigrazioneMilano(GiaEseguita: true, Completa: true, [], OriginaliConCopiaNelSito(radiceDati, cartellaSito));
            }

            var esiti = new List<FileMigrato>();
            try
            {
                Directory.CreateDirectory(cartellaSito);

                foreach (string nome in FileDiMilano)
                    esiti.Add(MigraFile(Trova(origini, nome), Path.Combine(cartellaSito, nome), nome, attesaTraTentativi));

                string cartellaDatabase = Path.Combine(cartellaSito, PercorsiMilano.NomeCartellaDatabase);
                foreach (string nome in DatabaseDiMilano)
                {
                    string relativo = Path.Combine(PercorsiMilano.NomeCartellaDatabase, nome);
                    esiti.Add(MigraDatabase(Trova(origini, Path.Combine(CartellaDatabaseStorica, nome)), Path.Combine(cartellaDatabase, nome), relativo));
                }

                // I backup storici dei database (*_backup_v0_….db, creati dagli aggiornamenti di schema) e i loro file di
                // contorno: byte per byte, con impronta. Solo dalla radice, dove li ha sempre scritti l'applicazione.
                foreach (string altro in AltriFileDeiDatabase(radiceDati))
                {
                    string nome = Path.GetFileName(altro);
                    esiti.Add(MigraFile(altro, Path.Combine(cartellaDatabase, nome), Path.Combine(PercorsiMilano.NomeCartellaDatabase, nome), attesaTraTentativi));
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // La cartella del sito non si crea, o la radice non si legge: tutto resta dov'è per questa sessione.
                CrashReporter.RegistraAnomalia("Migrazione di IMC AV Milano interrotta: i file non ancora copiati restano dove sono", ex);
                esiti.AddRange(NonCopiati(origini, cartellaSito, esiti, ex.Message));
            }

            bool completa = esiti.All(e => e.Stato != StatoFileMigrato.NonRiuscito);
            if (!completa)
            {
                string elenco = string.Join("; ", esiti.Where(e => e.Stato == StatoFileMigrato.NonRiuscito).Select(e => $"{e.Relativo}: {e.Errore}"));
                CrashReporter.RegistraAnomalia($"Migrazione di IMC AV Milano incompleta: i file restano in uso dove sono e si ritenta al prossimo avvio — {elenco}");
                return new EsitoMigrazioneMilano(GiaEseguita: false, Completa: false, esiti, []);
            }

            try
            {
                ScriviMarcatore(marcatore, esiti);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // I file sono tutti al loro posto: senza marcatore, al prossimo avvio risultano "già presenti" e il marcatore
                // si riprova. Gli originali però restano dove sono finché non c'è.
                CrashReporter.RegistraAnomalia("Migrazione di IMC AV Milano: marcatore non scritto, si riprova al prossimo avvio", ex);
                return new EsitoMigrazioneMilano(GiaEseguita: false, Completa: true, esiti, []);
            }

            return new EsitoMigrazioneMilano(GiaEseguita: false, Completa: true, esiti, OriginaliConCopiaNelSito(radiceDati, cartellaSito));
        }

        internal static string Impronta(string percorso)
        {
            using var flusso = new FileStream(percorso, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            return Convert.ToHexString(SHA256.HashData(flusso));
        }

        // ── File ─────────────────────────────────────────────────────────────────

        /// <summary>
        /// Dopo un errore che ha fermato la migrazione a metà: ogni file non ancora esaminato che esiste in un'origine resta
        /// in uso lì per questa sessione. Senza, il sito aprirebbe file vuoti, o un database seed al posto di quello vero.
        /// </summary>
        private static IEnumerable<FileMigrato> NonCopiati(IReadOnlyList<string> origini, string cartellaSito, IReadOnlyList<FileMigrato> esaminati, string errore)
        {
            var visti = new HashSet<string>(esaminati.Select(e => e.Relativo), StringComparer.OrdinalIgnoreCase);
            var attesi = FileDiMilano.Select(n => (Relativo: n, Storico: n))
                .Concat(DatabaseDiMilano.Select(n => (Relativo: Path.Combine(PercorsiMilano.NomeCartellaDatabase, n), Storico: Path.Combine(CartellaDatabaseStorica, n))));

            var nonCopiati = new List<FileMigrato>();
            foreach (var (relativo, storico) in attesi)
            {
                if (visti.Contains(relativo) || File.Exists(Path.Combine(cartellaSito, relativo))) continue;
                if (Trova(origini, storico) is { } origine)
                    nonCopiati.Add(new FileMigrato(relativo, StatoFileMigrato.NonRiuscito, origine, Errore: errore));
            }

            // Senza nemmeno un file da lasciare in uso, l'esito resta comunque incompleto: si riprova al prossimo avvio.
            if (nonCopiati.Count == 0)
                nonCopiati.Add(new FileMigrato(NomeMarcatore, StatoFileMigrato.NonRiuscito, Errore: errore));
            return nonCopiati;
        }

        private static string? Trova(IReadOnlyList<string> origini, string relativo)
        {
            foreach (string cartella in origini)
            {
                string candidato = Path.Combine(cartella, relativo);
                if (File.Exists(candidato)) return candidato;
            }
            return null;
        }

        private static FileMigrato MigraFile(string? origine, string arrivo, string relativo, TimeSpan attesaTraTentativi)
        {
            if (File.Exists(arrivo)) return new FileMigrato(relativo, StatoFileMigrato.GiaPresente, origine);
            if (origine is null) return new FileMigrato(relativo, StatoFileMigrato.AssenteInOrigine);

            string? ultimoErrore = null;
            for (int tentativo = 1; tentativo <= Tentativi; tentativo++)
            {
                if (File.Exists(arrivo)) return new FileMigrato(relativo, StatoFileMigrato.GiaPresente, origine);
                if (!File.Exists(origine)) return new FileMigrato(relativo, StatoFileMigrato.AssenteInOrigine);

                string temporaneo = Temporaneo(arrivo);
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(arrivo)!);
                    File.Copy(origine, temporaneo);

                    string improntaOrigine = Impronta(origine);
                    string improntaCopia = Impronta(temporaneo);
                    if (!string.Equals(improntaOrigine, improntaCopia, StringComparison.Ordinal))
                    {
                        ultimoErrore = "la copia non corrisponde all'originale (impronta SHA-256 diversa)";
                    }
                    else
                    {
                        // overwrite: false — se nel frattempo il file definitivo è comparso, vince quello.
                        File.Move(temporaneo, arrivo, overwrite: false);
                        return new FileMigrato(relativo, StatoFileMigrato.Copiato, origine, $"SHA-256 {improntaOrigine}");
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    ultimoErrore = ex.Message;
                }
                finally
                {
                    EliminaSenzaErrori(temporaneo);
                }

                Attendi(tentativo, attesaTraTentativi);
            }

            return File.Exists(arrivo)
                ? new FileMigrato(relativo, StatoFileMigrato.GiaPresente, origine)
                : new FileMigrato(relativo, StatoFileMigrato.NonRiuscito, origine, Errore: ultimoErrore);
        }

        // ── Database ─────────────────────────────────────────────────────────────

        private static FileMigrato MigraDatabase(string? origine, string arrivo, string relativo)
        {
            if (File.Exists(arrivo)) return new FileMigrato(relativo, StatoFileMigrato.GiaPresente, origine);
            if (origine is null) return new FileMigrato(relativo, StatoFileMigrato.AssenteInOrigine);

            string temporaneo = Temporaneo(arrivo);
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(arrivo)!);

                // Pooling=False: alla chiusura il file si rilascia davvero, e la rinomina che segue non trova handle aperti.
                // L'originale si apre in sola lettura: la migrazione non ne modifica il contenuto, nemmeno con un checkpoint
                // del -wal (che l'API di backup legge comunque).
                using (var sorgente = new SqliteConnection(Connessione(origine, SqliteOpenMode.ReadOnly)))
                using (var copia = new SqliteConnection(Connessione(temporaneo, SqliteOpenMode.ReadWriteCreate)))
                {
                    sorgente.Open();
                    copia.Open();
                    sorgente.BackupDatabase(copia);
                }

                string verifica = VerificaCopia(origine, temporaneo);
                File.Move(temporaneo, arrivo, overwrite: false);
                return new FileMigrato(relativo, StatoFileMigrato.Copiato, origine, verifica);
            }
            catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                return File.Exists(arrivo)
                    ? new FileMigrato(relativo, StatoFileMigrato.GiaPresente, origine)
                    : new FileMigrato(relativo, StatoFileMigrato.NonRiuscito, origine, Errore: ex.Message);
            }
            finally
            {
                EliminaSenzaErrori(temporaneo);
                foreach (string suffisso in SuffissiDiContorno) EliminaSenzaErrori(temporaneo + suffisso);
            }
        }

        /// <summary>
        /// <c>integrity_check</c> sulla copia, e per ogni tabella dell'originale lo stesso numero di righe nella copia.
        /// Lancia <see cref="InvalidOperationException"/> alla prima differenza; altrimenti descrive la verifica.
        /// </summary>
        private static string VerificaCopia(string origine, string copia)
        {
            using var originale = new SqliteConnection(Connessione(origine, SqliteOpenMode.ReadOnly));
            // La copia (un temporaneo nostro) in lettura e scrittura: train_software.db è in modalità WAL, e solo una
            // connessione che può scrivere, chiudendosi, rimuove i -wal/-shm che l'apertura crea accanto al file.
            using var copiato = new SqliteConnection(Connessione(copia, SqliteOpenMode.ReadWrite));
            originale.Open();
            copiato.Open();

            string integrita = Scalare(copiato, "PRAGMA integrity_check;");
            if (!string.Equals(integrita, "ok", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException($"la copia non supera integrity_check ({integrita})");

            IReadOnlyList<string> tabelle = Tabelle(originale);
            IReadOnlyList<string> tabelleCopia = Tabelle(copiato);
            if (!tabelle.SequenceEqual(tabelleCopia, StringComparer.Ordinal))
                throw new InvalidOperationException("la copia non ha le stesse tabelle dell'originale");

            long righe = 0;
            foreach (string tabella in tabelle)
            {
                long nell = Conta(originale, tabella);
                long nellaCopia = Conta(copiato, tabella);
                if (nell != nellaCopia)
                    throw new InvalidOperationException($"la tabella '{tabella}' ha {nell} righe nell'originale e {nellaCopia} nella copia");
                righe += nell;
            }

            return string.Create(CultureInfo.InvariantCulture, $"integrity_check ok, {tabelle.Count} tabelle, {righe} righe");
        }

        private static string Connessione(string percorso, SqliteOpenMode modo) =>
            new SqliteConnectionStringBuilder { DataSource = percorso, Mode = modo, Pooling = false }.ToString();

        private static string Scalare(SqliteConnection connessione, string sql)
        {
            using var comando = connessione.CreateCommand();
            comando.CommandText = sql;
            return Convert.ToString(comando.ExecuteScalar(), CultureInfo.InvariantCulture) ?? string.Empty;
        }

        private static IReadOnlyList<string> Tabelle(SqliteConnection connessione)
        {
            using var comando = connessione.CreateCommand();
            comando.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table' AND name NOT LIKE 'sqlite_%' ORDER BY name;";
            var tabelle = new List<string>();
            using var lettore = comando.ExecuteReader();
            while (lettore.Read()) tabelle.Add(lettore.GetString(0));
            return tabelle;
        }

        private static long Conta(SqliteConnection connessione, string tabella)
        {
            using var comando = connessione.CreateCommand();
            // Il nome viene da sqlite_master dello stesso file, fra doppi apici con quelli interni raddoppiati.
            comando.CommandText = $"SELECT COUNT(*) FROM \"{tabella.Replace("\"", "\"\"", StringComparison.Ordinal)}\";";
            return Convert.ToInt64(comando.ExecuteScalar(), CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// I file nella cartella storica dei database oltre ai database stessi e ai loro <c>-wal</c>/<c>-shm</c>/<c>-journal</c>
        /// (che l'API di backup ha già incluso): i backup storici e i loro file di contorno.
        /// </summary>
        private static IEnumerable<string> AltriFileDeiDatabase(string radiceDati)
        {
            string cartella = Path.Combine(radiceDati, CartellaDatabaseStorica);
            if (!Directory.Exists(cartella)) return [];

            var esclusi = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string db in DatabaseDiMilano)
            {
                esclusi.Add(db);
                foreach (string suffisso in SuffissiDiContorno) esclusi.Add(db + suffisso);
            }

            return Directory.EnumerateFiles(cartella)
                .Where(f => !esclusi.Contains(Path.GetFileName(f)) && !Path.GetFileName(f).Contains(".migrazione-", StringComparison.OrdinalIgnoreCase))
                .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        private static readonly string[] SuffissiDiContorno = ["-wal", "-shm", "-journal"];

        /// <summary>
        /// Gli originali nella radice dei dati che hanno la loro copia nella cartella del sito, con i file di contorno dei
        /// database (<c>-wal</c>, <c>-shm</c>, <c>-journal</c>), più gli avanzi in <see cref="CartellaTempStorica"/>. Letti dal disco, non dall'esito: valgono anche per una
        /// migrazione conclusa in un avvio precedente. Mai le origini delle versioni vecchie, che non si toccano.
        /// </summary>
        private static IReadOnlyList<string> OriginaliConCopiaNelSito(string radiceDati, string cartellaSito)
        {
            var coppie = FileDiMilano.Select(n => (Originale: Path.Combine(radiceDati, n), Copia: Path.Combine(cartellaSito, n)))
                .Concat(DatabaseDiMilano.Select(n => (
                    Originale: Path.Combine(radiceDati, CartellaDatabaseStorica, n),
                    Copia: Path.Combine(cartellaSito, PercorsiMilano.NomeCartellaDatabase, n))));

            var originali = new List<string>();
            try
            {
                foreach (var (originale, copia) in coppie)
                {
                    if (!File.Exists(originale) || !File.Exists(copia)) continue;
                    originali.Add(originale);
                    if (DatabaseDiMilano.Contains(Path.GetFileName(originale), StringComparer.OrdinalIgnoreCase))
                    {
                        foreach (string suffisso in SuffissiDiContorno)
                        {
                            if (File.Exists(originale + suffisso)) originali.Add(originale + suffisso);
                        }
                    }
                }

                foreach (string altro in AltriFileDeiDatabase(radiceDati))
                {
                    if (File.Exists(Path.Combine(cartellaSito, PercorsiMilano.NomeCartellaDatabase, Path.GetFileName(altro))))
                        originali.Add(altro);
                }

                string tempStorica = Path.Combine(radiceDati, CartellaTempStorica);
                if (Directory.Exists(tempStorica))
                    originali.AddRange(Directory.EnumerateFiles(tempStorica, "*", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.OrdinalIgnoreCase));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Senza elenco completo non si archivia nulla: gli originali restano dove sono, si riprova al prossimo avvio.
                CrashReporter.RegistraAnomalia("Migrazione di IMC AV Milano: originali da archiviare non elencati", ex);
                return [];
            }
            return originali;
        }

        // ── Marcatore e utilità ─────────────────────────────────────────────────

        private static int LeggiVersioneMarcatore(string percorso)
        {
            try
            {
                if (!File.Exists(percorso)) return 0;
                using var documento = JsonDocument.Parse(File.ReadAllText(percorso));
                return documento.RootElement.TryGetProperty("Versione", out var versione) && versione.TryGetInt32(out int numero) ? numero : 0;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                // Illeggibile: la migrazione riparte, salta ciò che c'è già e riscrive il marcatore.
                return 0;
            }
        }

        private static void ScriviMarcatore(string percorso, IReadOnlyList<FileMigrato> esiti)
        {
            var contenuto = new
            {
                Versione,
                Completata = DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture),
                File = esiti.Select(e => new { e.Relativo, Stato = e.Stato.ToString(), e.Verifica }),
            };

            string temporaneo = percorso + ".tmp";
            File.WriteAllText(temporaneo, JsonSerializer.Serialize(contenuto, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temporaneo, percorso, overwrite: true);
        }

        private static string Temporaneo(string arrivo) => $"{arrivo}.migrazione-{Guid.NewGuid():N}.tmp";

        private static void Attendi(int tentativo, TimeSpan attesaTraTentativi)
        {
            if (tentativo < Tentativi && attesaTraTentativi > TimeSpan.Zero)
                Thread.Sleep(attesaTraTentativi * tentativo);
        }

        private static void EliminaSenzaErrori(string percorso)
        {
            try
            {
                if (File.Exists(percorso)) File.Delete(percorso);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                System.Diagnostics.Debug.WriteLine($"Temporaneo della migrazione non eliminato '{percorso}': {ex.Message}");
            }
        }
    }
}
