using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using PersonalAutomationTool.Shell.Infrastruttura;
using PersonalAutomationTool.Shell.Siti;

namespace PersonalAutomationTool.Sites.ImcFiorenza
{
    /// <summary>
    /// Il profilo di chi lavora a IMC Fiorenza (AUDIT_SITI.md §9, Q2): nome e cognome nel file <c>profilo_utente.json</c>
    /// della cartella del sito. È soltanto di Fiorenza: cambiarlo qui non tocca il profilo di IMC AV Milano. Il file si
    /// legge all'attivazione (<see cref="Carica"/>); prima, e se manca o è rovinato, il profilo è vuoto. Dal thread UI.
    /// </summary>
    public sealed partial class ProfiloFiorenza : ViewModelBase, IProfiloSito
    {
        /// <summary>Il nome del file nella cartella del sito.</summary>
        public const string NomeFile = "profilo_utente.json";

        private const string ChiaveNome = "nome";
        private const string ChiaveCognome = "cognome";

        private string? _percorsoFile;
        private string _nome = string.Empty;
        private string _cognome = string.Empty;

        /// <summary>Il file del profilo, dopo <see cref="Carica"/>; null prima.</summary>
        public string? PercorsoFile => _percorsoFile;

        public string Nome => _nome;
        public string Cognome => _cognome;
        public bool Vuoto => _nome.Length == 0 && _cognome.Length == 0;
        public string NomeCompleto => $"{_nome} {_cognome}".Trim();

        public string Iniziali
        {
            get
            {
                string n = PrimaLettera(_nome), c = PrimaLettera(_cognome);
                if (n.Length > 0 && c.Length > 0) return (n + c).ToUpperInvariant();

                string presente = n.Length > 0 ? _nome : _cognome;
                return new string([.. presente.Where(char.IsLetterOrDigit).Take(2)]).ToUpperInvariant();
            }
        }

        public string Suggerimento => "Il tuo profilo di IMC Fiorenza, ricordato anche a PC spento";

        public string Spiegazione =>
            "Resta salvato su questo PC anche dopo averlo spento. Vale solo per IMC Fiorenza: il profilo di IMC AV Milano è separato.";

        public string SpiegazioneImpostazioni =>
            " — vale solo per IMC Fiorenza. Resta salvato su questo PC anche dopo averlo spento, e ogni campo resta modificabile.";

        public string NotaCognome => string.Empty;

        /// <summary>Legge il profilo dal file del sito. Un file assente o rovinato vale come profilo vuoto.</summary>
        /// <param name="cartellaSito">La cartella di IMC Fiorenza (<see cref="ISiteHost.CartellaSito"/>).</param>
        public void Carica(string cartellaSito)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(cartellaSito);
            _percorsoFile = Path.Combine(cartellaSito, NomeFile);
            var (nome, cognome) = Leggi(_percorsoFile);
            Imposta(nome, cognome);
        }

        public string? Salva(string nome, string cognome)
        {
            if (_percorsoFile is not { } percorso) return "Impossibile salvare il profilo: IMC Fiorenza non è attivo.";

            string nomePulito = Pulisci(nome), cognomePulito = Pulisci(cognome);
            try
            {
                Scrivi(percorso, nomePulito, cognomePulito);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return $"Impossibile salvare il profilo: {ex.Message}";
            }

            Imposta(nomePulito, cognomePulito);
            return null;
        }

        private void Imposta(string nome, string cognome)
        {
            if (nome == _nome && cognome == _cognome) return;
            _nome = nome;
            _cognome = cognome;
            OnPropertyChanged(nameof(Nome));
            OnPropertyChanged(nameof(Cognome));
            OnPropertyChanged(nameof(Vuoto));
            OnPropertyChanged(nameof(NomeCompleto));
            OnPropertyChanged(nameof(Iniziali));
        }

        internal static (string Nome, string Cognome) Leggi(string percorso)
        {
            try
            {
                if (!File.Exists(percorso)) return (string.Empty, string.Empty);

                using var documento = JsonDocument.Parse(File.ReadAllText(percorso));
                if (documento.RootElement.ValueKind != JsonValueKind.Object) return (string.Empty, string.Empty);

                return (Pulisci(LeggiStringa(documento.RootElement, ChiaveNome)),
                        Pulisci(LeggiStringa(documento.RootElement, ChiaveCognome)));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
            {
                // Un file rovinato non è un errore da segnalare: al prossimo salvataggio viene riscritto.
                System.Diagnostics.Debug.WriteLine($"Profilo di IMC Fiorenza non leggibile ({percorso}): {ex.Message}");
                return (string.Empty, string.Empty);
            }
        }

        private static void Scrivi(string percorso, string nome, string cognome)
        {
            string? cartella = Path.GetDirectoryName(percorso);
            if (!string.IsNullOrEmpty(cartella)) Directory.CreateDirectory(cartella);

            string temporaneo = percorso + ".tmp";
            using (var flusso = File.Create(temporaneo))
            using (var json = new Utf8JsonWriter(flusso, new JsonWriterOptions { Indented = true }))
            {
                json.WriteStartObject();
                json.WriteString(ChiaveNome, nome);
                json.WriteString(ChiaveCognome, cognome);
                json.WriteEndObject();
            }
            File.Move(temporaneo, percorso, overwrite: true);
        }

        private static string LeggiStringa(JsonElement oggetto, string chiave) =>
            oggetto.TryGetProperty(chiave, out var valore) && valore.ValueKind == JsonValueKind.String
                ? valore.GetString() ?? string.Empty
                : string.Empty;

        private static string Pulisci(string? testo) =>
            string.IsNullOrWhiteSpace(testo) ? string.Empty : SpaziMultipli().Replace(testo.Trim(), " ");

        private static string PrimaLettera(string testo)
        {
            foreach (char ch in testo)
            {
                if (char.IsLetterOrDigit(ch)) return ch.ToString();
            }
            return string.Empty;
        }

        [GeneratedRegex(@"\s+")]
        private static partial Regex SpaziMultipli();
    }
}
