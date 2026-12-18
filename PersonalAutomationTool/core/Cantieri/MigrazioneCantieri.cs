using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;

namespace PersonalAutomationTool.Core.Cantieri
{
    /// <summary>Che cosa è successo a un file durante la migrazione.</summary>
    public enum StatoFileMigrato
    {
        /// <summary>Copiato nella cartella del cantiere e verificato con SHA-256.</summary>
        Copiato,
        /// <summary>Esisteva già nella cartella del cantiere: lasciato com'è (mai sovrascritto).</summary>
        GiaPresente,
        /// <summary>Non esisteva alla radice: niente da copiare (es. rete mai configurata).</summary>
        AssenteInOrigine,
        /// <summary>Copia non riuscita: per questa sessione il file resta alla radice, si ritenta al prossimo avvio.</summary>
        NonRiuscito,
    }

    public sealed record FileMigrato(string Nome, StatoFileMigrato Stato, string? Sha256 = null, string? Errore = null);

    /// <param name="GiaEseguita">La migrazione era già completa da un avvio precedente: non è stato toccato nulla.</param>
    /// <param name="Completa">Tutti i file sono nella cartella del cantiere (o non esistevano).</param>
    public sealed record EsitoMigrazioneCantieri(bool GiaEseguita, bool Completa, IReadOnlyList<FileMigrato> File)
    {
        /// <summary>I file che restano alla radice per questa sessione (<see cref="PercorsiCantiere.FileRimastiInRadice"/>).</summary>
        public IReadOnlyList<string> RimastiInRadice => File.Where(f => f.Stato == StatoFileMigrato.NonRiuscito).Select(f => f.Nome).ToList();
    }

    /// <summary>
    /// Porta lo stato locale di sempre nella cartella di IMC AV Milano (DESIGN_CANTIERI.md §7.6): al primo avvio dopo
    /// l'introduzione dei cantieri, i file di configurazione della radice di <c>%LOCALAPPDATA%\iscot-autotool</c> vengono
    /// copiati in <c>sites\imc_av_milano\</c>, così chi lavora su Milano ritrova tutto come prima.
    ///
    /// <list type="bullet">
    /// <item><b>Copia verificata</b>: su un temporaneo nella cartella di arrivo, confronto SHA-256 con l'originale, poi una
    /// rinomina. Un'interruzione non lascia mai un file a metà con il nome definitivo.</item>
    /// <item><b>Mai sovrascrivere</b>: un file già presente nella cartella del cantiere è il più recente e resta com'è.</item>
    /// <item><b>Nessuna cancellazione</b>: gli originali alla radice restano dove sono, come copia di sicurezza.</item>
    /// <item><b>Una volta sola</b>: il marcatore <see cref="NomeMarcatore"/> si scrive solo a migrazione completa; da lì in
    /// poi ogni avvio costa un solo <c>File.Exists</c>. Se un file non si copia, si ritenta al prossimo avvio e nel frattempo
    /// quel file resta in uso alla radice (<see cref="PercorsiCantiere"/>).</item>
    /// </list>
    ///
    /// <para>
    /// Restano alla radice, perché globali: <c>profilo_utente.json</c> (il "log in" del tecnico, unico per decisione del
    /// committente), <c>tema.json</c>, <c>crash.log</c>, i database in <c>modules\database</c>. IMC Fiorenza non riceve
    /// nulla: nasce vuoto.
    /// </para>
    /// </summary>
    public static class MigrazioneCantieri
    {
        /// <summary>Marcatore di migrazione completa, nella cartella di Milano.</summary>
        public const string NomeMarcatore = ".migrazione.json";

        /// <summary>Versione della migrazione registrata nel marcatore.</summary>
        internal const int Versione = 1;

        /// <summary>
        /// I file di stato di Milano (DESIGN_CANTIERI.md §1, righe "per cantiere"), con i registri ruotati. Nomi semplici,
        /// alla radice della cartella dati.
        /// </summary>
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
        ];

        private const int Tentativi = 3;

        /// <summary>
        /// Esegue la migrazione da <paramref name="radiceDati"/> alla cartella di Milano sotto di essa. Non lancia per
        /// problemi di file: li riporta nell'esito. Tocca il disco: all'avvio, prima di qualunque modulo.
        /// </summary>
        public static EsitoMigrazioneCantieri Esegui(string radiceDati) =>
            Esegui(radiceDati, PercorsiCantiere.CartellaDi(radiceDati, SiteId.Milano), FileDiMilano, attesaTraTentativi: TimeSpan.FromMilliseconds(200));

        internal static EsitoMigrazioneCantieri Esegui(string radiceDati, string cartellaCantiere, IReadOnlyList<string> nomiFile, TimeSpan attesaTraTentativi)
        {
            string marcatore = Path.Combine(cartellaCantiere, NomeMarcatore);
            if (File.Exists(marcatore))
                return new EsitoMigrazioneCantieri(GiaEseguita: true, Completa: true, []);

            Directory.CreateDirectory(cartellaCantiere);

            var esiti = new List<FileMigrato>(nomiFile.Count);
            foreach (string nome in nomiFile)
            {
                esiti.Add(MigraFile(Path.Combine(radiceDati, nome), Path.Combine(cartellaCantiere, nome), nome, attesaTraTentativi));
            }

            bool completa = esiti.All(e => e.Stato != StatoFileMigrato.NonRiuscito);
            if (completa)
            {
                try
                {
                    ScriviMarcatore(marcatore, esiti);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // I file sono tutti al loro posto: senza marcatore, al prossimo avvio risultano "già presenti" e il
                    // marcatore si riprova. Nessun file resta alla radice.
                    CrashReporter.RegistraAnomalia("Migrazione dei cantieri: marcatore non scritto, si riprova al prossimo avvio", ex);
                }
            }
            else
            {
                string elenco = string.Join("; ", esiti.Where(e => e.Stato == StatoFileMigrato.NonRiuscito).Select(e => $"{e.Nome}: {e.Errore}"));
                CrashReporter.RegistraAnomalia($"Migrazione dei cantieri incompleta, i file restano in uso alla radice e si ritenta al prossimo avvio — {elenco}");
            }

            return new EsitoMigrazioneCantieri(GiaEseguita: false, completa, esiti);
        }

        private static FileMigrato MigraFile(string origine, string arrivo, string nome, TimeSpan attesaTraTentativi)
        {
            string? ultimoErrore = null;

            for (int tentativo = 1; tentativo <= Tentativi; tentativo++)
            {
                if (!File.Exists(origine)) return new FileMigrato(nome, StatoFileMigrato.AssenteInOrigine);
                if (File.Exists(arrivo)) return new FileMigrato(nome, StatoFileMigrato.GiaPresente);

                string temporaneo = $"{arrivo}.migrazione-{Guid.NewGuid():N}.tmp";
                try
                {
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
                        return new FileMigrato(nome, StatoFileMigrato.Copiato, improntaOrigine);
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

                if (tentativo < Tentativi && attesaTraTentativi > TimeSpan.Zero)
                    Thread.Sleep(attesaTraTentativi * tentativo);
            }

            // Il definitivo può essere comparso con l'ultimo Move fallito per "file esistente": allora è a posto.
            return File.Exists(arrivo)
                ? new FileMigrato(nome, StatoFileMigrato.GiaPresente)
                : new FileMigrato(nome, StatoFileMigrato.NonRiuscito, Errore: ultimoErrore);
        }

        private static void ScriviMarcatore(string percorso, IReadOnlyList<FileMigrato> esiti)
        {
            var contenuto = new
            {
                Versione,
                Completata = DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss zzz", System.Globalization.CultureInfo.InvariantCulture),
                File = esiti.Select(e => new { e.Nome, Stato = e.Stato.ToString(), e.Sha256 }),
            };

            string temporaneo = percorso + ".tmp";
            File.WriteAllText(temporaneo, JsonSerializer.Serialize(contenuto, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temporaneo, percorso, overwrite: true);
        }

        internal static string Impronta(string percorso)
        {
            using var flusso = new FileStream(percorso, FileMode.Open, FileAccess.Read, FileShare.Read);
            return Convert.ToHexString(SHA256.HashData(flusso));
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
