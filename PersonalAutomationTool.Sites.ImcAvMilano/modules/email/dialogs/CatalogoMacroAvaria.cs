using System;
using System.Collections.Generic;
using System.Linq;

namespace PersonalAutomationTool.Sites.ImcAvMilano.Modules.Email.Dialogs
{
    /// <summary>
    /// Una scadenza che il modulo EMAIL compilava da sé con un pulsante dedicato: i testi scritti in automatico in
    /// "Avaria Segnalata" e in "Descrizione Intervento".
    /// </summary>
    /// <param name="Flotta">Nome della flotta come lo legge il tecnico (ETR500 è la flotta E404P).</param>
    /// <param name="Scadenza">Tipo di scadenza, come sul vecchio pulsante.</param>
    internal sealed record ScadenzaAutomatica(string Flotta, string Scadenza, string TestoAvaria, string TestoIntervento);

    /// <summary>
    /// Una macro della colonna "Avaria Segnalata" della Chiusura Ticket.
    /// </summary>
    /// <param name="Etichetta">Testo mostrato accanto a "Inserisci": il tipo di scadenza, con la flotta solo se il testo cambia fra flotte.</param>
    /// <param name="TestoAvaria">Il testo inserito nella casella "Avaria Segnalata".</param>
    /// <param name="TestoIntervento">Il testo che lo stesso pulsante scriveva in "Descrizione Intervento".</param>
    /// <param name="Flotte">Le flotte che usavano esattamente questi testi.</param>
    /// <remarks>Pubblico perché esposto da <see cref="ChiusuraTicketDialog.AvariaShortcuts"/>, legato nello XAML.</remarks>
    public sealed record MacroAvaria(string Etichetta, string TestoAvaria, string TestoIntervento, IReadOnlyList<string> Flotte)
    {
        /// <summary>Suggerimento del pulsante: tutti e due i testi, per sapere che cosa si inserisce prima di farlo.</summary>
        public string Descrizione =>
            $"Avaria Segnalata: {TestoAvaria}\n\nDescrizione Intervento (solo se vuota): {TestoIntervento}\n\nFlotte: {string.Join(", ", Flotte)}";
    }

    /// <summary>
    /// Le macro di "Avaria Segnalata" (Sprint 58, PROJECT_MEMORY.md §6.1-septuagies-bis): i testi che i pulsanti
    /// di scadenza, tolti dal modulo EMAIL, scrivevano in automatico per tutte le flotte tranne l'ETR1000 I-F (le
    /// cui "Scadenze Francesi" restano un pulsante). Due scadenze con testi identici diventano una sola macro; la
    /// flotta compare nell'etichetta solo quando lo stesso tipo di scadenza ha testi diversi fra flotte.
    /// </summary>
    internal static class CatalogoMacroAvaria
    {
        /// <summary>
        /// I testi, copiati alla lettera dai gestori dei pulsanti tolti (<c>E404PView</c> e <c>ETR1000View</c>,
        /// commit 6511f67). R2 ed ETR1000 3R1, e le scadenze 6/12 mesi di ETR1001FH e ETR1000 I-F, avevano gestori
        /// vuoti: non scrivevano alcun testo. ETR700, ETR421, ETR521 ed ETR522 non avevano scadenze.
        /// </summary>
        public static IReadOnlyList<ScadenzaAutomatica> Scadenze { get; } =
        [
            new("ETR500", "Scadenza 6 mesi",
                "STB operazioni alle motrici indicate a scadenza 6 mesi come da PM ETR500 AV documento di riferimento PM 203/E/F-L/P edizione vigente",
                "Eseguita scadenza 6 mesi con esito positivo come da manuale MR20A"),
            new("ETR500", "Scadenza 12 mesi",
                "STB operazioni alle motrici indicate a scadenza 12 mesi come da PM ETR500 AV documento di riferimento PM 203/E/F-L/P edizione vigente.",
                "Eseguita scadenza 12 mesi con esito positivo come da manuale MR20A"),
            new("ETR500", "Scadenza V.I",
                "Eseguire controlli come da checklist AV-VI",
                "Effettuati controlli come da checklist AV-VI senza riscontrare anomalie al SSB/ETCS4. Eseguito scarico dati per analisi dell'Ingegneria Hitachi Rail STS."),
            new("ETR500", "Scadenza V.T",
                "Eseguire scadenza VT",
                "Effettuati controlli di VT come da checklist con esito positivo."),
            new("ETR1000", "Scadenza 6 mesi",
                "Revisione 6 mesi",
                "Eseguito controlli statici per scadenza semestrale come da procedura MR20A con esito positivo. Eseguito scarico dati. Con riferimento all'SSB, il treno è conforme all'esercizio commerciale."),
            new("ETR1000", "Scadenza 12 mesi",
                "Revisione 12 mesi",
                "Eseguito controlli statici per scadenza annuale come da procedura MR20A con esito positivo. Eseguito scarico dati. Con riferimento all'SSB, il treno è conforme all'esercizio commerciale."),
        ];

        /// <summary>Tutte le macro, per tipo di scadenza e poi per flotta, con la flotta nell'etichetta dove serve.</summary>
        public static IReadOnlyList<MacroAvaria> Macro { get; } = CostruisciMacro(Scadenze);

        /// <summary>
        /// Il nome con cui il catalogo chiama le flotte di EMAIL che hanno scadenze: l'E404P è l'ETR500; ETR1001FH ed
        /// ETR1000 I-F usano le macro dell'ETR1000 (scelta dell'utente, §6.1-septuagies-quater: i loro vecchi pulsanti
        /// 6/12 mesi non scrivevano nulla). Le altre flotte non ne hanno.
        /// </summary>
        private static readonly IReadOnlyDictionary<string, string> NomiFlotta =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                [FlotteEmail.E404P.TrainType] = "ETR500",
                [FlotteEmail.Etr1000.TrainType] = "ETR1000",
                [FlotteEmail.Etr1000If.TrainType] = "ETR1000",
                [FlotteEmail.Etr1001Fh.TrainType] = "ETR1000",
            };

        /// <summary>
        /// Le macro di ogni nome del catalogo, costruite una volta sola (dopo <see cref="NomiFlotta"/>): le flotte con lo
        /// stesso nome condividono le stesse macro.
        /// </summary>
        private static readonly IReadOnlyDictionary<string, IReadOnlyList<MacroAvaria>> MacroPerNome =
            NomiFlotta.Values.Distinct(StringComparer.OrdinalIgnoreCase).ToDictionary(
                nome => nome,
                nome => CostruisciMacro(Scadenze.Where(s => s.Flotta.Equals(nome, StringComparison.OrdinalIgnoreCase)).ToList()),
                StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Le macro della sola flotta della Chiusura Ticket aperta (redesign UI, PROJECT_MEMORY.md §6.1-septuagies-quater):
        /// un tecnico dell'ETR1000 non vede le scadenze dell'ETR500, e le etichette non ripetono la flotta. Elenco vuoto
        /// per una flotta senza scadenze; tutte, con la flotta nell'etichetta, solo se la flotta non è nota.
        /// </summary>
        internal static IReadOnlyList<MacroAvaria> PerFlotta(FlottaEmail? flotta)
        {
            if (flotta is null) return Macro;
            return NomiFlotta.TryGetValue(flotta.TrainType, out var nome) ? MacroPerNome[nome] : [];
        }

        /// <summary>
        /// Raggruppa le scadenze con testi identici (avaria <b>e</b> intervento: unirne due con interventi diversi
        /// ne perderebbe uno) e dà a ogni macro un'etichetta univoca.
        /// </summary>
        internal static IReadOnlyList<MacroAvaria> CostruisciMacro(IReadOnlyList<ScadenzaAutomatica> scadenze)
        {
            var ordineScadenze = scadenze.Select(s => s.Scadenza).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

            var gruppi = scadenze
                .Select((s, indice) => (Scadenza: s, Indice: indice))
                .GroupBy(x => (x.Scadenza.Scadenza.ToUpperInvariant(), x.Scadenza.TestoAvaria, x.Scadenza.TestoIntervento))
                .Select(g => new
                {
                    Primo = g.First().Scadenza,
                    PrimoIndice = g.Min(x => x.Indice),
                    Flotte = g.Select(x => x.Scadenza.Flotta).Distinct(StringComparer.OrdinalIgnoreCase).ToList()
                })
                .OrderBy(g => ordineScadenze.FindIndex(n => n.Equals(g.Primo.Scadenza, StringComparison.OrdinalIgnoreCase)))
                .ThenBy(g => g.PrimoIndice)
                .ToList();

            var varianti = gruppi
                .GroupBy(g => g.Primo.Scadenza, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);

            return gruppi
                .Select(g => new MacroAvaria(
                    varianti[g.Primo.Scadenza] > 1 ? $"{g.Primo.Scadenza} · {string.Join("/", g.Flotte)}" : g.Primo.Scadenza,
                    g.Primo.TestoAvaria,
                    g.Primo.TestoIntervento,
                    g.Flotte))
                .ToList();
        }

        /// <summary>
        /// Dopo l'inserimento di una macro in "Avaria Segnalata": se la "Descrizione Intervento" dello stesso riquadro
        /// è ancora vuota, la compila con il testo che il vecchio pulsante di scadenza scriveva lì. Un testo già
        /// presente, anche scritto a mano, non viene mai toccato. Vero se ha scritto.
        /// </summary>
        internal static bool CompletaIntervento(TicketInputModel riquadro, MacroAvaria macro)
        {
            ArgumentNullException.ThrowIfNull(riquadro);
            ArgumentNullException.ThrowIfNull(macro);

            if (!string.IsNullOrWhiteSpace(riquadro.Intervento) || string.IsNullOrEmpty(macro.TestoIntervento))
                return false;

            riquadro.Intervento = macro.TestoIntervento;
            return true;
        }
    }
}
