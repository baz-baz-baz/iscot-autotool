using System;
using System.Collections.Generic;
using System.Linq;
using PersonalAutomationTool.Sites.ImcFiorenza.Dati;
using Xunit;
using static PersonalAutomationTool.Tests.Siti.ImcFiorenza.ReportDiProva;

namespace PersonalAutomationTool.Tests.Siti.ImcFiorenza
{
    /// <summary>
    /// La scelta della versione di ogni treno: la più recente e non la più frequente, dubbi segnalati, treni fantasma e
    /// software di un'altra flotta lasciati fuori, ogni riga scartata con il suo motivo.
    /// </summary>
    public sealed class AnalisiReportTests
    {
        private static EsitoAnalisi Analizza(params IEnumerable<(string, string, string)>[] blocchi) =>
            AnalisiReport.Analizza(InMemoria([.. blocchi.SelectMany(b => b)]));

        /// <summary>L'esempio della richiesta: venti 000009 e una sola 02.02 per cabina.</summary>
        [Fact]
        public void VinceLaPiuRecente_NonLaPiuFrequente()
        {
            var esito = Analizza(
                Volte(10, "ETR421", "Treno 15 Cab 1", "ELO 00.00.0009"), Volte(10, "ETR421", "Treno 15 Cab 2", "ELO 00.00.0009"),
                [("ETR421", "Treno 15 Cab 1", Elo0202), ("ETR421", "Treno 15 Cab2", "02.02Cr2")]);

            var treno = Assert.Single(esito.Treni);
            Assert.Equal(("ETR421", "15"), (treno.Flotta, treno.Numero));
            var scelta = treno.Software!;
            Assert.Equal(("ELO", "02.02", "02.02Cr2", 23), (scelta.Famiglia, scelta.Versione, scelta.ValoreOriginale, scelta.Riga));
            Assert.Null(scelta.Motivo);
            Assert.Equal("Scelto 02.02 [da «02.02Cr2», 2 occorrenze, ultima alla riga 23 del 22/01/2026]; scartato 00.00.0009 (20 occorrenze).", scelta.Descrizione);
            Assert.Empty(esito.Escluse);
        }

        [Fact]
        public void VersioneVecchiaDopoLaNuova_TieneLaNuovaESegnala()
        {
            var esito = Analizza(
                [("ETR521-S1", "Treno 08 Cab 1", Elo0202), ("ETR521-S1", "Treno 08 Cab 2", Elo0202)],
                Volte(3, "ETR521-S1", "Treno 08 Cab 1", "ELO 00.00.0009"));

            var scelta = Assert.Single(esito.Treni).Software!;
            Assert.Equal("02.02", scelta.Versione);
            Assert.Equal("00.00.0009", scelta.UltimaVersione);
            Assert.Equal("Dopo l'ultima riga 02.02 ce ne sono 3 con 00.00.0009, fino alla riga 6.", scelta.Motivo);
        }

        [Fact]
        public void VersioneVecchiaInMezzo_NessunDubbio()
        {
            var esito = Analizza([
                ("ETR421", "Treno 48 Cab 1", Elo0202), ("ETR421", "Treno 48 Cab 2", "ELO 00.00.0009"), ("ETR421", "Treno 48 Cab 2", Elo0202)]);

            Assert.Null(Assert.Single(esito.Treni).Software!.Motivo);
        }

        [Fact]
        public void UnaSolaCabinaAggiornata_Segnalata()
        {
            var esito = Analizza([
                ("ETR521-S1", "Treno 20 Cab 2", "ELO 00.00.0009"), ("ETR521-S1", "Treno 20 Cab 1", Elo0202), ("ETR521-S1", "Treno 45 Cab 2", "ELO 00.00.0009")]);

            Assert.Equal("02.02 mai registrato sulla cabina 2, ferma a 00.00.0009 (riga 2).", esito.Treni[0].Software!.Motivo);
            Assert.Equal("Nessuna versione nel report per la cabina 1.", esito.Treni[1].Software!.Motivo);
        }

        [Fact]
        public void Refusi_NormalizzatiEElencati()
        {
            var esito = Analizza([
                ("ETR521-S1", "Treno 68 Cab 1", "ELO_ERTMS_BL3_02.02.B06 CR3"), ("ETR521-S1", "Treno 68 Cab 2", "ELO_ERTMS_BL3_02.02.B06 CR4"),
                ("ETR521-S1", "Treno 68 Cab 1", "ELO_ERTMS_BL3_02.02.B06 CR3")]);

            var scelta = Assert.Single(esito.Treni).Software!;
            Assert.Equal("02.02", scelta.Versione);
            Assert.EndsWith("refusi di trascinamento normalizzati: «ELO_ERTMS_BL3_02.02.B06 CR3» (righe 2, 4), «ELO_ERTMS_BL3_02.02.B06 CR4» (riga 3).", scelta.Descrizione);
            Assert.Empty(esito.Escluse);
        }

        [Fact]
        public void CodiciInesistenti_MaiScelti()
        {
            var esito = Analizza([
                ("ETR421", "Treno 30 Cab 1", "ELO 00.00.0009"), ("ETR421", "Treno 30 Cab 2", "ELO 00.00.0009"),
                ("ETR421", "Treno 30 Cab 1", "ELO 00.00.0010"), ("ETR421", "Treno 30 Cab 2", "ELO_ERTMS_BL3_02.01.B03")]);

            var scelta = Assert.Single(esito.Treni).Software!;
            Assert.Equal("00.00.0009", scelta.Versione);
            Assert.Null(scelta.Motivo);
            Assert.Contains("codici inesistenti ignorati: «ELO 00.00.0010» (riga 4), «ELO_ERTMS_BL3_02.01.B03» (riga 5)", scelta.Descrizione);
            Assert.Equal([(4, "Codice software inesistente"), (5, "Codice software inesistente")], esito.Escluse.Select(e => (e.Riga, e.Motivo)));
        }

        [Fact]
        public void CodiceSconosciuto_NonSceltoESegnalato()
        {
            var esito = Analizza([
                ("ETR421", "Treno 30 Cab 1", "ELO 00.00.0009"), ("ETR421", "Treno 30 Cab 2", "ELO 00.00.0009"), ("ETR421", "Treno 30 Cab 1", "ELO_ERTMS_BL3_02.03.B01")]);

            var scelta = Assert.Single(esito.Treni).Software!;
            Assert.Equal("00.00.0009", scelta.Versione);
            Assert.Equal("Codice software sconosciuto: «ELO_ERTMS_BL3_02.03.B01» (riga 4).", scelta.Motivo);
            Assert.Equal("Codice software sconosciuto", Assert.Single(esito.Escluse).Motivo);
        }

        /// <summary>STB REGIONAL sta solo sugli ETR521: altrove è una riga sbagliata, e su un ETR521 lo è ELO.</summary>
        [Fact]
        public void FamigliaDiUnAltraFlotta_IgnorataEAnnotata()
        {
            var esito = Analizza(
                Volte(5, "ETR521", "Treno 24 Cab 1", "STB 08.00.0013"), [("ETR521", "Treno 24 Cab 2", "STB 08.00.0015"), ("ETR521", "Treno 24 Cab 1", Elo0202)],
                Volte(5, "ETR421", "Treno 24 Cab 1", "ELO 00.00.0009"), [("ETR421", "Treno 24 Cab 1", "STB 08.00.0015")]);

            Assert.Equal([("ETR421", "ELO", "00.00.0009"), ("ETR521", "STB REGIONAL", "08.00.0015")],
                esito.Treni.Select(t => (t.Flotta, t.Software!.Famiglia, t.Software.Versione)));
            Assert.Contains("ignorato perché non è montato su ETR521: «ELO_ERTMS_BL3_02.02.B06 CR2» (riga 8)", esito.Treni[1].Software!.Descrizione);
            Assert.Equal(["ELO non è montato su ETR521", "STB REGIONAL non è montato su ETR421"], esito.Escluse.Select(e => e.Motivo));
        }

        [Fact]
        public void NessunaVersioneValida_CampoVuoto()
        {
            var esito = Analizza(Volte(3, "ETR421", "Treno 60 Cab 1", ""));

            Assert.Null(Assert.Single(esito.Treni).Software);
            Assert.Empty(esito.Escluse);
        }

        // ------------------------------------------------------------------ treni fantasma

        [Fact]
        public void Fantasmi_NonCreatiEElencati()
        {
            var esito = Analizza(
                Volte(8, "ETR521 - S1", "Treno 04 Cab 1", "ELO 00.00.0009"),
                [("ETR421", "Treno 04 Cab 1", Elo0202)],                   // 1 riga contro 8
                Volte(3, "ETR521", "Treno 04 Cab 1", "ELO 00.00.0009"),    // un ETR521 senza STB REGIONAL
                [("ETR521-S2", "Treno 04 Cab 1", Elo0202), ("ETR621", "Treno 04 Cab 2", "ELO 00.00.0009")]);

            var treno = Assert.Single(esito.Treni);
            Assert.Equal(("ETR521-S1", "04", "00.00.0009"), (treno.Flotta, treno.Numero, treno.Software!.Versione));
            Assert.Equal(6, esito.Escluse.Count);
            Assert.Equal(4, esito.Escluse.Count(e => e.Motivo == "Treno inesistente: flotta sbagliata nel report"));
            Assert.Equal(["ETR521-S2", "ETR621"], esito.Escluse.Where(e => e.Motivo == "La flotta non è di IMC Fiorenza").Select(e => e.Flotta));
        }

        /// <summary>Un treno appena arrivato ha poche righe: è vero se nessun'altra flotta ha quel numero con molte più righe.</summary>
        [Fact]
        public void TrenoNuovoConPocheRighe_Creato()
        {
            var esito = Analizza(
                Volte(2, "ETR421", "Treno 78 Cab 1", Elo0202),
                Volte(7, "ETR421", "Treno 75 Cab 1", Elo0202), Volte(2, "ETR521-S1", "Treno 75 Cab 2", Elo0202),
                Volte(40, "ETR421", "Treno 70 Cab 1", Elo0202), Volte(3, "ETR521-S1", "Treno 70 Cab 2", Elo0202));

            Assert.Equal(["ETR421 70", "ETR421 75", "ETR421 78", "ETR521-S1 70", "ETR521-S1 75"], esito.Treni.Select(t => $"{t.Flotta} {t.Numero}"));
        }

        [Fact]
        public void RigheSenzaTreno_Escluse()
        {
            var esito = Analizza([("ETR421", "", "ELO 00.00.0009"), ("ETR421", "Carrozza 3", "")]);

            Assert.Empty(esito.Treni);
            Assert.Equal(["Manca il treno", "Treno non leggibile"], esito.Escluse.Select(e => e.Motivo));
        }

        [Fact]
        public void TrenoFuoriDallElencoDelFoglioTreni_Segnalato()
        {
            var report = InMemoria(("ETR421", "Treno 82 Cab 1", Elo0202), ("ETR421", "Treno 82 Cab 2", Elo0202)) with { TreniElencati = new HashSet<int> { 1, 80 } };

            Assert.Equal("Il treno 82 non è nell'elenco del foglio «Treni».", Assert.Single(AnalisiReport.Analizza(report).Treni).Software!.Motivo);
        }

        /// <summary>Conta l'ordine delle righe: una data con l'anno sbagliato non sposta la scelta, e lo si dice.</summary>
        [Fact]
        public void DataSbagliata_NonCambiaLaSceltaEVieneDetta()
        {
            var report = InMemoria([.. Volte(20, "ETR421", "Treno 55 Cab 1", "ELO 00.00.0008"), .. Volte(20, "ETR421", "Treno 55 Cab 2", "ELO 00.00.0009")]);
            var righe = report.Righe.ToList();
            righe[^1] = righe[^1] with { Data = new DateOnly(2020, 7, 15) };

            var scelta = Assert.Single(AnalisiReport.Analizza(report with { Righe = righe }).Treni).Software!;

            Assert.Equal(("00.00.0009", 41, new DateOnly(2020, 7, 15)), (scelta.Versione, scelta.Riga, scelta.Data));
            Assert.Contains("ultima alla riga 41 del 15/07/2020 (data dubbia: non torna con le righe vicine)", scelta.Descrizione);
        }
    }
}
