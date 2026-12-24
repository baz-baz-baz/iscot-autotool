using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Security;
using System.Security.Cryptography;
using FluentFTP;
using FluentFTP.Client.BaseClient;

namespace PersonalAutomationTool.Sites.ImcAvMilano.Modules.Home.Rete
{
    /// <summary>
    /// <see cref="IClientCaricamento"/> su FTP in chiaro o FTPS con TLS esplicito obbligatorio
    /// (libreria FluentFTP).
    /// <para>
    /// <b>Solo aggiunta.</b> Il caricamento usa <c>FtpRemoteExists.Skip</c>: FluentFTP controlla
    /// che il nome non esista e, se esiste, non trasferisce nulla. Attenzione: il valore
    /// predefinito di <c>UploadStream</c> è invece la sovrascrittura, che su FluentFTP
    /// <b>cancella</b> prima il file remoto — per questo la modalità è sempre passata
    /// esplicitamente. Il protocollo FTP non ha una "creazione esclusiva" atomica come SFTP: fra il
    /// controllo e la scrittura resta una finestra di pochi millisecondi, ridotta al minimo
    /// ricontrollando l'esistenza subito prima di ogni file (<see cref="CaricamentoReteService"/>).
    /// </para>
    /// <para>
    /// <b>Directory iniziale.</b> Nessun cambio di directory: i nomi base vengono risolti da
    /// FluentFTP rispetto alla directory corrente restituita dal server dopo il login.
    /// </para>
    /// </summary>
    internal sealed class FtpClientCaricamento : IClientCaricamento
    {
        private readonly FtpClient _client;
        private readonly Func<IdentitaServer, bool> _approvaIdentita;
        private readonly string? _improntaSalvata;
        private readonly object _lockCertificato = new();
        private string? _improntaApprovata;
        private bool _disposed;

        public FtpClientCaricamento(ConfigurazioneRete configurazione, Func<IdentitaServer, bool> approvaIdentita)
        {
            ArgumentNullException.ThrowIfNull(configurazione);
            ArgumentNullException.ThrowIfNull(approvaIdentita);
            if (configurazione.Protocollo == ProtocolloRete.Sftp)
                throw new ArgumentException("Per SFTP va usato SftpClientCaricamento.", nameof(configurazione));

            _approvaIdentita = approvaIdentita;
            _improntaSalvata = configurazione.ImprontaServer;

            var config = new FtpConfig
            {
                // FTPS = TLS esplicito obbligatorio ("AUTH TLS" sulla porta 21): se il server non
                // lo supporta la connessione fallisce invece di ripiegare sul chiaro.
                EncryptionMode = configurazione.Protocollo == ProtocolloRete.Ftps
                    ? FtpEncryptionMode.Explicit
                    : FtpEncryptionMode.None,
                ValidateAnyCertificate = false,
                DataConnectionType = FtpDataConnectionType.AutoPassive,
                ConnectTimeout = 20_000,
                ReadTimeout = 60_000,
                DataConnectionConnectTimeout = 20_000,
                DataConnectionReadTimeout = 60_000
            };

            _client = new FtpClient(
                configurazione.Host.Trim(),
                configurazione.Utente,
                configurazione.Password,
                configurazione.PortaEffettiva,
                config);

            _client.ValidateCertificate += ValidaCertificato;
        }

        private void ValidaCertificato(BaseFtpClient client, FtpSslValidationEventArgs e)
        {
            // Certificato valido e firmato da un'autorità riconosciuta da Windows: nessuna domanda.
            if (e.PolicyErrors == SslPolicyErrors.None)
            {
                e.Accept = true;
                return;
            }

            if (e.Certificate is null)
            {
                e.Accept = false;
                return;
            }

            // Certificato autofirmato o con nome diverso dall'host: come FileZilla, si chiede
            // all'utente di riconoscerlo una volta e se ne ricorda l'impronta.
            string impronta = "SHA256:" + Convert.ToHexString(SHA256.HashData(e.Certificate.GetRawCertData()));

            lock (_lockCertificato)
            {
                if (string.Equals(impronta, _improntaApprovata, StringComparison.Ordinal) ||
                    string.Equals(impronta, _improntaSalvata, StringComparison.Ordinal))
                {
                    e.Accept = true;
                    return;
                }

                bool approvato = _approvaIdentita(new IdentitaServer(TipoIdentitaServer.CertificatoTls, impronta, _improntaSalvata));
                if (approvato)
                    _improntaApprovata = impronta;
                e.Accept = approvato;
            }
        }

        public string Connetti()
        {
            _client.Connect();
            return _client.GetWorkingDirectory();
        }

        public IReadOnlyList<string> ElencaDirectoryIniziale() =>
            _client.GetNameListing()
                .Select(voce => voce.Split('/').LastOrDefault() ?? string.Empty)
                .Where(nome => nome.Length > 0 && nome is not "." and not "..")
                .ToList();

        public bool Esiste(string nomeBase)
        {
            CaricamentoReteService.RichiediNomeValido(nomeBase);
            return _client.FileExists(nomeBase);
        }

        public long? Dimensione(string nomeBase)
        {
            CaricamentoReteService.RichiediNomeValido(nomeBase);
            return _client.GetFileSize(nomeBase, -1) is >= 0 and var byteSulServer ? byteSulServer : null;
        }

        public EsitoCaricamentoFile CaricaNuovo(Stream sorgente, string nomeBase, Action<long> byteInviati)
        {
            ArgumentNullException.ThrowIfNull(sorgente);
            ArgumentNullException.ThrowIfNull(byteInviati);
            CaricamentoReteService.RichiediNomeValido(nomeBase);

            FtpStatus esito = _client.UploadStream(
                sorgente,
                nomeBase,
                FtpRemoteExists.Skip,
                createRemoteDir: false,
                progress: avanzamento => byteInviati(avanzamento.TransferredBytes));

            return esito switch
            {
                FtpStatus.Success => EsitoCaricamentoFile.Caricato,
                FtpStatus.Skipped => EsitoCaricamentoFile.GiaPresente,
                _ => throw new IOException("Il server non ha accettato il file.")
            };
        }

        public void Disconnetti()
        {
            if (_disposed) return;
            try
            {
                if (_client.IsConnected)
                    _client.Disconnect();
            }
            catch
            {
                // La connessione viene comunque chiusa da Dispose.
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            Disconnetti();
            _disposed = true;
            _client.ValidateCertificate -= ValidaCertificato;
            _client.Dispose();
        }
    }
}
