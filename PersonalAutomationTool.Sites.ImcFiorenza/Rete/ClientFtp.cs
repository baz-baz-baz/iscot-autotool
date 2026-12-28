using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Security;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using FluentFTP;
using FluentFTP.Exceptions;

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
        private readonly AsyncFtpClient _client; // quello bloccante, con il server che tace, non si lascia interrompere
        private readonly CancellationToken _annullamento;
        private CancellationTokenSource? _limite;

        /// <summary>
        /// Quanto si aspetta un server che tace. I metodi asincroni della libreria non hanno un tempo massimo mentre si prepara la cifratura: senza
        /// questo «Testa connessione», che non si può annullare, non finirebbe mai. Gli altri tempi, più corti, scattano prima.
        /// </summary>
        internal TimeSpan Silenzio { get; init; } = TimeSpan.FromSeconds(90);

        /// <param name="approva">Chiamata per un certificato che Windows non riconosce e che non è già stato approvato.</param>
        public ClientFtp(ConfigurazioneRete configurazione, Func<IdentitaServer, bool> approva, CancellationToken annullamento)
        {
            _annullamento = annullamento;
            _client = new AsyncFtpClient(configurazione.Host.Trim(), configurazione.Utente.Trim(), configurazione.Password, configurazione.PortaEffettiva, new FtpConfig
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
                _limite?.CancelAfter(Timeout.InfiniteTimeSpan); // chi legge la domanda ha tutto il tempo che vuole
                e.Accept = impronta == approvata || approva(new IdentitaServer("Certificato del server", impronta, approvata));
                _limite?.CancelAfter(Silenzio);
                if (e.Accept) approvata = impronta; // ogni file apre un canale nuovo, con lo stesso certificato: una domanda basta
            };
        }

        /// <summary>Aspetta la libreria finché non finisce, non si annulla o il server non tace per più di <see cref="Silenzio"/>.</summary>
        private T Attendi<T>(Func<CancellationToken, Task<T>> operazione)
        {
            using var limite = _limite = new CancellationTokenSource(Silenzio);
            using var premuto = _annullamento.Register(limite.Cancel);
            return operazione(limite.Token).GetAwaiter().GetResult();
        }

        public void Connetti() => Attendi(async ferma =>
        {
            await _client.Connect(ferma).ConfigureAwait(false);
            return true;
        });

        public IReadOnlyList<string> Elenca() => [.. Attendi(ferma => _client.GetNameListing(ferma)).Select(v => v.Split('/')[^1]).Where(n => n.Length > 0 && n is not ("." or ".."))];

        public bool Esiste(string nome) => Attendi(ferma => _client.FileExists(NomeRemoto.Verifica(nome), ferma));

        public long? Dimensione(string nome) => Attendi(ferma => _client.GetFileSize(NomeRemoto.Verifica(nome), -1, ferma)) is >= 0 and var byteRemoti ? byteRemoti : null;

        public bool Aggiungi(Stream contenuto, string nome, Action<long> inviati) =>
            Attendi(ferma => _client.UploadStream(contenuto, NomeRemoto.Verifica(nome), FtpRemoteExists.Skip, createRemoteDir: false, new Progresso<FtpProgress>(a =>
            {
                _limite?.CancelAfter(Silenzio); // finché passa qualcosa si aspetta
                inviati(a.TransferredBytes);
            }), ferma)) switch
            {
                FtpStatus.Success => true,
                FtpStatus.Skipped => false,
                _ => throw new FtpException("Il server non ha accettato il file."),
            };

        public void Dispose()
        {
            if (_annullamento.IsCancellationRequested || _limite is { IsCancellationRequested: true }) _client.Config.DisconnectWithQuit = false; // a un server che tace non si aspetta che risponda al saluto
            _client.Dispose(); // chiude anche la sessione
        }
    }
}
