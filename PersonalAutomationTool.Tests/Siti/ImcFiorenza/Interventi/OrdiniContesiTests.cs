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
    /// <summary>Lo stesso nome di OdL per due interventi: di chi è il file lo dice il tecnico, scegliendolo, e chi resta senza lo sa. Quello messo da parte resta di chi era.</summary>
    public sealed class OrdiniContesiTests : IDisposable
    {
        /// <summary>Il nome provvisorio fino alla 2.0.21: senza ticket, uguale per tutti gli interventi sulla stessa cabina.</summary>
        private const string DiPrima = "OdL ETR 522 (521-S1)-017 CAB1.pdf";
        private const string Giusto = "OdL N°=100001234567 ETR 522 (521-S1)-017 CAB1.pdf", DaParte = "OdL N°=100001234567 ETR 522 (521-S1)-017 CAB1 - precedente.pdf";
        private readonly CantiereDiProva _c = new();
        public OrdiniContesiTests() => _c.Destinatari.SalvaQui(new DestinatariMail(["uno@example.com"], []));
        public void Dispose() => _c.Dispose();
        private sealed class Niente : IDisposable { public void Dispose() { } }

        private Intervento Crea(string id, string ticket, string avviso, string? odl, int giorni = 0)
        {
            var i = _c.Archivio.Aggiungi(InterventoDiProva.Crea("1") with
            {
                Id = id, Descrizione = id, Giorno = InterventoDiProva.Giorno.AddDays(giorni), Lavori = [InterventoDiProva.Crea("1").Lavori[0] with { Ticket = ticket, Avviso = avviso, OrdineDiLavoro = odl }],
            });
            Directory.CreateDirectory(_c.Treno(i));
            return i;
        }

        private Intervento Ora(Intervento i) => _c.Archivio.Trova(i.Id)!;
        private string? Odl(Intervento i) => Ora(i).Lavori[0].OrdineDiLavoro;
        private string Nella(Intervento i, string nome) => Path.Combine(_c.Treno(i), nome);

        private async Task<IReadOnlyList<VoceEsito>> Spedisci(Intervento i)
        {
            var (esiti, daFirmare) = await _c.PreparaMail(i);
            foreach (string f in daFirmare) File.AppendAllText(f, "\nfirma");
            return daFirmare.Count == 0 ? esiti : (await _c.PreparaMail(i)).Esiti;
        }

        /// <summary>Prima gli interventi e i file, poi la pagina: appena aperta guarda che cosa c'è, e intanto non deve cambiare.</summary>
        private void ConLaPagina(Intervento scelto, Func<InterventiViewModel, Task> prova) => AmbienteWpfTest.Esegui(() =>
        {
            _c.ThreadPagina = Dispatcher.CurrentDispatcher;
            var vm = new InterventiViewModel(_c.Archivio, _c.Catena, _c.Gestione, () => [], f => _c.Cataloghi(f), _c.Work, _c.Profilo, _c.Bus, _ => new Niente(), _c.Anomalia,
                new DialoghiInterventi(_ => true, (_, _, _) => [], _ => null, (_, _) => { }));
            async Task Tutto()
            {
                vm.Scegli(scelto.Id);
                await prova(vm);
                await vm.FermaAsync();
            }
            var compito = Tutto();
            var attesa = new DispatcherFrame();
            _ = compito.ContinueWith(_ => attesa.Continue = false, TaskScheduler.Default);
            Dispatcher.PushFrame(attesa);
            compito.GetAwaiter().GetResult();
        });

        /// <summary>Scelto per il primo, il file è suo e prende il suo nome. Al secondo manca, e lo si dice subito e nella sua mail, che non porta quello del primo.</summary>
        [Fact]
        public void SceltoPerIlPrimo_AlSecondoManca()
        {
            var primo = Crea("PRIMO", "1250031", "100001234567", DiPrima);
            var secondo = Crea("SECONDO", "1250099", "100007654321", DiPrima, giorni: 1);
            File.WriteAllText(Nella(primo, DiPrima), "la scansione del primo");
            ConLaPagina(primo, async vm =>
            {
                await vm.AggiungiFileAsync([Nella(primo, DiPrima)], Ora(primo).Lavori);
                Assert.Equal((Giusto, null), (Odl(primo), Odl(secondo)));
                Assert.Equal([Giusto], _c.File(primo)); // spostato, non copiato
                Assert.Contains(vm.Esiti, e => e.Tono == TonoEsito.Avviso && e.Testo == $"«{DiPrima}» era anche l'OdL di ETR522-017 Cab1 (SR1250099): lì adesso manca, aggiungi il suo");
                Assert.Contains(await Spedisci(secondo), e => e.Testo.StartsWith("Manca l'OdL", StringComparison.Ordinal));
                Assert.DoesNotContain(Assert.Single(_c.Posta.Aperte).Allegati, a => Path.GetFileName(a).StartsWith("OdL", StringComparison.Ordinal));
            });
        }

        /// <summary>L'altro intervento è già finito, e la sua mail è partita con quel file, o ce l'ha fra gli allegati: gli resta. Questo ne ha una copia con il nome giusto.</summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void SceltoPerIlPrimo_AChiHaFinitoResta(bool fraGliAllegati)
        {
            var finito = Crea("FINITO", "1250099", "", fraGliAllegati ? null : DiPrima, giorni: -30);
            _c.Archivio.Modifica(finito.Id, x => fraGliAllegati ? x with { Allegati = [DiPrima] } : x with { Lavori = [x.Lavori[0] with { Bozza = new DateTime(2026, 11, 21) }] });
            var questo = Crea("QUESTO", "1250031", "100001234567", DiPrima);
            File.WriteAllText(Nella(questo, DiPrima), "scansione");
            ConLaPagina(questo, async vm =>
            {
                await vm.AggiungiFileAsync([Nella(questo, DiPrima)], Ora(questo).Lavori);
                Assert.Equal((Giusto, DiPrima), (Odl(questo), fraGliAllegati ? Assert.Single(Ora(finito).Allegati) : Odl(finito)));
                Assert.Equal(new[] { DiPrima, Giusto }.Order(StringComparer.Ordinal), _c.File(questo));
            });
        }

        /// <summary>Due interventi con lo stesso ticket hanno lo stesso ordine, e non se lo contendono: prende il nome giusto da solo. Con il ticket nel nome, nemmeno.</summary>
        [Theory]
        [InlineData(DiPrima)]
        [InlineData("OdL SR1250031 ETR 522 (521-S1)-017 CAB1.pdf")]
        public void StessoTicket_NonSiContende(string nome)
        {
            var primo = Crea("PRIMO", "1250031", "100001234567", nome);
            Crea("SECONDO", "1250031", "", nome, giorni: 1);
            File.WriteAllText(Nella(primo, nome), "ordine");
            _c.Catena.RinominaOrdini(primo.Id);
            Assert.Equal(Giusto, Odl(primo));
        }

        /// <summary>L'altro intervento, finito, si toglie dall'elenco: il file può essere ancora il suo, e si dice.</summary>
        [Fact]
        public async Task LAltroToltoDallElenco_SiDiceAncora()
        {
            var primo = Crea("PRIMO", "1250031", "", DiPrima);
            var secondo = Crea("SECONDO", "1250099", "100007654321", DiPrima, giorni: 1);
            File.WriteAllText(Nella(primo, DiPrima), "la scansione del primo");
            await _c.PreparaMail(primo);
            _c.Archivio.Togli(primo.Id);
            await _c.PreparaMail(secondo);
            Assert.Contains(await Spedisci(secondo), e => e.Tono == TonoEsito.Avviso && e.Testo.Contains("è anche l'OdL di un altro intervento, ETR522-017 Cab1 (SR1250031), tolto dall'elenco"));
        }

        /// <summary>Lo stesso avviso in due giorni: scritto nei «Dati» del secondo, il suo OdL prende il nome di quello del primo, che va da parte. Resta del primo, e va nella sua mail.</summary>
        [Fact]
        public async Task MessoDaParte_RestaDelPrimo()
        {
            const string DelSecondo = "OdL SR1250031 ETR 522 (521-S1)-017 CAB1.pdf";
            var primo = Crea("PRIMO", "1250031", "100001234567", Giusto);
            var secondo = Crea("SECONDO", "1250031", "", DelSecondo, giorni: 1);
            File.WriteAllText(Nella(primo, Giusto), "del primo giorno");
            File.WriteAllText(Nella(primo, DelSecondo), "del secondo giorno");
            _c.Archivio.Modifica(secondo.Id, x => x with { Lavori = [x.Lavori[0] with { Avviso = "100001234567" }] });
            _c.Catena.RinominaOrdini(secondo.Id);
            Assert.Equal((DaParte, Giusto), (Odl(primo), Odl(secondo)));
            await Spedisci(primo);
            Assert.Equal("del primo giorno", File.ReadAllText(Assert.Single(_c.Posta.Aperte).Allegati.Single(a => Path.GetFileName(a).StartsWith("OdL", StringComparison.Ordinal))));
        }

        /// <summary>Lo stesso, aggiungendo il file dalla pagina: si dice di chi era quello che c'era.</summary>
        [Fact]
        public void MessoDaParteDallaPagina_SiDiceDiChiE()
        {
            var primo = Crea("PRIMO", "1250031", "100001234567", Giusto);
            var secondo = Crea("SECONDO", "1250099", "100001234567", null, giorni: 1);
            File.WriteAllText(Nella(primo, Giusto), "del primo");
            string scansione = Path.Combine(_c.Sito, "Scan_2.pdf");
            File.WriteAllText(scansione, "del secondo");
            ConLaPagina(secondo, async vm =>
            {
                await vm.AggiungiFileAsync([scansione], Ora(secondo).Lavori);
                Assert.Equal((DaParte, Giusto), (Odl(primo), Odl(secondo)));
                Assert.Equal("del primo", File.ReadAllText(Nella(primo, DaParte)));
                Assert.Contains(vm.Esiti, e => e.Testo == $"Aveva lo stesso nome l'OdL di un altro intervento, ETR522-017 Cab1 (SR1250031): adesso il suo si chiama «{DaParte}»");
            });
        }
    }
}
