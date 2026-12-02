using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using PersonalAutomationTool.Core;
using PersonalAutomationTool.Core.Eventi;
using PersonalAutomationTool.Core.RealtimeImc;
using Xunit;

namespace PersonalAutomationTool.Tests.Core.RealtimeImc
{
    /// <summary>
    /// "Cancella Realtime" (<see cref="CancellazioneRealtimeImc"/>) su cartelle temporanee: elimina solo i file del
    /// Realtime, senza errori per quelli già assenti, senza eccezioni per quelli bloccati; toglie il tabulato solo se il
    /// PDF non c'è più. I contenuti dei file sono finti: la cancellazione non li legge.
    ///
    /// <para>Un errore del disco finisce nel log degli errori, che è globale: collection serializzata "CrashReporterLog".</para>
    /// </summary>
    [Collection("CrashReporterLog")]
    public sealed class CancellazioneRealtimeImcTests : IDisposable
    {
        private const string Pdf = MonitorRealtimeImc.NomeFile;
        private const string Registro = RegistroLettureRealtimeImc.NomeFile;
        private const string RegistroPrecedente = RegistroLettureRealtimeImc.NomeFilePrecedente;
        private const string Testo = CancellazioneRealtimeImc.NomeFileTesto;

        /// <summary>Riprove brevi: un file bloccato non deve allungare la suite.</summary>
        private const int Tentativi = 2;
        private const int AttesaMs = 20;

        private readonly DirectoryInfo _radice = Directory.CreateTempSubdirectory("PatTests_CancellaRealtime_");
        private readonly string _cartella;
        private readonly EventBus _bus = new(azione => azione());
        private readonly StatoRealtimeImc _stato = new();
        private readonly ConcurrentQueue<TabulatoRealtimeImcCancellato> _eventi = new();
        private readonly TabulatoRealtimeImc _tabulato = new()
        {
            NomeFile = Pdf,
            Impronta = new string('A', 64),
            UltimaModificaFile = new DateTime(2026, 3, 14, 9, 26, 0),
            LettoAlle = new DateTimeOffset(2026, 3, 14, 9, 26, 5, TimeSpan.FromHours(1)),
            Righe = [],
            Annotazioni = [],
        };

        public CancellazioneRealtimeImcTests()
        {
            CrashReporter.PercorsoLogSostitutivo = Path.Combine(_radice.FullName, "crash.log");
            _cartella = Directory.CreateDirectory(Path.Combine(_radice.FullName, "LOG & DUMP")).FullName;
            _bus.Sottoscrivi<TabulatoRealtimeImcCancellato>(_eventi.Enqueue, Consegna.Immediata);
            _stato.Imposta(_tabulato);
        }

        public void Dispose()
        {
            CrashReporter.PercorsoLogSostitutivo = null;
            foreach (var file in _radice.EnumerateFiles("*", SearchOption.AllDirectories)) file.IsReadOnly = false;
            try { _radice.Delete(recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        private string Percorso(string nome) => Path.Combine(_cartella, nome);

        private void Crea(params string[] nomi)
        {
            foreach (string nome in nomi) File.WriteAllText(Percorso(nome), $"contenuto finto di {nome}");
        }

        private Task<EsitoCancellazioneRealtimeImc> Cancella(string? cartella = null) =>
            CancellazioneRealtimeImc.CancellaAsync(cartella ?? _cartella, _stato, _bus, tentativi: Tentativi, attesaInizialeMs: AttesaMs);

        private static EsitoFileCancellato EsitoDi(EsitoCancellazioneRealtimeImc esito, string nome) =>
            Assert.Single(esito.EsitiFile, f => f.Nome == nome).Esito;

        private string[] FileRimasti() => Directory.EnumerateFileSystemEntries(_cartella).Select(Path.GetFileName).Order(StringComparer.Ordinal).ToArray()!;

        [Fact]
        public async Task PdfERegistri_EliminatiTutti_AltriFileIntatti_TabulatoTolto()
        {
            Crea(Pdf, Registro, RegistroPrecedente, Testo, "REALTIME IMC AV Milano (1).pdf", "altro.txt", "REALTIME IMC AV Milano.pdf.bak");
            Directory.CreateDirectory(Percorso("ETR700 15"));

            var esito = await Cancella();

            Assert.True(esito.Riuscita);
            Assert.All(esito.EsitiFile, f => Assert.Equal(EsitoFileCancellato.Eliminato, f.Esito));
            Assert.Equal(CancellazioneRealtimeImc.NomiFile, esito.EsitiFile.Select(f => f.Nome));
            Assert.Equal(new[] { "ETR700 15", "REALTIME IMC AV Milano (1).pdf", "REALTIME IMC AV Milano.pdf.bak", "altro.txt" }, FileRimasti());

            Assert.True(esito.StatoAzzerato);
            Assert.Null(_stato.Ultimo);
            Assert.Single(_eventi);
            Assert.Equal("Realtime cancellato: PDF, registro delle letture, registro precedente e TXT eliminati.", esito.Messaggio);
        }

        [Fact]
        public async Task SoloPdfERegistro_AvvisoBreve()
        {
            Crea(Pdf, Registro);

            var esito = await Cancella();

            Assert.True(esito.Riuscita);
            Assert.Empty(FileRimasti());
            Assert.Equal(EsitoFileCancellato.Assente, EsitoDi(esito, RegistroPrecedente));
            Assert.Equal(EsitoFileCancellato.Assente, EsitoDi(esito, Testo));
            Assert.Equal("Realtime cancellato: PDF e registro delle letture eliminati.", esito.Messaggio);
        }

        [Fact]
        public async Task NomiConMaiuscoleDiverse_Riconosciuti()
        {
            Crea("realtime imc av milano.PDF", "REALTIME IMC AV MILANO - LETTURE.LOG", "Realtime Imc Av Milano.TXT");

            var esito = await Cancella();

            Assert.True(esito.Riuscita);
            Assert.Empty(FileRimasti());
            Assert.Equal(EsitoFileCancellato.Eliminato, EsitoDi(esito, Pdf));
            Assert.Equal(EsitoFileCancellato.Eliminato, EsitoDi(esito, Registro));
            Assert.Equal(EsitoFileCancellato.Eliminato, EsitoDi(esito, Testo));
            Assert.Null(_stato.Ultimo);
        }

        [Fact]
        public async Task FileGiaAssenti_NessunErrore_TabulatoToltoLoStesso()
        {
            var esito = await Cancella();

            Assert.True(esito.Riuscita);
            Assert.All(esito.EsitiFile, f => Assert.Equal(EsitoFileCancellato.Assente, f.Esito));
            Assert.True(esito.StatoAzzerato);
            Assert.Null(_stato.Ultimo);
            Assert.Single(_eventi);
            Assert.Equal("Realtime azzerato: in LOG & DUMP non c'erano file del Realtime da eliminare.", esito.Messaggio);
        }

        [Fact]
        public async Task CartellaCheNonEsiste_ComeFileAssenti()
        {
            var esito = await Cancella(Path.Combine(_radice.FullName, "non c'è", "LOG & DUMP"));

            Assert.True(esito.Riuscita);
            Assert.All(esito.EsitiFile, f => Assert.Equal(EsitoFileCancellato.Assente, f.Esito));
            Assert.Null(_stato.Ultimo);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        public async Task CartellaNonRisolta_NienteToccato_TabulatoResta(string? cartella)
        {
            Crea(Pdf);

            var esito = await CancellazioneRealtimeImc.CancellaAsync(cartella, _stato, _bus, tentativi: Tentativi, attesaInizialeMs: AttesaMs);

            Assert.False(esito.Riuscita);
            Assert.Equal("La cartella LOG & DUMP non è disponibile: nessun file è stato eliminato.", esito.Messaggio);
            Assert.Empty(esito.EsitiFile);
            Assert.Same(_tabulato, _stato.Ultimo);
            Assert.Empty(_eventi);
            Assert.True(File.Exists(Percorso(Pdf)));
        }

        [Fact]
        public async Task PdfApertoInEsclusiva_NienteEliminato_TabulatoResta()
        {
            Crea(Pdf, Registro, Testo);

            EsitoCancellazioneRealtimeImc esito;
            using (new FileStream(Percorso(Pdf), FileMode.Open, FileAccess.Read, FileShare.None))
                esito = await Cancella();

            Assert.False(esito.Riuscita);
            Assert.False(esito.StatoAzzerato);
            Assert.Equal(EsitoFileCancellato.Bloccato, Assert.Single(esito.EsitiFile).Esito);
            Assert.Equal(new[] { Registro, Pdf, Testo }, FileRimasti());
            Assert.Same(_tabulato, _stato.Ultimo);
            Assert.Empty(_eventi);
            Assert.Equal(
                "Non è stato possibile eliminare:\n" +
                "• REALTIME IMC AV Milano.pdf: è aperto in un altro programma (per esempio un visualizzatore PDF, o Outlook che lo sta salvando). Chiudilo e riprova.\n" +
                "\n" +
                "Nessun altro file è stato toccato e il tabulato resta in VERIFICHE finché il PDF è nella cartella.",
                esito.Messaggio);
        }

        [Fact]
        public async Task PdfApertoConCondivisioneDellaCancellazione_Eliminato()
        {
            // Come lo apre chi legge con la condivisione più ampia (il monitor stesso, molti visualizzatori).
            Crea(Pdf);

            EsitoCancellazioneRealtimeImc esito;
            using (new FileStream(Percorso(Pdf), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                esito = await Cancella();

            Assert.True(esito.Riuscita);
            Assert.Equal(EsitoFileCancellato.Eliminato, EsitoDi(esito, Pdf));
            Assert.Empty(FileRimasti());
        }

        [Fact]
        public async Task RegistroApertoInEsclusiva_PdfEliminato_TabulatoTolto_EsitoParziale()
        {
            Crea(Pdf, Registro, RegistroPrecedente);

            EsitoCancellazioneRealtimeImc esito;
            using (new FileStream(Percorso(Registro), FileMode.Open, FileAccess.Read, FileShare.None))
                esito = await Cancella();

            Assert.False(esito.Riuscita);
            Assert.Equal(EsitoFileCancellato.Eliminato, EsitoDi(esito, Pdf));
            Assert.Equal(EsitoFileCancellato.Bloccato, EsitoDi(esito, Registro));
            Assert.Equal(EsitoFileCancellato.Eliminato, EsitoDi(esito, RegistroPrecedente));
            Assert.Equal(EsitoFileCancellato.Assente, EsitoDi(esito, Testo));
            Assert.Equal(new[] { Registro }, FileRimasti());

            Assert.True(esito.StatoAzzerato);
            Assert.Null(_stato.Ultimo);
            Assert.Single(_eventi);
            Assert.Equal(
                "Non è stato possibile eliminare:\n" +
                "• REALTIME IMC AV Milano - letture.log: è aperto in un altro programma (per esempio un visualizzatore PDF, o Outlook che lo sta salvando). Chiudilo e riprova.\n" +
                "\n" +
                "Eliminati: REALTIME IMC AV Milano.pdf, REALTIME IMC AV Milano - letture.old.log.\n" +
                "Il tabulato è stato comunque tolto da VERIFICHE, perché il PDF non c'è più.",
                esito.Messaggio);
        }

        [Fact]
        public async Task BloccoRilasciatoDuranteLeRiprove_Eliminato()
        {
            Crea(Pdf);
            var blocco = new FileStream(Percorso(Pdf), FileMode.Open, FileAccess.Read, FileShare.None);
            _ = Task.Delay(100).ContinueWith(_ => blocco.Dispose(), TaskScheduler.Default);

            // Attese di 50, 100, 200, 400 ms: ben oltre il rilascio.
            var esito = await CancellazioneRealtimeImc.CancellaAsync(_cartella, _stato, _bus, tentativi: 5, attesaInizialeMs: 50);

            Assert.True(esito.Riuscita);
            Assert.Equal(EsitoFileCancellato.Eliminato, EsitoDi(esito, Pdf));
            Assert.Empty(FileRimasti());
        }

        [Fact]
        public async Task PdfInSolaLettura_Eliminato()
        {
            Crea(Pdf);
            File.SetAttributes(Percorso(Pdf), FileAttributes.ReadOnly);

            var esito = await Cancella();

            Assert.True(esito.Riuscita);
            Assert.Empty(FileRimasti());
        }

        [Fact]
        public async Task DimenticaImpronte_ChiamatoSoloSeIlTabulatoVieneTolto()
        {
            int chiamate = 0;
            Crea(Pdf);

            using (new FileStream(Percorso(Pdf), FileMode.Open, FileAccess.Read, FileShare.None))
                await CancellazioneRealtimeImc.CancellaAsync(_cartella, _stato, _bus, () => chiamate++, Tentativi, AttesaMs);
            Assert.Equal(0, chiamate);

            await CancellazioneRealtimeImc.CancellaAsync(_cartella, _stato, _bus, () => chiamate++, Tentativi, AttesaMs);
            Assert.Equal(1, chiamate);
        }
    }
}
