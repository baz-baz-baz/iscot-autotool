using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Interventi
{
    /// <summary>Una cartella che non è diventata un archivio, e perché.</summary>
    public sealed record NonArchiviata(string Nome, string Motivo);

    /// <summary>Com'è andata una compressione. I nomi sono quelli delle cartelle e degli archivi, senza percorso.</summary>
    /// <param name="Creati">I percorsi degli archivi appena scritti.</param>
    /// <param name="Aggiornati">Quelli che c'erano già e contengono ancora esattamente ciò che c'è nella cartella.</param>
    public sealed record EsitoArchivi(IReadOnlyList<string> Creati, IReadOnlyList<string> Aggiornati, IReadOnlyList<NonArchiviata> NonArchiviate)
    {
        /// <summary>Tutti gli archivi validi, appena creati o già pronti.</summary>
        public IEnumerable<string> Pronti => Creati.Concat(Aggiornati);
    }

    /// <summary>
    /// Comprime le cartelle LOG e DUMP di Fiorenza, <c>SR1250031 LOG …</c>, ognuna in uno <c>.zip</c> con lo stesso nome accanto a lei. Tutto il
    /// resto — documenti, altre cartelle, «Blueprints» — non si tocca, e la cartella originale resta dov'è.
    ///
    /// <para>
    /// I file si leggono senza bloccarli, anche se un altro programma li tiene aperti. L'archivio nasce con un nome provvisorio e prende quello
    /// vero solo a scrittura finita: uno <c>.zip</c> in «work» è sempre intero. Tocca il disco: fuori dal thread UI.
    /// </para>
    /// </summary>
    public static partial class ArchiviatoreLogDump
    {
        /// <summary>Il formato zip tiene i secondi a coppie: due date così vicine sono la stessa.</summary>
        private static readonly TimeSpan PrecisioneZip = TimeSpan.FromSeconds(2);

        [GeneratedRegex(@"^SR\s?\d+\s+(LOG|DUMP)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
        private static partial Regex NomeLogDump();

        public static bool ELogDump(string nome) => NomeLogDump().IsMatch(nome);

        /// <summary>
        /// Le cartelle LOG e DUMP in <paramref name="cartella"/>: lei stessa se lo è, quelle al suo interno o, se è «work», quelle dentro ogni
        /// treno. Mai più in fondo.
        /// </summary>
        /// <exception cref="IOException">La cartella non si legge.</exception>
        public static IReadOnlyList<string> Trova(string cartella)
        {
            if (ELogDump(Path.GetFileName(Path.TrimEndingDirectorySeparator(cartella)))) return [cartella];

            var trovate = new List<string>();
            foreach (string sotto in Directory.EnumerateDirectories(cartella))
            {
                if (ELogDump(Path.GetFileName(sotto))) trovate.Add(sotto);
                else if (Path.GetFileName(sotto).StartsWith("ETR", StringComparison.OrdinalIgnoreCase))
                    trovate.AddRange(Directory.EnumerateDirectories(sotto).Where(s => ELogDump(Path.GetFileName(s))));
            }
            return [.. trovate.Order(StringComparer.OrdinalIgnoreCase)];
        }

        /// <param name="avanzamento">Il nome della cartella che si sta comprimendo.</param>
        public static EsitoArchivi Comprimi(IEnumerable<string> cartelle, Action<string>? avanzamento, CancellationToken annullamento)
        {
            ArgumentNullException.ThrowIfNull(cartelle);
            List<string> creati = [], aggiornati = [];
            var problemi = new List<NonArchiviata>();
            foreach (string cartella in cartelle)
            {
                annullamento.ThrowIfCancellationRequested();
                string nome = Path.GetFileName(Path.TrimEndingDirectorySeparator(cartella));
                if (!ELogDump(nome))
                {
                    problemi.Add(new(nome, "non è una cartella LOG o DUMP"));
                    continue;
                }

                try
                {
                    if (!Directory.Exists(cartella)) problemi.Add(new(nome, "la cartella non c'è più"));
                    else
                    {
                        var file = File(cartella);
                        string archivio = cartella + ".zip";
                        if (file.Count == 0) problemi.Add(new(nome, "è vuota"));
                        else if (Corrisponde(archivio, file)) aggiornati.Add(archivio);
                        else
                        {
                            avanzamento?.Invoke(nome);
                            Scrivi(archivio, file, annullamento);
                            creati.Add(archivio);
                        }
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or NotSupportedException)
                {
                    problemi.Add(new(nome, ex.Message));
                }
            }
            return new EsitoArchivi(creati, aggiornati, problemi);
        }

        /// <summary>I file della cartella con il nome che avranno nell'archivio: la cartella stessa e poi il percorso, come «Comprimi» di Windows.</summary>
        private static Dictionary<string, FileInfo> File(string cartella)
        {
            var radice = new DirectoryInfo(cartella);
            string madre = radice.Parent!.FullName;
            return radice.EnumerateFiles("*", SearchOption.AllDirectories)
                .ToDictionary(f => Path.GetRelativePath(madre, f.FullName).Replace('\\', '/'), StringComparer.Ordinal);
        }

        /// <summary>L'archivio c'è e contiene esattamente questi file, con queste grandezze e queste date.</summary>
        private static bool Corrisponde(string archivio, Dictionary<string, FileInfo> file)
        {
            if (!System.IO.File.Exists(archivio)) return false;
            try
            {
                using var flusso = new FileStream(archivio, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var zip = new ZipArchive(flusso, ZipArchiveMode.Read);
                return zip.Entries.Count == file.Count && zip.Entries.All(v =>
                    file.TryGetValue(v.FullName, out var f) && f.Length == v.Length && (DataZip(f) - v.LastWriteTime).Duration() <= PrecisioneZip);
            }
            catch (InvalidDataException)
            {
                return false; // rovinato: si rifà
            }
        }

        private static void Scrivi(string archivio, Dictionary<string, FileInfo> file, CancellationToken annullamento)
        {
            string provvisorio = $"{archivio}.{Guid.NewGuid():N}.tmp";
            try
            {
                using (var zip = new ZipArchive(new FileStream(provvisorio, FileMode.CreateNew, FileAccess.Write), ZipArchiveMode.Create))
                {
                    foreach (var (nome, info) in file)
                    {
                        annullamento.ThrowIfCancellationRequested();
                        using var sorgente = new FileStream(info.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16, FileOptions.SequentialScan);
                        var voce = zip.CreateEntry(nome, CompressionLevel.Optimal);
                        voce.LastWriteTime = DataZip(info);
                        using var uscita = voce.Open();
                        var blocco = new byte[1 << 16];
                        for (int letti; (letti = sorgente.Read(blocco)) > 0;)
                        {
                            annullamento.ThrowIfCancellationRequested();
                            uscita.Write(blocco, 0, letti);
                        }
                    }
                }
                System.IO.File.Move(provvisorio, archivio, overwrite: true);
            }
            catch
            {
                try { System.IO.File.Delete(provvisorio); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                throw;
            }
        }

        /// <summary>La data del file, dentro l'intervallo che il formato zip sa scrivere (1980-2107).</summary>
        private static DateTimeOffset DataZip(FileInfo file)
        {
            DateTime data = file.LastWriteTime, minima = new(1980, 1, 1), massima = new(2107, 12, 31, 23, 59, 58);
            return data < minima ? minima : data > massima ? massima : data;
        }
    }
}
