using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Interventi
{
    /// <summary>Un ticket, e la cabina del treno su cui si lavora.</summary>
    /// <param name="Ticket">Il numero, senza «SR».</param>
    /// <param name="Treno">Il numero del treno: com'è nel database, o com'è stato scritto se nel database non c'è.</param>
    /// <param name="Cabina">«1» o «2»; vuota se non è ancora stata scelta.</param>
    /// <param name="NelDatabase">Il treno è nel database del cantiere.</param>
    /// <param name="Software">Il software di quel treno; vuoto se non si conosce.</param>
    public sealed record TicketIntervento(string Ticket, string Treno, string Cabina, bool NelDatabase, string Software);

    /// <summary>Tutto ciò che serve per dare un nome alle cartelle di un nuovo intervento.</summary>
    /// <param name="Tipo">Il tipo com'è nel database, es. «ETR521-S1»; nei nomi diventa la sigla di <see cref="PianoIntervento.Sigla"/>.</param>
    /// <param name="Secondo">Il secondo ticket, dello stesso treno o di un altro dello stesso tipo; null se non c'è.</param>
    public sealed record DatiIntervento(string Tipo, TicketIntervento Primo, TicketIntervento? Secondo, string Utente,
                                        bool CreaLog, bool CreaDump, DateTime Giorno)
    {
        public IEnumerable<TicketIntervento> Ticket => Secondo is null ? [Primo] : [Primo, Secondo];
    }

    /// <summary>La cartella di un treno dentro «work», con le cartelle LOG e DUMP che ci vanno.</summary>
    public sealed record CartellaPrevista(string Nome, IReadOnlyList<string> Sottocartelle);

    /// <summary>Com'è andato un controllo dell'anteprima: spunta verde o avviso giallo.</summary>
    public enum EsitoControllo
    {
        Ok,
        Attenzione,
    }

    public sealed record ControlloIntervento(EsitoControllo Esito, string Testo);

    /// <summary>
    /// I nomi delle cartelle di un nuovo intervento a IMC Fiorenza, in un punto solo: li usano sia l'anteprima sia «Crea cartelle»,
    /// così si crea esattamente ciò che si vede. Funzioni pure.
    ///
    /// <code>
    /// work\ETR421_015FNM\SR{ticket} LOG  ETR421CAB1_015FNM {software} {ggMMaa} {cognome}
    /// work\ETR521_037\SR{ticket} DUMP ETR521CAB1_037 {software} {ggMMaa} {cognome}
    /// </code>
    ///
    /// <para>
    /// Tipo, cabina e treno sono un pezzo solo, come nell'archivio dei tecnici. La cartella madre è del treno, senza cabina: raccoglie
    /// i lavori di tutte e due. Fra gli altri pezzi c'è sempre uno spazio solo; un pezzo che manca non lascia buchi.
    /// </para>
    /// </summary>
    public static class PianoIntervento
    {
        private static readonly char[] CaratteriVietati = Path.GetInvalidFileNameChars();

        /// <summary>Le cartelle da creare. Due ticket dello stesso treno finiscono nella stessa cartella madre.</summary>
        public static IReadOnlyList<CartellaPrevista> Cartelle(DatiIntervento dati)
        {
            ArgumentNullException.ThrowIfNull(dati);
            return [.. dati.Ticket
                .GroupBy(t => Unisci(Sigla(dati.Tipo, t.Treno)), StringComparer.OrdinalIgnoreCase)
                .Select(treno => new CartellaPrevista(treno.Key,
                    [.. treno.SelectMany(t => Generi(dati).Select(g => Sottocartella(dati, t, g))).Distinct(StringComparer.OrdinalIgnoreCase)]))];
        }

        private static IEnumerable<string> Generi(DatiIntervento dati)
        {
            if (dati.CreaLog) yield return "LOG";
            if (dati.CreaDump) yield return "DUMP";
        }

        private static string Sottocartella(DatiIntervento dati, TicketIntervento ticket, string genere) =>
            Unisci($"SR{ticket.Ticket}", genere, Sigla(dati.Tipo, ticket.Treno, ticket.Cabina), ticket.Software,
                   dati.Giorno.ToString("ddMMyy", CultureInfo.InvariantCulture), dati.Utente);

        /// <summary>
        /// Il treno come lo scrivono i tecnici: <c>ETR421CAB1_015FNM</c>, o <c>ETR421_015FNM</c> senza cabina. Il numero ha sempre almeno
        /// tre cifre.
        /// </summary>
        /// <param name="tipo">Il tipo com'è nel database. ETR521-S1 è l'ETR522: nel nome è un ETR521 di FNM.</param>
        public static string Sigla(string tipo, string treno, string? cabina = null)
        {
            ArgumentNullException.ThrowIfNull(treno);
            var (sigla, fnm) = tipo switch
            {
                "ETR421" => ("ETR421", true),
                "ETR521-S1" or "ETR522" => ("ETR521", true),
                _ => (tipo, false),
            };
            return $"{sigla}{(cabina is null ? string.Empty : "CAB" + cabina)}_{treno.PadLeft(3, '0')}{(fnm ? "FNM" : string.Empty)}";
        }

        /// <summary>I pezzi separati da uno spazio solo. Punti e spazi in fondo si tolgono: Windows li toglierebbe da sé, e il nome sarebbe un altro.</summary>
        private static string Unisci(params string[] pezzi) =>
            string.Join(' ', pezzi.SelectMany(p => p.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))).TrimEnd('.', ' ');

        /// <summary>Perché non si può ancora creare nulla, o null. Senza questi pezzi la cartella non direbbe di quale lavoro è.</summary>
        public static string? Impedimento(DatiIntervento dati)
        {
            ArgumentNullException.ThrowIfNull(dati);
            if (dati.Primo.Ticket.Length == 0) return "Inserisci almeno il Ticket 1 per creare le cartelle.";
            if (dati.Tipo.Length == 0) return "Scegli il tipo di treno per creare le cartelle.";
            if (dati.Primo.Treno.Length == 0) return "Inserisci il numero del treno per creare le cartelle.";
            if (SenzaCabina(dati) is { } senza) return $"{senza} per creare le cartelle.";
            return Vietati(dati) is { Length: > 0 } vietati
                ? $"Nel nome di una cartella non si può usare {vietati}: correggi i campi."
                : null;
        }

        /// <summary>Che cosa scegliere se a un ticket manca la cabina, o null: «Scegli la cabina del treno 1».</summary>
        private static string? SenzaCabina(DatiIntervento dati) =>
            dati.Primo.Cabina.Length == 0 ? "Scegli la cabina del treno 1"
            : dati.Secondo is { Cabina.Length: 0 } ? "Scegli la cabina del treno 2"
            : null;

        /// <summary>I caratteri scritti nei campi che Windows non ammette nei nomi, es. «/ :»; vuoto se nessuno.</summary>
        private static string Vietati(DatiIntervento dati) =>
            string.Join(' ', dati.Ticket.SelectMany(t => new[] { t.Ticket, t.Treno, t.Software }).Append(dati.Tipo).Append(dati.Utente)
                .SelectMany(testo => testo.Where(c => CaratteriVietati.Contains(c) && !char.IsControl(c))).Distinct());

        /// <summary>I dati con un segnaposto (‹treno›) al posto di ogni pezzo che manca: per l'anteprima, finché non si può creare.</summary>
        public static DatiIntervento ConSegnaposti(DatiIntervento dati)
        {
            ArgumentNullException.ThrowIfNull(dati);
            static string O(string valore, string segnaposto) => string.IsNullOrWhiteSpace(valore) ? $"‹{segnaposto}›" : valore;
            static TicketIntervento Completo(TicketIntervento t) =>
                t with { Ticket = O(t.Ticket, "ticket"), Treno = O(t.Treno, "treno"), Cabina = O(t.Cabina, "cabina"), Software = O(t.Software, "software") };
            return dati with
            {
                Tipo = O(dati.Tipo, "tipo"),
                Primo = Completo(dati.Primo),
                Secondo = dati.Secondo is { } secondo ? Completo(secondo) : null,
                Utente = O(dati.Utente, "cognome"),
            };
        }

        /// <summary>
        /// Ciò che l'anteprima dice sotto l'albero, nell'ordine dei campi. Un avviso non blocca: ciò che blocca è solo
        /// <see cref="Impedimento"/>.
        /// </summary>
        /// <param name="automatico">Il software arriva dal database.</param>
        /// <param name="ticketMancante">C'è un secondo treno senza il suo ticket: le sue cartelle non si creano.</param>
        /// <param name="altroTipo">Per un treno che nel database non c'è con quel tipo: il tipo con cui c'è, o null.</param>
        /// <param name="nuove">Le cartelle LOG e DUMP che verranno create.</param>
        /// <param name="esistenti">Quelle che ci sono già, e che non si toccano.</param>
        public static IReadOnlyList<ControlloIntervento> Controlli(DatiIntervento dati, bool automatico, bool ticketMancante,
                                                                   Func<string, string?> altroTipo, int nuove, int esistenti)
        {
            ArgumentNullException.ThrowIfNull(dati);
            ArgumentNullException.ThrowIfNull(altroTipo);
            var controlli = new List<ControlloIntervento>();
            void Ok(string testo) => controlli.Add(new(EsitoControllo.Ok, testo));
            void Avviso(string testo) => controlli.Add(new(EsitoControllo.Attenzione, testo));

            if (dati.Primo.Ticket.Length == 0) Avviso("Inserisci almeno il Ticket 1");
            else Ok("Ticket " + string.Join(" e ", dati.Ticket.Select(t => $"SR{t.Ticket}").Distinct()));
            if (ticketMancante) Avviso("Manca il Ticket 2: per la seconda cabina, o il secondo treno, non verrà creato nulla");
            foreach (string ticket in dati.Ticket.Select(t => t.Ticket).Distinct().Where(t => !t.All(char.IsAsciiDigit)))
                Avviso($"Il ticket «{ticket}» non è fatto di sole cifre: controllalo, altrimenti LOG e DUMP non si possono comprimere");

            if (dati.Tipo.Length == 0) Avviso("Scegli il tipo di treno");
            if (dati.Primo.Treno.Length == 0) Avviso("Inserisci il numero del treno");
            if (SenzaCabina(dati) is { } senza) Avviso(senza);
            if (dati.Tipo.Length > 0 && dati.Primo.Treno.Length > 0)
            {
                foreach (var t in dati.Ticket.DistinctBy(t => t.Treno, StringComparer.OrdinalIgnoreCase))
                {
                    string treno = $"{dati.Tipo} {t.Treno}";
                    if (t.NelDatabase) Ok($"Treno trovato nel database: {treno}");
                    else Avviso($"{treno} non è nel database" + (altroTipo(t.Treno) is { } altro ? $", c'è {altro} {t.Treno}: controlla il tipo" : ": controlla il numero"));

                    if (t.Software.Length > 0) Ok(dati.Secondo is null ? $"Software {t.Software}" : $"Software di {treno}: {t.Software}");
                    else Avviso($"Manca il software di {treno}" + (automatico ? ": togli «Automatico dal database» e scrivilo" : string.Empty));
                }
            }

            if (dati.Utente.Length == 0) Avviso("Manca il cognome del tecnico");
            else Ok($"Tecnico {dati.Utente}");

            if (Vietati(dati) is { Length: > 0 } vietati) Avviso($"Caratteri non ammessi nel nome di una cartella: {vietati}");

            if (Impedimento(dati) is null)
            {
                Ok((nuove, esistenti) switch
                {
                    (0, _) => "Le cartelle ci sono già: non verrà creato nulla",
                    (1, 0) => "Verrà creata 1 cartella",
                    (_, 0) => $"Verranno create {nuove} cartelle",
                    (1, _) => $"Verrà creata 1 cartella, {Gia(esistenti)}",
                    _ => $"Verranno create {nuove} cartelle, {Gia(esistenti)}",
                });
            }
            return controlli;
        }

        /// <summary>«1 c'è già», «2 ci sono già».</summary>
        private static string Gia(int esistenti) => esistenti == 1 ? "1 c'è già" : $"{esistenti} ci sono già";
    }
}
