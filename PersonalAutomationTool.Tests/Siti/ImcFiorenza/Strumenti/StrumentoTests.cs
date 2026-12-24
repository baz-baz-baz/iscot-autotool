using System;
using PersonalAutomationTool.Sites.ImcFiorenza.Strumenti;
using Xunit;

namespace PersonalAutomationTool.Tests.Siti.ImcFiorenza.Strumenti
{
    /// <summary>Uno strumento: numero di serie e taratura.</summary>
    public sealed class StrumentoTests
    {
        private static readonly DateOnly Oggi = new(2026, 12, 23);

        [Theory]
        [InlineData("ABC 005")]
        [InlineData("abc-005")]
        [InlineData(" ABCOO5 ")]
        public void Chiave_LoStessoSerialeComunqueScritto(string seriale) => Assert.Equal(Strumento.ChiaveDi("ABC005"), Strumento.ChiaveDi(seriale));

        [Theory]
        [InlineData("22/12/2026", StatoTaratura.Scaduta, "Scaduta da ieri")]
        [InlineData("03/11/2026", StatoTaratura.Scaduta, "Scaduta da 50 giorni")]
        [InlineData("23/12/2026", StatoTaratura.InScadenza, "Scade oggi")]
        [InlineData("24/12/2026", StatoTaratura.InScadenza, "Scade domani")]
        [InlineData("22/01/2027", StatoTaratura.InScadenza, "Scade fra 30 giorni")]
        [InlineData("23/01/2027", StatoTaratura.Valida, "Valida fino al 23/01/2027")]
        [InlineData("", StatoTaratura.SenzaScadenza, "Scadenza non indicata")]
        public void Taratura_LUltimoGiornoValeAncora(string scadenza, StatoTaratura stato, string testo)
        {
            var data = Strumento.LeggiData(scadenza);

            Assert.Equal(stato, Strumento.StatoDi(data, Oggi));
            Assert.Equal(testo, Strumento.Descrivi(data, Oggi));
        }

        [Theory]
        [InlineData("08/04/2027")]
        [InlineData("8/4/27")]
        [InlineData("08.04.2027")]
        [InlineData("08-04-2027")]
        [InlineData("2027-04-08")]
        [InlineData(" 08 / 04 / 2027 ")]
        public void LeggiData_ComeSiScriveNeiDocumenti(string testo) => Assert.Equal(new DateOnly(2027, 4, 8), Strumento.LeggiData(testo));

        [Theory]
        [InlineData("31/02/2027")]
        [InlineData("domani")]
        [InlineData(null)]
        public void LeggiData_NonUnaData_Null(string? testo) => Assert.Null(Strumento.LeggiData(testo));
    }
}
