using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using PersonalAutomationTool.Shell.Infrastruttura;
using PersonalAutomationTool.Shell.Notifiche;
using PersonalAutomationTool.Shell.Siti;
using PersonalAutomationTool.Sites.ImcFiorenza;
using PersonalAutomationTool.Sites.ImcFiorenza.Componenti;
using PersonalAutomationTool.Sites.ImcFiorenza.Dati;
using PersonalAutomationTool.Sites.ImcFiorenza.Documenti;
using PersonalAutomationTool.Sites.ImcFiorenza.Interventi;
using PersonalAutomationTool.Sites.ImcFiorenza.Lavoro;
using PersonalAutomationTool.Sites.ImcFiorenza.Pagine;
using PersonalAutomationTool.Tests.Siti.ImcFiorenza.Documenti;
using PersonalAutomationTool.Tests.Siti.ImcFiorenza.Interventi;
using Xunit;

namespace PersonalAutomationTool.Tests.Siti.ImcFiorenza
{
    /// <summary>
    /// Il modulo di IMC Fiorenza (AUDIT_SITI.md §7.6): un solo servizio in background (i dati condivisi), la cartella di lavoro, il profilo e il
    /// database nella sua cartella, la sua sezione nelle Impostazioni, la sua pagina Sviluppo con la sua password, e nulla che
    /// sopravviva alla disattivazione. Host senza finestra, cartelle temporanee (anche quella condivisa), sul thread WPF. Nella collezione del log degli errori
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

        /// <summary>La cartella SharePoint dei test: non c'è finché un test non la crea.</summary>
        private string Condivisa => Path.Combine(_cartellaSito.FullName, "OneDrive", "condivisa");

        /// <summary>Il Desktop dei test: quello vero non si tocca.</summary>
        private string Desktop => Path.Combine(_cartellaSito.FullName, "Desktop di prova");

        private string Work => Path.Combine(Desktop, "work");
        private string Blueprints => Path.Combine(Work, "Blueprints");

        private ImcFiorenzaSiteModule Attiva(params (string Chiave, IDocumento Documento)[] documenti)
        {
            var modulo = new ImcFiorenzaSiteModule(() => Condivisa, () => Desktop, documenti.Length == 0 ? null : () => documenti);
            var attivazione = modulo.AttivaAsync(new HostSpento(_cartellaSito.FullName, Dispatcher.CurrentDispatcher), CancellationToken.None);
            Assert.True(attivazione.IsCompletedSuccessfully);
            return modulo;
        }

        private static void Disattiva(ISiteModule modulo)
        {
            Attendi(modulo.DisattivaAsync());
            Assert.True(modulo.DisposeAsync().IsCompletedSuccessfully);
        }

        /// <summary>Attende sul thread WPF senza bloccarlo: gli eventi e le continuazioni passano dal dispatcher.</summary>
        private static void Attendi(Task compito)
        {
            var attesa = new DispatcherFrame();
            _ = compito.ContinueWith(_ => attesa.Continue = false, TaskScheduler.Default);
            Dispatcher.PushFrame(attesa);
            compito.GetAwaiter().GetResult();
        }

        private static void AttendiFinoA(Func<bool> condizione)
        {
            var limite = DateTime.UtcNow + Attesa.Massima;
            while (!condizione())
            {
                Assert.True(DateTime.UtcNow < limite, "condizione non raggiunta in tempo");
                Attendi(Task.Delay(20));
            }
        }

        /// <summary>Un solo servizio, i dati condivisi, detto nella barra di stato; nessun motivo per trattenere un cambio.</summary>
        [Fact]
        public void Attivo_SoloIDatiCondivisiInBackground()
        {
            AmbienteWpfTest.Esegui(() =>
            {
                var modulo = Attiva();
                try
                {
                    Assert.Same(SitoImcFiorenza.Descrittore, modulo.Descrittore);
                    Assert.Equal("sorvegliare i dati condivisi su SharePoint e la cartella work", modulo.LavoroInBackground);
                    Assert.Null(modulo.AvvisoUscita);
                    Assert.Null(modulo.OperazioneInCorso);
                    Assert.Null(modulo.ModificheNonSalvate());
                    Assert.Equal(0, modulo.ContatoreBadge);
                    Assert.All(modulo.AvvisiImpostazioni, a => Assert.False(a.Visibile));
                    AttendiFinoA(() => modulo.VociBarraStato.All(v => v.Livello == LivelloStato.Attenzione));
                    Assert.Equal(["Treni: Memoria locale (SharePoint non raggiungibile)", "Mail: Memoria locale (SharePoint non raggiungibile)", "Strumenti: Memoria locale (SharePoint non raggiungibile)"],
                        modulo.VociBarraStato.Select(v => v.Testo));
                    Assert.Equal("Cerca una pagina o un intervento…", modulo.SegnapostoRicerca);
                }
                finally
                {
                    Disattiva(modulo);
                }
            });
        }

        [Fact]
        public void Pagine_LaPanoramicaSiApre_LeAltreNo()
        {
            AmbienteWpfTest.Esegui(() =>
            {
                var modulo = Attiva();
                try
                {
                    Assert.Equal(ImcFiorenzaSiteModule.ChiavePanoramica, modulo.VoceIniziale);
                    Assert.Equal([ImcFiorenzaSiteModule.ChiaveNuovoIntervento, ImcFiorenzaSiteModule.ChiavePanoramica], modulo.VociNavigazione.Take(2).Select(v => v.Chiave));

                    var pagina = modulo.ApriPagina(ImcFiorenzaSiteModule.ChiavePanoramica);
                    Assert.NotNull(pagina);
                    Assert.IsType<PanoramicaFiorenzaView>(pagina!.Contenuto);
                    Assert.Equal("Panoramica", pagina.Titolo);
                    Assert.Same(pagina.Contenuto, modulo.ApriPagina(ImcFiorenzaSiteModule.ChiavePanoramica)!.Contenuto);

                    var interventi = modulo.ApriPagina(ImcFiorenzaSiteModule.ChiaveInterventi);
                    Assert.IsType<InterventiView>(interventi!.Contenuto);
                    Assert.Equal(("Interventi", ImcFiorenzaSiteModule.ChiaveInterventi), (interventi.Titolo, interventi.VoceEvidenziata));
                    var consegne = modulo.ApriPagina(ImcFiorenzaSiteModule.ChiaveConsegne);
                    Assert.IsType<PassaggioConsegneView>(consegne!.Contenuto);
                    Assert.Equal(("Passaggio consegne", ImcFiorenzaSiteModule.ChiaveConsegne), (consegne.Titolo, consegne.VoceEvidenziata));
                    modulo.PaginaMostrata(ImcFiorenzaSiteModule.ChiaveConsegne);
                    var materiale = modulo.ApriPagina(ImcFiorenzaSiteModule.ChiaveMateriale);
                    Assert.IsType<ConsegnaMaterialeView>(materiale!.Contenuto);
                    Assert.Equal(("Consegna materiale", ImcFiorenzaSiteModule.ChiaveMateriale), (materiale.Titolo, materiale.VoceEvidenziata));
                    Assert.Same(materiale.Contenuto, modulo.ApriPagina(ImcFiorenzaSiteModule.ChiaveMateriale)!.Contenuto);
                    modulo.PaginaMostrata(ImcFiorenzaSiteModule.ChiaveMateriale);
                    Assert.Contains(modulo.VociNavigazione, v => v.Chiave == ImcFiorenzaSiteModule.ChiaveMateriale && v.Testo == "Consegna materiale");
                    Assert.Null(modulo.ApriPagina("verifiche"));
                    Assert.Null(modulo.ApriPagina(ChiaviShell.Impostazioni));
                    Assert.Equal(["Panoramica", "Interventi", "Passaggio consegne", "Consegna materiale", "Report Interventi", "Foglio di lavoro", "Dichiarazione di conformità (DDC)", "NC manuale (rapporto di non conformità)", "Impostazioni", "LOG & DUMP (cartella work): cambia posizione", "Sviluppo (protetto)", "Nuovo intervento – crea cartelle LOG e DUMP"], modulo.VociRicerca().Select(v => v.Etichetta));
                }
                finally
                {
                    Disattiva(modulo);
                }
            });
        }

        /// <summary>
        /// «Consegna materiale» dentro il cantiere: i destinatari arrivano dalla cartella condivisa, ciò che si è scritto si ritrova riaprendo, e le modifiche
        /// non salvate della sua scheda in Sviluppo si dicono uscendo.
        /// </summary>
        [Fact]
        public void ConsegnaMateriale_CollegataAlCantiere()
        {
            AmbienteWpfTest.Esegui(() =>
            {
                static ConsegnaMaterialeViewModel Pagina(ImcFiorenzaSiteModule modulo) => (ConsegnaMaterialeViewModel)((ConsegnaMaterialeView)modulo.ApriPagina(ImcFiorenzaSiteModule.ChiaveMateriale)!.Contenuto).DataContext;
                var archivio = new ArchivioInterventi(_cartellaSito.FullName, new EventBus(azione => azione()), (_, _) => { });
                var intervento = InterventoDiProva.Crea("2");
                intervento = archivio.Aggiungi(intervento with { Lavori = [intervento.Lavori[0] with { Sostituzioni = [new("SCHEDA BETA", "BE.200", "77", "78", "A")] }] });
                archivio.FermaAsync().Wait(TimeSpan.FromSeconds(5));
                var modulo = Attiva();
                try
                {
                    var vm = Pagina(modulo);
                    Assert.True(vm.Destinatari.Vuoti && vm.HaAvvisoImpianto);
                    vm.Pezzi.Single().Scelto = true; // dalla NC di un intervento del cantiere
                    Assert.Equal(("SCHEDA BETA", "77", "1250031"), (vm.Righe.Single().Nome, vm.Righe.Single().Sn, vm.Righe.Single().Ticket));
                    vm.AzzeraCommand.Execute(null);
                    var scheda = (DestinatariConsegnaViewModel)Assert.IsType<SviluppoFiorenzaView>(modulo.CreaPaginaSviluppo()).Destinatari.SchedaConsegna.DataContext;
                    scheda.A = "mio@example.com";
                    Assert.Equal("modifiche non salvate in Sviluppo › Destinatari mail", modulo.ModificheNonSalvate());
                    scheda.SalvaCommand.Execute(null);
                    Assert.Equal((null, "mio@example.com", "mio@example.com"), (modulo.ModificheNonSalvate(), vm.Destinatari.A.Single(), vm.HaAvvisoImpianto ? "" : "mio@example.com"));

                    File.WriteAllText(Path.Combine(Directory.CreateDirectory(Condivisa).FullName, "destinatari_fiorenza_consegna_materiale.json"), """{ "fiorenza": { "a": ["magazzino@example.com"] } }""");
                    AttendiFinoA(() => vm.Destinatari.A.Single() == "magazzino@example.com"); // da solo, appena compare
                    bool riletta = false;
                    vm.PropertyChanged += (_, e) => riletta |= e.PropertyName == nameof(vm.Anteprima);
                    modulo.VisibilitaCambiata(true); // la finestra torna a video, magari il giorno dopo
                    Assert.True(riletta);

                    vm.Righe[0].Nome = "SCHEDA ALFA";
                    Assert.Null(modulo.ModificheNonSalvate()); // si salva da sola
                }
                finally
                {
                    Disattiva(modulo);
                }

                modulo = Attiva();
                try
                {
                    var vm = Pagina(modulo);
                    Assert.Equal(("SCHEDA ALFA", "magazzino@example.com"), (vm.Righe.Single().Nome, vm.Destinatari.A.Single()));
                    File.Delete(Path.Combine(_cartellaSito.FullName, "consegna_materiale.json"));
                    Directory.CreateDirectory(Path.Combine(_cartellaSito.FullName, "consegna_materiale.json")); // non ci si può più scrivere
                    vm.Righe[0].Sn = "2201";
                    Assert.Equal("una consegna materiale che non si riesce a salvare", modulo.ModificheNonSalvate());
                }
                finally
                {
                    Disattiva(modulo);
                }
            });
        }

        /// <summary>
        /// «Nuovo intervento» è l'azione principale, con Ctrl+N: i treni del database del cantiere, il cognome del profilo, e le cartelle
        /// nella sua «work». Ciò che si crea o si elimina a mano in work, e un treno cambiato in Sviluppo, si vedono senza riaprire.
        /// </summary>
        [Fact]
        public void NuovoIntervento_DaiDatiDelCantiereAWork()
        {
            AmbienteWpfTest.Esegui(() =>
            {
                var modulo = Attiva();
                NuovoInterventoViewModel vm;
                try
                {
                    var voce = modulo.VociNavigazione[0];
                    Assert.Equal((TipoVoce.AzionePrincipale, "Nuovo intervento", "Ctrl N"), (voce.Tipo, voce.Testo, voce.Scorciatoia));
                    Assert.NotNull(voce.Gesto);
                    Assert.Null(modulo.Profilo.Salva("Anna", "Bianchi", ""));

                    var pagina = modulo.ApriPagina(ImcFiorenzaSiteModule.ChiaveNuovoIntervento)!;
                    Assert.Equal(("Nuovo intervento", null), (pagina.Titolo, pagina.VoceEvidenziata));
                    Assert.Same(pagina.Contenuto, modulo.ApriPagina(ImcFiorenzaSiteModule.ChiaveNuovoIntervento)!.Contenuto);
                    vm = (NuovoInterventoViewModel)((NuovoInterventoView)pagina.Contenuto).DataContext;
                    modulo.PaginaMostrata(ImcFiorenzaSiteModule.ChiaveNuovoIntervento);
                    AttendiFinoA(() => vm.Tipi.SequenceEqual(["ETR421", "ETR521", "ETR521-S1"]));

                    vm.Tipo = "ETR521";
                    vm.Treno1 = "24";
                    vm.Cabina1 = "1";
                    vm.Ticket1 = "1250031";
                    Attendi(vm.CreaAsync());
                    string treno = Path.Combine(Work, "ETR521_024");
                    Assert.Single(Directory.GetDirectories(treno, "SR1250031 LOG ETR521CAB1_024 STB 08.00.0015 ?????? Bianchi"));
                    Assert.Null(modulo.OperazioneInCorso);
                    Assert.Null(modulo.ModificheNonSalvate());

                    // Il modulo torna vuoto e il lavoro continua in «Interventi», con ciò che si sa già.
                    Assert.Equal(("", (string?)null), (vm.Ticket1, vm.Tipo));
                    var interventi = (InterventiViewModel)((InterventiView)modulo.ApriPagina(ImcFiorenzaSiteModule.ChiaveInterventi)!.Contenuto).DataContext;
                    Assert.Equal(("ETR521-024 Cab1", "Bianchi A", 1), (interventi.Dettaglio!.Titolo, interventi.Dettaglio.Tecnico, interventi.NumeroAperti));
                    var menu = modulo.VociNavigazione.Single(v => v.Chiave == ImcFiorenzaSiteModule.ChiaveInterventi);
                    Assert.Equal("1", menu.Badge);
                    Assert.Contains(modulo.VociRicerca(), v => v.Etichetta == "ETR521-024 Cab1 · SR1250031");

                    vm.Tipo = "ETR521";
                    vm.Treno1 = "24";
                    vm.Cabina1 = "1";
                    vm.Ticket1 = "1250031";
                    AttendiFinoA(() => vm.Anteprima[1].Stato == "esistente");
                    AttendiSorveglianza();
                    Directory.Delete(treno, recursive: true);
                    AttendiFinoA(() => vm.Anteprima[1].Stato == "nuova");

                    var tabella = Assert.IsType<SviluppoFiorenzaView>(modulo.CreaPaginaSviluppo()).Database;
                    var riga = tabella.Griglia.Items.Cast<System.Data.DataRowView>().Single(r => (string)r["tipo"] == "ETR521" && (long)r["treno"] == 24);
                    riga["software"] = "STB 2";
                    tabella.BtnNuovaRiga.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); // salva prima la modifica
                    AttendiFinoA(() => vm.Software1 == "STB 2");
                }
                finally
                {
                    Disattiva(modulo);
                }
                Assert.Null(modulo.ApriPagina(ImcFiorenzaSiteModule.ChiaveNuovoIntervento));
                vm.Treno1 = "28"; // la pagina lasciata non tocca più né disco né database
                File.Delete(Path.Combine(_cartellaSito.FullName, "database", "imc_fiorenza.db"));
            });
        }

        /// <summary>Senza i modelli in Blueprints le pagine si aprono lo stesso e dicono che cosa manca e dove metterlo.</summary>
        [Fact]
        public void Documenti_SenzaModelli_LaPaginaDiceCosaManca()
        {
            AmbienteWpfTest.Esegui(() =>
            {
                var modulo = Attiva();
                try
                {
                    foreach (var (chiave, titolo) in new[] { (ImcFiorenzaSiteModule.ChiaveFoglio, "Foglio di lavoro"), (ImcFiorenzaSiteModule.ChiaveDdc, "Dichiarazione di conformità"), (ImcFiorenzaSiteModule.ChiaveNc, "NC manuale") })
                    {
                        Assert.DoesNotContain(modulo.VociNavigazione, v => v.Chiave == chiave); // ci si arriva dall'intervento o dalla ricerca
                        var pagina = modulo.ApriPagina(chiave)!;
                        Assert.Equal((titolo, ImcFiorenzaSiteModule.ChiaveInterventi), (pagina.Titolo, pagina.VoceEvidenziata));
                        Assert.Same(pagina.Contenuto, modulo.ApriPagina(chiave)!.Contenuto);

                        var vm = (DocumentoViewModel)((DocumentoView)pagina.Contenuto).DataContext;
                        Assert.False(vm.HaMessaggio); // finché non è a video non legge nulla
                        modulo.PaginaMostrata(chiave);
                        AttendiFinoA(() => vm.HaMessaggio && !vm.InCorso);
                        Assert.Contains(Blueprints, vm.Messaggio);
                        Assert.True(vm.DaRicaricare);
                    }
                    Assert.Null(modulo.ModificheNonSalvate());
                }
                finally
                {
                    Disattiva(modulo);
                }
            });
        }

        /// <summary>Un documento compilato e non salvato si annuncia prima di lasciare il cantiere o di chiudere il programma.</summary>
        [Fact]
        public void Documenti_CompilatiENonSalvati_SiAnnunciano()
        {
            AmbienteWpfTest.Esegui(() =>
            {
                var modulo = Attiva((ImcFiorenzaSiteModule.ChiaveDdc, new DocumentoViewModelTests.DocumentoFinto()));
                try
                {
                    AttendiFinoA(() => Directory.Exists(Blueprints));
                    File.WriteAllText(Path.Combine(Blueprints, "modello.bin"), "uno");
                    var vm = (DocumentoViewModel)((DocumentoView)modulo.ApriPagina(ImcFiorenzaSiteModule.ChiaveDdc)!.Contenuto).DataContext;
                    modulo.PaginaMostrata(ImcFiorenzaSiteModule.ChiaveDdc);
                    AttendiFinoA(() => vm.Pronto && !vm.InCorso);
                    Assert.Null(modulo.ModificheNonSalvate());

                    vm.Campi[0].Valore = "scritto";
                    modulo.ApriPagina(ImcFiorenzaSiteModule.ChiavePanoramica); // cambiare pagina non perde nulla

                    Assert.Equal("dati non salvati nel documento «Documento finto»", modulo.ModificheNonSalvate());
                    Assert.Equal("In IMC Fiorenza non è tutto salvato: dati non salvati nel documento «Documento finto». Uscendo si perde.", DomandaUscita.Perdite(modulo));
                }
                finally
                {
                    Disattiva(modulo);
                }
                Assert.Null(modulo.ApriPagina(ImcFiorenzaSiteModule.ChiaveDdc));
                Assert.Null(modulo.ModificheNonSalvate());
            });
        }

        /// <summary>
        /// Il database nasce con i suoi treni nella cartella di Fiorenza alla prima attivazione, la sezione delle Impostazioni lo
        /// descrive, e lasciando il sito nessun handle resta aperto sul file.
        /// </summary>
        [Fact]
        public void Attivo_DatabaseNellaCartellaDelSito_ESezioneDelleImpostazioni()
        {
            AmbienteWpfTest.Esegui(() =>
            {
                var modulo = Attiva();
                string percorso = Path.Combine(_cartellaSito.FullName, "database", "imc_fiorenza.db");
                try
                {
                    Assert.True(File.Exists(percorso));
                    Assert.Equal(new StatoDatabaseFiorenza(DatabaseFiorenza.VersioneCorrente, 3, 130, 0), new DatabaseFiorenza(_cartellaSito.FullName).LeggiStato());

                    var sezione = Assert.IsType<ImpostazioniFiorenzaView>(modulo.CreaSezioneImpostazioni());
                    Assert.Same(sezione, modulo.CreaSezioneImpostazioni());
                    var impostazioni = Assert.IsType<ImpostazioniFiorenzaViewModel>(sezione.DataContext);
                    Assert.True(impostazioni.Pronto);
                    Assert.Equal(percorso, impostazioni.PercorsoDatabase);
                    Assert.Equal($"Schema alla versione {DatabaseFiorenza.VersioneCorrente} · 3 flotte · 130 treni · rubrica vuota", impostazioni.Riepilogo);
                    Assert.Null(impostazioni.Errore);
                }
                finally
                {
                    Disattiva(modulo);
                }

                Assert.Null(modulo.CreaSezioneImpostazioni());
                File.Delete(percorso);
                // Nessuna anomalia: nel log di Fiorenza al più la traccia del ripiego, senza SharePoint.
                Assert.DoesNotContain("ANOMALIA", File.Exists(LogDelSito) ? File.ReadAllText(LogDelSito) : string.Empty);
            });
        }

        /// <summary>
        /// SharePoint compare a programma aperto: treni e rubrica arrivano da soli nella tabella a video, nelle Impostazioni e nei
        /// Destinatari mail, senza riavvio. Una cella modificata e non salvata non si perde.
        /// </summary>
        [Fact]
        public void SharePointCompare_LePagineAperteSiAggiornanoSenzaRiavvio()
        {
            AmbienteWpfTest.Esegui(() =>
            {
                var modulo = Attiva();
                try
                {
                    var impostazioni = (ImpostazioniFiorenzaViewModel)((FrameworkElement)modulo.CreaSezioneImpostazioni()!).DataContext;
                    var sviluppo = Assert.IsType<SviluppoFiorenzaView>(modulo.CreaPaginaSviluppo());
                    Assert.Equal(130, sviluppo.Database.Griglia.Items.Count);
                    Assert.Equal(Visibility.Visible, sviluppo.Database.OrigineDati.Visibility);
                    Assert.Equal(Visibility.Visible, sviluppo.Destinatari.OrigineDati.Visibility);

                    ScriviTreni("('ETR421', 18, 'ELO 1'), ('ETR521', 1, 'STB 1')");
                    DatabaseDiProva.Sostituisci(Path.Combine(Condivisa, "emails_fiorenza.db"), p => DatabaseDiProva.Esegui(p,
                        "CREATE TABLE indirizzi_email (id INTEGER PRIMARY KEY, nome TEXT, email TEXT, categoria TEXT)",
                        "INSERT INTO indirizzi_email (email) VALUES ('uno@example.com')"));

                    AttendiFinoA(() => modulo.VociBarraStato.Take(2).All(v => v.Livello == LivelloStato.Ok));
                    AttendiFinoA(() => modulo.VociBarraStato[2].Testo == "Strumenti: Memoria locale (su SharePoint non c'è ancora il file)");
                    AttendiFinoA(() => sviluppo.Database.Griglia.Items.Count == 2);
                    Assert.StartsWith("Treni: SharePoint (aggiornato ", modulo.VociBarraStato[0].Testo);
                    Assert.Contains("2 treni · 1 indirizzo in rubrica", impostazioni.Riepilogo);
                    Assert.StartsWith("La rubrica di IMC Fiorenza ha 1 contatto.", sviluppo.Destinatari.TxtRubrica.Text);
                    Assert.Null(modulo.ModificheNonSalvate());

                    ((System.Data.DataRowView)sviluppo.Database.Griglia.Items[0])["note"] = "in corso";
                    ScriviTreni("('ETR421', 18, 'ELO 1'), ('ETR521', 1, 'STB 1'), ('ETR521', 2, 'STB 1')");
                    AttendiFinoA(() => impostazioni.Stato!.Treni == 3);
                    Assert.Equal("in corso", ((System.Data.DataRowView)sviluppo.Database.Griglia.Items[0])["note"]);
                    Assert.Contains("versione nuova", sviluppo.Database.TxtEsito.Text);
                }
                finally
                {
                    Disattiva(modulo);
                }
            });
        }

        private void ScriviTreni(string righe) => DatabaseDiProva.Sostituisci(Path.Combine(Condivisa, "treni_fiorenza.db"), p => DatabaseDiProva.Esegui(p,
            "CREATE TABLE flotte (id INTEGER PRIMARY KEY, tipo TEXT, treno INTEGER, software TEXT, note TEXT)",
            $"INSERT INTO flotte (tipo, treno, software) VALUES {righe}"));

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
                    var avviso = Assert.Single(modulo.AvvisiImpostazioni, a => a.Visibile);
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

                    // Il resto del sito c'è, compresa la cartella di lavoro.
                    AttendiFinoA(() => Directory.Exists(Work));
                    Assert.Equal(Work, impostazioni.Work!.CartellaAttiva);
                    Assert.NotNull(modulo.ApriPagina(ImcFiorenzaSiteModule.ChiavePanoramica));
                    // Senza un database non c'è dove mettere i dati condivisi: la sincronizzazione non parte.
                    Assert.Equal("tenere al suo posto la cartella work", modulo.LavoroInBackground);
                    Assert.All(modulo.VociBarraStato, v => Assert.Equal(LivelloStato.Errore, v.Livello));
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
                    Assert.Single(modulo.AvvisiImpostazioni, a => a.Visibile);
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
                Assert.Null(prima.Profilo.Salva("Anna", "Bianchi", " 0012345 "));
                Assert.Equal("Anna Bianchi", prima.Profilo.NomeCompleto);
                Disattiva(prima);

                Assert.True(File.Exists(Path.Combine(_cartellaSito.FullName, ProfiloFiorenza.NomeFile)));
                Assert.Equal([ProfiloFiorenza.NomeFile], _cartellaSito.GetFiles().Select(f => f.Name));

                var dopo = Attiva();
                try
                {
                    Assert.Equal("Anna", dopo.Profilo.Nome);
                    Assert.Equal("Bianchi", dopo.Profilo.Cognome);
                    Assert.Equal("0012345", dopo.Profilo.Cid);
                    Assert.Equal("AB", dopo.Profilo.Iniziali);
                }
                finally
                {
                    Disattiva(dopo);
                }
            });
        }

        /// <summary>I profili salvati prima che ci fosse il CID restano validi: il CID è vuoto finché non lo si scrive.</summary>
        [Fact]
        public void Profilo_FileSenzaCid_SiLeggeLoStesso()
        {
            string file = Path.Combine(_cartellaSito.FullName, ProfiloFiorenza.NomeFile);
            File.WriteAllText(file, """{ "nome": "Anna", "cognome": "Bianchi" }""");
            var profilo = new ProfiloFiorenza();
            profilo.Carica(_cartellaSito.FullName);
            Assert.Equal(("Anna Bianchi", ""), (profilo.NomeCompleto, profilo.Cid));

            var cambiate = new System.Collections.Generic.List<string?>();
            profilo.PropertyChanged += (_, e) => cambiate.Add(e.PropertyName);
            Assert.Null(profilo.Salva("Anna", "Bianchi", "12345"));

            Assert.Contains(nameof(ProfiloFiorenza.Cid), cambiate);
            Assert.Equal(("Anna", "Bianchi", "12345", false), ProfiloFiorenza.Leggi(file));
            Assert.Equal("Bianchi Anna - 12345", profilo.Manutentore);
            Assert.Equal("12345 - Bianchi Anna", profilo.Tecnico); // la NC manuale vuole prima il CID
            profilo.Salva("", "", "12345");
            Assert.Equal("", profilo.Manutentore); // un CID da solo non dice chi ha lavorato
            Assert.Equal("", profilo.Tecnico);
            profilo.Salva("Anna", "Bianchi", "");
            Assert.Equal("Bianchi Anna", profilo.Tecnico);
        }

        [Fact]
        public void Profilo_FileRovinato_VuotoELoSiScriveNelLog()
        {
            File.WriteAllText(Path.Combine(_cartellaSito.FullName, ProfiloFiorenza.NomeFile), "{ rovinato");
            var anomalie = new System.Collections.Generic.List<string>();
            var profilo = new ProfiloFiorenza();

            profilo.Carica(_cartellaSito.FullName, (contesto, errore) => anomalie.Add($"{contesto}: {errore!.GetType().Name}"));

            Assert.True(profilo.Vuoto);
            Assert.Contains("profilo del tecnico non leggibile", Assert.Single(anomalie));
        }

        [Fact]
        public void Profilo_SenzaAttivazione_NonSiSalva()
        {
            var profilo = new ProfiloFiorenza();

            Assert.NotNull(profilo.Salva("Anna", "Bianchi", "12345"));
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
                Assert.False(sblocco.Sbloccato);
                sblocco.DimenticaErrore();
                Assert.False(sblocco.PasswordErrata);
                sblocco.Apri(); // la password vera non è nei test

                var pagina = modulo.CreaPaginaSviluppo();
                Assert.IsType<SviluppoFiorenzaView>(pagina);
                Assert.Same(pagina, modulo.CreaPaginaSviluppo());

                Disattiva(modulo);
                Assert.False(sblocco.Sbloccato);
                Assert.Throws<ObjectDisposedException>(() => modulo.CreaPaginaSviluppo());
            });
        }

        /// <summary>
        /// Sviluppo › Database: i treni ci sono già; una modifica non salvata si dichiara prima di un cambio di cantiere, e una
        /// riga in più si vede nel riepilogo delle Impostazioni.
        /// </summary>
        [Fact]
        public void Sviluppo_Database_ModificheDichiarateEImpostazioniAggiornate()
        {
            AmbienteWpfTest.Esegui(() =>
            {
                var modulo = Attiva();
                Assert.Null(modulo.ModificheNonSalvate());
                var impostazioni = (ImpostazioniFiorenzaViewModel)((FrameworkElement)modulo.CreaSezioneImpostazioni()!).DataContext;
                var pagina = Assert.IsType<SviluppoFiorenzaView>(modulo.CreaPaginaSviluppo()).Database;
                Assert.Equal(130, pagina.Griglia.Items.Count);
                Assert.Null(modulo.ModificheNonSalvate());

                ((System.Data.DataRowView)pagina.Griglia.Items[0])["note"] = "prova";
                Assert.Equal("modifiche non salvate in Sviluppo › Database", modulo.ModificheNonSalvate());

                pagina.BtnNuovaRiga.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                Assert.Null(modulo.ModificheNonSalvate()); // la nuova riga ha salvato prima la modifica
                Assert.Equal(131, impostazioni.Stato!.Treni);
                Assert.Contains("131 treni", impostazioni.Riepilogo);
                Disattiva(modulo);
            });
        }

        /// <summary>
        /// «work» nasce all'attivazione, sul Desktop e con «Blueprints» dentro. Finché il cantiere è aperto tornano da sole, senza
        /// che l'utente faccia nulla: eliminata Blueprints, eliminata work, rinominata work. Lasciato il cantiere, nessuno le
        /// ricrea più.
        /// </summary>
        [Fact]
        public void Work_ConBlueprints_TornanoDaSoleFinchéIlSitoÈAttivo()
        {
            AmbienteWpfTest.Esegui(() =>
            {
                Assert.False(Directory.Exists(Work));
                var modulo = Attiva();
                AttendiFinoA(() => Directory.Exists(Blueprints));
                Assert.Equal([Blueprints], Directory.GetFileSystemEntries(Work));
                AttendiSorveglianza();

                Directory.Delete(Blueprints);
                AttendiFinoA(() => Directory.Exists(Blueprints));
                AttendiSorveglianza();

                Directory.Delete(Work, recursive: true);
                AttendiFinoA(() => Directory.Exists(Blueprints));
                AttendiSorveglianza();

                // Rinominata: quella dell'utente resta com'è, e si sorveglia la nuova.
                Directory.Move(Work, Work + " vecchia");
                AttendiFinoA(() => Directory.Exists(Blueprints));
                Assert.True(Directory.Exists(Path.Combine(Work + " vecchia", "Blueprints")));
                AttendiSorveglianza();
                Directory.Delete(Blueprints);
                AttendiFinoA(() => Directory.Exists(Blueprints));

                Disattiva(modulo);
                Directory.Delete(Work, recursive: true);
                modulo.VisibilitaCambiata(inVista: true);
                AttendiSorveglianza();
                Assert.False(Directory.Exists(Work));
            });
        }

        /// <summary>Il tempo perché un evento arrivi e la sorveglianza torni a riposo, armata sulle cartelle di adesso.</summary>
        private static void AttendiSorveglianza() => Attendi(Task.Delay(SorveglianzaWork.Ritardo * 2.5));

        /// <summary>Un host senza finestra che ricorda le pagine richieste.</summary>
        private sealed class HostCheNaviga(string cartellaSito, System.Collections.Generic.List<string> navigazioni) : ISiteHost
        {
            public string CartellaSito => cartellaSito;
            public Dispatcher Dispatcher { get; } = Dispatcher.CurrentDispatcher;
            public bool FinestraInVista => false;
            public void Notifica(string titolo, string testo, string icona, TonoNotifica tono = TonoNotifica.Info, object? contesto = null,
                                 bool avvisoDiSistema = true) { }
            public void Naviga(string chiave) => navigazioni.Add(chiave);
            public void StatoCambiato() { }
            public void SegnalaInBarra() { }
        }

        /// <summary>Dalla Panoramica e dalla ricerca si arriva dove la cartella si sposta.</summary>
        [Fact]
        public void Work_CambiaPosizione_DallaPanoramicaEDallaRicerca()
        {
            AmbienteWpfTest.Esegui(() =>
            {
                var navigazioni = new System.Collections.Generic.List<string>();
                var modulo = new ImcFiorenzaSiteModule(() => Condivisa, () => Desktop);
                Assert.True(modulo.AttivaAsync(new HostCheNaviga(_cartellaSito.FullName, navigazioni), CancellationToken.None).IsCompletedSuccessfully);
                try
                {
                    var pagina = (PanoramicaFiorenzaView)modulo.ApriPagina(ImcFiorenzaSiteModule.ChiavePanoramica)!.Contenuto;
                    pagina.Measure(new Size(1100, 900));
                    pagina.Arrange(new Rect(0, 0, 1100, 900));
                    pagina.UpdateLayout();
                    Assert.Equal(Visibility.Visible, pagina.SchedaWork.Visibility);
                    // LOG & DUMP è in alto a sinistra, prima di tutto il resto, con percorso, Sfoglia, Applica / Sposta e Apri.
                    Assert.Equal(Work, pagina.SchedaWork.TxtInUso.ToolTip);
                    Assert.Same(pagina.SchedaWork, pagina.Sinistra.Children[0]);
                    var angolo = pagina.SchedaWork.TranslatePoint(new Point(), pagina.Pagina);
                    Assert.Equal(0, angolo.X);
                    Assert.True(pagina.Destra.TranslatePoint(new Point(), pagina.Pagina).X > pagina.SchedaWork.ActualWidth);
                    Assert.All(new FrameworkElement[] { pagina.SchedaLogDump, pagina.SchedaInterventi }, s => Assert.Equal(Visibility.Visible, s.Visibility));

                    modulo.VociRicerca().Single(v => v.Etichetta.StartsWith("LOG & DUMP", StringComparison.Ordinal)).Esegui();
                    pagina.BtnInterventi.Command.Execute(null);
                    Assert.Equal([ImcFiorenzaSiteModule.ChiavePanoramica, ImcFiorenzaSiteModule.ChiaveInterventi], navigazioni);

                    // Anche «Nuovo intervento» si apre dalla Panoramica e dalla ricerca.
                    navigazioni.Clear();
                    pagina.BtnNuovoIntervento.Command.Execute(null);
                    modulo.VociRicerca().Single(v => v.Etichetta.StartsWith("Nuovo intervento", StringComparison.Ordinal)).Esegui();
                    Assert.Equal([ImcFiorenzaSiteModule.ChiaveNuovoIntervento, ImcFiorenzaSiteModule.ChiaveNuovoIntervento], navigazioni);
                }
                finally
                {
                    Disattiva(modulo);
                }
            });
        }

        /// <summary>Da un intervento alla pagina del documento e ritorno; la notifica riporta all'intervento. Riaprendo il cantiere si ritrova tutto.</summary>
        [Fact]
        public void Intervento_CorreggiUnDocumento_ENotifica()
        {
            AmbienteWpfTest.Esegui(() =>
            {
                var navigazioni = new System.Collections.Generic.List<string>();
                (string, IDocumento)[] documenti = [(ImcFiorenzaSiteModule.ChiaveFoglio, new Interventi.DocumentoDiTesto("report")), (ImcFiorenzaSiteModule.ChiaveDdc, new Interventi.DocumentoDiTesto("ddc"))];
                string id = string.Empty;
                for (int volta = 0; volta < 2; volta++)
                {
                    var modulo = new ImcFiorenzaSiteModule(() => Condivisa, () => Desktop, () => documenti, () => new Posta.PostaFinta());
                    Assert.True(modulo.AttivaAsync(new HostCheNaviga(_cartellaSito.FullName, navigazioni), CancellationToken.None).IsCompletedSuccessfully);
                    try
                    {
                        var vm = (InterventiViewModel)((InterventiView)modulo.ApriPagina(ImcFiorenzaSiteModule.ChiaveInterventi)!.Contenuto).DataContext;
                        if (volta == 1)
                        {
                            Assert.Equal((id, 1), (vm.Scelto!.Id, vm.NumeroAperti));
                            Assert.Equal("nota", vm.Dettaglio!.Intervento.Correzioni["report/17"]["B49"]);
                            continue;
                        }

                        vm.Comincia(Interventi.InterventoDiProva.Crea("1"), "creato");
                        id = vm.Scelto!.Id;
                        AttendiFinoA(() => vm.Dettaglio!.Passi.Count > 0);
                        vm.Dettaglio!.Passi.Single(p => p.Titolo == "Report Cab1").Correggi!.Execute(null);
                        Assert.Equal([ImcFiorenzaSiteModule.ChiaveFoglio], navigazioni);

                        var foglio = (DocumentoViewModel)((DocumentoView)modulo.ApriPagina(ImcFiorenzaSiteModule.ChiaveFoglio)!.Contenuto).DataContext;
                        AttendiFinoA(() => foglio.Pronto && !foglio.InCorso);
                        Assert.Equal("Report Cab1 · SR1250031", foglio.Collegamento);
                        foglio.Campi.Single(c => c.Campo.Id == "B49").Valore = "nota";
                        Assert.Contains("documento «report»", modulo.ModificheNonSalvate());
                        Attendi(foglio.GeneraAsync(".pdf"));
                        Assert.True(File.Exists(Path.Combine(Work, vm.Dettaglio.Intervento.CartellaDi(vm.Dettaglio.Intervento.Lavori[0]), "Report ETR522-017 Cab1 IMC Fiorenza 211226 Verdi M.pdf")), foglio.Messaggio);
                        AttendiFinoA(() => vm.Dettaglio.Passi.Any(p => p.Titolo == "Report Cab1" && p.Stato == "compilato"));

                        navigazioni.Clear();
                        modulo.GestisciClicNotifica(id);
                        modulo.GestisciClicNotifica(null);
                        Assert.Equal([ImcFiorenzaSiteModule.ChiaveInterventi], navigazioni);
                    }
                    finally
                    {
                        Disattiva(modulo);
                    }
                    Assert.Null(modulo.ApriPagina(ImcFiorenzaSiteModule.ChiaveInterventi));
                }
            });
        }

        /// <summary>
        /// Il giro intero dei componenti: i due file sono su SharePoint, le Impostazioni li mostrano, l'intervento sceglie solo dal suo catalogo, la pagina
        /// della NC apre lo stesso apparato e, corretto lì, cambia anche nell'intervento e nella mail. Al prossimo avvio basta la copia locale.
        /// </summary>
        [Fact]
        public void Cataloghi_DaSharePoint_FinoAllaNcEAllaMail()
        {
            string condiviso = Path.Combine(Directory.CreateDirectory(Condivisa).FullName, "componenti_fiorenza.db");
            byte[] file = DatabaseComponenti.Crea(
            [
                Componenti.CataloghiDiProva.Crea(FamigliaTreni.Etr421522, ("SCHEDA ALFA", "AL.100"), ("PIASTRA PNEUMATICA N", "2/563062")),
                Componenti.CataloghiDiProva.Crea(FamigliaTreni.Etr521, ("MODULO BETA", "BE.200"), ("PIASTRA PNEUMATICA N", "2/563062")),
            ]);
            File.WriteAllBytes(condiviso, file);

            AmbienteWpfTest.Esegui(() =>
            {
                (string, IDocumento)[] documenti = [(ImcFiorenzaSiteModule.ChiaveNc, new Interventi.DocumentoDiTesto("nc"))];
                ImcFiorenzaSiteModule Avvia()
                {
                    var modulo = new ImcFiorenzaSiteModule(() => Condivisa, () => Desktop, () => documenti, () => new Posta.PostaFinta());
                    Assert.True(modulo.AttivaAsync(new HostCheNaviga(_cartellaSito.FullName, []), CancellationToken.None).IsCompletedSuccessfully);
                    return modulo;
                }

                var modulo = Avvia();
                try
                {
                    var cataloghi = ((ImpostazioniFiorenzaViewModel)modulo.CreaSezioneImpostazioni()!.DataContext).Cataloghi!;
                    AttendiFinoA(() => cataloghi.Righe.All(r => r.HaCatalogo));
                    Assert.All(cataloghi.Righe, r => Assert.Equal("2 apparati", r.Contenuto));
                    Assert.False(cataloghi.HaProblema);

                    var vm = (InterventiViewModel)((InterventiView)modulo.ApriPagina(ImcFiorenzaSiteModule.ChiaveInterventi)!.Contenuto).DataContext;
                    vm.Comincia(Interventi.InterventoDiProva.Crea("1"), "creato");
                    var cabina = vm.Dettaglio!.Lavori[0];
                    vm.Dettaglio.SostituzioneComponente = true;
                    var scelta = cabina.Sostituzioni[0].Scelta;
                    scelta.Pn = "be.2";
                    Assert.True(scelta.SenzaRisultati);
                    scelta.Pn = "al.1";
                    Assert.True(scelta.Conferma());

                    AttendiFinoA(() => vm.Dettaglio.Passi.Any(p => p.Titolo.StartsWith("NC", StringComparison.Ordinal)));
                    vm.Dettaglio.Passi.Single(p => p.Titolo.StartsWith("NC", StringComparison.Ordinal)).Correggi!.Execute(null);
                    var nc = (DocumentoViewModel)((DocumentoView)modulo.ApriPagina(ImcFiorenzaSiteModule.ChiaveNc)!.Contenuto).DataContext;
                    AttendiFinoA(() => nc.Collegato && nc.Pronto && !nc.InCorso);
                    var nellaNc = nc.Apparati!.Righe.Single();
                    Assert.Equal(("SCHEDA ALFA", "AL.100", "Catalogo attivo: ETR 421/522"), (nellaNc.Nome, nellaNc.Pn, nc.Apparati.Catalogo));
                    Assert.Null(nc.ModificheNonSalvate);

                    nellaNc.Nome = "piastra";
                    Assert.True(nellaNc.Conferma());
                    Attendi(nc.GeneraAsync(".pdf"));
                    Assert.False(nc.Errore, nc.Messaggio);
                    AttendiFinoA(() => cabina.Sostituzioni[0].Apparato != "SCHEDA ALFA"); // l'archivio è già scritto, la pagina lo sa con un messaggio in coda
                    Assert.Equal(("PIASTRA PNEUMATICA N", "2/563062"), (cabina.Sostituzioni[0].Apparato, cabina.Sostituzioni[0].Scelta.Pn));
                    Assert.Contains("Componente sostituito: PIASTRA PNEUMATICA N - P/N 2/563062", vm.Dettaglio.Anteprime[0].Tabella[3].Testo);
                    Assert.Empty(vm.Dettaglio.Intervento.Correzioni);
                }
                finally
                {
                    Disattiva(modulo);
                }

                Assert.Equal(file, File.ReadAllBytes(condiviso));
                File.Delete(condiviso);
                modulo = Avvia();
                try
                {
                    var cataloghi = ((ImpostazioniFiorenzaViewModel)modulo.CreaSezioneImpostazioni()!.DataContext).Cataloghi!;
                    Assert.All(cataloghi.Righe, r => Assert.True(r.HaCatalogo)); // subito, prima ancora di guardare su SharePoint
                    var vm = (InterventiViewModel)((InterventiView)modulo.ApriPagina(ImcFiorenzaSiteModule.ChiaveInterventi)!.Contenuto).DataContext;
                    Assert.False(vm.Dettaglio!.Lavori[0].Sostituzioni[0].Scelta.HaErrore);
                }
                finally
                {
                    Disattiva(modulo);
                }
            });
        }

        /// <summary>Una cartella «work» che c'è già si usa così com'è, con in più «Blueprints».</summary>
        [Fact]
        public void Work_GiàPresente_NonToccata()
        {
            Directory.CreateDirectory(Work);
            File.WriteAllText(Path.Combine(Work, "appunti.txt"), "miei");

            AmbienteWpfTest.Esegui(() =>
            {
                var modulo = Attiva();
                Disattiva(modulo); // attende la verifica
            });

            Assert.Equal("miei", File.ReadAllText(Path.Combine(Work, "appunti.txt")));
            Assert.Equal(["appunti.txt", "Blueprints"], Directory.GetFileSystemEntries(Work).Select(Path.GetFileName).Order(StringComparer.OrdinalIgnoreCase));
        }

        /// <summary>
        /// «work» che non si può creare: Fiorenza parte lo stesso, si accende il pallino delle Impostazioni e il motivo va nel log
        /// del sito. Quando torna raggiungibile, il pallino si spegne da sé.
        /// </summary>
        [Fact]
        public void Work_NonRaggiungibile_AvvisoELog_PoiSiSpegne()
        {
            File.WriteAllText(Desktop, "non è una cartella");

            AmbienteWpfTest.Esegui(() =>
            {
                var modulo = Attiva();
                try
                {
                    AttendiFinoA(() => modulo.AvvisiImpostazioni.Any(a => a.Visibile));
                    var avviso = Assert.Single(modulo.AvvisiImpostazioni, a => a.Visibile);
                    Assert.Equal("La cartella work di IMC Fiorenza non è raggiungibile", avviso.Suggerimento);
                    Assert.Contains("La cartella work di IMC Fiorenza non è raggiungibile", File.ReadAllText(LogDelSito));
                    Assert.NotNull(modulo.ApriPagina(ImcFiorenzaSiteModule.ChiavePanoramica));

                    File.Delete(Desktop);
                    modulo.VisibilitaCambiata(inVista: true);
                    AttendiFinoA(() => !avviso.Visibile);
                    Assert.True(Directory.Exists(Work));
                }
                finally
                {
                    Disattiva(modulo);
                }
            });
        }

        /// <summary>La posizione scelta sta nella cartella di Fiorenza, e un'attivazione nuova la ritrova senza più usare il Desktop.</summary>
        [Fact]
        public void Work_PosizioneScelta_RitrovataAllaProssimaAttivazione()
        {
            string dati = Directory.CreateDirectory(Path.Combine(_cartellaSito.FullName, "Dati di prova")).FullName;
            new CartellaWork(_cartellaSito.FullName, () => Desktop, (_, _) => { }).ImpostaCartellaBase(dati);

            AmbienteWpfTest.Esegui(() =>
            {
                var modulo = Attiva();
                var work = ((ImpostazioniFiorenzaViewModel)((FrameworkElement)modulo.CreaSezioneImpostazioni()!).DataContext).Work!;
                Assert.Equal(Path.Combine(dati, "work"), work.CartellaAttiva);
                Disattiva(modulo);
            });

            Assert.True(Directory.Exists(Path.Combine(dati, "work")));
            Assert.False(Directory.Exists(Desktop));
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
