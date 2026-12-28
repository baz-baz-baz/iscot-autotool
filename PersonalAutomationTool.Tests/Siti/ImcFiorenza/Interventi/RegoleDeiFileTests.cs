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
using PersonalAutomationTool.Sites.ImcFiorenza.Posta;
using PersonalAutomationTool.Tests.Siti.ImcFiorenza.TimbroFirma;
using Xunit;

namespace PersonalAutomationTool.Tests.Siti.ImcFiorenza.Interventi
{
    /// <summary>
    /// Le regole su di chi è un file, una alla volta: ogni versione uscita dal programma si riconosce anche dopo, una scansione resta di chi l'aveva, e ciò di cui non si è
    /// sicuri si dice.
    /// </summary>
    public sealed class RegoleDeiFileTests : IDisposable
    {
        private const string Sw = "ELO_ERTMS_BL3_02.02.B06 CR2";
        private readonly CantiereDiProva _c = new();
        public RegoleDeiFileTests() => _c.Destinatari.SalvaQui(new DestinatariMail(["uno@example.com"], []));
        public void Dispose() => _c.Dispose();

        private Intervento Crea(string descrizione, params (string Ticket, string Cabina)[] lavori) =>
            _c.Archivio.Aggiungi(InterventoDiProva.Crea("1") with { Descrizione = descrizione, Lavori = [.. lavori.Select(l => new LavoroCabina(l.Ticket, "17", l.Cabina, Sw, "100001234567"))] });
        private Task<IReadOnlyList<VoceEsito>> Compila(Intervento i) => _c.Catena.DocumentiAsync(i.Id, _ => { }, CancellationToken.None);
        private Intervento Ora(Intervento i) => _c.Archivio.Trova(i.Id)!;
        private DocumentoPrevisto Documento(Intervento i, string inizio) => DocumentiIntervento.Previsti(Ora(i), _c.Profilo).First(d => d.Nome.StartsWith(inizio, StringComparison.Ordinal));
        private string P(Intervento i, string inizio, int file = 0) => Path.Combine(_c.Work.Percorso, Documento(i, inizio).File[file]);
        private static void Firma(string file) => File.AppendAllText(file, "\nfirma");
        private static string Testi(IEnumerable<VoceEsito> esiti) => string.Join("\n  ", esiti.Select(e => $"{e.Tono}: {e.Testo}"));
        private StatoDocumento Stato(Intervento i, string inizio) => StatoIntervento.Leggi(Ora(i), _c.Profilo, _c.Work.Percorso, _c.Archivio.ConTolti).Documenti.First(d => d.Documento.Nome.StartsWith(inizio, StringComparison.Ordinal)).Stato;

        /// <summary>Archivio di prima, la stessa DDC (non dice il ticket) annotata a due interventi: per ognuno, prima di firmarla, è la sua.</summary>
        [Fact]
        public async Task UgualePerDue_ESuaPerOgnuno()
        {
            var primo = Crea("A", ("1250031", "1"));
            await Compila(primo);
            var secondo = Crea("B", ("1250099", "1"));
            _c.Archivio.Modifica(secondo.Id, x => x with { Generati = Ora(primo).Generati });
            Assert.NotEqual(StatoDocumento.DiUnAltro, Stato(primo, "DDC"));
            Assert.NotEqual(StatoDocumento.DiUnAltro, Stato(secondo, "DDC"));
        }

        /// <summary>La scansione l'ha presa il primo, non ancora spedito: può essere di questo, e il messaggio dice come tenerla.</summary>
        [Fact]
        public async Task ScansionePresaDalPrimo_IlSecondoSaComeRiaverla()
        {
            var primo = Crea("A", ("1250031", "1"));
            Directory.CreateDirectory(_c.Treno(primo));
            File.WriteAllText(P(primo, "DDC"), "scansione del secondo");
            await Compila(primo);
            var esiti = await Compila(Crea("B", ("1250099", "1")));
            Assert.Contains("Se invece è già la copia firmata di questo lavoro, spostala, compila, e poi rimettila", Testi(esiti.Where(e => e.Testo.StartsWith("DDC"))));
        }

        /// <summary>Rifatto con una cabina in meno e spedito; quello di prima, con due, è rimasto nell'elenco: non deve riscrivere né rispedire i documenti partiti.</summary>
        [Fact]
        public async Task RifattoPiuPiccoloESpedito_IlVecchioNonLiTocca()
        {
            Assert.Null(_c.Profilo.SalvaFirma(FirmaDiProva.Immagine()));
            var vecchio = Crea("VECCHIO", ("1250031", "1"), ("1250032", "2"));
            var nuovo = Crea("NUOVO", ("1250031", "1"));
            await _c.PreparaMail(nuovo);
            string spedito = File.ReadAllText(P(nuovo, "Report"));
            Assert.Single(_c.Posta.Aperte);
            await _c.PreparaMail(vecchio);
            Assert.Equal(spedito, File.ReadAllText(P(nuovo, "Report")));
            Assert.Single(_c.Posta.Aperte);
        }

        /// <summary>Due interventi con le stesse due cabine, una sola con lo stesso ticket: non è lo stesso lavoro, e la DDC firmata del primo non va nella mail del secondo.</summary>
        [Fact]
        public async Task UnaSolaCabinaConLoStessoTicket_NonELoStessoLavoro()
        {
            var primo = Crea("A", ("1250031", "1"), ("1250032", "2"));
            await Compila(primo);
            Firma(P(primo, "DDC"));
            _c.Archivio.Togli(primo.Id);
            var secondo = Crea("B", ("1250031", "1"), ("1250099", "2"));
            var (esiti, _) = await _c.PreparaMail(secondo);
            Assert.Empty(_c.Posta.Aperte);
            Assert.Contains(esiti, e => e.Tono == TonoEsito.Errore && e.Testo.Contains("è già il documento di un altro intervento, "));
        }

        /// <summary>Già spedito con una cabina in più: togliere quell'intervento dall'elenco non farebbe passare i documenti, e non lo si consiglia.</summary>
        [Fact]
        public async Task GiaSpeditoConUnaCabinaInPiu_NonSiConsigliaDiToglierlo()
        {
            Assert.Null(_c.Profilo.SalvaFirma(FirmaDiProva.Immagine()));
            await _c.PreparaMail(Crea("VECCHIO", ("1250031", "1"), ("1250032", "2")));
            var (esiti, _) = await _c.PreparaMail(Crea("NUOVO", ("1250031", "1")));
            Assert.Contains("la sua mail è già stata preparata", Testi(esiti));
            Assert.DoesNotContain("così i documenti passano a questo", Testi(esiti));
        }

        /// <summary>La scansione l'aveva presa il primo; il tecnico fa come dice il messaggio (la sposta, compila, la rimette): adesso è del secondo.</summary>
        [Fact]
        public async Task ScansionePresaDalPrimo_SpostataERimessa_EDelSecondo()
        {
            var primo = Crea("A", ("1250031", "1"));
            Directory.CreateDirectory(_c.Treno(primo));
            File.WriteAllText(P(primo, "DDC"), "scansione del secondo");
            await Compila(primo);
            var secondo = Crea("B", ("1250099", "1"));
            foreach (string d in new[] { "DDC", "Report" }) File.Delete(P(secondo, d));
            await Compila(secondo);
            File.WriteAllText(P(secondo, "DDC"), "scansione del secondo");
            await _c.PreparaMail(secondo);
            Assert.Single(_c.Posta.Aperte);
        }

        /// <summary>Il primo è partito con la sua scansione; spostati i file e compilato il secondo, il tecnico rimette quelli del primo: non partono con il secondo.</summary>
        [Fact]
        public async Task ScansioneSpeditaERimessa_EAncoraDelPrimo()
        {
            var primo = Crea("A", ("1250031", "1"));
            Directory.CreateDirectory(_c.Treno(primo));
            File.WriteAllText(P(primo, "DDC"), "scansione del primo");
            await _c.PreparaMail(primo);
            Assert.True(Ora(primo).Concluso);
            var secondo = Crea("B", ("1250099", "1"));
            foreach (string d in new[] { "DDC", "Report" }) File.Delete(P(secondo, d));
            await Compila(secondo);
            File.WriteAllText(P(secondo, "DDC"), "scansione del primo");
            await _c.PreparaMail(secondo);
            Assert.Single(_c.Posta.Aperte);
        }

        /// <summary>Tolto il primo dall'elenco, spostati i suoi file e compilato il secondo: firmata, la DDC è del secondo.</summary>
        [Fact]
        public async Task FirmatoDopoAverToltoIlPrimo_EDelSecondo()
        {
            var primo = Crea("A", ("1250031", "1"));
            await Compila(primo);
            _c.Archivio.Togli(primo.Id);
            var secondo = Crea("B", ("1250099", "1"));
            foreach (string d in new[] { "DDC", "Report" }) File.Delete(P(secondo, d));
            await Compila(secondo);
            Firma(P(secondo, "DDC"));
            Assert.Equal(StatoDocumento.Firmato, Stato(secondo, "DDC"));
        }

        /// <summary>Due interventi tolti che hanno avuto lo stesso nome di file: conta l'ultimo tolto. Quando i posti finiscono si dimentica il più vecchio.</summary>
        [Fact]
        public async Task FraITolti_PrimaLUltimo()
        {
            var primo = Crea("A", ("1250031", "1"));
            await Compila(primo);
            _c.Archivio.Togli(primo.Id);
            var secondo = Crea("B", ("1250031", "2"));
            await Compila(secondo);
            _c.Archivio.Togli(secondo.Id);
            Assert.Equal([secondo.Id, primo.Id], _c.Archivio.ConTolti.Where(i => i.Tolto).Select(i => i.Id));
        }

        /// <summary>I documenti passano a un altro intervento: chi ha aperta la pagina di quello che li ha persi deve saperlo.</summary>
        [Fact]
        public async Task ChiPerdeIDocumentiLoSa()
        {
            var primo = Crea("A", ("1250031", "1"));
            await Compila(primo);
            var due = Crea("A", ("1250031", "1"), ("1250032", "2"));
            List<string> cambiati = [];
            using var ascolto = _c.Bus.Sottoscrivi<InterventiCambiati>(e => { lock (cambiati) cambiati.Add(e.Id); });
            await Compila(due);
            lock (cambiati) Assert.Contains(primo.Id, cambiati);
        }

        /// <summary>L'archivio non si è potuto scrivere e al riavvio si recupera la copia: ci sono anche gli interventi tolti, con i loro file.</summary>
        [Fact]
        public async Task RecuperandoLaCopia_CiSonoAncheITolti()
        {
            string sito = Directory.CreateDirectory(Path.Combine(_c.Sito, "altro")).FullName;
            var primo = Crea("A", ("1250031", "1"));
            await Compila(primo);
            _c.Archivio.Togli(primo.Id);
            await _c.Archivio.FermaAsync();
            File.Copy(Path.Combine(_c.Sito, ArchivioInterventi.NomeFile), Path.Combine(sito, ArchivioInterventi.NomeRecupero));
            var riaperto = new ArchivioInterventi(sito, new EventBus(), (_, _) => { });
            Assert.Equal(primo.Id, Assert.Single(riaperto.ConTolti).Id);
            await riaperto.FermaAsync();
        }

        /// <summary>I file del primo, spostati e poi rimessi, tornano suoi: un intervento che guarda dopo la firma di quel file non li prende.</summary>
        [Fact]
        public async Task RimessiERipresi_NonSonoPiuPassati()
        {
            var primo = Crea("A", ("1250031", "1"));
            await Compila(primo);
            var testi = new[] { "DDC", "Report" }.ToDictionary(d => P(primo, d), d => File.ReadAllText(P(primo, d)));
            foreach (string f in testi.Keys) File.Delete(f);
            var secondo = Crea("B", ("1250099", "1"));
            await Compila(secondo);
            foreach (var (f, t) in testi) File.WriteAllText(f, t);
            await Compila(primo); // si rimette in pari: sono di nuovo i suoi
            Firma(P(primo, "Report"));
            Assert.Equal((StatoDocumento.Firmato, StatoDocumento.DiUnAltro), (Stato(primo, "Report"), Stato(secondo, "Report")));
        }

        /// <summary>Cambiato giorno, il firmato resta con il nome di prima e lo si dice; tornati a quel giorno e poi di nuovo via, va detto ancora.</summary>
        [Fact]
        public async Task NomeDiPrima_TornatoValido_SiDiceDiNuovo()
        {
            var i = Crea("A", ("1250031", "1"));
            await Compila(i);
            Firma(P(i, "DDC"));
            var giorno = i.Giorno;
            _c.Archivio.Modifica(i.Id, x => x with { Giorno = giorno.AddDays(1) });
            Assert.Contains("ha il nome di prima ed è firmato", Testi(await Compila(i)));
            _c.Archivio.Modifica(i.Id, x => x with { Giorno = giorno });
            await Compila(i);
            _c.Archivio.Modifica(i.Id, x => x with { Giorno = giorno.AddDays(1) });
            Assert.Contains("ha il nome di prima ed è firmato", Testi(await Compila(i)));
        }

        /// <summary>Mentre si compila il Report, il tecnico salva la DDC da «Correggi…»: è un documento nuovo, e la firma non c'è. Non passa per firmata.</summary>
        [Fact]
        public async Task DdcCorrettaMentreSiCompilaIlReport_EAncoraDaFirmare()
        {
            var i = Crea("A", ("1250031", "1"));
            await Compila(i);
            _c.Archivio.Modifica(i.Id, x => x with { Descrizione = "NUOVA" });
            _c.Report.Intanto = () =>
            {
                _c.Report.Intanto = null;
                var ddc = Documento(i, "DDC");
                _c.Catena.Correggi(i.Id, ddc, new DocumentoGenerato(System.Text.Encoding.UTF8.GetBytes("ddc corretta, senza firma"), null), new Dictionary<string, string> { ["convoglio"] = "018" }, _c.Catena.Intoccabili(i.Id, ddc));
            };
            var (_, daFirmare) = await _c.PreparaMail(i);
            Assert.Equal([P(i, "DDC")], daFirmare);
            Assert.Empty(_c.Posta.Aperte);
        }

        /// <summary>Una DDC uscita dal programma, spostata prima che cambiassero i dati e poi rimessa: è vecchia e nessuno l'ha firmata.</summary>
        [Fact]
        public async Task VersioneDiPrimaRimessa_NonPassaPerFirmata()
        {
            var i = Crea("A", ("1250031", "1"));
            await Compila(i);
            string ddc = P(i, "DDC"), diPrima = File.ReadAllText(ddc);
            File.Delete(ddc); // spostata altrove
            _c.Archivio.Modifica(i.Id, x => x with { Correzioni = new Dictionary<string, IReadOnlyDictionary<string, string>> { ["ddc/17"] = new Dictionary<string, string> { ["convoglio"] = "018" } } });
            Assert.Single((await _c.PreparaMail(i)).DaFirmare);
            File.WriteAllText(ddc, diPrima); // rimessa
            var (esiti, daFirmare) = await _c.PreparaMail(i);
            Assert.Equal([ddc], daFirmare);
            Assert.Empty(_c.Posta.Aperte);
            Assert.Contains("018", File.ReadAllText(ddc)); // rifatta: quella di prima l'aveva scritta il programma, e nessuno l'aveva toccata
            Assert.Contains(esiti, e => e.Testo == "DDC Cab1: compilata");
        }

        /// <summary>Lo stesso, con la DDC di prima firmata: i dati non sono quelli della mail, e non lo si dice.</summary>
        [Fact]
        public async Task FirmataDiPrimaRimessa_SiDice()
        {
            var i = Crea("A", ("1250031", "1"));
            await Compila(i);
            string report = P(i, "Report");
            Firma(P(i, "DDC")); Firma(report);
            await _c.PreparaMail(i); // la firma si annota
            string firmato = File.ReadAllText(report);
            File.Delete(report); // «se va rifatto, eliminalo e riprova»
            _c.Archivio.Modifica(i.Id, x => x with { Descrizione = "NUOVA" });
            await Compila(i);
            File.WriteAllText(report, firmato); // rimesso
            var (esiti, _) = await _c.PreparaMail(i);
            Assert.Equal(firmato, File.ReadAllText(report));
            Assert.Contains(esiti, e => e.Testo.StartsWith("«Report ") && e.Testo.Contains("è firmato con i dati di prima, e non è stato toccato"));
        }

        /// <summary>Il primo è partito firmato (la firma è annotata) e i suoi file sono spostati; il secondo mette la sua scansione. Ripreparando la mail del primo ci finisce quella del secondo.</summary>
        [Fact]
        public async Task ScansioneDiUnAltroAlPostoDellaFirmata_SiDice()
        {
            var primo = Crea("A", ("1250031", "1"));
            foreach (string f in (await _c.PreparaMail(primo)).DaFirmare) Firma(f);
            await _c.PreparaMail(primo);
            Assert.True(Ora(primo).Concluso && Ora(primo).Generati.Values.Any(g => g.Firma is not null));
            foreach (string d in new[] { "DDC", "Report" }) File.Delete(P(primo, d)); // «già inviati»
            var secondo = Crea("B", ("1250099", "1"));
            File.WriteAllText(P(secondo, "DDC"), "scansione firmata del secondo");
            var (esiti, _) = await _c.PreparaMail(primo);
            Assert.Contains(esiti, e => e.Testo.StartsWith("«DDC ") && e.Testo.EndsWith("non è più quello di prima, che era già firmato: si allega com'è. Controlla che sia firmato e di questo lavoro."));
            Assert.Contains(await Compila(primo), e => e.Testo.StartsWith("«DDC ") && e.Testo.Contains("non è più quello di prima")); // finché è così
        }

        private const string DiPrimaOdl = "OdL N°=100009999999 ETR 522 (521-S1)-017 CAB1.pdf", Odl1 = "OdL N°=100001234567 ETR 522 (521-S1)-017 CAB1.pdf";

        private (Intervento Primo, Intervento Secondo) DueConLoStessoOdl(bool fraGliAllegati)
        {
            var x = InterventoDiProva.Crea("1");
            var primo = _c.Archivio.Aggiungi(x with { Lavori = [x.Lavori[0] with { OrdineDiLavoro = DiPrimaOdl }] });
            var lavoro = x.Lavori[0] with { Ticket = "1250099", Avviso = "" };
            var secondo = _c.Archivio.Aggiungi(x with { Id = "secondo", Giorno = x.Giorno.AddDays(30), Lavori = [fraGliAllegati ? lavoro : lavoro with { OrdineDiLavoro = DiPrimaOdl }], Allegati = fraGliAllegati ? [DiPrimaOdl] : [] });
            Directory.CreateDirectory(_c.Treno(primo));
            File.WriteAllText(Path.Combine(_c.Treno(primo), DiPrimaOdl), "scansione");
            return (primo, secondo);
        }

        /// <summary>Il primo prende il nome giusto, e il file con il nome di prima resta all'altro intervento, che sia il suo OdL o un allegato.</summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void OdlDiDueInterventi_RestaAllAltro(bool fraGliAllegati)
        {
            var (primo, _) = DueConLoStessoOdl(fraGliAllegati);
            _c.Catena.RinominaOrdini(primo.Id);
            Assert.Equal(Odl1, Ora(primo).Lavori[0].OrdineDiLavoro);
            Assert.True(File.Exists(Path.Combine(_c.Treno(primo), Odl1)));
            Assert.True(File.Exists(Path.Combine(_c.Treno(primo), DiPrimaOdl)), "l'OdL dell'altro intervento non c'è più");
        }

        /// <summary>Il nome giusto è già di un altro allegato: non lo si sposta.</summary>
        [Fact]
        public void NomeGiaDiUnAllegato_NonSiTocca()
        {
            var x = InterventoDiProva.Crea("1");
            var i = _c.Archivio.Aggiungi(x with { Lavori = [x.Lavori[0] with { OrdineDiLavoro = "OdL 100001234567 ETR522-017 Cab1.pdf" }], Allegati = [Odl1] });
            Directory.CreateDirectory(_c.Treno(i));
            File.WriteAllText(Path.Combine(_c.Treno(i), "OdL 100001234567 ETR522-017 Cab1.pdf"), "scansione");
            File.WriteAllText(Path.Combine(_c.Treno(i), Odl1), "allegato");
            _c.Catena.RinominaOrdini(i.Id);
            Assert.Equal("allegato", File.ReadAllText(Path.Combine(_c.Treno(i), Odl1)));
        }

        /// <summary>Al primo, a cui il secondo ha preso quei nomi, si cambia giorno: non si parla dei file del secondo, e non si eliminano.</summary>
        [Fact]
        public async Task NomiPassatiAUnAltro_NonSiToccano()
        {
            var primo = Crea("A", ("1250031", "1"));
            await Compila(primo);
            foreach (string d in new[] { "DDC", "Report" }) File.Delete(P(primo, d));
            var secondo = Crea("B", ("1250099", "1"));
            await Compila(secondo);
            _c.Archivio.Modifica(primo.Id, x => x with { Giorno = x.Giorno.AddDays(1) });
            var esiti = await Compila(primo);
            Assert.True(File.Exists(P(secondo, "DDC")) && File.Exists(P(secondo, "Report")), "eliminato il documento del secondo");
            Assert.DoesNotContain("nome di prima", Testi(esiti));
        }

        /// <summary>La scansione firmata, messa a mano, resta anche se cambia il giorno.</summary>
        [Fact]
        public async Task CambiaGiorno_LaScansioneNonSiElimina()
        {
            var i = Crea("A", ("1250031", "1"));
            Directory.CreateDirectory(_c.Treno(i));
            string scansione = P(i, "DDC");
            File.WriteAllText(scansione, "scansione firmata");
            await Compila(i);
            _c.Archivio.Modifica(i.Id, x => x with { Giorno = x.Giorno.AddDays(1) });
            await Compila(i);
            Assert.True(File.Exists(scansione), "la scansione firmata è stata eliminata");
        }

        /// <summary>Il file con il nome di prima l'ha spostato il tecnico; se lo rimette, non glielo si elimina.</summary>
        [Fact]
        public async Task NomeDiPrimaSpostatoERimesso_NonSiElimina()
        {
            var i = Crea("A", ("1250031", "1"));
            await Compila(i);
            string report = P(i, "Report"), testo = File.ReadAllText(report);
            File.Delete(report);
            _c.Archivio.Modifica(i.Id, x => x with { Giorno = x.Giorno.AddDays(1) });
            await Compila(i);
            File.WriteAllText(report, testo);
            await Compila(i);
            Assert.True(File.Exists(report));
        }

        /// <summary>Fra la domanda sulla firma e la risposta cambiano i «Dati»: la mail non parte con il documento di prima.</summary>
        [Fact]
        public async Task DatiCambiatiDuranteLaDomanda_LaMailNonParte()
        {
            var i = Crea("A", ("1250031", "1"));
            Assert.Single((await _c.PreparaMail(i)).DaFirmare);
            _c.Archivio.Modifica(i.Id, x => x with { Descrizione = "NUOVA" });
            await _c.Catena.MailAsync(i.Id, _ => { }, CancellationToken.None);
            Assert.Empty(_c.Posta.Aperte);
        }

        /// <summary>Con due cabine la copia firmata di Cab2 la fa il programma: spedita, spostata, e poi rimessa al posto di quella di un altro lavoro, è ancora del primo.</summary>
        [Fact]
        public async Task CopiaFirmataDiCab2_ERiconosciuta()
        {
            var due = Crea("A", ("1250031", "1"), ("1250032", "2"));
            await Compila(due);
            Firma(P(due, "DDC"));
            await _c.PreparaMail(due);
            Assert.True(Ora(due).Concluso);
            string cab2 = P(due, "DDC", 1), firmata = File.ReadAllText(cab2);
            Assert.EndsWith("firma", firmata);
            File.Delete(cab2); File.Delete(P(due, "Report", 1));
            var altro = Crea("B", ("1250099", "2"));
            await Compila(altro);
            File.WriteAllText(cab2, firmata);
            int prima = _c.Posta.Aperte.Count;
            await _c.PreparaMail(altro);
            Assert.Equal(prima, _c.Posta.Aperte.Count);
        }

        /// <summary>Cambiato il giorno, i documenti nuovi non riescono: quelli di prima non si eliminano.</summary>
        [Fact]
        public async Task SeINuoviNonRiescono_QuelliDiPrimaRestano()
        {
            var i = Crea("A", ("1250031", "1"));
            await Compila(i);
            string ddc = P(i, "DDC");
            _c.Archivio.Modifica(i.Id, x => x with { Giorno = x.Giorno.AddDays(1) });
            _c.Ddc.Errore = new DocumentoException("il modello non va");
            Assert.Contains(await Compila(i), e => e.Tono == TonoEsito.Errore);
            Assert.True(File.Exists(ddc));
        }

        /// <summary>Mentre si compila la DDC cambia l'impianto, che è nel nome del file e non nel documento: non si salva con il nome di prima.</summary>
        [Fact]
        public async Task CambiaIlNomeMentreSiCompila_NonSiSalvaConQuelloDiPrima()
        {
            var i = Crea("A", ("1250031", "1"));
            string prima = P(i, "DDC");
            _c.Ddc.Intanto = () => { _c.Ddc.Intanto = null; _c.Archivio.Modifica(i.Id, x => x with { Impianto = Impianti.Camnago }); };
            var esiti = await Compila(i);
            Assert.False(File.Exists(prima), "salvata con il nome di prima");
            Assert.Contains(esiti, e => e.Tono == TonoEsito.Errore && e.Testo.StartsWith("DDC"));
        }

        /// <summary>I documenti li ha adesso un altro intervento: nell'elenco non è ora della mail.</summary>
        [Fact]
        public async Task DocumentiPassati_NonEOraDellaMail()
        {
            var primo = Crea("A", ("1250031", "1"));
            await Compila(primo);
            Assert.Equal("Mail da preparare", FaseIntervento.Di(Ora(primo)).Testo);
            foreach (string d in new[] { "DDC", "Report" }) File.Delete(P(primo, d));
            await Compila(Crea("B", ("1250099", "1")));
            Assert.Equal("Da completare", FaseIntervento.Di(Ora(primo)).Testo);
        }

        /// <summary>A lavoro finito il tecnico guarda la DDC in un altro programma: la pagina non gli chiede di chiuderla.</summary>
        [Fact]
        public async Task FinitoEDdcAperta_NonSiChiedeNiente()
        {
            Assert.Null(_c.Profilo.SalvaFirma(FirmaDiProva.Immagine()));
            var i = Crea("A", ("1250031", "1"));
            await _c.PreparaMail(i);
            Assert.True(Ora(i).Concluso);
            using var aperta = new FileStream(P(i, "DDC"), FileMode.Open, FileAccess.Read, FileShare.None);
            Assert.Equal("Controlla le mail in Outlook e inviale.", StatoIntervento.Leggi(Ora(i), _c.Profilo, _c.Work.Percorso, _c.Archivio.ConTolti).ProssimoPasso(Ora(i)));
        }

        /// <summary>Fra la domanda e la mail un documento è stato aperto altrove: non si sa di chi è, e non si allega.</summary>
        [Theory]
        [InlineData("DDC")]
        [InlineData("Report")]
        public async Task DocumentoInUso_NonSiAllega(string quale)
        {
            var i = Crea("A", ("1250031", "1"));
            await Compila(i);
            using var aperto = new FileStream(P(i, quale), FileMode.Open, FileAccess.Read, FileShare.None);
            var allegati = AllegatiMail.Cerca(Ora(i), Ora(i).Lavori[0], _c.Work.Percorso, _c.Archivio.ConTolti);
            Assert.Contains(allegati.Mancanti, m => m.Contains("in uso"));
            Assert.DoesNotContain(P(i, quale), allegati.File);
        }

        /// <summary>Fino alla 2.0.21 il nome provvisorio non diceva il ticket: due interventi sulla stessa cabina finivano sullo stesso file. Non lo si rinomina, e la mail lo dice.</summary>
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void OdlProvvisorioDiDueInterventi_NonSiRinomina_ESiDice(bool dueLavori)
        {
            const string Provvisorio = "OdL ETR 522 (521-S1)-017 CAB1.pdf";
            var x = InterventoDiProva.Crea("1");
            var primo = _c.Archivio.Aggiungi(x with { Lavori = [x.Lavori[0] with { OrdineDiLavoro = Provvisorio }] });
            var secondo = _c.Archivio.Aggiungi(x with { Id = "secondo", Giorno = x.Giorno.AddDays(30), Lavori = [x.Lavori[0] with { Ticket = dueLavori ? "1250099" : x.Lavori[0].Ticket, OrdineDiLavoro = Provvisorio, Avviso = dueLavori ? "" : x.Lavori[0].Avviso }] });
            Directory.CreateDirectory(_c.Treno(primo));
            File.WriteAllText(Path.Combine(_c.Treno(primo), Provvisorio), "scansione");
            _c.Catena.RinominaOrdini(primo.Id);
            Assert.Equal(dueLavori ? Provvisorio : Odl1, Ora(primo).Lavori[0].OrdineDiLavoro); // lo stesso ordine in due giorni: è di tutti e due
            string? problema = OrdiniInCartella.Problema(Ora(primo), Ora(primo).Lavori[0], _c.Archivio.Tutti);
            Assert.Equal(dueLavori ? $"«{Provvisorio}» è anche l'OdL di un altro intervento, ETR522-017 Cab1 (SR1250099): aprilo, poi con il pulsante dell'OdL nei «Dati» scegli quello di Cab1, anche se è questo" : null, problema);
            Assert.Equal(problema is null ? [] : new[] { problema }, AllegatiMail.Cerca(Ora(primo), Ora(primo).Lavori[0], _c.Work.Percorso, _c.Archivio.Tutti).Avvisi);
        }

        /// <summary>Dopo «Non salvato.» comincia una frase, anche quando l'errore è di Windows.</summary>
        [Fact]
        public async Task NonSalvato_LaFraseDopoCominciaConLaMaiuscola()
        {
            var i = Crea("A", ("1250031", "1"));
            Directory.CreateDirectory(Path.GetDirectoryName(_c.Treno(i))!);
            File.WriteAllText(_c.Treno(i), "al posto della cartella c'è un file");
            string testo = (await Compila(i)).First(e => e.Tono == TonoEsito.Errore).Testo;
            Assert.Matches(@"Non salvato\. [\p{Lu}«].*\.$", testo);
        }

        // ---------------------------------------------------------------- spostati e poi rimessi

        /// <summary>Un campo della DDC corretto: nella DDC di prova non c'è il ticket, e così le versioni si distinguono come quelle vere.</summary>
        private void DdcCorretta(Intervento i, string convoglio) => _c.Archivio.Modifica(i.Id, x => x with { Correzioni = new Dictionary<string, IReadOnlyDictionary<string, string>> { ["ddc/17"] = new Dictionary<string, string> { ["convoglio"] = convoglio } } });

        private Dictionary<string, string> Sposta(Intervento i, params string[] documenti)
        {
            var testi = documenti.ToDictionary(d => P(i, d), d => File.ReadAllText(P(i, d)));
            foreach (string f in testi.Keys) File.Delete(f);
            return testi;
        }

        private static void Rimetti(Dictionary<string, string> testi) { foreach (var (f, t) in testi) File.WriteAllText(f, t); }

        /// <summary>I nomi adesso sono del secondo, e il tecnico rimette i file del primo: anche in una versione di prima sono ancora del primo, e la mail del secondo si ferma.</summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task VersioneDelPrimo_NonFinisceNellaMailDelSecondo(bool rifatta)
        {
            var primo = Crea("A", ("1250031", "1"));
            await Compila(primo);
            var parte = Sposta(primo, "DDC", "Report");
            if (rifatta)
            {
                DdcCorretta(primo, "017 BIS");
                _c.Archivio.Modifica(primo.Id, x => x with { Descrizione = "A, CORRETTO" });
                await Compila(primo);
                Sposta(primo, "DDC", "Report");
            }
            var secondo = Crea("B", ("1250099", "1"));
            DdcCorretta(secondo, "017 DEL SECONDO");
            await Compila(secondo);
            Rimetti(parte);
            var (esiti, _) = await _c.PreparaMail(secondo);
            Assert.Empty(_c.Posta.Aperte);
            Assert.Equal(2, esiti.Count(e => e.Tono == TonoEsito.Errore && e.Testo.Contains("è già il documento di un altro intervento, ETR522-017 Cab1 (SR1250031)")));
        }

        /// <summary>Lasciato libero il posto, il primo si ricompila; rimessi i suoi file di prima, senza firma, non partono: si rifanno.</summary>
        [Fact]
        public async Task VersioneDiPrimaDelloStesso_NonPartePerFirmata()
        {
            var primo = Crea("A", ("1250031", "1"));
            await Compila(primo);
            var parte = Sposta(primo, "DDC", "Report");
            var secondo = Crea("B", ("1250099", "1"));
            DdcCorretta(secondo, "017 DEL SECONDO");
            await Compila(secondo);
            Sposta(secondo, "DDC", "Report");
            DdcCorretta(primo, "017 BIS");
            await Compila(primo);
            Rimetti(parte);
            var (_, daFirmare) = await _c.PreparaMail(primo);
            Assert.Equal([P(primo, "DDC")], daFirmare);
            Assert.Contains("017 BIS", File.ReadAllText(P(primo, "DDC")));
            Assert.Empty(_c.Posta.Aperte);
        }

        /// <summary>
        /// La copia firmata del primo, o una scansione che aveva preso, spostata per fare il secondo e poi rimessa: se la mail del primo è già partita è sua, e il secondo si
        /// ferma; altrimenti può essere del secondo, e la mail si prepara ma lo si dice.
        /// </summary>
        [Theory]
        [InlineData(false, false)]
        [InlineData(false, true)]
        [InlineData(true, false)]
        [InlineData(true, true)]
        public async Task FirmataDelPrimo_Rimessa_NonParteZittaConIlSecondo(bool scansione, bool spedito)
        {
            var primo = Crea("A", ("1250031", "1"));
            if (scansione) Directory.CreateDirectory(_c.Treno(primo)); else await Compila(primo);
            File.AppendAllText(P(primo, "DDC"), "\nfirma del primo");
            if (scansione) await Compila(primo);
            if (spedito) await _c.PreparaMail(primo);
            int prima = _c.Posta.Aperte.Count;
            Assert.Equal(spedito ? 1 : 0, prima);

            var secondo = Crea("B", ("1250099", "1"));
            var (esiti, _) = await _c.PreparaMail(secondo); // la vede, e dice di spostarla
            Assert.Contains(esiti, e => e.Tono == TonoEsito.Errore && e.Testo.StartsWith("DDC") && e.Testo.Contains("un altro intervento, ETR522-017 Cab1 (SR1250031)"));
            var parte = Sposta(primo, "DDC", "Report");
            await Compila(secondo);
            Rimetti(parte.Where(p => p.Key == P(primo, "DDC")).ToDictionary());
            (esiti, var daFirmare) = await _c.PreparaMail(secondo);
            Assert.Empty(daFirmare);
            bool ferma = esiti.Any(e => e.Tono == TonoEsito.Errore && e.Testo.StartsWith("DDC"));
            bool detto = esiti.Any(e => e.Tono == TonoEsito.Avviso && e.Testo.StartsWith("«DDC ") && e.Testo.Contains("Controlla che sia"));
            Assert.Equal((spedito || !scansione && ferma, ferma ? prima : prima + 1, !ferma), (ferma, _c.Posta.Aperte.Count, detto));
        }

        /// <summary>Lo stesso ticket in due giorni, e la data del primo corretta: il suo file firmato rimasto con il nome di prima si sposta. Non si dice di togliere il primo, che non è ancora partito.</summary>
        [Fact]
        public async Task FileRimastoIndietro_SiDiceDiSpostarlo()
        {
            var primo = Crea("A", ("1250031", "1"));
            await Compila(primo);
            Firma(P(primo, "DDC"));
            _c.Archivio.Modifica(primo.Id, x => x with { Giorno = x.Giorno.AddDays(-1) });
            await Compila(primo);
            var secondo = Crea("A", ("1250031", "1"));
            Assert.NotEqual(primo.Id, secondo.Id);
            var (esiti, _) = await _c.PreparaMail(secondo);
            Assert.EndsWith("è di un altro intervento per lo stesso lavoro, ETR522-017 Cab1 (SR1250031), che adesso ha documenti con un altro nome. Non è stato toccato: spostalo in un'altra cartella, o eliminalo se non serve più, "
                + "e riprova. Se invece è già la copia firmata di questo lavoro, spostala, compila, e poi rimettila con lo stesso nome.", Assert.Single(esiti, e => e.Tono == TonoEsito.Errore).Testo);
        }

        /// <summary>Due cabine, e i «Dati» cambiati con la domanda sulla firma a video: la mail non parte, nemmeno se intanto a una cabina è sparito il Report.</summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task DatiCambiatiDuranteLaDomanda_ConUnReportCheManca_NessunaMail(bool manca)
        {
            var i = Crea("PRIMA", ("1250031", "1"), ("1250032", "2"));
            Assert.NotEmpty((await _c.PreparaMail(i)).DaFirmare);
            _c.Archivio.Modifica(i.Id, x => x with { Descrizione = "DOPO" });
            if (manca) File.Delete(P(i, "Report"));
            Assert.Contains(await _c.Catena.MailAsync(i.Id, _ => { }, CancellationToken.None), e => e.Testo.Contains("cambiat"));
            Assert.Empty(_c.Posta.Aperte);
        }

        /// <summary>Un modulo per conto suo non prende il posto di un documento di un intervento, nemmeno se quello è tolto dall'elenco o adesso ha un altro nome: tornerebbe suo.</summary>
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task ModuloPerContoSuo_NemmenoSuUnDocumentoLasciatoIndietro(bool tolto)
        {
            var i = Crea("A", ("1250031", "1"));
            await Compila(i);
            string file = P(i, "DDC");
            if (tolto) _c.Archivio.Togli(i.Id); else _c.Archivio.Modifica(i.Id, x => x with { Giorno = x.Giorno.AddDays(1) });
            Assert.Equal($"è un documento dell'intervento ETR522-017 Cab1 (SR1250031){(tolto ? ", tolto dall'elenco" : string.Empty)}: scegli un altro nome.", _c.Catena.DocumentoDi(file));
            Assert.Null(_c.Catena.DocumentoDi(Path.Combine(Path.GetDirectoryName(file)!, "DDC di prova.pdf")));
        }

        /// <summary>Il Report firmato con i dati di prima, e la DDC ancora da firmare: il passo dopo dice tutte e due le cose, perché «Prepara mail» chiederà la firma.</summary>
        [Fact]
        public async Task ReportFirmatoConIDatiDiPrima_IlPassoDiceAncheLaDdcDaFirmare()
        {
            var i = Crea("A", ("1250031", "1"));
            await Compila(i);
            Firma(P(i, "Report"));
            _c.Archivio.Modifica(i.Id, x => x with { Descrizione = "CORRETTO" });
            string passo = StatoIntervento.Leggi(Ora(i), _c.Profilo, _c.Work.Percorso, _c.Archivio.ConTolti).ProssimoPasso(Ora(i));
            Assert.Contains($"Se va bene così, firma «{Path.GetFileName(P(i, "DDC"))}», poi premi «Prepara mail»", passo);
            Assert.Equal([P(i, "DDC")], (await _c.PreparaMail(i)).DaFirmare);
        }
    }
}
