using System.Linq;
using PersonalAutomationTool.Sites.ImcFiorenza.Interventi;
using PersonalAutomationTool.Sites.ImcFiorenza.ReportInterventi;
using PersonalAutomationTool.Sites.ImcFiorenza.Strumenti;
using PersonalAutomationTool.Tests.Siti.ImcFiorenza.Interventi;
using Xunit;

namespace PersonalAutomationTool.Tests.Siti.ImcFiorenza.ReportInterventi
{
    /// <summary>Dall'intervento ai campi del report: che cosa il programma sa già.</summary>
    public sealed class RigaReportTests
    {
        private static readonly Sostituzione Piastra = new("PIASTRA PNEUMATICA N", "2/563062", "111", "222", "04");

        [Fact]
        public void UnaRigaPerCabina_ConIDatiDellIntervento()
        {
            var i = InterventoDiProva.Crea("1", "2") with { Scaricati = true };
            var righe = RigaReport.Di(i);

            Assert.Equal(["1250031", "1250032"], righe.Select(r => r.Ticket));
            var r = righe[1];
            Assert.Equal(("21/12/2026", "21/12/2026", "Milano Fiorenza", "1250032", "100001234567", "Hitachi"), (r["B"], r["G"], r["C"], r["D"], r["E"], r["F"]));
            Assert.Equal(("22:30", "1:15", "ETR521-S1", "Treno 17 Cab 2"), (r["H"], r["I"], r["J"], r["K"])); // nel report la flotta non diventa ETR522
            Assert.Equal(("CORRETTIVA SENZA SOSTITUZIONE", "Avviso N°=100001234567 Eseguire ADR", "Altro", "Si", ""), (r["L"], r["M"], r["N"], r["O"], r["P"]));
            Assert.Equal(("Eseguita ADR SCMT con esito positivo.", "Iscot - Verdi M", "ELO_ERTMS_BL3_02.02.B06 CR2", ""), (r["Q"], r["X"], r["AA"], r["R"]));
            Assert.Equal("No", RigaReport.Di(i with { Scaricati = false })[0]["O"]);
            Assert.Equal("Eseguire ADR", RigaReport.Di(i with { Lavori = [i.Lavori[0] with { Avviso = "" }] })[0]["M"]);
        }

        /// <summary>Gli strumenti usati vanno nel foglio di lavoro che si allega alla mail, mai nel Report Interventi.</summary>
        [Fact]
        public void GliStrumenti_NonCompaiono()
        {
            var i = InterventoDiProva.Crea("1");
            var con = i with { Strumenti = [new Strumento(0, "Chiave dinamometrica", "ABC 123", new System.DateOnly(2027, 7, 16), "")] };
            Assert.Equal(RigaReport.Di(i)[0].Valori, RigaReport.Di(con)[0].Valori);
        }

        [Theory]
        [InlineData(Impianti.Fiorenza, "Milano Fiorenza")]
        [InlineData(Impianti.Camnago, "Camnago")]
        [InlineData(Impianti.Novate, "Novate")]
        public void Sito_DallImpianto(string impianto, string atteso) => Assert.Equal(atteso, RigaReport.Di(InterventoDiProva.Crea() with { Impianto = impianto })[0]["C"]);

        /// <summary>Una riga per ogni apparato e una per ogni ticket che non ne ha.</summary>
        [Fact]
        public void Apparati_EAltriTicket()
        {
            var i = InterventoDiProva.Crea("1");
            i = i with { Lavori = [i.Lavori[0] with { AltriTicket = ["1250040"], Sostituzioni = [Piastra, Piastra with { SerialRimosso = "333", Ticket = "1250099" }] }] };
            var righe = RigaReport.Di(i);

            Assert.Equal(["1250031", "1250099", "1250040"], righe.Select(r => r["D"]));
            Assert.Equal(["CORRETTIVA CON SOSTITUZIONE", "CORRETTIVA CON SOSTITUZIONE", "CORRETTIVA SENZA SOSTITUZIONE"], righe.Select(r => r["L"]));
            Assert.Equal(("2/563062 PIASTRA PNEUMATICA N", "111", "04", "2/563062 PIASTRA PNEUMATICA N", "222", "04", "HR STS"),
                (righe[0]["R"], righe[0]["S"], righe[0]["T"], righe[0]["U"], righe[0]["V"], righe[0]["W"], righe[0]["P"]));
            Assert.Equal(3, righe.Select(r => r.Chiave).Distinct().Count());
        }

        /// <summary>«NULLA RISCONTRATO» e «CABLAGGIO» hanno una NC ma non un pezzo: niente «###» nel report, e nessuna sostituzione.</summary>
        [Fact]
        public void VociSenzaPezzo()
        {
            var i = InterventoDiProva.Crea("1");
            Sostituzione Voce(string nome) => new(nome, "###", "###", "###", "###");
            var righe = RigaReport.Di(i with { Lavori = [i.Lavori[0] with { Sostituzioni = [Voce("NULLA RISCONTRATO"), Voce("CABLAGGIO") with { Ticket = "1250099" }] }] });
            Assert.Equal(["NULLA RISCONTRATO", "CORRETTIVA SENZA SOSTITUZIONE"], righe.Select(r => r["L"]));
            Assert.Equal(["1250031", "1250099"], righe.Select(r => r["D"]));
            Assert.All(righe, r => Assert.DoesNotContain(r.Valori.Values, v => v.Contains('#')));
        }

        [Fact]
        public void Tipologia_ECategoria()
        {
            var i = InterventoDiProva.Crea();
            Assert.Equal("MANUTENZIONE PROGRAMMATA", RigaReport.Tipologia(i with { TipoIntervento = TipiIntervento.Programmata }, conSostituzione: false));
            Assert.Equal("NULLA RISCONTRATO", RigaReport.Tipologia(i with { Descrizione = "Eseguiti controlli, non si riscontra l'anomalia." }, conSostituzione: false));
            Assert.Equal("CORRETTIVA CON SOSTITUZIONE", RigaReport.Tipologia(i with { TipoIntervento = TipiIntervento.Programmata }, conSostituzione: true));
            Assert.Equal(["Odometria", "Oscuram DMI", "Ver RSDD", "Ver Vigilante", "Altro"],
                new[] { "Eseguire tornitura", "DMI spento", "Guasto BTM", "Allarme vigilante", "Eseguire ADR" }.Select(RigaReport.Categoria));
        }

        /// <summary>Scritto un ticket su due, il report è ancora da finire.</summary>
        [Fact]
        public void ReportScritto_QuandoCiSonoTuttiITicket()
        {
            var i = InterventoDiProva.Crea("1", "2");
            Assert.False(i.ReportScritto);
            Assert.False((i with { TicketNelReport = ["1250031"] }).ReportScritto);
            Assert.True((i with { TicketNelReport = ["1250031", "1250032"] }).ReportScritto);
        }
    }
}
