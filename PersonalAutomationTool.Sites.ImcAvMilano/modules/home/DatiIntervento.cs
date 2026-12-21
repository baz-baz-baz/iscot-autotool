using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.Naming;

namespace PersonalAutomationTool.Sites.ImcAvMilano.Modules.Home
{
    /// <summary>
    /// Che cosa dicono di un intervento i nomi delle sue sottocartelle SR LOG/DUMP (grammatica §5.1): la flotta, i
    /// ticket, le loco, il software, la data e il tecnico. È la riga dei fatti del dettaglio di Interventi
    /// (§6.1-septuagies-quater di PROJECT_MEMORY.md). Nessun accesso al disco: riceve i nomi già letti.
    /// </summary>
    public sealed record DatiIntervento(
        string Flotta,
        IReadOnlyList<string> Ticket,
        IReadOnlyList<string> Loco,
        string Software,
        string Data,
        string Tecnico)
    {
        /// <summary>Nessuna sottocartella riconosciuta.</summary>
        public static DatiIntervento Vuoti { get; } = new(string.Empty, [], [], string.Empty, string.Empty, string.Empty);

        /// <summary>Uguaglianza per contenuto: le liste di un record si confronterebbero per riferimento, e ogni ricarica dal disco ridisegnerebbe la voce.</summary>
        public bool Equals(DatiIntervento? other) =>
            other is not null
            && Flotta == other.Flotta && Software == other.Software && Data == other.Data && Tecnico == other.Tecnico
            && Ticket.SequenceEqual(other.Ticket) && Loco.SequenceEqual(other.Loco);

        public override int GetHashCode() => HashCode.Combine(Flotta, Software, Data, Tecnico, Ticket.Count, Loco.Count);

        /// <summary>Ticket separati da " · ", o "—".</summary>
        public string TicketTesto => Ticket.Count > 0 ? string.Join(" · ", Ticket) : "—";

        /// <summary>Loco separate da " · ", o "—".</summary>
        public string LocoTesto => Loco.Count > 0 ? string.Join(" · ", Loco) : "—";

        public string SoftwareTesto => Software.Length > 0 ? Software : "—";

        public string TecnicoTesto => Tecnico.Length > 0 ? Tecnico : "—";

        /// <summary>La data del nome (ddMMyy) scritta per esteso, "12/12/2026"; il valore grezzo se non è una data.</summary>
        public string DataTesto =>
            Data.Length == 0 ? "—"
            : DateTime.TryParseExact(Data, "ddMMyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var data)
                ? data.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)
                : Data;

        /// <summary>
        /// Ricava i dati dai nomi delle sottocartelle. Ticket e loco nell'ordine in cui compaiono la prima volta
        /// (le cartelle sono lette in ordine alfabetico, quindi la prima motrice viene prima), senza ripetizioni;
        /// software, data e tecnico dalla prima cartella riconosciuta. Il ticket segnaposto "SRX" resta escluso: non è
        /// un ticket vero. Un nome che non rispetta la grammatica viene ignorato.
        /// </summary>
        /// <param name="nomiSottocartelle">Nomi (non percorsi) delle sottocartelle della cartella madre.</param>
        /// <param name="tipiNoti">Tipi del database flotte, dal più lungo al più corto (vedi <see cref="LogDumpFolderName.TryParse"/>).</param>
        public static DatiIntervento DaNomi(IEnumerable<string> nomiSottocartelle, IReadOnlyList<string> tipiNoti)
        {
            ArgumentNullException.ThrowIfNull(nomiSottocartelle);
            ArgumentNullException.ThrowIfNull(tipiNoti);

            var letti = new List<LogDumpFolderName>();
            foreach (string nome in nomiSottocartelle.OrderBy(n => n, StringComparer.OrdinalIgnoreCase))
            {
                if (LogDumpFolderName.TryParse(nome, tipiNoti, out var info) && info is not null) letti.Add(info);
            }
            if (letti.Count == 0) return Vuoti;

            var ticket = letti.Select(l => "SR" + l.Ticket)
                .Where(t => !t.Equals("SRX", StringComparison.OrdinalIgnoreCase))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            var loco = letti.Select(l => l.Loco).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var primo = letti[0];
            return new DatiIntervento(primo.Tipo, ticket, loco, primo.Software, primo.Data, primo.Utente);
        }
    }
}
