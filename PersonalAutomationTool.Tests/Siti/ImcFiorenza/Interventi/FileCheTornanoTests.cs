using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using PersonalAutomationTool.Shell.Infrastruttura;
using PersonalAutomationTool.Shell.Siti;
using PersonalAutomationTool.Sites.ImcFiorenza.Documenti;
using PersonalAutomationTool.Sites.ImcFiorenza.Interventi;
using PersonalAutomationTool.Sites.ImcFiorenza.Posta;
using Xunit;

namespace PersonalAutomationTool.Tests.Siti.ImcFiorenza.Interventi
{
    /// <summary>
    /// Un file spostato e rimesso, magari quando il suo nome è di un altro intervento: si sa ancora di chi è e che versione è, e un dubbio resta un dubbio finché il tecnico non lo
    /// risolve. Nessuna mail parte zitta con il documento di un altro lavoro, con quello di prima o senza firma.
    /// </summary>
    public sealed class FileCheTornanoTests : IDisposable
    {
        private const string Sw = "ELO_ERTMS_BL3_02.02.B06 CR2";
        private readonly CantiereDiProva _c = new();
        public FileCheTornanoTests() => _c.Destinatari.SalvaQui(new DestinatariMail(["uno@example.com"], []));
        public void Dispose() => _c.Dispose();

        private Intervento Crea(string descrizione, params (string Ticket, string Cabina)[] lavori) =>
            _c.Archivio.Aggiungi(InterventoDiProva.Crea("1") with { Descrizione = descrizione, Lavori = [.. lavori.Select(l => new LavoroCabina(l.Ticket, "17", l.Cabina, Sw, "100001234567"))] });
        private Intervento Primo() => Crea("A", ("1250031", "1"));
        private Intervento Secondo() => Crea("B", ("1250099", "1"));
        private Intervento Ora(Intervento i) => _c.Archivio.Trova(i.Id)!;
        private Task<IReadOnlyList<VoceEsito>> Compila(Intervento i) => _c.Catena.DocumentiAsync(i.Id, _ => { }, CancellationToken.None);
        private DocumentoPrevisto Documento(Intervento i, string inizio) => DocumentiIntervento.Previsti(Ora(i), _c.Profilo).First(d => d.Nome.StartsWith(inizio, StringComparison.Ordinal));
        private string P(Intervento i, string inizio, int file = 0) => Path.Combine(_c.Work.Percorso, Documento(i, inizio).File[file]);
        private static void Firma(string file, string di = "") => File.AppendAllText(file, "\nfirma " + di);
        private static string Testi(IEnumerable<VoceEsito> esiti) => string.Join("\n  ", esiti.Select(e => $"{e.Tono}: {e.Testo}"));
        private void Guarda(Intervento i) => _c.Catena.Leggi(Ora(i)); // la pagina a video

        /// <summary>I «Dati» cambiano, e la dichiarazione va rifatta.</summary>
        private void Convoglio(Intervento i, string convoglio) =>
            _c.Archivio.Modifica(i.Id, x => x with { Correzioni = new Dictionary<string, IReadOnlyDictionary<string, string>> { ["ddc/17"] = new Dictionary<string, string> { ["convoglio"] = convoglio } } });

        /// <summary>Salva da «Correggi…» una dichiarazione senza firma.</summary>
        private void Correggi(Intervento i, string testo)
        {
            var d = Documento(i, "DDC");
            _c.Catena.Correggi(i.Id, d, new DocumentoGenerato(Encoding.UTF8.GetBytes(testo), null), new Dictionary<string, string> { ["convoglio"] = testo }, _c.Catena.Intoccabili(i.Id, d));
        }

        private Dictionary<string, string> Sposta(Intervento i, params string[] documenti)
        {
            var testi = documenti.ToDictionary(d => P(i, d), d => File.ReadAllText(P(i, d)));
            foreach (string f in testi.Keys) File.Delete(f);
            return testi;
        }

        private static void Rimetti(Dictionary<string, string> testi) { foreach (var (f, t) in testi) File.WriteAllText(f, t); }

        /// <summary>Prepara la mail, firmando ciò che va firmato.</summary>
        private async Task<IReadOnlyList<VoceEsito>> Spedisci(Intervento i, string firma)
        {
            var (esiti, daFirmare) = await _c.PreparaMail(i);
            foreach (string f in daFirmare) Firma(f, firma);
            return daFirmare.Count == 0 ? esiti : [.. esiti, .. (await _c.PreparaMail(i)).Esiti];
        }

        private string Allegata(int mail, string inizio) => File.ReadAllText(_c.Posta.Aperte[mail].Allegati.Single(a => Path.GetFileName(a).StartsWith(inizio, StringComparison.Ordinal)));
        private static void SiDice(IEnumerable<VoceEsito> esiti, string che) => Assert.True(esiti.Any(e => e.Tono != TonoEsito.Fatto && e.Testo.Contains(che)), $"non si dice «{che}»:\n  {Testi(esiti)}");

        /// <summary>
        /// La DDC firmata del primo è finita nella mail del secondo, con l'avviso. Il tecnico rifà quella del secondo e rimette la firmata per il primo: è ancora sua, che l'avesse
        /// firmata qui o presa come scansione.
        /// </summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task PresaConLAvviso_RestaDelPrimo(bool scansione)
        {
            var primo = Primo();
            if (scansione) Directory.CreateDirectory(_c.Treno(primo)); else await Compila(primo);
            Firma(P(primo, "DDC"), "del primo");
            if (scansione) await Compila(primo);
            Guarda(primo);
            var delPrimo = Sposta(primo, "DDC", "Report");

            var secondo = Secondo();
            Convoglio(secondo, "017 DEL SECONDO");
            await Compila(secondo);
            string ddc = P(secondo, "DDC");
            File.WriteAllText(ddc, delPrimo[ddc]);
            SiDice((await _c.PreparaMail(secondo)).Esiti, "ha lo stesso nome di un documento di ETR522-017 Cab1 (SR1250031), e può essere il suo");
            File.Delete(ddc);
            await Spedisci(secondo, "del secondo");
            Assert.EndsWith("firma del secondo", Allegata(^1, "DDC"));

            Sposta(secondo, "DDC", "Report");
            Rimetti(delPrimo);
            int prima = _c.Posta.Aperte.Count;
            await _c.PreparaMail(primo);
            Assert.Equal(prima + 1, _c.Posta.Aperte.Count);
            Assert.EndsWith("firma del primo", Allegata(^1, "DDC"));
        }

        private string Allegata(Index mail, string inizio) => Allegata(mail.GetOffset(_c.Posta.Aperte.Count), inizio);

        /// <summary>Il contrario: la scansione del secondo era finita nella mail del primo, già spedito, con l'avviso. Rimesso tutto a posto, è del secondo.</summary>
        [Fact]
        public async Task ScansioneFinitaNellaMailDelPrimo_RestaDelSecondo()
        {
            var primo = Primo();
            await Spedisci(primo, "del primo");
            var delPrimo = Sposta(primo, "DDC", "Report");
            var secondo = Secondo();
            string ddc = P(secondo, "DDC");
            File.WriteAllText(ddc, "scansione firmata del secondo");
            SiDice((await _c.PreparaMail(primo)).Esiti, "non è più quello di prima, che era già firmato");
            File.Delete(ddc);
            Rimetti(delPrimo);
            await _c.PreparaMail(primo);
            Sposta(primo, "DDC", "Report");
            await Compila(secondo);
            File.WriteAllText(ddc, "scansione firmata del secondo");
            int prima = _c.Posta.Aperte.Count;
            var (esiti, _) = await _c.PreparaMail(secondo);
            Assert.True(_c.Posta.Aperte.Count == prima + 1, Testi(esiti));
        }

        /// <summary>Cambiato il giorno, i documenti con il nome di prima si eliminano; ma le loro versioni non si dimenticano: una senza firma, rimessa, è ancora da firmare.</summary>
        [Fact]
        public async Task GiornoCambiatoERimesso_LaVersioneDiPrimaEAncoraDaFirmare()
        {
            var i = Primo();
            await Compila(i);
            var parte = Sposta(i, "DDC");
            Convoglio(i, "018");
            await Compila(i);
            foreach (int giorni in new[] { 1, -1 })
            {
                _c.Archivio.Modifica(i.Id, x => x with { Giorno = x.Giorno.AddDays(giorni) });
                await Compila(i);
            }
            Rimetti(parte);
            Assert.Single((await _c.PreparaMail(i)).DaFirmare);
            Assert.Empty(_c.Posta.Aperte);
        }

        /// <summary>Lo stesso, ma intanto quel nome è di un altro intervento: né i documenti senza firma del primo, né la sua dichiarazione già spedita, vanno zitti nella mail del secondo.</summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task GiornoCambiato_IDocumentiDelPrimo_NonVannoZittiConIlSecondo(bool spedito)
        {
            var primo = Primo();
            if (spedito) await Spedisci(primo, "del primo"); else await Compila(primo);
            var parte = spedito ? Sposta(primo, "DDC") : Sposta(primo, "DDC", "Report");
            if (spedito) Rimetti(parte);
            else _c.Archivio.Modifica(primo.Id, x => x with { Descrizione = "A CORRETTO" });
            Correggi(primo, "018");
            _c.Archivio.Modifica(primo.Id, x => x with { Giorno = x.Giorno.AddDays(1) });
            await Compila(primo);
            var secondo = Secondo();
            Convoglio(secondo, "017 DEL SECONDO");
            await Compila(secondo);
            Rimetti(parte);
            int prima = _c.Posta.Aperte.Count;
            var (esiti, _) = await _c.PreparaMail(secondo);
            if (_c.Posta.Aperte.Count > prima) SiDice(esiti, "Controlla che");
        }

        /// <summary>Il giorno era sbagliato, e alla DDC firmata il tecnico dà il nome nuovo per non firmarla ancora: dentro c'è la data di prima.</summary>
        [Fact]
        public async Task FirmataRinominata_SiDiceCheHaIDatiDiPrima()
        {
            var i = Primo();
            await Compila(i);
            string vecchia = P(i, "DDC");
            Firma(vecchia);
            await _c.PreparaMail(i);
            _c.Archivio.Modifica(i.Id, x => x with { Giorno = x.Giorno.AddDays(1) });
            SiDice(await Compila(i), "ha il nome di prima ed è firmato");
            File.Move(vecchia, P(i, "DDC"), overwrite: true);
            SiDice((await _c.PreparaMail(i)).Esiti, "è firmato con i dati di prima");
        }

        /// <summary>«Annulla» mentre si compila il documento dopo: gli avvisi di quel giro non si vedono, e al giro dopo si dicono ancora.</summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task AnnullatoDopoLAvviso_LoSiDiceAncora(bool delPrimo)
        {
            Dictionary<string, string> parte = [];
            if (delPrimo)
            {
                var primo = Primo();
                await Compila(primo);
                Firma(P(primo, "Report"));
                Guarda(primo);
                parte = Sposta(primo, "DDC", "Report");
            }
            var i = Secondo();
            if (delPrimo) await Compila(i);
            Directory.CreateDirectory(_c.Treno(i));
            File.WriteAllText(P(i, "Report"), delPrimo ? parte[P(i, "Report")] : "un Report di chissà quale lavoro");
            File.Delete(P(i, "DDC"));
            using var annulla = new CancellationTokenSource();
            _c.Ddc.Intanto = () => { _c.Ddc.Intanto = null; annulla.Cancel(); };
            await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await _c.Catena.DocumentiEMailAsync(i.Id, _ => { }, annulla.Token));
            var esiti = await Spedisci(i, "del secondo");
            Assert.Single(_c.Posta.Aperte);
            Assert.Contains(esiti, e => e.Testo.StartsWith("«Report") && e.Testo.Contains(delPrimo ? "può essere il suo" : "non risulta compilato per nessun intervento"));
        }

        /// <summary>Due cabine: al posto della DDC di Cab1 c'è quella firmata di un altro lavoro. Finché non è certa non si copia su Cab2, e tolta da Cab1 non torna da lì.</summary>
        [Fact]
        public async Task FirmataDiUnAltro_NonSiCopiaSullAltraCabina()
        {
            var primo = Primo();
            await Compila(primo);
            Firma(P(primo, "DDC"), "del primo");
            Guarda(primo);
            var delPrimo = Sposta(primo, "DDC", "Report");
            var due = Crea("B", ("1250098", "1"), ("1250099", "2"));
            Convoglio(due, "017 DEL SECONDO");
            await Compila(due);
            string cab1 = P(due, "DDC"), cab2 = P(due, "DDC", 1);
            File.WriteAllText(cab1, delPrimo[cab1]);
            var (esiti, daFirmare) = await _c.PreparaMail(due);
            Assert.Equal([cab2], daFirmare);
            Assert.Contains(esiti, e => e.Testo.StartsWith($"«{Path.GetFileName(cab1)}» ha lo stesso nome di un documento di ETR522-017 Cab1 (SR1250031)"));
            File.Delete(cab1);
            await Spedisci(due, "del secondo");
            Assert.Equal(2, _c.Posta.Aperte.Count);
            Assert.All(new[] { 0, 1 }, m => Assert.EndsWith("firma del secondo", Allegata(m, "DDC")));
        }

        /// <summary>Corretta tante volte, anche la prima versione si riconosce ancora.</summary>
        [Theory]
        [InlineData(25)]
        [InlineData(50)]
        public async Task TanteCorrezioni_LaPrimaVersioneEAncoraDaFirmare(int correzioni)
        {
            var i = Primo();
            await Compila(i);
            string ddc = P(i, "DDC"), prima = File.ReadAllText(ddc);
            for (int n = 1; n <= correzioni; n++) Correggi(i, $"ddc corretta {n}");
            File.WriteAllText(ddc, prima);
            Assert.Single((await _c.PreparaMail(i)).DaFirmare);
            Assert.Empty(_c.Posta.Aperte);
        }

        /// <summary>Una scansione mai vista che un altro programma tiene tutta per sé: che cosa sia non si può sapere, e la mail aspetta.</summary>
        [Fact]
        public async Task ScansioneMaiVista_InUso_LaMailAspetta()
        {
            var i = Primo();
            Directory.CreateDirectory(_c.Treno(i));
            File.WriteAllText(P(i, "DDC"), "scansione");
            using (new FileStream(P(i, "DDC"), FileMode.Open, FileAccess.Read, FileShare.None))
            {
                SiDice((await _c.PreparaMail(i)).Esiti, "è in uso in un altro programma");
                Assert.Empty(_c.Posta.Aperte);
            }
            await _c.PreparaMail(i);
            Assert.Single(_c.Posta.Aperte);
        }

        /// <summary>Rimessa la DDC di prima, la pagina dice che è da rifare. Firmata lo stesso, è quella di prima firmata: non passa per quella di adesso.</summary>
        [Fact]
        public async Task VersioneDiPrimaRimessaEFirmata_SiDiceCheHaIDatiDiPrima()
        {
            var i = Primo();
            await Compila(i);
            var parte = Sposta(i, "DDC");
            Convoglio(i, "018");
            await Compila(i);
            Rimetti(parte);
            StatoDocumento Ddc() => _c.Catena.Leggi(Ora(i)).Documenti.First(d => d.Documento.Nome.StartsWith("DDC")).Stato;
            Assert.Equal(StatoDocumento.Superato, Ddc());
            Firma(P(i, "DDC"));
            Assert.Equal(StatoDocumento.FirmatoSuperato, Ddc());
            SiDice((await _c.PreparaMail(i)).Esiti, "è firmato con i dati di prima");
        }

        /// <summary>Preparate le mail, la firma si rifà su Cab1: la copia di Cab2 ha ancora quella di prima, e si dice come cambiarla.</summary>
        [Fact]
        public async Task FirmaRifattaSuUnaCabina_SiDiceCheLAltraHaQuellaDiPrima()
        {
            var due = Crea("A", ("1250031", "1"), ("1250032", "2"));
            await Spedisci(due, "SBAGLIATA");
            string cab1 = P(due, "DDC"), cab2 = P(due, "DDC", 1);
            Assert.Equal(File.ReadAllText(cab1), File.ReadAllText(cab2));
            File.WriteAllText(cab1, File.ReadAllText(cab1).Replace("SBAGLIATA", "GIUSTA"));
            SiDice((await _c.PreparaMail(due)).Esiti, $"«{Path.GetFileName(cab2)}» è ancora quello di prima: se va cambiato anche lì, eliminalo e riprova.");
            File.Delete(cab2);
            await _c.PreparaMail(due);
            Assert.EndsWith("GIUSTA", File.ReadAllText(cab2));
        }

        /// <summary>La firmata lasciata nella cartella con il nome di prima si ricorda, che la pagina l'avesse vista o no: al posto di quella di un altro intervento, lo si dice.</summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task FirmataLasciataConIlNomeDiPrima_SiRicorda(bool vista)
        {
            var primo = Primo();
            await Compila(primo);
            Firma(P(primo, "DDC"), "del primo");
            if (vista) Guarda(primo);
            _c.Archivio.Modifica(primo.Id, x => x with { Giorno = x.Giorno.AddDays(1) });
            SiDice(await Compila(primo), "ha il nome di prima ed è firmato");
            var secondo = Secondo();
            var parte = Sposta(secondo, "DDC");
            await Compila(secondo);
            Rimetti(parte);
            SiDice((await _c.PreparaMail(secondo)).Esiti, "DDC");
        }

        /// <summary>La firma che la pagina ha visto è annotata, anche se l'intervento è tolto dall'elenco: tornata quando il nome è del secondo, si dice di chi può essere.</summary>
        [Theory]
        [InlineData("vista")]
        [InlineData("tolto")]
        [InlineData("due firme")]
        [InlineData("sostituita")]
        public async Task FirmataDelPrimo_TornataConIlSecondo_SiDice(string caso)
        {
            var primo = Primo();
            await Compila(primo);
            string ddc = P(primo, "DDC"), pulita = File.ReadAllText(ddc), firmata = pulita + "\nfirma uno";
            var parte = Sposta(primo, "Report");
            if (caso == "tolto") _c.Archivio.Togli(primo.Id);
            File.WriteAllText(ddc, firmata);
            if (caso == "sostituita") Correggi(primo, "ddc corretta");
            else _c.Catena.Leggi(caso == "tolto" ? Crea("C", ("1250088", "1")) : Ora(primo));
            if (caso == "due firme")
            {
                File.WriteAllText(ddc, pulita + "\nfirma due");
                Guarda(primo);
            }
            File.Delete(ddc);
            var secondo = Secondo();
            Convoglio(secondo, "017 DEL SECONDO");
            await Compila(secondo);
            File.WriteAllText(ddc, firmata);
            SiDice((await _c.PreparaMail(secondo)).Esiti, "DDC");
        }

        /// <summary>Chi firma e poi chiude il programma: la firma vista è già su disco.</summary>
        [Fact]
        public async Task FirmaVista_SiSalva()
        {
            var i = Primo();
            await Compila(i);
            Firma(P(i, "DDC"));
            Guarda(i);
            await _c.Archivio.FermaAsync();
            var riaperto = new ArchivioInterventi(_c.Sito, new EventBus(), (_, _) => { });
            Assert.NotNull(FileDocumento.Annotato(riaperto.Trova(i.Id)!, Documento(i, "DDC").File[0])!.Vista);
            await riaperto.FermaAsync();
        }

        /// <summary>La firmata del primo torna mentre il nome è del secondo, e si prepara la mail del primo: parte, ma lo si dice.</summary>
        [Fact]
        public async Task RimessiConIlNomeDelSecondo_IlPrimoLiRiprendeConLAvviso()
        {
            var primo = Primo();
            await Compila(primo);
            Firma(P(primo, "DDC"), "del primo");
            Guarda(primo);
            var parte = Sposta(primo, "DDC", "Report");
            var secondo = Secondo();
            Convoglio(secondo, "017 DEL SECONDO");
            await Compila(secondo);
            Rimetti(parte);
            var (esiti, _) = await _c.PreparaMail(primo);
            Assert.Single(_c.Posta.Aperte);
            Assert.Contains(esiti, e => e.Tono == TonoEsito.Avviso && e.Testo.Contains("ha lo stesso nome di un documento di"));
        }

        /// <summary>I documenti erano già tutti nella cartella: si prendono una volta. Una scansione già presa e poi sostituita si dice.</summary>
        [Fact]
        public async Task GiaPronti_SiPrendono_ESostituitiSiDice()
        {
            var i = Primo();
            Directory.CreateDirectory(_c.Treno(i));
            foreach (string d in new[] { "DDC", "Report" }) File.WriteAllText(P(i, d), "scansione " + d);
            Assert.True(_c.Catena.DaCompilare(Ora(i)));
            await Compila(i);
            Assert.False(_c.Catena.DaCompilare(Ora(i)));
            File.WriteAllText(P(i, "DDC"), "un'altra scansione");
            Assert.Contains(await Compila(i), e => e.Testo.StartsWith("«DDC ") && e.Testo.Contains("non è più quello di prima"));
        }

        /// <summary>Finito il lavoro, un file che c'era già non si ripete a ogni giro; ma uno mai visto si dice.</summary>
        [Fact]
        public async Task Finito_UnFileMaiVisto_SiDice()
        {
            var i = Primo();
            await Spedisci(i, "");
            _c.Archivio.Modifica(i.Id, x => x with { Giorno = x.Giorno.AddDays(1) });
            File.WriteAllText(P(i, "Report"), "un Report di chissà quale lavoro");
            Assert.True(Ora(i).Concluso);
            SiDice(await Compila(i), "era già nella cartella, e non risulta compilato per nessun intervento");
            Assert.DoesNotContain("era già nella cartella", Testi(await Compila(i)));
        }

        /// <summary>
        /// Fino alla 2.0.21 di un intervento tolto dall'elenco non restava niente: rifatto, i suoi documenti ci sono già, e che li ha compilati il programma non lo si sa più. Non si
        /// dice che non è stato lui.
        /// </summary>
        [Fact]
        public async Task ToltoConUnaVersioneDiPrima_NonSiDiceIlFalso()
        {
            var i = Primo();
            await Compila(i);
            _c.Archivio.Modifica(i.Id, x => x with { Generati = new Dictionary<string, DocumentoFatto>() });
            var esiti = await Compila(i);
            Assert.Equal(2, esiti.Count(e => e.Testo.EndsWith("era già nella cartella, e non risulta compilato per nessun intervento: si allega com'è. Controlla che sia firmato e di questo lavoro.", StringComparison.Ordinal)));
        }

        /// <summary>Finché può essere di un altro lavoro, la pagina non dà il documento per firmato e basta.</summary>
        [Fact]
        public async Task PuoEssereDiUnAltro_LoDiceAncheLoStato()
        {
            var primo = Primo();
            await Compila(primo);
            Firma(P(primo, "DDC"));
            Guarda(primo);
            var parte = Sposta(primo, "DDC");
            var secondo = Secondo();
            File.Delete(P(primo, "Report"));
            Convoglio(secondo, "017 DEL SECONDO");
            await Compila(secondo);
            Rimetti(parte);
            await Compila(secondo);
            var riga = _c.Catena.Leggi(Ora(secondo)).Documenti.First(d => d.Documento.Nome.StartsWith("DDC"));
            Assert.Equal(primo.Id, riga.GiaDi?.Id);
        }
    }
}
