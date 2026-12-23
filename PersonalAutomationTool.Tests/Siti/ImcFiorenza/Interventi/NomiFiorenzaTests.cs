using System;
using System.Collections.Generic;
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
            Assert.Equal("NC ETR522-017 Cab2 SR1250031 IMC Camnago 211226 Verdi M.pdf", NomiFiorenza.Nc(i, l, 0));
            Assert.Equal("NC ETR522-017 Cab2 SR1250031 n.2 IMC Camnago 211226 Verdi M.pdf", NomiFiorenza.Nc(i, l, 1));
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

        [Theory]
        [InlineData("OdL N°=100001234567 ETR 522 (521-S1)-812 CAB2.pdf", "100001234567", "ETR521-S1", "12", "2")]
        [InlineData("OdL N°=100001234567 ETR 421-018 CAB1.pdf", "100001234567", "ETR421", "18", "1")]
        [InlineData("odl n=100001234567 ETR521 (521-S1)-007 cab1 & cab2.PDF", "100001234567", "ETR521-S1", "7", "12")]
        [InlineData("OdL N°=100001234567 ETR 521-864.pdf", "100001234567", "ETR521", "64", "2")] // senza cabina: l'8 davanti è la 2
        [InlineData("OdL N°=100001234567 ETR 521-024.pdf", "100001234567", "ETR521", "24", "1")]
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
