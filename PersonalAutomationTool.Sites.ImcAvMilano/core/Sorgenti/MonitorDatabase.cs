using System;
using System.Buffers.Binary;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.Eventi;
using PersonalAutomationTool.Shell.Infrastruttura;

namespace PersonalAutomationTool.Sites.ImcAvMilano.Core.Sorgenti
{
    /// <summary>
    /// Rileva in tempo reale le modifiche ai database SQLite dell'applicazione, fatte da qui o da un altro
    /// programma, e le pubblica come <see cref="DatabaseModificato"/> (§6.1-quinquagies di
    /// PROJECT_MEMORY.md). Nessuna query ciclica e nessuna connessione tenuta aperta.
    ///
    /// <para>
    /// <b>Come.</b> Un watcher sulla cartella dei database segnala scritture sul file <c>.db</c> e sui suoi
    /// file collaterali (<c>-journal</c>, <c>-wal</c>, <c>-shm</c>). Dopo 300 ms di silenzio si calcola la
    /// <b>firma</b> del database: l'impronta SHA-256 del suo contenuto, letto con condivisione totale (nessun
    /// lock per chi scrive), più dimensione e data del <c>-wal</c> se c'è. Solo se la firma è cambiata
    /// l'evento parte: un file toccato senza modificarne i dati (antivirus, backup, indicizzatore) non produce
    /// nulla. I database dell'app sono di poche decine di KB: l'impronta costa meno di un millisecondo; oltre
    /// <see cref="DimensioneMassimaImpronta"/> si ripiega su contatore delle modifiche, dimensione e data.
    /// </para>
    ///
    /// <para>
    /// <b>Perché il contenuto e non il "file change counter" dell'intestazione.</b> È stata la prima scelta,
    /// e la prova sull'app reale l'ha smentita: <c>train_software.db</c> è in modalità <b>WAL</b>, dove SQLite
    /// non incrementa quel contatore, e alla chiusura dell'ultima connessione riversa il <c>-wal</c> nel file
    /// principale e lo cancella. Una riga aggiunta da DB Browser lasciava quindi contatore, dimensione e
    /// <c>-wal</c> (assente prima e dopo) identici: nessun evento. L'impronta del contenuto vale per
    /// entrambe le modalità.
    /// </para>
    ///
    /// <para>
    /// <b>Perché non <c>PRAGMA data_version</c>.</b> Quel valore ha senso solo confrontato su una stessa
    /// connessione tenuta aperta per tutta la sessione: un handle permanente sul file, che senza
    /// <c>FILE_SHARE_DELETE</c> impedirebbe a chiunque di sostituirlo o rinominarlo (il seed allineato
    /// all'avvio, un tecnico che ripristina una copia). L'impronta dice la stessa cosa leggendo il file con
    /// condivisione totale e chiudendolo subito.
    /// </para>
    /// </summary>
    public static class MonitorDatabase
    {
        private static readonly TimeSpan Ritardo = TimeSpan.FromMilliseconds(300);

        private static readonly string[] SuffissiCollaterali = ["-journal", "-wal", "-shm"];

        private static readonly byte[] IntestazioneSqlite = Encoding.ASCII.GetBytes("SQLite format 3\0");

        private static readonly object _lock = new();
        private static SorveglianzaConFirma? _sorveglianza;

        /// <summary>Avvia la sorveglianza di <paramref name="cartella"/>. Tocca il disco: fuori dal thread UI.</summary>
        public static void Avvia(string cartella, EventBus bus)
        {
            ArgumentNullException.ThrowIfNull(bus);

            var sorveglianza = new SorveglianzaConFirma(
                cartella,
                ChiaveLogica,
                nome => Firma(Path.Combine(cartella, nome)),
                nome => bus.Pubblica(new DatabaseModificato(nome)),
                Ritardo,
                "Sorveglianza database");

            lock (_lock)
            {
                _sorveglianza?.Dispose();
                _sorveglianza = sorveglianza;
            }

            sorveglianza.Avvia();
        }

        /// <summary>Ferma la sorveglianza. Idempotente.</summary>
        public static void Ferma()
        {
            lock (_lock)
            {
                _sorveglianza?.Dispose();
                _sorveglianza = null;
            }
        }

        /// <summary>
        /// Il database a cui appartiene un file della cartella: <c>x.db</c> per <c>x.db</c>, <c>x.db-wal</c>,
        /// <c>x.db-journal</c>, <c>x.db-shm</c>; <see langword="null"/> per tutto il resto.
        /// </summary>
        internal static string? ChiaveLogica(string nomeFile)
        {
            foreach (string suffisso in SuffissiCollaterali)
            {
                if (nomeFile.EndsWith(suffisso, StringComparison.OrdinalIgnoreCase))
                {
                    nomeFile = nomeFile[..^suffisso.Length];
                    break;
                }
            }

            return nomeFile.EndsWith(".db", StringComparison.OrdinalIgnoreCase) ? nomeFile : null;
        }

        /// <summary>Oltre questa dimensione la firma non legge tutto il file (vedi la classe).</summary>
        internal const long DimensioneMassimaImpronta = 64L * 1024 * 1024;

        /// <summary>
        /// Firma del database in <paramref name="percorso"/>: impronta del contenuto (o, per un file enorme,
        /// contatore delle modifiche, dimensione e data), più dimensione e data del <c>-wal</c>.
        /// <c>"assente"</c> se il database non esiste; <see langword="null"/> se non si è riusciti a leggerlo
        /// (si riproverà al prossimo evento).
        /// </summary>
        internal static string? Firma(string percorso)
        {
            var firma = new StringBuilder();
            try
            {
                if (!File.Exists(percorso)) return "assente";

                using (var file = new FileStream(percorso, FileMode.Open, FileAccess.Read,
                           FileShare.ReadWrite | FileShare.Delete, bufferSize: 64 * 1024, FileOptions.SequentialScan))
                {
                    if (file.Length <= DimensioneMassimaImpronta)
                    {
                        firma.Append(Convert.ToHexString(SHA256.HashData(file)));
                    }
                    else
                    {
                        Span<byte> intestazione = stackalloc byte[100];
                        int letti = file.ReadAtLeast(intestazione, intestazione.Length, throwOnEndOfStream: false);

                        uint contatore = letti >= 28 && intestazione[..IntestazioneSqlite.Length].SequenceEqual(IntestazioneSqlite)
                            ? BinaryPrimitives.ReadUInt32BigEndian(intestazione[24..])
                            : 0;

                        firma.Append(contatore).Append('|').Append(file.Length)
                             .Append('|').Append(File.GetLastWriteTimeUtc(percorso).Ticks);
                    }
                }

                var wal = new FileInfo(percorso + "-wal");
                if (wal.Exists) firma.Append("|wal:").Append(wal.Length).Append(':').Append(wal.LastWriteTimeUtc.Ticks);

                return firma.ToString();
            }
            catch (FileNotFoundException)
            {
                return "assente";
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return null;
            }
        }
    }
}
