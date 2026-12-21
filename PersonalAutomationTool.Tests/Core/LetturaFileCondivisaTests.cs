using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Xunit;
using PersonalAutomationTool.Sites.ImcAvMilano.Core;
using PersonalAutomationTool.Shell.Infrastruttura;

namespace PersonalAutomationTool.Tests.Core
{
    /// <summary>
    /// Tier 2, con lock reali del file system: <see cref="LetturaFileCondivisa"/>, la lettura "a zero lock"
    /// dei file Excel sorgente di VERIFICHE (§6.1-quadragies-novies di PROJECT_MEMORY.md). Le attese fra un
    /// tentativo e l'altro passano da un callback, così i test non dormono davvero e possono simulare,
    /// proprio in quell'istante, la fine del salvataggio di Excel.
    /// </summary>
    public sealed class LetturaFileCondivisaTests : IDisposable
    {
        private static readonly byte[] Contenuto = Encoding.UTF8.GetBytes("contenuto di prova del file");

        private readonly DirectoryInfo _cartella = Directory.CreateTempSubdirectory("LetturaFileCondivisaTests_");

        public void Dispose()
        {
            try { _cartella.Delete(recursive: true); } catch (IOException) { }
        }

        private string NuovoFile()
        {
            string percorso = Path.Combine(_cartella.FullName, Guid.NewGuid().ToString("N") + ".xlsx");
            File.WriteAllBytes(percorso, Contenuto);
            return percorso;
        }

        [Fact]
        public void CopiaInMemoria_FileApertoInModificaDaExcel_SiLeggeComunque()
        {
            // Excel tiene aperto il file che sta modificando in lettura/scrittura, lasciando agli altri la
            // sola lettura: è il caso di un collega con il foglio Verifiche aperto.
            string percorso = NuovoFile();
            using var excel = new FileStream(percorso, FileMode.Open, FileAccess.ReadWrite, FileShare.Read);

            using var copia = LetturaFileCondivisa.CopiaInMemoria(percorso);

            Assert.Equal(Contenuto, copia.ToArray());
            Assert.Equal(0, copia.Position);
        }

        [Fact]
        public void CopiaInMemoria_DopoLaCopia_IlFileNonRestaAgganciato()
        {
            // La copia è ancora viva, ma l'handle sul disco è già chiuso: un salvataggio di Excel (apertura
            // esclusiva, rinomina, cancellazione) non trova più nulla che lo blocchi.
            string percorso = NuovoFile();
            using var copia = LetturaFileCondivisa.CopiaInMemoria(percorso);

            using (new FileStream(percorso, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
            string rinominato = percorso + ".tmp";
            File.Move(percorso, rinominato);
            File.Delete(rinominato);

            Assert.False(File.Exists(rinominato));
        }

        [Fact]
        public void LeggiEInterpreta_InterpretazioneAvvieneSullaCopiaConIlFileGiaChiuso()
        {
            string percorso = NuovoFile();

            bool fileLibero = LetturaFileCondivisa.LeggiEInterpreta(percorso, _ =>
            {
                using (new FileStream(percorso, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
                return true;
            });

            Assert.True(fileLibero);
        }

        [Fact]
        public void LeggiEInterpreta_FileBloccatoPerUnIstante_RiprovaERiesce()
        {
            string percorso = NuovoFile();
            var esclusivo = new FileStream(percorso, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            var attese = new List<int>();

            byte[] letto = LetturaFileCondivisa.LeggiEInterpreta(percorso, copia => copia.ToArray(),
                attendi: ms =>
                {
                    attese.Add(ms);
                    esclusivo.Dispose(); // Excel ha finito di salvare
                });

            Assert.Equal(Contenuto, letto);
            Assert.Equal([LetturaFileCondivisa.AttesaInizialePredefinitaMs], attese);
        }

        [Fact]
        public void LeggiEInterpreta_FileMomentaneamenteAssente_RiprovaERiesce()
        {
            // L'istante del salvataggio di Excel fra "originale rinominato in .tmp" e "nuovo file rinominato
            // al suo posto": il file non esiste.
            string percorso = Path.Combine(_cartella.FullName, "Verifiche ETR500.xlsx");

            byte[] letto = LetturaFileCondivisa.LeggiEInterpreta(percorso, copia => copia.ToArray(),
                attendi: _ => File.WriteAllBytes(percorso, Contenuto));

            Assert.Equal(Contenuto, letto);
        }

        [Fact]
        public void LeggiEInterpreta_ContenutoTroncato_RiprovaERiesce()
        {
            string percorso = NuovoFile();
            int tentativi = 0;

            string esito = LetturaFileCondivisa.LeggiEInterpreta(percorso, _ =>
            {
                if (++tentativi == 1) throw new InvalidDataException("zip troncato");
                return "ok";
            }, attendi: _ => { });

            Assert.Equal("ok", esito);
            Assert.Equal(2, tentativi);
        }

        [Fact]
        public void LeggiEInterpreta_ErroreSegnalatoComeTransitorioDalChiamante_Riprova()
        {
            string percorso = NuovoFile();
            int tentativi = 0;

            string esito = LetturaFileCondivisa.LeggiEInterpreta(percorso, _ =>
            {
                if (++tentativi < 3) throw new FormatException("pacchetto non ancora completo");
                return "ok";
            }, ancheTransitorio: ex => ex is FormatException, attendi: _ => { });

            Assert.Equal("ok", esito);
            Assert.Equal(3, tentativi);
        }

        [Fact]
        public void LeggiEInterpreta_ErroreNonTransitorio_NonRiprova()
        {
            string percorso = NuovoFile();
            int attese = 0;

            Assert.Throws<InvalidOperationException>(() =>
                LetturaFileCondivisa.LeggiEInterpreta<int>(percorso,
                    _ => throw new InvalidOperationException("formato sbagliato"),
                    attendi: _ => attese++));

            Assert.Equal(0, attese);
        }

        [Fact]
        public void LeggiEInterpreta_CartellaInesistente_NonRiprova()
        {
            string percorso = Path.Combine(_cartella.FullName, "non-esiste", "Verifiche.xlsx");
            int attese = 0;

            Assert.Throws<DirectoryNotFoundException>(() =>
                LetturaFileCondivisa.LeggiEInterpreta(percorso, copia => copia.Length, attendi: _ => attese++));

            Assert.Equal(0, attese);
        }

        [Fact]
        public void LeggiEInterpreta_TentativiEsauriti_PropagaLErroreOriginaleConBackoffEsponenziale()
        {
            string percorso = NuovoFile();
            using var esclusivo = new FileStream(percorso, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            var attese = new List<int>();

            var eccezione = Assert.ThrowsAny<IOException>(() =>
                LetturaFileCondivisa.LeggiEInterpreta(percorso, copia => copia.Length, attendi: attese.Add));

            Assert.True(FileOperationRetry.IsSharingViolation(eccezione));
            Assert.Equal([250, 500, 1000], attese);
        }

        [Theory]
        [InlineData(typeof(FileNotFoundException), true)]
        [InlineData(typeof(IOException), true)]
        [InlineData(typeof(InvalidDataException), true)]
        [InlineData(typeof(DirectoryNotFoundException), false)]
        [InlineData(typeof(UnauthorizedAccessException), false)]
        [InlineData(typeof(InvalidOperationException), false)]
        public void EErroreTransitorio_ClassificaGliErroriDiAccesso(Type tipo, bool atteso)
        {
            var eccezione = (Exception)Activator.CreateInstance(tipo)!;

            Assert.Equal(atteso, LetturaFileCondivisa.EErroreTransitorio(eccezione));
        }
    }
}
