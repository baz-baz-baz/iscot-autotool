using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;

namespace PersonalAutomationTool.Core.RealtimeImc
{
    /// <summary>Contenuto di <c>realtime_outlook.json</c>.</summary>
    /// <param name="Sottocartella">
    /// Dove cercare, sotto Posta in arrivo: vuoto per Posta in arrivo stessa, altrimenti il nome di una sua
    /// sottocartella o un percorso di sottocartelle separate da <c>\</c> (es. <c>Report\Realtime</c>).
    /// Si imposta a mano nel file, che resta su questo PC.
    /// </param>
    public sealed record DatiRealtimeOutlook(string Sottocartella, VersioneRealtimeScaricata? UltimaVersione)
    {
        public static DatiRealtimeOutlook Vuoti { get; } = new(string.Empty, null);
    }

    /// <summary>
    /// <c>realtime_outlook.json</c> nella cartella dati (<see cref="AppPaths.DataFolder"/>, cioè
    /// <c>%LOCALAPPDATA%\iscot-autotool</c>: fuori dal repository e per utente Windows). Contiene la sottocartella di
    /// Outlook da usare e l'ultima versione scaricata (EntryID della mail, ricezione, dimensione, SHA-256): nessun
    /// indirizzo, mittente o oggetto. Sparisce con "Reset a fabbrica" come gli altri dati locali.
    /// </summary>
    public sealed class ArchivioRealtimeOutlook
    {
        public const string NomeFile = "realtime_outlook.json";

        private const string ChiaveSottocartella = "sottocartellaPostaInArrivo";
        private const string ChiaveUltima = "ultimaVersione";
        private const string ChiaveEntryId = "entryId";
        private const string ChiaveRicevuta = "ricevuta";
        private const string ChiaveDimensione = "dimensione";
        private const string ChiaveSha256 = "sha256";
        private const string ChiaveScaricataIl = "scaricataIl";
        private const string FormatoData = "yyyy-MM-ddTHH:mm:ss";

        private readonly string _percorsoFile;
        private readonly object _lock = new();

        public ArchivioRealtimeOutlook(string percorsoFile)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(percorsoFile);
            _percorsoFile = percorsoFile;
        }

        /// <summary>Il file nella cartella dati dell'applicazione. Solo dopo <see cref="AppPaths.Initialize"/>.</summary>
        public static ArchivioRealtimeOutlook Predefinito() => new(AppPaths.DataFile(NomeFile));

        public string PercorsoFile => _percorsoFile;

        /// <summary>
        /// Il contenuto del file. Assente, illeggibile o rovinato: dati vuoti, senza errori — al peggio il prossimo
        /// allegato viene scaricato e confrontato con il PDF già presente, che non viene riscritto se è uguale.
        /// </summary>
        public DatiRealtimeOutlook Carica()
        {
            lock (_lock) return CaricaInterno();
        }

        /// <summary>
        /// Ricorda <paramref name="versione"/> come ultima scaricata, lasciando com'è la sottocartella (che l'utente
        /// può aver scritto a mano nel file). Scrittura atomica: file temporaneo, poi sostituzione.
        /// </summary>
        public void SalvaUltimaVersione(VersioneRealtimeScaricata versione)
        {
            ArgumentNullException.ThrowIfNull(versione);
            lock (_lock)
            {
                var attuali = CaricaInterno();
                Scrivi(attuali with { UltimaVersione = versione });
            }
        }

        /// <summary>Imposta la sottocartella di Posta in arrivo (vuota: Posta in arrivo stessa).</summary>
        public void SalvaSottocartella(string? sottocartella)
        {
            lock (_lock)
            {
                var attuali = CaricaInterno();
                Scrivi(attuali with { Sottocartella = NormalizzaSottocartella(sottocartella) });
            }
        }

        /// <summary>Spazi tolti, separatori uniformati a <c>\</c>, nessun separatore in testa o in coda.</summary>
        public static string NormalizzaSottocartella(string? sottocartella)
        {
            if (string.IsNullOrWhiteSpace(sottocartella)) return string.Empty;
            var parti = sottocartella.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            return string.Join('\\', parti);
        }

        private DatiRealtimeOutlook CaricaInterno()
        {
            try
            {
                if (!File.Exists(_percorsoFile)) return DatiRealtimeOutlook.Vuoti;

                using var documento = JsonDocument.Parse(File.ReadAllText(_percorsoFile));
                var radice = documento.RootElement;
                if (radice.ValueKind != JsonValueKind.Object) return DatiRealtimeOutlook.Vuoti;

                string sottocartella = NormalizzaSottocartella(LeggiStringa(radice, ChiaveSottocartella));
                VersioneRealtimeScaricata? ultima = null;
                if (radice.TryGetProperty(ChiaveUltima, out var u) && u.ValueKind == JsonValueKind.Object)
                {
                    string entryId = LeggiStringa(u, ChiaveEntryId);
                    string sha = LeggiStringa(u, ChiaveSha256);
                    if (entryId.Length > 0 && sha.Length > 0 &&
                        LeggiData(u, ChiaveRicevuta) is { } ricevuta &&
                        u.TryGetProperty(ChiaveDimensione, out var d) && d.ValueKind == JsonValueKind.Number && d.TryGetInt64(out long dimensione))
                    {
                        ultima = new VersioneRealtimeScaricata(entryId, ricevuta, dimensione, sha,
                            LeggiData(u, ChiaveScaricataIl) ?? DateTime.MinValue);
                    }
                }
                return new DatiRealtimeOutlook(sottocartella, ultima);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
            {
                System.Diagnostics.Debug.WriteLine($"Realtime da Outlook: {NomeFile} non leggibile, si riparte da zero: {ex.Message}");
                return DatiRealtimeOutlook.Vuoti;
            }
        }

        private void Scrivi(DatiRealtimeOutlook dati)
        {
            string? cartella = Path.GetDirectoryName(_percorsoFile);
            if (!string.IsNullOrEmpty(cartella)) Directory.CreateDirectory(cartella);

            // Il temporaneo finisce in ".tmp": MonitorConfigurazione guarda solo i ".json" e vede soltanto la rinomina finale.
            string temporaneo = _percorsoFile + ".tmp";
            using (var flusso = File.Create(temporaneo))
            using (var json = new Utf8JsonWriter(flusso, new JsonWriterOptions { Indented = true }))
            {
                json.WriteStartObject();
                json.WriteString(ChiaveSottocartella, dati.Sottocartella);
                if (dati.UltimaVersione is { } v)
                {
                    json.WriteStartObject(ChiaveUltima);
                    json.WriteString(ChiaveEntryId, v.EntryId);
                    json.WriteString(ChiaveRicevuta, v.Ricevuta.ToString(FormatoData, CultureInfo.InvariantCulture));
                    json.WriteNumber(ChiaveDimensione, v.Dimensione);
                    json.WriteString(ChiaveSha256, v.Sha256);
                    json.WriteString(ChiaveScaricataIl, v.ScaricataIl.ToString(FormatoData, CultureInfo.InvariantCulture));
                    json.WriteEndObject();
                }
                json.WriteEndObject();
            }
            File.Move(temporaneo, _percorsoFile, overwrite: true);
        }

        private static string LeggiStringa(JsonElement oggetto, string chiave) =>
            oggetto.TryGetProperty(chiave, out var valore) && valore.ValueKind == JsonValueKind.String
                ? valore.GetString() ?? string.Empty
                : string.Empty;

        private static DateTime? LeggiData(JsonElement oggetto, string chiave) =>
            DateTime.TryParseExact(LeggiStringa(oggetto, chiave), FormatoData, CultureInfo.InvariantCulture, DateTimeStyles.None, out var data)
                ? data
                : null;
    }

    /// <summary>
    /// Registro locale delle verifiche su Outlook: <c>realtime_outlook.log</c> nella cartella dati, una riga per
    /// verifica, ruotato oltre <see cref="DimensioneMassima"/> (cioè dopo mesi). Fuori da LOG &amp; DUMP e fuori dal
    /// repository; nessun dato della mail oltre alla sua ora di ricezione. Non lancia mai.
    /// </summary>
    public sealed class RegistroRealtimeOutlook
    {
        public const string NomeFile = "realtime_outlook.log";
        public const string NomeFilePrecedente = "realtime_outlook.old.log";
        internal const long DimensioneMassima = 256 * 1024;

        private readonly string _percorsoFile;
        private readonly object _lock = new();

        public RegistroRealtimeOutlook(string percorsoFile)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(percorsoFile);
            _percorsoFile = percorsoFile;
        }

        public static RegistroRealtimeOutlook Predefinito() => new(AppPaths.DataFile(NomeFile));

        public string PercorsoFile => _percorsoFile;

        public static string Riga(EsitoVerificaRealtimeOutlook esito)
        {
            ArgumentNullException.ThrowIfNull(esito);
            var riga = new StringBuilder()
                .Append(esito.Quando.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture))
                .Append(esito.Manuale ? "  [manuale]     " : "  [automatica]  ")
                .Append(esito.Stato)
                .Append(" — ")
                .Append(esito.Messaggio);
            if (!string.IsNullOrWhiteSpace(esito.Dettaglio)) riga.Append(" (").Append(esito.Dettaglio).Append(')');
            return riga.ToString().Replace('\r', ' ').Replace('\n', ' ');
        }

        public void Scrivi(EsitoVerificaRealtimeOutlook esito)
        {
            lock (_lock)
            {
                try
                {
                    string? cartella = Path.GetDirectoryName(_percorsoFile);
                    if (!string.IsNullOrEmpty(cartella)) Directory.CreateDirectory(cartella);

                    var info = new FileInfo(_percorsoFile);
                    if (info.Exists && info.Length > DimensioneMassima)
                        File.Move(_percorsoFile, Path.Combine(cartella ?? string.Empty, NomeFilePrecedente), overwrite: true);

                    File.AppendAllText(_percorsoFile, Riga(esito) + Environment.NewLine, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Il registro è solo diagnostica: un disco pieno o un file bloccato non devono fermare la verifica.
                    System.Diagnostics.Debug.WriteLine($"Realtime da Outlook: registro non scritto: {ex.Message}");
                }
            }
        }
    }
}
