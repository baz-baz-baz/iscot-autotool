using System;
using PersonalAutomationTool.Core.Cantieri;
using Xunit;

namespace PersonalAutomationTool.Tests.Core.Cantieri
{
    /// <summary>
    /// Tier 1: identificatori, definizioni e turni dei cantieri (DESIGN_CANTIERI.md §7.1, §7.10). Funzioni pure.
    /// </summary>
    public sealed class CatalogoCantieriTests
    {
        [Theory]
        [InlineData("imc_av_milano")]
        [InlineData("imc_fiorenza")]
        [InlineData("cantiere_2")]
        public void SiteId_FormatoValido(string testo)
        {
            Assert.True(SiteId.TryParse(testo, out var id));
            Assert.Equal(testo, id.Valore);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("..")]
        [InlineData(@"..\..\Windows")]
        [InlineData("imc/fiorenza")]
        [InlineData("IMC_Fiorenza")]
        [InlineData("imc fiorenza")]
        [InlineData("_imc")]
        [InlineData("x")]
        public void SiteId_RifiutaCioCheNonPuoEssereUnaCartella(string? testo)
        {
            Assert.False(SiteId.TryParse(testo, out var id));
            Assert.True(id.IsVuoto);
        }

        [Fact]
        public void SiteId_UguaglianzaPerValore()
        {
            Assert.True(SiteId.TryParse("imc_fiorenza", out var letto));
            Assert.Equal(SiteId.Fiorenza, letto);
            Assert.NotEqual(SiteId.Milano, SiteId.Fiorenza);
            Assert.NotEqual(default, SiteId.Milano);
            Assert.Equal(string.Empty, default(SiteId).Valore);
        }

        [Fact]
        public void Catalogo_MilanoPredefinitoEPrimoDellaComboBox()
        {
            Assert.Same(CatalogoCantieri.Milano, CatalogoCantieri.Predefinito);
            Assert.Equal([SiteId.Milano, SiteId.Fiorenza], [CatalogoCantieri.Tutti[0].Id, CatalogoCantieri.Tutti[1].Id]);
            Assert.Equal("IMC AV Milano", CatalogoCantieri.Milano.Etichetta);
            Assert.Equal("IMC Fiorenza", CatalogoCantieri.Fiorenza.Etichetta);
        }

        [Fact]
        public void Catalogo_CantiereSconosciuto()
        {
            Assert.True(SiteId.TryParse("imc_altro", out var altro));
            Assert.Null(CatalogoCantieri.Trova(altro));
            Assert.Throws<ArgumentException>(() => CatalogoCantieri.Ottieni(altro));
        }

        [Fact]
        public void Definizione_TestiDellInterfaccia()
        {
            Assert.Equal("IMC Fiorenza · Tecnico SSB", CatalogoCantieri.Fiorenza.Sottotitolo);
            Assert.Equal("IMC AV Milano · Tecnico SSB", CatalogoCantieri.Milano.Sottotitolo);
            Assert.Equal("[IMC Fiorenza]", CatalogoCantieri.Fiorenza.PrefissoNotifiche);
            Assert.Equal("[IMC AV Milano]", CatalogoCantieri.Milano.PrefissoNotifiche);
        }

        /// <summary>Gli stessi testi che la barra laterale mostrava prima dei cantieri.</summary>
        [Theory]
        [InlineData(6, 0, "1° Turno · 06:00–14:00")]
        [InlineData(13, 59, "1° Turno · 06:00–14:00")]
        [InlineData(14, 0, "2° Turno · 14:00–22:00")]
        [InlineData(21, 59, "2° Turno · 14:00–22:00")]
        [InlineData(22, 0, "3° Turno · 22:00–06:00")]
        [InlineData(0, 0, "3° Turno · 22:00–06:00")]
        [InlineData(5, 59, "3° Turno · 22:00–06:00")]
        public void Milano_TreTurniSulleVentiquattroOre(int ore, int minuti, string atteso)
        {
            Assert.Equal(atteso, CatalogoCantieri.Milano.DescriviTurno(new TimeOnly(ore, minuti)));
        }

        [Theory]
        [InlineData(9, 0, "1° Turno · 09:00–18:00")]
        [InlineData(12, 30, "1° Turno · 09:00–18:00")]
        [InlineData(17, 59, "1° Turno · 09:00–18:00")]
        [InlineData(18, 0, "Fuori turno")]
        [InlineData(21, 59, "Fuori turno")]
        [InlineData(22, 0, "2° Turno · 22:00–06:00")]
        [InlineData(23, 59, "2° Turno · 22:00–06:00")]
        [InlineData(0, 0, "2° Turno · 22:00–06:00")]
        [InlineData(5, 59, "2° Turno · 22:00–06:00")]
        [InlineData(6, 0, "Fuori turno")]
        [InlineData(8, 59, "Fuori turno")]
        public void Fiorenza_DueTurniEBuchiFuoriTurno(int ore, int minuti, string atteso)
        {
            Assert.Equal(atteso, CatalogoCantieri.Fiorenza.DescriviTurno(new TimeOnly(ore, minuti)));
        }

        [Fact]
        public void Turno_ConInizioUgualeAllaFineEVuoto()
        {
            var vuoto = new TurnoCantiere("Nessuno", new TimeOnly(8, 0), new TimeOnly(8, 0));
            Assert.False(vuoto.Contiene(new TimeOnly(8, 0)));
            Assert.False(vuoto.Contiene(new TimeOnly(20, 0)));
        }

        [Fact]
        public void Turno_FineEsclusaInizioIncluso()
        {
            var notte = CatalogoCantieri.Fiorenza.Turni[1];
            Assert.True(notte.Contiene(new TimeOnly(22, 0)));
            Assert.False(notte.Contiene(new TimeOnly(6, 0)));
            Assert.Equal("22:00–06:00", notte.Orario);
        }
    }
}
