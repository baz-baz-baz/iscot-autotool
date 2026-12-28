using System;
using System.Collections.Generic;
using System.Data;
using System.IO;
using System.Linq;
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

        /// <summary>Ciò che nel frattempo cambia nel file: SharePoint, o un'altra scheda.</summary>
        private void Esegui(string sql)
        {
            using var connessione = _database.ApriConnessione();
            using var comando = connessione.CreateCommand();
            comando.CommandText = sql;
            Assert.NotEqual(0, comando.ExecuteNonQuery());
        }

        // ------------------------------------------------------------------ dati iniziali

        [Fact]
        public void DatiIniziali_UnaRigaPerTreno_NellaTabellaFlotte()
        {
            Assert.Equal(["flotte", "indirizzi_email"], _editor.Nomi());

            var dati = _editor.Leggi("flotte");
            Assert.Equal(["id", "tipo", "treno", "software", "note"], dati.Columns.Cast<DataColumn>().Select(c => c.ColumnName));
            Assert.Equal([("ETR421", 54), ("ETR521-S1", 71), ("ETR521", 5)],
                dati.Rows.Cast<DataRow>().GroupBy(r => (string)r["tipo"]).Select(g => (g.Key, g.Count())));
            Assert.Equal(new StatoDatabaseFiorenza(DatabaseFiorenza.VersioneCorrente, 3, 130, 0), _database.LeggiStato());
        }

        /// <summary>Il software è scritto com'è nella colonna SW del report, STB solo sugli ETR521; le note sono dell'utente: vuote.</summary>
        [Fact]
        public void DatiIniziali_SoftwareComeNelReport_NoteVuote()
        {
            var treni = _editor.Leggi("flotte").Rows.Cast<DataRow>().ToList();

            Assert.Equal(new Dictionary<(string, string), int>
            {
                [("ETR421", "ELO_ERTMS_BL3_02.02.B06 CR2")] = 41,
                [("ETR421", "ELO 00.00.0009")] = 13,
                [("ETR521-S1", "ELO_ERTMS_BL3_02.02.B06 CR2")] = 57,
                [("ETR521-S1", "ELO 00.00.0009")] = 14,
                [("ETR521", "STB 08.00.0015")] = 5,
            }, treni.GroupBy(r => ((string)r["tipo"], (string)r["software"])).ToDictionary(g => g.Key, g => g.Count()));
            Assert.All(treni, r => Assert.Equal(DBNull.Value, r["note"]));
        }

        // ------------------------------------------------------------------ modifiche

        [Fact]
        public void Salva_ScriveSoloLeRigheModificate_CellaVuotaDiventaNull()
        {
            var dati = _editor.Leggi("flotte");
            Assert.Equal(0, _editor.Salva(dati));

            Treno(dati, "ETR421", 18)["software"] = " ELO_ERTMS_BL3_02.02.B06 CR2 ";
            Treno(dati, "ETR421", 19)["software"] = "  ";
            Assert.Equal(2, _editor.Salva(dati));
            Assert.Null(dati.GetChanges());

            var dopo = _editor.Leggi("flotte");
            Assert.Equal("ELO_ERTMS_BL3_02.02.B06 CR2", Treno(dopo, "ETR421", 18)["software"]);
            Assert.Equal(DBNull.Value, Treno(dopo, "ETR421", 19)["software"]);
            Assert.Equal(130, dopo.Rows.Count);
        }

        /// <summary>
        /// Con la griglia aperta SharePoint aggiorna il software: salvando la nota di quel treno si scrive solo la nota. Le celle nulle, riempite,
        /// svuotate o riscritte uguali valgono per ciò che sono.
        /// </summary>
        [Fact]
        public void Salva_SoloLeCelleCambiate_IlRestoLoTieneIlFile()
        {
            var dati = _editor.Leggi("flotte");
            Esegui("UPDATE flotte SET software = 'ELO_ERTMS_BL3_02.02.B06 CR2', note = 'di un collega' WHERE tipo = 'ETR421' AND treno IN (18, 19, 20);");

            Treno(dati, "ETR421", 18)["note"] = "vista in officina";
            Treno(dati, "ETR421", 19)["software"] = "";
            Treno(dati, "ETR421", 20)["note"] = "  "; // era vuota e resta vuota: niente da scrivere
            Assert.Equal(2, _editor.Salva(dati));
            Assert.Null(dati.GetChanges());

            var dopo = _editor.Leggi("flotte");
            Assert.Equal([("ELO_ERTMS_BL3_02.02.B06 CR2", "vista in officina"), (DBNull.Value, "di un collega"), ("ELO_ERTMS_BL3_02.02.B06 CR2", "di un collega")],
                new[] { 18L, 19L, 20L }.Select(n => (Treno(dopo, "ETR421", n)["software"], Treno(dopo, "ETR421", n)["note"])));
        }

        /// <summary>Un treno tolto nel frattempo: non si dice «Salvata 1 riga.», e ciò che si è scritto resta in griglia.</summary>
        [Fact]
        public void Salva_RigaSparitaNelFrattempo_LoDice_ENonScriveNulla()
        {
            var dati = _editor.Leggi("flotte");
            Esegui("DELETE FROM flotte WHERE tipo = 'ETR421' AND treno = 19;");
            Treno(dati, "ETR421", 18)["note"] = "ok";
            Treno(dati, "ETR421", 19)["note"] = "ok";

            Assert.Contains("la riga «ETR421 19» non c'è più", Assert.Throws<InvalidDataException>(() => _editor.Salva(dati)).Message);

            Assert.Equal(2, dati.GetChanges()!.Rows.Count);
            Assert.Equal(DBNull.Value, Treno(_editor.Leggi("flotte"), "ETR421", 18)["note"]);
        }

        /// <summary>Qui cambia il tipo, e intanto da SharePoint è arrivato un software che quel tipo non può avere: la riga che ne verrebbe si rifiuta.</summary>
        [Fact]
        public void Salva_LeRegoleValgonoPerLaRigaCheNeViene()
        {
            Esegui("UPDATE flotte SET software = NULL WHERE tipo = 'ETR421' AND treno = 18;");
            var dati = _editor.Leggi("flotte");
            Treno(dati, "ETR421", 18)["tipo"] = "ETR521";
            Esegui("UPDATE flotte SET software = 'ELO 00.00.0009' WHERE tipo = 'ETR421' AND treno = 18;");

            Assert.Contains("software ELO su un ETR521 (arrivato intanto", Assert.Throws<InvalidDataException>(() => _editor.Salva(dati)).Message);

            Assert.NotNull(dati.GetChanges());
            Assert.Equal("ELO 00.00.0009", Treno(_editor.Leggi("flotte"), "ETR421", 18)["software"]);
        }

        /// <summary>Un valore rifiutato: non si salva nemmeno la riga buona, e le modifiche restano da correggere.</summary>
        [Fact]
        public void Salva_ConUnaRigaRifiutata_NonScriveNulla()
        {
            var dati = _editor.Leggi("flotte");
            Treno(dati, "ETR421", 18)["software"] = "ELO_ERTMS_BL3_02.02.B06 CR2";
            Treno(dati, "ETR421", 20)["treno"] = 19L; // c'è già

            var errore = Assert.Throws<SqliteException>(() => _editor.Salva(dati));

            Assert.Equal(2067, errore.SqliteExtendedErrorCode); // SQLITE_CONSTRAINT_UNIQUE
            Assert.Equal(2, dati.GetChanges()!.Rows.Count);
            Assert.Equal("ELO 00.00.0009", Treno(_editor.Leggi("flotte"), "ETR421", 18)["software"]);
        }

        /// <summary>Le stesse regole del file condiviso, e valgono solo per ciò che si salva: una riga nuova lasciata a metà non blocca le altre.</summary>
        [Fact]
        public void Salva_LeRegoleDeiTreni()
        {
            _editor.Aggiungi("flotte");
            var dati = _editor.Leggi("flotte");
            Treno(dati, "ETR421", 18)["note"] = "ok";
            Assert.Equal(1, _editor.Salva(dati));

            Treno(dati, "Nuovo", 1)["software"] = "ELO 1";
            Assert.Contains("«Nuovo» non è una flotta", Assert.Throws<InvalidDataException>(() => _editor.Salva(dati)).Message);
            Treno(dati, "Nuovo", 1)["tipo"] = "ETR521";
            Assert.Contains("software ELO su un ETR521", Assert.Throws<InvalidDataException>(() => _editor.Salva(dati)).Message);
            Treno(dati, "ETR521", 1)["software"] = "STB 08.00.0015";
            Assert.Equal(1, _editor.Salva(dati));
        }

        [Fact]
        public void Regole_VuotiERefusiDiTrascinamento_SegnalatiSenzaRifiutarli()
        {
            const string solita = "ELO_ERTMS_BL3_02.02.B06 CR2";
            var treni = Enumerable.Range(1, 5).Select(n => ("ETR421", $"{n}", solita)).ToList();
            Assert.Empty(RegoleTreni.DaControllare([.. treni, ("ETR421", "6", "ELO 00.00.0009"), ("ETR421", "7", "ELO_ERTMS_BL3_02.02.B06 CR1")]));

            var strani = RegoleTreni.DaControllare([.. treni, ("ETR421", "8", solita.Replace("CR2", "CR3")), ("ETR521-S1", "9", solita.Replace("CR2", "CR4")), ("ETR521", "24", "")]);
            Assert.Equal(["ETR521 24 senza software", $"ETR421 8 è l'unico con «{solita.Replace("CR2", "CR3")}», gli altri hanno «{solita}»",
                          $"ETR521-S1 9 è l'unico con «{solita.Replace("CR2", "CR4")}», gli altri hanno «{solita}»"], strani);
            Assert.All(treni, t => Assert.Null(RegoleTreni.Difetto(t.Item1, t.Item2, t.Item3)));

            // Una versione nuova su più treni è un aggiornamento vero; i treni di partenza non hanno nulla di strano.
            Assert.Empty(RegoleTreni.DaControllare([.. treni, ("ETR421", "8", "ELO_ERTMS_BL3_02.02.B06 CR3"), ("ETR421", "9", "ELO_ERTMS_BL3_02.02.B06 CR3")]));
            Assert.Empty(RegoleTreni.DaControllare(DatabaseFiorenza.TreniIniziali().Select(t => (t.Tipo, $"{t.Treno}", t.Software))));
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
            Treno(dati, "ETR421", 18)["software"] = "ELO_ERTMS_BL3_02.02.B06 CR2";
            _editor.Salva(dati);
            _editor.Elimina("flotte", (long)Treno(dati, "ETR521-S1", 75)["id"]);

            new DatabaseFiorenza(_cartella.FullName).Prepara();

            var dopo = _editor.Leggi("flotte");
            Assert.Equal(129, dopo.Rows.Count);
            Assert.Equal("ELO_ERTMS_BL3_02.02.B06 CR2", Treno(dopo, "ETR421", 18)["software"]);
        }

        [Fact]
        public void TabellaInesistente_Rifiutata()
        {
            Assert.Throws<ArgumentException>(() => _editor.Leggi("flotte; DROP TABLE flotte"));
            Assert.Throws<ArgumentException>(() => _editor.Aggiungi("treni"));
        }
    }
}
