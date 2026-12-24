using System;
using System.IO;
using System.Linq;
using System.Net;
using PersonalAutomationTool.Sites.ImcAvMilano.Modules.Home.Rete;
using Xunit;
using Xunit.Abstractions;

namespace PersonalAutomationTool.Tests.Modules.Home.Rete
{
    /// <summary>
    /// Il percorso FTP reale (<see cref="CaricamentoReteService"/> + <c>FtpClientCaricamento</c> +
    /// FluentFTP) contro <see cref="ServerFtpFinto"/> su loopback. Il punto principale è l'elenco
    /// dei comandi effettivamente inviati: solo login, lettura e STOR di file nuovi nella directory
    /// iniziale; mai eliminazione, rinomina, cambio directory o creazione di cartelle.
    /// </summary>
    public sealed class FtpClientCaricamentoTests : IDisposable
    {
        /// <summary>Comandi FTP ammessi per il pulsante "LOG e DUMP in rete".</summary>
        private static readonly string[] VerbiAmmessi =
        [
            "USER", "PASS", "FEAT", "OPTS", "SYST", "PWD", "XPWD", "TYPE", "NOOP", "MODE", "STRU",
            "SIZE", "MDTM", "EPSV", "PASV", "NLST", "LIST", "STOR", "QUIT"
        ];

        private const string Utente = "utente_prova";
        private readonly string _password = "pwd-" + Guid.NewGuid().ToString("N");
        private readonly string _cartella;
        private readonly ServerFtpFinto _server;
        private readonly CaricamentoReteLog _log;
        private readonly ITestOutputHelper _output;

        public FtpClientCaricamentoTests(ITestOutputHelper output)
        {
            _output = output;
            _cartella = Path.Combine(Path.GetTempPath(), "PatTests_Ftp_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_cartella);
            _server = new ServerFtpFinto(Utente, _password);
            _log = new CaricamentoReteLog(Path.Combine(_cartella, CaricamentoReteLog.NomeFile));
        }

        public void Dispose()
        {
            _server.Dispose();
            try { Directory.Delete(_cartella, recursive: true); } catch { /* pulizia best-effort */ }
        }

        private ConfigurazioneRete Configurazione(string? password = null) => new()
        {
            Protocollo = ProtocolloRete.Ftp,
            Host = IPAddress.Loopback.ToString(),
            Porta = _server.Porta,
            Utente = Utente,
            Password = password ?? _password
        };

        private void AssertSoloComandiAmmessi()
        {
            _output.WriteLine("Comandi ricevuti dal server: " + string.Join(" | ", _server.Comandi));
            var nonAmmessi = _server.Verbi.Where(v => !VerbiAmmessi.Contains(v)).Distinct().ToArray();
            Assert.True(nonAmmessi.Length == 0, "Comandi FTP non ammessi inviati al server: " + string.Join(", ", nonAmmessi));
        }

        [Fact]
        public void Invia_CaricaINuovi_SaltaGliEsistenti_SoloComandiNonDistruttivi()
        {
            byte[] contenutoNuovo = Enumerable.Range(0, 300_000).Select(i => (byte)(i * 7)).ToArray();
            string nuovo = Path.Combine(_cartella, "SR1266810 LOG E404P 633 04.02HR 021226 Prova.zip");
            string esistente = Path.Combine(_cartella, "SR1266810 DUMP E404P 633 04.02HR 021226 Prova.zip");
            File.WriteAllBytes(nuovo, contenutoNuovo);
            File.WriteAllBytes(esistente, [1, 2, 3]);

            string remotoEsistente = $"{ServerFtpFinto.DirectoryIniziale}/{Path.GetFileName(esistente)}";
            _server.File[remotoEsistente] = [9, 9, 9];

            bool approvazioneChiesta = false;
            var riepilogo = new CaricamentoReteService(_log).Invia(
                Configurazione(),
                [esistente, nuovo],
                _ => approvazioneChiesta = true);

            Assert.Null(riepilogo.ErroreConnessione);
            Assert.Equal(ServerFtpFinto.DirectoryIniziale, riepilogo.DirectoryIniziale);
            Assert.Equal([Path.GetFileName(nuovo)], riepilogo.Inviati);
            Assert.Equal([Path.GetFileName(esistente)], riepilogo.GiaPresenti);
            Assert.Empty(riepilogo.Errori);

            // Il file già presente è intatto; il nuovo è arrivato identico, nella directory iniziale.
            Assert.Equal(new byte[] { 9, 9, 9 }, _server.File[remotoEsistente]);
            Assert.Equal(contenutoNuovo, _server.File[$"{ServerFtpFinto.DirectoryIniziale}/{Path.GetFileName(nuovo)}"]);
            Assert.Equal(2, _server.File.Count);

            AssertSoloComandiAmmessi();
            Assert.Single(_server.Verbi, "STOR");
            Assert.Contains("QUIT", _server.Verbi);
            Assert.False(approvazioneChiesta); // FTP in chiaro: nessun certificato da approvare
        }

        [Fact]
        public void Invia_FileIncompletoSulServer_LoDice_SenzaToccarlo()
        {
            string file = Path.Combine(_cartella, "a.zip");
            File.WriteAllBytes(file, new byte[2_000]);
            string remoto = $"{ServerFtpFinto.DirectoryIniziale}/a.zip";
            _server.File[remoto] = new byte[500];

            var riepilogo = new CaricamentoReteService(_log).Invia(Configurazione(), [file], _ => false);

            Assert.Empty(riepilogo.GiaPresenti);
            Assert.Contains("500 byte invece di 2.000 byte", Assert.Single(riepilogo.Errori).Motivo);
            Assert.Equal(500, _server.File[remoto].Length);
            AssertSoloComandiAmmessi();
            Assert.DoesNotContain("STOR", _server.Verbi);
        }

        [Fact]
        public void TestaConnessione_NonScriveNulla()
        {
            _server.File[$"{ServerFtpFinto.DirectoryIniziale}/presente.zip"] = [1];

            var esito = new CaricamentoReteService(_log).TestaConnessione(Configurazione(), _ => false);

            Assert.True(esito.Riuscito, esito.Errore);
            Assert.Equal(ServerFtpFinto.DirectoryIniziale, esito.DirectoryIniziale);
            Assert.Equal(1, esito.ElementiPresenti);
            AssertSoloComandiAmmessi();
            Assert.DoesNotContain("STOR", _server.Verbi);
            Assert.Contains("QUIT", _server.Verbi);
        }

        [Fact]
        public void Invia_PasswordErrata_NessunTrasferimento()
        {
            string file = Path.Combine(_cartella, "a.zip");
            File.WriteAllBytes(file, [1]);

            var riepilogo = new CaricamentoReteService(_log).Invia(Configurazione("sbagliata"), [file], _ => false);

            Assert.NotNull(riepilogo.ErroreConnessione);
            Assert.Empty(riepilogo.Inviati);
            Assert.Empty(_server.File);
            AssertSoloComandiAmmessi();
            Assert.DoesNotContain("STOR", _server.Verbi);
        }
    }
}
