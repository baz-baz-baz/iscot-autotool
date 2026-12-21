using System;
using System.IO;
using PersonalAutomationTool.Sites.ImcAvMilano.Core;
using Xunit;

namespace PersonalAutomationTool.Tests.Core
{
    /// <summary>
    /// <see cref="LogDumpPathManager"/>: unica fonte del percorso di LOG &amp; DUMP. Ogni test usa una
    /// cartella temporanea come "Desktop" e un proprio file di configurazione: l'istanza globale
    /// (<see cref="LogDumpPathManager.Corrente"/>) non viene mai toccata.
    /// </summary>
    public sealed class LogDumpPathManagerTests : IDisposable
    {
        private readonly DirectoryInfo _radice = Directory.CreateTempSubdirectory("LogDumpPath_");
        private readonly string _desktop;
        private readonly string _fileConfigurazione;

        public LogDumpPathManagerTests()
        {
            _desktop = Directory.CreateDirectory(Path.Combine(_radice.FullName, "Desktop")).FullName;
            _fileConfigurazione = Path.Combine(_radice.FullName, "dati", LogDumpPathManager.NomeFileConfigurazione);
        }

        public void Dispose()
        {
            try { _radice.Delete(recursive: true); } catch { /* pulizia best-effort */ }
        }

        private LogDumpPathManager Nuovo() => new(_fileConfigurazione, () => _desktop, TimeSpan.Zero);

        [Fact]
        public void SenzaConfigurazione_UsaIlDesktopComeCartellaBase()
        {
            var gestore = Nuovo();

            Assert.Equal(_desktop, gestore.CartellaBase);
            Assert.False(gestore.Personalizzata);
            Assert.Equal(Path.Combine(_desktop, "LOG & DUMP"), gestore.CartellaLogDump);
        }

        [Fact]
        public void CartellaLogDump_NonToccaIlDisco()
        {
            var gestore = Nuovo();

            _ = gestore.CartellaLogDump;

            Assert.False(Directory.Exists(Path.Combine(_desktop, "LOG & DUMP")));
        }

        [Fact]
        public void GetLogDumpDirectory_CreaLaCartella_ELaRicreaSeEliminataAMano()
        {
            var gestore = Nuovo();

            string cartella = gestore.GetLogDumpDirectory();
            Assert.True(Directory.Exists(cartella));

            Directory.Delete(cartella);
            Assert.Equal(cartella, gestore.GetLogDumpDirectory());
            Assert.True(Directory.Exists(cartella));
        }

        [Fact]
        public void GetLogDumpDirectory_CartellaNonCreabile_RestituisceIlPercorsoSenzaEccezioni()
        {
            // La "cartella base" è in realtà un file: LOG & DUMP non può esservi creata dentro.
            string file = Path.Combine(_radice.FullName, "non-una-cartella");
            File.WriteAllText(file, "x");
            var gestore = new LogDumpPathManager(_fileConfigurazione, () => file, TimeSpan.Zero);

            string cartella = gestore.GetLogDumpDirectory();

            Assert.Equal(Path.Combine(file, "LOG & DUMP"), cartella);
            Assert.False(Directory.Exists(cartella));
        }

        [Fact]
        public void ImpostaCartellaBase_SalvaInLocale_ESopravviveAlRiavvio()
        {
            string dati = Directory.CreateDirectory(Path.Combine(_radice.FullName, "Dati")).FullName;
            var gestore = Nuovo();

            gestore.ImpostaCartellaBase(dati + Path.DirectorySeparatorChar);

            Assert.Equal(dati, gestore.CartellaBase);
            Assert.True(gestore.Personalizzata);
            Assert.True(File.Exists(_fileConfigurazione));
            Assert.False(File.Exists(_fileConfigurazione + ".tmp"));

            var riaperto = Nuovo();
            Assert.Equal(dati, riaperto.CartellaBase);
            Assert.True(riaperto.Personalizzata);
            Assert.Equal(Path.Combine(dati, "LOG & DUMP"), riaperto.CartellaLogDump);
        }

        [Theory]
        [InlineData("{ non è json")]
        [InlineData("{\"CartellaBase\": \"percorso\\\\relativo\"}")]
        [InlineData("{\"CartellaBase\": 42}")]
        [InlineData("{\"Altro\": \"C:\\\\Dati\"}")]
        [InlineData("[]")]
        public void ConfigurazioneNonValida_RicadeSulDesktop(string contenuto)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_fileConfigurazione)!);
            File.WriteAllText(_fileConfigurazione, contenuto);

            var gestore = Nuovo();

            Assert.Equal(_desktop, gestore.CartellaBase);
            Assert.False(gestore.Personalizzata);
        }

        [Fact]
        public void ImpostaCartellaBase_RifiutaUnPercorsoRelativo()
        {
            var gestore = Nuovo();

            Assert.ThrowsAny<ArgumentException>(() => gestore.ImpostaCartellaBase("relativo"));
            Assert.Equal(_desktop, gestore.CartellaBase);
        }

        [Theory]
        [InlineData(@"C:\A\LOG & DUMP\B", @"C:\A\LOG & DUMP", true)]
        [InlineData(@"C:\a\log & dump\b", @"C:\A\LOG & DUMP", true)]
        [InlineData(@"C:\A\LOG & DUMP", @"C:\A\LOG & DUMP", false)]
        [InlineData(@"C:\A\LOG & DUMP2\B", @"C:\A\LOG & DUMP", false)]
        [InlineData(@"C:\A", @"C:\A\LOG & DUMP", false)]
        [InlineData(@"D:\Dati", @"D:\", true)]
        public void ContenutoIn_ConfrontaPerCartelleIntere(string discendente, string antenato, bool atteso) =>
            Assert.Equal(atteso, LogDumpPathManager.ContenutoIn(discendente, antenato));

        [Theory]
        [InlineData(@"C:\Users\X\Desktop", @"c:\users\x\desktop\", true)]
        [InlineData(@"C:\Users\X\Desktop", @"C:\Users\X\Desktop2", false)]
        public void StessoPercorso_IgnoraMaiuscoleESeparatoreFinale(string a, string b, bool atteso) =>
            Assert.Equal(atteso, LogDumpPathManager.StessoPercorso(a, b));
    }
}
