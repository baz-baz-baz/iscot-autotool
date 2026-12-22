using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Windows.Input;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.Condivisi;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.Eventi;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.Profilo;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.RealtimeImc;
using PersonalAutomationTool.Sites.ImcAvMilano.Modules.Home;
using PersonalAutomationTool.Sites.ImcAvMilano.Modules.Verifiche;
using PersonalAutomationTool.Shell.Finestra;
using PersonalAutomationTool.Shell.Infrastruttura;
using PersonalAutomationTool.Shell.Siti;
using PersonalAutomationTool.Sites.ImcAvMilano.Modules.Panoramica;

namespace PersonalAutomationTool.Sites.ImcAvMilano
{
    /// <summary>
    /// Ciò che IMC AV Milano mostra nella cornice della shell: le voci della barra laterale con i loro contatori, le voci
    /// della barra di stato, i pallini di Impostazioni. Legge la HOME (cartelle in sospeso, cartella LOG &amp; DUMP), il
    /// bus di Milano (verifiche, tabulato, profilo) e lo stato dei percorsi Hitachi. È anche il contesto della sezione di
    /// Milano nelle Impostazioni e la sorgente della Panoramica.
    ///
    /// <para>Una per attivazione di Milano, creata e smaltita dal suo modulo. Dal thread UI.</para>
    /// </summary>
    public sealed class CorniceMilano : ViewModelBase, IDisposable
    {
        private readonly List<IDisposable> _sottoscrizioni = [];
        private readonly ProfiloUtenteCorrente _profiloCorrente;
        private readonly Func<bool> _reteConfigurata;
        private readonly Func<DateTime> _adesso;
        private DateTime? _ultimoAggiornamentoVerifiche;
        private string _pagina = string.Empty;
        private bool _smaltita;

        /// <param name="reteConfigurata">Vero se la connessione di «LOG e DUMP in rete» è configurata (un File.Exists).</param>
        /// <param name="orologio">L'orologio del modulo: una volta al minuto turno e tabulato «di oggi».</param>
        /// <param name="adesso">L'ora per il tabulato e per l'ultimo aggiornamento delle verifiche; nei test un'ora fissa.</param>
        internal CorniceMilano(HomeViewModel home, ProfiloUtenteCorrente profilo, EventBus bus, Func<bool> reteConfigurata,
                               StatoPercorsiHitachi percorsiHitachi, OrologioCornice orologio, Func<DateTime>? adesso = null)
        {
            Home = home ?? throw new ArgumentNullException(nameof(home));
            _profiloCorrente = profilo ?? throw new ArgumentNullException(nameof(profilo));
            ArgumentNullException.ThrowIfNull(bus);
            _reteConfigurata = reteConfigurata ?? throw new ArgumentNullException(nameof(reteConfigurata));
            PercorsiHitachi = percorsiHitachi ?? throw new ArgumentNullException(nameof(percorsiHitachi));
            Orologio = orologio ?? throw new ArgumentNullException(nameof(orologio));
            _adesso = adesso ?? (() => DateTime.Now);
            _profilo = _profiloCorrente.Profilo;

            // ── Barra laterale ──
            NuovoIntervento = new VoceNavigazione(TipoVoce.AzionePrincipale, ImcAvMilanoSiteModule.ChiaveNuovoIntervento, "Nuovo intervento",
                "\uE710", "Crea le cartelle LOG e DUMP di un nuovo intervento (Ctrl+N)", "Ctrl N", new KeyGesture(Key.N, ModifierKeys.Control));
            Panoramica = new VoceNavigazione(TipoVoce.Voce, ImcAvMilanoSiteModule.ChiavePanoramica, "Panoramica", "\uE80A",
                "Da fare adesso, interventi in sospeso, treni in cantiere, attività recenti", spazioSopra: 9);
            Interventi = new VoceNavigazione(TipoVoce.Voce, ImcAvMilanoSiteModule.ChiaveInterventi, "Interventi", "\uE8B7",
                "Cartelle in LOG & DUMP: ticket, data, ZIP, invio in rete, eliminazione");
            SchedaFile = new VoceNavigazione(TipoVoce.Sottovoce, ImcAvMilanoSiteModule.ChiaveSchedaFile, "File e PDF",
                suggerimento: "Interventi, scheda File e PDF: rinomina dei PDF (FL, NdL, NC, ND)");
            SchedaEmail = new VoceNavigazione(TipoVoce.Sottovoce, ImcAvMilanoSiteModule.ChiaveSchedaEmail, "Email",
                suggerimento: "Interventi, scheda Email: Chiusura Ticket e scadenze dell'intervento aperto");
            SchedaReport = new VoceNavigazione(TipoVoce.Sottovoce, ImcAvMilanoSiteModule.ChiaveSchedaReport, "Report Excel",
                suggerimento: "Interventi, scheda Report Excel: scrivi, sposta, riporta");
            Verifiche = new VoceNavigazione(TipoVoce.Voce, ImcAvMilanoSiteModule.ChiaveVerifiche, "Verifiche", "\uE9D5",
                "Verifiche aperte, aggiornate in tempo reale", spazioSopra: 3)
            {
                Indicatore = new PuntoStato(LivelloStato.Ok, "Aggiornate in tempo reale"),
                BadgeEvidenziato = true,
            };
            Consegne = new VoceNavigazione(TipoVoce.Voce, ImcAvMilanoSiteModule.ChiaveConsegne, "Passaggio consegne", "\uE8AB",
                "Rapportino di turno per flotta, in PDF e come bozza Outlook");
            _puntoConsegne = new PuntoStato(LivelloStato.Attenzione,
                "I file VERIFICHE sono cambiati: il rapportino potrebbe essere da aggiornare", visibile: false);
            Consegne.Punti.Add(_puntoConsegne);

            Voci =
            [
                NuovoIntervento,
                Panoramica,
                new VoceNavigazione(TipoVoce.Intestazione, "intestazione.lavoro", "LAVORO QUOTIDIANO"),
                Interventi,
                SchedaFile,
                SchedaEmail,
                SchedaReport,
                Verifiche,
                Consegne,
            ];

            // ── Barra di stato ──
            _statoLogDump = new VoceBarraStato(ChiaviShell.Impostazioni, string.Empty, LivelloStato.Spento);
            _statoVerifiche = new VoceBarraStato(ImcAvMilanoSiteModule.ChiaveVerifiche, string.Empty, LivelloStato.Ok,
                "I file Verifiche di ogni flotta sono sorvegliati: le novità arrivano da sole");
            _statoTabulato = new VoceBarraStato(ImcAvMilanoSiteModule.ChiaveVerifiche, string.Empty, LivelloStato.Spento,
                "Tabulato REALTIME IMC in LOG & DUMP: alimenta la colonna TABULATO di VERIFICHE");
            _statoRete = new VoceBarraStato(ChiaviShell.Impostazioni, string.Empty, LivelloStato.Spento, "Connessione per «LOG e DUMP in rete»");
            // Da dove vengono treni e mail: le stesse voci che si leggono in Sviluppo e nelle Impostazioni.
            var condivisi = StatoDatiCondivisi.Predefinito;
            VociBarraStato = [condivisi.Treni.Voce, condivisi.Mail.Voce, _statoLogDump, _statoVerifiche, _statoTabulato, _statoRete];

            // ── Pallini di Impostazioni ──
            _avvisoHitachi = new PuntoStato(LivelloStato.Attenzione, visibile: false);
            _avvisoLogDump = new PuntoStato(LivelloStato.Errore, "La cartella LOG & DUMP non è raggiungibile", visibile: false);
            AvvisiImpostazioni = [_avvisoHitachi, _avvisoLogDump];

            Orologio.PropertyChanged += OnOrologioCambiato;
            Home.CartellaLogDump.PropertyChanged += OnCartellaLogDumpCambiata;
            Home.PendingItems.CollectionChanged += OnInterventiCambiati;
            PercorsiHitachi.PropertyChanged += OnPercorsiHitachiCambiati;

            _sottoscrizioni.Add(bus.Sottoscrivi<ProfiloUtenteCambiato>(e => Profilo = e.Nuovo));
            _sottoscrizioni.Add(bus.Sottoscrivi<VerificheAggiornate>(OnVerificheAggiornate));
            _sottoscrizioni.Add(bus.Sottoscrivi<TabulatoRealtimeImcAggiornato>(_ => AggiornaStatoTabulato()));

            AggiornaContatori();
            AggiornaStatoLogDump();
            AggiornaStatoVerifiche();
            AggiornaStatoTabulato();
            AggiornaStatoRete();
            AggiornaAvvisoHitachi();
            AggiornaTurno();
        }

        public HomeViewModel Home { get; }

        public StatoPercorsiHitachi PercorsiHitachi { get; }

        public OrologioCornice Orologio { get; }

        // ------------------------------------------------------------------
        // Barra laterale
        // ------------------------------------------------------------------

        /// <summary>Le voci di Milano, nell'ordine della barra laterale.</summary>
        public IReadOnlyList<VoceNavigazione> Voci { get; }

        public VoceNavigazione NuovoIntervento { get; }
        public VoceNavigazione Panoramica { get; }
        public VoceNavigazione Interventi { get; }
        public VoceNavigazione SchedaFile { get; }
        public VoceNavigazione SchedaEmail { get; }
        public VoceNavigazione SchedaReport { get; }
        public VoceNavigazione Verifiche { get; }
        public VoceNavigazione Consegne { get; }

        private readonly PuntoStato _puntoConsegne;

        public int InterventiAperti => Home.PendingItems.Count;

        private int _verificheNuove;
        /// <summary>Verifiche aggiunte nei file VERIFICHE da quando l'utente ha guardato la pagina l'ultima volta.</summary>
        public int VerificheNuove
        {
            get => _verificheNuove;
            private set
            {
                if (!SetProperty(ref _verificheNuove, value)) return;
                OnPropertyChanged(nameof(HaVerificheNuove));
                AggiornaContatori();
            }
        }

        public bool HaVerificheNuove => VerificheNuove > 0;

        private bool _consegneDaAggiornare;
        /// <summary>I file VERIFICHE sono cambiati dopo l'ultima visita al Passaggio consegne.</summary>
        public bool ConsegneDaAggiornare
        {
            get => _consegneDaAggiornare;
            private set
            {
                if (!SetProperty(ref _consegneDaAggiornare, value)) return;
                _puntoConsegne.Visibile = value;
            }
        }

        /// <summary>
        /// La pagina a video è cambiata: Verifiche e Passaggio consegne azzerano le loro novità, le sottovoci di Interventi
        /// seguono la scheda aperta, e lo stato della rete si rilegge (può essere cambiato in Impostazioni).
        /// </summary>
        public void PaginaMostrata(string chiave)
        {
            _pagina = chiave ?? string.Empty;
            if (_pagina == ImcAvMilanoSiteModule.ChiaveVerifiche) VerificheNuove = 0;
            if (_pagina == ImcAvMilanoSiteModule.ChiaveConsegne) ConsegneDaAggiornare = false;
            SincronizzaSottovoci();
            AggiornaStatoRete();
        }

        /// <summary>
        /// Le sottovoci di Interventi sono accese solo sulla pagina Interventi, quella della scheda aperta: la voce Interventi
        /// e la sottovoce restano evidenziate insieme. "Archivio e rete" non ha sottovoce.
        /// </summary>
        public void SincronizzaSottovoci()
        {
            bool suInterventi = ImcAvMilanoSiteModule.PaginaDiInterventi(_pagina);
            var scheda = Home.SchedaAttiva;
            SchedaFile.Selezionata = suInterventi && scheda == SchedaIntervento.File;
            SchedaEmail.Selezionata = suInterventi && scheda == SchedaIntervento.Email;
            SchedaReport.Selezionata = suInterventi && scheda == SchedaIntervento.Report;
        }

        private void OnVerificheAggiornate(VerificheAggiornate evento)
        {
            _ultimoAggiornamentoVerifiche = _adesso();
            AggiornaStatoVerifiche();

            // Solo le variazioni vere (non la prima lettura all'avvio): le stesse che fanno partire la notifica.
            if (evento.DaNotificare is not { } variazioni) return;

            if (_pagina != ImcAvMilanoSiteModule.ChiaveVerifiche && variazioni.TotaleAggiunte > 0)
                VerificheNuove += variazioni.TotaleAggiunte;
            if (_pagina != ImcAvMilanoSiteModule.ChiaveConsegne)
                ConsegneDaAggiornare = true;
        }

        private void OnInterventiCambiati(object? sender, NotifyCollectionChangedEventArgs e)
        {
            OnPropertyChanged(nameof(InterventiAperti));
            AggiornaContatori();
        }

        private void AggiornaContatori()
        {
            Interventi.Badge = InterventiAperti.ToString(CultureInfo.InvariantCulture);
            Verifiche.Badge = VerificheNuove > 0 ? $"{VerificheNuove.ToString(CultureInfo.InvariantCulture)} nuove" : null;
        }

        // ------------------------------------------------------------------
        // Profilo e turno (per la Panoramica)
        // ------------------------------------------------------------------

        private ProfiloUtente _profilo;
        public ProfiloUtente Profilo
        {
            get => _profilo;
            private set => SetProperty(ref _profilo, value);
        }

        private string _turnoInCorso = string.Empty;
        public string TurnoInCorso
        {
            get => _turnoInCorso;
            private set => SetProperty(ref _turnoInCorso, value);
        }

        private void AggiornaTurno() =>
            TurnoInCorso = SitoImcAvMilano.Descrittore.DescriviTurno(TimeOnly.FromDateTime(Orologio.Adesso));

        // ------------------------------------------------------------------
        // Barra di stato
        // ------------------------------------------------------------------

        public IReadOnlyList<VoceBarraStato> VociBarraStato { get; }

        private readonly VoceBarraStato _statoLogDump;
        private readonly VoceBarraStato _statoVerifiche;
        private readonly VoceBarraStato _statoTabulato;
        private readonly VoceBarraStato _statoRete;

        private string _testoRete = string.Empty;
        /// <summary>Anche nella card «Connessione di rete» delle Impostazioni di Milano.</summary>
        public string TestoRete
        {
            get => _testoRete;
            private set => SetProperty(ref _testoRete, value);
        }

        private LivelloStato _livelloRete;
        public LivelloStato LivelloRete
        {
            get => _livelloRete;
            private set => SetProperty(ref _livelloRete, value);
        }

        private void AggiornaStatoLogDump()
        {
            bool nonRaggiungibile = Home.CartellaLogDump.NonRaggiungibile;
            _statoLogDump.Testo = nonRaggiungibile ? "LOG & DUMP non raggiungibile" : "LOG & DUMP sorvegliata";
            _statoLogDump.Livello = nonRaggiungibile ? LivelloStato.Errore : LivelloStato.Ok;
            _statoLogDump.Suggerimento = Home.CartellaLogDump.CartellaAttiva;
            _avvisoLogDump.Visibile = nonRaggiungibile;
        }

        private void AggiornaStatoVerifiche() =>
            _statoVerifiche.Testo = _ultimoAggiornamentoVerifiche is { } quando
                ? $"Verifiche in tempo reale · agg. {quando.ToString("HH:mm", CultureInfo.InvariantCulture)}"
                : "Verifiche in tempo reale";

        private void AggiornaStatoTabulato()
        {
            var (testo, livello) = DescriviTabulato(StatoRealtimeImc.Predefinito.Ultimo?.UltimaModificaFile, _adesso());
            _statoTabulato.Testo = testo;
            _statoTabulato.Livello = livello;
        }

        /// <summary>Lo stato della rete non ha un watcher: si rilegge a ogni cambio di pagina e quando la finestra torna attiva.</summary>
        public void AggiornaStatoRete()
        {
            if (_smaltita) return;

            bool configurata;
            try { configurata = _reteConfigurata(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { configurata = false; }

            TestoRete = configurata ? "Rete configurata" : "Rete non configurata";
            LivelloRete = configurata ? LivelloStato.Ok : LivelloStato.Spento;
            _statoRete.Testo = TestoRete;
            _statoRete.Livello = LivelloRete;
        }

        internal static (string Testo, LivelloStato Livello) DescriviTabulato(DateTime? ultimaModifica, DateTime adesso)
        {
            if (ultimaModifica is not { } quando) return ("Tabulato REALTIME assente", LivelloStato.Spento);

            return quando.Date == adesso.Date
                ? ($"Tabulato REALTIME · oggi {quando.ToString("HH:mm", CultureInfo.InvariantCulture)}", LivelloStato.Ok)
                : ($"Tabulato REALTIME · del {quando.ToString("dd/MM", CultureInfo.InvariantCulture)}", LivelloStato.Attenzione);
        }

        // ------------------------------------------------------------------
        // Pallini di Impostazioni
        // ------------------------------------------------------------------

        public IReadOnlyList<PuntoStato> AvvisiImpostazioni { get; }

        private readonly PuntoStato _avvisoHitachi;
        private readonly PuntoStato _avvisoLogDump;

        private void AggiornaAvvisoHitachi()
        {
            _avvisoHitachi.Livello = PercorsiHitachi.HaErrori ? LivelloStato.Errore : LivelloStato.Attenzione;
            _avvisoHitachi.Suggerimento = PercorsiHitachi.Riepilogo;
            _avvisoHitachi.Visibile = PercorsiHitachi.HaProblemi;
        }

        // ------------------------------------------------------------------

        private void OnOrologioCambiato(object? sender, PropertyChangedEventArgs e)
        {
            // Una volta al minuto: il momento giusto per il turno e per il passaggio della mezzanotte del tabulato
            // ("oggi" → "del gg/MM").
            if (e.PropertyName == nameof(OrologioCornice.Ora))
            {
                AggiornaTurno();
                AggiornaStatoTabulato();
            }
        }

        private void OnCartellaLogDumpCambiata(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName is nameof(CartellaLogDumpViewModel.NonRaggiungibile) or nameof(CartellaLogDumpViewModel.CartellaAttiva) or null)
                AggiornaStatoLogDump();
        }

        private void OnPercorsiHitachiCambiati(object? sender, PropertyChangedEventArgs e) => AggiornaAvvisoHitachi();

        public void Dispose()
        {
            if (_smaltita) return;
            _smaltita = true;

            Orologio.PropertyChanged -= OnOrologioCambiato;
            Home.CartellaLogDump.PropertyChanged -= OnCartellaLogDumpCambiata;
            Home.PendingItems.CollectionChanged -= OnInterventiCambiati;
            PercorsiHitachi.PropertyChanged -= OnPercorsiHitachiCambiati;
            foreach (var sottoscrizione in _sottoscrizioni) sottoscrizione.Dispose();
            _sottoscrizioni.Clear();
        }
    }
}
