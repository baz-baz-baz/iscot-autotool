using System;
using System.Linq;
using PersonalAutomationTool.Sites.ImcFiorenza.Documenti;
using PersonalAutomationTool.Sites.ImcFiorenza.Interventi;
using PersonalAutomationTool.Tests.Siti.ImcFiorenza.Interventi;
using Xunit;

namespace PersonalAutomationTool.Tests.Siti.ImcFiorenza.Documenti
{
    /// <summary>La casella «data dell'avaria» del foglio di lavoro, divisa in due campi e ricomposta.</summary>
    public sealed class MomentoAvariaTests
    {
        [Theory]
        [InlineData("18/12/2026 - 08:27", "18/12/2026", "08:27", "18/12/2026 - 08:27")]
        [InlineData(" 18/12/2026 8.27 ", "18/12/2026", "08:27", "18/12/2026 - 08:27")] // scritta a mano quando il campo era uno
        [InlineData("18/12/26 ore 8:27", "18/12/2026", "08:27", "18/12/2026 - 08:27")]
        [InlineData("18/12/2026", "18/12/2026", "", "18/12/2026")]
        [InlineData("8:27", "", "08:27", "08:27")]
        [InlineData("", "", "", "")]
        public void SiDivideESiRicompone(string scritto, string giorno, string ora, string testo)
        {
            var letto = MomentoAvaria.Leggi(scritto);
            Assert.Equal((giorno, ora, "", testo), (letto.Giorno?.ToString("dd'/'MM'/'yyyy") ?? "", letto.Ora, letto.Libero, letto.Testo));
            Assert.Equal(letto, MomentoAvaria.Leggi(letto.Testo));
        }

        /// <summary>Ciò che non si capisce non si perde e non si interpreta: resta com'è finché il tecnico non sceglie una data.</summary>
        [Theory]
        [InlineData("ieri sera")]
        [InlineData("18.12")]
        [InlineData("32/12/2026 - 08:27")]
        [InlineData("18/12/2026 - 25:00")]
        public void TestoLibero_RestaComE(string scritto)
        {
            var letto = MomentoAvaria.Leggi(scritto);
            Assert.Equal((null, "", scritto, scritto), (letto.Giorno, letto.Ora, letto.Libero, letto.Testo));
        }

        /// <summary>Per una correttiva la data serve: con la sola ora si segnala ancora.</summary>
        [Theory]
        [InlineData("", true)]
        [InlineData("08:27", true)]
        [InlineData("18/12/2026", false)]
        [InlineData("ieri sera", false)]
        public void SenzaData_SiSegnala(string scritto, bool manca)
        {
            var i = InterventoDiProva.Crea("1") with { DataAvaria = scritto };
            Assert.Equal(manca, CatenaIntervento.Vuoti(i).Contains("la data dell'avaria"));
            Assert.DoesNotContain("la data dell'avaria", CatenaIntervento.Vuoti(i with { TipoIntervento = TipiIntervento.Programmata }));
        }
    }
}
