using System;
using System.IO;
using PersonalAutomationTool.Shell.Infrastruttura;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Lavoro
{
    /// <summary>Un errore su un file detto al tecnico, in italiano: quelli di .NET sono in inglese.</summary>
    internal static class ErroreDiFile
    {
        private const int DiscoPieno = 112, SpazioEsaurito = 39; // ERROR_DISK_FULL, ERROR_HANDLE_DISK_FULL

        /// <summary>Che cosa è successo e, se si può, che cosa fare. Da mettere dopo i due punti, senza punto finale.</summary>
        public static string Spiega(Exception errore)
        {
            string file = NomeFile(errore.Message) is { } nome ? $"«{nome}»" : "un file";
            return errore switch
            {
                IOException when FileOperationRetry.IsSharingViolation(errore) => $"{file} è in uso in un altro programma. Chiudilo e riprova",
                IOException when (errore.HResult & 0xFFFF) is DiscoPieno or SpazioEsaurito => "sul disco non c'è abbastanza spazio",
                FileNotFoundException => $"{file} è sparito nel frattempo",
                DirectoryNotFoundException => "la cartella non c'è più",
                PathTooLongException => $"il percorso di {file} è troppo lungo",
                UnauthorizedAccessException => $"Windows non permette di leggere o scrivere {file}. Se è aperto in un altro programma, chiudilo e riprova",
                _ => $"errore di lettura o scrittura ({errore.Message.TrimEnd('.', ' ')})",
            };
        }

        /// <summary>Il nome del file, che .NET scrive nel messaggio fra apici semplici con tutto il percorso.</summary>
        private static string? NomeFile(string messaggio)
        {
            int inizio = messaggio.IndexOf('\''), fine = messaggio.LastIndexOf('\'');
            return fine > inizio + 1 && Path.GetFileName(messaggio[(inizio + 1)..fine]) is { Length: > 0 } nome ? nome : null;
        }
    }
}
