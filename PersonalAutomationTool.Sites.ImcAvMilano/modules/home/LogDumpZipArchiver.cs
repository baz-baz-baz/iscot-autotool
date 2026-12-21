using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.RegularExpressions;

namespace PersonalAutomationTool.Sites.ImcAvMilano.Modules.Home
{
    /// <summary>
    /// Logica del pulsante "Zip" della HOME, estratta da <c>HomeViewModel.OnZip</c> per poterla
    /// testare su cartelle temporanee senza passare dalla UI.
    ///
    /// <para>
    /// <b>Quali cartelle vengono archiviate.</b> Solo le sottocartelle dirette della cartella madre
    /// il cui nome inizia con <c>SR{numero} LOG</c> oppure <c>SR{numero} DUMP</c> (grammatica §5.1 di
    /// PROJECT_MEMORY.md, es. <c>"SR1266760 LOG ETR1000 117 04.03HR 011226 Rossi"</c>). Prima la HOME
    /// archiviava <i>qualsiasi</i> sottocartella: una cartella di appoggio come <c>"ETR1000-117"</c>
    /// lasciata accanto alle SR finiva anch'essa in uno ZIP, che poi "LOG &amp; DUMP in rete" non
    /// sapeva dove spostare. Il filtro è volutamente più permissivo di
    /// <see cref="PersonalAutomationTool.Sites.ImcAvMilano.Core.Naming.LogDumpFolderName.TryParse"/>: basta il prefisso
    /// ticket + tipo, così una cartella SR con data o utente scritti male viene comunque archiviata
    /// invece di sparire in silenzio dallo ZIP.
    /// </para>
    ///
    /// <para>
    /// <b>Formato dell'archivio invariato.</b> <see cref="CreaArchivio"/> riproduce
    /// <see cref="ZipFile.CreateFromDirectory(string, string)"/> (stesso nome, stessa posizione,
    /// stesse voci relative senza la cartella base, cartelle vuote come voci "/", stessa data di
    /// modifica, compressione predefinita). L'unica differenza è come vengono aperti i file
    /// sorgente: <see cref="ZipFile.CreateFromDirectory(string, string)"/> li apre con
    /// <see cref="FileShare.Read"/> e fallisce se un altro processo (strumento di scarico, OneDrive,
    /// antivirus) li tiene aperti in scrittura; qui si usa
    /// <see cref="FileShare.ReadWrite"/> | <see cref="FileShare.Delete"/>, come gli altri lettori
    /// non bloccanti del progetto (§6.1-nonies).
    /// </para>
    /// </summary>
    internal static partial class LogDumpZipArchiver
    {
        /// <summary>Suffisso del file temporaneo scritto prima di rinominarlo nel definitivo <c>.zip</c>.</summary>
        internal const string SuffissoTemporaneo = ".tmp";

        [GeneratedRegex(@"^SR\d+\s+(LOG|DUMP)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
        private static partial Regex CartellaSrLogDumpRegex();

        /// <summary>
        /// Vero se <paramref name="nomeCartella"/> (solo il nome, non il percorso) è una cartella
        /// SR di LOG o DUMP da archiviare.
        /// </summary>
        internal static bool IsCartellaSrLogDump(string? nomeCartella) =>
            !string.IsNullOrEmpty(nomeCartella) && CartellaSrLogDumpRegex().IsMatch(nomeCartella);

        /// <summary>
        /// Sottocartelle dirette di <paramref name="cartellaMadre"/> da archiviare, in ordine di
        /// nome. File, archivi <c>.zip</c> già presenti e cartelle che non rispettano il formato SR
        /// LOG/DUMP vengono esclusi.
        /// </summary>
        internal static IReadOnlyList<string> TrovaCartelleDaArchiviare(string cartellaMadre) =>
            Directory.EnumerateDirectories(cartellaMadre)
                .Where(dir => IsCartellaSrLogDump(Path.GetFileName(dir)))
                .OrderBy(dir => dir, StringComparer.OrdinalIgnoreCase)
                .ToList();

        /// <summary>Percorso dell'archivio di una cartella: <c>{cartella madre}\{nome cartella}.zip</c>.</summary>
        internal static string PercorsoArchivio(string cartella)
        {
            var dirInfo = new DirectoryInfo(cartella);
            return Path.Combine(dirInfo.Parent?.FullName ?? string.Empty, dirInfo.Name + ".zip");
        }

        /// <summary>
        /// Comprime <paramref name="cartellaSorgente"/> in <paramref name="percorsoZip"/>.
        /// <para>
        /// L'archivio viene scritto prima in <c>{percorsoZip}.tmp</c> e rinominato solo a scrittura
        /// conclusa: se un file sorgente è bloccato in esclusiva o il disco si riempie, non resta un
        /// <c>.zip</c> troncato che la HOME considererebbe "già fatto" al clic successivo e che
        /// "LOG &amp; DUMP in rete" sposterebbe in rete come se fosse valido.
        /// </para>
        /// </summary>
        /// <exception cref="IOException">
        /// Se <paramref name="percorsoZip"/> esiste già, o se un file sorgente non è leggibile
        /// (aperto in esclusiva da un altro processo, rimosso durante la lettura...).
        /// </exception>
        internal static void CreaArchivio(string cartellaSorgente, string percorsoZip)
        {
            var sorgente = new DirectoryInfo(Path.GetFullPath(cartellaSorgente));
            string destinazione = Path.GetFullPath(percorsoZip);
            string temporaneo = destinazione + SuffissoTemporaneo;

            try
            {
                // FileMode.Create: un .tmp rimasto da un'esecuzione interrotta viene sovrascritto.
                using (var output = new FileStream(temporaneo, FileMode.Create, FileAccess.Write, FileShare.None))
                using (var archivio = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: false))
                {
                    string basePath = sorgente.FullName;

                    foreach (FileSystemInfo voce in sorgente.EnumerateFileSystemInfos("*", SearchOption.AllDirectories))
                    {
                        string nomeVoce = NomeVoce(voce.FullName, basePath);

                        if (voce is FileInfo file)
                        {
                            AggiungiFile(archivio, file, nomeVoce);
                        }
                        else if (voce is DirectoryInfo sottocartella && !sottocartella.EnumerateFileSystemInfos().Any())
                        {
                            // Come CreateFromDirectory: le cartelle vuote sono conservate come voce "nome/".
                            archivio.CreateEntry(nomeVoce + "/");
                        }
                    }
                }

                // overwrite: false — se nel frattempo qualcuno ha creato lo .zip definitivo, non lo si
                // sostituisce (stesso comportamento di ZipFile.CreateFromDirectory, che lancia).
                File.Move(temporaneo, destinazione, overwrite: false);
            }
            catch
            {
                try
                {
                    File.Delete(temporaneo);
                }
                catch
                {
                    // Best-effort: l'errore da mostrare all'utente è quello originale, non questo.
                }

                throw;
            }
        }

        /// <summary>Nome della voce nell'archivio: percorso relativo alla cartella base, con '/' come separatore.</summary>
        private static string NomeVoce(string percorsoCompleto, string basePath) =>
            percorsoCompleto[basePath.Length..]
                .TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                .Replace(Path.DirectorySeparatorChar, '/');

        private static void AggiungiFile(ZipArchive archivio, FileInfo file, string nomeVoce)
        {
            // Lettura non bloccante: chi sta ancora scrivendo (o spostando/eliminando) il file non
            // riceve una violazione di condivisione a causa dello ZIP.
            using var input = new FileStream(
                file.FullName,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete,
                bufferSize: 81920,
                FileOptions.SequentialScan);

            ZipArchiveEntry voce = archivio.CreateEntry(nomeVoce);

            // Il formato ZIP rappresenta solo date fra il 1980 e il 2107: stessa correzione di
            // ZipFile.CreateFromDirectory per i file con data fuori intervallo.
            DateTime ultimaModifica = File.GetLastWriteTime(file.FullName);
            if (ultimaModifica.Year < 1980 || ultimaModifica.Year > 2107)
            {
                ultimaModifica = new DateTime(1980, 1, 1, 0, 0, 0);
            }
            voce.LastWriteTime = ultimaModifica;

            using Stream destinazione = voce.Open();
            input.CopyTo(destinazione);
        }
    }
}
