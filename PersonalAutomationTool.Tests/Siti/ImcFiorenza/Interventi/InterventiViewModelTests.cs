using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using PersonalAutomationTool.Shell.Siti;
using PersonalAutomationTool.Sites.ImcFiorenza;
using PersonalAutomationTool.Sites.ImcFiorenza.Componenti;
using PersonalAutomationTool.Sites.ImcFiorenza.Interventi;
using PersonalAutomationTool.Sites.ImcFiorenza.Pagine;
using PersonalAutomationTool.Sites.ImcFiorenza.Posta;
using PersonalAutomationTool.Sites.ImcFiorenza.ReportInterventi;
using PersonalAutomationTool.Sites.ImcFiorenza.Strumenti;
using PersonalAutomationTool.Tests.Siti.ImcFiorenza.Componenti;
using PersonalAutomationTool.Tests.Siti.ImcFiorenza.ReportInterventi;
using Xunit;

namespace PersonalAutomationTool.Tests.Siti.ImcFiorenza.Interventi
{
    /// <summary>La pagina «Interventi» e i comandi su LOG e DUMP della Panoramica, sul thread WPF come nel programma.</summary>
    public sealed class InterventiViewModelTests : IDisposable
    {
        private readonly CantiereDiProva _c = new();
        private readonly List<string> _aperti = [], _operazioni = [], _domande = [], _avvisi = [];
        private readonly List<(string Titolo, IReadOnlyList<VoceEsito> Esiti)> _finiti = [];
        private readonly List<int> _numeri = [];
        private IReadOnlyList<string> _scelti = [];
        private readonly List<(string? Cartella, bool Molti)> _chiesti = [];
        private IReadOnlyList<Strumento> _strumenti = [];
        private string? _cartella, _nonSiApre;
        private bool _conferma = true;
        private int _configurazioni;
        private Action? _configura;

        public void Dispose() => _c.Dispose();

        private sealed class Fine(Action azione) : IDisposable
        {
            public void Dispose() => azione();
        }

        /// <summary>Le operazioni segnate finora. L'ultima si chiude un attimo dopo che i pulsanti sono tornati, quando si è riletto lo stato.</summary>
        private async Task Operazioni(params string[] attese)
        {
            await Attesa.FinoA(() => _operazioni.Count >= attese.Length);
            Assert.Equal(attese, _operazioni);
        }

        private IDisposable Inizia(string operazione)
        {
            _operazioni.Add(operazione);
            return new Fine(() => _operazioni.Add("fine"));
        }

        private InterventiViewModel Pagina(Action<Intervento, DocumentoPrevisto>? correggi = null)
        {
            _c.ThreadPagina = Dispatcher.CurrentDispatcher;
            return new(_c.Archivio, _c.Catena, _c.Gestione, () => _strumenti, famiglia => _c.Cataloghi(famiglia), _c.Work, _c.Profilo, _c.Bus, Inizia, _c.Anomalia,
                new DialoghiInterventi(d => { _domande.Add(d); return _conferma; }, (_, cartella, molti) => { _chiesti.Add((cartella, molti)); return _scelti; }, file => { _aperti.Add(file); return _nonSiApre; }, (testo, tono) => _avvisi.Add($"{tono}: {testo}")))
            {
                Correggi = correggi,
                Finito = (i, esiti) => _finiti.Add((i.Titolo, esiti)),
                ApertiCambiati = _numeri.Add,
            };
        }

        private LogDumpViewModel LogDump() => new(_c.Work, _c.Rete, Inizia, _c.Anomalia, (titolo, esiti) => _finiti.Add((titolo, esiti)),
            new DialoghiLogDump((_, _) => _cartella, d => { _domande.Add(d); return _conferma; }, () => { _configurazioni++; _configura?.Invoke(); }));

        private static void SulThreadWpf(Func<Task> prova) => AmbienteWpfTest.Esegui(() =>
        {
            var compito = prova();
            var attesa = new DispatcherFrame();
            _ = compito.ContinueWith(_ => attesa.Continue = false, TaskScheduler.Default);
            Dispatcher.PushFrame(attesa);
            compito.GetAwaiter().GetResult();
        });

        private static string Riga(InterventiViewModel vm, string titolo) => vm.Dettaglio!.Passi.Single(p => p.Titolo.StartsWith(titolo, StringComparison.Ordinal)).Stato;

        /// <summary>Un clic subito dopo l'altro: finché la scelta di prima non è finita il pulsante non risponde, e il tecnico ripreme.</summary>
        private static Task<bool> Premi(System.Windows.Input.ICommand comando, Func<bool> fatto) => Attesa.FinoA(() =>
        {
            if (!fatto()) comando.Execute(null);
            return fatto();
        });

        private static async Task EseguiAsync(InterventiViewModel vm, System.Windows.Input.ICommand comando)
        {
            comando.Execute(null);
            Assert.True(vm.InCorso);
            Assert.True(await Attesa.FinoA(() => !vm.InCorso));
            await vm.AggiornaStatoAsync();
        }

        [Fact]
        public void DaVuotoAConcluso() => SulThreadWpf(async () =>
        {
            _c.Destinatari.SalvaQui(new DestinatariMail(["uno@example.com"], []));
            var vm = Pagina();
            Assert.Equal((true, false, false), (vm.Vuoto, vm.HaAperti, vm.MailCommand.CanExecute(null)));

            var nuovo = InterventoDiProva.Crea("1") with { Avaria = "", Descrizione = "", DataAvaria = "" };
            InterventoDiProva.SuDisco(nuovo, _c.Work.Percorso);
            vm.Comincia(nuovo, "Create 1 cartelle.");
            Assert.Equal(("Create 1 cartelle.", 1, nuovo.Id), (vm.Esiti[0].Testo, vm.NumeroAperti, vm.Scelto!.Id));
            await vm.AggiornaStatoAsync();
            Assert.Equal("Mancano l'avaria e la descrizione dell'intervento.", vm.Dettaglio!.ProssimoPasso);
            Assert.Equal("Da compilare", vm.Elenco[0].Stato);

            // Un clic sull'avaria porta tutto ciò che è sempre uguale.
            vm.Dettaglio.AvariaCommand.Execute(TestiRicorrenti.Avarie.Single(a => a.Etichetta == "Scadenza 12 mesi"));
            Assert.Equal(("Programmata", "Eseguiti controlli 12 mesi come da Check-list con esito positivo"), (vm.Dettaglio.TipoIntervento, vm.Dettaglio.Descrizione));
            Assert.Equal("02:45", vm.Dettaglio.TempoEffettivo);
            Assert.False(vm.Dettaglio.HaVuoti);
            Assert.Equal("Da completare", vm.Elenco[0].Stato);

            _conferma = false; // non è ancora firmata: niente mail, e si apre
            await EseguiAsync(vm, vm.MailCommand);
            Assert.StartsWith("La DDC non è ancora firmata. Preparare lo stesso la mail?", Assert.Single(_domande));
            Assert.Equal([Path.Combine(_c.Treno(nuovo), "DDC ETR522-017 Cab1 IMC Fiorenza 211226 Verdi M.pdf")], _aperti);
            Assert.StartsWith("Mail non preparata: firma la DDC", vm.Esiti[^1].Testo);
            Assert.Empty(_c.Posta.Aperte);
            Assert.Equal("compilata, da firmare", Riga(vm, "DDC"));
            Assert.Equal(("da creare", "ZIP da creare"), (Riga(vm, "Archivi ZIP"), vm.Dettaglio.Schede[3].Stato)); // dopo la mail
            Assert.StartsWith("Firma la DDC", vm.Dettaglio.ProssimoPasso);
            await Operazioni("preparazione delle mail", "fine");

            _c.Firma(nuovo);
            await vm.AggiornaStatoAsync(); // tornando sulla finestra
            Assert.Equal("firmata", Riga(vm, "DDC"));
            Assert.Equal("Documenti pronti: premi «Prepara mail» nella scheda «Email».", vm.Dettaglio.ProssimoPasso);
            await EseguiAsync(vm, vm.MailCommand);
            Assert.Single(_c.Posta.Aperte);
            Assert.Single(_domande);
            Assert.Equal("bozza aperta in Outlook il 22/12 alle 02:00", Riga(vm, "Mail"));
            Assert.Equal(("da creare", "ZIP da creare", LivelloStato.Spento, true), (Riga(vm, "Archivi ZIP"), vm.Dettaglio.Schede[3].Stato, vm.Dettaglio.Schede[3].Livello, vm.Dettaglio.Schede[2].Fatto)); // LOG e DUMP no: è chiuso lo stesso
            Assert.Equal(("Completato", LivelloStato.Ok, false, 0), (vm.Elenco[0].Stato, vm.Elenco[0].Livello, vm.HaAperti, _numeri[^1]));
            Assert.Equal(2, _finiti.Count);
            await vm.FermaAsync();
        });

        /// <summary>Gli ordini di lavoro vanno da soli alla loro cabina; quello di un altro treno non si prende.</summary>
        [Fact]
        public void FileLasciati_OgnunoAlSuoPosto() => SulThreadWpf(async () =>
        {
            var i = _c.Comincia("1", "2");
            _c.Archivio.Modifica(i.Id, x => x with { Lavori = [.. x.Lavori.Select(l => l with { Avviso = "" })] });
            var vm = Pagina();
            string scaricati = Directory.CreateDirectory(Path.Combine(_c.Sito, "scaricati")).FullName;
            string File(string nome)
            {
                System.IO.File.WriteAllText(Path.Combine(scaricati, nome), nome);
                return Path.Combine(scaricati, nome);
            }

            await vm.AggiungiFileAsync([File("OdL N°=100001234567 ETR 522 (521-S1)-817 CAB2.pdf"), File("OdL N°=100009999999 ETR 421-018 CAB1.pdf"), File("collaudo.pdf"), scaricati]);

            var dopo = _c.Archivio.Trova(i.Id)!;
            Assert.Equal((null, "OdL N°=100001234567 ETR 522 (521-S1)-817 CAB2.pdf"), (dopo.Lavori[0].OrdineDiLavoro, dopo.Lavori[1].OrdineDiLavoro));
            Assert.Equal(("", "100001234567"), (dopo.Lavori[0].Avviso, dopo.Lavori[1].Avviso));
            Assert.Equal(["collaudo.pdf"], dopo.Allegati);
            Assert.Equal([TonoEsito.Fatto, TonoEsito.Avviso, TonoEsito.Fatto, TonoEsito.Avviso], vm.Esiti.Select(e => e.Tono));
            Assert.Equal(["OdL N°=100001234567 ETR 522 (521-S1)-817 CAB2.pdf", "collaudo.pdf"], _c.File(i));
            Assert.True(System.IO.File.Exists(Path.Combine(scaricati, "collaudo.pdf")));

            // Scelto per una cabina vale qualunque nome abbia: prende il suo, e il numero appena si scrive l'avviso.
            _scelti = [File("scansione.pdf")];
            vm.Dettaglio!.Ordini[0].ScegliOrdineCommand.Execute(null);
            Assert.True(await Attesa.FinoA(() => vm.Dettaglio!.Ordini[0].HaOrdine));
            Assert.Equal("OdL SR1250031 ETR 522 (521-S1)-017 CAB1.pdf", vm.Dettaglio!.Ordini[0].OrdineDiLavoro);
            Assert.Contains(vm.Esiti, e => e.Tono == TonoEsito.Avviso && e.Testo.StartsWith("Manca il numero dell'avviso di Cab1", StringComparison.Ordinal));
            vm.Dettaglio!.Ordini[0].Avviso = "10000765432";
            await vm.AggiornaStatoAsync();
            Assert.Equal("OdL SR1250031 ETR 522 (521-S1)-017 CAB1.pdf", vm.Dettaglio!.Ordini[0].OrdineDiLavoro); // non è ancora intero
            vm.Dettaglio!.Ordini[0].Avviso = "100007654321";
            Assert.True(await Attesa.FinoA(() => vm.Dettaglio!.Ordini[0].OrdineDiLavoro == "OdL N°=100007654321 ETR 522 (521-S1)-017 CAB1.pdf"));
            Assert.Equal("scansione.pdf", System.IO.File.ReadAllText(Path.Combine(_c.Treno(i), "OdL N°=100007654321 ETR 522 (521-S1)-017 CAB1.pdf")));
            Assert.DoesNotContain("OdL SR1250031 ETR 522 (521-S1)-017 CAB1.pdf", _c.File(i));
            Assert.Empty(_domande);

            // Un file diverso con lo stesso nome non si sovrascrive.
            System.IO.File.WriteAllText(Path.Combine(scaricati, "collaudo.pdf"), "un altro");
            await vm.AggiungiFileAsync([Path.Combine(scaricati, "collaudo.pdf")]);
            Assert.Equal(TonoEsito.Errore, vm.Esiti.Single().Tono);
            Assert.Equal("collaudo.pdf", System.IO.File.ReadAllText(Path.Combine(_c.Treno(i), "collaudo.pdf")));

            vm.Dettaglio.TogliAllegatoCommand.Execute("collaudo.pdf");
            Assert.False(vm.Dettaglio.HaAllegati);
            Assert.Contains("collaudo.pdf", _c.File(i));
            await vm.FermaAsync();
        });

        /// <summary>
        /// La scansione dell'OdL con il nome dello scanner: si chiede di quale cabina è, e prende il nome delle mail. Rifatta, quella di prima resta
        /// accanto. Se dice un altro avviso, decide il tecnico: nome e intervento non si contraddicono mai.
        /// </summary>
        [Fact]
        public void ScansioneDellOrdine_PrendeIlNomeDelleMail() => SulThreadWpf(async () =>
        {
            const string Giusto = "OdL N°=100001234567 ETR 522 (521-S1)-817 CAB2.pdf";
            var i = _c.Comincia("2");
            var vm = Pagina();
            string scaricati = Directory.CreateDirectory(Path.Combine(_c.Sito, "scaricati")).FullName;
            string File(string nome, string testo = "")
            {
                System.IO.File.WriteAllText(Path.Combine(scaricati, nome), nome + testo);
                return Path.Combine(scaricati, nome);
            }
            LavoroCabina Lavoro() => _c.Archivio.Trova(i.Id)!.Lavori[0];

            _conferma = false; // non è l'OdL: si allega, ma si dice che quel nome non va
            await vm.AggiungiFileAsync([File("Scan_0001.pdf")]);
            Assert.Contains("«Scan_0001.pdf» è la scansione dell'OdL di ETR522-017 Cab2?", Assert.Single(_domande));
            Assert.Equal((null, "Scan_0001.pdf", TonoEsito.Avviso), (Lavoro().OrdineDiLavoro, vm.Dettaglio!.Allegati.Single(), vm.Esiti.Single().Tono));

            _conferma = true; // lo è, e si sceglie quello già copiato nella cartella: cambia nome lui, e non si allega due volte
            await vm.AggiungiFileAsync([Path.Combine(_c.Treno(i), "Scan_0001.pdf")]);
            Assert.Equal((Giusto, 0), (Lavoro().OrdineDiLavoro, vm.Dettaglio.Allegati.Count));
            Assert.Equal([Giusto], _c.File(i));
            Assert.Equal($"OdL di Cab2: {Giusto} (era «Scan_0001.pdf»)", vm.Esiti.Single().Testo);

            _domande.Clear(); // il nome dice già che è un OdL, e la cabina è una: niente domande
            await vm.AggiungiFileAsync([File("OdL firmato.pdf")]);
            Assert.Empty(_domande);
            Assert.Equal(["OdL N°=100001234567 ETR 522 (521-S1)-817 CAB2 - precedente.pdf", Giusto], _c.File(i));
            Assert.Equal("OdL firmato.pdf", System.IO.File.ReadAllText(Path.Combine(_c.Treno(i), Giusto)));
            Assert.True(System.IO.File.Exists(Path.Combine(scaricati, "OdL firmato.pdf")));

            _conferma = false; // un altro avviso: resta quello dell'intervento, anche nel nome
            await vm.AggiungiFileAsync([File("OdL N°=100007654321 ETR 522 (521-S1)-817 CAB2.pdf")]);
            Assert.Contains("100007654321", Assert.Single(_domande));
            Assert.Equal((Giusto, "100001234567"), (Lavoro().OrdineDiLavoro, Lavoro().Avviso));
            Assert.Contains("OdL N°=100001234567 ETR 522 (521-S1)-817 CAB2 - precedente 2.pdf", _c.File(i));
            _conferma = true;
            await vm.AggiungiFileAsync([File("OdL N°=100007654321 ETR 522 (521-S1)-817 CAB2.pdf")]);
            Assert.Equal(("OdL N°=100007654321 ETR 522 (521-S1)-817 CAB2.pdf", "100007654321"), (Lavoro().OrdineDiLavoro, Lavoro().Avviso));

            // Una copia della DDC non parte accanto a quella vera; una foto non diventa un PDF; l'OdL di un altro treno, senza un «Sì», non cambia nome per entrare.
            string[] prima = _c.File(i);
            _conferma = false;
            _scelti = [File("OdL N°=100001234567 ETR 522 (521-S1)-018 CAB1.pdf")];
            vm.Dettaglio!.Ordini[0].ScegliOrdineCommand.Execute(null);
            Assert.True(await Attesa.FinoA(() => vm.Esiti.Any(e => e.Testo.Contains("di un altro treno"))));
            await vm.AggiungiFileAsync([File("DDC ETR522-017 Cab2 IMC Fiorenza 211226 Verdi M (1).pdf")]);
            Assert.Contains("si allegano da soli", vm.Esiti.Single().Testo);
            _scelti = [File("foto.jpg")];
            vm.Dettaglio!.Ordini[0].ScegliOrdineCommand.Execute(null);
            Assert.True(await Attesa.FinoA(() => vm.Esiti.Any(e => e.Testo.Contains("non è un PDF"))));
            Assert.Equal(prima, _c.File(i));
            Assert.Empty(_c.Anomalie);
            await vm.FermaAsync();
        });

        /// <summary>
        /// Il file scelto con il pulsante ha il nome dell'OdL di un altro treno: si chiede, e con «Sì» prende quello giusto. Il numero d'avviso dell'altro treno
        /// non entra. Trascinato invece non si prende, e si dice come fare.
        /// </summary>
        [Fact]
        public void OrdineConIlNomeDiUnAltroTreno_SceltoApposta_SiChiede() => SulThreadWpf(async () =>
        {
            const string Altrui = "OdL N°=100009999999 ETR 421-031 CAB1.pdf", Giusto = "OdL SR1250031 ETR 522 (521-S1)-017 Cab1 & Cab2.pdf";
            var i = _c.Comincia("1", "2");
            _c.Archivio.Modifica(i.Id, x => x with { TipoIntervento = TipiIntervento.Programmata, Lavori = [.. x.Lavori.Select(l => l with { Avviso = "" })] });
            var vm = Pagina();
            await vm.AggiornaStatoAsync();
            string altrove = Path.Combine(_c.Sito, Altrui), qui = Path.Combine(_c.Treno(i), Altrui);
            File.WriteAllText(altrove, "odl");
            var ordine = vm.Dettaglio!.Ordini.Single();

            await vm.AggiungiFileAsync([altrove]);
            Assert.Empty(_domande);
            Assert.Contains("(ETR421-031 Cab1): non è stato aggiunto. Se è quello giusto con il nome sbagliato, sceglilo con il pulsante", vm.Esiti.Single().Testo);

            _scelti = [altrove];
            _conferma = false;
            ordine.ScegliOrdineCommand.Execute(null);
            Assert.True(await Attesa.FinoA(() => _domande.Count == 1 && vm.Esiti.Single().Testo.EndsWith("non è stato aggiunto.", StringComparison.Ordinal)));
            Assert.StartsWith($"Dal nome, «{Altrui}» è l'OdL di ETR421-031 Cab1, non di ETR522-017 Cab1 e Cab2.", _domande[0]);
            Assert.Equal((false, 0), (ordine.HaOrdine, _c.File(i).Length));

            _conferma = true;
            ordine.ScegliOrdineCommand.Execute(null);
            Assert.True(await Attesa.FinoA(() => ordine.HaOrdine));
            Assert.All(_c.Archivio.Trova(i.Id)!.Lavori, l => Assert.Equal((Giusto, ""), (l.OrdineDiLavoro, l.Avviso)));
            Assert.Equal([Giusto], _c.File(i));
            Assert.True(File.Exists(altrove)); // è la cartella di un altro: non si tocca

            // Già copiato a mano nella cartella del treno: cambia nome lui.
            ordine.TogliOrdineCommand.Execute(null);
            File.Delete(Path.Combine(_c.Treno(i), Giusto));
            File.Move(altrove, qui);
            _scelti = [qui];
            Assert.True(await Premi(ordine.ScegliOrdineCommand, () => ordine.HaOrdine));
            Assert.Equal([Giusto], _c.File(i));
            Assert.Empty(_c.Anomalie);
            await vm.FermaAsync();
        });

        /// <summary>Una correttiva: per Cab2 si sceglie, dalla cartella del treno, l'OdL che è già di Cab1. Se ne fa una copia: Cab1 non resta senza.</summary>
        [Fact]
        public void OrdineDellAltraCabina_NeRestaUnoPerUna() => SulThreadWpf(async () =>
        {
            var vm = Pagina();
            var i = _c.Comincia("1", "2");
            await vm.AggiornaStatoAsync();
            vm.Dettaglio!.TipoIntervento = TipiIntervento.Correttiva;
            string scansione = Path.Combine(_c.Treno(i), "Scan_0007.pdf");
            File.WriteAllText(scansione, "odl");
            _scelti = [scansione];
            vm.Dettaglio.Ordini[0].ScegliOrdineCommand.Execute(null);
            Assert.True(await Attesa.FinoA(() => vm.Dettaglio.Ordini[0].HaOrdine && vm.Esiti.Count > 0));
            string primo = _c.Archivio.Trova(i.Id)!.Lavori[0].OrdineDiLavoro!;
            _scelti = [Path.Combine(_c.Treno(i), primo)];
            Assert.True(await Premi(vm.Dettaglio.Ordini[1].ScegliOrdineCommand, () => vm.Dettaglio.Ordini[1].HaOrdine));

            var lavori = _c.Archivio.Trova(i.Id)!.Lavori;
            Assert.Equal(primo, lavori[0].OrdineDiLavoro);
            Assert.NotEqual(primo, lavori[1].OrdineDiLavoro);
            Assert.Equal(lavori.Select(l => l.OrdineDiLavoro!).Order(StringComparer.Ordinal), _c.File(i));
            await vm.FermaAsync();
        });

        /// <summary>Un file lasciato sulla pagina mentre un lavoro è in corso: ciò che se ne è detto resta, insieme al resoconto del lavoro.</summary>
        [Fact]
        public void FileLasciatoDuranteUnLavoro_IlResocontoResta() => SulThreadWpf(async () =>
        {
            _c.Comincia("1");
            var vm = Pagina();
            string altrui = Path.Combine(_c.Sito, "OdL N°=100009999999 ETR 421-018 CAB1.pdf");
            File.WriteAllText(altrui, "odl");
            var via = new TaskCompletionSource();
            var lavoro = vm.EseguiAsync("prova", async (_, _, _) => { await via.Task; return [new(TonoEsito.Fatto, "finito")]; });
            await vm.AggiungiFileAsync([altrui]);
            string detto = Assert.Single(vm.Esiti).Testo;
            Assert.Contains("non è stato aggiunto", detto);
            via.SetResult();
            await lavoro;
            Assert.Equal([detto, "finito"], vm.Esiti.Select(e => e.Testo));
            await vm.FermaAsync();
        });

        /// <summary>«No» alla domanda sulla firma apre la DDC: se non si apre, lo si dice.</summary>
        [Fact]
        public void DdcDaFirmareCheNonSiApre_SiDice() => SulThreadWpf(async () =>
        {
            _c.Comincia("1");
            var vm = Pagina();
            (_conferma, _nonSiApre) = (false, "nessun programma per i PDF");
            await EseguiAsync(vm, vm.MailCommand);
            Assert.StartsWith("«DDC", vm.Esiti[^1].Testo);
            Assert.EndsWith("non si apre: nessun programma per i PDF", vm.Esiti[^1].Testo);
            await vm.FermaAsync();
        });

        /// <summary>
        /// Con una scadenza avviso e OdL sono gli stessi per le due cabine: una riga sola, e valgono per tutte e due le mail. Con una correttiva ognuna ha i suoi.
        /// Se sono già diversi non se ne perde nessuno.
        /// </summary>
        [Fact]
        public void Scadenza_UnOrdineSoloPerLeDueCabine() => SulThreadWpf(async () =>
        {
            const string Insieme = "OdL N°=100007654321 ETR 522 (521-S1)-017 Cab1 & Cab2.pdf", Seconda = "OdL N°=100001111111 ETR 522 (521-S1)-817 CAB2.pdf";
            var i = _c.Comincia("1", "2");
            i = _c.Archivio.Modifica(i.Id, x => x with { Avaria = "", Descrizione = "", Lavori = [.. x.Lavori.Select(l => l with { Avviso = l.Cabina == "1" ? "100007654321" : "" })] })!;
            var vm = Pagina();
            await vm.AggiornaStatoAsync();
            var dettaglio = vm.Dettaglio!;
            var vista = new InterventiView { DataContext = vm };
            Disponi(vista);
            Intervento Salvato() => _c.Archivio.Trova(i.Id)!;
            string File(string nome)
            {
                System.IO.File.WriteAllText(Path.Combine(_c.Sito, nome), nome);
                return Path.Combine(_c.Sito, nome);
            }
            Assert.Equal((2, "ETR522-017 · Cab2"), (vista.ElencoOrdini.Items.Count, dettaglio.Ordini[1].Titolo));

            dettaglio.AvariaCommand.Execute(dettaglio.Avarie.First(a => a.Testo == "Scadenza 12 mesi"));
            Disponi(vista);
            var ordine = dettaglio.Ordini.Single();
            Assert.Equal((1, "ETR522-017 · Cab1 e Cab2", "100007654321"), (vista.ElencoOrdini.Items.Count, ordine.Titolo, ordine.Avviso));
            Assert.Equal(["100007654321", "100007654321"], Salvato().Lavori.Select(l => l.Avviso));

            _scelti = [File("OdL N°=100007654321 ETR 522 (521-S1)-017 CAB1.pdf")]; // il nome dice una cabina sola, ma vale per il treno
            ordine.ScegliOrdineCommand.Execute(null);
            Assert.True(await Attesa.FinoA(() => ordine.HaOrdine));
            Assert.Equal([Insieme, Insieme], Salvato().Lavori.Select(l => l.OrdineDiLavoro));
            Assert.Equal((0, $"OdL di Cab1 e Cab2: {Insieme} (era «OdL N°=100007654321 ETR 522 (521-S1)-017 CAB1.pdf»)"), (_domande.Count, vm.Esiti.Single().Testo));
            foreach (var lavoro in Salvato().Lavori)
            {
                var allegati = AllegatiMail.Cerca(Salvato(), lavoro, _c.Work.Percorso);
                Assert.Contains(allegati.File, f => Path.GetFileName(f) == Insieme);
                Assert.DoesNotContain(allegati.Avvisi, a => a.Contains("OdL"));
            }

            ordine.Avviso = "100002222222"; // si scrive una volta sola, e la riga resta la stessa
            Assert.Same(ordine, dettaglio.Ordini.Single());
            Assert.True(await Attesa.FinoA(() => ordine.OrdineDiLavoro == Insieme.Replace("100007654321", "100002222222")));
            Assert.Equal(["100002222222", "100002222222"], Salvato().Lavori.Select(l => l.Avviso));

            dettaglio.TipoIntervento = TipiIntervento.Correttiva;
            Disponi(vista);
            Assert.Equal((2, 2), (dettaglio.Ordini.Count, vista.ElencoOrdini.Items.Count));
            Assert.Equal(dettaglio.Ordini[0].OrdineDiLavoro, dettaglio.Ordini[1].OrdineDiLavoro);
            _scelti = [File(Seconda)];
            dettaglio.Ordini[1].ScegliOrdineCommand.Execute(null);
            Assert.True(await Attesa.FinoA(() => dettaglio.Ordini[1].OrdineDiLavoro == Seconda));
            Assert.Equal(("100002222222", "100001111111"), (dettaglio.Ordini[0].Avviso, dettaglio.Ordini[1].Avviso));

            dettaglio.TipoIntervento = TipiIntervento.Programmata; // due avvisi e due file: si vedono tutti e due
            Assert.Equal(["100002222222", "100001111111"], dettaglio.Ordini.Select(o => o.Avviso));
            dettaglio.Ordini[1].Avviso = "";
            Assert.Equal(2, dettaglio.Ordini.Count); // chi sta riscrivendo il numero non se lo vede cambiare
            dettaglio.Ordini[1].TogliOrdineCommand.Execute(null);
            Assert.Equal(("ETR522-017 · Cab1 e Cab2", "100002222222", true), (dettaglio.Ordini.Single().Titolo, dettaglio.Ordini[0].Avviso, dettaglio.Ordini[0].HaOrdine));
            dettaglio.Ordini[0].TogliOrdineCommand.Execute(null);
            Assert.All(Salvato().Lavori, l => Assert.Null(l.OrdineDiLavoro));
            Assert.Empty(_c.Anomalie);
            await vm.FermaAsync();
        });

        /// <summary>In una scadenza un OdL lasciato sulla pagina vale per il treno, e di una scansione si chiede una volta sola; due insieme sono uno per cabina.</summary>
        [Fact]
        public void Scadenza_OrdiniTrascinati() => SulThreadWpf(async () =>
        {
            var i = _c.Comincia("1", "2");
            _c.Archivio.Modifica(i.Id, x => x with { TipoIntervento = TipiIntervento.Programmata, Lavori = [.. x.Lavori.Select(l => l with { Avviso = "" })] });
            var vm = Pagina();
            string File(string nome)
            {
                System.IO.File.WriteAllText(Path.Combine(_c.Sito, nome), nome);
                return Path.Combine(_c.Sito, nome);
            }
            string?[] Ordini() => [.. _c.Archivio.Trova(i.Id)!.Lavori.Select(l => l.OrdineDiLavoro)];

            await vm.AggiungiFileAsync([File("Scan_0001.pdf"), File("collaudo.pdf")]);
            Assert.StartsWith("«Scan_0001.pdf» è la scansione dell'OdL di ETR522-017 Cab1 e Cab2?", Assert.Single(_domande));
            Assert.Equal(["OdL SR1250031 ETR 522 (521-S1)-017 Cab1 & Cab2.pdf", "OdL SR1250031 ETR 522 (521-S1)-017 Cab1 & Cab2.pdf"], Ordini());
            Assert.Contains(vm.Esiti, e => e.Testo.StartsWith("Manca il numero dell'avviso di Cab1 e Cab2", StringComparison.Ordinal));

            vm.Dettaglio!.Ordini.Single().TogliOrdineCommand.Execute(null);
            string uno = "OdL N°=100007654321 ETR 522 (521-S1)-017 CAB1.pdf", due = "OdL N°=100001111111 ETR 522 (521-S1)-817 CAB2.pdf";
            await vm.AggiungiFileAsync([File(uno), File(due)]);
            Assert.Equal([uno, due], Ordini());
            Assert.Equal(["100007654321", "100001111111"], vm.Dettaglio.Ordini.Select(o => o.Avviso));
            Assert.Single(_domande);
            await vm.FermaAsync();
        });

        /// <summary>Due treni in scadenza: ognuno ha il suo OdL.</summary>
        [Fact]
        public void Scadenza_DueTreniRestanoSeparati()
        {
            var i = InterventoDiProva.Crea("1", "2") with { TipoIntervento = TipiIntervento.Programmata };
            i = i with { Lavori = [i.Lavori[0] with { Avviso = "100007654321", OrdineDiLavoro = "a.pdf" }, i.Lavori[1] with { Treno = "18", Avviso = "" }] };
            Assert.Same(i, i.ConOrdineUnico());
            Assert.Equal(["17", "18"], i.PerOrdine().Select(g => g.Single().Treno));
        }

        /// <summary>Un OdL aperto in un altro programma non si può rinominare: resta com'è, e la mail lo dice.</summary>
        [Fact]
        public void OrdineAperto_RestaComE_ELaMailLoDice() => SulThreadWpf(async () =>
        {
            var i = _c.Comincia("2");
            string scan = Path.Combine(_c.Treno(i), "scan.pdf");
            File.WriteAllText(scan, "odl");
            using (File.Open(scan, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                i = _c.Archivio.Modifica(i.Id, x => x with { Lavori = [x.Lavori[0] with { OrdineDiLavoro = "scan.pdf" }] })!;
                var vm = Pagina();
                await vm.AggiornaStatoAsync();
                Assert.Equal("scan.pdf", vm.Dettaglio!.Ordini[0].OrdineDiLavoro);
                Assert.Contains(AllegatiMail.Cerca(_c.Archivio.Trova(i.Id)!, _c.Archivio.Trova(i.Id)!.Lavori[0], _c.Work.Percorso).Avvisi, a => a.Contains("si chiama ancora «scan.pdf»"));
                await vm.FermaAsync();
            }
            await Task.Run(() => _c.Catena.RinominaOrdini(i.Id));
            Assert.Equal(["OdL N°=100001234567 ETR 522 (521-S1)-817 CAB2.pdf"], _c.File(i));
        });

        [Fact]
        public void Elenco_SeguelArchivio_ELaSceltaResta() => SulThreadWpf(async () =>
        {
            var primo = _c.Comincia("1");
            var vm = Pagina();
            var secondo = _c.Archivio.Aggiungi(InterventoDiProva.Crea("2") with { Giorno = InterventoDiProva.Giorno.AddDays(1) });
            Assert.Equal([secondo.Id, primo.Id], vm.Elenco.Select(v => v.Id));
            Assert.Equal(primo.Id, vm.Scelto!.Id);

            vm.Scegli(secondo.Id);
            vm.Dettaglio!.Impianto = Impianti.Novate;
            Assert.Contains("IMC Novate", vm.Elenco[0].Dettagli);
            vm.Dettaglio.Impianto = null!; // una lista che si svuota non cambia l'impianto
            Assert.Equal(Impianti.Novate, vm.Dettaglio.Impianto);

            _conferma = false;
            vm.TogliCommand.Execute(null);
            Assert.Equal(2, vm.Elenco.Count);
            _conferma = true;
            vm.TogliCommand.Execute(null);
            Assert.Equal((1, primo.Id), (vm.Elenco.Count, vm.Scelto!.Id));
            Assert.True(Directory.Exists(_c.Treno(primo)));

            await vm.FermaAsync();
            _c.Archivio.Modifica(primo.Id, x => x with { Impianto = Impianti.Camnago });
            Assert.Contains("IMC Fiorenza", vm.Elenco[0].Dettagli); // lasciato il sito, non segue più
        });

        [Fact]
        public void Correggi_PassaIlDocumento() => SulThreadWpf(async () =>
        {
            var i = _c.Comincia("1");
            DocumentoPrevisto? corretto = null;
            var vm = Pagina((_, d) => corretto = d);
            await vm.AggiornaStatoAsync();
            var riga = vm.Dettaglio!.Passi.Single(p => p.Titolo == "Report Cab1");
            Assert.Equal((false, true), (riga.Apribile, riga.Correggibile));
            riga.Correggi!.Execute(null);
            Assert.Equal(ImcFiorenzaSiteModule.ChiaveFoglio, corretto!.Pagina);
            Assert.Equal(i.CartellaDi(i.Lavori[0]), Path.GetDirectoryName(corretto.File[0]));
            await vm.FermaAsync();
        });

        /// <summary>
        /// La spunta «Sostituzione componente»: senza, nessun componente da nessuna parte; con la spunta le piastre che l'avaria nomina. Un apparato in più è una
        /// NC in più, con il suo ticket. Toglierla chiede conferma solo se c'è già scritto qualcosa.
        /// </summary>
        [Fact]
        public void Componenti_ConLaSpunta() => SulThreadWpf(async () =>
        {
            var vm = Pagina();
            var i = _c.Comincia("1");
            await vm.AggiornaStatoAsync();
            var (dettaglio, cabina) = (vm.Dettaglio!, vm.Dettaglio!.Lavori.Single());
            Intervento Salvato() => _c.Archivio.Trova(i.Id)!;

            dettaglio.AvariaCommand.Execute(TestiRicorrenti.Avarie.Single(a => a.Etichetta == "Piastra N Scadenza"));
            Assert.Equal((false, 0, "Programmata"), (dettaglio.SostituzioneComponente, cabina.Sostituzioni.Count, Salvato().TipoIntervento));

            dettaglio.SostituzioneComponente = true;
            var prima = cabina.Sostituzioni.Single();
            Assert.Equal(("PIASTRA PNEUMATICA N", "2/563062", "1250031"), (prima.Apparato, prima.PartNumber, prima.TicketDellaCabina));
            dettaglio.SostituzioneComponente = false; // il tecnico non ci ha ancora scritto niente
            Assert.Equal((0, 0), (_domande.Count, Salvato().Lavori[0].Sostituzioni.Count));
            dettaglio.SostituzioneComponente = true;
            prima = cabina.Sostituzioni.Single();
            prima.SerialRimosso = "111";
            Assert.Same(prima, cabina.Sostituzioni.Single()); // scrivendo il campo non si ricrea: il cursore resta dov'è

            cabina.AltroApparatoCommand.Execute(null);
            var seconda = cabina.Sostituzioni[1];
            Assert.Equal(("PIASTRA PNEUMATICA R", "2/563062", ""), (seconda.Apparato, seconda.PartNumber, seconda.SerialRimosso));
            seconda.Ticket = " SR1250099 ";
            Assert.Equal("1250099", seconda.Ticket);
            Assert.Equal(["", "1250099"], Salvato().Lavori[0].Sostituzioni.Select(s => s.Ticket));
            await vm.AggiornaStatoAsync();
            Assert.Equal(2, dettaglio.Passi.Count(p => p.Titolo.StartsWith("NC Cab1 SR", StringComparison.Ordinal)));
            var vista = new InterventiView { DataContext = vm };
            Disponi(vista);
            Assert.Equal((true, Visibility.Visible), (vista.ChkSostituzione.IsChecked, vista.ElencoComponenti.Visibility));

            seconda.TogliCommand.Execute(null);
            Assert.Equal("111", cabina.Sostituzioni.Single().SerialRimosso);

            // Dalla casella, come fa il tecnico: con «No» torna spuntata, con «Sì» non resta niente.
            _conferma = false;
            vista.ChkSostituzione.IsChecked = false;
            Assert.StartsWith("Togliere i componenti sostituiti già scritti?", Assert.Single(_domande));
            Assert.Equal((true, true, 1), (vista.ChkSostituzione.IsChecked, dettaglio.SostituzioneComponente, Salvato().Lavori[0].Sostituzioni.Count));
            _conferma = true;
            vista.ChkSostituzione.IsChecked = false;
            Assert.Equal((false, Visibility.Collapsed, 0), (vista.ChkSostituzione.IsChecked, vista.ElencoComponenti.Visibility, Salvato().Lavori[0].Sostituzioni.Count));
            await vm.AggiornaStatoAsync();
            Assert.DoesNotContain(dettaglio.Passi, p => p.Titolo.StartsWith("NC", StringComparison.Ordinal));
            Assert.DoesNotContain("Componente", dettaglio.Anteprime[0].Tabella[3].Testo);
            await vm.FermaAsync();
        });

        /// <summary>Con due cabine la sezione si apre senza righe, e tolta l'ultima resta aperta: vuota, nei documenti non aggiunge niente.</summary>
        [Fact]
        public void Componenti_DueCabine_SiAggiungonoDoveServe() => SulThreadWpf(async () =>
        {
            var vm = Pagina();
            var i = _c.Comincia("1", "2");
            await vm.AggiornaStatoAsync();
            var dettaglio = vm.Dettaglio!;
            dettaglio.SostituzioneComponente = true;
            Assert.All(dettaglio.Lavori, l => Assert.True(l.SenzaComponenti));
            Assert.Null(CatenaIntervento.Manca(_c.Archivio.Trova(i.Id)!));

            dettaglio.Lavori[1].AltroApparatoCommand.Execute(null);
            Assert.Equal([0, 1], _c.Archivio.Trova(i.Id)!.Lavori.Select(l => l.Sostituzioni.Count));
            dettaglio.Lavori[1].Sostituzioni.Single().TogliCommand.Execute(null);
            Assert.True(dettaglio.SostituzioneComponente);
            Assert.Empty(_c.Archivio.Trova(i.Id)!.Lavori[1].Sostituzioni);

            vm.Scegli(_c.Archivio.Aggiungi(InterventoDiProva.Crea("2") with { Id = "altro", Giorno = InterventoDiProva.Giorno.AddDays(1) }).Id);
            Assert.False(vm.Dettaglio!.SostituzioneComponente);
            vm.Scegli(i.Id);
            Assert.False(vm.Dettaglio.SostituzioneComponente); // senza un componente la spunta non dice niente
            Assert.Empty(_domande);
            await vm.FermaAsync();
        });

        /// <summary>I pulsanti dell'avaria riscrivono tutto; su una descrizione scritta a mano prima chiedono.</summary>
        [Fact]
        public void PulsantiAvaria_ChiedonoSoloPerLaDescrizioneDelTecnico() => SulThreadWpf(async () =>
        {
            var vm = Pagina();
            _c.Comincia("1");
            await vm.AggiornaStatoAsync();
            var dettaglio = vm.Dettaglio!;
            TestoRicorrente Avaria(string etichetta) => TestiRicorrenti.Avarie.Single(a => a.Etichetta == etichetta);

            dettaglio.DescrizioneCommand.Execute(TestiRicorrenti.Descrizioni.Single(d => d.Etichetta == "ND Scarico dati"));
            Assert.Equal(("Dai controlli statici effettuati non si riscontrano anomalie al SSB. Eseguito scarico dati diagnostici per analisi.", "Correttiva"), (dettaglio.Descrizione, dettaglio.TipoIntervento));
            dettaglio.AvariaCommand.Execute(Avaria("Scadenza 24 mesi"));
            Assert.Equal(("Eseguiti controlli 24 mesi come da Check-list con esito positivo", "Programmata", 0), (dettaglio.Descrizione, dettaglio.TipoIntervento, _domande.Count));

            (dettaglio.Descrizione, dettaglio.TipoIntervento) = ("Trovato altro", "Correttiva");
            _conferma = false;
            dettaglio.AvariaCommand.Execute(Avaria("Piastre in Scadenza"));
            Assert.Contains("Eseguita sostituzione piastra pneumatica N e R", Assert.Single(_domande));
            Assert.Equal(("Piastre pneumatiche N e R in scadenza di revisione", "Trovato altro", "Programmata"), (dettaglio.Avaria, dettaglio.Descrizione, dettaglio.TipoIntervento));
            _conferma = true;
            dettaglio.AvariaCommand.Execute(Avaria("Piastra R Scadenza"));
            Assert.Equal("Eseguita sostituzione piastra pneumatica R per prossima scadenza con esito positivo.", dettaglio.Descrizione);
            await vm.FermaAsync();
        });

        /// <summary>Data e ora dell'avaria in due campi e una casella sola nei documenti; il tempo effettivo segue gli orari finché non lo si scrive a mano.</summary>
        [Fact]
        public void DateEOrari() => SulThreadWpf(async () =>
        {
            var vm = Pagina();
            var i = _c.Comincia("1");
            await vm.AggiornaStatoAsync();
            var dettaglio = vm.Dettaglio!;
            var vista = new InterventiView { DataContext = vm };
            Disponi(vista);
            Intervento Salvato() => _c.Archivio.Trova(i.Id)!;

            Assert.Equal((new DateTime(2026, 12, 18), "08:27", "22:30", "01:15", "02:45"), (vista.DataAvaria.SelectedDate, vista.OraAvaria.Casella.Text, vista.OraInizio.Casella.Text, vista.OraFine.Casella.Text, vista.TempoEffettivo.Casella.Text));
            Assert.Equal("1:15", Salvato().OraFine); // mostrarlo non lo riscrive: i documenti già fatti restano validi
            Assert.Equal(("del 22/12/2026, passata la mezzanotte", Visibility.Visible), (dettaglio.FineIlGiornoDopo, vista.TxtGiornoDopo.Visibility));

            vista.DataAvaria.SelectedDate = new DateTime(2026, 12, 19);
            vista.OraAvaria.Ora = "09:05";
            Assert.Equal("19/12/2026 - 09:05", Salvato().DataAvaria);
            vista.DataAvaria.SelectedDate = null;
            Assert.Equal("09:05", Salvato().DataAvaria);
            vista.BtnOggi.Command.Execute(null);
            Assert.Equal((DateTime.Today, $"{DateTime.Today:dd'/'MM'/'yyyy} - 09:05"), (vista.DataAvaria.SelectedDate, Salvato().DataAvaria));

            // Calcolato: non si scrive. A mano: gli orari non lo toccano più. Tolta la spunta, lo ridanno loro.
            Assert.False(vista.TempoEffettivo.Modificabile);
            dettaglio.TempoEffettivo = "09:59";
            Assert.Equal(("02:45", null), (dettaglio.TempoEffettivo, Salvato().TempoManuale));
            vista.ChkTempo.IsChecked = true;
            Assert.Equal((true, "02:45"), (vista.TempoEffettivo.Modificabile, Salvato().TempoManuale));
            vista.TempoEffettivo.Ora = "01:30";
            vista.OraFine.Ora = "02:00";
            Assert.Equal(("01:30", "01:30", "02:00"), (vista.TempoEffettivo.Casella.Text, Salvato().TempoManuale, Salvato().OraFine));
            vista.ChkTempo.IsChecked = false;
            Assert.Equal(("03:30", null), (vista.TempoEffettivo.Casella.Text, Salvato().TempoManuale));
            vista.OraFine.Ora = "23:45";
            Assert.Equal(("01:15", Visibility.Collapsed), (vista.TempoEffettivo.Casella.Text, vista.TxtGiornoDopo.Visibility));

            // Una data di prima che non si capisce resta nei documenti, e la pagina lo dice.
            _c.Archivio.Modifica(i.Id, x => x with { DataAvaria = "ieri sera" });
            Assert.Equal(("Nei documenti c'è scritto «ieri sera», finché non scegli data e ora.", Visibility.Visible, null), (vista.TxtAvariaLibera.Text, vista.TxtAvariaLibera.Visibility, vista.DataAvaria.SelectedDate));
            vista.DataAvaria.SelectedDate = new DateTime(2026, 12, 20);
            Assert.Equal(("20/12/2026", false), (Salvato().DataAvaria, dettaglio.HaDataAvariaLibera));
            await vm.FermaAsync();
        });

        /// <summary>L'OdL si cerca da «work»; se non c'è, dalla cartella più vicina, e si dice. Toglierlo lascia il file dov'è.</summary>
        [Fact]
        public void Ordine_SiCercaDaWork() => SulThreadWpf(async () =>
        {
            const string Odl = "OdL N°=100001234567 ETR 522 (521-S1)-817 CAB2.pdf";
            var vm = Pagina();
            var i = _c.Comincia("2");
            await vm.AggiornaStatoAsync();
            var cabina = vm.Dettaglio!.Ordini.Single();
            Assert.Equal((false, "Scegli il PDF…"), (cabina.HaOrdine, cabina.ScegliOrdine));

            string scan = Path.Combine(_c.Work.Percorso, "scan.pdf");
            File.WriteAllText(scan, "odl");
            _scelti = [scan];
            cabina.ScegliOrdineCommand.Execute(null);
            Assert.True(await Attesa.FinoA(() => cabina.HaOrdine && vm.Esiti.Count > 0)); // finita la scelta: prima il pulsante non risponde
            Assert.Equal((_c.Work.Percorso, false), Assert.Single(_chiesti));
            Assert.Equal((Odl, "Sostituisci…"), (cabina.OrdineDiLavoro, cabina.ScegliOrdine));
            Assert.Contains(AllegatiMail.Cerca(_c.Archivio.Trova(i.Id)!, _c.Archivio.Trova(i.Id)!.Lavori[0], _c.Work.Percorso).File, f => Path.GetFileName(f) == Odl);

            cabina.TogliOrdineCommand.Execute(null);
            Assert.Equal((false, null), (cabina.HaOrdine, _c.Archivio.Trova(i.Id)!.Lavori[0].OrdineDiLavoro));
            Assert.Contains(Odl, _c.File(i));

            Directory.Move(_c.Work.Percorso, _c.Work.Percorso + " spostata");
            _scelti = []; // l'utente annulla
            cabina.ScegliOrdineCommand.Execute(null);
            Assert.True(await Attesa.FinoA(() => _chiesti.Count == 2));
            Assert.Equal((_c.Work.CartellaBase, false), _chiesti[1]);
            Assert.Equal((TonoEsito.Avviso, true), (vm.Esiti.Single().Tono, vm.Esiti.Single().Testo.Contains($"si comincia da «{_c.Work.CartellaBase}»")));
            Assert.False(Directory.Exists(_c.Work.Percorso)); // cercare un file non crea cartelle
            Assert.Empty(_c.Anomalie);
            await vm.FermaAsync();
        });

        /// <summary>I dati dall'alto in basso, nell'ordine chiesto dal cantiere.</summary>
        [Fact]
        public void Dati_NellOrdineGiusto() => SulThreadWpf(async () =>
        {
            var vm = Pagina();
            _c.Comincia("1");
            await vm.AggiornaStatoAsync();
            foreach (double larghezza in new[] { 1300.0, 900 })
            {
                var vista = new InterventiView { DataContext = vm };
                vista.Measure(new Size(larghezza, 2200));
                vista.Arrange(new Rect(0, 0, larghezza, 2200));
                vista.UpdateLayout();
                FrameworkElement[] ordine = [vista.LstImpianto, vista.ElencoOrdini, vista.TestiAvaria, vista.TxtAvaria, vista.TestiDescrizione, vista.TxtDescrizione, vista.DataAvaria, vista.OraAvaria, vista.DataGiorno, vista.TxtTecnico,
                    vista.OraInizio, vista.OraFine, vista.TempoEffettivo, vista.ChkTempo, vista.SceltaStrumenti, vista.ElencoPassi, vista.TxtAvvisoTimbro, vista.BtnCompilaReport, vista.BtnCompilaDdc, vista.ChkSostituzione];
                Point[] posti = [.. ordine.Select(e => e.TransformToAncestor(vista.PannelloDati).Transform(new Point(0, e.ActualHeight / 2)))];
                for (int n = 1; n < posti.Length; n++)
                    Assert.True(posti[n].Y > posti[n - 1].Y + 8 || (Math.Abs(posti[n].Y - posti[n - 1].Y) <= 8 && posti[n].X > posti[n - 1].X), $"{larghezza}: {ordine[n].Name} viene prima di {ordine[n - 1].Name}");
            }
            await vm.FermaAsync();
        });

        /// <summary>Strumenti, stato e pulsanti dei documenti stanno nei dati: «Compila NC» c'è solo con la spunta, e ogni pulsante cambia solo la sua riga.</summary>
        [Fact]
        public void Dati_UnPulsantePerDocumento() => SulThreadWpf(async () =>
        {
            var vm = Pagina();
            var i = _c.Comincia("1");
            await vm.AggiornaStatoAsync();
            var vista = new InterventiView { DataContext = vm };
            Disponi(vista);
            string Dati() => vm.Dettaglio!.Schede[0].Stato;
            Assert.Equal(["Dati", "Report Interventi", "Email", "LOG e DUMP"], vm.Dettaglio!.Schede.Select(s => s.Nome));
            Assert.Equal(["1", "2", "3", "4"], vm.Dettaglio.Schede.Select(s => s.Numero));
            Assert.Equal(("documenti da compilare", Visibility.Collapsed), (Dati(), vista.BtnCompilaNc.Visibility));
            Assert.DoesNotContain(Discendenti(vista).OfType<TextBlock>(), t => t.Text == "Compila documenti");

            await EseguiAsync(vm, vista.BtnCompilaDdc.Command);
            Assert.Equal(("compilata, da firmare", "da compilare"), (Riga(vm, "DDC"), Riga(vm, "Report")));
            Assert.Equal((0, "documenti da compilare", "Da completare"), (_c.Report.Generazioni, Dati(), vm.Elenco[0].Stato));

            await EseguiAsync(vm, vista.BtnCompilaReport.Command);
            Assert.Equal(("compilata, da firmare", "compilato", 1), (Riga(vm, "DDC"), Riga(vm, "Report"), _c.Ddc.Generazioni));
            Assert.Equal(("DDC da firmare", "Mail da preparare"), (Dati(), vm.Elenco[0].Stato));
            _c.Firma(i); // la DDC firmata a mano si riconosce da sola
            await vm.AggiornaStatoAsync();
            Assert.Equal(("firmata", "completi"), (Riga(vm, "DDC"), Dati()));
            await Operazioni("compilazione della DDC", "fine", "compilazione del Report", "fine");

            // Messa la spunta il pulsante c'è subito; finché il componente non è scritto dice che cosa manca, e i file di prima restano.
            vm.Dettaglio.SostituzioneComponente = true;
            Disponi(vista);
            Assert.Equal((Visibility.Visible, "da compilare"), (vista.BtnCompilaNc.Visibility, Dati()));
            vista.BtnCompilaNc.Command.Execute(null); // si ferma subito: non c'è niente da aspettare
            Assert.StartsWith("NC non compilata. Mancano i dati dell'apparato sostituito", vm.Esiti[0].Testo);
            var riga = vm.Dettaglio.Lavori[0].Sostituzioni.Single();
            Scegli(riga.Scelta, "PIASTRA");
            (riga.SerialRimosso, riga.SerialInstallato, riga.Revisione) = ("111", "222", "3");
            await EseguiAsync(vm, vista.BtnCompilaNc.Command);
            Assert.Equal((1, "compilata", "firmata"), (_c.Nc.Generazioni, Riga(vm, "NC"), Riga(vm, "DDC")));
            Assert.Equal("documenti da rifare", Dati()); // il Report non ha ancora il componente
            await EseguiAsync(vm, vista.BtnCompilaReport.Command);
            Assert.Equal((2, 1, "completi"), (_c.Report.Generazioni, _c.Ddc.Generazioni, Dati()));

            // La mail trova ciò che è uscito dai dati.
            Assert.Equal(["DDC", "NC", "Report"], AllegatiMail.Cerca(_c.Archivio.Trova(i.Id)!, _c.Archivio.Trova(i.Id)!.Lavori[0], _c.Work.Percorso).File.Select(f => Path.GetFileName(f).Split(' ')[0]).Order(StringComparer.Ordinal));
            await vm.FermaAsync();
        });

        /// <summary>
        /// Lasciando i «Dati» Report, DDC e NC si compilano da soli, tornando a cambiarli si aggiornano, e la mail li trova. Il pulsante «Completa intervento»
        /// non c'è più.
        /// </summary>
        [Fact]
        public void LasciandoIDati_IDocumentiSiAggiornanoDaSoli() => SulThreadWpf(async () =>
        {
            _c.Destinatari.SalvaQui(new DestinatariMail(["uno@example.com"], []));
            var vm = Pagina();
            var i = _c.Comincia("1", "2");
            _c.Archivio.Modifica(i.Id, x => x with { Avaria = "", Descrizione = "" });
            await vm.AggiornaStatoAsync();
            var vista = new InterventiView { DataContext = vm };
            Disponi(vista);
            Assert.DoesNotContain(Discendenti(vista).OfType<TextBlock>(), t => t.Text.Contains("Completa intervento", StringComparison.Ordinal));
            (int, int, int) Fatti() => (_c.Report.Generazioni, _c.Ddc.Generazioni, _c.Nc.Generazioni);
            string Report() => File.ReadAllText(Path.Combine(_c.Treno(i), NomiFiorenza.Report(_c.Archivio.Trova(i.Id)!, i.Lavori[0])));
            async Task Passa(SchedaIntervento scheda) // come con un clic, e si aspetta che abbia finito
            {
                vm.ApriSchedaCommand.Execute(vm.Dettaglio!.Schede[(int)scheda]);
                await vm.AggiornaDocumentiAsync();
                Assert.True(await Attesa.FinoA(() => !vm.InCorso));
                await vm.AggiornaStatoAsync();
            }

            await Passa(SchedaIntervento.Email); // dati a metà: nessun documento, e si dice che cosa manca
            Assert.Equal((TonoEsito.Avviso, "Documenti non ancora compilati: lo saranno da soli quando i «Dati» sono completi. Mancano l'avaria e la descrizione dell'intervento."), (vm.Esiti.Single().Tono, vm.Esiti[0].Testo));
            Assert.Equal((0, 0, 0), Fatti());
            Assert.Empty(_operazioni);

            await Passa(SchedaIntervento.Dati);
            vm.Dettaglio!.AvariaCommand.Execute(TestiRicorrenti.Avarie.Single(a => a.Etichetta == "Scadenza 12 mesi"));
            Assert.Equal((0, 0, 0), Fatti()); // scrivendo non parte niente
            await vm.AggiornaStatoAsync();
            Assert.Equal("Dati completi: i documenti si compilano da soli lasciando la scheda «Dati», o con «Prepara mail».", vm.Dettaglio.ProssimoPasso);
            await Passa(SchedaIntervento.Report);
            Assert.Equal((1, 1, 0), Fatti());
            Assert.Equal(("compilato", "compilata, da firmare"), (Riga(vm, "Report"), Riga(vm, "DDC")));
            await Operazioni("compilazione dei documenti", "fine");

            await Passa(SchedaIntervento.Email); // già a posto: niente, e il resoconto di prima resta
            await Passa(SchedaIntervento.Dati);
            await Passa(SchedaIntervento.LogDump);
            Assert.Equal((1, 1, 0), Fatti());
            Assert.Contains(vm.Esiti, e => e.Testo == "Report Cab1 e Cab2: compilato");

            // La DDC firmata a mano resta quella; cambiati i dati si rifà il Report, con la NC del componente aggiunto.
            _c.Firma(i);
            await Passa(SchedaIntervento.Dati);
            vm.Dettaglio.Descrizione = "cambiata";
            _c.Archivio.Modifica(i.Id, x => x.Con(x.Lavori[1], l => l with { Sostituzioni = [new("PIASTRA", "1", "111", "222", "3")] }));
            await Passa(SchedaIntervento.Email);
            Assert.Equal((2, 1, 1), Fatti());
            Assert.Contains("B28=cambiata", Report());
            Assert.Equal("firmata", Riga(vm, "DDC"));

            // Corretto a mano, quel campo resta così: la riga del documento lo dice.
            _c.Archivio.Modifica(i.Id, x => x with { Correzioni = new Dictionary<string, IReadOnlyDictionary<string, string>> { ["ddc/17"] = new Dictionary<string, string> { ["convoglio"] = "018" } } });
            await vm.AggiornaStatoAsync();
            Assert.EndsWith(" · 1 correzione a mano vale più dei «Dati»: si cambia con «Correggi…»", Riga(vm, "DDC"));
            _c.Archivio.Modifica(i.Id, x => x with { Correzioni = new Dictionary<string, IReadOnlyDictionary<string, string>>() });

            // Cambiati senza lasciare i «Dati», ci pensa «Prepara mail»: gli allegati sono sempre quelli di adesso.
            await Passa(SchedaIntervento.Dati);
            vm.Dettaglio.Descrizione = "cambiata ancora";
            vm.Scheda = SchedaIntervento.Email;
            await EseguiAsync(vm, vm.MailCommand);
            Assert.Contains("B28=cambiata ancora", Report());
            Assert.Equal(2, _c.Posta.Aperte.Count);
            Assert.Equal(["DDC", "NC", "Report"], _c.Posta.Aperte[1].Allegati.Select(a => Path.GetFileName(a).Split(' ')[0]).Order(StringComparer.Ordinal));
            Assert.Empty(_domande);
            Assert.Empty(_c.Anomalie);
            await vm.FermaAsync();
        });

        /// <summary>Con le mail già preparate i documenti sono quelli spediti: passare da una scheda all'altra non li rifà. Cambiando i dati sì, e si avvisa per le mail.</summary>
        [Fact]
        public void InterventoChiuso_SiRifaSoloSeCambianoIDati() => SulThreadWpf(async () =>
        {
            _c.Destinatari.SalvaQui(new DestinatariMail(["uno@example.com"], []));
            var i = _c.Comincia("1");
            await _c.Catena.DocumentiAsync(i.Id, _ => { }, CancellationToken.None);
            await _c.Catena.MailAsync(i.Id, _ => { }, CancellationToken.None);
            // Come dopo una versione nuova, che scrive un campo in un altro modo: il documento risulta di altri dati.
            _c.Archivio.Modifica(i.Id, x => x with { Generati = x.Generati.ToDictionary(g => g.Key, g => g.Value with { Dati = "di prima" }) });
            var vm = Pagina();
            await vm.AggiornaStatoAsync();
            Assert.Equal("documenti da rifare", vm.Dettaglio!.Schede[0].Stato);
            Assert.StartsWith("Le mail sono già preparate, ma i documenti non sono più quelli", vm.Dettaglio.ProssimoPasso);

            vm.ApriSchedaCommand.Execute(vm.Dettaglio.Schede[2]);
            await vm.AggiornaDocumentiAsync();
            Assert.Equal((1, 1, 0), (_c.Report.Generazioni, _c.Ddc.Generazioni, vm.Esiti.Count));

            vm.ApriSchedaCommand.Execute(vm.Dettaglio.Schede[0]);
            vm.Dettaglio.Descrizione = "corretta dopo la mail";
            vm.ApriSchedaCommand.Execute(vm.Dettaglio.Schede[2]);
            await vm.AggiornaDocumentiAsync();
            Assert.True(await Attesa.FinoA(() => !vm.InCorso && vm.Esiti.Count > 0));
            Assert.Equal((2, 2), (_c.Report.Generazioni, _c.Ddc.Generazioni));
            Assert.StartsWith("Le mail già aperte in Outlook hanno i documenti di prima", vm.Esiti[^1].Testo);
            await vm.FermaAsync();
        });

        /// <summary>Cambiati i dati mentre si compilava, appena finito si ricompila: il documento non resta indietro.</summary>
        [Fact]
        public void CambiatiMentreSiCompila_SiRifannoSubitoDopo() => SulThreadWpf(async () =>
        {
            var vm = Pagina();
            var i = _c.Comincia("1");
            await vm.AggiornaStatoAsync();
            var via = new TaskCompletionSource();
            var primo = vm.EseguiAsync("compilazione dei documenti", async (id, avanzamento, annullamento) =>
            {
                var esiti = await _c.Catena.DocumentiAsync(id, avanzamento, annullamento);
                await via.Task;
                return esiti;
            });
            vm.Dettaglio!.Descrizione = "cambiata intanto";
            vm.ApriSchedaCommand.Execute(vm.Dettaglio.Schede[1]);
            Assert.True(vm.InCorso);
            via.SetResult();
            await primo;
            string report = Path.Combine(_c.Treno(i), NomiFiorenza.Report(i, i.Lavori[0]));
            Assert.True(await Attesa.FinoA(() => !vm.InCorso && File.Exists(report) && File.ReadAllText(report).Contains("B28=cambiata intanto", StringComparison.Ordinal)));
            await vm.FermaAsync();
        });

        /// <summary>LOG e DUMP sono l'ultimo passo: senza file scaricati non è mai un avviso né «il prossimo», con i file sì, ma dopo la mail.</summary>
        [Fact]
        public void LogDump_UltimoPassoEFacoltativo() => SulThreadWpf(async () =>
        {
            var vm = Pagina();
            var i = _c.Comincia("1", "2");
            string[] cartelle = [.. i.CartelleLogDump().Select(c => Path.Combine(_c.Work.Percorso, c))];
            foreach (string cartella in cartelle) File.Delete(Path.Combine(cartella, "scaricato.log"));
            await vm.AggiornaStatoAsync();
            var passo = vm.Dettaglio!.Schede[^1];
            Assert.Equal((SchedaIntervento.LogDump, "4", "solo se richiesti", LivelloStato.Spento), (passo.Scheda, passo.Numero, passo.Stato, passo.Livello));
            Assert.All(vm.Dettaglio.PassiLogDump, r => Assert.Equal(LivelloStato.Spento, r.Livello));

            // Tutto il resto è fatto: non resta nessun passo da fare.
            _c.Destinatari.SalvaQui(new DestinatariMail(["uno@example.com"], []));
            await _c.Catena.DocumentiAsync(i.Id, _ => { }, CancellationToken.None);
            _c.Firma(i);
            await _c.PreparaMail(i);
            _c.Archivio.Modifica(i.Id, x => x with { TicketNelReport = [.. x.Lavori.Select(l => l.Ticket)] });
            await vm.AggiornaStatoAsync();
            Assert.Equal([true, true, true, false], vm.Dettaglio.Schede.Select(s => s.Fatto));
            Assert.DoesNotContain(vm.Dettaglio.Schede, s => s.Prossimo);
            Assert.False(vm.HaAperti);

            // Scaricato uno solo dei due: diventa il prossimo, e basta quello.
            File.WriteAllText(Path.Combine(cartelle[0], "scaricato.log"), "log");
            await vm.AggiornaStatoAsync();
            Assert.Equal(("ZIP da creare", true), (passo.Stato, passo.Prossimo));
            Assert.False(vm.HaAperti);
            await EseguiAsync(vm, vm.ArchiviCommand);
            Assert.Equal(("da inviare", "1 su 2"), (passo.Stato, Riga(vm, "Archivi ZIP")));
            _c.ConfiguraRete();
            await EseguiAsync(vm, vm.ReteCommand);
            Assert.Equal(("in rete", true, false), (passo.Stato, passo.Fatto, passo.Prossimo));

            // Ogni linguetta apre il suo pannello, e solo quello.
            var vista = new InterventiView { DataContext = vm };
            FrameworkElement[] pannelli = [vista.PannelloDati, vista.PannelloReport, vista.PannelloEmail, vista.PannelloLogDump];
            for (int n = 0; n < pannelli.Length; n++)
            {
                vm.ApriSchedaCommand.Execute(vm.Dettaglio.Schede[n]);
                Disponi(vista);
                Assert.Equal([pannelli[n]], pannelli.Where(p => p.Visibility == Visibility.Visible));
            }
            await vm.FermaAsync();
        });

        private static void Scegli(SceltaComponenteViewModel scelta, string testo)
        {
            scelta.Nome = testo;
            Assert.True(scelta.Conferma());
        }

        /// <summary>Scegliendo un componente l'archivio e l'anteprima della mail si aggiornano subito; quello di un altro treno non si trova.</summary>
        [Fact]
        public void Componenti_SceltiDalCatalogo_NellAnteprimaDellaMail() => SulThreadWpf(async () =>
        {
            var vm = Pagina();
            var i = _c.Comincia("1", "2");
            await vm.AggiornaStatoAsync();
            var cabina = vm.Dettaglio!.Lavori[0];
            Assert.Equal(("Catalogo attivo: ETR 421/522", true), (cabina.Catalogo, cabina.HaCatalogo));
            int avvisate = 0;
            vm.Dettaglio.PropertyChanged += (_, e) => avvisate += e.PropertyName is null or "" or nameof(DettaglioInterventoViewModel.Anteprime) ? 1 : 0;
            string Descrizione(int mail = 0) => vm.Dettaglio.Anteprime[mail].Tabella[3].Testo;

            cabina.AltroApparatoCommand.Execute(null);
            var riga = cabina.Sostituzioni.Single();
            riga.Scelta.Nome = "beta"; // è del 521
            Assert.Equal((true, "Nessun componente trovato per 421/522"), (riga.Scelta.SenzaRisultati, riga.Scelta.TestoSenzaRisultati));
            Scegli(riga.Scelta, "alfa");
            Assert.Same(riga, cabina.Sostituzioni.Single());
            riga.SerialInstallato = "222";
            Assert.Equal("Eseguita ADR con esito positivo.\nComponente sostituito: SCHEDA ALFA - P/N AL.100 - S/N installato 222", Descrizione());
            Assert.Equal("Eseguita ADR con esito positivo.", Descrizione(1)); // l'altra cabina ha la sua mail
            Assert.True(avvisate >= 3);

            // Due volte lo stesso apparato nella stessa cabina no; «NULLA RISCONTRATO» porta i suoi «###» e li toglie andandosene.
            cabina.AltroApparatoCommand.Execute(null);
            var seconda = cabina.Sostituzioni[1];
            seconda.Scelta.Nome = "alfa";
            seconda.Scelta.Conferma();
            Assert.Equal(("", "«SCHEDA ALFA» è già fra i componenti di Cab1"), (seconda.Apparato, seconda.Scelta.Errore));
            Scegli(seconda.Scelta, "nulla");
            Assert.Equal(("###", "###", "###"), (seconda.PartNumber, seconda.SerialRimosso, seconda.Revisione));
            Scegli(seconda.Scelta, "pneumatica n");
            Assert.Equal(("2/563062", "", ""), (seconda.PartNumber, seconda.SerialRimosso, seconda.Revisione));

            // La NC prevista dice le stesse cose.
            var nc = DocumentiIntervento.Previsti(_c.Archivio.Trova(i.Id)!, _c.Profilo).First(d => d.Pagina == ImcFiorenzaSiteModule.ChiaveNc);
            Assert.Equal(("SCHEDA ALFA", "AL.100", "222"), (nc.Dati["B11"], nc.Dati["C11"], nc.Dati["E11"]));
            await vm.FermaAsync();
        });

        /// <summary>Un apparato scritto prima che ci fosse il catalogo, o cambiato dal catalogo nuovo: si vede nella scheda e nel prossimo passo.</summary>
        [Fact]
        public void Componenti_FuoriDalCatalogo_SiSegnalano() => SulThreadWpf(async () =>
        {
            var vm = Pagina();
            var i = _c.Comincia("1");
            _c.Archivio.Modifica(i.Id, x => x.Con(x.Lavori[0], l => l with { Sostituzioni = [new("MODULO BETA", "BE.200", "1", "2", "3")] }));
            await vm.AggiornaStatoAsync();
            var riga = vm.Dettaglio!.Lavori[0].Sostituzioni.Single();
            Assert.Contains("non è nel catalogo ETR 421/522", riga.Scelta.Errore);
            Assert.StartsWith("In Cab1 «MODULO BETA» (P/N BE.200) non è nel catalogo ETR 421/522", vm.Dettaglio.ProssimoPasso);

            _c.Cataloghi = famiglia => famiglia == FamigliaTreni.Etr421522 ? CataloghiDiProva.Crea(famiglia, ("MODULO BETA", "BE.200")) : null;
            _c.Bus.Pubblica(new CataloghiCambiati(StatoCataloghi.Vuoto));
            Assert.False(riga.Scelta.HaErrore);
            Assert.DoesNotContain("catalogo", vm.Dettaglio.ProssimoPasso);
            await vm.FermaAsync();
        });

        /// <summary>La pagina vera, con un intervento vero: i campi mostrano e scrivono l'archivio.</summary>
        [Fact]
        public void Vista_SiCarica_EScriveNellArchivio() => SulThreadWpf(async () =>
        {
            var vm = Pagina();
            var vista = new InterventiView { DataContext = vm };
            Disponi(vista);
            Assert.Equal((Visibility.Visible, Visibility.Collapsed), (vista.PannelloVuoto.Visibility, vista.PannelloIntervento.Visibility));

            var i = _c.Comincia("1", "2");
            _c.Archivio.Modifica(i.Id, x => x.Con(x.Lavori[0], l => l with { Sostituzioni = [new("PIASTRA", "1", "2", "3", "4")] }));
            await vm.AggiornaStatoAsync();
            Disponi(vista);

            Assert.Equal((Visibility.Visible, Visibility.Visible, Visibility.Collapsed), (vista.PannelloIntervento.Visibility, vista.PannelloDati.Visibility, vista.PannelloReport.Visibility));
            Assert.Equal(("ETR522-017 Cab1 e Cab2", "Eseguire ADR", Impianti.Fiorenza), (((VoceIntervento)vista.LstInterventi.SelectedItem).Titolo, vista.TxtAvaria.Text, vista.LstImpianto.SelectedItem));
            Assert.Equal((2, 4), (vista.ElencoOrdini.Items.Count, vista.ElencoSchede.Items.Count));
            Assert.Equal((3, 3, 2), (vista.PassiLogDump.Items.Count, vista.ElencoPassi.Items.Count, vista.PassiEmail.Items.Count)); // cartelle, ZIP e rete; 2 documenti e NC; 2 mail
            vista.TxtDescrizione.Text = "scritta nella pagina";
            vista.LstImpianto.SelectedItem = Impianti.Camnago;
            vista.OraFine.Ora = "23:00";
            var scritto = _c.Archivio.Trova(i.Id)!;
            Assert.Equal(("scritta nella pagina", Impianti.Camnago, "23:00"), (scritto.Descrizione, scritto.Impianto, scritto.OraFine));
            Assert.Equal(("00:30", "00:30"), (vm.Dettaglio!.TempoEffettivo, vista.TempoEffettivo.Casella.Text));
            var selettore = Discendenti(vista.PannelloDati).OfType<ComponentSearchPicker>().Single();
            Assert.Equal(("PIASTRA", "1"), (selettore.TxtNome.Text, selettore.TxtPn.Text));
            Assert.True(selettore.TxtNome.ActualWidth > 200 && selettore.TxtPn.ActualWidth > 120, $"{selettore.TxtNome.ActualWidth} {selettore.TxtPn.ActualWidth}");
            Assert.Contains(Discendenti(vista.PannelloDati).OfType<BadgeCatalogo>(), b => b.TxtCatalogo.Text == "Catalogo attivo: ETR 421/522");
            vm.Scheda = SchedaIntervento.Email;
            Disponi(vista);
            Assert.Equal(2, vista.ElencoAnteprime.Items.Count);
            Assert.Contains(Discendenti(vista.ElencoAnteprime).OfType<TextBlock>(), t => t.Text == "scritta nella pagina\nComponente sostituito: PIASTRA - P/N 1 - S/N rimosso 2 - S/N installato 3 - Rev. 4" && t.ActualHeight > 30);
            await vm.FermaAsync();
        });

        /// <summary>
        /// Con la finestra stretta (748 è la pagina più stretta che si possa avere) i pulsanti dell'OdL e del report e la taratura vanno sotto il testo, che si legge.
        /// Larga, restano accanto.
        /// </summary>
        [Theory]
        [InlineData(748, 1)]
        [InlineData(748, 1.25)]
        [InlineData(748, 1.5)]
        [InlineData(857, 1)]
        [InlineData(857, 1.25)]
        [InlineData(857, 1.5)]
        [InlineData(1044, 1)]
        [InlineData(1044, 1.25)]
        [InlineData(1300, 1.5)]
        public void Vista_FinestraStretta_ITestiSiLeggono(double larghezza, double scala) => SulThreadWpf(async () =>
        {
            _strumenti = [new(3, "CHIAVE DINAMOMETRICA CON PROLUNGA E BUSSOLA DA 13", "QA-903", new DateOnly(2028, 1, 5), "")];
            var i = _c.Comincia("1");
            _c.Archivio.Modifica(i.Id, x => x.Con(x.Lavori[0], l => l with { OrdineDiLavoro = "OdL N°=100001234567 ETR 522 (521-S1)-017 Cab1 & Cab2.pdf" }) with
            {
                Strumenti = [new(1, "CHIAVE DINAMOMETRICA", "QA-900", DateOnly.FromDateTime(InterventoDiProva.Giorno).AddDays(9), ""), new(2, "TRONCHESE", "QA-901", null, "")],
            });
            var vm = Pagina();
            var vista = new InterventiView { DataContext = vm, UseLayoutRounding = true };
            Scala(vista, larghezza, scala);

            var ordine = (FrameworkElement)vista.ElencoOrdini.ItemContainerGenerator.ContainerFromIndex(0);
            var nome = Discendenti(ordine).OfType<TextBlock>().Single(t => t.Text.StartsWith("OdL N°", StringComparison.Ordinal));
            var sostituisci = Discendenti(ordine).OfType<Button>().Single(b => b.Content is "Sostituisci…");
            Assert.True(nome.ActualWidth > 120 && ordine.ActualHeight < 170, $"nome dell'OdL largo {nome.ActualWidth}, riga alta {ordine.ActualHeight}");
            Assert.Equal(larghezza < 1000, Sotto(sostituisci, nome));
            Assert.Empty(Tagliati(ordine));

            for (int n = 0; n < 2; n++)
            {
                var riga = (FrameworkElement)vista.SceltaStrumenti.ElencoScelti.ItemContainerGenerator.ContainerFromIndex(n);
                var taratura = Discendenti(riga).OfType<TextBlock>().Single(t => t.Name == "Scritta");
                var strumento = Discendenti(riga).OfType<TextBlock>().First(t => t.Inlines.Count > 1);
                Assert.True(strumento.ActualWidth > 80 && riga.ActualHeight < 120, $"strumento {n} largo {strumento.ActualWidth}, riga alta {riga.ActualHeight}");
                if (n == 0) Assert.Equal(larghezza < 1000, Sotto(taratura, strumento));
                Assert.Empty(Tagliati(riga));
            }
            Assert.Empty(Tagliati(vista.SceltaStrumenti.ElencoDisponibili)); // il numero di serie è in fondo al pulsante

            vm.Scheda = SchedaIntervento.Report;
            await vm.AggiornaStatoAsync();
            Scala(vista, larghezza, scala);
            Assert.Equal("Nessun report caricato", vista.SchedaReport.TxtNomeReport.Text);
            Assert.True(vista.SchedaReport.TxtNomeReport.ActualWidth > 150, $"nome del report largo {vista.SchedaReport.TxtNomeReport.ActualWidth}");
            Assert.Equal(larghezza < 900, Sotto(vista.SchedaReport.BtnSpostaReport, vista.SchedaReport.TxtNomeReport));
            Assert.Empty(Tagliati(vista.SchedaReport)); // anche la frase accanto a «Scrivi nel report»
            await vm.FermaAsync();

            static bool Sotto(FrameworkElement e, FrameworkElement testo) => e.TranslatePoint(default, testo).Y >= testo.ActualHeight;
        });

        private static void Scala(FrameworkElement vista, double larghezza, double scala)
        {
            Disponi(vista, larghezza, 900); // con la barra di scorrimento, che toglie altro spazio
            VisualTreeHelper.SetRootDpi(vista, new DpiScale(scala, scala)); // vale per ciò che c'è già
            foreach (var e in Discendenti(vista).OfType<UIElement>()) e.InvalidateMeasure();
            Disponi(vista, larghezza, 900);
        }

        /// <summary>Ciò che non sta nel suo posto; meno di un pixel è solo l'arrotondamento.</summary>
        private static IEnumerable<string> Tagliati(DependencyObject radice) => Discendenti(radice).OfType<FrameworkElement>()
            .Where(e => LayoutInformation.GetLayoutClip(e)?.Bounds is { } taglio && (taglio.Width < e.ActualWidth - 1 || taglio.Height < e.ActualHeight - 1))
            .Select(e => $"{e.GetType().Name} «{e.Name}» {e.ActualWidth:0.#}x{e.ActualHeight:0.#} -> {LayoutInformation.GetLayoutClip(e).Bounds.Size}");

        // ------------------------------------------------------------------ Report Interventi e strumenti

        private static CampoReportViewModel Campo(InterventiViewModel vm, string colonna) => vm.Report.Campi.Single(c => c.Colonna == colonna);

        /// <summary>Un comando del report: dice che cosa sta facendo, e alla fine com'è andata.</summary>
        private async Task<string> ReportAsync(InterventiViewModel vm, System.Windows.Input.ICommand comando)
        {
            int prima = _avvisi.Count;
            Assert.True(comando.CanExecute(null));
            comando.Execute(null);
            Assert.True(vm.Report.Occupato);
            Assert.True(await Attesa.FinoA(() => _avvisi.Count > prima));
            Assert.False(vm.Report.Occupato);
            return _avvisi[^1];
        }

        /// <summary>Un intervento a due cabine con la scheda del report aperta; il report è su SharePoint, o già in «work».</summary>
        private async Task<(InterventiViewModel Vm, Intervento Intervento)> ConIlReport(bool inWork, Func<Intervento, Intervento>? modifica = null)
        {
            string dove = inWork ? _c.Work.Percorso : _c.CartellaReport;
            ReportDiProva.SuDisco(dove);
            var i = _c.Comincia("1", "2");
            if (modifica is not null) i = _c.Archivio.Modifica(i.Id, modifica)!;
            var vm = Pagina();
            vm.Scheda = SchedaIntervento.Report;
            if (inWork) Assert.True(await Attesa.FinoA(() => vm.Report.Campi.Count > 0 && !vm.Report.Occupato));
            return (vm, i);
        }

        /// <summary>Come a Milano: si sposta, i campi sono già compilati, si scrive una riga per volta, si riporta.</summary>
        [Fact]
        public void Report_SpostaScriviRiporta() => SulThreadWpf(async () =>
        {
            var (vm, i) = await ConIlReport(inWork: false);
            await vm.AggiornaStatoAsync();
            Assert.Equal(("Nessun report caricato", false, false), (vm.Report.NomeReport, vm.Report.ScriviReportCommand.CanExecute(null), vm.Report.RiportaReportCommand.CanExecute(null)));
            Assert.Equal([ReportDiProva.Nome], ReportDiProva.Nomi(_c.CartellaReport)); // aprire la scheda non lo sposta

            Assert.Equal("Fatto: Report spostato e campi caricati con successo!", await ReportAsync(vm, vm.Report.SpostaReportCommand));
            Assert.Equal((ReportDiProva.Nome, 26), (vm.Report.NomeReport, vm.Report.Campi.Count));
            Assert.Equal(("1250031", "ETR521-S1", "Treno 17 Cab 1", "22:30", "Iscot - Verdi M."), (Campo(vm, "D").Valore, Campo(vm, "J").Valore, Campo(vm, "K").Valore, Campo(vm, "H").Valore, Campo(vm, "X").Valore));
            Assert.Equal(["1250031", "1250032"], Campo(vm, "D").Voci);

            Campo(vm, "Z").Valore = "nota a mano";
            Assert.Equal("Fatto: Report salvato e verificato nel foglio «Interventi Service 2026», riga 3.", await ReportAsync(vm, vm.Report.ScriviReportCommand));
            Assert.Equal(["1250031"], _c.Archivio.Trova(i.Id)!.TicketNelReport);
            Assert.Equal(("Report Interventi scritto: Interventi Service 2026, riga 3", "scritto in parte"), (_finiti[^1].Esiti.Single().Testo, vm.Dettaglio!.Schede[1].Stato));

            // Il ticket dell'altra cabina: cambiano i suoi campi, resta ciò che il tecnico ha scritto.
            Campo(vm, "D").Valore = "1250032";
            Assert.Equal(("Treno 17 Cab 2", "nota a mano"), (Campo(vm, "K").Valore, Campo(vm, "Z").Valore));
            Assert.EndsWith("riga 4.", await ReportAsync(vm, vm.Report.ScriviReportCommand));
            Assert.Equal(("scritto", true), (vm.Dettaglio.Schede[1].Stato, vm.Dettaglio.Schede[1].Fatto));

            const string nome = "Report Interventi Treno Rock ETR421-521FNM 221226 02_00 Verdi M.xlsx";
            Assert.Equal($"Fatto: Report riportato con successo nella cartella d'origine come:\n{nome}", await ReportAsync(vm, vm.Report.RiportaReportCommand));
            Assert.Equal((0, "Nessun report caricato"), (vm.Report.Campi.Count, vm.Report.NomeReport));
            var scritto = new FileReport(System.IO.File.ReadAllBytes(Path.Combine(_c.CartellaReport, nome)));
            Assert.Equal((4, "1250031", "1250032", "nota a mano", "01:15"), (scritto.Ultima, scritto.Riga(3)["D"], scritto.Riga(4)["D"], scritto.Riga(3)["Z"], scritto.Riga(4)["I"]));
            Assert.Empty(_domande);
            await vm.FermaAsync();
        });

        /// <summary>Con il report già in «work» i campi si caricano da soli; seguono i dati dell'intervento finché il tecnico non li tocca.</summary>
        [Fact]
        public void Report_CampiDallIntervento() => SulThreadWpf(async () =>
        {
            var (vm, i) = await ConIlReport(inWork: true);
            Campo(vm, "Q").Valore = "scritta qui";
            _c.Archivio.Modifica(i.Id, x => x with { OraFine = "2:00", Descrizione = "dall'intervento", Impianto = Impianti.Camnago });
            Assert.True(await Attesa.FinoA(() => Campo(vm, "I").Valore == "2:00"));
            Assert.Equal(("scritta qui", "Camnago"), (Campo(vm, "Q").Valore, Campo(vm, "C").Valore));

            vm.Report.PulisciCampiCommand.Execute(null);
            await vm.AggiornaStatoAsync(); // tornando sulla finestra non si riempiono di nuovo
            Assert.All(vm.Report.Campi, c => Assert.Equal(string.Empty, c.Valore));
            Assert.StartsWith("Avviso: I campi sono tutti vuoti", await ReportAsync(vm, vm.Report.ScriviReportCommand));

            Assert.Equal("Fatto: Il file 'Report Interventi' era già presente in work. I campi sono stati caricati.", await PerSpostareAsync(vm));
            Assert.Equal("dall'intervento", Campo(vm, "Q").Valore);

            // Un altro intervento: campi suoi.
            var altro = _c.Archivio.Aggiungi(InterventoDiProva.Crea("2") with { Id = "altro", Tecnico = "Mai Visto Z" });
            vm.Scegli(altro.Id);
            Assert.True(await Attesa.FinoA(() => Campo(vm, "K").Valore == "Treno 17 Cab 2"));
            Assert.Equal("Iscot - Mai Visto Z", Campo(vm, "X").Voci[^1]); // non è nel menu del file: si aggiunge
            await vm.FermaAsync();
        });

        private async Task<string> PerSpostareAsync(InterventiViewModel vm)
        {
            Directory.CreateDirectory(_c.CartellaReport);
            return await ReportAsync(vm, vm.Report.SpostaReportCommand);
        }

        /// <summary>Due apparati nello stesso ticket: scegliendone l'altro si riempiono i suoi seriali.</summary>
        [Fact]
        public void Report_DueApparatiNelloStessoTicket() => SulThreadWpf(async () =>
        {
            var (vm, _) = await ConIlReport(inWork: true, x => x with
            {
                Lavori = [x.Lavori[0] with { Sostituzioni = [new("PIASTRA PNEUMATICA N", "2/563062", "111", "222", "04"), new("PIASTRA PNEUMATICA R", "2/563063", "333", "444", "05")] }],
            });
            var apparato = Campo(vm, "R");
            Assert.Equal((TipoCampoReport.SceltaLibera, "2/563062 PIASTRA PNEUMATICA N", "111", "222"), (apparato.Tipo, apparato.Valore, Campo(vm, "S").Valore, Campo(vm, "V").Valore));
            apparato.Valore = "2/563063 PIASTRA PNEUMATICA R";
            Assert.Equal(("333", "05", "2/563063 PIASTRA PNEUMATICA R", "444"), (Campo(vm, "S").Valore, Campo(vm, "T").Valore, Campo(vm, "U").Valore, Campo(vm, "V").Valore));
            apparato.Valore = "un altro pezzo";
            Assert.Equal("333", Campo(vm, "S").Valore);
            await vm.FermaAsync();
        });

        [Fact]
        public void Report_ErroriDettiAlTecnico() => SulThreadWpf(async () =>
        {
            var (vm, _) = await ConIlReport(inWork: false);
            string file = Path.Combine(_c.CartellaReport, ReportDiProva.Nome);
            System.IO.File.WriteAllBytes(file, [1, 2, 3]);
            Assert.StartsWith("Avviso: Il file del report non si legge", await ReportAsync(vm, vm.Report.SpostaReportCommand));
            Assert.Equal((true, 0, true), (vm.Report.HaErrore, vm.Report.Campi.Count, vm.Report.RiportaReportCommand.CanExecute(null))); // resta visibile, e si può riportare
            System.IO.File.Delete(Path.Combine(_c.Work.Percorso, ReportDiProva.Nome));
            Assert.Contains("collega", await ReportAsync(vm, vm.Report.SpostaReportCommand));
            Assert.Contains("IMC Fiorenza: spostamento del report", _c.Anomalie);
            await vm.FermaAsync();
        });

        /// <summary>La pagina vera: i menu mostrano il valore, e scegliere nella pagina cambia il campo.</summary>
        [Fact]
        public void Report_Vista() => SulThreadWpf(async () =>
        {
            _strumenti = [new(1, "Chiave dinamometrica", "ABC 123", new DateOnly(2027, 7, 16), "")];
            var (vm, i) = await ConIlReport(inWork: true);
            Assert.True(await Attesa.FinoA(() => Campo(vm, "O").Valore == "Si")); // il campo segue l'intervento appena si vedono i file scaricati
            var vista = new InterventiView { DataContext = vm };
            Disponi(vista);
            Assert.Equal((Visibility.Collapsed, Visibility.Visible), (vista.PannelloDati.Visibility, vista.PannelloReport.Visibility));
            Assert.Equal((ReportDiProva.Nome, 26), (vista.SchedaReport.TxtNomeReport.Text, vista.SchedaReport.CampiReport.Items.Count));

            ComboBox Menu(string nome) => Discendenti(vista.SchedaReport).OfType<ComboBox>().Single(c => System.Windows.Automation.AutomationProperties.GetName(c) == nome);
            Assert.Equal(("1250031", "Si", "Iscot - Verdi M."), (Menu("Ticket").SelectedItem, Menu("Scarico dati").SelectedItem, Menu("TECNICO HRSTS").SelectedItem));
            Menu("Ticket").SelectedItem = "1250032";
            Assert.Equal(("1250032", "Treno 17 Cab 2"), (Campo(vm, "D").Valore, Campo(vm, "K").Valore));

            // Cambiando intervento cambiano anche le voci del menu: il valore nuovo resta.
            var altro = _c.Archivio.Aggiungi(InterventoDiProva.Crea("1") with { Id = "altro", Lavori = [InterventoDiProva.Crea("1").Lavori[0] with { Ticket = "1250077" }] });
            vm.Scegli(altro.Id);
            Assert.True(await Attesa.FinoA(() => Campo(vm, "D").Voci.Contains("1250077")));
            Disponi(vista);
            Assert.Equal(("1250077", "1250077"), (Campo(vm, "D").Valore, Menu("Ticket").SelectedItem));

            // Gli strumenti stanno nei dati, sopra ai pulsanti dei documenti: vanno nel foglio di lavoro, non qui.
            Assert.DoesNotContain(Discendenti(vista.PannelloReport), d => d is SceltaStrumentiView);
            vm.Scheda = SchedaIntervento.Dati;
            Disponi(vista);
            Assert.Contains(Discendenti(vista.PannelloDocumenti), d => ReferenceEquals(d, vista.SceltaStrumenti));
            vm.Dettaglio!.Strumenti.AggiungiCommand.Execute(vm.Dettaglio.Strumenti.Disponibili[0]);
            Assert.Equal("ABC 123", DocumentiIntervento.Previsti(_c.Archivio.Trova("altro")!, _c.Profilo)[0].Dati["G45"]);
            Assert.False(vm.Dettaglio.HaStrumentiDiTroppo);
            Assert.Empty(_avvisi);
            Assert.NotEqual(i.Id, vm.Dettaglio.Id);
            await vm.FermaAsync();
        });

        /// <summary>La rotella sopra un menu chiuso, anche digitabile, fa scorrere la pagina: una voce cambiata senza accorgersene finirebbe nel report di tutti.</summary>
        [Fact]
        public void Report_LaRotellaScorreLaPagina() => SulThreadWpf(async () =>
        {
            var (vm, _) = await ConIlReport(inWork: true);
            var vista = new InterventiView { DataContext = vm };
            Disponi(vista, altezza: 500);
            ComboBox[] menu = [.. Discendenti(vista.SchedaReport).OfType<ComboBox>()];
            Assert.Contains(menu, m => m.IsEditable);
            Assert.Contains(menu, m => !m.IsEditable);
            string[] prima = [.. vm.Report.Campi.Select(c => c.Valore)];
            foreach (var m in menu)
            {
                vista.PannelloReport.ScrollToTop();
                vista.UpdateLayout();
                var rotella = new MouseWheelEventArgs(Mouse.PrimaryDevice, 0, -120) { RoutedEvent = UIElement.PreviewMouseWheelEvent };
                m.RaiseEvent(rotella);
                vista.UpdateLayout();
                Assert.Equal((true, 40d), (rotella.Handled, vista.PannelloReport.VerticalOffset));
            }
            Assert.Equal(prima, vm.Report.Campi.Select(c => c.Valore));
            await vm.FermaAsync();
        });

        /// <summary>Gli strumenti dell'ultimo lavoro dello stesso genere si rimettono con un clic, con la scadenza di adesso e senza quelli scaduti.</summary>
        [Fact]
        public void Strumenti_ComeLUltimaVolta() => SulThreadWpf(async () =>
        {
            Strumento Chiave(int anno) => new(1, "Chiave", "ABC 123", new DateOnly(anno, 7, 16), "");
            Strumento scaduto = new(3, "Pinza", "PIN 1", DateOnly.FromDateTime(InterventoDiProva.Giorno).AddDays(-1), "");
            _strumenti = [Chiave(2028), new(2, "Generatore", "GEN 1", null, ""), scaduto];
            var primo = _c.Comincia("1");
            _c.Archivio.Modifica(primo.Id, x => x with { Strumenti = [Chiave(2027), new(9, "Tolto dal database", "ZZZ", null, ""), scaduto] });
            var secondo = _c.Archivio.Aggiungi(InterventoDiProva.Crea("2") with { Id = "secondo" });
            var vm = Pagina();
            vm.Scegli(secondo.Id);

            var strumenti = vm.Dettaglio!.Strumenti;
            Assert.Equal((true, "Come l'ultima volta: ABC 123"), (strumenti.HaUltimi, strumenti.TestoUltimi));
            strumenti.UltimiCommand.Execute(null);
            Assert.Equal(new DateOnly(2028, 7, 16), _c.Archivio.Trova(secondo.Id)!.Strumenti.Single().Scadenza);
            Assert.False(strumenti.HaUltimi);
            await vm.FermaAsync();
        });

        /// <summary>Cartella e cestino stanno sulla riga, e valgono per quella: anche per un intervento che non è quello a video, che resta aperto.</summary>
        [Fact]
        public void Riga_CartellaECestino() => SulThreadWpf(async () =>
        {
            var primo = _c.Comincia("1");
            var secondo = _c.Archivio.Aggiungi(InterventoDiProva.Crea("2") with { Id = "secondo", Cartelle = [new("ETR522_099FNM", ["LOG"])] });
            var vm = Pagina();
            vm.Scegli(primo.Id);
            var vista = new InterventiView { DataContext = vm };
            Disponi(vista);
            ListBoxItem Riga(string id) => (ListBoxItem)vista.LstInterventi.ItemContainerGenerator.ContainerFromItem(vm.Elenco.Single(v => v.Id == id));
            Button[] Tastini(string id) => [.. Discendenti(Riga(id)).OfType<Button>()];
            Assert.Equal((2, true, false), (Tastini(primo.Id).Length, Visibili(primo.Id), Visibili(secondo.Id)));
            bool Visibili(string id) => ((StackPanel)Tastini(id)[0].Parent).Visibility == Visibility.Visible;
            void Premi(Button tasto) => tasto.Command.Execute(tasto.CommandParameter);

            Premi(Tastini(secondo.Id)[0]);
            Assert.Equal([Path.Combine(_c.Work.Percorso, "ETR522_099FNM")], _aperti);
            Assert.Equal(primo.Id, vm.Scelto!.Id);
            Premi(Tastini(secondo.Id)[1]);
            Assert.StartsWith($"Togliere «{secondo.Titolo}» dall'elenco?", Assert.Single(_domande));
            Assert.Equal([primo.Id], vm.Elenco.Select(v => v.Id));
            Assert.Equal((primo.Id, primo.Id), (vm.Scelto!.Id, vm.Dettaglio!.Id));
            await vm.FermaAsync();
        });

        /// <summary>In alto ci sono subito le schede: niente testata né titolo. Il riquadro del lavoro c'è solo mentre dura e finché non se n'è chiuso il resoconto.</summary>
        [Fact]
        public void InAlto_SoloLeSchede() => SulThreadWpf(async () =>
        {
            _c.Comincia("1");
            var vm = Pagina();
            await vm.AggiornaStatoAsync();
            var vista = new InterventiView { DataContext = vm };
            Disponi(vista);
            Assert.DoesNotContain(Discendenti(vista).OfType<TextBlock>(), t => t.Text is "Interventi" or "Nuovo intervento");
            Assert.True(vista.ElencoSchede.TranslatePoint(default, vista).Y < 30);
            Assert.Equal(Visibility.Collapsed, vista.RiquadroLavoro.Visibility);
            double prima = vista.PannelloDati.ActualHeight;

            var via = new TaskCompletionSource();
            var lavoro = vm.EseguiAsync("prova", async (_, _, _) => { await via.Task; return [new(TonoEsito.Fatto, "finito")]; });
            Disponi(vista);
            Assert.Equal((Visibility.Visible, "Un momento…"), (vista.RiquadroLavoro.Visibility, vista.TxtAvanzamento.Text));
            Assert.True(vista.ElencoSchede.TranslatePoint(default, vista).Y < 30); // le schede non si spostano da sotto il mouse
            via.SetResult();
            await lavoro;
            Disponi(vista);
            Assert.Equal((Visibility.Visible, 1), (vista.RiquadroLavoro.Visibility, vista.ElencoEsiti.Items.Count));
            vista.BtnChiudiEsiti.Command.Execute(null);
            Disponi(vista);
            Assert.Equal((Visibility.Collapsed, prima), (vista.RiquadroLavoro.Visibility, vista.PannelloDati.ActualHeight));
            await vm.FermaAsync();
        });

        /// <summary>La ricerca non nasconde l'intervento a video, che si riconosce solo dalla sua riga; la scheda aperta resta passando a un altro.</summary>
        [Fact]
        public void Ricerca_EScheda() => SulThreadWpf(async () =>
        {
            _c.Comincia("1");
            _c.Archivio.Aggiungi(InterventoDiProva.Crea("2") with { Id = "camnago", Impianto = Impianti.Camnago, Tecnico = "Neri B" });
            var vm = Pagina();
            var vista = new InterventiView { DataContext = vm };
            Disponi(vista);
            vm.Scegli("camnago");
            vm.ApriSchedaCommand.Execute(vm.Dettaglio!.Schede[2]);

            vm.Ricerca = "cab1 1250031";
            Disponi(vista);
            Assert.Equal((2, "camnago", false), (vista.LstInterventi.Items.Count, vm.Scelto!.Id, vm.NessunoTrovato));
            vm.Ricerca = "nessuno così";
            Disponi(vista);
            Assert.True(vm.NessunoTrovato);
            Assert.Same(vm.Scelto, Assert.Single(vista.LstInterventi.Items.Cast<object>()));
            Assert.Same(vm.Scelto, vista.LstInterventi.SelectedItem);
            vm.Scegli(vm.Elenco.First(v => v.Id != "camnago").Id); // dalla Panoramica: la ricerca non lo nasconde
            Disponi(vista);
            Assert.Same(vm.Scelto, vista.LstInterventi.SelectedItem);
            Assert.NotEqual("camnago", vm.Dettaglio!.Id);
            vm.Scegli("camnago");
            vm.Ricerca = "neri";
            Disponi(vista);
            Assert.Equal((1, "camnago"), (vista.LstInterventi.Items.Count, vm.Scelto!.Id));
            Assert.Same(vm.Scelto, vista.LstInterventi.SelectedItem);
            vm.Ricerca = "";
            vm.Scelto = vm.Elenco.First(v => v.Id != "camnago");
            Assert.Equal([SchedaIntervento.Email], vm.Dettaglio!.Schede.Where(s => s.Aperta).Select(s => s.Scheda));
            await vm.FermaAsync();
        });

        // ------------------------------------------------------------------ LOG e DUMP dalla Panoramica

        [Fact]
        public void Comprimi_UnaCartellaAScelta() => SulThreadWpf(async () =>
        {
            var i = _c.Comincia("1", "2");
            var vm = LogDump();

            await vm.ComprimiAsync(); // nessuna cartella scelta
            Assert.Empty(_operazioni);

            _cartella = _c.Work.Blueprints;
            await vm.ComprimiAsync();
            Assert.StartsWith("In «Blueprints» non c'è nessuna cartella LOG o DUMP", vm.Esiti.Single().Testo);

            _cartella = _c.Work.Percorso;
            await vm.ComprimiAsync();
            Assert.Equal("Creati 2 archivi ZIP", vm.Esiti.Single().Testo);
            Assert.Equal(2, _c.File(i).Length);
            Assert.Equal("ZIP dei LOG e DUMP", _finiti[^1].Titolo);
        });

        /// <summary>La cartella scelta sparisce: lo si dice in italiano, e i pulsanti tornano.</summary>
        [Fact]
        public void Comprimi_CartellaSparita_LoDiceInItaliano() => SulThreadWpf(async () =>
        {
            var vm = LogDump();
            _cartella = Path.Combine(_c.Work.Percorso, "ETR521 017 tolta");

            await vm.ComprimiAsync();

            Assert.Equal((TonoEsito.Errore, "Non riuscito: la cartella non c'è più."), (vm.Esiti.Single().Tono, vm.Esiti.Single().Testo));
            Assert.False(vm.InCorso);
        });

        [Fact]
        public void InRete_ChiedeLaConnessione_ESenzaZipNonSiCollega() => SulThreadWpf(async () =>
        {
            var i = _c.Comincia("1");
            var vm = LogDump();
            _cartella = _c.Treno(i);

            await vm.InviaAsync();
            Assert.Equal((1, TonoEsito.Avviso), (_configurazioni, vm.Esiti.Single().Tono)); // la finestra si apre da sola; chiusa senza salvare, si dice

            _configura = _c.ConfiguraRete;
            await vm.InviaAsync();
            Assert.Equal(2, _configurazioni);
            Assert.EndsWith("non c'è nessun file .zip: non è stato inviato nulla.", vm.Esiti.Single().Testo);
            Assert.Empty(_c.Server.Richieste);

            await vm.ComprimiAsync();
            _conferma = false;
            await vm.InviaAsync();
            Assert.Empty(_c.Server.Richieste);
            Assert.Contains(".zip", _domande[^1]);

            _conferma = true;
            await vm.InviaAsync();
            Assert.Equal("In rete: inviato 1 archivio", vm.Esiti.Single().Testo);
            Assert.Equal((2, 0), (_configurazioni, _c.Server.Aperte));
        });

        private static void Disponi(FrameworkElement vista, double larghezza = 1200, double altezza = 2400)
        {
            vista.Measure(new Size(larghezza, altezza));
            vista.Arrange(new Rect(0, 0, larghezza, altezza));
            vista.UpdateLayout();
        }

        private static IEnumerable<DependencyObject> Discendenti(DependencyObject radice)
        {
            for (int n = 0; n < VisualTreeHelper.GetChildrenCount(radice); n++)
            {
                var figlio = VisualTreeHelper.GetChild(radice, n);
                yield return figlio;
                foreach (var altro in Discendenti(figlio)) yield return altro;
            }
        }
    }
}
