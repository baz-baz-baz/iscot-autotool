using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using PersonalAutomationTool.Shell.Infrastruttura;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Dati
{
    /// <summary>Il file scelto non è un report interventi leggibile; il messaggio è pensato per l'utente.</summary>
    public sealed class ReportNonValidoException(string messaggio, Exception? causa = null) : Exception(messaggio, causa);

    /// <summary>Una riga del foglio degli interventi, con i testi com'erano scritti.</summary>
    /// <param name="Riga">Il numero di riga di Excel, per ritrovarla nel file.</param>
    /// <param name="Data">DATA INTERVENTO, o DATA CHIAMATA se manca; null se non si legge nessuna delle due.</param>
    internal sealed record RigaReport(int Riga, DateOnly? Data, string Flotta, string Treno, string Software);

    /// <summary>Il contenuto utile di un file «Report Interventi».</summary>
    /// <param name="NomeFile">Solo il nome: il percorso è personale e non si conserva.</param>
    /// <param name="Impronta">SHA-256 dei byte letti.</param>
    /// <param name="Righe">Le righe del foglio nell'ordine del file, comprese quelle nascoste da un filtro.</param>
    /// <param name="TreniElencati">I numeri del foglio «Treni» (l'elenco della tendina); vuoto se il foglio non c'è.</param>
    internal sealed record ReportInterventi(string NomeFile, string Impronta, IReadOnlyList<RigaReport> Righe, IReadOnlySet<int> TreniElencati);

    /// <summary>
    /// Legge un file «Report Interventi» (<c>.xlsx</c>) in sola lettura, senza bloccarlo: si può importare anche mentre è
    /// aperto in Excel. Il foglio e le colonne si riconoscono dalle intestazioni, non dalla posizione, così una colonna
    /// aggiunta o un foglio rinominato non spostano i dati. Le righe nascoste da un filtro si leggono come le altre.
    /// </summary>
    internal static class LettoreReportInterventi
    {
        private const string ColonnaSoftware = "VERSIONE SW PRESENTE";
        private const string ColonnaTreno = "SN";
        private const string ColonnaDataIntervento = "DATA INTERVENTO";
        private const string ColonnaDataChiamata = "DATA CHIAMATA";
        private const string FoglioTreni = "Treni";

        private static readonly Regex _spazi = new(@"\s+", RegexOptions.CultureInvariant);
        private static readonly string[] _formatiData = ["d/M/yyyy", "d/M/yy", "yyyy-M-d"];

        /// <exception cref="ReportNonValidoException">Il file non è un .xlsx, o non ha il foglio degli interventi.</exception>
        /// <exception cref="IOException">Il file non si può leggere.</exception>
        /// <exception cref="UnauthorizedAccessException">Il file non si può leggere.</exception>
        public static ReportInterventi Leggi(string percorso)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(percorso);
            return LetturaFileCondivisa.LeggiEInterpreta(percorso, copia => Interpreta(copia, Path.GetFileName(percorso)));
        }

        internal static ReportInterventi Interpreta(MemoryStream file, string nomeFile)
        {
            string impronta = Convert.ToHexString(SHA256.HashData(file));
            file.Position = 0;

            try
            {
                using var documento = SpreadsheetDocument.Open(file, isEditable: false);
                var cartella = documento.WorkbookPart ?? throw new ReportNonValidoException($"«{nomeFile}» non contiene fogli.");
                var stringhe = cartella.SharedStringTablePart?.SharedStringTable?.Elements<SharedStringItem>().Select(s => s.InnerText).ToArray() ?? [];

                List<RigaReport>? righe = null;
                var elencati = new HashSet<int>();
                foreach (var foglio in cartella.Workbook?.Sheets?.Elements<Sheet>() ?? [])
                {
                    if (foglio.Id?.Value is not string id || cartella.GetPartById(id) is not WorksheetPart parte) continue;

                    if (string.Equals(foglio.Name?.Value?.Trim(), FoglioTreni, StringComparison.OrdinalIgnoreCase))
                        elencati.UnionWith(LeggiElencoTreni(parte, stringhe));
                    else
                        righe ??= LeggiInterventi(parte, stringhe);
                }

                return righe is null
                    ? throw new ReportNonValidoException(
                        $"«{nomeFile}» non sembra un Report Interventi: nessun foglio ha nella prima riga le colonne " +
                        $"«{ColonnaSoftware}», «{ColonnaTreno}» e quella delle flotte (ETR421, ETR521…).")
                    : new ReportInterventi(nomeFile, impronta, righe, elencati);
            }
            catch (Exception ex) when (ex is OpenXmlPackageException or FileFormatException or InvalidDataException or System.Xml.XmlException)
            {
                throw new ReportNonValidoException($"«{nomeFile}» non è un file Excel .xlsx leggibile.", ex);
            }
        }

        /// <summary>Le righe del foglio; null se la sua prima riga non è l'intestazione degli interventi.</summary>
        private static List<RigaReport>? LeggiInterventi(WorksheetPart parte, string[] stringhe)
        {
            int software = 0, treno = 0, flotta = 0, dataIntervento = 0, dataChiamata = 0;
            List<RigaReport>? righe = null;

            foreach (var (numero, celle) in Righe(parte))
            {
                if (righe is null)
                {
                    foreach (var (colonna, cella) in celle)
                    {
                        string titolo = _spazi.Replace(Testo(cella, stringhe), " ").Trim().ToUpperInvariant();
                        if (titolo == ColonnaSoftware) software = colonna;
                        else if (titolo == ColonnaTreno) treno = colonna;
                        else if (titolo == ColonnaDataIntervento) dataIntervento = colonna;
                        else if (titolo == ColonnaDataChiamata) dataChiamata = colonna;
                        // Il titolo della colonna delle flotte è il loro elenco: «ETR421 ETR521 - S1 ETR621 ETR521».
                        else if (titolo.StartsWith("ETR", StringComparison.Ordinal)) flotta = colonna;
                    }

                    if (software == 0 || treno == 0 || flotta == 0) return null;
                    righe = [];
                    continue;
                }

                string Leggi(int colonna) => celle.TryGetValue(colonna, out var cella) ? Testo(cella, stringhe).Trim() : string.Empty;
                DateOnly? LeggiData(int colonna) => celle.TryGetValue(colonna, out var cella) ? Data(cella, stringhe) : null;

                var riga = new RigaReport(numero, LeggiData(dataIntervento) ?? LeggiData(dataChiamata), Leggi(flotta), Leggi(treno), Leggi(software));
                // In fondo al foglio ci sono centinaia di righe solo numerate, pronte per i prossimi interventi.
                if (riga.Flotta.Length > 0 || riga.Treno.Length > 0 || riga.Software.Length > 0) righe.Add(riga);
            }

            return righe;
        }

        private static IEnumerable<int> LeggiElencoTreni(WorksheetPart parte, string[] stringhe)
        {
            foreach (var (_, celle) in Righe(parte))
            {
                if (celle.TryGetValue(1, out var cella) && NumeroTreno.Leggi(Testo(cella, stringhe)) is { } treno) yield return treno.Numero;
            }
        }

        /// <summary>Le righe del foglio una alla volta, senza tenerlo tutto in memoria, con le celle per numero di colonna.</summary>
        private static IEnumerable<(int Numero, Dictionary<int, Cell> Celle)> Righe(WorksheetPart parte)
        {
            using var lettore = OpenXmlReader.Create(parte);
            int precedente = 0;
            while (lettore.Read())
            {
                if (lettore.ElementType != typeof(Row) || !lettore.IsStartElement) continue;

                var riga = (Row)lettore.LoadCurrentElement()!;
                int numero = (int?)riga.RowIndex?.Value ?? precedente + 1;
                precedente = numero;

                var celle = new Dictionary<int, Cell>();
                int ultima = 0;
                foreach (var cella in riga.Elements<Cell>())
                {
                    ultima = cella.CellReference?.Value is string riferimento ? Colonna(riferimento) : ultima + 1;
                    celle[ultima] = cella;
                }

                yield return (numero, celle);
            }
        }

        /// <summary>Il numero di colonna di un riferimento: <c>A1</c> è 1, <c>AA7</c> è 27.</summary>
        private static int Colonna(string riferimento)
        {
            int colonna = 0;
            foreach (char c in riferimento)
            {
                if (!char.IsAsciiLetter(c)) break;
                colonna = colonna * 26 + (char.ToUpperInvariant(c) - 'A' + 1);
            }

            return colonna;
        }

        private static string Testo(Cell cella, string[] stringhe)
        {
            var tipo = cella.DataType?.Value;
            if (tipo == CellValues.InlineString) return cella.InlineString?.InnerText ?? string.Empty;

            string valore = cella.CellValue?.InnerText ?? string.Empty;
            if (tipo != CellValues.SharedString) return valore;

            return int.TryParse(valore, NumberStyles.Integer, CultureInfo.InvariantCulture, out int indice) && indice >= 0 && indice < stringhe.Length
                ? stringhe[indice]
                : string.Empty;
        }

        /// <summary>Una data vera di Excel (un numero) o scritta come testo giorno/mese/anno: il report le ha tutte e due.</summary>
        private static DateOnly? Data(Cell cella, string[] stringhe)
        {
            string testo = Testo(cella, stringhe).Trim();
            if (testo.Length == 0) return null;

            // Fra il 1955 e il 2064: fuori da qui un numero non è la data di un intervento.
            if (double.TryParse(testo, NumberStyles.Float, CultureInfo.InvariantCulture, out double seriale))
                return seriale is > 20000 and < 60000 ? DateOnly.FromDateTime(DateTime.FromOADate(seriale)) : null;

            return DateOnly.TryParseExact(testo, _formatiData, CultureInfo.InvariantCulture, DateTimeStyles.None, out var data) ? data : null;
        }
    }

    /// <summary>Un treno e la sua cabina, come li scrive il report: <c>Treno 15 Cab 2</c>.</summary>
    internal readonly record struct NumeroTreno(int Numero, int Cabina)
    {
        private static readonly Regex _forma = new(@"^\s*TRENO\s*(\d{1,3})\s*CAB\s*([12])\s*$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

        /// <summary>Accetta anche le scritture senza spazi o con spazi in più (<c>Treno 15 Cab2</c>); null se non è un treno.</summary>
        public static NumeroTreno? Leggi(string testo)
        {
            var trovato = _forma.Match(testo);
            return trovato.Success
                ? new NumeroTreno(int.Parse(trovato.Groups[1].Value, CultureInfo.InvariantCulture), int.Parse(trovato.Groups[2].Value, CultureInfo.InvariantCulture))
                : null;
        }
    }
}
