using System;
using System.Collections.Generic;
using System.IO;
using PersonalAutomationTool.Sites.ImcAvMilano.Core;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.Attivita;
using PersonalAutomationTool.Sites.ImcAvMilano.Modules.Pdf.Models;
using PersonalAutomationTool.Sites.ImcAvMilano;

namespace PersonalAutomationTool.Sites.ImcAvMilano.Modules.Pdf
{
    /// <summary>
    /// La rinomina dei PDF di un intervento, fuori dalla UI: la usa la scheda "File e PDF" di Interventi
    /// (§6.1-septuagies-quater di PROJECT_MEMORY.md). La decisione resta in <see cref="PdfRenamePlanner"/>; qui ci
    /// sono le letture che le servono (tipi noti, pagine dei PDF) e l'esecuzione, com'erano nella vecchia pagina PDF.
    /// </summary>
    public static class RinominaPdf
    {
        /// <summary>
        /// I tipi noti del database flotte, dal più lungo al più corto (l'ordine che serve a
        /// <c>LogDumpFolderName.TryParse</c> per distinguere "ETR1000 I-F" da "ETR1000"). Dalla cache in memoria.
        /// </summary>
        public static IReadOnlyList<string> TipiNoti() => FlotteCache.GetDistinctTipiOrderByLengthDesc();

        /// <summary>
        /// Pagine di un PDF. Illeggibile: <see cref="int.MaxValue"/>, così non viene preso per il più corto (che
        /// diventerebbe NdL al posto del FL). Apre il file: fuori dal thread UI.
        /// </summary>
        public static int ContaPagine(string pdfPath)
        {
            try
            {
                System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
                using var document = PdfSharp.Pdf.IO.PdfReader.Open(pdfPath, PdfSharp.Pdf.IO.PdfDocumentOpenMode.Import);
                return document.PageCount;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Errore lettura pagine PDF {pdfPath}: {ex.Message}");
                return int.MaxValue;
            }
        }

        /// <summary>
        /// Esegue un piano pronto: ogni file passa prima da un nome temporaneo e poi da quello definitivo (due nomi
        /// del piano possono scambiarsi), poi la rinomina va nello storico di "Annulla ultima rinomina" e nelle
        /// attività recenti. Come nella vecchia pagina PDF, non chiede conferma: il tecnico vede i nuovi nomi prima
        /// di premere il pulsante, e la difesa contro un errore resta l'annullamento.
        /// </summary>
        /// <param name="avanzamento">Passo fatto e passi totali, per la barra d'attesa; facoltativo.</param>
        public static void Esegui(PdfRenamePlan piano, string nomeIntervento, Action<int, int>? avanzamento = null)
        {
            ArgumentNullException.ThrowIfNull(piano);
            if (piano.Outcome != PdfRenameOutcome.Ready) return;

            // Operazione su file di IMC AV Milano: finché non finisce, il cantiere non si cambia (AUDIT_SITI.md §7.5).
            using var operazione = OperazioniMilano.Segna("rinomina dei PDF");

            var tempOps = new List<(string Old, string Temp, string New)>();
            foreach (var (oldPath, newPath) in piano.MoveOperations)
            {
                string tempPath = string.Concat(newPath, ".tmp", Guid.NewGuid().ToString().AsSpan(0, 8));
                tempOps.Add((oldPath, tempPath, newPath));
            }

            int totalSteps = tempOps.Count * 2;
            int step = 0;
            foreach (var (oldPath, tempPath, _) in tempOps)
            {
                File.Move(oldPath, tempPath);
                avanzamento?.Invoke(++step, totalSteps);
            }
            foreach (var (_, tempPath, newPath) in tempOps)
            {
                if (File.Exists(newPath)) File.Delete(newPath);
                File.Move(tempPath, newPath);
                avanzamento?.Invoke(++step, totalSteps);
            }

            // Storico inverso per l'annulla: solo dopo che entrambe le fasi sono andate a buon fine, con i percorsi
            // finali del piano (non quelli temporanei).
            RenamerLog.RecordBatch(RenameBatchKind.PdfRename, piano.MoveOperations);
            int rinominati = piano.MoveOperations.Count;
            RegistroAttivita.Predefinito.Registra(TipoAttivita.Pdf, rinominati == 1 ? "1 PDF rinominato" : $"{rinominati} PDF rinominati", nomeIntervento);
        }

        /// <summary>Il contenuto di primo livello di una cartella madre, nella forma che serve al piano.</summary>
        public static TrainCardModel LeggiCartella(string cartellaMadre, bool prefissoNd)
        {
            var card = new TrainCardModel
            {
                Title = Path.GetFileName(cartellaMadre),
                FullPath = cartellaMadre,
                IsND = prefissoNd,
            };

            foreach (string sub in Directory.GetDirectories(cartellaMadre))
            {
                card.Children.Add(new FolderItemModel { Name = Path.GetFileName(sub), FullPath = sub, IsDirectory = true });
            }
            foreach (string file in Directory.GetFiles(cartellaMadre))
            {
                card.Children.Add(new FolderItemModel
                {
                    Name = Path.GetFileName(file),
                    FullPath = file,
                    IsDirectory = false,
                    Extension = Path.GetExtension(file).ToLowerInvariant(),
                });
            }

            return card;
        }
    }
}
