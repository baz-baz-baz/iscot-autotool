using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using PersonalAutomationTool.Sites.ImcAvMilano.Core;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.Eventi;
using Xunit;
using PersonalAutomationTool.Shell.Infrastruttura;

namespace PersonalAutomationTool.Tests.Core.Eventi
{
    /// <summary>
    /// Tier 1: il bus degli eventi e i due attrezzi che lo accompagnano — <see cref="UltimoVince"/> e
    /// <see cref="SincronizzazioneCollezione"/> (§6.1-quinquagies di PROJECT_MEMORY.md). La consegna sul
    /// thread UI è sostituita da una coda esplicita, così i test decidono quando "gira il dispatcher".
    /// </summary>
    [Collection("CrashReporterLog")]
    public sealed class EventBusTests : IDisposable
    {
        private sealed record EventoA(int Valore);
        private sealed record EventoB;

        private readonly string _logErrori = Path.Combine(Path.GetTempPath(), $"PatTests_bus_{Guid.NewGuid():N}.log");
        private readonly Queue<Action> _codaUi = new();
        private readonly EventBus _bus;

        public EventBusTests()
        {
            _bus = new EventBus(azione => _codaUi.Enqueue(azione));
            CrashReporter.PercorsoLogSostitutivo = _logErrori;
        }

        public void Dispose()
        {
            CrashReporter.PercorsoLogSostitutivo = null;
            try { File.Delete(_logErrori); } catch (IOException) { }
        }

        private void GiraDispatcher()
        {
            while (_codaUi.Count > 0) _codaUi.Dequeue()();
        }

        // ------------------------------------------------------------------------------------------
        // EventBus
        // ------------------------------------------------------------------------------------------

        [Fact]
        public void Pubblica_ConsegnaSoloAiGestoriDelTipo()
        {
            var ricevutiA = new List<int>();
            int ricevutiB = 0;
            _bus.Sottoscrivi<EventoA>(e => ricevutiA.Add(e.Valore), Consegna.Immediata);
            _bus.Sottoscrivi<EventoB>(_ => ricevutiB++, Consegna.Immediata);

            _bus.Pubblica(new EventoA(7));

            Assert.Equal([7], ricevutiA);
            Assert.Equal(0, ricevutiB);
        }

        [Fact]
        public void ConsegnaThreadUi_PassaDalDispatcher_UnaVoltaPerEvento()
        {
            int ricevuti = 0;
            _bus.Sottoscrivi<EventoA>(_ => ricevuti++);
            _bus.Sottoscrivi<EventoA>(_ => ricevuti++);

            _bus.Pubblica(new EventoA(1));

            Assert.Equal(0, ricevuti);          // nulla finché il dispatcher non gira
            Assert.Single(_codaUi);             // un solo passaggio per tutti i gestori UI
            GiraDispatcher();
            Assert.Equal(2, ricevuti);
        }

        [Fact]
        public void Rilasciata_NonRiceveNulla_NemmenoLeConsegneGiaInCoda()
        {
            // Una vista chiusa fra la pubblicazione e il giro del dispatcher non deve essere richiamata.
            int ricevuti = 0;
            var sottoscrizione = _bus.Sottoscrivi<EventoA>(_ => ricevuti++);

            _bus.Pubblica(new EventoA(1));
            sottoscrizione.Dispose();
            GiraDispatcher();
            _bus.Pubblica(new EventoA(2));
            GiraDispatcher();

            Assert.Equal(0, ricevuti);
            Assert.Equal(0, _bus.ContaSottoscrizioni<EventoA>());
        }

        [Fact]
        public void DisposeRipetuto_Innocuo()
        {
            var sottoscrizione = _bus.Sottoscrivi<EventoA>(_ => { });
            sottoscrizione.Dispose();

            Assert.Null(Record.Exception(sottoscrizione.Dispose));
        }

        [Fact]
        public void GestoreCheLancia_NonFermaGliAltri_EFinisceNelLog()
        {
            int secondo = 0;
            _bus.Sottoscrivi<EventoA>(_ => throw new InvalidOperationException("gestore rotto"), Consegna.Immediata);
            _bus.Sottoscrivi<EventoA>(_ => secondo++, Consegna.Immediata);

            _bus.Pubblica(new EventoA(1));

            Assert.Equal(1, secondo);
            Assert.Contains("gestore rotto", File.ReadAllText(_logErrori));
        }

        [Fact]
        public void PubblicaSenzaSottoscrittori_NonFaNulla()
        {
            Assert.Null(Record.Exception(() => _bus.Pubblica(new EventoB())));
            Assert.Empty(_codaUi);
        }

        [Fact]
        public async Task SottoscrizioniEPubblicazioniConcorrenti_NessunaEccezioneNessunaPerdita()
        {
            var bus = new EventBus(azione => azione());
            int ricevuti = 0;
            using var fisso = bus.Sottoscrivi<EventoA>(_ => Interlocked.Increment(ref ricevuti), Consegna.Immediata);

            var pubblicatori = Enumerable.Range(0, 4).Select(_ => Task.Run(() =>
            {
                for (int i = 0; i < 1000; i++) bus.Pubblica(new EventoA(i));
            }));
            var sottoscrittori = Enumerable.Range(0, 4).Select(_ => Task.Run(() =>
            {
                for (int i = 0; i < 1000; i++) bus.Sottoscrivi<EventoA>(_ => { }, Consegna.Immediata).Dispose();
            }));

            await Task.WhenAll(pubblicatori.Concat(sottoscrittori));

            Assert.Equal(4000, ricevuti);
            Assert.Equal(1, bus.ContaSottoscrizioni<EventoA>());
        }

        // ------------------------------------------------------------------------------------------
        // UltimoVince
        // ------------------------------------------------------------------------------------------

        [Fact]
        public async Task UltimoVince_LaRichiestaNuovaAnnullaQuellaInCorso()
        {
            using var esecuzione = new UltimoVince("test");
            var applicati = new List<int>();
            var sblocco = new TaskCompletionSource();

            Task prima = esecuzione.Avvia(async token =>
            {
                await sblocco.Task.WaitAsync(token);
                applicati.Add(1);
            });
            Task seconda = esecuzione.Avvia(token =>
            {
                applicati.Add(2);
                return Task.CompletedTask;
            });

            await Task.WhenAll(prima, seconda);
            sblocco.SetResult();

            Assert.Equal([2], applicati);
        }

        [Fact]
        public async Task UltimoVince_ErroreDelLavoro_NonSiPropagaEFinisceNelLog()
        {
            using var esecuzione = new UltimoVince("ricarica di prova");

            await esecuzione.Avvia(_ => throw new IOException("cartella sparita"));

            Assert.Contains("cartella sparita", File.ReadAllText(_logErrori));
        }

        [Fact]
        public async Task UltimoVince_DopoDispose_NonAvviaPiuNulla()
        {
            var esecuzione = new UltimoVince("test");
            esecuzione.Dispose();
            bool eseguito = false;

            await esecuzione.Avvia(_ =>
            {
                eseguito = true;
                return Task.CompletedTask;
            });

            Assert.False(eseguito);
        }

        // ------------------------------------------------------------------------------------------
        // SincronizzazioneCollezione
        // ------------------------------------------------------------------------------------------

        private sealed class Voce(string chiave, int valore)
        {
            public string Chiave { get; } = chiave;
            public int Valore { get; set; } = valore;
        }

        [Fact]
        public void Sincronizza_ElencoIdentico_NessunaNotifica()
        {
            var collezione = new ObservableCollection<Voce>([new("a", 1), new("b", 2)]);
            var notifiche = new List<NotifyCollectionChangedAction>();
            collezione.CollectionChanged += (_, e) => notifiche.Add(e.Action);

            bool modificata = SincronizzazioneCollezione.Applica(collezione, [new("a", 1), new("b", 2)], v => v.Chiave,
                aggiorna: (vecchia, nuova) => vecchia.Valore = nuova.Valore);

            Assert.False(modificata);
            Assert.Empty(notifiche);
        }

        [Fact]
        public void Sincronizza_ConAggiorna_ConservaLeIstanze()
        {
            var a = new Voce("a", 1);
            var collezione = new ObservableCollection<Voce>([a]);

            SincronizzazioneCollezione.Applica(collezione, [new("a", 9)], v => v.Chiave,
                aggiorna: (vecchia, nuova) => vecchia.Valore = nuova.Valore);

            Assert.Same(a, Assert.Single(collezione));
            Assert.Equal(9, a.Valore);
        }

        [Fact]
        public void Sincronizza_AggiunteRimozioniSpostamenti()
        {
            var a = new Voce("a", 1);
            var b = new Voce("b", 2);
            var c = new Voce("c", 3);
            var collezione = new ObservableCollection<Voce>([a, b, c]);
            var notifiche = new List<NotifyCollectionChangedAction>();
            collezione.CollectionChanged += (_, e) => notifiche.Add(e.Action);

            var d = new Voce("d", 4);
            SincronizzazioneCollezione.Applica(collezione, [new("c", 3), d, new("a", 1)], v => v.Chiave);

            Assert.Equal([c, d, a], collezione);
            Assert.DoesNotContain(NotifyCollectionChangedAction.Reset, notifiche);
        }

        [Fact]
        public void Sincronizza_ConUguali_SostituisceSoloLaVoceCambiata()
        {
            var a = new Voce("a", 1);
            var b = new Voce("b", 2);
            var collezione = new ObservableCollection<Voce>([a, b]);
            var notifiche = new List<NotifyCollectionChangedAction>();
            collezione.CollectionChanged += (_, e) => notifiche.Add(e.Action);

            var bNuova = new Voce("b", 20);
            SincronizzazioneCollezione.Applica(collezione, [new("a", 1), bNuova], v => v.Chiave,
                uguali: (x, y) => x.Valore == y.Valore);

            Assert.Same(a, collezione[0]);
            Assert.Same(bNuova, collezione[1]);
            Assert.Equal([NotifyCollectionChangedAction.Replace], notifiche);
        }

        [Fact]
        public void Sincronizza_ChiaviRipetute_AbbinateInOrdine()
        {
            var primo = new Voce("x", 1);
            var secondo = new Voce("x", 2);
            var collezione = new ObservableCollection<Voce>([primo, secondo]);

            SincronizzazioneCollezione.Applica(collezione, [new("x", 1)], v => v.Chiave);

            Assert.Same(primo, Assert.Single(collezione));
        }
    }
}
