using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Security;
using System.Security.Cryptography;
using FluentFTP;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Rete
{
    /// <summary>
    /// FTP, o FTPS con cifratura obbligatoria: se il server non la offre la connessione non riesce, non ripiega sul testo in chiaro.
    ///
    /// <para>
    /// Il modo di caricamento si indica sempre: quello predefinito della libreria sovrascrive. In FTP non esiste la creazione esclusiva: fra il
    /// controllo e la scrittura passa un istante, e per questo il controllo si rifà subito prima di ogni file.
    /// </para>
    /// </summary>
    internal sealed class ClientFtp : IClientSoloAggiunta
    {
        private readonly FtpClient _client;

        /// <param name="approva">Chiamata per un certificato che Windows non riconosce e che non è già stato approvato.</param>
        public ClientFtp(ConfigurazioneRete configurazione, Func<IdentitaServer, bool> approva)
        {
            _client = new FtpClient(configurazione.Host.Trim(), configurazione.Utente.Trim(), configurazione.Password, configurazione.PortaEffettiva, new FtpConfig
            {
                EncryptionMode = configurazione.Protocollo == ProtocolloRete.Ftps ? FtpEncryptionMode.Explicit : FtpEncryptionMode.None,
                ValidateAnyCertificate = false,
                DataConnectionType = FtpDataConnectionType.AutoPassive,
                ConnectTimeout = 20_000,
                ReadTimeout = 60_000,
                DataConnectionConnectTimeout = 20_000,
                DataConnectionReadTimeout = 60_000,
            });

            string approvata = configurazione.Impronta;
            _client.ValidateCertificate += (_, e) =>
            {
                if (e.PolicyErrors == SslPolicyErrors.None)
                {
                    e.Accept = true;
                    return;
                }
                if (e.Certificate is null) return;
                string impronta = "SHA256:" + Convert.ToHexString(SHA256.HashData(e.Certificate.GetRawCertData()));
                e.Accept = impronta == approvata || approva(new IdentitaServer("Certificato del server", impronta, approvata));
                if (e.Accept) approvata = impronta; // ogni file apre un canale nuovo, con lo stesso certificato: una domanda basta
            };
        }

        public void Connetti() => _client.Connect();

        public IReadOnlyList<string> Elenca() => [.. _client.GetNameListing().Select(v => v.Split('/')[^1]).Where(n => n.Length > 0 && n is not ("." or ".."))];

        public bool Esiste(string nome) => _client.FileExists(NomeRemoto.Verifica(nome));

        public long? Dimensione(string nome) => _client.GetFileSize(NomeRemoto.Verifica(nome), -1) is >= 0 and var byteRemoti ? byteRemoti : null;

        public bool Aggiungi(Stream contenuto, string nome, Action<long> inviati) =>
            _client.UploadStream(contenuto, NomeRemoto.Verifica(nome), FtpRemoteExists.Skip, createRemoteDir: false, a => inviati(a.TransferredBytes)) switch
            {
                FtpStatus.Success => true,
                FtpStatus.Skipped => false,
                _ => throw new IOException("Il server non ha accettato il file."),
            };

        public void Dispose() => _client.Dispose(); // chiude anche la sessione
    }
}
