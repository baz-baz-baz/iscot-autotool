using System;
using System.IO;
using System.Security.Cryptography;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.Eventi;
using PersonalAutomationTool.Shell.Infrastruttura;
using PersonalAutomationTool.Shell.Siti;

namespace PersonalAutomationTool.Sites.ImcAvMilano.Core.Sorgenti
{
    /// <summary>
    /// Rileva in tempo reale le modifiche ai file di configurazione JSON della cartella di un cantiere (oggi quella di
    /// IMC AV Milano, <c>sites\imc_av_milano</c>)
    /// (<c>destinatari.json</c>, <c>shortcuts.json</c>, <c>hitachi_paths.json</c>, <c>verifiche_paths.json</c>,
    /// <c>paths_config.json</c>) e le pubblica come <see cref="ConfigurazioneModificata"/> (§6.1-quinquagies di
    /// PROJECT_MEMORY.md).
    ///
    /// <para>
    /// La firma è l'impronta SHA-256 del contenuto, letto con <see cref="LetturaFileCondivisa"/> (copia in
    /// memoria, nessun lock per chi sta salvando). Un file riscritto identico — tipicamente lo stesso
    /// salvataggio fatto da questa applicazione e ripetuto, o un editor che salva senza modifiche — non
    /// produce eventi. I file temporanei degli editor (<c>~$…</c>, <c>.tmp</c>, <c>.bak</c>) non sono
    /// <c>.json</c> e sono ignorati per costruzione.
    /// </para>
    /// </summary>
    public static class MonitorConfigurazione
    {
        private static readonly TimeSpan Ritardo = TimeSpan.FromMilliseconds(300);

        private static readonly object _lock = new();
        private static SorveglianzaConFirma? _sorveglianza;

        /// <summary>
        /// Avvia la sorveglianza di <paramref name="cartella"/>, la cartella di <paramref name="cantiere"/>: ogni evento porta
        /// quel cantiere. Tocca il disco: fuori dal thread UI.
        /// </summary>
        public static void Avvia(string cartella, SiteId cantiere, EventBus bus)
        {
            ArgumentNullException.ThrowIfNull(bus);

            var sorveglianza = new SorveglianzaConFirma(
                cartella,
                ChiaveLogica,
                nome => Firma(Path.Combine(cartella, nome)),
                nome => bus.Pubblica(new ConfigurazioneModificata(cantiere, nome)),
                Ritardo,
                "Sorveglianza configurazione");

            lock (_lock)
            {
                _sorveglianza?.Dispose();
                _sorveglianza = sorveglianza;
            }

            sorveglianza.Avvia();
        }

        /// <summary>Ferma la sorveglianza. Idempotente.</summary>
        public static void Ferma()
        {
            lock (_lock)
            {
                _sorveglianza?.Dispose();
                _sorveglianza = null;
            }
        }

        /// <summary>Solo i file <c>.json</c>, e non i file di lock degli editor.</summary>
        internal static string? ChiaveLogica(string nomeFile) =>
            nomeFile.EndsWith(".json", StringComparison.OrdinalIgnoreCase) && !nomeFile.StartsWith("~$", StringComparison.Ordinal)
                ? nomeFile
                : null;

        /// <summary>
        /// Impronta del contenuto di <paramref name="percorso"/>; <c>"assente"</c> se il file non c'è;
        /// <see langword="null"/> se non si è riusciti a leggerlo nemmeno con le riprove.
        /// </summary>
        internal static string? Firma(string percorso)
        {
            if (!File.Exists(percorso)) return "assente";

            try
            {
                return LetturaFileCondivisa.LeggiEInterpreta(percorso, copia => Convert.ToHexString(SHA256.HashData(copia)));
            }
            catch (FileNotFoundException)
            {
                return "assente";
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return null;
            }
        }
    }
}
