using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using PersonalAutomationTool.Avvio;
using PersonalAutomationTool.Shell.Infrastruttura;
using Xunit;

namespace PersonalAutomationTool.Tests.Avvio
{
    /// <summary>
    /// L'avvio leggero (<c>PersonalAutomationTool.Avvio</c>): che cosa scarica, e quando rifiuta. Il sorgente è collegato a questo
    /// progetto, perché quello dell'avvio è per il .NET Framework; la rete è finta e la cartella temporanea.
    /// </summary>
    public sealed class InstallazioneTests : IDisposable
    {
        private const string Indirizzo = Installazione.InizioDownload + "v9.9.9/PersonalAutomationTool.exe";

        private readonly string _cartella = Path.Combine(Path.GetTempPath(), "avvio_" + Guid.NewGuid().ToString("N"));
        private readonly byte[] _programma = [.. Enumerable.Range(0, 300_000).Select(i => (byte)(i % 251))];

        public void Dispose()
        {
            if (Directory.Exists(_cartella)) Directory.Delete(_cartella, recursive: true);
        }

        [Fact]
        public async Task PrimoAvvio_ScaricaVerificaEMetteAlSuoPosto()
        {
            using var installazione = Crea(new ReteFinta(Release(), _programma));
            Assert.False(installazione.Presente);
            var passi = new List<(long Scaricati, long Totali)>();

            await installazione.ScaricaAsync((s, t) => passi.Add((s, t)), CancellationToken.None);

            Assert.True(installazione.Presente);
            Assert.Equal(_programma, File.ReadAllBytes(installazione.Eseguibile));
            Assert.Equal((0, _programma.Length), passi[0]);
            Assert.Equal((_programma.Length, _programma.Length), passi[^1]);
            Assert.Equal([installazione.Eseguibile], Directory.GetFiles(_cartella)); // nessun file parziale
        }

        /// <summary>Nella release può esserci un altro <c>.exe</c>, anche prima: conta il nome.</summary>
        [Fact]
        public async Task PiuFileNellaRelease_PrendeIlProgramma()
        {
            string altro = Voce("AvviaPersonalAutomationTool.exe", Installazione.InizioDownload + "v9.9.9/altro.exe", 10, "sha256:00");
            var rete = new ReteFinta(Release(prima: altro + ","), _programma);
            using var installazione = Crea(rete);

            await installazione.ScaricaAsync((_, _) => { }, CancellationToken.None);

            Assert.Equal([Installazione.IndirizzoRelease, Indirizzo], rete.Richieste);
        }

        [Fact]
        public async Task ProgrammaRovinatoEDownloadTroncato_VengonoSostituiti()
        {
            Directory.CreateDirectory(_cartella);
            using var installazione = Crea(new ReteFinta(Release(), _programma));
            File.WriteAllText(installazione.Eseguibile, "rovinato");
            File.WriteAllBytes(installazione.Eseguibile + ".scaricamento", new byte[_programma.Length * 2]);

            await installazione.ScaricaAsync((_, _) => { }, CancellationToken.None);

            Assert.Equal(_programma, File.ReadAllBytes(installazione.Eseguibile));
            Assert.Single(Directory.GetFiles(_cartella));
        }

        /// <summary>I codici li dà Windows: un file vuoto, uno corto e uno che non è un programma ne hanno tre diversi.</summary>
        [Theory]
        [InlineData("")]
        [InlineData("rovinato\n")]
        [InlineData("<html>pagina di errore</html>")]
        public void ProgrammaRovinato_SiRiconosceDallErroreDiWindows(string contenuto)
        {
            Directory.CreateDirectory(_cartella);
            string file = Path.Combine(_cartella, Installazione.NomeEseguibile);
            File.WriteAllText(file, contenuto);

            var errore = Assert.Throws<Win32Exception>(() => Process.Start(new ProcessStartInfo(file) { UseShellExecute = false }));

            Assert.True(Installazione.Rovinato(errore), errore.NativeErrorCode.ToString());
            Assert.False(Installazione.Rovinato(new Win32Exception(5))); // accesso negato
        }

        /// <summary>Un byte diverso, un file troncato, uno più lungo: nessuno dei tre diventa un programma da aprire.</summary>
        [Theory]
        [InlineData(0)]
        [InlineData(-1)]
        [InlineData(1)]
        public async Task FileDiversoDaQuelloPubblicato_NonSiUsa(int differenza)
        {
            byte[] arrivato = [.. _programma.Take(_programma.Length + Math.Min(differenza, 0)), .. new byte[Math.Max(differenza, 0)]];
            if (differenza == 0) arrivato[1000] ^= 1;
            Directory.CreateDirectory(_cartella);
            using var installazione = Crea(new ReteFinta(Release(), arrivato));
            File.WriteAllText(installazione.Eseguibile, "quello di prima");

            var errore = await Assert.ThrowsAsync<ErroreInstallazione>(() => installazione.ScaricaAsync((_, _) => { }, CancellationToken.None));

            Assert.Contains("non è uguale a quello pubblicato", errore.Message);
            Assert.Equal("quello di prima", File.ReadAllText(installazione.Eseguibile));
            Assert.Single(Directory.GetFiles(_cartella));
        }

        [Theory]
        [InlineData("https://example.com/PersonalAutomationTool.exe", "sha256:00")]
        [InlineData("http://github.com/baz-baz-baz/iscot-autotool/releases/download/v9.9.9/PersonalAutomationTool.exe", "sha256:00")]
        [InlineData(Indirizzo, "")]
        public async Task IndirizzoEstraneoOSenzaImpronta_NonSiScarica(string indirizzo, string impronta)
        {
            var rete = new ReteFinta($$"""{"assets":[{{Voce(Installazione.NomeEseguibile, indirizzo, _programma.Length, impronta)}}]}""", _programma);
            using var installazione = Crea(rete);

            await Assert.ThrowsAsync<ErroreInstallazione>(() => installazione.ScaricaAsync((_, _) => { }, CancellationToken.None));

            Assert.Equal([Installazione.IndirizzoRelease], rete.Richieste);
            Assert.False(installazione.Presente);
        }

        [Fact]
        public async Task SenzaRete_LoDice()
        {
            using var installazione = Crea(new ReteFinta(null, _programma));

            var errore = await Assert.ThrowsAsync<ErroreInstallazione>(() => installazione.ScaricaAsync((_, _) => { }, CancellationToken.None));

            Assert.Contains("Controlla la connessione a Internet", errore.Message);
            Assert.Empty(Directory.GetFiles(_cartella));
        }

        [Fact]
        public async Task ReteCheSiFerma_SmetteDiAspettare()
        {
            using var installazione = Crea(new ReteFinta(Release(), _programma) { SiFermaDopo = 100_000 }, TimeSpan.FromMilliseconds(400));

            var errore = await Assert.ThrowsAsync<ErroreInstallazione>(() => installazione.ScaricaAsync((_, _) => { }, CancellationToken.None));

            Assert.Contains("La connessione si è fermata", errore.Message);
            Assert.Empty(Directory.GetFiles(_cartella));
        }

        [Fact]
        public async Task Annulla_FermaTuttoSenzaLasciareFile()
        {
            using var annulla = new CancellationTokenSource();
            using var installazione = Crea(new ReteFinta(Release(), _programma) { SiFermaDopo = 100_000 });

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => installazione.ScaricaAsync((s, _) =>
            {
                if (s > 0) annulla.CancelAfter(50);
            }, annulla.Token));

            Assert.Empty(Directory.GetFiles(_cartella));
        }

        /// <summary>L'avvio e gli aggiornamenti devono parlare dello stesso programma: stesso repository, stesso nome del file.</summary>
        [Theory]
        [InlineData("RepoOwner", Installazione.Proprietario)]
        [InlineData("RepoName", Installazione.Repository)]
        [InlineData("NomeEseguibile", Installazione.NomeEseguibile)]
        public void StessoProgrammaDegliAggiornamenti(string costante, string atteso)
        {
            var campo = typeof(AutoUpdateService).GetField(costante, BindingFlags.NonPublic | BindingFlags.Static);

            Assert.Equal(atteso, campo?.GetRawConstantValue());
        }

        private Installazione Crea(ReteFinta rete, TimeSpan? attesa = null) => new(_cartella, rete, attesa ?? TimeSpan.FromSeconds(20));

        private string Release(string prima = "") =>
            $$"""{"tag_name":"v9.9.9","assets":[{{prima}}{{Voce(Installazione.NomeEseguibile, Indirizzo, _programma.Length, "sha256:" + Convert.ToHexString(SHA256.HashData(_programma)))}}]}""";

        private static string Voce(string nome, string indirizzo, int grandezza, string impronta) =>
            $$"""{"name":"{{nome}}","size":{{grandezza}},"digest":"{{impronta}}","browser_download_url":"{{indirizzo}}"}""";

        /// <summary>Risponde con la release e poi con il file. Senza release la rete manca.</summary>
        private sealed class ReteFinta(string? release, byte[] file) : HttpMessageHandler
        {
            public List<string> Richieste { get; } = [];

            public int? SiFermaDopo { get; init; }

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage richiesta, CancellationToken cancellationToken)
            {
                string indirizzo = richiesta.RequestUri!.ToString();
                Richieste.Add(indirizzo);
                if (release is null) throw new HttpRequestException("rete assente");
                HttpContent corpo = indirizzo == Installazione.IndirizzoRelease
                    ? new StringContent(release, Encoding.UTF8, "application/json")
                    : new StreamContent(SiFermaDopo is { } dopo ? new FlussoCheSiFerma(file, dopo) : new MemoryStream(file));
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = corpo });
            }
        }

        /// <summary>Dà i primi byte, poi più nulla finché non lo si interrompe.</summary>
        private sealed class FlussoCheSiFerma(byte[] file, int dopo) : MemoryStream(file)
        {
            public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
            {
                if (Position >= dopo) await Task.Delay(Timeout.Infinite, cancellationToken);
                return await base.ReadAsync(buffer, cancellationToken);
            }

            public override async Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
                await ReadAsync(buffer.AsMemory(offset, count), cancellationToken);
        }
    }
}
