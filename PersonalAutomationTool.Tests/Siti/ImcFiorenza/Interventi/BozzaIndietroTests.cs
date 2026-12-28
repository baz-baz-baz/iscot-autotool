using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using PersonalAutomationTool.Shell.Infrastruttura;
using PersonalAutomationTool.Shell.Siti;
using PersonalAutomationTool.Sites.ImcFiorenza;
using PersonalAutomationTool.Sites.ImcFiorenza.Documenti;
using PersonalAutomationTool.Sites.ImcFiorenza.Interventi;
using PersonalAutomationTool.Sites.ImcFiorenza.Pagine;
using PersonalAutomationTool.Sites.ImcFiorenza.Posta;
using Xunit;

namespace PersonalAutomationTool.Tests.Siti.ImcFiorenza.Interventi
{
    /// <summary>
    /// La mail aperta in Outlook ha una copia dei documenti e dei dati di quel momento: se poi cambiano, la pagina e l'elenco non dicono «inviala» ma di prepararla di nuovo. E
    /// quando non è cambiato niente, non lo dicono.
    /// </summary>
    public sealed class BozzaIndietroTests : IDisposable
    {
        private const string Odl1 = "OdL N°=100001234567 ETR 522 (521-S1)-017 CAB1.pdf", Invia = "Controlla le mail in Outlook e inviale.";
        private readonly CantiereDiProva _c = new();
        private bool _risposta = true;

        public BozzaIndietroTests() => _c.Destinatari.SalvaQui(new DestinatariMail(["uno@example.com"], []));
        public void Dispose() => _c.Dispose();
        private sealed class Niente : IDisposable { public void Dispose() { } }

        private InterventiViewModel Pagina()
        {
            _c.ThreadPagina = Dispatcher.CurrentDispatcher;
            return new(_c.Archivio, _c.Catena, _c.Gestione, () => [], f => _c.Cataloghi(f), _c.Work, _c.Profilo, _c.Bus, _ => new Niente(), _c.Anomalia,
                new DialoghiInterventi(_ => _risposta, (_, _, _) => [], _ => null, (_, _) => { }));
        }

        private static void SulThreadWpf(Func<Task> prova) => AmbienteWpfTest.Esegui(() =>
        {
            var compito = prova();
            var attesa = new DispatcherFrame();
            _ = compito.ContinueWith(_ => attesa.Continue = false, TaskScheduler.Default);
            Dispatcher.PushFrame(attesa);
            compito.GetAwaiter().GetResult();
        });

        private static string Riga(InterventiViewModel vm, string inizio) => vm.Dettaglio!.Passi.Single(p => p.Titolo.StartsWith(inizio, StringComparison.Ordinal)).Stato;
        private Intervento Ora(Intervento i) => _c.Archivio.Trova(i.Id)!;
        private string P(Intervento i, string inizio) => Path.Combine(_c.Work.Percorso, DocumentiIntervento.Previsti(Ora(i), _c.Profilo).First(d => d.Nome.StartsWith(inizio, StringComparison.Ordinal)).File[0]);

        private static LivelloStato Mail(InterventiViewModel vm, string cabina) => vm.Dettaglio!.PassiEmail.Single(p => p.Titolo.EndsWith(cabina, StringComparison.Ordinal)).Livello;

        /// <summary>Lasciati i «Dati», firmata la DDC, preparata la mail: finito.</summary>
        private async Task<(Intervento, InterventiViewModel)> Spedito(bool firmata = true, params string[] cabine)
        {
            var i = _c.Comincia(cabine.Length == 0 ? ["1"] : cabine);
            var vm = Pagina();
            await _c.Catena.DocumentiAsync(i.Id, _ => { }, default);
            if (firmata) _c.Firma(i);
            await PreparaAsync(vm);
            Assert.Equal((i.Lavori.Count, Invia), (_c.Posta.Aperte.Count, vm.Dettaglio!.ProssimoPasso));
            if (cabine.Length == 0) Controlla(vm, indietro: false);
            return (i, vm);
        }

        /// <summary>Un file che arriva dal computer.</summary>
        private string Scansione(string nome, string testo)
        {
            string file = Path.Combine(_c.Sito, nome);
            File.WriteAllText(file, testo);
            return file;
        }

        private static async Task PreparaAsync(InterventiViewModel vm)
        {
            vm.MailCommand.Execute(null);
            Assert.True(await Attesa.FinoA(() => !vm.InCorso));
            await vm.AggiornaStatoAsync();
        }

        /// <summary>Lascia i «Dati», e aspetta che i documenti siano rifatti.</summary>
        private async Task LasciaIDati(InterventiViewModel vm, Func<bool> rifatti)
        {
            vm.ApriSchedaCommand.Execute(vm.Dettaglio!.Schede.Single(s => s.Scheda == SchedaIntervento.Email));
            Assert.True(await Attesa.FinoA(() => !vm.InCorso && rifatti()));
            await vm.AggiornaStatoAsync();
        }

        private static void Controlla(InterventiViewModel vm, bool indietro)
        {
            var scheda = vm.Dettaglio!.Schede.Single(s => s.Scheda == SchedaIntervento.Email);
            Assert.Equal(indietro ? (LivelloStato.Attenzione, "da ricontrollare") : (LivelloStato.Ok, "in Outlook"), (scheda.Livello, scheda.Stato));
            Assert.Equal(indietro ? "Mail da ricontrollare" : "Completato", vm.Elenco.Single(v => v.Id == vm.Dettaglio.Id).Stato);
            Assert.Equal(indietro, Riga(vm, "Mail").EndsWith(", ma dati o documenti sono cambiati dopo", StringComparison.Ordinal));
            if (indietro)
                Assert.Equal("Dati o documenti sono cambiati dopo aver preparato la mail: se non è ancora partita, chiudi la bozza in Outlook e premi di nuovo «Prepara mail» nella scheda «Email».", vm.Dettaglio.ProssimoPasso);
            else Assert.Equal(Invia, vm.Dettaglio.ProssimoPasso);
        }

        /// <summary>Preparata lo stesso senza firma, e firmata dopo: la bozza ha ancora quella senza firma. Rifatta la mail, è a posto.</summary>
        [Fact]
        public void FirmataDopo_LoSiDice_ERifacendoLaMailPassa() => SulThreadWpf(async () =>
        {
            var (i, vm) = await Spedito(firmata: false);
            _c.Firma(i);
            await vm.AggiornaStatoAsync();
            Assert.Equal("firmata", Riga(vm, "DDC"));
            Controlla(vm, indietro: true);
            await PreparaAsync(vm);
            Assert.Equal(2, _c.Posta.Aperte.Count);
            Controlla(vm, indietro: false);
            await vm.FermaAsync();
        });

        /// <summary>I «Dati» cambiati dopo la mail: i documenti si rifanno, e la bozza no. Rimessi com'erano, i documenti si rifanno ancora e la bozza va bene di nuovo.</summary>
        [Fact]
        public void DatiCambiatiDopo_ERimessi() => SulThreadWpf(async () =>
        {
            var (i, vm) = await Spedito();
            string descrizione = vm.Dettaglio!.Descrizione, report = P(i, "Report");
            foreach (var (testo, indietro) in new[] { ("CORRETTA", true), (descrizione, false) })
            {
                vm.Scheda = SchedaIntervento.Dati;
                vm.Dettaglio!.Descrizione = testo;
                await LasciaIDati(vm, () => File.ReadAllText(report).Contains(testo, StringComparison.OrdinalIgnoreCase));
                Assert.Equal("compilato", Riga(vm, "Report"));
                Controlla(vm, indietro);
            }
            await vm.FermaAsync();
        });

        /// <summary>L'OdL arrivato dopo non è nella bozza. Anche da un altro intervento l'elenco lo dice, e chiudendo e riaprendo il programma.</summary>
        [Fact]
        public void OdlAggiuntoDopo_LoDiceAncheLElenco() => SulThreadWpf(async () =>
        {
            var (i, vm) = await Spedito();
            string odl = Path.Combine(_c.Sito, "Scan_1.pdf");
            File.WriteAllText(odl, "ordine");
            await vm.AggiungiFileAsync([odl], Ora(i).Lavori);
            Assert.Equal(Odl1, Ora(i).Lavori[0].OrdineDiLavoro);
            await vm.AggiornaStatoAsync();
            Controlla(vm, indietro: true);
            await _c.Archivio.FermaAsync();
            var riaperto = new ArchivioInterventi(_c.Sito, new EventBus(), (_, _) => { });
            Assert.Equal((LivelloStato.Attenzione, "Mail da ricontrollare"), FaseIntervento.Di(riaperto.Trova(i.Id)!) is var fase ? (fase.Livello, fase.Testo) : default);
            await riaperto.FermaAsync();
            await vm.FermaAsync();
        });

        /// <summary>A lavoro finito i file si mettono via, si guardano, o si preparano le mail di prima della 2.0.22, che non ricordano che cosa hanno: niente da dire.</summary>
        [Theory]
        [InlineData("spostati")]
        [InlineData("aperta altrove")]
        [InlineData("archivio di prima")]
        public void NullaDaDire(string caso) => SulThreadWpf(async () =>
        {
            var (i, vm) = await Spedito();
            FileStream? aperta = null;
            if (caso == "spostati") foreach (string d in new[] { "DDC", "Report" }) File.Move(P(i, d), Path.Combine(_c.Sito, d));
            else if (caso == "aperta altrove") aperta = new FileStream(P(i, "DDC"), FileMode.Open, FileAccess.Read, FileShare.None);
            else
            {
                _c.Archivio.Modifica(i.Id, x => x with { Lavori = [x.Lavori[0] with { NellaBozza = null }] });
                File.AppendAllText(P(i, "DDC"), "\nritoccata");
            }
            using (aperta) await vm.AggiornaStatoAsync();
            Assert.False(Ora(i).Lavori[0].BozzaIndietro);
            Assert.Equal("Completato", vm.Elenco.Single().Stato);
            await vm.FermaAsync();
        });

        /// <summary>Due cabine, e le mail preparate senza firma: firmata la DDC di una, l'altra ne prende una copia. Tutte e due le bozze hanno quella senza firma.</summary>
        [Fact]
        public void DueCabine_FirmataUnaDopo_SonoIndietroTutteEDue() => SulThreadWpf(async () =>
        {
            var (i, vm) = await Spedito(false, "1", "2");
            _c.Firma(i);
            await vm.AggiornaStatoAsync();
            Assert.Equal((LivelloStato.Attenzione, LivelloStato.Attenzione), (Mail(vm, "Cab1"), Mail(vm, "Cab2")));
            Assert.Equal("Dati o documenti sono cambiati dopo aver preparato le mail: se non sono ancora partite, chiudi le bozze in Outlook e premi di nuovo «Prepara mail» nella scheda «Email».", vm.Dettaglio!.ProssimoPasso);
            await PreparaAsync(vm);
            Assert.Equal((4, Invia), (_c.Posta.Aperte.Count, vm.Dettaglio.ProssimoPasso));
            await vm.FermaAsync();
        });

        /// <summary>Di due mail una sola è rimasta indietro: si riapre quella, e dell'altra non ne restano due uguali. Se non lo è nessuna, si riaprono tutte.</summary>
        [Fact]
        public void DueMail_UnaSolaIndietro_SiRiapreQuella() => SulThreadWpf(async () =>
        {
            var (i, vm) = await Spedito(true, "1", "2");
            await vm.AggiungiFileAsync([Scansione("Scan_2.pdf", "ordine di Cab2")], [Ora(i).Lavori[1]]);
            await vm.AggiornaStatoAsync();
            Assert.Equal((LivelloStato.Ok, LivelloStato.Attenzione), (Mail(vm, "Cab1"), Mail(vm, "Cab2")));
            Assert.StartsWith("Dati o documenti sono cambiati dopo aver preparato la mail di Cab2: se non è ancora partita, chiudi la bozza", vm.Dettaglio!.ProssimoPasso);
            await PreparaAsync(vm);
            Assert.Equal(3, _c.Posta.Aperte.Count);
            Assert.Contains(_c.Posta.Aperte[2].Allegati, a => Path.GetFileName(a).StartsWith("OdL", StringComparison.Ordinal));
            Assert.Contains(vm.Esiti, e => e.Testo == "Mail di Cab2 pronta in Outlook: controllala e inviala. Se c'è ancora la bozza di prima, chiudila");
            Assert.Contains(vm.Esiti, e => e.Testo == "La mail di Cab1 non è cambiata, e non si è riaperta: se ti serve, premi di nuovo «Prepara mail»");
            await PreparaAsync(vm);
            Assert.Equal(5, _c.Posta.Aperte.Count);
            await vm.FermaAsync();
        });

        /// <summary>I documenti firmati non si rifanno, ma la mail dice altro: vale anche solo il testo. E l'elenco lo sa subito, prima di lasciare i «Dati».</summary>
        [Fact]
        public void CambiatoSoloIlTestoDellaMail_LoSiDice() => SulThreadWpf(async () =>
        {
            var i = _c.Comincia("1");
            var vm = Pagina();
            await _c.Catena.DocumentiAsync(i.Id, _ => { }, default);
            _c.Firma(i);
            File.AppendAllText(P(i, "Report"), "\nfirma");
            await PreparaAsync(vm);
            Controlla(vm, indietro: false);
            string descrizione = vm.Dettaglio!.Descrizione;
            foreach (var (testo, indietro) in new[] { ("CORRETTA", true), (descrizione, false) })
            {
                vm.Dettaglio!.Descrizione = testo;
                await vm.AggiornaStatoAsync();
                Assert.Equal(indietro ? "Mail da ricontrollare" : "Completato", vm.Elenco.Single().Stato);
            }
            await vm.FermaAsync();
        });

        /// <summary>
        /// Cambiato un dato e rimesso com'era, dalla scheda dopo o con «Compila Report»: i documenti si rifanno, la bozza va bene, e la stessa schermata non dice di rifare la mail.
        /// </summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void DatoRimesso_ConUnPdfMaiUguale_LaBozzaVaBene(bool compilaReport) => SulThreadWpf(async () =>
        {
            _c.Report.MaiUguale = true;
            var (i, vm) = await Spedito();
            string report = P(i, "Report"), prima = File.ReadAllText(report), descrizione = vm.Dettaglio!.Descrizione;
            vm.Scheda = SchedaIntervento.Dati;
            vm.Dettaglio.Descrizione = "SBAGLIATA";
            if (compilaReport)
            {
                vm.CompilaReportCommand.Execute(null);
                Assert.True(await Attesa.FinoA(() => !vm.InCorso));
            }
            else await LasciaIDati(vm, () => File.ReadAllText(report).Contains("SBAGLIATA"));
            Assert.Contains("SBAGLIATA", File.ReadAllText(report));
            vm.Scheda = SchedaIntervento.Dati;
            vm.Dettaglio!.Descrizione = descrizione;
            await LasciaIDati(vm, () => !File.ReadAllText(report).Contains("SBAGLIATA"));
            Assert.NotEqual(prima, File.ReadAllText(report));
            Controlla(vm, indietro: false);
            Assert.DoesNotContain(vm.Esiti, e => e.Testo.Contains("preparale di nuovo"));
            await vm.FermaAsync();
        });

        /// <summary>La bozza era già indietro, e poi i file si mettono via o «work» non c'è: non si può più sapere, e resta com'era.</summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void Indietro_ESpostatiIFile_RestaIndietro(bool cartella) => SulThreadWpf(async () =>
        {
            var (i, vm) = await Spedito(firmata: false);
            _c.Firma(i);
            await vm.AggiornaStatoAsync();
            Controlla(vm, indietro: true);
            if (cartella) Directory.Move(_c.Treno(i), _c.Treno(i) + " via");
            else File.Move(P(i, "DDC"), Path.Combine(_c.Sito, "DDC firmata.pdf"));
            await vm.AggiornaStatoAsync();
            Assert.Equal("Mail da ricontrollare", vm.Elenco.Single().Stato);
            await vm.FermaAsync();
        });

        /// <summary>Lo stesso avviso in due giorni: l'OdL del secondo, o un suo allegato con lo stesso nome, prende quel posto. La mail del primo è già partita, e va bene.</summary>
        [Theory]
        [InlineData(Odl1)]
        [InlineData("Verbale di collaudo.pdf")]
        public void FileDelSecondoGiorno_LaMailDelPrimoVaBene(string nome) => SulThreadWpf(async () =>
        {
            var primo = _c.Comincia("1");
            var vm = Pagina();
            await vm.AggiungiFileAsync([Scansione(nome, "del primo giorno")]);
            await _c.Catena.DocumentiAsync(primo.Id, _ => { }, default);
            _c.Firma(primo);
            await PreparaAsync(vm);
            Controlla(vm, indietro: false);
            if (nome != Odl1) File.Delete(Path.Combine(_c.Treno(primo), nome));
            var secondo = _c.Archivio.Aggiungi(Ora(primo) with { Id = "secondo", Giorno = primo.Giorno.AddDays(1), Allegati = [], Generati = new Dictionary<string, DocumentoFatto>(), Lavori = InterventoDiProva.Crea("1").Lavori });
            vm.Scegli(secondo.Id);
            await vm.AggiungiFileAsync([Scansione(nome, "del secondo giorno")]);
            Assert.Equal("del secondo giorno", File.ReadAllText(Path.Combine(_c.Treno(primo), nome)));
            vm.Scegli(primo.Id);
            await vm.AggiornaStatoAsync();
            Assert.Equal(("Completato", Invia), (vm.Elenco.Single(v => v.Id == primo.Id).Stato, vm.Dettaglio!.ProssimoPasso));
            await vm.FermaAsync();
        });

        /// <summary>Tolta la sostituzione dopo la mail, la bozza ha una NC che non serve più; e l'ordine si riconosce anche se cambia una maiuscola nel nome.</summary>
        [Fact]
        public async Task DocumentoCheNonServePiu_NellaBozzaCEAncora()
        {
            var i = _c.Comincia("1");
            _c.Archivio.Modifica(i.Id, x => x.Con(x.Lavori[0], l => l with { Sostituzioni = [new("PIASTRA", "1", "2", "3", "A")] }));
            foreach (string f in (await _c.PreparaMail(i)).DaFirmare) File.AppendAllText(f, "\nfirma");
            await _c.PreparaMail(i);
            Assert.Equal(3, Assert.Single(_c.Posta.Aperte).Allegati.Count);
            bool Indietro(Intervento x) => StatoIntervento.Leggi(x, _c.Profilo, _c.Work.Percorso, _c.Archivio.ConTolti).BozzeIndietro.Count > 0;
            Assert.False(Indietro(Ora(i)));
            Assert.False(Indietro(Ora(i) with { Lavori = [Ora(i).Lavori[0] with { NellaBozza = Ora(i).Lavori[0].NellaBozza!.ToDictionary(b => b.Key.ToUpperInvariant(), b => b.Value) }] }));
            Assert.True(Indietro(Ora(i) with { Lavori = [Ora(i).Lavori[0] with { Sostituzioni = [] }] }));
        }
    }
}
