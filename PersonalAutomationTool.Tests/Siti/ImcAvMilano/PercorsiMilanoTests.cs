using System;
using System.Collections.Generic;
using System.IO;
using PersonalAutomationTool.Shell.Infrastruttura;
using PersonalAutomationTool.Sites.ImcAvMilano;
using PersonalAutomationTool.Sites.ImcAvMilano.Core;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.Percorsi;
using Xunit;

namespace PersonalAutomationTool.Tests.Siti.ImcAvMilano
{
    /// <summary>
    /// Tier 2: dove vivono i file di IMC AV Milano (AUDIT_SITI.md §7.6), e la cartella dati della shell da cui derivano.
    /// Nei test tutto sta sotto la radice temporanea di <see cref="CartelleDiProva"/>, mai nella cartella vera dell'utente.
    /// I file "rimasti alla radice" usano nomi che nessun'altra suite legge, perché l'elenco è dell'intero processo.
    /// </summary>
    public sealed class PercorsiMilanoTests
    {
        [Fact]
        public void LaCartellaDiMilanoStaNeiSitiDellaCartellaDati()
        {
            Assert.Equal(Path.Combine(CartellaDati.Radice, "sites", "imc_av_milano"), PercorsiMilano.Cartella);
            Assert.Equal(CartellaDati.CartellaSito(SitoImcAvMilano.Id), PercorsiMilano.Cartella);
        }

        [Fact]
        public void DataFile_NellaCartellaDelSitoCreandola()
        {
            string file = PercorsiMilano.DataFile("file_di_prova_percorsi.json");

            Assert.Equal(Path.Combine(PercorsiMilano.Cartella, "file_di_prova_percorsi.json"), file);
            Assert.True(Directory.Exists(PercorsiMilano.Cartella));
        }

        [Fact]
        public void DatabaseETemp_NelleSottocartelleDelSito()
        {
            Assert.Equal(Path.Combine(PercorsiMilano.Cartella, "database", "train_software.db"), PercorsiMilano.DatabaseFile("train_software.db"));
            Assert.Equal(Path.Combine(PercorsiMilano.Cartella, "temp", "copia.xlsx"), PercorsiMilano.TempFile("copia.xlsx"));
            Assert.True(Directory.Exists(PercorsiMilano.DatabaseFolder));
            Assert.True(Directory.Exists(PercorsiMilano.TempFolder));
        }

        [Theory]
        [InlineData("")]
        [InlineData(" ")]
        [InlineData("..")]
        [InlineData(@"..\destinatari.json")]
        [InlineData(@"database\emails.db")]
        [InlineData(@"C:\Users\tecnico\destinatari.json")]
        public void SoloNomiDiFileSemplici(string nome)
        {
            Assert.Throws<ArgumentException>(() => PercorsiMilano.DataFile(nome));
            Assert.Throws<ArgumentException>(() => PercorsiMilano.DatabaseFile(nome));
            Assert.Throws<ArgumentException>(() => PercorsiMilano.TempFile(nome));
        }

        [Fact]
        public void FileRimastiAllaRadice_SiUsanoDoveSonoPerQuestaSessione()
        {
            string radice = Path.Combine(Path.GetTempPath(), "PatTests_rimasti");
            var rimasti = new Dictionary<string, string>
            {
                ["rimasto_di_prova.json"] = Path.Combine(radice, "rimasto_di_prova.json"),
                [Path.Combine("database", "rimasto_di_prova.db")] = Path.Combine(radice, "modules", "database", "rimasto_di_prova.db"),
            };
            PercorsiMilano.ImpostaRimastiInRadice(rimasti);
            try
            {
                Assert.Equal(Path.Combine(radice, "rimasto_di_prova.json"), PercorsiMilano.DataFile("rimasto_di_prova.json"));
                Assert.Equal(Path.Combine(radice, "modules", "database", "rimasto_di_prova.db"), PercorsiMilano.DatabaseFile("rimasto_di_prova.db"));
                // Un database con lo stesso nome di un file di configurazione rimasto non viene confuso, e viceversa.
                Assert.Equal(Path.Combine(PercorsiMilano.DatabaseFolder, "rimasto_di_prova.json"), PercorsiMilano.DatabaseFile("rimasto_di_prova.json"));
                Assert.Equal(Path.Combine(PercorsiMilano.Cartella, "rimasto_di_prova.db"), PercorsiMilano.DataFile("rimasto_di_prova.db"));
            }
            finally
            {
                PercorsiMilano.AzzeraPerTest();
            }

            Assert.Equal(Path.Combine(PercorsiMilano.Cartella, "rimasto_di_prova.json"), PercorsiMilano.DataFile("rimasto_di_prova.json"));
        }

        [Fact]
        public void FileRimastiAllaRadice_SoloPercorsiCompleti()
        {
            Assert.Throws<ArgumentException>(() => PercorsiMilano.ImpostaRimastiInRadice(
                [new KeyValuePair<string, string>("rimasto_relativo.json", "relativo.json")]));
        }

        [Fact]
        public void IlDesktopDiLogAndDumpEUnPercorsoAssoluto()
        {
            // GetFolderPath senza DoNotVerify restituisce "" se il Desktop non esiste fisicamente (OneDrive non ancora
            // sincronizzato): LOG & DUMP diventerebbe relativa alla cartella corrente.
            Assert.True(Path.IsPathFullyQualified(AppConfig.RisolviDesktop()));
        }

        // ------------------------------------------------------------------
        // La cartella dati della shell, da cui derivano i percorsi dei siti
        // ------------------------------------------------------------------

        [Fact]
        public void LaCartellaDatiStaInLocalAppDataIscotAutotoolENonAccantoAllEseguibile()
        {
            // Lo stato scrivibile non deve dipendere da dove si trova l'eseguibile né da come è stato pubblicato. Profilo
            // locale, non roaming. Solo il percorso calcolato: la cartella vera non viene creata né toccata.
            string atteso = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "iscot-autotool");

            Assert.Equal(atteso, CartellaDati.DiSistema, ignoreCase: true);
        }

        [Fact]
        public void LaCartellaDellaVersione200EQuellaDiAppData()
        {
            string atteso = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PersonalAutomationTool");

            Assert.Equal(atteso, CartellaDati.LegacyDiSistema, ignoreCase: true);
        }

        [Fact]
        public void NeiTestNessunaCartellaEQuellaVeraDellUtente()
        {
            // La garanzia che un "dotnet test" non riscriva la configurazione di chi lo fa girare.
            Assert.Equal(Path.Combine(CartelleDiProva.Radice, "iscot-autotool"), CartellaDati.Predefinita);
            Assert.Equal(Path.Combine(CartelleDiProva.Radice, "PersonalAutomationTool"), CartellaDati.Legacy);
            foreach (string cartella in new[]
                     {
                         CartellaDati.Radice, CartellaDati.CartellaSiti, PercorsiMilano.Cartella, PercorsiMilano.DatabaseFolder,
                         PercorsiMilano.TempFolder, CartellaDati.Legacy,
                     })
            {
                Assert.StartsWith(CartelleDiProva.Radice + Path.DirectorySeparatorChar, cartella, StringComparison.OrdinalIgnoreCase);
                Assert.False(cartella.StartsWith(CartellaDati.DiSistema, StringComparison.OrdinalIgnoreCase), cartella);
                Assert.False(cartella.StartsWith(CartellaDati.LegacyDiSistema, StringComparison.OrdinalIgnoreCase), cartella);
            }
        }

        [Theory]
        [InlineData("")]
        [InlineData("relativa")]
        [InlineData(@"modules\database")]
        public void LaCartellaDatiRifiutaUnPercorsoRelativo(string cartella) =>
            Assert.Throws<InvalidOperationException>(() => CartellaDati.Imposta(cartella));
    }
}
