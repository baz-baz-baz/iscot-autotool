using System;
using System.IO;
using System.Linq;
using PersonalAutomationTool.Sites.ImcFiorenza.Interventi;
using PersonalAutomationTool.Sites.ImcFiorenza.Lavoro;
using Xunit;

namespace PersonalAutomationTool.Tests.Siti.ImcFiorenza.Interventi
{
    /// <summary>I nomi delle cartelle di IMC Fiorenza, gli stessi per l'anteprima e per «Crea cartelle», e la loro creazione in «work».</summary>
    public sealed class PianoInterventoTests : IDisposable
    {
        private readonly DirectoryInfo _radice = Directory.CreateTempSubdirectory("PatTests_piano_");

        public void Dispose()
        {
            try { _radice.Delete(recursive: true); } catch (IOException) { }
        }

        private static TicketIntervento Ticket(string ticket = "1250031", string treno = "18", string software = "ELO 00.00.0009", bool nelDatabase = true, string cabina = "1") =>
            new(ticket, treno, cabina, nelDatabase, software);

        private static DatiIntervento Dati(TicketIntervento? primo = null, TicketIntervento? secondo = null, string tipo = "ETR421",
                                           string utente = "Verdi", bool log = true, bool dump = true) =>
            new(tipo, primo ?? Ticket(), secondo, utente, log, dump, new DateTime(2026, 12, 22, 23, 30, 0));

        private static ControlloIntervento[] Controlli(DatiIntervento dati, bool automatico = true, bool ticketMancante = false, string? altroTipo = null,
                                                       int nuove = 2, int esistenti = 0) =>
            [.. PianoIntervento.Controlli(dati, automatico, ticketMancante, _ => altroTipo, nuove, esistenti)];

        /// <summary>Gli esempi del committente (22/12/2026), e i casi intorno. Per lui l'ETR521-S1 del database è il 522.</summary>
        [Theory]
        [InlineData("ETR421", "15", "1", "ETR421CAB1_015FNM")]
        [InlineData("ETR521-S1", "31", "2", "ETR521CAB2_031FNM")]
        [InlineData("ETR521", "37", "1", "ETR521CAB1_037")]
        [InlineData("ETR522", "31", "2", "ETR521CAB2_031FNM")]
        [InlineData("ETR421", "15", null, "ETR421_015FNM")]
        [InlineData("ETR521", "114", null, "ETR521_114")]
        [InlineData("ETR621", "1005", "2", "ETR621CAB2_1005")]
        public void Sigla_TipoCabinaETrenoFusi(string tipo, string treno, string? cabina, string attesa) =>
            Assert.Equal(attesa, PianoIntervento.Sigla(tipo, treno, cabina));

        [Fact]
        public void UnTicket_LogEDumpNellaCartellaDelTreno()
        {
            var madre = Assert.Single(PianoIntervento.Cartelle(Dati()));

            Assert.Equal("ETR421_018FNM", madre.Nome);
            Assert.Equal(["SR1250031 LOG ETR421CAB1_018FNM ELO 00.00.0009 221226 Verdi", "SR1250031 DUMP ETR421CAB1_018FNM ELO 00.00.0009 221226 Verdi"], madre.Sottocartelle);
        }

        [Theory]
        [InlineData(true, false, "LOG")]
        [InlineData(false, true, "DUMP")]
        public void UnGenereSolo(bool log, bool dump, string genere)
        {
            var madre = Assert.Single(PianoIntervento.Cartelle(Dati(log: log, dump: dump)));

            Assert.Equal([$"SR1250031 {genere} ETR421CAB1_018FNM ELO 00.00.0009 221226 Verdi"], madre.Sottocartelle);
        }

        [Fact]
        public void SecondoTicket_StessoTreno_UnaCartellaMadre()
        {
            var madre = Assert.Single(PianoIntervento.Cartelle(Dati(secondo: Ticket("1250099"))));

            Assert.Equal(["SR1250031 LOG", "SR1250031 DUMP", "SR1250099 LOG", "SR1250099 DUMP"], madre.Sottocartelle.Select(s => s[..s.IndexOf(" ETR", StringComparison.Ordinal)]));
        }

        /// <summary>Le due cabine di un treno stanno nella stessa cartella madre, anche con lo stesso ticket.</summary>
        [Fact]
        public void DueCabine_StessaCartellaMadre()
        {
            var madre = Assert.Single(PianoIntervento.Cartelle(Dati(secondo: Ticket(cabina: "2"), dump: false)));

            Assert.Equal("Ticket SR1250031", Controlli(Dati(secondo: Ticket(cabina: "2")))[0].Testo);
            Assert.Equal("ETR421_018FNM", madre.Nome);
            Assert.Equal(["SR1250031 LOG ETR421CAB1_018FNM ELO 00.00.0009 221226 Verdi", "SR1250031 LOG ETR421CAB2_018FNM ELO 00.00.0009 221226 Verdi"], madre.Sottocartelle);
        }

        /// <summary>Lo stesso numero esiste in due flotte: le cartelle non si confondono.</summary>
        [Fact]
        public void StessoNumero_AltraFlotta_AltraCartella() =>
            Assert.Equal(["ETR521_024", "ETR521_024FNM"], new[] { "ETR521", "ETR521-S1" }.Select(t => PianoIntervento.Cartelle(Dati(Ticket(treno: "24"), tipo: t))[0].Nome));

        /// <summary>Ogni treno nella sua cartella e con il suo software.</summary>
        [Fact]
        public void SecondoTicket_AltroTreno_OgnunoConIlSuoSoftware()
        {
            var cartelle = PianoIntervento.Cartelle(Dati(secondo: Ticket("1250099", "19", "ELO_ERTMS_BL3_02.02.B06 CR2"), dump: false));

            Assert.Equal(["ETR421_018FNM", "ETR421_019FNM"], cartelle.Select(c => c.Nome));
            Assert.Equal(["SR1250099 LOG ETR421CAB1_019FNM ELO_ERTMS_BL3_02.02.B06 CR2 221226 Verdi"], cartelle[1].Sottocartelle);
        }

        [Fact]
        public void StessoTicketDueVolte_NessunDoppione() =>
            Assert.Equal(2, Assert.Single(PianoIntervento.Cartelle(Dati(secondo: Ticket()))).Sottocartelle.Count);

        /// <summary>Un pezzo che manca non lascia due spazi, e un punto in fondo si toglie: Windows lo toglierebbe da sé.</summary>
        [Theory]
        [InlineData("", "", "SR1250031 LOG ETR421CAB1_018FNM 221226")]
        [InlineData("STB  08.00.0015", "De  Rossi ", "SR1250031 LOG ETR421CAB1_018FNM STB 08.00.0015 221226 De Rossi")]
        [InlineData("STB", "Rossi M.", "SR1250031 LOG ETR421CAB1_018FNM STB 221226 Rossi M")]
        public void SpaziSempreSingoli(string software, string utente, string atteso) =>
            Assert.Equal(atteso, Assert.Single(PianoIntervento.Cartelle(Dati(Ticket(software: software), utente: utente))).Sottocartelle[0]);

        [Fact]
        public void Impedimento_SenzaTicketTipoTrenoOCabina()
        {
            Assert.Null(PianoIntervento.Impedimento(Dati()));
            Assert.Null(PianoIntervento.Impedimento(Dati(Ticket(software: ""), utente: ""))); // avvisa, ma non blocca
            Assert.Contains("Ticket 1", PianoIntervento.Impedimento(Dati(Ticket(ticket: ""))));
            Assert.Contains("tipo", PianoIntervento.Impedimento(Dati(tipo: "")));
            Assert.Contains("numero del treno", PianoIntervento.Impedimento(Dati(Ticket(treno: ""))));
            Assert.Equal("Scegli la cabina del treno 1 per creare le cartelle.", PianoIntervento.Impedimento(Dati(Ticket(cabina: ""))));
            Assert.Equal("Scegli la cabina del treno 2 per creare le cartelle.", PianoIntervento.Impedimento(Dati(secondo: Ticket(cabina: ""))));
        }

        /// <summary>Un carattere come «\» creerebbe cartelle in più, altrove: si dice quale, e non si crea nulla.</summary>
        [Theory]
        [InlineData(@"..\..\altrove", @"\")]
        [InlineData("1250031/2:3", "/ :")]
        public void Impedimento_CaratteriNonAmmessi(string ticket, string vietati)
        {
            var dati = Dati(Ticket(ticket));

            Assert.Contains($"usare {vietati}:", PianoIntervento.Impedimento(dati));
            Assert.Contains(Controlli(dati), c => c.Esito == EsitoControllo.Attenzione && c.Testo.EndsWith(": " + vietati, StringComparison.Ordinal));
        }

        [Fact]
        public void Segnaposti_SoloDoveManca()
        {
            var madre = Assert.Single(PianoIntervento.Cartelle(PianoIntervento.ConSegnaposti(Dati(Ticket(ticket: "", software: "", cabina: ""), tipo: "", utente: ""))));

            Assert.Equal("‹tipo›_018", madre.Nome);
            Assert.Equal("SR‹ticket› LOG ‹tipo›CAB‹cabina›_018 ‹software› 221226 ‹cognome›", madre.Sottocartelle[0]);
        }

        [Fact]
        public void Controlli_TuttoInOrdine()
        {
            var controlli = Controlli(Dati());

            Assert.All(controlli, c => Assert.Equal(EsitoControllo.Ok, c.Esito));
            Assert.Equal(["Ticket SR1250031", "Treno trovato nel database: ETR421 18", "Software ELO 00.00.0009", "Tecnico Verdi", "Verranno create 2 cartelle"],
                controlli.Select(c => c.Testo));
        }

        [Fact]
        public void Controlli_Avvisi()
        {
            string[] Avvisi(DatiIntervento dati, bool automatico = true, bool ticketMancante = false, string? altroTipo = null) =>
                [.. Controlli(dati, automatico, ticketMancante, altroTipo).Where(c => c.Esito == EsitoControllo.Attenzione).Select(c => c.Testo)];

            var ignoto = Dati(Ticket(treno: "99", software: "", nelDatabase: false));
            Assert.Equal(["ETR421 99 non è nel database: controlla il numero", "Manca il software di ETR421 99: togli «Automatico dal database» e scrivilo"], Avvisi(ignoto));
            Assert.Equal(["ETR421 99 non è nel database, c'è ETR521 99: controlla il tipo", "Manca il software di ETR421 99"], Avvisi(ignoto, automatico: false, altroTipo: "ETR521"));
            Assert.Equal(["Inserisci almeno il Ticket 1", "Scegli il tipo di treno", "Inserisci il numero del treno", "Scegli la cabina del treno 1", "Manca il cognome del tecnico"],
                Avvisi(Dati(Ticket("", "", "", cabina: ""), tipo: "", utente: "")));
            Assert.Equal(["Manca il Ticket 2: per la seconda cabina, o il secondo treno, non verrà creato nulla"], Avvisi(Dati(), ticketMancante: true));
            Assert.Equal(["Il ticket «125 0031» non è fatto di sole cifre: controllalo, altrimenti LOG e DUMP non si possono comprimere"], Avvisi(Dati(Ticket("125 0031"))));
        }

        [Theory]
        [InlineData(1, 0, "Verrà creata 1 cartella")]
        [InlineData(1, 1, "Verrà creata 1 cartella, 1 c'è già")]
        [InlineData(2, 2, "Verranno create 2 cartelle, 2 ci sono già")]
        [InlineData(0, 2, "Le cartelle ci sono già: non verrà creato nulla")]
        public void Controlli_QuanteCartelle(int nuove, int esistenti, string atteso) =>
            Assert.Equal(atteso, Controlli(Dati(), nuove: nuove, esistenti: esistenti)[^1].Testo);

        // ------------------------------------------------------------------
        // Creazione
        // ------------------------------------------------------------------

        private CartellaWork Work() => new(Path.Combine(_radice.FullName, "sito"), () => Path.Combine(_radice.FullName, "Desktop"), (_, _) => { });

        [Fact]
        public void Crea_InWork_ERifattoNonToccaNulla()
        {
            var work = Work();
            var cartelle = PianoIntervento.Cartelle(Dati());
            string treno = Path.Combine(work.Percorso, "ETR421_018FNM");

            void Crea(int create, int esistenti)
            {
                var esito = CreazioneCartelle.Esegui(work, cartelle);
                Assert.Equal((create, esistenti, treno), (esito.Create, esito.Esistenti, esito.DaAprire));
                Assert.Equal(create == 0 ? [] : ["ETR421_018FNM"], esito.CreateIn);
            }

            Crea(create: 2, esistenti: 0);
            Assert.Equal(cartelle[0].Sottocartelle.Order(), Directory.GetDirectories(treno).Select(Path.GetFileName).Order());
            Assert.True(Directory.Exists(work.Blueprints));

            string log = Path.Combine(treno, cartelle[0].Sottocartelle[0], "raccolta.log");
            File.WriteAllText(log, "dati");
            Directory.Delete(Path.Combine(treno, cartelle[0].Sottocartelle[1]));
            Crea(create: 1, esistenti: 1);
            Crea(create: 0, esistenti: 2);
            Assert.Equal("dati", File.ReadAllText(log));
        }

        [Fact]
        public void Crea_DueTreni_SiApreWork_EDiceInQualeEraDaCreare()
        {
            var work = Work();
            CreazioneCartelle.Esegui(work, PianoIntervento.Cartelle(Dati()));

            var esito = CreazioneCartelle.Esegui(work, PianoIntervento.Cartelle(Dati(secondo: Ticket("1250099", "19"))));

            Assert.Equal((2, 2, work.Percorso), (esito.Create, esito.Esistenti, esito.DaAprire));
            Assert.Equal(["ETR421_019FNM"], esito.CreateIn);
        }

        [Fact]
        public void Crea_WorkNonRaggiungibile_Lancia()
        {
            File.WriteAllText(Path.Combine(_radice.FullName, "Desktop"), "un file al posto della cartella");

            Assert.Contains("non è raggiungibile", Assert.Throws<IOException>(() => CreazioneCartelle.Esegui(Work(), PianoIntervento.Cartelle(Dati()))).Message);
        }

        [Fact]
        public void Presenti_MadriESottocartelle()
        {
            var work = Work();
            var cartelle = PianoIntervento.Cartelle(Dati());
            Assert.Empty(CreazioneCartelle.Presenti(work.Percorso, cartelle));

            Directory.CreateDirectory(Path.Combine(work.Percorso, "etr421_018fnm", cartelle[0].Sottocartelle[1]));

            Assert.Equal(["ETR421_018FNM", Path.Combine("ETR421_018FNM", cartelle[0].Sottocartelle[1])], CreazioneCartelle.Presenti(work.Percorso, cartelle).Order());
        }
    }
}
