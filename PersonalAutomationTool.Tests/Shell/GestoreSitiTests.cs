using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using PersonalAutomationTool.Shell.Infrastruttura;
using PersonalAutomationTool.Shell.Preferenze;
using PersonalAutomationTool.Shell.Siti;
using Xunit;

namespace PersonalAutomationTool.Tests.Shell
{
    /// <summary>
    /// Il cambio di sito a caldo (AUDIT_SITI.md §7.5): un modulo nuovo a ogni attivazione, e lo smontaggio nell'ordine
    /// fissato — modifiche non salvate, disattivazione e smaltimento del vecchio, preferenza, attivazione del nuovo,
    /// cornice. Siti di prova, preferenze in una cartella temporanea, cartelle dei siti sotto la radice di prova.
    /// </summary>
    public sealed class GestoreSitiTests : IDisposable
    {
        private static readonly TimeSpan AttesaMassima = TimeSpan.FromSeconds(10);

        private readonly DirectoryInfo _cartella = Directory.CreateTempSubdirectory("PatTests_gestoreSiti_");
        private readonly Diario _diario = new();
        private readonly List<ModuloDiProva> _moduli = [];

        private string FilePreferenze => Path.Combine(_cartella.FullName, GlobalPrefsStore.NomeFile);

        private GlobalPrefsStore Preferenze() => new(() => FilePreferenze);

        public void Dispose()
        {
            try { _cartella.Delete(recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        private RegistrazioneSito Registra(SiteDescriptor sito, Action<ModuloDiProva>? prepara = null) => new(sito, () =>
        {
            var modulo = new ModuloDiProva(sito, _diario);
            prepara?.Invoke(modulo);
            lock (_moduli) _moduli.Add(modulo);
            return modulo;
        });

        private GestoreSiti CreaGestore(Action<ModuloDiProva>? preparaBeta = null) =>
            new([Registra(SitiDiProva.Alfa), Registra(SitiDiProva.Beta, preparaBeta)], Preferenze(), SitiDiProva.Host);

        private static ModuloDiProva Modulo(GestoreSiti gestore) => Assert.IsType<ModuloDiProva>(gestore.Modulo);

        private static bool NonConfermare(string _) => throw new InvalidOperationException("Conferma non attesa.");

        [Fact]
        public async Task PrimoAvvio_IlPrimoSitoRegistrato_ConLaSuaCartella()
        {
            await using var gestore = CreaGestore();
            int cambi = 0;
            gestore.SitoCambiato += (_, _) => cambi++;

            Assert.Same(SitiDiProva.Alfa, gestore.Attivo);
            Assert.Same(SitiDiProva.Alfa, gestore.Predefinito);
            Assert.Null(gestore.Modulo);

            await gestore.AvviaAsync();
            await gestore.AvviaAsync();

            var modulo = Modulo(gestore);
            Assert.True(modulo.Attivo);
            Assert.Equal(CartellaDati.CartellaSito(SitiDiProva.Alfa.Id), modulo.Host!.CartellaSito);
            Assert.True(Directory.Exists(modulo.Host.CartellaSito));
            Assert.Equal(["sito_alfa:attiva"], _diario.Righe);
            Assert.Equal(1, cambi);
            Assert.False(File.Exists(FilePreferenze));
        }

        [Fact]
        public async Task Avvio_RiapreLUltimoSitoScelto()
        {
            Preferenze().SalvaSitoAttivo(SitiDiProva.Beta.Id);
            await using var gestore = CreaGestore();

            await gestore.AvviaAsync();

            Assert.Same(SitiDiProva.Beta, gestore.Attivo);
            Assert.Same(SitiDiProva.Beta, Modulo(gestore).Descrittore);
            Assert.Equal(["sito_beta:attiva"], _diario.Righe);
        }

        [Fact]
        public void Avvio_SitoRicordatoNonPiuRegistrato_IlPrimo()
        {
            Preferenze().SalvaSitoAttivo(SiteId.Da("sito_dismesso"));

            var gestore = CreaGestore();

            Assert.Same(SitiDiProva.Alfa, gestore.Attivo);
        }

        /// <summary>
        /// L'ordine del cambio: il vecchio sito dice se ha modifiche, si disattiva e si smaltisce del tutto; poi la scelta
        /// si ricorda, poi parte un modulo nuovo del sito scelto, e solo alla fine la cornice si ridisegna.
        /// </summary>
        [Fact]
        public async Task Cambio_OrdineDelloSmontaggio()
        {
            await using var gestore = CreaGestore(beta => beta.AllAttivazione = _ =>
                _diario.Scrivi($"preferenza:{Preferenze().LeggiSitoAttivo()}"));
            await gestore.AvviaAsync();
            var alfa = Modulo(gestore);
            gestore.SitoCambiato += (_, _) => _diario.Scrivi($"cornice:{gestore.Attivo.Id}");
            _diario.Svuota();

            var risultato = await gestore.CambiaAsync(SitiDiProva.Beta.Id, NonConfermare);

            Assert.Equal(EsitoCambioSito.Cambiato, risultato.Esito);
            Assert.True(risultato.PreferenzaSalvata);
            Assert.Equal(
                [
                    "sito_alfa:operazione",
                    "sito_alfa:modifiche",
                    "sito_alfa:disattiva",
                    "sito_alfa:dispose",
                    "sito_beta:attiva",
                    "preferenza:sito_beta",
                    "cornice:sito_beta",
                ],
                _diario.Righe);
            Assert.True(alfa.Smaltito);
            Assert.False(alfa.Attivo);
            Assert.Same(SitiDiProva.Beta, gestore.Attivo);
            Assert.Equal(SitiDiProva.Beta.Id, Preferenze().LeggiSitoAttivo());
        }

        /// <summary>Andata e ritorno: al rientro un modulo nuovo, nulla di quello vecchio (Z9).</summary>
        [Fact]
        public async Task AndataERitorno_UnModuloNuovoAOgniAttivazione()
        {
            await using var gestore = CreaGestore();
            await gestore.AvviaAsync();
            var primo = Modulo(gestore);

            await gestore.CambiaAsync(SitiDiProva.Beta.Id, NonConfermare);
            await gestore.CambiaAsync(SitiDiProva.Alfa.Id, NonConfermare);

            var secondo = Modulo(gestore);
            Assert.NotSame(primo, secondo);
            Assert.True(primo.Smaltito);
            Assert.True(secondo.Attivo);
            Assert.Equal(3, _moduli.Count);
            Assert.Single(_moduli, m => !m.Smaltito);
        }

        [Fact]
        public async Task Cambio_ModificheNonSalvate_LUtenteRinuncia_RestaTuttoComEra()
        {
            await using var gestore = CreaGestore();
            await gestore.AvviaAsync();
            var alfa = Modulo(gestore);
            alfa.Modifiche = "modifiche non salvate in Sviluppo › Database";
            string? domanda = null;

            var risultato = await gestore.CambiaAsync(SitiDiProva.Beta.Id, testo => { domanda = testo; return false; });

            Assert.Equal(EsitoCambioSito.Annullato, risultato.Esito);
            Assert.Equal("In Sito Alfa ci sono modifiche non salvate in Sviluppo › Database.\n\nPassando a Sito Beta andranno perse. Continuare?",
                domanda);
            Assert.True(alfa.Attivo);
            Assert.False(alfa.Smaltito);
            Assert.Same(alfa, gestore.Modulo);
            Assert.False(File.Exists(FilePreferenze));
        }

        [Fact]
        public async Task Cambio_ModificheNonSalvate_LUtenteConferma_SiCambia()
        {
            await using var gestore = CreaGestore();
            await gestore.AvviaAsync();
            Modulo(gestore).Modifiche = "modifiche non salvate in Sviluppo › Database";

            var risultato = await gestore.CambiaAsync(SitiDiProva.Beta.Id, _ => true);

            Assert.Equal(EsitoCambioSito.Cambiato, risultato.Esito);
            Assert.Same(SitiDiProva.Beta, gestore.Attivo);
        }

        [Fact]
        public async Task Cambio_OperazioneInCorso_RifiutatoSenzaChiedereNulla()
        {
            await using var gestore = CreaGestore();
            await gestore.AvviaAsync();
            var alfa = Modulo(gestore);
            alfa.Operazione = "archiviazione in ZIP";
            alfa.Modifiche = "modifiche non salvate";

            var risultato = await gestore.CambiaAsync(SitiDiProva.Beta.Id, NonConfermare);

            Assert.Equal(EsitoCambioSito.OperazioneInCorso, risultato.Esito);
            Assert.Equal("In Sito Alfa è in corso: archiviazione in ZIP. Attendi che finisca, poi passa a Sito Beta.", risultato.Messaggio);
            Assert.True(alfa.Attivo);
            Assert.DoesNotContain("sito_alfa:disattiva", _diario.Righe);
        }

        [Fact]
        public async Task Cambio_SitoSconosciutoOGiaAttivo()
        {
            await using var gestore = CreaGestore();
            await gestore.AvviaAsync();

            var sconosciuto = await gestore.CambiaAsync(SiteId.Da("sito_gamma"), NonConfermare);
            var giaAttivo = await gestore.CambiaAsync(SitiDiProva.Alfa.Id, NonConfermare);

            Assert.Equal(EsitoCambioSito.Sconosciuto, sconosciuto.Esito);
            Assert.Equal("Il cantiere 'sito_gamma' non esiste.", sconosciuto.Messaggio);
            Assert.Equal(EsitoCambioSito.GiaAttivo, giaAttivo.Esito);
            Assert.Equal(["sito_alfa:attiva"], _diario.Righe);
        }

        [Fact]
        public async Task Cambio_DuranteUnAltroCambio_Rifiutato()
        {
            await using var gestore = CreaGestore();
            await gestore.AvviaAsync();
            var lento = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Modulo(gestore).AttesaDisattivazione = lento.Task;

            Task<RisultatoCambioSito> primo = gestore.CambiaAsync(SitiDiProva.Beta.Id, NonConfermare);
            try
            {
                Assert.True(gestore.CambioInCorso);
                Assert.Null(gestore.Modulo);

                var secondo = await gestore.CambiaAsync(SitiDiProva.Beta.Id, NonConfermare);
                Assert.Equal(EsitoCambioSito.CambioGiaInCorso, secondo.Esito);
                Assert.Equal("È già in corso un cambio di cantiere.", secondo.Messaggio);
            }
            finally
            {
                lento.SetResult();
            }

            Assert.Equal(EsitoCambioSito.Cambiato, (await primo.WaitAsync(AttesaMassima)).Esito);
            Assert.False(gestore.CambioInCorso);
        }

        /// <summary>Un sito che non riesce ad attivarsi resta quello scelto: la cornice mostra ciò che può, e da lì si riparte.</summary>
        [Fact]
        public async Task AttivazioneCheFallisce_IlSitoRestaScelto_ESiPuoTornareIndietro()
        {
            await using var gestore = CreaGestore(beta => beta.ErroreAttivazione = new IOException("cartella non raggiungibile"));
            await gestore.AvviaAsync();

            var risultato = await gestore.CambiaAsync(SitiDiProva.Beta.Id, NonConfermare);

            Assert.Equal(EsitoCambioSito.Cambiato, risultato.Esito);
            Assert.Same(SitiDiProva.Beta, gestore.Attivo);
            var beta = Modulo(gestore);
            Assert.False(beta.Attivo);

            Assert.Equal(EsitoCambioSito.Cambiato, (await gestore.CambiaAsync(SitiDiProva.Alfa.Id, NonConfermare)).Esito);
            Assert.True(beta.Smaltito);
            Assert.True(Modulo(gestore).Attivo);
        }

        [Fact]
        public async Task CreazioneDelModuloCheFallisce_SitoSenzaModulo()
        {
            var registrazioni = new[]
            {
                Registra(SitiDiProva.Alfa),
                new RegistrazioneSito(SitiDiProva.Beta, () => throw new InvalidOperationException("modulo non creato")),
            };
            await using var gestore = new GestoreSiti(registrazioni, Preferenze(), SitiDiProva.Host);
            await gestore.AvviaAsync();

            Assert.Equal(EsitoCambioSito.Cambiato, (await gestore.CambiaAsync(SitiDiProva.Beta.Id, NonConfermare)).Esito);

            Assert.Same(SitiDiProva.Beta, gestore.Attivo);
            Assert.Null(gestore.Modulo);
            Assert.Equal(EsitoCambioSito.Cambiato, (await gestore.CambiaAsync(SitiDiProva.Alfa.Id, NonConfermare)).Esito);
        }

        /// <summary>Un modulo che dichiara un altro sito non parte e viene smaltito subito: nessun sito gira sotto il nome di un altro.</summary>
        [Fact]
        public async Task ModuloDiUnAltroSito_NonParte_ESiSmaltisce()
        {
            ModuloDiProva? impostore = null;
            var registrazioni = new[]
            {
                Registra(SitiDiProva.Alfa),
                new RegistrazioneSito(SitiDiProva.Beta, () => impostore = new ModuloDiProva(SitiDiProva.Alfa, _diario)),
            };
            await using var gestore = new GestoreSiti(registrazioni, Preferenze(), SitiDiProva.Host);
            await gestore.AvviaAsync();

            await gestore.CambiaAsync(SitiDiProva.Beta.Id, NonConfermare);

            Assert.Null(gestore.Modulo);
            Assert.NotNull(impostore);
            Assert.False(impostore!.Attivo);
            Assert.True(impostore.Smaltito);
        }

        [Fact]
        public async Task PreferenzaNonSalvabile_IlCambioRiesceELoDice()
        {
            Directory.CreateDirectory(FilePreferenze); // al posto del file, una cartella: la scrittura fallisce
            await using var gestore = CreaGestore();
            await gestore.AvviaAsync();

            var risultato = await gestore.CambiaAsync(SitiDiProva.Beta.Id, NonConfermare);

            Assert.Equal(EsitoCambioSito.Cambiato, risultato.Esito);
            Assert.False(risultato.PreferenzaSalvata);
            Assert.Same(SitiDiProva.Beta, gestore.Attivo);
        }

        [Fact]
        public async Task Ferma_SmontaIlSito_EDopoNessunCambio()
        {
            var gestore = CreaGestore();
            await gestore.AvviaAsync();
            var alfa = Modulo(gestore);

            await gestore.FermaAsync();
            await gestore.FermaAsync();

            Assert.True(alfa.Smaltito);
            Assert.Null(gestore.Modulo);
            Assert.Equal(["sito_alfa:attiva", "sito_alfa:disattiva", "sito_alfa:dispose"], _diario.Righe);

            await gestore.CambiaAsync(SitiDiProva.Beta.Id, NonConfermare);
            await gestore.AvviaAsync();
            Assert.Single(_moduli);
            Assert.Null(gestore.Modulo);
            await gestore.DisposeAsync();
        }

        [Fact]
        public void Registrazioni_VuoteODoppie_Rifiutate()
        {
            Assert.Throws<ArgumentException>(() => new GestoreSiti([], Preferenze(), SitiDiProva.Host));
            Assert.Throws<ArgumentException>(() =>
                new GestoreSiti([Registra(SitiDiProva.Alfa), Registra(SitiDiProva.Alfa)], Preferenze(), SitiDiProva.Host));
        }

        [Fact]
        public void Siti_NellOrdineDellaComboBox_ETrova()
        {
            var gestore = CreaGestore();

            Assert.Equal([SitiDiProva.Alfa, SitiDiProva.Beta], gestore.Siti);
            Assert.Same(SitiDiProva.Beta, gestore.Trova(SitiDiProva.Beta.Id));
            Assert.Null(gestore.Trova(SiteId.Da("sito_gamma")));
        }
    }
}
