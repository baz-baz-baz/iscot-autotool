using System;
using System.Collections.Generic;
using PersonalAutomationTool.Sites.ImcAvMilano.Modules.Home;
using Xunit;

namespace PersonalAutomationTool.Tests.Modules.Home
{
    public sealed class StatoPercorsiHitachiTests
    {
        private static PathHealthCheckItem Riga(PathHealthStatus stato) => new("Report Interventi ETR700", @"C:\percorso\di\prova", stato, "");

        private static readonly DateTime Alle8 = new(2026, 12, 14, 8, 12, 0);

        [Theory]
        [InlineData(0, 0, "Tutti i percorsi sono a posto")]
        [InlineData(0, 1, "1 avviso")]
        [InlineData(0, 3, "3 avvisi")]
        [InlineData(1, 0, "1 errore")]
        [InlineData(2, 1, "2 errori e 1 avviso")]
        public void Descrivi(int errori, int avvisi, string atteso) =>
            Assert.Equal(atteso, StatoPercorsiHitachi.Descrivi(errori, avvisi));

        [Fact]
        public void PrimaDelControllo_NessunPallino()
        {
            var stato = new StatoPercorsiHitachi();

            Assert.False(stato.Controllato);
            Assert.False(stato.HaProblemi);
            Assert.Equal("Non ancora verificati in questa sessione", stato.Riepilogo);
        }

        [Fact]
        public void AccessoNegato_ContaComeErrore()
        {
            var stato = new StatoPercorsiHitachi();

            stato.Registra([Riga(PathHealthStatus.Ok), Riga(PathHealthStatus.AccessoNegato), Riga(PathHealthStatus.Errore), Riga(PathHealthStatus.Avviso)], Alle8);

            Assert.Equal(2, stato.Errori);
            Assert.Equal(1, stato.Avvisi);
            Assert.True(stato.HaErrori);
            Assert.Equal("2 errori e 1 avviso · controllati alle 08:12", stato.Riepilogo);
        }

        [Fact]
        public void Registra_DiceSeIProblemiSonoNuovi()
        {
            var stato = new StatoPercorsiHitachi();
            var tuttoOk = new List<PathHealthCheckItem> { Riga(PathHealthStatus.Ok) };
            var conAvviso = new List<PathHealthCheckItem> { Riga(PathHealthStatus.Ok), Riga(PathHealthStatus.Avviso) };

            Assert.False(stato.Registra(tuttoOk, Alle8));
            Assert.True(stato.Registra(conAvviso, Alle8));
            Assert.False(stato.Registra(conAvviso, Alle8)); // già visti: nessuna nuova notifica
            Assert.False(stato.Registra(tuttoOk, Alle8));
            Assert.False(stato.HaProblemi);
            Assert.Equal("Tutti i percorsi sono a posto · controllati alle 08:12", stato.Riepilogo);
        }
    }
}
