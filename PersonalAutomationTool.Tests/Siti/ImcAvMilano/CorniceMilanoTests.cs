using System;
using PersonalAutomationTool.Shell.Siti;
using PersonalAutomationTool.Sites.ImcAvMilano;
using Xunit;

namespace PersonalAutomationTool.Tests.Siti.ImcAvMilano
{
    /// <summary>
    /// La barra di stato di IMC AV Milano: il testo del tabulato REALTIME dipende solo da data e ora (funzione pura).
    /// </summary>
    public sealed class CorniceMilanoTests
    {
        private static readonly DateTime Adesso = new(2026, 12, 13, 9, 30, 0);

        [Fact]
        public void Tabulato_Assente_PuntoSpento()
        {
            var (testo, livello) = CorniceMilano.DescriviTabulato(null, Adesso);

            Assert.Equal("Tabulato REALTIME assente", testo);
            Assert.Equal(LivelloStato.Spento, livello);
        }

        [Fact]
        public void Tabulato_DiOggi_OraEPuntoVerde()
        {
            var (testo, livello) = CorniceMilano.DescriviTabulato(new DateTime(2026, 12, 13, 7, 5, 0), Adesso);

            Assert.Equal("Tabulato REALTIME · oggi 07:05", testo);
            Assert.Equal(LivelloStato.Ok, livello);
        }

        [Fact]
        public void Tabulato_DiIeri_DataEPuntoGiallo()
        {
            var (testo, livello) = CorniceMilano.DescriviTabulato(new DateTime(2026, 12, 12, 18, 0, 0), Adesso);

            Assert.Equal("Tabulato REALTIME · del 12/12", testo);
            Assert.Equal(LivelloStato.Attenzione, livello);
        }

        [Fact]
        public void Tabulato_DopoMezzanotte_NonEPiuDiOggi()
        {
            var (_, livello) = CorniceMilano.DescriviTabulato(new DateTime(2026, 12, 12, 23, 59, 0), new DateTime(2026, 12, 13, 0, 1, 0));

            Assert.Equal(LivelloStato.Attenzione, livello);
        }
    }
}
