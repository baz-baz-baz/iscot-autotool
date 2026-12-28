using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using FluentFTP.Exceptions;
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
            Assert.Equal("Il server non risponde. Controlla rete, indirizzo, protocollo e porta.", (await Invia(Crea("a.zip"))).Connessione);
            Assert.Contains("CONNESSIONE NON RIUSCITA: rifiutata", Log);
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

            _server.ErroreConnessione = new IOException("rifiutata");
            Assert.Equal((0, "Il server non risponde. Controlla rete, indirizzo, protocollo e porta."), await Invio().ProvaAsync(Connessione, _ => true));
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
            Assert.Equal("L'identità del server non è stata approvata.", esito.Connessione);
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
            Assert.Equal("Il server non accetta questo utente o questa password. Controllali in «Connessione al server».", sbagliata.Connessione);
            Assert.Contains("CONNESSIONE NON RIUSCITA: Code: 530 Message: Login incorrect", Log);
            Assert.Equal(4, server.File.Count);
        }

        /// <summary>FTPS e SFTP con le librerie vere: aggiungono ciò che manca, saltano ciò che c'è, e alla fine salutano.</summary>
        [Theory]
        [InlineData(ProtocolloRete.Ftps)]
        [InlineData(ProtocolloRete.Sftp)]
        public async Task Protetti_AggiungonoESaltano(ProtocolloRete protocollo)
        {
            using var ftp = new ServerFtpDiProva();
            using var sftp = new ServerSftpDiProva();
            string[] file = Crea("a.zip", "b.zip");
            byte[] grande = new byte[3_000_000];
            new Random(1).NextBytes(grande);
            File.WriteAllBytes(file[0], grande);
            ftp.File[$"{ServerFtpDiProva.Arrivo}/b.zip"] = sftp.File["b.zip"] = Encoding.UTF8.GetBytes("CONTENUTO DI b.zip");
            var percentuali = new List<int>();

            var esito = await new InvioInRete(_sito.FullName).InviaAsync(Verso(protocollo, ftp, sftp), file, _ => true, new Diretto(a => percentuali.Add(a.Percento)), CancellationToken.None);

            Assert.Equal((null, "a.zip", "b.zip"), (esito.Connessione, Assert.Single(esito.Inviati), Assert.Single(esito.GiaPresenti)));
            Assert.Equal(grande, protocollo == ProtocolloRete.Sftp ? sftp.File["a.zip"] : ftp.File[$"{ServerFtpDiProva.Arrivo}/a.zip"]);
            Assert.Equal([0, 0, 100], percentuali.Where(p => p is 0 or 100).Order());
            Assert.True(percentuali.Count > 5);
            Assert.DoesNotContain("CHIUSURA", Log);
        }

        /// <summary>Le librerie parlano inglese e a volte rimandano a un'eccezione interna: al tecnico si dice che cosa fare, il resto sta nel registro.</summary>
        [Fact]
        public async Task Problemi_DettiInItaliano_IlDettaglioNelRegistro()
        {
            const string nonRisponde = "Il server non risponde. Controlla rete, indirizzo, protocollo e porta.", password = "Il server non accetta questo utente o questa password. Controllali in «Connessione al server».";
            using var ftp = new ServerFtpDiProva();
            using var sftp = new ServerSftpDiProva();
            var invio = new InvioInRete(_sito.FullName);
            string file = Crea("a.zip")[0];
            async Task<string?> Collega(ConfigurazioneRete connessione, bool approva = true) => (await invio.InviaAsync(connessione, [file], _ => approva, null, CancellationToken.None)).Connessione;
            var (versoFtp, versoFtps, versoSftp) = (Verso(ProtocolloRete.Ftp, ftp, sftp), Verso(ProtocolloRete.Ftps, ftp, sftp), Verso(ProtocolloRete.Sftp, ftp, sftp));

            Assert.Equal(password, await Collega(versoFtps with { Password = "altra" }));
            Assert.Equal(password, await Collega(versoSftp with { Password = "altra" }));
            Assert.Equal((0, password), await invio.ProvaAsync(versoSftp with { Password = "altra" }, _ => true));
            foreach (var spento in new[] { versoFtp, versoSftp }) Assert.Equal(nonRisponde, await Collega(spento with { Porta = "1" }));
            foreach (var mai in new[] { versoFtps, versoSftp }) Assert.Equal("L'identità del server non è stata approvata.", await Collega(mai, approva: false));
            // Certi server rifiutano la password con 430: non passa aspettando. 421 invece vuol dire che è pieno.
            Assert.Equal(password, ErroreDiRete.Spiega(new FtpAuthenticationException("430", "Invalid username or password"), collegato: false));
            Assert.Equal("Il server in questo momento non può. Riprova fra qualche minuto.", ErroreDiRete.Spiega(new FtpAuthenticationException("421", "Too many users"), collegato: false));
            // Caduta la linea, la libreria a volte dice solo che la richiesta non è riuscita.
            foreach (var generico in new Exception[] { new FtpException("Error while uploading the file"), new Renci.SshNet.Common.SftpException(Renci.SshNet.Sftp.StatusCode.Failure, "Failure") })
            {
                Assert.StartsWith("Il server ha rifiutato la richiesta.", ErroreDiRete.Spiega(generico, collegato: true));
                Assert.Equal("Il collegamento con il server è caduto. Controlla la rete e riprova.", ErroreDiRete.Spiega(generico, collegato: true, caduto: true));
            }
            ftp.SenzaTls = true;
            Assert.Equal("Con questo server la connessione protetta FTPS non riesce. Controlla protocollo e porta.", await Collega(versoFtps));

            async Task<string> Motivo(ConfigurazioneRete connessione) => Assert.Single((await invio.InviaAsync(connessione, [file], _ => true, null, CancellationToken.None)).NonInviati).Motivo;
            using (new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) Assert.Equal("«a.zip» è in uso in un altro programma. Chiudilo e riprova.", await Motivo(versoFtp));
            File.Delete(file);
            Assert.Equal("«a.zip» è sparito nel frattempo.", await Motivo(versoSftp));
            Assert.Empty(ftp.File);
            Assert.Empty(sftp.File);

            // La linea cade a metà di un file: nel registro la causa vera, non «See InnerException for more info».
            File.WriteAllBytes(file, new byte[30_000_000]);
            File.Delete(Path.Combine(_sito.FullName, "logs", InvioInRete.NomeLog));
            ftp.MutoA = "dati";
            sftp.MutoA = "scrivi";
            foreach (var (verso, muto, server) in new (ConfigurazioneRete, ManualResetEventSlim, IDisposable)[] { (versoFtp, ftp.Muto, ftp), (versoSftp, sftp.Muto, sftp) })
            {
                var motivo = Motivo(verso);
                Assert.True(await Task.Run(() => muto.Wait(TimeSpan.FromSeconds(10))));
                server.Dispose();
                Assert.Equal("Il collegamento con il server è caduto. Controlla la rete e riprova.", await motivo.WaitAsync(TimeSpan.FromSeconds(30)));
            }
            // Se la linea cade fra un blocco e l'altro la libreria FTP non lancia: dice soltanto che il file non è passato.
            Assert.Matches("See InnerException for more info\\. <- |Il server non ha accettato il file\\.", Log);
        }

        /// <summary>Un server che non accetta il file, e poi risponde così a chi chiede se è rimasto.</summary>
        private sealed class NonAccetta(Exception nega, Exception poi) : IClientSoloAggiunta
        {
            private bool _provato;
            public void Connetti() { }
            public IReadOnlyList<string> Elenca() => [];
            public bool Esiste(string nome) => _provato ? throw poi : false;
            public long? Dimensione(string nome) => null;
            public bool Aggiungi(Stream contenuto, string nome, Action<long> inviati)
            {
                _provato = true;
                throw nega;
            }
            public void Dispose() { }
        }

        public static TheoryData<Exception, Exception, string> Rifiuti() => new()
        {
            { new FtpException("no"), new IOException("linea"), "Il collegamento con il server è caduto." },
            { new Renci.SshNet.Common.SftpException(Renci.SshNet.Sftp.StatusCode.Failure, "no"), new Renci.SshNet.Common.SshConnectionException("linea"), "Il collegamento con il server è caduto." },
            { new Renci.SshNet.Common.SftpPermissionDeniedException("no"), new Renci.SshNet.Common.SftpPermissionDeniedException("no"), "Il server ha rifiutato la richiesta." },
            { new FtpCommandException("550", "no"), new FtpException("no", new FtpCommandException("550", "no")), "Il server ha rifiutato la richiesta." },
        };

        /// <summary>Se dopo il rifiuto il server risponde ancora, anche solo per dire di no, il collegamento non è caduto: manca un permesso.</summary>
        [Theory]
        [MemberData(nameof(Rifiuti), DisableDiscoveryEnumeration = true)]
        public async Task ServerCheRifiuta_NonEUnCollegamentoCaduto(Exception nega, Exception poi, string motivo)
        {
            var esito = await new InvioInRete(_sito.FullName, (_, _, _) => new NonAccetta(nega, poi)).InviaAsync(
                new ConfigurazioneRete { Host = "server.example", Utente = "tecnico", Password = "x" }, [Crea("a.zip")[0]], _ => true, null, CancellationToken.None);
            Assert.StartsWith(motivo, Assert.Single(esito.NonInviati).Motivo);
        }

        /// <summary>
        /// Il server resta collegato ma non risponde più: con «Annulla» si smette di aspettarlo entro pochi secondi, ovunque si sia fermato. Chi preme
        /// è il thread dell'interfaccia: non deve né bloccarsi né ricevere un'eccezione. Il file rimasto a metà non risulta mai inviato.
        /// </summary>
        [Theory]
        [InlineData(ProtocolloRete.Ftp, "saluto")]
        [InlineData(ProtocolloRete.Ftp, "PASS")]
        [InlineData(ProtocolloRete.Ftp, "SIZE")]
        [InlineData(ProtocolloRete.Ftp, "STOR")]
        [InlineData(ProtocolloRete.Ftp, "dati")]
        [InlineData(ProtocolloRete.Ftps, "tls")]
        [InlineData(ProtocolloRete.Ftps, "PASS")]
        [InlineData(ProtocolloRete.Ftps, "dati")]
        [InlineData(ProtocolloRete.Sftp, "chiavi")]
        [InlineData(ProtocolloRete.Sftp, "ingresso")]
        [InlineData(ProtocolloRete.Sftp, "guarda")]
        [InlineData(ProtocolloRete.Sftp, "apri")]
        [InlineData(ProtocolloRete.Sftp, "scrivi")]
        [InlineData(ProtocolloRete.Sftp, "legge")]
        public async Task ServerMuto_AnnullaNonAspetta(ProtocolloRete protocollo, string dove)
        {
            using var ftp = new ServerFtpDiProva { MutoA = dove };
            using var sftp = new ServerSftpDiProva { MutoA = dove };
            string[] file = Crea("a.zip", "b.zip");
            File.WriteAllBytes(file[0], new byte[30_000_000]);
            using var annullamento = new CancellationTokenSource();
            var invio = new InvioInRete(_sito.FullName).InviaAsync(Verso(protocollo, ftp, sftp), file, _ => true, null, annullamento.Token);
            Assert.True(await Task.Run(() => (protocollo == ProtocolloRete.Sftp ? sftp.Muto : ftp.Muto).Wait(TimeSpan.FromSeconds(10))));
            await Task.Delay(300); // il tempo di riempire ciò che c'è fra i due
            Assert.False(invio.IsCompleted);

            var orologio = Stopwatch.StartNew();
            annullamento.Cancel();
            Assert.InRange(orologio.ElapsedMilliseconds, 0, 500);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => invio.WaitAsync(TimeSpan.FromSeconds(8)));

            Assert.Contains("INTERROTTO", Log);
            Assert.DoesNotContain("INVIATO", Log);
            Assert.DoesNotContain("CONNESSIONE NON RIUSCITA", Log);
        }

        /// <summary>
        /// «Testa connessione» non si può annullare: se il server tace mentre si prepara la cifratura deve finire da sola, e così un invio che nessuno
        /// annulla. Chi legge la domanda sul certificato, invece, ha tutto il tempo che vuole.
        /// </summary>
        [Theory]
        [InlineData("tls", false)]
        [InlineData("tls dati", true)]
        public async Task ServerMuto_NellaCifratura_FinisceDaSolo(string dove, bool collegato)
        {
            using var ftp = new ServerFtpDiProva { MutoA = dove };
            using var sftp = new ServerSftpDiProva();
            var invio = new InvioInRete(_sito.FullName, (c, approva, annullamento) => new ClientFtp(c, approva, annullamento) { Silenzio = TimeSpan.FromSeconds(1) });
            var verso = Verso(ProtocolloRete.Ftps, ftp, sftp);
            string atteso = collegato ? "Il collegamento con il server è caduto. Controlla la rete e riprova." : "Il server non risponde. Controlla rete, indirizzo, protocollo e porta.";
            bool Approva(IdentitaServer _)
            {
                Thread.Sleep(2000);
                return true;
            }

            Assert.Equal((0, atteso), await invio.ProvaAsync(verso, Approva).WaitAsync(TimeSpan.FromSeconds(20)));
            var esito = await invio.InviaAsync(verso, Crea("a.zip"), Approva, null, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(20));
            Assert.StartsWith(atteso, collegato ? Assert.Single(esito.NonInviati).Motivo : esito.Connessione);
        }

        /// <summary>«Annulla» mentre il file sta passando: la libreria SFTP avvisa dei progressi da altri thread, dove un'eccezione chiuderebbe il programma.</summary>
        [Theory]
        [InlineData(ProtocolloRete.Ftp)]
        [InlineData(ProtocolloRete.Ftps)]
        [InlineData(ProtocolloRete.Sftp)]
        public async Task Annulla_AMetaDiUnFile(ProtocolloRete protocollo)
        {
            using var ftp = new ServerFtpDiProva();
            using var sftp = new ServerSftpDiProva();
            string[] file = Crea("a.zip", "b.zip");
            File.WriteAllBytes(file[0], new byte[30_000_000]);
            using var annullamento = new CancellationTokenSource();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new InvioInRete(_sito.FullName).InviaAsync(Verso(protocollo, ftp, sftp), file, _ => true,
                new Diretto(a => { if (a.Percento == 5) annullamento.Cancel(); }), annullamento.Token).WaitAsync(TimeSpan.FromSeconds(8)));

            Assert.Contains("INTERROTTO durante l'invio di a.zip", Log);
            Assert.DoesNotContain("INVIATO", Log);
        }

        /// <summary>Una libreria che non si lascia interrompere: non la si aspetta, ciò che fa dopo non conta, e si può inviare di nuovo.</summary>
        [Fact]
        public async Task ClientCheNonSiFerma_LoSiLascia()
        {
            using var annullamento = new CancellationTokenSource();
            using var sbloccato = new ManualResetEventSlim();
            _server.DuranteLaRicezione = _ => { annullamento.Cancel(); sbloccato.Wait(); };
            var invio = Invio();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => invio.InviaAsync(Connessione, Crea("a.zip", "b.zip"), _ => true, null, annullamento.Token).WaitAsync(TimeSpan.FromSeconds(8)));
            Assert.Equal(1, _server.Aperte);

            _server.DuranteLaRicezione = null;
            Assert.True((await invio.InviaAsync(Connessione, Crea("c.zip"), _ => true, null, CancellationToken.None)).Completo);
            sbloccato.Set();
            Assert.True(await Attesa.FinoA(() => _server.Aperte == 0));
            Assert.True(await Attesa.FinoA(() => Log.Contains("INTERROTTO durante l'invio di a.zip")));
            Assert.DoesNotContain("INVIATO: a.zip", Log);
            Assert.DoesNotContain("esiste b.zip", _server.Richieste);
        }

        private static ConfigurazioneRete Verso(ProtocolloRete protocollo, ServerFtpDiProva ftp, ServerSftpDiProva sftp) =>
            Connessione with { Protocollo = protocollo, Host = "localhost", Porta = protocollo == ProtocolloRete.Sftp ? sftp.Porta : ftp.Porta };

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
            foreach (string file in new[] { "ConfigurazioneRete.cs", "ClientSftp.cs", "ClientFtp.cs", "InvioInRete.cs", "LogDumpInRete.cs", "ClientSoloAggiunta.cs", "ErroreDiRete.cs" })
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
