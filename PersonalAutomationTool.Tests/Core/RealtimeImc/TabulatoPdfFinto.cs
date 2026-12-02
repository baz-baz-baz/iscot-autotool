using System;
using System.Collections.Generic;
using System.IO;
using PdfSharp.Drawing;
using PdfSharp.Fonts;
using PdfSharp.Pdf;

namespace PersonalAutomationTool.Tests.Core.RealtimeImc
{
    /// <summary>
    /// Genera un PDF con la stessa impaginazione del tabulato "REALTIME IMC AV Milano.pdf" reale (foglio Excel
    /// esportato): stesse coordinate delle colonne, intestazioni su una o due righe, griglia verticale, righe
    /// ogni 11,6 punti. I valori sono inventati: il file reale è un documento aziendale e non va nel
    /// repository (pubblico).
    /// </summary>
    internal sealed class TabulatoPdfFinto
    {
        private const double AltezzaPagina = 595.2;
        private const double LarghezzaPagina = 841.68;
        private const double PrimaRiga = 442.1;
        private const double PassoRiga = 11.6;
        private const double CimaGriglia = 463.1;
        private const double FondoGriglia = 108.7;

        /// <summary>Etichetta ("IN|PREV" = due righe) e bordi della cella, come nel file reale.</summary>
        internal static readonly (string Etichetta, double Sinistra, double Destra)[] ColonneIngressi =
        [
            ("SERV", 455, 474), ("ETR", 474, 500), ("IN|PREV", 500, 516), ("IN|REAL", 516, 533),
            ("VIS", 533, 545), ("BIN", 545, 564), ("NOTE", 564, 616),
        ];

        internal static readonly (string Etichetta, double Sinistra, double Destra)[] ColonneUscite =
        [
            ("SERV", 618, 637), ("ETR", 637, 663), ("PDM", 663, 680), ("OUT", 680, 696), ("OUT|REAL", 696, 712),
            ("C.LE", 712, 727), ("BIN", 727, 746), ("PER", 746, 767), ("NOTE", 767, 820),
        ];

        private sealed class Riga(string[]? celle, string? fascia, (int Da, int A, string Testo)[]? unite)
        {
            public string[]? Celle { get; } = celle;
            public string? Fascia { get; } = fascia;
            public (int Da, int A, string Testo)[]? Unite { get; } = unite;
            public string? Sfondo { get; set; }
            public Dictionary<int, string> ColoriTesto { get; } = [];
        }

        private Riga? _ultima;
        private readonly List<Riga> _ingressi = [];
        private readonly List<Riga> _uscite = [];
        private readonly List<(double X, double Base, string Testo)> _liberi = [];

        /// <summary>Disegnare le linee verticali della griglia (Excel le esporta sempre).</summary>
        public bool Griglia { get; init; } = true;

        /// <summary>Note allineate a sinistra nella cella invece che centrate: mettono alla prova i confini delle colonne.</summary>
        public bool NoteASinistra { get; init; } = true;

        /// <summary>Corpo delle intestazioni; più grande del reale fa toccare "PREV" e "REAL" in celle vicine.</summary>
        public double CorpoIntestazioni { get; init; } = 4.8;

        /// <summary>Una riga degli ingressi: SERV, ETR, IN PREV, IN REAL, VIS, BIN, NOTE ("" = cella vuota).</summary>
        public TabulatoPdfFinto Ingresso(params string[] celle) => Aggiungi(_ingressi, new Riga(celle, null, null));

        /// <summary>Una riga delle uscite: SERV, ETR, PDM, OUT, OUT REAL, C.LE, BIN, PER, NOTE.</summary>
        public TabulatoPdfFinto Uscita(params string[] celle) => Aggiungi(_uscite, new Riga(celle, null, null));

        /// <summary>Fascia su tutta la larghezza degli ingressi (es. "TAGLI DA SERVIZIO").</summary>
        public TabulatoPdfFinto FasciaIngressi(string testo) => Aggiungi(_ingressi, new Riga(null, testo, null));

        /// <summary>Fascia su tutta la larghezza delle uscite (es. "ULTERIORI USCITE").</summary>
        public TabulatoPdfFinto FasciaUscite(string testo) => Aggiungi(_uscite, new Riga(null, testo, null));

        /// <summary>Riga delle uscite fatta di celle unite: ogni testo è centrato fra la colonna Da e la colonna A.</summary>
        public TabulatoPdfFinto UscitaUnita(params (int Da, int A, string Testo)[] celle) => Aggiungi(_uscite, new Riga(null, null, celle));

        /// <summary>Testo fuori dalle tabelle (schema dei binari, avvisi), alla stessa altezza della riga indicata.</summary>
        public TabulatoPdfFinto TestoLibero(double x, int riga, string testo)
        {
            _liberi.Add((x, PrimaRiga - riga * PassoRiga, testo));
            return this;
        }

        /// <summary>Sfondo ("#RRGGBB") dell'ultima riga aggiunta, su tutta la larghezza della tabella come nel foglio reale.</summary>
        public TabulatoPdfFinto ConSfondo(string colore)
        {
            (_ultima ?? throw new InvalidOperationException("Nessuna riga a cui dare lo sfondo.")).Sfondo = colore;
            return this;
        }

        /// <summary>Testo della cella <paramref name="colonna"/> (0 = SERV) dell'ultima riga aggiunta in un colore diverso dal nero.</summary>
        public TabulatoPdfFinto ConTestoColorato(int colonna, string colore)
        {
            (_ultima ?? throw new InvalidOperationException("Nessuna riga da colorare.")).ColoriTesto[colonna] = colore;
            return this;
        }

        private TabulatoPdfFinto Aggiungi(List<Riga> righe, Riga riga)
        {
            righe.Add(riga);
            _ultima = riga;
            return this;
        }

        private static XColor Colore(string esadecimale) => XColor.FromArgb(
            Convert.ToInt32(esadecimale[1..3], 16), Convert.ToInt32(esadecimale[3..5], 16), Convert.ToInt32(esadecimale[5..7], 16));

        public byte[] Crea()
        {
            AbilitaFont();

            using var documento = new PdfDocument();
            var pagina = documento.AddPage();
            pagina.Width = XUnit.FromPoint(LarghezzaPagina);
            pagina.Height = XUnit.FromPoint(AltezzaPagina);

            using (var g = XGraphics.FromPdfPage(pagina))
            {
                // Corpi del file reale: "SERV" largo 13 punti, "10-MAV3" che sta nei 19 punti della cella BIN.
                var titolo = new XFont("Arial", 14, XFontStyleEx.Bold);
                var intestazione = new XFont("Arial", CorpoIntestazioni, XFontStyleEx.Bold);
                var dati = new XFont("Arial", 4.5);

                Scrivi(g, titolo, 293, 470, "REAL TIME IMC AV MILANO");

                DisegnaTabella(g, ColonneIngressi, _ingressi, intestazione, dati);
                DisegnaTabella(g, ColonneUscite, _uscite, intestazione, dati);

                foreach (var (x, @base, testo) in _liberi)
                    Scrivi(g, dati, x, @base, testo);
            }

            using var flusso = new MemoryStream();
            documento.Save(flusso, closeStream: false);
            return flusso.ToArray();
        }

        private void DisegnaTabella(XGraphics g, (string Etichetta, double Sinistra, double Destra)[] colonne,
            List<Riga> righe, XFont intestazione, XFont dati)
        {
            foreach (var (etichetta, sinistra, destra) in colonne)
            {
                string[] parti = etichetta.Split('|');
                if (parti.Length == 2)
                {
                    Centra(g, intestazione, sinistra, destra, 457.4, parti[0]);
                    Centra(g, intestazione, sinistra, destra, 449.6, parti[1]);
                }
                else
                {
                    Centra(g, intestazione, sinistra, destra, 453.7, etichetta);
                }
            }

            // Come Excel: prima gli sfondi delle righe, poi la griglia, poi il testo.
            for (int i = 0; i < righe.Count; i++)
            {
                if (righe[i].Sfondo is not { } sfondo) continue;
                double @base = PrimaRiga - i * PassoRiga;
                g.DrawRectangle(new XSolidBrush(Colore(sfondo)),
                    colonne[0].Sinistra, AltezzaPagina - (@base + 6.4), colonne[^1].Destra - colonne[0].Sinistra, 8.9);
            }

            if (Griglia)
            {
                var penna = new XPen(XColors.Black, 0.5);
                var bordi = new SortedSet<double>();
                foreach (var (_, sinistra, destra) in colonne)
                {
                    bordi.Add(sinistra);
                    bordi.Add(destra);
                }
                foreach (double x in bordi)
                    g.DrawLine(penna, x, AltezzaPagina - CimaGriglia, x, AltezzaPagina - FondoGriglia);
            }

            for (int i = 0; i < righe.Count; i++)
            {
                double @base = PrimaRiga - i * PassoRiga;
                var riga = righe[i];

                if (riga.Fascia is not null)
                {
                    Centra(g, dati, colonne[0].Sinistra, colonne[^1].Destra, @base, riga.Fascia);
                }
                else if (riga.Unite is not null)
                {
                    foreach (var (da, a, testo) in riga.Unite)
                        Centra(g, dati, colonne[da].Sinistra, colonne[a].Destra, @base, testo);
                }
                else
                {
                    for (int c = 0; c < riga.Celle!.Length && c < colonne.Length; c++)
                    {
                        string testo = riga.Celle[c];
                        if (testo.Length == 0) continue;

                        var (etichetta, sinistra, destra) = colonne[c];
                        XBrush? pennello = riga.ColoriTesto.TryGetValue(c, out var colore) ? new XSolidBrush(Colore(colore)) : null;
                        if (NoteASinistra && etichetta == "NOTE")
                            Scrivi(g, dati, sinistra + 1.5, @base, testo, pennello);
                        else
                            Centra(g, dati, sinistra, destra, @base, testo, pennello);
                    }
                }
            }
        }

        private static void Centra(XGraphics g, XFont font, double sinistra, double destra, double @base, string testo, XBrush? pennello = null)
        {
            double larghezza = g.MeasureString(testo, font).Width;
            Scrivi(g, font, (sinistra + destra - larghezza) / 2, @base, testo, pennello);
        }

        /// <summary>Scrive con la linea di base a <paramref name="base"/> nelle coordinate del PDF (origine in basso).</summary>
        private static void Scrivi(XGraphics g, XFont font, double x, double @base, string testo, XBrush? pennello = null) =>
            g.DrawString(testo, font, pennello ?? XBrushes.Black, x, AltezzaPagina - @base, XStringFormats.BaseLineLeft);

        private static readonly object _lockFont = new();
        private static bool _fontAbilitati;

        /// <summary>
        /// Font dal catalogo di Windows, come fa <c>PassaggioConsegnePdfExporter</c>. Va assegnato sempre: la
        /// lettura della proprietà può già valere <see langword="true"/> senza che la risoluzione sia attiva.
        /// </summary>
        private static void AbilitaFont()
        {
            lock (_lockFont)
            {
                if (_fontAbilitati) return;
                try
                {
                    GlobalFontSettings.UseWindowsFontsUnderWindows = true;
                }
                catch (InvalidOperationException)
                {
                    // Già assegnato dall'esportatore del passaggio consegne nello stesso processo: va bene così.
                }
                _fontAbilitati = true;
            }
        }

        /// <summary>Un PDF valido che non è un tabulato (nessuna intestazione SERV): stesso nome, contenuto sbagliato.</summary>
        public static byte[] AltroDocumento()
        {
            AbilitaFont();

            using var documento = new PdfDocument();
            var pagina = documento.AddPage();
            using (var g = XGraphics.FromPdfPage(pagina))
                Scrivi(g, new XFont("Arial", 11), 60, 500, "Circolare interna, nessuna tabella");

            using var flusso = new MemoryStream();
            documento.Save(flusso, closeStream: false);
            return flusso.ToArray();
        }

        /// <summary>Un tabulato completo e realistico, con valori inventati.</summary>
        public static TabulatoPdfFinto Esempio() => new TabulatoPdfFinto()
            .Ingresso("9901", "700-003", "08:15", "08.31", "MC", "FAP 2", "verifica pantografo")
            .Ingresso("9903", "1000-012", "09:40", "", "", "↔", "")
            .Ingresso("", "500-044", "12:05", "", "", "", "")
            .Ingresso("9905", "", "13:20", "", "", "", "")
            .FasciaIngressi("TAGLI DA SERVIZIO")
            .Ingresso("-9907", "500-031", "", "10.05", "MC", "4-MAV1", "")
            .Uscita("9911", "700-006", "5:10", "6:20", "6.25", "07:00", "PM CO", "NACL", "")
            .Uscita("9913", "", "13:00", "14:10", "", "14:50", "", "TOPN", "da 9901")
            .FasciaUscite("ULTERIORI USCITE")
            .Uscita("27005", "1000-021", "8:00", "9:10", "", "09:45", "10-MAV3", "VESL", "");
    }
}
