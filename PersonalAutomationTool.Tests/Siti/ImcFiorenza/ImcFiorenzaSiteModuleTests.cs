using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using PersonalAutomationTool.Shell.Infrastruttura;
using PersonalAutomationTool.Shell.Siti;
using PersonalAutomationTool.Sites.ImcFiorenza;
using PersonalAutomationTool.Sites.ImcFiorenza.Dati;
using PersonalAutomationTool.Sites.ImcFiorenza.Pagine;
using Xunit;

namespace PersonalAutomationTool.Tests.Siti.ImcFiorenza
{
    /// <summary>
    /// Il modulo di IMC Fiorenza (AUDIT_SITI.md §7.6): nessun servizio in background, il profilo e il database nella sua
    /// cartella, la sua sezione nelle Impostazioni, la sua pagina Sviluppo con la sua password, e nulla che sopravviva alla
    /// disattivazione. Host senza finestra, cartella temporanea, sul thread WPF. Nella collezione del log degli errori
    /// perché un database non disponibile si registra lì (su un file temporaneo).
    /// </summary>
    [Collection("CrashReporterLog")]
    public sealed class ImcFiorenzaSiteModuleTests : IDisposable
    {
        private readonly DirectoryInfo _cartellaSito = Directory.CreateTempSubdirectory("PatTests_fiorenza_");
        private readonly string _logErrori = Path.Combine(Path.GetTempPath(), $"PatTests_fiorenza_{Guid.NewGuid():N}.log");

        /// <summary>Il log delle anomalie di Fiorenza, nella cartella del sito (AUDIT_SITI.md §8, Z4).</summary>
        private string LogDelSito => Path.Combine(_cartellaSito.FullName, RegistroAnomalie.NomeCartella, RegistroAnomalie.NomeFile);

        public ImcFiorenzaSiteModuleTests()
        {
            CrashReporter.PercorsoLogSostitutivo = _logErrori;
        }

        public void Dispose()
        {
            CrashReporter.PercorsoLogSostitutivo = null;
            try { _cartellaSito.Delete(recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            try { File.Delete(_logErrori); } catch (IOException) { }
        }

        private ImcFiorenzaSiteModule Attiva(Func<string?>? scegliReport = null)
        {
            var modulo = scegliReport is null ? new ImcFiorenzaSiteModule() : new ImcFiorenzaSiteModule(scegliReport);
            var attivazione = modulo.AttivaAsync(new HostSpento(_cartellaSito.FullName, Dispatcher.CurrentDispatcher), CancellationToken.None);
            Assert.True(attivazione.IsCompletedSuccessfully);
            return modulo;
        }

        private static void Disattiva(ISiteModule modulo)
        {
            Assert.True(modulo.DisattivaAsync().IsCompletedSuccessfully);
            Assert.True(modulo.DisposeAsync().IsCompletedSuccessfully);
        }

        /// <summary>Un sito non ancora configurato: niente che lavori in background, nessun motivo per trattenere un cambio.</summary>
        [Fact]
        public void Attivo_NessunServizioNessunaOperazione()
        {
            AmbienteWpfTest.Esegui(() =>
            {
                var modulo = Attiva();
                try
                {
                    Assert.Same(SitoImcFiorenza.Descrittore, modulo.Descrittore);
                    Assert.Null(modulo.LavoroInBackground);
                    Assert.Null(modulo.AvvisoUscita);
                    Assert.Null(modulo.OperazioneInCorso);
                    Assert.Null(modulo.ModificheNonSalvate());
                    Assert.Equal(0, modulo.ContatoreBadge);
                    Assert.False(Assert.Single(modulo.AvvisiImpostazioni).Visibile);
                    Assert.Equal(LivelloStato.Spento, Assert.Single(modulo.VociBarraStato).Livello);
                    Assert.Equal("Cerca una pagina…", modulo.SegnapostoRicerca);
                }
                finally
                {
                    Disattiva(modulo);
                }
            });
        }

        [Fact]
        public void Pagine_SoloLaPanoramica()
        {
            AmbienteWpfTest.Esegui(() =>
            {
                var modulo = Attiva();
                try
                {
                    Assert.Equal(ImcFiorenzaSiteModule.ChiavePanoramica, modulo.VoceIniziale);
                    Assert.Equal(ImcFiorenzaSiteModule.ChiavePanoramica, modulo.VociNavigazione[0].Chiave);

                    var pagina = modulo.ApriPagina(ImcFiorenzaSiteModule.ChiavePanoramica);
                    Assert.NotNull(pagina);
                    Assert.IsType<PanoramicaFiorenzaView>(pagina!.Contenuto);
                    Assert.Equal("Panoramica", pagina.Titolo);
                    Assert.Same(pagina.Contenuto, modulo.ApriPagina(ImcFiorenzaSiteModule.ChiavePanoramica)!.Contenuto);

                    Assert.Null(modulo.ApriPagina("interventi"));
                    Assert.Null(modulo.ApriPagina(ChiaviShell.Impostazioni));
                    Assert.Equal(["Panoramica", "Impostazioni", "Sviluppo (protetto)"], modulo.VociRicerca().Select(v => v.Etichetta));
                }
                finally
                {
                    Disattiva(modulo);
                }
            });
        }

        /// <summary>
        /// Il database nasce vuoto nella cartella di Fiorenza alla prima attivazione, la sezione delle Impostazioni lo
        /// descrive, e lasciando il sito nessun handle resta aperto sul file.
        /// </summary>
        [Fact]
        public void Attivo_DatabaseVuotoNellaCartellaDelSito_ESezioneDelleImpostazioni()
        {
            AmbienteWpfTest.Esegui(() =>
            {
                var modulo = Attiva();
                string percorso = Path.Combine(_cartellaSito.FullName, "database", "imc_fiorenza.db");
                try
                {
                    Assert.True(File.Exists(percorso));
                    Assert.Equal(new StatoDatabaseFiorenza(DatabaseFiorenza.VersioneCorrente, 0, 0, 0), new DatabaseFiorenza(_cartellaSito.FullName).LeggiStato());

                    var sezione = Assert.IsType<ImpostazioniFiorenzaView>(modulo.CreaSezioneImpostazioni());
                    Assert.Same(sezione, modulo.CreaSezioneImpostazioni());
                    var impostazioni = Assert.IsType<ImpostazioniFiorenzaViewModel>(sezione.DataContext);
                    Assert.True(impostazioni.Pronto);
                    Assert.Equal(percorso, impostazioni.PercorsoDatabase);
                    Assert.Equal($"Schema alla versione {DatabaseFiorenza.VersioneCorrente} · nessuna flotta · nessun treno · rubrica vuota", impostazioni.Riepilogo);
                    Assert.Null(impostazioni.Errore);
                }
                finally
                {
                    Disattiva(modulo);
                }

                Assert.Null(modulo.CreaSezioneImpostazioni());
                File.Delete(percorso);
                // Nessuna anomalia: il log di Fiorenza non è nemmeno nato, e la cartella logs con lui.
                Assert.False(Directory.Exists(Path.GetDirectoryName(LogDelSito)));
            });
        }

        /// <summary>
        /// Un database che non si può creare non ferma Fiorenza: parte lo stesso, il pallino accanto a Impostazioni si
        /// accende, la sezione dice perché e il dettaglio va nel log di Fiorenza, non in crash.log.
        /// </summary>
        [Fact]
        public void DatabaseNonDisponibile_FiorenzaParteLoStesso()
        {
            // Un file al posto della cartella del database: la cartella non si può creare.
            File.WriteAllText(Path.Combine(_cartellaSito.FullName, DatabaseFiorenza.NomeCartella), "non è una cartella");

            AmbienteWpfTest.Esegui(() =>
            {
                var modulo = Attiva();
                try
                {
                    var avviso = Assert.Single(modulo.AvvisiImpostazioni);
                    Assert.True(avviso.Visibile);
                    Assert.Equal(LivelloStato.Errore, avviso.Livello);
                    Assert.Contains("Impostazioni", avviso.Suggerimento);

                    var impostazioni = Assert.IsType<ImpostazioniFiorenzaViewModel>(
                        Assert.IsType<ImpostazioniFiorenzaView>(modulo.CreaSezioneImpostazioni()).DataContext);
                    Assert.False(impostazioni.Pronto);
                    Assert.Equal(string.Empty, impostazioni.Riepilogo);
                    Assert.StartsWith("Il database non è disponibile: ", impostazioni.Errore);
                    Assert.EndsWith($"I dettagli sono in {LogDelSito}.", impostazioni.Errore);

                    // Sviluppo › Database dice lo stesso motivo, al posto della tabella.
                    var sviluppo = Assert.IsType<SviluppoFiorenzaView>(modulo.CreaPaginaSviluppo());
                    Assert.Equal(Visibility.Collapsed, sviluppo.Database.Visibility);
                    Assert.Equal(impostazioni.Errore, sviluppo.TxtDatabaseAssente.Text);

                    // Il resto del sito c'è.
                    Assert.NotNull(modulo.ApriPagina(ImcFiorenzaSiteModule.ChiavePanoramica));
                    Assert.Null(modulo.LavoroInBackground);
                }
                finally
                {
                    Disattiva(modulo);
                }
            });

            Assert.Contains("IMC Fiorenza: database del cantiere non disponibile", File.ReadAllText(LogDelSito));
            Assert.False(File.Exists(_logErrori) &&
                         File.ReadAllText(_logErrori).Contains("IMC Fiorenza: database del cantiere", StringComparison.Ordinal));
        }

        /// <summary>Un database scritto da una versione più nuova dell'app non si tocca: la sezione chiede di aggiornare.</summary>
        [Fact]
        public void DatabasePiuRecente_NonToccato_LaSezioneChiedeDiAggiornare()
        {
            var database = new DatabaseFiorenza(_cartellaSito.FullName);
            database.Prepara();
            using (var connessione = database.ApriConnessione())
            using (var comando = connessione.CreateCommand())
            {
                comando.CommandText = "PRAGMA user_version = 9;";
                comando.ExecuteNonQuery();
            }

            AmbienteWpfTest.Esegui(() =>
            {
                var modulo = Attiva();
                try
                {
                    Assert.True(Assert.Single(modulo.AvvisiImpostazioni).Visibile);
                    var impostazioni = Assert.IsType<ImpostazioniFiorenzaViewModel>(
                        Assert.IsType<ImpostazioniFiorenzaView>(modulo.CreaSezioneImpostazioni()).DataContext);
                    Assert.False(impostazioni.Pronto);
                    Assert.Contains("versione 9", impostazioni.Errore);
                    Assert.Contains("aggiorna Personal Automation Tool", impostazioni.Errore);
                }
                finally
                {
                    Disattiva(modulo);
                }
            });

            using var dopo = new DatabaseFiorenza(_cartellaSito.FullName).ApriConnessione();
            using var versione = dopo.CreateCommand();
            versione.CommandText = "PRAGMA user_version;";
            Assert.Equal(9L, versione.ExecuteScalar());
        }

        /// <summary>Il profilo di Fiorenza sta nella cartella di Fiorenza, e un'attivazione nuova lo ritrova.</summary>
        [Fact]
        public void Profilo_NellaCartellaDelSito_ERitrovatoAllaProssimaAttivazione()
        {
            AmbienteWpfTest.Esegui(() =>
            {
                var prima = Attiva();
                Assert.True(prima.Profilo.Vuoto);
                Assert.Null(prima.Profilo.Salva("Anna", "Bianchi"));
                Assert.Equal("Anna Bianchi", prima.Profilo.NomeCompleto);
                Disattiva(prima);

                Assert.True(File.Exists(Path.Combine(_cartellaSito.FullName, ProfiloFiorenza.NomeFile)));
                Assert.Equal([ProfiloFiorenza.NomeFile], _cartellaSito.GetFiles().Select(f => f.Name));

                var dopo = Attiva();
                try
                {
                    Assert.Equal("Anna", dopo.Profilo.Nome);
                    Assert.Equal("Bianchi", dopo.Profilo.Cognome);
                    Assert.Equal("AB", dopo.Profilo.Iniziali);
                }
                finally
                {
                    Disattiva(dopo);
                }
            });
        }

        [Fact]
        public void Profilo_SenzaAttivazione_NonSiSalva()
        {
            var profilo = new ProfiloFiorenza();

            Assert.NotNull(profilo.Salva("Anna", "Bianchi"));
            Assert.True(profilo.Vuoto);
        }

        /// <summary>Sviluppo di Fiorenza: la sua password, la sua pagina, e alla disattivazione si blocca.</summary>
        [Fact]
        public void Sviluppo_PasswordPropria_ESiBloccaLasciandoIlSito()
        {
            AmbienteWpfTest.Esegui(() =>
            {
                var modulo = Attiva();
                var sblocco = Assert.IsType<SbloccoSviluppoFiorenza>(modulo.Sviluppo);

                Assert.False(sblocco.Sblocca("password sbagliata"));
                Assert.True(sblocco.PasswordErrata);
                Assert.True(sblocco.Sblocca("12345"));
                Assert.False(sblocco.PasswordErrata);
                Assert.True(sblocco.Sbloccato);

                var pagina = modulo.CreaPaginaSviluppo();
                Assert.IsType<SviluppoFiorenzaView>(pagina);
                Assert.Same(pagina, modulo.CreaPaginaSviluppo());

                Disattiva(modulo);
                Assert.False(sblocco.Sbloccato);
                Assert.Throws<ObjectDisposedException>(() => modulo.CreaPaginaSviluppo());
            });
        }

        /// <summary>
        /// Sviluppo › Database: l'import trattiene il cambio di cantiere finché non ha finito, riempie la tabella e aggiorna
        /// il riepilogo nelle Impostazioni.
        /// </summary>
        [Fact]
        public async Task Sviluppo_ImportDelReport_TrattieneIlCambioEAggiornaLeImpostazioni()
        {
            string report = ReportDiProva.SuFile(_cartellaSito.FullName, "report.xlsx",
                ("01/02/2026", "ETR421", "Treno 15 Cab 1", ReportDiProva.Elo0202), ("02/02/2026", "ETR521", "Treno 24 Cab 1", "STB 08.00.0015"));
            ImcFiorenzaSiteModule modulo = null!;
            ImpostazioniFiorenzaViewModel impostazioni = null!;
            DatabaseFiorenzaViewModel treni = null!;
            Task import = null!;

            AmbienteWpfTest.Esegui(() =>
            {
                modulo = Attiva(() => report);
                impostazioni = (ImpostazioniFiorenzaViewModel)((FrameworkElement)modulo.CreaSezioneImpostazioni()!).DataContext;
                treni = Assert.IsType<DatabaseFiorenzaViewModel>(Assert.IsType<SviluppoFiorenzaView>(modulo.CreaPaginaSviluppo()).Database.DataContext);
                Assert.Empty(treni.Righe);

                import = treni.ImportaAsync();
                Assert.Equal("import del report interventi", modulo.OperazioneInCorso); // la fine passa da questo thread, che è occupato qui
            });
            await import;

            AmbienteWpfTest.Esegui(() =>
            {
                Assert.Null(modulo.OperazioneInCorso);
                Assert.Equal(["15", "24"], treni.Righe.Select(r => r.Treno));
                Assert.Equal(new StatoDatabaseFiorenza(DatabaseFiorenza.VersioneCorrente, 2, 2, 0), impostazioni.Stato);
                Assert.Contains("2 treni", impostazioni.Riepilogo);
                Disattiva(modulo);
            });
        }

        /// <summary>Un modulo disattivato non riparte: al ritorno su Fiorenza la shell ne crea uno nuovo (nessuno stato sopravvive).</summary>
        [Fact]
        public void Disattivato_NonRiparte()
        {
            AmbienteWpfTest.Esegui(() =>
            {
                var modulo = Attiva();
                Disattiva(modulo);

                Assert.Null(modulo.ApriPagina(ImcFiorenzaSiteModule.ChiavePanoramica));
                Assert.Empty(modulo.VociRicerca());
                Assert.Throws<ObjectDisposedException>(() =>
                {
                    _ = modulo.AttivaAsync(new HostSpento(_cartellaSito.FullName, Dispatcher.CurrentDispatcher), CancellationToken.None);
                });
                Assert.True(modulo.DisattivaAsync().IsCompletedSuccessfully);
            });
        }
    }
}
