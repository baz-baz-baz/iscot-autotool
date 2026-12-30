using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using PersonalAutomationTool.Sites.ImcFiorenza.Interventi;
using PersonalAutomationTool.Sites.ImcFiorenza.Posta;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Documenti
{
    /// <summary>
    /// Da un intervento ai campi dei tre documenti, come li compilano i tecnici di Fiorenza. Un campo che qui manca resta com'è nel modello
    /// (contatto del cliente, telefono, documento di riferimento). Funzioni pure.
    /// </summary>
    public static class Precompilazione
    {
        private const string Giorno = "dd/MM/yyyy";

        /// <summary>Quanti apparati sostituiti entrano nel foglio di lavoro.</summary>
        internal const int RigheApparati = 3;

        /// <summary>Gli strumenti utilizzati nel foglio di lavoro: tipo, numero di serie, scadenza della taratura.</summary>
        private static IReadOnlyList<(string Tipo, string Seriale, string Scadenza)> Strumenti { get; } = [("C45", "G45", "K45"), ("C46", "G46", "K46")];

        /// <summary>Quanti strumenti hanno una riga nel foglio di lavoro; gli altri vanno nelle note.</summary>
        internal static int RigheStrumenti => Strumenti.Count;

        /// <summary>Le «Note aggiuntive» del foglio di lavoro.</summary>
        internal const string Note = "B49";

        /// <summary>Gli strumenti che non hanno una riga, uno per riga delle note, con le stesse voci del modulo; vuoto se ci stanno tutti.</summary>
        internal static string StrumentiNelleNote(Intervento i) => string.Join('\n', i.Strumenti.Select((s, n) => (Strumento: s, Numero: n + 1)).Skip(RigheStrumenti).Select(s =>
            string.Join(" - ", new[] { $"Strumento {s.Numero}: {s.Strumento.Nome}", Voce("Numero di serie", s.Strumento.Seriale), Voce("Data scadenza", s.Strumento.TestoScadenza) }.Where(v => v.Length > 0))));

        private static string Voce(string nome, string valore) => valore.Length == 0 ? string.Empty : $"{nome}: {valore}";

        /// <summary>I campi del foglio di lavoro che un tecnico scrive una volta e poi restano gli stessi: telefono e manutentore.</summary>
        internal static IReadOnlyList<string> Abituali { get; } = ["B13", "D13"];

        /// <summary>Ciò che il prossimo intervento dello stesso tecnico riprende da questo: le correzioni al foglio di lavoro che valgono sempre.</summary>
        public static IReadOnlyDictionary<string, string> DaRicordare(Intervento i)
        {
            ArgumentNullException.ThrowIfNull(i);
            var campi = i.Abituali.ToDictionary(c => c.Key, c => c.Value);
            foreach (var (campo, valore) in i.Correzioni.Where(c => c.Key.StartsWith(DocumentiIntervento.PrefissoReport, StringComparison.Ordinal)).SelectMany(c => c.Value).Where(c => Abituali.Contains(c.Key)))
                campi[campo] = valore;
            return campi.Where(c => Abituali.Contains(c.Key) && c.Value.Trim().Length > 0).ToDictionary(c => c.Key, c => c.Value);
        }

        /// <summary>Si è sostituito un apparato, ma nel foglio di lavoro non c'è scritto con quale strumento.</summary>
        internal static bool SenzaStrumenti(Intervento i, IReadOnlyList<LavoroCabina> lavori)
        {
            var scritti = i.Correzioni.GetValueOrDefault(DocumentiIntervento.ChiaveReport(lavori[0]));
            return i.Strumenti.Count == 0 && lavori.Any(l => l.Sostituzioni.Count > 0) && Strumenti.All(s => (scritti?.GetValueOrDefault(s.Tipo) ?? string.Empty).Trim().Length == 0);
        }

        /// <summary>Il foglio di lavoro di un treno, per tutte le cabine su cui si è lavorato.</summary>
        /// <param name="lavori">I lavori sullo stesso treno, in ordine di cabina.</param>
        /// <param name="nomeTecnico">«Rossi Mario», per il riquadro sotto gli orari; vuoto se non si conosce.</param>
        public static IReadOnlyDictionary<string, string> Foglio(Intervento i, IReadOnlyList<LavoroCabina> lavori, string nomeTecnico)
        {
            ArgumentNullException.ThrowIfNull(i);
            var primo = lavori[0];
            string giorno = i.Giorno.ToString(Giorno, CultureInfo.InvariantCulture);
            var campi = new Dictionary<string, string>
            {
                ["J2"] = string.Join('\n', lavori.Select(l => $"TK Cab {l.Cabina} = {l.Ticket}")),
                ["K3"] = giorno,
                ["D10"] = NomiFiorenza.Rotabile(i.Tipo, primo.Treno, lavori.Select(l => l.Cabina)),
                ["H13"] = i.Impianto,
                ["D18"] = primo.Software,
                ["H18"] = $"MAN. {i.TipoIntervento.ToUpperInvariant()}",
                ["K18"] = i.DataAvaria.Trim(),
                ["B21"] = i.Avaria.Trim(),
                ["E24"] = Avvisi(lavori),
                ["B28"] = i.Descrizione.Trim(),
                ["G28"] = giorno,
                ["I28"] = FineGiorno(i).ToString(Giorno, CultureInfo.InvariantCulture),
                ["K28"] = ((FineGiorno(i) - i.Giorno).Days + 1).ToString(CultureInfo.InvariantCulture),
                ["G30"] = i.OraInizio.Trim(),
                ["I30"] = i.OraFine.Trim(),
                ["K30"] = Durata(i) is { } durata ? $"{(int)durata.TotalHours} H - {durata.Minutes} M" : string.Empty,
            };
            if (Avvisi(lavori) is { Length: > 0 } avvisi) campi["B21"] = $"Avviso N°={avvisi} {campi["B21"]}";
            if (nomeTecnico.Length > 0) campi["G31"] = $"ISCOT - {nomeTecnico}";

            campi["B18"] = Sottosistema(primo.Software);
            if (Stb(primo.Software)) (campi["H10"], campi["K10"]) = ("SSB STB ROCK MANUALE", "2.01"); // per ELO il manuale è già scritto nel modello

            foreach (var (posto, strumento) in Strumenti.Zip(i.Strumenti))
                (campi[posto.Tipo], campi[posto.Seriale], campi[posto.Scadenza]) = (strumento.Nome, strumento.Seriale, strumento.TestoScadenza);

            if (StrumentiNelleNote(i) is { Length: > 0 } altri) campi[Note] = altri;

            int riga = 40;
            Sostituzione[] apparati = [.. lavori.SelectMany(l => l.Sostituzioni)];
            foreach (var s in apparati.Any(s => s.Scritta) ? apparati.Take(RigheApparati) : []) // con la sola spunta il foglio è quello di prima
            {
                (campi[$"B{riga}"], campi[$"D{riga}"], campi[$"F{riga}"]) = (NomiFiorenza.ApparatoNelFoglio(s.Apparato), s.PartNumber, s.SerialRimosso);
                (campi[$"H{riga}"], campi[$"J{riga}"], campi[$"L{riga}"]) = (s.PartNumber, s.SerialInstallato, s.Revisione);
                riga++;
            }
            return campi;
        }

        /// <summary>STB Regional, che c'è solo sugli ETR521.</summary>
        private static bool Stb(string software) => software.TrimStart().StartsWith("STB", StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// La voce del menu «Sottosistema SSB» per un software, scritta com'è nel modello. Vuota per un software che non si conosce: il modello parte da
        /// «ELO SCMT», che lì sarebbe un'affermazione inventata; la sceglie il tecnico.
        /// </summary>
        internal static string Sottosistema(string software)
        {
            string sw = software.Trim();
            if (Stb(sw)) return "SCMT";
            if (!sw.StartsWith("ELO", StringComparison.OrdinalIgnoreCase)) return string.Empty;
            return sw.Contains("BL3", StringComparison.OrdinalIgnoreCase) ? "ELO ERTMS SCMT" : sw.EndsWith("0009", StringComparison.Ordinal) ? "ELO SCMT" : string.Empty;
        }

        /// <summary>La dichiarazione di conformità di un treno. La firma la mette il tecnico.</summary>
        public static IReadOnlyDictionary<string, string> Ddc(Intervento i, IReadOnlyList<LavoroCabina> lavori)
        {
            ArgumentNullException.ThrowIfNull(i);
            string flotta = NomiFiorenza.Flotta(i.Tipo);
            var campi = new Dictionary<string, string>
            {
                ["convoglio"] = NomiFiorenza.Numero(lavori[0].Treno),
                ["giorno"] = i.Giorno.ToString("dd", CultureInfo.InvariantCulture),
                ["mese"] = i.Giorno.ToString("MM", CultureInfo.InvariantCulture),
                ["anno"] = i.Giorno.ToString("yyyy", CultureInfo.InvariantCulture),
                ["avviso"] = Avvisi(lavori),
                ["data"] = i.Giorno.ToString(Giorno, CultureInfo.InvariantCulture),
                ["referente"] = i.Tecnico,
                [flotta.ToLowerInvariant()] = CampoDocumento.Spuntata,
                [flotta == "ETR521" ? "pdm521" : "pdm421522"] = CampoDocumento.Spuntata,
            };
            for (int n = 0; n < Math.Min(2, lavori.Count); n++)
                (campi[$"loco{n + 1}"], campi[$"loco{n + 1}ok"]) = ($"DM{lavori[n].Cabina}", CampoDocumento.Spuntata);
            return campi;
        }

        /// <summary>La NC manuale di un apparato sostituito.</summary>
        /// <param name="n">Quale degli apparati sostituiti nella cabina, da zero.</param>
        public static IReadOnlyDictionary<string, string> Nc(Intervento i, LavoroCabina l, int n)
        {
            ArgumentNullException.ThrowIfNull(i);
            var s = l.Sostituzioni[n];
            return new Dictionary<string, string>
            {
                ["A3"] = Durata(i) is { } durata ? $"{(int)durata.TotalHours}:{durata.Minutes:00}" : string.Empty,
                ["C3"] = i.Impianto,
                ["D3"] = NomiFiorenza.TicketNc(l, n),
                ["E3"] = NomiFiorenza.Veicolo(i.Tipo, l.Cabina),
                ["F3"] = NomiFiorenza.Numero(l.Treno),
                ["A5"] = i.Giorno.ToString(Giorno, CultureInfo.InvariantCulture),
                ["A7"] = i.Avaria.Trim(),
                ["B11"] = s.Apparato,
                ["C11"] = s.PartNumber,
                ["D11"] = s.SerialRimosso,
                ["E11"] = s.SerialInstallato,
                ["F11"] = s.Revisione,
            };
        }

        /// <summary>I numeri degli avvisi, senza ripetizioni: due cabine ne hanno spesso uno solo.</summary>
        private static string Avvisi(IEnumerable<LavoroCabina> lavori) => string.Join(" - ", lavori.Select(l => l.Avviso).Where(a => a.Length > 0).Distinct());

        /// <summary>Il tempo effettivo: quello scritto a mano, se il tecnico l'ha voluto, altrimenti quello degli orari. Null se manca o non si capisce.</summary>
        internal static TimeSpan? Durata(Intervento i) => i.TempoManuale is { } manuale ? DataOra.Ora(manuale) : DagliOrari(i);

        /// <summary>Quanto passa dall'inizio alla fine, anche oltre la mezzanotte; null se manca un orario o non si capisce.</summary>
        internal static TimeSpan? DagliOrari(Intervento i)
        {
            if (DataOra.Ora(i.OraInizio) is not { } inizio || DataOra.Ora(i.OraFine) is not { } fine || inizio == fine) return null;
            return fine > inizio ? fine - inizio : fine - inizio + TimeSpan.FromDays(1);
        }

        /// <summary>Il giorno in cui si è finito: quello dopo, se nel mezzo c'è la mezzanotte.</summary>
        internal static DateTime FineGiorno(Intervento i) =>
            DataOra.Ora(i.OraInizio) is { } inizio && DataOra.Ora(i.OraFine) is { } fine && fine < inizio ? i.Giorno.AddDays(1) : i.Giorno;
    }
}
