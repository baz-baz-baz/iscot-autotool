using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using PersonalAutomationTool.Shell.Infrastruttura;
using PersonalAutomationTool.Shell.Preferenze;
using PersonalAutomationTool.Shell.Siti;
using Xunit;

namespace PersonalAutomationTool.Tests.Shell
{
    /// <summary>
    /// <c>global_prefs.json</c> (AUDIT_SITI.md §7.4): solo il sito attivo e le preferenze della finestra, scritto in modo
    /// atomico, letto con valori predefiniti se manca o è rovinato, ricavato una volta dai file storici.
    /// </summary>
    public sealed class GlobalPrefsStoreTests : IDisposable
    {
        private readonly DirectoryInfo _cartella = Directory.CreateTempSubdirectory("PatTests_globalPrefs_");

        private string FilePreferenze => Path.Combine(_cartella.FullName, GlobalPrefsStore.NomeFile);

        private GlobalPrefsStore Preferenze() => new(() => FilePreferenze);

        public void Dispose()
        {
            try { _cartella.Delete(recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        [Fact]
        public void SenzaFile_NessunSitoETemaChiaro()
        {
            var preferenze = Preferenze();

            Assert.Null(preferenze.LeggiSitoAttivo());
            Assert.False(preferenze.LeggiTemaScuro());
            Assert.False(File.Exists(FilePreferenze));
        }

        [Fact]
        public void SitoETema_SiRicordanoInsieme()
        {
            Preferenze().SalvaSitoAttivo(SiteId.Da("imc_fiorenza"));
            Preferenze().SalvaTemaScuro(true);

            var dopoIlRiavvio = Preferenze();
            Assert.Equal(SiteId.Da("imc_fiorenza"), dopoIlRiavvio.LeggiSitoAttivo());
            Assert.True(dopoIlRiavvio.LeggiTemaScuro());

            Preferenze().SalvaTemaScuro(false);
            Assert.False(Preferenze().LeggiTemaScuro());
            Assert.Equal(SiteId.Da("imc_fiorenza"), Preferenze().LeggiSitoAttivo());
            Assert.False(File.Exists(FilePreferenze + ".tmp"));
        }

        /// <summary>Nient'altro che sito attivo, tema e versione dello schema: nessun dato di un sito passa da qui.</summary>
        [Fact]
        public void IlFile_ContieneSoloSitoTemaEVersione()
        {
            Preferenze().SalvaSitoAttivo(SiteId.Da("imc_av_milano"));
            Preferenze().SalvaTemaScuro(true);

            var radice = (JsonObject)JsonNode.Parse(File.ReadAllText(FilePreferenze))!;

            Assert.Equal(["ActiveSiteId", "SchemaVersion", "Tema"], radice.Select(p => p.Key).Order(StringComparer.Ordinal));
            Assert.Equal(GlobalPrefsStore.VersioneSchema, (int)radice["SchemaVersion"]!);
            Assert.Equal("imc_av_milano", (string)radice["ActiveSiteId"]!);
            Assert.Equal("scuro", (string)radice["Tema"]!);
        }

        [Theory]
        [InlineData("non è json")]
        [InlineData("[]")]
        [InlineData("{\"ActiveSiteId\": 42, \"Tema\": true}")]
        [InlineData("{\"ActiveSiteId\": \"..\\\\..\\\\Windows\", \"Tema\": \"nero\"}")]
        public void FileRovinato_ValoriPredefiniti_EAllaProssimaSceltaSiRiscrive(string contenuto)
        {
            File.WriteAllText(FilePreferenze, contenuto);

            Assert.Null(Preferenze().LeggiSitoAttivo());
            Assert.False(Preferenze().LeggiTemaScuro());

            Preferenze().SalvaSitoAttivo(SiteId.Da("imc_fiorenza"));
            Assert.Equal(SiteId.Da("imc_fiorenza"), Preferenze().LeggiSitoAttivo());
        }

        [Fact]
        public void FileRovinato_LoDice()
        {
            File.WriteAllText(FilePreferenze, "non è json");
            string? detto = null;

            Assert.Null(new GlobalPrefsStore(() => FilePreferenze, (contesto, _) => detto = contesto).LeggiSitoAttivo());

            Assert.Contains($"{GlobalPrefsStore.NomeFile} non leggibile", detto);
        }

        [Fact]
        public void SitoVuoto_Rifiutato()
        {
            Assert.Throws<ArgumentException>(() => Preferenze().SalvaSitoAttivo(default));
            Assert.False(File.Exists(FilePreferenze));
        }

        [Fact]
        public void PercorsoRelativo_Rifiutato()
        {
            var preferenze = new GlobalPrefsStore(() => GlobalPrefsStore.NomeFile);

            Assert.Throws<InvalidOperationException>(() => preferenze.SalvaTemaScuro(true));
        }

        [Fact]
        public void Predefinito_NellaRadiceDeiDati()
        {
            Assert.Equal(CartellaDati.File(GlobalPrefsStore.NomeFile), GlobalPrefsStore.Predefinito.PercorsoFile);
        }

        /// <summary>Al primo avvio della versione a siti: sito e tema vengono da app_prefs.json e tema.json, che restano dove sono.</summary>
        [Fact]
        public void ImportaStoriche_SitoDaAppPrefsTemaDaTemaJson()
        {
            string appPrefs = Path.Combine(_cartella.FullName, "app_prefs.json");
            string tema = Path.Combine(_cartella.FullName, "tema.json");
            File.WriteAllText(appPrefs, "{\"CantiereAttivo\": \"imc_fiorenza\"}");
            File.WriteAllText(tema, "{\"scuro\": true}");

            Assert.True(Preferenze().ImportaPreferenzeStoriche());

            Assert.Equal(SiteId.Da("imc_fiorenza"), Preferenze().LeggiSitoAttivo());
            Assert.True(Preferenze().LeggiTemaScuro());
            Assert.True(File.Exists(appPrefs));
            Assert.True(File.Exists(tema));

            // Una volta sola: dopo, global_prefs.json comanda.
            Preferenze().SalvaSitoAttivo(SiteId.Da("imc_av_milano"));
            Assert.False(Preferenze().ImportaPreferenzeStoriche());
            Assert.Equal(SiteId.Da("imc_av_milano"), Preferenze().LeggiSitoAttivo());
        }

        [Fact]
        public void ImportaStoriche_ConGlobalPrefsGiaPresente_NonToccaNulla()
        {
            Preferenze().SalvaTemaScuro(false);
            File.WriteAllText(Path.Combine(_cartella.FullName, "app_prefs.json"), "{\"CantiereAttivo\": \"imc_fiorenza\"}");
            string prima = File.ReadAllText(FilePreferenze);

            Assert.False(Preferenze().ImportaPreferenzeStoriche());

            Assert.Equal(prima, File.ReadAllText(FilePreferenze));
            Assert.Null(Preferenze().LeggiSitoAttivo());
        }

        [Theory]
        [InlineData(null, null)]
        [InlineData("{\"CantiereAttivo\": \"..\"}", "{\"scuro\": false}")]
        [InlineData("rovinato", "{\"scuro\": \"sì\"}")]
        public void ImportaStoriche_NullaDaPortare_NessunFile(string? appPrefs, string? tema)
        {
            if (appPrefs is not null) File.WriteAllText(Path.Combine(_cartella.FullName, "app_prefs.json"), appPrefs);
            if (tema is not null) File.WriteAllText(Path.Combine(_cartella.FullName, "tema.json"), tema);

            Assert.False(Preferenze().ImportaPreferenzeStoriche());
            Assert.False(File.Exists(FilePreferenze));
        }
    }
}
