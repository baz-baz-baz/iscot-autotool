using PersonalAutomationTool.Sites.ImcAvMilano.Modules.Email.Dialogs;
using Xunit;

namespace PersonalAutomationTool.Tests.Modules.Email
{
    /// <summary>
    /// Il meccanismo d'inserimento comune alle macro di "Descrizione Intervento" e di "Avaria Segnalata"
    /// (PROJECT_MEMORY.md §6.1-septuagies-bis): estratto dal vecchio gestore del clic senza cambiarne il
    /// comportamento, compresa la regola dello spazio, che guarda la fine del testo e non il carattere prima
    /// del cursore. Il testo della macro entra così com'è: le macro non hanno segnaposto da compilare.
    /// </summary>
    public sealed class InserimentoMacroTests
    {
        [Fact]
        public void CasellaVuota_SoloLaMacro_CursoreInFondo()
        {
            var (testo, cursore) = InserimentoMacro.Inserisci("", 0, "Revisione 6 mesi");

            Assert.Equal("Revisione 6 mesi", testo);
            Assert.Equal(16, cursore);
        }

        [Fact]
        public void TestoNull_ComeCasellaVuota()
        {
            var (testo, cursore) = InserimentoMacro.Inserisci(null, 0, "Eseguire scadenza VT");

            Assert.Equal("Eseguire scadenza VT", testo);
            Assert.Equal(20, cursore);
        }

        [Fact]
        public void InCodaATestoSenzaSpazio_AggiungeUnoSpazio()
        {
            var (testo, cursore) = InserimentoMacro.Inserisci("Treno fermo.", 12, "Revisione 6 mesi");

            Assert.Equal("Treno fermo. Revisione 6 mesi", testo);
            Assert.Equal(testo.Length, cursore);
        }

        [Fact]
        public void TestoCheFinisceConSpazio_NessunoSpazioInPiu()
        {
            var (testo, _) = InserimentoMacro.Inserisci("Treno fermo. ", 13, "Revisione 6 mesi");

            Assert.Equal("Treno fermo. Revisione 6 mesi", testo);
        }

        [Fact]
        public void TestoCheFinisceConACapo_NessunoSpazio()
        {
            var (testo, _) = InserimentoMacro.Inserisci("Avviso\n", 7, "Revisione 6 mesi");

            Assert.Equal("Avviso\nRevisione 6 mesi", testo);
        }

        [Fact]
        public void CursoreAllInizio_InserisceDavantiSenzaSpazio()
        {
            var (testo, cursore) = InserimentoMacro.Inserisci("dopo", 0, "Prima");

            Assert.Equal("Primadopo", testo);
            Assert.Equal(5, cursore);
        }

        [Fact]
        public void CursoreInMezzo_InserisceLiConLoSpazio_ComePrima()
        {
            var (testo, cursore) = InserimentoMacro.Inserisci("AB", 1, "x");

            Assert.Equal("A xB", testo);
            Assert.Equal(3, cursore);
        }

        [Fact]
        public void CursoreOltreLaFine_InCoda()
        {
            var (testo, cursore) = InserimentoMacro.Inserisci("ABC", 99, "x");

            Assert.Equal("ABC x", testo);
            Assert.Equal(5, cursore);
        }

        [Fact]
        public void IlTestoDellaMacroEntraAllaLettera()
        {
            const string macro = "Dai controlli Statici effettuati si rende necessaria la sostituzione XXX.";
            var (testo, _) = InserimentoMacro.Inserisci("", 0, macro);

            Assert.Equal(macro, testo);
        }
    }
}
