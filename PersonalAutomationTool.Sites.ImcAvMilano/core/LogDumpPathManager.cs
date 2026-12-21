using System;
using System.IO;
using System.Text.Json;
using System.Threading;

namespace PersonalAutomationTool.Sites.ImcAvMilano.Core
{
    /// <summary>
    /// Unica fonte del percorso della cartella <c>LOG &amp; DUMP</c>: <c>{cartella base}\LOG &amp; DUMP</c>.
    /// <para>
    /// La cartella base è quella scelta dall'utente nel riquadro in alto a sinistra della HOME, salvata
    /// solo in locale in <c>%LOCALAPPDATA%\iscot-autotool\log_dump_path.json</c>. Finché l'utente non
    /// ne sceglie una, si usa il Desktop (<see cref="AppConfig.RisolviDesktop"/>), come prima di questo
    /// intervento. Nessun percorso è scritto nel codice.
    /// </para>
    /// <para>
    /// Tutti i moduli leggono il percorso da <see cref="AppConfig.LogAndDumpFolder"/>, che delega a
    /// <see cref="GetLogDumpDirectory"/> a ogni lettura: dopo un cambio di cartella
    /// (<see cref="MigrazioneCartellaLogDump"/>) la lettura successiva restituisce già quella nuova,
    /// senza riavviare l'applicazione.
    /// </para>
    /// </summary>
    public sealed class LogDumpPathManager
    {
        /// <summary>Nome della cartella di lavoro: non cambia, cambia solo dove si trova.</summary>
        public const string NomeCartella = "LOG & DUMP";

        public const string NomeFileConfigurazione = "log_dump_path.json";

        private const string ChiaveJson = "CartellaBase";

        private readonly string _fileConfigurazione;
        private readonly Func<string> _risolviDesktop;
        private readonly long _intervalloVerificaMs;
        private readonly object _lock = new();

        private string _cartellaBase;
        private bool _personalizzata;

        /// <summary>Fino a quando (<see cref="Environment.TickCount64"/>) l'esistenza della cartella è data per verificata.</summary>
        private long _verificataFinoA;

        /// <summary>Istanza usata dall'applicazione, creata da <see cref="AppConfig.Initialize"/>. Nulla nei test e in fase di design.</summary>
        public static LogDumpPathManager? Corrente { get; private set; }

        public static void Initialize(string fileConfigurazione) =>
            Corrente = new LogDumpPathManager(fileConfigurazione, AppConfig.RisolviDesktop);

        /// <param name="fileConfigurazione">Il file JSON locale con la cartella base scelta.</param>
        /// <param name="risolviDesktop">Cartella base predefinita (il Desktop) se non ne è stata scelta una.</param>
        /// <param name="intervalloVerifica">
        /// Per quanto tempo una verifica di esistenza resta valida. <see cref="AppConfig.LogAndDumpFolder"/>
        /// viene letto spesso, anche dal thread UI: ricontrollare il disco a ogni lettura sarebbe inutile
        /// e, su una cartella di rete lenta, potrebbe bloccare l'interfaccia.
        /// </param>
        internal LogDumpPathManager(string fileConfigurazione, Func<string> risolviDesktop, TimeSpan? intervalloVerifica = null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(fileConfigurazione);
            _fileConfigurazione = fileConfigurazione;
            _risolviDesktop = risolviDesktop ?? throw new ArgumentNullException(nameof(risolviDesktop));
            _intervalloVerificaMs = (long)(intervalloVerifica ?? TimeSpan.FromSeconds(2)).TotalMilliseconds;

            string? salvata = LeggiCartellaSalvata(fileConfigurazione);
            _personalizzata = salvata is not null;
            _cartellaBase = salvata ?? Normalizza(risolviDesktop());
        }

        /// <summary>Cartella che contiene <c>LOG &amp; DUMP</c> (es. il Desktop).</summary>
        public string CartellaBase
        {
            get { lock (_lock) return _cartellaBase; }
        }

        /// <summary>Vero se la cartella base è stata scelta dall'utente (non è il Desktop predefinito).</summary>
        public bool Personalizzata
        {
            get { lock (_lock) return _personalizzata; }
        }

        public string CartellaBasePredefinita => Normalizza(_risolviDesktop());

        /// <summary>
        /// Percorso di <c>LOG &amp; DUMP</c> <b>senza</b> toccare il disco. Per chi deve solo mostrarlo o
        /// controllarlo in sola lettura (verifica percorsi, report degli errori).
        /// </summary>
        public string CartellaLogDump => Path.Combine(CartellaBase, NomeCartella);

        /// <summary>
        /// Percorso di <c>LOG &amp; DUMP</c>, ricreando la cartella se è stata eliminata a mano. Non lancia
        /// eccezioni: se la cartella non è creabile (unità scollegata, permessi) restituisce comunque il
        /// percorso, e i moduli si comportano come con una cartella mancante.
        /// </summary>
        public string GetLogDumpDirectory()
        {
            string cartella = CartellaLogDump;
            long adesso = Environment.TickCount64;
            if (adesso < Interlocked.Read(ref _verificataFinoA))
                return cartella;

            try
            {
                if (!Directory.Exists(cartella))
                    Directory.CreateDirectory(cartella);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
            {
                System.Diagnostics.Debug.WriteLine($"LOG & DUMP non disponibile in '{cartella}': {ex.Message}");
            }

            // Anche dopo un fallimento: su un'unità di rete scollegata ogni tentativo può bloccare per
            // secondi, e questo metodo viene chiamato anche dal thread UI. Si riprova al prossimo intervallo.
            Interlocked.Exchange(ref _verificataFinoA, adesso + _intervalloVerificaMs);
            return cartella;
        }

        /// <summary>
        /// Salva in locale la nuova cartella base e la rende attiva. Usato solo da
        /// <see cref="MigrazioneCartellaLogDump"/>, dopo che il contenuto è già stato copiato e verificato.
        /// </summary>
        internal void ImpostaCartellaBase(string nuovaBase)
        {
            // Il controllo va fatto PRIMA di normalizzare: GetFullPath renderebbe assoluto un percorso
            // relativo, risolvendolo rispetto alla cartella corrente del processo.
            if (string.IsNullOrWhiteSpace(nuovaBase) || !Path.IsPathFullyQualified(nuovaBase.Trim()))
                throw new ArgumentException("La cartella base deve essere un percorso completo.", nameof(nuovaBase));
            string normalizzata = Normalizza(nuovaBase);

            string? cartella = Path.GetDirectoryName(_fileConfigurazione);
            if (!string.IsNullOrEmpty(cartella))
                Directory.CreateDirectory(cartella);

            string temporaneo = _fileConfigurazione + ".tmp";
            using (var flusso = File.Create(temporaneo))
            using (var json = new Utf8JsonWriter(flusso, new JsonWriterOptions { Indented = true }))
            {
                json.WriteStartObject();
                json.WriteString(ChiaveJson, normalizzata);
                json.WriteEndObject();
            }
            File.Move(temporaneo, _fileConfigurazione, overwrite: true);

            lock (_lock)
            {
                _cartellaBase = normalizzata;
                _personalizzata = true;
            }
            Interlocked.Exchange(ref _verificataFinoA, 0);
        }

        private static string? LeggiCartellaSalvata(string file)
        {
            try
            {
                if (!File.Exists(file)) return null;

                using var documento = JsonDocument.Parse(File.ReadAllText(file));
                if (documento.RootElement.ValueKind == JsonValueKind.Object &&
                    documento.RootElement.TryGetProperty(ChiaveJson, out var valore) &&
                    valore.ValueKind == JsonValueKind.String)
                {
                    string? percorso = valore.GetString();
                    if (!string.IsNullOrWhiteSpace(percorso) && Path.IsPathFullyQualified(percorso))
                        return Normalizza(percorso);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException or NotSupportedException)
            {
                System.Diagnostics.Debug.WriteLine($"Configurazione di LOG & DUMP non leggibile, uso il Desktop: {ex.Message}");
            }

            return null;
        }

        /// <summary>Percorso assoluto senza separatore finale (salvo la radice, es. <c>D:\</c>).</summary>
        public static string Normalizza(string percorso) =>
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(percorso.Trim()));

        /// <summary>Stesso percorso, senza distinzione fra maiuscole e minuscole (come Windows).</summary>
        public static bool StessoPercorso(string a, string b) =>
            string.Equals(Normalizza(a), Normalizza(b), StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// <paramref name="percorso"/> riportato da <paramref name="vecchiaRadice"/> a
        /// <paramref name="nuovaRadice"/> dopo uno spostamento, oppure <see langword="null"/> se non si
        /// trova sotto la vecchia radice. Usato da chi conserva percorsi completi (storico delle
        /// rinomine, report aperto in EXCEL).
        /// </summary>
        public static string? Rimappa(string percorso, string vecchiaRadice, string nuovaRadice)
        {
            string vecchia = Path.TrimEndingDirectorySeparator(vecchiaRadice);
            string nuova = Path.TrimEndingDirectorySeparator(nuovaRadice);

            if (string.Equals(percorso, vecchia, StringComparison.OrdinalIgnoreCase))
                return nuova;

            string prefisso = vecchia + Path.DirectorySeparatorChar;
            return percorso.StartsWith(prefisso, StringComparison.OrdinalIgnoreCase)
                ? nuova + percorso[vecchia.Length..]
                : null;
        }

        /// <summary>Solo per i test: sostituisce l'istanza globale usata da <see cref="AppConfig.LogAndDumpFolder"/>.</summary>
        internal static void ImpostaCorrentePerTest(LogDumpPathManager? gestore) => Corrente = gestore;

        /// <summary>Alla disattivazione di Milano: nessuna cartella LOG &amp; DUMP resta in memoria.</summary>
        internal static void Azzera() => Corrente = null;

        /// <summary>Vero se <paramref name="discendente"/> si trova dentro <paramref name="antenato"/> (a qualunque profondità).</summary>
        public static bool ContenutoIn(string discendente, string antenato)
        {
            string a = Normalizza(antenato);
            string d = Normalizza(discendente);
            string prefisso = a.EndsWith(Path.DirectorySeparatorChar) ? a : a + Path.DirectorySeparatorChar;
            return d.StartsWith(prefisso, StringComparison.OrdinalIgnoreCase);
        }
    }
}
