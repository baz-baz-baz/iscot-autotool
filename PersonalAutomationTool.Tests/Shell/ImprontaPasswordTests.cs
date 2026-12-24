using System;
using PersonalAutomationTool.Shell.Infrastruttura;
using PersonalAutomationTool.Sites.ImcFiorenza.Pagine;
using Xunit;

namespace PersonalAutomationTool.Tests.Shell
{
    public sealed class ImprontaPasswordTests
    {
        [Fact]
        public void SoloLaPasswordGiusta_ENonSiLegge()
        {
            const string password = "password di prova";
            string impronta = ImprontaPassword.Crea(password);

            Assert.DoesNotContain(password, impronta);
            Assert.NotEqual(impronta, ImprontaPassword.Crea(password)); // il sale cambia
            Assert.True(ImprontaPassword.Verifica(password, impronta));
            foreach (string? sbagliata in new[] { null, "", " ", "Password di prova", " password di prova", "password di prova ", impronta })
                Assert.False(ImprontaPassword.Verifica(sbagliata, impronta));
            Assert.Throws<FormatException>(() => ImprontaPassword.Verifica(password, "rovinata"));
        }

        [Fact]
        public void SviluppoFiorenza_SiSbloccaConLaSuaPassword()
        {
            var sblocco = new SbloccoSviluppoFiorenza(ImprontaPassword.Crea("password di prova"));
            Assert.False(sblocco.Sblocca("altra"));
            Assert.Equal((false, true), (sblocco.Sbloccato, sblocco.PasswordErrata));
            Assert.True(sblocco.Sblocca("password di prova"));
            Assert.Equal((true, false), (sblocco.Sbloccato, sblocco.PasswordErrata));
            sblocco.BloccaCommand.Execute(null);
            Assert.False(sblocco.Sbloccato);
        }
    }
}
