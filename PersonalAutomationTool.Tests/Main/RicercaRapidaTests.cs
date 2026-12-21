using System.Collections.Generic;
using System.Linq;
using Xunit;
using PersonalAutomationTool.Shell.Finestra;
using PersonalAutomationTool.Shell.Siti;

namespace PersonalAutomationTool.Tests.Main
{
    public sealed class RicercaRapidaTests
    {
        private static readonly List<string> Eseguite = [];

        private static VoceRicerca Voce(string gruppo, string etichetta, string dettaglio = "") =>
            new(gruppo, etichetta, "\uE721", () => Eseguite.Add(etichetta), dettaglio);

        private static List<VoceRicerca> Voci() =>
        [
            Voce("VAI A", "Panoramica"),
            Voce("VAI A", "Verifiche"),
            Voce("AZIONI", "Annulla ultima rinomina"),
            Voce("INTERVENTI", "ETR700 21", "SR1250031 · loco 21"),
            Voce("INTERVENTI", "E404P 34", "SR1249870 · loco 634"),
            Voce("AZIONI RAPIDE", "Chiusura Ticket · ETR700 21"),
        ];

        [Fact]
        public void TestoVuoto_TutteNellOrdineDiPartenza()
        {
            var risultati = RicercaRapida.Filtra(Voci(), "  ");

            Assert.Equal(Voci().Select(v => v.Etichetta), risultati.Select(v => v.Etichetta));
        }

        [Fact]
        public void CercaAncheNelDettaglio_SenzaBadareAlleMaiuscole()
        {
            var risultati = RicercaRapida.Filtra(Voci(), "sr1249870");

            Assert.Equal(["E404P 34"], risultati.Select(v => v.Etichetta));
        }

        [Fact]
        public void TutteLeParole_InQualunqueOrdine()
        {
            Assert.Equal(["ETR700 21"], RicercaRapida.Filtra(Voci(), "21 etr700 loco").Select(v => v.Etichetta));
            Assert.Equal(["ETR700 21", "Chiusura Ticket · ETR700 21"], RicercaRapida.Filtra(Voci(), "700").Select(v => v.Etichetta));
            Assert.Empty(RicercaRapida.Filtra(Voci(), "700 634"));
        }

        [Fact]
        public void IlNomeDelGruppo_EntraNellaRicerca()
        {
            Assert.Equal(["Annulla ultima rinomina", "Chiusura Ticket · ETR700 21"],
                RicercaRapida.Filtra(Voci(), "azioni").Select(v => v.Etichetta));
        }

        [Fact]
        public void SiFermaAlMassimo()
        {
            var molte = Enumerable.Range(0, 50).Select(i => Voce("INTERVENTI", $"ETR700 {i}")).ToList();

            Assert.Equal(RicercaRapida.MassimoRisultati, RicercaRapida.Filtra(molte, "").Count);
        }

        [Fact]
        public void Apri_RileggeLeVoci_EdEvidenziaLaPrima()
        {
            int letture = 0;
            var ricerca = new RicercaRapida(() => { letture++; return Voci(); });

            ricerca.Apri();
            ricerca.Testo = "verifiche";
            ricerca.Chiudi();
            ricerca.Apri();

            Assert.Equal(2, letture);
            Assert.True(ricerca.Aperta);
            Assert.Equal(string.Empty, ricerca.Testo);
            Assert.Equal(0, ricerca.Indice);
            Assert.Equal(Voci().Count, ricerca.Risultati.Count);
        }

        [Fact]
        public void LeFrecce_ScorronoEGiranoInTondo()
        {
            var ricerca = new RicercaRapida(Voci);
            ricerca.Apri();
            ricerca.Testo = "etr700";

            Assert.Equal(0, ricerca.Indice);
            ricerca.Sposta(1);
            Assert.Equal(1, ricerca.Indice);
            ricerca.Sposta(1);
            Assert.Equal(0, ricerca.Indice);
            ricerca.Sposta(-1);
            Assert.Equal(1, ricerca.Indice);
        }

        [Fact]
        public void Invio_ChiudeEEseguelaRigaEvidenziata()
        {
            Eseguite.Clear();
            var ricerca = new RicercaRapida(Voci);
            ricerca.Apri();
            ricerca.Testo = "e404p";

            ricerca.EseguiSelezionata();

            Assert.False(ricerca.Aperta);
            Assert.Equal(["E404P 34"], Eseguite);
        }

        [Fact]
        public void NessunRisultato_LoDiceConIlTestoCercato()
        {
            Eseguite.Clear();
            var ricerca = new RicercaRapida(Voci);
            ricerca.Apri();
            ricerca.Testo = " zzz ";

            Assert.True(ricerca.NessunRisultato);
            Assert.Equal(-1, ricerca.Indice);
            Assert.Equal("Nessun risultato per «zzz».", ricerca.TestoNessunRisultato);

            ricerca.EseguiSelezionata();
            ricerca.Sposta(1);
            Assert.Empty(Eseguite);
            Assert.True(ricerca.Aperta);
        }

        [Fact]
        public void LaVista_RaggruppaPerGruppoNellOrdineDiArrivo()
        {
            var ricerca = new RicercaRapida(Voci);
            ricerca.Apri();

            var gruppi = ricerca.Vista.Groups!.Cast<System.Windows.Data.CollectionViewGroup>().Select(g => (string)g.Name).ToList();

            Assert.Equal(["VAI A", "AZIONI", "INTERVENTI", "AZIONI RAPIDE"], gruppi);
        }
    }
}
