using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using PersonalAutomationTool.Sites.ImcFiorenza.TimbroFirma;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Documenti
{
    /// <summary>
    /// La dichiarazione di conformità (modulo DDC_ISCOT, Rev. 00 del 01.12.2025). Il modello è un PDF di solo disegno, senza campi
    /// compilabili: i testi e le spunte vanno in coda al file, che resta intatto (<see cref="AggiuntaPdf"/>).
    ///
    /// <para>
    /// Le posizioni sono quelle delle righe e delle caselle di <b>quel</b> file, che si riconosce dall'impronta e non dal nome. Una
    /// revisione nuova va misurata e aggiunta qui: su un modello diverso le scritte cadrebbero nel posto sbagliato, perciò non si
    /// compila. Ciò che nel modello è già scritto («N.A.» in OdL Padre, la spunta su P096) resta com'è.
    /// </para>
    /// </summary>
    public sealed class DichiarazioneConformita : IDocumento
    {
        internal const string ImprontaRev00 = "A917E8AB20E7DFEE38F197D7C24C4D5B5933579D7A5A517639C287AFFFB278F0";

        private const double AltezzaPagina = 841.92, LarghezzaPagina = 595.32;
        private const double CorpoMassimo = 12, CorpoMinimo = 7;

        // Dalla struttura del modello (gli ultimi due indici del file): da qui si aggancia l'aggiunta.
        private const int PrimoOggettoLibero = 213, Pagina = 128;
        private const long Indice = 286696;
        private const string Radice = "/Root 127 0 R/Info 125 0 R", Identificativo = "7EFE31F82E319D4EBD6F4A361FF88B46";

        /// <summary>Una riga su cui scrivere: inizio, fine e linea di base, in punti dal basso come nel PDF.</summary>
        private sealed record Riga(string Id, string Etichetta, double X, double Fine, double Base, bool Centrata = false);

        /// <summary>Una casella: angolo in basso a sinistra e misure, come nel PDF.</summary>
        private sealed record Quadro(string Id, string Etichetta, double X, double Y, double Larghezza = 18, double Altezza = 15.75);

        private static readonly IReadOnlyList<Riga> Righe =
        [
            new("convoglio", "N° Convoglio", 118.5, 218.5, 522.55),
            new("loco1", "LOCO (prima)", 335.3, 407.5, 522.55),
            new("loco2", "LOCO (seconda)", 429, 521, 522.55),
            new("giorno", "Data lavorazione: giorno", 138.5, 158.5, 498.91, Centrata: true),
            new("mese", "Data lavorazione: mese", 161.9, 181.8, 498.91, Centrata: true),
            new("anno", "Data lavorazione: anno", 185.2, 218.5, 498.91, Centrata: true),
            new("avviso", "Avviso n°", 351.4, 551.4, 477.91),
            new("note1", "Note, prima riga", 41.7, 548.8, 231.86),
            new("note2", "Note, seconda riga", 41.7, 548.8, 218.06),
            new("note3", "Note, terza riga", 41.7, 548.8, 204.26),
            new("data", "Data", 41.7, 135, 136.1, Centrata: true),
            new("referente", "Cognome e nome del Referente ISCOT", 192, 352, 136.1, Centrata: true),
        ];

        private static readonly IReadOnlyList<Quadro> Quadri =
        [
            new("etr421", "Progetto ETR421", 395.75, 631.62),
            new("etr522", "Progetto ETR522", 464.3, 631.72),
            new("etr521", "Progetto ETR521", 530.25, 632.12),
            new("pdm421522", "PdM ETR421/ETR522", 272.65, 569.52),
            new("pdm521", "PdM ETR521", 526.65, 570.02),
            new("loco1ok", "Casella dopo la prima LOCO", 409.1, 523.17),
            new("loco2ok", "Casella dopo la seconda LOCO", 522.65, 522.97),
            new("cocs30", "COCS 30/DT", 174.75, 332.19, 14.25, 13.5),
        ];

        /// <summary>L'ultima colonna in basso, «Timbro e firma / Referente ISCOT», fino al bordo del modulo; in punti dall'alto.</summary>
        private static readonly Rect ColonnaFirma = new(new Point(372, 658), new Point(558, 714));

        /// <summary>Fra «Referente ISCOT» e la sua riga, larga quanto la riga.</summary>
        private static readonly SpazioTimbro SopraLaRiga = new(new Rect(new Point(393, 685), new Point(539.7, 707.6)), Base: 707.4, "Arial", CorpoMassimo, Grassetto: false) { SopraUnaRiga = true };

        private readonly Lazy<CarattereArial> _misure = new(() => new CarattereArial());

        public string Titolo => "Dichiarazione di conformità";

        public string? EstensioneExcel => null;

        public bool ConTimbro => true;

        /// <summary>I campi, nell'ordine in cui si leggono sulla pagina.</summary>
        internal static IReadOnlyList<CampoDocumento> Campi { get; } =
        [
            .. Righe.Select(r => new CampoDocumento(r.Id, r.Etichetta, TipoCampo.Testo,
                    new Rect(new Point(r.X, AltezzaPagina - r.Base - CorpoMassimo * 0.93), new Point(r.Fine, AltezzaPagina - r.Base + CorpoMassimo * 0.24)))
                {
                    Corpo = CorpoMassimo,
                    Orizzontale = r.Centrata ? HorizontalAlignment.Center : HorizontalAlignment.Left,
                })
                .Concat(Quadri.Select(q => new CampoDocumento(q.Id, q.Etichetta, TipoCampo.Casella,
                    new Rect(q.X, AltezzaPagina - q.Y - q.Altezza, q.Larghezza, q.Altezza))))
                .OrderBy(c => Math.Round(c.Riquadro.Bottom / 9)).ThenBy(c => c.Riquadro.Left),
        ];

        public Task<ModelloAperto> ApriAsync(string blueprints, CancellationToken annullamento) => Task.Run(() =>
        {
            var pdf = ModelliBlueprints.Leggi(blueprints, "*.pdf", annullamento);
            var modello = pdf.FirstOrDefault(m => Convert.ToHexString(SHA256.HashData(m.Contenuto)) == ImprontaRev00);
            if (modello is null)
            {
                throw new DocumentoException(pdf.Count == 0
                    ? $"Nella cartella Blueprints manca il modulo della dichiarazione di conformità (PDF). Copialo in {blueprints} e premi «Riprova»."
                    : "In Blueprints non c'è il modulo DDC_ISCOT Rev. 00 del 01.12.2025, l'unico che il programma sa compilare. Un file modificato o di " +
                      "un'altra revisione non va bene: le scritte cadrebbero nel posto sbagliato.");
            }

            var (immagine, formato, _) = ImmaginePdf.Disegna(modello.Contenuto, ConfrontoPagine.Larghezza);
            string? problema = null;
            try { FirmaIscot.Verifica(ConfrontoPagine.Lettere(modello.Contenuto), ColonnaFirma, ColonnaFirma); }
            catch (DocumentoException ex) { problema = ex.Message; }
            return new ModelloAperto(modello.File, modello.Contenuto, ImprontaRev00, immagine, formato, Campi) { SpazioTimbro = problema is null ? SopraLaRiga : null, ProblemaTimbro = problema };
        }, annullamento);

        public Task<DocumentoGenerato> GeneraAsync(ModelloAperto modello, IReadOnlyDictionary<string, string> valori, TimbroIscot timbro, CancellationToken annullamento) => Task.Run(() =>
        {
            var posa = timbro.Assente ? null : FirmaIscot.Disponi(modello, timbro);
            byte[] pdf = Compila(modello.Contenuto, valori, posa);
            annullamento.ThrowIfCancellationRequested();

            var compilati = Campi.Where(c => !string.IsNullOrWhiteSpace(valori.GetValueOrDefault(c.Id))).ToList();
            var (immagine, _, pagine) = ImmaginePdf.Disegna(pdf, ConfrontoPagine.Larghezza);
            // Lettere come «À» e «j» sporgono di poco dal riquadro.
            int diversi = ConfrontoPagine.PixelDiversi(modello.Pagina, immagine, modello.Formato, compilati.Select(c => Rect.Inflate(c.Riquadro, 1, 1)).Concat(posa?.Toccati ?? []));
            if (diversi > 0 || pagine != 1)
                throw new DocumentoException($"Il PDF non è identico al modello fuori dai campi compilati ({diversi} punti diversi): non è stato salvato.");
            if (posa is not null) FirmaIscot.Controlla(modello, posa, pdf, immagine);
            return new DocumentoGenerato(pdf, Excel: null) { Timbro = timbro };
        }, annullamento);

        public string NomeProposto(IReadOnlyDictionary<string, string> valori) =>
            ModelliBlueprints.NomeFile("DDC", valori.GetValueOrDefault("convoglio"),
                string.Join("-", new[] { "giorno", "mese", "anno" }.Select(id => valori.GetValueOrDefault(id)).Where(v => !string.IsNullOrWhiteSpace(v))));

        public double? Corpo(CampoDocumento campo, string testo) => CorpoPer(_misure.Value, testo.Trim(), campo.Riquadro.Width - 2);

        public string? Riscrivi(CampoDocumento campo, string testo) => testo;

        public string? Avviso(CampoDocumento campo, string valore) => null;

        /// <summary>L'altezza del carattere con cui il testo sta sulla riga: quella piena, o più piccola se è lungo; null se non ci sta.</summary>
        internal static double? CorpoPer(CarattereArial arial, string testo, double spazio)
        {
            double pieno = arial.Larghezza(testo, CorpoMassimo);
            double corpo = pieno <= spazio ? CorpoMassimo : Math.Floor(CorpoMassimo * spazio / pieno * 10) / 10;
            return corpo >= CorpoMinimo ? corpo : null;
        }

        /// <summary>Il modello con i testi, le spunte, il CID e la firma in coda. Lancia se un testo non sta sulla sua riga.</summary>
        internal static byte[] Compila(byte[] modello, IReadOnlyDictionary<string, string> valori, PosaTimbro? posa = null)
        {
            var arial = new CarattereArial();
            var disegno = new StringBuilder();
            var troppoLunghi = new List<Riga>();
            foreach (var riga in Righe)
            {
                string testo = TestoIncollato.PerCella(valori.GetValueOrDefault(riga.Id) ?? string.Empty).Replace('\n', ' ').Trim().Normalize();
                if (testo.Length == 0) continue;
                if (arial.Mancanti(testo) is { Count: > 0 } mancanti)
                    throw new DocumentoException($"«{riga.Etichetta}»: il documento non può contenere {string.Join(" ", mancanti)}.", [riga.Id]);

                double spazio = riga.Fine - riga.X - 2;
                if (CorpoPer(arial, testo, spazio) is not { } corpo)
                {
                    troppoLunghi.Add(riga);
                    continue;
                }
                double x = riga.Centrata ? riga.X + (riga.Fine - riga.X - arial.Larghezza(testo, corpo)) / 2 : riga.X + 1;
                disegno.Append($"BT /FCompilazione {AggiuntaPdf.Numero(corpo)} Tf 1 0 0 1 {AggiuntaPdf.Numero(x)} {AggiuntaPdf.Numero(riga.Base)} Tm {arial.Codifica(testo)} Tj ET\n");
            }
            if (troppoLunghi.Count > 0)
            {
                throw new DocumentoException($"Il testo non sta sulla riga: {string.Join(", ", troppoLunghi.Select(r => r.Etichetta))}. Accorcialo e riprova.",
                    [.. troppoLunghi.Select(r => r.Id)]);
            }

            if (posa is { Timbro.Cid.Length: > 0 })
            {
                string cid = posa.Timbro.Cid;
                if (arial.Mancanti(cid) is { Count: > 0 } mancanti) throw new DocumentoException($"CID: il documento non può contenere {string.Join(" ", mancanti)}. Correggilo in Impostazioni, «{TimbroIscot.Sezione}».");
                disegno.Append($"BT /FCompilazione {AggiuntaPdf.Numero(posa.Spazio.Corpo)} Tf 1 0 0 1 {AggiuntaPdf.Numero(posa.Cid.X)} {AggiuntaPdf.Numero(AltezzaPagina - posa.Spazio.Base)} Tm {arial.Codifica(cid)} Tj ET\n");
            }

            bool testi = disegno.Length > 0;
            foreach (var quadro in Quadri)
            {
                if (string.IsNullOrWhiteSpace(valori.GetValueOrDefault(quadro.Id))) continue;
                // Lo stesso segno che nel modello è su P096 (14,37 x 13,91 punti), al centro della casella.
                double x = quadro.X + (quadro.Larghezza - 14.3732) / 2, y = quadro.Y + (quadro.Altezza - 13.9095) / 2;
                disegno.Append($"q 1 0 0 1 {AggiuntaPdf.Numero(x + 1.4141)} {AggiuntaPdf.Numero(y + 6.9548)} cm 1.414 w 1 J 0 j 0 0 m 3.377 -5.541 l 11.545 5.541 l S Q\n");
            }

            var pdf = new AggiuntaPdf(modello, PrimoOggettoLibero);
            int? firma = posa?.Timbro.Firma is { } immagine ? pdf.Immagine(immagine) : null;
            if (firma is not null)
            {
                var dove = posa!.Firma;
                disegno.Append($"q {AggiuntaPdf.Numero(dove.Width)} 0 0 {AggiuntaPdf.Numero(dove.Height)} {AggiuntaPdf.Numero(dove.X)} {AggiuntaPdf.Numero(AltezzaPagina - dove.Bottom)} cm /FirmaIscot Do Q\n");
            }
            int prima = pdf.Riserva(), dopo = pdf.Riserva();
            pdf.Stream(prima, "q\n"u8.ToArray());
            // Nero pieno e nessuno stato ereditato dal modello: la «q» di prima e questa «Q» lo chiudono.
            pdf.Stream(dopo, Encoding.ASCII.GetBytes($"\nQ\nq 0 g 0 G 0 Tc 0 Tw 100 Tz 0 Ts 0 Tr\n{disegno}Q\n"));

            string pagina = OggettoPagina(modello)
                .Replace("/Contents 203 0 R", $"/Contents[{prima} 0 R 203 0 R {dopo} 0 R]", StringComparison.Ordinal);
            if (testi) pagina = pagina.Replace("/Font<<", $"/Font<</FCompilazione {pdf.Carattere(arial)} 0 R", StringComparison.Ordinal);
            if (firma is not null) pagina = pagina.Replace("/XObject<<", $"/XObject<</FirmaIscot {firma} 0 R", StringComparison.Ordinal);
            pdf.Oggetto(Pagina, pagina);
            return pdf.Chiudi(Indice, Radice, Identificativo);
        }

        /// <summary>La pagina com'è descritta nel modello: l'ultima versione, quella in vigore.</summary>
        private static string OggettoPagina(byte[] modello)
        {
            string testo = Encoding.Latin1.GetString(modello);
            string inizio = $"\r{Pagina} 0 obj";
            int da = testo.LastIndexOf(inizio, StringComparison.Ordinal);
            int a = da < 0 ? -1 : testo.IndexOf("endobj", da, StringComparison.Ordinal);
            if (a < 0) throw new DocumentoException("Il modulo DDC in Blueprints è danneggiato.");
            return testo[(da + inizio.Length)..a].Trim();
        }
    }
}
