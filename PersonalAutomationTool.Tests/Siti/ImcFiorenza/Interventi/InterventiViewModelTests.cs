using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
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
        private IReadOnlyList<Strumento> _strumenti = [];
        private string? _cartella;
        private bool _conferma = true;
        private int _configurazioni;
        private Action? _configura;

        public void Dispose() => _c.Dispose();

        private sealed class Fine(Action azione) : IDisposable
        {
            public void Dispose() => azione();
        }

        private IDisposable Inizia(string operazione)
        {
            _operazioni.Add(operazione);
            return new Fine(() => _operazioni.Add("fine"));
        }

        private InterventiViewModel Pagina(Action<Intervento, DocumentoPrevisto>? correggi = null) =>
            new(_c.Archivio, _c.Catena, _c.Gestione, () => _strumenti, famiglia => _c.Cataloghi(famiglia), _c.Work, _c.Profilo, _c.Bus, Inizia, _c.Anomalia,
                new DialoghiInterventi(d => { _domande.Add(d); return _conferma; }, _ => _scelti, file => { _aperti.Add(file); return null; }, (testo, tono) => _avvisi.Add($"{tono}: {testo}")))
            {
                Correggi = correggi,
                Finito = (i, esiti) => _finiti.Add((i.Titolo, esiti)),
                ApertiCambiati = _numeri.Add,
            };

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
            Assert.Equal((true, false, false), (vm.Vuoto, vm.HaAperti, vm.CompletaCommand.CanExecute(null)));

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
            Assert.Equal("2 H - 45 M", vm.Dettaglio.Durata);
            Assert.False(vm.Dettaglio.HaVuoti);
            Assert.Equal("Da completare", vm.Elenco[0].Stato);

            await EseguiAsync(vm, vm.CompletaCommand);
            Assert.Equal([Path.Combine(_c.Treno(nuovo), "DDC ETR522-017 Cab1 IMC Fiorenza 211226 Verdi M.pdf")], _aperti); // la DDC da firmare si apre da sola
            Assert.Equal("compilata, da firmare", Riga(vm, "DDC"));
            Assert.Equal("1 su 1", Riga(vm, "Archivi ZIP"));
            Assert.StartsWith("Firma la DDC", vm.Dettaglio.ProssimoPasso);
            Assert.Equal(["completamento di un intervento", "fine"], _operazioni);

            _c.Firma(nuovo);
            await vm.AggiornaStatoAsync(); // tornando sulla finestra
            Assert.Equal("firmata", Riga(vm, "DDC"));
            await EseguiAsync(vm, vm.CompletaCommand);
            Assert.Single(_c.Posta.Aperte);
            Assert.Equal("bozza aperta in Outlook il 22/12 alle 02:00", Riga(vm, "Mail"));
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
            vm.Dettaglio!.Lavori[0].ScegliOrdineCommand.Execute(null);
            Assert.True(await Attesa.FinoA(() => vm.Dettaglio.Lavori[0].HaOrdine));
            Assert.Equal("OdL ETR 522 (521-S1)-017 CAB1.pdf", vm.Dettaglio.Lavori[0].OrdineDiLavoro);
            Assert.Contains(vm.Esiti, e => e.Tono == TonoEsito.Avviso && e.Testo.StartsWith("Manca il numero dell'avviso di Cab1", StringComparison.Ordinal));
            vm.Dettaglio.Lavori[0].Avviso = "10000765432";
            await vm.AggiornaStatoAsync();
            Assert.Equal("OdL ETR 522 (521-S1)-017 CAB1.pdf", vm.Dettaglio.Lavori[0].OrdineDiLavoro); // non è ancora intero
            vm.Dettaglio.Lavori[0].Avviso = "100007654321";
            Assert.True(await Attesa.FinoA(() => vm.Dettaglio.Lavori[0].OrdineDiLavoro == "OdL N°=100007654321 ETR 522 (521-S1)-017 CAB1.pdf"));
            Assert.Equal("scansione.pdf", System.IO.File.ReadAllText(Path.Combine(_c.Treno(i), "OdL N°=100007654321 ETR 522 (521-S1)-017 CAB1.pdf")));
            Assert.DoesNotContain("OdL ETR 522 (521-S1)-017 CAB1.pdf", _c.File(i));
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

            // Una copia della DDC non parte accanto a quella vera; una foto non diventa un PDF; l'OdL di un altro treno non cambia nome per entrare.
            string[] prima = _c.File(i);
            _scelti = [File("OdL N°=100001234567 ETR 522 (521-S1)-018 CAB1.pdf")];
            vm.Dettaglio.Lavori[0].ScegliOrdineCommand.Execute(null);
            Assert.True(await Attesa.FinoA(() => vm.Esiti.Any(e => e.Testo.Contains("di un altro treno"))));
            await vm.AggiungiFileAsync([File("DDC ETR522-017 Cab2 IMC Fiorenza 211226 Verdi M (1).pdf")]);
            Assert.Contains("si allegano da soli", vm.Esiti.Single().Testo);
            _scelti = [File("foto.jpg")];
            vm.Dettaglio.Lavori[0].ScegliOrdineCommand.Execute(null);
            Assert.True(await Attesa.FinoA(() => vm.Esiti.Any(e => e.Testo.Contains("non è un PDF"))));
            Assert.Equal(prima, _c.File(i));
            Assert.Empty(_c.Anomalie);
            await vm.FermaAsync();
        });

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
                Assert.Equal("scan.pdf", vm.Dettaglio!.Lavori[0].OrdineDiLavoro);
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

        /// <summary>Un apparato in più nella stessa cabina: una NC in più, con il suo ticket. Tolto, torna una sola.</summary>
        [Fact]
        public void Apparati_AggiuntiETolti() => SulThreadWpf(async () =>
        {
            var vm = Pagina();
            var i = _c.Comincia("1");
            await vm.AggiornaStatoAsync();
            var cabina = vm.Dettaglio!.Lavori.Single();
            Assert.False(cabina.ConSostituzione);

            vm.Dettaglio.Avaria = "Piastra pneumatica in scadenza di revisione";
            var prima = cabina.Sostituzioni.Single();
            Assert.Equal(("PIASTRA PNEUMATICA N", "1250031", false), (prima.Apparato, prima.TicketDellaCabina, prima.Toglibile));
            prima.SerialRimosso = "111";
            Assert.Same(prima, cabina.Sostituzioni.Single()); // scrivendo il campo non si ricrea: il cursore resta dov'è

            cabina.AltroApparatoCommand.Execute(null);
            var seconda = cabina.Sostituzioni[1];
            Assert.Equal(("PIASTRA PNEUMATICA R", "2/563062", "", true), (seconda.Apparato, seconda.PartNumber, seconda.SerialRimosso, seconda.Toglibile));
            seconda.Ticket = " SR1250099 ";
            Assert.Equal("1250099", seconda.Ticket);
            Assert.Equal(["", "1250099"], _c.Archivio.Trova(i.Id)!.Lavori[0].Sostituzioni.Select(s => s.Ticket));
            await vm.AggiornaStatoAsync();
            Assert.Equal(2, vm.Dettaglio.Passi.Count(p => p.Titolo.StartsWith("NC Cab1 SR", StringComparison.Ordinal)));
            Disponi(new InterventiView { DataContext = vm });

            seconda.TogliCommand.Execute(null);
            Assert.Equal("111", cabina.Sostituzioni.Single().SerialRimosso);
            cabina.ConSostituzione = false;
            Assert.Empty(_c.Archivio.Trova(i.Id)!.Lavori[0].Sostituzioni);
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

            cabina.ConSostituzione = true;
            var riga = cabina.Sostituzioni.Single();
            riga.Scelta.Nome = "beta"; // è del 521
            Assert.Equal((true, "Nessun componente trovato per 421/522"), (riga.Scelta.SenzaRisultati, riga.Scelta.TestoSenzaRisultati));
            Scegli(riga.Scelta, "alfa");
            Assert.Same(riga, cabina.Sostituzioni.Single());
            riga.SerialInstallato = "222";
            Assert.Equal("Eseguita ADR SCMT con esito positivo.\nComponente sostituito: SCHEDA ALFA - P/N AL.100 - S/N installato 222", Descrizione());
            Assert.Equal("Eseguita ADR SCMT con esito positivo.", Descrizione(1)); // l'altra cabina ha la sua mail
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
            _c.Bus.Pubblica(new CatalogoCambiato(new StatoCatalogo(FamigliaTreni.Etr421522, null, ProvenienzaCatalogo.SharePoint)));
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
            Assert.Equal(("ETR522-017 Cab1 e Cab2", "Eseguire ADR", Impianti.Fiorenza), (vista.TxtTitolo.Text, vista.TxtAvaria.Text, vista.LstImpianto.SelectedItem));
            Assert.Equal((2, 5), (vista.ElencoLavori.Items.Count, vista.ElencoSchede.Items.Count));
            Assert.Equal((3, 3, 2), (vista.PassiLogDump.Items.Count, vista.ElencoPassi.Items.Count, vista.PassiEmail.Items.Count)); // cartelle, ZIP e rete; 2 documenti e NC; 2 mail
            vista.TxtDescrizione.Text = "scritta nella pagina";
            vista.LstImpianto.SelectedItem = Impianti.Camnago;
            vista.TxtOraFine.Text = "23:00";
            var scritto = _c.Archivio.Trova(i.Id)!;
            Assert.Equal(("scritta nella pagina", Impianti.Camnago, "23:00"), (scritto.Descrizione, scritto.Impianto, scritto.OraFine));
            Assert.Equal("0 H - 30 M", vm.Dettaglio!.Durata);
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
            Assert.Equal(("Report Interventi scritto: Interventi Service 2026, riga 3", "scritto in parte"), (_finiti[^1].Esiti.Single().Testo, vm.Dettaglio!.Schede[2].Stato));

            // Il ticket dell'altra cabina: cambiano i suoi campi, resta ciò che il tecnico ha scritto.
            Campo(vm, "D").Valore = "1250032";
            Assert.Equal(("Treno 17 Cab 2", "nota a mano"), (Campo(vm, "K").Valore, Campo(vm, "Z").Valore));
            Assert.EndsWith("riga 4.", await ReportAsync(vm, vm.Report.ScriviReportCommand));
            Assert.Equal(("scritto", true), (vm.Dettaglio.Schede[2].Stato, vm.Dettaglio.Schede[2].Fatto));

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

            // Gli strumenti stanno nella scheda «Documenti»: vanno nel foglio di lavoro, non qui.
            Assert.DoesNotContain(Discendenti(vista.PannelloReport), d => d is SceltaStrumentiView);
            vm.Scheda = SchedaIntervento.Documenti;
            Disponi(vista);
            Assert.Contains(Discendenti(vista.PannelloDocumenti), d => ReferenceEquals(d, vista.SceltaStrumenti));
            vm.Dettaglio!.Strumenti.AggiungiCommand.Execute(vm.Dettaglio.Strumenti.Disponibili[0]);
            Assert.Equal("ABC 123", DocumentiIntervento.Previsti(_c.Archivio.Trova("altro")!, _c.Profilo)[0].Dati["G45"]);
            Assert.False(vm.Dettaglio.HaStrumentiDiTroppo);
            Assert.Empty(_avvisi);
            Assert.NotEqual(i.Id, vm.Dettaglio.Id);
            await vm.FermaAsync();
        });

        /// <summary>Gli strumenti dell'ultimo lavoro dello stesso genere si rimettono con un clic, con la scadenza di adesso.</summary>
        [Fact]
        public void Strumenti_ComeLUltimaVolta() => SulThreadWpf(async () =>
        {
            Strumento Chiave(int anno) => new(1, "Chiave", "ABC 123", new DateOnly(anno, 7, 16), "");
            _strumenti = [Chiave(2028), new(2, "Generatore", "GEN 1", null, "")];
            var primo = _c.Comincia("1");
            _c.Archivio.Modifica(primo.Id, x => x with { Strumenti = [Chiave(2027), new(9, "Tolto dal database", "ZZZ", null, "")] });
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

        /// <summary>La ricerca nasconde le righe, non chiude l'intervento a video; la scheda aperta resta passando a un altro.</summary>
        [Fact]
        public void Ricerca_EScheda() => SulThreadWpf(async () =>
        {
            _c.Comincia("1");
            _c.Archivio.Aggiungi(InterventoDiProva.Crea("2") with { Id = "camnago", Impianto = Impianti.Camnago, Tecnico = "Neri B" });
            var vm = Pagina();
            var vista = new InterventiView { DataContext = vm };
            Disponi(vista);
            vm.Scegli("camnago");
            vm.ApriSchedaCommand.Execute(vm.Dettaglio!.Schede[4]);

            vm.Ricerca = "cab1 1250031";
            Disponi(vista);
            Assert.Equal((1, "camnago"), (vista.LstInterventi.Items.Count, vm.Scelto!.Id));
            vm.Ricerca = "nessuno così";
            Assert.True(vm.NessunoTrovato);
            vm.Ricerca = "neri";
            Disponi(vista);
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

        private static void Disponi(FrameworkElement vista)
        {
            vista.Measure(new Size(1200, 2400));
            vista.Arrange(new Rect(0, 0, 1200, 2400));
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
