using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using PersonalAutomationTool.Shell.Infrastruttura;
using Xunit;

namespace PersonalAutomationTool.Tests.Shell
{
    /// <summary>Chi vince fra copia condivisa e copia locale, e la sostituzione di un file in un colpo solo.</summary>
    public sealed class FusioneATreVieTests
    {
        private static Dictionary<string, string> Voci(string testo) =>
            testo.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(v => v.Split('=')).ToDictionary(v => v[0], v => v[1]);

        /// <summary>Base, locale e condivisa come «chiave=valore»; poi la locale dopo la fusione e le modifiche locali rimaste.</summary>
        [Theory]
        [InlineData("a=1", "a=1", "a=2", "a=2", "")]           // cambiata solo su SharePoint
        [InlineData("a=1", "a=9", "a=1", "a=9", "a")]          // cambiata solo qui
        [InlineData("a=1", "a=9", "a=2", "a=9", "a")]          // cambiata da tutti e due: resta quella dell'utente
        [InlineData("a=1", "a=2", "a=2", "a=2", "")]           // cambiata allo stesso modo
        [InlineData("a=1", "a=1", "a=1 b=1", "a=1 b=1", "")]   // nuova su SharePoint
        [InlineData("a=1 b=1", "a=1 b=1", "a=1", "a=1", "")]   // tolta da SharePoint
        [InlineData("a=1 b=1", "a=1 b=9", "a=1", "a=1 b=9", "b")] // tolta da SharePoint ma modificata qui
        [InlineData("a=1", "a=1 c=1", "a=1", "a=1 c=1", "c")]  // aggiunta qui
        [InlineData("a=1 b=1", "a=1", "a=1 b=1", "a=1", "b")]  // tolta qui
        public void Fondi(string diBase, string locale, string condivisa, string attesa, string modifiche)
        {
            var locali = Voci(locale);
            var esito = FusioneATreVie.Fondi(Voci(diBase), locali, Voci(condivisa));

            foreach (string chiave in esito.DaTogliere) locali.Remove(chiave);
            foreach (var (chiave, valore) in esito.DaScrivere) locali[chiave] = valore;
            Assert.Equal(Voci(attesa).OrderBy(v => v.Key), locali.OrderBy(v => v.Key));
            Assert.Equal(modifiche, string.Join(' ', esito.ModificheLocali));
        }

        [Fact]
        public void SenzaBase_OgniDifferenzaEUnaModificaLocale_MaVincendoSparisce()
        {
            var senzaBase = FusioneATreVie.Fondi(null, Voci("a=1 b=1"), Voci("a=2 c=1"));
            Assert.Equal(["c"], senzaBase.DaScrivere.Keys);
            Assert.Empty(senzaBase.DaTogliere);
            Assert.Equal(["a", "b"], senzaBase.ModificheLocali);

            var vince = FusioneATreVie.Fondi(null, Voci("a=1 b=1"), Voci("a=2 c=1"), vinceLaCondivisa: true);
            Assert.Equal(["a", "c"], vince.DaScrivere.Keys);
            Assert.Equal(["b"], vince.DaTogliere);
            Assert.Empty(vince.ModificheLocali);
        }

        [Fact]
        public void PerChiave_IDoppioniNonSpariscono()
        {
            Assert.Equal(["a", "a #2", "b", "A #3"], FusioneATreVie.PerChiave(["a", "a", "b", "A"], v => v).Keys);
        }

        [Fact]
        public async Task ScritturaAtomica_ChiLeggeNonVedeMaiUnFileAMeta()
        {
            var cartella = Directory.CreateTempSubdirectory("PatTests_atomica_");
            try
            {
                string percorso = Path.Combine(cartella.FullName, "nuova", "dati.bin");
                byte[] uno = [.. Enumerable.Repeat((byte)1, 200_000)], due = [.. Enumerable.Repeat((byte)2, 300_000)];
                ScritturaAtomica.Scrivi(percorso, uno);

                var scrittura = Task.Run(() => { for (int i = 0; i < 20; i++) ScritturaAtomica.Scrivi(percorso, i % 2 == 0 ? due : uno); });
                while (!scrittura.IsCompleted)
                {
                    byte[] letto;
                    using (var file = new FileStream(percorso, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    {
                        letto = new byte[file.Length];
                        file.ReadExactly(letto);
                    }
                    Assert.Equal(letto[0] == 1 ? 200_000 : 300_000, letto.Length);
                    Assert.Equal(letto[0], letto[^1]);
                    await Task.Delay(5);
                }
                await scrittura;
                Assert.Equal(["dati.bin"], Directory.GetFiles(Path.GetDirectoryName(percorso)!).Select(Path.GetFileName));
            }
            finally
            {
                cartella.Delete(recursive: true);
            }
        }
    }
}
