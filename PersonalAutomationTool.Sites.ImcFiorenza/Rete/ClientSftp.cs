using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Renci.SshNet;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Rete
{
    /// <summary>
    /// SFTP. Il file si apre sul server in creazione esclusiva (<c>canOverride: false</c>): se il nome esiste già è il server a rifiutare, anche se
    /// è comparso un istante prima. I nomi sono relativi alla cartella iniziale, che non si cambia mai.
    /// </summary>
    internal sealed class ClientSftp : IClientSoloAggiunta
    {
        private readonly PasswordAuthenticationMethod _password;
        private readonly KeyboardInteractiveAuthenticationMethod _domande;
        private readonly SftpClient _client;
        private readonly CancellationToken _annullamento;

        /// <param name="approva">Chiamata, dal thread di rete, per un'identità mai approvata o cambiata.</param>
        public ClientSftp(ConfigurazioneRete configurazione, Func<IdentitaServer, bool> approva, CancellationToken annullamento)
        {
            _annullamento = annullamento;
            string utente = configurazione.Utente.Trim();
            _password = new PasswordAuthenticationMethod(utente, configurazione.Password);
            // Certi server non accettano la password diretta: la chiedono come una domanda.
            _domande = new KeyboardInteractiveAuthenticationMethod(utente);
            _domande.AuthenticationPrompt += (_, e) =>
            {
                foreach (var domanda in e.Prompts.Where(d => !d.IsEchoed)) domanda.Response = configurazione.Password;
            };

            _client = new SftpClient(new ConnectionInfo(configurazione.Host.Trim(), configurazione.PortaEffettiva, utente, _password, _domande)
            {
                Timeout = TimeSpan.FromSeconds(20),
            })
            {
                OperationTimeout = TimeSpan.FromMinutes(2),
            };
            _client.HostKeyReceived += (_, e) =>
            {
                string impronta = $"{e.HostKeyName} SHA256:{e.FingerPrintSHA256}";
                e.CanTrust = impronta == configurazione.Impronta || approva(new IdentitaServer("Chiave SSH del server", impronta, configurazione.Impronta));
            };
        }

        public void Connetti() => _client.ConnectAsync(_annullamento).GetAwaiter().GetResult();

        public IReadOnlyList<string> Elenca() => [.. _client.ListDirectory(".").Select(v => v.Name).Where(n => n is not ("." or ".."))];

        public bool Esiste(string nome) => _client.ExistsAsync(NomeRemoto.Verifica(nome), _annullamento).GetAwaiter().GetResult();

        public long? Dimensione(string nome) => _client.GetAttributesAsync(NomeRemoto.Verifica(nome), _annullamento).GetAwaiter().GetResult().Size;

        public bool Aggiungi(Stream contenuto, string nome, Action<long> inviati)
        {
            _client.UploadFileAsync(contenuto, NomeRemoto.Verifica(nome), canOverride: false,
                new Progresso<UploadFileProgressReport>(a => inviati((long)a.TotalBytesUploaded)), _annullamento).GetAwaiter().GetResult();
            return true;
        }

        public void Dispose()
        {
            _client.Dispose(); // chiude anche la sessione
            _password.Dispose();
            _domande.Dispose();
        }
    }
}
