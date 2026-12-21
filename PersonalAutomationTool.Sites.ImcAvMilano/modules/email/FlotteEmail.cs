using System;
using System.Collections.Generic;
using System.Linq;

namespace PersonalAutomationTool.Sites.ImcAvMilano.Modules.Email
{
    /// <summary>
    /// Una flotta della griglia del modulo EMAIL: che cosa succede quando il tecnico la sceglie.
    /// </summary>
    /// <param name="Etichetta">Testo del pulsante nella griglia (es. "ETR1001FH").</param>
    /// <param name="TrainType">
    /// Chiave passata a <see cref="EmailService"/>, a <c>destinatari.json</c> e a <c>shortcuts.json</c>
    /// (PROJECT_MEMORY.md §5.3 e §5.3-bis): non è sempre uguale all'etichetta.
    /// </param>
    /// <param name="PrefissiCartella">Prefissi delle cartelle madre di LOG &amp; DUMP che appartengono alla flotta.</param>
    /// <param name="PrefissiEsclusi">Prefissi da scartare anche se iniziano come la flotta (ETR1000 contro I-F e FH).</param>
    /// <param name="HaPrefissoNd">Vero se la flotta offre l'interruttore "Prefisso ND" nell'oggetto della mail.</param>
    /// <param name="Azioni">
    /// Pulsanti d'azione della sotto-vista della flotta. Vuota: scegliere la flotta apre direttamente la
    /// schermata "Chiusura Ticket", senza pagina intermedia.
    /// </param>
    internal sealed record FlottaEmail(
        string Etichetta,
        string TrainType,
        IReadOnlyList<string> PrefissiCartella,
        IReadOnlyList<string> PrefissiEsclusi,
        bool HaPrefissoNd,
        IReadOnlyList<string> Azioni)
    {
        /// <summary>Vero se la scelta della flotta apre subito la "Chiusura Ticket".</summary>
        public bool ApreDirettamenteChiusuraTicket => Azioni.Count == 0;
    }

    /// <summary>
    /// Le flotte del modulo EMAIL (Sprint 58, PROJECT_MEMORY.md §6.1-septuagies-bis). Tutte aprono
    /// direttamente la "Chiusura Ticket", tranne l'ETR1000 I-F, che conserva una sotto-vista con i soli
    /// pulsanti "Chiusura Ticket" e "Scadenze Francesi". Prefissi e chiavi sono quelli che le vecchie
    /// sotto-viste passavano a <c>TrainViewHelper</c>, invariati.
    /// </summary>
    internal static class FlotteEmail
    {
        public const string AzioneChiusuraTicket = "Chiusura Ticket";
        public const string AzioneScadenzeFrancesi = "Scadenze Francesi";

        private static readonly string[] Nessuno = [];

        public static readonly FlottaEmail E404P = new("E404P", "E404P", ["E404P"], Nessuno, HaPrefissoNd: false, Nessuno);

        public static readonly FlottaEmail Etr700 = new("ETR700", "ETR700", ["ETR700"], Nessuno, HaPrefissoNd: true, Nessuno);

        // Lo spazio finale di "ETR1000 " esclude già "ETR1000IF…"; le due esclusioni coprono le cartelle
        // con il tipo staccato ("ETR1000 I-F …", "ETR1000 FH …"), che sono altre flotte (§5.3-bis).
        public static readonly FlottaEmail Etr1000 = new("ETR1000", "ETR1000", ["ETR1000 "], ["ETR1000 I-F", "ETR1000 FH"], HaPrefissoNd: true, Nessuno);

        public static readonly FlottaEmail Etr1000If = new("ETR1000 IF", "ETR1000IF", ["ETR1000IF", "ETR1000 I-F"], Nessuno, HaPrefissoNd: true,
            [AzioneChiusuraTicket, AzioneScadenzeFrancesi]);

        // "ETR1001FH" è il tipo reale nei nomi di cartella; "ETR1000 FH" resta per le cartelle più vecchie (§6.1-vicies-ter).
        public static readonly FlottaEmail Etr1001Fh = new("ETR1001FH", "ETR1001FH", ["ETR1001FH", "ETR1000 FH"], Nessuno, HaPrefissoNd: true, Nessuno);

        public static readonly FlottaEmail Etr421 = new("ETR421", "ETR421", ["ETR421"], Nessuno, HaPrefissoNd: false, Nessuno);

        public static readonly FlottaEmail Etr521 = new("ETR521", "ETR521", ["ETR521"], Nessuno, HaPrefissoNd: false, Nessuno);

        public static readonly FlottaEmail Etr522 = new("ETR522", "ETR522", ["ETR522"], Nessuno, HaPrefissoNd: false, Nessuno);

        /// <summary>Tutte le flotte, nell'ordine della griglia.</summary>
        public static IReadOnlyList<FlottaEmail> Tutte { get; } = [E404P, Etr700, Etr1000, Etr1000If, Etr1001Fh, Etr421, Etr521, Etr522];

        /// <summary>
        /// La flotta a cui appartiene una cartella madre di LOG &amp; DUMP, dai prefissi di ciascuna flotta (gli stessi
        /// con cui la Chiusura Ticket elenca le cartelle); null se nessuna flotta la riconosce. È la scheda Email di
        /// Interventi a usarla (§6.1-septuagies-quater di PROJECT_MEMORY.md).
        /// </summary>
        public static FlottaEmail? DaCartella(string? nomeCartella)
        {
            if (string.IsNullOrWhiteSpace(nomeCartella)) return null;
            return Tutte.FirstOrDefault(f =>
                f.PrefissiCartella.Any(p => nomeCartella.StartsWith(p, StringComparison.OrdinalIgnoreCase))
                && !f.PrefissiEsclusi.Any(p => nomeCartella.StartsWith(p, StringComparison.OrdinalIgnoreCase)));
        }

        /// <summary>
        /// La flotta con questa chiave <paramref name="trainType"/> (anche la vecchia "ETR1000FH"), o null
        /// se non è una flotta della griglia.
        /// </summary>
        public static FlottaEmail? DaTrainType(string? trainType)
        {
            if (string.IsNullOrWhiteSpace(trainType)) return null;
            if (trainType.Equals("ETR1000FH", StringComparison.OrdinalIgnoreCase)) return Etr1001Fh;
            return Tutte.FirstOrDefault(f => f.TrainType.Equals(trainType, StringComparison.OrdinalIgnoreCase));
        }
    }
}
