using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using PersonalAutomationTool.Sites.ImcFiorenza.TimbroFirma;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Documenti
{
    /// <summary>
    /// Un file Excel (.xlsx o .xlsm) letto e compilato senza riscriverlo: cambia solo il contenuto delle celle indicate e la voce scelta nei
    /// menu a tendina. Tutto il resto — stili, colori, logo, macro, impostazioni di stampa — resta byte per byte quello del modello,
    /// cosa che un salvataggio da Excel non garantirebbe.
    /// </summary>
    internal sealed partial class CartellaExcel
    {
        private static readonly XNamespace Foglio = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        private static readonly XNamespace Relazioni = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        private static readonly XNamespace Pacchetto = "http://schemas.openxmlformats.org/package/2006/relationships";
        private static readonly XNamespace Ancore = "http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing";

        private readonly byte[] _contenuto;
        private readonly Dictionary<string, string> _parti = [];
        private readonly List<string> _testiCondivisi;
        private readonly Dictionary<string, string> _fogli;

        /// <summary>Un menu a tendina disegnato sul foglio (controllo modulo di Excel).</summary>
        /// <param name="Cella">La cella su cui poggia l'angolo in alto a sinistra.</param>
        /// <param name="Parte">La parte del file con la voce scelta.</param>
        /// <param name="Voci">Le voci, comprese quelle vuote.</param>
        /// <param name="Scelta">La posizione della voce scelta nel modello, da 0; -1 per nessuna.</param>
        internal sealed record Menu(string Cella, string Nome, string Forma, string Parte, IReadOnlyList<string> Voci, int Scelta);

        /// <exception cref="InvalidDataException">Non è un file Excel leggibile.</exception>
        public CartellaExcel(byte[] contenuto)
        {
            _contenuto = contenuto;
            try
            {
                using var zip = new ZipArchive(new MemoryStream(contenuto), ZipArchiveMode.Read);
                foreach (var voce in zip.Entries.Where(v => v.Length < 20_000_000 && (v.FullName.EndsWith(".xml", StringComparison.Ordinal) ||
                                                       v.FullName.EndsWith(".rels", StringComparison.Ordinal) || v.FullName.EndsWith(".vml", StringComparison.Ordinal))))
                {
                    using var lettore = new StreamReader(voce.Open(), new UTF8Encoding(false));
                    _parti[voce.FullName] = lettore.ReadToEnd();
                }

                _testiCondivisi = _parti.TryGetValue("xl/sharedStrings.xml", out var testi)
                    ? [.. XDocument.Parse(testi, LoadOptions.PreserveWhitespace).Root!.Elements(Foglio + "si").Select(TestoDi)]
                    : [];
                var destinazioni = LeggiRelazioni("xl/workbook.xml");
                _fogli = XDocument.Parse(_parti["xl/workbook.xml"]).Descendants(Foglio + "sheet")
                    .ToDictionary(f => (string)f.Attribute("name")!, f => destinazioni[(string)f.Attribute(Relazioni + "id")!]);
            }
            catch (Exception ex) when (ex is KeyNotFoundException or System.Xml.XmlException or NullReferenceException or ArgumentException)
            {
                throw new InvalidDataException("Il file Excel non ha la struttura attesa.", ex);
            }
        }

        public bool HaFoglio(string nome) => _fogli.ContainsKey(nome);

        /// <summary>Il testo delle celle non vuote di un foglio.</summary>
        public IReadOnlyDictionary<string, string> Celle(string foglio)
        {
            var celle = new Dictionary<string, string>();
            foreach (var c in XDocument.Parse(_parti[_fogli[foglio]], LoadOptions.PreserveWhitespace).Descendants(Foglio + "c"))
            {
                string? valore = (string?)c.Element(Foglio + "v");
                string testo = (string?)c.Attribute("t") switch
                {
                    "s" when int.TryParse(valore, CultureInfo.InvariantCulture, out int i) && i < _testiCondivisi.Count => _testiCondivisi[i],
                    "inlineStr" when c.Element(Foglio + "is") is { } riga => TestoDi(riga),
                    _ => valore ?? string.Empty,
                };
                if (testo.Length > 0) celle[(string)c.Attribute("r")!] = testo;
            }
            return celle;
        }

        /// <summary>Le celle unite di un foglio, es. <c>D10:G11</c>.</summary>
        public IReadOnlySet<string> Unioni(string foglio) =>
            XDocument.Parse(_parti[_fogli[foglio]]).Descendants(Foglio + "mergeCell").Select(m => (string)m.Attribute("ref")!).ToHashSet();

        public IReadOnlyList<Menu> MenuATendina(string foglio)
        {
            string parte = _fogli[foglio];
            var destinazioni = LeggiRelazioni(parte);
            var menu = new List<Menu>();
            foreach (var controllo in XDocument.Parse(_parti[parte]).Descendants(Foglio + "control"))
            {
                if (controllo.Descendants(Foglio + "from").FirstOrDefault() is not { } angolo) continue;
                string file = destinazioni[(string)controllo.Attribute(Relazioni + "id")!];
                var dati = XDocument.Parse(_parti[file]).Root!;
                if ((string?)dati.Attribute("objectType") != "Drop" || (string?)dati.Attribute("fmlaRange") is not { } intervallo) continue;

                int colonna = (int)angolo.Element(Ancore + "col")!, riga = (int)angolo.Element(Ancore + "row")!;
                menu.Add(new Menu($"{(char)('A' + colonna)}{riga + 1}", (string)controllo.Attribute("name")!, (string)controllo.Attribute("shapeId")!, file,
                    Voci(intervallo), ((int?)dati.Attribute("sel") ?? 0) - 1));
            }
            return menu;
        }

        /// <summary>Le voci di un elenco in colonna, es. <c>Tabelle!$B$31:$B$33</c>.</summary>
        private List<string> Voci(string intervallo)
        {
            var m = Intervallo().Match(intervallo);
            if (!m.Success || !_fogli.ContainsKey(m.Groups["foglio"].Value) || m.Groups["da"].Value != m.Groups["a"].Value)
                throw new InvalidDataException($"Un menu a tendina prende le voci da un intervallo non riconosciuto: {intervallo}.");
            var celle = Celle(m.Groups["foglio"].Value);
            int prima = int.Parse(m.Groups["prima"].Value, CultureInfo.InvariantCulture), ultima = int.Parse(m.Groups["ultima"].Value, CultureInfo.InvariantCulture);
            return [.. Enumerable.Range(prima, Math.Max(0, ultima - prima + 1)).Select(r => celle.GetValueOrDefault($"{m.Groups["da"].Value}{r}", string.Empty))];
        }

        /// <summary>Una copia del file con i valori indicati. Una cella non nominata resta com'è nel modello.</summary>
        /// <param name="celle">Il testo per cella; vuoto per svuotarla.</param>
        /// <param name="scelte">La posizione della voce, da 0, per ogni menu.</param>
        /// <param name="numeri">Le celle con un numero vero, date e ore comprese: a mostrarlo pensa il formato della cella.</param>
        /// <param name="stili">Le celle che prendono lo stile di un'altra, indicata accanto.</param>
        /// <param name="immagine">Un'immagine PNG da aggiungere al foglio, sopra le celle, e dove; null per nessuna.</param>
        /// <param name="adattamenti">Le celle con il carattere più piccolo, o che vanno a capo: prendono una copia del loro stile, e le altre non cambiano.</param>
        public byte[] Compila(string foglio, IReadOnlyDictionary<string, string> celle, IReadOnlyDictionary<Menu, int> scelte, IReadOnlyDictionary<string, double>? numeri = null,
                              IReadOnlyDictionary<string, string>? stili = null, (byte[] Png, PostoSulFoglio Posto)? immagine = null, IReadOnlyDictionary<string, Adattamento>? adattamenti = null)
        {
            string parteFoglio = _fogli[foglio];
            var nuove = new Dictionary<string, string>();

            string xml = _parti[parteFoglio];
            foreach (var (cella, altra) in stili ?? new Dictionary<string, string>()) xml = CambiaStile(xml, cella, Stile(xml, altra));
            foreach (var (cella, testo) in celle)
                xml = testo.Length == 0 ? Sostituisci(xml, cella) : Sostituisci(xml, cella, "inlineStr", $"<is><t xml:space=\"preserve\">{PerXml(testo)}</t></is>");
            foreach (var (cella, numero) in numeri ?? new Dictionary<string, double>())
                xml = Sostituisci(xml, cella, "n", $"<v>{numero.ToString("R", CultureInfo.InvariantCulture)}</v>");
            if (adattamenti is { Count: > 0 })
            {
                string stiliDelFile = _parti.GetValueOrDefault(ParteStili) ?? throw new InvalidDataException("Il modello non ha gli stili delle celle.");
                foreach (var (cella, adattamento) in adattamenti)
                {
                    (stiliDelFile, int nuovo) = StileAdattato(stiliDelFile, Stile(xml, cella), adattamento);
                    xml = CambiaStile(xml, cella, $" s=\"{nuovo}\"");
                }
                nuove[ParteStili] = stiliDelFile;
            }
            nuove[parteFoglio] = xml;

            // La voce scelta è scritta due volte: nella parte del controllo e nel disegno per le versioni vecchie di Excel.
            string? disegno = LeggiRelazioni(parteFoglio).Values.FirstOrDefault(p => p.EndsWith(".vml", StringComparison.Ordinal));
            foreach (var (menu, scelta) in scelte)
            {
                string posizione = (scelta + 1).ToString(CultureInfo.InvariantCulture);
                nuove[menu.Parte] = UnaVolta(SceltaNelControllo(), _parti[menu.Parte], $"sel=\"{posizione}\"");
                if (disegno is null) continue;
                string vml = nuove.GetValueOrDefault(disegno, _parti[disegno]);
                int da = vml.IndexOf($"id=\"_x0000_s{menu.Forma}\"", StringComparison.Ordinal);
                int a = da < 0 ? -1 : vml.IndexOf("</v:shape>", da, StringComparison.Ordinal);
                if (a < 0) continue;
                nuove[disegno] = vml[..da] + UnaVolta(SceltaNelDisegno(), vml[da..a], $"<x:Sel>{posizione}</x:Sel>") + vml[a..];
            }

            string? parteImmagine = immagine is { } nuova ? Aggiungi(nuova.Posto, parteFoglio, nuove) : null;

            var uscita = new MemoryStream();
            uscita.Write(_contenuto);
            using (var zip = new ZipArchive(uscita, ZipArchiveMode.Update, leaveOpen: true))
            {
                foreach (var (parte, testo) in nuove.Where(n => n.Value != _parti[n.Key]))
                {
                    using var flusso = zip.GetEntry(parte)!.Open();
                    flusso.SetLength(0);
                    flusso.Write(new UTF8Encoding(false).GetBytes(testo));
                }
                if (parteImmagine is not null)
                {
                    using var flusso = zip.CreateEntry(parteImmagine).Open();
                    flusso.Write(immagine!.Value.Png);
                }
            }
            return uscita.ToArray();
        }

        /// <summary>
        /// Aggiunge un'immagine ai disegni del foglio, dove c'è già il logo: sta nella sua cella e la segue. Le proporzioni sono bloccate.
        /// </summary>
        /// <returns>La parte del file in cui mettere il PNG.</returns>
        private string Aggiungi(PostoSulFoglio posto, string parteFoglio, Dictionary<string, string> nuove)
        {
            const string Tipi = "[Content_Types].xml";
            string disegno = LeggiRelazioni(parteFoglio).Values.FirstOrDefault(p => p.StartsWith("xl/drawings/", StringComparison.Ordinal) && p.EndsWith(".xml", StringComparison.Ordinal))
                             ?? throw new InvalidDataException("Il modello non ha disegni a cui aggiungere la firma.");
            string relazioni = disegno.Insert(disegno.LastIndexOf('/'), "/_rels") + ".rels";
            string xml = _parti[disegno], collegamenti = _parti.GetValueOrDefault(relazioni) ?? throw new InvalidDataException("Il modello non ha immagini a cui affiancare la firma.");

            const string Parte = "xl/media/firma_iscot.png", Id = "rIdFirmaIscot";
            if (collegamenti.Contains(Id, StringComparison.Ordinal)) throw new InvalidDataException("Il modello ha già una firma.");
            long numero = XDocument.Parse(xml).Descendants(Ancore + "cNvPr").Select(c => (long?)c.Attribute("id") ?? 0).DefaultIfEmpty().Max() + 1;
            static string Emu(double punti) => ((long)Math.Round(punti * 12700)).ToString(CultureInfo.InvariantCulture);

            nuove[disegno] = PrimaDellaFine(xml,
                $"<f:oneCellAnchor xmlns:f=\"{Ancore}\" xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\">" +
                $"<f:from><f:col>{posto.Colonna}</f:col><f:colOff>{Emu(posto.DaSinistra)}</f:colOff><f:row>{posto.Riga}</f:row><f:rowOff>{Emu(posto.DallAlto)}</f:rowOff></f:from>" +
                $"<f:ext cx=\"{Emu(posto.Larghezza)}\" cy=\"{Emu(posto.Altezza)}\"/>" +
                $"<f:pic><f:nvPicPr><f:cNvPr id=\"{numero}\" name=\"Firma ISCOT\"/><f:cNvPicPr><a:picLocks noChangeAspect=\"1\"/></f:cNvPicPr></f:nvPicPr>" +
                $"<f:blipFill><a:blip xmlns:r=\"{Relazioni}\" r:embed=\"{Id}\"/><a:stretch><a:fillRect/></a:stretch></f:blipFill>" +
                $"<f:spPr><a:xfrm><a:off x=\"0\" y=\"0\"/><a:ext cx=\"{Emu(posto.Larghezza)}\" cy=\"{Emu(posto.Altezza)}\"/></a:xfrm><a:prstGeom prst=\"rect\"><a:avLst/></a:prstGeom></f:spPr>" +
                "</f:pic><f:clientData/></f:oneCellAnchor>");
            nuove[relazioni] = PrimaDellaFine(collegamenti, $"<Relationship Id=\"{Id}\" Type=\"{Relazioni}/image\" Target=\"../media/firma_iscot.png\"/>");
            if (!TipoPng().IsMatch(_parti[Tipi])) nuove[Tipi] = PrimaDellaFine(_parti[Tipi], "<Default Extension=\"png\" ContentType=\"image/png\"/>");
            return Parte;
        }

        /// <summary>Un elemento in più, l'ultimo dentro la radice.</summary>
        private static string PrimaDellaFine(string xml, string elemento) =>
            xml.LastIndexOf("</", StringComparison.Ordinal) is >= 0 and var fine ? xml.Insert(fine, elemento) : throw new InvalidDataException("Una parte del modello non ha la forma attesa.");

        /// <summary>Cambia il contenuto di una cella e non il suo stile; senza contenuto la svuota.</summary>
        private static string Sostituisci(string xml, string cella, string tipo = "", string contenuto = "")
        {
            var m = Regex.Match(xml, $"<c r=\"{cella}\"(?<attributi>[^>]*?)(?:/>|>.*?</c>)", RegexOptions.Singleline);
            if (!m.Success) throw new InvalidDataException($"Nel modello manca la cella {cella}.");
            string attributi = TipoDiCella().Replace(m.Groups["attributi"].Value, string.Empty).TrimEnd();
            string nuova = contenuto.Length == 0
                ? $"<c r=\"{cella}\"{attributi}/>"
                : $"<c r=\"{cella}\"{attributi} t=\"{tipo}\">{contenuto}</c>";
            return xml[..m.Index] + nuova + xml[(m.Index + m.Length)..];
        }

        /// <summary>L'attributo con lo stile di una cella, es. <c> s="12"</c>; vuoto per quello predefinito.</summary>
        private static string Stile(string xml, string cella) => StileDiCella().Match(Apertura(xml, cella).Value).Value;

        private static string CambiaStile(string xml, string cella, string stile)
        {
            var m = Apertura(xml, cella);
            string nome = $"<c r=\"{cella}\"";
            return xml[..m.Index] + nome + stile + StileDiCella().Replace(m.Value[nome.Length..], string.Empty) + xml[(m.Index + m.Length)..];
        }

        private static Match Apertura(string xml, string cella) =>
            Regex.Match(xml, $"<c r=\"{cella}\"[^>]*>") is { Success: true } m ? m : throw new InvalidDataException($"Nel modello manca la cella {cella}.");

        private const string ParteStili = "xl/styles.xml";

        /// <summary>Aggiunge in coda agli stili la copia di uno, con il carattere più piccolo e, se serve, l'a capo. Quelli che c'erano non cambiano.</summary>
        /// <param name="stile">L'attributo della cella (<see cref="Stile"/>).</param>
        /// <returns>Gli stili del file e il numero di quello nuovo.</returns>
        private static (string Stili, int Nuovo) StileAdattato(string stili, string stile, Adattamento adattamento)
        {
            static InvalidDataException Inatteso() => new("Gli stili delle celle del modello non hanno la forma attesa.");
            int numero = stile.Length == 0 ? 0 : int.Parse(stile.Split('"')[1], CultureInfo.InvariantCulture);
            var formati = Formati().Matches(StiliDiCella().Match(stili).Value);
            if (numero >= formati.Count) throw Inatteso();
            string formato = formati[numero].Value;

            if (adattamento.Passi > 0)
            {
                var caratteri = Caratteri().Matches(ElencoCaratteri().Match(stili).Value);
                if (!CarattereDelFormato().Match(formato).Success || !int.TryParse(CarattereDelFormato().Match(formato).Groups[1].Value, CultureInfo.InvariantCulture, out int quale) || quale >= caratteri.Count) throw Inatteso();
                string carattere = caratteri[quale].Value;
                if (CorpoDelCarattere().Match(carattere) is not { Success: true } corpo) throw Inatteso();
                double piccolo = double.Parse(corpo.Groups[1].Value, CultureInfo.InvariantCulture) - adattamento.Passi * AdattamentoTesto.Passo;
                stili = InCoda(stili, ElencoCaratteri(), CorpoDelCarattere().Replace(carattere, $"<sz val=\"{piccolo.ToString("R", CultureInfo.InvariantCulture)}\"/>"), caratteri.Count + 1);
                formato = ConAttributo(CarattereDelFormato().Replace(formato, $" fontId=\"{caratteri.Count}\""), "applyFont");
            }
            if (adattamento.ACapo)
            {
                formato = ConAttributo(formato, "applyAlignment");
                if (Allineamento().Match(formato) is { Success: true } allineamento)
                    formato = formato[..allineamento.Index] + ConAttributo(allineamento.Value, "wrapText") + formato[(allineamento.Index + allineamento.Length)..];
                else if (formato.EndsWith("/>", StringComparison.Ordinal)) formato = formato[..^2] + "><alignment wrapText=\"1\"/></xf>";
                else formato = formato.Insert(formato.IndexOf('>') + 1, "<alignment wrapText=\"1\"/>"); // va per primo: lo vuole il formato
            }
            return (InCoda(stili, StiliDiCella(), formato, formati.Count + 1), formati.Count);
        }

        /// <summary>Un elemento in più in fondo a un elenco degli stili, che in testa dice quanti ne ha.</summary>
        private static string InCoda(string stili, Regex elenco, string elemento, int quanti)
        {
            var m = elenco.Match(stili);
            string lista = m.Value.Insert(m.Value.LastIndexOf("</", StringComparison.Ordinal), elemento);
            int apertura = lista.IndexOf('>');
            return stili[..m.Index] + Quanti().Replace(lista[..apertura], $" count=\"{quanti}\"") + lista[apertura..] + stili[(m.Index + m.Length)..];
        }

        /// <summary>Accende un attributo nel primo elemento di <paramref name="xml"/>, che ci sia già o no.</summary>
        private static string ConAttributo(string xml, string nome)
        {
            int fine = xml.IndexOf('>');
            if (xml[fine - 1] == '/') fine--;
            return Regex.Replace(xml[..fine], $@"\s{nome}=""[^""]*""", string.Empty).TrimEnd() + $" {nome}=\"1\"" + xml[fine..];
        }

        private static string UnaVolta(Regex cerca, string testo, string nuovo)
        {
            if (cerca.Count(testo) != 1) throw new InvalidDataException("Un menu a tendina del modello non ha la forma attesa.");
            return cerca.Replace(testo, nuovo);
        }

        /// <summary>Il testo per una cella: Excel legge <c>_x000D_</c> come un codice, perciò quel trattino basso va protetto.</summary>
        private static string PerXml(string testo)
        {
            return CodiceDiExcel().Replace(TestoIncollato.PerCella(testo), "_x005F_").Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
        }

        private static string TestoDi(XElement riga) =>
            string.Concat(riga.Descendants(Foglio + "t").Where(t => t.Parent!.Name != Foglio + "rPh").Select(t => t.Value));

        private Dictionary<string, string> LeggiRelazioni(string parte)
        {
            int barra = parte.LastIndexOf('/');
            string cartella = parte[..barra];
            if (!_parti.TryGetValue($"{cartella}/_rels/{parte[(barra + 1)..]}.rels", out var xml)) return [];
            return XDocument.Parse(xml).Root!.Elements(Pacchetto + "Relationship").Where(r => (string?)r.Attribute("TargetMode") != "External")
                .ToDictionary(r => (string)r.Attribute("Id")!, r =>
                {
                    string destinazione = (string)r.Attribute("Target")!;
                    if (destinazione.StartsWith('/')) return destinazione[1..];
                    var tratti = new List<string>(cartella.Split('/'));
                    foreach (string tratto in destinazione.Split('/'))
                    {
                        if (tratto == "..") tratti.RemoveAt(tratti.Count - 1);
                        else tratti.Add(tratto);
                    }
                    return string.Join('/', tratti);
                });
        }

        [GeneratedRegex(@"^'?(?<foglio>[^'!]+)'?!\$(?<da>[A-Z]+)\$(?<prima>\d+):\$(?<a>[A-Z]+)\$(?<ultima>\d+)$")]
        private static partial Regex Intervallo();

        [GeneratedRegex(@"\bsel=""\d+""")]
        private static partial Regex SceltaNelControllo();

        [GeneratedRegex(@"<Default\b[^>]*\bExtension=""png""", RegexOptions.IgnoreCase)]
        private static partial Regex TipoPng();

        [GeneratedRegex(@"<x:Sel>\d+</x:Sel>")]
        private static partial Regex SceltaNelDisegno();

        [GeneratedRegex(@"\s+s=""\d+""")]
        private static partial Regex StileDiCella();

        [GeneratedRegex(@"<fonts\b.*?</fonts>", RegexOptions.Singleline)]
        private static partial Regex ElencoCaratteri();

        [GeneratedRegex(@"<font\b[^>]*/>|<font\b.*?</font>", RegexOptions.Singleline)]
        private static partial Regex Caratteri();

        [GeneratedRegex(@"<sz\b[^>]*\bval=""([^""]+)""[^>]*/>")]
        private static partial Regex CorpoDelCarattere();

        [GeneratedRegex(@"<cellXfs\b.*?</cellXfs>", RegexOptions.Singleline)]
        private static partial Regex StiliDiCella();

        [GeneratedRegex(@"<xf\b[^>]*/>|<xf\b.*?</xf>", RegexOptions.Singleline)]
        private static partial Regex Formati();

        [GeneratedRegex(@"\sfontId=""(\d+)""")]
        private static partial Regex CarattereDelFormato();

        [GeneratedRegex(@"<alignment\b[^>]*>")]
        private static partial Regex Allineamento();

        [GeneratedRegex(@"\scount=""\d+""")]
        private static partial Regex Quanti();

        [GeneratedRegex(@"\s+t=""[^""]*""")]
        private static partial Regex TipoDiCella();

        [GeneratedRegex(@"_(?=x[0-9A-Fa-f]{4}_)")]
        private static partial Regex CodiceDiExcel();
    }
}
