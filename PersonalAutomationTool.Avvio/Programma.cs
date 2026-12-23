using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Windows;

namespace PersonalAutomationTool.Avvio
{
    /// <summary>Apre il programma; se su questo PC non c'è ancora, prima lo scarica.</summary>
    internal static class Programma
    {
        [STAThread]
        private static void Main()
        {
            // Un doppio clic di troppo non deve scaricare due volte.
            using var unico = new Mutex(initiallyOwned: true, @"Local\PersonalAutomationTool.Avvio", out bool primo);
            if (!primo) return;

            using var installazione = new Installazione(Installazione.CartellaPredefinita, Rete(), TimeSpan.FromSeconds(45));
            try
            {
                if (installazione.Presente)
                {
                    Apri(installazione.Eseguibile);
                    return;
                }
            }
            catch (Win32Exception ex) when (Installazione.Rovinato(ex))
            {
                // Si prosegue con il download, che lo sostituisce.
            }
            catch (Win32Exception ex)
            {
                MessageBox.Show("Non riesco ad aprire il programma: " + ex.Message + "\n\n" + installazione.Eseguibile,
                    "Personal Automation Tool", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            new Application().Run(new FinestraScaricamento(installazione));
        }

        /// <summary>Se il programma è già aperto, è lui a riportare in primo piano la sua finestra.</summary>
        public static Process? Apri(string eseguibile) =>
            Process.Start(new ProcessStartInfo(eseguibile) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(eseguibile)! });

        /// <summary>La rete come la vede Windows: proxy aziendale compreso, con le credenziali dell'utente. TLS 1.2 va chiesto sui Windows meno recenti.</summary>
        private static HttpClientHandler Rete()
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            IWebProxy proxy = WebRequest.GetSystemWebProxy();
            proxy.Credentials = CredentialCache.DefaultCredentials;
            return new HttpClientHandler { Proxy = proxy, UseProxy = true };
        }
    }
}
