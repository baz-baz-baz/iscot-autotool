using System;
using System.IO;
using PersonalAutomationTool.Sites.ImcFiorenza.Posta;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Interventi
{
    /// <summary>I file che il tecnico aggiunge a un intervento: si copiano nella cartella del treno, l'originale resta dov'è.</summary>
    public static class FileIntervento
    {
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
            if (string.Equals(Path.GetFullPath(file), Path.GetFullPath(arrivo), StringComparison.OrdinalIgnoreCase)) return nome;
            if (File.Exists(arrivo))
                return AllegatiMail.Impronta(arrivo) is { } presente && presente == AllegatiMail.Impronta(file) ? nome
                    : throw new IOException($"nella cartella del treno c'è già un altro file con il nome «{nome}».");

            Directory.CreateDirectory(cartella);
            File.Copy(file, arrivo, overwrite: false);
            return nome;
        }
    }
}
