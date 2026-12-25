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

    /// <summary>Ciò che un'avaria porta con sé: il tipo di intervento, la descrizione abituale e l'apparato che di solito si cambia.</summary>
    /// <param name="Piastre">Quante piastre pneumatiche per cabina: 0, 1, o 2 per la normale e la riserva.</param>
    public sealed record Proposta(string TipoIntervento, string Descrizione, int Piastre);

    /// <summary>
    /// I testi che tornano nelle mail «DDC &amp; Report» di Fiorenza, scritti come li scrivono i tecnici del cantiere. Una descrizione si propone
    /// da sola solo per i lavori che ne hanno una sempre uguale (scadenze, ADR, piastra pneumatica): per un guasto la sceglie o la scrive chi
    /// l'ha riparato.
    /// </summary>
    public static partial class TestiRicorrenti
    {
        public static IReadOnlyList<TestoRicorrente> Avarie { get; } =
        [
            new("Scadenza 6 mesi", "Scadenza 6 mesi"),
            new("Scadenza 12 mesi", "Scadenza 12 mesi"),
            new("Scadenza 24 mesi", "Scadenza 24 mesi"),
            new("ADR", "Eseguire ADR"),
            new("ADR dopo tornitura", "Eseguire ADR dopo tornitura"),
            new("Piastra in scadenza", "Piastra pneumatica in scadenza di revisione"),
            new("SCMT guasto", "SCMT guasto a bordo"),
        ];

        public static IReadOnlyList<TestoRicorrente> Descrizioni { get; } =
        [
            new("Controlli e ridondanza", "Dai controlli statici effettuati non si riscontrano anomalie al SSB. Eseguite diverse prove di ridondanza con esito positivo."),
            new("Ridondanza apparati", "Dai controlli statici effettuati non si riscontrano anomalie al SSB. Eseguite prove di ridondanza apparati con esito positivo."),
            new("ADR", Adr),
            new("Piastra pneumatica", Piastra),
            new("Scarico dati", "Eseguito scarico dati diagnostici per analisi."),
        ];

        private const string Adr = "Eseguita ADR SCMT con esito positivo.";
        private const string Piastra = "Eseguita sostituzione piastra pneumatica N/R per prossima scadenza con esito positivo.";
        private const string DuePiastre = "Eseguita sostituzione piastra pneumatica N e R per prossima scadenza con esito positivo.";

        /// <summary>Che cosa di solito segue da un'avaria.</summary>
        public static Proposta Proponi(string avaria)
        {
            if (Scadenza().Match(avaria) is { Success: true } scadenza)
                return new Proposta(TipiIntervento.Programmata, $"Eseguiti controlli {scadenza.Groups[1].Value} mesi come da Check-list con esito positivo", Piastre: 0);
            if (PiastraInScadenza().Match(avaria) is { Success: true } piastra)
                return piastra.Groups[1].ValueSpan is "e" or "E" ? new Proposta(TipiIntervento.Correttiva, DuePiastre, Piastre: 2) : new Proposta(TipiIntervento.Correttiva, Piastra, Piastre: 1);
            return new Proposta(TipiIntervento.Correttiva, ParolaAdr().IsMatch(avaria) ? Adr : string.Empty, Piastre: 0);
        }

        private const string Normale = "PIASTRA PNEUMATICA N", Riserva = "PIASTRA PNEUMATICA R";

        /// <summary>
        /// Le piastre pneumatiche da sostituire in una cabina, come le scrivono le NC del cantiere: due anche se la cabina ha due ticket, uno per NC.
        /// I seriali e la revisione li legge il tecnico sull'apparato.
        /// </summary>
        private static Sostituzione[] Apparati(Proposta proposta, LavoroCabina lavoro, CatalogoComponenti? catalogo)
        {
            if (proposta.Piastre == 0) return [];
            var piastra = DalCatalogo(Normale, catalogo);
            return proposta.Piastre == 1 && lavoro.AltriTicket.Count == 0 ? [piastra] : [piastra, DalCatalogo(Riserva, catalogo) with { Ticket = lavoro.AltriTicket.FirstOrDefault() ?? string.Empty }];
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
        /// L'intervento con un'altra avaria, e con ciò che ne segue. Quello che il tecnico ha già scritto di suo non cambia: si sostituisce solo ciò
        /// che aveva proposto l'avaria di prima.
        /// </summary>
        /// <param name="catalogo">Quello del treno su cui si lavora; null se non c'è ancora.</param>
        public static Intervento Applica(Intervento intervento, string avaria, CatalogoComponenti? catalogo)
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
                Lavori = prima.Piastre == dopo.Piastre ? intervento.Lavori
                    : [.. intervento.Lavori.Select(l => l.Sostituzioni.SequenceEqual(Apparati(prima, l, catalogo)) ? l with { Sostituzioni = Apparati(dopo, l, catalogo) } : l)],
            };
        }

        [GeneratedRegex(@"\b(6|12|24)\s*mesi\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
        private static partial Regex Scadenza();

        [GeneratedRegex(@"\bpiastr([ae])\b.*\bscad", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
        private static partial Regex PiastraInScadenza();

        [GeneratedRegex(@"\bADR\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
        private static partial Regex ParolaAdr();
    }
}
