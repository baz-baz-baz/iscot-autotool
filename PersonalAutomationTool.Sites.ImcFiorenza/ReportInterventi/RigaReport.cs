using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using PersonalAutomationTool.Sites.ImcFiorenza.Componenti;
using PersonalAutomationTool.Sites.ImcFiorenza.Interventi;

namespace PersonalAutomationTool.Sites.ImcFiorenza.ReportInterventi
{
    /// <summary>Le colonne del foglio «Interventi Service», con le voci dei suoi menu che il programma sceglie da sé.</summary>
    internal static class Colonne
    {
        public const string Numero = "A", Chiamata = "B", Sito = "C", Ticket = "D", Ordine = "E", Cliente = "F", Giorno = "G", Inizio = "H", Fine = "I", Flotta = "J", Treno = "K",
            Tipologia = "L", Avaria = "M", Categoria = "N", ScaricoDati = "O", Materiale = "P", Descrizione = "Q", LruRimossa = "R", SerialeRimosso = "S", RevisioneRimossa = "T",
            LruInstallata = "U", SerialeInstallato = "V", RevisioneInstallata = "W", Tecnico = "X", TecnicoCliente = "Y", Note = "Z", Software = "AA";

        public const string ConSostituzione = "CORRETTIVA CON SOSTITUZIONE", SenzaSostituzione = "CORRETTIVA SENZA SOSTITUZIONE", NullaRiscontrato = "NULLA RISCONTRATO",
            ManutenzioneProgrammata = "MANUTENZIONE PROGRAMMATA", Altro = "Altro", Si = "Si", No = "No";

        /// <summary>Quelle da compilare, nell'ordine del foglio: tutte tranne il numero progressivo.</summary>
        public static IReadOnlyList<string> DaCompilare { get; } =
        [
            Chiamata, Sito, Ticket, Ordine, Cliente, Giorno, Inizio, Fine, Flotta, Treno, Tipologia, Avaria, Categoria, ScaricoDati, Materiale, Descrizione, LruRimossa, SerialeRimosso, RevisioneRimossa,
            LruInstallata, SerialeInstallato, RevisioneInstallata, Tecnico, TecnicoCliente, Note, Software,
        ];

        /// <summary>L'apparato sostituito.</summary>
        public static IReadOnlyList<string> Apparato { get; } = [LruRimossa, SerialeRimosso, RevisioneRimossa, LruInstallata, SerialeInstallato, RevisioneInstallata];

        /// <summary>Ciò che cambia da un ticket all'altro dello stesso intervento.</summary>
        public static IReadOnlyList<string> DelTicket { get; } = [Ordine, Treno, Tipologia, Avaria, Categoria, Materiale, Descrizione, Software, .. Apparato];

        /// <summary>Quelle da non dimenticare, che la pagina mette in evidenza.</summary>
        public static IReadOnlyList<string> Importanti { get; } =
            [Chiamata, Sito, Ticket, Ordine, Cliente, Giorno, Inizio, Fine, Flotta, Treno, Tipologia, Avaria, Categoria, ScaricoDati, Descrizione, Tecnico, Software];
    }

    /// <summary>
    /// Ciò che un intervento sa già di una riga del Report Interventi: serve a riempire i campi, che il tecnico controlla prima di scrivere. Il file
    /// vuole una riga per ogni avaria, cioè per ogni ticket, e una per ogni apparato sostituito.
    /// </summary>
    /// <param name="Chiave">La distingue dalle altre dell'intervento.</param>
    /// <param name="Valori">Per colonna; ciò che manca è vuoto.</param>
    public sealed partial record RigaReport(string Chiave, IReadOnlyDictionary<string, string> Valori)
    {
        private const string Giorno = "dd/MM/yyyy";

        public string this[string colonna] => Valori.GetValueOrDefault(colonna, string.Empty);

        public string Ticket => this[Colonne.Ticket];

        /// <summary>Le righe di un intervento, cabina per cabina.</summary>
        public static IReadOnlyList<RigaReport> Di(Intervento i)
        {
            ArgumentNullException.ThrowIfNull(i);
            var righe = new List<RigaReport>();
            foreach (var l in i.Lavori)
            {
                string cabina = $"{l.Treno}/{l.Cabina}/";
                for (int n = 0; n < l.Sostituzioni.Count; n++) righe.Add(Crea(i, l, $"{cabina}apparato{n + 1}", NomiFiorenza.TicketNc(l, n), l.Sostituzioni[n]));
                // Un ticket senza apparato è un'altra avaria della stessa cabina.
                var coperti = l.Sostituzioni.Select((_, n) => NomiFiorenza.TicketNc(l, n)).ToHashSet();
                foreach (string ticket in l.AltriTicket.Prepend(l.Ticket).Where(t => !coperti.Contains(t)).Distinct()) righe.Add(Crea(i, l, cabina + ticket, ticket, null));
            }
            return righe;
        }

        private static RigaReport Crea(Intervento i, LavoroCabina l, string chiave, string ticket, Sostituzione? s)
        {
            // «NULLA RISCONTRATO» e «CABLAGGIO» hanno una NC, ma non un pezzo sostituito.
            string voce = s?.PartNumber.Trim() == VoceComponente.SenzaCodice ? s!.Apparato.Trim() : string.Empty;
            if (voce.Length > 0) s = null;
            string giorno = i.Giorno.ToString(Giorno, CultureInfo.InvariantCulture), avaria = i.Avaria.Trim();
            string lru = s is null ? string.Empty : $"{s.PartNumber.Trim()} {s.Apparato.Trim()}".Trim();
            return new RigaReport(chiave, new Dictionary<string, string>
            {
                [Colonne.Chiamata] = giorno,
                [Colonne.Sito] = i.Impianto == Impianti.Fiorenza ? "Milano Fiorenza" : i.Impianto.Replace("IMC ", string.Empty, StringComparison.Ordinal),
                [Colonne.Ticket] = ticket,
                [Colonne.Ordine] = l.Avviso,
                [Colonne.Cliente] = "Hitachi",
                [Colonne.Giorno] = giorno,
                [Colonne.Inizio] = i.OraInizio.Trim(),
                [Colonne.Fine] = i.OraFine.Trim(),
                [Colonne.Flotta] = i.Tipo,
                [Colonne.Treno] = $"Treno {l.Treno.PadLeft(2, '0')} Cab {l.Cabina}",
                [Colonne.Tipologia] = NonRiscontrata().IsMatch(voce) ? Colonne.NullaRiscontrato : Tipologia(i, s is not null),
                [Colonne.Avaria] = l.Avviso.Length > 0 && avaria.Length > 0 ? $"Avviso N°={l.Avviso} {avaria}" : avaria,
                [Colonne.Categoria] = Categoria($"{avaria} {s?.Apparato}{voce}"),
                [Colonne.ScaricoDati] = i.Scaricati ? Colonne.Si : Colonne.No,
                [Colonne.Materiale] = s is null ? string.Empty : "HR STS",
                [Colonne.Descrizione] = i.Descrizione.Trim(),
                [Colonne.LruRimossa] = lru,
                [Colonne.SerialeRimosso] = s?.SerialRimosso.Trim() ?? string.Empty,
                [Colonne.RevisioneRimossa] = s?.Revisione.Trim() ?? string.Empty,
                [Colonne.LruInstallata] = lru,
                [Colonne.SerialeInstallato] = s?.SerialInstallato.Trim() ?? string.Empty,
                [Colonne.RevisioneInstallata] = s?.Revisione.Trim() ?? string.Empty,
                [Colonne.Tecnico] = i.Tecnico.Trim().Length == 0 ? string.Empty : $"Iscot - {i.Tecnico.Trim()}",
                [Colonne.Software] = l.Software,
            });
        }

        /// <summary>La tipologia secondo la legenda del file: «nulla riscontrato» è un guasto segnalato che il controllo non ha ritrovato.</summary>
        internal static string Tipologia(Intervento i, bool conSostituzione) =>
            conSostituzione ? Colonne.ConSostituzione
            : i.TipoIntervento == TipiIntervento.Programmata ? Colonne.ManutenzioneProgrammata
            : NonRiscontrata().IsMatch(i.Descrizione) ? Colonne.NullaRiscontrato : Colonne.SenzaSostituzione;

        /// <summary>La categoria che si capisce dal testo dell'avaria; «Altro» se nessuna.</summary>
        internal static string Categoria(string avaria) => Indizi.FirstOrDefault(i => i.Indizio.IsMatch(avaria)).Categoria ?? Colonne.Altro;

        private static IReadOnlyList<(Regex Indizio, string Categoria)> Indizi { get; } =
        [
            (Odometria(), "Odometria"), (Rsdd(), "Ver RSDD"), (Vigilante(), "Ver Vigilante"), (Ridondanza(), "Perdita Rid. SSB"), (Dmi(), "Oscuram DMI"),
        ];

        [GeneratedRegex(@"\bnon\s+si\s+riscontra|\bnulla\s+(di\s+)?(anomalo|riscontrato)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
        private static partial Regex NonRiscontrata();

        [GeneratedRegex(@"tornitura|odometr|tachimetr", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
        private static partial Regex Odometria();

        [GeneratedRegex(@"\b(RSDD|BTM|BLRX|BLTX)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
        private static partial Regex Rsdd();

        [GeneratedRegex(@"vigilant", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
        private static partial Regex Vigilante();

        [GeneratedRegex(@"ridondanza", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
        private static partial Regex Ridondanza();

        [GeneratedRegex(@"\b(DMI|MMI)\b|monitor|display|schermo", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
        private static partial Regex Dmi();
    }
}
