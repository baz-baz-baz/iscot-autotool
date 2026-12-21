using System;
using System.Collections.Generic;
using System.Linq;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.RealtimeImc;
using PersonalAutomationTool.Sites.ImcAvMilano.Modules.PassaggioConsegne;
using PersonalAutomationTool.Sites.ImcAvMilano.Modules.Verifiche;
using Xunit;
using T = PersonalAutomationTool.Tests.Core.RealtimeImc.PresenzaTrenoTests;
using PersonalAutomationTool.Tests.Core.RealtimeImc;

namespace PersonalAutomationTool.Tests.Modules.PassaggioConsegne
{
    /// <summary>
    /// L'incrocio fra tabulato REALTIME IMC e passaggio consegne (§6.1-septuagies di PROJECT_MEMORY.md): gli orari reali
    /// nelle colonne data/ora della tabella movimenti, senza mai toccare ciò che è scritto a mano, e i treni con
    /// verifiche in arrivo che diventano le attività previste della mail.
    /// </summary>
    public sealed class RealtimePassaggioConsegneTests
    {
        /// <summary>La giornata dei tabulati di <see cref="T.Tabulato"/> (ultima modifica 14/03/2026 09:29:58).</summary>
        internal static readonly DateTime OggiAlleDieci = new(2026, 3, 14, 10, 0, 0);

        internal static TabulatoRealtimeImc TabulatoDel(DateTime ultimaModifica, params RigaTabulatoRealtimeImc[] righe) => new()
        {
            NomeFile = "REALTIME IMC AV Milano.pdf",
            Impronta = Guid.NewGuid().ToString("N"),
            UltimaModificaFile = ultimaModifica,
            LettoAlle = new DateTimeOffset(ultimaModifica.AddMinutes(1)),
            Righe = righe,
            Annotazioni = [],
        };

        private static RapportinoTurno RapportinoCon(params string[] treni)
        {
            var rapportino = PassaggioConsegneModelsTests.CreaRapportino(); // flotta 700
            PassaggioConsegneViewModel.ApplicaVerifiche(rapportino,
                treni.Select(t => new VerificheModel { Treno = t, Loco = "20" + t, FleetIdentifier = "700" }).ToList());
            return rapportino;
        }

        private static MovimentoTrenoRow Riga(RapportinoTurno rapportino, string treno) =>
            rapportino.Movimenti.Single(m => m.Treno == treno);

        private static VerificheModel Verifica(string treno, string loco, string avaria, string flotta = "700") =>
            new() { Treno = treno, Loco = loco, Avaria = avaria, FleetIdentifier = flotta };

        // ------------------------------------------------------------------
        // Tabella movimenti: le colonne data/ora dagli orari reali
        // ------------------------------------------------------------------

        [Fact]
        public void Movimenti_EntratoEUscito_OrariRealiNelleColonneGiuste()
        {
            var rapportino = RapportinoCon("31", "13", "20");
            var tabulato = T.Tabulato(
                T.Ingresso("700-031", "08:42", "08:58"),
                T.Uscita("700-013", "06:10", "06:15"),
                T.Ingresso("700-013", "18:00"));                       // rientra stasera: ancora nessun orario reale

            Assert.True(RealtimePassaggioConsegne.AggiornaMovimenti(rapportino, tabulato));

            var entrato = Riga(rapportino, "31");
            Assert.Equal(("14/03/2026", "08:58", "No", "No"), (entrato.DataIngresso, entrato.OraIngresso, entrato.DataUscita, entrato.OraUscita));
            var uscito = Riga(rapportino, "13");
            Assert.Equal(("No", "No", "14/03/2026", "06:15"), (uscito.DataIngresso, uscito.OraIngresso, uscito.DataUscita, uscito.OraUscita));
            var fermo = Riga(rapportino, "20");                        // non nel tabulato
            Assert.Equal(("No", "No", "No", "No"), (fermo.DataIngresso, fermo.OraIngresso, fermo.DataUscita, fermo.OraUscita));
        }

        [Fact]
        public void Movimenti_DopoLaMezzanotte_IlGiornoDopo()
        {
            var rapportino = RapportinoCon("31");
            var tabulato = T.Tabulato(T.Ingresso("700-031", "00:40", "00:55"));

            RealtimePassaggioConsegne.AggiornaMovimenti(rapportino, tabulato);

            Assert.Equal("15/03/2026", Riga(rapportino, "31").DataIngresso);
            Assert.Equal("00:55", Riga(rapportino, "31").OraIngresso);
        }

        [Fact]
        public void Movimenti_PiuIngressi_ContaLUltimo()
        {
            var rapportino = RapportinoCon("31");
            var tabulato = T.Tabulato(
                T.Ingresso("700-031", "06:00", "06:05", servizio: "9941"),
                T.Uscita("700-031", "07:00", "07:10"),
                T.Ingresso("700-031", "15:00", "15:20", servizio: "9943"));

            RealtimePassaggioConsegne.AggiornaMovimenti(rapportino, tabulato);

            Assert.Equal("15:20", Riga(rapportino, "31").OraIngresso);
            Assert.Equal("07:10", Riga(rapportino, "31").OraUscita);
        }

        [Fact]
        public void Movimenti_RigaGrigiaSenzaOrario_CellaInvariata()
        {
            var rapportino = RapportinoCon("31");

            Assert.False(RealtimePassaggioConsegne.AggiornaMovimenti(rapportino,
                T.Tabulato(T.Ingresso("700-031", "08:42", conclusa: true))));

            Assert.Equal("No", Riga(rapportino, "31").OraIngresso);
        }

        [Fact]
        public void Movimenti_ScrittoAMano_MaiSovrascritto()
        {
            var rapportino = RapportinoCon("31");
            var riga = Riga(rapportino, "31");
            riga.OraIngresso = "08:30";                                // annotato dal tecnico

            RealtimePassaggioConsegne.AggiornaMovimenti(rapportino, T.Tabulato(T.Ingresso("700-031", "08:42", "08:58")));

            Assert.Equal("08:30", riga.OraIngresso);
            Assert.Equal("14/03/2026", riga.DataIngresso);             // la data era ancora "No"
        }

        [Fact]
        public void Movimenti_NuovoTabulato_CorreggeIlSuoValoreMaNonQuelloCorretoAMano()
        {
            var rapportino = RapportinoCon("31");
            var riga = Riga(rapportino, "31");

            RealtimePassaggioConsegne.AggiornaMovimenti(rapportino, T.Tabulato(T.Ingresso("700-031", "08:42", "08:58")));
            RealtimePassaggioConsegne.AggiornaMovimenti(rapportino, T.Tabulato(T.Ingresso("700-031", "08:42", "09:05")));
            Assert.Equal("09:05", riga.OraIngresso);

            riga.OraIngresso = "09:10";
            Assert.False(RealtimePassaggioConsegne.AggiornaMovimenti(rapportino, T.Tabulato(T.Ingresso("700-031", "08:42", "09:20"))));
            Assert.Equal("09:10", riga.OraIngresso);
        }

        [Fact]
        public void Movimenti_TabulatoSuccessivoSenzaIlTreno_ValoriTenuti()
        {
            var rapportino = RapportinoCon("31");
            RealtimePassaggioConsegne.AggiornaMovimenti(rapportino, T.Tabulato(T.Ingresso("700-031", "08:42", "08:58")));

            RealtimePassaggioConsegne.AggiornaMovimenti(rapportino, T.Tabulato(T.Ingresso("700-013", "10:00", "10:05")));

            Assert.Equal("08:58", Riga(rapportino, "31").OraIngresso);
        }

        [Fact]
        public void Movimenti_RicaricaDaVerifiche_SiRiparteDaNoEIlRealtimeRiscrive()
        {
            var rapportino = RapportinoCon("31");
            var tabulato = T.Tabulato(T.Ingresso("700-031", "08:42", "08:58"));
            RealtimePassaggioConsegne.AggiornaMovimenti(rapportino, tabulato);

            PassaggioConsegneViewModel.ApplicaVerifiche(rapportino, [Verifica("31", "2031", "x")]);
            Assert.Equal("No", Riga(rapportino, "31").OraIngresso);

            RealtimePassaggioConsegne.AggiornaMovimenti(rapportino, tabulato);
            Assert.Equal("08:58", Riga(rapportino, "31").OraIngresso);
        }

        [Fact]
        public void Movimenti_SenzaTabulatoORigheVuote_Nulla()
        {
            var rapportino = RapportinoCon("31");

            Assert.False(RealtimePassaggioConsegne.AggiornaMovimenti(rapportino, null));
            Assert.All(rapportino.Movimenti.Skip(1), m => Assert.Equal(string.Empty, m.DataIngresso));
        }

        // ------------------------------------------------------------------
        // Attività previste: treni con verifiche in arrivo
        // ------------------------------------------------------------------

        [Fact]
        public void Previste_SoloITreniInArrivo_ConTutteLeLoroVerifiche()
        {
            var verifiche = new List<VerificheModel>
            {
                Verifica("31", "2031", "Sostituzione filtro"),
                Verifica("13", "2013", "Perdita aria"),
                Verifica("31", "2031", "Controllo pantografo"),
                Verifica("20", "2020", "Non nel tabulato"),
            };
            var tabulato = T.Tabulato(
                T.Ingresso("700-031", "18:40", binario: "FAP 7"),
                T.Ingresso("700-013", "08:00", "08:05"));              // già in cantiere

            var previste = RealtimePassaggioConsegne.VerifichePreviste("700", verifiche, tabulato, OggiAlleDieci);

            var treno = Assert.Single(previste!.Treni);
            Assert.Equal("ETR700 31", treno.Treno);
            Assert.Equal(new TimeOnly(18, 40), treno.Previsto);
            Assert.Equal("FAP 7", treno.Binario);
            Assert.Equal(["loco 2031: Sostituzione filtro", "loco 2031: Controllo pantografo"], treno.Verifiche.Select(v => v.Testo));
            Assert.Equal(tabulato.UltimaModificaFile, previste.TabulatoDel);
        }

        [Fact]
        public void Previste_UscitoLaMattinaEAttesoLaSera_InArrivo()
        {
            var tabulato = T.Tabulato(T.Uscita("700-031", "06:10", "06:15"), T.Ingresso("700-031", "19:00"));

            var previste = RealtimePassaggioConsegne.VerifichePreviste("700", [Verifica("31", "2031", "x")], tabulato, OggiAlleDieci);

            Assert.Equal(new TimeOnly(19, 0), Assert.Single(previste!.Treni).Previsto);
        }

        [Fact]
        public void Previste_InOrdineDiOrarioPrevisto_DopoMezzanotteInFondo()
        {
            var tabulato = T.Tabulato(
                T.Ingresso("700-031", "00:30", servizio: "9901"),
                T.Ingresso("700-013", "21:00", servizio: "9902"),
                T.Ingresso("700-020", "11:15", servizio: "9903"));

            var previste = RealtimePassaggioConsegne.VerifichePreviste("700",
                [Verifica("31", "", "a"), Verifica("13", "", "b"), Verifica("20", "", "c")], tabulato, OggiAlleDieci);

            Assert.Equal(["ETR700 20", "ETR700 13", "ETR700 31"], previste!.Treni.Select(t => t.Treno));
        }

        [Fact]
        public void Previste_Etr1000IF_NomeConIF()
        {
            var tabulato = T.Tabulato(T.Ingresso("1000-084", "16:00", flotta: FlottaTabulato.Etr1000IF));

            var previste = RealtimePassaggioConsegne.VerifichePreviste("1000", [Verifica("84", "", "x", flotta: "1000")], tabulato, OggiAlleDieci);

            Assert.Equal("ETR1000 I-F 84", Assert.Single(previste!.Treni).Treno);
        }

        [Fact]
        public void Previste_TrenoNonRiconosciutoORigaRimossa_Ignorati()
        {
            var tabulato = T.Tabulato(T.Ingresso("700-031", "18:40"));
            var rimossa = Verifica("31", "2031", "tolta dal file");
            rimossa.StatoVisivo = StatoVisivoVerifica.Rimossa;

            Assert.Null(RealtimePassaggioConsegne.VerifichePreviste("700", [Verifica("Y05", "", "x"), rimossa], tabulato, OggiAlleDieci));
        }

        [Fact]
        public void Previste_TabulatoDiIeri_Nulla()
        {
            var tabulato = T.Tabulato(T.Ingresso("700-031", "18:40"));

            Assert.Null(RealtimePassaggioConsegne.VerifichePreviste("700", [Verifica("31", "", "x")], tabulato, OggiAlleDieci.AddDays(1)));
        }

        [Fact]
        public void Previste_DopoLaMezzanotte_VaLeAncoraIlTabulatoDellaSera()
        {
            var tabulato = TabulatoDel(new DateTime(2026, 3, 14, 23, 30, 0), T.Ingresso("700-031", "01:50"));

            var previste = RealtimePassaggioConsegne.VerifichePreviste("700", [Verifica("31", "", "x")],
                tabulato, new DateTime(2026, 3, 15, 1, 30, 0));

            Assert.NotNull(previste);
        }

        [Fact]
        public void Previste_SenzaTabulatoOSenzaTreniInArrivo_Nulla()
        {
            Assert.Null(RealtimePassaggioConsegne.VerifichePreviste("700", [Verifica("31", "", "x")], null, OggiAlleDieci));
            Assert.Null(RealtimePassaggioConsegne.VerifichePreviste("700", [], T.Tabulato(T.Ingresso("700-031", "18:40")), OggiAlleDieci));
            Assert.Null(RealtimePassaggioConsegne.VerifichePreviste("700", null, T.Tabulato(T.Ingresso("700-031", "18:40")), OggiAlleDieci));
        }

        [Fact]
        public void Testi_DelPopUpEDellaMail()
        {
            var treno = new TrenoConVerificheInArrivo("ETR700 31", new TimeOnly(18, 40), "FAP 7", "MC",
                [new VerificaPrevista("2031", "Filtro"), new VerificaPrevista("", "Pantografo")]);
            var previste = new AttivitaPrevisteRealtime(new DateTime(2026, 3, 14, 9, 29, 58), [treno]);

            Assert.Equal("ETR700 31 · previsto 18:40 · BIN FAP 7 · VIS MC", treno.Intestazione);
            Assert.Equal("ETR700 31 · previsto 18:40 · BIN FAP 7 · VIS MC · 2 verifiche", treno.Riassunto);
            Assert.Equal(["loco 2031: Filtro", "Pantografo"], treno.Verifiche.Select(v => v.Testo));
            Assert.Equal("Realtime del 14/03 alle 09:29: 1 treno con verifiche in arrivo", previste.Titolo);
            Assert.Equal("ETR700 13", new TrenoConVerificheInArrivo("ETR700 13", null, null, null, []).Intestazione);
        }
    }
}
