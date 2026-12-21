using System;
using System.Collections.Generic;
using System.Data;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using PersonalAutomationTool.Sites.ImcFiorenza.Dati;
using Xunit;

namespace PersonalAutomationTool.Tests.Siti.ImcFiorenza
{
    /// <summary>
    /// I treni con cui nasce il database di IMC Fiorenza, e la loro modifica da Sviluppo › Database: salvataggio tutto o
    /// niente, celle vuote come NULL, righe nuove ed eliminate. Cartella temporanea.
    /// </summary>
    public sealed class EditorTabelleTests : IDisposable
    {
        private readonly DirectoryInfo _cartella = Directory.CreateTempSubdirectory("PatTests_editorfiorenza_");
        private readonly DatabaseFiorenza _database;
        private readonly EditorTabelle _editor;

        public EditorTabelleTests()
        {
            _database = new DatabaseFiorenza(_cartella.FullName);
            _database.Prepara();
            _editor = new EditorTabelle(_database);
        }

        public void Dispose()
        {
            try { _cartella.Delete(recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        private static DataRow Treno(DataTable dati, string tipo, long treno) =>
            dati.Rows.Cast<DataRow>().Single(r => (string)r["tipo"] == tipo && (long)r["treno"] == treno);

        // ------------------------------------------------------------------ dati iniziali

        [Fact]
        public void DatiIniziali_UnaRigaPerTreno_NellaTabellaFlotte()
        {
            Assert.Equal(["flotte", "indirizzi_email"], _editor.Nomi());

            var dati = _editor.Leggi("flotte");
            Assert.Equal(["id", "tipo", "treno", "software_elo", "software_stb_regional", "note"], dati.Columns.Cast<DataColumn>().Select(c => c.ColumnName));
            Assert.Equal([("ETR421", 54), ("ETR521-S1", 71), ("ETR521", 5)],
                dati.Rows.Cast<DataRow>().GroupBy(r => (string)r["tipo"]).Select(g => (g.Key, g.Count())));
            Assert.Equal(new StatoDatabaseFiorenza(DatabaseFiorenza.VersioneCorrente, 3, 130, 0), _database.LeggiStato());
        }

        /// <summary>STB REGIONAL solo sugli ETR521 ed ELO sugli altri, con le sole versioni che esistono: niente CR3, 00.00.0010 o 02.01.</summary>
        [Fact]
        public void DatiIniziali_SoftwarePulitoEDellaFamigliaGiusta()
        {
            var software = _editor.Leggi("flotte").Rows.Cast<DataRow>()
                .GroupBy(r => (Tipo: (string)r["tipo"], Elo: r["software_elo"] as string, Stb: r["software_stb_regional"] as string))
                .ToDictionary(g => g.Key, g => g.Count());

            Assert.Equal(new Dictionary<(string, string?, string?), int>
            {
                [("ETR421", "02.02", null)] = 41,
                [("ETR421", "00.00.0009", null)] = 13,
                [("ETR521-S1", "02.02", null)] = 57,
                [("ETR521-S1", "00.00.0009", null)] = 14,
                [("ETR521", null, "08.00.0015")] = 5,
            }, software);
        }

        [Fact]
        public void DatiIniziali_OgniNotaDiceDaDoveVieneLaVersione()
        {
            var note = _editor.Leggi("flotte").Rows.Cast<DataRow>().Select(r => (string)r["note"]).ToList();

            Assert.All(note, n => Assert.Matches(new Regex(@"Nel report «[^»]+», riga \d+ del \d{2}/\d{2}/\d{4}"), n));
            Assert.Equal(38, note.Count(n => n.StartsWith("DA VERIFICARE: ", StringComparison.Ordinal)));
        }

        // ------------------------------------------------------------------ modifiche

        [Fact]
        public void Salva_ScriveSoloLeRigheModificate_CellaVuotaDiventaNull()
        {
            var dati = _editor.Leggi("flotte");
            Assert.Equal(0, _editor.Salva(dati));

            Treno(dati, "ETR421", 18)["software_elo"] = " 02.02 ";
            Treno(dati, "ETR421", 19)["note"] = "  ";
            Assert.Equal(2, _editor.Salva(dati));
            Assert.Null(dati.GetChanges());

            var dopo = _editor.Leggi("flotte");
            Assert.Equal("02.02", Treno(dopo, "ETR421", 18)["software_elo"]);
            Assert.Equal(DBNull.Value, Treno(dopo, "ETR421", 19)["note"]);
            Assert.Equal(130, dopo.Rows.Count);
        }

        /// <summary>Un valore rifiutato: non si salva nemmeno la riga buona, e le modifiche restano da correggere.</summary>
        [Fact]
        public void Salva_ConUnaRigaRifiutata_NonScriveNulla()
        {
            var dati = _editor.Leggi("flotte");
            Treno(dati, "ETR421", 18)["software_elo"] = "02.02";
            Treno(dati, "ETR421", 20)["treno"] = 19L; // c'è già

            var errore = Assert.Throws<SqliteException>(() => _editor.Salva(dati));

            Assert.Equal(2067, errore.SqliteExtendedErrorCode); // SQLITE_CONSTRAINT_UNIQUE
            Assert.Equal(2, dati.GetChanges()!.Rows.Count);
            Assert.Equal("00.00.0009", Treno(_editor.Leggi("flotte"), "ETR421", 18)["software_elo"]);
        }

        [Fact]
        public void AggiungiEdElimina()
        {
            long prima = _editor.Aggiungi("flotte");
            long seconda = _editor.Aggiungi("flotte"); // due di fila, senza aver compilato la prima

            var dati = _editor.Leggi("flotte");
            Assert.Equal([prima, seconda], dati.Rows.Cast<DataRow>().TakeLast(2).Select(r => (long)r["id"]));
            Assert.Equal([1L, 2L], dati.Rows.Cast<DataRow>().TakeLast(2).Select(r => (long)r["treno"]));

            Assert.True(_editor.Elimina("flotte", prima));
            Assert.False(_editor.Elimina("flotte", prima));
            Assert.Equal(131, _editor.Leggi("flotte").Rows.Count);

            _editor.Aggiungi("indirizzi_email");
            Assert.Equal("email@example.com", Assert.Single(_editor.Leggi("indirizzi_email").Rows.Cast<DataRow>())["email"]);
        }

        /// <summary>Ciò che l'utente toglie o cambia resta così: i dati iniziali si scrivono una volta sola.</summary>
        [Fact]
        public void RiaprendoIlDatabase_IDatiInizialiNonTornano()
        {
            var dati = _editor.Leggi("flotte");
            Treno(dati, "ETR421", 18)["software_elo"] = "02.02";
            _editor.Salva(dati);
            _editor.Elimina("flotte", (long)Treno(dati, "ETR521-S1", 75)["id"]);

            new DatabaseFiorenza(_cartella.FullName).Prepara();

            var dopo = _editor.Leggi("flotte");
            Assert.Equal(129, dopo.Rows.Count);
            Assert.Equal("02.02", Treno(dopo, "ETR421", 18)["software_elo"]);
        }

        [Fact]
        public void TabellaInesistente_Rifiutata()
        {
            Assert.Throws<ArgumentException>(() => _editor.Leggi("flotte; DROP TABLE flotte"));
            Assert.Throws<ArgumentException>(() => _editor.Aggiungi("treni"));
        }
    }
}
