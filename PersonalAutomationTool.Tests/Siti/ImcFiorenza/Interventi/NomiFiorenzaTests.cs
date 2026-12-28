using System;
using System.Collections.Generic;
using System.Linq;
using PersonalAutomationTool.Sites.ImcFiorenza.Interventi;
using Xunit;

namespace PersonalAutomationTool.Tests.Siti.ImcFiorenza.Interventi
{
    /// <summary>I nomi di mail e documenti nella forma che il cantiere usa sempre, e ciò che si legge dal nome di un ordine di lavoro.</summary>
    public sealed class NomiFiorenzaTests
    {
        [Fact]
        public void Oggetto_EFile_PerCabinaEImpianto()
        {
            var i = InterventoDiProva.Crea("2") with { Impianto = Impianti.Camnago };
            var l = i.Lavori[0] with { Sostituzioni = [Sostituzione.Vuota, Sostituzione.Vuota] };

            Assert.Equal("DDC & Report ETR522 - Cab2 017 IMC Camnago 211226 Verdi M", NomiFiorenza.Oggetto(i, l));
            Assert.Equal("Report ETR522-017 Cab2 IMC Camnago 211226 Verdi M.pdf", NomiFiorenza.Report(i, l));
            Assert.Equal("DDC ETR522-017 Cab2 IMC Camnago 211226 Verdi M.pdf", NomiFiorenza.Ddc(i, l));
            Assert.Equal("NC ETR522 Cab2 SR1250031  IMC Camnago 211226 Verdi M.pdf", NomiFiorenza.Nc(i, l, 0)); // due spazi, e senza treno: come quelle spedite
            Assert.Equal("NC ETR522 Cab2 SR1250031 n.2  IMC Camnago 211226 Verdi M.pdf", NomiFiorenza.Nc(i, l, 1));
            Assert.Equal("ETR522-017 Cab2", i.Titolo);
        }

        [Theory]
        [InlineData("ETR521-S1", "ETR522-017", "ETR522 (521-S1) - 017 - Cab1 & Cab2")]
        [InlineData("ETR521", "ETR521-017", "ETR521 (ALA-RV) - 017 - Cab1 & Cab2")]
        [InlineData("ETR421", "ETR421-017", "ETR421 - 017 - Cab1 & Cab2")]
        public void Treno_ComeLoChiamanoIDocumenti(string tipo, string treno, string rotabile)
        {
            Assert.Equal(treno, NomiFiorenza.Treno(tipo, "17"));
            Assert.Equal(rotabile, NomiFiorenza.Rotabile(tipo, "17", ["1", "2"]));
        }

        [Theory]
        [InlineData("IMC Novate", "IMC Novate")]
        [InlineData(" imc camnago ", "IMC Camnago")]
        [InlineData("altro", "IMC Fiorenza")]
        [InlineData(null, "IMC Fiorenza")]
        public void Impianto_SoloITre(string? scritto, string atteso)
        {
            Assert.Equal(["IMC Fiorenza", "IMC Camnago", "IMC Novate"], Impianti.Tutti);
            Assert.Equal(atteso, Impianti.Valido(scritto));
        }

        /// <summary>La forma delle mail, e si rilegge uguale.</summary>
        [Theory]
        [InlineData("ETR521-S1", "17", "1", "OdL N°=100001234567 ETR 522 (521-S1)-017 CAB1.pdf")]
        [InlineData("ETR521-S1", "17", "2", "OdL N°=100001234567 ETR 522 (521-S1)-817 CAB2.pdf")]
        [InlineData("ETR521", "7", "2", "OdL N°=100001234567 ETR 521 (ALA RV)-807 CAB2.pdf")]
        [InlineData("ETR421", "18", "1", "OdL N°=100001234567 ETR 421-018 CAB1.pdf")]
        [InlineData("ETR421", "18", "21", "OdL N°=100001234567 ETR 421-018 Cab1 & Cab2.pdf")]
        public void Ordine_ComeNelleMail(string tipo, string treno, string cabine, string atteso)
        {
            Assert.Equal(atteso, NomiFiorenza.Ordine(tipo, treno, cabine.Select(c => c.ToString()), "100001234567", "1250031"));

            var letto = OrdineDiLavoro.Leggi(atteso)!;
            Assert.Equal((tipo, treno, string.Concat(cabine.Order()), "100001234567", true), (letto.Tipo, letto.Treno, string.Concat(letto.Cabine), letto.Avviso, letto.CabinaScritta));
        }

        [Fact]
        public void Ordine_SenzaAvviso_NomeProvvisorio()
        {
            string nome = NomiFiorenza.Ordine("ETR521-S1", "17", ["2"], "", "1250031");
            Assert.Equal("OdL SR1250031 ETR 522 (521-S1)-817 CAB2.pdf", nome);
            var letto = OrdineDiLavoro.Leggi(nome)!;
            Assert.Equal(("", "17", "2", "ETR521-S1"), (letto.Avviso, letto.Treno, string.Concat(letto.Cabine), letto.Tipo));
            Assert.Equal("OdL ETR 522 (521-S1)-817 CAB2.pdf", NomiFiorenza.Ordine("ETR521-S1", "17", ["2"], "", ""));
        }

        /// <summary>Che cosa può essere la scansione di un OdL, che cosa lo è di sicuro, e che cosa no.</summary>
        [Theory]
        [InlineData("Scan_0012.pdf", true, false)]
        [InlineData("20261224101500.pdf", true, false)] // una data non è un avviso
        [InlineData("Adobe Scan 24 dic 2026.pdf", true, false)]
        [InlineData("OdL cab1 firmato.pdf", true, true)]
        [InlineData("100001234567.pdf", true, true)]
        [InlineData("Ordine di lavoro 100001234567 (1).pdf", true, true)]
        [InlineData("OdL e collaudo.pdf", true, false)]
        [InlineData("Scan_0012.jpg", false, false)]
        [InlineData("Test Report.pdf", false, false)]
        [InlineData("Diametri ruota.pdf", false, false)]
        [InlineData("DDC ETR522-017 Cab2 IMC Fiorenza 211226 Verdi M (1).pdf", false, false)]
        public void OrdineDiLavoro_Scansioni(string nome, bool puoEssere, bool certo) =>
            Assert.Equal((puoEssere, puoEssere && certo), (OrdineDiLavoro.PuoEssere(nome), OrdineDiLavoro.PuoEssere(nome) && OrdineDiLavoro.SoloOrdine(nome)));

        /// <summary>Il nome segue l'avviso dell'intervento, ma solo se è intero; un file di due cabine non rimbalza fra due numeri diversi.</summary>
        [Theory]
        [InlineData("scan.pdf", "100001234567", "OdL N°=100001234567 ETR 522 (521-S1)-017 CAB1.pdf")]
        [InlineData("scan.pdf", "", "OdL SR1250031 ETR 522 (521-S1)-017 CAB1.pdf")]
        [InlineData("OdL N°=100001234567 ETR 522 (521-S1)-017 CAB1.pdf", "100007654321", "OdL N°=100007654321 ETR 522 (521-S1)-017 CAB1.pdf")]
        [InlineData("OdL N°=100001234567 ETR 522 (521-S1)-017 CAB1.pdf", "10000765432", "OdL N°=100001234567 ETR 522 (521-S1)-017 CAB1.pdf")] // lo si sta ancora scrivendo
        [InlineData("OdL N°=100001234567 ETR 522 (521-S1)-017 CAB1.pdf", "100007654321 - 100001234567", "OdL N°=100001234567 ETR 522 (521-S1)-017 CAB1.pdf")]
        [InlineData("scan.pdf", "100007654321 - 100001234567", "OdL N°=100007654321 - 100001234567 ETR 522 (521-S1)-017 CAB1.pdf")]
        [InlineData("odl N°= 100001234567 ETR522-017 cab1.pdf", "100001234567", "OdL N°=100001234567 ETR 522 (521-S1)-017 CAB1.pdf")]
        [InlineData("OdL N°=100001234567 ETR 522 (521-S1)-017 Cab1 & cab2.pdf", "100001234567", "OdL N°=100001234567 ETR 522 (521-S1)-017 Cab1 & Cab2.pdf")]
        public void NomeInCartella_SegueLAvviso(string attuale, string avviso, string atteso)
        {
            var i = InterventoDiProva.Crea("1");
            i = i with { Lavori = [i.Lavori[0] with { Avviso = avviso, OrdineDiLavoro = attuale }] };
            Assert.Equal(atteso, OrdiniInCartella.NomeGiusto(i, i.Lavori[0]));

            var due = InterventoDiProva.Crea("1", "2");
            due = due with { Lavori = [due.Lavori[0] with { Avviso = "100007654321", OrdineDiLavoro = "OdL N°=100001234567 ETR 522 (521-S1)-017 Cab1 & Cab2.pdf" }, due.Lavori[1] with { OrdineDiLavoro = "OdL N°=100001234567 ETR 522 (521-S1)-017 Cab1 & Cab2.pdf" }] };
            Assert.All(due.Lavori, l => Assert.Equal(l.OrdineDiLavoro, OrdiniInCartella.NomeGiusto(due, l)));
        }

        [Theory]
        [InlineData("OdL N°=100001234567 ETR 522 (521-S1)-812 CAB2.pdf", "100001234567", "ETR521-S1", "12", "2")]
        [InlineData("OdL N°=100001234567 ETR 421-018 CAB1.pdf", "100001234567", "ETR421", "18", "1")]
        [InlineData("odl n=100001234567 ETR521 (521-S1)-007 cab1 & cab2.PDF", "100001234567", "ETR521-S1", "7", "12")]
        [InlineData("OdL N°=100001234567 ETR 521-864.pdf", "100001234567", "ETR521", "64", "2")] // senza cabina: l'8 davanti è la 2
        [InlineData("OdL N°=100001234567 ETR 521-024.pdf", "100001234567", "ETR521", "24", "1")]
        [InlineData("n1 OdL N°= 100001234567ETR 421-018 CAB1.pdf", "100001234567", "ETR421", "18", "1")]
        [InlineData("OdL N °ETR 522 (521-S1)-018 CAB1.pdf", "", "ETR521-S1", "18", "1")]
        [InlineData("OdL N°=100001234567 - OdL N 100007654321 ETR 522 (521-S1)-018 CAB1.pdf", "100001234567 - 100007654321", "ETR521-S1", "18", "1")]
        public void OrdineDiLavoro_DalNome(string nome, string avviso, string tipo, string treno, string cabine)
        {
            var ordine = OrdineDiLavoro.Leggi(@"D:\scaricati\" + nome);

            Assert.NotNull(ordine);
            Assert.Equal((avviso, tipo, treno, cabine), (ordine!.Avviso, ordine.Tipo, ordine.Treno, string.Concat(ordine.Cabine)));
        }

        [Theory]
        [InlineData("Report ETR522-017 Cab2 IMC Fiorenza 211226 Verdi M.pdf")]
        [InlineData("OdL senza numeri.pdf")]
        [InlineData("OdL N°=100001234567.pdf")]
        [InlineData("OdL N°=100001234567 ETR 421-000 CAB1.pdf")]
        public void OrdineDiLavoro_AltriNomi_Null(string nome) => Assert.Null(OrdineDiLavoro.Leggi(nome));

        /// <summary>Un nome troppo largo per la casella del foglio perde le ultime parole, mai la N o la R in fondo.</summary>
        [Theory]
        [InlineData("PIASTRA PNEUMATICA N", "Piastra Pneumatica N")]
        [InlineData("QUADRO  DISTRIB. 24V", "Quadro DISTRIB. 24V")]
        [InlineData("MODULO RADIO-N ASSEMBLY BOARD", "Modulo RADIO-N")]
        [InlineData("PIASTRA PNEUMATICA SECONDARIA N", "Piastra Pneumatica N")]
        [InlineData("PIASTRA PNEUMATICA SECONDARIA R", "Piastra Pneumatica R")]
        [InlineData("RACK (Unità Logica Principale)", "RACK")]
        [InlineData("CONVERTITORE110/24VDOPPIOISOLATO", "CONVERTITORE110/24VDOPPIOISOLATO")] // una parola sola: non si taglia a metà
        public void ApparatoNelFoglio_StaNellaCasella(string nome, string atteso) => Assert.Equal(atteso, NomiFiorenza.ApparatoNelFoglio(nome));

        /// <summary>Due cabine dello stesso treno hanno un documento solo, con due nomi; due treni ne hanno uno per uno.</summary>
        [Fact]
        public void PerTreno_RaggruppaLeCabine()
        {
            var i = InterventoDiProva.Crea("2", "1");
            var gruppo = Assert.Single(i.PerTreno());
            Assert.Equal(["1", "2"], [gruppo[0].Cabina, gruppo[1].Cabina]);
            Assert.Equal("ETR522-017 Cab1 e Cab2", i.Titolo);

            var due = i with { Lavori = [i.Lavori[0], i.Lavori[1] with { Treno = "18" }] };
            Assert.Equal(2, new List<IReadOnlyList<LavoroCabina>>(due.PerTreno()).Count);
            Assert.Equal("ETR522-017 Cab2 · ETR522-018 Cab1", due.Titolo);
        }
    }
}
