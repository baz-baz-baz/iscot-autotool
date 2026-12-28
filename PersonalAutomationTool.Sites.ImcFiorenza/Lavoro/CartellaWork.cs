using System;
using System.IO;
using System.Text.Json;
using PersonalAutomationTool.Shell.Infrastruttura;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Lavoro
{
    /// <summary>L'esito di <see cref="CartellaWork.Assicura"/>.</summary>
    public enum StatoWork
    {
        /// <summary>«work» c'è, con «Blueprints» dentro.</summary>
        Pronta,

        /// <summary>«work» c'è, ma «Blueprints» manca e non si riesce a crearla (es. un file con lo stesso nome).</summary>
        SenzaBlueprints,

        /// <summary>«work» non c'è e non si riesce a crearla: unità scollegata, permessi mancanti.</summary>
        NonRaggiungibile,
    }

    /// <summary>
    /// Unica fonte del percorso della cartella di lavoro di IMC Fiorenza, <c>{cartella base}\work</c>, e di <c>Blueprints</c>, che
    /// dentro di lei c'è sempre.
    ///
    /// <para>
    /// La cartella base è quella scelta nelle Impostazioni, salvata solo su questo PC in <c>work_path.json</c>, nella cartella
    /// del sito. Finché non se ne sceglie una è il Desktop. Nessun percorso è scritto nel codice.
    /// </para>
    ///
    /// <para>
    /// Una per attivazione del sito, creata dal modulo. Chi legge o scrive in «work» chiede <see cref="Percorso"/> ogni volta:
    /// dopo uno spostamento (<see cref="SpostamentoWork"/>) la lettura successiva dà già il percorso nuovo. Thread-safe.
    /// </para>
    /// </summary>
    public sealed class CartellaWork
    {
        /// <summary>Il nome della cartella: non cambia, cambia solo dove si trova.</summary>
        public const string NomeCartella = "work";

        /// <summary>La sottocartella che dentro «work» non deve mai mancare.</summary>
        public const string NomeBlueprints = "Blueprints";

        public const string NomeFileConfigurazione = "work_path.json";

        private const string ChiaveJson = "CartellaBase";

        private readonly string _fileConfigurazione;
        private readonly Action<string, Exception?> _anomalia;
        private readonly object _lock = new();

        /// <summary>La cartella che non si è riusciti a creare, già scritta nel log: si riprova spesso, basta una riga.</summary>
        private string? _segnalata;

        private string _cartellaBase;
        private bool _personalizzata;

        /// <param name="cartellaSito">La cartella di IMC Fiorenza, dove sta la configurazione.</param>
        /// <param name="desktop">La cartella base finché non se ne sceglie una; vedi <see cref="Desktop"/>.</param>
        /// <param name="anomalia">Dove segnalare una configurazione illeggibile o una cartella che non si crea.</param>
        public CartellaWork(string cartellaSito, Func<string> desktop, Action<string, Exception?> anomalia)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(cartellaSito);
            ArgumentNullException.ThrowIfNull(desktop);
            _anomalia = anomalia ?? throw new ArgumentNullException(nameof(anomalia));
            _fileConfigurazione = Path.Combine(cartellaSito, NomeFileConfigurazione);

            string? salvata = LeggiCartellaSalvata();
            _personalizzata = salvata is not null;
            _cartellaBase = salvata ?? Normalizza(desktop());
        }

        /// <summary>Il log del sito, anche per <see cref="SpostamentoWork"/>.</summary>
        internal Action<string, Exception?> Anomalia => _anomalia;

        /// <summary>La cartella che contiene «work» (es. il Desktop).</summary>
        public string CartellaBase
        {
            get { lock (_lock) return _cartellaBase; }
        }

        /// <summary>Vero se la cartella base è stata scelta dall'utente.</summary>
        public bool Personalizzata
        {
            get { lock (_lock) return _personalizzata; }
        }

        /// <summary>Il percorso di «work», senza toccare il disco.</summary>
        public string Percorso => Path.Combine(CartellaBase, NomeCartella);

        /// <summary>Il percorso di «Blueprints», senza toccare il disco.</summary>
        public string Blueprints => Path.Combine(Percorso, NomeBlueprints);

        /// <summary>
        /// Crea «work» e «Blueprints» se mancano, anche quando sono state eliminate a mano, e dice com'è andata. Ciò che c'è già non
        /// si tocca. Non lancia. Può durare secondi su un percorso di rete: fuori dal thread UI.
        /// </summary>
        public StatoWork Assicura()
        {
            string percorso = Percorso;
            if (!Crea(percorso)) return StatoWork.NonRaggiungibile;
            if (!Crea(Path.Combine(percorso, NomeBlueprints))) return StatoWork.SenzaBlueprints;
            _segnalata = null;
            return StatoWork.Pronta;
        }

        /// <summary>
        /// «work», o la cartella più vicina che c'è risalendo: da lì si comincia a cercare un file. Null se non c'è nemmeno l'unità. Non crea nulla e
        /// non lancia. Può durare secondi su un percorso di rete: fuori dal thread UI.
        /// </summary>
        public string? PiuVicina()
        {
            string? cartella = Percorso;
            while (cartella is not null && !Directory.Exists(cartella)) cartella = Path.GetDirectoryName(cartella);
            return cartella;
        }

        private bool Crea(string cartella)
        {
            try
            {
                Directory.CreateDirectory(cartella); // non fa nulla se c'è già
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
            {
                if (Interlocked.Exchange(ref _segnalata, cartella) != cartella) _anomalia($"IMC Fiorenza: cartella non disponibile ({cartella})", ex);
                return false;
            }
        }

        /// <summary>
        /// Salva la nuova cartella base e la rende attiva. Solo per <see cref="SpostamentoWork"/>, a contenuto già copiato e
        /// verificato. Se il salvataggio non riesce lancia, e il percorso in uso resta quello di prima.
        /// </summary>
        internal void ImpostaCartellaBase(string nuovaBase)
        {
            // Prima di normalizzare: GetFullPath renderebbe assoluto un percorso relativo, a partire dalla cartella del processo.
            if (string.IsNullOrWhiteSpace(nuovaBase) || !Path.IsPathFullyQualified(nuovaBase.Trim()))
                throw new ArgumentException("La cartella base deve essere un percorso completo.", nameof(nuovaBase));
            string normalizzata = Normalizza(nuovaBase);

            using var contenuto = new MemoryStream();
            using (var json = new Utf8JsonWriter(contenuto, new JsonWriterOptions { Indented = true }))
            {
                json.WriteStartObject();
                json.WriteString(ChiaveJson, normalizzata);
                json.WriteEndObject();
            }
            Directory.CreateDirectory(Path.GetDirectoryName(_fileConfigurazione)!);
            ScritturaAtomica.Scrivi(_fileConfigurazione, contenuto.ToArray());

            lock (_lock)
            {
                _cartellaBase = normalizzata;
                _personalizzata = true;
            }
        }

        private string? LeggiCartellaSalvata()
        {
            try
            {
                if (!File.Exists(_fileConfigurazione)) return null;

                string testo = string.Empty;
                FileOperationRetry.Execute(() => testo = File.ReadAllText(_fileConfigurazione), maxAttempts: 4, initialDelayMs: 100); // un antivirus lo tiene per un attimo
                using var documento = JsonDocument.Parse(testo);
                if (documento.RootElement.ValueKind == JsonValueKind.Object &&
                    documento.RootElement.TryGetProperty(ChiaveJson, out var valore) &&
                    valore.ValueKind == JsonValueKind.String &&
                    valore.GetString() is { } percorso && Path.IsPathFullyQualified(percorso.Trim()))
                {
                    return Normalizza(percorso);
                }

                _anomalia($"IMC Fiorenza: {NomeFileConfigurazione} non indica una cartella valida, si usa il Desktop", null);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException or NotSupportedException)
            {
                _anomalia($"IMC Fiorenza: {NomeFileConfigurazione} non leggibile, si usa il Desktop", ex);
            }

            return null;
        }

        /// <summary>
        /// Il Desktop dell'utente, anche se è spostato (es. in OneDrive); se Windows non lo dice, <c>Desktop</c> nella cartella
        /// del profilo.
        /// </summary>
        public static string Desktop()
        {
            string desktop = Environment.GetFolderPath(Environment.SpecialFolder.Desktop, Environment.SpecialFolderOption.DoNotVerify);
            if (Path.IsPathFullyQualified(desktop)) return desktop;

            string profilo = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile, Environment.SpecialFolderOption.DoNotVerify);
            if (Path.IsPathFullyQualified(profilo)) return Path.Combine(profilo, "Desktop");

            throw new InvalidOperationException("Impossibile determinare il Desktop dell'utente: la cartella work non avrebbe un percorso valido.");
        }

        /// <summary>Percorso assoluto senza separatore finale (salvo la radice, es. <c>D:\</c>).</summary>
        public static string Normalizza(string percorso) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(percorso.Trim()));

        /// <summary>Stesso percorso, senza distinzione fra maiuscole e minuscole (come Windows).</summary>
        public static bool StessoPercorso(string a, string b) =>
            string.Equals(Normalizza(a), Normalizza(b), StringComparison.OrdinalIgnoreCase);

        /// <summary>Vero se <paramref name="discendente"/> si trova dentro <paramref name="antenato"/>, a qualunque profondità.</summary>
        public static bool ContenutoIn(string discendente, string antenato)
        {
            string a = Normalizza(antenato);
            string prefisso = a.EndsWith(Path.DirectorySeparatorChar) ? a : a + Path.DirectorySeparatorChar;
            return Normalizza(discendente).StartsWith(prefisso, StringComparison.OrdinalIgnoreCase);
        }
    }
}
