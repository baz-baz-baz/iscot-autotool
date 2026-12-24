using PersonalAutomationTool.Shell.Siti;
using Xunit;

namespace PersonalAutomationTool.Tests.Shell
{
    /// <summary>Uscendo dal programma si dice che cosa si perde, come quando si cambia cantiere.</summary>
    public sealed class DomandaUscitaTests
    {
        [Fact]
        public void Perdite_LavoriInCorsoEModificheNonSalvate()
        {
            Assert.Null(DomandaUscita.Perdite(null));

            var modulo = SitoFinto();
            Assert.Null(DomandaUscita.Perdite(modulo)); // nulla da perdere: si esce senza domande

            modulo.Modifiche = "uno strumento non salvato";
            Assert.Equal("In Sito di prova non è tutto salvato: uno strumento non salvato. Uscendo si perde.", DomandaUscita.Perdite(modulo));

            modulo.Operazione = "invio in rete";
            string perdite = DomandaUscita.Perdite(modulo)!;
            Assert.Contains("è in corso: invio in rete. Uscendo si interrompe.", perdite);
            Assert.Contains("uno strumento non salvato", perdite);
        }

        private static ModuloDiProva SitoFinto() => new(new SiteDescriptor(SiteId.Da("sito_prova"), "Sito di prova", "Ruolo", [], []), new Diario());
    }
}
