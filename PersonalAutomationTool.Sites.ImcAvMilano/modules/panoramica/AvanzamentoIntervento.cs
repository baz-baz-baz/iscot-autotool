using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using PersonalAutomationTool.Sites.ImcAvMilano.Modules.Home;

namespace PersonalAutomationTool.Sites.ImcAvMilano.Modules.Panoramica
{
    /// <summary>Com'è un passo dell'intervento: il colore della tacca in "Avanzamento".</summary>
    public enum StatoPasso
    {
        DaFare,
        Parziale,
        Fatto,
    }

    /// <summary>Un passo dell'intervento ricavato dai file della cartella madre.</summary>
    /// <param name="Nome">"PDF rinominati".</param>
    /// <param name="Dettaglio">"2 da rinominare": per il suggerimento della tacca.</param>
    /// <param name="Prossimo">Il passo detto come cosa da fare, per "Prossimo passo": "Rinominare i PDF".</param>
    public sealed record PassoIntervento(string Nome, StatoPasso Stato, string Dettaglio, string Prossimo);

    /// <summary>Ciò che serve della cartella madre di un intervento: nomi delle sottocartelle SR e dei file.</summary>
    /// <param name="CartelleSr">Sottocartelle "SR… LOG …" e "SR… DUMP …", solo il nome.</param>
    /// <param name="File">File direttamente nella cartella madre, solo il nome.</param>
    public sealed record ContenutoCartellaMadre(IReadOnlyList<string> CartelleSr, IReadOnlyList<string> File);

    /// <summary>
    /// Avanzamento di un intervento (Panoramica, §6.1-sexagies-septies di PROJECT_MEMORY.md): solo ciò che i file della
    /// cartella madre dicono davvero. Il Report Interventi non lascia traccia nella cartella e non è fra i passi.
    /// </summary>
    public sealed partial record AvanzamentoIntervento(IReadOnlyList<PassoIntervento> Passi, IReadOnlyList<string> Ticket,
        int ZipPresenti, int ZipDaInviare)
    {
        public int Completati => Passi.Count(p => p.Stato == StatoPasso.Fatto);

        /// <summary>Il primo passo non ancora fatto; <see langword="null"/> se l'intervento è completo.</summary>
        public PassoIntervento? Prossimo => Passi.FirstOrDefault(p => p.Stato != StatoPasso.Fatto);

        /// <summary>
        /// I passi dai nomi dei file. Funzione pura.
        /// </summary>
        /// <param name="zipSulServer">Nomi dei file che il registro di "LOG e DUMP in rete" dà come presenti sul server.</param>
        public static AvanzamentoIntervento Calcola(ContenutoCartellaMadre contenuto, IReadOnlySet<string> zipSulServer)
        {
            ArgumentNullException.ThrowIfNull(contenuto);
            ArgumentNullException.ThrowIfNull(zipSulServer);

            var cartelle = contenuto.CartelleSr;
            var file = new HashSet<string>(contenuto.File, StringComparer.OrdinalIgnoreCase);
            int n = cartelle.Count;

            var passi = new List<PassoIntervento>
            {
                n switch
                {
                    0 => new PassoIntervento("Cartelle", StatoPasso.DaFare, "Nessuna cartella SR LOG o DUMP", "Creare le cartelle LOG e DUMP"),
                    1 => new PassoIntervento("Cartelle", StatoPasso.Fatto, "1 cartella", ""),
                    _ => new PassoIntervento("Cartelle", StatoPasso.Fatto, $"{n} cartelle", ""),
                },
            };

            var pdf = contenuto.File.Where(f => string.Equals(Path.GetExtension(f), ".pdf", StringComparison.OrdinalIgnoreCase)).ToList();
            int daRinominare = pdf.Count(p => !PdfRinominatoRegex().IsMatch(p));
            passi.Add(pdf.Count == 0
                ? new PassoIntervento("PDF rinominati", StatoPasso.DaFare, "Nessun PDF nella cartella", "Salvare e rinominare i PDF")
                : daRinominare == 0
                    ? new PassoIntervento("PDF rinominati", StatoPasso.Fatto, pdf.Count == 1 ? "1 rinominato" : $"{pdf.Count} rinominati", "")
                    : new PassoIntervento("PDF rinominati", StatoPasso.DaFare,
                        daRinominare == 1 ? "1 da rinominare" : $"{daRinominare} da rinominare", "Rinominare i PDF"));

            // info_ticket.json: lo scrive Email (Chiusura ticket e scadenze) con i dati compilati.
            passi.Add(file.Contains("info_ticket.json")
                ? new PassoIntervento("Email", StatoPasso.Fatto, "Dati del ticket compilati", "")
                : new PassoIntervento("Email", StatoPasso.DaFare, "Dati del ticket da compilare", "Compilare l'email"));

            var zipAttesi = cartelle.Select(c => c + ".zip").ToList();
            int zipPresenti = zipAttesi.Count(file.Contains);
            passi.Add(Conteggio("Archivio ZIP", zipPresenti, n, "Tutte archiviate", "Da creare", "Creare gli ZIP"));

            int inviati = zipAttesi.Count(z => file.Contains(z) && zipSulServer.Contains(z));
            passi.Add(Conteggio("Inviato in rete", inviati, n, "Tutti inviati", "Da inviare", "Inviare in rete"));

            // Tutti gli .zip della cartella, anche con nomi non standard: sono quelli che "LOG e DUMP in rete" invia.
            int zipDaInviare = contenuto.File.Count(f =>
                string.Equals(Path.GetExtension(f), ".zip", StringComparison.OrdinalIgnoreCase) && !zipSulServer.Contains(f));

            var ticket = cartelle
                .Select(c => TicketRegex().Match(c))
                .Where(m => m.Success)
                .Select(m => "SR" + m.Groups[1].Value)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            return new AvanzamentoIntervento(passi, ticket, zipPresenti, zipDaInviare);
        }

        private static PassoIntervento Conteggio(string nome, int fatti, int totale, string tutti, string nessuno, string prossimo) =>
            totale > 0 && fatti == totale ? new PassoIntervento(nome, StatoPasso.Fatto, tutti, "")
            : fatti > 0 ? new PassoIntervento(nome, StatoPasso.Parziale, $"{fatti} di {totale}", prossimo)
            : new PassoIntervento(nome, StatoPasso.DaFare, nessuno, prossimo);

        /// <summary>
        /// Legge la cartella madre: nomi delle sottocartelle SR LOG/DUMP e dei file. Cartella sparita o illeggibile:
        /// <see langword="null"/>, mai un'eccezione. Fuori dal thread UI.
        /// </summary>
        public static ContenutoCartellaMadre? Leggi(string cartellaMadre)
        {
            try
            {
                var cartelle = LogDumpZipArchiver.TrovaCartelleDaArchiviare(cartellaMadre)
                    .Select(Path.GetFileName).OfType<string>().ToList();
                var file = Directory.EnumerateFiles(cartellaMadre, "*", SearchOption.TopDirectoryOnly)
                    .Select(Path.GetFileName).OfType<string>().ToList();
                return new ContenutoCartellaMadre(cartelle, file);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                System.Diagnostics.Debug.WriteLine($"Panoramica: cartella non leggibile: {ex.Message}");
                return null;
            }
        }

        /// <summary>Nome dato da "File e PDF" (PdfRenamePlanner): FL, ND FL, NdL, NC o Checklist, poi "IMC AV Milano".</summary>
        [GeneratedRegex(@"^(ND FL|FL|NdL|NC|Checklist) .* IMC AV Milano ", RegexOptions.CultureInvariant)]
        private static partial Regex PdfRinominatoRegex();

        [GeneratedRegex(@"^SR(\d+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
        private static partial Regex TicketRegex();
    }
}
