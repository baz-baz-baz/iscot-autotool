using System;
using System.Linq;

namespace PersonalAutomationTool.Sites.ImcAvMilano.Modules.Home.Rete
{
    /// <summary>Protocollo di trasferimento, come nel menu "Protocollo" di FileZilla.</summary>
    public enum ProtocolloRete
    {
        /// <summary>SSH File Transfer Protocol (porta predefinita 22).</summary>
        Sftp,

        /// <summary>FTP in chiaro (porta predefinita 21): password e dati viaggiano NON cifrati.</summary>
        Ftp,

        /// <summary>FTP con TLS esplicito obbligatorio, "AUTH TLS" (porta predefinita 21).</summary>
        Ftps
    }

    /// <summary>
    /// Parametri di connessione del pulsante "LOG e DUMP in rete".
    /// <para>
    /// <b>Nessun valore predefinito reale.</b> Il repository è pubblico: host, porta, utente e
    /// password nascono vuoti e vengono inseriti dall'utente nella finestra
    /// <see cref="ImpostazioniReteDialog"/>, che li salva solo sul PC locale tramite
    /// <see cref="ConfigurazioneReteStore"/> (file cifrato con DPAPI).
    /// </para>
    /// </summary>
    public sealed record ConfigurazioneRete
    {
        public ProtocolloRete Protocollo { get; init; } = ProtocolloRete.Sftp;

        public string Host { get; init; } = string.Empty;

        /// <summary>Porta scelta dall'utente; <see langword="null"/> = porta standard del protocollo, come FileZilla con il campo vuoto.</summary>
        public int? Porta { get; init; }

        public string Utente { get; init; } = string.Empty;

        public string Password { get; init; } = string.Empty;

        /// <summary>
        /// Impronta del server già approvata dall'utente (chiave host SSH per SFTP, certificato TLS
        /// per FTPS), nella forma mostrata a video. <see langword="null"/> finché non si è mai
        /// approvato un server con questi host/porta/protocollo.
        /// </summary>
        public string? ImprontaServer { get; init; }

        /// <summary>Porta effettivamente usata: quella inserita, altrimenti la standard del protocollo.</summary>
        public int PortaEffettiva => Porta ?? PortaPredefinita(Protocollo);

        public static int PortaPredefinita(ProtocolloRete protocollo) =>
            protocollo == ProtocolloRete.Sftp ? 22 : 21;

        /// <summary>
        /// Identifica il server (protocollo + host + porta effettiva). Se cambia, l'impronta
        /// approvata in precedenza non vale più: appartiene a un altro server.
        /// </summary>
        public string ChiaveServer => $"{Protocollo}|{Host.Trim().ToLowerInvariant()}|{PortaEffettiva}";

        /// <summary>Vero se ci sono tutti i dati minimi per tentare una connessione.</summary>
        public bool Completa => Valida() is null;

        /// <summary>
        /// Controllo dei campi prima di salvare o connettersi. Restituisce il messaggio da mostrare
        /// all'utente, oppure <see langword="null"/> se la configurazione è utilizzabile.
        /// </summary>
        public string? Valida()
        {
            string host = Host.Trim();
            if (host.Length == 0)
                return "Inserire l'host del server.";

            // Un host non contiene mai spazi, barre o caratteri di controllo: se ci sono, è stato
            // incollato un URL o un percorso al posto del solo nome/indirizzo.
            if (host.Any(c => char.IsWhiteSpace(c) || char.IsControl(c) || c is '/' or '\\' or '@'))
                return "L'host deve contenere solo il nome o l'indirizzo del server (senza \"sftp://\", percorsi o spazi).";

            if (Porta is < 1 or > 65535)
                return "La porta deve essere un numero fra 1 e 65535 (oppure vuota per usare quella standard).";

            if (string.IsNullOrWhiteSpace(Utente))
                return "Inserire il nome utente.";

            if (Utente.Any(char.IsControl) || Password.Any(char.IsControl))
                return "Utente e password non possono contenere caratteri di controllo.";

            if (Password.Length == 0)
                return "Inserire la password.";

            return null;
        }

        /// <summary>
        /// Volutamente senza host, utente né password: il <c>ToString</c> generato per i record li
        /// stamperebbe tutti, e basterebbe un messaggio di log o di errore per farli trapelare.
        /// </summary>
        public override string ToString() => $"{Protocollo} (porta {PortaEffettiva})";

        /// <summary>Etichetta del protocollo come nel menu a tendina della finestra di configurazione.</summary>
        public static string Etichetta(ProtocolloRete protocollo) => protocollo switch
        {
            ProtocolloRete.Sftp => "SFTP - SSH File Transfer Protocol",
            ProtocolloRete.Ftp => "FTP - File Transfer Protocol (non cifrato)",
            ProtocolloRete.Ftps => "FTPS - FTP con TLS esplicito",
            _ => protocollo.ToString()
        };
    }
}
