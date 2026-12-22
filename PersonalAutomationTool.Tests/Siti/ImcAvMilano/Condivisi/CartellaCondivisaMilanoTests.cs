using System;
using System.IO;
using System.Linq;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.Condivisi;
using Xunit;

namespace PersonalAutomationTool.Tests.Siti.ImcAvMilano.Condivisi
{
    /// <summary>Dove Milano cerca i dati condivisi, su PC diversi. Pura: nessun disco.</summary>
    public sealed class CartellaCondivisaMilanoTests
    {
        private const string Profilo = @"C:\Users\tecnico";
        private const string Sotto = @"SSB_SST - Interventi ETR500\OLD MAGAZZINO ETR500 MILANO";

        private static string Risolvi(string? indicata, string? radice, params string[] esistenti) =>
            CartellaCondivisa.Risolvi(indicata, radice, CartellaCondivisa.Giunzione, Profilo, c => esistenti.Contains(c, StringComparer.OrdinalIgnoreCase));

        [Fact]
        public void SottoLaRadiceTrovata() =>
            Assert.Equal(Path.Combine(@"D:\OneDrive\Hitachi Group", Sotto),
                Risolvi(null, @"D:\OneDrive\Hitachi Group", Path.Combine(@"D:\OneDrive\Hitachi Group", Sotto), Path.Combine(@"C:\SP_Sync", Sotto)));

        [Theory]
        [InlineData(@"C:\SP_Sync\Hitachi Group")]
        [InlineData(@"C:\SP_Sync")]
        public void GiunzioneCorta_SeLaRadiceNonHaLaCartella(string radice) =>
            Assert.Equal(Path.Combine(radice, Sotto), Risolvi(null, @"C:\Users\tecnico\Hitachi Group", Path.Combine(radice, Sotto)));

        [Fact]
        public void IndicataAMano_VinceAncheSeOraNonCe()
        {
            Assert.Equal(@"E:\Dati", Risolvi(@"E:\Dati", @"D:\Hitachi Group", Path.Combine(@"D:\Hitachi Group", Sotto)));
            Assert.Equal(Path.Combine(@"D:\Hitachi Group", Sotto), Risolvi(@"relativa\no", @"D:\Hitachi Group", Path.Combine(@"D:\Hitachi Group", Sotto)));
        }

        [Fact]
        public void DaNessunaParte_DoveCiSiAspetterebbeDiTrovarla() =>
            Assert.Equal(Path.Combine(Profilo, "Hitachi Group", Sotto), Risolvi(null, null));
    }
}
