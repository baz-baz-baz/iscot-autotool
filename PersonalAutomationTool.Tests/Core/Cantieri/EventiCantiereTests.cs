using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using PersonalAutomationTool.Core.Cantieri;
using PersonalAutomationTool.Core.Eventi;
using Xunit;

namespace PersonalAutomationTool.Tests.Core.Cantieri
{
    /// <summary>
    /// <see cref="EventiCantiere.SottoscriviDiCantiere{T}"/>: una vista di un cantiere che ascolta un evento globale lo riceve
    /// subito mentre il suo cantiere è attivo; altrimenti l'ultimo arrivato le viene consegnato una volta sola al ritorno
    /// (DESIGN_CANTIERI.md §7.4). È ciò che impedisce alla HOME di Milano di rileggere LOG &amp; DUMP mentre si lavora su
    /// Fiorenza, senza lasciarla indietro.
    /// </summary>
    public sealed class EventiCantiereTests : IDisposable
    {
        private sealed record EventoGlobale(int Numero);

        private readonly string _cartella = Path.Combine(Path.GetTempPath(), $"PatTests_eventiCantiere_{Guid.NewGuid():N}");
        private readonly EventBus _bus = new(azione => azione());
        private readonly List<int> _ricevuti = [];

        public void Dispose()
        {
            try { if (Directory.Exists(_cartella)) Directory.Delete(_cartella, true); } catch (IOException) { }
        }

        private CantiereManager CreaGestore(SiteId iniziale)
        {
            var preferenze = new AppPrefsStore(Path.Combine(_cartella, AppPrefsStore.NomeFile));
            if (iniziale != SiteId.Milano) preferenze.SalvaCantiereAttivo(iniziale);
            return new CantiereManager(preferenze, _bus, definizione =>
                new ContestoCantiere(definizione, new PercorsiCantiere(_cartella, definizione.Id), _bus, _ => []));
        }

        private IDisposable SottoscriviMilano(CantiereManager gestore) =>
            _bus.SottoscriviDiCantiere<EventoGlobale>(SiteId.Milano, e => _ricevuti.Add(e.Numero), Consegna.Immediata, gestore);

        [Fact]
        public void CantiereAttivo_ConsegnaSubito()
        {
            var gestore = CreaGestore(SiteId.Milano);
            using var sottoscrizione = SottoscriviMilano(gestore);

            _bus.Pubblica(new EventoGlobale(1));
            _bus.Pubblica(new EventoGlobale(2));

            Assert.Equal([1, 2], _ricevuti);
        }

        [Fact]
        public async Task CantiereInattivo_TieneDaParteLUltimoEloConsegnaUnaVoltaAlRitorno()
        {
            var gestore = CreaGestore(SiteId.Fiorenza);
            using var sottoscrizione = SottoscriviMilano(gestore);

            _bus.Pubblica(new EventoGlobale(1));
            _bus.Pubblica(new EventoGlobale(2));
            _bus.Pubblica(new EventoGlobale(3));
            Assert.Empty(_ricevuti);

            await gestore.CambiaAsync(SiteId.Milano);
            Assert.Equal([3], _ricevuti);

            _bus.Pubblica(new EventoGlobale(4));
            Assert.Equal([3, 4], _ricevuti);

            // Andata e ritorno senza nulla in sospeso: nessuna consegna in più.
            await gestore.CambiaAsync(SiteId.Fiorenza);
            await gestore.CambiaAsync(SiteId.Milano);
            Assert.Equal([3, 4], _ricevuti);
        }

        [Fact]
        public async Task EventoArrivatoColCantiereAttivo_NonVieneRipetutoAlRitorno()
        {
            var gestore = CreaGestore(SiteId.Fiorenza);
            using var sottoscrizione = SottoscriviMilano(gestore);

            _bus.Pubblica(new EventoGlobale(1));
            await gestore.CambiaAsync(SiteId.Milano);
            _bus.Pubblica(new EventoGlobale(2));
            await gestore.CambiaAsync(SiteId.Fiorenza);
            await gestore.CambiaAsync(SiteId.Milano);

            Assert.Equal([1, 2], _ricevuti);
        }

        [Fact]
        public async Task DopoIlRilascio_NienteDiNiente()
        {
            var gestore = CreaGestore(SiteId.Fiorenza);
            var sottoscrizione = SottoscriviMilano(gestore);

            _bus.Pubblica(new EventoGlobale(1));
            sottoscrizione.Dispose();
            await gestore.CambiaAsync(SiteId.Milano);
            _bus.Pubblica(new EventoGlobale(2));

            Assert.Empty(_ricevuti);
        }
    }
}
