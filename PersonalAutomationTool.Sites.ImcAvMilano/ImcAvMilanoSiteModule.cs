using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using PersonalAutomationTool.Sites.ImcAvMilano.Core;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.Eventi;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.Percorsi;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.Profilo;
using PersonalAutomationTool.Sites.ImcAvMilano.Modules.Cartelle;
using PersonalAutomationTool.Sites.ImcAvMilano.Modules.Database;
using PersonalAutomationTool.Sites.ImcAvMilano.Modules.Email;
using PersonalAutomationTool.Sites.ImcAvMilano.Modules.Home;
using PersonalAutomationTool.Sites.ImcAvMilano.Modules.Home.Rete;
using PersonalAutomationTool.Sites.ImcAvMilano.Modules.Panoramica;
using PersonalAutomationTool.Sites.ImcAvMilano.Modules.PassaggioConsegne;
using PersonalAutomationTool.Sites.ImcAvMilano.Modules.Sviluppo;
using PersonalAutomationTool.Sites.ImcAvMilano.Modules.Verifiche;
using PersonalAutomationTool.Shell.Finestra;
using PersonalAutomationTool.Shell.Infrastruttura;
using PersonalAutomationTool.Shell.Notifiche;
using PersonalAutomationTool.Shell.Siti;

namespace PersonalAutomationTool.Sites.ImcAvMilano
{
    /// <summary>
    /// Il modulo di IMC AV Milano (AUDIT_SITI.md §7.3): le pagine di sempre (Panoramica, Interventi, Verifiche, Passaggio
    /// consegne, Nuovo intervento), la sezione delle Impostazioni, la pagina Sviluppo con la sua password, i servizi in
    /// background (LOG &amp; DUMP, tabulato REALTIME IMC, Outlook, VERIFICHE, database) e le notifiche di Milano.
    ///
    /// <para>
    /// <b>Un oggetto per attivazione</b> (<see cref="ISiteModule"/>): pagine, cornice, sottoscrizioni e servizi nascono in
    /// <see cref="AttivaAsync"/> e muoiono in <see cref="DisattivaAsync"/>. Tornando a Milano la shell crea un modulo nuovo, e
    /// le pagine si ricostruiscono rileggendo i dati.
    /// </para>
    /// </summary>
    public sealed class ImcAvMilanoSiteModule : ISiteModule
    {
        public const string ChiaveNuovoIntervento = "nuovo";
        public const string ChiavePanoramica = "panoramica";
        public const string ChiaveInterventi = "interventi";
        public const string ChiaveSchedaFile = "interventi.file";
        public const string ChiaveSchedaEmail = "interventi.email";
        public const string ChiaveSchedaReport = "interventi.report";
        public const string ChiaveVerifiche = "verifiche";
        public const string ChiaveConsegne = "consegne";

        private readonly List<IDisposable> _sottoscrizioni = [];
        private readonly SbloccoSviluppo _sviluppo = new();

        private ISiteHost? _host;
        private CacheViste? _viste;
        private OrologioCornice? _orologio;
        private CorniceMilano? _cornice;
        private PanoramicaViewModel? _panoramica;
        private ProfiloMilano? _profilo;
        private ContestoServizi? _servizi;
        private Task _avvioServizi = Task.CompletedTask;
        private Window? _finestraAscoltata;
        private IDisposable? _contestoLog;
        private bool _disattivato;

        public SiteDescriptor Descrittore => SitoImcAvMilano.Descrittore;

        /// <summary>Vero per le pagine che mostrano Interventi (la voce e le sue sottovoci).</summary>
        public static bool PaginaDiInterventi(string? chiave) =>
            chiave is ChiaveInterventi or ChiaveSchedaFile or ChiaveSchedaEmail or ChiaveSchedaReport;

        // ------------------------------------------------------------------
        // Ciclo di vita
        // ------------------------------------------------------------------

        public Task AttivaAsync(ISiteHost host, CancellationToken annullamento)
        {
            ArgumentNullException.ThrowIfNull(host);
            ObjectDisposedException.ThrowIf(_disattivato, this);
            annullamento.ThrowIfCancellationRequested();

            // Per primo il log delle anomalie di Milano, nella cartella del sito (AUDIT_SITI.md §8, Z4).
            var anomalie = AnomalieMilano.Attiva(host.CartellaSito);

            // Prima di qualunque pagina o servizio: database del sito pronti (seed e tabelle master) e cartella LOG & DUMP.
            AppConfig.Initialize();

            var bus = BusApplicazione.Predefinito;
            _host = host;
            NotificheMilano.Imposta(host);

            // Rubrica e destinatari predefiniti dalla cartella SharePoint condivisa (§6.1-sexagies-quinquies): in background,
            // mai bloccante. Senza rete Milano usa i dati già presenti sul PC.
            DatiCondivisiSharePoint.AvviaAggiornamento();

            // Una migrazione rimasta a metà all'avvio (AUDIT_SITI.md §7.7): Milano lavora con i file dove sono, e lo dice.
            if (PercorsiMilano.FileRimastiInRadice.Count is int rimasti and > 0)
            {
                host.Notifica("Dati di Milano non ancora spostati",
                    (rimasti == 1 ? "Un file non è stato copiato" : $"{rimasti} file non sono stati copiati") +
                    " nella cartella di IMC AV Milano: per ora si usano dove sono, e al prossimo avvio si riprova. I dettagli sono in crash.log.",
                    IconeNotifica.Avviso, TonoNotifica.Attenzione);
            }

            // In crash.log, finché Milano è attivo: la cartella LOG & DUMP, letta senza toccare il disco.
            _contestoLog = CrashReporter.AggiungiContesto("LOG & DUMP", () => LogDumpPathManager.Corrente?.CartellaLogDump);

            _profilo = new ProfiloMilano(ProfiloUtenteCorrente.Predefinito, bus);
            _orologio = new OrologioCornice();
            _orologio.ImpostaInVista(host.FinestraInVista);

            // La cornice mostra dati della HOME (cartelle in sospeso, cartella LOG & DUMP): parte dalla stessa istanza della
            // vista in cache, che diventa la pagina Interventi.
            _viste = new CacheViste();
            var home = _viste.Ottieni<HomeView>();
            var homeVm = (HomeViewModel)home.DataContext;
            home.NuovoInterventoRichiesto += Home_NuovoInterventoRichiesto;
            homeVm.PropertyChanged += Home_PropertyChanged;

            _cornice = new CorniceMilano(homeVm, ProfiloUtenteCorrente.Predefinito, bus,
                () => ConfigurazioneReteStore.Predefinito().Esiste, StatoPercorsiHitachi.Predefinito, _orologio);

            // La Panoramica legge ciò che cornice, HOME e VERIFICHE sanno già; i suoi pulsanti navigano da qui.
            _panoramica = PanoramicaViewModel.Crea(_cornice);
            _panoramica.Richiesta += Panoramica_Richiesta;

            // Le notifiche di Milano: variazioni dei file VERIFICHE, treni con verifiche entrati in cantiere, nuovo Realtime.
            _sottoscrizioni.Add(bus.Sottoscrivi<VerificheAggiornate>(OnVerificheAggiornate));
            _sottoscrizioni.Add(bus.Sottoscrivi<TreniConVerificheEntrati>(OnTreniEntrati));
            _sottoscrizioni.Add(bus.Sottoscrivi<VerificaRealtimeOutlookConclusa>(OnRealtimeScaricato));

            // Al ritorno da un dialog (impostazioni di rete) o da un altro programma: lo stato della rete non ha un watcher,
            // si rilegge qui (un File.Exists nella cartella di Milano).
            if (Application.Current?.MainWindow is { } finestra)
            {
                _finestraAscoltata = finestra;
                finestra.Activated += Finestra_Activated;
            }

            // I servizi partono in background: la finestra mostra subito Milano, i watcher arrivano un istante dopo.
            _servizi = new ContestoServizi(SitoImcAvMilano.Descrittore.Nome, contesto => ServiziMilano.Crea(contesto, bus, host), anomalie);
            OperazioniMilano.Imposta(_servizi);
            _avvioServizi = _servizi.AttivaAsync();
            return Task.CompletedTask;
        }

        public async Task DisattivaAsync()
        {
            if (_disattivato) return;
            _disattivato = true;

            // Prima i servizi (watcher, timer, Outlook): da qui in poi nessun evento di Milano arriva più a pagine o notifiche.
            OperazioniMilano.Imposta(null);
            if (_servizi is { } servizi)
            {
                try
                {
                    await _avvioServizi;
                }
                catch (Exception ex)
                {
                    AnomalieMilano.Registra("IMC AV Milano: avvio dei servizi non concluso", ex);
                }
                await servizi.SospendiAsync();
            }
            _servizi = null;

            NotificheMilano.Imposta(null);
            foreach (var sottoscrizione in _sottoscrizioni) sottoscrizione.Dispose();
            _sottoscrizioni.Clear();

            if (_finestraAscoltata is { } finestra) finestra.Activated -= Finestra_Activated;
            _finestraAscoltata = null;

            _sviluppo.Blocca();

            if (_panoramica is { } panoramica)
            {
                panoramica.Richiesta -= Panoramica_Richiesta;
                panoramica.Dispose();
            }
            _panoramica = null;

            if (_viste is { } viste)
            {
                if (viste.Trova<HomeView>() is { } home)
                {
                    home.NuovoInterventoRichiesto -= Home_NuovoInterventoRichiesto;
                    if (home.DataContext is HomeViewModel homeVm) homeVm.PropertyChanged -= Home_PropertyChanged;
                }
                if (viste.Trova<PanoramicaView>() is { } vistaPanoramica) vistaPanoramica.DataContext = null;
                viste.Dispose();
            }
            _viste = null;

            _cornice?.Dispose();
            _cornice = null;
            _orologio?.Dispose();
            _orologio = null;
            _contestoLog?.Dispose();
            _contestoLog = null;
            _profilo?.Dispose();
            _host = null;

            // Ultimo passo: di Milano in memoria non resta nulla mentre è attivo un altro sito (AUDIT_SITI.md §8, Z6).
            StatoMilano.Azzera();
        }

        public async ValueTask DisposeAsync() => await DisattivaAsync();

        // ------------------------------------------------------------------
        // Cornice
        // ------------------------------------------------------------------

        public IReadOnlyList<VoceNavigazione> VociNavigazione => _cornice?.Voci ?? [];

        public string VoceIniziale => ChiavePanoramica;

        public IReadOnlyList<VoceBarraStato> VociBarraStato => _cornice?.VociBarraStato ?? [];

        public IReadOnlyList<PuntoStato> AvvisiImpostazioni => _cornice?.AvvisiImpostazioni ?? [];

        /// <summary>Le verifiche nuove non ancora guardate: anche nel suggerimento dell'icona accanto all'orologio.</summary>
        public int ContatoreBadge => _cornice?.VerificheNuove ?? 0;

        public IProfiloSito Profilo => (IProfiloSito?)_profilo ?? throw new InvalidOperationException("IMC AV Milano non è attivo.");

        public ISbloccoSviluppo Sviluppo => _sviluppo;

        public string? LavoroInBackground => "sorvegliare LOG & DUMP e le verifiche";

        public string? AvvisoUscita => "Smetterà di sorvegliare LOG & DUMP e le verifiche finché non verrà riaperto.";

        public string? OperazioneInCorso => _servizi?.OperazioneInCorso;

        public string SegnapostoRicerca => "Cerca treno, ticket, loco o azione…";

        public string? ModificheNonSalvate() => _viste?.Trova<SviluppoView>()?.ModificheNonSalvate();

        public void VisibilitaCambiata(bool inVista)
        {
            _orologio?.ImpostaInVista(inVista);

            // HOME e VERIFICHE fermano ciò che è solo visivo (orologio, animazioni) quando nessuno le guarda.
            BusApplicazione.Predefinito.Pubblica(new VisibilitaApplicazioneCambiata(inVista));
            if (inVista) _cornice?.AggiornaStatoRete();
        }

        // ------------------------------------------------------------------
        // Pagine
        // ------------------------------------------------------------------

        public PaginaSito? ApriPagina(string chiave)
        {
            if (_viste is not { } viste || _cornice is not { } cornice) return null;

            switch (chiave)
            {
                case ChiavePanoramica:
                    // Il contesto si imposta prima di mostrarla: la vista dice al ViewModel quando è a video.
                    var panoramica = viste.Ottieni<PanoramicaView>();
                    panoramica.DataContext ??= _panoramica;
                    return new PaginaSito(panoramica, "Panoramica", VoceEvidenziata: ChiavePanoramica);

                case ChiaveNuovoIntervento:
                    // Il vecchio modulo CARTELLE: un'azione, non una voce del gruppo, quindi nessuna voce resta evidenziata.
                    return new PaginaSito(viste.Ottieni<CartelleView>(), "Nuovo intervento", "Interventi");

                case ChiaveInterventi:
                    return new PaginaSito(viste.Ottieni<HomeView>(), "Interventi", VoceEvidenziata: ChiaveInterventi);

                case ChiaveSchedaFile or ChiaveSchedaEmail or ChiaveSchedaReport:
                    cornice.Home.SchedaAttiva = chiave switch
                    {
                        ChiaveSchedaFile => SchedaIntervento.File,
                        ChiaveSchedaEmail => SchedaIntervento.Email,
                        _ => SchedaIntervento.Report,
                    };
                    return new PaginaSito(viste.Ottieni<HomeView>(), "Interventi", VoceEvidenziata: ChiaveInterventi);

                case ChiaveVerifiche:
                    return new PaginaSito(viste.Ottieni<VerificheView>(), "Verifiche", VoceEvidenziata: ChiaveVerifiche);

                case ChiaveConsegne:
                    return new PaginaSito(viste.Ottieni<PassaggioConsegneView>(), "Passaggio consegne", VoceEvidenziata: ChiaveConsegne);

                default:
                    return null;
            }
        }

        public void PaginaMostrata(string chiave)
        {
            _cornice?.PaginaMostrata(chiave);
            _host?.StatoCambiato();
        }

        /// <summary>SVILUPPO: bloccata finché non si scrive la password di Milano; DESTINATARI MAIL e DATABASE di Milano.</summary>
        public FrameworkElement CreaPaginaSviluppo()
        {
            var viste = _viste ?? throw new InvalidOperationException("IMC AV Milano non è attivo.");
            var vista = viste.Ottieni<SviluppoView>();
            vista.DataContext ??= _sviluppo;
            return vista;
        }

        /// <summary>Cartella LOG &amp; DUMP, connessione di rete e percorsi Hitachi: una vista nuova a ogni apertura.</summary>
        public FrameworkElement? CreaSezioneImpostazioni() =>
            _cornice is { } cornice ? new ImpostazioniMilanoView { DataContext = cornice } : null;

        private void Naviga(string chiave) => _host?.Naviga(chiave);

        private static string ChiaveDiScheda(SchedaIntervento? scheda) => scheda switch
        {
            SchedaIntervento.File => ChiaveSchedaFile,
            SchedaIntervento.Email => ChiaveSchedaEmail,
            SchedaIntervento.Report => ChiaveSchedaReport,
            _ => ChiaveInterventi,
        };

        /// <summary>Un intervento, dalla Panoramica, dalla ricerca o da una notifica. Falso se la cartella non c'è più.</summary>
        private bool ApriIntervento(string percorso, SchedaIntervento? scheda = null)
        {
            Naviga(ChiaveDiScheda(scheda));
            return _cornice?.Home.ApriIntervento(percorso, scheda) ?? false;
        }

        private void Home_NuovoInterventoRichiesto(object? sender, EventArgs e) => Naviga(ChiaveNuovoIntervento);

        private void Home_PropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            // Le sottovoci di Interventi seguono la scheda aperta del dettaglio.
            if (e.PropertyName == nameof(HomeViewModel.SchedaAttiva)) _cornice?.SincronizzaSottovoci();
        }

        private void Finestra_Activated(object? sender, EventArgs e) => _cornice?.AggiornaStatoRete();

        /// <summary>Un pulsante della Panoramica: la stessa pagina che si aprirebbe dalla barra laterale.</summary>
        private void Panoramica_Richiesta(object? sender, RichiestaPanoramica richiesta)
        {
            switch (richiesta.Azione)
            {
                case AzionePanoramica.Interventi:
                    Naviga(ChiaveInterventi);
                    break;
                case AzionePanoramica.ApriIntervento:
                    if (richiesta.Argomento is { } percorso) ApriIntervento(percorso);
                    else Naviga(ChiaveInterventi);
                    break;
                case AzionePanoramica.NuovoIntervento:
                    Naviga(ChiaveNuovoIntervento);
                    break;
                case AzionePanoramica.Verifiche:
                    Naviga(ChiaveVerifiche);
                    break;
                case AzionePanoramica.PassaggioConsegne:
                    Naviga(ChiaveConsegne);
                    break;
                case AzionePanoramica.Impostazioni:
                    Naviga(ChiaviShell.Impostazioni);
                    break;
                case AzionePanoramica.Profilo:
                    Naviga(ChiaviShell.Profilo);
                    break;
            }
        }

        // ------------------------------------------------------------------
        // Notifiche
        // ------------------------------------------------------------------

        /// <summary>
        /// Variazioni reali nei file VERIFICHE: notifica cliccabile (il contesto ricorda che cosa aprire) e lampeggio del
        /// pulsante in barra delle applicazioni finché l'utente non porta l'applicazione in primo piano.
        /// </summary>
        private void OnVerificheAggiornate(VerificheAggiornate evento)
        {
            if (evento.DaNotificare is not { } variazioni) return;
            _host?.Notifica(variazioni.Titolo, variazioni.Testo, NotificheMilano.IconaVerifiche, TonoNotifica.Primario, variazioni);
            _host?.SegnalaInBarra();
            _host?.StatoCambiato();
        }

        /// <summary>Treni con verifiche aperte appena entrati in cantiere secondo il tabulato (§6.1-quinquagies-octies).</summary>
        private void OnTreniEntrati(TreniConVerificheEntrati evento)
        {
            _host?.Notifica(evento.Titolo, evento.Testo, NotificheMilano.IconaTreno, TonoNotifica.Info, evento);
            _host?.SegnalaInBarra();
        }

        /// <summary>Nuovo Realtime scaricato da Outlook: notifica discreta, senza lampeggio in barra.</summary>
        private void OnRealtimeScaricato(VerificaRealtimeOutlookConclusa evento)
        {
            if (evento.Esito.NuovaVersione)
                _host?.Notifica("Realtime aggiornato", evento.Esito.Messaggio, IconeNotifica.Aggiorna, TonoNotifica.Neutro, evento);
        }

        /// <summary>
        /// Il punto di Milano di una notifica: VERIFICHE con lo scorrimento fino alle variazioni, VERIFICHE e basta per i
        /// treni entrati e il tabulato, Interventi (e l'intervento) per l'invio in rete.
        /// </summary>
        public void GestisciClicNotifica(object? contesto)
        {
            switch (contesto)
            {
                case VerificheVariazioni:
                    Naviga(ChiaveVerifiche);
                    _viste?.Trova<VerificheView>()?.MostraVariazioni();
                    break;
                case TreniConVerificheEntrati or VerificaRealtimeOutlookConclusa:
                    Naviga(ChiaveVerifiche);
                    break;
                case DestinazioneNotifica { Sezione: ChiaveInterventi } destinazione:
                    if (destinazione.Percorso is { } percorso) ApriIntervento(percorso);
                    else Naviga(ChiaveInterventi);
                    break;
            }
        }

        // ------------------------------------------------------------------
        // Ricerca rapida
        // ------------------------------------------------------------------

        /// <summary>
        /// Le pagine, le azioni di Milano, gli interventi aperti e le azioni rapide su di essi (Chiusura Ticket, PDF da
        /// rinominare) sulla scheda giusta: rinominare resta un clic dell'utente, dopo aver visto i nuovi nomi.
        /// </summary>
        public IEnumerable<VoceRicerca> VociRicerca()
        {
            // In maiuscolo come le intestazioni della barra laterale: WPF non ha un text-transform.
            const string VaiA = "VAI A", Azioni = "AZIONI", Interventi = "INTERVENTI", Rapide = "AZIONI RAPIDE";

            if (_cornice is not { } cornice) yield break;
            var home = cornice.Home;

            yield return new VoceRicerca(VaiA, "Panoramica", "\uE80F", () => Naviga(ChiavePanoramica));
            yield return new VoceRicerca(VaiA, "Interventi", "\uE8B7", () => Naviga(ChiaveInterventi));
            yield return new VoceRicerca(VaiA, "Verifiche", "\uE9D5", () => Naviga(ChiaveVerifiche));
            yield return new VoceRicerca(VaiA, "Passaggio consegne", "\uE8AB", () => Naviga(ChiaveConsegne));
            yield return new VoceRicerca(VaiA, "Impostazioni", "\uE713", () => Naviga(ChiaviShell.Impostazioni));
            yield return new VoceRicerca(VaiA, "Sviluppo (protetto)", "\uE72E", () => Naviga(ChiaviShell.Sviluppo));

            yield return new VoceRicerca(Azioni, "Nuovo intervento – crea cartelle LOG e DUMP", "\uE8F4", () => Naviga(ChiaveNuovoIntervento), Scorciatoia: "Ctrl N");
            yield return new VoceRicerca(Azioni, "Verifica percorsi Hitachi", "\uE83D", () => Esegui(home.VerificaPercorsiCommand));
            yield return new VoceRicerca(Azioni, "Impostazioni connessione di rete", "\uE968", () => Esegui(home.ImpostazioniReteCommand));
            yield return new VoceRicerca(Azioni, "Annulla ultima rinomina", "\uE7A7", () => Esegui(home.AnnullaRinominaCommand));

            var aperti = home.PendingItems.ToList();
            foreach (var voce in aperti)
            {
                string percorso = voce.Percorso;
                yield return new VoceRicerca(Interventi, voce.TipoTreno, "\uE8B7", () => ApriIntervento(percorso), voce.Riassunto);
            }

            foreach (var voce in aperti)
            {
                string percorso = voce.Percorso;
                if (FlotteEmail.DaCartella(voce.TipoTreno) is not null)
                {
                    yield return new VoceRicerca(Rapide, $"Chiusura Ticket · {voce.TipoTreno}", "\uE715", () =>
                    {
                        if (ApriIntervento(percorso, SchedaIntervento.Email)) Esegui(home.Dettaglio.ChiusuraTicketCommand);
                    });
                }
                if (voce.Passi.Any(p => p.Scheda == SchedaIntervento.File && !p.Fatto && p.Dettaglio.EndsWith("da rinominare", StringComparison.Ordinal)))
                {
                    yield return new VoceRicerca(Rapide, $"PDF da rinominare · {voce.TipoTreno}", "\uE8AC", () => ApriIntervento(percorso, SchedaIntervento.File));
                }
            }
        }

        private static void Esegui(ICommand comando)
        {
            if (comando.CanExecute(null)) comando.Execute(null);
        }
    }
}
