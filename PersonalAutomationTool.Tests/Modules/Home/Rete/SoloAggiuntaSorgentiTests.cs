using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;
using PersonalAutomationTool.Sites.ImcAvMilano.Modules.Home.Rete;

namespace PersonalAutomationTool.Tests.Modules.Home.Rete
{
    /// <summary>
    /// Guardia sul codice sorgente dei file che parlano con il server (SFTP non è provabile qui senza
    /// un server SSH): nessuna chiamata di eliminazione, rinomina, spostamento, cambio directory,
    /// creazione di cartelle, permessi o sovrascrittura. Se un domani qualcuno ne aggiungesse una,
    /// questo test fallisce prima che arrivi sul server di produzione.
    /// </summary>
    public sealed class SoloAggiuntaSorgentiTests
    {
        private static readonly string[] FileCheParlanoColServer =
        [
            "SftpClientCaricamento.cs",
            "FtpClientCaricamento.cs",
            "CaricamentoReteService.cs",
            "IClientCaricamento.cs"
        ];

        private static readonly string[] ChiamateVietate =
        [
            "Delete", "Remove", "Rename", "Move", "ChangeDirectory", "SetWorkingDirectory", "CreateDirectory",
            "ChangePermissions", "SetPermissions", "Chmod", "Chown", "SymbolicLink", "RunCommand", "Execute",
            "SetLastWriteTime", "SetModifiedTime", "SetAttributes", "Append", "Truncate",
            "FtpRemoteExists.Overwrite", "FtpRemoteExists.NoCheck", "FtpRemoteExists.Resume",
            "FtpRemoteExists.AddToEnd", "canOverride: true", "createRemoteDir: true"
        ];

        private static string CartellaRete()
        {
            var cartella = new DirectoryInfo(AppContext.BaseDirectory);
            while (cartella is not null && !File.Exists(Path.Combine(cartella.FullName, "iscot-autotool.sln")))
                cartella = cartella.Parent;

            Assert.NotNull(cartella);
            return Path.Combine(cartella!.FullName, "PersonalAutomationTool.Sites.ImcAvMilano", "modules", "home", "rete");
        }

        /// <summary>Il codice senza commenti, così le spiegazioni in italiano non fanno scattare la guardia.</summary>
        private static string CodiceSenzaCommenti(string percorso)
        {
            string testo = File.ReadAllText(percorso);
            testo = Regex.Replace(testo, @"/\*.*?\*/", string.Empty, RegexOptions.Singleline);
            return string.Join("\n", testo.Split('\n').Select(riga =>
            {
                int commento = riga.IndexOf("//", StringComparison.Ordinal);
                return commento >= 0 ? riga[..commento] : riga;
            }));
        }

        [Fact]
        public void IClientDelServer_NonContengonoChiamateDistruttive()
        {
            string cartella = CartellaRete();

            foreach (string nome in FileCheParlanoColServer)
            {
                // FileShare.Delete riguarda la lettura del file LOCALE (non blocca chi lo elimina in
                // locale mentre lo si invia): non è un'operazione sul server.
                string codice = CodiceSenzaCommenti(Path.Combine(cartella, nome))
                    .Replace("FileShare.Delete", string.Empty, StringComparison.Ordinal);
                var trovate = ChiamateVietate.Where(v => codice.Contains(v, StringComparison.Ordinal)).ToArray();
                Assert.True(trovate.Length == 0, $"{nome} contiene chiamate vietate sul server: {string.Join(", ", trovate)}");
            }
        }

        [Fact]
        public void IClient_UsanoLaScritturaSenzaSovrascrittura()
        {
            string cartella = CartellaRete();

            Assert.Contains("canOverride: false", CodiceSenzaCommenti(Path.Combine(cartella, "SftpClientCaricamento.cs")));
            Assert.Contains("FtpRemoteExists.Skip", CodiceSenzaCommenti(Path.Combine(cartella, "FtpClientCaricamento.cs")));
        }
    }
}
