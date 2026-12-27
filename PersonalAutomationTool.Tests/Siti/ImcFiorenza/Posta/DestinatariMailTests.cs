using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using PersonalAutomationTool.Shell.Infrastruttura;
using PersonalAutomationTool.Sites.ImcFiorenza.Condivisi;
using PersonalAutomationTool.Sites.ImcFiorenza.Consegne;
using PersonalAutomationTool.Sites.ImcFiorenza.Pagine;
using PersonalAutomationTool.Sites.ImcFiorenza.Posta;
using Xunit;

namespace PersonalAutomationTool.Tests.Siti.ImcFiorenza.Posta
{
    /// <summary>Una posta finta: nessun test apre Outlook.</summary>
    internal sealed class PostaFinta : IPosta
    {
        public List<BozzaMail> Aperte { get; } = [];
        public DestinatariMail? Ultimi { get; set; }
        public PassaggioPrecedente? Passaggio { get; set; }

        /// <summary>I destinatari dell'ultima «Consegna…» inviata, per impianto.</summary>
        public Dictionary<string, DestinatariMail> UltimeConsegne { get; } = [];
        public string? Errore { get; set; }

        /// <summary>Outlook ci mette un po' ad aprirsi; null se è già aperto.</summary>
        public TaskCompletionSource? Attesa { get; set; }

        public Task ApriAsync(IReadOnlyList<BozzaMail> bozze)
        {
            if (Errore is not null) throw new PostaException(Errore);
            Aperte.AddRange(bozze);
            return Attesa?.Task ?? Task.CompletedTask;
        }

        public Task<DestinatariMail?> UltimiDestinatariAsync() => Errore is null ? Task.FromResult(Ultimi) : throw new PostaException(Errore);

        public Task<DestinatariMail?> UltimaConsegnaAsync(string impianto) => Errore is null ? Task.FromResult(UltimeConsegne.GetValueOrDefault(impianto)) : throw new PostaException(Errore);

        public Task<PassaggioPrecedente?> UltimoPassaggioAsync() => Errore is null ? Task.FromResult(Passaggio) : throw new PostaException(Errore);
    }

    /// <summary>Il file dei destinatari, la copia su questo PC e la pagina di Sviluppo che li mostra.</summary>
    public sealed class DestinatariMailTests : IDisposable
    {
        private readonly DirectoryInfo _sito = Directory.CreateTempSubdirectory("PatTests_destinatari_");
        private readonly List<string> _anomalie = [];
        private readonly PostaFinta _posta = new();
        private string Esportato => Path.Combine(_sito.FullName, "esportato.json");

        public void Dispose()
        {
            try { _sito.Delete(recursive: true); } catch (IOException) { }
        }

        private FonteDestinatari Fonte() => new(_sito.FullName, (contesto, _) => _anomalie.Add(contesto));

        private static byte[] Utf8(string testo) => Encoding.UTF8.GetBytes(testo);

        [Fact]
        public void File_FormeAmmesse()
        {
            var atteso = new DestinatariMail(["uno@example.com", "due@example.com"], ["tre@example.com"]);
            foreach (string json in new[]
                     {
                         """{ "a": ["uno@example.com", " due@example.com ", "UNO@example.com"], "cc": ["tre@example.com"] }""",
                         "\uFEFF" + """{ "A": "uno@example.com; due@example.com", "CC": "tre@example.com", /* nota */ }""",
                     })
            {
                var letti = DestinatariMail.Leggi(Utf8(json));
                Assert.Equal(atteso.A, letti.A);
                Assert.Equal(atteso.Cc, letti.Cc);
            }
            var scritti = DestinatariMail.Leggi(atteso.Scrivi());
            Assert.Equal(atteso.A.Concat(atteso.Cc), scritti.A.Concat(scritti.Cc));
        }

        /// <summary>Il motivo finisce nel log: non deve ripetere gli indirizzi.</summary>
        [Theory]
        [InlineData("[]", "non è un oggetto JSON")]
        [InlineData("{ rotto", "non è un JSON leggibile")]
        [InlineData("""{ "a": [1] }""", "non è un JSON leggibile")]
        [InlineData("""{ "a": [], "cc": ["tre@example.com"] }""", "serve almeno un destinatario in A")]
        [InlineData("""{ "a": ["uno@example.com", "segreto"] }""", "l'indirizzo 2 in A non è valido")]
        [InlineData("""{ "a": ["uno@example.com"], "cc": ["segreto"] }""", "l'indirizzo 1 in CC non è valido")]
        public void File_NonValido_DicePerche(string json, string motivo)
        {
            var errore = Assert.Throws<InvalidDataException>(() => DestinatariMail.Leggi(Utf8(json)));
            Assert.Equal(motivo, errore.Message);
        }

        [Fact]
        public void Copia_RestaRiaprendo()
        {
            var fonte = Fonte();
            Assert.True(fonte.Attuali.Vuoti);
            Assert.Throws<InvalidDataException>(() => fonte.SalvaQui(new DestinatariMail([], [])));

            fonte.SalvaQui(new DestinatariMail(["uno@example.com"], []));

            Assert.Equal(["uno@example.com"], Fonte().Attuali.A);
            Assert.Equal("destinatari_fiorenza.json", FonteDestinatari.NomeFile);
            Assert.Empty(_anomalie);
        }

        private DestinatariFiorenzaViewModel Pagina(FonteDestinatari fonte) => new(fonte, _posta, nome => { Assert.Equal("destinatari_fiorenza.json", nome); return Esportato; });

        [Fact]
        public async Task Pagina_DallUltimaMail_SalvaEdEsporta()
        {
            var fonte = Fonte();
            var pagina = Pagina(fonte);
            Assert.True(pagina.Modificabili);
            Assert.False(pagina.EsportaCommand.CanExecute(null));
            await pagina.PrendiDaUltimaMailAsync();
            Assert.True(pagina.Errore); // non ce n'è nessuna

            _posta.Ultimi = new DestinatariMail(["uno@example.com", "due@example.com"], ["tre@example.com"]);
            await pagina.PrendiDaUltimaMailAsync();
            Assert.Equal($"uno@example.com{Environment.NewLine}due@example.com", pagina.A);
            Assert.True(pagina.Modificati);
            Assert.True(fonte.Attuali.Vuoti); // finché non si salva

            pagina.SalvaCommand.Execute(null);
            Assert.False(pagina.Modificati);
            Assert.Equal(["tre@example.com"], fonte.Attuali.Cc);
            pagina.EsportaCommand.Execute(null);
            Assert.Equal(2, DestinatariMail.Leggi(File.ReadAllBytes(Esportato)).A.Count);

            pagina.A = "sbagliato";
            pagina.SalvaCommand.Execute(null);
            Assert.Equal((true, "Non salvati: l'indirizzo 1 in A non è valido."), (pagina.Errore, pagina.Messaggio));
            Assert.Equal(2, fonte.Attuali.A.Count);
        }

        /// <summary>Quelli di SharePoint comandano: qui si vedono e basta.</summary>
        [Fact]
        public void Pagina_DaSharePoint_SolaLettura()
        {
            var fonte = Fonte();
            var pagina = Pagina(fonte);
            pagina.A = "a mano@example.com";

            fonte.Accetta(new ContenutoLetto(Utf8("""{ "a": ["uno@example.com"] }"""), "impronta", DateTime.UtcNow));
            fonte.Stato = new StatoFonte(OrigineDati.SharePoint, DateTime.Now, null, []);
            pagina.Rileggi();

            Assert.Equal(("uno@example.com", false, false), (pagina.A, pagina.Modificabili, pagina.Modificati));
            Assert.False(pagina.SalvaCommand.CanExecute(null));
            Assert.False(pagina.UltimaMailCommand.CanExecute(null));
            Assert.True(pagina.EsportaCommand.CanExecute(null));
        }
    }
}
