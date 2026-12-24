using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using PersonalAutomationTool.Shell.Infrastruttura;
using PersonalAutomationTool.Shell.Siti;

namespace PersonalAutomationTool.Shell.Preferenze
{
    /// <summary>
    /// Le preferenze globali, in <c>%LOCALAPPDATA%\iscot-autotool\global_prefs.json</c> (AUDIT_SITI.md §7.6): <b>solo</b> il
    /// sito aperto l'ultima volta e le preferenze della finestra (il tema). Nessun dato di un sito passa di qui: ciascuno
    /// tiene i propri nella propria cartella. Il file è solo locale, di quel tecnico su quel PC, fuori dal repository.
    ///
    /// <para>
    /// <b>Mai un errore verso l'utente in lettura.</b> File assente, illeggibile o rovinato: nessun sito ricordato e tema
    /// chiaro, come al primo avvio. La lettura non riscrive il file: un valore sconosciuto (scritto da una versione futura)
    /// resta lì finché l'utente non sceglie.
    /// </para>
    ///
    /// <para>
    /// <b>Scrittura atomica e rispettosa.</b> Si scrive un temporaneo e lo si rinomina sopra il file: un'interruzione non
    /// lascia mai un JSON a metà. Le chiavi che questa versione non conosce vengono conservate. Thread-safe.
    /// </para>
    /// </summary>
    public sealed class GlobalPrefsStore
    {
        public const string NomeFile = "global_prefs.json";

        /// <summary>Versione del formato: 1 era <c>app_prefs.json</c> (solo il cantiere), 2 è questo file.</summary>
        public const int VersioneSchema = 2;

        internal const string ChiaveVersione = "SchemaVersion";
        internal const string ChiaveSito = "ActiveSiteId";
        internal const string ChiaveTema = "Tema";
        internal const string TemaScuro = "scuro";
        internal const string TemaChiaro = "chiaro";

        /// <summary>Il file della versione 1, con il cantiere attivo: letto una volta sola, se questo file non esiste ancora.</summary>
        internal const string NomeFileStoricoSito = "app_prefs.json";
        internal const string ChiaveStoricaSito = "CantiereAttivo";

        /// <summary>Il file del tema prima di questo: letto una volta sola, se questo file non esiste ancora.</summary>
        internal const string NomeFileStoricoTema = "tema.json";
        internal const string ChiaveStoricaTema = "scuro";

        /// <summary>
        /// I file delle versioni precedenti da cui <see cref="ImportaPreferenzeStoriche"/> ricava le preferenze, alla radice
        /// della cartella dati. Una volta che <see cref="NomeFile"/> esiste non vengono più letti: la migrazione dei siti
        /// li sposta in archivio con gli altri originali.
        /// </summary>
        public static IReadOnlyList<string> FileStorici { get; } = [NomeFileStoricoSito, NomeFileStoricoTema];

        private static readonly JsonSerializerOptions OpzioniScrittura = new() { WriteIndented = true };

        private static readonly Lazy<GlobalPrefsStore> _predefinito = new(() => new GlobalPrefsStore(() => CartellaDati.File(NomeFile), CrashReporter.RegistraAnomalia));

        private readonly Func<string> _percorsoFile;
        private readonly object _lock = new();

        private readonly Action<string, Exception?> _anomalia;

        /// <param name="percorsoFile">Il file, calcolato a ogni uso: la cartella dati si sceglie all'avvio.</param>
        /// <param name="anomalia">Dove dire che il file non si legge; null per non dirlo.</param>
        public GlobalPrefsStore(Func<string> percorsoFile, Action<string, Exception?>? anomalia = null)
        {
            _anomalia = anomalia ?? ((_, _) => { });
            _percorsoFile = percorsoFile ?? throw new ArgumentNullException(nameof(percorsoFile));
        }

        /// <summary>Le preferenze nella cartella dati dell'applicazione.</summary>
        public static GlobalPrefsStore Predefinito => _predefinito.Value;

        public string PercorsoFile
        {
            get
            {
                string percorso = _percorsoFile();
                if (string.IsNullOrWhiteSpace(percorso) || !Path.IsPathFullyQualified(percorso))
                    throw new InvalidOperationException($"Il file delle preferenze deve essere un percorso completo: '{percorso}'.");
                return percorso;
            }
        }

        /// <summary>
        /// L'ultimo sito scelto, o <see langword="null"/> se non ce n'è uno ben formato. Quale sito esista davvero lo decide
        /// chi legge (<see cref="GestoreSiti"/>): un sito non più registrato fa aprire quello predefinito.
        /// </summary>
        public SiteId? LeggiSitoAttivo()
        {
            lock (_lock)
            {
                return LeggiRadice()?[ChiaveSito] is JsonValue valore &&
                       valore.TryGetValue(out string? testo) &&
                       SiteId.TryParse(testo, out var id)
                    ? id
                    : null;
            }
        }

        /// <summary>
        /// Ricorda <paramref name="id"/> come ultimo sito scelto. Lancia <see cref="IOException"/> o
        /// <see cref="UnauthorizedAccessException"/> se il file non è scrivibile: decide il chiamante se è grave.
        /// </summary>
        public void SalvaSitoAttivo(SiteId id)
        {
            if (id.IsVuoto) throw new ArgumentException("Sito non indicato.", nameof(id));
            Aggiorna(radice => radice[ChiaveSito] = id.Valore);
        }

        /// <summary>Vero se l'ultima volta il tema era scuro; chiaro se non è mai stato scelto.</summary>
        public bool LeggiTemaScuro()
        {
            lock (_lock)
            {
                return LeggiRadice()?[ChiaveTema] is JsonValue valore &&
                       valore.TryGetValue(out string? testo) &&
                       string.Equals(testo, TemaScuro, StringComparison.Ordinal);
            }
        }

        /// <summary>Ricorda il tema. Come <see cref="SalvaSitoAttivo"/>, lancia se il file non è scrivibile.</summary>
        public void SalvaTemaScuro(bool scuro) => Aggiorna(radice => radice[ChiaveTema] = scuro ? TemaScuro : TemaChiaro);

        /// <summary>
        /// Al primo avvio di questa versione: se il file non esiste ancora, lo crea con il cantiere e il tema scritti dalle
        /// versioni precedenti (<c>app_prefs.json</c>, <c>tema.json</c>, accanto a questo file), così il tecnico ritrova il
        /// programma com'era. I file vecchi non vengono toccati: li archivia, verificati, la migrazione dei siti.
        /// </summary>
        /// <returns>Vero se il file è stato creato ora.</returns>
        public bool ImportaPreferenzeStoriche()
        {
            lock (_lock)
            {
                string percorso = PercorsoFile;
                if (File.Exists(percorso)) return false;

                string cartella = Path.GetDirectoryName(percorso) ?? string.Empty;
                var radice = new JsonObject { [ChiaveVersione] = VersioneSchema };

                if (LeggiOggetto(Path.Combine(cartella, NomeFileStoricoSito))?[ChiaveStoricaSito] is JsonValue sito &&
                    sito.TryGetValue(out string? testo) && SiteId.TryParse(testo, out var id))
                {
                    radice[ChiaveSito] = id.Valore;
                }

                if (LeggiOggetto(Path.Combine(cartella, NomeFileStoricoTema))?[ChiaveStoricaTema] is JsonValue tema &&
                    tema.GetValueKind() == JsonValueKind.True)
                {
                    radice[ChiaveTema] = TemaScuro;
                }

                if (radice.Count == 1) return false; // nulla da portare: il file nascerà alla prima scelta

                Scrivi(percorso, radice);
                return true;
            }
        }

        private void Aggiorna(Action<JsonObject> modifica)
        {
            lock (_lock)
            {
                JsonObject radice = LeggiRadice() ?? new JsonObject();
                radice[ChiaveVersione] = VersioneSchema;
                modifica(radice);
                Scrivi(PercorsoFile, radice);
            }
        }

        private void Scrivi(string percorso, JsonObject radice)
        {
            string? cartella = Path.GetDirectoryName(percorso);
            if (!string.IsNullOrEmpty(cartella)) Directory.CreateDirectory(cartella);

            string temporaneo = percorso + ".tmp";
            try
            {
                File.WriteAllText(temporaneo, radice.ToJsonString(OpzioniScrittura));
                File.Move(temporaneo, percorso, overwrite: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                try { File.Delete(temporaneo); }
                catch (Exception pulizia) when (pulizia is IOException or UnauthorizedAccessException)
                {
                    _anomalia($"Preferenze: temporaneo di {NomeFile} non eliminato", pulizia);
                }
                throw;
            }
        }

        /// <summary>Il contenuto del file come oggetto JSON; <see langword="null"/> se manca o non è un oggetto valido.</summary>
        private JsonObject? LeggiRadice() => LeggiOggetto(PercorsoFile);

        private JsonObject? LeggiOggetto(string percorso)
        {
            try
            {
                if (!File.Exists(percorso)) return null;
                return JsonNode.Parse(File.ReadAllText(percorso)) as JsonObject;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                _anomalia($"Preferenze: {Path.GetFileName(percorso)} non leggibile, si usano i valori predefiniti", ex);
                return null;
            }
        }
    }
}
