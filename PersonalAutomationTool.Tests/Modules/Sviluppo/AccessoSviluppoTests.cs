using PersonalAutomationTool.Sites.ImcAvMilano.Modules.Sviluppo;
using Xunit;

namespace PersonalAutomationTool.Tests.Modules.Sviluppo
{
    /// <summary>Tier 1: la verifica della password del modulo SVILUPPO (§6.1-quinquagies-bis di PROJECT_MEMORY.md).</summary>
    public sealed class AccessoSviluppoTests
    {
        [Fact]
        public void PasswordCorretta_Accettata() => Assert.True(AccessoSviluppo.Verifica("12345"));

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("1234")]
        [InlineData("123456")]
        [InlineData("54321")]
        [InlineData(" 12345")]
        [InlineData("12345 ")]
        [InlineData("１２３４５")] // cifre a larghezza piena: si somigliano, ma non sono la password
        public void QualunqueAltroValore_Rifiutato(string? inserita) => Assert.False(AccessoSviluppo.Verifica(inserita));
    }
}
