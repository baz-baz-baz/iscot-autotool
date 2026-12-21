using System.Linq;
using PersonalAutomationTool.Sites.ImcFiorenza.Dati;
using Xunit;

namespace PersonalAutomationTool.Tests.Siti.ImcFiorenza
{
    /// <summary>
    /// Le scritture del software nel report: refusi e varianti portati alla versione pulita, ELO e STB REGIONAL mai
    /// confusi, codici inesistenti e sconosciuti riconosciuti come tali.
    /// </summary>
    public sealed class CatalogoSoftwareTests
    {
        [Theory]
        // Le scritture vere del report.
        [InlineData("ELO 00.00.0005", "ELO", "00.00.0005")]
        [InlineData("ELO 00.00.0009", "ELO", "00.00.0009")]
        [InlineData("00.00.0009", "ELO", "00.00.0009")]
        [InlineData("ELO_ERTMS_BL3_02.02.B06 CR2", "ELO", "02.02")]
        [InlineData("ELO_ERTMS_BL3_02.02.B06 CR3", "ELO", "02.02")]
        [InlineData("ELO_ERTMS_BL3_02.02.B06 CR4", "ELO", "02.02")]
        [InlineData("STB 08.00.0013", "STB REGIONAL", "08.00.0013")]
        [InlineData("STB 08.00.0015", "STB REGIONAL", "08.00.0015")]
        // Quelle della richiesta e le varianti banali.
        [InlineData("02.02Cr2", "ELO", "02.02")]
        [InlineData("02.02CR3", "ELO", "02.02")]
        [InlineData("02.02 cr 14", "ELO", "02.02")]
        [InlineData("  elo   02.02.0006  CR ", "ELO", "02.02")]
        [InlineData("ELO 000009", "ELO", "00.00.0009")]
        [InlineData("STB REGIONAL 000015", "STB REGIONAL", "08.00.0015")]
        [InlineData("stb regional 08.00.0013", "STB REGIONAL", "08.00.0013")]
        public void Interpreta_Valide(string cella, string famiglia, string versione)
        {
            var codice = CatalogoSoftware.Interpreta(cella);

            Assert.Equal(EsitoCodice.Valido, codice.Esito);
            Assert.Equal(famiglia, codice.Famiglia);
            Assert.Equal(versione, codice.Versione);
            Assert.Equal(cella.Trim(), codice.Originale);
        }

        [Theory]
        [InlineData("ELO_ERTMS_BL3_02.02.B06 CR2", false)]
        [InlineData("ELO_ERTMS_BL3_02.02.B06", false)]
        [InlineData("ELO_ERTMS_BL3_02.02.B06 CR3", true)]
        [InlineData("02.02CR4", true)]
        public void Refuso_SoloIlCrTrascinato(string cella, bool refuso)
        {
            Assert.Equal(refuso, CatalogoSoftware.Interpreta(cella).Refuso);
        }

        [Theory]
        [InlineData("ELO 00.00.0010")]
        [InlineData("ELO_ERTMS_BL3_02.01.0003")]
        [InlineData("ELO_ERTMS_BL3_02.01.B03")]
        public void Inesistenti_MaiUnaVersione(string cella)
        {
            var codice = CatalogoSoftware.Interpreta(cella);

            Assert.Equal(EsitoCodice.Inesistente, codice.Esito);
            Assert.Null(codice.Famiglia);
            Assert.Null(codice.Versione);
        }

        [Theory]
        [InlineData("ELO_ERTMS_BL3_02.03.B01")]
        [InlineData("ELO_ERTMS_BL3_02.02.B07 CR2")]
        [InlineData("STB 08.00.0016")]
        [InlineData("STB 00.00.0009")]
        [InlineData("ELO 08.00.0015")]
        [InlineData("000015")]
        [InlineData("da verificare")]
        public void Sconosciuti_NonSiIndovina(string cella)
        {
            Assert.Equal(EsitoCodice.Sconosciuto, CatalogoSoftware.Interpreta(cella).Esito);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("  ")]
        public void Vuoto(string? cella)
        {
            Assert.Equal(EsitoCodice.Vuoto, CatalogoSoftware.Interpreta(cella).Esito);
        }

        [Fact]
        public void Livelli_SoloDentroLaFamiglia()
        {
            Assert.True(CatalogoSoftware.Livello("ELO", "02.02") > CatalogoSoftware.Livello("ELO", "00.00.0009"));
            Assert.True(CatalogoSoftware.Livello("STB REGIONAL", "08.00.0015") > CatalogoSoftware.Livello("STB REGIONAL", "08.00.0013"));
            Assert.Equal(-1, CatalogoSoftware.Livello("ELO", "08.00.0015"));
            Assert.Empty(CatalogoSoftware.VersioniDi("ELO").Intersect(CatalogoSoftware.VersioniDi("STB REGIONAL")));
        }

        [Fact]
        public void StbRegional_SoloSuEtr521()
        {
            Assert.Equal(["ETR521"], CatalogoSoftware.Flotte.Where(f => CatalogoSoftware.FamigliaDi(f) == "STB REGIONAL"));
        }
    }
}
