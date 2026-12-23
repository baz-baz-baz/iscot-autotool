using System;
using System.IO;
using System.Text.Json;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.Percorsi;

namespace PersonalAutomationTool.Sites.ImcAvMilano.Core.Profilo
{
    /// <summary>
    /// Lettura e scrittura di <c>profilo_utente.json</c> nella cartella di IMC AV Milano (<see cref="PercorsiMilano"/>,
    /// quindi per utente Windows: su un PC condiviso ognuno ha il suo). Il file sta con gli altri dati locali e
    /// sparisce con "Reset a fabbrica" come loro.
    /// </summary>
    public sealed class ProfiloUtenteStore
    {
        public const string NomeFile = "profilo_utente.json";

        private const string ChiaveNome = "nome";
        private const string ChiaveCognome = "cognome";
        private const string ChiaveCid = "cid";

        private readonly string _percorsoFile;

        public ProfiloUtenteStore(string percorsoFile)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(percorsoFile);
            _percorsoFile = percorsoFile;
        }

        /// <summary>Il file nella cartella di IMC AV Milano.</summary>
        public static ProfiloUtenteStore Predefinito() => new(PercorsiMilano.DataFile(NomeFile));

        public string PercorsoFile => _percorsoFile;

        /// <summary>
        /// Profilo salvato, già normalizzato. File assente, illeggibile o non valido: profilo vuoto, senza
        /// errori a video — al peggio nessun campo viene precompilato, che è esattamente la situazione di prima.
        /// </summary>
        public ProfiloUtente Carica()
        {
            try
            {
                if (!File.Exists(_percorsoFile)) return ProfiloUtente.Vuoto;

                using var documento = JsonDocument.Parse(File.ReadAllText(_percorsoFile));
                if (documento.RootElement.ValueKind != JsonValueKind.Object) return ProfiloUtente.Vuoto;

                return new ProfiloUtente(
                    LeggiStringa(documento.RootElement, ChiaveNome),
                    LeggiStringa(documento.RootElement, ChiaveCognome),
                    LeggiStringa(documento.RootElement, ChiaveCid)).Normalizzato();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
            {
                // Come per la configurazione di LOG & DUMP: un file rovinato non è un errore da segnalare, al
                // prossimo salvataggio dal riquadro del profilo viene riscritto.
                System.Diagnostics.Debug.WriteLine($"Profilo utente non leggibile ({_percorsoFile}), campi non precompilati: {ex.Message}");
                return ProfiloUtente.Vuoto;
            }
        }

        /// <summary>
        /// Scrive il profilo (normalizzato) passando da un file temporaneo, così un'interruzione a metà non
        /// lascia mai un file troncato. Le eccezioni di I/O arrivano al chiamante, che le mostra.
        /// </summary>
        public void Salva(ProfiloUtente profilo)
        {
            ArgumentNullException.ThrowIfNull(profilo);
            ProfiloUtente pulito = profilo.Normalizzato();

            string? cartella = Path.GetDirectoryName(_percorsoFile);
            if (!string.IsNullOrEmpty(cartella)) Directory.CreateDirectory(cartella);

            string temporaneo = _percorsoFile + ".tmp";
            using (var flusso = File.Create(temporaneo))
            using (var json = new Utf8JsonWriter(flusso, new JsonWriterOptions { Indented = true }))
            {
                json.WriteStartObject();
                json.WriteString(ChiaveNome, pulito.Nome);
                json.WriteString(ChiaveCognome, pulito.Cognome);
                json.WriteString(ChiaveCid, pulito.Cid);
                json.WriteEndObject();
            }
            File.Move(temporaneo, _percorsoFile, overwrite: true);
        }

        private static string LeggiStringa(JsonElement oggetto, string chiave) =>
            oggetto.TryGetProperty(chiave, out var valore) && valore.ValueKind == JsonValueKind.String
                ? valore.GetString() ?? string.Empty
                : string.Empty;
    }
}
