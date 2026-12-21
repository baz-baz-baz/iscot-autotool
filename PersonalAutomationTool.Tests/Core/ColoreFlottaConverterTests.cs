using PersonalAutomationTool.Sites.ImcAvMilano.Core.Converters;
using Xunit;

namespace PersonalAutomationTool.Tests.Core
{
    /// <summary>Tier 1: il colore di una flotta dal tipo o dal nome della cartella madre (§6.1-septuagies-quater).</summary>
    public sealed class ColoreFlottaConverterTests
    {
        [Theory]
        [InlineData("E404P", "BrushFlottaE404P")]
        [InlineData("E404P 21", "BrushFlottaE404P")]
        [InlineData("ETR500", "BrushFlottaE404P")]
        [InlineData("ETR700 07", "BrushFlottaEtr700")]
        [InlineData("ETR1000", "BrushFlottaEtr1000")]
        [InlineData("ETR1000 46", "BrushFlottaEtr1000")]
        [InlineData("ETR1000 I-F", "BrushFlottaEtr1000If")]
        [InlineData("ETR1000IF 03", "BrushFlottaEtr1000If")]
        [InlineData("ETR1001FH", "BrushFlottaEtr1001Fh")]
        [InlineData("etr421 12", "BrushFlottaEtr421")]
        [InlineData("ETR521", "BrushFlottaEtr521")]
        [InlineData("ETR522", "BrushFlottaEtr522")]
        [InlineData("Cartella qualunque", "BrushPuntoSpento")]
        [InlineData(null, "BrushPuntoSpento")]
        public void ChiaveDelColore(string? nome, string attesa) =>
            Assert.Equal(attesa, ColoreFlottaConverter.ChiaveRisorsa(nome));
    }
}
