using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using PersonalAutomationTool.Shell.Infrastruttura;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Rete
{
    public enum ProtocolloRete
    {
        Sftp,
        Ftp,
        Ftps,
    }

    /// <summary>
    /// Il server a cui IMC Fiorenza invia gli archivi di LOG e DUMP. Ogni campo nasce vuoto e lo scrive il tecnico nella finestra della
    /// connessione: nel programma non c'è nessun indirizzo, utente o password.
    /// </summary>
    public sealed record ConfigurazioneRete
    {
        public ProtocolloRete Protocollo { get; init; } = ProtocolloRete.Sftp;
        public string Host { get; init; } = string.Empty;

        /// <summary>Vuota per quella solita del protocollo.</summary>
        public string Porta { get; init; } = string.Empty;
        public string Utente { get; init; } = string.Empty;
        public string Password { get; init; } = string.Empty;

        /// <summary>L'identità del server già approvata dal tecnico (chiave SSH o certificato); vuota prima della prima connessione.</summary>
        public string Impronta { get; init; } = string.Empty;

        /// <summary>I protocolli nell'ordine in cui si scelgono, con il nome che ha in FileZilla.</summary>
        public static IReadOnlyList<KeyValuePair<ProtocolloRete, string>> Protocolli { get; } =
        [
            new(ProtocolloRete.Sftp, "SFTP - SSH File Transfer Protocol"),
            new(ProtocolloRete.Ftp, "FTP"),
            new(ProtocolloRete.Ftps, "FTPS"),
        ];

        public static int PortaSolita(ProtocolloRete protocollo) => protocollo == ProtocolloRete.Sftp ? 22 : 21;

        public int PortaEffettiva => Porta.Trim().Length == 0 ? PortaSolita(Protocollo) : int.Parse(Porta.Trim(), NumberStyles.None, CultureInfo.InvariantCulture);

        /// <summary>Che cosa manca o non va, o null.</summary>
        public string? Problema()
        {
            if (Host.Trim().Length == 0) return "Scrivi l'host del server.";
            if (Uri.CheckHostName(Host.Trim()) == UriHostNameType.Unknown) return "L'host non è valido: scrivi solo il nome o l'indirizzo del server, senza «sftp://» e senza cartelle.";
            if (Porta.Trim().Length > 0 && !(int.TryParse(Porta.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int porta) && porta is > 0 and <= 65535))
                return "La porta è un numero da 1 a 65535; vuota vale quella solita.";
            if (Utente.Trim().Length == 0) return "Scrivi l'utente.";
            return Password.Length == 0 ? "Scrivi la password." : null;
        }

        /// <summary>Lo stesso server e lo stesso protocollo: l'identità approvata vale ancora.</summary>
        public bool StessoServer(ConfigurazioneRete altra) =>
            Protocollo == altra.Protocollo && string.Equals(Host.Trim(), altra.Host.Trim(), StringComparison.OrdinalIgnoreCase)
            && Porta.Trim() == altra.Porta.Trim();

        /// <summary>Senza host, utente e password: finisce nei log.</summary>
        public override string ToString() => Protocollo.ToString().ToUpperInvariant();
    }

    /// <summary>
    /// La connessione di IMC Fiorenza in <c>sites\imc_fiorenza\network_config.dat</c>. Il file è cifrato per intero con DPAPI per l'utente di
    /// Windows: copiato altrove non si legge. È soltanto di Fiorenza.
    /// </summary>
    public sealed class ArchivioRete
    {
        public const string NomeFile = "network_config.dat";

        /// <summary>Non è un segreto: distingue questo file da ciò che altri programmi cifrano per lo stesso utente.</summary>
        private static readonly byte[] Contesto = Encoding.UTF8.GetBytes("sites/imc_fiorenza/network_config/1");

        private readonly string _file;

        public ArchivioRete(string cartellaSito)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(cartellaSito);
            _file = Path.Combine(cartellaSito, NomeFile);
        }

        /// <summary>La connessione salvata; null se non c'è, o se non si legge (allora <paramref name="problema"/> dice perché).</summary>
        public ConfigurazioneRete? Leggi(out string? problema)
        {
            problema = null;
            byte[]? chiaro = null;
            try
            {
                if (!File.Exists(_file)) return null;
                chiaro = ProtectedData.Unprotect(File.ReadAllBytes(_file), Contesto, DataProtectionScope.CurrentUser);
                return JsonSerializer.Deserialize<ConfigurazioneRete>(chiaro) ?? throw new JsonException("vuoto");
            }
            catch (CryptographicException)
            {
                problema = "La connessione salvata appartiene a un altro utente di Windows o a un altro PC: scrivila di nuovo.";
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
            {
                problema = "La connessione salvata non si legge: scrivila di nuovo.";
            }
            finally
            {
                if (chiaro is not null) CryptographicOperations.ZeroMemory(chiaro);
            }
            return null;
        }

        /// <exception cref="IOException">Non salvata.</exception>
        /// <exception cref="UnauthorizedAccessException">Non salvata.</exception>
        public void Salva(ConfigurazioneRete configurazione)
        {
            ArgumentNullException.ThrowIfNull(configurazione);
            byte[] chiaro = JsonSerializer.SerializeToUtf8Bytes(configurazione);
            try { ScritturaAtomica.Scrivi(_file, ProtectedData.Protect(chiaro, Contesto, DataProtectionScope.CurrentUser)); }
            finally { CryptographicOperations.ZeroMemory(chiaro); }
        }

        /// <summary>Elimina il file da questo PC. Sul server non cambia nulla.</summary>
        public void Cancella() => File.Delete(_file);
    }
}
