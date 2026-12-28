using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Interventi
{
    /// <summary>
    /// Ciò che dice il nome di un ordine di lavoro del cliente, es. <c>OdL N°=100001234567 ETR 522 (521-S1)-812 CAB2.pdf</c>. Il PDF è una
    /// scansione senza testo: il nome è l'unica cosa che si può leggere. Quello giusto lo scrive <see cref="NomiFiorenza.Ordine"/>.
    ///
    /// <para>Nel numero del treno la prima cifra 8 indica la cabina 2: «812» è il treno 12, cabina 2.</para>
    /// </summary>
    /// <param name="Avviso">Vuoto se il nome non lo dice; «100001234567 - 100007654321» se una scansione sola vale per due.</param>
    /// <param name="Tipo">Il tipo com'è nel database di Fiorenza.</param>
    /// <param name="Treno">Il numero, senza zeri davanti.</param>
    /// <param name="Cabine">«1», «2» o tutte e due.</param>
    /// <param name="CabinaScritta">Il nome la dice; altrimenti è la 1 solo perché davanti al treno non c'è l'8.</param>
    public sealed partial record OrdineDiLavoro(string Avviso, string Tipo, string Treno, IReadOnlyList<string> Cabine, bool CabinaScritta)
    {
        /// <summary>Null se il nome non è quello di un ordine di lavoro.</summary>
        public static OrdineDiLavoro? Leggi(string file)
        {
            string nome = Path.GetFileNameWithoutExtension(file);
            var trovato = Nome().Match(nome);
            if (!trovato.Success) return null;

            string flotta = trovato.Groups["flotta"].Value;
            string tipo = flotta == "522" || (flotta == "521" && trovato.Groups["variante"].Value.Contains("S1", StringComparison.OrdinalIgnoreCase))
                ? "ETR521-S1" : $"ETR{flotta}";

            int numero = int.Parse(trovato.Groups["treno"].Value, CultureInfo.InvariantCulture);
            string[] cabine = CabineNelNome(trovato.Groups["resto"].Value);
            bool scritta = cabine.Length > 0 || numero >= 800;
            if (cabine.Length == 0) cabine = [numero >= 800 ? "2" : "1"];
            if (numero >= 800) numero -= 800;
            return numero == 0 ? null : new OrdineDiLavoro(Unisci(Cifre().Matches(trovato.Groups["avvisi"].Value).Select(m => m.Value)), tipo, numero.ToString(CultureInfo.InvariantCulture), cabine, scritta);
        }

        /// <summary>Di quali lavori è. Se il nome non dice la cabina e di quel treno ce n'è una sola, è quella.</summary>
        public IReadOnlyList<LavoroCabina> Suoi(string tipo, IEnumerable<LavoroCabina> lavori)
        {
            LavoroCabina[] delTreno = [.. lavori.Where(l => Tipo == tipo && l.Treno == Treno)];
            return !CabinaScritta && delTreno.Length == 1 ? delTreno : [.. delTreno.Where(l => Cabine.Contains(l.Cabina))];
        }

        /// <summary>Il nome che deve avere nella mail di quei lavori.</summary>
        public string NomeGiusto(IReadOnlyList<LavoroCabina> suoi) => NomiFiorenza.Ordine(Tipo, Treno, CabinaScritta ? Cabine : suoi.Select(l => l.Cabina), Avviso, suoi.Select(l => l.Ticket).FirstOrDefault() ?? string.Empty);

        // ------------------------------------------------------------------ nomi che non dicono tutto

        /// <summary>I numeri d'avviso in un testo. Sono sempre di 12 cifre e cominciano per 1000: una data o il contatore di uno scanner no.</summary>
        public static IReadOnlyList<string> Avvisi(string testo) => [.. Numeri().Matches(testo).Select(m => m.Value).Distinct()];

        /// <summary>Più avvisi in un testo solo, com'è scritto nelle mail; vuoto se nessuno.</summary>
        public static string Unisci(IEnumerable<string> avvisi) => string.Join(" - ", avvisi.Where(a => a.Length > 0).Distinct());

        internal static string[] CabineNelNome(string nome) => [.. Cabina().Matches(nome).Select(m => m.Groups[1].Value).Distinct().Order(StringComparer.Ordinal)];

        /// <summary>Il nome dice che è un ordine di lavoro e nient'altro, anche se non quale: «OdL cab1 firmato.pdf», «100001234567.pdf».</summary>
        internal static bool SoloOrdine(string file)
        {
            string nome = Path.GetFileNameWithoutExtension(file);
            return (Sigla().IsMatch(nome) || Avvisi(nome).Count > 0) && Parole().Matches(nome).All(p => p.Length == 1 || DaScanner().IsMatch(p.Value) || DaOrdine().IsMatch(p.Value));
        }

        /// <summary>Il nome è di quelli che danno scanner e telefoni («Scan_0012.pdf», «20261224101500.pdf»): non dice che cos'è.</summary>
        internal static bool SenzaSignificato(string file) =>
            Parole().Matches(Path.GetFileNameWithoutExtension(file)).All(p => p.Length == 1 || DaScanner().IsMatch(p.Value));

        /// <summary>Potrebbe essere la scansione di un ordine di lavoro: un PDF che lo dice, o che non dice che cos'è.</summary>
        internal static bool PuoEssere(string file) => EPdf(file) && !SembraDocumento(file) && (Sigla().IsMatch(Path.GetFileNameWithoutExtension(file)) || SoloOrdine(file) || SenzaSignificato(file));

        internal static bool EPdf(string file) => string.Equals(Path.GetExtension(file), ".pdf", StringComparison.OrdinalIgnoreCase);

        /// <summary>Il nome comincia come uno dei documenti che fa il programma: «DDC ETR522-017 … (1).pdf».</summary>
        internal static bool SembraDocumento(string file) => Documento().IsMatch(Path.GetFileName(file));

        [GeneratedRegex(@"^[\s\d._-]*(?:n\d\s*)?OdL\b(?<avvisi>.*?)ETR\s*(?<flotta>\d{3})(?<variante>.*?)-\s*(?<treno>\d{2,3})(?!\d)(?<resto>.*)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
        private static partial Regex Nome();

        /// <summary>Un avviso ha 12 cifre, ma a mano se ne scrivono anche 11 o 13: si legge com'è, e si avvisa.</summary>
        [GeneratedRegex(@"(?<!\d)\d{9,14}(?!\d)", RegexOptions.CultureInvariant)]
        private static partial Regex Cifre();

        [GeneratedRegex(@"CAB\D{0,2}([12])(?!\d)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
        private static partial Regex Cabina();

        [GeneratedRegex(@"(?<!\d)1000\d{8}(?!\d)", RegexOptions.CultureInvariant)]
        private static partial Regex Numeri();

        [GeneratedRegex(@"(?<![a-z])(odl|ordin[ei] di lavoro)(?![a-z])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
        private static partial Regex Sigla();

        [GeneratedRegex(@"^\s*(Report|DDC|NC)\s+ETR\s*\d", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
        private static partial Regex Documento();

        [GeneratedRegex(@"\p{L}+", RegexOptions.CultureInvariant)]
        private static partial Regex Parole();

        /// <summary>Le parole di scanner, telefoni e app, quelle di servizio e i mesi.</summary>
        [GeneratedRegex(@"^(\w*scan\w*|adobe|office|microsoft|lens|docs?|document[oi]?|img|image|immagin[ei]|foto|photo|pdf|file|page|pagin[ae]|nuov[oa]|new|copia|copy|to|di|del|wa|whatsapp|at|am|pm" +
            "|skm|skmbt|km|kmbt|epson|canon|hp|xerox|ricoh|brother|brw|sharp|mx" +
            "|gen|gennaio|jan|january|feb|febbraio|february|mar|marzo|march|apr|aprile|april|mag|maggio|may|giu|giugno|june?|lug|luglio|july?|ago|agosto|aug|august" +
            "|set|sett|settembre|sept?|september|ott|ottobre|oct|october|nov|novembre|november|dic|dicembre|dec|december)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
        private static partial Regex DaScanner();

        /// <summary>Le altre parole che si trovano nel nome di un ordine di lavoro.</summary>
        [GeneratedRegex("^(odl|ordin[ei]|lavoro|avviso|etr|cab|cabina|treno|ala|rv|fnm|firmat[oa])$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
        private static partial Regex DaOrdine();
    }
}
