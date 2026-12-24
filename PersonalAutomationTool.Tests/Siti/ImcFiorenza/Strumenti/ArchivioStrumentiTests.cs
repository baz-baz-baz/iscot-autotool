using System;
using System.IO;
using System.Linq;
using PersonalAutomationTool.Sites.ImcFiorenza.Dati;
using PersonalAutomationTool.Sites.ImcFiorenza.Strumenti;
using Xunit;

namespace PersonalAutomationTool.Tests.Siti.ImcFiorenza.Strumenti
{
    /// <summary>La tabella degli strumenti: ciò che ci entra è controllato, e il file da condividere contiene solo quella.</summary>
    public sealed class ArchivioStrumentiTests : IDisposable
    {
        private readonly DirectoryInfo _cartella = Directory.CreateTempSubdirectory("PatStrumenti_");
        private readonly DatabaseFiorenza _database;
        private readonly ArchivioStrumenti _archivio;

        public ArchivioStrumentiTests()
        {
            _database = new DatabaseFiorenza(Path.Combine(_cartella.FullName, "imc_fiorenza"));
            _database.Prepara();
            _archivio = new ArchivioStrumenti(_database);
        }

        public void Dispose() => _cartella.Delete(recursive: true);

        private static Strumento Nuovo(string nome, string seriale, DateOnly? scadenza = null, string note = "") => new(0, nome, seriale, scadenza, note);

        [Fact]
        public void Salva_AggiungeCorreggeEdElimina()
        {
            Assert.Empty(_archivio.Leggi());

            var salvato = _archivio.Salva(Nuovo("  Generatore   di codici ", " ABC 003 ", new DateOnly(2027, 4, 8)));
            Assert.Equal(("Generatore di codici", "ABC 003", "08/04/2027"), (salvato.Nome, salvato.Seriale, salvato.TestoScadenza));
            Assert.Equal(["2027-04-08"], DatabaseDiProva.Leggi(_database.Percorso, "SELECT data_scadenza FROM strumenti"));

            _archivio.Salva(salvato with { Scadenza = null, Note = "in taratura" });
            Assert.Equal(salvato with { Scadenza = null, Note = "in taratura" }, Assert.Single(_archivio.Leggi()));

            Assert.True(_archivio.Elimina(salvato.Id));
            Assert.False(_archivio.Elimina(salvato.Id));
            Assert.Empty(_archivio.Leggi());
        }

        [Fact]
        public void Salva_DatiMancantiODoppi_TuttiONessuno()
        {
            _archivio.Salva(Nuovo("Generatore", "ABC005"));

            Assert.Contains("nome", Assert.Throws<InvalidDataException>(() => _archivio.Salva(Nuovo(" ", "1"))).Message, StringComparison.Ordinal);
            Assert.Contains("numero di serie", Assert.Throws<InvalidDataException>(() => _archivio.Salva(Nuovo("Chiave", " - "))).Message, StringComparison.Ordinal);
            string doppio = Assert.Throws<InvalidDataException>(() => _archivio.Salva([Nuovo("Chiave", "77"), Nuovo("Altro", "abc-oo5")])).Message;

            Assert.Contains("ABC005", doppio, StringComparison.Ordinal);
            Assert.Equal(["ABC005"], _archivio.Leggi().Select(s => s.Seriale)); // nemmeno la chiave, che da sola andava bene
        }

        [Fact]
        public void Salva_ToltoIntantoDaUnAltro_LoDice()
        {
            var salvato = _archivio.Salva(Nuovo("Chiave", "77"));
            _archivio.Elimina(salvato.Id);

            Assert.Contains("non c'è più", Assert.Throws<InvalidDataException>(() => _archivio.Salva(salvato)).Message, StringComparison.Ordinal);
        }

        [Fact]
        public void Esporta_SoloGliStrumenti()
        {
            _archivio.Salva([Nuovo("Chiave", "77", new DateOnly(2027, 1, 2)), Nuovo("Generatore", "ABC005")]);
            string file = Path.Combine(_cartella.FullName, "strumenti_fiorenza.db");

            _archivio.Esporta(file);

            Assert.Equal(["strumenti"], DatabaseDiProva.Leggi(file, "SELECT name FROM sqlite_master WHERE type = 'table' AND name NOT LIKE 'sqlite_%'"));
            Assert.Equal(["Chiave|77|2027-01-02|", "Generatore|ABC005||"], DatabaseDiProva.Leggi(file, "SELECT nome, serial_number, data_scadenza, note FROM strumenti ORDER BY nome"));
        }
    }
}
