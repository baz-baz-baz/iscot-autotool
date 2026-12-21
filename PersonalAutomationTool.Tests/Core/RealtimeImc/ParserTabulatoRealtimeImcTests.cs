using System;
using System.Linq;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.RealtimeImc;
using Xunit;

namespace PersonalAutomationTool.Tests.Core.RealtimeImc
{
    /// <summary>
    /// Il parser del tabulato su PDF generati con la stessa impaginazione del file reale
    /// (<see cref="TabulatoPdfFinto"/>): stesse coordinate, stessa griglia, valori inventati.
    /// </summary>
    public sealed class ParserTabulatoRealtimeImcTests
    {
        [Fact]
        public void Ingressi_CampiEStatoDaIngressoReale()
        {
            var contenuto = ParserTabulatoRealtimeImc.Interpreta(TabulatoPdfFinto.Esempio().Crea());

            var ingressi = contenuto.Righe.Where(r => r.Sezione == SezioneTabulato.Ingressi).ToList();
            Assert.Equal(4, ingressi.Count);

            var arrivato = ingressi[0];
            Assert.Equal("9901", arrivato.Servizio);
            Assert.Equal("700-003", arrivato.MaterialeTesto);
            Assert.Equal(new MaterialeRotabile("700", 3), arrivato.Materiale);
            Assert.Equal("ETR700 3", arrivato.Materiale!.Nome);
            Assert.Equal(new TimeOnly(8, 15), arrivato.IngressoPrevisto);
            Assert.Equal(new TimeOnly(8, 31), arrivato.IngressoReale); // "08.31" con il punto
            Assert.Equal("MC", arrivato.Visita);
            Assert.Equal("FAP 2", arrivato.Binario);
            Assert.Equal("verifica pantografo", arrivato.Note);
            Assert.Equal(StatoMovimento.Arrivato, arrivato.Stato);
            Assert.Equal("08.31", arrivato.Celle["IN REAL"]);

            var atteso = ingressi[1];
            Assert.Equal(new MaterialeRotabile("1000", 12), atteso.Materiale);
            Assert.Null(atteso.IngressoReale);
            Assert.Equal(StatoMovimento.InArrivo, atteso.Stato);
            Assert.Equal("↔", atteso.Binario);

            // Materiale senza servizio, e servizio senza materiale: entrambe righe utili.
            Assert.Null(ingressi[2].Servizio);
            Assert.Equal(new MaterialeRotabile("500", 44), ingressi[2].Materiale);
            Assert.Equal("9905", ingressi[3].Servizio);
            Assert.Null(ingressi[3].Materiale);
        }

        [Fact]
        public void Uscite_CampiEStatoDaUscitaReale()
        {
            var contenuto = ParserTabulatoRealtimeImc.Interpreta(TabulatoPdfFinto.Esempio().Crea());

            var uscite = contenuto.Righe.Where(r => !r.InIngresso).ToList();
            Assert.Equal(3, uscite.Count);

            var uscito = uscite[0];
            Assert.Equal(SezioneTabulato.Uscite, uscito.Sezione);
            Assert.Equal(new MaterialeRotabile("700", 6), uscito.Materiale);
            Assert.Equal(new TimeOnly(5, 10), uscito.OrarioPdm);
            Assert.Equal(new TimeOnly(6, 20), uscito.UscitaPrevista);
            Assert.Equal(new TimeOnly(6, 25), uscito.UscitaReale);
            Assert.Equal(new TimeOnly(7, 0), uscito.OrarioCentrale);
            Assert.Equal("PM CO", uscito.Binario);
            Assert.Equal("NACL", uscito.Destinazione);
            Assert.Equal(StatoMovimento.Uscito, uscito.Stato);
            Assert.Null(uscito.IngressoPrevisto);

            var inUscita = uscite[1];
            Assert.Equal("9913", inUscita.Servizio);
            Assert.Null(inUscita.Materiale);
            Assert.Null(inUscita.UscitaReale);
            Assert.Equal(StatoMovimento.InUscita, inUscita.Stato);
            Assert.Equal("da 9901", inUscita.Note);
        }

        [Fact]
        public void Fasce_ApronoTagliDaServizioEUlterioriUscite()
        {
            var contenuto = ParserTabulatoRealtimeImc.Interpreta(TabulatoPdfFinto.Esempio().Crea());

            var taglio = Assert.Single(contenuto.Righe, r => r.Sezione == SezioneTabulato.TagliDaServizio);
            Assert.Equal("-9907", taglio.Servizio);
            Assert.Equal(new TimeOnly(10, 5), taglio.IngressoReale);
            Assert.Equal(StatoMovimento.Arrivato, taglio.Stato);
            Assert.Equal("4-MAV1", taglio.Binario);
            Assert.True(taglio.InIngresso);

            var ulteriore = Assert.Single(contenuto.Righe, r => r.Sezione == SezioneTabulato.UlterioriUscite);
            Assert.Equal("27005", ulteriore.Servizio);
            Assert.Equal(StatoMovimento.InUscita, ulteriore.Stato);
            Assert.False(ulteriore.InIngresso);

            // Le fasce stesse non sono righe né annotazioni.
            Assert.DoesNotContain(contenuto.Righe, r => r.Celle.Values.Any(v => v.Contains("TAGLI") || v.Contains("ULTERIORI")));
            Assert.Empty(contenuto.Annotazioni);
        }

        [Fact]
        public void RigaInformativaACelleUnite_DiventaAnnotazioneSenzaSpezzareIlTesto()
        {
            var pdf = new TabulatoPdfFinto()
                .Uscita("-", "", "", "", "", "-", "", "-", "")
                .UscitaUnita((0, 0, "RPT"), (2, 3, "NO RC"), (4, 5, "11-22-33"), (6, 7, "OBB ADR"), (8, 8, "4-5-6"))
                .Uscita("9921", "500-010", "6:00", "7:10", "", "07:50", "FAP 1", "BACL", "")
                .Crea();

            var contenuto = ParserTabulatoRealtimeImc.Interpreta(pdf);

            // "11-22-33" sta a cavallo fra OUT REAL e C.LE: letto colonna per colonna diventerebbe "11-2 · 2-33".
            Assert.Equal(["RPT · NO RC · 11-22-33 · OBB ADR · 4-5-6"], contenuto.Annotazioni);
            var riga = Assert.Single(contenuto.Righe); // la riga di soli trattini è un segnaposto
            Assert.Equal("9921", riga.Servizio);
        }

        [Fact]
        public void ColoriDelFoglio_SfondoDellaRigaETestoColorato_RiportatiTaliEQuali()
        {
            // Il foglio dice con i colori ciò che il testo non dice (flotte, righe concluse in grigio, evidenze):
            // lo sfondo e il colore del testo sono riportati tali e quali.
            var pdf = new TabulatoPdfFinto()
                .Ingresso("9941", "700-021", "08:00", "08.10", "", "FAP 2", "").ConSfondo("#D9D9D9")
                .Ingresso("9943", "1000-022", "09:00", "", "", "", "").ConSfondo("#9BC2E6")
                .Ingresso("9945", "500-023", "10:00", "", "", "", "")
                .Ingresso("9947", "700-024", "11:00", "", "", "", "").ConSfondo("#FFFFFF")
                .Uscita("9951", "700-025", "13:25", "14:35", "", "15:15", "PM CO", "TSCL", "").ConSfondo("#CCFF99").ConTestoColorato(2, "#FF0000")
                .Uscita("9953", "", "13:45", "14:55", "", "15:35", "", "BACL", "")
                .Crea();

            var righe = ParserTabulatoRealtimeImc.Interpreta(pdf).Righe;

            Assert.Equal(new string?[] { "#D9D9D9", "#9BC2E6", null, null, "#CCFF99", null }, righe.Select(r => r.Sfondo));
            var rosso = Assert.Single(righe[4].TestoColorato);
            Assert.Equal(("PDM", "#FF0000"), (rosso.Key, rosso.Value));
            Assert.All(righe.Where((_, i) => i != 4), r => Assert.Empty(r.TestoColorato));

            // Il colore non cambia la lettura dei dati.
            Assert.Equal(new TimeOnly(13, 25), righe[4].OrarioPdm);
            Assert.Equal(StatoMovimento.Arrivato, righe[0].Stato);
        }

        [Fact]
        public void FlottaDalColore_BiancoVerdeBluRosso()
        {
            // ETR500 bianco, ETR700 verde, ETR1000 blu, ETR1000 I-F rosso. Il rosso distingue un I-F che il codice
            // "1000-NNN" non distingue; il colore dà la flotta anche a una riga senza materiale.
            var pdf = new TabulatoPdfFinto()
                .Ingresso("9941", "500-071", "08:00", "", "", "", "")
                .Ingresso("9943", "700-022", "09:00", "", "", "", "").ConSfondo("#CCFF99")
                .Ingresso("9945", "1000-023", "10:00", "", "", "", "").ConSfondo("#9BC2E6")
                .Ingresso("9947", "1000-084", "11:00", "", "", "", "").ConSfondo("#FF9999")
                .Uscita("9951", "", "13:25", "14:35", "", "15:15", "", "TSCL", "").ConSfondo("#CCFF99")
                .Uscita("9953", "", "13:45", "14:55", "", "15:35", "", "BACL", "")
                .Crea();

            var righe = ParserTabulatoRealtimeImc.Interpreta(pdf).Righe;

            Assert.Equal(new FlottaTabulato?[]
            {
                FlottaTabulato.Etr500, FlottaTabulato.Etr700, FlottaTabulato.Etr1000, FlottaTabulato.Etr1000IF,
                FlottaTabulato.Etr700, FlottaTabulato.Etr500,
            }, righe.Select(r => r.FlottaIndicata));

            // Per VERIFICHE l'I-F resta un "1000", come il suo materiale.
            Assert.Equal("1000", righe[3].Materiale!.Flotta);
            Assert.Equal(righe[3].Materiale!.Flotta, righe[3].FlottaIndicata!.Value.Chiave());
            Assert.Equal("ETR1000 I-F", righe[3].FlottaIndicata!.Value.Nome());
            Assert.Null(righe[4].Materiale);
        }

        [Fact]
        public void FlottaDalColore_GrigioArancioEAltriColori_NessunaFlotta()
        {
            var pdf = new TabulatoPdfFinto()
                .Ingresso("9941", "700-021", "08:00", "08.10", "", "FAP 2", "").ConSfondo("#D9D9D9")
                .Ingresso("9943", "", "09:00", "", "", "", "").ConSfondo("#D9D9D9")
                .Uscita("9951", "", "13:25", "14:35", "", "15:15", "", "TSCL", "").ConSfondo("#F8CBAD")
                // Un verde simile ma non quello del foglio: meglio nessuna flotta che una sbagliata.
                .Uscita("9953", "700-025", "13:45", "14:55", "", "15:35", "", "BACL", "").ConSfondo("#92D050")
                .Crea();

            var righe = ParserTabulatoRealtimeImc.Interpreta(pdf).Righe;

            Assert.Equal(new string?[] { "#D9D9D9", "#D9D9D9", "#F8CBAD", "#92D050" }, righe.Select(r => r.Sfondo));
            Assert.All(righe, r => Assert.Null(r.FlottaIndicata));
        }

        [Fact]
        public void FlottaDalColore_CheContraddiceIlMateriale_ValeIlTesto()
        {
            // Una riga lasciata bianca con un ETR700, una rossa con un ETR500: il codice scritto vince sul colore.
            var pdf = new TabulatoPdfFinto()
                .Ingresso("9941", "700-021", "08:00", "", "", "", "")
                .Ingresso("9943", "500-022", "09:00", "", "", "", "").ConSfondo("#FF9999")
                .Ingresso("9945", "700-023", "10:00", "", "", "", "").ConSfondo("#CCFF99")
                .Crea();

            var righe = ParserTabulatoRealtimeImc.Interpreta(pdf).Righe;

            Assert.Equal(new FlottaTabulato?[] { null, null, FlottaTabulato.Etr700 }, righe.Select(r => r.FlottaIndicata));
            Assert.Equal(["700", "500", "700"], righe.Select(r => r.Materiale!.Flotta));
        }

        [Fact]
        public void FlottaDalColore_PdfSenzaSfondi_IlBiancoNonDiceNulla()
        {
            // Senza alcun riempimento nella pagina (es. un PDF stampato senza sfondi) ogni riga sembrerebbe bianca:
            // dire ETR500 per tutte sarebbe sbagliato, e una riga grigia non si vedrebbe.
            var righe = ParserTabulatoRealtimeImc.Interpreta(TabulatoPdfFinto.Esempio().Crea()).Righe;

            Assert.NotEmpty(righe);
            Assert.All(righe, r => Assert.Null(r.Sfondo));
            Assert.All(righe, r => Assert.Null(r.FlottaIndicata));

            // Resta solo l'orario reale: chi ce l'ha è concluso, per gli altri non si sa.
            Assert.Contains(righe, r => r.Conclusa is null);
            Assert.All(righe, r => Assert.Equal(
                r.Stato is StatoMovimento.Arrivato or StatoMovimento.Uscito ? true : null, r.Conclusa));
        }

        [Fact]
        public void RigaGrigia_Conclusa_AncheSenzaOrarioReale()
        {
            // Grigio: il treno è entrato in cantiere, ha girato il servizio o è già uscito. Il foglio non dice quale,
            // e un servizio girato non ha orario reale.
            var pdf = new TabulatoPdfFinto()
                .Ingresso("9941", "700-021", "08:00", "08.10", "", "FAP 2", "").ConSfondo("#D9D9D9")
                .Ingresso("9943", "1000-022", "09:00", "", "", "", "").ConSfondo("#D9D9D9")
                .Ingresso("9945", "500-023", "10:00", "", "", "", "")
                .Uscita("9951", "700-025", "13:25", "14:35", "", "15:15", "", "TSCL", "").ConSfondo("#CCFF99")
                // Uscito con l'orario scritto ma non ancora ingrigito: conclusa lo stesso.
                .Uscita("9953", "1000-026", "13:45", "14:55", "15.02", "15:35", "", "BACL", "").ConSfondo("#9BC2E6")
                .Uscita("9955", "", "14:05", "15:15", "", "15:55", "", "NACL", "").ConSfondo("#F8CBAD")
                .Crea();

            var righe = ParserTabulatoRealtimeImc.Interpreta(pdf).Righe;

            Assert.Equal(new bool?[] { true, true, false, false, true, false }, righe.Select(r => r.Conclusa));
            // Lo stato resta quello degli orari: la riga grigia senza IN REAL non diventa "Arrivato".
            Assert.Equal(StatoMovimento.InArrivo, righe[1].Stato);
            Assert.Equal(StatoMovimento.Uscito, righe[4].Stato);
            // Il grigio copre il colore della flotta: resta quella del materiale.
            Assert.Null(righe[1].FlottaIndicata);
            Assert.Equal("1000", righe[1].Materiale!.Flotta);
            Assert.Equal(FlottaTabulato.Etr1000, righe[4].FlottaIndicata);
        }

        [Theory]
        [InlineData(FlottaTabulato.Etr500, "500", "ETR500")]
        [InlineData(FlottaTabulato.Etr700, "700", "ETR700")]
        [InlineData(FlottaTabulato.Etr1000, "1000", "ETR1000")]
        [InlineData(FlottaTabulato.Etr1000IF, "1000", "ETR1000 I-F")]
        public void FlottaTabulato_ChiaveDiVerificheENomeDelDatabase(FlottaTabulato flotta, string chiave, string nome)
        {
            Assert.Equal(chiave, flotta.Chiave());
            Assert.Equal(nome, flotta.Nome());
        }

        [Fact]
        public void TestoFuoriDalleTabelle_Ignorato()
        {
            // Schema dei binari a sinistra, con testi alla stessa altezza delle righe, fino a ridosso del bordo
            // della tabella ingressi (lo "STATO" del pannello centrale finisce a un paio di punti dalla griglia).
            var pdf = TabulatoPdfFinto.Esempio()
                .TestoLibero(30, 0, "4")
                .TestoLibero(52, 0, "29")
                .TestoLibero(111, 0, "VA")
                .TestoLibero(160, 0, "lavaggio esterno fatto")
                .TestoLibero(238, 0, "IN LAV")
                .TestoLibero(441, 1, "RICH.")
                .TestoLibero(258, 2, "Visite700")
                .Crea();

            var contenuto = ParserTabulatoRealtimeImc.Interpreta(pdf);

            Assert.Equal(8, contenuto.Righe.Count);
            Assert.Empty(contenuto.Annotazioni);
            Assert.Equal("9901", contenuto.Righe[0].Servizio);
            Assert.Equal("9903", contenuto.Righe[1].Servizio);
            Assert.DoesNotContain(contenuto.Righe, r => r.Celle.Values.Any(v =>
                v.Contains("RICH") || v.Contains("LAV") || v.Contains("Visite") || v.Contains("lavaggio")));
        }

        [Fact]
        public void NotaAllineataASinistra_RestaNellaColonnaNote()
        {
            // Con la griglia il confine BIN|NOTE è la linea a x=564; il punto medio fra le due intestazioni
            // (circa 572) taglierebbe le prime lettere della nota e le metterebbe nel binario.
            var pdf = new TabulatoPdfFinto { NoteASinistra = true }
                .Ingresso("9931", "700-011", "10:00", "", "", "FAP 6", "sostituzione filtri")
                .Crea();

            var riga = Assert.Single(ParserTabulatoRealtimeImc.Interpreta(pdf).Righe);

            Assert.Equal("FAP 6", riga.Binario);
            Assert.Equal("sostituzione filtri", riga.Note);
        }

        [Fact]
        public void IntestazioniAContatto_SeparateDalBordoDellaCella()
        {
            // A corpo 6 "PREV" e "REAL" distano un decimo di punto: senza la griglia sarebbero una parola sola
            // ("PREVREAL") e la tabella degli ingressi sparirebbe per intero.
            var pdf = new TabulatoPdfFinto { CorpoIntestazioni = 6 }
                .Ingresso("9931", "700-011", "10:00", "10.12", "MC", "FAP 6", "")
                .Uscita("9933", "500-020", "5:00", "6:10", "", "06:50", "FAP 1", "SA", "")
                .Crea();

            var contenuto = ParserTabulatoRealtimeImc.Interpreta(pdf);

            Assert.Equal(2, contenuto.Righe.Count);
            Assert.Equal(new TimeOnly(10, 0), contenuto.Righe[0].IngressoPrevisto);
            Assert.Equal(new TimeOnly(10, 12), contenuto.Righe[0].IngressoReale);
            Assert.Equal(StatoMovimento.Arrivato, contenuto.Righe[0].Stato);
            Assert.Equal(StatoMovimento.InUscita, contenuto.Righe[1].Stato);
        }

        [Fact]
        public void ParolaServNeiDati_NonTagliaLaTabella()
        {
            // "serv." in una nota ha la stessa chiave dell'intestazione SERV: solo un SERV sulla riga delle
            // intestazioni può chiudere la tabella precedente, altrimenti la colonna NOTE sparirebbe.
            var pdf = new TabulatoPdfFinto()
                .Ingresso("9935", "700-012", "10:30", "", "", "FAP 3", "serv. soppresso")
                .Ingresso("9937", "500-061", "11:30", "", "", "FAP 4", "ok")
                .Uscita("9939", "1000-005", "5:00", "6:10", "", "06:50", "FAP 1", "SA", "SERV ridotto")
                .Crea();

            var contenuto = ParserTabulatoRealtimeImc.Interpreta(pdf);

            Assert.Equal(3, contenuto.Righe.Count);
            Assert.Equal("serv. soppresso", contenuto.Righe[0].Note);
            Assert.Equal("ok", contenuto.Righe[1].Note);
            Assert.Equal("SERV ridotto", contenuto.Righe[2].Note);
            Assert.Equal("SA", contenuto.Righe[2].Destinazione);
        }

        [Fact]
        public void SenzaGriglia_RipiegaSulleIntestazioni()
        {
            var pdf = new TabulatoPdfFinto { Griglia = false, NoteASinistra = false }
                .Ingresso("9941", "1000-033", "11:00", "11.20", "MC", "3-MAV2", "ok")
                .Uscita("9943", "500-007", "4:30", "5:40", "5.45", "06:20", "FAP 3", "SA", "")
                .Crea();

            var contenuto = ParserTabulatoRealtimeImc.Interpreta(pdf);

            Assert.Equal(2, contenuto.Righe.Count);
            var ingresso = contenuto.Righe[0];
            Assert.Equal(new MaterialeRotabile("1000", 33), ingresso.Materiale);
            Assert.Equal(new TimeOnly(11, 20), ingresso.IngressoReale);
            Assert.Equal("3-MAV2", ingresso.Binario);
            Assert.Equal("ok", ingresso.Note);
            var uscita = contenuto.Righe[1];
            Assert.Equal(new TimeOnly(5, 45), uscita.UscitaReale);
            Assert.Equal(new TimeOnly(6, 20), uscita.OrarioCentrale);
            Assert.Equal("SA", uscita.Destinazione);
        }

        [Fact]
        public void PdfSenzaTabelle_NonRiconosciuto() =>
            Assert.Throws<TabulatoNonRiconosciutoException>(() => ParserTabulatoRealtimeImc.Interpreta(TabulatoPdfFinto.AltroDocumento()));

        [Fact]
        public void TabelleSenzaRighe_TabulatoVuoto_NonErrore()
        {
            // Il tabulato di una giornata senza movimenti: le intestazioni bastano a riconoscerlo.
            var contenuto = ParserTabulatoRealtimeImc.Interpreta(new TabulatoPdfFinto().Crea());

            Assert.Empty(contenuto.Righe);
            Assert.Empty(contenuto.Annotazioni);
        }

        [Fact]
        public void PdfTroncato_ErroreDiLettura_NonNonRiconosciuto()
        {
            byte[] completo = TabulatoPdfFinto.Esempio().Crea();
            byte[] troncato = completo[..(completo.Length / 3)];

            var eccezione = Record.Exception(() => ParserTabulatoRealtimeImc.Interpreta(troncato));

            // Un file a metà scrittura deve poter essere riprovato: o la libreria fallisce, o mancano le tabelle
            // (e il monitor lo rilegge prima di concludere che il formato è sbagliato).
            Assert.NotNull(eccezione);
        }

        [Theory]
        [InlineData("700-031", "700", 31)]
        [InlineData("1000-058", "1000", 58)]
        [InlineData("500-7", "500", 7)]
        [InlineData(" 600 - 006 ", "600", 6)]
        [InlineData("ETR700-019", "700", 19)]
        [InlineData("1000–036", "1000", 36)]
        public void MaterialeRotabile_CodiceDelTabulato(string testo, string flotta, int numero)
        {
            var materiale = MaterialeRotabile.Interpreta(testo);

            Assert.Equal(new MaterialeRotabile(flotta, numero), materiale);
            Assert.Equal($"ETR{flotta} {numero}", materiale!.Nome);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("-")]
        [InlineData("RPT")]
        [InlineData("700")]
        [InlineData("700-000")]
        [InlineData("11-22-3-44-55")]
        [InlineData("700-0001")]
        public void MaterialeRotabile_TestoNonValido(string? testo) =>
            Assert.Null(MaterialeRotabile.Interpreta(testo));

        [Theory]
        [InlineData("08:42", 8, 42)]
        [InlineData("08.58", 8, 58)]
        [InlineData("4:10", 4, 10)]
        [InlineData("4.51", 4, 51)]
        [InlineData("00:30", 0, 30)]
        [InlineData(" 23:59 ", 23, 59)]
        public void Orario_FormatiDelTabulato(string testo, int ore, int minuti) =>
            Assert.Equal(new TimeOnly(ore, minuti), RigaTabulatoRealtimeImc.InterpretaOrario(testo));

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("↔")]
        [InlineData("24:00")]
        [InlineData("10:60")]
        [InlineData("10:5")]
        [InlineData("1035")]
        [InlineData("10:35:00")]
        public void Orario_TestoNonValido(string? testo) =>
            Assert.Null(RigaTabulatoRealtimeImc.InterpretaOrario(testo));
    }
}
