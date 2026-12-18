using System;
using System.IO;
using PersonalAutomationTool.Core;
using PersonalAutomationTool.Core.Cantieri;
using Xunit;

namespace PersonalAutomationTool.Tests.Core.Cantieri
{
    /// <summary>
    /// Tier 2: dove vivono i file di ciascun cantiere (DESIGN_CANTIERI.md §7.2). Due cantieri non hanno mai un file in
    /// comune; i file che la migrazione non ha copiato restano alla radice solo per Milano.
    /// </summary>
    public sealed class PercorsiCantiereTests : IDisposable
    {
        private readonly string _radice = Path.Combine(Path.GetTempPath(), $"PatTests_percorsi_{Guid.NewGuid():N}");

        public void Dispose()
        {
            try { if (Directory.Exists(_radice)) Directory.Delete(_radice, true); } catch (IOException) { }
        }

        [Fact]
        public void DataFile_NellaCartellaDelCantiereCreandola()
        {
            var fiorenza = new PercorsiCantiere(_radice, SiteId.Fiorenza);

            string file = fiorenza.DataFile("destinatari.json");

            Assert.Equal(Path.Combine(_radice, "sites", "imc_fiorenza", "destinatari.json"), file);
            Assert.True(Directory.Exists(fiorenza.Cartella));
        }

        [Fact]
        public void DueCantieri_NessunFileInComune()
        {
            var milano = new PercorsiCantiere(_radice, SiteId.Milano);
            var fiorenza = new PercorsiCantiere(_radice, SiteId.Fiorenza);

            Assert.NotEqual(milano.DataFile("destinatari.json"), fiorenza.DataFile("destinatari.json"));
            Assert.NotEqual(milano.Cartella, fiorenza.Cartella);
        }

        [Fact]
        public void FileRimastoInRadice_UsatoDovEra()
        {
            var milano = new PercorsiCantiere(_radice, SiteId.Milano, ["destinatari.json"]);

            Assert.Equal(Path.Combine(_radice, "destinatari.json"), milano.DataFile("destinatari.json"));
            Assert.Equal(Path.Combine(milano.Cartella, "shortcuts.json"), milano.DataFile("shortcuts.json"));
        }

        [Theory]
        [InlineData("")]
        [InlineData(" ")]
        [InlineData(".")]
        [InlineData("..")]
        [InlineData(@"..\profilo_utente.json")]
        [InlineData(@"sub\file.json")]
        [InlineData(@"C:\Windows\win.ini")]
        public void DataFile_SoloNomiSemplici(string nome)
        {
            var milano = new PercorsiCantiere(_radice, SiteId.Milano);
            Assert.Throws<ArgumentException>(() => milano.DataFile(nome));
        }

        [Fact]
        public void Costruttore_RadiceCompletaECantiereObbligatori()
        {
            Assert.Throws<ArgumentException>(() => new PercorsiCantiere("relativa", SiteId.Milano));
            Assert.Throws<ArgumentException>(() => new PercorsiCantiere(_radice, default));
        }

        [Fact]
        public void PercorsiDellApplicazione_SottoLaCartellaDatiDiProva()
        {
            // Nei test la cartella dati è quella temporanea di CartelleDiProva: mai %LOCALAPPDATA% vera.
            string radiceAttesa = string.IsNullOrEmpty(AppPaths.DataFolder) ? AppPaths.CartellaDatiPredefinita : AppPaths.DataFolder;

            Assert.StartsWith(CartelleDiProva.Radice, radiceAttesa, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(PercorsiCantiere.CartellaDi(radiceAttesa, SiteId.Milano), PercorsiCantiere.Milano.Cartella);
            Assert.Equal(PercorsiCantiere.CartellaDi(radiceAttesa, SiteId.Fiorenza), PercorsiCantiere.Fiorenza.Cartella);
        }
    }
}
