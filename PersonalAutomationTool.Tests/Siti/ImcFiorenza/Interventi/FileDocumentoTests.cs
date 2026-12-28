using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using PersonalAutomationTool.Shell.Infrastruttura;
using PersonalAutomationTool.Sites.ImcFiorenza;
using PersonalAutomationTool.Sites.ImcFiorenza.Documenti;
using PersonalAutomationTool.Sites.ImcFiorenza.Interventi;
using PersonalAutomationTool.Sites.ImcFiorenza.Pagine;
using PersonalAutomationTool.Sites.ImcFiorenza.Posta;
using PersonalAutomationTool.Tests.Siti.ImcFiorenza.Documenti;
using PersonalAutomationTool.Tests.Siti.ImcFiorenza.TimbroFirma;
using Xunit;

namespace PersonalAutomationTool.Tests.Siti.ImcFiorenza.Interventi
{
    /// <summary>
    /// Di chi è un documento, quando due interventi dello stesso giorno hanno file con lo stesso nome: nessuna mail deve partire con quelli dell'altro, e una firma
    /// che manca va sempre chiesta.
    /// </summary>
    public sealed class FileDocumentoTests : IDisposable
    {
        private const string Mia = "\nfirma", Sw = "ELO_ERTMS_BL3_02.02.B06 CR2";
        private readonly CantiereDiProva _c = new();

        public FileDocumentoTests() => _c.Destinatari.SalvaQui(new DestinatariMail(["uno@example.com"], []));
        public void Dispose() => _c.Dispose();

        private Task<IReadOnlyList<VoceEsito>> Compila(Intervento i, string? pagina = null) => _c.Catena.DocumentiAsync(i.Id, pagina, _ => { }, CancellationToken.None);
        private Intervento Ora(Intervento i) => _c.Archivio.Trova(i.Id)!;
        private static string Testi(IEnumerable<VoceEsito> esiti) => string.Join("\n  ", esiti.Select(e => $"{e.Tono}: {e.Testo}"));

        private Intervento Crea(string descrizione, params (string Ticket, string Treno, string Cabina)[] lavori)
        {
            var i = InterventoDiProva.Crea("1");
            return _c.Archivio.Aggiungi(i with { Descrizione = descrizione, Lavori = [.. lavori.Select(l => new LavoroCabina(l.Ticket, l.Treno, l.Cabina, Sw, "100001234567"))] });
        }

        private Intervento Primo() => Crea("LAVORO DEL PRIMO", ("1250031", "17", "1"));
        private Intervento Secondo() => Crea("LAVORO DEL SECONDO", ("1250099", "17", "1"));

        private DocumentoPrevisto Documento(Intervento i, string inizio) => DocumentiIntervento.Previsti(Ora(i), _c.Profilo).First(d => d.Nome.StartsWith(inizio, StringComparison.Ordinal));
        private string P(Intervento i, string inizio, int file = 0) => Path.Combine(_c.Work.Percorso, Documento(i, inizio).File[file]);
        private static void Firma(string file) => File.AppendAllText(file, Mia);
        private static string Allegato(BozzaMail m, string inizio) => m.Allegati.Single(a => Path.GetFileName(a).StartsWith(inizio, StringComparison.Ordinal));
        private StatoIntervento Stato(Intervento i) => StatoIntervento.Leggi(Ora(i), _c.Profilo, _c.Work.Percorso, _c.Archivio.ConTolti);
        private StatoDocumento Stato(Intervento i, string inizio) => Stato(i).Documenti.First(d => d.Documento.Nome.StartsWith(inizio, StringComparison.Ordinal)).Stato;

        /// <summary>«Correggi…» nella pagina del documento, accettando di sostituire ciò che c'è.</summary>
        private void Correggi(Intervento i, string inizio, string contenuto, params (string Campo, string Valore)[] correzioni) => _c.Catena.Correggi(i.Id, Documento(i, inizio),
            new DocumentoGenerato(System.Text.Encoding.UTF8.GetBytes(contenuto), null), correzioni.ToDictionary(c => c.Campo, c => c.Valore), _c.Catena.Intoccabili(i.Id, Documento(i, inizio)));

        private string SpostaVia(params string[] file)
        {
            string parte = Directory.CreateDirectory(Path.Combine(_c.Work.Percorso, "già inviati " + Guid.NewGuid().ToString("N"))).FullName;
            foreach (string f in file) File.Move(f, Path.Combine(parte, Path.GetFileName(f)));
            return parte;
        }

        /// <summary>Ferma, dice quali file spostare e di chi sono; dopo averli spostati si va avanti.</summary>
        private async Task FermaFinchéNonSiSpostano(Intervento secondo, string chi)
        {
            var (esiti, _) = await _c.PreparaMail(secondo);
            Assert.Empty(_c.Posta.Aperte);
            Assert.All(esiti.Where(e => e.Tono == TonoEsito.Errore), e => Assert.Contains($"è già il documento di un altro intervento, {chi}. Non è stato toccato: spostalo in un'altra cartella", e.Testo));
            Assert.Contains(esiti, e => e.Tono == TonoEsito.Errore);

            SpostaVia([.. new[] { P(secondo, "Report"), P(secondo, "DDC") }.Where(File.Exists)]);
            foreach (string f in (await _c.PreparaMail(secondo)).DaFirmare) Firma(f);
            await _c.PreparaMail(secondo);
            Assert.Contains("LAVORO DEL SECONDO", File.ReadAllText(Allegato(Assert.Single(_c.Posta.Aperte), "Report")));
        }

        // ---------------------------------------------------------------- il documento di un altro intervento

        /// <summary>Finito il primo (o creato con il ticket sbagliato) lo si toglie dall'elenco: i file restano, e restano i suoi. Anche riaprendo il programma.</summary>
        [Theory]
        [InlineData(true, false)]
        [InlineData(false, false)]
        [InlineData(true, true)]
        public async Task PrimoToltoDallElenco_ISuoiFileNonDiventanoDelSecondo(bool firmata, bool riaperto)
        {
            var primo = Primo();
            await Compila(primo);
            if (firmata) Firma(P(primo, "DDC"));
            _c.Archivio.Togli(primo.Id);
            if (riaperto)
            {
                await _c.Archivio.FermaAsync();
                var tolto = Assert.Single(new ArchivioInterventi(_c.Sito, new EventBus(), (_, _) => { }).ConTolti);
                Assert.Equal((primo.Id, true, 2), (tolto.Id, tolto.Tolto, tolto.Generati.Count));
                Assert.Equal((string.Empty, string.Empty, string.Empty), (tolto.Tecnico, tolto.Avaria, tolto.Descrizione)); // solo quali file sono i suoi
            }
            Assert.Empty(_c.Archivio.Tutti);

            await FermaFinchéNonSiSpostano(Secondo(), "ETR522-017 Cab1 (SR1250031), tolto dall'elenco");
            Assert.All(Assert.Single(_c.Archivio.ConTolti, i => i.Tolto).Generati.Values, g => Assert.True(g.Passato)); // i file con quei nomi adesso sono del secondo
        }

        /// <summary>Tolto per sbaglio e rifatto uguale: i suoi documenti sono ancora i suoi, e uno non firmato non passa per firmato.</summary>
        [Fact]
        public async Task ToltoERifattoUguale_IDocumentiSonoISuoi()
        {
            var primo = Primo();
            await Compila(primo);
            _c.Archivio.Togli(primo.Id);
            var ancora = Primo();
            Assert.NotEqual(primo.Id, ancora.Id);
            var (esiti, daFirmare) = await _c.PreparaMail(ancora);
            Assert.DoesNotContain(esiti, e => e.Tono == TonoEsito.Errore);
            Firma(Assert.Single(daFirmare));
            await _c.PreparaMail(ancora);
            Assert.EndsWith(Mia, File.ReadAllText(Allegato(Assert.Single(_c.Posta.Aperte), "DDC")));
        }

        /// <summary>La data del primo era sbagliata: corretta, i file firmati con la data di prima restano nella cartella. Il secondo intervento è di quel giorno.</summary>
        [Fact]
        public async Task PrimoCambiaGiorno_IFirmatiRimastiNonDiventanoDelSecondo()
        {
            var primo = Primo();
            await Compila(primo);
            Firma(P(primo, "DDC")); Firma(P(primo, "Report"));
            _c.Archivio.Modifica(primo.Id, x => x with { Giorno = x.Giorno.AddDays(1) });
            Assert.Equal(2, (await Compila(primo)).Count(e => e.Testo.Contains("ha il nome di prima ed è firmato")));
            Assert.DoesNotContain(await Compila(primo), e => e.Testo.Contains("nome di prima")); // si dice una volta
            await FermaFinchéNonSiSpostano(Secondo(), "ETR522-017 Cab1 (SR1250031)");
        }

        /// <summary>Un file con il nome di prima che non si lascia leggere può essere firmato: non si elimina, e al giro dopo si riguarda.</summary>
        [Fact]
        public async Task NomeDiPrima_CheNonSiLegge_NonSiElimina()
        {
            var i = Primo();
            await Compila(i);
            string prima = P(i, "Report");
            _c.Archivio.Modifica(i.Id, x => x with { Giorno = x.Giorno.AddDays(1) });
            using (new FileStream(prima, FileMode.Open, FileAccess.Read, FileShare.None)) await Compila(i);
            Assert.True(File.Exists(prima));
            await Compila(i);
            Assert.False(File.Exists(prima));
        }

        /// <summary>
        /// Un interventi.json di una versione di prima: tutti e due hanno annotato lo stesso file, che è come l'ha scritto il secondo. Se poi qualcuno l'ha firmato non
        /// si può sapere quale dei due fosse: non parte con nessuno finché non lo si mette a posto.
        /// </summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task ArchivioDiPrima_DueAnnotazioniSulloStessoFile(bool firmato)
        {
            var primo = Primo();
            await Compila(primo);
            var generati = Ora(primo).Generati;
            SpostaVia(P(primo, "Report"), P(primo, "DDC"));
            var secondo = Secondo();
            await Compila(secondo);
            _c.Archivio.Modifica(primo.Id, x => x with { Generati = generati });
            if (firmato) foreach (string d in new[] { "Report", "DDC" }) Firma(P(secondo, d));

            Assert.Equal((StatoDocumento.DiUnAltro, firmato ? StatoDocumento.DiUnAltro : StatoDocumento.Pronto), (Stato(primo, "Report"), Stato(secondo, "Report")));
            await _c.PreparaMail(primo);
            Assert.Empty(_c.Posta.Aperte);
            if (!firmato) return;

            string firma = P(secondo, "DDC"), parte = SpostaVia(P(secondo, "Report"), firma);
            await Compila(secondo);
            File.Copy(Path.Combine(parte, Path.GetFileName(firma)), firma, overwrite: true); // il rimedio che dice il messaggio
            await _c.PreparaMail(secondo);
            Assert.EndsWith(Mia, File.ReadAllText(Allegato(Assert.Single(_c.Posta.Aperte), "DDC")));
        }

        /// <summary>Mentre Excel compila la DDC dell'uno, l'altro intervento salva la sua da «Correggi…».</summary>
        [Fact]
        public async Task UnAltroScriveMentreSiCompila_LaMailNonParteConIlSuo()
        {
            var i = Primo();
            var altro = Secondo();
            _c.Ddc.Intanto = () =>
            {
                _c.Ddc.Intanto = null;
                Correggi(altro, "DDC", "ddc di SR1250099");
            };
            var (esiti, _) = await _c.PreparaMail(i);
            Assert.Empty(_c.Posta.Aperte);
            Assert.Contains(esiti, e => e.Tono == TonoEsito.Errore && e.Testo.StartsWith("DDC Cab1: ", StringComparison.Ordinal) && e.Testo.Contains("(SR1250099). Non è stato toccato"));
            Assert.Equal("ddc di SR1250099", File.ReadAllText(P(altro, "DDC")));
        }

        /// <summary>«La DDC non è firmata, preparare lo stesso?»: finché la domanda è a video un altro intervento può aver preso quei nomi. Si riguarda prima di allegare.</summary>
        [Fact]
        public async Task DopoLaDomandaSullaFirma_SiRiguardaDiChiSono()
        {
            var i = Primo();
            Assert.Single((await _c.PreparaMail(i)).DaFirmare);
            var altro = Secondo();
            foreach (string d in new[] { "Report", "DDC" }) Correggi(altro, d, "dell'altro");
            var esiti = await _c.Catena.MailAsync(i.Id, _ => { }, CancellationToken.None);
            Assert.Empty(_c.Posta.Aperte);
            Assert.Contains("non preparata: manca la dichiarazione di conformità (nella cartella c'è quella di un altro intervento) e il foglio di lavoro (Report) (nella cartella c'è quello di un altro intervento)", Testi(esiti));
        }

        /// <summary>Spostati i file del primo, il secondo mette la sua scansione prima di aver compilato: non si può sapere che è sua. Il messaggio dice come fare, e così funziona.</summary>
        [Fact]
        public async Task ScansioneAlPostoDiQuellaDelPrimo_SiDiceComeFare()
        {
            var primo = Primo();
            await Compila(primo);
            var secondo = Secondo();
            SpostaVia(P(primo, "DDC"), P(primo, "Report"));
            File.WriteAllText(P(secondo, "DDC"), "scansione firmata del secondo");
            var (esiti, _) = await _c.PreparaMail(secondo);
            Assert.Contains("Se invece è già la copia firmata di questo lavoro, spostala, compila, e poi rimettila con lo stesso nome.", Assert.Single(esiti, e => e.Tono == TonoEsito.Errore).Testo);

            string parte = SpostaVia(P(secondo, "DDC"));
            await Compila(secondo);
            File.Copy(Path.Combine(parte, Path.GetFileName(P(secondo, "DDC"))), P(secondo, "DDC"), overwrite: true);
            await _c.PreparaMail(secondo);
            Assert.Equal("scansione firmata del secondo", File.ReadAllText(Allegato(Assert.Single(_c.Posta.Aperte), "DDC")));
        }

        // ---------------------------------------------------------------- lo stesso lavoro rifatto

        private Intervento DueTreni() => Crea("STESSO", ("1250031", "17", "1"), ("1250032", "18", "1"));
        private Intervento DueCabine() => Crea("STESSO", ("1250031", "17", "1"), ("1250032", "17", "2"));
        private Intervento UnaCabina() => Crea("STESSO", ("1250031", "17", "1"));

        /// <summary>Creato per il 17, compilato, poi rifatto con 17 e 18: la DDC del 17 è identica, e nessuno l'ha firmata.</summary>
        [Fact]
        public async Task RifattoConUnSecondoTreno_SiChiedonoTutteEDueLeFirme()
        {
            var primo = UnaCabina();
            await Compila(primo);
            var due = DueTreni();
            Assert.True(Stato(due).Documenti.Single(d => d.Documento.Nome.StartsWith("DDC ETR522-017", StringComparison.Ordinal)).DaFirmare);
            var daFirmare = (await _c.PreparaMail(due)).DaFirmare;
            Assert.Equal(2, daFirmare.Count);
            foreach (string f in daFirmare) Firma(f);
            await _c.PreparaMail(due);
            Assert.Equal(2, _c.Posta.Aperte.Count);
            Assert.All(_c.Posta.Aperte, m => Assert.EndsWith(Mia, File.ReadAllText(Allegato(m, "DDC"))));
        }

        /// <summary>
        /// Rifatto più grande, i documenti sono dell'ultimo: il primo, rimasto nell'elenco, non li riscrive e non li spedisce, nemmeno quello che andava già bene
        /// com'era. Nemmeno tolto l'altro dall'elenco: con le sue mail sono già partiti.
        /// </summary>
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task IlPrimoRimastoInElenco_NonToccaIDocumentiDelRifatto(bool treni)
        {
            Assert.Null(_c.Profilo.SalvaFirma(FirmaDiProva.Immagine()));
            var primo = UnaCabina();
            await Compila(primo);
            var due = treni ? DueTreni() : DueCabine();
            await _c.PreparaMail(due);
            Assert.True(Ora(due).Concluso);
            string[] spediti = [.. _c.Posta.Aperte.SelectMany(m => m.Allegati)];
            string[] comErano = [.. spediti.Select(File.ReadAllText)];

            _c.Archivio.Modifica(primo.Id, x => x with { Descrizione = "cambiata" });
            Assert.False(_c.Catena.DaCompilare(Ora(primo)));
            var (esiti, _) = await _c.PreparaMail(primo);
            Assert.Equal(2, _c.Posta.Aperte.Count);
            Assert.Contains($"altro intervento per lo stesso lavoro, {due.Titolo} (SR1250031 e SR1250032). Non è stato toccato: prepara la mail da lì", Testi(esiti));
            Assert.StartsWith("Questo lavoro è stato rifatto in un altro intervento, ", Stato(primo).ProssimoPasso(Ora(primo)));
            Assert.Equal(comErano, spediti.Select(File.ReadAllText));

            _c.Archivio.Togli(due.Id);
            Assert.False(_c.Catena.DaCompilare(Ora(primo)));
            (esiti, _) = await _c.PreparaMail(primo);
            Assert.Equal(2, _c.Posta.Aperte.Count);
            Assert.Contains("la sua mail è già stata preparata. Se questo intervento non serve più, toglilo dall'elenco; se va rifatto, sposta il file in un'altra cartella e riprova.", Testi(esiti));
            Assert.StartsWith($"Questo lavoro è già partito con {due.Titolo} (SR1250031 e SR1250032), tolto dall'elenco: ", Stato(primo).ProssimoPasso(Ora(primo)));
            Assert.Equal(comErano, spediti.Select(File.ReadAllText));
        }

        /// <summary>Rifatto più grande per sbaglio e tolto prima di spedirlo: i documenti tornano del primo.</summary>
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task RifattoTolto_PrimaDelleMail_TornanoDelPrimo(bool treni)
        {
            var primo = UnaCabina();
            await Compila(primo);
            var due = treni ? DueTreni() : DueCabine();
            await Compila(due);
            Assert.Equal(StatoDocumento.DiUnAltro, Stato(primo, "Report"));
            _c.Archivio.Togli(due.Id);
            Assert.All(Stato(primo).Documenti, d => Assert.NotEqual(StatoDocumento.DiUnAltro, d.Stato));
            foreach (string f in (await _c.PreparaMail(primo)).DaFirmare) Firma(f);
            await _c.PreparaMail(primo);
            Assert.Single(_c.Posta.Aperte);
        }

        /// <summary>DDC di Cab1 firmata, intervento rifatto con Cab2: la DDC di Cab2 non l'ha firmata nessuno. Si chiede, e si apre quella.</summary>
        [Fact]
        public async Task RifattoConCab2_SiChiedeLaFirmaDiCab2()
        {
            var primo = UnaCabina();
            await Compila(primo);
            Firma(P(primo, "DDC"));
            var due = DueCabine();
            Assert.Equal([P(due, "DDC", 1)], (await _c.PreparaMail(due)).DaFirmare);
            Assert.Empty(_c.Posta.Aperte);
        }

        /// <summary>La scansione firmata di Cab2 messa a mano prima di compilare: quella di Cab1, nata adesso, è da firmare.</summary>
        [Fact]
        public async Task ScansioneDiUnaCabina_LAltraEDaFirmare()
        {
            var i = DueCabine();
            Directory.CreateDirectory(_c.Treno(i));
            File.WriteAllText(P(i, "DDC", 1), "scansione firmata");
            Assert.Equal([P(i, "DDC")], (await _c.PreparaMail(i)).DaFirmare);
            var riga = Stato(i).Documenti.Single(d => d.Documento.Nome.StartsWith("DDC", StringComparison.Ordinal));
            Assert.Equal((StatoDocumento.Firmato, true, Path.GetFileName(P(i, "DDC"))), (riga.Stato, riga.DaFirmare, Path.GetFileName(riga.File)));
            Assert.StartsWith("Firma la DDC", Stato(i).ProssimoPasso(Ora(i)));
        }

        /// <summary>DDC di Cab2 aperta altrove: si scrive solo Cab1, e il tecnico la firma. Chiuso l'altro, Cab2 si rifà con gli stessi dati e ne diventa la copia.</summary>
        [Fact]
        public async Task ScrittaSoloCab1_EPoiFirmata_Cab2SiRifa()
        {
            var i = DueCabine();
            await Compila(i);
            _c.Archivio.Modifica(i.Id, x => x with { Correzioni = new Dictionary<string, IReadOnlyDictionary<string, string>> { ["ddc/17"] = new Dictionary<string, string> { ["convoglio"] = "018" } } });
            using (new FileStream(P(i, "DDC", 1), FileMode.Open, FileAccess.Read, FileShare.Read)) await Compila(i, ImcFiorenzaSiteModule.ChiaveDdc);
            Firma(P(i, "DDC"));
            Assert.Equal(StatoDocumento.Superato, Stato(i, "DDC"));
            await _c.PreparaMail(i);
            Assert.Equal(2, _c.Posta.Aperte.Count);
            Assert.All(_c.Posta.Aperte, m => Assert.Equal(File.ReadAllText(P(i, "DDC")), File.ReadAllText(Allegato(m, "DDC"))));
            Assert.Contains("convoglio=018", File.ReadAllText(P(i, "DDC")));
        }

        /// <summary>Cambiato l'intervento dopo aver firmato Cab1, con Cab2 ancora da allineare: decide il tecnico, come prima. Se gli va bene così partono tutte e due firmate.</summary>
        [Fact]
        public async Task FirmataUna_PoiCambiaLIntervento_DecideIlTecnico()
        {
            var i = DueCabine();
            await Compila(i);
            Firma(P(i, "Report"));
            _c.Archivio.Modifica(i.Id, x => x with { Descrizione = "dopo" });
            Assert.Equal(StatoDocumento.FirmatoSuperato, Stato(i, "Report"));
            foreach (string f in (await _c.PreparaMail(i)).DaFirmare) Firma(f);
            await _c.PreparaMail(i);
            Assert.All(_c.Posta.Aperte, m => Assert.EndsWith(Mia, File.ReadAllText(Allegato(m, "Report"))));
        }

        // ---------------------------------------------------------------- un file che non si legge

        /// <summary>Un programma tiene la DDC tutta per sé (nemmeno in lettura): non è una firma. Si dice quale chiudere.</summary>
        [Fact]
        public async Task DdcCheNonSiLegge_NonPassaPerFirmata()
        {
            var i = Primo();
            await Compila(i);
            using (new FileStream(P(i, "DDC"), FileMode.Open, FileAccess.Read, FileShare.None))
            {
                var stato = Stato(i);
                Assert.Equal(StatoDocumento.InUso, stato.Documenti.Single(d => d.Documento.Nome.StartsWith("DDC", StringComparison.Ordinal)).Stato);
                Assert.Equal($"«{Path.GetFileName(P(i, "DDC"))}» è in uso in un altro programma, e non si può controllare: chiudilo.", stato.ProssimoPasso(Ora(i)));
                var (esiti, daFirmare) = await _c.PreparaMail(i);
                Assert.Equal((0, 0), (_c.Posta.Aperte.Count, daFirmare.Count));
                Assert.EndsWith("è in uso in un altro programma, e non si può controllare se è firmato. Chiudilo e riprova.", Assert.Single(esiti, e => e.Tono == TonoEsito.Errore).Testo);
            }
            Assert.Single((await _c.PreparaMail(i)).DaFirmare);
        }

        /// <summary>Un antivirus tiene il file per due decimi di secondo mentre Excel compila: si riprova, e si scrive.</summary>
        [Fact]
        public async Task FilePresoPerUnAttimo_NonPassaPerFirmato()
        {
            var i = Crea("VECCHIA", ("1250031", "17", "1"));
            await Compila(i);
            Firma(P(i, "DDC"));
            _c.Archivio.Modifica(i.Id, x => x with { Descrizione = "NUOVA" });
            string report = P(i, "Report");
            _c.Report.Intanto = () =>
            {
                var presa = new FileStream(report, FileMode.Open, FileAccess.Read, FileShare.None);
                _ = Task.Run(async () => { await Task.Delay(200); presa.Dispose(); });
            };
            await _c.PreparaMail(i);
            Assert.Contains("NUOVA", File.ReadAllText(Allegato(Assert.Single(_c.Posta.Aperte), "Report")));
        }

        // ---------------------------------------------------------------- messaggi che dicono il file giusto

        /// <summary>Due cabine, firmata Cab1; poi un altro lavoro su Cab2 ha preso il nome di Cab2, come dice il programma stesso.</summary>
        private async Task<(Intervento Due, Intervento Altro)> Cab1FirmataCab2DiUnAltro()
        {
            var due = DueCabine();
            await Compila(due);
            Firma(P(due, "DDC"));
            var altro = Crea("ALTRO LAVORO", ("1250099", "17", "2"));
            SpostaVia(P(due, "DDC", 1), P(due, "Report", 1));
            await Compila(altro);
            Firma(P(altro, "DDC"));
            return (due, altro);
        }

        /// <summary>Si dice di spostare il file dell'altro intervento, non la propria DDC firmata; ed è quello che si apre dalla pagina.</summary>
        [Fact]
        public async Task SiDiceDiSpostareIlFileDellAltro()
        {
            var (due, _) = await Cab1FirmataCab2DiUnAltro();
            string sua = Path.GetFileName(P(due, "DDC")), altrui = Path.GetFileName(P(due, "DDC", 1));
            string errore = Assert.Single(await Compila(due, ImcFiorenzaSiteModule.ChiaveDdc), e => e.Tono == TonoEsito.Errore).Testo;
            Assert.Contains($"«{altrui}»", errore);
            Assert.DoesNotContain(sua, errore);
            Assert.Equal(altrui, Path.GetFileName(Stato(due).Documenti.Single(d => d.Documento.Nome.StartsWith("DDC", StringComparison.Ordinal)).File));
        }

        /// <summary>La domanda di «Correggi…»: con un «Sì» si riscrivono tutti e due i file, e si nominano tutti e due.</summary>
        [Fact]
        public async Task Correggi_NominaTuttiIFileCheRiscrive()
        {
            var (due, altro) = await Cab1FirmataCab2DiUnAltro();
            var motivi = _c.Catena.Intoccabili(due.Id, Documento(due, "DDC"));
            Assert.Equal(2, motivi.Count);
            Assert.Equal($"«{Path.GetFileName(P(due, "DDC"))}» è stato modificato dopo averlo generato: di solito è la firma.", motivi[0]);
            Assert.Equal($"«{Path.GetFileName(P(altro, "DDC"))}» è già il documento di un altro intervento, {altro.Titolo} (SR1250099).", motivi[1]);
        }

        /// <summary>Spedito il primo e spostati i suoi file come dice il programma, il secondo compila i suoi: il primo, finito, non chiede niente.</summary>
        [Fact]
        public async Task PrimoConcluso_NonChiedeNiente()
        {
            var primo = Primo();
            await Compila(primo);
            Firma(P(primo, "DDC"));
            await _c.PreparaMail(primo);
            SpostaVia(P(primo, "DDC"), P(primo, "Report"));
            await Compila(Secondo());
            Assert.Equal("Controlla le mail in Outlook e inviale.", Stato(primo).ProssimoPasso(Ora(primo)));
            Assert.False(_c.Catena.DaCompilare(Ora(primo)));
        }

        // ---------------------------------------------------------------- l'ordine di lavoro

        /// <summary>Le stesse cartelle ricreate trascinando l'OdL di un altro avviso: non prende il numero scritto nell'intervento, che non è il suo.</summary>
        [Fact]
        public async Task RicreatoConUnOdlDiUnAltroAvviso_NonSiPrende()
        {
            const string Odl = "OdL N°=100007654321 ETR 522 (521-S1)-017 CAB1.pdf";
            var i = Primo();
            Directory.CreateDirectory(_c.Treno(i));
            File.WriteAllText(Path.Combine(_c.Treno(i), Odl), "odl dell'avviso 100007654321");
            _c.Archivio.Aggiungi(InterventoDiProva.Crea("1") with { Lavori = [new LavoroCabina("1250031", "17", "1", Sw, "100007654321") { OrdineDiLavoro = Odl }] });
            _c.Catena.RinominaOrdini(i.Id);
            await Compila(i);
            Firma(P(i, "DDC"));
            var (esiti, _) = await _c.PreparaMail(i);
            Assert.DoesNotContain(Assert.Single(_c.Posta.Aperte).Allegati, a => Path.GetFileName(a).StartsWith("OdL", StringComparison.Ordinal));
            Assert.Contains("Manca l'OdL di Cab1", Testi(esiti));
            Assert.True(File.Exists(Path.Combine(_c.Treno(i), Odl)));
        }

        // ---------------------------------------------------------------- file che il programma non ha scritto

        private void Scansione(Intervento i, string inizio, string contenuto, int file = 0)
        {
            Directory.CreateDirectory(_c.Treno(i));
            File.WriteAllText(P(i, inizio, file), contenuto);
        }

        private static bool Uguali(string file, string contenuto) => File.ReadAllText(file) == contenuto;

        /// <summary>Firmata su carta e messa nella cartella prima di compilare: si allega, lo si dice finché la mail non è pronta, e da quel momento è di quell'intervento e di nessun altro.</summary>
        [Theory]
        [InlineData("DDC")]
        [InlineData("DDC", "Report")]
        public async Task ScansioneMessaAMano_ESoloDelSuoIntervento(params string[] quali)
        {
            var primo = Primo();
            foreach (string d in quali) Scansione(primo, d, d + " del PRIMO");
            var (esiti, _) = await _c.PreparaMail(primo);
            Assert.Single(_c.Posta.Aperte);
            Assert.Equal(quali.Length, esiti.Count(e => e.Tono == TonoEsito.Avviso && e.Testo.EndsWith("era già nella cartella, e non risulta compilato per nessun intervento: si allega com'è. Controlla che sia firmato e di questo lavoro.")));
            Assert.DoesNotContain(await Compila(primo), e => e.Testo.Contains("era già nella cartella")); // la mail è pronta: lo si è già detto
            Assert.True(Stato(primo).Documenti.Single(d => d.Documento.Nome == "DDC Cab1").AMano);
            Assert.EndsWith("era già nella cartella: può essere la copia firmata.", Assert.Single(_c.Catena.Intoccabili(primo.Id, Documento(primo, "DDC"))));

            var secondo = Secondo();
            (esiti, _) = await _c.PreparaMail(secondo);
            Assert.Equal(2, esiti.Count(e => e.Tono == TonoEsito.Errore && e.Testo.Contains("un altro intervento, ETR522-017 Cab1 (SR1250031)")));
            Assert.Single(_c.Posta.Aperte);
            SpostaVia(P(primo, "Report"));
            await _c.PreparaMail(secondo);
            Assert.Single(_c.Posta.Aperte);
            Assert.True(Uguali(P(primo, "DDC"), "DDC del PRIMO"));
        }

        /// <summary>Messa mentre Excel compila: non si copre, e lo si dice.</summary>
        [Fact]
        public async Task ScansioneMessaMentreSiCompila_NonSiCopre()
        {
            var i = Primo();
            _c.Ddc.Intanto = () => Scansione(i, "DDC", "scansione");
            var esiti = await Compila(i);
            Assert.True(Uguali(P(i, "DDC"), "scansione"));
            Assert.Contains(esiti, e => e.Testo.StartsWith("«DDC ") && e.Testo.Contains("era già nella cartella"));
            Assert.DoesNotContain(esiti, e => e.Testo.StartsWith("DDC Cab1: compilata"));
        }

        /// <summary>
        /// Spostati i file del primo, compilato il secondo, e poi rimessi quelli del primo per rispedirlo: sono ancora del primo, il Report com'era uscito e la DDC firmata.
        /// </summary>
        [Fact]
        public async Task RimessiIFileDelPrimo_SonoAncoraDelPrimo()
        {
            var primo = Primo();
            foreach (string f in (await _c.PreparaMail(primo)).DaFirmare) Firma(f);
            await _c.PreparaMail(primo);
            string parte = SpostaVia(P(primo, "DDC"), P(primo, "Report"));
            var secondo = Secondo();
            await Compila(secondo);
            Assert.Equal(StatoDocumento.DiUnAltro, Stato(primo, "DDC"));
            foreach (string f in Directory.GetFiles(parte)) File.Copy(f, Path.Combine(_c.Treno(primo), Path.GetFileName(f)), overwrite: true);

            await _c.PreparaMail(secondo);
            Assert.Single(_c.Posta.Aperte);
            Assert.Equal((StatoDocumento.Pronto, StatoDocumento.Firmato), (Stato(primo, "Report"), Stato(primo, "DDC")));
            await _c.PreparaMail(primo);
            Assert.Contains("LAVORO DEL PRIMO", File.ReadAllText(Allegato(_c.Posta.Aperte[1], "Report")));
        }

        /// <summary>Un archivio di prima, e a scrivere e firmare per ultimo è stato il più vecchio dei due: il più recente non prende i suoi.</summary>
        [Fact]
        public async Task ArchivioDiPrima_UltimoAScrivereIlPiuVecchio_NonLiPrendeLAltro()
        {
            var primo = Primo();
            var secondo = Secondo();
            await Compila(secondo);
            var delSecondo = Ora(secondo).Generati;
            SpostaVia(P(primo, "Report"), P(primo, "DDC"));
            await Compila(primo);
            _c.Archivio.Modifica(secondo.Id, x => x with { Generati = delSecondo });
            foreach (string d in new[] { "Report", "DDC" }) Firma(P(primo, d));
            await _c.PreparaMail(secondo);
            Assert.Empty(_c.Posta.Aperte);
        }

        // ---------------------------------------------------------------- lo stesso ticket in due giorni, o rifatto diverso

        private Intervento IlGiornoDopo()
        {
            var x = InterventoDiProva.Crea("1");
            return _c.Archivio.Aggiungi(x with { Giorno = x.Giorno.AddDays(1), Descrizione = "SECONDO GIORNO", Lavori = [new LavoroCabina("1250031", "17", "1", Sw, "100001234567")] });
        }

        /// <summary>Lo stesso ticket lavorato in due giorni sono due interventi. Se per sbaglio hanno la stessa data, quello non ancora spedito non riscrive e non spedisce i documenti dell'altro.</summary>
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task StessoTicketDueGiorni_NonSiScambianoIDocumenti(bool ritoccato)
        {
            Assert.Null(_c.Profilo.SalvaFirma(FirmaDiProva.Immagine()));
            var primo = UnaCabina();
            var secondo = IlGiornoDopo();
            Assert.NotEqual(primo.Id, secondo.Id);
            await Compila(primo);
            if (ritoccato) Firma(P(primo, "Report"));
            await _c.PreparaMail(primo);
            string comEra = File.ReadAllText(P(primo, "Report"));

            _c.Archivio.Modifica(secondo.Id, s => s with { Giorno = Ora(primo).Giorno });
            await _c.PreparaMail(secondo);
            Assert.Single(_c.Posta.Aperte);
            Assert.True(Uguali(P(primo, "Report"), comEra));
            Assert.StartsWith("I documenti nella cartella sono di ETR522-017 Cab1 (SR1250031), lo stesso lavoro cominciato prima: ", Stato(secondo).ProssimoPasso(Ora(secondo)));
        }

        /// <summary>L'altro verso: spedito il secondo, il primo rimasto nell'elenco si ricompila lasciando i «Dati».</summary>
        [Fact]
        public async Task StessoTicketDueGiorni_IlPrimoNonRiscriveQuelliDelSecondo()
        {
            Assert.Null(_c.Profilo.SalvaFirma(FirmaDiProva.Immagine()));
            var primo = UnaCabina();
            var secondo = IlGiornoDopo();
            _c.Archivio.Modifica(secondo.Id, s => s with { Giorno = Ora(primo).Giorno });
            await _c.PreparaMail(secondo);
            await Compila(primo);
            Assert.Contains("SECONDO GIORNO", File.ReadAllText(P(secondo, "Report")));
        }

        /// <summary>Rifatto più piccolo, o con un altro treno al posto di quello sbagliato: buono è l'ultimo, e il programma non manda a spedire il vecchio. Tolto quello, i documenti passano a questo.</summary>
        [Theory]
        [InlineData("18", null)]
        [InlineData("18", "19")]
        public async Task RifattoDiverso_NonMandaAlVecchio(string sbagliato, string? giusto)
        {
            var vecchio = Crea("STESSO", ("1250031", "17", "1"), ("1250032", sbagliato, "1"));
            await Compila(vecchio);
            var nuovo = giusto is null ? UnaCabina() : Crea("STESSO", ("1250031", "17", "1"), ("1250032", giusto, "1"));
            var (esiti, _) = await _c.PreparaMail(nuovo);
            Assert.Contains("Non è stato toccato: se hai rifatto qui quel lavoro, togli l'altro intervento dall'elenco e riprova, così i documenti passano a questo.", Testi(esiti));
            Assert.DoesNotContain("prepara la mail da lì", Testi(esiti) + Stato(nuovo).ProssimoPasso(Ora(nuovo)));

            _c.Archivio.Togli(vecchio.Id);
            foreach (string f in (await _c.PreparaMail(nuovo)).DaFirmare) Firma(f);
            await _c.PreparaMail(nuovo);
            Assert.Equal(nuovo.Lavori.Count, _c.Posta.Aperte.Count);
            Assert.DoesNotContain(_c.Posta.Aperte, m => m.Oggetto.Contains("018"));
        }

        // ---------------------------------------------------------------- due cabine

        /// <summary>Firmata Cab1, Cab2 aperta in un lettore che non la lascia scrivere: si dice di chiuderla, non di firmarla.</summary>
        [Fact]
        public async Task Cab2ApertaAltrove_SiDiceDiChiuderla()
        {
            var i = DueCabine();
            await Compila(i);
            Firma(P(i, "DDC"));
            using (new FileStream(P(i, "DDC", 1), FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                var (esiti, daFirmare) = await _c.PreparaMail(i);
                Assert.Empty(daFirmare);
                Assert.Equal($"Mail non preparata: la firma di «{Path.GetFileName(P(i, "DDC"))}» vale anche per l'altra cabina, ma Windows non permette di leggere o scrivere «{Path.GetFileName(P(i, "DDC", 1))}». Se è aperto in un altro programma, chiudilo e riprova.", Assert.Single(esiti, e => e.Tono == TonoEsito.Errore).Testo);
                Assert.Contains("vale anche per l'altra cabina", Testi(await _c.Catena.MailAsync(i.Id, _ => { }, CancellationToken.None)));
            }
            Assert.Empty(_c.Posta.Aperte);
            await _c.PreparaMail(i);
            Assert.All(_c.Posta.Aperte, m => Assert.EndsWith(Mia, File.ReadAllText(Allegato(m, "DDC"))));
            Assert.Equal(2, _c.Posta.Aperte.Count);
        }

        /// <summary>Cab1 firmata, poi rifatto con Cab2 (o arriva l'avviso): la pagina dice quale è firmata con i dati di prima e quale è ancora da firmare.</summary>
        [Fact]
        public async Task FirmataConIDatiDiPrima_SiDiceAncheQualeEDaFirmare()
        {
            var primo = UnaCabina();
            await Compila(primo);
            Firma(P(primo, "DDC"));
            var due = DueCabine();
            await Compila(due);
            string cab1 = Path.GetFileName(P(due, "DDC")), cab2 = Path.GetFileName(P(due, "DDC", 1));
            var riga = Stato(due).Documenti.Single(d => d.Documento.Nome.StartsWith("DDC", StringComparison.Ordinal));
            Assert.Equal((StatoDocumento.FirmatoSuperato, true, cab1, cab2), (riga.Stato, riga.DaFirmare, Path.GetFileName(riga.DiPrima), Path.GetFileName(riga.File)));
            Assert.Equal($"«{cab1}» è firmato con i dati di prima: controllalo e, se va rifatto, eliminalo. Se va bene così, firma «{cab2}», poi premi «Prepara mail» nella scheda «Email».", Stato(due).ProssimoPasso(Ora(due)));
        }

        /// <summary>Arriva l'avviso dopo la firma di Cab1: Cab2, nata dagli stessi dati, ne prende ancora la copia, e nella mail si dice che la firma è di prima.</summary>
        [Fact]
        public async Task CambiatoDopoLaFirmaDiCab1_Cab2NePrendeLaCopia()
        {
            var i = DueCabine();
            await Compila(i);
            Firma(P(i, "DDC"));
            _c.Archivio.Modifica(i.Id, x => x with { Correzioni = new Dictionary<string, IReadOnlyDictionary<string, string>> { ["ddc/17"] = new Dictionary<string, string> { ["convoglio"] = "018" } } });
            var (esiti, daFirmare) = await _c.PreparaMail(i);
            Assert.Empty(daFirmare);
            Assert.Contains(esiti, e => e.Testo.StartsWith($"«{Path.GetFileName(P(i, "DDC"))}» è firmato con i dati di prima"));
            Assert.Equal(2, _c.Posta.Aperte.Count);
            Assert.All(_c.Posta.Aperte, m => Assert.EndsWith(Mia, File.ReadAllText(Allegato(m, "DDC"))));
        }

        [Fact]
        public async Task DueTreniStessaCabina_LAvvisoDiceQualeTreno()
        {
            var i = DueTreni();
            await Compila(i);
            Firma(P(i, "DDC ETR522-017"));
            Assert.Equal([P(i, "DDC ETR522-018")], (await _c.PreparaMail(i)).DaFirmare);
            var esiti = await _c.Catena.MailAsync(i.Id, _ => { }, CancellationToken.None);
            Assert.Equal("La DDC di ETR522-018 Cab1 non è ancora firmata", Assert.Single(esiti, e => e.Testo.Contains("non è ancora firmata")).Testo);
        }

        // ---------------------------------------------------------------- «Correggi…», e ciò che cambia intanto

        private sealed class Niente : IDisposable { public void Dispose() { } }
        private readonly List<string> _domande = [];
        private string? _salvaIn;

        private DocumentoViewModel PaginaDocumento(DocumentoDiTesto documento) => new(documento, _c.Work, _c.Profilo, _ => new Niente(), _c.Anomalia,
            new DialoghiDocumento((_, domanda) => { _domande.Add(domanda); return true; }, (_, _, _) => _salvaIn, _ => null), f => _c.Cataloghi(f)) { DocumentoDi = _c.Catena.DocumentoDi };

        private async Task<DocumentoViewModel> Collegata(Intervento i, string inizio, DocumentoDiTesto documento)
        {
            var pagina = PaginaDocumento(documento);
            Assert.True(await pagina.CollegaAsync(CollegamentoDocumento.Di(_c.Catena, _c.Archivio, _c.Profilo, _c.Work, Ora(i), Documento(i, inizio), torna: () => { })));
            return pagina;
        }

        private static void Scrivi(DocumentoViewModel pagina, string campo, string valore) => pagina.Campi.Single(c => c.Campo.Id == campo).Valore = valore;

        /// <summary>La pagina della DDC è rimasta collegata a un intervento tolto dall'elenco, e quello giusto ha già la sua firmata: da lì non si scrive più niente.</summary>
        [Theory]
        [InlineData(true, true)]
        [InlineData(false, true)]
        [InlineData(true, false)]
        public async Task PaginaDiUnInterventoTolto_NonScriveNellAltro(bool scritto, bool uguale)
        {
            var primo = Primo();
            var pagina = await Collegata(primo, "DDC", _c.Ddc);
            var previsto = Documento(primo, "DDC");
            _c.Archivio.Togli(primo.Id);
            var secondo = uguale ? Primo() : Secondo();
            foreach (string f in (await _c.PreparaMail(secondo)).DaFirmare) Firma(f);
            string firmata = File.ReadAllText(P(secondo, "DDC"));
            var annotati = Ora(secondo).Generati.ToList();

            if (scritto) Scrivi(pagina, "convoglio", "scritto per il primo");
            await pagina.GeneraAsync(".pdf");
            Assert.False(pagina.Collegato);
            Assert.StartsWith("«DDC Cab1 · SR1250031» non è più fra i documenti da fare: il modulo adesso è per conto suo.", pagina.Messaggio);
            Assert.Equal((scritto, scritto ? "scritto per il primo" : ""), (pagina.ModificheNonSalvate is not null, pagina.Campi.Single(c => c.Campo.Id == "convoglio").Valore));
            Assert.Contains("non è più fra quelli dell'intervento", Assert.Throws<DocumentoException>(() => _c.Catena.Correggi(primo.Id, previsto, new DocumentoGenerato([1], null), new Dictionary<string, string>(), [])).Message);
            Assert.True(Uguali(P(secondo, "DDC"), firmata));
            Assert.Equal(annotati, Ora(secondo).Generati);
        }

        /// <summary>«Correggi…» sul Report, poi si cambiano i «Dati», e dal menu si torna alla pagina: ha i dati nuovi, e ciò che si era scritto lì. Un Report con quelli di prima passerebbe per aggiornato.</summary>
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task PaginaConIDatiDiPrima_PrendeQuelliNuovi(bool dalMenu)
        {
            var i = Primo();
            var pagina = await Collegata(i, "Report", _c.Report);
            Scrivi(pagina, "B49", "una nota");
            var diPrima = Documento(i, "Report");
            _c.Archivio.Modifica(i.Id, x => x with { Descrizione = "DESCRIZIONE NUOVA" });
            await Compila(i); // lasciando i «Dati»
            Assert.Equal("Non salvato: i «Dati» dell'intervento sono cambiati. Riprova.", Assert.Throws<DocumentoException>(() => _c.Catena.Correggi(i.Id, diPrima, new DocumentoGenerato([1], null), new Dictionary<string, string>(), [])).Message);

            if (dalMenu) await pagina.MostrataAsync();
            else await pagina.GeneraAsync(".pdf");
            Assert.Equal((false, "L'intervento è cambiato, e la pagina adesso ha i suoi dati nuovi. Ciò che avevi scritto e non salvato è ancora qui. Controlla prima di salvare."), (pagina.Errore, pagina.Messaggio));
            Assert.Equal(("DESCRIZIONE NUOVA", "una nota"), (pagina.Campi.Single(c => c.Campo.Id == "B28").Valore, pagina.Campi.Single(c => c.Campo.Id == "B49").Valore));
            Assert.DoesNotContain("una nota", File.ReadAllText(P(i, "Report")));

            await pagina.GeneraAsync(".pdf");
            Assert.False(pagina.Errore, pagina.Messaggio);
            string report = File.ReadAllText(P(i, "Report"));
            Assert.True(report.Contains("DESCRIZIONE NUOVA") && report.Contains("una nota"));
            Assert.Equal(new Dictionary<string, string> { ["B49"] = "una nota" }, Ora(i).Correzioni.Values.Single());
        }

        /// <summary>Firmato mentre «Correggi…» genera il PDF: non si sostituisce, lo si dice, e la volta dopo si chiede.</summary>
        [Fact]
        public async Task FirmatoMentreCorreggiGenera_NonSiSostituisce()
        {
            var i = Primo();
            await Compila(i);
            var pagina = await Collegata(i, "DDC", _c.Ddc);
            _c.Ddc.Intanto = () => { _c.Ddc.Intanto = null; Firma(P(i, "DDC")); };
            await pagina.GeneraAsync(".pdf");
            Assert.Empty(_domande);
            Assert.True(pagina.Errore);
            Assert.StartsWith("Non salvato. «DDC ", pagina.Messaggio);
            Assert.EndsWith(Mia, File.ReadAllText(P(i, "DDC")));

            await pagina.GeneraAsync(".pdf");
            Assert.Single(_domande);
            Assert.False(pagina.Errore, pagina.Messaggio);
            Assert.DoesNotContain(Mia, File.ReadAllText(P(i, "DDC")));
        }

        /// <summary>Due cabine, e il file di Cab2 non si lascia scrivere: «Non salvato» vuol dire che anche quello di Cab1 è com'era.</summary>
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task Correggi_OTuttiIFileONessuno(bool cEra)
        {
            var i = DueCabine();
            await Compila(i);
            Firma(P(i, "DDC"));
            string firmata = File.ReadAllText(P(i, "DDC"));
            if (!cEra) File.Delete(P(i, "DDC"));
            using (new FileStream(P(i, "DDC", 1), FileMode.Open, FileAccess.Read, FileShare.Read))
                Assert.Equal($"Non salvato. Windows non permette di leggere o scrivere «{Path.GetFileName(P(i, "DDC", 1))}». Se è aperto in un altro programma, chiudilo e riprova.", Assert.Throws<DocumentoException>(() => Correggi(i, "DDC", "corretta", ("convoglio", "018"))).Message);
            Assert.Equal(cEra ? firmata : null, File.Exists(P(i, "DDC")) ? File.ReadAllText(P(i, "DDC")) : null);
            Assert.Empty(Ora(i).Correzioni);
        }

        /// <summary>I «Dati», o una correzione, cambiano mentre Excel compila: la mail non parte con il documento di prima, e la volta dopo è quello giusto.</summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task DatiCambiatiMentreSiCompila_LaMailAspetta(bool correzione)
        {
            Assert.Null(_c.Profilo.SalvaFirma(FirmaDiProva.Immagine())); // la DDC esce già firmata: nessuna domanda
            var i = Primo();
            _c.Ddc.Intanto = () =>
            {
                _c.Ddc.Intanto = null;
                if (correzione) Correggi(i, "DDC", "ddc\nconvoglio=CORRETTO", ("convoglio", "CORRETTO"));
                else _c.Archivio.Modifica(i.Id, x => x with { Descrizione = "NUOVA" });
            };
            var (esiti, _) = await _c.PreparaMail(i);
            Assert.Empty(_c.Posta.Aperte);
            Assert.Contains(correzione ? "DDC Cab1: i «Dati» dell'intervento sono cambiati mentre si compilava, e non è stato salvato. Riprova." : "Mail non preparata: i «Dati» sono cambiati dopo aver compilato Report Cab1. Premi di nuovo «Prepara mail».", Testi(esiti));

            foreach (string f in (await _c.PreparaMail(i)).DaFirmare) Firma(f);
            if (correzione) await _c.PreparaMail(i);
            var mail = Assert.Single(_c.Posta.Aperte);
            Assert.Contains(correzione ? "CORRETTO" : "NUOVA", File.ReadAllText(Allegato(mail, correzione ? "DDC" : "Report")));
        }

        /// <summary>Il modulo per conto suo, salvato con il nome di un documento dell'intervento: passerebbe per firmato. Da lì non si può, e si dice da dove.</summary>
        [Fact]
        public async Task ModuloPerContoSuo_NonSiSalvaSuUnDocumentoDellIntervento()
        {
            var i = Primo();
            await Compila(i);
            string prima = File.ReadAllText(P(i, "DDC"));
            var pagina = PaginaDocumento(_c.Ddc);
            await pagina.MostrataAsync();
            Scrivi(pagina, "convoglio", "a mano");
            _salvaIn = P(i, "DDC");
            await pagina.GeneraAsync(".pdf");
            Assert.True(pagina.Errore);
            Assert.EndsWith("è un documento dell'intervento ETR522-017 Cab1. Per cambiarlo aprilo da lì con «Correggi…»; altrimenti scegli un altro nome.", pagina.Messaggio);
            Assert.True(Uguali(P(i, "DDC"), prima));

            _salvaIn = Path.Combine(_c.Treno(i), "DDC di prova.pdf");
            await pagina.GeneraAsync(".pdf");
            Assert.False(pagina.Errore, pagina.Messaggio);
            Assert.True(File.Exists(_salvaIn));
        }
    }
}
