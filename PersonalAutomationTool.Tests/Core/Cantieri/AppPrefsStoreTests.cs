using System;
using System.IO;
using System.Text.Json.Nodes;
using PersonalAutomationTool.Core.Cantieri;
using Xunit;

namespace PersonalAutomationTool.Tests.Core.Cantieri
{
    /// <summary>
    /// Tier 2: <c>app_prefs.json</c>, l'ultimo cantiere scelto (DESIGN_CANTIERI.md §7.2, §7.5). Ogni test ha la sua
    /// cartella temporanea: mai la cartella dati vera.
    /// </summary>
    public sealed class AppPrefsStoreTests : IDisposable
    {
        private readonly string _cartella = Path.Combine(Path.GetTempPath(), $"PatTests_prefs_{Guid.NewGuid():N}");
        private readonly string _file;
        private readonly AppPrefsStore _store;

        public AppPrefsStoreTests()
        {
            _file = Path.Combine(_cartella, AppPrefsStore.NomeFile);
            _store = new AppPrefsStore(_file);
        }

        public void Dispose()
        {
            try { if (Directory.Exists(_cartella)) Directory.Delete(_cartella, true); } catch (IOException) { }
        }

        [Fact]
        public void PrimoAvvioAssoluto_MilanoSenzaCreareFile()
        {
            Assert.Same(CatalogoCantieri.Milano, _store.LeggiCantiereAttivo());
            Assert.False(File.Exists(_file));
        }

        [Fact]
        public void SceltaRicordata_AlProssimoAvvio()
        {
            _store.SalvaCantiereAttivo(SiteId.Fiorenza);

            Assert.Same(CatalogoCantieri.Fiorenza, new AppPrefsStore(_file).LeggiCantiereAttivo());
            var radice = JsonNode.Parse(File.ReadAllText(_file))!.AsObject();
            Assert.Equal("imc_fiorenza", (string?)radice["CantiereAttivo"]);
            Assert.Equal(AppPrefsStore.VersioneSchema, (int?)radice["SchemaVersion"]);
        }

        [Fact]
        public void TornoAMilano_SovrascriveLaScelta()
        {
            _store.SalvaCantiereAttivo(SiteId.Fiorenza);
            _store.SalvaCantiereAttivo(SiteId.Milano);

            Assert.Same(CatalogoCantieri.Milano, _store.LeggiCantiereAttivo());
        }

        [Theory]
        [InlineData("{ non è json")]
        [InlineData("")]
        [InlineData("[\"imc_fiorenza\"]")]
        [InlineData("{\"CantiereAttivo\": 42}")]
        [InlineData("{\"CantiereAttivo\": \"..\\\\..\"}")]
        public void FileRovinato_MilanoSenzaErrori(string contenuto)
        {
            Directory.CreateDirectory(_cartella);
            File.WriteAllText(_file, contenuto);

            Assert.Same(CatalogoCantieri.Milano, _store.LeggiCantiereAttivo());
        }

        [Fact]
        public void CantiereSconosciuto_MilanoELaLetturaNonRiscriveIlFile()
        {
            Directory.CreateDirectory(_cartella);
            const string futuro = "{\"SchemaVersion\": 3, \"CantiereAttivo\": \"imc_napoli\"}";
            File.WriteAllText(_file, futuro);

            Assert.Same(CatalogoCantieri.Milano, _store.LeggiCantiereAttivo());
            Assert.Equal(futuro, File.ReadAllText(_file));
        }

        [Fact]
        public void Salvataggio_ConservaLeChiaviSconosciuteENonLasciaTemporanei()
        {
            Directory.CreateDirectory(_cartella);
            File.WriteAllText(_file, "{\"CantiereAttivo\": \"imc_av_milano\", \"FinestraMassimizzata\": true}");

            _store.SalvaCantiereAttivo(SiteId.Fiorenza);

            var radice = JsonNode.Parse(File.ReadAllText(_file))!.AsObject();
            Assert.True((bool?)radice["FinestraMassimizzata"]);
            Assert.Equal("imc_fiorenza", (string?)radice["CantiereAttivo"]);
            string nomeUnico = Path.GetFileName(Assert.Single(Directory.GetFiles(_cartella)));
            Assert.Equal(AppPrefsStore.NomeFile, nomeUnico);
        }

        [Fact]
        public void Salvataggio_RifiutaUnCantiereCheNonEsiste()
        {
            Assert.True(SiteId.TryParse("imc_altro", out var altro));
            Assert.Throws<ArgumentException>(() => _store.SalvaCantiereAttivo(altro));
            Assert.False(File.Exists(_file));
        }

        [Fact]
        public void PercorsoRelativo_Rifiutato()
        {
            Assert.Throws<ArgumentException>(() => new AppPrefsStore(AppPrefsStore.NomeFile));
        }
    }
}
