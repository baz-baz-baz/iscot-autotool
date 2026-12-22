using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using PersonalAutomationTool.Shell.Infrastruttura;
using Xunit;

namespace PersonalAutomationTool.Tests.Shell
{
    /// <summary>La sorveglianza di una cartella che può non esserci ancora: solo eventi, su file veri.</summary>
    public sealed class SorveglianzaCartellaSincronizzataTests : IDisposable
    {
        private static readonly TimeSpan OltreIlDebounce = TimeSpan.FromMilliseconds(700);

        private readonly DirectoryInfo _radice = Directory.CreateTempSubdirectory("PatTests_sorveglianza_");
        private readonly SorveglianzaCartellaSincronizzata _sorveglianza;
        private int _segnali;

        public SorveglianzaCartellaSincronizzataTests()
        {
            _sorveglianza = new SorveglianzaCartellaSincronizzata(n => n.Equals("dati.db", StringComparison.OrdinalIgnoreCase),
                () => Interlocked.Increment(ref _segnali), TimeSpan.FromMilliseconds(200), (_, _) => { });
        }

        public void Dispose()
        {
            _sorveglianza.Dispose();
            try { _radice.Delete(recursive: true); } catch (IOException) { }
        }

        private string Cartella => Path.Combine(_radice.FullName, "Gruppo", "Sito", "Dati");
        private int Segnali => Volatile.Read(ref _segnali);

        [Fact]
        public async Task RafficaDiScritture_UnSoloSegnale_EGliAltriFileNonContano()
        {
            Directory.CreateDirectory(Cartella);
            _sorveglianza.Sorveglia(Cartella);

            File.WriteAllText(Path.Combine(Cartella, "~$dati.db"), "x");
            File.WriteAllText(Path.Combine(Cartella, "dati.db.tmp"), "x");
            await Task.Delay(OltreIlDebounce);
            Assert.Equal(0, Segnali);

            for (int i = 0; i < 5; i++) File.WriteAllText(Path.Combine(Cartella, "dati.db"), new string('x', i + 1));
            Assert.True(await Attesa.FinoA(() => Segnali > 0));
            await Task.Delay(OltreIlDebounce);
            Assert.Equal(1, Segnali);
        }

        /// <summary>Come salva un client di sincronizzazione: un temporaneo rinominato sopra l'originale.</summary>
        [Fact]
        public async Task Rinominato_SopraLOriginale()
        {
            Directory.CreateDirectory(Cartella);
            string file = Path.Combine(Cartella, "dati.db"), temporaneo = Path.Combine(Cartella, "xyz.tmp");
            File.WriteAllText(file, "vecchio");
            File.WriteAllText(temporaneo, "nuovo");
            _sorveglianza.Sorveglia(Cartella);

            File.Move(temporaneo, file, overwrite: true);

            Assert.True(await Attesa.FinoA(() => Segnali > 0));
        }

        /// <summary>OneDrive spento: la cartella non c'è. Quando compare, un pezzo alla volta, ce ne si accorge senza controllarla di continuo.</summary>
        [Fact]
        public async Task CartellaAssente_QuandoCompareSegnala_EPoiSiSpostaLi()
        {
            _sorveglianza.Sorveglia(Cartella);
            Assert.Equal(1, _sorveglianza.WatcherAperti);

            Directory.CreateDirectory(Path.Combine(_radice.FullName, "Altro"));
            await Task.Delay(OltreIlDebounce);
            Assert.Equal(0, Segnali);

            Directory.CreateDirectory(Cartella);
            Assert.True(await Attesa.FinoA(() => Segnali == 1));

            _sorveglianza.Sorveglia(Cartella);
            Assert.Equal(2, _sorveglianza.WatcherAperti);
            File.WriteAllText(Path.Combine(Cartella, "dati.db"), "x");
            Assert.True(await Attesa.FinoA(() => Segnali == 2));
        }

        [Fact]
        public async Task CartellaTolta_Segnala()
        {
            Directory.CreateDirectory(Cartella);
            _sorveglianza.Sorveglia(Cartella);

            Directory.Delete(Cartella, recursive: true);

            Assert.True(await Attesa.FinoA(() => Segnali > 0));
        }

        [Fact]
        public async Task Smaltita_NessunWatcherENessunSegnale()
        {
            Directory.CreateDirectory(Cartella);
            _sorveglianza.Sorveglia(Cartella);
            File.WriteAllText(Path.Combine(Cartella, "dati.db"), "x"); // un evento ancora nel debounce

            _sorveglianza.Dispose();

            Assert.Equal(0, _sorveglianza.WatcherAperti);
            _sorveglianza.Sorveglia(Cartella);
            Assert.Equal(0, _sorveglianza.WatcherAperti);
            await Task.Delay(OltreIlDebounce);
            Assert.Equal(0, Segnali);
        }
    }
}
