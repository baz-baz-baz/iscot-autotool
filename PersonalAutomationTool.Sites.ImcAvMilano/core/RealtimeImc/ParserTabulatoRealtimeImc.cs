using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;

namespace PersonalAutomationTool.Sites.ImcAvMilano.Core.RealtimeImc
{
    /// <summary>Il PDF si apre, ma non contiene le tabelle del tabulato: non è un problema di lettura e riprovare non serve.</summary>
    public sealed class TabulatoNonRiconosciutoException(string messaggio) : Exception(messaggio);

    /// <summary>
    /// Estrae le righe dal tabulato <c>REALTIME IMC AV Milano.pdf</c> (§6.1-quinquagies-sexies di
    /// PROJECT_MEMORY.md).
    ///
    /// <para>
    /// <b>Il file è un foglio Excel esportato in PDF.</b> Il testo è nativo (nessuna scansione), ma senza
    /// struttura: ogni cella è un frammento posizionato sulla pagina. Le tabelle si ricostruiscono dalla
    /// geometria:
    /// </para>
    /// <list type="number">
    /// <item>le intestazioni (<c>SERV</c>, <c>ETR</c>, <c>IN PREV</c>…) individuano le due tabelle di destra
    /// — "ingressi", riconosciuta da IN PREV / IN REAL, e "uscite", da OUT / OUT REAL. Le etichette su due
    /// righe (<c>IN</c> sopra <c>PREV</c>) si uniscono perché sono una sopra l'altra;</item>
    /// <item>i confini delle colonne sono le linee verticali della griglia che attraversano l'intestazione. Se
    /// la griglia manca, si ripiega sul punto medio fra due intestazioni vicine (meno preciso: un testo
    /// allineato a sinistra può finire nella colonna precedente);</item>
    /// <item>ogni carattere sotto l'intestazione va nella colonna che contiene il suo centro, e nella riga
    /// della sua linea di base. Si lavora sui caratteri e non sulle parole già composte, così due celle
    /// vicine non possono fondersi in una parola sola;</item>
    /// <item>le fasce "TAGLI DA SERVIZIO" e "ULTERIORI USCITE" aprono la seconda parte di ogni tabella.</item>
    /// </list>
    ///
    /// <para>
    /// Tutto ciò che sta fuori dalle due tabelle — lo schema dei binari a sinistra, gli avvisi in alto, le
    /// celle nascoste — viene ignorato per costruzione.
    /// </para>
    /// </summary>
    public static partial class ParserTabulatoRealtimeImc
    {
        /// <summary>Un carattere sulla pagina, nelle coordinate del PDF (origine in basso a sinistra).</summary>
        /// <param name="Colore">"#RRGGBB" se il testo non è nero, altrimenti <see langword="null"/>.</param>
        internal readonly record struct Lettera(string Valore, double Sinistra, double Destra, double Base, double Dimensione, string? Colore = null)
        {
            public double CentroX => (Sinistra + Destra) / 2;
            public bool Spazio => string.IsNullOrWhiteSpace(Valore);
        }

        /// <summary>Una linea verticale della griglia.</summary>
        internal readonly record struct LineaVerticale(double X, double Inizio, double Fine);

        /// <summary>Un rettangolo pieno colorato (lo sfondo di una cella o di una riga), nell'ordine in cui è disegnato.</summary>
        internal readonly record struct Riempimento(double Sinistra, double Basso, double Destra, double Alto, string Colore)
        {
            public bool Contiene(double x, double y) => x >= Sinistra && x <= Destra && y >= Basso && y <= Alto;
        }

        /// <summary>Ciò che serve di una pagina: larghezza, caratteri orizzontali, linee verticali e sfondi colorati.</summary>
        internal sealed record Pagina(double Larghezza, IReadOnlyList<Lettera> Lettere, IReadOnlyList<LineaVerticale> Linee,
            IReadOnlyList<Riempimento>? Riempimenti = null)
        {
            public IReadOnlyList<Riempimento> Sfondi => Riempimenti ?? [];
        }

        private sealed record Parola(string Testo, double Sinistra, double Destra, double Base, double Dimensione)
        {
            public double CentroX => (Sinistra + Destra) / 2;
        }

        private sealed record Colonna(string Etichetta, string Chiave, double Sinistra, double Destra);

        private sealed record Tabella(bool Ingressi, IReadOnlyList<Colonna> Colonne, double BaseIntestazione, double Fondo);

        private const string ChiaveServizio = "SERV";
        private const string ChiaveMateriale = "ETR";

        /// <summary>Le parole che possono comparire in un'intestazione, già ridotte a sole lettere maiuscole.</summary>
        private static readonly HashSet<string> TokenIntestazione =
            ["SERV", "ETR", "IN", "PREV", "REAL", "VIS", "BIN", "NOTE", "PDM", "OUT", "CLE", "PER"];

        /// <summary>
        /// Legge il PDF (già in memoria: il file su disco è chiuso) e ne estrae le righe.
        /// </summary>
        /// <exception cref="TabulatoNonRiconosciutoException">Il PDF si apre ma non contiene le tabelle.</exception>
        /// <remarks>Un PDF troncato o danneggiato fa lanciare a PdfPig le sue eccezioni: per chi legge un file
        /// ancora in scrittura sono il segnale di riprovare.</remarks>
        public static ContenutoTabulatoRealtimeImc Interpreta(byte[] pdf)
        {
            ArgumentNullException.ThrowIfNull(pdf);

            using var documento = PdfDocument.Open(pdf);
            var pagine = new List<Pagina>();
            foreach (var pagina in documento.GetPages())
                pagine.Add(new Pagina(pagina.Width, Lettere(pagina), Linee(pagina), Riempimenti(pagina)));

            return Interpreta(pagine);
        }

        /// <summary>La ricostruzione vera e propria, separata da PdfPig.</summary>
        internal static ContenutoTabulatoRealtimeImc Interpreta(IEnumerable<Pagina> pagine)
        {
            var righe = new List<RigaTabulatoRealtimeImc>();
            var annotazioni = new List<string>();
            int tabelle = 0;

            foreach (var pagina in pagine)
            {
                var parole = Parole(pagina.Lettere, pagina.Linee);
                foreach (var tabella in TrovaTabelle(parole, pagina))
                {
                    tabelle++;
                    LeggiTabella(tabella, pagina, righe, annotazioni);
                }
            }

            if (tabelle == 0)
                throw new TabulatoNonRiconosciutoException(
                    "Il PDF non contiene le tabelle del tabulato: intestazioni SERV ed ETR non trovate.");

            return new ContenutoTabulatoRealtimeImc(righe, annotazioni);
        }

        // ── Estrazione da PdfPig ─────────────────────────────────────────────────

        private static List<Lettera> Lettere(Page pagina)
        {
            var lettere = new List<Lettera>(pagina.Letters.Count);
            foreach (var lettera in pagina.Letters)
            {
                // Le etichette verticali dello schema dei binari ("MAV 1", "FAP") non servono e, ruotate,
                // non hanno una linea di base orizzontale con cui raggrupparle.
                if (lettera.TextOrientation != TextOrientation.Horizontal) continue;

                double sinistra = Math.Min(lettera.StartBaseLine.X, lettera.EndBaseLine.X);
                double destra = Math.Max(lettera.StartBaseLine.X, lettera.EndBaseLine.X);
                if (destra - sinistra < 0.01) destra = sinistra + Math.Max(lettera.Width, 0.01);

                double dimensione = lettera.PointSize > 0 ? lettera.PointSize : lettera.BoundingBox.Height;
                string? colore = Esadecimale(lettera.Color);
                lettere.Add(new Lettera(lettera.Value, sinistra, destra, lettera.StartBaseLine.Y, dimensione,
                    colore == Nero ? null : colore));
            }
            return lettere;
        }

        private const string Nero = "#000000";
        private const string Bianco = "#FFFFFF";

        /// <summary>
        /// Gli sfondi: rettangoli pieni abbastanza grandi da essere una cella (i bordi della griglia sono
        /// rettangoli pieni sottilissimi), anche bianchi perché uno bianco disegnato sopra un colore lo copre.
        /// Nell'ordine di disegno: l'ultimo che copre un punto è quello visibile.
        /// </summary>
        private static List<Riempimento> Riempimenti(Page pagina)
        {
            var riempimenti = new List<Riempimento>();
            foreach (var percorso in pagina.Paths)
            {
                if (!percorso.IsFilled) continue;
                string? colore = Esadecimale(percorso.FillColor);
                if (colore is null) continue;

                foreach (var tratto in percorso)
                {
                    if (tratto.GetBoundingRectangle() is not { } r || r.Width < 2 || r.Height < 2) continue;
                    riempimenti.Add(new Riempimento(r.Left, r.Bottom, r.Right, r.Top, colore));
                }
            }
            return riempimenti;
        }

        /// <summary>"#RRGGBB" di un colore del PDF (anche grigio o CMYK); <see langword="null"/> se non convertibile (es. un motivo).</summary>
        private static string? Esadecimale(UglyToad.PdfPig.Graphics.Colors.IColor? colore)
        {
            if (colore is null) return null;
            try
            {
                var (r, g, b) = colore.ToRGBValues();
                return $"#{Componente(r):X2}{Componente(g):X2}{Componente(b):X2}";
            }
            catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException or ArgumentException)
            {
                return null;
            }

            static int Componente(double valore) => (int)Math.Round(Math.Clamp(valore, 0, 1) * 255);
        }

        private static List<LineaVerticale> Linee(Page pagina)
        {
            var linee = new List<LineaVerticale>();
            foreach (var percorso in pagina.Paths)
            {
                foreach (var tratto in percorso)
                {
                    var rettangolo = tratto.GetBoundingRectangle();
                    if (rettangolo is not { } r) continue;

                    // Un bordo di cella: un tratto (o un rettangolo pieno) alto e sottilissimo.
                    if (r.Width < 1.5 && r.Height > 3)
                        linee.Add(new LineaVerticale((r.Left + r.Right) / 2, r.Bottom, r.Top));
                }
            }
            return linee;
        }

        // ── Parole e intestazioni ────────────────────────────────────────────────

        /// <summary>
        /// Compone le parole: caratteri sulla stessa linea di base, consecutivi, senza uno spazio, un vuoto
        /// visibile o un bordo di cella fra loro. Servono solo a trovare le intestazioni: due etichette in celle
        /// vicine ("PREV" e "REAL") possono quasi toccarsi, ma la linea della griglia le separa sempre.
        /// </summary>
        private static List<Parola> Parole(IReadOnlyList<Lettera> lettere, IReadOnlyList<LineaVerticale> linee)
        {
            var parole = new List<Parola>();
            foreach (var linea in RaggruppaPerBase(lettere, tolleranza: 1.0))
                parole.AddRange(ComponiParole(linea.OrderBy(l => l.Sinistra), linee));
            return parole;
        }

        /// <summary>Un bordo di cella verticale passa fra i due caratteri, all'altezza della loro linea di base.</summary>
        private static bool BordoFra(Lettera precedente, Lettera lettera, IReadOnlyList<LineaVerticale> linee)
        {
            foreach (var linea in linee)
            {
                if (linea.X > precedente.CentroX && linea.X < lettera.CentroX &&
                    linea.Inizio <= lettera.Base && linea.Fine >= lettera.Base)
                    return true;
            }
            return false;
        }

        /// <summary>Raggruppa i caratteri per linea di base, dall'alto in basso.</summary>
        private static List<List<Lettera>> RaggruppaPerBase(IEnumerable<Lettera> lettere, double tolleranza)
        {
            var linee = new List<List<Lettera>>();
            double ancora = double.NaN;
            foreach (var lettera in lettere.OrderByDescending(l => l.Base))
            {
                if (double.IsNaN(ancora) || ancora - lettera.Base > tolleranza)
                {
                    linee.Add([]);
                    ancora = lettera.Base;
                }
                linee[^1].Add(lettera);
            }
            return linee;
        }

        /// <param name="bordi">Se indicati, anche un bordo di cella chiude la parola (solo per le intestazioni).</param>
        private static IEnumerable<Parola> ComponiParole(IEnumerable<Lettera> ordinate, IReadOnlyList<LineaVerticale>? bordi = null)
        {
            var testo = new StringBuilder();
            Lettera? prima = null, ultima = null;

            foreach (var lettera in ordinate)
            {
                // Una parola finisce a uno spazio scritto nel PDF, oppure a un vuoto visibile fra due caratteri.
                bool separa = lettera.Spazio ||
                              (ultima is { } precedente &&
                               (lettera.Sinistra - precedente.Destra > 0.35 * Math.Max(lettera.Dimensione, 1) ||
                                (bordi is not null && BordoFra(precedente, lettera, bordi))));
                if (separa && prima is { } inizio && ultima is { } fine)
                {
                    yield return new Parola(testo.ToString(), inizio.Sinistra, fine.Destra, inizio.Base, inizio.Dimensione);
                    testo.Clear();
                    prima = null;
                    ultima = null;
                }

                if (lettera.Spazio) continue;

                prima ??= lettera;
                testo.Append(lettera.Valore);
                ultima = lettera;
            }

            if (prima is { } p && ultima is { } u)
                yield return new Parola(testo.ToString(), p.Sinistra, u.Destra, p.Base, p.Dimensione);
        }

        /// <summary>Solo lettere, maiuscole: "C.LE" → "CLE", "IN PREV" → "INPREV".</summary>
        private static string Chiave(string testo)
        {
            var sb = new StringBuilder(testo.Length);
            foreach (char c in testo)
                if (char.IsLetter(c)) sb.Append(char.ToUpperInvariant(c));
            return sb.ToString();
        }

        private static IEnumerable<Tabella> TrovaTabelle(List<Parola> parole, Pagina pagina)
        {
            var intestazioniServizio = parole.Where(p => Chiave(p.Testo) == ChiaveServizio).OrderBy(p => p.Sinistra).ToList();

            for (int i = 0; i < intestazioniServizio.Count; i++)
            {
                var serv = intestazioniServizio[i];
                double sinistra = serv.Sinistra - 3;
                double tolleranza = Math.Max(4, 1.2 * serv.Dimensione);

                // La tabella finisce dove inizia quella accanto, cioè al SERV successivo sulla stessa riga delle
                // intestazioni. Un "serv." scritto nei dati (una nota, la fascia "TAGLI DA SERVIZIO" spezzata da un
                // bordo) ha la stessa chiave ma sta su un'altra riga: non deve tagliare la tabella.
                var accanto = intestazioniServizio.Skip(i + 1).FirstOrDefault(p => Math.Abs(p.Base - serv.Base) <= tolleranza);
                double destra = accanto is not null ? accanto.Sinistra - 3 : pagina.Larghezza;

                var parti = parole
                    .Where(p => p.CentroX >= sinistra && p.CentroX < destra &&
                                Math.Abs(p.Base - serv.Base) <= tolleranza &&
                                TokenIntestazione.Contains(Chiave(p.Testo)))
                    .ToList();

                var etichette = Impila(parti);
                var chiavi = etichette.Select(e => Chiave(e.Testo)).ToHashSet();
                if (!chiavi.Contains(ChiaveServizio) || !chiavi.Contains(ChiaveMateriale)) continue;

                bool ingressi = chiavi.Contains("INPREV") || chiavi.Contains("INREAL");
                bool uscite = chiavi.Contains("OUT") || chiavi.Contains("OUTREAL");
                if (ingressi == uscite) continue; // né l'una né l'altra, o entrambe: non è una tabella nota

                var colonne = Colonne(etichette, sinistra, destra, pagina.Linee);
                double baseIntestazione = parti.Min(p => p.Base);
                double fondo = FondoTabella(colonne, baseIntestazione, pagina.Linee);
                yield return new Tabella(ingressi, colonne, baseIntestazione, fondo);
            }
        }

        /// <summary>
        /// Unisce le parole dell'intestazione che stanno una sopra l'altra ("IN" sopra "PREV" → "IN PREV"),
        /// da sinistra a destra.
        /// </summary>
        private static List<Parola> Impila(List<Parola> parti)
        {
            var gruppi = new List<List<Parola>>();
            foreach (var parola in parti.OrderBy(p => p.CentroX))
            {
                var ultimo = gruppi.Count > 0 ? gruppi[^1] : null;
                if (ultimo != null && ultimo.Any(p => parola.Sinistra < p.Destra - 0.5 && p.Sinistra < parola.Destra - 0.5))
                    ultimo.Add(parola);
                else
                    gruppi.Add([parola]);
            }

            return gruppi
                .Select(g => new Parola(
                    string.Join(' ', g.OrderByDescending(p => p.Base).Select(p => p.Testo)),
                    g.Min(p => p.Sinistra), g.Max(p => p.Destra), g.Min(p => p.Base), g.Max(p => p.Dimensione)))
                .ToList();
        }

        /// <summary>
        /// Confini delle colonne: le linee verticali della griglia più vicine a ogni intestazione, a
        /// sinistra e a destra, purché attraversino la riga dell'intestazione. Senza linee, il punto medio
        /// fra due intestazioni vicine.
        /// </summary>
        private static List<Colonna> Colonne(List<Parola> etichette, double sinistraTabella, double destraTabella, IReadOnlyList<LineaVerticale> linee)
        {
            double baseIntestazione = etichette.Average(e => e.Base);
            var bordi = linee
                .Where(l => l.Inizio - 1 <= baseIntestazione && l.Fine + 1 >= baseIntestazione &&
                            l.X >= sinistraTabella - 3 && l.X <= destraTabella + 3)
                .Select(l => l.X)
                .OrderBy(x => x)
                .ToList();

            var colonne = new List<Colonna>(etichette.Count);
            for (int i = 0; i < etichette.Count; i++)
            {
                var etichetta = etichette[i];
                double centro = etichetta.CentroX;

                double medioSinistra = i == 0 ? sinistraTabella : (etichette[i - 1].CentroX + centro) / 2;
                double medioDestra = i == etichette.Count - 1 ? destraTabella : (centro + etichette[i + 1].CentroX) / 2;

                // Il bordo deve stare fra l'intestazione e quella accanto: una linea oltre l'intestazione vicina
                // appartiene a un'altra colonna.
                double limiteSinistra = i == 0 ? sinistraTabella - 3 : etichette[i - 1].CentroX;
                double limiteDestra = i == etichette.Count - 1 ? destraTabella + 3 : etichette[i + 1].CentroX;
                double? bordoSinistro = bordi.Where(x => x <= etichetta.Sinistra && x >= limiteSinistra).Cast<double?>().LastOrDefault();
                double? bordoDestro = bordi.Where(x => x >= etichetta.Destra && x <= limiteDestra).Cast<double?>().FirstOrDefault();

                colonne.Add(new Colonna(etichetta.Testo, Chiave(etichetta.Testo),
                    bordoSinistro ?? medioSinistra, bordoDestro ?? medioDestra));
            }
            return colonne;
        }

        /// <summary>
        /// Il fondo della griglia sotto la tabella: il punto più basso del suo bordo sinistro. Excel lo
        /// disegna a pezzi e lo interrompe sulle fasce come "TAGLI DA SERVIZIO", quindi si guardano tutti i
        /// tratti, non solo quello dell'intestazione. Senza griglia, il fondo della pagina.
        /// </summary>
        private static double FondoTabella(List<Colonna> colonne, double baseIntestazione, IReadOnlyList<LineaVerticale> linee)
        {
            double sinistra = colonne[0].Sinistra;
            var tratti = linee.Where(l => Math.Abs(l.X - sinistra) < 1.2 && l.Inizio < baseIntestazione).ToList();
            return tratti.Count > 0 ? tratti.Min(l => l.Inizio) - 1 : double.NegativeInfinity;
        }

        // ── Righe ────────────────────────────────────────────────────────────────

        private static void LeggiTabella(Tabella tabella, Pagina pagina,
            List<RigaTabulatoRealtimeImc> righe, List<string> annotazioni)
        {
            double sinistra = tabella.Colonne[0].Sinistra;
            double destra = tabella.Colonne[^1].Destra;

            var corpo = pagina.Lettere.Where(l =>
                l.CentroX >= sinistra && l.CentroX < destra &&
                l.Base < tabella.BaseIntestazione - 2 && l.Base > tabella.Fondo);

            var sezione = tabella.Ingressi ? SezioneTabulato.Ingressi : SezioneTabulato.Uscite;

            // Le celle della stessa riga hanno basi che differiscono di un punto (grassetto, corpi diversi);
            // due righe distano circa 11 punti.
            foreach (var linea in RaggruppaPerBase(corpo, tolleranza: 3.0))
            {
                var celle = new Dictionary<string, string>();
                var coloriTesto = new Dictionary<string, string>();
                var celleTesto = new List<(Colonna Colonna, string Testo)>();
                foreach (var colonna in tabella.Colonne)
                {
                    var nellaCella = linea.Where(l => l.CentroX >= colonna.Sinistra && l.CentroX < colonna.Destra).OrderBy(l => l.Sinistra).ToList();
                    string testo = Compatta(string.Join(' ', ComponiParole(nellaCella).Select(p => p.Testo)));
                    if (testo.Length == 0) continue;
                    celle[colonna.Etichetta] = testo;
                    celleTesto.Add((colonna, testo));

                    // Testo tutto di un colore che non è il nero (es. un orario in rosso).
                    var colori = nellaCella.Where(l => !l.Spazio).Select(l => l.Colore).Distinct().ToList();
                    if (colori is [{ } colore]) coloriTesto[colonna.Etichetta] = colore;
                }

                if (celleTesto.Count == 0) continue;

                string chiaveRiga = Chiave(string.Concat(celleTesto.Select(c => c.Testo)));
                if (chiaveRiga.Contains("TAGLIDASERVIZI", StringComparison.Ordinal))
                {
                    sezione = SezioneTabulato.TagliDaServizio;
                    continue;
                }
                if (chiaveRiga.Contains("ULTERIORIUSCITE", StringComparison.Ordinal))
                {
                    sezione = SezioneTabulato.UlterioriUscite;
                    continue;
                }

                // Righe di soli trattini: segnaposto del foglio.
                if (celleTesto.All(c => c.Testo.All(ch => ch is '-' or '–' or ' '))) continue;

                string? servizio = Cella(tabella, celle, "SERV");
                string? materialeTesto = Cella(tabella, celle, "ETR");
                var materiale = MaterialeRotabile.Interpreta(materialeTesto);

                if ((servizio is null || !NumeroServizio().IsMatch(servizio)) && materiale is null)
                {
                    annotazioni.Add(TestoAnnotazione(linea));
                    continue;
                }

                var riga = CreaRiga(tabella, sezione, celle, servizio, materialeTesto, materiale);
                string? sfondo = SfondoRiga(tabella, linea, pagina.Sfondi);
                bool sfondiLeggibili = pagina.Sfondi.Count > 0;
                righe.Add(riga with
                {
                    Sfondo = sfondo,
                    FlottaIndicata = FlottaDaSfondo(sfondo, materiale, sfondiLeggibili),
                    Conclusa = RigaConclusa(sfondo, riga.Stato, sfondiLeggibili),
                    TestoColorato = coloriTesto,
                });
            }
        }

        /// <summary>
        /// Grigia oppure con l'orario reale scritto → conclusa. Altrimenti aperta, se gli sfondi si leggono; se non si
        /// leggono, un grigio non si vedrebbe e non si può dire.
        /// </summary>
        private static bool? RigaConclusa(string? sfondo, StatoMovimento stato, bool sfondiLeggibili)
        {
            if (sfondo == RigaTabulatoRealtimeImc.SfondoConclusa || stato is StatoMovimento.Arrivato or StatoMovimento.Uscito)
                return true;
            return sfondiLeggibili ? false : null;
        }

        /// <summary>
        /// La flotta dello sfondo, se credibile. Il bianco vale ETR500 solo se nella pagina si legge almeno un
        /// riempimento (le intestazioni sono grigie): un PDF stampato senza sfondi renderebbe "bianche" tutte le
        /// righe. Un colore che contraddice il materiale scritto (una riga bianca con un 700) non dice nulla.
        /// </summary>
        private static FlottaTabulato? FlottaDaSfondo(string? sfondo, MaterialeRotabile? materiale, bool sfondiLeggibili)
        {
            if (sfondo is null && !sfondiLeggibili) return null;
            var flotta = FlottaTabulatoEstensioni.DaSfondo(sfondo);
            return flotta is { } f && materiale is not null && f.Chiave() != materiale.Flotta ? null : flotta;
        }

        /// <summary>
        /// Il colore visibile dietro la prima cella della riga, poco sopra la linea di base; <see langword="null"/>
        /// se bianco o assente. Il foglio colora la riga intera, quindi una cella basta.
        /// </summary>
        private static string? SfondoRiga(Tabella tabella, List<Lettera> linea, IReadOnlyList<Riempimento> sfondi)
        {
            var prima = tabella.Colonne[0];
            double x = (prima.Sinistra + prima.Destra) / 2;
            double y = linea.Average(l => l.Base) + 0.35 * linea.Max(l => l.Dimensione);

            for (int i = sfondi.Count - 1; i >= 0; i--)
            {
                if (sfondi[i].Contiene(x, y))
                    return sfondi[i].Colore == Bianco ? null : sfondi[i].Colore;
            }
            return null;
        }

        private static RigaTabulatoRealtimeImc CreaRiga(Tabella tabella, SezioneTabulato sezione, Dictionary<string, string> celle,
            string? servizio, string? materialeTesto, MaterialeRotabile? materiale)
        {
            string? reale = Cella(tabella, celle, tabella.Ingressi ? "INREAL" : "OUTREAL");
            bool avvenuto = reale is not null && reale.Any(char.IsLetterOrDigit);

            return new RigaTabulatoRealtimeImc
            {
                Sezione = sezione,
                Stato = tabella.Ingressi
                    ? (avvenuto ? StatoMovimento.Arrivato : StatoMovimento.InArrivo)
                    : (avvenuto ? StatoMovimento.Uscito : StatoMovimento.InUscita),
                Servizio = servizio,
                MaterialeTesto = materialeTesto,
                Materiale = materiale,
                Visita = Cella(tabella, celle, "VIS"),
                Binario = Cella(tabella, celle, "BIN"),
                Destinazione = Cella(tabella, celle, "PER"),
                Note = Cella(tabella, celle, "NOTE"),
                IngressoPrevisto = Orario(tabella, celle, "INPREV"),
                IngressoReale = Orario(tabella, celle, "INREAL"),
                OrarioPdm = Orario(tabella, celle, "PDM"),
                UscitaPrevista = Orario(tabella, celle, "OUT"),
                UscitaReale = Orario(tabella, celle, "OUTREAL"),
                OrarioCentrale = Orario(tabella, celle, "CLE"),
                Celle = celle,
            };
        }

        private static string? Cella(Tabella tabella, Dictionary<string, string> celle, string chiave)
        {
            var colonna = tabella.Colonne.FirstOrDefault(c => c.Chiave == chiave);
            return colonna is not null && celle.TryGetValue(colonna.Etichetta, out var testo) ? testo : null;
        }

        private static TimeOnly? Orario(Tabella tabella, Dictionary<string, string> celle, string chiave) =>
            RigaTabulatoRealtimeImc.InterpretaOrario(Cella(tabella, celle, chiave));

        /// <summary>
        /// Il testo di una riga che non è un servizio, letto per intero e non colonna per colonna: queste
        /// righe usano celle unite che attraversano più colonne (es. un elenco di numeri sotto OUT REAL e
        /// C.LE), e dividerle sui confini delle colonne spezzerebbe le parole. I blocchi di testo lontani
        /// fra loro sono separati da " · ".
        /// </summary>
        private static string TestoAnnotazione(List<Lettera> riga)
        {
            var parole = ComponiParole(riga.OrderBy(l => l.Sinistra)).ToList();
            var testo = new StringBuilder();
            for (int i = 0; i < parole.Count; i++)
            {
                if (i > 0)
                    testo.Append(parole[i].Sinistra - parole[i - 1].Destra > 1.5 * Math.Max(parole[i].Dimensione, 1) ? " · " : " ");
                testo.Append(parole[i].Testo);
            }
            return testo.ToString();
        }

        private static string Compatta(string testo) => Spazi().Replace(testo, " ").Trim();

        [GeneratedRegex(@"^-?\d{3,6}$")]
        private static partial Regex NumeroServizio();

        [GeneratedRegex(@"\s+")]
        private static partial Regex Spazi();
    }
}
