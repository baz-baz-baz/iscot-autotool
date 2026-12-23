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
                Generati = new Dictionary<string, DocumentoFatto> { [@"ETR\a.pdf"] = new("1", "2") },
            });
            archivio.Modifica(primo.Id, i => i.Con(i.Lavori[1], l => l with { Sostituzioni = [new("PIASTRA", "1", "2", "3", "4")], Bozza = new DateTime(2026, 12, 21, 23, 0, 0) }));
            await archivio.FermaAsync();

            Assert.Equal([primo.Id, secondo.Id, primo.Id, primo.Id], annunci);
            var riaperto = Apri();
            Assert.Equal([secondo.Id, primo.Id], riaperto.Tutti.Select(i => i.Id));
            var letto = riaperto.Trova(primo.Id)!;
            Assert.Equal((Impianti.Novate, "nota", new DocumentoFatto("1", "2")), (letto.Impianto, letto.Correzioni["report/17"]["B49"], letto.Generati[@"ETR\a.pdf"]));
            Assert.Equal(System.Text.Json.JsonSerializer.Serialize(archivio.Trova(primo.Id)!.Lavori), System.Text.Json.JsonSerializer.Serialize(letto.Lavori)); // negli elenchi conta il contenuto
            Assert.False(letto.Concluso);
            Assert.Empty(_anomalie);
        }

        /// <summary>Ricreare le stesse cartelle non fa perdere ciò che si era già scritto.</summary>
        [Fact]
        public async Task StessoLavoroDiNuovo_RestaQuelloDiPrima_ConLaCartellaInPiu()
        {
            var archivio = Apri();
            var primo = archivio.Aggiungi(InterventoDiProva.Crea("1") with { Descrizione = "già scritta", Lavori = [.. InterventoDiProva.Crea("1").Lavori.Select(l => l with { Avviso = "" })] });
            var ancora = InterventoDiProva.Crea("1") with { Descrizione = "", Impianto = Impianti.Camnago };
            ancora = ancora with { Cartelle = [ancora.Cartelle[0] with { Sottocartelle = [.. ancora.Cartelle[0].Sottocartelle, "SR1250031 DUMP x"] }] };

            var unito = archivio.Aggiungi(ancora);

            Assert.Equal((primo.Id, "già scritta", Impianti.Camnago, "100001234567"), (unito.Id, unito.Descrizione, unito.Impianto, unito.Lavori[0].Avviso));
            Assert.Equal(2, unito.CartelleLogDump().Count());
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
