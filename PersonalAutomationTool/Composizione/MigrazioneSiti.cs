using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using PersonalAutomationTool.Shell.Infrastruttura;
using PersonalAutomationTool.Shell.Preferenze;
using PersonalAutomationTool.Sites.ImcAvMilano;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.Migrazione;
using PersonalAutomationTool.Sites.ImcFiorenza;

namespace PersonalAutomationTool.Composizione
{
    /// <param name="Completa">Ogni sito ha nella sua cartella ciò che gli spetta.</param>
    /// <param name="Archiviati">Gli originali spostati in archivio in questo avvio.</param>
    /// <param name="CartellaArchivio">Dove sono finiti, se ce n'erano.</param>
    public sealed record EsitoMigrazioneSiti(bool Completa, int Archiviati, string? CartellaArchivio);

    /// <summary>
    /// La migrazione dei dati dalla versione precedente ai siti (AUDIT_SITI.md §7.7), all'avvio e prima di attivare
    /// qualunque sito. Idempotente: dopo la prima volta costa qualche controllo sul disco.
    ///
    /// <list type="number">
    /// <item>IMC AV Milano porta nella sua cartella configurazioni, registri, profilo e database, con copie verificate
    /// (<see cref="MigrazioneMilano"/>).</item>
    /// <item>IMC Fiorenza riceve una copia del profilo del tecnico (<see cref="MigrazioneFiorenza"/>).</item>
    /// <item>Solo se entrambi i passi sono riusciti, gli originali rimasti alla radice vanno in
    /// <c>archivio_pre_siti\&lt;data&gt;\</c>, con lo stesso percorso relativo: mai cancellati. Con loro i file delle
    /// preferenze precedenti, che la shell ha già portato in <c>global_prefs.json</c>.</item>
    /// </list>
    ///
    /// <para>
    /// Se un passo non riesce, nessun originale si sposta: ogni sito lavora con ciò che ha (Milano con i file rimasti dove
    /// sono, e lo dice), i dettagli vanno in <c>crash.log</c> e al prossimo avvio si riprova.
    /// </para>
    ///
    /// <para>
    /// È l'unico punto che conosce più di un sito, insieme a <see cref="SiteRegistry"/>: l'ordine e la regola "tutto o
    /// niente" dell'archivio non sono di nessuno dei due.
    /// </para>
    /// </summary>
    public static class MigrazioneSiti
    {
        /// <summary>La cartella degli originali archiviati, alla radice della cartella dati.</summary>
        public const string NomeCartellaArchivio = "archivio_pre_siti";

        /// <summary>Sulla cartella dati della shell, già impostata (<see cref="CartellaDati.Imposta"/>).</summary>
        public static EsitoMigrazioneSiti Esegui()
        {
            string cartellaFiorenza = CartellaDati.CartellaSito(SitoImcFiorenza.Id);
            return Esegui(CartellaDati.Radice, MigrazioneMilano.Esegui, radice => MigrazioneFiorenza.Esegui(radice, cartellaFiorenza), DateTime.Now);
        }

        /// <param name="migraMilano">Il passo di Milano sulla radice data; nei test, su cartelle di prova.</param>
        /// <param name="migraFiorenza">Il passo di Fiorenza: vero se riuscito.</param>
        internal static EsitoMigrazioneSiti Esegui(string radiceDati, Func<string, EsitoMigrazioneMilano> migraMilano,
                                                   Func<string, bool> migraFiorenza, DateTime adesso)
        {
            ArgumentNullException.ThrowIfNull(migraMilano);
            ArgumentNullException.ThrowIfNull(migraFiorenza);

            var milano = migraMilano(radiceDati);
            bool fiorenza = migraFiorenza(radiceDati);
            if (!milano.Completa || !fiorenza) return new EsitoMigrazioneSiti(Completa: false, Archiviati: 0, CartellaArchivio: null);

            var originali = new List<string>(milano.OriginaliDaArchiviare);
            if (File.Exists(Path.Combine(radiceDati, GlobalPrefsStore.NomeFile)))
            {
                originali.AddRange(GlobalPrefsStore.FileStorici
                    .Select(nome => Path.Combine(radiceDati, nome))
                    .Where(File.Exists));
            }
            if (originali.Count == 0) return new EsitoMigrazioneSiti(Completa: true, Archiviati: 0, CartellaArchivio: null);

            string archivio = Path.Combine(radiceDati, NomeCartellaArchivio, adesso.ToString("yyyy-MM-dd_HH-mm-ss", CultureInfo.InvariantCulture));
            int archiviati = Archivia(radiceDati, originali, archivio);
            return new EsitoMigrazioneSiti(Completa: true, archiviati, archiviati > 0 ? archivio : null);
        }

        /// <summary>
        /// Sposta ogni originale (sotto <paramref name="radiceDati"/>) in <paramref name="archivio"/>, con lo stesso
        /// percorso relativo, e toglie le cartelle rimaste vuote. Uno spostamento che non riesce lascia quel file dov'è e non
        /// ferma gli altri: al prossimo avvio si riprova. Restituisce quanti ne ha spostati.
        /// </summary>
        internal static int Archivia(string radiceDati, IEnumerable<string> originali, string archivio)
        {
            string radice = Path.TrimEndingDirectorySeparator(Path.GetFullPath(radiceDati));
            var cartelleToccate = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int spostati = 0;

            foreach (string originale in originali.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                string relativo = Path.GetRelativePath(radice, Path.GetFullPath(originale));
                if (relativo.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(relativo))
                    throw new ArgumentException($"'{originale}' non è nella cartella dati.", nameof(originali));

                string arrivo = Path.Combine(archivio, relativo);
                try
                {
                    if (!File.Exists(originale)) continue;
                    Directory.CreateDirectory(Path.GetDirectoryName(arrivo)!);
                    File.Move(originale, arrivo, overwrite: false);
                    spostati++;
                    if (Path.GetDirectoryName(Path.GetFullPath(originale)) is { } cartella) cartelleToccate.Add(cartella);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    CrashReporter.RegistraAnomalia($"Migrazione dei siti: '{relativo}' non spostato in archivio, resta dov'è e si riprova al prossimo avvio", ex);
                }
            }

            // Le cartelle svuotate (modules\database, modules, temp), dalla più profonda, mai la radice.
            foreach (string cartella in cartelleToccate.SelectMany(c => Antenati(c, radice)).Distinct(StringComparer.OrdinalIgnoreCase)
                         .OrderByDescending(c => c.Length))
            {
                try
                {
                    if (Directory.Exists(cartella) && !Directory.EnumerateFileSystemEntries(cartella).Any()) Directory.Delete(cartella);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    System.Diagnostics.Debug.WriteLine($"Cartella vuota non rimossa '{cartella}': {ex.Message}");
                }
            }

            return spostati;
        }

        private static IEnumerable<string> Antenati(string cartella, string radice)
        {
            for (string? corrente = cartella;
                 corrente is not null && corrente.Length > radice.Length && corrente.StartsWith(radice, StringComparison.OrdinalIgnoreCase);
                 corrente = Path.GetDirectoryName(corrente))
            {
                yield return corrente;
            }
        }
    }
}
