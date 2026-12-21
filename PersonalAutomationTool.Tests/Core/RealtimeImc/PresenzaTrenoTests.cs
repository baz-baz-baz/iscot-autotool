using System;
using System.Linq;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.RealtimeImc;
using Xunit;

namespace PersonalAutomationTool.Tests.Core.RealtimeImc
{
    /// <summary>
    /// Dove si trova un treno secondo il tabulato, dalle combinazioni di righe che il foglio reale contiene: solo
    /// un ingresso, solo un'uscita, uscito la mattina e atteso la sera, entrato e in uscita, righe grigie senza orario.
    /// </summary>
    public sealed class PresenzaTrenoTests
    {
        private static readonly MaterialeRotabile Treno = new("700", 31);

        internal static RigaTabulatoRealtimeImc Ingresso(string materiale, string previsto, string? reale = null,
            bool? conclusa = null, string? binario = null, string? servizio = "9941", FlottaTabulato? flotta = null) => new()
        {
            Sezione = SezioneTabulato.Ingressi,
            Stato = reale is null ? StatoMovimento.InArrivo : StatoMovimento.Arrivato,
            Servizio = servizio,
            MaterialeTesto = materiale,
            Materiale = MaterialeRotabile.Interpreta(materiale),
            IngressoPrevisto = RigaTabulatoRealtimeImc.InterpretaOrario(previsto),
            IngressoReale = RigaTabulatoRealtimeImc.InterpretaOrario(reale),
            Binario = binario,
            Conclusa = conclusa ?? reale is not null,
            FlottaIndicata = flotta,
        };

        internal static RigaTabulatoRealtimeImc Uscita(string materiale, string prevista, string? reale = null,
            bool? conclusa = null, string? binario = null, string? per = null, string? servizio = "9951") => new()
        {
            Sezione = SezioneTabulato.Uscite,
            Stato = reale is null ? StatoMovimento.InUscita : StatoMovimento.Uscito,
            Servizio = servizio,
            MaterialeTesto = materiale,
            Materiale = MaterialeRotabile.Interpreta(materiale),
            UscitaPrevista = RigaTabulatoRealtimeImc.InterpretaOrario(prevista),
            UscitaReale = RigaTabulatoRealtimeImc.InterpretaOrario(reale),
            Binario = binario,
            Destinazione = per,
            Conclusa = conclusa ?? reale is not null,
        };

        internal static TabulatoRealtimeImc Tabulato(params RigaTabulatoRealtimeImc[] righe) => new()
        {
            NomeFile = "REALTIME IMC AV Milano.pdf",
            Impronta = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N"),
            UltimaModificaFile = new DateTime(2026, 3, 14, 9, 29, 58),
            LettoAlle = new DateTimeOffset(2026, 3, 14, 9, 30, 0, TimeSpan.FromHours(1)),
            Righe = righe,
            Annotazioni = [],
        };

        private static PresenzaTreno Presenza(params RigaTabulatoRealtimeImc[] righe) =>
            PresenzaTreno.Calcola(Tabulato(righe), Treno);

        [Fact]
        public void SoloUnIngressoAperto_InArrivo()
        {
            var p = Presenza(Ingresso("700-031", "10:35", binario: "FAP 2"));

            Assert.Equal((StatoPresenza.InArrivo, "IN ARRIVO", "previsto 10:35 · BIN FAP 2"), (p.Stato, p.Titolo, p.Dettaglio));
        }

        [Fact]
        public void Entrato_InCantiereConOrario()
        {
            var p = Presenza(Ingresso("700-031", "08:00", reale: "08.10", binario: "FAP 2"));

            Assert.Equal((StatoPresenza.InCantiere, "entrato 08:10 · BIN FAP 2"), (p.Stato, p.Dettaglio));
        }

        [Fact]
        public void EntratoEInUscita_InCantiereConLOrarioDiUscita()
        {
            var p = Presenza(
                Ingresso("700-031", "08:00", reale: "08.10"),
                Uscita("700-031", "14:35", binario: "3-MAV1"));

            Assert.Equal((StatoPresenza.InCantiere, "entrato 08:10 · esce 14:35 · BIN 3-MAV1"), (p.Stato, p.Dettaglio));
        }

        [Fact]
        public void SoloUnUscitaAperta_InCantiereDaPrima()
        {
            var p = Presenza(Uscita("700-031", "14:35"));

            Assert.Equal((StatoPresenza.InCantiere, "esce 14:35"), (p.Stato, p.Dettaglio));
        }

        [Fact]
        public void UscitoLaMattinaEAttesoLaSera_InArrivo()
        {
            // Nel foglio la tabella ingressi viene prima: conta l'orario, non l'ordine delle tabelle.
            var p = Presenza(
                Ingresso("700-031", "18:40"),
                Uscita("700-031", "06:00", reale: "06.12"));

            Assert.Equal((StatoPresenza.InArrivo, "previsto 18:40 · uscito 06:12"), (p.Stato, p.Dettaglio));
        }

        [Fact]
        public void Uscito_ConOrarioEDestinazione()
        {
            var p = Presenza(Uscita("700-031", "14:35", reale: "15.02", per: "TSCL"));

            Assert.Equal((StatoPresenza.Uscito, "USCITO", "alle 15:02 · per TSCL"), (p.Stato, p.Titolo, p.Dettaglio));
        }

        [Fact]
        public void DueRigheAperte_ContaLaPiuVicina()
        {
            var arrivaPrima = Presenza(Ingresso("700-031", "09:00"), Uscita("700-031", "14:35"));
            var escePrima = Presenza(Ingresso("700-031", "20:00"), Uscita("700-031", "14:35"));

            Assert.Equal(StatoPresenza.InArrivo, arrivaPrima.Stato);
            Assert.Equal(StatoPresenza.InCantiere, escePrima.Stato);
        }

        [Fact]
        public void IngressoDopoMezzanotte_VieneDopoLaSera()
        {
            // "00:30" in fondo agli ingressi è la notte che chiude la giornata, non il mattino.
            var p = Presenza(Ingresso("700-031", "00:30"), Uscita("700-031", "22:15"));

            Assert.Equal(StatoPresenza.InCantiere, p.Stato);
            Assert.True(PresenzaTreno.Minuti(new TimeOnly(0, 30)) > PresenzaTreno.Minuti(new TimeOnly(22, 15)));
            Assert.True(PresenzaTreno.Minuti(new TimeOnly(4, 10)) < PresenzaTreno.Minuti(new TimeOnly(22, 15)));
        }

        [Fact]
        public void EntratoDopoEssereUscito_InCantiere()
        {
            var p = Presenza(
                Ingresso("700-031", "17:00", reale: "17.20"),
                Uscita("700-031", "06:00", reale: "06.12"));

            Assert.Equal((StatoPresenza.InCantiere, "entrato 17:20"), (p.Stato, p.Dettaglio));
        }

        [Fact]
        public void RigaGrigiaSenzaOrario_Chiusa()
        {
            // Grigio senza orario: entrato, servizio girato o uscito. Il foglio non dice quale.
            var p = Presenza(Ingresso("700-031", "09:00", conclusa: true));

            Assert.Equal((StatoPresenza.Chiuso, "RIGA CHIUSA", "senza orario"), (p.Stato, p.Titolo, p.Dettaglio));
            Assert.Contains("chiusa senza orario (entrato, servizio girato o uscito)", p.Descrizione);
        }

        [Fact]
        public void EntratoConOrarioMaUscitaGrigiaSenzaOrario_NonSiDiceInCantiere()
        {
            // L'uscita grigia potrebbe essere avvenuta dopo l'ingresso: dire "in cantiere" potrebbe essere falso.
            var p = Presenza(
                Ingresso("700-031", "08:00", reale: "08.10"),
                Uscita("700-031", "14:35", conclusa: true));

            Assert.Equal(StatoPresenza.Chiuso, p.Stato);
        }

        [Fact]
        public void UscitoConOrarioEAltraUscitaGrigia_Uscito()
        {
            var p = Presenza(
                Uscita("700-031", "06:00", reale: "06.12"),
                Uscita("700-031", "14:35", conclusa: true, servizio: "9953"));

            Assert.Equal(StatoPresenza.Uscito, p.Stato);
        }

        [Fact]
        public void SfondiNonLeggibili_SenzaOrarioRealeLaRigaResta_Aperta()
        {
            // Conclusa null (PDF senza sfondi): vale solo l'orario reale, come prima dei colori.
            var p = Presenza(Ingresso("700-031", "10:35", conclusa: null) with { Conclusa = null });

            Assert.Equal(StatoPresenza.InArrivo, p.Stato);
        }

        [Fact]
        public void TrenoAssente_NonNelTabulato()
        {
            var p = Presenza(Ingresso("700-032", "10:35"), Ingresso("500-031", "11:00"));

            Assert.Equal((StatoPresenza.NonNelTabulato, "—", "non nel tabulato"), (p.Stato, p.Titolo, p.Dettaglio));
            Assert.Equal("ETR700 31 non compare nel tabulato.", p.Descrizione);
        }

        [Fact]
        public void Descrizione_TutteLeRigheDelTreno()
        {
            var p = Presenza(
                Ingresso("700-031", "08:00", reale: "08.10", binario: "FAP 2") with { Visita = "MC", Note = "lavaggio" },
                Uscita("700-031", "14:35", binario: "3-MAV1", per: "TSCL") with { OrarioPdm = new TimeOnly(13, 25) });

            Assert.Equal(
                "ETR700 31 nel tabulato del 14/03 alle 09:29:\n" +
                "• Ingresso · serv. 9941 · previsto 08:00 · entrato 08:10 · BIN FAP 2 · VIS MC · note: lavaggio\n" +
                "• Uscita · serv. 9951 · prevista 14:35 · PDM 13:25 · BIN 3-MAV1 · per TSCL",
                p.Descrizione);
        }

        [Fact]
        public void EtrMilleIF_NomeConLaFlottaDelColore()
        {
            var treno = new MaterialeRotabile("1000", 84);
            var p = PresenzaTreno.Calcola(Tabulato(Ingresso("1000-084", "10:35", flotta: FlottaTabulato.Etr1000IF)), treno);

            Assert.StartsWith("ETR1000 I-F 84 nel tabulato", p.Descrizione);
        }

        [Theory]
        [InlineData("700", "13", "700", 13)]
        [InlineData("700", " 013 ", "700", 13)]
        [InlineData("500", "36", "500", 36)]
        [InlineData("700", "ETR700 12", "700", 12)]
        [InlineData("700", "ETR 700 12", "700", 12)]
        [InlineData("1000", "1000-084", "1000", 84)]
        [InlineData("1000", "ETR1000-84", "1000", 84)]
        public void DaVerifica_NumeroDelTreno(string flotta, string treno, string attesaFlotta, int atteso) =>
            Assert.Equal(new MaterialeRotabile(attesaFlotta, atteso), MaterialeRotabile.DaVerifica(flotta, treno));

        [Theory]
        [InlineData("500", "Y05")]         // treno speciale, non un numero
        [InlineData("1000", "ETR1000")]    // ETR1000 non risolto dal database
        [InlineData("1000", "ETR1001")]
        [InlineData("700", "")]
        [InlineData("700", null)]
        [InlineData("700", "0")]
        [InlineData("700", "ETR500 12")]   // serie diversa dalla flotta
        [InlineData("700", "500-012")]
        [InlineData("", "12")]
        public void DaVerifica_NonUnTrenoDellaFlotta_Null(string flotta, string? treno) =>
            Assert.Null(MaterialeRotabile.DaVerifica(flotta, treno));

        [Fact]
        public void NomeTreno_ConIFSoloSeIlColoreLoDice()
        {
            Assert.Equal("ETR1000 I-F 84", Ingresso("1000-084", "10:35", flotta: FlottaTabulato.Etr1000IF).NomeTreno);
            Assert.Equal("ETR1000 84", Ingresso("1000-084", "10:35", flotta: FlottaTabulato.Etr1000).NomeTreno);
            Assert.Equal("ETR1000 84", Ingresso("1000-084", "10:35").NomeTreno);
            Assert.Null(Ingresso("", "10:35").NomeTreno);
        }
    }
}
