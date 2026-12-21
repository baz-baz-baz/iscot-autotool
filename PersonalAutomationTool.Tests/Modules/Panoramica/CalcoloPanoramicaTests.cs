using System;
using System.Collections.Generic;
using System.Linq;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.Profilo;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.RealtimeImc;
using PersonalAutomationTool.Sites.ImcAvMilano.Modules.Panoramica;
using Xunit;
using static PersonalAutomationTool.Tests.Core.RealtimeImc.PresenzaTrenoTests;
using PersonalAutomationTool.Tests.Core.RealtimeImc;

namespace PersonalAutomationTool.Tests.Modules.Panoramica
{
    /// <summary>I conti della Panoramica: saluto, età, indicatori, ordine di "Da fare adesso", treni del tabulato.</summary>
    public sealed class CalcoloPanoramicaTests
    {
        private static readonly ProfiloUtente Mario = new("Mario", "Rossi");
        private static readonly DateTime Lunedi = new(2026, 12, 14, 9, 30, 0);

        [Theory]
        [InlineData(4, "Buon lavoro, Mario")]
        [InlineData(5, "Buongiorno, Mario")]
        [InlineData(12, "Buongiorno, Mario")]
        [InlineData(13, "Buon pomeriggio, Mario")]
        [InlineData(18, "Buonasera, Mario")]
        [InlineData(23, "Buonasera, Mario")]
        public void Saluto_SecondoLOra(int ora, string atteso)
        {
            Assert.Equal(atteso, CalcoloPanoramica.Saluto(Lunedi.Date.AddHours(ora), Mario));
        }

        [Fact]
        public void Saluto_SenzaProfiloSoloIlSaluto_ConIlSoloCognomeIlCognome()
        {
            Assert.Equal("Buongiorno", CalcoloPanoramica.Saluto(Lunedi, ProfiloUtente.Vuoto));
            Assert.Equal("Buongiorno, Rossi", CalcoloPanoramica.Saluto(Lunedi, new ProfiloUtente("", "Rossi")));
        }

        [Fact]
        public void DataEstesa_InItalianoMaiuscolo()
        {
            Assert.Equal("LUNEDÌ 14 DICEMBRE 2026", CalcoloPanoramica.DataEstesa(Lunedi));
        }

        [Theory]
        [InlineData(0, "Oggi", Tono.Neutro)]
        [InlineData(1, "Da ieri", Tono.Neutro)]
        [InlineData(7, "7 giorni", Tono.Neutro)]
        [InlineData(8, "8 giorni", Tono.Attenzione)]
        [InlineData(14, "14 giorni", Tono.Attenzione)]
        [InlineData(15, "15 giorni", Tono.Pericolo)]
        public void Eta_TestoEColore(int giorni, string testo, Tono tono)
        {
            Assert.Equal((testo, tono), (CalcoloPanoramica.Eta(giorni), CalcoloPanoramica.TonoEta(giorni)));
        }

        private static InterventoInSospeso Intervento(string nome, int giorni, AvanzamentoIntervento? avanzamento = null) =>
            new(nome, @"C:\LOG & DUMP\" + nome, "01/12/2026", giorni, avanzamento);

        [Fact]
        public void IndicatoreInterventi_ContaQuelliOltreSetteGiorni()
        {
            var interventi = new[] { Intervento("ETR700 1", 3), Intervento("ETR700 2", 9), Intervento("ETR700 3", 20) };

            Assert.Equal(new Indicatore(3, "2 in sospeso da oltre 7 giorni", Tono.Attenzione), CalcoloPanoramica.Interventi(interventi, false));
            Assert.Equal(new Indicatore(1, "Nessuno in sospeso da oltre 7 giorni", Tono.Neutro), CalcoloPanoramica.Interventi([Intervento("ETR700 1", 3)], false));
            Assert.Equal(Tono.Pericolo, CalcoloPanoramica.Interventi(interventi, true).Tono);
        }

        [Fact]
        public void IndicatoreVerifiche_NovitàDallUltimoControllo()
        {
            Assert.Equal(new Indicatore(12, "Nessuna novità dall'ultimo controllo", Tono.Neutro), CalcoloPanoramica.Verifiche(12, 0));
            Assert.Equal(new Indicatore(12, "1 nuova dall'ultimo controllo", Tono.Info), CalcoloPanoramica.Verifiche(12, 1));
            Assert.Equal(new Indicatore(12, "3 nuove dall'ultimo controllo", Tono.Info), CalcoloPanoramica.Verifiche(12, 3));
        }

        [Fact]
        public void IndicatoreZip_AvvisaSeCeDaInviareMaLaReteNonÈConfigurata()
        {
            Assert.Equal(Tono.Attenzione, CalcoloPanoramica.Zip(2, false).Tono);
            Assert.Equal(Tono.Neutro, CalcoloPanoramica.Zip(0, false).Tono);
            Assert.Equal(new Indicatore(2, "Connessione configurata", Tono.Neutro), CalcoloPanoramica.Zip(2, true));
        }

        // ---------------- Treni del tabulato ----------------

        /// <summary>Tabulato del 14/03/2026 (vedi <see cref="PresenzaTrenoTests.Tabulato"/>).</summary>
        private static readonly DateTime GiornoTabulato = new(2026, 3, 14, 10, 0, 0);

        private static TabulatoRealtimeImc TabulatoDiProva() => Tabulato(
            Ingresso("700-031", "08:00", reale: "08.10", binario: "FAP 2"),   // in cantiere, con verifiche
            Ingresso("700-040", "11:00"),                                     // in arrivo, senza verifiche
            Ingresso("700-012", "07:00", reale: "07.05"),                     // in cantiere, senza verifiche
            Ingresso("500-023", "12:00"),                                     // in arrivo, con verifiche
            Uscita("700-050", "06:00", reale: "06.10", per: "TSCL"),          // uscito, senza verifiche: non mostrato
            Uscita("700-051", "06:30", reale: "06.40"));                      // uscito, con verifiche: mostrato

        private static readonly VerificaAperta[] Verifiche =
        [
            new("700", "31"), new("700", "31"), new("500", "ETR500 23"), new("700", "51"), new("1000", "Y05"),
        ];

        [Fact]
        public void Treni_PrimaConVerifichePoiPerStato_UscitiSoloSeConVerifiche()
        {
            var treni = CalcoloPanoramica.Treni(TabulatoDiProva(), Verifiche);

            Assert.Equal(
                ["ETR700 31", "ETR500 23", "ETR700 51", "ETR700 12", "ETR700 40"],
                treni.Select(t => t.Treno));
            Assert.Equal([2, 1, 1, 0, 0], treni.Select(t => t.Verifiche));
            Assert.Equal("IN CANTIERE", treni[0].Titolo);
            Assert.Equal("entrato 08:10 · BIN FAP 2", treni[0].Dettaglio);
            Assert.Equal(StatoPresenza.Uscito, treni[2].Stato);
        }

        [Fact]
        public void Treni_SenzaTabulatoNessuno()
        {
            Assert.Empty(CalcoloPanoramica.Treni(null, Verifiche));
        }

        [Fact]
        public void IndicatoreTreni_InCantiereConVerifiche_InArrivoSotto()
        {
            var tabulato = TabulatoDiProva();
            var treni = CalcoloPanoramica.Treni(tabulato, Verifiche);

            Assert.Equal(new Indicatore(1, "1 in arrivo", Tono.Neutro),
                CalcoloPanoramica.TreniConVerifiche(treni, tabulato.UltimaModificaFile, GiornoTabulato));
            Assert.Equal(new Indicatore(1, "Tabulato del 14/03, non di oggi", Tono.Attenzione),
                CalcoloPanoramica.TreniConVerifiche(treni, tabulato.UltimaModificaFile, GiornoTabulato.AddDays(1)));
            Assert.Equal(new Indicatore(0, "Tabulato REALTIME assente", Tono.Neutro),
                CalcoloPanoramica.TreniConVerifiche([], null, GiornoTabulato));
        }

        // ---------------- Da fare adesso ----------------

        private static AvanzamentoIntervento SoloCartelle() => AvanzamentoIntervento.Calcola(
            new ContenutoCartellaMadre(["SR1 LOG ETR700 1 SW 010126 Rossi"], []), new HashSet<string>());

        private static StatoPanoramica Stato() => new()
        {
            Adesso = GiornoTabulato,
            LogDumpNonRaggiungibile = false,
            ProfiloMancante = false,
            Interventi = [],
            Treni = [],
            DataTabulato = GiornoTabulato,
            ConsegneDaAggiornare = false,
            ZipDaInviare = 0,
            ReteConfigurata = true,
        };

        [Fact]
        public void DaFare_NienteQuandoVaTuttoBene()
        {
            Assert.Empty(CalcoloPanoramica.DaFare(Stato()));
        }

        [Fact]
        public void DaFare_InOrdineDiUrgenza()
        {
            var tabulato = TabulatoDiProva();
            var stato = Stato() with
            {
                LogDumpNonRaggiungibile = true,
                ProfiloMancante = true,
                Interventi = [Intervento("ETR700 9", 9), Intervento("ETR700 3", 3), Intervento("ETR700 20", 20, SoloCartelle())],
                Treni = CalcoloPanoramica.Treni(tabulato, Verifiche),
                DataTabulato = tabulato.UltimaModificaFile.AddDays(-1),
                ConsegneDaAggiornare = true,
                ZipDaInviare = 2,
                ReteConfigurata = false,
            };

            var voci = CalcoloPanoramica.DaFare(stato);

            Assert.Equal(
            [
                (Tono.Pericolo, AzionePanoramica.Impostazioni),       // LOG & DUMP non raggiungibile
                (Tono.Pericolo, AzionePanoramica.ApriIntervento),     // fermo da 20 giorni
                (Tono.Info, AzionePanoramica.Verifiche),              // ETR700 31 in cantiere con verifiche
                (Tono.Attenzione, AzionePanoramica.Verifiche),        // tabulato non di oggi
                (Tono.Attenzione, AzionePanoramica.PassaggioConsegne),
                (Tono.Attenzione, AzionePanoramica.ApriIntervento),   // fermo da 9 giorni
                (Tono.Attenzione, AzionePanoramica.Impostazioni),     // ZIP da inviare senza connessione
                (Tono.Info, AzionePanoramica.Profilo),
            ], voci.Select(v => (v.Tono, v.Azione)));

            Assert.Equal("ETR700 20 è in sospeso da 20 giorni", voci[1].Titolo);
            Assert.Equal(@"C:\LOG & DUMP\ETR700 20", voci[1].Argomento);
            Assert.Equal("Da fare: salvare e rinominare i PDF, compilare l'email, creare gli ZIP, inviare in rete", voci[1].Dettaglio);
            Assert.Equal("ETR700 31 con verifiche è in cantiere", voci[2].Titolo);
            Assert.Equal("entrato 08:10 · BIN FAP 2 · 2 verifiche aperte", voci[2].Dettaglio);
            Assert.Equal("Cartella del 01/12/2026", voci[5].Dettaglio); // avanzamento non ancora letto
        }

        [Fact]
        public void CosaManca_InterventoCompletoSuggerisceDiEliminare()
        {
            var completo = AvanzamentoIntervento.Calcola(
                new ContenutoCartellaMadre(["SR1 LOG ETR700 1 SW 010126 Rossi"],
                    ["FL SR1 ETR700 1 IMC AV Milano 010126 Rossi.pdf", "info_ticket.json", "SR1 LOG ETR700 1 SW 010126 Rossi.zip"]),
                new HashSet<string> { "SR1 LOG ETR700 1 SW 010126 Rossi.zip" });

            Assert.StartsWith("Tutti i passi risultano fatti", CalcoloPanoramica.CosaManca(Intervento("ETR700 1", 9, completo), tutto: false));
            Assert.Equal("Prossimo passo: salvare e rinominare i PDF", CalcoloPanoramica.CosaManca(Intervento("ETR700 1", 9, SoloCartelle()), tutto: false));
        }
    }
}
