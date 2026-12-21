using System;
using System.Linq;
using PersonalAutomationTool.Composizione;
using PersonalAutomationTool.Shell.Siti;
using PersonalAutomationTool.Sites.ImcAvMilano;
using PersonalAutomationTool.Sites.ImcFiorenza;
using Xunit;

namespace PersonalAutomationTool.Tests.Shell
{
    /// <summary>
    /// Tier 1: identificatori, descrittori e turni dei siti, e l'elenco dei siti dell'eseguibile (AUDIT_SITI.md §7.1–7.2).
    /// Funzioni pure.
    /// </summary>
    public sealed class SiteIdETurniTests
    {
        [Theory]
        [InlineData("imc_av_milano")]
        [InlineData("imc_fiorenza")]
        [InlineData("sito_2")]
        public void SiteId_FormatoValido(string testo)
        {
            Assert.True(SiteId.TryParse(testo, out var id));
            Assert.Equal(testo, id.Valore);
            Assert.Equal(id, SiteId.Da(testo));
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
        [InlineData("a")]
        public void SiteId_RifiutaCioCheNonPuoEssereUnaCartella(string? testo)
        {
            Assert.False(SiteId.TryParse(testo, out var id));
            Assert.True(id.IsVuoto);
            if (testo is not null) Assert.ThrowsAny<ArgumentException>(() => SiteId.Da(testo));
        }

        [Fact]
        public void SiteId_UguaglianzaPerValore()
        {
            Assert.Equal(SiteId.Da("imc_fiorenza"), SiteId.Da("imc_fiorenza"));
            Assert.NotEqual(SiteId.Da("imc_fiorenza"), SiteId.Da("imc_av_milano"));
            Assert.Equal(SiteId.Da("imc_fiorenza").GetHashCode(), SiteId.Da("imc_fiorenza").GetHashCode());
        }

        [Fact]
        public void Elenco_MilanoPrimoEPredefinito_PoiFiorenza()
        {
            Assert.Equal(["imc_av_milano", "imc_fiorenza"], SiteRegistry.Siti.Select(s => s.Descrittore.Id.Valore));
            Assert.Same(SitoImcAvMilano.Descrittore, SiteRegistry.Siti[0].Descrittore);
            Assert.Same(SitoImcFiorenza.Descrittore, SiteRegistry.Siti[1].Descrittore);
        }

        /// <summary>Ogni registrazione crea un modulo nuovo a ogni chiamata: nessuno stato sopravvive a un cambio di sito.</summary>
        [Fact]
        public void Elenco_OgniAttivazioneUnModuloNuovo()
        {
            var fiorenza = SiteRegistry.Siti.Single(s => s.Descrittore.Id == SitoImcFiorenza.Id);

            ISiteModule primo = fiorenza.CreaModulo();
            ISiteModule secondo = fiorenza.CreaModulo();

            Assert.NotSame(primo, secondo);
            Assert.IsType<ImcFiorenzaSiteModule>(primo);
            Assert.Same(SitoImcFiorenza.Descrittore, primo.Descrittore);
        }

        [Fact]
        public void Descrittore_TestiDellInterfaccia()
        {
            var milano = SitoImcAvMilano.Descrittore;
            var fiorenza = SitoImcFiorenza.Descrittore;

            Assert.Equal("IMC AV Milano · Tecnico SSB", milano.Sottotitolo);
            Assert.Equal("Personal Automation Tool — IMC AV Milano", milano.TitoloFinestra);
            Assert.Equal("[IMC AV Milano]", milano.PrefissoNotifiche);
            Assert.Equal("IMC Fiorenza · Tecnico SSB", fiorenza.Sottotitolo);
            Assert.Equal("Personal Automation Tool — IMC Fiorenza", fiorenza.TitoloFinestra);
            Assert.Equal("[IMC Fiorenza]", fiorenza.PrefissoNotifiche);
            Assert.Equal("09:00–18:00 · 22:00–06:00", fiorenza.RiepilogoTurni);
        }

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
            Assert.Equal(atteso, SitoImcAvMilano.Descrittore.DescriviTurno(new TimeOnly(ore, minuti)));
        }

        [Theory]
        [InlineData(9, 0, "1° Turno · 09:00–18:00")]
        [InlineData(17, 59, "1° Turno · 09:00–18:00")]
        [InlineData(18, 0, "Fuori turno")]
        [InlineData(21, 59, "Fuori turno")]
        [InlineData(22, 0, "2° Turno · 22:00–06:00")]
        [InlineData(3, 0, "2° Turno · 22:00–06:00")]
        [InlineData(6, 0, "Fuori turno")]
        [InlineData(8, 59, "Fuori turno")]
        public void Fiorenza_DueTurniEBuchiFuoriTurno(int ore, int minuti, string atteso)
        {
            Assert.Equal(atteso, SitoImcFiorenza.Descrittore.DescriviTurno(new TimeOnly(ore, minuti)));
        }

        [Fact]
        public void Turno_FineEsclusaInizioIncluso()
        {
            var turno = new TurnoSito("Prova", new TimeOnly(9, 0), new TimeOnly(18, 0));

            Assert.True(turno.Contiene(new TimeOnly(9, 0)));
            Assert.False(turno.Contiene(new TimeOnly(18, 0)));
            Assert.False(turno.Contiene(new TimeOnly(8, 59)));
        }

        [Fact]
        public void Descrittore_SenzaIdentificatoreONome_Rifiutato()
        {
            Assert.Throws<ArgumentException>(() => new SiteDescriptor(default, "Sito", "Ruolo", [], []));
            Assert.Throws<ArgumentException>(() => new SiteDescriptor(SiteId.Da("sito_x"), " ", "Ruolo", [], []));
        }
    }
}
