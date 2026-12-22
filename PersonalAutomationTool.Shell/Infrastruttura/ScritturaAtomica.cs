using System;
using System.IO;
using System.Threading;

namespace PersonalAutomationTool.Shell.Infrastruttura
{
    /// <summary>
    /// Sostituisce un file in un colpo solo: il contenuto va in un temporaneo accanto, che prende il posto dell'originale solo
    /// a scrittura finita. Chi legge vede la versione di prima o quella nuova, mai una a metà, neanche dopo uno spegnimento.
    /// </summary>
    public static class ScritturaAtomica
    {
        private const int Tentativi = 8;

        /// <exception cref="IOException">Non scritto: l'originale è rimasto com'era.</exception>
        /// <exception cref="UnauthorizedAccessException">Non scritto: l'originale è rimasto com'era.</exception>
        public static void Scrivi(string percorso, ReadOnlySpan<byte> contenuto)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(percorso);
            if (Path.GetDirectoryName(percorso) is { Length: > 0 } cartella) Directory.CreateDirectory(cartella);

            string temporaneo = $"{percorso}.{Guid.NewGuid():N}.tmp";
            try
            {
                using (var file = new FileStream(temporaneo, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    file.Write(contenuto);
                    file.Flush(flushToDisk: true);
                }

                for (int tentativo = 1; ; tentativo++)
                {
                    try
                    {
                        File.Move(temporaneo, percorso, overwrite: true);
                        return;
                    }
                    catch (Exception ex) when (tentativo < Tentativi && ex is (IOException or UnauthorizedAccessException) && File.Exists(percorso))
                    {
                        // Windows non sostituisce un file aperto, nemmeno in sola lettura. Una lettura dura millisecondi: si
                        // riprova per meno di un secondo in tutto.
                        Thread.Sleep(25 * tentativo);
                    }
                }
            }
            catch
            {
                try { File.Delete(temporaneo); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                throw;
            }
        }
    }
}
