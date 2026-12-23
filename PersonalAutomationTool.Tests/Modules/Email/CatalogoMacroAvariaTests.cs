using System;
using System.Collections.Generic;
using System.Linq;
using PersonalAutomationTool.Sites.ImcAvMilano.Modules.Email;
using PersonalAutomationTool.Sites.ImcAvMilano.Modules.Email.Dialogs;
using Xunit;

namespace PersonalAutomationTool.Tests.Modules.Email
{
    /// <summary>
    /// Le macro di "Avaria Segnalata" della Chiusura Ticket (Sprint 58, PROJECT_MEMORY.md §6.1-septuagies-bis):
    /// tutti i testi che i pulsanti di scadenza tolti scrivevano in automatico, nessuno perso, nessun doppione,
    /// la flotta nell'etichetta solo dove il testo cambia fra flotte, niente dell'ETR1000 I-F.
    /// Nella Chiusura Ticket compaiono solo quelle della flotta aperta (§6.1-septuagies-quater).
    /// </summary>
    public sealed class CatalogoMacroAvariaTests
    {
        /// <summary>
        /// I testi dei gestori dei pulsanti tolti (E404PView ed ETR1000View al commit 6511f67), copiati qui una
        /// seconda volta di proposito: se qualcuno li ritocca nel catalogo, questo test se ne accorge.
        /// </summary>
        public static TheoryData<string, string, string> TestiDeiVecchiPulsanti => new()
        {
            { "Scadenza 6 mesi · ETR500",
              "STB operazioni alle motrici indicate a scadenza 6 mesi come da PM ETR500 AV documento di riferimento PM 203/E/F-L/P edizione vigente",
              "Eseguita scadenza 6 mesi con esito positivo come da manuale MR20A" },
            { "Scadenza 12 mesi · ETR500",
              "STB operazioni alle motrici indicate a scadenza 12 mesi come da PM ETR500 AV documento di riferimento PM 203/E/F-L/P edizione vigente.",
              "Eseguita scadenza 12 mesi con esito positivo come da manuale MR20A" },
            { "Scadenza V.I",
              "Eseguire controlli come da checklist AV-VI",
              "Effettuati controlli come da checklist AV-VI senza riscontrare anomalie al SSB/ETCS4. Eseguito scarico dati per analisi dell'Ingegneria Hitachi Rail STS." },
            { "Scadenza V.T",
              "Eseguire scadenza VT",
              "Effettuati controlli di VT come da checklist con esito positivo." },
            { "Scadenza 6 mesi · ETR1000",
              "Revisione 6 mesi",
              "Eseguito controlli statici per scadenza semestrale come da procedura MR20A con esito positivo. Eseguito scarico dati. Con riferimento all'SSB, il treno è conforme all'esercizio commerciale." },
            { "Scadenza 12 mesi · ETR1000",
              "Revisione 12 mesi",
              "Eseguito controlli statici per scadenza annuale come da procedura MR20A con esito positivo. Eseguito scarico dati. Con riferimento all'SSB, il treno è conforme all'esercizio commerciale." },
        };

        [Theory]
        [MemberData(nameof(TestiDeiVecchiPulsanti))]
        public void OgniTestoDeiVecchiPulsanti_EUnaMacro_ConEtichettaChiara(string etichetta, string avaria, string intervento)
        {
            var macro = Assert.Single(CatalogoMacroAvaria.Macro, m => m.Etichetta == etichetta);
            Assert.Equal(avaria, macro.TestoAvaria);
            Assert.Equal(intervento, macro.TestoIntervento);
        }

        [Fact]
        public void SeiMacro_InOrdinePerTipoDiScadenza()
        {
            Assert.Equal(
            [
                "Scadenza 6 mesi · ETR500",
                "Scadenza 6 mesi · ETR1000",
                "Scadenza 12 mesi · ETR500",
                "Scadenza 12 mesi · ETR1000",
                "Scadenza V.I",
                "Scadenza V.T",
            ], CatalogoMacroAvaria.Macro.Select(m => m.Etichetta));
        }

        [Fact]
        public void NessunTestoDelleScadenze_VienePerso()
        {
            foreach (var scadenza in CatalogoMacroAvaria.Scadenze)
            {
                Assert.Contains(CatalogoMacroAvaria.Macro, m =>
                    m.TestoAvaria == scadenza.TestoAvaria &&
                    m.TestoIntervento == scadenza.TestoIntervento &&
                    m.Flotte.Contains(scadenza.Flotta));
            }
        }

        [Fact]
        public void NessunDoppione_NeDiEtichettaNeDiTesto()
        {
            var macro = CatalogoMacroAvaria.Macro;
            Assert.Equal(macro.Count, macro.Select(m => m.Etichetta).Distinct(StringComparer.OrdinalIgnoreCase).Count());
            Assert.Equal(macro.Count, macro.Select(m => (m.TestoAvaria, m.TestoIntervento)).Distinct().Count());
        }

        [Fact]
        public void Etr1000If_Esclusa()
        {
            Assert.DoesNotContain(CatalogoMacroAvaria.Scadenze, s =>
                s.Flotta.Contains("IF", StringComparison.OrdinalIgnoreCase) || s.Flotta.Contains("I-F", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(CatalogoMacroAvaria.Macro, m =>
                m.TestoAvaria.Contains("I0", StringComparison.Ordinal) || m.TestoIntervento.Contains("PdM", StringComparison.Ordinal));
        }

        [Fact]
        public void Descrizione_MostraEntrambiITestiELaFlotta()
        {
            var vi = CatalogoMacroAvaria.Macro.Single(m => m.Etichetta == "Scadenza V.I");
            Assert.Contains(vi.TestoAvaria, vi.Descrizione);
            Assert.Contains(vi.TestoIntervento, vi.Descrizione);
            Assert.Contains("ETR500", vi.Descrizione);
        }

        [Fact]
        public void PerFlotta_E404P_SoloLeScadenzeEtr500_SenzaFlottaNellEtichetta()
        {
            var macro = CatalogoMacroAvaria.PerFlotta(FlotteEmail.E404P);

            Assert.Equal(["Scadenza 6 mesi", "Scadenza 12 mesi", "Scadenza V.I", "Scadenza V.T"], macro.Select(m => m.Etichetta));
            Assert.All(macro, m => Assert.Equal(["ETR500"], m.Flotte));
            Assert.Equal(
                CatalogoMacroAvaria.Scadenze.Where(s => s.Flotta == "ETR500").Select(s => s.TestoAvaria),
                macro.Select(m => m.TestoAvaria));
        }

        [Fact]
        public void PerFlotta_Etr1000_SoloSeiEDodiciMesiDellEtr1000()
        {
            var macro = CatalogoMacroAvaria.PerFlotta(FlotteEmail.Etr1000);

            Assert.Equal(["Scadenza 6 mesi", "Scadenza 12 mesi"], macro.Select(m => m.Etichetta));
            Assert.Equal(["Revisione 6 mesi", "Revisione 12 mesi"], macro.Select(m => m.TestoAvaria));
        }

        [Fact]
        public void PerFlotta_Etr1001FhEdEtr1000If_LeStesseMacroDellEtr1000()
        {
            var etr1000 = CatalogoMacroAvaria.PerFlotta(FlotteEmail.Etr1000);

            Assert.Same(etr1000, CatalogoMacroAvaria.PerFlotta(FlotteEmail.Etr1001Fh));
            Assert.Same(etr1000, CatalogoMacroAvaria.PerFlotta(FlotteEmail.Etr1000If));
            Assert.Same(etr1000, CatalogoMacroAvaria.PerFlotta(FlotteEmail.DaTrainType("ETR1000FH")));
        }

        [Fact]
        public void PerFlotta_FlotteSenzaScadenze_Nessuna()
        {
            foreach (var flotta in new[] { FlotteEmail.Etr700, FlotteEmail.Etr421, FlotteEmail.Etr521, FlotteEmail.Etr522 })
            {
                Assert.Empty(CatalogoMacroAvaria.PerFlotta(flotta));
            }
        }

        [Fact]
        public void PerFlotta_FlottaSconosciuta_TutteConLaFlottaNellEtichetta()
        {
            Assert.Same(CatalogoMacroAvaria.Macro, CatalogoMacroAvaria.PerFlotta(null));
        }

        [Fact]
        public void PerFlotta_OgniScadenzaDelCatalogo_StaInUnaFlotta()
        {
            var assegnate = FlotteEmail.Tutte.SelectMany(CatalogoMacroAvaria.PerFlotta).ToList();
            foreach (var scadenza in CatalogoMacroAvaria.Scadenze)
            {
                Assert.Contains(assegnate, m => m.TestoAvaria == scadenza.TestoAvaria && m.TestoIntervento == scadenza.TestoIntervento);
            }
        }

        [Fact]
        public void CostruisciMacro_TestiIdenticiFraFlotte_UnaSolaMacroSenzaFlottaNellEtichetta()
        {
            var macro = CatalogoMacroAvaria.CostruisciMacro(
            [
                new ScadenzaAutomatica("ETR700", "Scadenza 3 mesi", "Revisione 3 mesi", "Eseguita revisione."),
                new ScadenzaAutomatica("ETR1000", "Scadenza 3 mesi", "Revisione 3 mesi", "Eseguita revisione."),
            ]);

            var unica = Assert.Single(macro);
            Assert.Equal("Scadenza 3 mesi", unica.Etichetta);
            Assert.Equal(["ETR700", "ETR1000"], unica.Flotte);
        }

        [Fact]
        public void CostruisciMacro_StessaScadenzaConTestiDiversi_FlottaNellEtichetta_ConIdenticheRaggruppate()
        {
            var macro = CatalogoMacroAvaria.CostruisciMacro(
            [
                new ScadenzaAutomatica("ETR700", "Scadenza 3 mesi", "Revisione 3 mesi", "Eseguita revisione."),
                new ScadenzaAutomatica("ETR500", "Scadenza 3 mesi", "STB 3 mesi", "Eseguita scadenza."),
                new ScadenzaAutomatica("ETR1000", "Scadenza 3 mesi", "Revisione 3 mesi", "Eseguita revisione."),
            ]);

            Assert.Equal(["Scadenza 3 mesi · ETR700/ETR1000", "Scadenza 3 mesi · ETR500"], macro.Select(m => m.Etichetta));
        }

        [Fact]
        public void CostruisciMacro_StessaAvariaMaInterventoDiverso_DueMacro()
        {
            // Unirle perderebbe uno dei due testi d'intervento.
            var macro = CatalogoMacroAvaria.CostruisciMacro(
            [
                new ScadenzaAutomatica("ETR700", "Scadenza 3 mesi", "Revisione 3 mesi", "Primo intervento."),
                new ScadenzaAutomatica("ETR1000", "Scadenza 3 mesi", "Revisione 3 mesi", "Secondo intervento."),
            ]);

            Assert.Equal(2, macro.Count);
            Assert.Equal(["Scadenza 3 mesi · ETR700", "Scadenza 3 mesi · ETR1000"], macro.Select(m => m.Etichetta));
        }

        [Fact]
        public void CompletaIntervento_InterventoVuoto_LoCompilaConIlTestoDelVecchioPulsante()
        {
            var macro = CatalogoMacroAvaria.Macro.Single(m => m.Etichetta == "Scadenza V.T");
            var riquadro = new TicketInputModel { Intervento = "   " };

            Assert.True(CatalogoMacroAvaria.CompletaIntervento(riquadro, macro));
            Assert.Equal("Effettuati controlli di VT come da checklist con esito positivo.", riquadro.Intervento);
        }

        [Fact]
        public void CompletaIntervento_InterventoGiaScritto_NonLoTocca()
        {
            var macro = CatalogoMacroAvaria.Macro.Single(m => m.Etichetta == "Scadenza V.T");
            var riquadro = new TicketInputModel { Intervento = "Scritto a mano dal tecnico." };

            Assert.False(CatalogoMacroAvaria.CompletaIntervento(riquadro, macro));
            Assert.Equal("Scritto a mano dal tecnico.", riquadro.Intervento);
        }

        [Fact]
        public void CompletaIntervento_NonToccaAvariaAvvisoEData()
        {
            var macro = CatalogoMacroAvaria.Macro[0];
            var riquadro = new TicketInputModel { Avviso = "12345678", DataOra = "2026-12-14 08:00", Avaria = "Testo avaria" };

            CatalogoMacroAvaria.CompletaIntervento(riquadro, macro);

            Assert.Equal("12345678", riquadro.Avviso);
            Assert.Equal("2026-12-14 08:00", riquadro.DataOra);
            Assert.Equal("Testo avaria", riquadro.Avaria);
        }

        [Fact]
        public void CompletaIntervento_NotificaIlCambio_PerAggiornareLaCasella()
        {
            var macro = CatalogoMacroAvaria.Macro[0];
            var riquadro = new TicketInputModel();
            var cambiate = new List<string?>();
            riquadro.PropertyChanged += (_, e) => cambiate.Add(e.PropertyName);

            CatalogoMacroAvaria.CompletaIntervento(riquadro, macro);

            Assert.Equal([nameof(TicketInputModel.Intervento)], cambiate);
        }
    }
}
