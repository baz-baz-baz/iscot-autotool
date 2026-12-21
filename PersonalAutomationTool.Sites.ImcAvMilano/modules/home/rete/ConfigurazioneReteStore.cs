using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using PersonalAutomationTool.Sites.ImcAvMilano.Core;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.Percorsi;

namespace PersonalAutomationTool.Sites.ImcAvMilano.Modules.Home.Rete
{
    /// <summary>
    /// Salva e rilegge <see cref="ConfigurazioneRete"/> in un unico file locale,
    /// <c>%LOCALAPPDATA%\iscot-autotool\network_config.dat</c>, fuori dal repository.
    /// <para>
    /// <b>L'intero contenuto è cifrato</b> (non solo la password) con Windows DPAPI in ambito
    /// <see cref="DataProtectionScope.CurrentUser"/>: host, utente e password sono leggibili solo
    /// dallo stesso utente Windows sullo stesso PC. Copiato su un'altra macchina o aperto da un
    /// altro account, il file non è decifrabile e va reinserito dalla finestra di configurazione.
    /// </para>
    /// </summary>
    public sealed class ConfigurazioneReteStore
    {
        /// <summary>Nome del file nella cartella dati (escluso da Git anche in <c>.gitignore</c>, per prudenza).</summary>
        public const string NomeFile = "network_config.dat";

        /// <summary>
        /// Entropia aggiuntiva per DPAPI: non è un segreto (è nel codice pubblico), serve solo a
        /// separare questi dati da quelli cifrati con DPAPI da altre applicazioni dello stesso utente.
        /// </summary>
        private static readonly byte[] Entropia = Encoding.UTF8.GetBytes("iscot-autotool/network_config/v1");

        private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = false };

        private readonly string _percorsoFile;

        public ConfigurazioneReteStore(string percorsoFile)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(percorsoFile);
            _percorsoFile = percorsoFile;
        }

        /// <summary>Store sul file reale della cartella dati dell'applicazione.</summary>
        public static ConfigurazioneReteStore Predefinito() => new(PercorsiMilano.DataFile(NomeFile));

        public string PercorsoFile => _percorsoFile;

        public bool Esiste => File.Exists(_percorsoFile);

        /// <summary>
        /// Legge la configurazione salvata. Restituisce <see langword="false"/> se il file non
        /// esiste (<paramref name="errore"/> nullo) oppure se esiste ma non è leggibile —
        /// danneggiato, o cifrato da un altro utente/PC (<paramref name="errore"/> valorizzato).
        /// </summary>
        public bool TryCarica(out ConfigurazioneRete? configurazione, out string? errore)
        {
            configurazione = null;
            errore = null;

            if (!File.Exists(_percorsoFile))
                return false;

            try
            {
                byte[] cifrato = File.ReadAllBytes(_percorsoFile);
                byte[] chiaro = ProtectedData.Unprotect(cifrato, Entropia, DataProtectionScope.CurrentUser);
                try
                {
                    configurazione = JsonSerializer.Deserialize<ConfigurazioneRete>(chiaro, JsonOptions);
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(chiaro);
                }

                if (configurazione is null)
                {
                    errore = "Il file delle impostazioni di rete è vuoto.";
                    return false;
                }

                return true;
            }
            catch (Exception ex) when (ex is CryptographicException or JsonException or IOException or UnauthorizedAccessException)
            {
                configurazione = null;
                errore = ex is CryptographicException
                    ? "Le impostazioni di rete salvate non sono decifrabili (create da un altro utente Windows o su un altro PC)."
                    : $"Le impostazioni di rete salvate non sono leggibili: {ex.Message}";
                return false;
            }
        }

        /// <summary>Cifra e scrive la configurazione, sostituendo in modo atomico quella precedente.</summary>
        public void Salva(ConfigurazioneRete configurazione)
        {
            ArgumentNullException.ThrowIfNull(configurazione);

            byte[] chiaro = JsonSerializer.SerializeToUtf8Bytes(configurazione, JsonOptions);
            byte[] cifrato;
            try
            {
                cifrato = ProtectedData.Protect(chiaro, Entropia, DataProtectionScope.CurrentUser);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(chiaro);
            }

            string? cartella = Path.GetDirectoryName(_percorsoFile);
            if (!string.IsNullOrEmpty(cartella))
                Directory.CreateDirectory(cartella);

            // Scrittura su file temporaneo + rinomina: un'interruzione a metà non lascia mai un
            // network_config.dat troncato (e quindi indecifrabile) al posto di quello buono.
            string temporaneo = _percorsoFile + ".tmp";
            File.WriteAllBytes(temporaneo, cifrato);
            File.Move(temporaneo, _percorsoFile, overwrite: true);
        }

        /// <summary>Elimina il file locale delle impostazioni (non tocca nulla sul server).</summary>
        public void Cancella()
        {
            if (File.Exists(_percorsoFile))
                File.Delete(_percorsoFile);

            string temporaneo = _percorsoFile + ".tmp";
            if (File.Exists(temporaneo))
                File.Delete(temporaneo);
        }
    }
}
