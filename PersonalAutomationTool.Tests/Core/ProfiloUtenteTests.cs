using System;
using System.Collections.Generic;
using System.IO;
using PersonalAutomationTool.Sites.ImcAvMilano;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.Eventi;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.Profilo;
using Xunit;
using PersonalAutomationTool.Shell.Infrastruttura;

namespace PersonalAutomationTool.Tests.Core
{
    /// <summary>
    /// Profilo utente della barra laterale: modello, regola di precompilazione, file su disco e annuncio sul bus.
    /// </summary>
    public sealed class ProfiloUtenteTests : IDisposable
    {
        private readonly DirectoryInfo _radice = Directory.CreateTempSubdirectory("ProfiloUtente_");
        private readonly string _file;

        public ProfiloUtenteTests()
        {
            _file = Path.Combine(_radice.FullName, "dati", ProfiloUtenteStore.NomeFile);
        }

        public void Dispose()
        {
            try { _radice.Delete(recursive: true); } catch { /* pulizia best-effort */ }
        }

        // ------------------------------------------------------------------
        // Modello
        // ------------------------------------------------------------------

        [Fact]
        public void Normalizzato_TogliSpaziAiBordiERiduceQuelliInterni()
        {
            // Il cognome finisce nel nome delle cartelle LOG/DUMP, dove i separatori sono spazi singoli (§5.1).
            var profilo = new ProfiloUtente("  Marco ", "  De   Luca ").Normalizzato();

            Assert.Equal("Marco", profilo.Nome);
            Assert.Equal("De Luca", profilo.Cognome);
            Assert.Equal("Marco De Luca", profilo.NomeCompleto);
        }

        [Theory]
        [InlineData("Marco", "Rossi", "MR")]
        [InlineData("marco", "rossi", "MR")]
        [InlineData("", "Rossi", "RO")]
        [InlineData("Marco", "", "MA")]
        [InlineData("", "", "")]
        public void Iniziali(string nome, string cognome, string attese) =>
            Assert.Equal(attese, new ProfiloUtente(nome, cognome).Iniziali);

        [Fact]
        public void ProfiloVuoto_EVuoto()
        {
            Assert.True(ProfiloUtente.Vuoto.IsVuoto);
            Assert.True(new ProfiloUtente(" ", "  ").Normalizzato().IsVuoto);
            Assert.False(new ProfiloUtente("", "Rossi").IsVuoto);
        }

        // ------------------------------------------------------------------
        // Regola di precompilazione
        // ------------------------------------------------------------------

        [Theory]
        [InlineData("", "Rossi", "Bianchi", "Bianchi")]          // campo vuoto: si riempie
        [InlineData("   ", "Rossi", "Bianchi", "Bianchi")]       // solo spazi = vuoto
        [InlineData("Rossi", "Rossi", "Bianchi", "Bianchi")]     // ancora il valore del profilo: segue
        [InlineData(" Rossi ", "Rossi", "Bianchi", "Bianchi")]
        [InlineData("Verdi", "Rossi", "Bianchi", null)]          // modificato a mano: resta
        [InlineData("Bianchi", "Rossi", "Bianchi", null)]        // già giusto: nulla da fare
        [InlineData("Rossi", "Rossi", "", "")]                   // profilo svuotato: il campo si svuota
        public void NuovoValore(string campo, string precedente, string nuovo, string? atteso) =>
            Assert.Equal(atteso, Precompilazione.NuovoValore(campo, precedente, nuovo));

        [Fact]
        public void NuovoValore_ConfrontoSensibileAlleMaiuscole()
        {
            // "rossi" scritto a mano non è il valore del profilo "Rossi": è una modifica, e resta.
            Assert.Null(Precompilazione.NuovoValore("rossi", "Rossi", "Bianchi"));
        }

        // ------------------------------------------------------------------
        // File su disco
        // ------------------------------------------------------------------

        [Fact]
        public void Carica_SenzaFile_ProfiloVuoto() =>
            Assert.True(new ProfiloUtenteStore(_file).Carica().IsVuoto);

        [Fact]
        public void Salva_PoiCarica_RestituisceLoStessoProfiloNormalizzato()
        {
            var store = new ProfiloUtenteStore(_file);

            store.Salva(new ProfiloUtente(" Marco ", "De  Luca"));

            Assert.Equal(new ProfiloUtente("Marco", "De Luca"), store.Carica());
            Assert.False(File.Exists(_file + ".tmp"));
        }

        /// <summary>Il CID è un testo: gli zeri iniziali restano. I file scritti prima che ci fosse si leggono lo stesso.</summary>
        [Fact]
        public void Cid_SalvatoComEScritto_AssenteNeiFileDiPrima()
        {
            var store = new ProfiloUtenteStore(_file);
            store.Salva(new ProfiloUtente("Marco", "Rossi", " 0012345 "));
            Assert.Equal("0012345", store.Carica().Cid);

            File.WriteAllText(_file, """{ "nome": "Marco", "cognome": "Rossi" }""");
            Assert.Equal(new ProfiloUtente("Marco", "Rossi", ""), store.Carica());
        }

        /// <summary>Cambiare solo il CID si salva e si annuncia, senza toccare l'«Utente» dei campi precompilati.</summary>
        [Fact]
        public void ProfiloMilano_SalvaIlCid()
        {
            var bus = new EventBus(azione => azione());
            var corrente = new ProfiloUtenteCorrente(new ProfiloUtenteStore(_file), bus);
            using var profilo = new ProfiloMilano(corrente, bus);
            Assert.Null(profilo.Salva("Marco", "Rossi", ""));
            var ricevuti = new List<ProfiloUtenteCambiato>();
            using var _ = bus.Sottoscrivi<ProfiloUtenteCambiato>(ricevuti.Add);

            Assert.Null(profilo.Salva("Marco", "Rossi", "12345"));

            Assert.Equal("12345", profilo.Cid);
            var evento = Assert.Single(ricevuti);
            Assert.Equal((evento.Precedente.Utente, evento.Precedente.NomeCompleto), (evento.Nuovo.Utente, evento.Nuovo.NomeCompleto));
            Assert.Equal("12345", new ProfiloUtenteStore(_file).Carica().Cid);
            Assert.Contains("cognome", profilo.Salva("", "", "12345")); // un CID senza cognome non basta
        }

        [Theory]
        [InlineData("non è json")]
        [InlineData("[1,2,3]")]
        [InlineData("")]
        public void Carica_FileRovinato_ProfiloVuotoSenzaEccezioni(string contenuto)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            File.WriteAllText(_file, contenuto);

            Assert.True(new ProfiloUtenteStore(_file).Carica().IsVuoto);
        }

        [Fact]
        public void Carica_ChiaviMancantiONonStringa_CampiVuoti()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            File.WriteAllText(_file, """{ "nome": 42, "altro": "x" }""");

            Assert.True(new ProfiloUtenteStore(_file).Carica().IsVuoto);
        }

        // ------------------------------------------------------------------
        // Profilo corrente
        // ------------------------------------------------------------------

        [Fact]
        public void Imposta_SalvaEAnnunciaPrecedenteENuovo()
        {
            var bus = new EventBus(azione => azione());
            var ricevuti = new List<ProfiloUtenteCambiato>();
            using var _ = bus.Sottoscrivi<ProfiloUtenteCambiato>(ricevuti.Add);
            var corrente = new ProfiloUtenteCorrente(new ProfiloUtenteStore(_file), bus);

            bool cambiato = corrente.Imposta(new ProfiloUtente("Marco", " Rossi "));

            Assert.True(cambiato);
            Assert.Equal(new ProfiloUtente("Marco", "Rossi"), corrente.Profilo);
            Assert.Equal(new ProfiloUtente("Marco", "Rossi"), new ProfiloUtenteStore(_file).Carica());
            var evento = Assert.Single(ricevuti);
            Assert.True(evento.Precedente.IsVuoto);
            Assert.Equal("Rossi", evento.Nuovo.Cognome);
        }

        [Fact]
        public void Imposta_StessoProfilo_NonScriveENonAnnuncia()
        {
            var store = new ProfiloUtenteStore(_file);
            store.Salva(new ProfiloUtente("Marco", "Rossi"));
            var bus = new EventBus(azione => azione());
            int annunci = 0;
            using var _ = bus.Sottoscrivi<ProfiloUtenteCambiato>(_ => annunci++);
            var corrente = new ProfiloUtenteCorrente(store, bus);

            Assert.False(corrente.Imposta(new ProfiloUtente(" Marco", "Rossi ")));
            Assert.Equal(0, annunci);
        }

        [Fact]
        public void Profilo_LettoDaDiscoAllaPrimaRichiesta()
        {
            new ProfiloUtenteStore(_file).Salva(new ProfiloUtente("Anna", "Verdi"));

            var corrente = new ProfiloUtenteCorrente(new ProfiloUtenteStore(_file), bus: null);

            Assert.Equal("Anna Verdi", corrente.Profilo.NomeCompleto);
        }

        /// <summary>
        /// "Resta loggato anche a PC spento": quello che una sessione salva, la sessione successiva (oggetti nuovi,
        /// niente in memoria) lo ritrova dal file.
        /// </summary>
        [Fact]
        public void Profilo_SopravviveAllaChiusuraDelProgramma()
        {
            var primaSessione = new ProfiloUtenteCorrente(new ProfiloUtenteStore(_file), new EventBus(azione => azione()));
            primaSessione.Imposta(new ProfiloUtente("Mario", "Rossi"));

            var dopoIlRiavvio = new ProfiloUtenteCorrente(new ProfiloUtenteStore(_file), new EventBus(azione => azione()));

            Assert.Equal(new ProfiloUtente("Mario", "Rossi"), dopoIlRiavvio.Profilo);
            Assert.Equal("Rossi", dopoIlRiavvio.Profilo.Utente);
        }

        // ------------------------------------------------------------------
        // "Utente" = cognome
        // ------------------------------------------------------------------

        [Fact]
        public void Utente_ESempreIlCognome()
        {
            Assert.Equal("De Luca", new ProfiloUtente("Gianni", "De Luca").Utente);
            Assert.Equal(string.Empty, new ProfiloUtente("Gianni", "").Utente);
            Assert.Equal(string.Empty, ProfiloUtente.Vuoto.Utente);
        }

        [Theory]
        [InlineData("Mario", "Rossi", false)]
        [InlineData("", "Rossi", false)]
        [InlineData("", "", false)]
        [InlineData("  ", "  ", false)]
        [InlineData("Mario", "", true)]
        [InlineData("Mario", "   ", true)]
        public void ErroreSalvataggio_IlCognomeServe(string nome, string cognome, bool errore)
        {
            string? motivo = new ProfiloUtente(nome, cognome).ErroreSalvataggio();

            if (errore) Assert.Contains("cognome", motivo);
            else Assert.Null(motivo);
        }
    }
}
