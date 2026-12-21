using System;
using System.Linq;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.RealtimeImc;
using PersonalAutomationTool.Sites.ImcAvMilano.Modules.Verifiche;
using Xunit;
using static PersonalAutomationTool.Tests.Core.RealtimeImc.PresenzaTrenoTests;
using PersonalAutomationTool.Tests.Core.RealtimeImc;

namespace PersonalAutomationTool.Tests.Modules.Verifiche
{
    /// <summary>
    /// Il confronto fra le verifiche aperte e il tabulato: la colonna TABULATO di ogni verifica e gli avvisi per i
    /// treni con verifiche appena entrati in cantiere. Valori inventati.
    /// </summary>
    public sealed class ConfrontoTabulatoVerificheTests
    {
        private static VerificheModel Verifica(string flotta, string treno, string avaria = "porta bloccata") =>
            new() { FleetIdentifier = flotta, Treno = treno, Loco = "", Avaria = avaria };

        // ------------------------------------------------------------------------------------------
        // Colonna TABULATO
        // ------------------------------------------------------------------------------------------

        [Fact]
        public void Presenza_TrenoDellaVerificaCercatoPerFlottaENumero()
        {
            var tabulato = Tabulato(
                Ingresso("700-031", "10:35", binario: "FAP 2"),
                Ingresso("500-031", "08:00", reale: "08.10"));

            var settecento = ConfrontoTabulatoVerifiche.PresenzaDi(Verifica("700", "31"), tabulato);
            var cinquecento = ConfrontoTabulatoVerifiche.PresenzaDi(Verifica("500", "31"), tabulato);
            var mille = ConfrontoTabulatoVerifiche.PresenzaDi(Verifica("1000", "31"), tabulato);

            Assert.Equal(StatoPresenza.InArrivo, settecento!.Stato);
            Assert.Equal(StatoPresenza.InCantiere, cinquecento!.Stato);
            Assert.Equal(StatoPresenza.NonNelTabulato, mille!.Stato);
        }

        [Fact]
        public void Presenza_TrenoNonRiconosciuto_DettoInChiaro()
        {
            var p = ConfrontoTabulatoVerifiche.PresenzaDi(Verifica("1000", "ETR1000"), Tabulato(Ingresso("1000-084", "10:35")));

            Assert.Equal((StatoPresenza.NonConfrontabile, "treno non riconosciuto"), (p!.Stato, p.Dettaglio));
            Assert.Equal("«ETR1000» non è un numero di treno: non si può cercare nel tabulato.", p.Descrizione);
        }

        [Fact]
        public void Presenza_SenzaTabulato_ColonnaVuota()
        {
            var verifica = Verifica("700", "31");
            verifica.PresenzaTabulato = ConfrontoTabulatoVerifiche.PresenzaDi(verifica, Tabulato(Ingresso("700-031", "10:35")));

            ConfrontoTabulatoVerifiche.AssegnaPresenze([verifica], tabulato: null);

            Assert.Null(verifica.PresenzaTabulato);
        }

        [Fact]
        public void AssegnaPresenze_NotificaLaTabella()
        {
            var verifica = Verifica("700", "31");
            string? cambiata = null;
            verifica.PropertyChanged += (_, e) => cambiata = e.PropertyName;

            ConfrontoTabulatoVerifiche.AssegnaPresenze([verifica], Tabulato(Ingresso("700-031", "10:35")));

            Assert.Equal(nameof(VerificheModel.PresenzaTabulato), cambiata);
        }

        [Theory]
        [InlineData(14, false)]
        [InlineData(15, true)]
        public void DescriviTabulato_DiceDiQuandoESeNonEDiOggi(int giorno, bool nonDiOggi)
        {
            var (testo, vecchio) = ConfrontoTabulatoVerifiche.DescriviTabulato(Tabulato(), new DateTime(2026, 3, giorno, 10, 0, 0));

            Assert.Equal(nonDiOggi, vecchio);
            Assert.Equal(nonDiOggi
                    ? "Tabulato REALTIME IMC del 14/03 alle 09:29: non è di oggi, gli stati potrebbero non essere aggiornati."
                    : "Tabulato REALTIME IMC del 14/03 alle 09:29 (letto alle 09:30)",
                testo);
        }

        [Fact]
        public void DescriviTabulato_NonAncoraLetto_SpiegaComeRiempireLaColonna()
        {
            var (testo, vecchio) = ConfrontoTabulatoVerifiche.DescriviTabulato(null, DateTime.Now);

            Assert.False(vecchio);
            Assert.Contains("«REALTIME IMC AV Milano.pdf» è nella cartella LOG & DUMP", testo);
        }

        // ------------------------------------------------------------------------------------------
        // Avvisi all'ingresso
        // ------------------------------------------------------------------------------------------

        [Fact]
        public void Ingresso_DaApertoAChiusoConOrario_SegnalatoConBinarioEVerifiche()
        {
            var prima = Tabulato(Ingresso("700-031", "10:35", binario: "FAP 2"));
            var dopo = Tabulato(Ingresso("700-031", "10:35", reale: "10.41", binario: "FAP 2"));

            var ingresso = Assert.Single(ConfrontoTabulatoVerifiche.IngressiDaSegnalare(prima, dopo,
                [Verifica("700", "31"), Verifica("700", "31", "luci"), Verifica("700", "32")]));

            Assert.Equal("ETR700 31 · entrato alle 10:41 · BIN FAP 2 · 2 verifiche aperte", ingresso.Testo);
        }

        [Fact]
        public void Ingresso_RigaIngrigitaSenzaOrario_SegnalataSenzaInventareLOrario()
        {
            var prima = Tabulato(Ingresso("700-031", "10:35"));
            var dopo = Tabulato(Ingresso("700-031", "10:35", conclusa: true));

            var ingresso = Assert.Single(ConfrontoTabulatoVerifiche.IngressiDaSegnalare(prima, dopo, [Verifica("700", "31")]));

            Assert.Equal("ETR700 31 · ingresso chiuso senza orario (entrato o servizio girato) · 1 verifica aperta", ingresso.Testo);
        }

        [Fact]
        public void Ingresso_MaterialeScrittoSoloAllArrivo_SegnalatoLoStesso()
        {
            // Il servizio e l'orario previsto identificano la riga anche se il materiale prima non c'era.
            var prima = Tabulato(Ingresso("", "10:35"));
            var dopo = Tabulato(Ingresso("700-031", "10:35", reale: "10.41"));

            Assert.Single(ConfrontoTabulatoVerifiche.IngressiDaSegnalare(prima, dopo, [Verifica("700", "31")]));
        }

        [Fact]
        public void Ingresso_TrenoSenzaVerifiche_NienteAvviso()
        {
            var prima = Tabulato(Ingresso("700-031", "10:35"));
            var dopo = Tabulato(Ingresso("700-031", "10:35", reale: "10.41"));

            Assert.Empty(ConfrontoTabulatoVerifiche.IngressiDaSegnalare(prima, dopo, [Verifica("700", "32"), Verifica("500", "31")]));
        }

        [Fact]
        public void Ingresso_GiaChiusoLaPrimaVoltaCheCompare_NienteAvviso()
        {
            // Un tabulato di un altro giorno, o righe aggiunte già chiuse: non sono ingressi visti avvenire.
            var prima = Tabulato(Ingresso("500-040", "07:00", servizio: "9931"));
            var dopo = Tabulato(Ingresso("700-031", "08:00", reale: "08.10"));

            Assert.Empty(ConfrontoTabulatoVerifiche.IngressiDaSegnalare(prima, dopo, [Verifica("700", "31")]));
        }

        [Fact]
        public void Ingresso_GiaChiusoPrima_NienteAvviso()
        {
            var prima = Tabulato(Ingresso("700-031", "10:35", reale: "10.41"));
            var dopo = Tabulato(Ingresso("700-031", "10:35", reale: "10.41") with { Note = "nota aggiunta" });

            Assert.Empty(ConfrontoTabulatoVerifiche.IngressiDaSegnalare(prima, dopo, [Verifica("700", "31")]));
        }

        [Fact]
        public void Uscita_NonEUnIngresso_NienteAvviso()
        {
            var prima = Tabulato(Uscita("700-031", "14:35"));
            var dopo = Tabulato(Uscita("700-031", "14:35", reale: "14.40"));

            Assert.Empty(ConfrontoTabulatoVerifiche.IngressiDaSegnalare(prima, dopo, [Verifica("700", "31")]));
        }

        [Fact]
        public void Ingresso_StessaChiaveNelleLetture_PerNonSegnalarloDueVolte()
        {
            var prima = Tabulato(Ingresso("700-031", "10:35"));
            var chiusoConOrario = Tabulato(Ingresso("700-031", "10:35", reale: "10.41"));
            var chiusoGrigio = Tabulato(Ingresso("700-031", "10:35", conclusa: true));

            var a = Assert.Single(ConfrontoTabulatoVerifiche.IngressiDaSegnalare(prima, chiusoConOrario, [Verifica("700", "31")]));
            var b = Assert.Single(ConfrontoTabulatoVerifiche.IngressiDaSegnalare(prima, chiusoGrigio, [Verifica("700", "31")]));

            Assert.Equal(a.Chiave, b.Chiave);
        }

        [Fact]
        public void Ingresso_StessoServizioIlGiornoDopo_SegnalatoDiNuovo()
        {
            // Con l'app sempre aperta: il servizio si ripete ogni giorno con lo stesso numero e lo stesso orario
            // previsto. L'ingresso di domani non è quello di oggi già segnalato.
            var ieriAperto = Tabulato(Ingresso("700-031", "10:35"));
            var ieriEntrato = Tabulato(Ingresso("700-031", "10:35", reale: "10.41"));
            var oggiAperto = DelGiorno(Tabulato(Ingresso("700-031", "10:35")), ieriAperto.UltimaModificaFile.AddDays(1));
            var oggiEntrato = DelGiorno(Tabulato(Ingresso("700-031", "10:35", reale: "10.52")), ieriAperto.UltimaModificaFile.AddDays(1));

            var ieri = Assert.Single(ConfrontoTabulatoVerifiche.IngressiDaSegnalare(ieriAperto, ieriEntrato, [Verifica("700", "31")]));
            // Il primo tabulato del giorno dopo, con la riga di nuovo aperta, non è un ingresso.
            Assert.Empty(ConfrontoTabulatoVerifiche.IngressiDaSegnalare(ieriEntrato, oggiAperto, [Verifica("700", "31")]));
            var oggi = Assert.Single(ConfrontoTabulatoVerifiche.IngressiDaSegnalare(oggiAperto, oggiEntrato, [Verifica("700", "31")]));

            Assert.NotEqual(ieri.Chiave, oggi.Chiave);
        }

        private static TabulatoRealtimeImc DelGiorno(TabulatoRealtimeImc tabulato, DateTime ultimaModifica) => new()
        {
            NomeFile = tabulato.NomeFile,
            Impronta = tabulato.Impronta,
            UltimaModificaFile = ultimaModifica,
            LettoAlle = new DateTimeOffset(ultimaModifica.AddSeconds(2), TimeSpan.FromHours(1)),
            Righe = tabulato.Righe,
            Annotazioni = tabulato.Annotazioni,
        };

        [Fact]
        public void Ingresso_EtrMilleIF_ConIlNomeCompleto()
        {
            var prima = Tabulato(Ingresso("1000-084", "10:35", flotta: FlottaTabulato.Etr1000IF));
            var dopo = Tabulato(Ingresso("1000-084", "10:35", reale: "10.41", flotta: FlottaTabulato.Etr1000IF));

            var ingresso = Assert.Single(ConfrontoTabulatoVerifiche.IngressiDaSegnalare(prima, dopo, [Verifica("1000", "84")]));

            Assert.StartsWith("ETR1000 I-F 84 · entrato alle 10:41", ingresso.Testo);
        }

        [Fact]
        public void Notifica_UnTrenoOPiu_TitoloETestoNeiLimitiDiWindows()
        {
            var uno = new TreniConVerificheEntrati([new IngressoTrenoConVerifiche("ETR700 31", new TimeOnly(10, 41), "FAP 2", 1, "a")]);
            Assert.Equal("ETR700 31 con verifiche è entrato in cantiere", uno.Titolo);
            Assert.Equal("ETR700 31 · entrato alle 10:41 · BIN FAP 2 · 1 verifica aperta", uno.Testo);

            var molti = new TreniConVerificheEntrati(Enumerable.Range(1, 9)
                .Select(i => new IngressoTrenoConVerifiche($"ETR700 {i}", new TimeOnly(10, i), "FAP 2", 2, i.ToString()))
                .ToList());
            Assert.Equal("9 treni con verifiche entrati in cantiere", molti.Titolo);
            Assert.True(molti.Testo.Length <= VerificheVariazioni.MaxTesto);
            Assert.EndsWith("…", molti.Testo);
        }
    }
}
