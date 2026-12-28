using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using PersonalAutomationTool.Sites.ImcFiorenza.Componenti;
using PersonalAutomationTool.Sites.ImcFiorenza.Interventi;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Posta
{
    /// <summary>Un testo pronto: l'etichetta del pulsante e ciò che scrive.</summary>
    public sealed record TestoRicorrente(string Etichetta, string Testo);

    /// <summary>Ciò che un'avaria porta con sé: il tipo di intervento e la descrizione abituale.</summary>
    public sealed record Proposta(string TipoIntervento, string Descrizione);

    /// <summary>
    /// I testi pronti della pagina «Interventi», nella forma delle mail «DDC &amp; Report» di Fiorenza. Una descrizione si propone da sola solo per i
    /// lavori che ne hanno una sempre uguale (scadenze, piastre pneumatiche, ADR): un guasto lo descrive chi l'ha riparato. I componenti
    /// sostituiti non arrivano mai da soli: li si aggiunge con la spunta «Sostituzione componente».
    /// </summary>
    public static partial class TestiRicorrenti
    {
        /// <summary>I lavori programmati: ognuno porta anche la sua descrizione.</summary>
        public static IReadOnlyList<TestoRicorrente> Avarie { get; } =
        [
            new("Scadenza 6 mesi", "Scadenza 6 mesi"),
            new("Scadenza 12 mesi", "Scadenza 12 mesi"),
            new("Scadenza 24 mesi", "Scadenza 24 mesi"),
            new("Piastra N Scadenza", "Piastra pneumatica N in scadenza di revisione"),
            new("Piastra R Scadenza", "Piastra pneumatica R in scadenza di revisione"),
            new("Piastre in Scadenza", "Piastre pneumatiche N e R in scadenza di revisione"),
        ];

        public static IReadOnlyList<TestoRicorrente> Descrizioni { get; } =
        [
            new("ND Scarico dati", "Dai controlli statici effettuati non si riscontrano anomalie al SSB. Eseguito scarico dati diagnostici per analisi."),
            new("ADR", Adr),
        ];

        private const string Adr = "Eseguita ADR con esito positivo.";
        private const string Normale = "PIASTRA PNEUMATICA N", Riserva = "PIASTRA PNEUMATICA R";

        /// <summary>Che cosa di solito segue da un'avaria.</summary>
        public static Proposta Proponi(string avaria)
        {
            if (Scadenza().Match(avaria) is { Success: true } scadenza)
                return new(TipiIntervento.Programmata, $"Eseguiti controlli {scadenza.Groups["mesi"].Value} mesi come da Check-list con esito positivo");
            if (PiastraInScadenza().IsMatch(avaria))
            {
                string quali = Piastre(avaria) switch { [Normale] => "N", [Riserva] => "R", [] => "N/R", _ => "N e R" };
                return new(TipiIntervento.Programmata, $"Eseguita sostituzione piastra pneumatica {quali} per prossima scadenza con esito positivo.");
            }
            return new(TipiIntervento.Correttiva, ParolaAdr().IsMatch(avaria) ? Adr : string.Empty);
        }

        /// <summary>Le piastre pneumatiche in scadenza che l'avaria nomina, come le scrive il catalogo; nessuna se non dice quale.</summary>
        private static string[] Piastre(string avaria)
        {
            if (PiastraInScadenza().Match(avaria) is not { Success: true } piastra) return [];
            string quale = piastra.Groups["quale"].Value;
            bool normale = quale.Contains('N'), riserva = quale.Contains('R');
            if (normale != riserva) return [normale ? Normale : Riserva];
            return piastra.Groups["numero"].ValueSpan is "e" or "E" || (normale && !quale.Contains('/')) ? [Normale, Riserva] : []; // «N/R» vuol dire «una delle due»
        }

        /// <summary>
        /// I componenti con cui si apre la sezione di una cabina quando si mette la spunta: le piastre nominate dall'avaria, con il PN che hanno su
        /// questi treni e, se la cabina ha due ticket, uno per NC. Senza piastre c'è una riga da riempire; con due cabine nessuna, perché non si sa
        /// in quale si è sostituito qualcosa. Seriali e revisione li legge il tecnico sull'apparato.
        /// </summary>
        /// <param name="catalogo">Quello del treno su cui si lavora; null se non c'è ancora.</param>
        public static IReadOnlyList<Sostituzione> Componenti(Intervento intervento, LavoroCabina lavoro, CatalogoComponenti? catalogo)
        {
            ArgumentNullException.ThrowIfNull(intervento);
            ArgumentNullException.ThrowIfNull(lavoro);
            Sostituzione[] piastre = [.. Piastre(intervento.Avaria).Select((nome, posto) => DalCatalogo(nome, catalogo) with { Ticket = posto == 0 ? string.Empty : lavoro.AltriTicket.FirstOrDefault() ?? string.Empty })];
            return piastre.Length > 0 ? piastre : intervento.Lavori.Count == 1 ? [Sostituzione.Vuota] : [];
        }

        /// <summary>Un apparato con il PN che ha su questi treni; da scegliere a mano, se nel loro catalogo non c'è o se il catalogo manca.</summary>
        private static Sostituzione DalCatalogo(string nome, CatalogoComponenti? catalogo) =>
            catalogo?.PerNome(nome) is { } voce ? Sostituzione.Vuota with { Apparato = voce.Nome, PartNumber = voce.Pn } : Sostituzione.Vuota;

        /// <summary>Un altro apparato sostituito nella stessa cabina: dopo una piastra viene l'altra, con il prossimo ticket ancora senza NC.</summary>
        /// <param name="catalogo">Quello del treno su cui si lavora; null se non c'è ancora.</param>
        public static Sostituzione Prossimo(LavoroCabina lavoro, CatalogoComponenti? catalogo)
        {
            ArgumentNullException.ThrowIfNull(lavoro);
            string ticket = lavoro.AltriTicket.FirstOrDefault(t => lavoro.Sostituzioni.All(s => s.Ticket != t)) ?? string.Empty;
            string[] apparati = [.. lavoro.Sostituzioni.Select(s => s.Apparato)];
            string? altra = apparati.Contains(Normale) && !apparati.Contains(Riserva) ? Riserva : apparati.Contains(Riserva) && !apparati.Contains(Normale) ? Normale : null;
            return lavoro.Sostituzioni.Count == 0 ? Sostituzione.Vuota
                : altra is null ? Sostituzione.Vuota with { Ticket = ticket }
                : DalCatalogo(altra, catalogo) with { Ticket = ticket };
        }

        /// <summary>
        /// L'avaria scritta a mano, con ciò che ne segue. Quello che il tecnico ha già scritto di suo non cambia: si sostituisce solo ciò che aveva
        /// proposto l'avaria di prima.
        /// </summary>
        public static Intervento Applica(Intervento intervento, string avaria)
        {
            ArgumentNullException.ThrowIfNull(intervento);
            var prima = Proponi(intervento.Avaria);
            var dopo = Proponi(avaria);
            string descrizione = intervento.Descrizione.Trim();
            return intervento with
            {
                Avaria = avaria,
                TipoIntervento = intervento.TipoIntervento == prima.TipoIntervento ? dopo.TipoIntervento : intervento.TipoIntervento,
                Descrizione = descrizione.Length == 0 || descrizione == prima.Descrizione ? dopo.Descrizione : intervento.Descrizione,
            };
        }

        /// <summary>Un clic su un pulsante dell'avaria: avaria, tipo di intervento e descrizione, qualunque cosa ci fosse prima.</summary>
        /// <param name="conDescrizione">Falso per tenere quella che c'è.</param>
        public static Intervento Applica(Intervento intervento, TestoRicorrente pronta, bool conDescrizione)
        {
            ArgumentNullException.ThrowIfNull(intervento);
            ArgumentNullException.ThrowIfNull(pronta);
            var proposta = Proponi(pronta.Testo);
            return intervento with { Avaria = pronta.Testo, TipoIntervento = proposta.TipoIntervento, Descrizione = conDescrizione ? proposta.Descrizione : intervento.Descrizione };
        }

        /// <summary>La descrizione è del tecnico, non di un testo pronto: prima di sostituirla si chiede.</summary>
        public static bool DescrizioneSua(Intervento intervento)
        {
            ArgumentNullException.ThrowIfNull(intervento);
            string descrizione = intervento.Descrizione.Trim();
            return descrizione.Length > 0 && Avarie.Select(a => a.Testo).Prepend(intervento.Avaria).Select(a => Proponi(a).Descrizione).Concat(Descrizioni.Select(d => d.Testo)).All(t => t != descrizione);
        }

        /// <summary>
        /// Una scadenza, non un tempo qualunque («anomalia presente da 6 mesi», «sostituito 12 mesi fa») né il momento in cui si è visto un guasto («radio muta
        /// al controllo 6 mesi»): accanto al numero c'è una parola di manutenzione, oppure non c'è scritto altro («eseguire la 6 mesi»).
        /// </summary>
        [GeneratedRegex(@"(?<!\b(?:al|alla|ai|alle|dal|dalla|dai|dalle|nel|nella|nei|nelle|(?:durante|dopo)(?:\s+(?:il|la|i|le))?)\s+)" +
                        @"\b(?:scad\w*|controll[oi]|check\w*|manutenzion\w+|revision\w+|verific(?:a|he))\W+(?:(?!(?:da|ultim\w+)\b)\w+\W+){0,2}(?<mesi>6|12|24)\s*mesi\b(?!\s+fa\b)" +
                        @"|(?<!\bda\s+)\b(?<mesi>6|12|24)\s*mesi\s+(?:in\s+)?scad" +
                        @"|^\W*(?:(?:(?:esegui|effettu)\w+|fare|disponibile|(?:man\w*\W+)?programmata)\s+)?(?:la\s+)?(?<mesi>6|12|24)\s*mesi\W*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
        private static partial Regex Scadenza();

        /// <summary>«quale» è la lettera della piastra, solo maiuscola: «N», «R», «N e R».</summary>
        [GeneratedRegex(@"\bpiastr(?<numero>[ae])\b(?:\s+pneumatic\w+)?\s*(?-i:(?<quale>\b[NR]\b(?:\s*(?:e|/|-|\+)\s*[NR]\b)?))?.*\bscad", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
        private static partial Regex PiastraInScadenza();

        [GeneratedRegex(@"\bADR\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
        private static partial Regex ParolaAdr();
    }
}
