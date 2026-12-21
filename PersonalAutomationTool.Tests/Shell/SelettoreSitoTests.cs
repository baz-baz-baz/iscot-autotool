using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using PersonalAutomationTool.Shell.Finestra;
using PersonalAutomationTool.Shell.Preferenze;
using PersonalAutomationTool.Shell.Siti;
using Xunit;

namespace PersonalAutomationTool.Tests.Shell
{
    /// <summary>
    /// La scelta del sito sotto il nome dell'applicazione (AUDIT_SITI.md §7.5): un cambio riuscito aggiorna la cornice e
    /// viene ricordato; un cambio rifiutato riporta la ComboBox al sito attivo e ne spiega il motivo; durante un cambio la
    /// ComboBox è disattivata. Gestore vero, siti di prova, nessun file fuori da una cartella temporanea.
    /// </summary>
    public sealed class SelettoreSitoTests : IDisposable
    {
        private static readonly TimeSpan AttesaMassima = TimeSpan.FromSeconds(10);

        private readonly DirectoryInfo _cartella = Directory.CreateTempSubdirectory("PatTests_selettoreSito_");
        private readonly Diario _diario = new();
        private readonly List<string> _avvisi = [];

        private string FilePreferenze => Path.Combine(_cartella.FullName, GlobalPrefsStore.NomeFile);

        public void Dispose()
        {
            try { _cartella.Delete(recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        private GestoreSiti CreaGestore(params SiteDescriptor[] siti)
        {
            var registrazioni = new List<RegistrazioneSito>();
            foreach (var sito in siti.Length > 0 ? siti : [SitiDiProva.Alfa, SitiDiProva.Beta])
                registrazioni.Add(new RegistrazioneSito(sito, () => new ModuloDiProva(sito, _diario)));
            return new GestoreSiti(registrazioni, new GlobalPrefsStore(() => FilePreferenze), SitiDiProva.Host);
        }

        private SelettoreSito CreaSelettore(GestoreSiti gestore, Func<string, bool>? conferma = null) => new(gestore, messaggio =>
        {
            lock (_avvisi) _avvisi.Add(messaggio);
        }, conferma ?? (_ => false));

        [Fact]
        public async Task UnSoloSito_ComboBoxDisattivata()
        {
            await using var gestore = CreaGestore(SitiDiProva.Alfa);
            using var selettore = CreaSelettore(gestore);

            Assert.False(selettore.Abilitato);
            Assert.Equal("Sito Alfa · Ruolo Alfa", selettore.Sottotitolo);
            Assert.Equal("Personal Automation Tool — Sito Alfa", selettore.TitoloFinestra);
            Assert.Equal([SitiDiProva.Alfa], selettore.Siti);
        }

        [Fact]
        public async Task CambioRiuscito_CorniceAggiornataESceltaRicordata()
        {
            await using var gestore = CreaGestore();
            await gestore.AvviaAsync();
            using var selettore = CreaSelettore(gestore);
            var notificate = new List<string?>();
            int cambi = 0;
            selettore.PropertyChanged += (_, e) => notificate.Add(e.PropertyName);
            selettore.AttivoCambiato += (_, _) => cambi++;

            Assert.True(selettore.Abilitato);
            Assert.True(await selettore.CambiaAsync(SitiDiProva.Beta.Id));

            Assert.Same(SitiDiProva.Beta, selettore.Attivo);
            Assert.Equal(SitiDiProva.Beta.Id, selettore.Id);
            Assert.Equal("Sito Beta · Ruolo Beta", selettore.Sottotitolo);
            Assert.Equal("Personal Automation Tool — Sito Beta", selettore.TitoloFinestra);
            Assert.Same(SitiDiProva.Beta, selettore.Selezionato);
            Assert.True(selettore.Abilitato);
            Assert.False(selettore.CambioInCorso);
            Assert.True(cambi >= 1);
            Assert.Contains(nameof(SelettoreSito.Sottotitolo), notificate);
            Assert.Contains(nameof(SelettoreSito.TitoloFinestra), notificate);
            Assert.Empty(_avvisi);

            // Un avvio successivo riapre il sito scelto.
            Assert.Equal(SitiDiProva.Beta.Id, new GlobalPrefsStore(() => FilePreferenze).LeggiSitoAttivo());
        }

        [Fact]
        public async Task SceltaDallaComboBox_OperazioneInCorso_TornaAlSitoAttivoESpiegaPerche()
        {
            await using var gestore = CreaGestore();
            await gestore.AvviaAsync();
            ((ModuloDiProva)gestore.Modulo!).Operazione = "archiviazione in ZIP";
            var messaggio = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var selettore = new SelettoreSito(gestore, m => messaggio.TrySetResult(m), _ => false);

            selettore.Selezionato = SitiDiProva.Beta;

            Assert.Equal("In Sito Alfa è in corso: archiviazione in ZIP. Attendi che finisca, poi passa a Sito Beta.",
                await messaggio.Task.WaitAsync(AttesaMassima));
            Assert.Same(SitiDiProva.Alfa, selettore.Selezionato);
            Assert.Same(SitiDiProva.Alfa, selettore.Attivo);
            Assert.False(selettore.CambioInCorso);
            Assert.False(File.Exists(FilePreferenze));
        }

        [Fact]
        public async Task ModificheNonSalvate_LaDomandaArrivaDalSelettore()
        {
            await using var gestore = CreaGestore();
            await gestore.AvviaAsync();
            ((ModuloDiProva)gestore.Modulo!).Modifiche = "modifiche non salvate in Sviluppo › Database";
            var domande = new List<string>();
            using var selettore = CreaSelettore(gestore, domanda => { domande.Add(domanda); return false; });

            Assert.False(await selettore.CambiaAsync(SitiDiProva.Beta.Id));

            Assert.Single(domande);
            Assert.Same(SitiDiProva.Alfa, selettore.Attivo);
            Assert.Empty(_avvisi);
        }

        /// <summary>Chi cambia sito senza passare dalla ComboBox (es. il clic su una notifica): la cornice segue lo stesso.</summary>
        [Fact]
        public async Task CambioDaAltrove_LaCorniceSegue()
        {
            await using var gestore = CreaGestore();
            await gestore.AvviaAsync();
            using var selettore = CreaSelettore(gestore);
            int cambi = 0;
            selettore.AttivoCambiato += (_, _) => cambi++;

            Assert.Equal(EsitoCambioSito.Cambiato, (await gestore.CambiaAsync(SitiDiProva.Beta.Id, _ => true)).Esito);

            Assert.Same(SitiDiProva.Beta, selettore.Attivo);
            Assert.Same(SitiDiProva.Beta, selettore.Selezionato);
            Assert.Equal(1, cambi);
        }

        [Fact]
        public async Task DuranteIlCambio_ComboBoxDisattivataESecondoCambioRifiutato()
        {
            await using var gestore = CreaGestore();
            await gestore.AvviaAsync();
            var lento = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            ((ModuloDiProva)gestore.Modulo!).AttesaDisattivazione = lento.Task;
            using var selettore = CreaSelettore(gestore);

            Task<bool> cambio = selettore.CambiaAsync(SitiDiProva.Beta.Id);
            try
            {
                Assert.True(selettore.CambioInCorso);
                Assert.False(selettore.Abilitato);

                Assert.False(await selettore.CambiaAsync(SitiDiProva.Beta.Id));
                lock (_avvisi) Assert.Equal(["È già in corso un cambio di cantiere."], _avvisi);
            }
            finally
            {
                lento.SetResult();
            }

            Assert.True(await cambio.WaitAsync(AttesaMassima));
            Assert.Same(SitiDiProva.Beta, selettore.Attivo);
            Assert.True(selettore.Abilitato);
        }

        [Fact]
        public async Task SceltaNonRicordata_LoDiceMaIlCambioResta()
        {
            Directory.CreateDirectory(FilePreferenze);
            await using var gestore = CreaGestore();
            await gestore.AvviaAsync();
            using var selettore = CreaSelettore(gestore);

            Assert.True(await selettore.CambiaAsync(SitiDiProva.Beta.Id));

            Assert.Same(SitiDiProva.Beta, selettore.Attivo);
            lock (_avvisi)
            {
                Assert.Single(_avvisi);
                Assert.StartsWith("Ora sei su Sito Beta, ma la scelta non si è potuta ricordare", _avvisi[0]);
            }
        }
    }
}
