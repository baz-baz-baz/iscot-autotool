using System;
using System.IO;
using PersonalAutomationTool.Core;

namespace PersonalAutomationTool.Modules.Home.Rete
{
    /// <summary>
    /// Registro locale degli invii del pulsante "LOG e DUMP in rete":
    /// <c>%LOCALAPPDATA%\iscot-autotool\network_upload.log</c>.
    /// <para>
    /// Per discrezione non vi compaiono mai password, utente né host: solo data, esito e nome dei
    /// file. I messaggi d'errore vengono ripuliti da <see cref="CaricamentoReteService"/> prima di
    /// arrivare qui. Superato 1 MB il file viene ruotato in <c>network_upload.log.1</c>.
    /// </para>
    /// </summary>
    public sealed class CaricamentoReteLog
    {
        public const string NomeFile = "network_upload.log";

        private const long DimensioneMassima = 1_000_000;

        private static readonly object Lock = new();

        private readonly string _percorso;

        public CaricamentoReteLog(string percorso)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(percorso);
            _percorso = percorso;
        }

        public static CaricamentoReteLog Predefinito() => new(AppPaths.DataFile(NomeFile));

        public string Percorso => _percorso;

        /// <summary>Aggiunge una riga. Non lancia mai: un registro non scrivibile non deve fermare l'invio.</summary>
        public void Scrivi(string evento)
        {
            string riga = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} | {evento.ReplaceLineEndings(" ")}{Environment.NewLine}";

            try
            {
                lock (Lock)
                {
                    string? cartella = Path.GetDirectoryName(_percorso);
                    if (!string.IsNullOrEmpty(cartella))
                        Directory.CreateDirectory(cartella);

                    var info = new FileInfo(_percorso);
                    if (info.Exists && info.Length > DimensioneMassima)
                        File.Move(_percorso, _percorso + ".1", overwrite: true);

                    File.AppendAllText(_percorso, riga);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                System.Diagnostics.Debug.WriteLine($"Registro invii non scrivibile: {ex.Message}");
            }
        }
    }
}
