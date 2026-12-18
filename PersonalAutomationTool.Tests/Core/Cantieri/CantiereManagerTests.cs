using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using PersonalAutomationTool.Core;
using PersonalAutomationTool.Core.Cantieri;
using PersonalAutomationTool.Core.Eventi;
using Xunit;

namespace PersonalAutomationTool.Tests.Core.Cantieri
{
    /// <summary>
    /// Tier 1: il cambio di cantiere a caldo e la barriera anti-contaminazione (DESIGN_CANTIERI.md §7.4–7.5). I servizi
    /// sono finti e registrano avvii e arresti; la consegna sul thread UI è una coda che i test svuotano quando vogliono,
    /// così si può riprodurre un evento di Milano consegnato dopo il passaggio a Fiorenza.
    /// </summary>
    [Collection("CrashReporterLog")]
    public sealed class CantiereManagerTests : IDisposable
    {
        private sealed record EventoProva(SiteId SiteId, string Testo) : IEventoDiCantiere;

        /// <summary>Un servizio di cantiere che registra quello che gli succede.</summary>
        private sealed class ServizioFinto(string nome, List<string> registro) : IServizioCantiere
        {
            public string Nome { get; } = nome;
            public CancellationToken TokenRicevuto { get; private set; }
            public Exception? ErroreAllAvvio { get; init; }
            public TaskCompletionSource? ArrestoBloccato { get; init; }

            public Task AvviaAsync(ContestoCantiere contesto, CancellationToken arresto)
            {
                if (ErroreAllAvvio is not null) throw ErroreAllAvvio;
                TokenRicevuto = arresto;
                lock (registro) registro.Add($"avvio {contesto.Id} {Nome}");
                return Task.CompletedTask;
            }

            public async Task FermaAsync()
            {
                if (ArrestoBloccato is not null) await ArrestoBloccato.Task;
                lock (registro) registro.Add($"arresto {Nome}");
            }
        }

        private readonly string _cartella = Path.Combine(Path.GetTempPath(), $"PatTests_cantieri_{Guid.NewGuid():N}");
        private readonly string _logErrori = Path.Combine(Path.GetTempPath(), $"PatTests_cantieri_{Guid.NewGuid():N}.log");
        private readonly ConcurrentQueue<Action> _codaUi = new();
        private readonly EventBus _bus;
        private readonly AppPrefsStore _preferenze;
        private readonly List<string> _registro = [];
        private readonly Dictionary<SiteId, Func<ContestoCantiere, IReadOnlyList<IServizioCantiere>>> _servizi = new();
        private readonly Dictionary<SiteId, int> _creazioniServizi = new();

        public CantiereManagerTests()
        {
            _bus = new EventBus(azione => _codaUi.Enqueue(azione));
            _preferenze = new AppPrefsStore(Path.Combine(_cartella, AppPrefsStore.NomeFile));
            CrashReporter.PercorsoLogSostitutivo = _logErrori;
        }

        public void Dispose()
        {
            CrashReporter.PercorsoLogSostitutivo = null;
            try { if (Directory.Exists(_cartella)) Directory.Delete(_cartella, true); } catch (IOException) { }
            try { File.Delete(_logErrori); } catch (IOException) { }
        }

        private CantiereManager Crea() => new(_preferenze, _bus, definizione =>
            new ContestoCantiere(definizione, new PercorsiCantiere(_cartella, definizione.Id), _bus, contesto =>
            {
                lock (_creazioniServizi)
                    _creazioniServizi[contesto.Id] = _creazioniServizi.GetValueOrDefault(contesto.Id) + 1;
                return _servizi.TryGetValue(contesto.Id, out var crea) ? crea(contesto) : [];
            }));

        private void SvuotaCodaUi()
        {
            while (_codaUi.TryDequeue(out var azione)) azione();
        }

        private string[] Registro()
        {
            lock (_registro) return [.. _registro];
        }

        [Fact]
        public void PrimoAvvioAssoluto_IMCAVMilano()
        {
            var gestore = Crea();

            Assert.Equal(SiteId.Milano, gestore.Attivo.Id);
            Assert.Same(CatalogoCantieri.Milano, gestore.Definizione);
            Assert.False(gestore.Attivo.Attivo);
        }

        [Fact]
        public void Avvio_RiapreLUltimoCantiereScelto()
        {
            _preferenze.SalvaCantiereAttivo(SiteId.Fiorenza);

            Assert.Equal(SiteId.Fiorenza, Crea().Attivo.Id);
        }

        [Fact]
        public async Task Cambio_FermaIlVecchioPrimaDiAvviareIlNuovoERicordaLaScelta()
        {
            _servizi[SiteId.Milano] = _ => [new ServizioFinto("watcher", _registro), new ServizioFinto("timer", _registro)];
            _servizi[SiteId.Fiorenza] = _ => [new ServizioFinto("fio", _registro)];
            var cambi = new List<CantiereCambiato>();
            using var sottoscrizione = _bus.Sottoscrivi<CantiereCambiato>(cambi.Add, Consegna.Immediata);
            var gestore = Crea();
            await gestore.AvviaAsync();
            var milano = gestore.Attivo;
            CancellationToken arrestoMilano = milano.Arresto;

            var risultato = await gestore.CambiaAsync(SiteId.Fiorenza);

            Assert.Equal(EsitoCambioCantiere.Cambiato, risultato.Esito);
            Assert.True(risultato.PreferenzaSalvata);
            Assert.Equal(SiteId.Fiorenza, gestore.Attivo.Id);
            Assert.Equal(
                ["avvio imc_av_milano watcher", "avvio imc_av_milano timer", "arresto timer", "arresto watcher", "avvio imc_fiorenza fio"],
                Registro());
            Assert.True(arrestoMilano.IsCancellationRequested);
            Assert.False(milano.Attivo);
            Assert.Empty(milano.ServiziAvviati);
            Assert.Equal(["fio"], gestore.Attivo.ServiziAvviati);
            Assert.Equal([new CantiereCambiato(SiteId.Milano, SiteId.Fiorenza)], cambi);
            Assert.Same(CatalogoCantieri.Fiorenza, new AppPrefsStore(_preferenze.PercorsoFile).LeggiCantiereAttivo());
        }

        [Fact]
        public async Task RitornoAlCantiere_ServiziNuovi()
        {
            _servizi[SiteId.Milano] = _ => [new ServizioFinto("watcher", _registro)];
            var gestore = Crea();
            await gestore.AvviaAsync();

            await gestore.CambiaAsync(SiteId.Fiorenza);
            await gestore.CambiaAsync(SiteId.Milano);

            Assert.Equal(2, _creazioniServizi[SiteId.Milano]);
            Assert.Equal(["watcher"], gestore.Attivo.ServiziAvviati);
            Assert.False(gestore.Attivo.Arresto.IsCancellationRequested);
            Assert.Same(gestore.Contesto(SiteId.Milano), gestore.Attivo);
        }

        [Fact]
        public async Task StessoCantiere_NienteDaFare()
        {
            var gestore = Crea();

            var risultato = await gestore.CambiaAsync(SiteId.Milano);

            Assert.Equal(EsitoCambioCantiere.GiaAttivo, risultato.Esito);
            Assert.False(File.Exists(_preferenze.PercorsoFile));
        }

        [Fact]
        public async Task CantiereSconosciuto_Rifiutato()
        {
            var gestore = Crea();
            Assert.True(SiteId.TryParse("imc_altro", out var altro));

            var risultato = await gestore.CambiaAsync(altro);

            Assert.Equal(EsitoCambioCantiere.Sconosciuto, risultato.Esito);
            Assert.Equal(SiteId.Milano, gestore.Attivo.Id);
        }

        [Fact]
        public async Task OperazioneInCorso_CambioRifiutatoFinoAllaFine()
        {
            _servizi[SiteId.Milano] = _ => [new ServizioFinto("watcher", _registro)];
            var gestore = Crea();
            await gestore.AvviaAsync();
            var operazione = gestore.Attivo.IniziaOperazione("invio degli ZIP in rete");

            var rifiutato = await gestore.CambiaAsync(SiteId.Fiorenza);

            Assert.Equal(EsitoCambioCantiere.OperazioneInCorso, rifiutato.Esito);
            Assert.Contains("invio degli ZIP in rete", rifiutato.Messaggio);
            Assert.Contains("IMC Fiorenza", rifiutato.Messaggio);
            Assert.Equal(SiteId.Milano, gestore.Attivo.Id);
            Assert.Equal(["watcher"], gestore.Attivo.ServiziAvviati);
            Assert.False(File.Exists(_preferenze.PercorsoFile));

            operazione.Dispose();
            operazione.Dispose();

            Assert.Equal(EsitoCambioCantiere.Cambiato, (await gestore.CambiaAsync(SiteId.Fiorenza)).Esito);
        }

        [Fact]
        public async Task DueCambiInsieme_IlSecondoRifiutato()
        {
            var arrestoLento = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _servizi[SiteId.Milano] = _ => [new ServizioFinto("watcher", _registro) { ArrestoBloccato = arrestoLento }];
            var gestore = Crea();
            await gestore.AvviaAsync();

            Task<RisultatoCambioCantiere> primo = gestore.CambiaAsync(SiteId.Fiorenza);
            var secondo = await gestore.CambiaAsync(SiteId.Fiorenza);
            arrestoLento.SetResult();

            Assert.Equal(EsitoCambioCantiere.CambioGiaInCorso, secondo.Esito);
            Assert.Equal(EsitoCambioCantiere.Cambiato, (await primo).Esito);
            Assert.Equal(SiteId.Fiorenza, gestore.Attivo.Id);
        }

        [Fact]
        public async Task Barriera_EventoDelVecchioCantiereConsegnatoDopoIlCambioScartato()
        {
            var gestore = Crea();
            var ricevuti = new List<string>();
            // Una sottoscrizione qualunque: la barriera è nel bus, nessun modulo deve ricordarsene.
            using var sottoscrizione = _bus.Sottoscrivi<EventoProva>(e => ricevuti.Add(e.Testo));

            _bus.Pubblica(new EventoProva(SiteId.Milano, "milano prima del cambio"));
            await gestore.CambiaAsync(SiteId.Fiorenza);
            _bus.Pubblica(new EventoProva(SiteId.Milano, "milano in ritardo"));
            _bus.Pubblica(new EventoProva(SiteId.Fiorenza, "fiorenza"));
            SvuotaCodaUi();

            Assert.Equal(["fiorenza"], ricevuti);
        }

        [Fact]
        public async Task Barriera_ConsegnaImmediataEdEventiGlobali()
        {
            var gestore = Crea();
            var cantiere = new List<string>();
            var globali = 0;
            using var diCantiere = _bus.Sottoscrivi<EventoProva>(e => cantiere.Add(e.Testo), Consegna.Immediata);
            using var globale = _bus.Sottoscrivi<FlotteAggiornate>(_ => globali++, Consegna.Immediata);

            await gestore.CambiaAsync(SiteId.Fiorenza);
            _bus.Pubblica(new EventoProva(SiteId.Milano, "milano"));
            _bus.Pubblica(new FlotteAggiornate());
            await gestore.CambiaAsync(SiteId.Milano);
            _bus.Pubblica(new EventoProva(SiteId.Milano, "milano di nuovo"));

            Assert.Equal(["milano di nuovo"], cantiere);
            Assert.Equal(1, globali);
        }

        [Fact]
        public void Barriera_EventiDiMilanoDichiaranoIlCantiere()
        {
            Assert.Equal(SiteId.Milano, new LogDumpModificato().SiteId);
            Assert.Equal(SiteId.Milano, new CartellaLogDumpCambiata("a", "b").SiteId);
            Assert.Equal(SiteId.Fiorenza, new ConfigurazioneModificata(SiteId.Fiorenza, "destinatari.json").SiteId);
            Assert.IsNotAssignableFrom<IEventoDiCantiere>(new DatabaseModificato("train_software.db"));
            Assert.IsNotAssignableFrom<IEventoDiCantiere>(new FlotteAggiornate());
            Assert.IsNotAssignableFrom<IEventoDiCantiere>(new VisibilitaApplicazioneCambiata(true));
        }

        [Fact]
        public async Task SottoscrizionePerCantiere_SoloIlSuoESoloMentreEAttivo()
        {
            var gestore = Crea();
            var milano = new List<string>();
            using var sottoscrizione = _bus.SottoscriviPer<EventoProva>(gestore, SiteId.Milano, e => milano.Add(e.Testo), Consegna.Immediata);

            _bus.Pubblica(new EventoProva(SiteId.Milano, "uno"));
            _bus.Pubblica(new EventoProva(SiteId.Fiorenza, "di fiorenza"));
            await gestore.CambiaAsync(SiteId.Fiorenza);
            _bus.Pubblica(new EventoProva(SiteId.Milano, "dopo il cambio"));
            await gestore.CambiaAsync(SiteId.Milano);
            _bus.Pubblica(new EventoProva(SiteId.Milano, "due"));

            Assert.Equal(["uno", "due"], milano);
        }

        [Fact]
        public async Task PubblicazioneDalContesto_ScartataDopoLaSospensione()
        {
            var gestore = Crea();
            await gestore.AvviaAsync();
            var milano = gestore.Attivo;
            var ricevuti = new List<string>();
            using var sottoscrizione = _bus.Sottoscrivi<EventoProva>(e => ricevuti.Add(e.Testo), Consegna.Immediata);

            Assert.True(milano.Pubblica(new EventoProva(SiteId.Milano, "attivo")));
            await gestore.CambiaAsync(SiteId.Fiorenza);
            Assert.False(milano.Pubblica(new EventoProva(SiteId.Milano, "sospeso")));
            Assert.Throws<ArgumentException>(() => gestore.Attivo.Pubblica(new EventoProva(SiteId.Milano, "cantiere sbagliato")));

            Assert.Equal(["attivo"], ricevuti);
        }

        [Fact]
        public async Task ServizioCheNonParte_NonFermaGliAltriEFiniseNelLog()
        {
            _servizi[SiteId.Milano] = _ =>
            [
                new ServizioFinto("rotto", _registro) { ErroreAllAvvio = new IOException("cartella irraggiungibile") },
                new ServizioFinto("sano", _registro),
            ];
            var gestore = Crea();

            await gestore.AvviaAsync();

            Assert.Equal(["sano"], gestore.Attivo.ServiziAvviati);
            Assert.Contains("rotto", File.ReadAllText(_logErrori));
        }

        [Fact]
        public async Task CantiereSenzaServizi_NessunServizioAvviato()
        {
            _preferenze.SalvaCantiereAttivo(SiteId.Fiorenza);
            var gestore = Crea();

            await gestore.AvviaAsync();

            Assert.True(gestore.Attivo.Attivo);
            Assert.Empty(gestore.Attivo.ServiziAvviati);
        }

        [Fact]
        public async Task Arresto_AllUscitaRilasciaTutto()
        {
            _servizi[SiteId.Milano] = _ => [new ServizioFinto("watcher", _registro)];
            var gestore = Crea();
            await gestore.AvviaAsync();

            await gestore.FermaAsync();
            await gestore.FermaAsync();

            Assert.Equal(["avvio imc_av_milano watcher", "arresto watcher"], Registro());
            Assert.False(gestore.Attivo.Attivo);
            Assert.True(gestore.Attivo.Arresto.IsCancellationRequested);
        }

        [Fact]
        public async Task PreferenzaNonScrivibile_CambioAvvenutoComunque()
        {
            // Una cartella al posto del file: la scrittura fallisce, il cambio no.
            Directory.CreateDirectory(_preferenze.PercorsoFile);
            var gestore = Crea();

            var risultato = await gestore.CambiaAsync(SiteId.Fiorenza);

            Assert.Equal(EsitoCambioCantiere.Cambiato, risultato.Esito);
            Assert.False(risultato.PreferenzaSalvata);
            Assert.Equal(SiteId.Fiorenza, gestore.Attivo.Id);
            Assert.False(File.Exists(_preferenze.PercorsoFile + ".tmp"));
        }

        [Fact]
        public void Contesto_PercorsiDiUnAltroCantiereRifiutati()
        {
            Assert.Throws<ArgumentException>(() =>
                new ContestoCantiere(CatalogoCantieri.Fiorenza, new PercorsiCantiere(_cartella, SiteId.Milano), _bus));
        }

        [Fact]
        public void Contesto_FuoriDallAttivazioneIlTokenEGiaAnnullato()
        {
            var contesto = new ContestoCantiere(CatalogoCantieri.Fiorenza, new PercorsiCantiere(_cartella, SiteId.Fiorenza), _bus);

            Assert.True(contesto.Arresto.IsCancellationRequested);
            Assert.Null(contesto.OperazioneInCorso);
            Assert.Empty(contesto.ServiziAvviati);
        }
    }
}
