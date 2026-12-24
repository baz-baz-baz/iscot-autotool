using System;
using System.Collections.Generic;
using System.IO;
using PersonalAutomationTool.Sites.ImcAvMilano.Core;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.Percorsi;

namespace PersonalAutomationTool.Sites.ImcAvMilano.Modules.Home.Rete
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

        internal const string Inviato = "INVIATO";
        internal const string GiaPresente = "GIÀ PRESENTE, SALTATO";

        /// <summary>Sul server c'è un file con quel nome ma di un'altra grandezza: da qui in poi non conta come consegnato.</summary>
        internal const string DaControllare = "DA CONTROLLARE SUL SERVER";

        /// <summary>C'è già, ma non si sa se è intero: ciò che il registro diceva prima resta com'era.</summary>
        internal const string GrandezzaIgnota = "GIÀ PRESENTE, GRANDEZZA IGNOTA";

        private const long DimensioneMassima = 1_000_000;

        private static readonly object Lock = new();

        private readonly string _percorso;

        public CaricamentoReteLog(string percorso)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(percorso);
            _percorso = percorso;
        }

        public static CaricamentoReteLog Predefinito() => new(PercorsiMilano.DataFile(NomeFile));

        public string Percorso => _percorso;

        /// <summary>
        /// Nomi dei file che, secondo il registro, sono sul server: righe <c>INVIATO</c> e <c>GIÀ PRESENTE, SALTATO</c>
        /// (§6.1-sexagies-septies, "ZIP da inviare" della Panoramica), se dopo non è venuto <c>DA CONTROLLARE SUL SERVER</c>.
        /// Funzione pura sulle righe del registro, dalla più vecchia.
        /// </summary>
        public static HashSet<string> NomiSulServer(IEnumerable<string> righe)
        {
            var nomi = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string riga in righe)
            {
                // "yyyy-MM-dd HH:mm:ss | INVIATO | nome | 123 byte" — "… | GIÀ PRESENTE, SALTATO | nome"
                var parti = riga.Split(" | ");
                if (parti.Length < 3) continue;
                if (parti[2].Trim() is not { Length: > 0 } nome) continue;
                if (parti[1] is Inviato or GiaPresente) nomi.Add(nome);
                else if (parti[1] is DaControllare) nomi.Remove(nome);
            }
            return nomi;
        }

        /// <summary>
        /// <see cref="NomiSulServer"/> dal registro su disco, compresa la copia ruotata <c>.1</c>. Registro assente o
        /// illeggibile: insieme vuoto, mai un'eccezione. Fuori dal thread UI.
        /// </summary>
        public HashSet<string> LeggiNomiSulServer()
        {
            var righe = new List<string>();
            foreach (string file in new[] { _percorso + ".1", _percorso })
            {
                try
                {
                    if (File.Exists(file)) righe.AddRange(File.ReadAllLines(file));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    System.Diagnostics.Debug.WriteLine($"Registro invii non leggibile: {ex.Message}");
                }
            }
            return NomiSulServer(righe);
        }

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
