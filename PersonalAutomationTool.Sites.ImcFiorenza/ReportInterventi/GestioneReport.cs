using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using PersonalAutomationTool.Shell.Infrastruttura;
using PersonalAutomationTool.Sites.ImcFiorenza.Lavoro;

namespace PersonalAutomationTool.Sites.ImcFiorenza.ReportInterventi
{
    /// <summary>
    /// Il Report Interventi del cantiere: un file Excel che passa di mano. Lo si sposta da SharePoint a «work», e finché è lì i colleghi non lo
    /// vedono; ci si scrive una riga alla volta; lo si riporta con il nome aggiornato. Di ogni versione presa resta una copia nella cartella dei
    /// vecchi. Nessun file si sovrascrive, e nulla si sposta senza un comando di chi usa il programma. Tutto fuori dal thread UI.
    /// </summary>
    /// <param name="sharePoint">La cartella del report su questo PC; tocca il disco.</param>
    internal sealed partial class GestioneReport(Func<string> sharePoint, CartellaWork work, Func<DateTime> adesso)
    {
        /// <summary>La sottocartella con le versioni precedenti.</summary>
        public const string NomeVecchi = "Old_report interventi";

        internal const string NomeSolito = "Report Interventi Treno Rock ETR421-521FNM";
        private const string Filtro = "Report Interventi*.xls*";
        private static readonly string[] Leggibili = [".xlsx", ".xlsm"];

        private readonly object _lock = new();

        /// <summary>L'ultimo report letto: finché il file non cambia non lo si rilegge.</summary>
        private (string File, DateTime Modificato, long Lunghezza, FileReport Report)? _letto;

        /// <summary>Il report già preso: prima nelle cartelle dell'intervento, poi in «work». Null se non c'è. Non lancia.</summary>
        /// <param name="cartelle">Quelle dell'intervento, dentro «work».</param>
        /// <param name="attuale">Quello che si sta usando: se è ancora lì resta quello, anche se accanto ce n'è uno più recente.</param>
        public string? Cerca(IEnumerable<string> cartelle, string? attuale = null)
        {
            string[] dove = [.. cartelle.Select(c => Path.Combine(work.Percorso, c)), work.Percorso];
            return attuale is not null && dove.Contains(Path.GetDirectoryName(attuale), StringComparer.OrdinalIgnoreCase) && File.Exists(attuale) ? attuale
                : dove.Select(Trova).FirstOrDefault(f => f is not null);
        }

        /// <summary>Porta il report da SharePoint a «work», dopo averne messa una copia fra i vecchi. Se su SharePoint non c'è, usa quello già preso.</summary>
        /// <returns>Dov'è adesso, e se era già lì.</returns>
        /// <exception cref="ErroreReport">Non c'è, o non è stato spostato: il messaggio dice perché.</exception>
        public (string File, bool EraGiaQui) Sposta(IEnumerable<string> cartelle)
        {
            lock (_lock)
            {
                string cartella = sharePoint();
                if (!Directory.Exists(cartella)) throw new ErroreReport($"Cartella SharePoint del report non trovata:\n{cartella}\n\nControlla che OneDrive la stia sincronizzando.");
                if (Trova(cartella) is not { } file)
                    return Cerca(cartelle) is { } qui ? (qui, true) : throw new ErroreReport($"File 'Report Interventi' non trovato nella cartella SharePoint né in work:\n{cartella}\n\nDi solito lo sta compilando un collega.");
                if (work.Assicura() == StatoWork.NonRaggiungibile) throw new ErroreReport("La cartella work non è raggiungibile: il report è rimasto su SharePoint.");
                string arrivo = Path.Combine(work.Percorso, Path.GetFileName(file));
                if (File.Exists(arrivo)) throw new ErroreReport($"In work c'è già un file con lo stesso nome:\n{Path.GetFileName(file)}\n\nControlla quale dei due è quello giusto: nessuno è stato toccato.");
                return SulDisco(file, () =>
                {
                    AssicuraLibero(file);
                    CopiaFraIVecchi(file, Path.Combine(cartella, NomeVecchi));
                    FileOperationRetry.MoveSafely(file, arrivo);
                    return (arrivo, false);
                });
            }
        }

        /// <summary>Il contenuto del report.</summary>
        /// <exception cref="ErroreReport">Non si legge, o non è il Report Interventi.</exception>
        public FileReport Leggi(string file)
        {
            lock (_lock)
            {
                string nome = Path.GetFileName(file);
                if (!Leggibili.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase)) throw new ErroreReport($"«{nome}» è in un formato vecchio di Excel: aprilo e salvalo come .xlsx.");
                var (modificato, lunghezza) = SulDisco(file, () => new FileInfo(file) is { Exists: true } f ? (f.LastWriteTimeUtc, f.Length) : throw new FileNotFoundException($"«{nome}» non c'è più."));
                if (_letto is { } letto && letto.File == file && letto.Modificato == modificato && letto.Lunghezza == lunghezza) return letto.Report;
                var report = new FileReport(SulDisco(file, () =>
                {
                    using var flusso = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    byte[] contenuto = new byte[flusso.Length];
                    flusso.ReadExactly(contenuto);
                    return contenuto;
                }));
                _letto = (file, modificato, lunghezza, report);
                return report;
            }
        }

        /// <summary>Scrive una riga nuova sotto l'ultima compilata.</summary>
        /// <param name="valori">Per colonna; ciò che è vuoto resta vuoto.</param>
        /// <returns>Il foglio e il numero della riga.</returns>
        /// <exception cref="ErroreReport">Nulla è stato scritto.</exception>
        public (string Foglio, int Riga) Scrivi(string file, IReadOnlyDictionary<string, string> valori)
        {
            if (valori.All(v => string.IsNullOrWhiteSpace(v.Value))) throw new ErroreReport("I campi sono tutti vuoti: non c'è niente da scrivere.");
            lock (_lock)
            {
                var report = Leggi(file);
                int riga = report.Ultima + 1;
                byte[] nuovo = report.Scrivi(new Dictionary<int, IReadOnlyDictionary<string, string>> { [riga] = valori });
                return SulDisco(file, () =>
                {
                    AssicuraLibero(file);
                    ScritturaAtomica.Scrivi(file, nuovo);
                    return (report.NomeFoglio, riga);
                });
            }
        }

        /// <summary>Rimette il report su SharePoint con il nome aggiornato: giorno, ora e chi l'ha compilato.</summary>
        /// <returns>Il nome nuovo, e l'altro report che intanto è comparso su SharePoint; null se non ce n'è.</returns>
        /// <exception cref="ErroreReport">Il report è rimasto in «work»: il messaggio dice perché.</exception>
        public (string Nome, string? Altro) Riporta(string file, string tecnico)
        {
            lock (_lock)
            {
                string cartella = sharePoint(), nome = NomeNuovo(Path.GetFileName(file), adesso(), tecnico), arrivo = Path.Combine(cartella, nome);
                if (!Directory.Exists(cartella)) throw new ErroreReport($"Cartella SharePoint del report non trovata:\n{cartella}\n\nControlla che OneDrive la stia sincronizzando. Il report è rimasto in work.");
                if (File.Exists(arrivo)) throw new ErroreReport($"Su SharePoint c'è già «{nome}»: aspetta un minuto e riprova.");
                string? altro = Path.GetFileName(Trova(cartella));
                return SulDisco(file, () =>
                {
                    AssicuraLibero(file);
                    FileOperationRetry.MoveSafely(file, arrivo);
                    _letto = null;
                    return (nome, altro);
                });
            }
        }

        /// <summary>«Report Interventi Treno Rock ETR421-521FNM 231226 17_57 Rossi M.xlsx»: il nome di prima, con giorno, ora e tecnico di adesso.</summary>
        internal static string NomeNuovo(string nome, DateTime adesso, string tecnico)
        {
            string senza = Path.GetFileNameWithoutExtension(nome);
            string inizio = ConData().Match(senza) is { Success: true } m ? m.Groups["inizio"].Value : NomeSolito;
            string pulito = string.Concat(tecnico.Trim().Split(Path.GetInvalidFileNameChars()));
            return $"{inizio} {adesso.ToString("ddMMyy HH_mm", CultureInfo.InvariantCulture)} {pulito}".TrimEnd() + Path.GetExtension(nome);
        }

        /// <summary>Il report più recente di una cartella; null se non ce n'è, o se la cartella non si legge.</summary>
        private static string? Trova(string cartella)
        {
            try
            {
                return new DirectoryInfo(cartella).EnumerateFiles(Filtro, SearchOption.TopDirectoryOnly).OrderByDescending(f => f.LastWriteTimeUtc).FirstOrDefault()?.FullName;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
        }

        /// <summary>Un report aperto in Excel non si può né scrivere né togliere da dov'è: meglio saperlo prima di cominciare.</summary>
        private static void AssicuraLibero(string file) => FileOperationRetry.Execute(() => { using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None)) { } }, maxAttempts: 3);

        /// <summary>Una copia fra i vecchi, con lo stesso nome. Se ce n'è già una diversa, un altro nome: quella non si tocca.</summary>
        private static void CopiaFraIVecchi(string file, string vecchi)
        {
            Directory.CreateDirectory(vecchi);
            string nome = Path.GetFileNameWithoutExtension(file), estensione = Path.GetExtension(file);
            for (int n = 1; ; n++)
            {
                string copia = Path.Combine(vecchi, n == 1 ? nome + estensione : $"{nome} ({n}){estensione}");
                if (File.Exists(copia))
                {
                    if (Impronta(copia) == Impronta(file)) return;
                    continue;
                }
                FileOperationRetry.CopySafely(file, copia);
                return;
            }
        }

        private static string Impronta(string file)
        {
            using var flusso = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return Convert.ToHexString(SHA256.HashData(flusso));
        }

        private static T SulDisco<T>(string file, Func<T> operazione)
        {
            try { return operazione(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                string nome = Path.GetFileName(file);
                throw new ErroreReport(FileOperationRetry.IsSharingViolation(ex) ? $"«{nome}» è aperto in un altro programma: chiudilo in Excel e riprova." : ErroreDiFile.Frase(ex, nome), ex);
            }
        }

        [GeneratedRegex(@"^(?<inizio>.*?\S)[\s_]+\d{6}(?=[\s_]|$)", RegexOptions.CultureInvariant)]
        private static partial Regex ConData();
    }
}
