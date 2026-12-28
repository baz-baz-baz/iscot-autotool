using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Threading;
using PersonalAutomationTool.Shell.Siti;
using PersonalAutomationTool.Sites.ImcFiorenza.Interventi;
using PersonalAutomationTool.Sites.ImcFiorenza.Pagine;
using PersonalAutomationTool.Sites.ImcFiorenza.Posta;
using Xunit;

namespace PersonalAutomationTool.Tests.Siti.ImcFiorenza.Interventi
{
    /// <summary>La pagina «Interventi» quando le cose si accavallano: un lavoro in corso e un file lasciato sulla pagina, due interventi con gli stessi file.</summary>
    public sealed class InterventiFileTests : IDisposable
    {
        private const string Odl1 = "OdL N°=100001234567 ETR 522 (521-S1)-017 CAB1.pdf";
        private readonly CantiereDiProva _c = new();
        private Func<string, bool> _conferma = _ => true;
        public void Dispose() => _c.Dispose();
        private sealed class Niente : IDisposable { public void Dispose() { } }

        private InterventiViewModel Pagina()
        {
            _c.ThreadPagina = Dispatcher.CurrentDispatcher;
            return new(_c.Archivio, _c.Catena, _c.Gestione, () => [], f => _c.Cataloghi(f), _c.Work, _c.Profilo, _c.Bus, _ => new Niente(), _c.Anomalia,
                new DialoghiInterventi(d => _conferma(d), (_, _, _) => [], _ => null, (_, _) => { }));
        }

        private static void SulThreadWpf(Func<Task> prova) => AmbienteWpfTest.Esegui(() =>
        {
            var compito = prova();
            var attesa = new DispatcherFrame();
            _ = compito.ContinueWith(_ => attesa.Continue = false, TaskScheduler.Default);
            Dispatcher.PushFrame(attesa);
            compito.GetAwaiter().GetResult();
        });

        private static string Testi(InterventiViewModel vm) => string.Join(" | ", vm.Esiti.Select(e => $"{e.Tono}: {e.Testo}"));
        private static string Riga(InterventiViewModel vm, string inizio) => vm.Dettaglio!.Passi.Single(p => p.Titolo.StartsWith(inizio, StringComparison.Ordinal)).Stato;

        private string Fuori(string nome)
        {
            string file = Path.Combine(_c.Sito, nome);
            File.WriteAllText(file, nome);
            return file;
        }

        /// <summary>Un lavoro su A, intanto un file lasciato su B, e si torna ad A: il resoconto di A non parla di B.</summary>
        [Fact]
        public void IlResocontoNonParlaDiUnAltroIntervento() => SulThreadWpf(async () =>
        {
            var a = _c.Comincia("1");
            var b = _c.Comincia("2");
            var vm = Pagina();
            vm.Scegli(a.Id);
            var via = new TaskCompletionSource();
            var lavoro = vm.EseguiAsync("prova", async (_, _, _) => { await via.Task; return [new(TonoEsito.Fatto, "finito A")]; });
            vm.Scegli(b.Id);
            await vm.AggiungiFileAsync([Fuori("collaudo di B.pdf")]);
            Assert.Contains("collaudo di B", Testi(vm));
            vm.Scegli(a.Id);
            via.SetResult();
            await lavoro;
            Assert.Equal("Fatto: finito A", Testi(vm));
            await vm.FermaAsync();
        });

        /// <summary>L'altro verso: la domanda sull'avviso è a video quando il lavoro finisce. Si leggono tutti e due i resoconti.</summary>
        [Fact]
        public void IlLavoroFinisceMentreSiChiedeDelFile_SiLeggonoTuttiEDue() => SulThreadWpf(async () =>
        {
            _c.Comincia("1");
            var vm = Pagina();
            var via = new TaskCompletionSource();
            var lavoro = vm.EseguiAsync("prova", async (_, _, _) => { await via.Task; return [new(TonoEsito.Errore, "DDC non compilata")]; });
            _conferma = _ => // una finestra di Windows: intanto il programma va avanti
            {
                via.SetResult();
                var fine = DateTime.Now.AddSeconds(5);
                while (vm.InCorso && DateTime.Now < fine) Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
                return false;
            };
            await vm.AggiungiFileAsync([Fuori("OdL N°=100007654321 ETR 522 (521-S1)-017 CAB1.pdf")]);
            await lavoro;
            Assert.Contains("OdL di Cab1", Testi(vm));
            Assert.Contains("DDC non compilata", Testi(vm));
            await vm.FermaAsync();
        });

        /// <summary>Occupato è l'OdL di prima, che va messo da parte; il file scelto è libero. Si dice di chiudere quello giusto, e resta tutto com'era.</summary>
        [Fact]
        public void OccupatoEQuelloDiPrima_SiNominaQuello() => SulThreadWpf(async () =>
        {
            var i = _c.Comincia("1");
            var vm = Pagina();
            string prima = Path.Combine(_c.Treno(i), Odl1);
            File.WriteAllText(prima, "quello di prima");
            _c.Archivio.Modifica(i.Id, x => x with { Lavori = [x.Lavori[0] with { OrdineDiLavoro = Odl1 }] });
            using (new FileStream(prima, FileMode.Open, FileAccess.Read, FileShare.Read))
                await vm.AggiungiFileAsync([Fuori("Scan_0008.pdf")], _c.Archivio.Trova(i.Id)!.Lavori);
            Assert.Equal($"Errore: «Scan_0008.pdf» non aggiunto: «{Odl1}» è in uso in un altro programma. Chiudilo e riprova", Testi(vm));
            Assert.Equal("quello di prima", File.ReadAllText(prima));
            Assert.Equal([Odl1], _c.File(i).Where(f => f.StartsWith("OdL", StringComparison.Ordinal) || f.EndsWith(".tmp", StringComparison.Ordinal)));
            await vm.FermaAsync();
        });

        /// <summary>Un intervento per cabina, stesso treno: per Cab2 si sceglie dalla cartella l'OdL che è già dell'altro intervento. Gli resta.</summary>
        [Fact]
        public void OdlDiUnAltroIntervento_GliResta() => SulThreadWpf(async () =>
        {
            var a = _c.Comincia("1");
            string suo = Path.Combine(_c.Treno(a), Odl1);
            File.WriteAllText(suo, "odl");
            _c.Archivio.Modifica(a.Id, x => x with { Lavori = [x.Lavori[0] with { OrdineDiLavoro = Odl1 }] });
            var b = _c.Comincia("2");
            var vm = Pagina();
            vm.Scegli(b.Id);
            await vm.AggiungiFileAsync([suo], _c.Archivio.Trova(b.Id)!.Lavori);
            Assert.True(File.Exists(suo));
            Assert.NotNull(_c.Archivio.Trova(b.Id)!.Lavori[0].OrdineDiLavoro);
            Assert.NotEqual(Odl1, _c.Archivio.Trova(b.Id)!.Lavori[0].OrdineDiLavoro);
            await vm.FermaAsync();
        });

        /// <summary>«Nuovo intervento» rifatto uguale con l'OdL di un altro avviso: l'intervento c'era già e non lo prende. Lo si dice, e si dice come fare.</summary>
        [Fact]
        public void RicreatoConUnOdlDiUnAltroAvviso_LoSiDice() => SulThreadWpf(async () =>
        {
            const string Altro = "OdL N°=100007654321 ETR 522 (521-S1)-017 CAB1.pdf";
            var i = _c.Comincia("1");
            string avviso = _c.Archivio.Modifica(i.Id, x => x with { Lavori = [x.Lavori[0] with { Avviso = "100001234567" }] })!.Lavori[0].Avviso;
            var vm = Pagina();
            var ancora = InterventoDiProva.Crea("1");
            vm.Comincia(ancora with { Lavori = [ancora.Lavori[0] with { Avviso = "100007654321", OrdineDiLavoro = Altro }] }, "Le cartelle c'erano già.");
            Assert.Equal(i.Id, vm.Dettaglio!.Id);
            Assert.Equal($"Fatto: Le cartelle c'erano già. | Avviso: L'intervento c'era già, e «{Altro}» non è stato preso: per Cab1 c'è già l'avviso {avviso}. Se è quello giusto, sceglilo con il pulsante dell'OdL nei «Dati».", Testi(vm));
            await vm.FermaAsync();
        });

        /// <summary>Il primo è spedito e i suoi file spostati, come ha detto il programma; il secondo ha i suoi. Aprendo il primo la pagina non dice di spostarli.</summary>
        [Fact]
        public void PrimoSpedito_LaPaginaNonDiceDiSpostareIFileDelSecondo() => SulThreadWpf(async () =>
        {
            _c.Destinatari.SalvaQui(new DestinatariMail(["uno@example.com"], []));
            var primo = _c.Comincia("1");
            await _c.PreparaMail(primo);
            _c.Firma(primo);
            await _c.PreparaMail(primo);
            string parte = Directory.CreateDirectory(Path.Combine(_c.Work.Percorso, "già inviati")).FullName;
            foreach (string f in Directory.GetFiles(_c.Treno(primo), "*.pdf")) File.Move(f, Path.Combine(parte, Path.GetFileName(f)));
            var x = InterventoDiProva.Crea("1");
            var secondo = _c.Archivio.Aggiungi(x with { Descrizione = "SECONDO", Lavori = [x.Lavori[0] with { Ticket = "1250099" }] });
            await _c.Catena.DocumentiAsync(secondo.Id, _ => { }, default);
            var vm = Pagina();
            vm.Scegli(primo.Id);
            await vm.AggiornaStatoAsync();
            Assert.Equal(("completi", "nella cartella adesso c'è il file di un altro intervento", "Controlla le mail in Outlook e inviale."), (vm.Dettaglio!.Schede[0].Stato, Riga(vm, "DDC"), vm.Dettaglio.ProssimoPasso));
            await vm.FermaAsync();
        });

        /// <summary>Manca una delle due DDC: prima delle mail si rifà da sola, dopo no, e la pagina dice come stanno le cose.</summary>
        [Fact]
        public void MancaUnaDdc_LaPaginaDiceSeSiRifaDaSola() => SulThreadWpf(async () =>
        {
            _c.Destinatari.SalvaQui(new DestinatariMail(["uno@example.com"], []));
            var i = _c.Comincia("1", "2");
            await _c.PreparaMail(i);
            _c.Firma(i);
            var vm = Pagina();
            string manca = Path.Combine(_c.Treno(i), NomiFiorenza.Ddc(i, i.Lavori[1]));
            File.Delete(manca);
            await vm.AggiornaStatoAsync();
            Assert.EndsWith("si rifà da solo", Riga(vm, "DDC"));
            await _c.PreparaMail(i);
            Assert.True(_c.Archivio.Trova(i.Id)!.Concluso && File.Exists(manca));
            File.Delete(manca);
            await vm.AggiornaStatoAsync();
            Assert.EndsWith("se serve, premi di nuovo «Prepara mail»", Riga(vm, "DDC"));
            await vm.FermaAsync();
        });

        /// <summary>Due ticket aperti sulla stessa cabina, tutti e due senza avviso, ognuno con la sua scansione: scritto l'avviso del primo, il suo OdL è ancora il suo.</summary>
        [Theory]
        [InlineData(0)]
        [InlineData(30)]
        public void DueOdlSenzaAvviso_OgnunoTieneIlSuo(int giorni) => SulThreadWpf(async () =>
        {
            var x = InterventoDiProva.Crea("1");
            var primo = _c.Comincia("1");
            _c.Archivio.Modifica(primo.Id, a => a with { Lavori = [a.Lavori[0] with { Avviso = "" }] });
            var secondo = _c.Archivio.Aggiungi(x with { Giorno = x.Giorno.AddDays(giorni), Lavori = [x.Lavori[0] with { Ticket = "1250099", Avviso = "" }] });
            var vm = Pagina();
            foreach (var (i, nome) in new[] { (primo, "Scan_1.pdf"), (secondo, "Scan_2.pdf") })
            {
                vm.Scegli(i.Id);
                await vm.AggiungiFileAsync([Fuori(nome)], _c.Archivio.Trova(i.Id)!.Lavori);
            }
            string Odl(Intervento i) => _c.Archivio.Trova(i.Id)!.Lavori[0].OrdineDiLavoro!;
            string Contenuto(Intervento i) => File.ReadAllText(Path.Combine(_c.Treno(i), Odl(i)));
            Assert.Equal(("OdL SR1250031 ETR 522 (521-S1)-017 CAB1.pdf", "OdL SR1250099 ETR 522 (521-S1)-017 CAB1.pdf"), (Odl(primo), Odl(secondo)));
            vm.Scegli(primo.Id);
            vm.Dettaglio!.Ordini[0].Avviso = "100001234567";
            Assert.True(await Attesa.FinoA(() => Odl(primo) == Odl1));
            Assert.Equal(("Scan_1.pdf", "Scan_2.pdf"), (Contenuto(primo), Contenuto(secondo)));
            await vm.FermaAsync();
        });

        /// <summary>Un archivio di prima: due interventi hanno lo stesso OdL provvisorio, senza ticket. Il primo che prende il nome giusto non lo toglie all'altro.</summary>
        [Fact]
        public void OdlProvvisorioDiDueInterventi_NonSiToglieAllAltro() => SulThreadWpf(async () =>
        {
            const string DiPrima = "OdL ETR 522 (521-S1)-017 CAB1.pdf";
            var x = InterventoDiProva.Crea("1");
            var primo = _c.Comincia("1");
            var secondo = _c.Archivio.Aggiungi(x with { Giorno = x.Giorno.AddDays(30), Lavori = [x.Lavori[0] with { Ticket = "1250099" }] });
            File.WriteAllText(Path.Combine(_c.Treno(primo), DiPrima), "scansione");
            foreach (var i in new[] { primo, secondo }) _c.Archivio.Modifica(i.Id, a => a with { Lavori = [a.Lavori[0] with { OrdineDiLavoro = DiPrima }] });
            var vm = Pagina();
            vm.Scegli(primo.Id);
            vm.Dettaglio!.Ordini[0].Avviso = "100001234567";
            Assert.True(await Attesa.FinoA(() => _c.Archivio.Trova(primo.Id)!.Lavori[0].OrdineDiLavoro == Odl1));
            Assert.True(File.Exists(Path.Combine(_c.Treno(secondo), _c.Archivio.Trova(secondo.Id)!.Lavori[0].OrdineDiLavoro!)));
            await vm.FermaAsync();
        });

        /// <summary>L'avviso arriva dopo la firma, al tecnico va bene così e la mail parte: l'intervento è finito, e i «Dati» non restano rossi.</summary>
        [Fact]
        public void SpeditoConLaFirmaDiPrima_NonRestaRosso() => SulThreadWpf(async () =>
        {
            _c.Destinatari.SalvaQui(new DestinatariMail(["uno@example.com"], []));
            var i = _c.Comincia("1");
            await _c.Catena.DocumentiAsync(i.Id, _ => { }, default);
            _c.Firma(i);
            _c.Archivio.Modifica(i.Id, x => x with { Correzioni = new Dictionary<string, IReadOnlyDictionary<string, string>> { ["ddc/17"] = new Dictionary<string, string> { ["convoglio"] = "018" } } });
            var vm = Pagina();
            await vm.AggiornaStatoAsync();
            Assert.Equal((LivelloStato.Errore, true), (vm.Dettaglio!.Schede[0].Livello, Riga(vm, "DDC").StartsWith("firmata con i dati di prima", StringComparison.Ordinal)));
            await _c.PreparaMail(i);
            Assert.True(_c.Archivio.Trova(i.Id)!.Concluso);
            await vm.AggiornaStatoAsync();
            Assert.Equal((LivelloStato.Ok, true), (vm.Dettaglio!.Schede[0].Livello, Riga(vm, "DDC").StartsWith("firmata con i dati di prima", StringComparison.Ordinal)));
            await vm.FermaAsync();
        });

        /// <summary>Con due cabine la domanda dice quale DDC manca: l'altra può essere già firmata.</summary>
        [Fact]
        public void DomandaSullaFirma_DiceQualeDdc() => SulThreadWpf(async () =>
        {
            _c.Destinatari.SalvaQui(new DestinatariMail(["uno@example.com"], []));
            var i = _c.Comincia("1", "2");
            File.WriteAllText(Path.Combine(_c.Treno(i), NomiFiorenza.Ddc(i, i.Lavori[0])), "scansione firmata");
            string? domanda = null;
            _conferma = d => { domanda = d; return false; };
            var vm = Pagina();
            vm.MailCommand.Execute(null);
            Assert.True(await Attesa.FinoA(() => !vm.InCorso && domanda is not null));
            Assert.StartsWith($"«{NomiFiorenza.Ddc(i, i.Lavori[1])}» non è ancora firmata. Preparare lo stesso la mail?", domanda);
            Assert.Empty(_c.Posta.Aperte);
            await vm.FermaAsync();
        });
    }
}
