using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;
using System.Windows.Threading;
using PersonalAutomationTool.Sites.ImcAvMilano.Core;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.Attivita;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.Eventi;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.Profilo;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.RealtimeImc;
using PersonalAutomationTool.Sites.ImcAvMilano.Modules.Home.Rete;
using PersonalAutomationTool.Sites.ImcAvMilano.Modules.Verifiche;
using PersonalAutomationTool.Sites.ImcAvMilano.Modules.Home;
using PersonalAutomationTool.Shell.Infrastruttura;
using PersonalAutomationTool.Shell.Siti;
using PersonalAutomationTool.Sites.ImcAvMilano;

namespace PersonalAutomationTool.Sites.ImcAvMilano.Modules.Panoramica
{
    /// <summary>Un pulsante della Panoramica chiede di andare altrove: lo esegue <c>MainWindow</c>.</summary>
    public sealed class RichiestaPanoramica(AzionePanoramica azione, string? argomento) : EventArgs
    {
        public AzionePanoramica Azione { get; } = azione;
        public string? Argomento { get; } = argomento;
    }

    /// <summary>Una riga di "Interventi in sospeso".</summary>
    /// <param name="Avanzamento">"3/5"; vuoto finché la cartella non è stata letta.</param>
    /// <param name="Suggerimento">Ogni passo con il suo stato, per il suggerimento delle tacche.</param>
    public sealed record RigaInterventoPanoramica(string Nome, string Percorso, string Ticket, string Eta, Tono TonoEta,
        IReadOnlyList<PassoIntervento> Passi, string Avanzamento, string ProssimoPasso, bool Completo, string Suggerimento);

    /// <summary>Una riga di "Attività recenti".</summary>
    public sealed record VoceAttivita(string Ora, string Icona, string Testo, string Oggetto)
    {
        /// <summary>Lo spazio fra testo e oggetto, solo se l'oggetto c'è.</summary>
        public string Separatore => Oggetto.Length > 0 ? " " : string.Empty;
    }

    /// <summary>
    /// Da dove la Panoramica legge i dati: funzioni sui ViewModel e sui servizi che esistono già (sul thread UI), più le
    /// due letture su disco (fuori dal thread UI). Nei test, valori finti.
    /// </summary>
    internal sealed class SorgentePanoramica
    {
        public required Func<DateTime> Adesso { get; init; }
        public required Func<ProfiloUtente> Profilo { get; init; }
        public required Func<string> Turno { get; init; }
        public required Func<bool> LogDumpNonRaggiungibile { get; init; }
        /// <summary>Le cartelle madri in sospeso, come le mostra "Interventi" (senza avanzamento).</summary>
        public required Func<IReadOnlyList<InterventoInSospeso>> Interventi { get; init; }
        public required Func<IReadOnlyList<VerificaAperta>> Verifiche { get; init; }
        public required Func<int> VerificheNuove { get; init; }
        public required Func<bool> ConsegneDaAggiornare { get; init; }
        public required Func<TabulatoRealtimeImc?> Tabulato { get; init; }
        public required Func<bool> ReteConfigurata { get; init; }
        /// <summary>Su disco, fuori dal thread UI: il contenuto di una cartella madre.</summary>
        public required Func<string, ContenutoCartellaMadre?> LeggiCartella { get; init; }
        /// <summary>Su disco, fuori dal thread UI: gli .zip che il registro degli invii dà come presenti sul server.</summary>
        public required Func<IReadOnlySet<string>> ZipSulServer { get; init; }
    }

    /// <summary>
    /// PANORAMICA (redesign UI, §6.1-sexagies-septies di PROJECT_MEMORY.md): la pagina d'apertura. Raccoglie ciò che gli
    /// altri moduli sanno già — cartelle di LOG &amp; DUMP, verifiche, tabulato REALTIME, profilo, rete — e lo mette in
    /// ordine di urgenza. Non scrive nulla e non aggiunge sorgenti di dati: le uniche letture proprie sono i nomi dei file
    /// nelle cartelle madri e il registro degli invii, per l'avanzamento degli interventi.
    ///
    /// <para>
    /// <b>Lavora solo se la pagina è in vista</b> (<see cref="InVista"/>, impostata dalla vista). Gli eventi che arrivano
    /// mentre non lo è segnano soltanto che c'è da ricalcolare; il conto si fa una volta, quando la pagina torna a video.
    /// Nessun timer: l'orologio è quello della cornice.
    /// </para>
    /// </summary>
    public sealed class PanoramicaViewModel : ViewModelBase, IDisposable
    {
        private readonly SorgentePanoramica _sorgente;
        private readonly RegistroAttivita _registro;
        private readonly Action<Action> _pianifica;
        private readonly Func<Action, Task> _sfondo;
        private readonly List<IDisposable> _sottoscrizioni = [];
        private readonly List<Action> _rilasci = [];

        private Dictionary<string, AvanzamentoIntervento?> _avanzamenti = new(StringComparer.OrdinalIgnoreCase);
        private bool _daAggiornare = true;
        private bool _cartelleDaRileggere = true;
        private bool _pianificato;
        private bool _inCorso;

        /// <param name="pianifica">Come rimandare il ricalcolo a dopo gli altri gestori (dispatcher, priorità Background).</param>
        /// <param name="sfondo">Come eseguire la lettura delle cartelle fuori dal thread UI.</param>
        internal PanoramicaViewModel(SorgentePanoramica sorgente, RegistroAttivita registro, EventBus bus,
            Action<Action> pianifica, Func<Action, Task> sfondo)
        {
            _sorgente = sorgente;
            _registro = registro;
            _pianifica = pianifica;
            _sfondo = sfondo;

            VaiCommand = new RelayCommand(p =>
            {
                if (p is string testo && Enum.TryParse(testo, out AzionePanoramica azione)) Chiedi(azione, null);
            });
            EseguiVoceCommand = new RelayCommand(p =>
            {
                if (p is VoceDaFare voce) Chiedi(voce.Azione, voce.Argomento);
            });
            ApriInterventoCommand = new RelayCommand(p =>
            {
                if (p is RigaInterventoPanoramica riga) Chiedi(AzionePanoramica.ApriIntervento, riga.Percorso);
            });

            _sottoscrizioni.Add(bus.Sottoscrivi<AttivitaRegistrata>(e =>
            {
                AggiornaAttivita();
                // L'invio in rete non tocca LOG & DUMP (scrive solo il registro locale): il watcher non lo vede.
                if (e.Attivita.Tipo == TipoAttivita.Rete) Segnala(cartelle: true);
            }));
            _sottoscrizioni.Add(bus.Sottoscrivi<LogDumpModificato>(_ => Segnala(cartelle: true)));
            _sottoscrizioni.Add(bus.Sottoscrivi<ProfiloUtenteCambiato>(_ => Segnala()));
            _sottoscrizioni.Add(bus.Sottoscrivi<TabulatoRealtimeImcAggiornato>(e =>
            {
                _registro.Registra(TipoAttivita.Tabulato, "Tabulato REALTIME letto",
                    string.Create(CultureInfo.InvariantCulture, $"del {e.Tabulato.UltimaModificaFile:dd/MM HH:mm}"));
                Segnala();
            }));
            _sottoscrizioni.Add(bus.Sottoscrivi<VerificaRealtimeOutlookConclusa>(e =>
            {
                if (e.Esito.NuovaVersione) _registro.Registra(TipoAttivita.Tabulato, "Tabulato REALTIME scaricato da Outlook");
            }));
            _sottoscrizioni.Add(bus.Sottoscrivi<VerificheAggiornate>(e =>
            {
                RegistraVerifiche(e.Variazioni);
                Segnala();
            }));
            _sottoscrizioni.Add(bus.Sottoscrivi<TreniConVerificheEntrati>(e =>
            {
                foreach (var ingresso in e.Ingressi)
                    _registro.Registra(TipoAttivita.Ingresso, "Entrato in cantiere con verifiche", ingresso.Treno);
            }));

            AggiornaAttivita();
        }

        /// <summary>La Panoramica di IMC AV Milano: dati dalla cornice di Milano, dalla HOME, da VERIFICHE e dal tabulato.</summary>
        internal static PanoramicaViewModel Crea(CorniceMilano cornice)
        {
            ArgumentNullException.ThrowIfNull(cornice);
            var home = cornice.Home;
            var verifiche = VerificheViewModel.Corrente;
            var registroInvii = CaricamentoReteLog.Predefinito();
            var dispatcher = Dispatcher.CurrentDispatcher;

            var sorgente = new SorgentePanoramica
            {
                Adesso = () => DateTime.Now,
                Profilo = () => cornice.Profilo,
                Turno = () => cornice.TurnoInCorso,
                LogDumpNonRaggiungibile = () => home.CartellaLogDump.NonRaggiungibile,
                Interventi = () => home.PendingItems
                    .Select(p => new InterventoInSospeso(p.TipoTreno, p.Percorso, p.Data, p.Giorni, null))
                    .ToList(),
                Verifiche = () => verifiche.VerificheList500
                    .Concat(verifiche.VerificheList700)
                    .Concat(verifiche.VerificheList1000)
                    .Where(v => !v.IsRimossa)
                    .Select(v => new VerificaAperta(v.FleetIdentifier, v.Treno))
                    .ToList(),
                VerificheNuove = () => cornice.VerificheNuove,
                ConsegneDaAggiornare = () => cornice.ConsegneDaAggiornare,
                Tabulato = () => StatoRealtimeImc.Predefinito.Ultimo,
                ReteConfigurata = () => cornice.LivelloRete == LivelloStato.Ok,
                LeggiCartella = AvanzamentoIntervento.Leggi,
                ZipSulServer = registroInvii.LeggiNomiSulServer,
            };

            var vm = new PanoramicaViewModel(sorgente, RegistroAttivita.Predefinito, BusApplicazione.Predefinito,
                azione => dispatcher.BeginInvoke(DispatcherPriority.Background, azione),
                azione => Task.Run(azione));

            // Ciò che non passa dal bus: proprietà della cornice e della HOME, elenchi di VERIFICHE.
            PropertyChangedEventHandler daCornice = (_, _) => vm.Segnala();
            cornice.PropertyChanged += daCornice;
            vm._rilasci.Add(() => cornice.PropertyChanged -= daCornice);

            // L'orologio della HOME cambia una volta al minuto: saluto, data, tabulato "non di oggi".
            PropertyChangedEventHandler orologio = (_, e) =>
            {
                if (e.PropertyName == nameof(Home.HomeViewModel.CurrentTime)) vm.Segnala();
            };
            home.PropertyChanged += orologio;
            vm._rilasci.Add(() => home.PropertyChanged -= orologio);

            NotifyCollectionChangedEventHandler cartelle = (_, _) => vm.Segnala(cartelle: true);
            home.PendingItems.CollectionChanged += cartelle;
            vm._rilasci.Add(() => home.PendingItems.CollectionChanged -= cartelle);

            NotifyCollectionChangedEventHandler elencoVerifiche = (_, _) => vm.Segnala();
            foreach (var elenco in new[] { verifiche.VerificheList500, verifiche.VerificheList700, verifiche.VerificheList1000 })
            {
                elenco.CollectionChanged += elencoVerifiche;
                vm._rilasci.Add(() => elenco.CollectionChanged -= elencoVerifiche);
            }

            return vm;
        }

        // ------------------------------------------------------------------
        // Navigazione
        // ------------------------------------------------------------------

        /// <summary>Un pulsante chiede di andare altrove. <c>MainWindow</c> ascolta ed esegue.</summary>
        public event EventHandler<RichiestaPanoramica>? Richiesta;

        /// <summary>Parametro: il nome di un <see cref="AzionePanoramica"/>, es. "Verifiche".</summary>
        public ICommand VaiCommand { get; }

        /// <summary>Parametro: la <see cref="VoceDaFare"/> cliccata.</summary>
        public ICommand EseguiVoceCommand { get; }

        /// <summary>Parametro: la <see cref="RigaInterventoPanoramica"/> cliccata.</summary>
        public ICommand ApriInterventoCommand { get; }

        private void Chiedi(AzionePanoramica azione, string? argomento) => Richiesta?.Invoke(this, new RichiestaPanoramica(azione, argomento));

        // ------------------------------------------------------------------
        // Quando ricalcolare
        // ------------------------------------------------------------------

        private bool _inVista;
        /// <summary>
        /// La pagina è a video. La imposta la vista: tornando vera, la Panoramica si aggiorna se nel frattempo è cambiato
        /// qualcosa.
        /// </summary>
        public bool InVista
        {
            get => _inVista;
            set
            {
                if (SetProperty(ref _inVista, value) && value) PianificaSeServe();
            }
        }

        /// <summary>
        /// Qualcosa da cui dipende la pagina è cambiato. <paramref name="cartelle"/>: anche il contenuto delle cartelle di
        /// LOG &amp; DUMP, da rileggere su disco.
        /// </summary>
        public void Segnala(bool cartelle = false)
        {
            _daAggiornare = true;
            if (cartelle) _cartelleDaRileggere = true;
            PianificaSeServe();
        }

        private void PianificaSeServe()
        {
            if (!_inVista || !_daAggiornare || _pianificato) return;
            _pianificato = true;
            _pianifica(() =>
            {
                _pianificato = false;
                _ = AggiornaAsync();
            });
        }

        /// <summary>
        /// Ricalcola tutto. Le cartelle si rileggono (fuori dal thread UI) solo se segnalate; un aggiornamento chiesto
        /// durante la lettura viene fatto subito dopo, una volta sola.
        /// </summary>
        internal async Task AggiornaAsync()
        {
            if (_inCorso)
            {
                _daAggiornare = true;
                return;
            }

            _inCorso = true;
            try
            {
                do
                {
                    _daAggiornare = false;
                    var interventi = _sorgente.Interventi();

                    if (_cartelleDaRileggere)
                    {
                        _cartelleDaRileggere = false;
                        var percorsi = interventi.Select(i => i.Percorso).ToList();
                        Dictionary<string, AvanzamentoIntervento?> letti = [];
                        await _sfondo(() => letti = LeggiAvanzamenti(percorsi));
                        _avanzamenti = letti;
                    }

                    Calcola(interventi);
                }
                while (_daAggiornare && _inVista);
            }
            catch (Exception ex)
            {
                // Una pagina di riepilogo non deve mai fermare il programma: si vede ciò che c'era.
                AnomalieMilano.Registra("Panoramica: aggiornamento non riuscito", ex);
            }
            finally
            {
                _inCorso = false;
            }
        }

        private Dictionary<string, AvanzamentoIntervento?> LeggiAvanzamenti(IReadOnlyList<string> percorsi)
        {
            var risultato = new Dictionary<string, AvanzamentoIntervento?>(StringComparer.OrdinalIgnoreCase);
            if (percorsi.Count == 0) return risultato;

            var sulServer = _sorgente.ZipSulServer();
            foreach (string percorso in percorsi)
            {
                var contenuto = _sorgente.LeggiCartella(percorso);
                risultato[percorso] = contenuto is null ? null : AvanzamentoIntervento.Calcola(contenuto, sulServer);
            }
            return risultato;
        }

        private void Calcola(IReadOnlyList<InterventoInSospeso> interventi)
        {
            DateTime adesso = _sorgente.Adesso();

            Saluto = CalcoloPanoramica.Saluto(adesso, _sorgente.Profilo());
            DataEstesa = CalcoloPanoramica.DataEstesa(adesso);
            Sottotitolo = $"{_sorgente.Turno()} · IMC AV Milano";

            var conAvanzamento = interventi
                .Select(i => i with { Avanzamento = _avanzamenti.GetValueOrDefault(i.Percorso) })
                .ToList();
            bool logDumpNonRaggiungibile = _sorgente.LogDumpNonRaggiungibile();
            var verifiche = _sorgente.Verifiche();
            var tabulato = _sorgente.Tabulato();
            var treni = CalcoloPanoramica.Treni(tabulato, verifiche);
            int zip = conAvanzamento.Sum(i => i.Avanzamento?.ZipDaInviare ?? 0);
            bool rete = _sorgente.ReteConfigurata();

            KpiInterventi = CalcoloPanoramica.Interventi(conAvanzamento, logDumpNonRaggiungibile);
            KpiVerifiche = CalcoloPanoramica.Verifiche(verifiche.Count, _sorgente.VerificheNuove());
            KpiTreni = CalcoloPanoramica.TreniConVerifiche(treni, tabulato?.UltimaModificaFile, adesso);
            KpiZip = CalcoloPanoramica.Zip(zip, rete);

            Sostituisci(ref _daFare, CalcoloPanoramica.DaFare(new StatoPanoramica
            {
                Adesso = adesso,
                LogDumpNonRaggiungibile = logDumpNonRaggiungibile,
                ProfiloMancante = _sorgente.Profilo().IsVuoto,
                Interventi = conAvanzamento,
                Treni = treni,
                DataTabulato = tabulato?.UltimaModificaFile,
                ConsegneDaAggiornare = _sorgente.ConsegneDaAggiornare(),
                ZipDaInviare = zip,
                ReteConfigurata = rete,
            }), v => v.ToString(), nameof(DaFare), nameof(NienteDaFare));

            Sostituisci(ref _interventi, conAvanzamento
                .OrderByDescending(i => i.Giorni)
                .ThenBy(i => i.Nome, StringComparer.OrdinalIgnoreCase)
                .Select(Riga)
                .ToList(), r => $"{r.Nome}|{r.Eta}|{r.Ticket}|{r.Avanzamento}|{r.ProssimoPasso}|{r.Suggerimento}",
                nameof(Interventi), nameof(NessunIntervento));

            Sostituisci(ref _treni, treni.Take(CalcoloPanoramica.MassimoTreni).ToList(), t => t.ToString(), nameof(Treni), nameof(NessunTreno));
            var esclusi = treni.Skip(CalcoloPanoramica.MassimoTreni).ToList();
            AltriTreni = esclusi.Count == 0 ? string.Empty
                : esclusi.Any(t => t.Verifiche > 0) ? $"… e altri {esclusi.Count} treni nel tabulato"
                : $"… e altri {esclusi.Count} treni nel tabulato, senza verifiche aperte";
            TabulatoPresente = tabulato is not null;
            DescrizioneTabulato = tabulato is null
                ? "Nessun tabulato REALTIME IMC in LOG & DUMP"
                : tabulato.UltimaModificaFile.Date == adesso.Date
                    ? string.Create(CultureInfo.InvariantCulture, $"Dal tabulato REALTIME IMC · letto alle {tabulato.LettoAlle.ToLocalTime():HH:mm}")
                    : string.Create(CultureInfo.InvariantCulture, $"Dal tabulato REALTIME IMC del {tabulato.UltimaModificaFile:dd/MM} · non è di oggi");
            TabulatoNonDiOggi = tabulato is not null && tabulato.UltimaModificaFile.Date != adesso.Date;
        }

        private static RigaInterventoPanoramica Riga(InterventoInSospeso intervento)
        {
            var avanzamento = intervento.Avanzamento;
            string ticket = avanzamento is null || avanzamento.Ticket.Count == 0 ? "—" : string.Join(", ", avanzamento.Ticket);

            if (avanzamento is null)
            {
                return new RigaInterventoPanoramica(intervento.Nome, intervento.Percorso, ticket,
                    CalcoloPanoramica.Eta(intervento.Giorni), CalcoloPanoramica.TonoEta(intervento.Giorni),
                    [], string.Empty, "—", false, string.Empty);
            }

            var prossimo = avanzamento.Prossimo;
            return new RigaInterventoPanoramica(intervento.Nome, intervento.Percorso, ticket,
                CalcoloPanoramica.Eta(intervento.Giorni), CalcoloPanoramica.TonoEta(intervento.Giorni),
                avanzamento.Passi, $"{avanzamento.Completati}/{avanzamento.Passi.Count}",
                prossimo?.Prossimo ?? "Completo", prossimo is null,
                string.Join("\n", avanzamento.Passi.Select(p => $"{p.Nome}: {p.Dettaglio}")));
        }

        private void Sostituisci<T>(ref IReadOnlyList<T> campo, IReadOnlyList<T> nuovo, Func<T, string> chiave, params string[] proprieta)
        {
            if (campo.Count == nuovo.Count && campo.Select(chiave).SequenceEqual(nuovo.Select(chiave))) return;
            campo = nuovo;
            foreach (string nome in proprieta) OnPropertyChanged(nome);
        }

        // ------------------------------------------------------------------
        // Attività recenti
        // ------------------------------------------------------------------

        private void AggiornaAttivita()
        {
            Attivita = _registro.Recenti
                .Select(a => new VoceAttivita(a.Quando.ToString("HH:mm", CultureInfo.InvariantCulture), IconaDi(a.Tipo), a.Testo, a.Oggetto))
                .ToList();
            OnPropertyChanged(nameof(NessunaAttivita));
        }

        private void RegistraVerifiche(VerificheVariazioni variazioni)
        {
            var parti = variazioni.Flotte
                .Where(f => f.Aggiunte > 0 || f.Rimosse > 0)
                .Select(f =>
                {
                    var conti = new List<string>(2);
                    if (f.Aggiunte > 0) conti.Add($"+{f.Aggiunte}");
                    if (f.Rimosse > 0) conti.Add($"−{f.Rimosse}");
                    return $"ETR{f.Flotta} {string.Join(" ", conti)}";
                })
                .ToList();
            if (parti.Count > 0) _registro.Registra(TipoAttivita.Verifiche, "Verifiche aggiornate", string.Join(" · ", parti));
        }

        internal static string IconaDi(TipoAttivita tipo) => tipo switch
        {
            TipoAttivita.Cartelle => Icone.NuovaCartella,
            TipoAttivita.Pdf => Icone.Documento,
            TipoAttivita.Email => Icone.Posta,
            TipoAttivita.Report => Icone.Report,
            TipoAttivita.Zip => Icone.Archivio,
            TipoAttivita.Rete => Icone.Invio,
            TipoAttivita.Rinomina => Icone.Rinomina,
            TipoAttivita.Annullamento => Icone.Annulla,
            TipoAttivita.Eliminazione => Icone.Elimina,
            TipoAttivita.Verifica => Icone.Spunta,
            TipoAttivita.Consegne => Icone.Consegne,
            TipoAttivita.Tabulato => Icone.Documento,
            TipoAttivita.Verifiche => Icone.Verifiche,
            TipoAttivita.Ingresso => Icone.Treno,
            _ => Icone.Spunta,
        };

        // ------------------------------------------------------------------
        // Ciò che la vista mostra
        // ------------------------------------------------------------------

        private string _saluto = string.Empty;
        public string Saluto { get => _saluto; private set => SetProperty(ref _saluto, value); }

        private string _dataEstesa = string.Empty;
        public string DataEstesa { get => _dataEstesa; private set => SetProperty(ref _dataEstesa, value); }

        private string _sottotitolo = string.Empty;
        public string Sottotitolo { get => _sottotitolo; private set => SetProperty(ref _sottotitolo, value); }

        private Indicatore _kpiInterventi = new(0, string.Empty, Tono.Neutro);
        public Indicatore KpiInterventi { get => _kpiInterventi; private set => SetProperty(ref _kpiInterventi, value); }

        private Indicatore _kpiVerifiche = new(0, string.Empty, Tono.Neutro);
        public Indicatore KpiVerifiche { get => _kpiVerifiche; private set => SetProperty(ref _kpiVerifiche, value); }

        private Indicatore _kpiTreni = new(0, string.Empty, Tono.Neutro);
        public Indicatore KpiTreni { get => _kpiTreni; private set => SetProperty(ref _kpiTreni, value); }

        private Indicatore _kpiZip = new(0, string.Empty, Tono.Neutro);
        public Indicatore KpiZip { get => _kpiZip; private set => SetProperty(ref _kpiZip, value); }

        private IReadOnlyList<VoceDaFare> _daFare = [];
        public IReadOnlyList<VoceDaFare> DaFare => _daFare;
        public bool NienteDaFare => _daFare.Count == 0;

        private IReadOnlyList<RigaInterventoPanoramica> _interventi = [];
        public IReadOnlyList<RigaInterventoPanoramica> Interventi => _interventi;
        public bool NessunIntervento => _interventi.Count == 0;

        private IReadOnlyList<TrenoNelTabulato> _treni = [];
        public IReadOnlyList<TrenoNelTabulato> Treni => _treni;
        public bool NessunTreno => _treni.Count == 0;

        private string _altriTreni = string.Empty;
        public string AltriTreni { get => _altriTreni; private set => SetProperty(ref _altriTreni, value); }

        private bool _tabulatoPresente;
        public bool TabulatoPresente { get => _tabulatoPresente; private set => SetProperty(ref _tabulatoPresente, value); }

        private bool _tabulatoNonDiOggi;
        public bool TabulatoNonDiOggi { get => _tabulatoNonDiOggi; private set => SetProperty(ref _tabulatoNonDiOggi, value); }

        private string _descrizioneTabulato = string.Empty;
        public string DescrizioneTabulato { get => _descrizioneTabulato; private set => SetProperty(ref _descrizioneTabulato, value); }

        private IReadOnlyList<VoceAttivita> _attivita = [];
        public IReadOnlyList<VoceAttivita> Attivita { get => _attivita; private set => SetProperty(ref _attivita, value); }
        public bool NessunaAttivita => _attivita.Count == 0;

        public void Dispose()
        {
            foreach (var s in _sottoscrizioni) s.Dispose();
            _sottoscrizioni.Clear();
            foreach (var rilascia in _rilasci) rilascia();
            _rilasci.Clear();
        }
    }
}
