using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PersonalAutomationTool.Sites.ImcFiorenza.ReportInterventi;
using PersonalAutomationTool.Tests.Siti.ImcFiorenza.Interventi;
using Xunit;

namespace PersonalAutomationTool.Tests.Siti.ImcFiorenza.ReportInterventi
{
    /// <summary>Il giro del report fra SharePoint e «work», in cartelle temporanee: nulla si perde e nulla si sovrascrive.</summary>
    public sealed class GestioneReportTests : IDisposable
    {
        private const string Treno = "ETR522-017", Altro = "Report Interventi Treno Rock ETR421-521FNM 211226 07_00 Neri B.xlsx";
        private readonly CantiereDiProva _c = new();

        public void Dispose() => _c.Dispose();

        private string InWork => Path.Combine(_c.Work.Percorso, ReportDiProva.Nome);
        private string Vecchi => Path.Combine(_c.CartellaReport, GestioneReport.NomeVecchi);
        private static Dictionary<string, string> Valori(string ticket) => new() { ["D"] = ticket, ["I"] = "1:15", ["Z"] = "" };

        [Fact]
        public void Giro_SpostaScriviRiporta()
        {
            ReportDiProva.SuDisco(_c.CartellaReport);
            Assert.Null(_c.Gestione.Cerca([Treno])); // su SharePoint non si guarda: prenderlo lo decide il tecnico

            Assert.Equal((InWork, false), _c.Gestione.Sposta([Treno]));
            Assert.Empty(ReportDiProva.Nomi(_c.CartellaReport));
            Assert.Equal([ReportDiProva.Nome], ReportDiProva.Nomi(Vecchi));
            Assert.Equal((InWork, true), _c.Gestione.Sposta([Treno])); // due clic non fanno danni
            Assert.Equal(InWork, _c.Gestione.Cerca([Treno]));

            // Ogni volta una riga nuova, anche con gli stessi dati.
            Assert.Equal([("Interventi Service 2026", 3), ("Interventi Service 2026", 4)], new[] { "1250031", "1250031" }.Select(t => _c.Gestione.Scrivi(InWork, Valori(t))).ToList());

            var (nome, altro) = _c.Gestione.Riporta(InWork, "Verdi M");
            Assert.Equal(("Report Interventi Treno Rock ETR421-521FNM 221226 02_00 Verdi M.xlsx", null), (nome, altro));
            Assert.Equal([nome], ReportDiProva.Nomi(_c.CartellaReport));
            Assert.False(File.Exists(InWork));
            var riga = new FileReport(File.ReadAllBytes(Path.Combine(_c.CartellaReport, nome))).Riga(4);
            Assert.Equal(("103", "1250031", "01:15"), (riga["A"], riga["D"], riga["I"]));
            Assert.Equal(ReportDiProva.Crea().Length, File.ReadAllBytes(Path.Combine(Vecchi, ReportDiProva.Nome)).Length);
        }

        /// <summary>Prima la cartella dell'intervento, poi «work»; quello che si sta usando resta quello.</summary>
        [Fact]
        public void Cerca_DoveIlTecnicoLoHaMesso()
        {
            string fuori = ReportDiProva.SuDisco(_c.Work.Percorso), dentro = ReportDiProva.SuDisco(Path.Combine(_c.Work.Percorso, Treno), Altro);
            Assert.Equal((dentro, fuori, fuori), (_c.Gestione.Cerca([Treno]), _c.Gestione.Cerca(["ETR522-099"]), _c.Gestione.Cerca([Treno], attuale: fuori)));
            File.Delete(fuori);
            Assert.Equal(dentro, _c.Gestione.Cerca([Treno], attuale: fuori));
        }

        /// <summary>Un collega che apre e salva il file fra una lettura e l'altra: non si lavora su quello vecchio.</summary>
        [Fact]
        public void FileCambiato_SiRilegge()
        {
            ReportDiProva.SuDisco(_c.Work.Percorso);
            Assert.Equal(2, _c.Gestione.Leggi(InWork).Ultima);
            Assert.Same(_c.Gestione.Leggi(InWork), _c.Gestione.Leggi(InWork));
            File.WriteAllBytes(InWork, new FileReport(ReportDiProva.Crea()).Scrivi(new Dictionary<int, IReadOnlyDictionary<string, string>> { [3] = new Dictionary<string, string> { ["D"] = "1" } }));
            Assert.Equal(4, _c.Gestione.Scrivi(InWork, Valori("2")).Riga);
        }

        [Fact]
        public void Vecchi_NonSiSovrascrivono()
        {
            ReportDiProva.SuDisco(Vecchi, contenuto: [1, 2, 3]);
            ReportDiProva.SuDisco(_c.CartellaReport);
            _c.Gestione.Sposta([Treno]);
            Assert.Equal([Path.GetFileNameWithoutExtension(ReportDiProva.Nome) + " (2).xlsx", ReportDiProva.Nome], ReportDiProva.Nomi(Vecchi));
            Assert.Equal([1, 2, 3], File.ReadAllBytes(Path.Combine(Vecchi, ReportDiProva.Nome)));
        }

        [Fact]
        public void QuandoNonSiPuò_IlReportRestaDovE()
        {
            Assert.Contains("OneDrive", Assert.Throws<ErroreReport>(() => _c.Gestione.Sposta([Treno])).Message);
            Directory.CreateDirectory(_c.CartellaReport);
            Assert.Contains("collega", Assert.Throws<ErroreReport>(() => _c.Gestione.Sposta([Treno])).Message);

            string file = ReportDiProva.SuDisco(_c.CartellaReport);
            using (new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                Assert.Contains("aperto in un altro programma", Assert.Throws<ErroreReport>(() => _c.Gestione.Sposta([Treno])).Message);
            Assert.True(File.Exists(file));

            // In «work» ce n'è già uno con lo stesso nome: quale sia quello buono lo sa solo il tecnico.
            ReportDiProva.SuDisco(_c.Work.Percorso, contenuto: [1, 2, 3]);
            Assert.Contains("stesso nome", Assert.Throws<ErroreReport>(() => _c.Gestione.Sposta([Treno])).Message);
            Assert.True(File.Exists(file));
            Assert.Equal([1, 2, 3], File.ReadAllBytes(InWork));
        }

        /// <summary>Gli errori di Windows sono in inglese e nominano file provvisori: al tecnico si dice quale report, e in italiano.</summary>
        [Fact]
        public void ErroriDiFile_DettiInItaliano()
        {
            ReportDiProva.SuDisco(_c.CartellaReport);
            using (new SolaLettura(_c.CartellaReport))
                Assert.Equal($"Windows non permette di leggere o scrivere «{ReportDiProva.Nome}». Se è aperto in un altro programma, chiudilo e riprova.",
                    Assert.Throws<ErroreReport>(() => _c.Gestione.Sposta([Treno])).Message);

            _c.Gestione.Sposta([Treno]);
            File.SetAttributes(InWork, FileAttributes.ReadOnly);
            Assert.StartsWith($"Windows non permette di leggere o scrivere «{ReportDiProva.Nome}»", Assert.Throws<ErroreReport>(() => _c.Gestione.Scrivi(InWork, Valori("1"))).Message);
            File.SetAttributes(InWork, FileAttributes.Normal);

            File.Delete(InWork);
            string sparito = $"«{ReportDiProva.Nome}» è sparito nel frattempo.";
            Assert.Equal(sparito, Assert.Throws<ErroreReport>(() => _c.Gestione.Leggi(InWork)).Message);
            Assert.Equal(sparito, Assert.Throws<ErroreReport>(() => _c.Gestione.Riporta(InWork, "Verdi M")).Message);
        }

        /// <summary>Mentre il report era via, un collega ne ha messo un altro: nessuno dei due si tocca, e il tecnico lo viene a sapere.</summary>
        [Fact]
        public void Riporta_DiceSeCeNeUnAltro()
        {
            ReportDiProva.SuDisco(_c.CartellaReport);
            _c.Gestione.Sposta([Treno]);
            ReportDiProva.SuDisco(_c.CartellaReport, Altro);
            var (nome, altro) = _c.Gestione.Riporta(InWork, "Verdi M");
            Assert.Equal(Altro, altro);
            Assert.Equal([Altro, nome], ReportDiProva.Nomi(_c.CartellaReport));
        }

        [Fact]
        public void NienteDaScrivere_OFormatoVecchio()
        {
            ReportDiProva.SuDisco(_c.Work.Percorso);
            byte[] prima = File.ReadAllBytes(InWork);
            Assert.Contains("tutti vuoti", Assert.Throws<ErroreReport>(() => _c.Gestione.Scrivi(InWork, new Dictionary<string, string> { ["D"] = " " })).Message);
            using (new FileStream(InWork, FileMode.Open, FileAccess.Read, FileShare.Read))
                Assert.Contains("aperto in un altro programma", Assert.Throws<ErroreReport>(() => _c.Gestione.Scrivi(InWork, Valori("1"))).Message);
            Assert.Equal(prima, File.ReadAllBytes(InWork));
            Assert.Contains("formato vecchio", Assert.Throws<ErroreReport>(() => _c.Gestione.Leggi(ReportDiProva.SuDisco(_c.Work.Percorso, "Report Interventi.xls"))).Message);
        }

        [Theory]
        [InlineData("Report Interventi Treno Rock ETR421-521FNM 201226 08_15 Bianchi A.xlsx", "Report Interventi Treno Rock ETR421-521FNM 221226 02_00 Verdi M.xlsx")]
        [InlineData("Report Interventi.xlsx", "Report Interventi Treno Rock ETR421-521FNM 221226 02_00 Verdi M.xlsx")]
        public void NomeNuovo(string prima, string atteso) => Assert.Equal(atteso, GestioneReport.NomeNuovo(prima, _c.Adesso, "Verdi M"));
    }
}
