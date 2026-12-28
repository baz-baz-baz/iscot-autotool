using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using PersonalAutomationTool.Sites.ImcFiorenza.Posta;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Interventi
{
    /// <summary>Da dove viene il file che ha il nome di un documento dell'intervento.</summary>
    internal enum Origine
    {
        /// <summary>Non c'è.</summary>
        Assente,

        /// <summary>Com'è uscito dal programma, per questo intervento.</summary>
        Programma,

        /// <summary>Uscito dal programma e poi cambiato, di solito per firmarlo; o messo a mano con il nome giusto, come una scansione firmata.</summary>
        Firmato,

        /// <summary>Di un altro intervento: non si allega e non si tocca.</summary>
        DiUnAltro,

        /// <summary>Un programma lo tiene tutto per sé, e che cosa sia non si può sapere.</summary>
        InUso,
    }

    /// <summary>Che cosa c'entra l'intervento di cui è un file con quello che lo guarda.</summary>
    internal enum Parentela
    {
        /// <summary>Niente: è un altro lavoro.</summary>
        Nessuna,

        /// <summary>Lo stesso lavoro, rifatto dopo: vale quello.</summary>
        RifattoDopo,

        /// <summary>Lo stesso lavoro, cominciato prima e ancora nell'elenco.</summary>
        CominciatoPrima,

        /// <summary>Lo stesso lavoro con una cabina che questo non ha, e le sue mail sono già state preparate.</summary>
        GiaSpedito,

        /// <summary>Lo stesso lavoro, ma quell'intervento ha cambiato giorno, impianto o tecnico: i suoi documenti hanno un altro nome, e questo è rimasto indietro.</summary>
        Avanzo,
    }

    /// <summary>
    /// Di chi è un file con il nome di un documento. Il nome dice treno, cabina, giorno e tecnico ma non il ticket: due lavori dello stesso giorno sulla stessa
    /// cabina hanno documenti con lo stesso nome, e nella mail dell'uno non devono finire quelli dell'altro. Lo si decide solo qui.
    /// </summary>
    /// <param name="Relativo">Dov'è, dentro «work».</param>
    /// <param name="Fatto">La versione che è, com'è uscita dal programma per questo intervento: quella di adesso o una di prima. Null se non è uscita da qui.</param>
    /// <param name="Altro">Di chi è, se è di un altro intervento.</param>
    /// <param name="Certo">Se è di un altro: è proprio com'è uscito per lui, o come l'ha firmato. Altrimenti è il suo firmato, o una scansione messa al suo posto.</param>
    internal sealed record FileDocumento(string Relativo, Origine Origine, DocumentoFatto? Fatto = null, Intervento? Altro = null, bool Certo = false)
    {
        private string Nome => $"«{Path.GetFileName(Relativo)}»";

        public Parentela Parentela { get; private init; }

        /// <summary>Nessun intervento l'ha mai avuto: qualcuno l'ha messo nella cartella con il nome giusto.</summary>
        public bool Sconosciuto { get; private init; }

        /// <summary>L'impronta del contenuto; null se il file non c'è, o se non si è potuto leggere.</summary>
        public string? Contenuto { get; private init; }

        /// <summary>Se è di questo intervento: la versione annotata che è, anche messa a mano. Null se nessuno l'ha mai avuto.</summary>
        public DocumentoFatto? Versione { get; private init; }

        /// <summary>È di questo intervento, ma non è certo: quel contenuto si era già visto fra i documenti di un altro, o quel nome adesso è di un altro. Va detto.</summary>
        public Intervento? GiaDi { get; private init; }

        /// <summary>L'intervento che ha quel nome adesso, se questa non è la versione che ha annotato: gli va annotata (<see cref="ArchivioInterventi.Visto"/>).</summary>
        public Intervento? DaRicordare { get; private init; }

        /// <summary>Un intervento che ha, o ha avuto, un file con quel nome.</summary>
        private readonly record struct Scritto(Intervento Di, DocumentoFatto Fatto, bool Suo, bool Dopo);

        /// <summary>Com'è uscito dal programma, e la firma non c'è: la deve ancora mettere il tecnico.</summary>
        public bool SenzaFirma => Origine == Origine.Programma && Fatto is { Firmato: false };

        /// <summary>
        /// Che file è. Tocca il disco: fuori dal thread UI.
        /// </summary>
        /// <param name="archivio">Gli interventi dal più recente, anche quelli tolti dall'elenco (<see cref="ArchivioInterventi.ConTolti"/>): i loro file sono ancora in «work».</param>
        public static FileDocumento Guarda(Intervento i, string relativo, string work, IReadOnlyList<Intervento> archivio)
        {
            string percorso = Path.Combine(work, relativo);
            if (!File.Exists(percorso)) return new(relativo, Origine.Assente);

            var scritti = new List<Scritto>();
            if (Annotato(i, relativo) is { } mio) scritti.Add(new(i, mio, Suo: true, Dopo: false));
            bool dopo = archivio.Any(a => a.Id == i.Id);
            foreach (var a in archivio)
            {
                if (a.Id == i.Id) dopo = false;
                else if (Annotato(a, relativo) is { } fatto) scritti.Add(new(a, fatto, Comprende(i, a, dopo), dopo));
            }
            if (Impronta(percorso) is not { } impronta) return new(relativo, File.Exists(percorso) ? Origine.InUso : Origine.Assente);
            FileDocumento Suo(DocumentoFatto versione) => new(relativo, !versione.AMano && impronta == versione.Impronta ? Origine.Programma : Origine.Firmato, versione.AMano ? null : versione) { Contenuto = impronta, Versione = versione };
            FileDocumento Altrui(Scritto s, bool certo) => new(relativo, Origine.DiUnAltro, Altro: s.Di, Certo: certo) { Contenuto = impronta, Parentela = Fra(i, s.Di, s.Dopo, relativo) };

            Intervento? Tornata(Scritto s, DocumentoFatto versione) => !s.Fatto.Passato && !ReferenceEquals(versione, s.Fatto) ? s.Di : null;

            // Il suo di prima, a cui il tecnico ha dato il nome di adesso: dentro dice ancora il giorno, l'impianto o il tecnico di allora.
            var rinominato = i.Generati.Where(g => !string.Equals(g.Key, relativo, StringComparison.OrdinalIgnoreCase)).SelectMany(g => g.Value.Versioni).FirstOrDefault(v => !v.AMano && (v.E(impronta) || v.Vista == impronta));
            if (scritti.Count == 0) return rinominato is not null ? Suo(rinominato) : new(relativo, Origine.Firmato) { Sconosciuto = true, Contenuto = impronta };

            // È proprio quello di qualcuno, com'è adesso o in una versione di prima. Se è uguale per due, di chi ha il nome adesso. Una scansione messa a mano che un altro aveva
            // preso e non ha spedito non è certo la sua: se il nome adesso è di questo, può essere stata di questo fin dall'inizio.
            var uguali = scritti.SelectMany(s => s.Fatto.Versioni.Where(v => v.E(impronta) && (s.Suo || !s.Fatto.Passato || !v.AMano || s.Di.Concluso)).Take(1).Select(v => (Di: s, Versione: v)))
                .OrderBy(u => u.Di.Fatto.Passato).ThenBy(u => !ReferenceEquals(u.Versione, u.Di.Fatto)).ThenByDescending(u => u.Di.Suo).ToList();
            if (uguali.Count > 0)
            {
                var (di, versione) = uguali[0];
                return (di.Suo ? Suo(versione) : Altrui(di, certo: !versione.AMano || di.Di.Concluso)) with { DaRicordare = Tornata(di, versione) };
            }

            // Si era già visto al posto del suo. Se lo stesso contenuto è passato anche da un altro, o il nome adesso è di un altro, non è certo.
            bool Visto(Scritto s) => s.Fatto.Versioni.Any(v => v.E(impronta) || v.Vista == impronta);
            foreach (var s in scritti.Where(s => s.Suo))
                if (s.Fatto.Versioni.FirstOrDefault(v => v.Vista == impronta) is { } vista)
                    return Suo(vista) with { GiaDi = scritti.FirstOrDefault(a => !a.Suo && (!a.Fatto.Passato || Visto(a))).Di, DaRicordare = Tornata(s, vista) };
            if (rinominato is not null) return Suo(rinominato);

            // Altrimenti qualcuno ci ha lavorato. Ognuno scrivendo toglie il file agli altri: è di chi ce l'ha adesso. Negli archivi di prima può essere rimasto a due, e di chi
            // sia non si può sapere: non lo prende nessuno.
            var giaDi = scritti.FirstOrDefault(s => !s.Suo && Visto(s)).Di;
            var adesso = scritti.Where(s => !s.Fatto.Passato).ToList();
            var daRicordare = giaDi is null && adesso.Count == 1 ? adesso[0].Di : null;
            if (adesso.Count == 0) adesso = scritti;
            return adesso.FindIndex(s => !s.Suo) is >= 0 and var m ? Altrui(adesso[m], certo: false) with { DaRicordare = daRicordare } : Suo(adesso[0].Fatto) with { GiaDi = giaDi, DaRicordare = daRicordare };
        }

        /// <summary>Tutti i file di un documento: due cabine dello stesso treno ne hanno due.</summary>
        public static IReadOnlyList<FileDocumento> Guarda(Intervento i, DocumentoPrevisto documento, string work, IReadOnlyList<Intervento> archivio) =>
            [.. documento.File.Select(f => Guarda(i, f, work, archivio))];

        /// <summary>Perché non va riscritto senza chiedere, in una frase; null se si può, o se non c'è.</summary>
        public string? Intoccabile() => Origine switch
        {
            Origine.Firmato when Fatto is null => $"{Nome} era già nella cartella: può essere la copia firmata.",
            Origine.Firmato => $"{Nome} è stato modificato dopo averlo generato: di solito è la firma.",
            Origine.InUso => $"{Nome} è in uso in un altro programma, e non si può controllare se è firmato.",
            Origine.DiUnAltro when Parentela == Parentela.Avanzo => $"{Nome} è di un altro intervento per lo stesso lavoro, {Chi(Altro!)}, che adesso ha documenti con un altro nome.",
            Origine.DiUnAltro => $"{Nome} è già il documento di un altro intervento{(Parentela == Parentela.Nessuna ? string.Empty : " per lo stesso lavoro")}, {Chi(Altro!)}.",
            _ => null,
        };

        /// <summary>Che cosa può fare il tecnico quando il file ferma il documento: è di un altro, o non si può leggere. Una frase, da mettere dopo <see cref="Intoccabile"/>.</summary>
        public string Rimedio() => Origine == Origine.InUso ? "Chiudilo e riprova." : "Non è stato toccato: " + Parentela switch
        {
            Parentela.RifattoDopo => "prepara la mail da lì, o togli dall'elenco l'intervento che non serve più e riprova.",
            Parentela.CominciatoPrima => "se hai rifatto qui quel lavoro, togli l'altro intervento dall'elenco e riprova, così i documenti passano a questo.",
            Parentela.GiaSpedito => "la sua mail è già stata preparata. Se questo intervento non serve più, toglilo dall'elenco; se va rifatto, sposta il file in un'altra cartella e riprova.",
            _ => "spostalo in un'altra cartella, o eliminalo se non serve più, e riprova." + (Certo ? string.Empty : " Se invece è già la copia firmata di questo lavoro, spostala, compila, e poi rimettila con lo stesso nome."),
        };

        /// <summary>«ETR522-017 Cab1 (SR1250031)».</summary>
        internal static string Chi(Intervento i) => $"{i.Titolo} ({string.Join(" e ", i.Lavori.Select(l => $"SR{l.Ticket}").Distinct())}){(i.Tolto ? ", tolto dall'elenco" : string.Empty)}";

        internal static DocumentoFatto? Annotato(Intervento i, string relativo) => i.Generati.FirstOrDefault(g => string.Equals(g.Key, relativo, StringComparison.OrdinalIgnoreCase)).Value;

        /// <summary>
        /// I documenti di quello sono anche di questo: è lo stesso lavoro cominciato prima e poi rifatto più grande, o tolto dall'elenco. Non il contrario: rifatto
        /// con due cabine, quello che ne ha una non deve riscrivere ciò che è già partito, nemmeno se intanto l'altro è stato tolto. Due interventi nell'elenco con le
        /// stesse cabine sono due giorni dello stesso ticket: ognuno ha i suoi.
        /// </summary>
        /// <param name="dopo">Quello è più recente.</param>
        private static bool Comprende(Intervento questo, Intervento quello, bool dopo)
        {
            if (!StessoLavoro(questo, quello)) return false;
            bool tutte = quello.Lavori.All(l => questo.Lavori.Any(m => (m.Treno, m.Cabina) == (l.Treno, l.Cabina)));
            return quello.Tolto ? tutte || !quello.Concluso : tutte && !dopo && quello.Lavori.Count < questo.Lavori.Count;
        }

        private static Parentela Fra(Intervento questo, Intervento quello, bool dopo, string relativo) =>
            !StessoLavoro(questo, quello) ? Parentela.Nessuna
            : !quello.Tolto && !NomiFiorenza.FileDeiDocumenti(quello).Contains(relativo, StringComparer.OrdinalIgnoreCase) ? Parentela.Avanzo
            : dopo ? Parentela.RifattoDopo
            : quello.Tolto || (quello.Concluso && !Comprende(questo, quello with { Tolto = true }, dopo)) ? Parentela.GiaSpedito : Parentela.CominciatoPrima;

        /// <summary>Le cabine che hanno in comune hanno lo stesso ticket.</summary>
        private static bool StessoLavoro(Intervento uno, Intervento altro)
        {
            bool[] comuni = [.. uno.Lavori.SelectMany(l => altro.Lavori.Where(m => (m.Treno, m.Cabina) == (l.Treno, l.Cabina)).Select(m => m.Ticket == l.Ticket))];
            return comuni.Length > 0 && comuni.All(stesso => stesso);
        }

        /// <summary>L'impronta del file; null se non si legge. Un antivirus, o chi sincronizza, lo tiene per un attimo: si riprova.</summary>
        internal static string? Impronta(string percorso)
        {
            for (int attesa = 100; ; attesa *= 2)
            {
                if (AllegatiMail.Impronta(percorso) is { } impronta) return impronta;
                if (attesa > 400 || !File.Exists(percorso)) return null;
                Thread.Sleep(attesa);
            }
        }
    }
}
