using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;
using PersonalAutomationTool.Shell.Siti;
using PersonalAutomationTool.Sites.ImcFiorenza.Componenti;
using PersonalAutomationTool.Sites.ImcFiorenza.Documenti;
using PersonalAutomationTool.Sites.ImcFiorenza.Interventi;
using PersonalAutomationTool.Sites.ImcFiorenza.Posta;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Consegne
{
    /// <summary>Un turno di un giorno preciso, es. il 2° Turno cominciato il 22/12.</summary>
    public sealed record TurnoLavorato(TurnoSito Turno, DateTime Inizio, DateTime Fine)
    {
        /// <summary>Chi arriva prima o si ferma un po' di più è ancora del suo turno.</summary>
        private static readonly TimeSpan Tolleranza = TimeSpan.FromHours(2);

        public string Nome => $"{Turno.Nome} del {Inizio.ToString("dd/MM", CultureInfo.InvariantCulture)}";

        /// <summary>Gli ultimi turni cominciati, da quello in corso o appena finito.</summary>
        public static IReadOnlyList<TurnoLavorato> Ultimi(IReadOnlyList<TurnoSito> turni, DateTime adesso, int quanti) =>
        [
            .. Enumerable.Range(0, quanti + 1).SelectMany(giorni => turni.Select(t => Di(t, adesso.Date.AddDays(-giorni)))).Where(t => t.Inizio <= adesso)
                .OrderByDescending(t => t.Inizio).Take(quanti),
        ];

        private static TurnoLavorato Di(TurnoSito turno, DateTime giorno) =>
            new(turno, giorno + turno.Inizio.ToTimeSpan(), giorno.AddDays(turno.Fine > turno.Inizio ? 0 : 1) + turno.Fine.ToTimeSpan());

        /// <summary>
        /// L'intervento è di questo turno. Dopo la mezzanotte c'è chi segna il giorno in cui il turno è cominciato e chi quello nuovo: vanno bene
        /// tutti e due. Senza l'ora di inizio decide il giorno.
        /// </summary>
        public bool Comprende(Intervento intervento)
        {
            ArgumentNullException.ThrowIfNull(intervento);
            if (intervento.Giorno.Date < Inizio.Date || intervento.Giorno.Date > Fine.Date) return false;
            if (DataOra.Ora(intervento.OraInizio) is not { } ora) return true;
            return new[] { Inizio.Date, Fine.Date }.Any(giorno => giorno + ora >= Inizio - Tolleranza && giorno + ora <= Fine + Tolleranza);
        }
    }

    /// <summary>L'ultima mail di passaggio consegne, ricevuta o inviata: quella nuova parte da lì.</summary>
    public sealed record PassaggioPrecedente(DateTime Quando, DestinatariMail Destinatari, string Html);

    /// <summary>
    /// La mail «Passaggio Consegne IMC Fiorenza» come la scrive il cantiere: in cima le novità del turno, sotto l'elenco di ciò che è in sospeso,
    /// ripreso ogni volta dalla mail di prima. Funzioni pure.
    /// </summary>
    public static partial class PassaggioConsegne
    {
        public const string Oggetto = "Passaggio Consegne IMC Fiorenza";

        /// <summary>Un intervento in una riga: «ETR522-017 Cab1 = Eseguita ADR SCMT. Resta da fare: mail.»</summary>
        public static string Riga(Intervento intervento)
        {
            ArgumentNullException.ThrowIfNull(intervento);
            string dove = intervento.Impianto == Impianti.Fiorenza ? string.Empty : $" ({intervento.Impianto.Replace("IMC ", string.Empty, StringComparison.Ordinal)})";
            string fatto = intervento.Descrizione.Trim() is { Length: > 0 } descrizione ? descrizione : intervento.Avaria.Trim() is { Length: > 0 } avaria ? avaria : "intervento cominciato";
            string riga = $"{intervento.Titolo}{dove} = {TestoIncollato.ACapo(fatto, " ")}";
            if (!riga.EndsWith('.')) riga += ".";
            string[] resta = [.. Resta(intervento)];
            return resta.Length == 0 ? riga : $"{riga} Resta da fare: {string.Join(", ", resta)}.";
        }

        private static IEnumerable<string> Resta(Intervento i)
        {
            if (!i.ReportScritto) yield return "Report Interventi";
            if (!i.Concluso) yield return "mail DDC e Report";
            if (i is { Scaricati: true, InRete: null }) yield return "LOG e DUMP in rete"; // senza file scaricati non erano richiesti
        }

        /// <summary>La bozza: le novità, poi il passaggio di prima senza la firma di chi l'ha mandato. La firma nuova la mette Outlook, in fondo.</summary>
        /// <param name="precedente">Null se in Outlook non ce n'è nessuno.</param>
        public static BozzaMail Componi(string novita, PassaggioPrecedente? precedente)
        {
            string sopra = string.Concat(TestoIncollato.ACapo(novita ?? string.Empty).Trim().Split('\n')
                .Select(r => r.Trim().Length == 0 ? "<p class=MsoNormal>&nbsp;</p>" : $"<p class=MsoNormal><b>{WebUtility.HtmlEncode(r.Trim())}</b></p>")) + "<p class=MsoNormal>&nbsp;</p>";
            return precedente is null
                ? new BozzaMail(Oggetto, DestinatariMail.Nessuno, $"{sopra}<p class=MsoNormal><b><u>Attività in sospeso:</u></b></p><p class=MsoNormal>&nbsp;</p>", string.Empty, [])
                : new BozzaMail(Oggetto, precedente.Destinatari, sopra + SenzaFirma(Corpo(precedente.Html)), string.Empty, []) { Stili = string.Concat(Stili().Matches(precedente.Html).Select(m => m.Value)) };
        }

        private static string Corpo(string html) => CorpoHtml().Match(html) is { Success: true } corpo ? corpo.Groups["dentro"].Value : html;

        /// <summary>
        /// Il testo fino alla firma: il nome e la mansione, poco sopra alla riga con telefono ed e-mail. Se non la si riconosce resta tutto: meglio una firma
        /// di troppo, che si vede e si toglie, che una riga in meno. In una risposta il messaggio citato sotto alla firma resta.
        /// </summary>
        internal static string SenzaFirma(string corpo)
        {
            // Dopo l'ultima tabella: più su, un numero di telefono è di un'attività in sospeso.
            int da = Math.Max(0, corpo.LastIndexOf("</table>", StringComparison.OrdinalIgnoreCase));
            var paragrafi = Paragrafi().Matches(corpo, da).Select(p => (p.Index, Fine: p.Index + p.Length, Testo: Testo(p.Value))).ToList();
            var firme = Enumerable.Range(0, paragrafi.Count).Select(n => (Recapiti: n, Firma: Firma(corpo, paragrafi, n))).Where(f => f.Firma.Inizio >= 0).ToList();
            if (firme.Count == 0) return SenzaLoghi(corpo);
            int citato = paragrafi.FindIndex(firme[0].Recapiti + 1, p => Citazione().IsMatch(p.Testo));
            var (recapiti, (nome, certa)) = firme.Last(f => citato < 0 || f.Recapiti < citato); // l'ultima: sopra può esserci quella di un messaggio citato
            int inizio = paragrafi[nome].Index, fine = !certa ? paragrafi[recapiti].Fine : citato < 0 ? corpo.Length : paragrafi[citato].Index;
            string firma = corpo[inizio..fine];
            if (Testo(firma).Contains('=') || Elenco().IsMatch(firma)) return SenzaLoghi(corpo); // sotto ci sono altre righe di consegna: non era una firma
            string resta = corpo[..inizio], coda = corpo[fine..];
            int aperti = Div().Count(resta + coda) - FineDiv().Count(resta + coda);
            string apri = string.Concat(Enumerable.Repeat("<div>", Math.Max(0, -aperti))), chiudi = string.Concat(Enumerable.Repeat("</div>", Math.Max(0, aperti)));
            return SenzaLoghi(resta + apri + coda + chiudi);
        }

        /// <summary>
        /// La firma con i recapiti nel paragrafo <paramref name="n"/>: da quale paragrafo comincia, -1 se non è una firma. Comincia dal nome, che sta anche nell'indirizzo
        /// (mario.verdi@…), e allora è certa: ciò che ha sotto (ditta, logo) è suo. Se l'indirizzo non lo dice (una casella di reparto), è il nome attaccato ai recapiti,
        /// e si toglie solo fin lì. Una riga di consegna o di un elenco non è mai di una firma, né lo è «Chiamare la ditta, tel. …, e-mail …».
        /// </summary>
        private static (int Inizio, bool Certa) Firma(string corpo, List<(int Index, int Fine, string Testo)> paragrafi, int n)
        {
            const int Sopra = 5; // comprese le righe vuote
            string testo = paragrafi[n].Testo;
            if (Recapiti().Match(testo) is not { Success: true } telefono) return (-1, false);
            var sopra = Enumerable.Range(1, Math.Min(n, Sopra)).Select(quante => n - quante)
                .TakeWhile(r => paragrafi[r].Testo is { Length: <= 60 } riga && !riga.EndsWith(':') && !riga.Contains('=') && !Elenco().IsMatch(corpo[paragrafi[r].Index..paragrafi[r + 1].Index])).ToList();

            string davanti = testo[..telefono.Index], indirizzo = Indirizzo().Match(testo).Groups["nome"].Value;
            int inizio = ConIlNome(davanti, indirizzo) ? n : sopra.FirstOrDefault(r => ConIlNome(paragrafi[r].Testo, indirizzo), -1);
            bool certa = inizio >= 0;
            if (!certa && !Lettere(davanti).Any(p => p.Length > 2)) inizio = sopra.TakeWhile(r => paragrafi[r].Testo.Length > 0).FirstOrDefault(r => NomeECognome().IsMatch(SenzaSaluto(paragrafi[r].Testo)), -1);

            // Il saluto è della firma: lasciato lì, se ne aggiungerebbe uno a ogni turno.
            int saluto = inizio <= 0 ? -1 : paragrafi.FindLastIndex(inizio - 1, inizio, p => p.Testo.Length > 0);
            return (saluto >= 0 && SenzaSaluto(paragrafi[saluto].Testo).Length == 0 ? saluto : inizio, certa);
        }

        /// <summary>La riga comincia con nome e cognome di chi ha quell'indirizzo: «Verdi Mario» per mario.verdi@ e mverdi@, «D'Amico Nicolò» per nicolo.damico@.</summary>
        private static bool ConIlNome(string riga, string indirizzo)
        {
            string resta = string.Concat(Lettere(indirizzo));
            string[] prime = [.. Lettere(SenzaSaluto(riga)).Take(2).OrderByDescending(p => resta.Contains(p, StringComparison.Ordinal)).ThenByDescending(p => p.Length)];
            if (prime.Length < 2 || prime[0].Length < 3) return false; // «E di notte…»: sillabe che stanno in tanti nomi
            foreach (string parola in prime)
            {
                if (resta.IndexOf(parola, StringComparison.Ordinal) is >= 0 and var dove) resta = resta.Remove(dove, parola.Length);
                else if (resta == parola[..1]) resta = string.Empty; // solo l'iniziale
                else return false;
            }
            return true;
        }

        private static string SenzaSaluto(string riga) => Saluto().Replace(riga, string.Empty);

        private static IEnumerable<string> Lettere(string testo) => Parola().Matches(VoceComponente.Normalizza(testo)).Select(p => p.Value);

        /// <summary>Le immagini dentro la mail di prima non ci sono più in quella nuova: al loro posto si vedrebbe un riquadro rotto.</summary>
        private static string SenzaLoghi(string html) => Loghi().Replace(html, string.Empty);

        private static string Testo(string html) => string.Join(' ', WebUtility.HtmlDecode(Etichette().Replace(html, " ")).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

        [GeneratedRegex(@"<style\b.*?</style>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
        private static partial Regex Stili();

        [GeneratedRegex(@"<body\b[^>]*>(?<dentro>.*?)(</body>|\z)", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
        private static partial Regex CorpoHtml();

        [GeneratedRegex(@"<p\b.*?</p>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
        private static partial Regex Paragrafi();

        [GeneratedRegex(@"\b(mob|cell|tel)\b.*\d.*e-?mail", RegexOptions.IgnoreCase)]
        private static partial Regex Recapiti();

        [GeneratedRegex(@"(?<nome>[\w.\-'’]+)@")]
        private static partial Regex Indirizzo();

        [GeneratedRegex(@"\p{L}+")]
        private static partial Regex Parola();

        /// <summary>Da due a quattro parole, tutte con la maiuscola: «Verdi Mario», non «Ritirare le chiavi».</summary>
        [GeneratedRegex(@"^\p{Lu}[\p{L}'’]*(?: \p{Lu}[\p{L}'’]*){1,3}$")]
        private static partial Regex NomeECognome();

        /// <summary>Ciò che si scrive prima del nome: «Cordiali saluti,», «Ing.».</summary>
        [GeneratedRegex(@"^(?:(?:\p{L}+ ){0,2}saluti\b\W*|\p{L}{2,}\.\s*)+", RegexOptions.IgnoreCase)]
        private static partial Regex Saluto();

        /// <summary>Una voce di un elenco, puntato o numerato, nei due modi in cui la scrive Outlook.</summary>
        [GeneratedRegex(@"</li>|\bMso-?List", RegexOptions.IgnoreCase)]
        private static partial Regex Elenco();

        [GeneratedRegex(@"^(Da|From):\s")]
        private static partial Regex Citazione();

        [GeneratedRegex(@"<img\b[^>]*\bcid:[^>]*>", RegexOptions.IgnoreCase)]
        private static partial Regex Loghi();

        [GeneratedRegex(@"<!--.*?-->|<[^>]+>", RegexOptions.Singleline)]
        private static partial Regex Etichette();

        [GeneratedRegex(@"<div\b", RegexOptions.IgnoreCase)]
        private static partial Regex Div();

        [GeneratedRegex(@"</div>", RegexOptions.IgnoreCase)]
        private static partial Regex FineDiv();
    }
}
