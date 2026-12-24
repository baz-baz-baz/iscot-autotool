using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Renci.SshNet;

namespace PersonalAutomationTool.Sites.ImcAvMilano.Modules.Home.Rete
{
    /// <summary>
    /// <see cref="IClientCaricamento"/> su SFTP (libreria SSH.NET).
    /// <para>
    /// <b>Solo aggiunta.</b> Di tutta l'API di <see cref="SftpClient"/> vengono usati unicamente:
    /// connessione, <c>WorkingDirectory</c> (lettura), elenco ed esistenza nella directory iniziale,
    /// e <c>UploadFile</c> con <c>canOverride: false</c>, che apre il file remoto con il flag
    /// SFTP <c>CREATE_NEW</c>: se il nome esiste già è il server stesso a rifiutare la scrittura,
    /// anche se un altro utente lo ha creato un istante dopo il nostro controllo.
    /// </para>
    /// <para>
    /// <b>Directory iniziale.</b> SSH.NET risolve i nomi relativi rispetto alla directory in cui il
    /// server posiziona l'utente al login (letta una sola volta alla connessione). Qui non si cambia
    /// mai directory e si passano solo nomi base validati, quindi ogni file finisce lì.
    /// </para>
    /// </summary>
    internal sealed class SftpClientCaricamento : IClientCaricamento
    {
        private static readonly TimeSpan TimeoutConnessione = TimeSpan.FromSeconds(20);
        private static readonly TimeSpan TimeoutOperazione = TimeSpan.FromMinutes(2);

        private readonly SftpClient _client;
        private readonly PasswordAuthenticationMethod _autenticazionePassword;
        private readonly KeyboardInteractiveAuthenticationMethod _autenticazioneInterattiva;
        private bool _disposed;

        public SftpClientCaricamento(ConfigurazioneRete configurazione, Func<IdentitaServer, bool> approvaIdentita)
        {
            ArgumentNullException.ThrowIfNull(configurazione);
            ArgumentNullException.ThrowIfNull(approvaIdentita);

            string password = configurazione.Password;

            // "Normale" di FileZilla: password, e in alternativa keyboard-interactive (molti server
            // SSH accettano solo questo metodo, che chiede la stessa password come "domanda").
            _autenticazionePassword = new PasswordAuthenticationMethod(configurazione.Utente, password);
            _autenticazioneInterattiva = new KeyboardInteractiveAuthenticationMethod(configurazione.Utente);
            _autenticazioneInterattiva.AuthenticationPrompt += (_, e) =>
            {
                foreach (var domanda in e.Prompts)
                {
                    // Le domande "non in eco" sono quelle segrete, cioè la password.
                    if (!domanda.IsEchoed)
                        domanda.Response = password;
                }
            };

            var connessione = new ConnectionInfo(
                configurazione.Host.Trim(),
                configurazione.PortaEffettiva,
                configurazione.Utente,
                _autenticazionePassword,
                _autenticazioneInterattiva)
            {
                Timeout = TimeoutConnessione
            };

            _client = new SftpClient(connessione)
            {
                OperationTimeout = TimeoutOperazione
            };

            string? improntaSalvata = configurazione.ImprontaServer;
            _client.HostKeyReceived += (_, e) =>
            {
                string impronta = $"{e.HostKeyName} SHA256:{e.FingerPrintSHA256}";
                e.CanTrust = string.Equals(impronta, improntaSalvata, StringComparison.Ordinal)
                    || approvaIdentita(new IdentitaServer(TipoIdentitaServer.ChiaveSsh, impronta, improntaSalvata));
            };
        }

        public string Connetti()
        {
            _client.Connect();
            return _client.WorkingDirectory;
        }

        public IReadOnlyList<string> ElencaDirectoryIniziale() =>
            _client.ListDirectory(".")
                .Select(voce => voce.Name)
                .Where(nome => nome is not "." and not "..")
                .ToList();

        public bool Esiste(string nomeBase)
        {
            CaricamentoReteService.RichiediNomeValido(nomeBase);
            return _client.Exists(nomeBase);
        }

        public long? Dimensione(string nomeBase)
        {
            CaricamentoReteService.RichiediNomeValido(nomeBase);
            return _client.GetAttributes(nomeBase).Size;
        }

        public EsitoCaricamentoFile CaricaNuovo(Stream sorgente, string nomeBase, Action<long> byteInviati)
        {
            ArgumentNullException.ThrowIfNull(sorgente);
            ArgumentNullException.ThrowIfNull(byteInviati);
            CaricamentoReteService.RichiediNomeValido(nomeBase);

            // canOverride: false → flag CREATE_NEW: il server rifiuta se il file esiste già.
            _client.UploadFile(sorgente, nomeBase, canOverride: false, inviati => byteInviati((long)inviati));
            return EsitoCaricamentoFile.Caricato;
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
                // La sessione verrà comunque chiusa da Dispose: un errore di chiusura non deve
                // nascondere l'esito (o l'errore) del trasferimento.
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            Disconnetti();
            _disposed = true;
            _client.Dispose();
            _autenticazionePassword.Dispose();
            _autenticazioneInterattiva.Dispose();
        }
    }
}
