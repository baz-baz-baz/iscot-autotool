using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PersonalAutomationTool.Sites.ImcAvMilano.Modules.Home.Rete;
using Xunit;

namespace PersonalAutomationTool.Tests.Modules.Home.Rete
{
    /// <summary>
    /// <see cref="CaricamentoReteService"/> con un client finto: verifica le regole di "solo
    /// aggiunta" (salta i file già presenti, nessun nome con percorso, sessione sempre chiusa)
    /// indipendentemente dal protocollo.
    /// </summary>
    public sealed class CaricamentoReteServiceTests : IDisposable
    {
        private readonly string _cartella;
        private readonly CaricamentoReteLog _log;

        public CaricamentoReteServiceTests()
        {
            _cartella = Path.Combine(Path.GetTempPath(), "PatTests_InvioRete_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_cartella);
            _log = new CaricamentoReteLog(Path.Combine(_cartella, "registro", CaricamentoReteLog.NomeFile));
        }

        public void Dispose()
        {
            try { Directory.Delete(_cartella, recursive: true); } catch { /* pulizia best-effort */ }
        }

        private static readonly ConfigurazioneRete Configurazione = new()
        {
            Protocollo = ProtocolloRete.Sftp,
            Host = "server-prova.esempio.invalid",
            Utente = "utente_prova",
            Password = "password-di-prova-123"
        };

        private static bool MaiApprovare(IdentitaServer _) => false;

        private string CreaFile(string nome, byte[]? contenuto = null)
        {
            string percorso = Path.Combine(_cartella, nome);
            File.WriteAllBytes(percorso, contenuto ?? [1, 2, 3]);
            return percorso;
        }

        private CaricamentoReteService Servizio(ClientFinto client) => new((_, _) => client, _log);

        // ── Selezione dei file locali ──────────────────────────────────────────────────

        [Fact]
        public void TrovaZipDaInviare_SoloZipDelPrimoLivello_SenzaDistinzioneMaiuscole()
        {
            CreaFile("SR1 LOG ETR700 117.zip");
            CreaFile("SR2 DUMP ETR700 117.ZIP");
            CreaFile("altro.Zip");
            CreaFile("note.txt");
            CreaFile("archivio.zipx");
            CreaFile("archivio.zip.tmp");
            Directory.CreateDirectory(Path.Combine(_cartella, "SR3 LOG ETR700 117"));
            Directory.CreateDirectory(Path.Combine(_cartella, "cartella.zip"));
            Directory.CreateDirectory(Path.Combine(_cartella, "sotto"));
            File.WriteAllBytes(Path.Combine(_cartella, "sotto", "annidato.zip"), [1]);

            string[] trovati = CaricamentoReteService.TrovaZipDaInviare(_cartella).Select(f => Path.GetFileName(f)).ToArray();

            Assert.Equal(new[] { "altro.Zip", "SR1 LOG ETR700 117.zip", "SR2 DUMP ETR700 117.ZIP" }, trovati);
        }

        [Fact]
        public void TrovaZipDaInviare_NessunoZip_ElencoVuoto()
        {
            CreaFile("note.txt");
            Directory.CreateDirectory(Path.Combine(_cartella, "SR1 LOG ETR700 117"));

            Assert.Empty(CaricamentoReteService.TrovaZipDaInviare(_cartella));
        }

        [Theory]
        [InlineData("SR1266810 LOG E404P 633 04.02HR 021226 Rossi.zip")]
        [InlineData("archivio.ZIP")]
        [InlineData("a.zip")]
        public void NomeRemotoValido_AccettaNomiBaseZip(string nome) =>
            Assert.True(CaricamentoReteService.NomeRemotoValido(nome));

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData(".zip")]
        [InlineData("../fuori.zip")]
        [InlineData("..\\fuori.zip")]
        [InlineData("cartella/file.zip")]
        [InlineData("cartella\\file.zip")]
        [InlineData("/assoluto.zip")]
        [InlineData("C:file.zip")]
        [InlineData("nome..zip")]
        [InlineData(" spazio.zip")]
        [InlineData("spazio.zip ")]
        [InlineData("riga\r\nDELE x.zip")]
        [InlineData("file.txt")]
        [InlineData("file.zip.tmp")]
        public void NomeRemotoValido_RifiutaPercorsiTraversalEControllo(string? nome) =>
            Assert.False(CaricamentoReteService.NomeRemotoValido(nome));

        // ── Invio ──────────────────────────────────────────────────────────────────────

        [Fact]
        public void Invia_CaricaINuovi_SaltaGliEsistenti_SenzaToccarli()
        {
            string nuovo = CreaFile("nuovo.zip", [7, 8, 9]);
            string esistente = CreaFile("esistente.zip", [1, 1, 1]);
            var client = new ClientFinto();
            client.Remoti["esistente.zip"] = [5, 5, 5];

            var riepilogo = Servizio(client).Invia(Configurazione, [esistente, nuovo], MaiApprovare);

            Assert.Null(riepilogo.ErroreConnessione);
            Assert.Equal(["nuovo.zip"], riepilogo.Inviati);
            Assert.Equal(["esistente.zip"], riepilogo.GiaPresenti);
            Assert.Empty(riepilogo.Errori);
            Assert.Equal(new byte[] { 5, 5, 5 }, client.Remoti["esistente.zip"]);
            Assert.Equal(new byte[] { 7, 8, 9 }, client.Remoti["nuovo.zip"]);
            Assert.DoesNotContain("CaricaNuovo esistente.zip", client.Chiamate);
            Assert.True(client.Chiuso);
        }

        [Fact]
        public void Invia_FileCreatoDaAltriFraControlloEScrittura_RisultaGiaPresente()
        {
            string file = CreaFile("conteso.zip");
            var client = new ClientFinto { CreatoDaAltriAlCaricamento = "conteso.zip" };

            var riepilogo = Servizio(client).Invia(Configurazione, [file], MaiApprovare);

            Assert.Empty(riepilogo.Inviati);
            Assert.Equal(["conteso.zip"], riepilogo.GiaPresenti);
        }

        [Fact]
        public void Invia_ConnessioneNonRiuscita_NessunInvio_SessioneChiusa()
        {
            string file = CreaFile("a.zip");
            var client = new ClientFinto { ConnessioneFallisce = true };

            var riepilogo = Servizio(client).Invia(Configurazione, [file], MaiApprovare);

            Assert.NotNull(riepilogo.ErroreConnessione);
            Assert.Empty(riepilogo.Inviati);
            Assert.DoesNotContain(client.Chiamate, c => c.StartsWith("CaricaNuovo", StringComparison.Ordinal));
            Assert.True(client.Chiuso);
        }

        [Fact]
        public void Invia_ErroreSuUnFile_ProsegueConIlSuccessivo_ESegnalaSeOraPresente()
        {
            string primo = CreaFile("primo.zip");
            string secondo = CreaFile("secondo.zip");
            var client = new ClientFinto { ErroreAMetaCaricamento = "primo.zip" };

            var riepilogo = Servizio(client).Invia(Configurazione, [primo, secondo], MaiApprovare);

            Assert.Equal(["secondo.zip"], riepilogo.Inviati);
            var errore = Assert.Single(riepilogo.Errori);
            Assert.Equal("primo.zip", errore.Nome);
            Assert.Contains("potrebbe essere incompleto", errore.Motivo);
            Assert.True(client.Chiuso);
        }

        [Fact]
        public void Invia_EccezioneInattesa_SessioneChiusaComunque()
        {
            string file = CreaFile("a.zip");
            var client = new ClientFinto { EsisteLancia = true };

            var riepilogo = Servizio(client).Invia(Configurazione, [file], MaiApprovare);

            Assert.Single(riepilogo.Errori);
            Assert.True(client.Chiuso);
        }

        [Fact]
        public void Invia_NomeNonValido_NonRaggiungeMaiIlServer()
        {
            string file = CreaFile("nome..zip");
            var client = new ClientFinto();

            var riepilogo = Servizio(client).Invia(Configurazione, [file], MaiApprovare);

            Assert.Single(riepilogo.Errori);
            Assert.Empty(client.Chiamate); // nessuna connessione aperta
        }

        [Fact]
        public void Invia_IlRegistroLocaleNonContieneHostUtenteNePassword()
        {
            string file = CreaFile("a.zip");
            var client = new ClientFinto
            {
                ConnessioneFallisce = true,
                MessaggioErroreConnessione = $"Impossibile connettersi a {Configurazione.Host}:22 come {Configurazione.Utente} ({Configurazione.Password})"
            };

            Servizio(client).Invia(Configurazione, [file], MaiApprovare);

            string registro = File.ReadAllText(_log.Percorso);
            Assert.Contains("CONNESSIONE NON RIUSCITA", registro);
            Assert.DoesNotContain(Configurazione.Host, registro, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(Configurazione.Utente, registro, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(Configurazione.Password, registro, StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public void TestaConnessione_LeggeSoltanto_EChiudeLaSessione()
        {
            var client = new ClientFinto();
            client.Remoti["x.zip"] = [1];
            client.Remoti["y.zip"] = [2];

            var esito = Servizio(client).TestaConnessione(Configurazione, MaiApprovare);

            Assert.True(esito.Riuscito);
            Assert.Equal(ClientFinto.DirectoryIniziale, esito.DirectoryIniziale);
            Assert.Equal(2, esito.ElementiPresenti);
            Assert.Equal(["Connetti", "ElencaDirectoryIniziale", "Disconnetti", "Dispose"], client.Chiamate);
        }

        [Fact]
        public void IClientCaricamento_EsponeSoloOperazioniNonDistruttive()
        {
            var metodi = typeof(IClientCaricamento).GetMethods()
                .Select(m => m.Name)
                .Concat(typeof(IClientCaricamento).GetInterfaces().SelectMany(i => i.GetMethods()).Select(m => m.Name))
                .OrderBy(n => n, StringComparer.Ordinal)
                .ToArray();

            Assert.Equal(["CaricaNuovo", "Connetti", "Disconnetti", "Dispose", "ElencaDirectoryIniziale", "Esiste"], metodi);
        }

        /// <summary>Server in memoria: registra ogni chiamata ricevuta dal servizio.</summary>
        private sealed class ClientFinto : IClientCaricamento
        {
            public const string DirectoryIniziale = "/home/prova";

            public Dictionary<string, byte[]> Remoti { get; } = new(StringComparer.Ordinal);
            public List<string> Chiamate { get; } = [];
            public bool ConnessioneFallisce { get; init; }
            public string MessaggioErroreConnessione { get; init; } = "Connessione rifiutata.";
            public string? CreatoDaAltriAlCaricamento { get; init; }
            public string? ErroreAMetaCaricamento { get; init; }
            public bool EsisteLancia { get; init; }
            public bool Chiuso { get; private set; }

            public string Connetti()
            {
                Chiamate.Add("Connetti");
                if (ConnessioneFallisce) throw new IOException(MessaggioErroreConnessione);
                return DirectoryIniziale;
            }

            public IReadOnlyList<string> ElencaDirectoryIniziale()
            {
                Chiamate.Add("ElencaDirectoryIniziale");
                return Remoti.Keys.ToList();
            }

            public bool Esiste(string nomeBase)
            {
                Chiamate.Add("Esiste " + nomeBase);
                if (EsisteLancia) throw new IOException("Connessione persa.");
                return Remoti.ContainsKey(nomeBase);
            }

            public EsitoCaricamentoFile CaricaNuovo(Stream sorgente, string nomeBase, Action<long> byteInviati)
            {
                Chiamate.Add("CaricaNuovo " + nomeBase);
                if (nomeBase == CreatoDaAltriAlCaricamento) return EsitoCaricamentoFile.GiaPresente;
                if (Remoti.ContainsKey(nomeBase)) throw new InvalidOperationException("Il servizio ha tentato di sovrascrivere un file esistente.");

                using var copia = new MemoryStream();
                sorgente.CopyTo(copia);

                if (nomeBase == ErroreAMetaCaricamento)
                {
                    Remoti[nomeBase] = copia.ToArray()[..1]; // file incompleto lasciato dal "server"
                    throw new IOException("Connessione interrotta durante il trasferimento.");
                }

                Remoti[nomeBase] = copia.ToArray();
                byteInviati(copia.Length);
                return EsitoCaricamentoFile.Caricato;
            }

            public void Disconnetti()
            {
                Chiamate.Add("Disconnetti");
                Chiuso = true;
            }

            public void Dispose() => Chiamate.Add("Dispose");
        }
    }
}
