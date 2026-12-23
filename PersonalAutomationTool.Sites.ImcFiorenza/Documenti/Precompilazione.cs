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

        /// <summary>I campi del foglio di lavoro che un tecnico scrive una volta e poi restano gli stessi: telefono, manutentore, strumenti.</summary>
        internal static IReadOnlyList<string> Abituali { get; } = ["B13", "D13", .. Strumenti.SelectMany(s => new[] { s.Tipo, s.Seriale, s.Scadenza })];

        /// <summary>Ciò che il prossimo intervento dello stesso tecnico riprende da questo: le correzioni al foglio di lavoro che valgono sempre.</summary>
        public static IReadOnlyDictionary<string, string> DaRicordare(Intervento i)
        {
            ArgumentNullException.ThrowIfNull(i);
            var campi = i.Abituali.ToDictionary(c => c.Key, c => c.Value);
            foreach (var (campo, valore) in i.Correzioni.Where(c => c.Key.StartsWith(DocumentiIntervento.PrefissoReport, StringComparison.Ordinal)).SelectMany(c => c.Value).Where(c => Abituali.Contains(c.Key)))
                campi[campo] = valore;
            return campi.Where(c => c.Value.Trim().Length > 0).ToDictionary(c => c.Key, c => c.Value);
        }

        /// <summary>
        /// Gli abituali che valgono per un foglio: gli strumenti solo se si è sostituito un apparato, e mai con la taratura scaduta il giorno
        /// dell'intervento.
        /// </summary>
        internal static IReadOnlyDictionary<string, string> AbitualiPer(Intervento i, IReadOnlyList<LavoroCabina> lavori)
        {
            var campi = i.Abituali.Where(c => Abituali.Contains(c.Key)).ToDictionary(c => c.Key, c => c.Value);
            foreach (var (tipo, seriale, scadenza) in Strumenti)
            {
                bool valido = lavori.Any(l => l.Sostituzioni.Count > 0) && DataOra.Data(campi.GetValueOrDefault(scadenza, string.Empty)) is { } fino && fino >= i.Giorno.Date;
                if (!valido) foreach (string campo in new[] { tipo, seriale, scadenza }) campi.Remove(campo);
            }
            return campi;
        }

        /// <summary>Si è sostituito un apparato, ma nel foglio di lavoro non c'è scritto con quale strumento.</summary>
        internal static bool SenzaStrumenti(Intervento i, IReadOnlyList<LavoroCabina> lavori)
        {
            var scritti = i.Correzioni.GetValueOrDefault(DocumentiIntervento.ChiaveReport(lavori[0]));
            var abituali = AbitualiPer(i, lavori);
            return lavori.Any(l => l.Sostituzioni.Count > 0) &&
                   Strumenti.All(s => (scritti?.GetValueOrDefault(s.Tipo) ?? abituali.GetValueOrDefault(s.Tipo) ?? string.Empty).Trim().Length == 0);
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

            // ELO e STB hanno sottosistema e manuale diversi; per ELO il manuale è già scritto nel modello.
            if (primo.Software.StartsWith("STB", StringComparison.OrdinalIgnoreCase))
                (campi["B18"], campi["H10"], campi["K10"]) = (@"SCMT\STB", "SSB STB ROCK MANUALE", "2.01");
            else if (primo.Software.StartsWith("ELO", StringComparison.OrdinalIgnoreCase)) campi["B18"] = "ELO SCMT";

            int riga = 40;
            foreach (var s in lavori.SelectMany(l => l.Sostituzioni).Take(RigheApparati))
            {
                (campi[$"B{riga}"], campi[$"D{riga}"], campi[$"F{riga}"]) = (NomiFiorenza.ApparatoNelFoglio(s.Apparato), s.PartNumber, s.SerialRimosso);
                (campi[$"H{riga}"], campi[$"J{riga}"], campi[$"L{riga}"]) = (s.PartNumber, s.SerialInstallato, s.Revisione);
                riga++;
            }
            return campi;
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

        /// <summary>Quanto è durato, anche passando la mezzanotte; null se manca un orario o non si capisce.</summary>
        internal static TimeSpan? Durata(Intervento i)
        {
            if (DataOra.Ora(i.OraInizio) is not { } inizio || DataOra.Ora(i.OraFine) is not { } fine || inizio == fine) return null;
            return fine > inizio ? fine - inizio : fine - inizio + TimeSpan.FromDays(1);
        }

        private static DateTime FineGiorno(Intervento i) =>
            DataOra.Ora(i.OraInizio) is { } inizio && DataOra.Ora(i.OraFine) is { } fine && fine < inizio ? i.Giorno.AddDays(1) : i.Giorno;
    }
}
