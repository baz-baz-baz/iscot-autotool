using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using PersonalAutomationTool.Sites.ImcFiorenza.Documenti;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Interventi
{
    /// <summary>
    /// Come mail e documenti di Fiorenza chiamano treni e file, in un punto solo. Le forme vengono dalle mail «DDC &amp; Report» del
    /// cantiere (1010 lette il 24/12/2026): il treno che nel database e nelle cartelle è un ETR521-S1, lì è un ETR522. Funzioni pure.
    /// </summary>
    public static class NomiFiorenza
    {
        /// <summary>Es. «ETR522» per un ETR521-S1.</summary>
        public static string Flotta(string tipo) => tipo == "ETR521-S1" ? "ETR522" : tipo;

        /// <summary>Il numero con tre cifre, es. «017».</summary>
        public static string Numero(string treno) => treno.PadLeft(3, '0');

        /// <summary>Es. «ETR522-017».</summary>
        public static string Treno(string tipo, string treno) => $"{Flotta(tipo)}-{Numero(treno)}";

        /// <summary>Come lo vuole il foglio di lavoro: «ETR522 (521-S1) - 017 - Cab1 &amp; Cab2».</summary>
        public static string Rotabile(string tipo, string treno, IEnumerable<string> cabine) => string.Join(" - ",
            Flotta(tipo) switch { "ETR522" => "ETR522 (521-S1)", "ETR521" => "ETR521 (ALA-RV)", var altra => altra },
            Numero(treno), string.Join(" & ", cabine.Select(c => $"Cab{c}")));

        /// <summary>Come lo vuole la NC manuale: «ETR521CAB1FNM».</summary>
        public static string Veicolo(string tipo, string cabina)
        {
            const string Segnaposto = "000";
            return PianoIntervento.Sigla(tipo, Segnaposto, cabina).Replace("_" + Segnaposto, string.Empty, StringComparison.Ordinal);
        }

        /// <summary>Chi firma i file: «Rossi M».</summary>
        public static string Tecnico(string cognome, string nome) => nome.Length == 0 ? cognome : $"{cognome} {char.ToUpper(nome[0], CultureInfo.CurrentCulture)}";

        /// <summary>L'oggetto della mail: «DDC &amp; Report ETR522 - Cab2 064 IMC Fiorenza 211226 Rossi M».</summary>
        public static string Oggetto(Intervento i, LavoroCabina l) =>
            $"DDC & Report {Flotta(i.Tipo)} - Cab{l.Cabina} {Numero(l.Treno)} {i.Impianto} {Giorno(i)} {i.Tecnico}".TrimEnd();

        /// <summary>«Report ETR522-064 Cab2 IMC Fiorenza 211226 Rossi M.pdf»; con «DDC» davanti, la dichiarazione.</summary>
        private static string Documento(string che, Intervento i, LavoroCabina l) =>
            ModelliBlueprints.NomeFile(che, Treno(i.Tipo, l.Treno), $"Cab{l.Cabina}", i.Impianto, Giorno(i), i.Tecnico) + ".pdf";

        public static string Report(Intervento i, LavoroCabina l) => Documento("Report", i, l);

        public static string Ddc(Intervento i, LavoroCabina l) => Documento("DDC", i, l);

        /// <summary>
        /// «NC ETR522 Cab2 SR1250031  IMC Camnago 221226 Rossi M.pdf»: senza il numero del treno e con due spazi prima dell'impianto, come in tutte le
        /// NC spedite.
        /// </summary>
        /// <param name="n">Quale degli apparati sostituiti nella cabina, da zero.</param>
        public static string Nc(Intervento i, LavoroCabina l, int n) =>
            ModelliBlueprints.NomeFile("NC", Flotta(i.Tipo), $"Cab{l.Cabina}", RiferimentoNc(l, n)) + "  " + ModelliBlueprints.NomeFile(i.Impianto, Giorno(i), i.Tecnico) + ".pdf";

        /// <summary>La pagina che compila il documento con questo nome; null se non è uno dei tre.</summary>
        internal static string? Pagina(string file) => Path.GetFileName(file).Split(' ')[0] switch
        {
            "Report" => ImcFiorenzaSiteModule.ChiaveFoglio,
            "DDC" => ImcFiorenzaSiteModule.ChiaveDdc,
            "NC" => ImcFiorenzaSiteModule.ChiaveNc,
            _ => null,
        };

        /// <summary>Tutti i documenti che l'intervento deve avere, dentro «work»: Report e DDC per ogni cabina, una NC per ogni apparato sostituito.</summary>
        internal static IEnumerable<string> FileDeiDocumenti(Intervento i) =>
            i.Lavori.SelectMany(l => new[] { Report(i, l), Ddc(i, l) }.Concat(l.Sostituzioni.Select((_, n) => Nc(i, l, n))).Select(nome => Path.Combine(i.CartellaDi(l), nome)));

        /// <summary>
        /// «OdL N°=100001234567 ETR 522 (521-S1)-817 CAB2»: nel numero del treno l'8 davanti è la cabina 2, come lo scrive il cliente. Per due cabine
        /// insieme «…-017 Cab1 &amp; Cab2». Senza avviso il nome è provvisorio e dice il ticket, «OdL SR1250031 ETR 522 (521-S1)-817 CAB2»: due interventi sulla
        /// stessa cabina hanno due ordini, e uno non deve prendere il posto dell'altro.
        /// </summary>
        public static string Ordine(string tipo, string treno, IEnumerable<string> cabine, string avviso, string ticket)
        {
            string[] sue = [.. cabine.Distinct().Order(StringComparer.Ordinal)];
            string flotta = Flotta(tipo) switch { "ETR522" => "ETR 522 (521-S1)", "ETR521" => "ETR 521 (ALA RV)", var altra => altra.Replace("ETR", "ETR ", StringComparison.Ordinal) };
            string numero = sue is ["2"] && int.TryParse(treno, NumberStyles.None, CultureInfo.InvariantCulture, out int n) && n < 100 ? $"{800 + n}" : Numero(treno);
            string cabina = sue.Length == 1 ? $"CAB{sue[0]}" : string.Join(" & ", sue.Select(c => $"Cab{c}"));
            return ModelliBlueprints.NomeFile("OdL", avviso.Length > 0 ? $"N°={avviso}" : ticket.Length > 0 ? $"SR{ticket}" : null, $"{flotta}-{numero}", cabina) + ".pdf";
        }

        /// <summary>Ciò che distingue una NC dalle altre della stessa cabina: «SR1250031», o «SR1250031 n.2» se il ticket è lo stesso.</summary>
        public static string RiferimentoNc(LavoroCabina l, int n)
        {
            string ticket = TicketNc(l, n);
            int uguali = Enumerable.Range(0, n).Count(k => TicketNc(l, k) == ticket);
            return $"SR{ticket}" + (uguali == 0 ? string.Empty : $" n.{uguali + 1}");
        }

        public static string TicketNc(LavoroCabina l, int n) => l.Sostituzioni[n].Ticket is { Length: > 0 } suo ? suo : l.Ticket;

        /// <summary>
        /// Un apparato come lo scrive il foglio di lavoro, che per il maiuscolo della NC non ha spazio: «Piastra Pneumatica N». Le sigle (BTM, STPS)
        /// restano com'erano.
        ///
        /// <para>Un nome che non entra nemmeno così perde le ultime parole, mai la lettera finale che distingue N da R: «MODULO RADIO-N Assembly Board»
        /// diventa «Modulo RADIO-N». La casella è quella del modello e non si allarga; il P/N, che dice esattamente quale pezzo è, le sta accanto intero.</para>
        /// </summary>
        public static string ApparatoNelFoglio(string apparato)
        {
            string[] parole = [.. apparato.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(p => p.Length > 4 && p.All(char.IsUpper) ? p[0] + p[1..].ToLowerInvariant() : p)];
            string intero = string.Join(' ', parole);
            if (EntraNelFoglio(intero)) return intero;

            string[] lato = parole.Length > 2 && parole[^1].Length == 1 ? [parole[^1]] : [];
            for (int quante = parole.Length - lato.Length - 1; quante > 0; quante--)
            {
                string inizio = string.Join(' ', parole.Take(quante));
                int aperta = inizio.LastIndexOf('(');
                if (aperta > 0 && inizio.IndexOf(')', aperta) < 0) inizio = inizio[..aperta].TrimEnd(); // «Modulo (prima» si legge peggio di «Modulo»
                string breve = string.Join(' ', lato.Prepend(inizio));
                if (EntraNelFoglio(breve)) return breve;
            }
            return intero; // una parola sola: chi compila vedrà che non entra
        }

        /// <summary>Quanto è larga la casella della descrizione nel foglio di lavoro, tolti i margini, rispetto all'altezza del suo carattere.</summary>
        private const double LarghezzaNelFoglio = 12.1;

        /// <summary>Il carattere di quella casella è Tahoma grassetto.</summary>
        private static bool EntraNelFoglio(string testo) =>
            new FormattedText(testo, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(new FontFamily("Tahoma"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal),
                              100, Brushes.Black, pixelsPerDip: 1).WidthIncludingTrailingWhitespace <= LarghezzaNelFoglio * 100;

        private static string Giorno(Intervento i) => i.Giorno.ToString("ddMMyy", CultureInfo.InvariantCulture);
    }
}
