using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PersonalAutomationTool.Sites.ImcAvMilano.Modules.Home.Rete;
using PersonalAutomationTool.Sites.ImcAvMilano.Modules.Panoramica;
using Xunit;

namespace PersonalAutomationTool.Tests.Modules.Panoramica
{
    /// <summary>
    /// L'avanzamento di un intervento si legge solo dai nomi dei file della cartella madre: cartelle SR, PDF con il nome
    /// dato da "File e PDF", info_ticket.json dell'email, ZIP accanto alle cartelle e registro degli invii in rete.
    /// </summary>
    public sealed class AvanzamentoInterventoTests : IDisposable
    {
        private const string Log = "SR1247654 LOG ETR700 117 SW1 300526 Verdi";
        private const string Dump = "SR1247654 DUMP ETR700 117 SW1 300526 Verdi";
        private const string PdfRinominato = "FL SR1247654 ETR700 117 IMC AV Milano 300526 Verdi.pdf";

        private static readonly IReadOnlySet<string> NessunoSulServer = new HashSet<string>();

        private readonly string _cartella = Path.Combine(Path.GetTempPath(), "PatTests_Avanzamento_" + Guid.NewGuid().ToString("N"));

        public void Dispose()
        {
            if (Directory.Exists(_cartella)) Directory.Delete(_cartella, true);
        }

        private static AvanzamentoIntervento Calcola(IReadOnlyList<string> cartelle, IReadOnlyList<string> file, IReadOnlySet<string>? sulServer = null) =>
            AvanzamentoIntervento.Calcola(new ContenutoCartellaMadre(cartelle, file), sulServer ?? NessunoSulServer);

        private static StatoPasso Stato(AvanzamentoIntervento a, string passo) => a.Passi.Single(p => p.Nome == passo).Stato;

        [Fact]
        public void AppenaCreato_SoloLeCartelleSonoFatte()
        {
            var a = Calcola([Log, Dump], []);

            Assert.Equal(["Cartelle", "PDF rinominati", "Email", "Archivio ZIP", "Inviato in rete"], a.Passi.Select(p => p.Nome));
            Assert.Equal(1, a.Completati);
            Assert.Equal("Salvare e rinominare i PDF", a.Prossimo!.Prossimo);
            Assert.Equal("2 cartelle", a.Passi[0].Dettaglio);
            Assert.Equal(["SR1247654"], a.Ticket);
            Assert.Equal(0, a.ZipDaInviare);
        }

        [Fact]
        public void PdfNonRinominati_ProssimoPassoRinominare()
        {
            var a = Calcola([Log], [PdfRinominato, "scansione 001.pdf"]);

            Assert.Equal(StatoPasso.DaFare, Stato(a, "PDF rinominati"));
            Assert.Equal("1 da rinominare", a.Passi[1].Dettaglio);
            Assert.Equal("Rinominare i PDF", a.Prossimo!.Prossimo);
        }

        [Theory]
        [InlineData("FL SR1 ETR700 117 IMC AV Milano 300526 Verdi.pdf")]
        [InlineData("ND FL SR1 ETR700 117 IMC AV Milano 300526 Verdi.pdf")]
        [InlineData("NdL SR1 ETR700 117 IMC AV Milano 300526 Verdi.pdf")]
        [InlineData("NC SR1 ETR700 117 IMC AV Milano 300526 Verdi_1.pdf")]
        [InlineData("Checklist V.I. Semestrale ETR700 210 IMC AV Milano 010726 Bianchi.pdf")]
        public void OgniNomeDatoDaFileEPdf_ContaComeRinominato(string nome)
        {
            var a = Calcola([Log], [nome]);

            Assert.Equal(StatoPasso.Fatto, Stato(a, "PDF rinominati"));
        }

        [Fact]
        public void ZipEInvio_ParzialiFinchéNonCopronoTutteLeCartelle()
        {
            var sulServer = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Log + ".zip" };
            var a = Calcola([Log, Dump], [PdfRinominato, "info_ticket.json", Log + ".zip"], sulServer);

            Assert.Equal(StatoPasso.Fatto, Stato(a, "Email"));
            Assert.Equal(StatoPasso.Parziale, Stato(a, "Archivio ZIP"));
            Assert.Equal("1 di 2", a.Passi.Single(p => p.Nome == "Archivio ZIP").Dettaglio);
            Assert.Equal(StatoPasso.Parziale, Stato(a, "Inviato in rete"));
            Assert.Equal("Creare gli ZIP", a.Prossimo!.Prossimo);
            Assert.Equal(1, a.ZipPresenti);
            Assert.Equal(0, a.ZipDaInviare);
        }

        [Fact]
        public void TuttoFatto_NessunProssimoPasso()
        {
            var sulServer = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Log + ".zip", Dump + ".zip" };
            var a = Calcola([Log, Dump], [PdfRinominato, "info_ticket.json", Log + ".zip", Dump + ".zip"], sulServer);

            Assert.Equal(5, a.Completati);
            Assert.Null(a.Prossimo);
        }

        [Fact]
        public void ZipDaInviare_ContaOgniZipDellaCartellaNonSulServer()
        {
            var sulServer = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Log + ".zip" };
            var a = Calcola([Log, Dump], [Log + ".zip", Dump + ".zip", "altro archivio.ZIP", "note.txt"], sulServer);

            Assert.Equal(2, a.ZipDaInviare);
        }

        [Fact]
        public void NessunaCartellaSr_IlPrimoPassoNonÈFatto()
        {
            var a = Calcola([], ["note.txt"]);

            Assert.Equal(StatoPasso.DaFare, Stato(a, "Cartelle"));
            Assert.Equal(0, a.Completati);
            Assert.Empty(a.Ticket);
        }

        [Fact]
        public void DueTicket_EntrambiNellElenco()
        {
            var a = Calcola([Log, "SR7654321 LOG ETR700 118 SW1 300526 Verdi", "sr7654321 DUMP ETR700 118 SW1 300526 Verdi"], []);

            Assert.Equal(["SR1247654", "SR7654321"], a.Ticket);
        }

        [Fact]
        public void Leggi_SoloCartelleSrEFileDelPrimoLivello()
        {
            Directory.CreateDirectory(Path.Combine(_cartella, Log));
            Directory.CreateDirectory(Path.Combine(_cartella, "ETR700-117"));
            File.WriteAllText(Path.Combine(_cartella, PdfRinominato), "");
            File.WriteAllText(Path.Combine(_cartella, Log, "dentro.pdf"), "");

            var contenuto = AvanzamentoIntervento.Leggi(_cartella);

            Assert.NotNull(contenuto);
            Assert.Equal([Log], contenuto.CartelleSr);
            Assert.Equal([PdfRinominato], contenuto.File);
        }

        [Fact]
        public void Leggi_CartellaSparita_NullSenzaEccezione()
        {
            Assert.Null(AvanzamentoIntervento.Leggi(Path.Combine(_cartella, "non esiste")));
        }

        [Fact]
        public void RegistroInvii_InviatiEGiaPresentiSonoSulServer()
        {
            var nomi = CaricamentoReteLog.NomiSulServer(
            [
                "2026-12-14 09:00:00 | INIZIO | ftp://server | 3 file da inviare",
                "2026-12-14 09:00:01 | INVIATO | a.zip | 120 byte",
                "2026-12-14 09:00:02 | GIÀ PRESENTE, SALTATO | b.zip",
                "2026-12-14 09:00:03 | ERRORE | c.zip | timeout",
                "riga rovinata",
                "2026-12-14 09:00:04 | FINE | inviati 1, già presenti 1, errori 1",
            ]);

            Assert.Equal(["a.zip", "b.zip"], nomi.Order());
            Assert.Contains("A.ZIP", nomi);
        }

        [Fact]
        public void RegistroInvii_LeggeAncheLaCopiaRuotata()
        {
            string percorso = Path.Combine(_cartella, CaricamentoReteLog.NomeFile);
            Directory.CreateDirectory(_cartella);
            File.WriteAllLines(percorso + ".1", ["2026-12-13 09:00:01 | INVIATO | vecchio.zip | 1 byte"]);
            File.WriteAllLines(percorso, ["2026-12-14 09:00:01 | INVIATO | nuovo.zip | 1 byte"]);

            var nomi = new CaricamentoReteLog(percorso).LeggiNomiSulServer();

            Assert.Equal(["nuovo.zip", "vecchio.zip"], nomi.Order());
            Assert.Empty(new CaricamentoReteLog(Path.Combine(_cartella, "assente.log")).LeggiNomiSulServer());
        }
    }
}
