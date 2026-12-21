using System.Windows;

namespace PersonalAutomationTool.Sites.ImcAvMilano.Modules.Home.Rete
{
    /// <summary>
    /// Domanda all'utente se fidarsi del server, come fa FileZilla alla prima connessione (chiave
    /// host SSH sconosciuta, certificato TLS non verificabile) o quando l'identità cambia. La
    /// risposta predefinita è sempre "No". Da chiamare sul thread dell'interfaccia.
    /// </summary>
    internal static class ApprovazioneIdentitaServer
    {
        public static bool Chiedi(Window? proprietario, ConfigurazioneRete configurazione, IdentitaServer identita)
        {
            string tipo = identita.Tipo == TipoIdentitaServer.ChiaveSsh ? "Chiave host SSH" : "Certificato TLS";
            string server = $"{configurazione.Host.Trim()}:{configurazione.PortaEffettiva}";

            string testo;
            MessageBoxImage icona;
            if (identita.Cambiata)
            {
                testo =
                    $"ATTENZIONE: l'identità del server {server} è CAMBIATA rispetto a quella approvata in precedenza.\n\n" +
                    "Può dipendere da una riconfigurazione del server, ma anche da un tentativo di intercettare la " +
                    "connessione. Nel dubbio rispondere No e verificare con chi gestisce il server.\n\n" +
                    $"{tipo} approvata in precedenza:\n{identita.ImprontaSalvata}\n\n" +
                    $"{tipo} presentata ora:\n{identita.Impronta}\n\n" +
                    "Fidarsi della nuova identità e proseguire?";
                icona = MessageBoxImage.Warning;
            }
            else
            {
                testo =
                    $"Il server {server} non è ancora conosciuto da questo PC.\n\n" +
                    $"{tipo}:\n{identita.Impronta}\n\n" +
                    "Se l'impronta coincide con quella attesa (ad esempio quella mostrata da FileZilla alla prima " +
                    "connessione), rispondere Sì: verrà ricordata e non sarà più chiesta.\n\n" +
                    "Fidarsi di questo server e proseguire?";
                icona = MessageBoxImage.Question;
            }

            MessageBoxResult risposta = proprietario is not null
                ? MessageBox.Show(proprietario, testo, "Identità del server", MessageBoxButton.YesNo, icona, MessageBoxResult.No)
                : MessageBox.Show(testo, "Identità del server", MessageBoxButton.YesNo, icona, MessageBoxResult.No);

            return risposta == MessageBoxResult.Yes;
        }
    }
}
