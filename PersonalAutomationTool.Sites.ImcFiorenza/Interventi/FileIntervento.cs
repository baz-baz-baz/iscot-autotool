using System;
using System.IO;
using PersonalAutomationTool.Sites.ImcFiorenza.Lavoro;
using PersonalAutomationTool.Sites.ImcFiorenza.Posta;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Interventi
{
    /// <summary>I file che il tecnico aggiunge a un intervento: si copiano nella cartella del treno, l'originale resta dov'è.</summary>
    public static class FileIntervento
    {
        /// <summary>
        /// Copia l'ordine di lavoro nella cartella con il nome che ha nelle mail; se la scansione è già lì, le cambia nome. Un ordine diverso che aveva
        /// quel nome (una scansione rifatta) resta accanto, come «… - precedente.pdf». Fuori dal thread UI.
        /// </summary>
        /// <param name="diUnAltra">Il file è già l'ordine di un'altra cabina: se ne fa una copia, così resta anche a quella.</param>
        /// <returns>Il nome dato a quello di prima; null se non c'era.</returns>
        /// <exception cref="IOException">Non copiato: ciò che c'era è rimasto com'era. Il messaggio nomina il file che non si lascia toccare, che può essere quello di prima.</exception>
        /// <exception cref="UnauthorizedAccessException">Permessi mancanti.</exception>
        public static string? MettiOrdine(string file, string cartella, string nome, bool diUnAltra = false)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(file);
            ArgumentException.ThrowIfNullOrWhiteSpace(cartella);
            string arrivo = Path.Combine(cartella, nome);
            if (Stesso(file, arrivo))
            {
                if (Path.GetFileName(file) != nome) File.Move(file, arrivo); // cambiano solo le maiuscole
                return null;
            }
            bool giaQui = !diUnAltra && Stesso(Path.GetDirectoryName(Path.GetFullPath(file))!, cartella);
            if (File.Exists(arrivo) && AllegatiMail.Impronta(arrivo) is { } presente && presente == AllegatiMail.Impronta(file)) return null;

            Directory.CreateDirectory(cartella);
            // Prima la copia intera, poi i nomi: se qualcosa non riesce, l'ordine di prima è ancora al suo posto.
            string nuovo = giaQui ? file : Path.Combine(cartella, $"{Guid.NewGuid():N}.tmp");
            string? daParte = null;
            try
            {
                if (!giaQui) Su(file, () => File.Copy(file, nuovo));
                if (File.Exists(arrivo))
                {
                    string libero = Libero(cartella, nome);
                    Su(arrivo, () => File.Move(arrivo, Path.Combine(cartella, libero)));
                    daParte = libero;
                }
                try { Su(file, () => File.Move(nuovo, arrivo)); }
                catch when (daParte is not null)
                {
                    File.Move(Path.Combine(cartella, daParte), arrivo);
                    throw;
                }
            }
            finally
            {
                if (!giaQui && File.Exists(nuovo)) File.Delete(nuovo);
            }
            return daParte;
        }

        /// <summary>L'errore di Windows non dice sempre quale file: qui se ne toccano due, e al tecnico va detto quale chiudere.</summary>
        private static void Su(string file, Action lavoro)
        {
            try { lavoro(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { throw new IOException(ErroreDiFile.Spiega(ex, Path.GetFileName(file)), ex); }
        }

        private static bool Stesso(string uno, string altro) => string.Equals(Path.GetFullPath(uno), Path.GetFullPath(altro), StringComparison.OrdinalIgnoreCase);

        /// <summary>«OdL … CAB1 - precedente.pdf», o «- precedente 2» se c'è già.</summary>
        private static string Libero(string cartella, string nome)
        {
            for (int n = 1; ; n++)
            {
                string libero = $"{Path.GetFileNameWithoutExtension(nome)} - precedente{(n == 1 ? string.Empty : $" {n}")}{Path.GetExtension(nome)}";
                if (!File.Exists(Path.Combine(cartella, libero))) return libero;
            }
        }

        /// <summary>
        /// Copia un file nella cartella, con il suo nome. Se c'è già identico non fa nulla; se c'è un altro file con quel nome non lo tocca. Fuori dal
        /// thread UI.
        /// </summary>
        /// <returns>Il nome del file nella cartella.</returns>
        /// <exception cref="IOException">Non copiato, o c'è già un file diverso con lo stesso nome.</exception>
        /// <exception cref="UnauthorizedAccessException">Permessi mancanti.</exception>
        public static string Copia(string file, string cartella)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(file);
            ArgumentException.ThrowIfNullOrWhiteSpace(cartella);
            string nome = Path.GetFileName(file), arrivo = Path.Combine(cartella, nome);
            if (Stesso(file, arrivo)) return nome;
            if (File.Exists(arrivo))
                return AllegatiMail.Impronta(arrivo) is { } presente && presente == AllegatiMail.Impronta(file) ? nome
                    : throw new IOException($"nella cartella del treno c'è già un altro file con il nome «{nome}».");

            Directory.CreateDirectory(cartella);
            File.Copy(file, arrivo, overwrite: false);
            return nome;
        }
    }
}
