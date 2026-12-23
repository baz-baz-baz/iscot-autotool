using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Documenti
{
    /// <summary>
    /// I modelli nella cartella «Blueprints». Si leggono e basta: il programma non ci scrive mai. Non stanno nel programma perché
    /// contengono nomi e numeri di telefono, e il codice è pubblico.
    /// </summary>
    internal static class ModelliBlueprints
    {
        /// <summary>Un file più grande non è un modulo: non lo si legge in memoria.</summary>
        private const long GrandezzaMassima = 20 * 1024 * 1024;

        internal sealed record Modello(string File, byte[] Contenuto);

        /// <summary>I file che corrispondono a <paramref name="filtro"/>, dal più recente, anche se sono aperti in un altro programma.</summary>
        public static IReadOnlyList<Modello> Leggi(string blueprints, string filtro, CancellationToken annullamento)
        {
            try
            {
                var modelli = new List<Modello>();
                foreach (var file in new DirectoryInfo(blueprints).GetFiles(filtro).OrderByDescending(f => f.LastWriteTimeUtc))
                {
                    annullamento.ThrowIfCancellationRequested();
                    if (file.Name.StartsWith("~$", StringComparison.Ordinal) || file.Length > GrandezzaMassima) continue; // il segnaposto di Excel aperto
                    using var stream = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    var contenuto = new byte[stream.Length];
                    stream.ReadExactly(contenuto);
                    modelli.Add(new Modello(file.FullName, contenuto));
                }
                return modelli;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new DocumentoException($"La cartella Blueprints non si riesce a leggere: {ex.Message}", causa: ex);
            }
        }

        /// <summary>Un nome di file dalle parti non vuote, senza i caratteri che Windows non accetta.</summary>
        public static string NomeFile(params string?[] parti)
        {
            var vietati = Path.GetInvalidFileNameChars();
            string nome = string.Join(" ", parti.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p!.Trim()));
            nome = string.Concat(nome.Select(c => vietati.Contains(c) ? '-' : c)).Trim(' ', '.');
            return nome.Length <= 120 ? nome : nome[..120].Trim(' ', '.');
        }
    }
}
