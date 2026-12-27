using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using PersonalAutomationTool.Sites.ImcFiorenza.Componenti;
using PersonalAutomationTool.Sites.ImcFiorenza.Interventi;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Posta
{
    /// <summary>Una mail pronta da aprire in Outlook. La firma, fra corpo e coda, la mette Outlook: è quella del tecnico.</summary>
    /// <param name="Corpo">HTML prima della firma.</param>
    /// <param name="Coda">HTML dopo la firma.</param>
    /// <param name="Allegati">Percorsi completi.</param>
    public sealed record BozzaMail(string Oggetto, DestinatariMail Destinatari, string Corpo, string Coda, IReadOnlyList<string> Allegati)
    {
        /// <summary>I blocchi «style» di cui il corpo ha bisogno; vuoto se gli bastano quelli di Outlook.</summary>
        public string Stili { get; init; } = string.Empty;

        /// <summary>Corpo e coda dentro l'HTML che Outlook ha già preparato con la firma.</summary>
        public string ConFirma(string html)
        {
            int testa = html.IndexOf("</head>", StringComparison.OrdinalIgnoreCase);
            string corpo = testa < 0 ? Stili + Corpo : Corpo;
            if (testa >= 0) html = html.Insert(testa, Stili);
            int apertura = html.IndexOf("<body", StringComparison.OrdinalIgnoreCase);
            int inizio = apertura < 0 ? -1 : html.IndexOf('>', apertura);
            int fine = html.LastIndexOf("</body", StringComparison.OrdinalIgnoreCase);
            return inizio < 0 || fine < inizio
                ? $"<html><body>{corpo}{html}{Coda}</body></html>"
                : string.Concat(html.AsSpan(0, inizio + 1), corpo, html.AsSpan(inizio + 1, fine - inizio - 1), string.Concat(Coda, html.AsSpan(fine)));
        }
    }

    /// <summary>Una cella della tabella nella mail, con la sua intestazione: la stessa nella mail e nell'anteprima.</summary>
    public sealed record CellaMail(string Titolo, string Testo, bool Grassetto, int Larghezza);

    /// <summary>
    /// La mail «DDC &amp; Report» di Fiorenza, una per cabina: oggetto, saluto, tabella e ticket nella forma che il cantiere usa sempre. Gli apparati
    /// sostituiti seguono la descrizione dell'intervento, nella stessa cella: la tabella resta quella di sempre. Funzioni pure.
    /// </summary>
    public static class ComposizioneMail
    {
        private const string Carattere = "font-family:Tahoma,sans-serif";

        /// <summary>La riga della tabella, cella per cella.</summary>
        public static IReadOnlyList<CellaMail> Tabella(Intervento intervento, LavoroCabina lavoro)
        {
            ArgumentNullException.ThrowIfNull(intervento);
            ArgumentNullException.ThrowIfNull(lavoro);
            return
            [
                new("TRENO", NomiFiorenza.Treno(intervento.Tipo, lavoro.Treno), Grassetto: true, 200),
                new("CABINA", $"Cab-{lavoro.Cabina}", Grassetto: true, 200),
                new("AVARIA SEGNALATA", Avaria(intervento, lavoro), Grassetto: false, 380),
                new("DESCRIZIONE INTERVENTO", string.Join('\n', lavoro.Sostituzioni.Select(Componente).Prepend(intervento.Descrizione.Trim()).Where(r => r.Length > 0)), Grassetto: false, 380),
                new("TIPO DI INTERVENTO", intervento.TipoIntervento, Grassetto: true, 250),
            ];
        }

        /// <summary>Un apparato sostituito in una riga, con ciò che se ne sa; vuoto finché non lo si è scelto.</summary>
        internal static string Componente(Sostituzione s)
        {
            string nome = s.Apparato.Trim();
            if (nome.Length == 0) return string.Empty;
            if (s.PartNumber.Trim() == VoceComponente.SenzaCodice) return $"Componente: {nome}"; // non è un pezzo: PN e seriali non ci sono
            var dati = new[] { ("P/N", s.PartNumber), ("S/N rimosso", s.SerialRimosso), ("S/N installato", s.SerialInstallato), ("Rev.", s.Revisione) }.Where(d => d.Item2.Trim().Length > 0);
            return $"Componente sostituito: {string.Join(" - ", dati.Select(d => $"{d.Item1} {d.Item2.Trim()}").Prepend(nome))}";
        }

        public static BozzaMail Componi(Intervento intervento, LavoroCabina lavoro, DestinatariMail destinatari, IReadOnlyList<string> allegati, DateTime adesso)
        {
            ArgumentNullException.ThrowIfNull(intervento);
            ArgumentNullException.ThrowIfNull(lavoro);
            var html = new StringBuilder();
            html.Append(Paragrafo($"{Saluto(adesso)} (riferito all'ora di invio della presente Email)"))
                .Append("<br>")
                .Append(Paragrafo("Vi inoltro i file come da oggetto."))
                .Append("<br>")
                .Append("<table border=1 cellspacing=3 cellpadding=1 width=\"85%\" style=\"width:85%\"><tr>");
            var tabella = Tabella(intervento, lavoro);
            foreach (var cella in tabella)
                html.Append($"<td width={cella.Larghezza} style=\"background:#999999\"><b><i><span style=\"{Carattere};color:black\">{cella.Titolo}</span></i></b></td>");
            html.Append("</tr><tr>");
            foreach (var cella in tabella)
            {
                string testo = $"<span style=\"{Carattere}\">{Html(cella.Testo)}</span>";
                html.Append("<td>").Append(cella.Grassetto ? $"<b>{testo}</b>" : testo).Append("</td>");
            }
            html.Append("</tr></table><br>").Append(Paragrafo("Distinti Saluti."));

            string ticket = lavoro.Ticket.Length == 0 ? "N/D" : lavoro.Ticket;
            string coda = $"<p class=MsoNormal><span style=\"font-size:7.5pt;{Carattere}\">Ticket: {Html(ticket)}</span></p>";
            return new BozzaMail(NomiFiorenza.Oggetto(intervento, lavoro), destinatari, html.ToString(), coda, allegati);
        }

        /// <summary>Come la segnala il cliente: «Avviso N°=100001234567 Scadenza 12 mesi». Uguale nella mail e nel foglio di lavoro.</summary>
        public static string Avaria(Intervento intervento, LavoroCabina lavoro) =>
            $"{(lavoro.Avviso.Length == 0 ? string.Empty : $"Avviso N°={lavoro.Avviso} ")}{intervento.Avaria.Trim()}";

        internal static string Saluto(DateTime adesso) => adesso.Hour switch
        {
            < 5 => "Buona notte.",
            < 12 => "Buon giorno.",
            < 19 => "Buon pomeriggio.",
            _ => "Buonasera.",
        };

        private static string Paragrafo(string testo) => $"<p class=MsoNormal><span style=\"{Carattere}\">{Html(testo)}</span></p>";

        internal static string Html(string testo) => WebUtility.HtmlEncode(testo).ReplaceLineEndings("<br>");
    }

    /// <summary>Gli allegati di una mail, cercati da soli nella cartella del treno.</summary>
    /// <param name="Mancanti">Senza questi la mail non ha senso: il foglio di lavoro e la dichiarazione.</param>
    /// <param name="Avvisi">Ciò che il tecnico deve sapere prima di inviare.</param>
    public sealed record AllegatiMail(IReadOnlyList<string> File, IReadOnlyList<string> Mancanti, IReadOnlyList<string> Avvisi)
    {
        /// <summary>Tocca il disco: fuori dal thread UI.</summary>
        /// <param name="work">La cartella di lavoro.</param>
        public static AllegatiMail Cerca(Intervento intervento, LavoroCabina lavoro, string work)
        {
            List<string> file = [], mancanti = [], avvisi = [];
            string cartella = intervento.CartellaDi(lavoro);
            string cabina = $"Cab{lavoro.Cabina}";
            bool Aggiungi(string nome)
            {
                string percorso = Path.Combine(work, cartella, nome);
                if (!System.IO.File.Exists(percorso)) return false;
                if (!file.Contains(percorso, StringComparer.OrdinalIgnoreCase)) file.Add(percorso);
                return true;
            }

            string ddc = NomiFiorenza.Ddc(intervento, lavoro);
            if (!Aggiungi(ddc)) mancanti.Add("la dichiarazione di conformità");
            else if (DocumentiIntervento.SenzaFirma(intervento, Path.Combine(cartella, ddc), work))
                avvisi.Add($"La DDC di {cabina} non è ancora firmata");

            for (int n = 0; n < lavoro.Sostituzioni.Count; n++)
                if (!Aggiungi(NomiFiorenza.Nc(intervento, lavoro, n))) avvisi.Add($"Manca la NC di {cabina}" + (lavoro.Sostituzioni.Count == 1 ? string.Empty : $" {NomiFiorenza.RiferimentoNc(lavoro, n)}"));
            if (lavoro.OrdineDiLavoro is not { } ordine) avvisi.Add($"Manca l'OdL di {cabina}");
            else if (!Aggiungi(ordine)) avvisi.Add($"L'OdL di {cabina} non è più nella cartella del treno");
            else if (OrdiniInCartella.Problema(intervento, lavoro) is { } problema) avvisi.Add(problema);
            if (!Aggiungi(NomiFiorenza.Report(intervento, lavoro))) mancanti.Add("il foglio di lavoro (Report)");
            foreach (string altro in intervento.Allegati)
            {
                if (!Aggiungi(altro)) avvisi.Add($"«{altro}» non è più nella cartella del treno");
                else if (OrdineDiLavoro.SenzaSignificato(altro)) avvisi.Add($"«{altro}» si allega con un nome che non dice che cos'è");
            }
            return new AllegatiMail(file, mancanti, avvisi);
        }

        internal static string? ImprontaGenerata(Intervento intervento, string relativo) =>
            intervento.Generati.FirstOrDefault(g => string.Equals(g.Key, relativo, StringComparison.OrdinalIgnoreCase)).Value?.Impronta;

        /// <summary>SHA-256 del file; null se non si legge.</summary>
        internal static string? Impronta(string percorso)
        {
            try
            {
                using var flusso = new FileStream(percorso, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                return Convert.ToHexString(SHA256.HashData(flusso));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return null;
            }
        }
    }
}
