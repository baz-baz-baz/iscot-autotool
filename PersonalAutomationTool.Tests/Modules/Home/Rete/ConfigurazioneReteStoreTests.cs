using System;
using System.IO;
using System.Text;
using PersonalAutomationTool.Sites.ImcAvMilano.Modules.Home.Rete;
using Xunit;

namespace PersonalAutomationTool.Tests.Modules.Home.Rete
{
    /// <summary>
    /// <see cref="ConfigurazioneReteStore"/> e <see cref="ConfigurazioneRete"/>: le impostazioni del
    /// pulsante "LOG e DUMP in rete" restano solo in locale, cifrate con DPAPI. I valori usati qui
    /// sono fittizi (dominio riservato ".invalid", password generata a ogni esecuzione).
    /// </summary>
    public sealed class ConfigurazioneReteStoreTests : IDisposable
    {
        private readonly string _cartella;
        private readonly string _percorso;

        public ConfigurazioneReteStoreTests()
        {
            _cartella = Path.Combine(Path.GetTempPath(), "PatTests_ConfigRete_" + Guid.NewGuid().ToString("N"));
            _percorso = Path.Combine(_cartella, ConfigurazioneReteStore.NomeFile);
        }

        public void Dispose()
        {
            try { Directory.Delete(_cartella, recursive: true); } catch { /* pulizia best-effort */ }
        }

        private static ConfigurazioneRete Esempio() => new()
        {
            Protocollo = ProtocolloRete.Sftp,
            Host = "server-prova.esempio.invalid",
            Porta = 2222,
            Utente = "utente_prova",
            Password = "pwd-" + Guid.NewGuid().ToString("N"),
            ImprontaServer = "ssh-ed25519 SHA256:impronta-di-prova"
        };

        [Fact]
        public void Salva_PoiTryCarica_RestituisceLaStessaConfigurazione()
        {
            var store = new ConfigurazioneReteStore(_percorso);
            var originale = Esempio();

            store.Salva(originale);

            Assert.True(store.TryCarica(out var letta, out var errore));
            Assert.Null(errore);
            Assert.Equal(originale, letta);
        }

        [Fact]
        public void Salva_IlFileNonContieneInChiaroHostUtenteNePassword()
        {
            var store = new ConfigurazioneReteStore(_percorso);
            var configurazione = Esempio();
            store.Salva(configurazione);

            byte[] contenuto = File.ReadAllBytes(_percorso);
            foreach (string segreto in new[] { configurazione.Host, configurazione.Utente, configurazione.Password })
            {
                Assert.DoesNotContain(segreto, Encoding.UTF8.GetString(contenuto), StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain(segreto, Encoding.Unicode.GetString(contenuto), StringComparison.OrdinalIgnoreCase);
            }
        }

        [Fact]
        public void Salva_NonLasciaFileTemporanei()
        {
            var store = new ConfigurazioneReteStore(_percorso);
            store.Salva(Esempio());
            store.Salva(Esempio() with { Utente = "altro_utente" });

            Assert.True(File.Exists(_percorso));
            Assert.False(File.Exists(_percorso + ".tmp"));
            Assert.True(store.TryCarica(out var letta, out _));
            Assert.Equal("altro_utente", letta!.Utente);
        }

        [Fact]
        public void TryCarica_FileMancante_FalseSenzaErrore()
        {
            var store = new ConfigurazioneReteStore(_percorso);

            Assert.False(store.TryCarica(out var configurazione, out var errore));
            Assert.Null(configurazione);
            Assert.Null(errore);
        }

        [Fact]
        public void TryCarica_FileDanneggiato_FalseConMessaggio()
        {
            Directory.CreateDirectory(_cartella);
            File.WriteAllBytes(_percorso, [1, 2, 3, 4, 5]);
            var store = new ConfigurazioneReteStore(_percorso);

            Assert.False(store.TryCarica(out var configurazione, out var errore));
            Assert.Null(configurazione);
            Assert.False(string.IsNullOrWhiteSpace(errore));
        }

        [Fact]
        public void Cancella_EliminaSoloIlFileLocale()
        {
            var store = new ConfigurazioneReteStore(_percorso);
            store.Salva(Esempio());

            store.Cancella();

            Assert.False(File.Exists(_percorso));
            Assert.False(store.TryCarica(out _, out var errore));
            Assert.Null(errore);
        }

        [Fact]
        public void ToString_NonEspone_HostUtenteEPassword()
        {
            var configurazione = Esempio();
            string testo = configurazione.ToString();

            Assert.DoesNotContain(configurazione.Host, testo);
            Assert.DoesNotContain(configurazione.Utente, testo);
            Assert.DoesNotContain(configurazione.Password, testo);
        }

        [Fact]
        public void ValoriPredefiniti_SonoTuttiVuoti()
        {
            var vuota = new ConfigurazioneRete();

            Assert.Equal(ProtocolloRete.Sftp, vuota.Protocollo);
            Assert.Equal(string.Empty, vuota.Host);
            Assert.Null(vuota.Porta);
            Assert.Equal(string.Empty, vuota.Utente);
            Assert.Equal(string.Empty, vuota.Password);
            Assert.Null(vuota.ImprontaServer);
            Assert.False(vuota.Completa);
        }

        [Theory]
        [InlineData(ProtocolloRete.Sftp, null, 22)]
        [InlineData(ProtocolloRete.Ftp, null, 21)]
        [InlineData(ProtocolloRete.Ftps, null, 21)]
        [InlineData(ProtocolloRete.Sftp, 2222, 2222)]
        [InlineData(ProtocolloRete.Ftp, 2121, 2121)]
        public void PortaEffettiva_VuotaUsaLaStandardDelProtocollo(ProtocolloRete protocollo, int? porta, int attesa) =>
            Assert.Equal(attesa, new ConfigurazioneRete { Protocollo = protocollo, Porta = porta }.PortaEffettiva);

        [Theory]
        [InlineData("", "u", "p", null)]
        [InlineData("sftp://host.invalid", "u", "p", null)]
        [InlineData("host.invalid/cartella", "u", "p", null)]
        [InlineData("host con spazi", "u", "p", null)]
        [InlineData("host.invalid", "", "p", null)]
        [InlineData("host.invalid", "u", "", null)]
        [InlineData("host.invalid", "u", "p", 0)]
        [InlineData("host.invalid", "u", "p", 70000)]
        [InlineData("host.invalid", "u", "p", -1)]
        public void Valida_RifiutaDatiIncompletiOMalformati(string host, string utente, string password, int? porta) =>
            Assert.NotNull(new ConfigurazioneRete { Host = host, Utente = utente, Password = password, Porta = porta }.Valida());

        [Fact]
        public void Valida_AccettaUnaConfigurazioneCompleta() =>
            Assert.Null(Esempio().Valida());

        [Fact]
        public void ChiaveServer_CambiaSeCambianoProtocolloHostOPorta()
        {
            var base_ = Esempio();

            Assert.Equal(base_.ChiaveServer, (base_ with { Utente = "x", Password = "y" }).ChiaveServer);
            Assert.NotEqual(base_.ChiaveServer, (base_ with { Host = "altro.esempio.invalid" }).ChiaveServer);
            Assert.NotEqual(base_.ChiaveServer, (base_ with { Porta = 22 }).ChiaveServer);
            Assert.NotEqual(base_.ChiaveServer, (base_ with { Protocollo = ProtocolloRete.Ftps }).ChiaveServer);
        }
    }
}
