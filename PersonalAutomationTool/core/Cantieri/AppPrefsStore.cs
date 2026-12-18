using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace PersonalAutomationTool.Core.Cantieri
{
    /// <summary>
    /// Le preferenze globali dell'applicazione, oggi solo il cantiere aperto l'ultima volta (DESIGN_CANTIERI.md §7.2,
    /// §7.5), in <c>%LOCALAPPDATA%\iscot-autotool\app_prefs.json</c>: un file solo locale, di quel tecnico su quel PC,
    /// fuori dal repository (rete di sicurezza in <c>.gitignore</c>).
    ///
    /// <para>
    /// <b>Mai un errore verso l'utente.</b> File assente (primo avvio assoluto), illeggibile, rovinato o con un cantiere che
    /// questa versione non conosce: si apre <see cref="CatalogoCantieri.Predefinito"/>, IMC AV Milano. La lettura non
    /// riscrive il file: un valore sconosciuto (scritto da una versione futura) resta lì finché l'utente non sceglie.
    /// </para>
    ///
    /// <para>
    /// <b>Scrittura atomica e rispettosa.</b> Si scrive un temporaneo e lo si rinomina sopra il file: un'interruzione non
    /// lascia mai un JSON a metà. Le chiavi che questa versione non conosce vengono conservate. Thread-safe.
    /// </para>
    /// </summary>
    public sealed class AppPrefsStore
    {
        public const string NomeFile = "app_prefs.json";

        /// <summary>Versione del formato del file. Una versione futura che lo cambia la alza.</summary>
        public const int VersioneSchema = 1;

        internal const string ChiaveVersione = "SchemaVersion";
        internal const string ChiaveCantiere = "CantiereAttivo";

        private static readonly JsonSerializerOptions OpzioniScrittura = new() { WriteIndented = true };

        private readonly string _percorsoFile;
        private readonly object _lock = new();

        public AppPrefsStore(string percorsoFile)
        {
            if (string.IsNullOrWhiteSpace(percorsoFile) || !Path.IsPathFullyQualified(percorsoFile))
                throw new ArgumentException("Il file delle preferenze deve essere un percorso completo.", nameof(percorsoFile));
            _percorsoFile = percorsoFile;
        }

        public string PercorsoFile => _percorsoFile;

        /// <summary>Le preferenze nella cartella dati dell'applicazione.</summary>
        public static AppPrefsStore Predefinito() => new(AppPaths.DataFile(NomeFile));

        /// <summary>
        /// Il cantiere da aprire: l'ultimo scelto, oppure IMC AV Milano se non ce n'è uno valido. Tocca il disco (un file
        /// di poche decine di byte): va chiamato all'avvio, prima della finestra.
        /// </summary>
        public DefinizioneCantiere LeggiCantiereAttivo()
        {
            lock (_lock)
            {
                JsonObject? radice = LeggiRadice();
                if (radice?[ChiaveCantiere] is JsonValue valore &&
                    valore.TryGetValue(out string? testo) &&
                    SiteId.TryParse(testo, out var id) &&
                    CatalogoCantieri.Trova(id) is { } cantiere)
                {
                    return cantiere;
                }

                return CatalogoCantieri.Predefinito;
            }
        }

        /// <summary>
        /// Ricorda <paramref name="id"/> come ultimo cantiere scelto. Lancia <see cref="IOException"/> o
        /// <see cref="UnauthorizedAccessException"/> se il file non è scrivibile: decide il chiamante se è grave.
        /// </summary>
        public void SalvaCantiereAttivo(SiteId id)
        {
            if (CatalogoCantieri.Trova(id) is null)
                throw new ArgumentException($"Cantiere sconosciuto: '{id}'.", nameof(id));

            lock (_lock)
            {
                JsonObject radice = LeggiRadice() ?? new JsonObject();
                radice[ChiaveVersione] = VersioneSchema;
                radice[ChiaveCantiere] = id.Valore;

                string? cartella = Path.GetDirectoryName(_percorsoFile);
                if (!string.IsNullOrEmpty(cartella)) Directory.CreateDirectory(cartella);

                string temporaneo = _percorsoFile + ".tmp";
                try
                {
                    File.WriteAllText(temporaneo, radice.ToJsonString(OpzioniScrittura));
                    File.Move(temporaneo, _percorsoFile, overwrite: true);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    try { File.Delete(temporaneo); }
                    catch (Exception pulizia) when (pulizia is IOException or UnauthorizedAccessException)
                    {
                        System.Diagnostics.Debug.WriteLine($"Temporaneo di {NomeFile} non eliminato: {pulizia.Message}");
                    }
                    throw;
                }
            }
        }

        /// <summary>Il contenuto del file come oggetto JSON; <see langword="null"/> se manca o non è un oggetto valido.</summary>
        private JsonObject? LeggiRadice()
        {
            try
            {
                if (!File.Exists(_percorsoFile)) return null;
                return JsonNode.Parse(File.ReadAllText(_percorsoFile)) as JsonObject;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                System.Diagnostics.Debug.WriteLine($"{NomeFile} non leggibile, uso il cantiere predefinito: {ex.Message}");
                return null;
            }
        }
    }
}
