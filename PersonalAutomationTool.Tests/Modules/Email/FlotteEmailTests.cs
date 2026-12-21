using System.Linq;
using PersonalAutomationTool.Sites.ImcAvMilano.Modules.Email;
using Xunit;

namespace PersonalAutomationTool.Tests.Modules.Email
{
    /// <summary>
    /// Il catalogo delle flotte del modulo EMAIL (Sprint 58, PROJECT_MEMORY.md §6.1-septuagies-bis): chi apre
    /// direttamente la Chiusura Ticket, quali azioni restano all'ETR1000 I-F, e chiavi e prefissi di cartella
    /// identici a quelli che passavano le vecchie sotto-viste.
    /// </summary>
    public sealed class FlotteEmailTests
    {
        [Fact]
        public void Tutte_LeOttoFlotteDellaGriglia_NellOrdineDeiPulsanti()
        {
            Assert.Equal(
                ["E404P", "ETR700", "ETR1000", "ETR1000 IF", "ETR1001FH", "ETR421", "ETR521", "ETR522"],
                FlotteEmail.Tutte.Select(f => f.Etichetta));
        }

        [Fact]
        public void TutteTranneEtr1000If_ApronoDirettamenteLaChiusuraTicket_SenzaPulsantiDAzione()
        {
            foreach (var flotta in FlotteEmail.Tutte.Where(f => f != FlotteEmail.Etr1000If))
            {
                Assert.True(flotta.ApreDirettamenteChiusuraTicket, flotta.Etichetta);
                Assert.Empty(flotta.Azioni);
            }
        }

        [Fact]
        public void Etr1000If_ConservaSoloChiusuraTicketEScadenzeFrancesi()
        {
            Assert.False(FlotteEmail.Etr1000If.ApreDirettamenteChiusuraTicket);
            Assert.Equal(["Chiusura Ticket", "Scadenze Francesi"], FlotteEmail.Etr1000If.Azioni);
        }

        [Fact]
        public void NessunaFlotta_HaPiuPulsantiDiScadenza()
        {
            var azioni = FlotteEmail.Tutte.SelectMany(f => f.Azioni).ToList();
            Assert.DoesNotContain(azioni, a => a.StartsWith("Scadenza ", System.StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain("R2", azioni);
            Assert.DoesNotContain("3R1", azioni);
            Assert.DoesNotContain("Log Dump", azioni);
        }

        [Theory]
        [InlineData("ETR1000 IF", "ETR1000IF")]
        [InlineData("E404P", "E404P")]
        [InlineData("ETR700", "ETR700")]
        [InlineData("ETR1000", "ETR1000")]
        [InlineData("ETR1001FH", "ETR1001FH")]
        [InlineData("ETR421", "ETR421")]
        [InlineData("ETR521", "ETR521")]
        [InlineData("ETR522", "ETR522")]
        public void TrainType_EraQuelloDelleVecchieSottoViste(string etichetta, string trainType)
        {
            var flotta = FlotteEmail.Tutte.Single(f => f.Etichetta == etichetta);
            Assert.Equal(trainType, flotta.TrainType);
        }

        [Fact]
        public void PrefissiDiCartella_IdenticiAQuelliDiTrainViewHelperLoadCartelle()
        {
            Assert.Equal(["E404P"], FlotteEmail.E404P.PrefissiCartella);
            Assert.Equal(["ETR700"], FlotteEmail.Etr700.PrefissiCartella);
            Assert.Equal(["ETR1000 "], FlotteEmail.Etr1000.PrefissiCartella);
            Assert.Equal(["ETR1000 I-F", "ETR1000 FH"], FlotteEmail.Etr1000.PrefissiEsclusi);
            Assert.Equal(["ETR1000IF", "ETR1000 I-F"], FlotteEmail.Etr1000If.PrefissiCartella);
            Assert.Equal(["ETR1001FH", "ETR1000 FH"], FlotteEmail.Etr1001Fh.PrefissiCartella);
            Assert.Equal(["ETR421"], FlotteEmail.Etr421.PrefissiCartella);
            Assert.Equal(["ETR521"], FlotteEmail.Etr521.PrefissiCartella);
            Assert.Equal(["ETR522"], FlotteEmail.Etr522.PrefissiCartella);
        }

        [Fact]
        public void PrefissoNd_SoloDoveLeVecchieSottoVisteAvevanoLInterruttore()
        {
            Assert.Equal(
                ["ETR700", "ETR1000", "ETR1000 IF", "ETR1001FH"],
                FlotteEmail.Tutte.Where(f => f.HaPrefissoNd).Select(f => f.Etichetta));
        }

        [Theory]
        [InlineData("E404P", "E404P")]
        [InlineData("etr700", "ETR700")]
        [InlineData("ETR1000IF", "ETR1000 IF")]
        [InlineData("ETR1001FH", "ETR1001FH")]
        [InlineData("ETR1000FH", "ETR1001FH")] // vecchia chiave, prima del rename (§6.1-vicies-ter)
        public void DaTrainType_TrovaLaFlotta(string trainType, string etichetta)
        {
            Assert.Equal(etichetta, FlotteEmail.DaTrainType(trainType)?.Etichetta);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("ETR1000 I-F")]
        [InlineData("SCONOSCIUTA")]
        public void DaTrainType_SenzaCorrispondenza_Null(string? trainType)
        {
            Assert.Null(FlotteEmail.DaTrainType(trainType));
        }
    }
}
