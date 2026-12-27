using System;
using System.Collections.Generic;
using System.Linq;
using PersonalAutomationTool.Sites.ImcFiorenza.ReportInterventi;
using PersonalAutomationTool.Sites.ImcFiorenza.Strumenti;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Interventi
{
    /// <summary>Gli impianti in cui si lavora per il cantiere di Fiorenza: cambiano oggetto e testo delle mail, documenti e nomi dei file.</summary>
    public static class Impianti
    {
        public const string Fiorenza = "IMC Fiorenza";
        public const string Camnago = "IMC Camnago";
        public const string Novate = "IMC Novate";

        public static IReadOnlyList<string> Tutti { get; } = [Fiorenza, Camnago, Novate];

        /// <summary>L'impianto se è uno dei tre, altrimenti Fiorenza.</summary>
        public static string Valido(string? impianto) => Tutti.FirstOrDefault(i => string.Equals(i, impianto?.Trim(), StringComparison.OrdinalIgnoreCase)) ?? Fiorenza;
    }

    /// <summary>Le due voci del foglio di lavoro e delle mail di Fiorenza.</summary>
    public static class TipiIntervento
    {
        public const string Correttiva = "Correttiva";
        public const string Programmata = "Programmata";

        public static IReadOnlyList<string> Tutti { get; } = [Correttiva, Programmata];
    }

    /// <summary>Un apparato sostituito: dà una riga nel foglio di lavoro e una NC manuale.</summary>
    /// <param name="Ticket">Il ticket della sua NC; vuoto se è quello della cabina.</param>
    public sealed record Sostituzione(string Apparato, string PartNumber, string SerialRimosso, string SerialInstallato, string Revisione, string Ticket = "")
    {
        public static Sostituzione Vuota { get; } = new(string.Empty, string.Empty, string.Empty, string.Empty, string.Empty);

        /// <summary>Con questo una «Consegna materiale» ritrova il pezzo, anche se poi lo si corregge o cambia posto; null finché non ce n'è bisogno.</summary>
        public string? Id { get; init; }

        /// <summary>Quando il pezzo tolto è stato consegnato: da allora «Consegna materiale» non lo propone più.</summary>
        public DateTime? Consegna { get; init; }

        /// <summary>C'è già scritto qualcosa dell'apparato: non è solo la riga comparsa con la spunta.</summary>
        internal bool Scritta => new[] { Apparato, PartNumber, SerialRimosso, SerialInstallato, Revisione }.Any(c => !string.IsNullOrWhiteSpace(c));
    }

    /// <summary>Il lavoro su una cabina: una mail. I documenti e la mail portano il primo ticket; gli altri servono alle NC.</summary>
    /// <param name="Treno">Il numero com'è nel database, senza zeri davanti.</param>
    /// <param name="Cabina">«1» o «2».</param>
    /// <param name="Avviso">Il numero dell'avviso del cliente; vuoto se non si conosce ancora.</param>
    public sealed record LavoroCabina(string Ticket, string Treno, string Cabina, string Software, string Avviso = "")
    {
        /// <summary>L'ordine di lavoro del cliente: il nome del file nella cartella del treno; null se non c'è ancora.</summary>
        public string? OrdineDiLavoro { get; init; }

        /// <summary>Gli altri ticket della stessa cabina: di solito uno per ogni apparato sostituito oltre al primo.</summary>
        public IReadOnlyList<string> AltriTicket { get; init; } = [];

        /// <summary>Gli apparati sostituiti in questa cabina, ognuno con la sua NC.</summary>
        public IReadOnlyList<Sostituzione> Sostituzioni { get; init; } = [];

        /// <summary>Quando la bozza della mail è stata aperta in Outlook l'ultima volta.</summary>
        public DateTime? Bozza { get; init; }
    }

    /// <summary>Un documento generato dal programma.</summary>
    /// <param name="Impronta">SHA-256 del file com'è stato scritto: se adesso è un'altra, qualcuno ci ha lavorato (la firma).</param>
    /// <param name="Dati">L'impronta dei dati da cui è nato: se adesso è un'altra, l'intervento è cambiato dopo.</param>
    /// <param name="Timbro">L'impronta di CID e firma delle Impostazioni quando è nato: se adesso è un'altra, si può rifare. Vuota se non ce n'erano.</param>
    /// <param name="Firmato">Il programma ci ha messo davvero la firma del tecnico: non va più firmato a mano.</param>
    public sealed record DocumentoFatto(string Impronta, string Dati, string Timbro = "", bool Firmato = false);

    /// <summary>
    /// Un intervento a IMC Fiorenza: i dati si scrivono una volta sola, qui, e ne escono cartelle, documenti, archivi e mail. Immutabile:
    /// ogni modifica passa da <see cref="ArchivioInterventi"/>, che la salva.
    /// </summary>
    public sealed record Intervento
    {
        public string Id { get; init; } = Guid.NewGuid().ToString("N");

        /// <summary>Il tipo di treno com'è nel database, es. «ETR521-S1».</summary>
        public string Tipo { get; init; } = string.Empty;

        /// <summary>Uno o due lavori: due cabine dello stesso treno, o due treni dello stesso tipo.</summary>
        public IReadOnlyList<LavoroCabina> Lavori { get; init; } = [];

        public string Impianto { get; init; } = Impianti.Fiorenza;

        /// <summary>Il giorno dell'intervento.</summary>
        public DateTime Giorno { get; init; }

        /// <summary>Chi lo fa, come lo scrivono i file: «Rossi M».</summary>
        public string Tecnico { get; init; } = string.Empty;

        /// <summary>Le cartelle LOG e DUMP di questo intervento, dentro «work».</summary>
        public IReadOnlyList<CartellaPrevista> Cartelle { get; init; } = [];

        public string Avaria { get; init; } = string.Empty;
        public string Descrizione { get; init; } = string.Empty;
        public string TipoIntervento { get; init; } = TipiIntervento.Correttiva;

        /// <summary>Come la scrive il foglio di lavoro, es. «18/12/2026 - 08:27»; vuota per una programmata.</summary>
        public string DataAvaria { get; init; } = string.Empty;

        public string OraInizio { get; init; } = string.Empty;
        public string OraFine { get; init; } = string.Empty;

        /// <summary>Il tempo effettivo scritto a mano, «02:45»; null se si calcola dagli orari, come di solito.</summary>
        public string? TempoManuale { get; init; }

        /// <summary>Altri file della cartella del treno da allegare a ogni mail (collaudi, test report).</summary>
        public IReadOnlyList<string> Allegati { get; init; } = [];

        /// <summary>Gli strumenti di misura usati, com'erano quando sono stati scelti: vanno nel foglio di lavoro, che si allega alla mail, in quest'ordine.</summary>
        public IReadOnlyList<Strumento> Strumenti { get; init; } = [];

        /// <summary>
        /// Ciò che il tecnico ha corretto a mano nella pagina di un documento, per documento e per campo: rigenerandolo resta valido.
        /// </summary>
        public IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> Correzioni { get; init; } =
            new Dictionary<string, IReadOnlyDictionary<string, string>>();

        /// <summary>
        /// Ciò che lo stesso tecnico aveva scritto a mano nel suo ultimo foglio di lavoro e che non cambia da un intervento all'altro
        /// (<see cref="Documenti.Precompilazione.Abituali"/>): telefono, come si presenta. Fissato quando l'intervento nasce.
        /// </summary>
        public IReadOnlyDictionary<string, string> Abituali { get; init; } = new Dictionary<string, string>();

        /// <summary>I documenti generati, per percorso dentro «work».</summary>
        public IReadOnlyDictionary<string, DocumentoFatto> Generati { get; init; } = new Dictionary<string, DocumentoFatto>();

        /// <summary>I ticket per cui si è premuto «Scrivi nel report».</summary>
        public IReadOnlyList<string> TicketNelReport { get; init; } = [];

        /// <summary>Gli apparati tolti da qui quando il loro pezzo era già stato consegnato: riscritti, magari nell'altra cabina, lo sono ancora.</summary>
        public IReadOnlyList<Sostituzione> GiaConsegnate { get; init; } = [];

        /// <summary>Per ogni ticket c'è già una riga nel Report Interventi. È un promemoria: per concludere l'intervento non serve.</summary>
        [System.Text.Json.Serialization.JsonIgnore]
        public bool ReportScritto => RigaReport.Di(this).All(r => TicketNelReport.Contains(r.Ticket));

        /// <summary>
        /// Nelle cartelle LOG e DUMP si è visto almeno un file: nel Report Interventi va «Si» in «Scarico dati». Resta vero anche quando, a lavoro finito, le
        /// cartelle si tolgono da «work».
        /// </summary>
        public bool Scaricati { get; init; }

        /// <summary>Quando gli archivi sono stati inviati al server l'ultima volta.</summary>
        public DateTime? InRete { get; init; }

        /// <summary>Di ogni lavoro è già stata preparata la mail. LOG e DUMP vengono dopo e qui non contano: non sono sempre richiesti. Si calcola ogni volta.</summary>
        [System.Text.Json.Serialization.JsonIgnore]
        public bool Concluso => Lavori.Count > 0 && Lavori.All(l => l.Bozza is not null);

        /// <summary>Per titoli e notifiche: «ETR522-017 Cab1 e Cab2».</summary>
        [System.Text.Json.Serialization.JsonIgnore]
        public string Titolo => string.Join(" · ", PerTreno().Select(t => $"{NomiFiorenza.Treno(Tipo, t[0].Treno)} {string.Join(" e ", t.Select(l => $"Cab{l.Cabina}"))}"));

        /// <summary>I lavori per treno: un treno ha un foglio di lavoro e una dichiarazione soli, anche se le cabine sono due.</summary>
        public IEnumerable<IReadOnlyList<LavoroCabina>> PerTreno() => Lavori.GroupBy(l => l.Treno).Select(IReadOnlyList<LavoroCabina> (g) => [.. g.OrderBy(l => l.Cabina, StringComparer.Ordinal)]);

        /// <summary>
        /// I lavori come li ordina il cliente: ogni gruppo ha un avviso e un ordine di lavoro soli. In una scadenza sono gli stessi per tutto il treno, in una
        /// correttiva ogni cabina ha i suoi. Due cabine che in una scadenza ne hanno già di diversi restano separate: quale tenere lo decide il tecnico.
        /// </summary>
        public IEnumerable<IReadOnlyList<LavoroCabina>> PerOrdine() => TipoIntervento != TipiIntervento.Programmata ? Lavori.Select(IReadOnlyList<LavoroCabina> (l) => [l])
            : PerTreno().SelectMany(IEnumerable<IReadOnlyList<LavoroCabina>> (t) => t.DistinctBy(l => (l.Avviso, l.OrdineDiLavoro)).Count() == 1 ? [t] : t.Select(IReadOnlyList<LavoroCabina> (l) => [l]));

        /// <summary>In una scadenza, l'avviso e l'ordine di lavoro di una cabina valgono anche per l'altra che non li ha. Se ne hanno di diversi non cambia nulla.</summary>
        public Intervento ConOrdineUnico()
        {
            if (TipoIntervento != TipiIntervento.Programmata) return this;
            var i = this;
            foreach (var treno in PerTreno())
            {
                string[] avvisi = [.. treno.Select(l => l.Avviso).Where(a => a.Length > 0).Distinct()], ordini = [.. treno.Select(l => l.OrdineDiLavoro).OfType<string>().Distinct()];
                if (avvisi.Length > 1 || ordini.Length > 1) continue;
                var (avviso, ordine) = (avvisi.FirstOrDefault() ?? string.Empty, ordini.FirstOrDefault());
                foreach (var lavoro in treno.Where(l => (l.Avviso, l.OrdineDiLavoro) != (avviso, ordine))) i = i.Con(lavoro, l => l with { Avviso = avviso, OrdineDiLavoro = ordine });
            }
            return i;
        }

        /// <summary>Le cartelle SR… LOG e SR… DUMP, con il percorso dentro «work».</summary>
        public IEnumerable<string> CartelleLogDump() => CreazioneCartelle.Sottocartelle(Cartelle);

        /// <summary>La cartella del treno di un lavoro, dentro «work».</summary>
        public string CartellaDi(LavoroCabina lavoro) => PianoIntervento.Sigla(Tipo, lavoro.Treno);

        /// <summary>
        /// L'intervento senza un apparato sostituito. Le NC dopo la sua scalano di un posto, e con loro le correzioni del tecnico: quelle di un
        /// apparato non devono finire nella NC di un altro.
        /// </summary>
        /// <param name="posto">Quale, da zero.</param>
        public Intervento SenzaSostituzione(LavoroCabina lavoro, int posto)
        {
            ArgumentNullException.ThrowIfNull(lavoro);
            var correzioni = Correzioni.ToDictionary(c => c.Key, c => c.Value);
            for (int n = posto; n < lavoro.Sostituzioni.Count; n++)
            {
                correzioni.Remove(DocumentiIntervento.ChiaveNc(lavoro, n));
                if (correzioni.GetValueOrDefault(DocumentiIntervento.ChiaveNc(lavoro, n + 1)) is { } dopo) correzioni[DocumentiIntervento.ChiaveNc(lavoro, n)] = dopo;
            }
            return Con(lavoro, l => l with { Sostituzioni = [.. l.Sostituzioni.Where((_, n) => n != posto)] }) with { Correzioni = correzioni, GiaConsegnate = ConConsegnate(lavoro.Sostituzioni.Skip(posto).Take(1)) };
        }

        /// <summary>
        /// L'intervento senza nessun apparato sostituito, in nessuna cabina: spariscono anche dalle correzioni fatte a mano, cioè le NC intere e, nel
        /// foglio di lavoro, le righe dei componenti. Le altre correzioni restano.
        /// </summary>
        public Intervento SenzaSostituzioni()
        {
            var celle = Documenti.FoglioLavoro.Apparati.Righe.SelectMany(r => r.Tutti).ToHashSet();
            var correzioni = new Dictionary<string, IReadOnlyDictionary<string, string>>();
            foreach (var (documento, campi) in Correzioni.Where(c => !c.Key.StartsWith(DocumentiIntervento.PrefissoNc, StringComparison.Ordinal)))
            {
                var restano = documento.StartsWith(DocumentiIntervento.PrefissoReport, StringComparison.Ordinal) ? campi.Where(c => !celle.Contains(c.Key)).ToDictionary(c => c.Key, c => c.Value) : campi;
                if (restano.Count > 0) correzioni[documento] = restano;
            }
            return this with { Lavori = [.. Lavori.Select(l => l with { Sostituzioni = [] })], Correzioni = correzioni, GiaConsegnate = ConConsegnate(Lavori.SelectMany(l => l.Sostituzioni)) };
        }

        private IReadOnlyList<Sostituzione> ConConsegnate(IEnumerable<Sostituzione> tolte) => [.. GiaConsegnate, .. tolte.Where(s => s.Consegna is not null)];

        /// <summary>L'intervento con un lavoro sostituito.</summary>
        public Intervento Con(LavoroCabina lavoro, Func<LavoroCabina, LavoroCabina> modifica) =>
            this with { Lavori = [.. Lavori.Select(l => l.Ticket == lavoro.Ticket && l.Treno == lavoro.Treno && l.Cabina == lavoro.Cabina ? modifica(l) : l)] };
    }
}
