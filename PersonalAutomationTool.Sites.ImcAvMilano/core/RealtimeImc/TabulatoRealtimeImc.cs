using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace PersonalAutomationTool.Sites.ImcAvMilano.Core.RealtimeImc
{
    /// <summary>
    /// Le parti del tabulato, nell'ordine in cui compaiono. Le due tabelle a destra del foglio sono
    /// "ingressi" (colonne SERV, ETR, IN PREV, IN REAL, VIS, BIN, NOTE) e "uscite" (SERV, ETR, PDM, OUT,
    /// OUT REAL, C.LE, BIN, PER, NOTE); ognuna ha in fondo una fascia che apre una seconda parte.
    /// </summary>
    public enum SezioneTabulato
    {
        /// <summary>Tabella degli ingressi in impianto.</summary>
        Ingressi,

        /// <summary>Righe della tabella ingressi dopo la fascia "TAGLI DA SERVIZIO".</summary>
        TagliDaServizio,

        /// <summary>Tabella delle uscite dall'impianto.</summary>
        Uscite,

        /// <summary>Righe della tabella uscite dopo la fascia "ULTERIORI USCITE".</summary>
        UlterioriUscite,
    }

    /// <summary>
    /// Dove si trova il treno secondo gli orari del tabulato. Deriva solo dalla presenza dell'orario <b>reale</b>
    /// (IN REAL per gli ingressi, OUT REAL per le uscite). Una riga può essere conclusa anche con l'orario reale
    /// vuoto (servizio girato, orario non scritto): lo dice il grigio, vedi <see cref="RigaTabulatoRealtimeImc.Conclusa"/>.
    /// </summary>
    public enum StatoMovimento
    {
        /// <summary>Ingresso previsto, orario reale ancora vuoto: il treno non è ancora entrato.</summary>
        InArrivo,

        /// <summary>Ingresso con orario reale: il treno è entrato in impianto.</summary>
        Arrivato,

        /// <summary>Uscita prevista, orario reale ancora vuoto: il treno non è ancora uscito.</summary>
        InUscita,

        /// <summary>Uscita con orario reale: il treno ha lasciato l'impianto.</summary>
        Uscito,
    }

    /// <summary>
    /// La flotta che il tabulato indica con il colore di sfondo della riga. È la convenzione del foglio, confermata
    /// da chi lo compila: ETR500 bianco, ETR700 verde, ETR1000 blu, ETR1000 I-F rosso. Il colore dice ciò che il
    /// codice del materiale non può dire ("1000-NNN" è scritto allo stesso modo per un ETR1000 e per un ETR1000 I-F)
    /// e dà la flotta anche alle righe il cui materiale non è ancora assegnato.
    /// </summary>
    public enum FlottaTabulato
    {
        /// <summary>Riga senza sfondo (bianca).</summary>
        Etr500,

        /// <summary>Sfondo verde, #CCFF99.</summary>
        Etr700,

        /// <summary>Sfondo blu, #9BC2E6.</summary>
        Etr1000,

        /// <summary>Sfondo rosso, #FF9999.</summary>
        Etr1000IF,
    }

    public static class FlottaTabulatoEstensioni
    {
        /// <summary>
        /// La chiave di <see cref="MaterialeRotabile.Flotta"/> e del modulo VERIFICHE: "500", "700", "1000". Anche
        /// per l'ETR1000 I-F, che VERIFICHE raccoglie sotto "1000" insieme alle altre cartelle ETR1000.
        /// </summary>
        public static string Chiave(this FlottaTabulato flotta) => flotta switch
        {
            FlottaTabulato.Etr500 => "500",
            FlottaTabulato.Etr700 => "700",
            FlottaTabulato.Etr1000 or FlottaTabulato.Etr1000IF => "1000",
            _ => throw new ArgumentOutOfRangeException(nameof(flotta), flotta, null),
        };

        /// <summary>Il nome come nel database delle flotte (<c>flotte.tipo</c>): "ETR500", "ETR700", "ETR1000", "ETR1000 I-F".</summary>
        public static string Nome(this FlottaTabulato flotta) => flotta switch
        {
            FlottaTabulato.Etr1000IF => "ETR1000 I-F",
            _ => "ETR" + flotta.Chiave(),
        };

        /// <summary>
        /// La flotta di uno sfondo ("#RRGGBB", <see langword="null"/> se bianco). Solo i quattro colori della
        /// convenzione, esatti: un colore diverso (il grigio delle righe concluse, che copre quello della flotta,
        /// l'arancio, una tonalità simile ma non uguale) non indica una flotta. Meglio nessuna flotta che una sbagliata.
        /// </summary>
        internal static FlottaTabulato? DaSfondo(string? sfondo) => sfondo switch
        {
            null => FlottaTabulato.Etr500,
            "#CCFF99" => FlottaTabulato.Etr700,
            "#9BC2E6" => FlottaTabulato.Etr1000,
            "#FF9999" => FlottaTabulato.Etr1000IF,
            _ => null,
        };
    }

    /// <summary>
    /// Materiale rotabile nella forma usata dal resto dell'applicazione: <see cref="Flotta"/> è la stessa
    /// chiave del modulo VERIFICHE ("500", "700", "1000") e <see cref="Nome"/> è come le cartelle madri
    /// di LOG &amp; DUMP chiamano un treno ("ETR700 31"). Nel tabulato è scritto <c>700-031</c>.
    /// </summary>
    /// <param name="Flotta">Serie senza prefisso, es. "700".</param>
    /// <param name="Numero">Numero del treno, senza zeri iniziali.</param>
    public sealed partial record MaterialeRotabile(string Flotta, int Numero)
    {
        /// <summary>Es. "ETR700 31".</summary>
        public string Nome => $"ETR{Flotta} {Numero}";

        /// <summary>
        /// Interpreta il codice del tabulato (<c>700-031</c>, <c>1000-58</c>, anche con spazi o con il
        /// trattino lungo attorno al separatore). <see langword="null"/> per ogni altro testo.
        /// </summary>
        public static MaterialeRotabile? Interpreta(string? testo)
        {
            if (string.IsNullOrWhiteSpace(testo)) return null;

            var corrispondenza = CodiceMateriale().Match(testo.Trim());
            if (!corrispondenza.Success) return null;

            string flotta = corrispondenza.Groups["flotta"].Value.TrimStart('0');
            if (flotta.Length == 0) return null;

            int numero = int.Parse(corrispondenza.Groups["numero"].Value, CultureInfo.InvariantCulture);
            return numero == 0 ? null : new MaterialeRotabile(flotta, numero);
        }

        /// <summary>
        /// Il treno di una riga del modulo VERIFICHE: <paramref name="flotta"/> è la sua chiave ("500", "700",
        /// "1000"), <paramref name="treno"/> la colonna TRENO come la mostra il modulo. Nei fogli il numero è scritto
        /// da solo ("13", "36"; per ETR1000 il modulo lo ricava dalla loco), a volte con la serie davanti
        /// ("ETR700 13") o come nel tabulato ("700-013"). <see langword="null"/> se il testo non è un numero di
        /// treno ("Y05", "ETR1000" non risolto dal database) o se la serie scritta non è quella della flotta.
        /// </summary>
        public static MaterialeRotabile? DaVerifica(string? flotta, string? treno)
        {
            if (string.IsNullOrWhiteSpace(flotta) || string.IsNullOrWhiteSpace(treno)) return null;
            string chiave = flotta.Trim().TrimStart('0');

            var materiale = Interpreta(treno);
            if (materiale is not null) return materiale.Flotta == chiave ? materiale : null;

            var corrispondenza = NumeroTreno().Match(treno.Trim());
            if (!corrispondenza.Success) return null;

            var serie = corrispondenza.Groups["flotta"];
            if (serie.Success && serie.Value.TrimStart('0') != chiave) return null;

            int numero = int.Parse(corrispondenza.Groups["numero"].Value, CultureInfo.InvariantCulture);
            return numero == 0 || chiave.Length == 0 ? null : new MaterialeRotabile(chiave, numero);
        }

        public override string ToString() => Nome;

        [GeneratedRegex(@"^(?:ETR\s*)?(?<flotta>\d{3,4})\s*[-–]\s*(?<numero>\d{1,3})$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
        private static partial Regex CodiceMateriale();

        [GeneratedRegex(@"^(?:ETR\s*(?<flotta>\d{3,4})\s+)?(?<numero>\d{1,3})$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
        private static partial Regex NumeroTreno();
    }

    /// <summary>
    /// Una riga di servizio del tabulato. I campi che una tabella non ha restano <see langword="null"/>
    /// (gli orari di uscita negli ingressi e viceversa); <see cref="Celle"/> conserva comunque il testo
    /// di ogni colonna così com'è, sotto la sua intestazione.
    /// </summary>
    public sealed record RigaTabulatoRealtimeImc
    {
        public required SezioneTabulato Sezione { get; init; }

        public required StatoMovimento Stato { get; init; }

        /// <summary>Colonna SERV, così com'è (es. "9951", "-9953"). Può mancare se c'è il materiale.</summary>
        public string? Servizio { get; init; }

        /// <summary>Colonna ETR, così com'è (es. "700-031").</summary>
        public string? MaterialeTesto { get; init; }

        /// <summary>Colonna ETR normalizzata; <see langword="null"/> se il materiale non è ancora assegnato.</summary>
        public MaterialeRotabile? Materiale { get; init; }

        /// <summary>Colonna VIS (tipo di visita, es. "MC").</summary>
        public string? Visita { get; init; }

        /// <summary>Colonna BIN (binario o posizione in impianto, es. "FAP 7", "3-MAV1").</summary>
        public string? Binario { get; init; }

        /// <summary>Colonna PER delle uscite (destinazione, es. "NACL").</summary>
        public string? Destinazione { get; init; }

        /// <summary>Colonna NOTE.</summary>
        public string? Note { get; init; }

        /// <summary>Colonna IN PREV.</summary>
        public TimeOnly? IngressoPrevisto { get; init; }

        /// <summary>Colonna IN REAL.</summary>
        public TimeOnly? IngressoReale { get; init; }

        /// <summary>Colonna PDM delle uscite.</summary>
        public TimeOnly? OrarioPdm { get; init; }

        /// <summary>Colonna OUT.</summary>
        public TimeOnly? UscitaPrevista { get; init; }

        /// <summary>Colonna OUT REAL.</summary>
        public TimeOnly? UscitaReale { get; init; }

        /// <summary>Colonna C.LE delle uscite.</summary>
        public TimeOnly? OrarioCentrale { get; init; }

        /// <summary>Testo di ogni colonna non vuota, sotto la sua intestazione (es. "IN REAL" → "08.58").</summary>
        public IReadOnlyDictionary<string, string> Celle { get; init; } = new Dictionary<string, string>();

        /// <summary>
        /// Colore di sfondo della riga come nel foglio ("#RRGGBB"); <see langword="null"/> se bianca. Il tabulato
        /// usa i colori per ciò che il testo non dice: la flotta (<see cref="FlottaIndicata"/>), la riga conclusa
        /// (grigio, <see cref="Conclusa"/>) e altro che qui non viene interpretato, come l'arancio (#F8CBAD). Il colore
        /// è riportato tale e quale.
        /// </summary>
        public string? Sfondo { get; init; }

        /// <summary>Il grigio delle righe concluse (testo non in grassetto). Copre il colore della flotta.</summary>
        internal const string SfondoConclusa = "#D9D9D9";

        /// <summary>
        /// La riga non aspetta più nulla: il treno è entrato in cantiere, ha girato il servizio o è già uscito. Il foglio
        /// lo segna in grigio (convenzione confermata da chi lo compila) senza dire quale dei tre: per questo una riga
        /// grigia può avere l'orario reale vuoto e <see cref="Stato"/> ancora <see cref="StatoMovimento.InArrivo"/> o
        /// <see cref="StatoMovimento.InUscita"/>. Basta anche l'orario reale scritto, per una riga non ancora ingrigita.
        /// <see langword="null"/> solo quando non lo dice né l'orario né il colore, perché dal PDF gli sfondi non si leggono.
        /// </summary>
        public bool? Conclusa { get; init; }

        /// <summary>
        /// La flotta indicata dal colore di sfondo; <see langword="null"/> quando il colore non ne indica una
        /// (grigio, arancio, ogni altro colore), quando contraddice il materiale scritto nella riga (vale il testo)
        /// o quando dal PDF gli sfondi non si leggono affatto (il bianco non direbbe nulla).
        /// <para>
        /// Non contraddice mai <see cref="Materiale"/>: la chiave per VERIFICHE resta
        /// <c>Materiale?.Flotta ?? FlottaIndicata?.Chiave()</c>; questa aggiunge la distinzione ETR1000 /
        /// ETR1000 I-F e la flotta prevista delle righe senza materiale.
        /// </para>
        /// </summary>
        public FlottaTabulato? FlottaIndicata { get; init; }

        /// <summary>
        /// Celle con il testo colorato invece che nero, sotto la loro intestazione (es. "PDM" → "#FF0000" per un
        /// orario scritto in rosso). Vuoto se tutto il testo della riga è nero.
        /// </summary>
        public IReadOnlyDictionary<string, string> TestoColorato { get; init; } = new Dictionary<string, string>();

        /// <summary>Vero per le righe della tabella ingressi (compresi i tagli da servizio).</summary>
        public bool InIngresso => Sezione is SezioneTabulato.Ingressi or SezioneTabulato.TagliDaServizio;

        /// <summary>
        /// Il nome del treno con la flotta più precisa che la riga conosce: "ETR1000 I-F 84" se il colore lo dice,
        /// altrimenti <see cref="MaterialeRotabile.Nome"/>. <see langword="null"/> senza materiale.
        /// </summary>
        public string? NomeTreno => Materiale is null ? null
            : FlottaIndicata == FlottaTabulato.Etr1000IF ? $"{FlottaTabulato.Etr1000IF.Nome()} {Materiale.Numero}"
            : Materiale.Nome;

        /// <summary>L'orario reale della riga: IN REAL per gli ingressi, OUT REAL per le uscite.</summary>
        public TimeOnly? OrarioReale => InIngresso ? IngressoReale : UscitaReale;

        /// <summary>L'orario previsto della riga: IN PREV per gli ingressi, OUT per le uscite.</summary>
        public TimeOnly? OrarioPrevisto => InIngresso ? IngressoPrevisto : UscitaPrevista;

        /// <summary>
        /// Orario del tabulato: <c>08:42</c>, <c>08.58</c>, <c>4:10</c>, <c>4.51</c>.
        /// <see langword="null"/> per un testo vuoto o diverso.
        /// </summary>
        public static TimeOnly? InterpretaOrario(string? testo)
        {
            if (string.IsNullOrWhiteSpace(testo)) return null;

            var parti = testo.Trim().Split([':', '.']);
            if (parti.Length != 2 || parti[0].Length is < 1 or > 2 || parti[1].Length != 2) return null;
            if (!int.TryParse(parti[0], NumberStyles.None, CultureInfo.InvariantCulture, out int ore) ||
                !int.TryParse(parti[1], NumberStyles.None, CultureInfo.InvariantCulture, out int minuti))
                return null;

            return ore is >= 0 and <= 23 && minuti is >= 0 and <= 59 ? new TimeOnly(ore, minuti) : null;
        }
    }

    /// <summary>Quanto è stato estratto dal PDF, prima di sapere da quale file proviene.</summary>
    /// <param name="Righe">Le righe di servizio, nell'ordine del foglio: prima gli ingressi, poi le uscite.</param>
    /// <param name="Annotazioni">
    /// Righe delle tabelle che non sono servizi (né numero di servizio né materiale), con il testo delle
    /// celle unito da " · " — es. la riga colorata in testa alle uscite.
    /// </param>
    public sealed record ContenutoTabulatoRealtimeImc(
        IReadOnlyList<RigaTabulatoRealtimeImc> Righe,
        IReadOnlyList<string> Annotazioni);

    /// <summary>
    /// Il tabulato letto da <c>REALTIME IMC AV Milano.pdf</c>: immutabile, condivisibile fra thread. È ciò
    /// che <see cref="StatoRealtimeImc"/> conserva e che l'evento
    /// <see cref="Eventi.TabulatoRealtimeImcAggiornato"/> consegna.
    /// </summary>
    public sealed class TabulatoRealtimeImc
    {
        /// <summary>Nome del file come si trova sul disco.</summary>
        public required string NomeFile { get; init; }

        /// <summary>Impronta SHA-256 dei byte letti, in esadecimale.</summary>
        public required string Impronta { get; init; }

        /// <summary>Data di ultima modifica del file (ora locale).</summary>
        public required DateTime UltimaModificaFile { get; init; }

        /// <summary>Quando l'applicazione ha letto il file.</summary>
        public required DateTimeOffset LettoAlle { get; init; }

        public required IReadOnlyList<RigaTabulatoRealtimeImc> Righe { get; init; }

        public required IReadOnlyList<string> Annotazioni { get; init; }

        /// <summary>Righe della tabella ingressi, compresi i tagli da servizio.</summary>
        public IEnumerable<RigaTabulatoRealtimeImc> Ingressi => Righe.Where(r => r.InIngresso);

        /// <summary>Righe della tabella uscite, comprese le ulteriori uscite.</summary>
        public IEnumerable<RigaTabulatoRealtimeImc> Uscite => Righe.Where(r => !r.InIngresso);

        /// <summary>Ogni materiale citato almeno una volta, senza ripetizioni, nell'ordine del foglio.</summary>
        public IReadOnlyList<MaterialeRotabile> Materiali =>
            Righe.Where(r => r.Materiale is not null).Select(r => r.Materiale!).Distinct().ToList();

        /// <summary>Le righe che riguardano <paramref name="materiale"/> (può comparire sia negli ingressi sia nelle uscite).</summary>
        public IReadOnlyList<RigaTabulatoRealtimeImc> RighePer(MaterialeRotabile materiale) =>
            Righe.Where(r => r.Materiale == materiale).ToList();
    }
}
