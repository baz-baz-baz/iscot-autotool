using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Input;
using MaterialDesignThemes.Wpf;

namespace PersonalAutomationTool.Core
{
    /// <summary>
    /// Tema chiaro o scuro (redesign UI, §6.1-septuagies-quater di PROJECT_MEMORY.md): il pulsante luna/sole
    /// dell'intestazione. Lo scuro è <c>core/Stili/TemaScuro.xaml</c>, le stesse chiavi di colore di <c>Tema.xaml</c>
    /// aggiunte in coda ai dizionari dell'applicazione; il chiaro è semplicemente <c>Tema.xaml</c> senza quel dizionario.
    /// Le viste usano i colori come <c>DynamicResource</c>, quindi cambiano tutte all'istante, comprese quelle in cache.
    ///
    /// <para>
    /// Anche il tema base di MaterialDesign passa da chiaro a scuro: i controlli che ne usano ancora gli stili (tendine
    /// di ComboBox e DatePicker, calendari) altrimenti resterebbero bianchi sotto un testo chiaro.
    /// </para>
    ///
    /// <para>La scelta si ricorda in <c>tema.json</c> nella cartella dati. Da usare dal thread UI.</para>
    /// </summary>
    public sealed class GestoreTema : ViewModelBase
    {
        public const string NomeFile = "tema.json";

        private const string ChiaveScuro = "scuro";

        /// <summary>Il dizionario del tema scuro; nei test l'assembly va nominato, quindi il percorso è completo.</summary>
        internal static readonly Uri SorgenteScuro = new("pack://application:,,,/PersonalAutomationTool;component/core/Stili/TemaScuro.xaml");

        private readonly Func<string> _percorsoFile;

        /// <summary>Il tema dell'applicazione, con la preferenza nella cartella dati.</summary>
        public static GestoreTema Corrente { get; } = new(() => AppPaths.DataFile(NomeFile));

        internal GestoreTema(Func<string> percorsoFile)
        {
            _percorsoFile = percorsoFile;
            AlternaCommand = new RelayCommand(_ => Imposta(!Scuro, salva: true));
        }

        private bool _scuro;
        public bool Scuro
        {
            get => _scuro;
            private set
            {
                if (!SetProperty(ref _scuro, value)) return;
                OnPropertyChanged(nameof(Icona));
                OnPropertyChanged(nameof(Descrizione));
            }
        }

        /// <summary>Il glifo del pulsante: la luna per passare allo scuro, il sole per tornare al chiaro.</summary>
        public string Icona => Scuro ? "" : "";

        public string Descrizione => Scuro ? "Passa al tema chiaro" : "Passa al tema scuro (per il turno di notte)";

        public ICommand AlternaCommand { get; }

        /// <summary>All'avvio, prima della finestra principale: il tema dell'ultima volta.</summary>
        public void ApplicaPreferenza() => Imposta(LeggiPreferenza(), salva: false);

        public void Imposta(bool scuro, bool salva)
        {
            if (Application.Current is { } applicazione)
            {
                Applica(applicazione.Resources, scuro);
                ApplicaMaterialDesign(scuro);
            }
            Scuro = scuro;
            if (salva) SalvaPreferenza(scuro);
        }

        /// <summary>Aggiunge in coda il dizionario scuro, o lo toglie; mai due volte.</summary>
        internal static void Applica(ResourceDictionary risorse, bool scuro)
        {
            var presente = risorse.MergedDictionaries.FirstOrDefault(d => d.Source == SorgenteScuro);
            if (scuro && presente is null)
                risorse.MergedDictionaries.Add(new ResourceDictionary { Source = SorgenteScuro });
            else if (!scuro && presente is not null)
                risorse.MergedDictionaries.Remove(presente);
        }

        /// <summary>
        /// Il tema base di MaterialDesign. Un errore qui non deve impedire il cambio dei colori del programma: si registra
        /// e si va avanti con le sole tendine di MaterialDesign nel tema di prima.
        /// </summary>
        private static void ApplicaMaterialDesign(bool scuro)
        {
            try
            {
                var palette = new PaletteHelper();
                ITheme tema = palette.GetTheme();
                tema.SetBaseTheme(scuro ? Theme.Dark : Theme.Light);
                palette.SetTheme(tema);
            }
            catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or NullReferenceException)
            {
                CrashReporter.RegistraAnomalia("Tema di MaterialDesign non cambiato", ex);
            }
        }

        internal bool LeggiPreferenza()
        {
            try
            {
                string percorso = _percorsoFile();
                if (!File.Exists(percorso)) return false;
                using var documento = JsonDocument.Parse(File.ReadAllText(percorso));
                return documento.RootElement.ValueKind == JsonValueKind.Object
                       && documento.RootElement.TryGetProperty(ChiaveScuro, out var valore) && valore.ValueKind == JsonValueKind.True;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                return false; // file illeggibile o rovinato: tema chiaro, come al primo avvio
            }
        }

        internal void SalvaPreferenza(bool scuro)
        {
            try
            {
                string percorso = _percorsoFile();
                Directory.CreateDirectory(Path.GetDirectoryName(percorso)!);
                File.WriteAllText(percorso, JsonSerializer.Serialize(new { scuro }));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                CrashReporter.RegistraAnomalia("Preferenza del tema non salvata", ex);
            }
        }
    }
}
