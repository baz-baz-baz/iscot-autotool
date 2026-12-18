using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using PersonalAutomationTool.Core;
using PersonalAutomationTool.Core.Cantieri;
using PersonalAutomationTool.Core.Eventi;
using Xunit;

namespace PersonalAutomationTool.Tests.Main
{
    /// <summary>
    /// La scelta del cantiere sotto il nome dell'applicazione (DESIGN_CANTIERI.md §7.5): un cambio riuscito aggiorna la
    /// cornice e viene ricordato; un cambio rifiutato riporta la ComboBox al cantiere attivo e ne spiega il motivo; durante
    /// un cambio la ComboBox è disattivata. Gestore vero, servizi finti, nessun file fuori da una cartella temporanea.
    /// </summary>
    [Collection("CrashReporterLog")]
    public sealed class SelettoreCantiereTests : IDisposable
    {
        private static readonly TimeSpan AttesaMassima = TimeSpan.FromSeconds(10);

        private readonly string _cartella = Path.Combine(Path.GetTempPath(), $"PatTests_selettore_{Guid.NewGuid():N}");
        private readonly string _logErrori = Path.Combine(Path.GetTempPath(), $"PatTests_selettore_{Guid.NewGuid():N}.log");
        private readonly EventBus _bus = new(azione => azione());
        private readonly List<string> _avvisi = [];

        public SelettoreCantiereTests()
        {
            CrashReporter.PercorsoLogSostitutivo = _logErrori;
        }

        public void Dispose()
        {
            CrashReporter.PercorsoLogSostitutivo = null;
            try { if (Directory.Exists(_cartella)) Directory.Delete(_cartella, true); } catch (IOException) { }
            try { File.Delete(_logErrori); } catch (IOException) { }
        }

        private string FilePreferenze => Path.Combine(_cartella, AppPrefsStore.NomeFile);

        private CantiereManager CreaGestore(Func<ContestoCantiere, IReadOnlyList<IServizioCantiere>>? servizi = null) =>
            new(new AppPrefsStore(FilePreferenze), _bus, definizione =>
                new ContestoCantiere(definizione, new PercorsiCantiere(_cartella, definizione.Id), _bus, servizi ?? (_ => [])));

        private SelettoreCantiere CreaSelettore(CantiereManager? gestore) => new(gestore, _bus, messaggio =>
        {
            lock (_avvisi) _avvisi.Add(messaggio);
        });

        [Fact]
        public async Task SenzaGestore_MilanoENonSiCambia()
        {
            using var selettore = CreaSelettore(null);

            Assert.True(selettore.EMilano);
            Assert.False(selettore.Abilitato);
            Assert.Equal("IMC AV Milano · Tecnico SSB", selettore.Sottotitolo);
            Assert.Equal("Personal Automation Tool — IMC AV Milano", selettore.TitoloFinestra);
            Assert.Equal([CatalogoCantieri.Milano, CatalogoCantieri.Fiorenza], selettore.Cantieri);

            Assert.False(await selettore.CambiaAsync(SiteId.Fiorenza));
            Assert.Same(CatalogoCantieri.Milano, selettore.Selezionato);
            Assert.Empty(_avvisi);
        }

        [Fact]
        public async Task CambioRiuscito_CorniceAggiornataESceltaRicordata()
        {
            using var selettore = CreaSelettore(CreaGestore());
            var notificate = new List<string?>();
            int cambi = 0;
            selettore.PropertyChanged += (_, e) => notificate.Add(e.PropertyName);
            selettore.AttivoCambiato += (_, _) => cambi++;

            Assert.True(await selettore.CambiaAsync(SiteId.Fiorenza));

            Assert.True(selettore.EFiorenza);
            Assert.False(selettore.EMilano);
            Assert.Equal("IMC Fiorenza · Tecnico SSB", selettore.Sottotitolo);
            Assert.Equal("Personal Automation Tool — IMC Fiorenza", selettore.TitoloFinestra);
            Assert.Same(CatalogoCantieri.Fiorenza, selettore.Selezionato);
            Assert.True(selettore.Abilitato);
            Assert.Equal(1, cambi);
            Assert.Contains(nameof(SelettoreCantiere.Sottotitolo), notificate);
            Assert.Contains(nameof(SelettoreCantiere.TitoloFinestra), notificate);
            Assert.Contains(nameof(SelettoreCantiere.EFiorenza), notificate);
            Assert.Empty(_avvisi);

            // Un avvio successivo riapre Fiorenza.
            Assert.Equal(SiteId.Fiorenza, new AppPrefsStore(FilePreferenze).LeggiCantiereAttivo().Id);
        }

        /// <summary>§7.5, passo 1: con un'operazione di Milano in corso la ComboBox torna su Milano, e l'utente legge perché.</summary>
        [Fact]
        public async Task SceltaDallaComboBox_OperazioneInCorso_TornaAlCantiereAttivoESpiegaPerche()
        {
            var gestore = CreaGestore();
            using var operazione = gestore.Contesto(SiteId.Milano).IniziaOperazione("archiviazione in ZIP");
            var messaggio = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var selettore = new SelettoreCantiere(gestore, _bus, m => messaggio.TrySetResult(m));

            selettore.Selezionato = CatalogoCantieri.Fiorenza;

            Assert.Equal("In IMC AV Milano è in corso: archiviazione in ZIP. Attendi che finisca, poi passa a IMC Fiorenza.",
                await messaggio.Task.WaitAsync(AttesaMassima));
            Assert.Same(CatalogoCantieri.Milano, selettore.Selezionato);
            Assert.True(selettore.EMilano);
            Assert.False(selettore.CambioInCorso);
            Assert.False(File.Exists(FilePreferenze));
        }

        /// <summary>Chi cambia cantiere senza passare dalla ComboBox (es. un altro punto del programma): la cornice segue lo stesso.</summary>
        [Fact]
        public async Task CambioDaAltrove_LaCorniceSegue()
        {
            var gestore = CreaGestore();
            using var selettore = CreaSelettore(gestore);
            int cambi = 0;
            selettore.AttivoCambiato += (_, _) => cambi++;

            Assert.Equal(EsitoCambioCantiere.Cambiato, (await gestore.CambiaAsync(SiteId.Fiorenza)).Esito);

            Assert.True(selettore.EFiorenza);
            Assert.Same(CatalogoCantieri.Fiorenza, selettore.Selezionato);
            Assert.Equal(1, cambi);
        }

        /// <summary>§7.5, passo 0: mentre i servizi del cantiere lasciato si fermano, la ComboBox è disattivata e un secondo cambio è rifiutato.</summary>
        [Fact]
        public async Task DuranteIlCambio_ComboBoxDisattivataESecondoCambioRifiutato()
        {
            var arrestoBloccato = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var gestore = CreaGestore(contesto => contesto.Id == SiteId.Milano
                ? [new ServizioCantiere("servizio lento", (_, _) => Task.CompletedTask, () => arrestoBloccato.Task)]
                : []);
            await gestore.AvviaAsync();
            using var selettore = CreaSelettore(gestore);

            Task<bool> cambio = selettore.CambiaAsync(SiteId.Fiorenza);
            try
            {
                Assert.True(selettore.CambioInCorso);
                Assert.False(selettore.Abilitato);

                Assert.False(await selettore.CambiaAsync(SiteId.Fiorenza));
                lock (_avvisi) Assert.Equal(["È già in corso un cambio di cantiere."], _avvisi);
            }
            finally
            {
                arrestoBloccato.SetResult();
            }

            Assert.True(await cambio.WaitAsync(AttesaMassima));
            Assert.True(selettore.EFiorenza);
            Assert.True(selettore.Abilitato);
        }
    }
}
