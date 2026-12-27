using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Condivisi
{
    /// <summary>
    /// Dove IMC Fiorenza trova i suoi dati condivisi: pochi file soltanto suoi in una cartella SharePoint sincronizzata da
    /// OneDrive. Per ora la cartella è la stessa che usa l'altro cantiere (scelta del committente, in attesa di una dedicata):
    /// a tenere separati i dati sono i nomi dei file, e Fiorenza legge solo i propri.
    ///
    /// <para>
    /// <b>Un altro posto.</b> In <c>sites\imc_fiorenza\sharepoint_config.json</c> <c>CartellaDatiCondivisi</c> indica la cartella
    /// con quei file e vince su tutto: quando ci sarà quella dedicata basta scriverla lì. <c>RadiceHitachiGroup</c> sposta solo
    /// la radice, <c>CartellaReportInterventi</c> la cartella del report. Nessun percorso personale nel codice: la radice si cerca su ogni PC.
    /// </para>
    /// </summary>
    internal sealed class CartellaCondivisa
    {
        /// <summary>I treni: la tabella <c>flotte</c>.</summary>
        public const string NomeTreni = "treni_fiorenza.db";

        /// <summary>La rubrica: la tabella <c>indirizzi_email</c>.</summary>
        public const string NomeRubrica = "emails_fiorenza.db";

        /// <summary>Gli strumenti di misura: la tabella <c>strumenti</c>.</summary>
        public const string NomeStrumenti = "strumenti_fiorenza.db";

        /// <summary>Gli apparati che si possono sostituire, con il loro PN: la tabella <c>componenti</c>, un catalogo per famiglia di treni.</summary>
        public const string NomeComponenti = "componenti_fiorenza.db";

        /// <summary>I destinatari delle mail «DDC &amp; Report»: chi va in A e chi in CC.</summary>
        public const string NomeDestinatari = "destinatari_fiorenza.json";

        /// <summary>I destinatari delle mail «Consegna materiale», un elenco per impianto: altro file, altre persone.</summary>
        public const string NomeDestinatariConsegna = "destinatari_fiorenza_consegna_materiale.json";

        /// <summary>Gli override di questo PC, nella cartella del sito. Mai nel repository: contiene percorsi personali.</summary>
        public const string NomeFileConfigurazione = "sharepoint_config.json";

        internal const string NomeRadice = "Hitachi Group";
        internal const string Giunzione = @"C:\SP_Sync";

        internal static IReadOnlyList<string> Segmenti { get; } = ["SSB_SST - Interventi ETR500", "OLD MAGAZZINO ETR500 MILANO"];

        /// <summary>Dove il cantiere tiene il Report Interventi, sotto la stessa radice.</summary>
        internal static IReadOnlyList<string> SegmentiReport { get; } = ["SSB_SST - Interventi Caravaggio Ferrovie Nord Milano"];

        private readonly string _fileConfigurazione;
        private readonly Action<string, Exception?> _anomalia;

        /// <param name="cartellaSito">La cartella di IMC Fiorenza su questo PC.</param>
        /// <param name="anomalia">Una configurazione illeggibile, per il log del sito.</param>
        public CartellaCondivisa(string cartellaSito, Action<string, Exception?> anomalia)
        {
            _fileConfigurazione = Path.Combine(cartellaSito, NomeFileConfigurazione);
            _anomalia = anomalia;
        }

        /// <summary>
        /// La cartella su questo PC. Se non esiste da nessuna parte, quella dove il programma se l'aspetterebbe: serve per dirlo
        /// all'utente e per accorgersi quando compare. Tocca il disco: fuori dal thread UI.
        /// </summary>
        public string Risolvi() => Risolvi(Leggi(), c => c.CartellaDatiCondivisi, Segmenti);

        /// <summary>Come <see cref="Risolvi()"/>, per la cartella del Report Interventi: <c>CartellaReportInterventi</c> nella configurazione ne indica un'altra.</summary>
        public string RisolviReport() => Risolvi(Leggi(), c => c.CartellaReportInterventi, SegmentiReport);

        private static string Risolvi(Configurazione? configurazione, Func<Configurazione, string?> indicata, IReadOnlyList<string> segmenti)
        {
            string profilo = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile, Environment.SpecialFolderOption.DoNotVerify);
            return Risolvi(configurazione is null ? null : indicata(configurazione), configurazione?.RadiceHitachiGroup, profilo, CartelleBase(profilo), Directory.Exists, segmenti);
        }

        internal static string Risolvi(string? cartellaIndicata, string? radiceIndicata, string profiloUtente, IEnumerable<string> cartelleBase,
                                       Func<string, bool> esiste, IReadOnlyList<string>? segmenti = null)
        {
            // Indicata a mano: si usa quella anche se ora non c'è. Ripiegare su un'altra leggerebbe in silenzio i dati sbagliati.
            if (Assoluto(cartellaIndicata)) return cartellaIndicata!;

            var radici = cartelleBase.Where(Assoluto).Select(b => Path.Combine(b, NomeRadice)).Append(Giunzione);
            if (Assoluto(radiceIndicata)) radici = radici.Prepend(radiceIndicata!);
            string SottoLaRadice(string radice) => Path.Combine([radice, .. segmenti ?? Segmenti]);
            return radici.Select(SottoLaRadice).FirstOrDefault(esiste)
                ?? SottoLaRadice(Assoluto(radiceIndicata) ? radiceIndicata! : Path.Combine(profiloUtente, NomeRadice));
        }

        private static bool Assoluto(string? percorso) => !string.IsNullOrWhiteSpace(percorso) && Path.IsPathFullyQualified(percorso);

        /// <summary>Dove può stare «Hitachi Group»: Desktop, profilo, le cartelle OneDrive, la giunzione corta.</summary>
        private static IEnumerable<string> CartelleBase(string profilo)
        {
            yield return Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolderOption.DoNotVerify);
            yield return profilo;
            yield return Path.Combine(profilo, "Desktop");

            foreach (string variabile in new[] { "OneDriveCommercial", "OneDrive", "OneDriveConsumer" })
                if (Environment.GetEnvironmentVariable(variabile) is { Length: > 0 } cartella) yield return cartella;

            string[] altre = [];
            try { altre = Directory.GetDirectories(profilo, "OneDrive*"); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { }
            foreach (string cartella in altre) yield return cartella;

            yield return Giunzione;
        }

        private Configurazione? Leggi()
        {
            try
            {
                return File.Exists(_fileConfigurazione) ? JsonSerializer.Deserialize<Configurazione>(File.ReadAllText(_fileConfigurazione)) : null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                _anomalia($"Dati condivisi: {NomeFileConfigurazione} illeggibile, si cerca la cartella solita", ex);
                return null;
            }
        }

        /// <summary>Schema di <c>sharepoint_config.json</c>: tutti i campi sono opzionali.</summary>
        internal sealed record Configurazione(string? CartellaDatiCondivisi = null, string? RadiceHitachiGroup = null, string? CartellaReportInterventi = null);
    }
}
