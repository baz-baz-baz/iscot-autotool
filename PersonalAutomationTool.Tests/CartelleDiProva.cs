using System;
using System.IO;
using System.Runtime.CompilerServices;
using Microsoft.Data.Sqlite;
using PersonalAutomationTool.Shell.Infrastruttura;

namespace PersonalAutomationTool.Tests
{
    /// <summary>
    /// Dirotta su una cartella temporanea, per tutto il processo dei test, le cartelle di
    /// <see cref="CartellaDati"/> che sulla macchina vera sono <c>%LOCALAPPDATA%\iscot-autotool</c> (dati,
    /// temporanei, <c>crash.log</c>) e <c>%APPDATA%\PersonalAutomationTool</c> (la cartella della 2.0.0,
    /// origine della migrazione). Nessun test deve poter leggere o scrivere la configurazione
    /// dell'utente che fa girare la suite.
    ///
    /// <para>
    /// <b>Perché un inizializzatore di modulo e non un'impostazione in ogni classe.</b>
    /// <see cref="CartellaDati.Radice"/> è statica: ogni percorso della suite che ne deriva (la cartella
    /// dei siti, <c>PercorsiMilano</c>, <c>global_prefs.json</c>), compresi quelli raggiunti indirettamente da
    /// codice che il test non sa di chiamare, punta alla stessa cartella. Fino alla 2.0.15 era quella vera: <c>HitachiPathsManagerTests</c>,
    /// <c>HitachiPathResolverOverrideTests</c>, <c>ShortcutsManagerEtr1001FhTests</c> e le tre suite su
    /// <c>destinatari.json</c> ne mettevano da parte i file, li cancellavano e li riscrivevano a fine
    /// test. L'inizializzatore di modulo gira prima di qualunque codice di questo assembly, quindi
    /// prima di ogni test, qualunque sia l'ordine scelto da xUnit.
    /// </para>
    /// </summary>
    internal static class CartelleDiProva
    {
        /// <summary>
        /// La radice che prende il posto di <c>%LOCALAPPDATA%</c> e <c>%APPDATA%</c>: una per processo,
        /// rimossa all'uscita.
        /// </summary>
        internal static string Radice { get; } =
            Path.Combine(Path.GetTempPath(), "PatTests_CartellaDati_" + Guid.NewGuid().ToString("N"));

        [ModuleInitializer]
        internal static void Attiva()
        {
            CartellaDati.RadiceSostitutiva = Radice;
            AppDomain.CurrentDomain.ProcessExit += (_, _) => Rimuovi();
        }

        private static void Rimuovi()
        {
            try
            {
                // Le connessioni SQLite in pool tengono aperti i .db della cartella dati.
                SqliteConnection.ClearAllPools();
                if (Directory.Exists(Radice)) Directory.Delete(Radice, true);
            }
            catch { /* pulizia best-effort: un file ancora agganciato resta in %TEMP%, non è un errore */ }
        }
    }
}
