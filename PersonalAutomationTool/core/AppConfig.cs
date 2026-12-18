using System;
using System.Collections.Generic;
using System.IO;

namespace PersonalAutomationTool.Core
{
    public static class AppConfig
    {
        /// <summary>
        /// Percorso assoluto della cartella "LOG &amp; DUMP", letto ogni volta da
        /// <see cref="LogDumpPathManager"/>: dopo che l'utente l'ha spostata dal riquadro della HOME,
        /// tutti i moduli ottengono subito quella nuova. Se la cartella è stata eliminata a mano viene
        /// ricreata. Stringa vuota finché <see cref="Initialize"/> non è stato chiamato (test, design).
        /// </summary>
        public static string LogAndDumpFolder => LogDumpPathManager.Corrente?.GetLogDumpDirectory() ?? string.Empty;

        /// <param name="creaServizi">
        /// I servizi in background di ciascun cantiere (DESIGN_CANTIERI.md §7.3), avviati da <c>CantiereManager</c> quando il
        /// cantiere diventa attivo e fermati quando lo si lascia. Li fornisce l'applicazione; senza, nessun servizio.
        /// </param>
        public static void Initialize(Func<Cantieri.ContestoCantiere, IReadOnlyList<Cantieri.IServizioCantiere>>? creaServizi = null)
        {
            // Prima di ogni altra cosa: prepara la cartella dati (%LOCALAPPDATA%\iscot-autotool) e vi
            // trasferisce lo stato della 2.0.0 o rimasto accanto all'eseguibile. Deve precedere qualunque
            // lettura di configurazioni o database, perché da qui in poi tutti i percorsi scrivibili
            // passano da AppPaths.
            AppPaths.Initialize();

            // Cantieri (DESIGN_CANTIERI.md §7.6): lo stato di sempre passa nella cartella di IMC AV Milano, con copia
            // verificata e senza cancellare nulla. Un file che non si copia resta in uso alla radice per questa sessione.
            var migrazione = Cantieri.MigrazioneCantieri.Esegui(AppPaths.DataFolder);
            Cantieri.PercorsiCantiere.ImpostaRimastiInRadice(Cantieri.SiteId.Milano, migrazione.RimastiInRadice);

            // L'ultimo cantiere scelto (o IMC AV Milano al primo avvio). I servizi partono più avanti, in App.AvviaAsync.
            Cantieri.CantiereManager.Inizializza(Cantieri.AppPrefsStore.Predefinito(), Eventi.EventBus.Predefinito, creaServizi);

            // La posizione di LOG & DUMP di Milano scelta dall'utente (o il Desktop, se non l'ha mai cambiata).
            LogDumpPathManager.Initialize(Cantieri.PercorsiCantiere.Milano.DataFile(LogDumpPathManager.NomeFileConfigurazione));
            LogDumpPathManager.Corrente!.GetLogDumpDirectory();
        }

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
