using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PersonalAutomationTool.Sites.ImcFiorenza;
using PersonalAutomationTool.Sites.ImcFiorenza.Documenti;
using PersonalAutomationTool.Sites.ImcFiorenza.Interventi;
using PersonalAutomationTool.Sites.ImcFiorenza.Strumenti;
using PersonalAutomationTool.Tests.Siti.ImcFiorenza.Interventi;
using Xunit;

namespace PersonalAutomationTool.Tests.Siti.ImcFiorenza.Documenti
{
    /// <summary>Dai dati di un intervento ai campi dei tre documenti.</summary>
    public sealed class PrecompilazioneTests : IDisposable
    {
        private static readonly Sostituzione Piastra = new("PIASTRA PNEUMATICA N", "2/563062", "111", "222", "3");
        private readonly DirectoryInfo _sito = Directory.CreateTempSubdirectory("PatTests_precompila_");

        public void Dispose()
        {
            try { _sito.Delete(recursive: true); } catch (IOException) { }
        }

        private static Intervento DueCabine() => InterventoDiProva.Crea("1", "2") is var i
            ? i with { Lavori = [i.Lavori[0] with { Sostituzioni = [Piastra] }, i.Lavori[1] with { Sostituzioni = [Piastra with { SerialRimosso = "333" }] }] } : i;

        /// <summary>Un campo scritto con una chiave che il modulo non ha non comparirebbe da nessuna parte, senza un errore.</summary>
        [Fact]
        public void OgniCampo_EsisteNelModulo()
        {
            var i = DueCabine();
            string[] foglio = [.. FoglioLavoro.Schema.Celle.Select(c => c.Id), .. FoglioLavoro.Schema.Menu.Keys];

            foreach (string software in new[] { "ELO 00.00.0009", "STB 08.00.0015", "" })
            {
                var con = i with { Lavori = [.. i.Lavori.Select(l => l with { Software = software })] };
                Assert.Empty(Precompilazione.Foglio(con, con.Lavori, "Verdi Mario").Keys.Except(foglio));
            }
            foreach (string tipo in new[] { "ETR421", "ETR521", "ETR521-S1" })
                Assert.Empty(Precompilazione.Ddc(i with { Tipo = tipo }, i.Lavori).Keys.Except(DichiarazioneConformita.Campi.Select(c => c.Id)));
            Assert.Empty(Precompilazione.Nc(i, i.Lavori[0], 0).Keys.Except(NcManuale.Schema.Celle.Select(c => c.Id)));
        }

        [Fact]
        public void Foglio_UnTrenoConDueCabine()
        {
            var i = DueCabine();
            var campi = Precompilazione.Foglio(i, i.Lavori, "Verdi Mario");

            Assert.Equal("TK Cab 1 = 1250031\nTK Cab 2 = 1250032", campi["J2"]);
            Assert.Equal("ETR522 (521-S1) - 017 - Cab1 & Cab2", campi["D10"]);
            Assert.Equal(("IMC Fiorenza", "MAN. CORRETTIVA", "18/12/2026 - 08:27", "ELO ERTMS SCMT"), (campi["H13"], campi["H18"], campi["K18"], campi["B18"]));
            Assert.Equal("Avviso N°=100001234567 Eseguire ADR", campi["B21"]); // lo stesso avviso per due cabine si scrive una volta
            Assert.Equal("100001234567", campi["E24"]);
            Assert.Equal(("21/12/2026", "22/12/2026", "2", "2 H - 45 M"), (campi["G28"], campi["I28"], campi["K28"], campi["K30"])); // passata la mezzanotte: due giorni
            Assert.Equal("ISCOT - Verdi Mario", campi["G31"]);
            Assert.Equal(("Piastra Pneumatica N", "2/563062", "111", "2/563062", "222", "3"), (campi["B40"], campi["D40"], campi["F40"], campi["H40"], campi["J40"], campi["L40"]));
            Assert.Equal("333", campi["F41"]);
            Assert.False(campi.ContainsKey("H10")); // per ELO il manuale è già nel modello

            var diGiorno = i with { OraInizio = "9:00", OraFine = "11:00" };
            Assert.Equal(("21/12/2026", "1"), (Precompilazione.Foglio(diGiorno, i.Lavori, "")["I28"], Precompilazione.Foglio(diGiorno, i.Lavori, "")["K28"]));
        }

        /// <summary>Due piastre nella stessa cabina: un Report con due righe, e una NC per piastra con il suo ticket.</summary>
        [Fact]
        public void DueApparatiNellaStessaCabina_DueNc()
        {
            var i = InterventoDiProva.Crea("1");
            i = i with { Lavori = [i.Lavori[0] with { Sostituzioni = [Piastra, Piastra with { Apparato = "PIASTRA PNEUMATICA R", SerialRimosso = "333", Ticket = "1250099" }, Piastra with { Apparato = "BTM STPS", Ticket = "1250099" }] }] };

            var campi = Precompilazione.Foglio(i, i.Lavori, "");
            Assert.Equal(("TK Cab 1 = 1250031", "Piastra Pneumatica N", "Piastra Pneumatica R", "BTM STPS"), (campi["J2"], campi["B40"], campi["B41"], campi["B42"]));
            Assert.Equal(("1250031", "1250099", "PIASTRA PNEUMATICA R", "333"), (Precompilazione.Nc(i, i.Lavori[0], 0)["D3"], Precompilazione.Nc(i, i.Lavori[0], 1)["D3"], Precompilazione.Nc(i, i.Lavori[0], 1)["B11"], Precompilazione.Nc(i, i.Lavori[0], 1)["D11"]));

            var nc = DocumentiIntervento.Previsti(i, new ProfiloFiorenza()).Skip(2).ToList();
            Assert.Equal(["NC Cab1 SR1250031", "NC Cab1 SR1250099", "NC Cab1 SR1250099 n.2"], nc.Select(d => d.Nome));
            Assert.Equal(["nc/17/1", "nc/17/1/2", "nc/17/1/3"], nc.Select(d => d.Chiave));
            Assert.Equal(3, nc.Select(d => d.File.Single()).Distinct().Count());

            var quattro = i.Con(i.Lavori[0], l => l with { Sostituzioni = [.. l.Sostituzioni, Piastra] });
            Assert.False(Precompilazione.Foglio(quattro, quattro.Lavori, "").ContainsKey("B43")); // il modulo ha tre righe: lo si dice
            Assert.Contains(CatenaIntervento.Vuoti(quattro), v => v.Contains("dopo il 3°"));
            Assert.DoesNotContain(CatenaIntervento.Vuoti(i), v => v.Contains("dopo il 3°"));
        }

        /// <summary>Il manutentore si scrive una volta: il prossimo intervento dello stesso tecnico ce l'ha già. Strumenti e note no: sono di quell'intervento.</summary>
        [Fact]
        public async Task Abituali_DallUltimoFoglioDelloStessoTecnico()
        {
            var archivio = new ArchivioInterventi(_sito.FullName, new PersonalAutomationTool.Shell.Infrastruttura.EventBus(a => a()), (_, _) => { });
            var primo = InterventoDiProva.Crea("1");
            primo = archivio.Aggiungi(primo with { Lavori = [primo.Lavori[0] with { Sostituzioni = [Piastra] }] });
            Assert.Contains(CatenaIntervento.Vuoti(primo), v => v.StartsWith("gli strumenti", StringComparison.Ordinal));
            primo = archivio.Modifica(primo.Id, i => i with { Correzioni = new Dictionary<string, IReadOnlyDictionary<string, string>>
            {
                ["report/17"] = new Dictionary<string, string> { ["D13"] = "ISCOT Verdi Mario", ["C45"] = "Chiave", ["G45"] = "123", ["K45"] = "31/12/26", ["B49"] = "nota di quel giorno", ["C46"] = " " },
            } })!;
            Assert.DoesNotContain(CatenaIntervento.Vuoti(primo), v => v.StartsWith("gli strumenti", StringComparison.Ordinal));

            Intervento Nuovo(DateTime giorno, string tecnico, params Sostituzione[] sostituzioni) => InterventoDiProva.Crea("2") is var i
                ? archivio.Aggiungi(i with { Id = Guid.NewGuid().ToString("N"), Giorno = giorno, Tecnico = tecnico, Lavori = [i.Lavori[0] with { Sostituzioni = sostituzioni }] }) : i;
            static IReadOnlyDictionary<string, string> Report(Intervento i) => DocumentiIntervento.Previsti(i, new ProfiloFiorenza())[0].Dati;

            var dopo = Nuovo(primo.Giorno.AddDays(2), primo.Tecnico, Piastra);
            Assert.Equal("ISCOT Verdi Mario", Report(dopo)["D13"]);
            Assert.All(new[] { "C45", "G45", "K45", "B49" }, c => Assert.False(Report(dopo).ContainsKey(c)));
            Assert.Empty(dopo.Correzioni);
            Assert.Contains(CatenaIntervento.Vuoti(dopo), v => v.StartsWith("gli strumenti", StringComparison.Ordinal));

            Assert.Empty(Nuovo(primo.Giorno, "Bianchi A", Piastra).Abituali); // un collega ha i suoi
            await archivio.FermaAsync();
        }

        /// <summary>Gli strumenti scelti con un clic vanno nelle due righe del modulo; dal terzo in poi nelle «Note aggiuntive», uno per riga e senza voci vuote.</summary>
        [Fact]
        public void Strumenti_NelFoglioDiLavoro()
        {
            Strumento Uno(string nome, string seriale) => new(0, nome, seriale, new DateOnly(2027, 7, 16), "");
            var i = InterventoDiProva.Crea("1");
            i = i with { Lavori = [i.Lavori[0] with { Sostituzioni = [Piastra] }], Strumenti = [Uno("Chiave", "A1"), Uno("Generatore", "B2")] };
            var foglio = Precompilazione.Foglio(i, i.Lavori, "");
            Assert.Equal(("Chiave", "A1", "Generatore", "B2"), (foglio["C45"], foglio["G45"], foglio["C46"], foglio["G46"]));
            Assert.Contains("27", foglio["K45"]);
            Assert.False(foglio.ContainsKey("B49")); // con due strumenti le note restano com'erano, e un documento già fatto non si rifà
            Assert.DoesNotContain(CatenaIntervento.Vuoti(i), v => v.Contains("strumenti"));

            i = i with { Strumenti = [.. i.Strumenti, Uno("Tester", "C3"), Uno("Multimetro", "") with { Scadenza = null }] };
            Assert.Equal($"Strumento 3: Tester - Numero di serie: C3 - Data scadenza: {i.Strumenti[2].TestoScadenza}\nStrumento 4: Multimetro", Precompilazione.Foglio(i, i.Lavori, "")["B49"]);
            Assert.DoesNotContain(CatenaIntervento.Vuoti(i), v => v.Contains("strumenti"));

            // Le note scritte a mano vincono: se non li nominano, lo si dice.
            Intervento ConNote(string note) => i with { Correzioni = new Dictionary<string, IReadOnlyDictionary<string, string>> { [DocumentiIntervento.ChiaveReport(i.Lavori[0])] = new Dictionary<string, string> { ["B49"] = note } } };
            Assert.Contains(CatenaIntervento.Vuoti(ConNote("nota di quel giorno")), v => v.Contains("gli strumenti dopo il 2°"));
            Assert.DoesNotContain(CatenaIntervento.Vuoti(ConNote("usati anche tester c3 e multimetro")), v => v.Contains("strumenti"));
        }

        /// <summary>Tolto un apparato, le correzioni scritte nella NC di un altro restano alla sua.</summary>
        [Fact]
        public void SenzaSostituzione_LeCorrezioniSeguonoLaLoroNc()
        {
            var i = InterventoDiProva.Crea("1");
            IReadOnlyDictionary<string, string> Nota(string testo) => new Dictionary<string, string> { ["F1"] = testo };
            i = i with
            {
                Lavori = [i.Lavori[0] with { Sostituzioni = [Piastra, Piastra with { Revisione = "b" }, Piastra with { Revisione = "c" }] }],
                Correzioni = new Dictionary<string, IReadOnlyDictionary<string, string>> { ["nc/17/1"] = Nota("a"), ["nc/17/1/2"] = Nota("b"), ["nc/17/1/3"] = Nota("c"), ["report/17"] = Nota("r") },
            };

            var senza = i.SenzaSostituzione(i.Lavori[0], 1);
            Assert.Equal(["3", "c"], senza.Lavori[0].Sostituzioni.Select(s => s.Revisione));
            Assert.Equal(["nc/17/1/2=c", "nc/17/1=a", "report/17=r"], senza.Correzioni.Select(c => $"{c.Key}={c.Value["F1"]}").Order(StringComparer.Ordinal));

            // Tolta la spunta non ne resta traccia: né NC, né righe dei componenti aggiunte a mano nel foglio di lavoro. La nota sì.
            var conRiga = i with { Correzioni = new Dictionary<string, IReadOnlyDictionary<string, string>>(i.Correzioni) { ["report/17"] = new Dictionary<string, string> { ["F1"] = "r", ["B41"] = "BTM", ["J41"] = "9" }, ["ddc/17"] = Nota("d") } };
            var nessuna = conRiga.SenzaSostituzioni();
            Assert.Empty(nessuna.Lavori[0].Sostituzioni);
            Assert.Equal(["ddc/17=F1", "report/17=F1"], nessuna.Correzioni.Select(c => $"{c.Key}={string.Join(',', c.Value.Keys)}").Order(StringComparer.Ordinal));
            Assert.DoesNotContain(DocumentiIntervento.Previsti(nessuna, new ProfiloFiorenza()), d => d.Pagina == ImcFiorenzaSiteModule.ChiaveNc);
            Assert.False(Precompilazione.Foglio(nessuna, nessuna.Lavori, "").ContainsKey("B40"));
        }

        /// <summary>«ELO SCMT» solo per lo 0009. Un software che non si conosce lascia il menu vuoto, non la voce con cui parte il modello.</summary>
        [Theory]
        [InlineData("ELO 00.00.0009", "ELO SCMT")]
        [InlineData(" elo 00.00.0009 ", "ELO SCMT")]
        [InlineData("ELO_ERTMS_BL3_02.02.B06 CR2", "ELO ERTMS SCMT")]
        [InlineData("STB 08.00.0015", "SCMT")]
        [InlineData("ELO 00.00.0011", "")]
        [InlineData("08.00.0015", "")]
        [InlineData("", "")]
        public void Foglio_SottosistemaDalSoftware(string software, string atteso)
        {
            var i = InterventoDiProva.Crea("1");
            Assert.Equal(atteso, Precompilazione.Foglio(i, [i.Lavori[0] with { Software = software }], "")["B18"]);
        }

        [Fact]
        public void Foglio_Stb_HaIlSuoManuale()
        {
            var i = InterventoDiProva.Crea("1") with { Tipo = "ETR521" };
            var campi = Precompilazione.Foglio(i, [i.Lavori[0] with { Software = "STB 08.00.0015" }], "");
            Assert.Equal(("SCMT", "SSB STB ROCK MANUALE", "2.01"), (campi["B18"], campi["H10"], campi["K10"]));
            Assert.False(campi.ContainsKey("G31"));
        }

        [Theory]
        [InlineData("ETR421", "etr421", "pdm421522")]
        [InlineData("ETR521", "etr521", "pdm521")]
        [InlineData("ETR521-S1", "etr522", "pdm421522")]
        public void Ddc_LeCaselleDellaSuaFlotta(string tipo, string progetto, string pdm)
        {
            var i = InterventoDiProva.Crea("2") with { Tipo = tipo };
            var campi = Precompilazione.Ddc(i, i.Lavori);

            Assert.Equal(new[] { "loco1ok", pdm, progetto }.Order(StringComparer.Ordinal), campi.Where(c => c.Value == CampoDocumento.Spuntata).Select(c => c.Key).Order(StringComparer.Ordinal));
            Assert.Equal(("017", "DM2", "21", "12", "2026", "Verdi M"), (campi["convoglio"], campi["loco1"], campi["giorno"], campi["mese"], campi["anno"], campi["referente"]));
        }

        [Fact]
        public void Nc_UnaCabina()
        {
            var i = DueCabine();
            var campi = Precompilazione.Nc(i, i.Lavori[1], 0);
            Assert.Equal(("2:45", "1250032", "017", "333", "222"), (campi["A3"], campi["D3"], campi["F3"], campi["D11"], campi["E11"]));
        }

        [Theory]
        [InlineData("8", "17:30", "9 H - 30 M")]
        [InlineData("22:30", "1:15", "2 H - 45 M")]
        [InlineData("22:30", "", "")]
        [InlineData("boh", "1:15", "")]
        public void Durata_DagliOrari(string inizio, string fine, string attesa) =>
            Assert.Equal(attesa, Precompilazione.Foglio(InterventoDiProva.Crea() with { OraInizio = inizio, OraFine = fine }, InterventoDiProva.Crea().Lavori, "")["K30"]);

        /// <summary>Scritto a mano vale quello, nel Report e nella NC; gli orari e i giorni restano i loro. Vuoto, lo si segnala.</summary>
        [Theory]
        [InlineData("01:30", "1 H - 30 M", "1:30")]
        [InlineData("", "", "")]
        [InlineData(null, "2 H - 45 M", "2:45")]
        public void TempoEffettivo_AMano(string? manuale, string nelReport, string nellaNc)
        {
            var i = DueCabine() with { TempoManuale = manuale };
            var foglio = Precompilazione.Foglio(i, i.Lavori, "");
            Assert.Equal((nelReport, "22:30", "1:15", "2"), (foglio["K30"], foglio["G30"], foglio["I30"], foglio["K28"]));
            Assert.Equal(nellaNc, Precompilazione.Nc(i, i.Lavori[0], 0)["A3"]);
            Assert.Equal(manuale == "", CatenaIntervento.Vuoti(i).Contains("il tempo effettivo"));
            Assert.DoesNotContain("l'ora di inizio e di fine", CatenaIntervento.Vuoti(i));
        }

        /// <summary>I documenti di un collega non portano nome e matricola di chi usa il programma.</summary>
        [Fact]
        public void Previsti_IDatiDelProfilo_SoloSeIlTecnicoELui()
        {
            var profilo = new ProfiloFiorenza();
            profilo.Carica(_sito.FullName);
            profilo.Salva("Mario", "Verdi", "98765");
            var mio = DueCabine();

            var miei = DocumentiIntervento.Previsti(mio, profilo);
            Assert.Equal(["Report Cab1 e Cab2", "DDC Cab1 e Cab2", "NC Cab1", "NC Cab2"], miei.Select(d => d.Nome));
            Assert.Equal([2, 2, 1, 1], miei.Select(d => d.File.Count));
            Assert.False(miei[0].Dati.ContainsKey("D13")); // lo riempie il profilo
            Assert.Equal("ISCOT - Verdi Mario", miei[0].Dati["G31"]);

            var suoi = DocumentiIntervento.Previsti(mio with { Tecnico = "Bianchi A" }, profilo);
            Assert.Equal(("Bianchi A", "ISCOT - Bianchi A", "Bianchi A"), (suoi[0].Dati["D13"], suoi[0].Dati["G31"], suoi[2].Dati["D5"]));
            Assert.DoesNotContain(suoi, d => d.Dati.Values.Any(v => v.Contains("Verdi") || v.Contains("98765")));
        }
    }
}
