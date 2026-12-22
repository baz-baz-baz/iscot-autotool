using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using PersonalAutomationTool.Shell.Infrastruttura;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.Condivisi;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.Percorsi;
using PersonalAutomationTool.Sites.ImcAvMilano.Modules.Verifiche;
using PersonalAutomationTool.Sites.ImcAvMilano.Core;

namespace PersonalAutomationTool.Sites.ImcAvMilano.Modules.Database
{
    public enum EsitoSincronizzazioneSeed
    {
        NonNecessaria,
        Eseguita,
        Fallita
    }

    /// <summary>Esito della sincronizzazione forzata di un singolo file <c>.db</c>.</summary>
    public sealed record RisultatoSincronizzazioneSeed(
        string DbFile,
        EsitoSincronizzazioneSeed Esito,
        int VersioneLocale,
        int VersioneSeed,
        IReadOnlyDictionary<string, int> RigheSincronizzate,
        string? Errore = null);

    /// <summary>
    /// Allineamento forzato della tabella anagrafica "master" <c>flotte</c> al seed incorporato nella release corrente,
    /// all'avvio dell'applicazione, <b>finché i treni non sono mai arrivati da SharePoint</b>: da lì in poi la fonte è quella
    /// (<see cref="SincronizzazioneSharePoint"/>), e il seed non la sovrascrive più.
    ///
    /// <para>
    /// <b>Il difetto che questa classe corregge.</b> <see cref="EstraiSeedMancanti"/> scrive
    /// un database seed solo se il file **non esiste ancora** nella cartella dati — la regola giusta
    /// per non perdere lo storico locale (<c>renamer_log</c>, <c>renamer_queue</c>), ma sbagliata per
    /// le tabelle anagrafiche: un tecnico che aggiorna l'app tramite l'Auto-Updater continua a
    /// lavorare sul <c>train_software.db</c> già presente sul suo PC, senza mai ricevere le righe di
    /// <c>flotte</c> né i <c>indirizzi_email</c> aggiornati sulla macchina di sviluppo — esattamente
    /// il comportamento verificato su questa stessa macchina prima del fix: la cartella dati aveva
    /// <c>flotte</c> ferma a 228 righe mentre il seed incorporato nel repository ne conta già 278.
    /// </para>
    ///
    /// <para>
    /// <b>Il meccanismo di versione.</b> Ogni file <c>.db</c> porta la propria versione in
    /// <c>PRAGMA user_version</c> (nativo di SQLite, nessuna tabella aggiuntiva da mantenere). Un
    /// database mai versionato risulta a 0: è il caso di ogni installazione precedente a questo fix,
    /// quindi la prima sincronizzazione scatta automaticamente al primo avvio dopo l'aggiornamento. Il
    /// seed incorporato (<see cref="SeedIncorporati"/>) è la sola fonte confrontata:
    /// non un file "loose" nella cartella di installazione: in single-file quella cartella è l'estrazione
    /// temporanea del bundle (§ "Profilo di distribuzione" nel <c>.csproj</c>).
    /// </para>
    ///
    /// <para>
    /// <b>Cosa viene toccato, cosa no.</b> Solo le tabelle elencate in
    /// <see cref="TabelleMasterPerFile"/> vengono svuotate e reinserite dal seed, dentro una singola
    /// transazione per file (atomiche: o tutte le righe della tabella arrivano dal seed, o nessuna
    /// modifica resta). Le altre tabelle dello stesso file — <c>renamer_log</c>, <c>renamer_queue</c>,
    /// <c>renamer_config</c> — non vengono mai referenziate da questa classe, quindi restano intatte
    /// indipendentemente da quante volte la sincronizzazione viene eseguita.
    /// </para>
    /// </summary>
    public static class DatabaseSeedSyncService
    {
        /// <summary>
        /// Tabelle "anagrafica master" da forzare per ciascun file .db gestito da
        /// <see cref="SeedIncorporati"/>. Chiave = nome file.
        /// </summary>
        private static readonly IReadOnlyDictionary<string, string[]> TabelleMasterPerFile =
            new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
            {
                ["train_software.db"] = ["flotte"],
            };

        private static readonly IReadOnlyDictionary<string, int> RigheVuote = new Dictionary<string, int>();

        /// <summary>
        /// I database seed incorporati nell'assembly di Milano: nome del file nella cartella dei database del sito e nome
        /// logico della risorsa (il <c>LogicalName</c> nel <c>.csproj</c>, da tenere allineato).
        /// <para>
        /// Non <c>emails.db</c>: la rubrica contiene indirizzi reali e arriva dalla cartella SharePoint condivisa
        /// (<see cref="FonteRubrica"/>, §6.1-sexagies-quinquies), mai dall'eseguibile pubblico.
        /// </para>
        /// </summary>
        internal static readonly IReadOnlyList<(string NomeFile, string Risorsa)> SeedIncorporati =
        [
            ("train_software.db", RisorsaTreni),
        ];

        /// <summary>Il seed dei treni; per <see cref="FonteTreni"/> è anche il primo termine di paragone con SharePoint.</summary>
        internal const string RisorsaTreni = "Seed.train_software.db";

        /// <summary>
        /// All'attivazione di IMC AV Milano, prima che qualunque modulo (FlotteCache, DatabaseView, rubrica) apra un
        /// database: scrive i seed che mancano (<see cref="EstraiSeedMancanti"/>) e allinea le tabelle master al seed di
        /// questa release. Dopo la migrazione dei siti, che ha già portato i database veri nella cartella del sito: un seed
        /// non prende mai il posto di un database esistente, nemmeno di uno rimasto in uso alla vecchia radice.
        /// </summary>
        public static IReadOnlyList<RisultatoSincronizzazioneSeed> PreparaDatabase()
        {
            Assembly assembly = typeof(DatabaseSeedSyncService).Assembly;
            var seed = SeedIncorporati.Select(s => (Percorso: PercorsiMilano.DatabaseFile(s.NomeFile), s.Risorsa)).ToList();
            EstraiSeedMancanti(assembly, seed);

            var risultati = new List<RisultatoSincronizzazioneSeed>();
            foreach (var (percorso, risorsa) in seed)
            {
                if (!TabelleMasterPerFile.TryGetValue(Path.GetFileName(percorso), out string[]? tabelle)) continue;

                // Già ricevuto da SharePoint: il seed di una release nuova non lo riporta indietro.
                if (File.Exists(Path.Combine(PercorsiMilano.Cartella, FonteCondivisa.NomeCartellaSnapshot, Path.GetFileName(percorso)))) continue;
                risultati.Add(SincronizzaDaRisorsaIncorporata(percorso, assembly, risorsa, tabelle));
            }

            return risultati;
        }

        /// <summary>
        /// Scrive i database seed incorporati in <paramref name="assembly"/> che non esistono ancora al loro percorso, e
        /// restituisce quanti ne ha scritti. Un file esistente non viene mai toccato: contiene anche dati del tecnico
        /// (<c>renamer_log</c>, modifiche da DatabaseView), e le tabelle master le aggiorna la sincronizzazione.
        ///
        /// <para>
        /// La scrittura passa da un file temporaneo rinominato solo a copia completata: un'attivazione interrotta a metà non
        /// può lasciare un <c>.db</c> troncato, che al giro successivo risulterebbe "già presente" e non verrebbe più
        /// ripristinato. Un errore lascia il database mancante, e la sua prima apertura lo segnala.
        /// </para>
        /// </summary>
        internal static int EstraiSeedMancanti(Assembly assembly, IEnumerable<(string Percorso, string Risorsa)> seed)
        {
            ArgumentNullException.ThrowIfNull(assembly);
            ArgumentNullException.ThrowIfNull(seed);

            int estratti = 0;
            foreach (var (arrivo, risorsa) in seed)
            {
                string temporaneo = arrivo + ".seed-tmp";
                try
                {
                    if (File.Exists(arrivo)) continue;

                    using Stream? contenuto = assembly.GetManifestResourceStream(risorsa);
                    if (contenuto == null) continue;

                    Directory.CreateDirectory(Path.GetDirectoryName(arrivo)!);
                    using (var file = new FileStream(temporaneo, FileMode.Create, FileAccess.Write, FileShare.None))
                    {
                        contenuto.CopyTo(file);
                    }

                    File.Move(temporaneo, arrivo);
                    estratti++;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    AnomalieMilano.Registra($"Database seed '{risorsa}' non scritto in '{arrivo}'", ex);
                    EliminaTemporaneo(temporaneo);
                }
            }

            return estratti;
        }

        private static void EliminaTemporaneo(string percorso)
        {
            try
            {
                if (File.Exists(percorso)) File.Delete(percorso);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                System.Diagnostics.Debug.WriteLine($"Temporaneo del seed non eliminato '{percorso}': {ex.Message}");
            }
        }

        /// <summary>
        /// Estrae la risorsa seed <paramref name="risorsaSeed"/> in un file temporaneo — necessario
        /// perché <c>ATTACH DATABASE</c> richiede un percorso su disco, non uno stream in memoria — e
        /// lo confronta con <paramref name="dbPathLocale"/>. Il temporaneo viene sempre ripulito, sia
        /// in caso di successo sia di errore.
        /// </summary>
        internal static RisultatoSincronizzazioneSeed SincronizzaDaRisorsaIncorporata(
            string dbPathLocale, Assembly assembly, string risorsaSeed, string[] tabelleMaster)
        {
            string nomeFile = Path.GetFileName(dbPathLocale);

            if (!File.Exists(dbPathLocale))
                return new(nomeFile, EsitoSincronizzazioneSeed.NonNecessaria, 0, 0, RigheVuote);

            string seedTemporaneo = Path.Combine(Path.GetTempPath(), $"{nomeFile}.seed-{Guid.NewGuid():N}");
            try
            {
                using (Stream? contenuto = assembly.GetManifestResourceStream(risorsaSeed))
                {
                    if (contenuto == null)
                        return new(nomeFile, EsitoSincronizzazioneSeed.NonNecessaria, 0, 0, RigheVuote);

                    using var file = new FileStream(seedTemporaneo, FileMode.Create, FileAccess.Write, FileShare.None);
                    contenuto.CopyTo(file);
                }

                return SincronizzaSeNecessario(dbPathLocale, seedTemporaneo, tabelleMaster);
            }
            finally
            {
                try { if (File.Exists(seedTemporaneo)) File.Delete(seedTemporaneo); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    System.Diagnostics.Debug.WriteLine($"Pulizia del seed temporaneo '{seedTemporaneo}' non riuscita: {ex.Message}");
                }
            }
        }

        /// <summary>
        /// Confronta <c>PRAGMA user_version</c> fra <paramref name="dbPathLocale"/> e
        /// <paramref name="dbPathSeed"/>: se il locale non è indietro non fa nulla. Altrimenti esegue
        /// un backup preventivo e sostituisce, dentro un'unica transazione, il contenuto di ogni
        /// tabella in <paramref name="tabelleMaster"/> con quello del seed, poi allinea la versione.
        /// Un errore in qualunque fase (ATTACH, transazione, lock del file) viene intercettato e
        /// restituito come esito: non deve mai impedire l'avvio dell'applicazione.
        /// </summary>
        internal static RisultatoSincronizzazioneSeed SincronizzaSeNecessario(
            string dbPathLocale, string dbPathSeed, string[] tabelleMaster)
        {
            string nomeFile = Path.GetFileName(dbPathLocale);

            if (!File.Exists(dbPathLocale) || !File.Exists(dbPathSeed))
                return new(nomeFile, EsitoSincronizzazioneSeed.NonNecessaria, 0, 0, RigheVuote);

            int versioneLocale = LeggiUserVersion(dbPathLocale);
            int versioneSeed = LeggiUserVersion(dbPathSeed);

            if (versioneLocale >= versioneSeed)
                return new(nomeFile, EsitoSincronizzazioneSeed.NonNecessaria, versioneLocale, versioneSeed, RigheVuote);

            EseguiBackupPreventivo(dbPathLocale, versioneLocale);

            try
            {
                var righe = new Dictionary<string, int>();

                using (var db = new DatabaseManager(dbPathLocale))
                {
                    db.ExecuteNonQuery("ATTACH DATABASE @seed AS seed_master;",
                        new Dictionary<string, object?> { ["@seed"] = dbPathSeed });

                    try
                    {
                        db.ExecuteNonQuery("BEGIN IMMEDIATE;");
                        try
                        {
                            foreach (string tabella in tabelleMaster)
                            {
                                // I nomi delle tabelle vengono solo da TabelleMasterPerFile (costante
                                // interna, mai da input esterno): l'interpolazione qui non espone
                                // un'iniezione SQL, i parametri legano solo i valori (il percorso del
                                // seed sopra), non identificatori come nomi di tabella.
                                db.ExecuteNonQuery($"DELETE FROM {tabella};");
                                db.ExecuteNonQuery($"INSERT INTO {tabella} SELECT * FROM seed_master.{tabella};");
                                righe[tabella] = ContaRighe(db, tabella);
                            }

                            db.ExecuteNonQuery($"PRAGMA user_version = {versioneSeed};");
                            db.ExecuteNonQuery("COMMIT;");
                        }
                        catch
                        {
                            db.ExecuteNonQuery("ROLLBACK;");
                            throw;
                        }
                    }
                    finally
                    {
                        // Deve girare sia dopo COMMIT sia dopo ROLLBACK: un ATTACH lasciato aperto
                        // farebbe fallire il prossimo avvio ("database seed_master already in use").
                        db.ExecuteNonQuery("DETACH DATABASE seed_master;");
                    }
                } // Dispose: chiude e libera il pool subito, come DatabaseManagerLockTests verifica.

                return new(nomeFile, EsitoSincronizzazioneSeed.Eseguita, versioneLocale, versioneSeed, righe);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Sincronizzazione seed fallita per '{nomeFile}': {ex.Message}");
                return new(nomeFile, EsitoSincronizzazioneSeed.Fallita, versioneLocale, versioneSeed, RigheVuote, ex.Message);
            }
        }

        private static int LeggiUserVersion(string dbPath)
        {
            using var db = new DatabaseManager(dbPath);
            List<int> risultato = db.Query("PRAGMA user_version;", static r => r.GetInt32(0));
            return risultato.Count > 0 ? risultato[0] : 0;
        }

        private static int ContaRighe(DatabaseManager db, string tabella)
        {
            List<int> risultato = db.Query($"SELECT COUNT(*) FROM {tabella};", static r => r.GetInt32(0));
            return risultato.Count > 0 ? risultato[0] : 0;
        }

        /// <summary>
        /// Copia di sicurezza best-effort prima della sovrascrittura chirurgica. Non bloccante: se il
        /// backup fallisce (disco pieno, cartella non scrivibile) la sincronizzazione prosegue lo
        /// stesso: un singolo passo non riuscito non deve impedire l'avvio di IMC AV Milano.
        /// </summary>
        private static void EseguiBackupPreventivo(string dbPath, int versionePrecedente)
        {
            try
            {
                string nomeBackup = $"{Path.GetFileNameWithoutExtension(dbPath)}_backup_v{versionePrecedente}_{DateTime.Now:yyyyMMddHHmmss}.db";
                string cartella = Path.GetDirectoryName(dbPath)!;
                File.Copy(dbPath, Path.Combine(cartella, nomeBackup), overwrite: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                System.Diagnostics.Debug.WriteLine($"Backup preventivo non riuscito per '{dbPath}': {ex.Message}");
            }
        }
    }
}
