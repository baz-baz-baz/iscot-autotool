using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using PersonalAutomationTool.Sites.ImcFiorenza.Lavoro;
using Xunit;

namespace PersonalAutomationTool.Tests.Siti.ImcFiorenza.Lavoro
{
    /// <summary>
    /// <see cref="CartellaWork"/>: dove sta «work». Il Desktop dei test è una cartella temporanea: quello vero non si tocca.
    /// </summary>
    public sealed class CartellaWorkTests : IDisposable
    {
        private readonly DirectoryInfo _radice = Directory.CreateTempSubdirectory("PatTests_workPath_");
        private readonly List<string> _anomalie = [];
        private readonly string _desktop;
        private readonly string _sito;

        public CartellaWorkTests()
        {
            _desktop = Directory.CreateDirectory(Path.Combine(_radice.FullName, "Desktop")).FullName;
            _sito = Path.Combine(_radice.FullName, "sito");
        }

        public void Dispose()
        {
            try { _radice.Delete(recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        private string FileConfigurazione => Path.Combine(_sito, CartellaWork.NomeFileConfigurazione);

        private CartellaWork Nuova(string? desktop = null) => new(_sito, () => desktop ?? _desktop, (contesto, _) => _anomalie.Add(contesto));

        [Fact]
        public void SenzaConfigurazione_WorkSulDesktop_SenzaToccareIlDisco()
        {
            var cartella = Nuova();

            Assert.Equal(_desktop, cartella.CartellaBase);
            Assert.False(cartella.Personalizzata);
            Assert.Equal(Path.Combine(_desktop, "work"), cartella.Percorso);
            Assert.Equal(Path.Combine(_desktop, "work", "Blueprints"), cartella.Blueprints);
            Assert.Empty(Directory.EnumerateFileSystemEntries(_desktop));
            Assert.Empty(_anomalie);
        }

        [Fact]
        public void Assicura_CreaWorkConBlueprints_ELeRicreaSeEliminateAMano()
        {
            var cartella = Nuova();

            Assert.Equal(StatoWork.Pronta, cartella.Assicura());
            Assert.True(Directory.Exists(cartella.Blueprints));

            Directory.Delete(cartella.Blueprints);
            Assert.Equal(StatoWork.Pronta, cartella.Assicura());
            Assert.True(Directory.Exists(cartella.Blueprints));

            Directory.Delete(cartella.Percorso, recursive: true);
            Assert.Equal(StatoWork.Pronta, cartella.Assicura());
            Assert.True(Directory.Exists(cartella.Blueprints));
        }

        /// <summary>Ciò che c'è già in «work» e in «Blueprints» non si tocca.</summary>
        [Fact]
        public void Assicura_ContenutoEsistente_Intatto()
        {
            var cartella = Nuova();
            Directory.CreateDirectory(cartella.Blueprints);
            File.WriteAllText(Path.Combine(cartella.Percorso, "appunti.txt"), "a");
            File.WriteAllText(Path.Combine(cartella.Blueprints, "schema.pdf"), "b");

            Assert.Equal(StatoWork.Pronta, cartella.Assicura());

            Assert.Equal("a", File.ReadAllText(Path.Combine(cartella.Percorso, "appunti.txt")));
            Assert.Equal("b", File.ReadAllText(Path.Combine(cartella.Blueprints, "schema.pdf")));
            Assert.Equal(2, Directory.GetFileSystemEntries(cartella.Percorso).Length);
        }

        [Fact]
        public void Assicura_UnFileAlPostoDiBlueprints_LoDiceSenzaToccarlo()
        {
            var cartella = Nuova();
            Directory.CreateDirectory(cartella.Percorso);
            File.WriteAllText(cartella.Blueprints, "un file");

            Assert.Equal(StatoWork.SenzaBlueprints, cartella.Assicura());
            Assert.Equal("un file", File.ReadAllText(cartella.Blueprints));
        }

        [Fact]
        public void Assicura_CartellaNonCreabile_LoDiceSenzaEccezioni()
        {
            string file = Path.Combine(_radice.FullName, "non-una-cartella");
            File.WriteAllText(file, "x");

            Assert.Equal(StatoWork.NonRaggiungibile, Nuova(desktop: file).Assicura());
        }

        [Fact]
        public void ImpostaCartellaBase_SalvataNellaCartellaDelSito_ESopravviveAlRiavvio()
        {
            string dati = Directory.CreateDirectory(Path.Combine(_radice.FullName, "Città & dati")).FullName;
            var cartella = Nuova();

            cartella.ImpostaCartellaBase(dati + Path.DirectorySeparatorChar);

            Assert.Equal(dati, cartella.CartellaBase);
            Assert.True(cartella.Personalizzata);
            Assert.Equal([FileConfigurazione], Directory.GetFiles(_sito));

            var riaperta = Nuova();
            Assert.Equal(Path.Combine(dati, "work"), riaperta.Percorso);
            Assert.True(riaperta.Personalizzata);
        }

        [Theory]
        [InlineData("relativo")]
        [InlineData("")]
        public void ImpostaCartellaBase_RifiutaUnPercorsoNonCompleto(string percorso)
        {
            var cartella = Nuova();

            Assert.Throws<ArgumentException>(() => cartella.ImpostaCartellaBase(percorso));
            Assert.Equal(_desktop, cartella.CartellaBase);
            Assert.False(File.Exists(FileConfigurazione));
        }

        /// <summary>All'avvio un antivirus tiene il file per un attimo: non si torna sul Desktop per tutto il giorno.</summary>
        [Fact]
        public void ConfigurazioneTenutaPerUnAttimo_SiRilegge()
        {
            string scelta = Directory.CreateDirectory(Path.Combine(_radice.FullName, "Dati")).FullName;
            Nuova().ImpostaCartellaBase(scelta);

            var tenuto = new FileStream(FileConfigurazione, FileMode.Open, FileAccess.Read, FileShare.None);
            var antivirus = new Thread(() => { Thread.Sleep(150); tenuto.Dispose(); }); // un thread suo: con il computer carico, uno del pool arriverebbe tardi
            antivirus.Start();
            var cartella = Nuova();
            antivirus.Join();

            Assert.Equal(scelta, cartella.CartellaBase);
            Assert.Empty(_anomalie);
        }

        /// <summary>Una configurazione illeggibile non ferma nulla: si torna al Desktop, e il log del sito lo dice.</summary>
        [Theory]
        [InlineData("{ non è json")]
        [InlineData("{\"CartellaBase\": \"percorso\\\\relativo\"}")]
        [InlineData("{\"CartellaBase\": 42}")]
        [InlineData("{\"Altro\": \"C:\\\\Dati\"}")]
        [InlineData("[]")]
        [InlineData("")]
        public void ConfigurazioneNonValida_RicadeSulDesktop(string contenuto)
        {
            Directory.CreateDirectory(_sito);
            File.WriteAllText(FileConfigurazione, contenuto);

            var cartella = Nuova();

            Assert.Equal(_desktop, cartella.CartellaBase);
            Assert.False(cartella.Personalizzata);
            Assert.Contains("si usa il Desktop", Assert.Single(_anomalie));
        }

        /// <summary>Si riprova spesso: il motivo va nel log una volta, e di nuovo solo se la cartella era tornata.</summary>
        [Fact]
        public void Assicura_NonRiesce_UnaRigaSolaNelLog()
        {
            var cartella = Nuova();
            File.WriteAllText(cartella.Percorso, "un file al posto della cartella");

            Assert.Equal(StatoWork.NonRaggiungibile, cartella.Assicura());
            Assert.Equal(StatoWork.NonRaggiungibile, cartella.Assicura());
            Assert.Contains(cartella.Percorso, Assert.Single(_anomalie));

            File.Delete(cartella.Percorso);
            Assert.Equal(StatoWork.Pronta, cartella.Assicura());
            Directory.Delete(cartella.Percorso, recursive: true);
            File.WriteAllText(cartella.Percorso, "di nuovo");
            Assert.Equal(StatoWork.NonRaggiungibile, cartella.Assicura());
            Assert.Equal(2, _anomalie.Count);
        }

        [Fact]
        public void Desktop_UnPercorsoCompleto() => Assert.True(Path.IsPathFullyQualified(CartellaWork.Desktop()));

        [Theory]
        [InlineData(@"C:\A\work\B", @"C:\A\work", true)]
        [InlineData(@"C:\a\WORK\b", @"C:\A\work", true)]
        [InlineData(@"C:\A\work", @"C:\A\work", false)]
        [InlineData(@"C:\A\work2\B", @"C:\A\work", false)]
        [InlineData(@"D:\Dati", @"D:\", true)]
        public void ContenutoIn_ConfrontaPerCartelleIntere(string discendente, string antenato, bool atteso) =>
            Assert.Equal(atteso, CartellaWork.ContenutoIn(discendente, antenato));

        [Theory]
        [InlineData(@"C:\Dati\Lavoro", @"c:\dati\lavoro\", true)]
        [InlineData(@"C:\Dati\Lavoro", @"C:\Dati\Lavoro2", false)]
        public void StessoPercorso_IgnoraMaiuscoleESeparatoreFinale(string a, string b, bool atteso) =>
            Assert.Equal(atteso, CartellaWork.StessoPercorso(a, b));
    }
}
