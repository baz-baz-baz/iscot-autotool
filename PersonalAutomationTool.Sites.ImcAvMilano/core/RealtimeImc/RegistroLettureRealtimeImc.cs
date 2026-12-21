using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using PersonalAutomationTool.Shell.Infrastruttura;

namespace PersonalAutomationTool.Sites.ImcAvMilano.Core.RealtimeImc
{
    /// <summary>
    /// Registro sintetico delle letture del tabulato, una riga per lettura, accanto al PDF nella cartella
    /// LOG &amp; DUMP: chi apre la cartella vede quando il tabulato è stato letto e con quale esito.
    ///
    /// <para>
    /// <b>Si scrive solo in coda a un file esistente.</b> Aggiungere righe cambia la data di modifica, non
    /// il nome: la sorveglianza di LOG &amp; DUMP (<see cref="AppWatcher"/>, che guarda solo nomi di file e
    /// cartelle) non se ne accorge, e HOME, CARTELLE, PDF ed EXCEL non si ricaricano a ogni lettura. Solo la
    /// creazione del file e la rotazione (oltre <see cref="DimensioneMassima"/>, cioè dopo settimane)
    /// producono un aggiornamento.
    /// </para>
    /// </summary>
    internal static class RegistroLettureRealtimeImc
    {
        public const string NomeFile = "REALTIME IMC AV Milano - letture.log";
        public const string NomeFilePrecedente = "REALTIME IMC AV Milano - letture.old.log";

        /// <summary>Oltre questa dimensione il registro diventa <see cref="NomeFilePrecedente"/> e ne riparte uno nuovo.</summary>
        internal const long DimensioneMassima = 256 * 1024;

        /// <summary>Aggiunge <paramref name="riga"/> al registro in <paramref name="cartella"/>. Non lancia: un registro non scrivibile non deve fermare la lettura.</summary>
        public static void Scrivi(string cartella, string riga)
        {
            string percorso = Path.Combine(cartella, NomeFile);
            try
            {
                var info = new FileInfo(percorso);
                if (info.Exists && info.Length > DimensioneMassima)
                    File.Move(percorso, Path.Combine(cartella, NomeFilePrecedente), overwrite: true);

                // Condivisione ampia: il registro può essere aperto in un editor mentre lo si scrive.
                // UTF-8 con BOM: senza, il Blocco note dei Windows meno recenti mostra "Â·" e "Ã¨" al posto di
                // "·" ed "è". StreamWriter scrive il BOM solo a inizio file, cioè alla creazione.
                using var flusso = new FileStream(percorso, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
                using var scrittore = new StreamWriter(flusso, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
                scrittore.WriteLine(riga);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                AnomalieMilano.Registra($"REALTIME IMC: registro delle letture non scritto in '{cartella}'", ex);
            }
        }

        /// <summary>
        /// Es. "2026-12-02 12:30:05 · REALTIME IMC AV Milano.pdf del 02/12 12:29:58 · 7 ingressi (2 arrivati),
        /// 5 uscite (1 uscito) · 10 treni · impronta 3F2A9C01B7D4". L'impronta distingue due versioni del file
        /// salvate nello stesso minuto.
        /// </summary>
        public static string RigaLettura(TabulatoRealtimeImc tabulato)
        {
            int ingressi = tabulato.Ingressi.Count();
            int arrivati = tabulato.Ingressi.Count(r => r.Stato == StatoMovimento.Arrivato);
            int uscite = tabulato.Righe.Count - ingressi;
            int usciti = tabulato.Uscite.Count(r => r.Stato == StatoMovimento.Uscito);
            return string.Create(CultureInfo.InvariantCulture,
                $"{tabulato.LettoAlle:yyyy-MM-dd HH:mm:ss} · {tabulato.NomeFile} del {tabulato.UltimaModificaFile:dd/MM HH:mm:ss} · " +
                $"{ingressi} {(ingressi == 1 ? "ingresso" : "ingressi")} ({arrivati} {(arrivati == 1 ? "arrivato" : "arrivati")}), " +
                $"{uscite} {(uscite == 1 ? "uscita" : "uscite")} ({usciti} {(usciti == 1 ? "uscito" : "usciti")}) · " +
                $"{tabulato.Materiali.Count} {(tabulato.Materiali.Count == 1 ? "treno" : "treni")} · impronta {tabulato.Impronta[..12]}");
        }

        /// <summary>
        /// Riga per una lettura non riuscita: il motivo in parole semplici e cosa resta valido. Il dettaglio tecnico
        /// va nel log degli errori, non qui.
        /// </summary>
        /// <param name="precedente">L'ultimo tabulato letto bene, che resta quello in uso; <see langword="null"/> se nessuno.</param>
        public static string RigaErrore(DateTimeOffset quando, string nomeFile, Exception errore, TabulatoRealtimeImc? precedente)
        {
            string resta = precedente is null
                ? "Nessun tabulato disponibile finché il file non viene letto."
                : string.Create(CultureInfo.InvariantCulture, $"Resta valido il tabulato letto il {precedente.LettoAlle:dd/MM} alle {precedente.LettoAlle:HH:mm:ss}.");
            return string.Create(CultureInfo.InvariantCulture,
                $"{quando:yyyy-MM-dd HH:mm:ss} · {nomeFile} · NON LETTO: {Motivo(errore)}. {resta}");
        }

        /// <summary>Il motivo di una lettura non riuscita, per chi apre il registro (non per chi fa diagnostica).</summary>
        internal static string Motivo(Exception errore) => errore switch
        {
            TabulatoNonRiconosciutoException =>
                "il PDF non contiene le tabelle del tabulato (intestazioni SERV ed ETR): è un altro documento o l'impaginazione è cambiata",
            UnauthorizedAccessException => "accesso al file negato (permessi della cartella)",
            IOException io when EBloccato(io) =>
                "il file è bloccato da un altro programma; sarà riletto alla prossima modifica o al prossimo avvio",
            FileNotFoundException or DirectoryNotFoundException => "il file è sparito durante la lettura",
            IOException io => $"errore di lettura del disco ({io.Message.TrimEnd('.', ' ')})",
            _ => "il PDF è danneggiato o incompleto (forse ancora in scrittura); sarà riletto alla prossima modifica",
        };

        /// <summary>ERROR_SHARING_VIOLATION o ERROR_LOCK_VIOLATION: un altro programma tiene il file aperto in esclusiva.</summary>
        private static bool EBloccato(IOException errore) => (errore.HResult & 0xFFFF) is 32 or 33;
    }
}
