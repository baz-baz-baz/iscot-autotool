using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using PersonalAutomationTool.Sites.ImcFiorenza.Documenti;

namespace PersonalAutomationTool.Sites.ImcFiorenza.ReportInterventi
{
    /// <summary>Una colonna da compilare: come si chiama nel foglio e, se lì ha un menu a tendina, le sue voci.</summary>
    internal sealed record ColonnaReport(string Colonna, string Nome, IReadOnlyList<string> Voci);

    /// <summary>
    /// Il file Excel del Report Interventi, letto e scritto senza Excel. Si tocca solo il foglio degli interventi, e di quel foglio solo le celle
    /// indicate: stili, formule, menu a tendina, filtri e gli altri fogli restano com'erano. Prima di restituire il file nuovo lo si rilegge e lo si
    /// confronta con quello di partenza: se è cambiato qualcosa in più, non si scrive niente.
    /// </summary>
    internal sealed partial class FileReport
    {
        private const string InizioNomeFoglio = "Interventi Service";
        private const string FormatoData = "dd/MM/yyyy";

        private static readonly XNamespace Foglio = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        private static readonly XNamespace Relazioni = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        private static readonly DateTime GiornoZero = new(1899, 12, 30);

        /// <summary>Ciò che si deve leggere nella prima riga: se le colonne sono state spostate, scrivere farebbe danni.</summary>
        private static IReadOnlyDictionary<string, string> Intestazioni { get; } = new Dictionary<string, string>
        {
            [Colonne.Chiamata] = "DATA CHIAMATA", [Colonne.Sito] = "SITO INTERVENTO", [Colonne.Ticket] = "TICKET", [Colonne.Ordine] = "ODL", [Colonne.Giorno] = "DATA INTERVENTO",
            [Colonne.Tipologia] = "TIPOLOGIA", [Colonne.Avaria] = "AVARIA SEGNALATA", [Colonne.Categoria] = "CATEGORIA AVARIA", [Colonne.ScaricoDati] = "SCARICO DATI",
            [Colonne.Materiale] = "MATERIALE", [Colonne.Descrizione] = "DESCRIZIONE INTERVENTO", [Colonne.SerialeRimosso] = "LRU RIMOSSA", [Colonne.SerialeInstallato] = "LRU INSTALLATA",
            [Colonne.Tecnico] = "TECNICO", [Colonne.Note] = "NOTE", [Colonne.Software] = "VERSIONE SW",
        };

        /// <summary>Una riga è di un intervento se ha almeno una di queste: il numero progressivo c'è già fino in fondo al foglio.</summary>
        private static readonly string[] Distintive = [Colonne.Chiamata, Colonne.Sito, Colonne.Ticket, Colonne.Giorno, Colonne.Treno, Colonne.Avaria];

        private readonly byte[] _contenuto;
        private readonly string _parte;
        private readonly SortedDictionary<int, IReadOnlyDictionary<string, string>> _righe = [];

        /// <param name="contenuto">Il file intero.</param>
        /// <exception cref="ErroreReport">Non è il Report Interventi, o ha un'altra struttura. Il messaggio è per l'utente.</exception>
        public FileReport(byte[] contenuto)
        {
            _contenuto = contenuto ?? throw new ArgumentNullException(nameof(contenuto));
            try
            {
                using var zip = new ZipArchive(new MemoryStream(contenuto), ZipArchiveMode.Read);
                (NomeFoglio, _parte) = Parte(zip, n => n.StartsWith(InizioNomeFoglio, StringComparison.OrdinalIgnoreCase))
                    ?? throw new ErroreReport($"Nel file non c'è il foglio «{InizioNomeFoglio}…»: non sembra il Report Interventi di Fiorenza.");
                var testi = TestiCondivisi(zip);
                var menu = new List<(string Dove, string Voci)>();
                foreach (var elemento in Elementi(zip, _parte, "row", "dataValidation"))
                {
                    if (elemento.Name.LocalName == "dataValidation")
                    {
                        // I menu che prendono le voci da un altro foglio Excel li scrive a parte, con gli stessi nomi in un altro spazio.
                        if ((string?)elemento.Attribute("type") == "list" && Figlio(elemento, "formula1") is { Length: > 0 } voci)
                            menu.Add(((string?)elemento.Attribute("sqref") ?? Figlio(elemento, "sqref"), voci));
                        continue;
                    }
                    var celle = Celle(elemento, testi).Where(c => c.Testo.Length > 0).ToDictionary(c => c.Colonna, c => Mostra(c.Colonna, c.Testo, c.Cella));
                    if (celle.Count > 0) _righe[NumeroRiga(elemento)] = celle;
                }

                var intestazione = Riga(1);
                string[] diverse = [.. Intestazioni.Where(a => !Semplice(intestazione.GetValueOrDefault(a.Key, string.Empty)).Contains(a.Value, StringComparison.Ordinal)).Select(a => $"{a.Key} «{a.Value}»")];
                if (diverse.Length > 0) throw new ErroreReport($"Le colonne del report non sono quelle attese ({string.Join(", ", diverse)}): il programma non ci scrive.");
                Ultima = _righe.Where(r => Distintive.Any(c => r.Value.GetValueOrDefault(c, string.Empty).Trim().Length > 0)).Select(r => r.Key).DefaultIfEmpty(1).Last();
                Campi = [.. Colonne.DaCompilare.Select(c => new ColonnaReport(c, Nome(c, intestazione.GetValueOrDefault(c, string.Empty)),
                    menu.FirstOrDefault(m => Copre(m.Dove, c, Ultima + 1)).Voci is { } voci ? Voci(zip, testi, voci) : []))];
            }
            catch (Exception ex) when (ex is XmlException or KeyNotFoundException or NullReferenceException or ArgumentException or FormatException or InvalidDataException or InvalidOperationException or OverflowException)
            {
                throw new ErroreReport("Il file del report non si legge: potrebbe essere rovinato o protetto. Aprilo in Excel per controllarlo.", ex);
            }
        }

        /// <summary>Il foglio degli interventi, com'è scritto sulla linguetta.</summary>
        public string NomeFoglio { get; }

        /// <summary>Le colonne da compilare, con i menu che il file prevede per la prima riga libera: negli anni sono cambiati, righe vecchie ne hanno altri.</summary>
        public IReadOnlyList<ColonnaReport> Campi { get; }

        /// <summary>L'ultima riga con un intervento.</summary>
        public int Ultima { get; }

        /// <summary>Il testo delle celle non vuote di una riga; date e ore come si leggono nel foglio.</summary>
        public IReadOnlyDictionary<string, string> Riga(int numero) => _righe.GetValueOrDefault(numero) ?? new Dictionary<string, string>();

        /// <summary>Il numero progressivo di una riga (colonna A): è già scritto fino in fondo al foglio, altrimenti segue quello di sopra.</summary>
        public string Progressivo(int numero)
        {
            for (int n = numero; n > 1; n--)
                if (long.TryParse(Riga(n).GetValueOrDefault(Colonne.Numero), NumberStyles.None, CultureInfo.InvariantCulture, out long progressivo))
                    return (progressivo + numero - n).ToString(CultureInfo.InvariantCulture);
            return string.Empty;
        }

        /// <summary>Il file con i valori indicati. Un valore vuoto non cancella quello che c'è.</summary>
        /// <param name="valori">Per numero di riga e per colonna.</param>
        /// <exception cref="ErroreReport">Il risultato non è quello voluto: nulla è stato scritto.</exception>
        public byte[] Scrivi(IReadOnlyDictionary<int, IReadOnlyDictionary<string, string>> valori)
        {
            var daScrivere = valori.ToDictionary(v => v.Key, v => Completa(v.Key, v.Value));
            using var uscita = new MemoryStream();
            using (var origine = new ZipArchive(new MemoryStream(_contenuto), ZipArchiveMode.Read))
            using (var nuovo = new ZipArchive(uscita, ZipArchiveMode.Create, leaveOpen: true))
                foreach (var voce in origine.Entries)
                {
                    var copia = nuovo.CreateEntry(voce.FullName, CompressionLevel.Optimal);
                    copia.LastWriteTime = voce.LastWriteTime;
                    using var da = voce.Open();
                    using var a = copia.Open();
                    if (voce.FullName == _parte) Trasforma(da, a, daScrivere);
                    else da.CopyTo(a);
                }
            byte[] risultato = uscita.ToArray();
            Verifica(risultato, daScrivere);
            return risultato;
        }

        /// <summary>I valori non vuoti, più il numero progressivo se la riga non ce l'ha già.</summary>
        private Dictionary<string, string> Completa(int numero, IReadOnlyDictionary<string, string> valori)
        {
            var completi = valori.ToDictionary(v => v.Key, v => TestoIncollato.PerCella(v.Value).Trim()).Where(v => v.Value.Length > 0).ToDictionary();
            if (!Riga(numero).ContainsKey(Colonne.Numero) && Progressivo(numero) is { Length: > 0 } progressivo) completi[Colonne.Numero] = progressivo;
            return completi;
        }

        private void Verifica(byte[] risultato, Dictionary<int, Dictionary<string, string>> scritti)
        {
            FileReport riletto;
            try { riletto = new FileReport(risultato); }
            catch (ErroreReport ex) { throw new ErroreReport("Il report compilato non si rilegge: il file non è stato toccato.", ex); }

            foreach (int numero in _righe.Keys.Union(riletto._righe.Keys))
            {
                var attesi = new Dictionary<string, string>(Riga(numero));
                foreach (var (colonna, valore) in scritti.GetValueOrDefault(numero) ?? []) attesi[colonna] = Normale(colonna, valore);
                var letti = riletto.Riga(numero);
                if (attesi.Count != letti.Count || attesi.Any(a => !letti.TryGetValue(a.Key, out string? letto) || letto.ReplaceLineEndings("\n") != a.Value.ReplaceLineEndings("\n")))
                    throw new ErroreReport($"La riga {numero} del report compilato non è quella attesa: il file non è stato toccato.");
            }

            using var prima = new ZipArchive(new MemoryStream(_contenuto), ZipArchiveMode.Read);
            using var dopo = new ZipArchive(new MemoryStream(risultato), ZipArchiveMode.Read);
            var parti = dopo.Entries.ToDictionary(v => v.FullName, v => v.Crc32);
            if (prima.Entries.Count != parti.Count || prima.Entries.Any(v => v.FullName != _parte && parti.GetValueOrDefault(v.FullName) != v.Crc32))
                throw new ErroreReport("Nel report compilato è cambiato qualcosa oltre alle righe scritte: il file non è stato toccato.");
        }

        // ------------------------------------------------------------------ foglio

        /// <summary>Copia il foglio così com'è, tranne le righe da scrivere.</summary>
        private static void Trasforma(Stream da, Stream a, Dictionary<int, Dictionary<string, string>> valori)
        {
            var attese = new Queue<int>(valori.Keys.Order());
            XElement? precedente = null;
            using var lettore = Lettore(da);
            using var scrittore = XmlWriter.Create(a, new XmlWriterSettings { Encoding = new UTF8Encoding(false), NewLineHandling = NewLineHandling.Entitize, CloseOutput = false });
            scrittore.WriteStartDocument(standalone: true);

            void Mancanti(int finoA)
            {
                while (attese.TryPeek(out int numero) && numero < finoA)
                {
                    attese.Dequeue();
                    var riga = Vuota(numero, precedente);
                    Compila(riga, numero, valori[numero], precedente);
                    riga.WriteTo(scrittore);
                    precedente = riga;
                }
            }

            lettore.Read();
            while (!lettore.EOF)
            {
                bool foglio = lettore.NamespaceURI == Foglio.NamespaceName;
                if (foglio && lettore.NodeType == XmlNodeType.Element && lettore.LocalName == "row")
                {
                    int numero = int.Parse(lettore.GetAttribute("r")!, CultureInfo.InvariantCulture);
                    Mancanti(finoA: numero);
                    if (!attese.TryPeek(out int prossima) || numero < prossima - 1)
                    {
                        scrittore.WriteNode(lettore, defattr: false);
                        continue;
                    }
                    var riga = (XElement)XNode.ReadFrom(lettore);
                    if (numero == prossima)
                    {
                        attese.Dequeue();
                        Compila(riga, numero, valori[numero], precedente);
                    }
                    riga.WriteTo(scrittore);
                    precedente = riga;
                    continue;
                }
                if (foglio && lettore.NodeType == XmlNodeType.EndElement && lettore.LocalName == "sheetData") Mancanti(finoA: int.MaxValue);
                Copia(lettore, scrittore);
                lettore.Read();
            }
            if (attese.Count > 0) throw new ErroreReport("Il foglio del report non ha la struttura attesa: il file non è stato toccato.");
        }

        private static void Copia(XmlReader da, XmlWriter a)
        {
            switch (da.NodeType)
            {
                case XmlNodeType.Element:
                    a.WriteStartElement(da.Prefix, da.LocalName, da.NamespaceURI);
                    a.WriteAttributes(da, defattr: false);
                    if (da.IsEmptyElement) a.WriteEndElement();
                    break;
                case XmlNodeType.EndElement: a.WriteFullEndElement(); break;
                case XmlNodeType.Text: a.WriteString(da.Value); break;
                case XmlNodeType.CDATA: a.WriteCData(da.Value); break;
                case XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace: a.WriteWhitespace(da.Value); break;
                case XmlNodeType.Comment: a.WriteComment(da.Value); break;
                case XmlNodeType.ProcessingInstruction: a.WriteProcessingInstruction(da.Name, da.Value); break;
            }
        }

        /// <summary>Una riga che nel foglio non c'è, con l'aspetto di quella di sopra.</summary>
        private static XElement Vuota(int numero, XElement? modello)
        {
            var riga = new XElement(Foglio + "row", modello?.Attributes().Where(a => a.Name.LocalName is not ("ht" or "customHeight" or "hidden")));
            riga.SetAttributeValue("r", numero);
            foreach (var cella in modello?.Elements(Foglio + "c") ?? []) riga.Add(new XElement(Foglio + "c", new XAttribute("r", Colonna(cella) + numero), cella.Attribute("s")));
            return riga;
        }

        private static void Compila(XElement riga, int numero, Dictionary<string, string> valori, XElement? sopra)
        {
            // L'altezza salvata era per il testo di prima: senza, Excel la ricalcola aprendo il file.
            if ((string?)riga.Attribute("customHeight") is not ("1" or "true")) riga.Attribute("ht")?.Remove();
            foreach (var (colonna, valore) in valori)
            {
                string posto = colonna + numero;
                var cella = riga.Elements(Foglio + "c").FirstOrDefault(c => (string?)c.Attribute("r") == posto);
                if (cella is null)
                {
                    cella = new XElement(Foglio + "c", new XAttribute("r", posto), sopra?.Elements(Foglio + "c").FirstOrDefault(c => Colonna(c) == colonna)?.Attribute("s"));
                    var dopo = riga.Elements(Foglio + "c").FirstOrDefault(c => Posizione(Colonna(c)) > Posizione(colonna));
                    if (dopo is null) riga.Add(cella);
                    else dopo.AddBeforeSelf(cella);
                }
                if (cella.Element(Foglio + "f") is not null) throw new ErroreReport($"Nel report la cella {posto} contiene una formula: il file non è stato toccato.");

                cella.RemoveNodes();
                cella.Attribute("t")?.Remove();
                if (Numero(colonna, valore) is { } n) cella.Add(new XElement(Foglio + "v", n.ToString("R", CultureInfo.InvariantCulture)));
                else
                {
                    cella.SetAttributeValue("t", "inlineStr");
                    cella.Add(new XElement(Foglio + "is", new XElement(Foglio + "t", new XAttribute(XNamespace.Xml + "space", "preserve"), valore)));
                }
            }
        }

        // ------------------------------------------------------------------ campi

        /// <summary>Il nome di una colonna; per quelle senza intestazione, o con una che non aiuta, quello con cui la conoscono i tecnici.</summary>
        private static string Nome(string colonna, string intestazione) => colonna switch
        {
            Colonne.Flotta => "ROTABILE",
            Colonne.RevisioneRimossa or Colonne.RevisioneInstallata => "Rev.",
            Colonne.Tecnico => "TECNICO HRSTS",
            _ => string.Join(' ', intestazione.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)) is { Length: > 0 } nome ? nome : $"Colonna {colonna}",
        };

        /// <param name="dove">Come lo scrive Excel: «L2:L68 L103:L1048576 U74».</param>
        private static bool Copre(string dove, string colonna, int riga) => dove.Split(' ', StringSplitOptions.RemoveEmptyEntries).Any(zona =>
            Zona().Match(zona) is { Success: true } z && int.Parse(z.Groups["da"].Value, CultureInfo.InvariantCulture) is var da
            && Posizione(z.Groups["c1"].Value) <= Posizione(colonna) && Posizione(z.Groups[z.Groups["c2"].Success ? "c2" : "c1"].Value) >= Posizione(colonna)
            && da <= riga && (z.Groups["a"].Success ? int.Parse(z.Groups["a"].Value, CultureInfo.InvariantCulture) : da) >= riga);

        /// <summary>Le voci di un menu: scritte lì, «"Si,No"», oppure in una colonna di un altro foglio, «'Ver SW'!$A$1:$A$28». Altre forme non danno un menu.</summary>
        private static IReadOnlyList<string> Voci(ZipArchive zip, List<string> testi, string formula)
        {
            IEnumerable<string> voci = [];
            if (formula.StartsWith('"')) voci = formula.Trim('"').Split(',');
            else if (Elenco().Match(formula) is { Success: true } m && Parte(zip, n => n.Equals(m.Groups["foglio"].Value.Replace("''", "'", StringComparison.Ordinal), StringComparison.OrdinalIgnoreCase)) is { } foglio)
            {
                int da = int.Parse(m.Groups["da"].Value, CultureInfo.InvariantCulture), a = int.Parse(m.Groups["a"].Value, CultureInfo.InvariantCulture);
                voci = Elementi(zip, foglio.File, "row").TakeWhile(r => NumeroRiga(r) <= a).Where(r => NumeroRiga(r) >= da)
                    .SelectMany(r => Celle(r, testi).Where(c => c.Colonna == m.Groups["c"].Value).Select(c => c.Testo));
            }
            return [.. voci.Select(v => v.Trim()).Where(v => v.Length > 0 && v[0] is not ('#' or '=')).Distinct()];
        }

        [GeneratedRegex(@"^(?<c1>[A-Z]+)(?<da>\d+)(:(?<c2>[A-Z]+)(?<a>\d+))?$", RegexOptions.CultureInvariant)]
        private static partial Regex Zona();

        [GeneratedRegex(@"^('(?<foglio>([^']|'')+)'|(?<foglio>[^'!]+))!\$?(?<c>[A-Z]+)\$?(?<da>\d+):\$?\k<c>\$?(?<a>\d+)$", RegexOptions.CultureInvariant)]
        private static partial Regex Elenco();

        // ------------------------------------------------------------------ celle

        /// <summary>Il numero che va nella cella, se in quella colonna Excel vuole date, ore e numeri veri; altrimenti null, e ci va il testo.</summary>
        private static double? Numero(string colonna, string valore) => colonna switch
        {
            Colonne.Chiamata or Colonne.Giorno => (DataOra.Data(valore) - GiornoZero)?.TotalDays,
            Colonne.Inizio or Colonne.Fine => DataOra.Ora(valore)?.TotalDays,
            Colonne.Numero or Colonne.Ticket or Colonne.Ordine => valore.Length is > 0 and <= 15 && valore.All(char.IsAsciiDigit) && valore[0] != '0' ? double.Parse(valore, CultureInfo.InvariantCulture) : null,
            _ => null,
        };

        /// <summary>Come il valore si rileggerà dal foglio: «1:15» diventa «01:15».</summary>
        internal static string Normale(string colonna, string valore) => Numero(colonna, valore) is { } numero ? DaNumero(colonna, numero) : valore;

        private static string DaNumero(string colonna, double numero) => colonna switch
        {
            Colonne.Chiamata or Colonne.Giorno when numero is > 0 and < 2_900_000 => GiornoZero.AddDays(Math.Floor(numero)).ToString(FormatoData, CultureInfo.InvariantCulture),
            Colonne.Inizio or Colonne.Fine when numero is >= 0 and < 1 => TimeSpan.FromMinutes(Math.Round(numero * 1440)).ToString(@"hh\:mm", CultureInfo.InvariantCulture),
            _ => numero.ToString("R", CultureInfo.InvariantCulture),
        };

        private static string Mostra(string colonna, string testo, XElement cella) =>
            (string?)cella.Attribute("t") is null or "n" && double.TryParse(testo, NumberStyles.Float, CultureInfo.InvariantCulture, out double numero) ? DaNumero(colonna, numero) : testo;

        private static string Testo(XElement cella, List<string> testi)
        {
            string valore = (string?)cella.Element(Foglio + "v") ?? string.Empty;
            return (string?)cella.Attribute("t") switch
            {
                "s" => int.TryParse(valore, NumberStyles.None, CultureInfo.InvariantCulture, out int n) && n < testi.Count ? testi[n] : string.Empty,
                "inlineStr" => cella.Element(Foglio + "is") is { } testo ? Unito(testo) : string.Empty,
                _ => valore,
            };
        }

        private static List<string> TestiCondivisi(ZipArchive zip)
        {
            if (zip.GetEntry("xl/sharedStrings.xml") is not { } voce) return [];
            using var flusso = voce.Open();
            return [.. XDocument.Load(flusso, LoadOptions.PreserveWhitespace).Root!.Elements(Foglio + "si").Select(Unito)];
        }

        /// <summary>Un testo può essere spezzato in più parti, una per ogni cambio di carattere.</summary>
        private static string Unito(XElement testo) => string.Concat(testo.Elements(Foglio + "t").Concat(testo.Elements(Foglio + "r").Elements(Foglio + "t")).Select(t => t.Value));

        /// <summary>Il primo foglio con quel nome, e il file dentro lo zip; null se non c'è.</summary>
        private static (string Nome, string File)? Parte(ZipArchive zip, Func<string, bool> nome)
        {
            XDocument Leggi(string voce)
            {
                using var flusso = (zip.GetEntry(voce) ?? throw new KeyNotFoundException(voce)).Open();
                return XDocument.Load(flusso);
            }
            if (Leggi("xl/workbook.xml").Descendants(Foglio + "sheet").FirstOrDefault(f => nome((string?)f.Attribute("name") ?? string.Empty)) is not { } foglio) return null;
            string id = (string)foglio.Attribute(Relazioni + "id")!;
            string destinazione = (string)Leggi("xl/_rels/workbook.xml.rels").Root!.Elements().First(r => (string?)r.Attribute("Id") == id).Attribute("Target")!;
            string parte = destinazione.StartsWith('/') ? destinazione[1..] : $"xl/{destinazione}";
            return zip.GetEntry(parte) is null ? throw new KeyNotFoundException(parte) : ((string)foglio.Attribute("name")!, parte);
        }

        /// <summary>Gli elementi con uno di questi nomi, uno alla volta: il foglio intero in memoria peserebbe troppo.</summary>
        private static IEnumerable<XElement> Elementi(ZipArchive zip, string parte, params string[] nomi)
        {
            using var lettore = Lettore(zip.GetEntry(parte)!.Open());
            while (lettore.Read())
                while (lettore.NodeType == XmlNodeType.Element && nomi.Contains(lettore.LocalName)) yield return (XElement)XNode.ReadFrom(lettore);
        }

        private static IEnumerable<(string Colonna, string Testo, XElement Cella)> Celle(XElement riga, List<string> testi) =>
            riga.Elements(Foglio + "c").Select(c => (Colonna(c), Testo(c, testi), c));

        private static string Figlio(XElement elemento, string nome) => elemento.Elements().FirstOrDefault(e => e.Name.LocalName == nome)?.Value.Trim() ?? string.Empty;

        private static XmlReader Lettore(Stream flusso) =>
            XmlReader.Create(flusso, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, IgnoreWhitespace = false, CloseInput = true });

        private static int NumeroRiga(XElement riga) => int.Parse((string)riga.Attribute("r")!, CultureInfo.InvariantCulture);

        private static string Colonna(XElement cella) => string.Concat(((string)cella.Attribute("r")!).TakeWhile(char.IsAsciiLetter));

        private static int Posizione(string colonna) => colonna.Aggregate(0, (totale, lettera) => totale * 26 + lettera - 'A' + 1);

        private static string Semplice(string testo) => string.Join(' ', testo.ToUpperInvariant().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>Il report non si può leggere, scrivere o spostare. Il messaggio è per l'utente.</summary>
    internal sealed class ErroreReport(string messaggio, Exception? causa = null) : Exception(messaggio, causa);
}
