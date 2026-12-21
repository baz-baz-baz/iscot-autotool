using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Dati
{
    /// <summary>La versione scelta per un treno in una famiglia software, con il perché.</summary>
    /// <param name="ValoreOriginale">La cella della riga di riferimento, com'era scritta.</param>
    /// <param name="Riga">La riga di riferimento: l'ultima del report con la versione scelta.</param>
    /// <param name="Data">La data di quella riga, com'è nel report.</param>
    /// <param name="Descrizione">Occorrenze, versioni scartate, refusi ripuliti.</param>
    /// <param name="Motivo">Perché il treno va verificato a mano; null se la scelta è pacifica.</param>
    /// <param name="UltimaVersione">La versione scritta nell'ultima riga del treno: può essere più vecchia di quella scelta.</param>
    internal sealed record SceltaSoftware(
        string Famiglia, string Versione, string ValoreOriginale, int Riga, DateOnly? Data, string Descrizione, string? Motivo, string UltimaVersione);

    /// <summary>Un treno del report. <paramref name="Software"/> è null se nessuna riga ha una versione valida: non si inventa.</summary>
    internal sealed record TrenoAnalizzato(string Flotta, string Numero, SceltaSoftware? Software);

    /// <summary>Una riga del report che non è servita a scegliere una versione, e perché.</summary>
    public sealed record RigaEsclusa(int Riga, string Flotta, string Treno, string Valore, string Motivo);

    internal sealed record EsitoAnalisi(IReadOnlyList<TrenoAnalizzato> Treni, IReadOnlyList<RigaEsclusa> Escluse);

    /// <summary>
    /// Dal report interventi allo stato software di ogni treno. Funzione pura: stesso file, stesso risultato.
    ///
    /// <para>
    /// <b>Scelta.</b> Per ogni treno (flotta + numero: lo stesso numero esiste in più flotte) vince la versione più recente
    /// della sua famiglia, <b>non</b> la più frequente: una sola riga <c>02.02</c> batte venti righe <c>00.00.0009</c>.
    /// L'ordine nel tempo è quello delle righe: le date del report hanno giorno e mese scambiati e anni sbagliati.
    /// </para>
    ///
    /// <para>
    /// <b>Treni fantasma.</b> Una flotta sbagliata nella tendina fa comparire un treno che non esiste. Non si crea quando:
    /// la flotta non è del cantiere; è un ETR521 senza nemmeno una riga STB REGIONAL (il suo unico software); oppure ha al
    /// massimo <see cref="RigheMassimeFantasma"/> righe e lo stesso numero, in un'altra flotta, ne ha almeno
    /// <see cref="RapportoFantasma"/> volte tante. Un treno nuovo smette da solo di sembrare un fantasma dopo pochi interventi.
    /// </para>
    /// </summary>
    internal static class AnalisiReport
    {
        internal const int RigheMassimeFantasma = 2;
        internal const int RapportoFantasma = 4;

        /// <summary>Quante righe prima e dopo si guardano per capire se una data è plausibile, e di quanti giorni può scostarsi.</summary>
        private const int VicinatoData = 15;
        private const int ScartoDataGiorni = 45;

        private const string FlottaNonDelCantiere = "La flotta non è di IMC Fiorenza";
        private const string TrenoFantasma = "Treno inesistente: flotta sbagliata nel report";

        private sealed record Voce(RigaReport Riga, int Indice, string Flotta, NumeroTreno Treno, CodiceSoftware Codice);

        public static EsitoAnalisi Analizza(ReportInterventi report)
        {
            ArgumentNullException.ThrowIfNull(report);

            var escluse = new List<RigaEsclusa>();
            var voci = new List<Voce>();
            for (int i = 0; i < report.Righe.Count; i++)
            {
                var riga = report.Righe[i];
                if (NumeroTreno.Leggi(riga.Treno) is not { } treno)
                {
                    escluse.Add(Escludi(riga, riga.Treno.Length == 0 ? "Manca il treno" : "Treno non leggibile"));
                    continue;
                }

                voci.Add(new Voce(riga, i, Flotta(riga.Flotta), treno, CatalogoSoftware.Interpreta(riga.Software)));
            }

            var gruppi = voci.GroupBy(v => (v.Flotta, v.Treno.Numero)).ToDictionary(g => g.Key, g => g.ToList());
            var treni = new List<TrenoAnalizzato>();
            foreach (var ((flotta, numero), righe) in gruppi)
            {
                string? fantasma = MotivoFantasma(flotta, numero, righe, gruppi.Where(g => g.Key.Numero == numero && g.Key.Flotta != flotta).Select(g => g.Value.Count));
                if (fantasma is not null)
                {
                    escluse.AddRange(righe.Select(v => Escludi(v.Riga, fantasma)));
                    continue;
                }

                treni.Add(new TrenoAnalizzato(flotta, numero.ToString("D2", CultureInfo.InvariantCulture), Scegli(report, flotta, numero, righe, escluse)));
            }

            return new EsitoAnalisi(
                treni.OrderBy(t => IndiceFlotta(t.Flotta)).ThenBy(t => t.Numero, StringComparer.Ordinal).ToList(),
                escluse.OrderBy(e => e.Riga).ToList());
        }

        private static string? MotivoFantasma(string flotta, int numero, List<Voce> righe, IEnumerable<int> righeInAltreFlotte)
        {
            if (IndiceFlotta(flotta) < 0) return FlottaNonDelCantiere;

            if (flotta == CatalogoSoftware.FlottaEtr521 && righe.All(v => v.Codice.Famiglia != CatalogoSoftware.StbRegional))
                return TrenoFantasma;

            return righe.Count <= RigheMassimeFantasma && righeInAltreFlotte.DefaultIfEmpty().Max() >= RapportoFantasma * righe.Count
                ? TrenoFantasma
                : null;
        }

        /// <summary>La scelta per un treno; le righe che non sono servite finiscono in <paramref name="escluse"/>.</summary>
        private static SceltaSoftware? Scegli(ReportInterventi report, string flotta, int numero, List<Voce> righe, List<RigaEsclusa> escluse)
        {
            string famiglia = CatalogoSoftware.FamigliaDi(flotta);
            var valide = righe.Where(v => v.Codice.Famiglia == famiglia).ToList();
            var altraFamiglia = righe.Where(v => v.Codice.Esito == EsitoCodice.Valido && v.Codice.Famiglia != famiglia).ToList();
            var inesistenti = righe.Where(v => v.Codice.Esito == EsitoCodice.Inesistente).ToList();
            var sconosciuti = righe.Where(v => v.Codice.Esito == EsitoCodice.Sconosciuto).ToList();

            escluse.AddRange(altraFamiglia.Select(v => Escludi(v.Riga, $"{v.Codice.Famiglia} non è montato su {flotta}")));
            escluse.AddRange(inesistenti.Select(v => Escludi(v.Riga, "Codice software inesistente")));
            escluse.AddRange(sconosciuti.Select(v => Escludi(v.Riga, "Codice software sconosciuto")));
            if (valide.Count == 0) return null;

            int Livello(Voce v) => CatalogoSoftware.Livello(famiglia, v.Codice.Versione!);
            int massimo = valide.Max(Livello);
            var scelte = valide.Where(v => Livello(v) == massimo).ToList();
            var riferimento = scelte[^1];
            string versione = riferimento.Codice.Versione!;

            // ---- Descrizione: sempre, per ogni treno.
            var frasi = new List<string>
            {
                $"Scelto {versione} [da «{riferimento.Codice.Originale}», {Occorrenze(scelte.Count)}, ultima alla riga {DescriviRiga(report, riferimento)}]",
            };
            var scartate = valide.Where(v => Livello(v) < massimo).GroupBy(v => v.Codice.Versione!)
                .OrderByDescending(g => CatalogoSoftware.Livello(famiglia, g.Key))
                .Select(g => $"{g.Key} ({Occorrenze(g.Count())})").ToList();
            frasi.Add(scartate.Count == 0 ? "nessun'altra versione nel report" : "scartato " + string.Join(", ", scartate));

            Aggiungi(frasi, "refusi di trascinamento normalizzati", valide.Where(v => v.Codice.Refuso));
            Aggiungi(frasi, "codici inesistenti ignorati", inesistenti);
            Aggiungi(frasi, $"ignorato perché non è montato su {flotta}", altraFamiglia);

            // ---- Motivi per verificare a mano.
            var motivi = new List<string>();
            var dopo = valide.Where(v => v.Indice > riferimento.Indice).ToList();
            if (dopo.Count > 0)
            {
                string versioni = string.Join(", ", dopo.Select(v => v.Codice.Versione!).Distinct());
                motivi.Add($"dopo l'ultima riga {versione} ce {(dopo.Count == 1 ? "n'è 1" : $"ne sono {dopo.Count}")} con {versioni}, fino alla riga {dopo[^1].Riga.Riga}");
            }

            foreach (int cabina in (int[])[1, 2])
            {
                if (scelte.Any(v => v.Treno.Cabina == cabina)) continue;
                var ultima = valide.LastOrDefault(v => v.Treno.Cabina == cabina);
                motivi.Add(ultima is null
                    ? $"nessuna versione nel report per la cabina {cabina}"
                    : $"{versione} mai registrato sulla cabina {cabina}, ferma a {ultima.Codice.Versione} (riga {ultima.Riga.Riga})");
            }

            if (sconosciuti.Count > 0) motivi.Add("codice software sconosciuto: " + Elenca(sconosciuti));
            if (report.TreniElencati.Count > 0 && !report.TreniElencati.Contains(numero)) motivi.Add($"il treno {numero:D2} non è nell'elenco del foglio «Treni»");

            return new SceltaSoftware(
                famiglia, versione, riferimento.Codice.Originale, riferimento.Riga.Riga, riferimento.Riga.Data,
                string.Join("; ", frasi) + ".",
                motivi.Count == 0 ? null : Maiuscola(string.Join("; ", motivi)) + ".",
                valide[^1].Codice.Versione!);
        }

        /// <summary>Es. <c>4417 del 05/05/2026</c>, con l'avviso se la data non torna con quelle delle righe vicine.</summary>
        private static string DescriviRiga(ReportInterventi report, Voce voce)
        {
            string riga = voce.Riga.Riga.ToString(CultureInfo.InvariantCulture);
            if (voce.Riga.Data is not DateOnly data) return riga + ", senza data";

            string conData = $"{riga} del {data.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)}";
            int da = Math.Max(0, voce.Indice - VicinatoData), a = Math.Min(report.Righe.Count - 1, voce.Indice + VicinatoData);
            var vicine = Enumerable.Range(da, a - da + 1).Select(i => report.Righe[i].Data?.DayNumber).OfType<int>().Order().ToList();
            return Math.Abs(data.DayNumber - vicine[vicine.Count / 2]) > ScartoDataGiorni
                ? conData + " (data dubbia: non torna con le righe vicine)"
                : conData;
        }

        private static void Aggiungi(List<string> frasi, string titolo, IEnumerable<Voce> voci)
        {
            var elenco = voci.ToList();
            if (elenco.Count > 0) frasi.Add($"{titolo}: {Elenca(elenco)}");
        }

        /// <summary>Es. <c>«ELO 00.00.0010» (riga 3882), «STB 08.00.0013» (righe 1823, 1824)</c>.</summary>
        private static string Elenca(IEnumerable<Voce> voci) => string.Join(", ", voci
            .GroupBy(v => v.Codice.Originale)
            .Select(g => $"«{g.Key}» ({(g.Count() == 1 ? "riga" : "righe")} {string.Join(", ", g.Select(v => v.Riga.Riga))})"));

        private static string Occorrenze(int quante) => quante == 1 ? "1 occorrenza" : $"{quante} occorrenze";

        private static string Maiuscola(string testo) => char.ToUpper(testo[0], CultureInfo.InvariantCulture) + testo[1..];

        private static RigaEsclusa Escludi(RigaReport riga, string motivo) => new(riga.Riga, riga.Flotta, riga.Treno, riga.Software, motivo);

        /// <summary><c>ETR521 - S1</c> ed <c>etr521-s1</c> sono la stessa flotta.</summary>
        private static string Flotta(string testo) => testo.Replace(" ", string.Empty, StringComparison.Ordinal).ToUpperInvariant();

        private static int IndiceFlotta(string flotta)
        {
            for (int i = 0; i < CatalogoSoftware.Flotte.Count; i++)
            {
                if (CatalogoSoftware.Flotte[i] == flotta) return i;
            }

            return -1;
        }
    }
}
