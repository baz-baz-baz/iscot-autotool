using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using PersonalAutomationTool.Sites.ImcFiorenza.TimbroFirma;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Graphics.Operations.PathConstruction;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Documenti
{
    /// <summary>
    /// Un modulo Excel da compilare. I valori entrano in una copia del modello (<see cref="CartellaExcel"/>) e il PDF lo produce Excel
    /// (<see cref="ExcelNascosto"/>): il risultato è quello che si avrebbe compilando a mano. Ogni modulo dice soltanto com'è fatto
    /// (<see cref="SchemaModulo"/>); apertura, compilazione e controllo sono qui, uguali per tutti.
    ///
    /// <para>
    /// Il modello si riconosce dalla struttura — etichette, celle unite, menu — e non dall'impronta: correggere nel modello un nome
    /// o un numero di telefono non lo rende un altro modulo, e il valore nuovo compare da sé.
    /// </para>
    /// </summary>
    public abstract partial class ModuloExcel : IDocumento
    {
        private readonly SchemaModulo _schema;
        private readonly Dictionary<string, CellaModulo> _celle;

        private protected ModuloExcel(SchemaModulo schema)
        {
            _schema = schema;
            _celle = schema.Celle.ToDictionary(c => c.Id);
        }

        public abstract string Titolo { get; }

        public string? EstensioneExcel => _schema.Estensione;

        public abstract string NomeProposto(IReadOnlyDictionary<string, string> valori);

        public abstract ComponentiDocumento? Componenti { get; }

        public bool ConTimbro => _schema.ConTimbro;

        public async Task<ModelloAperto> ApriAsync(string blueprints, CancellationToken annullamento)
        {
            var (modello, excel) = await Task.Run(() => Trova(blueprints, annullamento), annullamento).ConfigureAwait(false);

            // Il modulo senza valori: i campi a video si scrivono sopra questa pagina.
            var menu = excel.MenuATendina(_schema.Foglio);
            var celleTimbro = ConTimbro ? _schema.CelleTimbro(excel) : null;
            byte[] vuoto = excel.Compila(_schema.Foglio, _schema.Celle.ToDictionary(c => c.Id, _ => string.Empty), menu.ToDictionary(m => m, VoceVuota), stili: _schema.Stili);
            (byte[] pdf, Misure misure) = await ExcelNascosto.EseguiAsync(vuoto, _schema.Estensione, (cartella, temporanea) =>
            {
                byte[] esportato = Esporta(cartella, temporanea);
                return (esportato, (Misure)Misura(cartella, celleTimbro));
            }, annullamento).ConfigureAwait(false);

            return await Task.Run(() =>
            {
                var (immagine, formato, pagine) = ImmaginePdf.Disegna(pdf, ConfrontoPagine.Larghezza);
                if (pagine != 1) throw new DocumentoException($"Il {_schema.Nome} in Blueprints non sta su una pagina sola: controlla l'area di stampa del modello.");
                var (campi, sullaPagina, scala) = Campi(excel, menu, misure, AreaStampata(pdf, formato), pdf);
                var (spazio, problema) = ConTimbro ? Timbro(misure, sullaPagina, scala, pdf) : (null, null);
                return new ModelloAperto(modello.File, modello.Contenuto, Convert.ToHexString(SHA256.HashData(modello.Contenuto)), immagine, formato, campi) { SpazioTimbro = spazio, ProblemaTimbro = problema };
            }, annullamento).ConfigureAwait(false);
        }

        public async Task<DocumentoGenerato> GeneraAsync(ModelloAperto modello, IReadOnlyDictionary<string, string> valori, TimbroIscot timbro, CancellationToken annullamento)
        {
            var testi = Testi(modello, valori);
            var posa = ConTimbro && !timbro.Assente ? FirmaIscot.Disponi(modello, timbro) : null;
            var numeri = modello.Campi.Where(c => c.Tipo is TipoCampo.Data or TipoCampo.Ora && testi[c.Id].Length > 0)
                .ToDictionary(c => c.Id, c => (Campo: c, Numero: DataOra.Numero(c.Tipo, testi[c.Id])!.Value));

            byte[] compilato = await Task.Run(() =>
            {
                var excel = new CartellaExcel(modello.Contenuto);
                var scelte = excel.MenuATendina(_schema.Foglio).ToDictionary(m => m, m => Posizione(m, valori.GetValueOrDefault(m.Cella) ?? string.Empty));
                // Solo le celle cambiate: un valore lasciato com'era resta scritto nel file esattamente come nel modello.
                var scritti = excel.Celle(_schema.Foglio);
                var cambiate = testi.Where(t => !numeri.ContainsKey(t.Key) && t.Value != Ripulisci(scritti.GetValueOrDefault(t.Key))).ToDictionary();
                (byte[], PostoSulFoglio)? firma = null;
                if (posa is not null)
                {
                    // Di nuovo dalle parole del modello, un attimo prima di scrivere: il CID va in coda all'etichetta, nella stessa cella e con il suo stile.
                    string cella = (_schema.CelleTimbro(excel) ?? throw FirmaIscot.Rifiuto(SenzaRiquadro)).Riquadro.Split(':')[0];
                    if (timbro.Cid.Length > 0) cambiate[cella] = $"{scritti[cella].TrimEnd()} {timbro.Cid}";
                    if (timbro.Firma is { } immagine) firma = (immagine.Png, posa.Spazio.SulFoglio!(posa.Firma));
                }
                return excel.Compila(_schema.Foglio, cambiate, scelte, numeri.ToDictionary(n => n.Key, n => n.Value.Numero), _schema.Stili, firma);
            }, annullamento).ConfigureAwait(false);

            var (pdf, mostrati) = await ExcelNascosto.EseguiAsync(compilato, _schema.Estensione, (cartella, temporanea) =>
            {
                var letti = new Dictionary<string, string>();
                foreach (string id in numeri.Keys) letti[id] = (string)cartella.Worksheets.Item(_schema.Foglio).Range[id].Text;
                byte[] esportato = Esporta(cartella, temporanea);
                return (esportato, letti);
            }, annullamento).ConfigureAwait(false);

            await Task.Run(() =>
            {
                // Data e ora le scrive in lettere Excel: nel PDF si cerca ciò che lui mostra, purché dica ancora quel giorno e quell'ora.
                foreach (var (id, (campo, numero)) in numeri)
                {
                    testi[id] = Ripulisci(mostrati[id]);
                    if (DataOra.Numero(campo.Tipo, testi[id]) is { } riletto && Math.Abs(riletto - numero) > MezzoMinuto)
                        throw new DocumentoException($"«{campo.Etichetta}»: Excel scriverebbe «{testi[id]}», un valore diverso da quello indicato. Il documento non è stato salvato.", [id]);
                }
                Controlla(modello, testi, posa, pdf);
            }, annullamento).ConfigureAwait(false);
            return new DocumentoGenerato(pdf, compilato) { Timbro = posa?.Timbro ?? TimbroIscot.Vuoto };
        }

        /// <summary>Mezzo minuto in giorni: sotto, due ore scritte con i minuti sono la stessa.</summary>
        private const double MezzoMinuto = 0.5 / (24 * 60);

        /// <summary>Che cosa scrivere in ogni cella; un campo che non si capisce ferma tutto prima di avviare Excel.</summary>
        private Dictionary<string, string> Testi(ModelloAperto modello, IReadOnlyDictionary<string, string> valori)
        {
            var testi = new Dictionary<string, string>();
            var errati = new List<CampoDocumento>();
            foreach (var campo in modello.Campi.Where(c => c.Scritto))
            {
                if (Riscrivi(campo, Ripulisci(valori.GetValueOrDefault(campo.Id))) is { } testo) testi[campo.Id] = testo;
                else errati.Add(campo);
            }
            return errati.Count == 0 ? testi : throw new DocumentoException(
                string.Join(" ", errati.Select(c => $"«{c.Etichetta}» non si capisce: {c.Aiuto}.")), [.. errati.Select(c => c.Id)]);
        }

        public string? Riscrivi(CampoDocumento campo, string testo)
        {
            if (campo.Tipo is TipoCampo.Data or TipoCampo.Ora) return string.IsNullOrWhiteSpace(testo) ? string.Empty : DataOra.Riscrivi(campo.Tipo, testo);

            string prefisso = _celle.GetValueOrDefault(campo.Id)?.Prefisso ?? string.Empty;
            if (prefisso.Length == 0 || testo.StartsWith(prefisso, StringComparison.Ordinal)) return testo;
            return $"{prefisso} {(testo.StartsWith(prefisso, StringComparison.OrdinalIgnoreCase) ? testo[prefisso.Length..] : testo).Trim()}".Trim();
        }

        /// <summary>Quanto Excel lascia vuoto fra il bordo e il testo, in tutto, in punti.</summary>
        private const double MargineCella = 3;

        public double? Corpo(CampoDocumento campo, string testo)
        {
            var misura = Misura(campo, testo, campo.ACapo ? campo.Riquadro.Width - MargineCella : 0);
            return misura.Height <= campo.Riquadro.Height + 1 && misura.Width <= campo.Riquadro.Width ? campo.Corpo : null;
        }

        /// <summary>I menu dei moduli non si allargano: una voce lunga finisce sotto la freccia, anche stampando da Excel.</summary>
        public string? Avviso(CampoDocumento campo, string valore)
        {
            if (campo.Tipo != TipoCampo.Scelta || Misura(campo, valore, 0).Width <= campo.Riquadro.Width - LarghezzaFreccia) return null;
            return $"«{valore}» è più larga del menu «{campo.Etichetta}» del modulo: nel PDF si leggerà solo l'inizio, come stampando da Excel.";
        }

        /// <summary>La freccia del menu e i margini attorno alla voce, in punti sulla pagina.</summary>
        private const double LarghezzaFreccia = 22;

        private static Size Misura(CampoDocumento campo, string testo, double larghezza)
        {
            var carattere = new Typeface(new FontFamily(campo.Carattere), FontStyles.Normal, campo.Grassetto ? FontWeights.Bold : FontWeights.Normal, FontStretches.Normal);
            var riga = new FormattedText(testo, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, carattere, campo.Corpo, Brushes.Black, pixelsPerDip: 1);
            if (larghezza > 0) riga.MaxTextWidth = larghezza;
            return new Size(riga.WidthIncludingTrailingWhitespace, riga.Height);
        }

        // ------------------------------------------------------------------
        // Il modello
        // ------------------------------------------------------------------

        private (ModelliBlueprints.Modello Modello, CartellaExcel Excel) Trova(string blueprints, CancellationToken annullamento)
        {
            var file = ModelliBlueprints.Leggi(blueprints, "*" + _schema.Estensione, annullamento);
            if (file.Count == 0)
                throw new DocumentoException($"Nella cartella Blueprints manca il {_schema.Nome} (Excel {_schema.Estensione}). Copialo in {blueprints} e premi «Riprova».");

            var validi = new List<(ModelliBlueprints.Modello Modello, CartellaExcel Excel)>();
            string? motivo = null;
            foreach (var candidato in file)
            {
                try
                {
                    var excel = new CartellaExcel(candidato.Contenuto);
                    if (_schema.Differenza(excel) is { } differenza) motivo ??= $"{Path.GetFileName(candidato.File)}: {differenza}";
                    else validi.Add((candidato, excel));
                }
                catch (InvalidDataException ex)
                {
                    motivo ??= $"{Path.GetFileName(candidato.File)}: {ex.Message}";
                }
            }

            return validi.Count switch
            {
                1 => validi[0],
                0 => throw new DocumentoException($"In Blueprints non c'è un {_schema.Nome} che il programma sa compilare. {motivo}"),
                _ => throw new DocumentoException($"In Blueprints c'è più di un {_schema.Nome} valido: lascia solo quello in vigore. Trovati: " +
                                                  string.Join(", ", validi.Select(v => Path.GetFileName(v.Modello.File))) + "."),
            };
        }

        private int VoceVuota(CartellaExcel.Menu menu) => Posizione(menu, string.Empty);

        /// <summary>La posizione di una voce nel menu. Ripetuta, vale la prima; una voce che non c'è è un errore, non un vuoto.</summary>
        private int Posizione(CartellaExcel.Menu menu, string voce)
        {
            for (int i = 0; i < menu.Voci.Count; i++)
                if (menu.Voci[i].Trim() == voce.Trim()) return i;
            throw new DocumentoException($"«{_schema.Menu.GetValueOrDefault(menu.Cella, menu.Nome)}»: la voce «{voce}» non è nell'elenco del modello.", [menu.Cella]);
        }

        // ------------------------------------------------------------------
        // Excel
        // ------------------------------------------------------------------

        private sealed record MisuraCampo(Rect Riquadro, string Carattere, double Corpo, bool Grassetto, bool ACapo, int Orizzontale, int Verticale);

        private sealed record Misure(Rect Area, IReadOnlyDictionary<string, MisuraCampo> Campi, IReadOnlyDictionary<string, Rect> Menu,
                                     IReadOnlyDictionary<string, (Rect Riquadro, double Corpo)> Etichette, MisuraTimbro? Timbro);

        /// <summary>Le due celle del timbro sul foglio.</summary>
        /// <param name="Colonna">La colonna in cui comincia il riquadro, da zero, e la sua riga.</param>
        /// <param name="Colonne">Dove comincia ogni colonna del riquadro.</param>
        private sealed record MisuraTimbro(Rect Etichetta, Rect Riquadro, int Colonna, int Riga, IReadOnlyList<double> Colonne, string Carattere, double Corpo, bool Grassetto);

        private byte[] Esporta(dynamic cartella, string temporanea)
        {
            string file = Path.Combine(temporanea, "modulo.pdf");
            // xlTypePDF, qualità di stampa, con le proprietà del documento, area di stampa del modello: come «Esporta» di Excel.
            cartella.Worksheets.Item(_schema.Foglio).ExportAsFixedFormat(0, file, 0, true, false);
            return File.ReadAllBytes(file);
        }

        /// <summary>Dove sta ogni campo sul foglio e con quale carattere si scrive, chiesto a Excel.</summary>
        private Misure Misura(dynamic cartella, (string Etichetta, string Riquadro)? timbro)
        {
            dynamic foglio = cartella.Worksheets.Item(_schema.Foglio);
            var campi = new Dictionary<string, MisuraCampo>();
            foreach (var cella in _schema.Celle)
            {
                dynamic prima = foglio.Range[cella.Id];
                dynamic carattere = prima.Font;
                campi[cella.Id] = new MisuraCampo(Riquadro(foglio, cella.Intervallo), (string)carattere.Name, (double)carattere.Size, (bool)carattere.Bold,
                    (bool)prima.WrapText, (int)prima.HorizontalAlignment, (int)prima.VerticalAlignment);
            }

            var menu = new Dictionary<string, Rect>();
            foreach (dynamic forma in foglio.Shapes)
            {
                if ((int)forma.Type != 8) continue; // msoFormControl
                menu[((string)forma.TopLeftCell.Address).Replace("$", string.Empty)] = new Rect((double)forma.Left, (double)forma.Top, (double)forma.Width, (double)forma.Height);
            }
            var etichette = _schema.Etichette.Keys.ToDictionary(e => e, e => ((Rect)Riquadro(foglio, (string)foglio.Range[e].MergeArea.Address), (double)foglio.Range[e].Font.Size));
            return new Misure(Riquadro(foglio, _schema.AreaDiStampa), campi, menu, etichette, timbro is { } celle ? MisuraDelTimbro(foglio, celle.Etichetta, celle.Riquadro) : null);
        }

        private static MisuraTimbro MisuraDelTimbro(dynamic foglio, string etichetta, string riquadro)
        {
            dynamic celle = foglio.Range[riquadro], carattere = foglio.Range[riquadro.Split(':')[0]].Font;
            var colonne = new List<double>();
            for (int c = 1; c <= (int)celle.Columns.Count; c++) colonne.Add((double)celle.Columns.Item(c).Left);
            return new MisuraTimbro(Riquadro(foglio, etichetta), Riquadro(foglio, riquadro), (int)celle.Column - 1, (int)celle.Row - 1, colonne, (string)carattere.Name, (double)carattere.Size, (bool)carattere.Bold);
        }

        private static Rect Riquadro(dynamic foglio, string intervallo)
        {
            dynamic r = foglio.Range[intervallo];
            return new Rect((double)r.Left, (double)r.Top, (double)r.Width, (double)r.Height);
        }

        // ------------------------------------------------------------------
        // Dal foglio alla pagina
        // ------------------------------------------------------------------

        /// <summary>
        /// Dove Excel ha disegnato l'area di stampa: il primo rettangolo della pagina è il suo ritaglio. Le proporzioni non si
        /// calcolano dalle impostazioni, perché Excel arrotonda le colonne sulla stampante.
        /// </summary>
        private static Rect AreaStampata(byte[] pdf, Size formato)
        {
            using var documento = PdfDocument.Open(pdf);
            var primo = documento.GetPage(1).Operations.OfType<AppendRectangle>().FirstOrDefault()
                        ?? throw new DocumentoException("Il PDF prodotto da Excel non ha la forma attesa.");
            return new Rect((double)primo.LowerLeftX, formato.Height - (double)primo.LowerLeftY - (double)primo.Height, (double)primo.Width, (double)primo.Height);
        }

        /// <summary>Fra il foglio e la pagina: dove comincia l'area di stampa e quanto si rimpicciolisce.</summary>
        private sealed record Proiezione(Rect Area, Rect Pagina)
        {
            public double X => Pagina.Width / Area.Width;
            public double Y => Pagina.Height / Area.Height;
            public Rect SullaPagina(Rect r) => new(Pagina.X + (r.X - Area.X) * X, Pagina.Y + (r.Y - Area.Y) * Y, r.Width * X, r.Height * Y);
            public Rect SulFoglio(Rect r) => new(Area.X + (r.X - Pagina.X) / X, Area.Y + (r.Y - Pagina.Y) / Y, r.Width / X, r.Height / Y);
        }

        private (List<CampoDocumento> Campi, Proiezione Proiezione, double Scala) Campi(CartellaExcel excel, IReadOnlyList<CartellaExcel.Menu> menu, Misure misure, Rect pagina, byte[] pdf)
        {
            var proiezione = new Proiezione(misure.Area, pagina);
            double sy = proiezione.Y;
            Rect SullaPagina(Rect r) => proiezione.SullaPagina(r);

            // La prova che i campi cadono al posto giusto: ogni etichetta del modulo si legge nel riquadro calcolato per la sua cella.
            var lettere = ConfrontoPagine.Lettere(pdf);
            var testi = excel.Celle(_schema.Foglio);
            var proporzioni = new List<double>();
            foreach (var (cella, attesa) in _schema.Etichette)
            {
                string testo = testi.GetValueOrDefault(cella, attesa); // com'è scritta in questo modello
                var (riquadro, corpo) = misure.Etichette[cella];
                if (!ConfrontoPagine.Contiene(lettere, SullaPagina(riquadro), testo))
                    throw new DocumentoException($"La posizione dei campi sul {_schema.Nome} non torna (cella {cella}, «{testo}»): il documento non si può compilare in sicurezza.");
                proporzioni.AddRange(ConfrontoPagine.Dentro(lettere, SullaPagina(riquadro)).Select(l => l.Corpo / corpo));
            }
            // I caratteri seguono lo zoom di stampa e non le proporzioni delle celle, che Excel arrotonda a parte: quanto, lo dicono le etichette.
            proporzioni.Sort();
            double scala = proporzioni[proporzioni.Count / 2];

            var campi = _schema.Celle.Select(c =>
            {
                var m = misure.Campi[c.Id];
                return new CampoDocumento(c.Id, c.Etichetta, c.Tipo, SullaPagina(m.Riquadro))
                {
                    Carattere = m.Carattere,
                    Corpo = m.Corpo * scala,
                    Grassetto = m.Grassetto,
                    ACapo = m.ACapo,
                    Orizzontale = m.Orizzontale switch { -4108 => HorizontalAlignment.Center, -4152 => HorizontalAlignment.Right, _ => HorizontalAlignment.Left },
                    Verticale = m.Verticale switch { -4160 => VerticalAlignment.Top, -4107 => VerticalAlignment.Bottom, _ => VerticalAlignment.Center },
                    Iniziale = c.Esempio ? string.Empty : Ripulisci(testi.GetValueOrDefault(c.Id)),
                    DalProfilo = c.DalProfilo,
                };
            }).ToList();

            campi.AddRange(menu.Select(m => new CampoDocumento(m.Cella, _schema.Menu[m.Cella], TipoCampo.Scelta, SullaPagina(misure.Menu[m.Cella]))
            {
                Carattere = "Segoe UI",
                Corpo = 9 * sy,
                Iniziale = m.Scelta >= 0 && m.Scelta < m.Voci.Count ? m.Voci[m.Scelta].Trim() : string.Empty,
                Scelte = [.. m.Voci.Select(v => v.Trim()).Distinct()],
            }));
            return ([.. campi.OrderBy(c => c.Riquadro.Top).ThenBy(c => c.Riquadro.Left)], proiezione, scala);
        }

        private const string SenzaRiquadro = "accanto a «ISCOT» non c'è il riquadro «Timbro e Firma»";

        /// <summary>Quanto CID e firma stanno lontani dai bordi del riquadro, che sono spessi, in punti sulla pagina.</summary>
        private const double MargineTimbro = 2.5;

        /// <summary>
        /// Il posto per CID e firma: a destra dell'etichetta «Timbro e Firma», che si trova sulla pagina come l'ha disegnata Excel. Se il riquadro
        /// non è quello di ISCOT il modulo si compila lo stesso, ma non si può firmare.
        /// </summary>
        private static (SpazioTimbro? Spazio, string? Problema) Timbro(Misure misure, Proiezione proiezione, double scala, byte[] pdf)
        {
            if (misure.Timbro is not { } m) return (null, FirmaIscot.Rifiuto(SenzaRiquadro).Message);
            var lettere = ConfrontoPagine.Lettere(pdf);
            var riquadro = proiezione.SullaPagina(m.Riquadro);
            try { FirmaIscot.Verifica(lettere, proiezione.SullaPagina(m.Etichetta), riquadro); }
            catch (DocumentoException ex) { return (null, ex.Message); }

            var ultima = ConfrontoPagine.Dentro(lettere, riquadro).MaxBy(l => l.Destra)!;
            var spazio = new SpazioTimbro(Rect.Empty, ultima.Base, m.Carattere, m.Corpo * scala, m.Grassetto);
            double inizio = ultima.Destra + FirmaIscot.Larghezza(spazio, " ");
            return (spazio with
            {
                Libero = new Rect(new Point(inizio, riquadro.Top + MargineTimbro), new Point(riquadro.Right - MargineTimbro, riquadro.Bottom - MargineTimbro)),
                SulFoglio = r =>
                {
                    var sulFoglio = proiezione.SulFoglio(r);
                    int colonna = m.Colonne.Count - 1;
                    while (colonna > 0 && m.Colonne[colonna] > sulFoglio.X) colonna--;
                    return new PostoSulFoglio(m.Colonna + colonna, sulFoglio.X - m.Colonne[colonna], m.Riga, sulFoglio.Y - m.Riquadro.Y, sulFoglio.Width, sulFoglio.Height);
                },
            }, null);
        }

        // ------------------------------------------------------------------
        // Il controllo finale
        // ------------------------------------------------------------------

        internal static void Controlla(ModelloAperto modello, IReadOnlyDictionary<string, string> testi, PosaTimbro? posa, byte[] pdf)
        {
            var lettere = ConfrontoPagine.Lettere(pdf);
            var tagliati = modello.Campi.Where(c => c.Scritto && testi[c.Id].Length > 0 && !ConfrontoPagine.Contiene(lettere, c.Riquadro, testi[c.Id])).ToList();
            if (tagliati.Count > 0)
            {
                throw TogliEmoji(tagliati, testi) ?? new DocumentoException($"Il testo non entra tutto nel riquadro: {string.Join(", ", tagliati.Select(c => c.Etichetta))}. Accorcialo e riprova.",
                    [.. tagliati.Select(c => c.Id)]);
            }

            var (immagine, _, pagine) = ImmaginePdf.Disegna(pdf, ConfrontoPagine.Larghezza);
            var scritti = modello.Campi.Where(c => !c.Scritto || testi[c.Id].Length > 0).Select(c => c.Riquadro);
            int diversi = ConfrontoPagine.PixelDiversi(modello.Pagina, immagine, modello.Formato, scritti.Concat(posa?.Toccati ?? []));
            if (diversi > 0 || pagine != 1)
                throw TogliEmoji(modello.Campi, testi) ?? new DocumentoException($"Il PDF non è identico al modello fuori dai campi compilati ({diversi} punti diversi): non è stato salvato.");
            if (posa is not null) FirmaIscot.Controlla(modello, posa, pdf, immagine);
        }

        /// <summary>
        /// Perché un documento con un'emoji è stato rifiutato: Excel la scrive con un altro carattere, più alto, che può allargare la riga e spostare il
        /// resto del modulo. Null se in quei campi non ce n'è.
        /// </summary>
        private static DocumentoException? TogliEmoji(IEnumerable<CampoDocumento> campi, IReadOnlyDictionary<string, string> testi)
        {
            var conEmoji = campi.Where(c => c.Scritto && Emoji().IsMatch(testi[c.Id])).ToList();
            return conEmoji.Count == 0 ? null : new DocumentoException(
                $"Togli l'emoji da {string.Join(" e da ", conEmoji.Select(c => $"«{c.Etichetta}»"))} e riprova: il modulo non resterebbe identico al modello, e non è stato salvato.", [.. conEmoji.Select(c => c.Id)]);
        }

        /// <summary>Le faccine e gli altri simboli a colori, compresi quelli che c'erano già prima (☎, ⚠, ✅).</summary>
        [GeneratedRegex(@"[\uD83C-\uD83E][\uDC00-\uDFFF]|[\u2300-\u23FF\u2600-\u27BF\u2B00-\u2BFF]")]
        private static partial Regex Emoji();

        private static string Ripulisci(string? testo) => TestoIncollato.PerCella(testo ?? string.Empty).Trim().Normalize();
    }
}
