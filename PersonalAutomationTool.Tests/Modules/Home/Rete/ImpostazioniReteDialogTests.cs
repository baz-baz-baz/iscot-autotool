using System;
using System.IO;
using PersonalAutomationTool.Sites.ImcAvMilano.Modules.Home.Rete;
using Xunit;

namespace PersonalAutomationTool.Tests.Modules.Home.Rete
{
    /// <summary>
    /// Smoke test della finestra di configurazione: l'XAML si carica (errori di stile o risorse
    /// emergerebbero solo a runtime) e, senza impostazioni salvate, tutti i campi nascono vuoti.
    /// La finestra viene solo costruita, mai mostrata.
    /// </summary>
    public sealed class ImpostazioniReteDialogTests : IDisposable
    {
        private readonly string _cartella = Path.Combine(Path.GetTempPath(), "PatTests_DialogRete_" + Guid.NewGuid().ToString("N"));

        public void Dispose()
        {
            try { Directory.Delete(_cartella, recursive: true); } catch { /* pulizia best-effort */ }
        }

        [Fact]
        public void SenzaImpostazioniSalvate_CampiVuoti_ProtocolloSftp()
        {
            var store = new ConfigurazioneReteStore(Path.Combine(_cartella, ConfigurazioneReteStore.NomeFile));

            AmbienteWpfTest.Esegui(() =>
            {
                var dialog = new ImpostazioniReteDialog(store);

                Assert.Equal(ProtocolloRete.Sftp, dialog.CmbProtocollo.SelectedValue);
                Assert.Equal(string.Empty, dialog.TxtHost.Text);
                Assert.Equal(string.Empty, dialog.TxtPorta.Text);
                Assert.Equal(string.Empty, dialog.TxtUtente.Text);
                Assert.Equal(string.Empty, dialog.PwdPassword.Password);
                Assert.Contains("22", dialog.TxtSuggerimentoPorta.Text);

                dialog.Close();
            });
        }

        [Fact]
        public void ConImpostazioniSalvate_RicaricaICampi()
        {
            var store = new ConfigurazioneReteStore(Path.Combine(_cartella, ConfigurazioneReteStore.NomeFile));
            var salvata = new ConfigurazioneRete
            {
                Protocollo = ProtocolloRete.Ftps,
                Host = "server-prova.esempio.invalid",
                Utente = "utente_prova",
                Password = "pwd-" + Guid.NewGuid().ToString("N")
            };
            store.Salva(salvata);

            AmbienteWpfTest.Esegui(() =>
            {
                var dialog = new ImpostazioniReteDialog(store);

                Assert.Equal(ProtocolloRete.Ftps, dialog.CmbProtocollo.SelectedValue);
                Assert.Equal(salvata.Host, dialog.TxtHost.Text);
                Assert.Equal(string.Empty, dialog.TxtPorta.Text);
                Assert.Equal(salvata.Utente, dialog.TxtUtente.Text);
                Assert.Equal(salvata.Password, dialog.PwdPassword.Password);
                Assert.Contains("21", dialog.TxtSuggerimentoPorta.Text);

                dialog.Close();
            });
        }
    }
}
