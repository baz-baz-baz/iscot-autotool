using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Security.Authentication;
using FluentFTP;
using FluentFTP.Exceptions;
using PersonalAutomationTool.Shell.Infrastruttura;
using PersonalAutomationTool.Sites.ImcFiorenza.Lavoro;
using Renci.SshNet.Common;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Rete
{
    /// <summary>
    /// Un errore di rete detto al tecnico: quelli delle librerie sono in inglese, e spesso la causa sta in un'eccezione interna. Mai il testo del
    /// server, che può ripetere host e utente: quello va nel registro, con <see cref="Dettaglio"/>.
    /// </summary>
    internal static class ErroreDiRete
    {
        /// <summary>Che cosa è successo e che cosa fare, in frasi intere.</summary>
        /// <param name="collegato">Vero se con il server si parlava già: «non risponde» e «è caduto» sono due cose diverse.</param>
        /// <param name="caduto">Dopo l'errore il server non risponde più: una libreria a volte dice solo che la richiesta non è riuscita.</param>
        public static string Spiega(Exception errore, bool collegato, bool caduto = false) =>
            Cause(errore).Select(c => Frase(c, collegato, caduto)).FirstOrDefault(f => f is not null) ?? "Qualcosa non ha funzionato. Il dettaglio è nel registro degli invii.";

        /// <summary>Per il registro: il messaggio dell'errore e di tutte le sue cause.</summary>
        public static string Dettaglio(Exception errore) => string.Join(" <- ", Cause(errore).Select(c => c.Message).Distinct());

        /// <summary>L'errore è una risposta del server, come un permesso negato: il collegamento non è caduto.</summary>
        internal static bool HaRisposto(Exception errore) => Cause(errore).Any(c => c is FtpCommandException or SftpPermissionDeniedException or SftpPathNotFoundException);

        private static string? Frase(Exception causa, bool collegato, bool caduto) => causa switch
        {
            FtpCommandException { CompletionCode: ['4', not '3', ..] } => "Il server in questo momento non può. Riprova fra qualche minuto.",
            FtpAuthenticationException or SshAuthenticationException => "Il server non accetta questo utente o questa password. Controllali in «Connessione al server».",
            FtpSecurityNotAvailableException or AuthenticationException => "Con questo server la connessione protetta FTPS non riesce. Controlla protocollo e porta.",
            FileNotFoundException or DirectoryNotFoundException or PathTooLongException or UnauthorizedAccessException => ErroreDiFile.Frase(causa),
            IOException when FileOperationRetry.IsSharingViolation(causa) => ErroreDiFile.Frase(causa),
            FtpException { InnerException: null } or SftpException when !caduto => "Il server ha rifiutato la richiesta. Forse manca il permesso di scrivere, o lo spazio è finito.",
            FtpException { InnerException: null } or SftpException or IOException or SocketException or TimeoutException or OperationCanceledException or SshConnectionException or SshOperationTimeoutException => collegato
                ? "Il collegamento con il server è caduto. Controlla la rete e riprova."
                : "Il server non risponde. Controlla rete, indirizzo, protocollo e porta.",
            _ => null,
        };

        private static IEnumerable<Exception> Cause(Exception errore)
        {
            for (Exception? causa = errore; causa is not null; causa = causa.InnerException) yield return causa;
        }
    }
}
