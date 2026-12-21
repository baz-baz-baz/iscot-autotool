using System;
using System.Linq;
using System.Reflection;
using System.Windows.Controls;
using PersonalAutomationTool.Sites.ImcAvMilano.Modules.Sviluppo;
using Xunit;
using PersonalAutomationTool.Shell.Finestra;

namespace PersonalAutomationTool.Tests.Modules.Sviluppo
{
    /// <summary>
    /// Tier 1: la pagina SVILUPPO dentro la finestra principale (§6.1-septuagies-quater di PROJECT_MEMORY.md) si
    /// sblocca solo con la password e si blocca di nuovo a comando; ha soltanto i due sottomoduli. Il blocco
    /// all'uscita dalla pagina è in <c>ShellViewModelTests</c>.
    /// </summary>
    public sealed class SbloccoSviluppoTests
    {
        [Fact]
        public void AllAvvio_Bloccata()
        {
            var stato = new SbloccoSviluppo();

            Assert.False(stato.Sbloccato);
            Assert.False(stato.PasswordErrata);
        }

        [Fact]
        public void PasswordGiusta_Sblocca()
        {
            var stato = new SbloccoSviluppo();

            Assert.True(stato.Sblocca("12345"));

            Assert.True(stato.Sbloccato);
            Assert.False(stato.PasswordErrata);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("1234")]
        [InlineData(" 12345")]
        public void PasswordSbagliata_ResteBloccataESegnalaErrore(string? inserita)
        {
            var stato = new SbloccoSviluppo();

            Assert.False(stato.Sblocca(inserita));

            Assert.False(stato.Sbloccato);
            Assert.True(stato.PasswordErrata);
        }

        [Fact]
        public void DigitareDiNuovo_TogliELErrore()
        {
            var stato = new SbloccoSviluppo();
            stato.Sblocca("sbagliata");

            stato.DimenticaErrore();

            Assert.False(stato.PasswordErrata);
            Assert.False(stato.Sbloccato);
        }

        [Fact]
        public void BloccaDiNuovo_ChiedeDiNuovoLaPassword()
        {
            var stato = new SbloccoSviluppo();
            stato.Sblocca("12345");

            stato.BloccaCommand.Execute(null);

            Assert.False(stato.Sbloccato);
            Assert.True(stato.Sblocca("12345"));
        }

        /// <summary>I controlli con un nome, dai campi che il compilatore XAML genera: nessuna vista viene costruita.</summary>
        private static string[] CampiDi(Type tipo, Type controllo) =>
            tipo.GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
                .Where(campo => campo.FieldType == controllo)
                .Select(campo => campo.Name)
                .Order()
                .ToArray();

        [Fact]
        public void PaginaSviluppo_HaSoloIDueSottomoduli() =>
            Assert.Equal(["TabDatabase", "TabDestinatariMail"], CampiDi(typeof(SviluppoView), typeof(RadioButton)));

        [Fact]
        public void BarraPrincipale_HaSviluppoENonISuoiSottomoduli()
        {
            string[] voci = CampiDi(typeof(MainWindow), typeof(RadioButton));

            Assert.Contains("RbSviluppo", voci);
            Assert.DoesNotContain(voci, v => v.Contains("Destinatari", StringComparison.Ordinal) || v.Contains("Database", StringComparison.Ordinal));
        }
    }
}
