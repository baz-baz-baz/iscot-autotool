using System;
using System.IO;
using PersonalAutomationTool.Shell.Siti;

namespace PersonalAutomationTool.Shell.Infrastruttura
{
    /// <summary>
    /// La cartella dati dell'applicazione, <c>%LOCALAPPDATA%\iscot-autotool</c>, vista dalla shell (AUDIT_SITI.md §7.6): la
    /// radice con <c>global_prefs.json</c> e <c>crash.log</c>, e sotto <c>sites\</c> una cartella per sito. La shell non sa
    /// che cosa c'è dentro la cartella di un sito: la calcola e la consegna al sito, che non vede mai la radice.
    ///
    /// <para>
    /// Calcolata senza bisogno di inizializzazione: <see cref="CrashReporter"/> deve poter scrivere il log proprio quando
    /// l'avvio fallisce prima di arrivare a <see cref="Imposta"/>. Thread-safe: valori immutabili dopo l'avvio.
    /// </para>
    /// </summary>
    public static class CartellaDati
    {
        /// <summary>Nome della cartella applicativa sotto <c>%LOCALAPPDATA%</c>.</summary>
        public const string NomeCartellaApplicazione = "iscot-autotool";

        /// <summary>Nome della cartella dati usata fino alla 2.0.0, sotto <c>%APPDATA%</c> (roaming): solo origine di migrazione.</summary>
        public const string NomeCartellaLegacy = "PersonalAutomationTool";

        /// <summary>Sottocartella della radice che contiene una cartella per sito.</summary>
        public const string NomeCartellaSiti = "sites";

        private static volatile string _corrente = string.Empty;

        /// <summary>
        /// Solo per i test: una cartella temporanea che prende il posto di <c>%LOCALAPPDATA%</c> e <c>%APPDATA%</c>, così
        /// nessun test tocca la cartella dati vera della macchina su cui gira.
        /// </summary>
        public static string? RadiceSostitutiva { get; set; }

        /// <summary>La cartella dati dell'utente Windows: <c>%LOCALAPPDATA%\iscot-autotool</c>.</summary>
        public static string DiSistema =>
            Path.Combine(CartellaSpeciale(Environment.SpecialFolder.LocalApplicationData), NomeCartellaApplicazione);

        /// <summary>La cartella dati della 2.0.0: <c>%APPDATA%\PersonalAutomationTool</c>.</summary>
        public static string LegacyDiSistema =>
            Path.Combine(CartellaSpeciale(Environment.SpecialFolder.ApplicationData), NomeCartellaLegacy);

        /// <summary>Dove vive la cartella dati: <see cref="DiSistema"/>, salvo nei test (<see cref="RadiceSostitutiva"/>).</summary>
        public static string Predefinita =>
            RadiceSostitutiva is { } radice ? Path.Combine(radice, NomeCartellaApplicazione) : DiSistema;

        /// <summary>La cartella dati della 2.0.0, salvo nei test (<see cref="RadiceSostitutiva"/>).</summary>
        public static string Legacy =>
            RadiceSostitutiva is { } radice ? Path.Combine(radice, NomeCartellaLegacy) : LegacyDiSistema;

        /// <summary>La cartella scelta all'avvio con <see cref="Imposta"/>; vuota prima.</summary>
        public static string Corrente => _corrente;

        /// <summary>La cartella dati in uso: <see cref="Corrente"/>, o <see cref="Predefinita"/> prima dell'avvio.</summary>
        public static string Radice => _corrente.Length > 0 ? _corrente : Predefinita;

        /// <summary>La cartella che contiene le cartelle dei siti: <c>&lt;radice&gt;\sites</c>.</summary>
        public static string CartellaSiti => Path.Combine(Radice, NomeCartellaSiti);

        /// <summary>Un file della radice (<c>global_prefs.json</c>, <c>crash.log</c>): mai un file di un sito.</summary>
        public static string File(string nomeFile) => Path.Combine(Radice, nomeFile);

        /// <summary>
        /// La cartella del sito <paramref name="id"/>: <c>&lt;radice&gt;\sites\&lt;id&gt;</c>. L'identificatore è già validato
        /// (<see cref="SiteId"/>: solo minuscole, cifre e trattino basso), quindi non può risalire fuori da <c>sites\</c>.
        /// </summary>
        public static string CartellaSito(SiteId id)
        {
            if (id.IsVuoto) throw new ArgumentException("Sito non indicato.", nameof(id));
            return Path.Combine(CartellaSiti, id.Valore);
        }

        /// <summary>
        /// All'avvio, una volta: la cartella dati da usare per questa sessione. Deve essere un percorso completo, altrimenti
        /// i file finirebbero accanto all'eseguibile o nella cartella corrente.
        /// </summary>
        public static void Imposta(string cartella)
        {
            if (string.IsNullOrWhiteSpace(cartella) || !Path.IsPathFullyQualified(cartella))
            {
                throw new InvalidOperationException(
                    $"Impossibile determinare la cartella %LOCALAPPDATA% dell'utente: la cartella dati risulterebbe '{cartella}'.");
            }
            _corrente = cartella;
        }

        /// <summary>Solo per i test: torna allo stato di prima dell'avvio.</summary>
        internal static void AzzeraPerTest() => _corrente = string.Empty;

        /// <summary>
        /// La cartella speciale di Windows, o stringa vuota se non risolvibile (profilo utente rovinato, servizio senza
        /// profilo): il chiamante se ne accorge perché il percorso risultante non è completo.
        /// </summary>
        private static string CartellaSpeciale(Environment.SpecialFolder cartella)
        {
            try
            {
                // DoNotVerify: senza, GetFolderPath restituisce una stringa VUOTA quando la cartella non esiste ancora
                // fisicamente, e Path.Combine("", …) diventa un percorso relativo.
                return Environment.GetFolderPath(cartella, Environment.SpecialFolderOption.DoNotVerify);
            }
            catch (PlatformNotSupportedException)
            {
                return string.Empty;
            }
        }
    }
}
