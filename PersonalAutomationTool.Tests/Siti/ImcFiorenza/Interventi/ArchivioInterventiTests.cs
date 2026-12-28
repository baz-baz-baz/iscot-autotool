using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using PersonalAutomationTool.Shell.Infrastruttura;
using PersonalAutomationTool.Sites.ImcFiorenza.Interventi;
using Xunit;

namespace PersonalAutomationTool.Tests.Siti.ImcFiorenza.Interventi
{
    /// <summary>L'archivio degli interventi: ciò che si scrive si ritrova riaprendo, e un file rovinato non si perde.</summary>
    public sealed class ArchivioInterventiTests : IDisposable
    {
        private readonly DirectoryInfo _sito = Directory.CreateTempSubdirectory("PatTests_archivio_");
        private readonly EventBus _bus = new(azione => azione());
        private readonly List<string> _anomalie = [];
        private string Percorso => Path.Combine(_sito.FullName, ArchivioInterventi.NomeFile);

        public void Dispose()
        {
            try { _sito.Delete(recursive: true); } catch (IOException) { }
        }

        private ArchivioInterventi Apri() => new(_sito.FullName, _bus, (contesto, _) => _anomalie.Add(contesto));

        [Fact]
        public async Task Modifiche_Annunciate_ERitrovateRiaprendo()
        {
            var annunci = new List<string>();
            _bus.Sottoscrivi<InterventiCambiati>(e => annunci.Add(e.Id), Consegna.Immediata);
            var archivio = Apri();
            var primo = archivio.Aggiungi(InterventoDiProva.Crea("1", "2"));
            var secondo = archivio.Aggiungi(InterventoDiProva.Crea("1") with { Giorno = InterventoDiProva.Giorno.AddDays(1) });

            archivio.Modifica(primo.Id, i => i with
            {
                Impianto = Impianti.Novate,
                Correzioni = new Dictionary<string, IReadOnlyDictionary<string, string>> { ["report/17"] = new Dictionary<string, string> { ["B49"] = "nota" } },
                Generati = new Dictionary<string, DocumentoFatto> { [@"ETR\a.pdf"] = new("1", "2") { Firma = "3", Prima = [new("0", "2") { Firma = "4", Vista = "5" }] } },
            });
            archivio.Modifica(primo.Id, i => i.Con(i.Lavori[1], l => l with { Sostituzioni = [new("PIASTRA", "1", "2", "3", "4")], Bozza = new DateTime(2026, 12, 21, 23, 0, 0), NellaBozza = new Dictionary<string, string> { ["DDC.pdf"] = "3" }, BozzaIndietro = true }));
            await archivio.FermaAsync();

            Assert.Equal([primo.Id, secondo.Id, primo.Id, primo.Id], annunci);
            var riaperto = Apri();
            Assert.Equal([secondo.Id, primo.Id], riaperto.Tutti.Select(i => i.Id));
            var letto = riaperto.Trova(primo.Id)!;
            Assert.Equal((Impianti.Novate, "nota"), (letto.Impianto, letto.Correzioni["report/17"]["B49"]));
            Assert.Equal(System.Text.Json.JsonSerializer.Serialize(archivio.Trova(primo.Id)), System.Text.Json.JsonSerializer.Serialize(letto)); // negli elenchi conta il contenuto
            Assert.False(letto.Concluso);
            Assert.Empty(_anomalie);
        }

        /// <summary>Ricreare le stesse cartelle non fa perdere ciò che si era già scritto, e l'impianto scelto resta: «Nuovo intervento» comincia sempre a Fiorenza.</summary>
        [Fact]
        public async Task StessoLavoroDiNuovo_RestaQuelloDiPrima_ConLaCartellaInPiu()
        {
            var archivio = Apri();
            var primo = archivio.Aggiungi(InterventoDiProva.Crea("1") with { Descrizione = "già scritta", Impianto = Impianti.Camnago, Allegati = ["foto.jpg"], Lavori = [.. InterventoDiProva.Crea("1").Lavori.Select(l => l with { Avviso = "" })] });
            var ancora = InterventoDiProva.Crea("1") with { Descrizione = "", Allegati = ["altro.pdf", "FOTO.jpg"], Lavori = [.. InterventoDiProva.Crea("1").Lavori.Select(l => l with { OrdineDiLavoro = "OdL.pdf" })] };
            ancora = ancora with { Cartelle = [ancora.Cartelle[0] with { Sottocartelle = [.. ancora.Cartelle[0].Sottocartelle, "SR1250031 DUMP x"] }] };

            var unito = archivio.Aggiungi(ancora);

            Assert.Equal((primo.Id, "già scritta", Impianti.Camnago, "100001234567"), (unito.Id, unito.Descrizione, unito.Impianto, unito.Lavori[0].Avviso));
            Assert.Equal(2, unito.CartelleLogDump().Count());
            Assert.Equal(("OdL.pdf", "foto.jpg, altro.pdf"), (unito.Lavori[0].OrdineDiLavoro, string.Join(", ", unito.Allegati))); // l'OdL trascinato questa volta
            Assert.Equal("OdL.pdf", archivio.Aggiungi(ancora with { Lavori = [.. ancora.Lavori.Select(l => l with { OrdineDiLavoro = "un altro.pdf" })] }).Lavori[0].OrdineDiLavoro);
            Assert.Single(archivio.Tutti);
            await archivio.FermaAsync();
        }

        [Fact]
        public async Task Togli_SoloDallElenco()
        {
            var archivio = Apri();
            var i = archivio.Aggiungi(InterventoDiProva.Crea());
            archivio.Togli(i.Id);
            Assert.Null(archivio.Modifica(i.Id, x => x));
            await archivio.FermaAsync();
            Assert.Empty(Apri().Tutti);
        }

        [Fact]
        public async Task FileIllegibile_MessoDaParte_NonCancellato()
        {
            File.WriteAllText(Percorso, "{ rovinato");

            var archivio = Apri();
            archivio.Aggiungi(InterventoDiProva.Crea());
            await archivio.FermaAsync();

            Assert.Equal("{ rovinato", File.ReadAllText(Directory.GetFiles(_sito.FullName, "interventi.illeggibile_*.json").Single()));
            Assert.Single(Apri().Tutti);
            Assert.Contains(_anomalie, a => a.Contains("illeggibile"));
        }

        /// <summary>Il file è occupato mentre si scrive: si avvisa una volta, si riprova, e appena si libera è tutto lì.</summary>
        [Fact]
        public async Task ScritturaFallita_SiRiprovaFinoAQuandoRiesce()
        {
            var avvisi = new System.Collections.Concurrent.ConcurrentQueue<string?>();
            _bus.Sottoscrivi<SalvataggioInterventi>(e => avvisi.Enqueue(e.Problema), Consegna.Immediata);
            var archivio = Apri();
            var i = archivio.Aggiungi(InterventoDiProva.Crea("1"));
            await Attendi(() => File.Exists(Percorso));

            using (new FileStream(Percorso, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                archivio.Modifica(i.Id, x => x with { Descrizione = "scritta a file bloccato" });
                await Attendi(() => archivio.Problema is not null);
                Assert.Contains("al sicuro", archivio.Problema);
            }
            await Attendi(() => archivio.Problema is null); // da solo, senza altre modifiche

            Assert.Equal("scritta a file bloccato", Apri().Trova(i.Id)!.Descrizione);
            Assert.False(File.Exists(Path.Combine(_sito.FullName, ArchivioInterventi.NomeRecupero)));
            Assert.Equal(2, avvisi.Count);
            Assert.Null(avvisi.Last());
            await archivio.FermaAsync();
        }

        /// <summary>Il programma si chiude con il file ancora occupato: all'avvio dopo le modifiche ci sono.</summary>
        [Fact]
        public async Task ChiusoConIlFileBloccato_LeModificheTornanoAllAvvioDopo()
        {
            var archivio = Apri();
            var i = archivio.Aggiungi(InterventoDiProva.Crea("1"));
            await Attendi(() => File.Exists(Percorso));
            using (new FileStream(Percorso, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                archivio.Modifica(i.Id, x => x with { Descrizione = "ultima" });
                await archivio.FermaAsync();
            }

            var riaperto = Apri();
            Assert.Equal("ultima", riaperto.Trova(i.Id)!.Descrizione);
            await riaperto.FermaAsync();
            Assert.False(File.Exists(Path.Combine(_sito.FullName, ArchivioInterventi.NomeRecupero)));
            Assert.Contains("ultima", File.ReadAllText(Percorso));
        }

        /// <summary>Una copia di sicurezza più vecchia del file vero non vale niente.</summary>
        [Fact]
        public async Task RecuperoVecchio_Ignorato()
        {
            string recupero = Path.Combine(_sito.FullName, ArchivioInterventi.NomeRecupero);
            var archivio = Apri();
            var i = archivio.Aggiungi(InterventoDiProva.Crea("1") with { Descrizione = "buona" });
            await archivio.FermaAsync();
            File.WriteAllText(recupero, File.ReadAllText(Percorso).Replace("buona", "vecchia"));
            File.SetLastWriteTimeUtc(recupero, File.GetLastWriteTimeUtc(Percorso).AddMinutes(-1));

            Assert.Equal("buona", Apri().Trova(i.Id)!.Descrizione);
        }

        private static async Task Attendi(Func<bool> condizione)
        {
            for (int n = 0; n < 200 && !condizione(); n++) await Task.Delay(50);
            Assert.True(condizione());
        }

        /// <summary>Un altro programma lo tiene chiuso: non si legge e non si sposta. Sovrascriverlo cancellerebbe gli interventi che contiene.</summary>
        [Fact]
        public async Task FileBloccato_NonSovrascritto()
        {
            File.WriteAllText(Percorso, "contenuto di prima");
            ArchivioInterventi archivio;
            using (new FileStream(Percorso, FileMode.Open, FileAccess.Read, FileShare.None)) archivio = Apri();

            archivio.Aggiungi(InterventoDiProva.Crea());
            await archivio.FermaAsync();

            Assert.Single(archivio.Tutti); // in questa sessione si lavora lo stesso
            Assert.Equal("contenuto di prima", File.ReadAllText(Percorso));
            Assert.Contains(_anomalie, a => a.Contains("non verranno salvati"));
        }
    }
}
