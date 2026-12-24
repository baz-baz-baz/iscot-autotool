using System;
using System.IO;
using System.Security.Cryptography;
using PersonalAutomationTool.Shell.Infrastruttura;

namespace PersonalAutomationTool.Sites.ImcFiorenza
{
    /// <summary>
    /// Ciò che IMC Fiorenza riceve dalla versione precedente all'introduzione dei siti (AUDIT_SITI.md §7.7): soltanto il
    /// profilo del tecnico (<c>profilo_utente.json</c>), copiato nella sua cartella perché il "log in" sia lo stesso
    /// anche qui. Nient'altro: database, destinatari e configurazioni di Fiorenza non prendono nulla da lì.
    ///
    /// <para>
    /// Mai sopra un profilo già presente: da lì in poi è di Fiorenza, e può diventare diverso da quello di Milano. Copia su
    /// un temporaneo, confronto SHA-256 e rinomina, come per Milano; l'originale non si tocca. Lo archivia la migrazione dei
    /// siti, solo se anche questo passo è riuscito.
    /// </para>
    /// </summary>
    public static class MigrazioneFiorenza
    {
        /// <param name="radiceDati">La radice della cartella dati, dove la versione precedente teneva il profilo.</param>
        /// <param name="cartellaSito">La cartella di IMC Fiorenza.</param>
        /// <returns>Vero se il profilo è al suo posto, o non c'era nulla da copiare; falso se la copia non è riuscita.</returns>
        public static bool Esegui(string radiceDati, string cartellaSito)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(radiceDati);
            ArgumentException.ThrowIfNullOrWhiteSpace(cartellaSito);

            string origine = Path.Combine(radiceDati, ProfiloFiorenza.NomeFile);
            string arrivo = Path.Combine(cartellaSito, ProfiloFiorenza.NomeFile);
            if (File.Exists(arrivo) || !File.Exists(origine)) return true;

            string temporaneo = $"{arrivo}.migrazione-{Guid.NewGuid():N}.tmp";
            try
            {
                Directory.CreateDirectory(cartellaSito);
                File.Copy(origine, temporaneo);
                if (!string.Equals(Impronta(origine), Impronta(temporaneo), StringComparison.Ordinal))
                {
                    CrashReporter.RegistraAnomalia("IMC Fiorenza: la copia del profilo non corrisponde all'originale (impronta SHA-256 diversa), si riprova al prossimo avvio");
                    return false;
                }

                // overwrite: false — se nel frattempo il profilo è comparso, vince quello.
                File.Move(temporaneo, arrivo, overwrite: false);
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (File.Exists(arrivo)) return true;
                CrashReporter.RegistraAnomalia("IMC Fiorenza: profilo del tecnico non copiato nella cartella del sito, si riprova al prossimo avvio", ex);
                return false;
            }
            finally
            {
                try
                {
                    if (File.Exists(temporaneo)) File.Delete(temporaneo);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    CrashReporter.RegistraAnomalia($"IMC Fiorenza: temporaneo della copia del profilo non eliminato ({temporaneo})", ex);
                }
            }
        }

        private static string Impronta(string percorso)
        {
            using var flusso = new FileStream(percorso, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            return Convert.ToHexString(SHA256.HashData(flusso));
        }
    }
}
