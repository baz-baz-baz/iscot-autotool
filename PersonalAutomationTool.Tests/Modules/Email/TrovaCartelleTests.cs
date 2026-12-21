using System;
using System.IO;
using PersonalAutomationTool.Sites.ImcAvMilano.Modules.Email;
using PersonalAutomationTool.Sites.ImcAvMilano.Modules.Email.Trains;
using Xunit;

namespace PersonalAutomationTool.Tests.Modules.Email
{
    /// <summary>
    /// Ricerca delle cartelle madre di una flotta in LOG &amp; DUMP (<see cref="TrainViewHelper.TrovaCartelle"/>),
    /// estratta da <c>LoadCartelle</c> per la Chiusura Ticket aperta direttamente dalla griglia: stessi prefissi,
    /// stesse esclusioni, la più recente preselezionata. Su una cartella temporanea, mai su quella reale.
    /// </summary>
    public sealed class TrovaCartelleTests : IDisposable
    {
        private readonly DirectoryInfo _base = Directory.CreateTempSubdirectory("PatTests_TrovaCartelle_");

        public void Dispose()
        {
            try { _base.Delete(recursive: true); } catch { /* pulizia best-effort */ }
        }

        private void Crea(string nome, DateTime creazione)
        {
            string percorso = Directory.CreateDirectory(Path.Combine(_base.FullName, nome)).FullName;
            Directory.SetCreationTime(percorso, creazione);
        }

        [Fact]
        public void Etr1000_EscludeIFEFH_EPreselezionaLaPiuRecente()
        {
            Crea("ETR1000 12", new DateTime(2026, 12, 1));
            Crea("ETR1000 34", new DateTime(2026, 12, 10));
            Crea("ETR1000 I-F 5", new DateTime(2026, 12, 13));
            Crea("ETR1000 FH 7", new DateTime(2026, 12, 13));
            Crea("ETR1000IF 9", new DateTime(2026, 12, 13));
            Crea("ETR700 117", new DateTime(2026, 12, 13));

            var cartelle = TrainViewHelper.TrovaCartelle(_base.FullName, FlotteEmail.Etr1000.PrefissiCartella, FlotteEmail.Etr1000.PrefissiEsclusi);

            Assert.Equal(["ETR1000 12", "ETR1000 34"], cartelle.Nomi);
            Assert.Equal("ETR1000 34", cartelle.PiuRecente);
        }

        [Fact]
        public void Etr1000If_EntrambiIPrefissi()
        {
            Crea("ETR1000IF 9", new DateTime(2026, 12, 2));
            Crea("ETR1000 I-F 5", new DateTime(2026, 12, 3));
            Crea("ETR1000 12", new DateTime(2026, 12, 4));

            var cartelle = TrainViewHelper.TrovaCartelle(_base.FullName, FlotteEmail.Etr1000If.PrefissiCartella, FlotteEmail.Etr1000If.PrefissiEsclusi);

            Assert.Equal(2, cartelle.Nomi.Count);
            Assert.Contains("ETR1000IF 9", cartelle.Nomi);
            Assert.Contains("ETR1000 I-F 5", cartelle.Nomi);
            Assert.Equal("ETR1000 I-F 5", cartelle.PiuRecente);
        }

        [Fact]
        public void PrefissoSenzaMaiuscole()
        {
            Crea("e404p 12", new DateTime(2026, 12, 2));

            var cartelle = TrainViewHelper.TrovaCartelle(_base.FullName, FlotteEmail.E404P.PrefissiCartella, FlotteEmail.E404P.PrefissiEsclusi);

            Assert.Equal(["e404p 12"], cartelle.Nomi);
        }

        [Fact]
        public void NessunaCartellaDellaFlotta_ElencoVuoto_NessunaPreselezione()
        {
            Crea("ETR700 117", new DateTime(2026, 12, 2));

            var cartelle = TrainViewHelper.TrovaCartelle(_base.FullName, FlotteEmail.Etr522.PrefissiCartella, FlotteEmail.Etr522.PrefissiEsclusi);

            Assert.Empty(cartelle.Nomi);
            Assert.Null(cartelle.PiuRecente);
        }

        [Fact]
        public void CartellaBaseInesistente_EccezioneAlChiamante()
        {
            string inesistente = Path.Combine(_base.FullName, "non-esiste");

            Assert.Throws<DirectoryNotFoundException>(() => TrainViewHelper.TrovaCartelle(inesistente, ["E404P"], null));
        }
    }
}
