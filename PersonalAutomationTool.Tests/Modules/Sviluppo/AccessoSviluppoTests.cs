using PersonalAutomationTool.Sites.ImcAvMilano.Modules.Sviluppo;
using Xunit;

namespace PersonalAutomationTool.Tests.Modules.Sviluppo
{
    /// <summary>
    /// Tier 1: la verifica della password del modulo SVILUPPO (§6.1-quinquagies-bis di PROJECT_MEMORY.md). La password vera non è scritta
    /// nemmeno qui: che quella giusta si accetti lo prova <c>ImprontaPasswordTests</c>.
    /// </summary>
    public sealed class AccessoSviluppoTests
    {
        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("1234")]
        [InlineData("123456")]
        [InlineData("54321")]
        [InlineData(" ")]
        public void QualunqueAltroValore_Rifiutato(string? inserita) => Assert.False(AccessoSviluppo.Verifica(inserita));
    }
}
