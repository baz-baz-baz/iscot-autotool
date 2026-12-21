using System;
using System.IO;
using System.Linq;
using Microsoft.Data.Sqlite;
using PersonalAutomationTool.Sites.ImcFiorenza.Dati;
using Xunit;
using static PersonalAutomationTool.Tests.Siti.ImcFiorenza.ReportDiProva;

namespace PersonalAutomationTool.Tests.Siti.ImcFiorenza
{
    /// <summary>
    /// L'import del report nel database di Fiorenza: lettura di un .xlsx vero, un record per treno, import ripetibile e
    /// tutto-o-niente, verifiche a mano che sopravvivono. Cartella temporanea, report inventati.
    /// </summary>
    public sealed class ArchivioSoftwareTests : IDisposable
    {
        private static readonly DateTime Adesso = new(2026, 12, 21, 15, 40, 0);

        private readonly DirectoryInfo _cartella = Directory.CreateTempSubdirectory("PatTests_archiviofiorenza_");
        private readonly DatabaseFiorenza _database;
        private readonly ArchivioSoftware _archivio;

        public ArchivioSoftwareTests()
        {
            _database = new DatabaseFiorenza(_cartella.FullName);
            _database.Prepara();
            _archivio = new ArchivioSoftware(_database);
        }

        public void Dispose()
        {
            try { _cartella.Delete(recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        private SoftwareTreno Software(string numero) => _archivio.LeggiTreni().Single(t => t.Numero == numero).Software!;

        // ------------------------------------------------------------------ lettura del file

        [Fact]
        public void FileVero_RigheNascosteEDateMiste()
        {
            string file = SuFile(_cartella.FullName, "Report Interventi.xlsx",
                (new DateTime(2026, 1, 13), "ETR421", "Treno 19 Cab 1 ", "ELO 00.00.0009"),
                ("19/12/2026", "ETR421", "Treno 19 Cab2", Elo0202),
                (null, "ETR521", "Treno 24 Cab 1", "STB 08.00.0015"),
                ("non una data", "ETR521", "Treno 24 Cab 2", "STB 08.00.0015"));

            var report = LettoreReportInterventi.Leggi(file);

            Assert.Equal("Report Interventi.xlsx", report.NomeFile);
            Assert.Equal(64, report.Impronta.Length);
            Assert.Equal(80, report.TreniElencati.Count);
            Assert.Equal(
            [
                new RigaReport(2, new DateOnly(2026, 1, 13), "ETR421", "Treno 19 Cab 1", "ELO 00.00.0009"),
                new RigaReport(3, new DateOnly(2026, 12, 19), "ETR421", "Treno 19 Cab2", Elo0202),
                new RigaReport(4, new DateOnly(2026, 3, 9), "ETR521", "Treno 24 Cab 1", "STB 08.00.0015"), // DATA CHIAMATA
                new RigaReport(5, null, "ETR521", "Treno 24 Cab 2", "STB 08.00.0015"),
            ], report.Righe);
        }

        /// <summary>Il report si importa anche mentre un collega lo tiene aperto in Excel, e non viene modificato.</summary>
        [Fact]
        public void FileApertoDaAltri_SiLeggeENonCambia()
        {
            string file = SuFile(_cartella.FullName, "aperto.xlsx", ("01/02/2026", "ETR421", "Treno 19 Cab 1", Elo0202));
            byte[] prima = File.ReadAllBytes(file);

            using (new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite))
                Assert.Equal(1, _archivio.Importa(file).Treni);

            Assert.Equal(prima, File.ReadAllBytes(file));
        }

        [Fact]
        public void FileCheNonEUnReport_RifiutatoEDatabaseIntatto()
        {
            string testo = Path.Combine(_cartella.FullName, "finto.xlsx");
            File.WriteAllText(testo, "non è un file Excel");
            string altro = Path.Combine(_cartella.FullName, "altro.xlsx");
            using (var libro = new ClosedXML.Excel.XLWorkbook())
            {
                libro.AddWorksheet("Foglio1").Cell(1, 1).Value = "Nome";
                libro.SaveAs(altro);
            }

            Assert.Contains("non è un file Excel", Assert.Throws<ReportNonValidoException>(() => _archivio.Importa(testo)).Message);
            Assert.Contains("VERSIONE SW PRESENTE", Assert.Throws<ReportNonValidoException>(() => _archivio.Importa(altro)).Message);
            Assert.True(_database.LeggiStato().Vuoto);
            Assert.Null(_archivio.LeggiUltimaImportazione());
        }

        // ------------------------------------------------------------------ import

        [Fact]
        public void Importa_UnRecordPerTreno_RifattoNonCambiaNulla()
        {
            var report = InMemoria([
                .. Volte(6, "ETR421", "Treno 24 Cab 1", "ELO 00.00.0009"), ("ETR421", "Treno 24 Cab 2", Elo0202),
                .. Volte(6, "ETR521", "Treno 24 Cab 1", "STB 08.00.0015"), ("ETR421", "Treno 60 Cab 1", ""), ("ETR621", "Treno 24 Cab 1", "ELO 00.00.0009")]);

            var primo = _archivio.Importa(report, Adesso);
            var treni = _archivio.LeggiTreni();
            var secondo = _archivio.Importa(report, Adesso.AddHours(1));

            Assert.Equal((3, 3, 0, 1), (primo.Treni, primo.Nuovi, primo.Cambiati, primo.RigheEscluse));
            Assert.Equal((3, 0, 0, 1), (secondo.Treni, secondo.Nuovi, secondo.Cambiati, secondo.RigheEscluse));
            Assert.Empty(secondo.Retrocessi);
            Assert.Empty(secondo.NonNelReport);
            Assert.Equal(["ETR421 24 02.02", "ETR421 60 ", "ETR521 24 08.00.0015"], treni.Select(t => $"{t.Flotta} {t.Numero} {t.Software?.Versione}"));
            Assert.Equal(treni, _archivio.LeggiTreni());

            Assert.Equal(new ImportazioneRegistrata(Adesso.AddHours(1), "prova.xlsx", 15, 3), _archivio.LeggiUltimaImportazione());
            Assert.Equal("La flotta non è di IMC Fiorenza", Assert.Single(_archivio.LeggiRigheEscluse()).Motivo);
        }

        [Fact]
        public void ImportSuccessivo_AggiornaSegnalaIRetrocessiENonCancella()
        {
            _archivio.Importa(InMemoria(("ETR421", "Treno 15 Cab 1", "ELO 00.00.0009"), ("ETR421", "Treno 16 Cab 1", Elo0202), ("ETR421", "Treno 17 Cab 1", Elo0202)), Adesso);

            var esito = _archivio.Importa(InMemoria(("ETR421", "Treno 15 Cab 1", Elo0202), ("ETR421", "Treno 16 Cab 1", "ELO 00.00.0009")), Adesso);

            Assert.Equal((0, 2), (esito.Nuovi, esito.Cambiati));
            Assert.Equal(["ETR421 16 (02.02 → 00.00.0009)"], esito.Retrocessi);
            Assert.Equal(["ETR421 17"], esito.NonNelReport);
            Assert.Equal(["02.02", "00.00.0009", "02.02"], _archivio.LeggiTreni().Select(t => t.Software!.Versione));
        }

        [Fact]
        public void NessunTrenoDelCantiere_Rifiutato()
        {
            _archivio.Importa(InMemoria(("ETR421", "Treno 15 Cab 1", Elo0202)), Adesso);

            Assert.Throws<ReportNonValidoException>(() => _archivio.Importa(InMemoria(("ETR621", "Treno 15 Cab 1", Elo0202)), Adesso));

            Assert.Equal("02.02", Software("15").Versione);
        }

        /// <summary>Un errore a metà import non lascia mezzo report nel database.</summary>
        [Fact]
        public void ErroreAMeta_IlDatabaseRestaComEra()
        {
            _archivio.Importa(InMemoria(("ETR421", "Treno 15 Cab 1", "ELO 00.00.0009")), Adesso);
            using (var connessione = _database.ApriConnessione())
            using (var comando = connessione.CreateCommand())
            {
                comando.CommandText = "CREATE TRIGGER guasto BEFORE INSERT ON treni WHEN NEW.numero = '17' BEGIN SELECT RAISE(ABORT, 'guasto'); END;";
                comando.ExecuteNonQuery();
            }

            Assert.Throws<SqliteException>(() =>
                _archivio.Importa(InMemoria(("ETR421", "Treno 15 Cab 1", Elo0202), ("ETR421", "Treno 17 Cab 1", Elo0202)), Adesso.AddDays(1)));

            Assert.Equal("00.00.0009", Software("15").Versione);
            Assert.Equal(Adesso, _archivio.LeggiUltimaImportazione()!.EseguitaIl);
        }

        // ------------------------------------------------------------------ verifiche

        [Fact]
        public void Verifica_VinceSugliImport_EAnnullarlaRiportaAlReport()
        {
            var report = InMemoria([("ETR421", "Treno 42 Cab 1", Elo0202), ("ETR421", "Treno 42 Cab 2", Elo0202), .. Volte(4, "ETR421", "Treno 42 Cab 1", "ELO 00.00.0009")]);
            _archivio.Importa(report, Adesso);
            Assert.True(Software("42").DaVerificare);

            _archivio.Verifica(Software("42"), "00.00.0009", Adesso);
            var verificato = Software("42");
            Assert.Equal(("00.00.0009", "02.02", false, Adesso), (verificato.Versione, verificato.VersioneReport, verificato.DaVerificare, verificato.VerificataIl));

            _archivio.Importa(report, Adesso.AddDays(1));
            Assert.Equal(verificato, Software("42"));

            _archivio.AnnullaVerifica(Software("42"));
            var dopo = Software("42");
            Assert.Equal(("02.02", true, null), (dopo.Versione, dopo.DaVerificare, dopo.VerificataIl));
        }

        /// <summary>Il treno verificato a 00.00.0009 viene poi aggiornato davvero: la verifica resta, ma torna da controllare.</summary>
        [Fact]
        public void VersionePiuRecenteDopoLaVerifica_TornaDaVerificare()
        {
            (string, string, string)[] vecchie = [("ETR421", "Treno 42 Cab 1", Elo0202), ("ETR421", "Treno 42 Cab 1", "ELO 00.00.0009")];
            _archivio.Importa(InMemoria(vecchie), Adesso);
            _archivio.Verifica(Software("42"), "00.00.0009", Adesso);

            _archivio.Importa(InMemoria([.. vecchie, ("ETR421", "Treno 42 Cab 1", Elo0202)]), Adesso.AddDays(7));

            var software = Software("42");
            Assert.Equal("00.00.0009", software.Versione);
            Assert.True(software.DaVerificare);
            Assert.Equal("Dopo la verifica (00.00.0009) il report registra 02.02.", software.Avviso);
        }

        [Fact]
        public void Verifica_VersioneDiUnAltraFamiglia_Rifiutata()
        {
            _archivio.Importa(InMemoria(("ETR421", "Treno 42 Cab 1", Elo0202)), Adesso);

            Assert.Throws<ArgumentException>(() => _archivio.Verifica(Software("42"), "08.00.0015"));
            Assert.Null(Software("42").VerificataIl);
        }
    }
}
