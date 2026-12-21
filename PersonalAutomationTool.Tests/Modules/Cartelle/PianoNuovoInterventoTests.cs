using System.Linq;
using PersonalAutomationTool.Sites.ImcAvMilano.Modules.Cartelle;
using Xunit;
using PersonalAutomationTool.Sites.ImcAvMilano.Modules.Verifiche;

namespace PersonalAutomationTool.Tests.Modules.Cartelle
{
    /// <summary>
    /// Tier 1: nomi e cartelle madri di NUOVO INTERVENTO (§6.1-septuagies-quater di PROJECT_MEMORY.md), gli stessi
    /// per l'anteprima e per "Crea cartelle". I nomi attesi sono quelli che la vista scriveva prima del redesign.
    /// </summary>
    public sealed class PianoNuovoInterventoTests
    {
        private static DatiNuovoIntervento Dati(
            string tipo = "ETR700", string ticket1 = "1250031", string loco1 = "117",
            string ticket2 = "", string loco2 = "", string software = "04.02HR", string utente = "Verdi",
            string scadenza = "", bool log = true, bool dump = true) =>
            new(tipo, ticket1, loco1, ticket2, loco2, software, utente, scadenza, log, dump, "141226");

        [Fact]
        public void UnTicket_LogEDumpNellaCartellaDelTreno()
        {
            var cartelle = PianoNuovoIntervento.Cartelle(Dati(), treno1: "21", treno2: null);

            var madre = Assert.Single(cartelle);
            Assert.Equal("ETR700 21", madre.Nome);
            Assert.Equal(
                ["SR1250031 LOG ETR700 117 04.02HR 141226 Verdi", "SR1250031 DUMP ETR700 117 04.02HR 141226 Verdi"],
                madre.Sottocartelle);
            Assert.Null(madre.FileScadenza);
        }

        [Fact]
        public void TrenoNonNelDatabase_CartellaMadreColNumeroLoco()
        {
            var madre = Assert.Single(PianoNuovoIntervento.Cartelle(Dati(), treno1: null, treno2: null));

            Assert.Equal("ETR700 117", madre.Nome);
        }

        [Fact]
        public void SoloLog_NessunDump()
        {
            var madre = Assert.Single(PianoNuovoIntervento.Cartelle(Dati(dump: false), "21", null));

            Assert.Equal(["SR1250031 LOG ETR700 117 04.02HR 141226 Verdi"], madre.Sottocartelle);
        }

        [Fact]
        public void CampoVuoto_DueSpaziComePrima()
        {
            var madre = Assert.Single(PianoNuovoIntervento.Cartelle(Dati(software: "", utente: ""), "21", null));

            // Il nome intero perde solo gli spazi esterni: era il comportamento della vista prima del redesign.
            Assert.Equal("SR1250031 LOG ETR700 117  141226", madre.Sottocartelle[0]);
        }

        [Fact]
        public void SecondoTicket_StessoTreno_UnaCartellaMadre()
        {
            var cartelle = PianoNuovoIntervento.Cartelle(Dati(ticket2: "1250099", loco2: "118"), treno1: "21", treno2: "21");

            var madre = Assert.Single(cartelle);
            Assert.Equal(4, madre.Sottocartelle.Count);
            Assert.Equal("SR1250099 DUMP ETR700 118 04.02HR 141226 Verdi", madre.Sottocartelle[3]);
        }

        [Fact]
        public void SecondoTicket_AltroTreno_DueCartelleMadri()
        {
            var cartelle = PianoNuovoIntervento.Cartelle(Dati(ticket2: "1250099", loco2: "230"), treno1: "21", treno2: "40");

            Assert.Equal(["ETR700 21", "ETR700 40"], cartelle.Select(c => c.Nome));
        }

        [Fact]
        public void SecondoTicketSenzaLoco2_UsaLaLoco1()
        {
            var dati = Dati(ticket2: "1250099");
            var madre = Assert.Single(PianoNuovoIntervento.Cartelle(dati, "21", "21"));

            Assert.Equal("117", PianoNuovoIntervento.Loco2Effettiva(dati));
            Assert.Contains("SR1250099 LOG ETR700 117 04.02HR 141226 Verdi", madre.Sottocartelle);
        }

        [Fact]
        public void ScadenzaFrancia_FileTxtInOgniCartellaMadre()
        {
            var cartelle = PianoNuovoIntervento.Cartelle(Dati(ticket2: "1250099", loco2: "230", scadenza: "KVB 30-06-27"), "21", "40");

            Assert.All(cartelle, c => Assert.Equal("KVB 30-06-27.txt", c.FileScadenza));
        }

        [Fact]
        public void Controlli_TuttoInOrdine()
        {
            var controlli = PianoNuovoIntervento.Controlli(Dati(), "21", softwareNonTrovato: false, sottocartelle: 2);

            Assert.All(controlli, c => Assert.Equal(EsitoControllo.Ok, c.Esito));
            Assert.Equal("Loco trovata nel database flotte: ETR700 21", controlli[1].Testo);
            Assert.Equal("Verranno create 2 cartelle", controlli[^1].Testo);
        }

        [Fact]
        public void Controlli_MancaIlTicket_Avviso()
        {
            var controlli = PianoNuovoIntervento.Controlli(Dati(ticket1: ""), "21", false, 2);

            Assert.Equal(EsitoControllo.Attenzione, controlli[0].Esito);
        }

        [Fact]
        public void Controlli_LocoNonNelDatabase_SoloInformazione()
        {
            var controlli = PianoNuovoIntervento.Controlli(Dati(), treno1: null, false, 2);

            Assert.Equal(EsitoControllo.Info, controlli[1].Esito);
        }

        [Theory]
        [InlineData("", true)]
        [InlineData("Non trovato", true)]
        public void Controlli_SoftwareMancante_Avviso(string software, bool nonTrovato)
        {
            var controlli = PianoNuovoIntervento.Controlli(Dati(software: software), "21", nonTrovato, 2);

            Assert.Equal(EsitoControllo.Attenzione, controlli[2].Esito);
        }

        [Fact]
        public void Segnaposto_SoloSeVuoto()
        {
            Assert.Equal("‹loco›", PianoNuovoIntervento.ConSegnaposto("  ", "loco"));
            Assert.Equal("117", PianoNuovoIntervento.ConSegnaposto("117", "loco"));
        }
    }
}
