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
using PersonalAutomationTool.Sites.ImcFiorenza.Interventi;
using PersonalAutomationTool.Sites.ImcFiorenza.Pagine;
using PersonalAutomationTool.Sites.ImcFiorenza.Posta;
using Xunit;

namespace PersonalAutomationTool.Tests.Siti.ImcFiorenza.Interventi
{
    /// <summary>La pagina «Interventi» e i comandi su LOG e DUMP della Panoramica, sul thread WPF come nel programma.</summary>
    public sealed class InterventiViewModelTests : IDisposable
    {
        private readonly CantiereDiProva _c = new();
        private readonly List<string> _aperti = [], _operazioni = [], _domande = [];
        private readonly List<(string Titolo, IReadOnlyList<VoceEsito> Esiti)> _finiti = [];
        private readonly List<int> _numeri = [];
        private IReadOnlyList<string> _scelti = [];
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
            new(_c.Archivio, _c.Catena, _c.Work, _c.Profilo, _c.Bus, Inizia, _c.Anomalia,
                new DialoghiInterventi(d => { _domande.Add(d); return _conferma; }, _ => _scelti, file => { _aperti.Add(file); return null; }))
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
            Assert.Equal(("Mail preparata", LivelloStato.Ok, false, 0), (vm.Elenco[0].Stato, vm.Elenco[0].Livello, vm.HaAperti, _numeri[^1]));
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

            // Scelto per una cabina vale qualunque nome abbia; un file diverso con lo stesso nome non si sovrascrive.
            _scelti = [File("scansione.pdf")];
            vm.Dettaglio!.Lavori[0].ScegliOrdineCommand.Execute(null);
            Assert.True(await Attesa.FinoA(() => vm.Dettaglio.Lavori[0].HaOrdine));
            System.IO.File.WriteAllText(Path.Combine(scaricati, "collaudo.pdf"), "un altro");
            await vm.AggiungiFileAsync([Path.Combine(scaricati, "collaudo.pdf")]);
            Assert.Equal(TonoEsito.Errore, vm.Esiti.Single().Tono);
            Assert.Equal("collaudo.pdf", System.IO.File.ReadAllText(Path.Combine(_c.Treno(i), "collaudo.pdf")));

            vm.Dettaglio.TogliAllegatoCommand.Execute("collaudo.pdf");
            Assert.False(vm.Dettaglio.HaAllegati);
            Assert.Contains("collaudo.pdf", _c.File(i));
            await vm.FermaAsync();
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

        /// <summary>La pagina vera, con un intervento vero: i campi mostrano e scrivono l'archivio.</summary>
        [Fact]
        public void Vista_SiCarica_EScriveNellArchivio() => SulThreadWpf(async () =>
        {
            var vm = Pagina();
            var vista = new InterventiView { DataContext = vm };
            Disponi(vista);
            Assert.Equal((Visibility.Visible, Visibility.Collapsed), (vista.PannelloVuoto.Visibility, vista.Scorrimento.Visibility));

            var i = _c.Comincia("1", "2");
            _c.Archivio.Modifica(i.Id, x => x.Con(x.Lavori[0], l => l with { Sostituzioni = [new("PIASTRA", "1", "2", "3", "4")] }));
            await vm.AggiornaStatoAsync();
            Disponi(vista);

            Assert.Equal(Visibility.Visible, vista.Scorrimento.Visibility);
            Assert.Equal(("ETR522-017 Cab1 e Cab2", "Eseguire ADR", Impianti.Fiorenza), (vista.TxtTitolo.Text, vista.TxtAvaria.Text, vista.LstImpianto.SelectedItem));
            Assert.Equal((2, 7), (vista.ElencoLavori.Items.Count, vista.ElencoPassi.Items.Count - 1)); // cartelle, 2 documenti, NC, ZIP, rete, 2 mail
            vista.TxtDescrizione.Text = "scritta nella pagina";
            vista.LstImpianto.SelectedItem = Impianti.Camnago;
            vista.TxtOraFine.Text = "23:00";
            var scritto = _c.Archivio.Trova(i.Id)!;
            Assert.Equal(("scritta nella pagina", Impianti.Camnago, "23:00"), (scritto.Descrizione, scritto.Impianto, scritto.OraFine));
            Assert.Equal("0 H - 30 M", vm.Dettaglio!.Durata);
            Assert.True(Discendenti(vista).OfType<TextBox>().Any(t => t.Text == "PIASTRA" && t.ActualWidth > 60));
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
