using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using PersonalAutomationTool.Sites.ImcFiorenza.Rete;
using Xunit;

namespace PersonalAutomationTool.Tests.Siti.ImcFiorenza.Rete
{
    /// <summary>
    /// «LOG e DUMP in rete»: sul server si può solo aggiungere. Lo provano i test con un server in memoria, quelli con un server FTP vero su
    /// questo PC, di cui si leggono i comandi, e uno che guarda il codice.
    /// </summary>
    public sealed class InvioInReteTests : IDisposable
    {
        private static readonly ConfigurazioneRete Connessione = new() { Host = "server.example", Utente = "tecnico", Password = "giusta" };
        private readonly DirectoryInfo _sito = Directory.CreateTempSubdirectory("PatTests_rete_");
        private readonly ServerInMemoria _server = new();
        private string Archivi => Directory.CreateDirectory(Path.Combine(_sito.FullName, "archivi")).FullName;
        private string Log => File.ReadAllText(Path.Combine(_sito.FullName, "logs", InvioInRete.NomeLog));

        public void Dispose()
        {
            try { _sito.Delete(recursive: true); } catch (IOException) { }
        }

        private InvioInRete Invio() => new(_sito.FullName, _server.Crea);

        private string[] Crea(params string[] nomi) => [.. nomi.Select(n =>
        {
            string file = Path.Combine(Archivi, n);
            File.WriteAllText(file, $"contenuto di {n}");
            return file;
        })];

        private Task<EsitoInvio> Invia(IReadOnlyList<string> file, CancellationToken annullamento = default) => Invio().InviaAsync(Connessione, file, _ => true, null, annullamento);

        /// <summary>Il registro non si scrive: l'invio riesce lo stesso, ma lo si viene a sapere.</summary>
        [Fact]
        public async Task RegistroNonScrivibile_LInvioProsegue_ELoSiDice()
        {
            Directory.CreateDirectory(Path.Combine(_sito.FullName, "logs", InvioInRete.NomeLog)); // una cartella al suo posto
            var anomalie = new List<string>();
            var invio = new InvioInRete(_sito.FullName, _server.Crea) { Anomalia = (contesto, _) => anomalie.Add(contesto) };

            var esito = await invio.InviaAsync(Connessione, Crea("a.zip"), _ => true, null, default);

            Assert.True(esito.Completo);
            Assert.All(anomalie, a => Assert.Contains($"{InvioInRete.NomeLog} non scritto", a));
            Assert.NotEmpty(anomalie);
        }

        // ------------------------------------------------------------------ quali file

        [Fact]
        public void Archivi_SoloZip_DelPrimoLivello()
        {
            Crea("b.zip", "A.ZIP", "c.zipx", "d.txt", "zip");
            Directory.CreateDirectory(Path.Combine(Archivi, "cartella.zip"));
            Directory.CreateDirectory(Path.Combine(Archivi, "sotto"));
            File.WriteAllText(Path.Combine(Archivi, "sotto", "e.zip"), "");

            Assert.Equal(["A.ZIP", "b.zip"], InvioInRete.Archivi(Archivi).Select(Path.GetFileName));
        }

        [Theory]
        [InlineData("SR1250031 LOG ETR421CAB1_018FNM ELO 00.00.0009 211226 Verdi.zip", true)]
        [InlineData("a.ZIP", true)]
        [InlineData(".zip", false)]
        [InlineData("a.txt", false)]
        [InlineData("../a.zip", false)]
        [InlineData("..\\a.zip", false)]
        [InlineData("/a.zip", false)]
        [InlineData("sotto/a.zip", false)]
        [InlineData("C:a.zip", false)]
        [InlineData("a..zip", false)]
        [InlineData("a\r\nDELE b.zip", false)]
        [InlineData(" a.zip", false)]
        [InlineData(null, false)]
        public void Nome_SoloQuelloDiUnFileZip(string? nome, bool valido)
        {
            Assert.Equal(valido, NomeRemoto.Valido(nome));
            if (!valido && nome is not null) Assert.Throws<ArgumentException>(() => NomeRemoto.Verifica(nome));
        }

        [Fact]
        public async Task SenzaArchiviValidi_NessunaConnessione()
        {
            Assert.False((await Invia([])).Completo);
            var esito = await Invia(Crea("a.txt"));
            Assert.Equal("a.txt", Assert.Single(esito.NonInviati).Nome);
            Assert.Empty(_server.Richieste);
        }

        // ------------------------------------------------------------------ come

        [Fact]
        public async Task GiaPresente_Saltato_SenzaToccarlo()
        {
            _server.File["b.zip"] = "CONTENUTO DI b.zip"; // grande uguale, ma riconoscibile
            var avanzamenti = new List<string>();

            var esito = await Invio().InviaAsync(Connessione, Crea("a.zip", "b.zip", "c.zip"), _ => true, new Diretto(a => avanzamenti.Add($"{a.Numero}/{a.Totale} {a.Nome} {a.Percento}")), CancellationToken.None);

            Assert.True(esito.Completo);
            Assert.Equal((new[] { "a.zip", "c.zip" }, new[] { "b.zip" }), (esito.Inviati.ToArray(), esito.GiaPresenti.ToArray()), new Coppie());
            Assert.Equal(("contenuto di a.zip", "CONTENUTO DI b.zip"), (_server.File["a.zip"], _server.File["b.zip"]));
            Assert.Equal(["connetti", "esiste a.zip", "aggiungi a.zip", "dimensione a.zip", "esiste b.zip", "dimensione b.zip", "esiste c.zip", "aggiungi c.zip", "dimensione c.zip", "chiudi"], _server.Richieste);
            Assert.Equal(["1/3 a.zip 0", "1/3 a.zip 100", "2/3 b.zip 0", "3/3 c.zip 0", "3/3 c.zip 100"], avanzamenti);
            Assert.Contains("GIÀ PRESENTE, SALTATO: b.zip", Log);
            Assert.Contains("FINE: inviati 2, già presenti 1, non inviati 0", Log);
        }

        /// <summary>Qualcun altro aggiunge lo stesso nome fra il controllo e l'invio.</summary>
        [Fact]
        public async Task ComparsoNelFrattempo_RestaCome()
        {
            _server.PrimaDiRicevere = nome => _server.File[nome] = "CONTENUTO DI a.zip";
            var esito = await Invia(Crea("a.zip"));
            Assert.Equal(["a.zip"], esito.GiaPresenti);
            Assert.Equal("CONTENUTO DI a.zip", _server.File["a.zip"]);

            _server.PrimaDiRicevere = nome => _server.File[nome] = "di un altro";
            esito = await Invia(Crea("b.zip"));
            Assert.False(esito.Completo);
            Assert.True(Assert.Single(esito.NonInviati).DaControllare);
            Assert.Equal("di un altro", _server.File["b.zip"]);
        }

        /// <summary>Un invio interrotto lascia mezzo file: al secondo tentativo il nome c'è, ma l'archivio non è in rete.</summary>
        [Fact]
        public async Task RimastoAMeta_MaiDatoPerInviato()
        {
            _server.File["a.zip"] = "contenu";
            var esito = await Invia(Crea("a.zip", "b.zip"));

            Assert.False(esito.Completo);
            Assert.Equal(["b.zip"], esito.Inviati);
            Assert.Empty(esito.GiaPresenti);
            var problema = Assert.Single(esito.NonInviati);
            Assert.True(problema.DaControllare);
            Assert.Contains("7 byte invece di 18 byte", problema.Motivo);
            Assert.Equal("contenu", _server.File["a.zip"]); // non si tocca
            Assert.Contains("DA CONTROLLARE SUL SERVER: a.zip", Log);
        }

        /// <summary>Un server che non dice le dimensioni: ci si fida solo di ciò che si è appena inviato.</summary>
        [Fact]
        public async Task DimensioneSconosciuta_ValeSoloPerIlFileAppenaInviato()
        {
            _server.DiceLeDimensioni = false;
            Assert.True((await Invia(Crea("a.zip"))).Completo);
            var ancora = await Invia(Crea("a.zip"));
            Assert.False(ancora.Completo);
            Assert.Contains("non dice quanto è grande", Assert.Single(ancora.NonInviati).Motivo);
        }

        [Fact]
        public async Task UnFileCheNonPassa_NonFermaGliAltri_EIlMezzoFileSiSegnala()
        {
            _server.DuranteLaRicezione = nome =>
            {
                if (nome != "a.zip") return;
                _server.File[nome] = "a metà";
                throw new IOException("disco pieno su server.example per tecnico con giusta");
            };

            var esito = await Invia(Crea("a.zip", "b.zip"));

            Assert.Equal(["b.zip"], esito.Inviati);
            Assert.Contains("forse incompleto", Assert.Single(esito.NonInviati).Motivo);
            Assert.Equal("a metà", _server.File["a.zip"]); // non si elimina
            Assert.Equal(0, _server.Aperte);
            // Nel registro né host, né utente, né password.
            Assert.Contains("disco pieno su [server] per [utente] con [password]", Log);
            Assert.DoesNotMatch("server\\.example|tecnico|giusta", Log);
        }

        [Fact]
        public async Task ConnessioneNonRiuscita_EAnnullamento_ChiudonoSempre()
        {
            _server.ErroreConnessione = new IOException("rifiutata");
            Assert.Equal("rifiutata", (await Invia(Crea("a.zip"))).Connessione);
            Assert.Equal(0, _server.Aperte);

            _server.ErroreConnessione = null;
            using var annullamento = new CancellationTokenSource();
            _server.DuranteLaRicezione = _ => annullamento.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Invia(Crea("a.zip", "b.zip"), annullamento.Token));
            Assert.Equal(0, _server.Aperte);
            Assert.DoesNotContain("esiste b.zip", _server.Richieste);
            Assert.Contains("INTERROTTO durante l'invio di a.zip", Log);
        }

        /// <summary>«Testa connessione» guarda e basta.</summary>
        [Fact]
        public async Task Prova_NonScriveNulla()
        {
            _server.File["a.zip"] = "x";
            Assert.Equal((1, null), await Invio().ProvaAsync(Connessione, _ => true));
            Assert.Equal(["connetti", "elenca", "chiudi"], _server.Richieste);

            _server.ErroreConnessione = new IOException("password sbagliata");
            Assert.Equal((0, "password sbagliata"), await Invio().ProvaAsync(Connessione, _ => true));
            Assert.Equal(0, _server.Aperte);
        }

        /// <summary>L'identità del server si approva una volta; se cambia si chiede di nuovo, dicendo che è cambiata.</summary>
        [Fact]
        public async Task Identita_ApprovataUnaVolta_ChiestaDiNuovoSeCambia()
        {
            var archivio = new ArchivioRete(_sito.FullName);
            archivio.Salva(Connessione);
            var domande = new List<IdentitaServer>();
            bool risposta = true;
            var rete = new LogDumpInRete(archivio, Invio(), (_, identita) => { domande.Add(identita); return risposta; });
            _server.Impronta = "prima";

            foreach (string nome in new[] { "a.zip", "b.zip" }) Assert.True((await rete.InviaAsync(rete.Connessione(out _)!, Crea(nome), null, CancellationToken.None)).Completo);
            Assert.False(Assert.Single(domande).Cambiata);

            _server.Impronta = "seconda";
            risposta = false;
            var esito = await rete.InviaAsync(rete.Connessione(out _)!, Crea("c.zip"), null, CancellationToken.None);
            Assert.Equal("identità del server non approvata", esito.Connessione);
            Assert.Equal((true, "prima"), (domande[1].Cambiata, domande[1].Approvata));
            Assert.Equal("prima", rete.Connessione(out _)!.Impronta);
            Assert.False(_server.File.ContainsKey("c.zip"));
        }

        // ------------------------------------------------------------------ la libreria vera

        /// <summary>I comandi che partono davvero: entrare, guardare, aggiungere, salutare. Nient'altro, e sempre nella cartella iniziale.</summary>
        [Fact]
        public async Task FtpVero_SoloComandiInnocui_NellaCartellaIniziale()
        {
            using var server = new ServerFtpDiProva();
            byte[] presente = Encoding.UTF8.GetBytes("CONTENUTO DI b c.zip"), aMeta = [1];
            server.File[$"{ServerFtpDiProva.Arrivo}/b c.zip"] = presente;
            server.File[$"{ServerFtpDiProva.Arrivo}/m.zip"] = aMeta;
            server.File["/altrui/a.zip"] = [2];
            var connessione = Connessione with { Protocollo = ProtocolloRete.Ftp, Host = "localhost", Porta = server.Porta };
            var invio = new InvioInRete(_sito.FullName);

            var (elementi, problema) = await invio.ProvaAsync(connessione, _ => false);
            Assert.Null(problema);
            Assert.Equal(2, elementi);
            Assert.DoesNotContain(server.Comandi, c => c.StartsWith("STOR", StringComparison.OrdinalIgnoreCase));

            var esito = await invio.InviaAsync(connessione, Crea("a.zip", "b c.zip"), _ => false, null, CancellationToken.None);

            Assert.Equal(("a.zip", "b c.zip", 0), (Assert.Single(esito.Inviati), Assert.Single(esito.GiaPresenti), esito.NonInviati.Count));
            Assert.Equal("contenuto di a.zip", Encoding.UTF8.GetString(server.File[$"{ServerFtpDiProva.Arrivo}/a.zip"]));
            Assert.Equal(presente, server.File[$"{ServerFtpDiProva.Arrivo}/b c.zip"]);
            Assert.Equal([2], server.File["/altrui/a.zip"]);
            Assert.Equal(4, server.File.Count);

            // Rimasto a metà da un invio di prima: non si tocca e non passa per inviato.
            var incompleto = await invio.InviaAsync(connessione, Crea("m.zip"), _ => false, null, CancellationToken.None);
            Assert.False(incompleto.Completo);
            Assert.Contains("1 byte invece di 18 byte", Assert.Single(incompleto.NonInviati).Motivo);
            Assert.Equal(aMeta, server.File[$"{ServerFtpDiProva.Arrivo}/m.zip"]);

            string[] ammessi = ["USER", "PASS", "FEAT", "SYST", "OPTS", "TYPE", "PWD", "SIZE", "EPSV", "NLST", "STOR", "NOOP", "QUIT"];
            Assert.Empty(server.Comandi.Select(c => c.Split(' ')[0].ToUpperInvariant()).Except(ammessi));
            Assert.Single(server.Comandi, c => c.StartsWith("STOR", StringComparison.OrdinalIgnoreCase));
            Assert.Equal(3, server.Salutate);

            var sbagliata = await invio.InviaAsync(connessione with { Password = "altra" }, Crea("d.zip"), _ => false, null, CancellationToken.None);
            Assert.NotNull(sbagliata.Connessione);
            Assert.Equal(4, server.File.Count);
        }

        // ------------------------------------------------------------------ il codice

        private static string Sorgente(string nome, [CallerFilePath] string qui = "") => File.ReadAllText(Path.Combine(
            Path.GetFullPath(Path.Combine(Path.GetDirectoryName(qui)!, "..", "..", "..", "..")), "PersonalAutomationTool.Sites.ImcFiorenza", "Rete", nome));

        /// <summary>Nei due client nessuna chiamata che elimini, rinomini, sposti, sovrascriva, crei cartelle o cambi permessi; e il contratto non ne offre.</summary>
        [Theory]
        [InlineData("ClientSftp.cs", "canOverride: false")]
        [InlineData("ClientFtp.cs", "FtpRemoteExists.Skip")]
        public void Codice_SoloInAggiunta(string file, string modo)
        {
            string codice = Regex.Replace(Sorgente(file), @"//.*", string.Empty); // senza commenti
            var trovato = Regex.Match(codice, @"\.\s*(Delete\w*|Remove\w*|Rename\w*|Move\w*|Create(Directory|Text|SymbolicLink)?\w*|Change\w*|Set\w*(Directory|Permission|Attribute)\w*|Chmod\w*|Overwrite\w*|Append\w*|Resume\w*|OpenWrite\w*|WriteAll\w*|Execute\w*|Run\w*|Synchronize\w*)\b|canOverride: true|createRemoteDir: true");
            Assert.False(trovato.Success, trovato.Value);
            Assert.Contains(modo, codice);
            Assert.Equal(["Aggiungi", "Connetti", "Dimensione", "Elenca", "Esiste"], typeof(IClientSoloAggiunta).GetMethods().Select(m => m.Name).Order(StringComparer.Ordinal));
        }

        /// <summary>Nessun dato di connessione nel programma: i campi nascono vuoti.</summary>
        [Fact]
        public void Codice_NessunServerScritto()
        {
            foreach (var proprieta in typeof(ConfigurazioneRete).GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => p.PropertyType == typeof(string)))
                Assert.Equal(string.Empty, proprieta.GetValue(new ConfigurazioneRete()));
            foreach (string file in new[] { "ConfigurazioneRete.cs", "ClientSftp.cs", "ClientFtp.cs", "InvioInRete.cs", "LogDumpInRete.cs", "ClientSoloAggiunta.cs" })
                Assert.DoesNotMatch(@"\b\d{1,3}(\.\d{1,3}){3}\b", Sorgente(file));
        }

        private sealed class Diretto(Action<AvanzamentoInvio> azione) : IProgress<AvanzamentoInvio>
        {
            public void Report(AvanzamentoInvio value) => azione(value);
        }

        private sealed class Coppie : IEqualityComparer<(string[], string[])>
        {
            public bool Equals((string[], string[]) x, (string[], string[]) y) => x.Item1.SequenceEqual(y.Item1) && x.Item2.SequenceEqual(y.Item2);
            public int GetHashCode((string[], string[]) obj) => 0;
        }
    }
}
