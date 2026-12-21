using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using ClosedXML.Excel;
using PersonalAutomationTool.Sites.ImcAvMilano.Modules.Verifiche;
using Xunit;

namespace PersonalAutomationTool.Tests.Modules.Verifiche
{
    /// <summary>
    /// Il contorno del monitoraggio in tempo reale di VERIFICHE (§6.1-quadragies-novies di
    /// PROJECT_MEMORY.md): quali file contano per watcher e lettura, la lettura di un foglio aperto in Excel
    /// da un collega, il testo della notifica, il modello che la tabella osserva.
    /// </summary>
    public sealed class VerificheMonitoraggioTests : IDisposable
    {
        private readonly DirectoryInfo _cartella = Directory.CreateTempSubdirectory("VerificheMonitoraggioTests_");

        public void Dispose()
        {
            try { _cartella.Delete(recursive: true); } catch (IOException) { }
        }

        // ------------------------------------------------------------------------------------------
        // Quali file contano
        // ------------------------------------------------------------------------------------------

        [Theory]
        [InlineData(@"C:\Hitachi Group\Interventi ETR500\Verifiche ETR500 240826 21_36 Rossi.xlsx", true)]
        [InlineData(@"C:\Hitachi Group\Interventi ETR500\VERIFICHE etr500.XLSX", true)]
        [InlineData(@"C:\Hitachi Group\Interventi ETR500\~$Verifiche ETR500.xlsx", false)]        // lock di Excel
        [InlineData(@"C:\Hitachi Group\Interventi ETR500\Verifiche ETR500.xlsx~RF1a2b.TMP", false)] // temporaneo di Excel
        [InlineData(@"C:\Hitachi Group\Interventi ETR500\8CDE1A10", false)]                        // temporaneo senza estensione
        [InlineData(@"C:\Hitachi Group\Interventi ETR500\Verifiche ETR500.xls", false)]
        [InlineData(@"C:\Hitachi Group\Interventi ETR500\Verifiche OLD\Verifiche ETR500.xlsx", false)]
        [InlineData(@"C:\Hitachi Group\Interventi ETR500\Archivio\Verifiche ETR500.xlsx", false)]
        [InlineData(@"C:\Hitachi Group\Interventi ETR500\Report Interventi ETR500.xlsx", false)]
        [InlineData("", false)]
        [InlineData(null, false)]
        public void EFileSorgente_SoloIFileCheIlModuloLeggeDavvero(string? percorso, bool atteso) =>
            Assert.Equal(atteso, VerificheViewModel.EFileSorgente(percorso));

        // ------------------------------------------------------------------------------------------
        // Lettura di un foglio aperto da un collega
        // ------------------------------------------------------------------------------------------

        private string CreaFoglioVerifiche(params (string Treno, string Loco, string Avaria)[] righe)
        {
            string percorso = Path.Combine(_cartella.FullName, "Verifiche ETR500.xlsx");
            using var workbook = new XLWorkbook();
            var foglio = workbook.AddWorksheet("Verifiche");
            foglio.Cell(1, 1).Value = "TRENO";
            foglio.Cell(1, 2).Value = "LOCO";
            foglio.Cell(1, 3).Value = "Avaria segnalata da ING/SVI";
            for (int i = 0; i < righe.Length; i++)
            {
                foglio.Cell(i + 2, 1).Value = righe[i].Treno;
                foglio.Cell(i + 2, 2).Value = righe[i].Loco;
                foglio.Cell(i + 2, 3).Value = righe[i].Avaria;
            }
            workbook.SaveAs(percorso);
            return percorso;
        }

        [Fact]
        public void Read_FoglioApertoInExcelDaUnCollega_SiLeggeSenzaErrori()
        {
            string percorso = CreaFoglioVerifiche(("ETR500 12", "1234", "porta bloccata"));
            using var excel = new FileStream(percorso, FileMode.Open, FileAccess.ReadWrite, FileShare.Read);

            var righe = VerificheExcelReader.Read(percorso);

            var riga = Assert.Single(righe);
            Assert.Equal("ETR500 12", riga.Treno);
            Assert.Equal(2, riga.RowNumber);
        }

        [Fact]
        public void Read_SubitoDopo_IlCollegaPuoSalvare()
        {
            // Il salvataggio di Excel rinomina l'originale e mette il nuovo file al suo posto: nessun handle
            // di questa applicazione deve restare a impedirlo.
            string percorso = CreaFoglioVerifiche(("ETR500 12", "1234", "porta bloccata"));

            _ = VerificheExcelReader.Read(percorso);

            string temporaneo = percorso + "~RF1a2b.TMP";
            File.Move(percorso, temporaneo);
            File.Move(temporaneo, percorso);
            using (new FileStream(percorso, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
        }

        [Fact]
        public void Read_DaFlussoInMemoria_UgualeAllaLetturaDaFile()
        {
            string percorso = CreaFoglioVerifiche(("1", "A", "x"), ("2", "B", "y"));
            using var copia = new MemoryStream(File.ReadAllBytes(percorso));

            Assert.Equal(VerificheExcelReader.Read(percorso), VerificheExcelReader.Read(copia));
        }

        // ------------------------------------------------------------------------------------------
        // Testo della notifica
        // ------------------------------------------------------------------------------------------

        [Theory]
        [InlineData(1, 0, "+1 verifica aggiunta")]
        [InlineData(2, 0, "+2 verifiche aggiunte")]
        [InlineData(0, 1, "-1 verifica rimossa")]
        [InlineData(0, 3, "-3 verifiche rimosse")]
        [InlineData(2, 1, "+2 verifiche aggiunte, -1 verifica rimossa")]
        public void Riepilogo_SingolareEPlurale(int aggiunte, int rimosse, string atteso) =>
            Assert.Equal(atteso, VerificheVariazioni.Riepilogo(aggiunte, rimosse));

        [Fact]
        public void Testo_IndicaFlottaFileERiepilogo()
        {
            var variazioni = new VerificheVariazioni([
                new VariazioneFlotta("500", 2, 1, [@"C:\H\Verifiche ETR500 240826 21_36 Rossi.xlsx"]),
                new VariazioneFlotta("1000", 0, 1, [@"C:\H\Verifiche ETR1000.xlsx", @"C:\H\FH\Verifiche ETR1000FH.xlsx"]),
            ]);

            Assert.Equal(
                "ETR500 · Verifiche ETR500 240826 21_36 Rossi.xlsx: +2 verifiche aggiunte, -1 verifica rimossa\n" +
                "ETR1000 · Verifiche ETR1000.xlsx, Verifiche ETR1000FH.xlsx: -1 verifica rimossa",
                variazioni.Testo);
            Assert.Equal(2, variazioni.TotaleAggiunte);
            Assert.Equal(2, variazioni.TotaleRimosse);
        }

        [Fact]
        public void Testo_TroncatoAlLimiteDellaNotificaDiWindows()
        {
            string nomeLungo = new string('x', 300) + ".xlsx";
            var variazioni = new VerificheVariazioni([new VariazioneFlotta("500", 1, 0, [nomeLungo])]);

            Assert.Equal(VerificheVariazioni.MaxTesto, variazioni.Testo.Length);
            Assert.EndsWith("…", variazioni.Testo);
            Assert.True(variazioni.Titolo.Length <= VerificheVariazioni.MaxTitolo);
        }

        // ------------------------------------------------------------------------------------------
        // Il modello osservato dalla tabella
        // ------------------------------------------------------------------------------------------

        [Fact]
        public void Modello_DiventandoBarraRossa_NonEPiuArchiviabileELoNotifica()
        {
            var riga = new VerificheModel { SourceFilePath = @"C:\H\Verifiche.xlsx", SourceRowNumber = 5 };
            var notificate = new List<string?>();
            ((INotifyPropertyChanged)riga).PropertyChanged += (_, e) => notificate.Add(e.PropertyName);
            Assert.True(riga.PuoEssereArchiviata);

            riga.StatoVisivo = StatoVisivoVerifica.Rimossa;

            Assert.False(riga.PuoEssereArchiviata);
            Assert.Contains(nameof(VerificheModel.StatoVisivo), notificate);
            Assert.Contains(nameof(VerificheModel.PuoEssereArchiviata), notificate);
            Assert.Contains(nameof(VerificheModel.IsRimossa), notificate);
        }

        [Fact]
        public void Modello_TestoAggiornato_NotificaLaTabella()
        {
            var riga = new VerificheModel { Treno = "ETR1000" };
            var notificate = new List<string?>();
            ((INotifyPropertyChanged)riga).PropertyChanged += (_, e) => notificate.Add(e.PropertyName);

            riga.Treno = "31";
            riga.Treno = "31";

            Assert.Equal([nameof(VerificheModel.Treno)], notificate);
        }
    }
}
