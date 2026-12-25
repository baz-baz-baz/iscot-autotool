using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using PersonalAutomationTool.Shell.Infrastruttura;
using PersonalAutomationTool.Shell.Siti;
using PersonalAutomationTool.Sites.ImcFiorenza.TimbroFirma;

namespace PersonalAutomationTool.Sites.ImcFiorenza
{
    /// <summary>
    /// Il profilo di chi lavora a IMC Fiorenza (AUDIT_SITI.md §9, Q2): nome, cognome e CID nel file <c>profilo_utente.json</c>
    /// della cartella del sito. È soltanto di Fiorenza: cambiarlo qui non tocca il profilo di IMC AV Milano. Il file si
    /// legge all'attivazione (<see cref="Carica"/>); prima, e se manca o è rovinato, il profilo è vuoto. Dal thread UI.
    ///
    /// <para>
    /// Con il CID c'è la firma in PNG: il file scelto si copia in <see cref="FileFirma"/>, nella stessa cartella, e da lì in poi l'originale non
    /// serve più. Né l'uno né l'altra lasciano questo PC, se non dentro i documenti del tecnico.
    /// </para>
    /// </summary>
    public sealed partial class ProfiloFiorenza : ViewModelBase, IProfiloSito
    {
        /// <summary>Il nome del file nella cartella del sito.</summary>
        public const string NomeFile = "profilo_utente.json";

        private const string ChiaveNome = "nome";
        private const string ChiaveCognome = "cognome";
        private const string ChiaveCid = "cid";
        private const string ChiaveFirma = "firma";

        /// <summary>La copia della firma, nella cartella del sito: è ciò che si scrive nel profilo.</summary>
        internal const string FileFirma = "signature/user_signature.png";

        private string? _percorsoFile;
        private string _nome = string.Empty;
        private string _cognome = string.Empty;
        private string _cid = string.Empty;

        /// <summary>CID e firma insieme: i documenti si generano fuori dal thread UI, e non devono vederne uno nuovo e uno vecchio.</summary>
        private volatile TimbroIscot _timbro = TimbroIscot.Vuoto;

        /// <summary>Il file del profilo, dopo <see cref="Carica"/>; null prima.</summary>
        public string? PercorsoFile => _percorsoFile;

        public string Nome => _nome;
        public string Cognome => _cognome;

        /// <summary>Sempre in maiuscolo, comunque sia scritto nel file.</summary>
        public string Cid => _cid;

        /// <summary>CID e firma per il riquadro «Timbro e Firma» di ISCOT. Da qualunque thread.</summary>
        public TimbroIscot Timbro => _timbro;

        /// <summary>La firma salvata su questo PC non si legge più: il motivo; altrimenti null.</summary>
        public string? ProblemaFirma { get; private set; }
        public bool Vuoto => _nome.Length == 0 && _cognome.Length == 0;
        public string NomeCompleto => $"{_nome} {_cognome}".Trim();

        /// <summary>
        /// Il tecnico come lo chiede il foglio di lavoro, «Nome Manutentore-Matr./Abilitazione»: «Rossi Mario - 12345». Senza CID resta
        /// il nome; senza nome è vuoto, perché un CID da solo non dice chi ha lavorato.
        /// </summary>
        public string Manutentore => Vuoto ? string.Empty : $"{_cognome} {_nome}".Trim() + (_cid.Length > 0 ? $" - {_cid}" : string.Empty);

        /// <summary>Lo stesso tecnico come lo scrive la NC manuale, «TECNICO MIS/CNT»: «12345 - Rossi Mario».</summary>
        public string Tecnico => Vuoto ? string.Empty : (_cid.Length > 0 ? $"{_cid} - " : string.Empty) + $"{_cognome} {_nome}".Trim();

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
            "Cognome, nome e CID compilano da soli il manutentore nel foglio di lavoro e il tecnico nella NC manuale; il cognome va anche nelle cartelle di Nuovo intervento, il CID nel riquadro «Timbro e Firma» di ISCOT. Resta salvato su questo PC anche dopo averlo spento. Vale solo per IMC Fiorenza: il profilo di IMC AV Milano è separato.";

        public string SpiegazioneImpostazioni =>
            " — cognome, nome e CID compilano da soli il manutentore nel foglio di lavoro e il tecnico nella NC manuale; il cognome va anche nelle cartelle di Nuovo intervento, il CID nel riquadro «Timbro e Firma» di ISCOT. Vale solo per IMC Fiorenza. Resta salvato su questo PC anche dopo averlo spento, e ogni campo resta modificabile.";

        public string NotaCognome => string.Empty;

        /// <summary>Legge il profilo dal file del sito. Un file assente o rovinato vale come profilo vuoto.</summary>
        /// <param name="cartellaSito">La cartella di IMC Fiorenza (<see cref="ISiteHost.CartellaSito"/>).</param>
        /// <param name="anomalia">Il log del sito: un profilo rovinato va detto, perché i documenti nascerebbero senza tecnico.</param>
        public void Carica(string cartellaSito, Action<string, Exception?>? anomalia = null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(cartellaSito);
            _percorsoFile = Path.Combine(cartellaSito, NomeFile);
            var (nome, cognome, cid, firma) = Leggi(_percorsoFile, anomalia);
            Imposta(nome, cognome, cid, firma ? LeggiFirma(cartellaSito, anomalia) : null);
        }

        public string? Salva(string nome, string cognome, string cid)
        {
            if (_percorsoFile is not { } percorso) return "Impossibile salvare il profilo: IMC Fiorenza non è attivo.";

            string nomePulito = Pulisci(nome), cognomePulito = Pulisci(cognome), cidPulito = TimbroIscot.Maiuscolo(cid);
            try
            {
                Scrivi(percorso, nomePulito, cognomePulito, cidPulito, ConFirma);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return $"Impossibile salvare il profilo: {ex.Message}";
            }

            Imposta(nomePulito, cognomePulito, cidPulito, _timbro.Firma);
            return null;
        }

        /// <summary>Copia la firma nella cartella del sito e la usa da adesso. Restituisce il messaggio d'errore da mostrare, o null se è salvata.</summary>
        public string? SalvaFirma(ImmagineFirma firma)
        {
            ArgumentNullException.ThrowIfNull(firma);
            if (_percorsoFile is not { } percorso) return "Impossibile salvare la firma: IMC Fiorenza non è attivo.";
            try
            {
                // Prima l'immagine e poi il profilo che la nomina: se si ferma a metà, non c'è mai un profilo senza la sua firma.
                ScritturaAtomica.Scrivi(PercorsoFirma(percorso), firma.Png);
                Scrivi(percorso, _nome, _cognome, _cid, conFirma: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return $"Impossibile salvare la firma: {ex.Message}";
            }
            ProblemaFirma = null;
            Imposta(_nome, _cognome, _cid, firma);
            return null;
        }

        /// <summary>Elimina la firma da questo PC. Restituisce il messaggio d'errore da mostrare, o null se non c'è più.</summary>
        public string? TogliFirma()
        {
            if (_percorsoFile is not { } percorso) return "Impossibile togliere la firma: IMC Fiorenza non è attivo.";
            try
            {
                Scrivi(percorso, _nome, _cognome, _cid, conFirma: false);
                ProblemaFirma = null;
                Imposta(_nome, _cognome, _cid, firma: null);
                if (File.Exists(PercorsoFirma(percorso))) File.Delete(PercorsoFirma(percorso));
                return null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return $"La firma non si è potuta eliminare dal PC: {ex.Message}";
            }
        }

        /// <summary>Il profilo nomina una firma, anche se adesso non si legge: salvando il nome non la si dimentica.</summary>
        private bool ConFirma => _timbro.Firma is not null || ProblemaFirma is not null;

        private static string PercorsoFirma(string percorsoProfilo) => Path.Combine(Path.GetDirectoryName(percorsoProfilo)!, FileFirma.Replace('/', Path.DirectorySeparatorChar));

        private ImmagineFirma? LeggiFirma(string cartellaSito, Action<string, Exception?>? anomalia)
        {
            ProblemaFirma = null;
            try
            {
                return ImmagineFirma.DaFile(PercorsoFirma(Path.Combine(cartellaSito, NomeFile)));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                ProblemaFirma = "La firma salvata su questo PC non si legge più: caricala di nuovo.";
                anomalia?.Invoke("IMC Fiorenza: firma del tecnico non leggibile, i documenti escono senza finché non la si ricarica", ex);
                return null;
            }
        }

        private void Imposta(string nome, string cognome, string cid, ImmagineFirma? firma)
        {
            if (cid != _timbro.Cid || firma != _timbro.Firma)
            {
                _timbro = new TimbroIscot(cid, firma);
                OnPropertyChanged(nameof(Timbro));
            }
            if (nome == _nome && cognome == _cognome && cid == _cid) return;
            _nome = nome;
            _cognome = cognome;
            _cid = cid;
            OnPropertyChanged(nameof(Nome));
            OnPropertyChanged(nameof(Cognome));
            OnPropertyChanged(nameof(Cid));
            OnPropertyChanged(nameof(Vuoto));
            OnPropertyChanged(nameof(NomeCompleto));
            OnPropertyChanged(nameof(Manutentore));
            OnPropertyChanged(nameof(Tecnico));
            OnPropertyChanged(nameof(Iniziali));
        }

        /// <returns>Anche se il profilo ha una firma: il file è sempre <see cref="FileFirma"/>, mai un altro scritto a mano nel profilo.</returns>
        internal static (string Nome, string Cognome, string Cid, bool Firma) Leggi(string percorso, Action<string, Exception?>? anomalia = null)
        {
            try
            {
                if (!File.Exists(percorso)) return (string.Empty, string.Empty, string.Empty, false);

                using var documento = JsonDocument.Parse(File.ReadAllText(percorso));
                if (documento.RootElement.ValueKind != JsonValueKind.Object) return (string.Empty, string.Empty, string.Empty, false);

                return (Pulisci(LeggiStringa(documento.RootElement, ChiaveNome)),
                        Pulisci(LeggiStringa(documento.RootElement, ChiaveCognome)),
                        TimbroIscot.Maiuscolo(LeggiStringa(documento.RootElement, ChiaveCid)),
                        LeggiStringa(documento.RootElement, ChiaveFirma) == FileFirma);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
            {
                // Nessun avviso a video: il profilo vuoto si vede, e al prossimo salvataggio il file viene riscritto.
                anomalia?.Invoke("IMC Fiorenza: profilo del tecnico non leggibile, resta vuoto finché non lo si riscrive", ex);
                return (string.Empty, string.Empty, string.Empty, false);
            }
        }

        private static void Scrivi(string percorso, string nome, string cognome, string cid, bool conFirma)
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
                json.WriteString(ChiaveCid, cid);
                if (conFirma) json.WriteString(ChiaveFirma, FileFirma);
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
