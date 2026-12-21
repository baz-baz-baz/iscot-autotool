using System;
using System.IO;
using PersonalAutomationTool.Shell.Infrastruttura;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.Percorsi;
using PersonalAutomationTool.Sites.ImcAvMilano.Modules.Database;

namespace PersonalAutomationTool.Sites.ImcAvMilano.Core
{
    public static class AppConfig
    {
        /// <summary>
        /// Percorso assoluto della cartella "LOG &amp; DUMP", letto ogni volta da
        /// <see cref="LogDumpPathManager"/>: dopo che l'utente l'ha spostata dal riquadro della HOME,
        /// tutti i moduli ottengono subito quella nuova. Se la cartella è stata eliminata a mano viene
        /// ricreata. Stringa vuota finché IMC AV Milano non è attivo (<see cref="Initialize"/>), e nei test.
        /// </summary>
        public static string LogAndDumpFolder => LogDumpPathManager.Corrente?.GetLogDumpDirectory() ?? string.Empty;

        /// <summary>
        /// L'avvio di IMC AV Milano, a ogni sua attivazione e prima di qualunque pagina o servizio: i database del sito pronti
        /// (seed mancanti e tabelle master, <see cref="DatabaseSeedSyncService.PreparaDatabase"/>) e la posizione di
        /// LOG &amp; DUMP scelta dall'utente (o il Desktop, se non l'ha mai cambiata). La cartella dati e la migrazione dei
        /// file nella cartella del sito non passano da qui: le fa l'eseguibile all'avvio, prima di attivare un sito.
        /// </summary>
        public static void Initialize()
        {
            try
            {
                DatabaseSeedSyncService.PreparaDatabase();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or Microsoft.Data.Sqlite.SqliteException)
            {
                // Non bloccante: i moduli che leggono il database segnalano da sé un file mancante o illeggibile.
                CrashReporter.Segnala(ex, "IMC AV Milano: database del sito non preparati (DatabaseSeedSyncService)", fatale: false);
            }

            LogDumpPathManager.Initialize(PercorsiMilano.DataFile(LogDumpPathManager.NomeFileConfigurazione));
            LogDumpPathManager.Corrente!.GetLogDumpDirectory();
        }

        /// <summary>Alla disattivazione di IMC AV Milano: nessuna cartella LOG &amp; DUMP resta in memoria.</summary>
        internal static void Azzera() => LogDumpPathManager.Azzera();

        /// <summary>
        /// Desktop dell'utente, sempre come percorso assoluto. <see cref="Environment.GetFolderPath(Environment.SpecialFolder)"/>
        /// restituisce una stringa <b>vuota</b> se la cartella non esiste fisicamente — caso reale con il
        /// Desktop reindirizzato su OneDrive non ancora sincronizzato — e <c>Path.Combine("", "LOG &amp; DUMP")</c>
        /// diventerebbe un percorso relativo alla cartella corrente: LOG &amp; DUMP creata accanto
        /// all'eseguibile, lo stesso difetto corretto nello Sprint 29 (§6.1-tricies-semel di PROJECT_MEMORY.md).
        /// È la cartella base predefinita di LOG &amp; DUMP (<see cref="LogDumpPathManager"/>).
        /// </summary>
        internal static string RisolviDesktop()
        {
            string desktop = Environment.GetFolderPath(Environment.SpecialFolder.Desktop, Environment.SpecialFolderOption.DoNotVerify);
            if (Path.IsPathFullyQualified(desktop)) return desktop;

            string profilo = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile, Environment.SpecialFolderOption.DoNotVerify);
            if (Path.IsPathFullyQualified(profilo)) return Path.Combine(profilo, "Desktop");

            throw new InvalidOperationException(
                "Impossibile determinare il Desktop dell'utente: la cartella LOG & DUMP non avrebbe un percorso valido.");
        }
    }
}
