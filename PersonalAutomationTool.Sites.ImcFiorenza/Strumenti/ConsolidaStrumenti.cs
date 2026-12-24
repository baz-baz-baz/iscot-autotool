using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Strumenti
{
    /// <summary>Uno strumento com'è scritto in un documento.</summary>
    /// <param name="Giorno">Il giorno dell'intervento, dal nome del file; null se non si capisce.</param>
    /// <param name="File">Il solo nome del documento.</param>
    internal sealed record Citazione(string Nome, string Seriale, string Scadenza, DateOnly? Giorno, string File);

    /// <summary>Uno strumento ricavato da tutte le sue citazioni.</summary>
    /// <param name="Anomalie">Ciò che non torna, da mostrare prima di registrarlo: date scartate, seriali scritti in altro modo, una citazione sola.</param>
    internal sealed record StrumentoConsolidato(Strumento Strumento, IReadOnlyList<Citazione> Citazioni, IReadOnlyList<string> Anomalie);

    /// <param name="Scartate">Le citazioni che non si riescono ad attribuire a uno strumento, con il motivo.</param>
    internal sealed record EsitoConsolidamento(IReadOnlyList<StrumentoConsolidato> Strumenti, IReadOnlyList<string> Scartate);

    /// <summary>
    /// Da molte citazioni scritte a mano a uno strumento per numero di serie. Funzione pura: le stesse citazioni danno sempre lo stesso esito.
    ///
    /// <para>
    /// <b>Chi è.</b> Si raggruppa per <see cref="Strumento.ChiaveDi"/>. Un seriale scritto male (una cifra in più o diversa in uno lungo; una lettera
    /// diversa, a parità di cifre e di strumento) va con quello che gli somiglia, se quello è molto più citato. Dove al posto del seriale c'è il modello
    /// («123/4», «ABC-12D34») si risale allo strumento con quel modello. I numeri brevi della stessa serie (ABC-003, ABC-005) non si confondono mai.
    /// </para>
    /// <para>
    /// <b>Fino a quando.</b> Vale la scadenza più recente fra quelle confermate: scritta almeno due volte e in almeno un quarto dei documenti
    /// da quando compare. Una data più lontana scritta di rado, mentre tutti continuano a scriverne un'altra, è un errore di battitura: non
    /// allunga la vita a uno strumento scaduto, ma si segnala. Se nessuna è confermata vale la più recente, e si segnala anche questo.
    /// </para>
    /// </summary>
    internal static partial class ConsolidaStrumenti
    {
        /// <summary>Da quante cifre un seriale è abbastanza lungo perché uno sbaglio di un carattere non lo confonda con un altro strumento.</summary>
        private const int SerialeLungo = 8;

        /// <summary>Sotto questa lunghezza un modello scritto al posto del seriale comparirebbe per caso nel nome di un altro strumento.</summary>
        private const int ModelloCorto = 4;

        public static EsitoConsolidamento Consolida(IEnumerable<Citazione> citazioni)
        {
            var scartate = new List<string>();
            var gruppi = new Dictionary<string, List<Citazione>>();
            foreach (var c in citazioni)
            {
                string chiave = Strumento.ChiaveDi(c.Seriale);
                if (chiave.Length == 0) scartate.Add($"«{c.Nome}» senza numero di serie ({c.File})");
                else if (gruppi.TryGetValue(chiave, out var gruppo)) gruppo.Add(c);
                else gruppi[chiave] = [c];
            }

            var varianti = Riunisci(gruppi);
            var strumenti = gruppi.Values.Select(g => Consolida(g, varianti)).OrderBy(s => s.Strumento.Nome, StringComparer.OrdinalIgnoreCase)
                .ThenBy(s => s.Strumento.Seriale, StringComparer.OrdinalIgnoreCase).ToList();

            // Stesso tipo e stessa scadenza con due numeri diversi, citati poco: forse il numero del costruttore e quello aziendale.
            for (int a = 0; a < strumenti.Count; a++)
                for (int b = 0; b < strumenti.Count; b++)
                    if (a != b && strumenti[a].Strumento is { Scadenza: { } fino } uno && strumenti[b].Strumento is var altro && altro.Scadenza == fino && altro.Nome == uno.Nome)
                        strumenti[a] = strumenti[a] with { Anomalie = [.. strumenti[a].Anomalie, $"stesso tipo e stessa scadenza di {altro.Seriale}: forse è lo stesso strumento"] };
            return new EsitoConsolidamento(strumenti, scartate);
        }

        /// <summary>Porta i seriali scritti male, e i modelli scritti al loro posto, nel gruppo dello strumento giusto. Dice quali.</summary>
        private static HashSet<Citazione> Riunisci(Dictionary<string, List<Citazione>> gruppi)
        {
            var spostate = new HashSet<Citazione>(ReferenceEqualityComparer.Instance);
            foreach (string chiave in gruppi.OrderBy(g => g.Value.Count).ThenBy(g => g.Key, StringComparer.Ordinal).Select(g => g.Key).ToList())
            {
                var poche = gruppi[chiave];
                var candidati = gruppi.Where(g => g.Key != chiave && Tipo(g.Value) == Tipo(poche)).ToList();
                var giusto = candidati.FirstOrDefault(g => chiave.Length >= ModelloCorto && g.Value.Any(c => Strumento.ChiaveDi(c.Nome).Contains(chiave, StringComparison.Ordinal)));
                if (giusto.Value is null)
                    giusto = candidati.Where(g => g.Value.Count >= 3 * poche.Count && Somiglia(chiave, g.Key)).OrderByDescending(g => g.Value.Count).FirstOrDefault();
                if (giusto.Value is null) continue;
                foreach (var c in poche) spostate.Add(c);
                giusto.Value.AddRange(poche);
                gruppi.Remove(chiave);
            }
            return spostate;
        }

        private static StrumentoConsolidato Consolida(List<Citazione> citazioni, HashSet<Citazione> varianti)
        {
            var anomalie = new List<string>();
            string seriale = PiuFrequente(citazioni.Where(c => !varianti.Contains(c)).Select(c => c.Seriale.Trim().ToUpperInvariant()));
            foreach (var altri in citazioni.Where(varianti.Contains).GroupBy(c => c.Seriale.Trim(), StringComparer.OrdinalIgnoreCase))
                anomalie.Add($"numero di serie scritto «{altri.Key}» {Volte(altri.Count())}");

            var date = citazioni.Select(c => (Data: Strumento.LeggiData(c.Scadenza), c.Giorno, c.Scadenza)).ToList();
            foreach (var illeggibile in date.Where(d => d.Data is null).GroupBy(d => d.Scadenza.Trim()))
                anomalie.Add(illeggibile.Key.Length == 0 ? $"scadenza mancante {Volte(illeggibile.Count())}" : $"scadenza illeggibile «{illeggibile.Key}» {Volte(illeggibile.Count())}");

            var perData = date.Where(d => d.Data is not null).GroupBy(d => d.Data!.Value).OrderByDescending(g => g.Key).ToList();
            var valida = perData.FirstOrDefault(g => g.Count() >= 2 && 4 * g.Count() >= date.Count(d => d.Data is not null && (d.Giorno ?? DateOnly.MaxValue) >= g.Min(x => x.Giorno ?? DateOnly.MaxValue)));
            if (valida is null && perData.Count > 0)
            {
                valida = perData[0];
                anomalie.Add(citazioni.Count == 1 ? "citato una volta sola: controlla la targhetta" : "nessuna scadenza confermata da due documenti: vale la più recente, controlla la targhetta");
            }
            foreach (var scartata in perData.Where(g => g != valida))
                anomalie.Add($"scadenza {scartata.Key.ToString(Strumento.FormatoData, CultureInfo.InvariantCulture)} {Volte(scartata.Count())}: {(scartata.Key > valida!.Key ? "più lontana ma non confermata, scartata" : "superata da quella più recente")}");

            return new StrumentoConsolidato(new Strumento(0, NomeCompleto(citazioni, seriale), seriale, valida?.Key, string.Empty), citazioni, anomalie);
        }

        private static string Volte(int n) => n == 1 ? "1 volta" : $"{n} volte";

        private static string PiuFrequente(IEnumerable<string> testi) => testi.GroupBy(t => t).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal).First().Key;

        // ------------------------------------------------------------------ nomi

        /// <summary>
        /// Il nome per esteso: i tipi che Fiorenza usa si riconoscono anche abbreviati o con refusi («Gen. di cod.», «Chiave dinanometrica»), con il
        /// modello più citato in coda. Uno strumento mai visto tiene il nome più lungo con cui è stato scritto.
        /// </summary>
        private static string NomeCompleto(List<Citazione> citazioni, string seriale)
        {
            string tipo = Tipo(citazioni);
            if (tipo.Length == 0) return citazioni.Select(c => c.Nome.Trim()).MaxBy(n => n.Length) ?? seriale;
            var modelli = citazioni.SelectMany(c => Modelli().Matches(c.Nome.ToUpperInvariant() + (c.Seriale.Contains('/', StringComparison.Ordinal) ? " " + c.Seriale.ToUpperInvariant() : string.Empty)).Select(m => m.Value))
                .Where(m => Strumento.ChiaveDi(m) != Strumento.ChiaveDi(seriale)).ToList();
            string marca = citazioni.Any(c => Marca().IsMatch(c.Nome)) ? " Beta" : string.Empty;
            return $"{tipo}{marca}{(modelli.Count == 0 ? string.Empty : " " + PiuFrequente(modelli))}";
        }

        private static string Tipo(List<Citazione> citazioni) => citazioni.Select(c => Tipo(c.Nome)).Where(t => t.Length > 0).GroupBy(t => t).OrderByDescending(g => g.Count()).FirstOrDefault()?.Key ?? string.Empty;

        private static string Tipo(string nome)
        {
            string lettere = string.Concat(nome.ToUpperInvariant().Where(char.IsAsciiLetter));
            if (lettere.StartsWith("GEN", StringComparison.Ordinal)) return "Generatore di codici RSC";
            if (lettere.Contains("SIMGIT", StringComparison.Ordinal)) return "SIMGIT";
            return lettere.StartsWith("CH", StringComparison.Ordinal) || lettere.Contains("DINAM", StringComparison.Ordinal) ? "Chiave dinamometrica" : string.Empty;
        }

        /// <summary>«ABC-12D34», «123/4»: un codice con un trattino o una barra in mezzo, e almeno una cifra.</summary>
        [GeneratedRegex(@"(?=[A-Z/-]*\d)[A-Z0-9]+[-/][A-Z0-9]*\d[A-Z0-9]*")]
        private static partial Regex Modelli();

        [GeneratedRegex(@"\bBET|DINABETA", RegexOptions.IgnoreCase)]
        private static partial Regex Marca();

        // ------------------------------------------------------------------ seriali simili

        private static bool Somiglia(string a, string b)
        {
            if (Math.Min(a.Length, b.Length) >= SerialeLungo) return Distanza(a, b) == 1;
            static string Cifre(string s) => string.Concat(s.Where(char.IsAsciiDigit));
            return a.Length == b.Length && Cifre(a) == Cifre(b) && Distanza(a, b) == 1;
        }

        /// <summary>Quanti caratteri vanno aggiunti, tolti o cambiati per passare da uno all'altro.</summary>
        private static int Distanza(string a, string b)
        {
            var riga = Enumerable.Range(0, b.Length + 1).ToArray();
            for (int i = 1; i <= a.Length; i++)
            {
                int diagonale = riga[0];
                riga[0] = i;
                for (int j = 1; j <= b.Length; j++)
                {
                    int sopra = riga[j];
                    riga[j] = Math.Min(Math.Min(riga[j] + 1, riga[j - 1] + 1), diagonale + (a[i - 1] == b[j - 1] ? 0 : 1));
                    diagonale = sopra;
                }
            }
            return riga[b.Length];
        }
    }
}
