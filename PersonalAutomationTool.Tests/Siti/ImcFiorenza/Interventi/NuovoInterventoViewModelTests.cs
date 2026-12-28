using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Data.Sqlite;
using PersonalAutomationTool.Sites.ImcFiorenza;
using PersonalAutomationTool.Sites.ImcFiorenza.Dati;
using PersonalAutomationTool.Sites.ImcFiorenza.Interventi;
using PersonalAutomationTool.Sites.ImcFiorenza.Lavoro;
using PersonalAutomationTool.Sites.ImcFiorenza.Pagine;
using Xunit;

namespace PersonalAutomationTool.Tests.Siti.ImcFiorenza.Interventi
{
    /// <summary>
    /// La pagina «Nuovo intervento» di IMC Fiorenza: dai campi all'anteprima e alle cartelle in «work», vere, in una cartella temporanea.
    /// Sul thread WPF, come nel programma; l'orologio ed Esplora file sono finti.
    /// </summary>
    public sealed class NuovoInterventoViewModelTests : IDisposable
    {
        private readonly DirectoryInfo _radice = Directory.CreateTempSubdirectory("PatTests_nuovo_");
        private readonly CartellaWork _work;
        private readonly ProfiloFiorenza _profilo = new();
        private readonly List<string> _operazioni = [], _aperte = [], _anomalie = [];
        private DateTime _adesso = new(2026, 12, 22, 23, 30, 0);
        private IReadOnlyList<TrenoFiorenza> _treni =
        [
            new("ETR421", 18, "ELO 00.00.0009"), new("ETR421", 19, "ELO_ERTMS_BL3_02.02.B06 CR2"), new("ETR421", 20, ""),
            new("ETR521", 24, "STB 08.00.0015"), new("ETR521-S1", 1, "ELO_ERTMS_BL3_02.02.B06 CR2"),
        ];

        public NuovoInterventoViewModelTests()
        {
            string sito = Path.Combine(_radice.FullName, "sito");
            _work = new CartellaWork(sito, () => Path.Combine(_radice.FullName, "Desktop"), (_, _) => { });
            _profilo.Carica(sito);
            _profilo.Salva("Mario", "Verdi", "12345");
        }

        public void Dispose()
        {
            try { _radice.Delete(recursive: true); } catch (IOException) { }
        }

        private sealed class Fine(Action azione) : IDisposable
        {
            public void Dispose() => azione();
        }

        private async Task<NuovoInterventoViewModel> NuovoAsync(Func<IReadOnlyList<TrenoFiorenza>>? leggi = null, bool senzaDatabase = false)
        {
            var vm = new NuovoInterventoViewModel(_work, _profilo, senzaDatabase ? null : leggi ?? (() => _treni),
                descrizione => { _operazioni.Add(descrizione); return new Fine(() => _operazioni.Add("fine")); },
                (contesto, _) => _anomalie.Add(contesto), cartella => { _aperte.Add(cartella); return null; }, () => _adesso);
            await vm.RileggiTreniAsync();
            return vm;
        }

        private static async Task Compila(NuovoInterventoViewModel vm, string ticket = "1250031", string tipo = "ETR421", string treno = "18", string? cabina = "1")
        {
            vm.Tipo = tipo;
            vm.Ticket1 = ticket;
            vm.Treno1 = treno;
            vm.Cabina1 = cabina;
            await vm.AggiornaAnteprimaAsync();
        }

        private static string[] Albero(NuovoInterventoViewModel vm) =>
            [.. vm.Anteprima.Select(r => new string(' ', r.Livello) + r.Testo + (r.Stato is null ? "" : $" [{r.Stato}]"))];

        private string[] SuDisco() => !Directory.Exists(_work.Percorso) ? [] :
            [.. Directory.GetDirectories(_work.Percorso, "*", SearchOption.AllDirectories).Select(d => Path.GetRelativePath(_work.Percorso, d)).Where(d => d != "Blueprints").Order(StringComparer.Ordinal)];

        private static void SulThreadWpf(Func<Task> prova) => AmbienteWpfTest.Esegui(() =>
        {
            var compito = prova();
            var attesa = new DispatcherFrame();
            _ = compito.ContinueWith(_ => attesa.Continue = false, TaskScheduler.Default);
            Dispatcher.PushFrame(attesa);
            compito.GetAwaiter().GetResult();
        });

        /// <summary>Scelta la seconda cabina, il treno è lo stesso e non serve scriverlo: senza il suo ticket però non nasce, e va detto.</summary>
        [Fact]
        public void SecondaCabinaSenzaTicket_SiDice() => SulThreadWpf(async () =>
        {
            var vm = await NuovoAsync();
            await Compila(vm);
            vm.SecondoTicketCommand.Execute(null);
            vm.Cabina2 = "2";
            await vm.AggiornaAnteprimaAsync();
            Assert.Equal("Manca il Ticket 2: per la seconda cabina, o il secondo treno, non verrà creato nulla", Assert.Single(vm.Controlli, c => c.Esito == EsitoControllo.Attenzione).Testo);
        });

        /// <summary>Ciò che l'anteprima mostra è, alla lettera, ciò che nasce su disco; dopo, risulta esistente.</summary>
        [Fact]
        public void Crea_EsattamenteLAnteprima() => SulThreadWpf(async () =>
        {
            var vm = await NuovoAsync();
            Assert.Equal(["ETR421", "ETR521", "ETR521-S1"], vm.Tipi);
            Assert.Equal(["work", " ‹tipo›_‹treno›", "  SR‹ticket› LOG ‹tipo›CAB‹cabina›_‹treno› ‹software› 221226 Verdi"], Albero(vm)); // di base, solo LOG

            await Compila(vm);
            vm.CreaDump = true;
            await vm.AggiornaAnteprimaAsync();
            Assert.Equal("ELO 00.00.0009", vm.Software1);
            Assert.Equal(["work", " ETR421_018FNM [nuova]", "  SR1250031 LOG ETR421CAB1_018FNM ELO 00.00.0009 221226 Verdi", "  SR1250031 DUMP ETR421CAB1_018FNM ELO 00.00.0009 221226 Verdi"], Albero(vm));
            Assert.All(vm.Controlli, c => Assert.Equal(EsitoControllo.Ok, c.Esito));
            Assert.Empty(SuDisco()); // finché non lo si chiede, nulla

            await vm.CreaAsync();

            Assert.Equal(["ETR421_018FNM", @"ETR421_018FNM\SR1250031 DUMP ETR421CAB1_018FNM ELO 00.00.0009 221226 Verdi", @"ETR421_018FNM\SR1250031 LOG ETR421CAB1_018FNM ELO 00.00.0009 221226 Verdi"], SuDisco());
            Assert.Equal(("Create 2 cartelle in «ETR421_018FNM».", false, true), (vm.Messaggio, vm.Errore, vm.CartellaApribile));
            Assert.Equal(["creazione delle cartelle di un intervento", "fine"], _operazioni);
            Assert.Equal(2, vm.Anteprima.Count(r => r.Stato == "esistente")); // la madre e il LOG: il DUMP è di nuovo spento
            Assert.Equal("Le cartelle ci sono già: non verrà creato nulla", vm.Controlli[^1].Testo);

            vm.ApriCartellaCommand.Execute(null);
            Assert.Equal([Path.Combine(_work.Percorso, "ETR421_018FNM")], _aperte);

            await vm.CreaAsync();
            Assert.Equal("Le cartelle c'erano già in «ETR421_018FNM»: non è cambiato nulla.", vm.Messaggio);
            vm.Ticket1 = "1250032";
            Assert.False(vm.HaMessaggio); // riguardava ciò che c'era scritto prima
        });

        /// <summary>Trascinando gli OdL si compila tutto tranne i ticket; create le cartelle, l'intervento comincia con ciò che si sa già.</summary>
        [Fact]
        public void DagliOrdiniDiLavoro_AllIntervento() => SulThreadWpf(async () =>
        {
            string scaricati = Directory.CreateDirectory(Path.Combine(_radice.FullName, "scaricati")).FullName;
            string[] ordini = [Path.Combine(scaricati, "OdL N°=100001234567 ETR 522 (521-S1)-801 CAB2.pdf"), Path.Combine(scaricati, "OdL N°=100007654321 ETR 522 (521-S1)-001 CAB1.pdf")];
            foreach (string ordine in ordini) File.WriteAllText(ordine, Path.GetFileName(ordine));
            Intervento? creato = null;
            string? messaggio = null;
            var vm = new NuovoInterventoViewModel(_work, _profilo, () => _treni, _ => new Fine(() => { }), (contesto, _) => _anomalie.Add(contesto), _ => null, () => _adesso)
            {
                Creato = (i, m) => (creato, messaggio) = (i, m),
            };
            await vm.RileggiTreniAsync();

            vm.CompilaDaOrdini([Path.Combine(scaricati, "collaudo.pdf")]);
            Assert.True(vm.Errore);
            vm.CompilaDaOrdini(ordini);
            Assert.Equal(("ETR521-S1", "1", "1", true), (vm.Tipo, vm.Treno1, vm.Cabina1, vm.ConSecondo));
            Assert.Equal(("2", true), (vm.Cabina2, vm.HaOrdini));
            vm.Ticket1 = "1250031";
            vm.Ticket2 = "1250032";
            await vm.CreaAsync();

            Assert.NotNull(creato);
            Assert.Equal((Impianti.Fiorenza, "Verdi M", _adesso.Date, 2), (creato!.Impianto, creato.Tecnico, creato.Giorno, creato.CartelleLogDump().Count()));
            Assert.Equal([("1250031", "1", "100007654321", Path.GetFileName(ordini[1])), ("1250032", "2", "100001234567", Path.GetFileName(ordini[0]))],
                creato.Lavori.Select(l => (l.Ticket, l.Cabina, l.Avviso, l.OrdineDiLavoro!)));
            Assert.All(creato.CartelleLogDump(), c => Assert.True(Directory.Exists(Path.Combine(_work.Percorso, c))));
            Assert.All(creato.Lavori, l => Assert.True(File.Exists(Path.Combine(_work.Percorso, creato.CartellaDi(l), l.OrdineDiLavoro!))));
            Assert.StartsWith("Create 2 cartelle", messaggio);
            Assert.Equal(("", (string?)null, false), (vm.Ticket1, vm.Tipo, vm.HaOrdini)); // pronto per il prossimo
            Assert.Empty(_anomalie);
        });

        /// <summary>Un OdL scritto alla buona entra con il nome delle mail; una scansione che non dice nulla si passa all'intervento appena nato.</summary>
        [Fact]
        public void OrdiniConAltriNomi_PrendonoQuelloGiusto() => SulThreadWpf(async () =>
        {
            string scaricati = Directory.CreateDirectory(Path.Combine(_radice.FullName, "scaricati")).FullName;
            string ordine = Path.Combine(scaricati, "odl N°= 100001234567 ETR522-801.pdf"), scansione = Path.Combine(scaricati, "Scan_0001.pdf");
            foreach (string file in new[] { ordine, scansione }) File.WriteAllText(file, Path.GetFileName(file));
            Intervento? creato = null;
            IReadOnlyList<string> passate = [];
            var vm = new NuovoInterventoViewModel(_work, _profilo, () => _treni, _ => new Fine(() => { }), (contesto, _) => _anomalie.Add(contesto), _ => null, () => _adesso)
            {
                Creato = (i, _) => creato = i, ConScansioni = file => { Assert.NotNull(creato); passate = file; },
            };
            await vm.RileggiTreniAsync();

            vm.CompilaDaOrdini([ordine]);
            Assert.Equal(("ETR521-S1", "1", "2"), (vm.Tipo, vm.Treno1, vm.Cabina1));
            vm.CompilaDaOrdini([scansione]); // non riempie nulla e non toglie nulla
            Assert.Equal(("ETR521-S1", false, "odl N°= 100001234567 ETR522-801.pdf\nScan_0001.pdf"), (vm.Tipo, vm.Errore, vm.OrdiniUsati));
            vm.Ticket1 = "1250031";
            await vm.CreaAsync();

            string giusto = "OdL N°=100001234567 ETR 522 (521-S1)-801 CAB2.pdf";
            Assert.Equal(giusto, Assert.Single(creato!.Lavori).OrdineDiLavoro);
            Assert.True(File.Exists(Path.Combine(_work.Percorso, creato.CartellaDi(creato.Lavori[0]), giusto)));
            Assert.Equal([scansione], passate);
            Assert.False(vm.HaOrdini);
            Assert.Empty(_anomalie);
        });

        /// <summary>L'avviso non si scrive qui: lo porta solo l'OdL di quella cabina. Senza resta vuoto, mai preso dall'altra cabina o da un treno poi cambiato.</summary>
        [Theory]
        [InlineData("1", "100001234567", "")]
        [InlineData("24", "", "")]
        public void Avviso_SoloDalSuoOrdine(string treno, string primo, string secondo) => SulThreadWpf(async () =>
        {
            string ordine = Path.Combine(Directory.CreateDirectory(Path.Combine(_radice.FullName, "scaricati")).FullName, "OdL N°=100001234567 ETR 522 (521-S1)-001 CAB1.pdf");
            File.WriteAllText(ordine, "OdL");
            Intervento? creato = null;
            var vm = new NuovoInterventoViewModel(_work, _profilo, () => _treni, _ => new Fine(() => { }), (contesto, _) => _anomalie.Add(contesto), _ => null, () => _adesso) { Creato = (i, _) => creato = i };
            await vm.RileggiTreniAsync();

            vm.CompilaDaOrdini([ordine]);
            (vm.Ticket1, vm.Treno1, vm.ConSecondo, vm.Ticket2, vm.Cabina2) = ("1250031", treno, true, "1250032", "2");
            await vm.CreaAsync();

            Assert.Equal([("1", primo), ("2", secondo)], creato!.Lavori.Select(l => (l.Cabina, l.Avviso)));
            Assert.Equal((primo.Length > 0, false), (creato.Lavori[0].OrdineDiLavoro is not null, creato.Lavori[1].OrdineDiLavoro is not null));
        });

        /// <summary>Due ticket e due OdL della stessa cabina: due cartelle LOG, ma un lavoro solo, quindi una mail sola.</summary>
        [Fact]
        public void DueTicketDellaStessaCabina_UnLavoroSolo() => SulThreadWpf(async () =>
        {
            string scaricati = Directory.CreateDirectory(Path.Combine(_radice.FullName, "scaricati")).FullName;
            string[] ordini = [Path.Combine(scaricati, "OdL N°=100001234567 ETR 522 (521-S1)-001 CAB1.pdf"), Path.Combine(scaricati, "OdL N°=100007654321 ETR 522 (521-S1)-001 CAB1.pdf")];
            foreach (string ordine in ordini) File.WriteAllText(ordine, Path.GetFileName(ordine));
            Intervento? creato = null;
            var vm = new NuovoInterventoViewModel(_work, _profilo, () => _treni, _ => new Fine(() => { }), (contesto, _) => _anomalie.Add(contesto), _ => null, () => _adesso) { Creato = (i, _) => creato = i };
            await vm.RileggiTreniAsync();

            vm.CompilaDaOrdini(ordini);
            Assert.Equal(("1", "1", false), (vm.Treno1, vm.Cabina1, vm.ConSecondo));
            (vm.Ticket1, vm.ConSecondo, vm.Ticket2, vm.Cabina2) = ("1250031", true, "1250099", "1");
            await vm.CreaAsync();

            var lavoro = Assert.Single(creato!.Lavori);
            Assert.Equal(("1250031", "1250099", "100001234567 - 100007654321", Path.GetFileName(ordini[0])), (lavoro.Ticket, lavoro.AltriTicket.Single(), lavoro.Avviso, lavoro.OrdineDiLavoro));
            Assert.Equal([Path.GetFileName(ordini[1])], creato.Allegati);
            Assert.Equal(2, creato.CartelleLogDump().Count());
            Assert.All(ordini, o => Assert.True(File.Exists(Path.Combine(_work.Percorso, creato.CartellaDi(lavoro), Path.GetFileName(o)))));
            Assert.Empty(_anomalie);
        });

        [Fact]
        public void Crea_SenzaTicket_DiceChecosaManca_ENonCreaNulla() => SulThreadWpf(async () =>
        {
            var vm = await NuovoAsync();
            await Compila(vm, ticket: " ");

            await vm.CreaAsync();

            Assert.Equal(("Inserisci almeno il Ticket 1 per creare le cartelle.", true), (vm.Messaggio, vm.Errore));
            Assert.Empty(SuDisco());
            Assert.Empty(_operazioni);
        });

        /// <summary>La cabina non si dà mai per scontata: finché non la si sceglie non si crea nulla.</summary>
        [Fact]
        public void Crea_SenzaCabina_LaChiede() => SulThreadWpf(async () =>
        {
            var vm = await NuovoAsync();
            await Compila(vm, cabina: null);
            Assert.Equal("  SR1250031 LOG ETR421CAB‹cabina›_018FNM ELO 00.00.0009 221226 Verdi", Albero(vm)[2]);

            await vm.CreaAsync();
            Assert.Equal(("Scegli la cabina del treno 1 per creare le cartelle.", true), (vm.Messaggio, vm.Errore));
            Assert.Empty(SuDisco());

            vm.Cabina1 = "2";
            await vm.CreaAsync();
            Assert.Equal(["ETR421_018FNM", @"ETR421_018FNM\SR1250031 LOG ETR421CAB2_018FNM ELO 00.00.0009 221226 Verdi"], SuDisco());
        });

        /// <summary>«018» è il treno 18 del database; il ticket incollato con il suo «SR» non lo raddoppia.</summary>
        [Fact]
        public void TicketETreno_ScrittiInAltroModo() => SulThreadWpf(async () =>
        {
            var vm = await NuovoAsync();
            await Compila(vm, ticket: " sr1250031", treno: " 018 ");

            Assert.Equal("  SR1250031 LOG ETR421CAB1_018FNM ELO 00.00.0009 221226 Verdi", Albero(vm)[2]);
        });

        /// <summary>Un treno sconosciuto o senza software: «Non trovato» si legge nel campo, mai nel nome di una cartella.</summary>
        [Theory]
        [InlineData("99", "ETR421 99 non è nel database: controlla il numero")]
        [InlineData("24", "ETR421 24 non è nel database, c'è ETR521 24: controlla il tipo")]
        [InlineData("20", "Manca il software di ETR421 20: togli «Automatico dal database» e scrivilo")]
        public void SoftwareNonTrovato_NonFinisceNelNome(string treno, string avviso) => SulThreadWpf(async () =>
        {
            var vm = await NuovoAsync();
            await Compila(vm, treno: treno);

            Assert.Equal(NuovoInterventoViewModel.NonTrovato, vm.Software1);
            Assert.Equal($"  SR1250031 LOG ETR421CAB1_0{treno}FNM 221226 Verdi", Albero(vm)[2]);
            Assert.Contains(avviso, vm.Controlli.Where(c => c.Esito == EsitoControllo.Attenzione).Select(c => c.Testo));

            vm.SoftwareAutomatico = false;
            Assert.Equal("", vm.Software1);
            vm.Software1 = "ELO 1";
            Assert.Equal($"  SR1250031 LOG ETR421CAB1_0{treno}FNM ELO 1 221226 Verdi", Albero(vm)[2]);
        });

        [Fact]
        public void Software_AManoParteDaQuelloTrovato_ETornaAutomatico() => SulThreadWpf(async () =>
        {
            var vm = await NuovoAsync();
            await Compila(vm);

            vm.SoftwareAutomatico = false;
            Assert.Equal("ELO 00.00.0009", vm.Software1);
            vm.Software1 = "ELO 00.00.0010";
            vm.Treno1 = "19";
            Assert.Equal("ELO 00.00.0010", vm.Software1); // scritto a mano: resta

            vm.SoftwareAutomatico = true;
            Assert.Equal("ELO_ERTMS_BL3_02.02.B06 CR2", vm.Software1);
        });

        [Fact]
        public void SecondoTicket_OgniTrenoConIlSuoSoftware_ENasconderloLoSvuota() => SulThreadWpf(async () =>
        {
            var vm = await NuovoAsync();
            await Compila(vm);
            vm.SecondoTicketCommand.Execute(null);
            Assert.Equal("ELO 00.00.0009", vm.Software2); // vuoto, il treno 2 è lo stesso del primo
            Assert.Equal(3, vm.Anteprima.Count);          // senza ticket non crea nulla

            vm.Treno2 = "19";
            Assert.Contains(vm.Controlli, c => c.Testo.StartsWith("Manca il Ticket 2", StringComparison.Ordinal));
            vm.Ticket2 = "1250099";
            Assert.Equal("ELO_ERTMS_BL3_02.02.B06 CR2", vm.Software2);
            Assert.Contains(vm.Controlli, c => c.Testo == "Scegli la cabina del treno 2");
            vm.Cabina2 = "2";
            vm.CreaDump = true;

            await vm.CreaAsync();
            Assert.Equal("Create 4 cartelle in «ETR421_018FNM» e «ETR421_019FNM».", vm.Messaggio);
            Assert.Contains(@"ETR421_019FNM\SR1250099 DUMP ETR421CAB2_019FNM ELO_ERTMS_BL3_02.02.B06 CR2 221226 Verdi", SuDisco());
            vm.ApriCartellaCommand.Execute(null);
            Assert.Equal([_work.Percorso], _aperte);

            vm.SecondoTicketCommand.Execute(null);
            Assert.Equal(("", "", null, ""), (vm.Ticket2, vm.Treno2, vm.Cabina2, vm.Software2));
            Assert.Equal(3, vm.Anteprima.Count);

            vm.SoftwareAutomatico = false;
            vm.Software1 = "a mano";
            vm.SecondoTicketCommand.Execute(null);
            Assert.Equal("a mano", vm.Software2);
            vm.SecondoTicketCommand.Execute(null);
            Assert.Equal("", vm.Software2);
        });

        /// <summary>Di base solo LOG; una delle due resta sempre accesa; il DUMP acceso vale per una creazione sola.</summary>
        [Fact]
        public void Dump_SpentoDiBase_MaiEntrambiSpenti_EDopoLaCreazioneSoloLog() => SulThreadWpf(async () =>
        {
            var vm = await NuovoAsync();
            await Compila(vm);
            Assert.Equal((true, false), (vm.CreaLog, vm.CreaDump));
            vm.CreaLog = false;
            Assert.Equal((false, true), (vm.CreaLog, vm.CreaDump));
            vm.CreaDump = false;
            Assert.Equal((true, false), (vm.CreaLog, vm.CreaDump));
            vm.CreaLog = false;

            await vm.CreaAsync();

            Assert.Equal("Creata 1 cartella in «ETR421_018FNM».", vm.Messaggio);
            Assert.EndsWith(@"\SR1250031 DUMP ETR421CAB1_018FNM ELO 00.00.0009 221226 Verdi", SuDisco()[^1]);
            Assert.Equal((true, false), (vm.CreaLog, vm.CreaDump));
            Assert.Equal("Verrà creata 1 cartella", vm.Controlli[^1].Testo);
        });

        /// <summary>La pagina è rimasta aperta oltre la mezzanotte: vale il giorno in cui si crea.</summary>
        [Fact]
        public void Crea_ConLaDataDiAdesso() => SulThreadWpf(async () =>
        {
            var vm = await NuovoAsync();
            await Compila(vm);
            _adesso = new DateTime(2026, 12, 23, 0, 10, 0);

            await vm.CreaAsync();

            Assert.All(SuDisco().Skip(1), c => Assert.Contains(" 231226 ", c));
            Assert.Contains(" 231226 ", Albero(vm)[2]);
        });

        /// <summary>Una cartella che non si può creare: lo si dice, le altre restano, e riprovando si completa.</summary>
        [Fact]
        public void Crea_UnaNonRiesce_RiprovandoSiCompleta() => SulThreadWpf(async () =>
        {
            var vm = await NuovoAsync();
            await Compila(vm);
            vm.CreaDump = true;
            string ostacolo = Path.Combine(_work.Percorso, "ETR421_018FNM", "SR1250031 DUMP ETR421CAB1_018FNM ELO 00.00.0009 221226 Verdi");
            Directory.CreateDirectory(Path.GetDirectoryName(ostacolo)!);
            File.WriteAllText(ostacolo, "un file con lo stesso nome");

            await vm.CreaAsync();
            Assert.True(vm.Errore);
            Assert.StartsWith("Le cartelle non sono state create tutte: ", vm.Messaggio);
            Assert.Single(_anomalie);
            Assert.Equal("fine", _operazioni[^1]);

            File.Delete(ostacolo);
            await vm.CreaAsync();
            Assert.Equal("Creata 1 cartella in «ETR421_018FNM»; 1 c'era già.", vm.Messaggio);
        });

        [Fact]
        public void Utente_SegueIlProfilo_NonSeCambiatoAMano() => SulThreadWpf(async () =>
        {
            var vm = await NuovoAsync();
            Assert.Equal("Verdi", vm.Utente);
            _profilo.Salva("Mario", "Neri", "12345");
            Assert.Equal("Neri", vm.Utente);

            vm.Utente = "Gialli";
            _profilo.Salva("Mario", "Bianchi", "12345");
            Assert.Equal("Gialli", vm.Utente);

            vm.SvuotaCommand.Execute(null);
            Assert.Equal("Bianchi", vm.Utente);

            await vm.FermaAsync();
            _profilo.Salva("Mario", "Verdi", "12345");
            Assert.Equal("Bianchi", vm.Utente);
        });

        [Fact]
        public void Svuota_TuttoComeAllApertura() => SulThreadWpf(async () =>
        {
            var vm = await NuovoAsync();
            string[] allApertura = Albero(vm);
            await Compila(vm);
            vm.ConSecondo = true;
            vm.Ticket2 = "1";
            vm.SoftwareAutomatico = false;
            vm.Cabina2 = "2";
            vm.CreaLog = false;

            vm.SvuotaCommand.Execute(null);

            Assert.Equal((null, "", "", null, null, false), (vm.Tipo, vm.Ticket1, vm.Treno1, vm.Cabina1, vm.Cabina2, vm.ConSecondo));
            Assert.Equal(("", true, true, false), (vm.Software1, vm.SoftwareAutomatico, vm.CreaLog, vm.CreaDump));
            Assert.Equal(allApertura, Albero(vm));
        });

        /// <summary>I treni cambiano in Sviluppo o su SharePoint: software e tipi si aggiornano, e il tipo scelto resta se c'è ancora.</summary>
        [Fact]
        public void TreniCambiati_SenzaRiaprire() => SulThreadWpf(async () =>
        {
            var vm = await NuovoAsync();
            await Compila(vm);

            _treni = [new("ETR421", 18, "ELO 2"), new("ETR999", 1, "")];
            await vm.RileggiTreniAsync();
            Assert.Equal(["ETR421", "ETR999"], vm.Tipi);
            Assert.Equal(("ETR421", "ELO 2"), (vm.Tipo, vm.Software1));

            _treni = [new("ETR999", 1, "")];
            await vm.RileggiTreniAsync();
            Assert.Null(vm.Tipo);

            _treni = [];
            await vm.RileggiTreniAsync();
            Assert.Contains("nessun treno", vm.ProblemaTreni);
        });

        [Fact]
        public void TreniNonLeggibili_LoDice_EConserValaUltimaLettura() => SulThreadWpf(async () =>
        {
            Assert.Contains("motivo è nelle Impostazioni", (await NuovoAsync(senzaDatabase: true)).ProblemaTreni);

            bool rotto = true;
            var vm = await NuovoAsync(() => rotto ? throw new SqliteException("file bloccato", 5) : _treni);
            Assert.Contains("file bloccato", vm.ProblemaTreni);
            Assert.Single(_anomalie);

            rotto = false;
            await vm.RileggiTreniAsync();
            Assert.False(vm.HaProblemaTreni);
            rotto = true;
            await vm.RileggiTreniAsync();
            Assert.Equal((false, 3), (vm.HaProblemaTreni, vm.Tipi.Count));
        });

        /// <summary>La pagina vera: si sceglie il tipo cliccabile, si scrive nei campi, e le cartelle nascono dal pulsante.</summary>
        [Fact]
        public void Pagina_DaiCampiAlleCartelle() => SulThreadWpf(async () =>
        {
            var vm = await NuovoAsync();
            var vista = new NuovoInterventoView { DataContext = vm };
            Disponi(vista, 1200);
            Assert.Equal(["ETR421", "ETR521", "ETR521-S1"], vista.LstTipo.Items.Cast<string>());
            Assert.Equal((2, 0), (Grid.GetColumn(vista.CardAnteprima), Grid.GetRow(vista.CardAnteprima)));
            Assert.False(vista.RiquadroMessaggio.IsVisible);

            vista.LstTipo.SelectedItem = "ETR521";
            vista.TxtTicket1.Text = "1250031";
            vista.TxtTreno1.Text = "24";
            Assert.Equal(["CAB 1", "CAB 2"], Testi(vista.LstCabina1));
            Assert.Null(vista.LstCabina1.SelectedItem);
            Assert.Equal("CAB 1", System.Windows.Automation.AutomationProperties.GetName(vista.LstCabina1.ItemContainerGenerator.ContainerFromIndex(0)));
            vista.LstCabina1.SelectedItem = "2";
            Assert.Equal((true, false), (vista.ChkLog.IsChecked, vista.ChkDump.IsChecked));
            Assert.Equal("STB 08.00.0015", vista.TxtSoftware1.Text);
            Assert.True(vista.TxtSoftware1.IsReadOnly);
            vista.ChkAutomatico.IsChecked = false;
            Assert.False(vista.TxtSoftware1.IsReadOnly);

            // L'elenco dei tipi che cambia non fa perdere la scelta.
            _treni = [.. _treni, new("ETR999", 1, "")];
            await vm.RileggiTreniAsync();
            Assert.Equal(("ETR521", "ETR521"), (vista.LstTipo.SelectedItem, vm.Tipo));

            vista.BtnCrea.Command.Execute(null);
            Assert.True(await Attesa.FinoA(() => vm.HaMessaggio && !vm.InCorso));
            Disponi(vista, 1200);
            Assert.Equal(["ETR521_024", @"ETR521_024\SR1250031 LOG ETR521CAB2_024 STB 08.00.0015 221226 Verdi"], SuDisco());
            Assert.Equal("Creata 1 cartella in «ETR521_024».", vista.TxtMessaggio.Text);
            Assert.Equal(Visibility.Visible, vista.RiquadroMessaggio.Visibility);
            Assert.Contains("SR1250031 LOG ETR521CAB2_024 STB 08.00.0015 221226 Verdi", Testi(vista.AlberoAnteprima));
            Assert.Contains("Tecnico Verdi", Testi(vista.ControlliAnteprima));

            // Finestra stretta: l'anteprima va sotto.
            Disponi(vista, 800);
            Assert.Equal((0, 2), (Grid.GetColumn(vista.CardAnteprima), Grid.GetRow(vista.CardAnteprima)));
        });

        private static void Disponi(FrameworkElement vista, double larghezza)
        {
            vista.Measure(new Size(larghezza, 900));
            vista.Arrange(new Rect(0, 0, larghezza, 900));
            vista.UpdateLayout();
        }

        private static List<string> Testi(DependencyObject radice)
        {
            var testi = new List<string>();
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(radice); i++)
            {
                var figlio = VisualTreeHelper.GetChild(radice, i);
                if (figlio is TextBlock testo) testi.Add(testo.Text);
                testi.AddRange(Testi(figlio));
            }
            return testi;
        }
    }
}
