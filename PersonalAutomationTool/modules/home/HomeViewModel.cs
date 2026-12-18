using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;
using PersonalAutomationTool.Core;
using PersonalAutomationTool.Core.Attivita;
using PersonalAutomationTool.Core.Cantieri;
using PersonalAutomationTool.Core.Dialogs;
using PersonalAutomationTool.Core.Eventi;
using PersonalAutomationTool.Core.Notifiche;

namespace PersonalAutomationTool.Modules.Home
{
    public partial class HomeViewModel : ViewModelBase, IDisposable
    {
        [System.Text.RegularExpressions.GeneratedRegex(@"\b\d{6}\b")]
        private static partial System.Text.RegularExpressions.Regex MyDateRegex();

        /// <summary>
        /// Orologio a video: l'unico timer della HOME. Gira solo mentre la finestra è in vista
        /// (§6.1-quinquagies di PROJECT_MEMORY.md): nascosta nell'area di notifica o ridotta a icona, svegliava
        /// il thread UI ogni secondo per tutta la giornata per aggiornare un testo che nessuno vedeva. E solo mentre
        /// IMC AV Milano è il cantiere attivo: l'ora dell'intestazione viene dall'orologio della cornice, questo serve alle
        /// pagine di Milano (DESIGN_CANTIERI.md §7.10).
        /// </summary>
        private readonly DispatcherTimer _timer;

        /// <summary>La finestra è in vista (ultima <see cref="VisibilitaApplicazioneCambiata"/>).</summary>
        private bool _inVista = true;

        /// <summary>IMC AV Milano è il cantiere attivo: la HOME è di Milano, e con un altro cantiere resta ferma.</summary>
        private bool _diCantiereAttivo = MilanoAttivo();

        /// <summary>Aperta con un altro cantiere attivo: le cartelle di LOG &amp; DUMP si leggono al primo ingresso in Milano.</summary>
        private bool _caricamentoRinviato;

        /// <summary>Ricariche dell'elenco scatenate da eventi: la più recente annulla quella in corso.</summary>
        private readonly UltimoVince _ricaricaDaEventi = new("HOME: elenco LOG & DUMP");

        private readonly List<IDisposable> _sottoscrizioni = [];

        /// <summary>
        /// Cultura usata per la data estesa. Era ricostruita a ogni tick dell'orologio (una
        /// nuova CultureInfo al secondo, per tutta la durata della sessione).
        /// </summary>
        private static readonly System.Globalization.CultureInfo ItalianCulture = new("it-IT");

        /// <summary>Giorno per cui <see cref="CurrentDate"/> è già stato formattato.</summary>
        private DateTime _lastRenderedDate = DateTime.MinValue;

        private string _currentTime = string.Empty;
        public string CurrentTime
        {
            get => _currentTime;
            set => SetProperty(ref _currentTime, value);
        }

        private string _currentDate = string.Empty;
        public string CurrentDate
        {
            get => _currentDate;
            set => SetProperty(ref _currentDate, value);
        }

        public ObservableCollection<PendingMaintenanceModel> PendingItems { get; } = [];

        private string _oldTicket = string.Empty;
        public string OldTicket
        {
            get => _oldTicket;
            set => SetProperty(ref _oldTicket, value);
        }

        private string _newTicket = string.Empty;
        public string NewTicket
        {
            get => _newTicket;
            set => SetProperty(ref _newTicket, value);
        }

        private PendingMaintenanceModel? _selectedItem;
        /// <summary>L'intervento aperto nel dettaglio: cambiarlo ricarica le schede.</summary>
        public PendingMaintenanceModel? SelectedItem
        {
            get => _selectedItem;
            set
            {
                if (!SetProperty(ref _selectedItem, value)) return;
                CambioTicketAperto = false;
                _ = Dettaglio.CaricaAsync(value);
            }
        }

        // ------------------------------------------------------------------
        // Pagina Interventi a pannello unico (§6.1-septuagies-quater di PROJECT_MEMORY.md)
        // ------------------------------------------------------------------

        /// <summary>Le schede dell'intervento selezionato.</summary>
        public DettaglioIntervento Dettaglio { get; }

        /// <summary>La lista a sinistra: <see cref="PendingItems"/> filtrati per ricerca e flotta, dal più vecchio.</summary>
        public ListCollectionView Interventi { get; }

        /// <summary>"Tutti" e una voce per ogni flotta presente, con il numero di interventi.</summary>
        public ObservableCollection<FiltroFlotta> Filtri { get; } = [];

        private string _testoRicerca = string.Empty;
        /// <summary>Cerca nel nome della cartella, nei ticket (anche senza "SR") e nelle loco.</summary>
        public string TestoRicerca
        {
            get => _testoRicerca;
            set
            {
                if (SetProperty(ref _testoRicerca, value)) AggiornaVista();
            }
        }

        private string? _flottaFiltro;
        /// <summary>La flotta del filtro attivo; null per tutte.</summary>
        public string? FlottaFiltro
        {
            get => _flottaFiltro;
            set
            {
                if (!SetProperty(ref _flottaFiltro, value)) return;
                foreach (var filtro in Filtri) filtro.Attivo = filtro.Flotta == value;
                AggiornaVista();
            }
        }

        private SchedaIntervento _schedaAttiva = SchedaIntervento.File;
        /// <summary>La scheda aperta del dettaglio; la barra laterale la segue.</summary>
        public SchedaIntervento SchedaAttiva
        {
            get => _schedaAttiva;
            set
            {
                if (!SetProperty(ref _schedaAttiva, value)) return;
                OnPropertyChanged(nameof(IndiceScheda));
            }
        }

        /// <summary><see cref="SchedaAttiva"/> come indice del TabControl.</summary>
        public int IndiceScheda
        {
            get => (int)SchedaAttiva;
            set => SchedaAttiva = Enum.IsDefined(typeof(SchedaIntervento), value) ? (SchedaIntervento)value : SchedaIntervento.File;
        }

        private bool _cambioTicketAperto;
        /// <summary>Il riquadro "Cambia numero ticket" del dettaglio è aperto.</summary>
        public bool CambioTicketAperto { get => _cambioTicketAperto; set => SetProperty(ref _cambioTicketAperto, value); }

        /// <summary>LOG &amp; DUMP non ha interventi.</summary>
        public bool NessunIntervento => PendingItems.Count == 0;

        /// <summary>Ci sono interventi, ma la ricerca o il filtro li nascondono tutti.</summary>
        public bool NessunRisultato => PendingItems.Count > 0 && Interventi.IsEmpty;

        public ICommand FiltraFlottaCommand { get; }
        public ICommand MostraSchedaCommand { get; }
        public ICommand ApriCambioTicketCommand { get; }
        public ICommand ChiudiCambioTicketCommand { get; }

        /// <summary>
        /// La ricerca e il filtro per flotta della lista. Nessun accesso al disco: lavora su ciò che è già in memoria.
        /// </summary>
        internal static bool Corrisponde(PendingMaintenanceModel voce, string? testo, string? flotta)
        {
            if (flotta is not null && !string.Equals(voce.Flotta, flotta, StringComparison.OrdinalIgnoreCase)) return false;
            if (string.IsNullOrWhiteSpace(testo)) return true;
            return testo.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .All(parola => voce.TestoRicerca.Contains(parola, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>
        /// Apre un intervento da fuori della pagina (Panoramica, ricerca rapida, centro notifiche): se la ricerca o il
        /// filtro della lista lo nascondono, si azzerano, perché la riga scelta deve vedersi. Con <paramref name="scheda"/>,
        /// su quella scheda del dettaglio. Falso se la cartella non è (più) fra gli interventi aperti.
        /// </summary>
        public bool ApriIntervento(string percorso, SchedaIntervento? scheda = null)
        {
            var voce = PendingItems.FirstOrDefault(p => string.Equals(p.Percorso, percorso, StringComparison.OrdinalIgnoreCase));
            if (voce is null) return false;

            if (!Corrisponde(voce, TestoRicerca, FlottaFiltro))
            {
                _testoRicerca = string.Empty;
                OnPropertyChanged(nameof(TestoRicerca));
                FlottaFiltro = null;
                AggiornaVista();
            }
            if (scheda is { } s) SchedaAttiva = s;
            SelectedItem = voce;
            return true;
        }

        /// <summary>
        /// Rifiltra la lista e i conteggi dei filtri, e tiene sempre un intervento aperto se ce n'è uno in vista: il più
        /// vecchio, se quello aperto è sparito o è nascosto dalla ricerca.
        /// </summary>
        private void AggiornaVista()
        {
            Interventi.Refresh();

            var flotte = PendingItems.GroupBy(p => p.Flotta, StringComparer.OrdinalIgnoreCase)
                .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
                .Select(g => (Flotta: (string?)g.Key, g.Key, Conteggio: g.Count()))
                .Prepend((Flotta: null, Key: "Tutti", Conteggio: PendingItems.Count))
                .ToList();
            bool uguali = Filtri.Count == flotte.Count
                && Filtri.Zip(flotte).All(c => c.First.Flotta == c.Second.Flotta && c.First.Conteggio == c.Second.Conteggio);
            if (!uguali)
            {
                Filtri.Clear();
                foreach (var (flotta, etichetta, conteggio) in flotte)
                    Filtri.Add(new FiltroFlotta(flotta, etichetta, conteggio) { Attivo = flotta == FlottaFiltro });
            }
            if (FlottaFiltro is not null && !Filtri.Any(f => f.Flotta == FlottaFiltro))
            {
                FlottaFiltro = null; // la flotta filtrata non ha più interventi: richiama AggiornaVista
                return;
            }

            if (SelectedItem is null || !Interventi.Contains(SelectedItem))
                SelectedItem = Interventi.Cast<PendingMaintenanceModel>().FirstOrDefault();

            OnPropertyChanged(nameof(NessunIntervento));
            OnPropertyChanged(nameof(NessunRisultato));
        }

        /// <summary>Overlay di avanzamento (intervento 4.2, Sprint 3) per le operazioni pesanti: zip, spostamento in rete, eliminazione.</summary>
        private bool _isLoading;
        public bool IsLoading
        {
            get => _isLoading;
            set => SetProperty(ref _isLoading, value);
        }

        private string _loadingMessage = string.Empty;
        public string LoadingMessage
        {
            get => _loadingMessage;
            set => SetProperty(ref _loadingMessage, value);
        }

        public ICommand AggiornaTicketCommand { get; }
        public ICommand ZipCommand { get; }
        public ICommand LogDumpReteCommand { get; }
        public ICommand ImpostazioniReteCommand { get; }
        public ICommand EliminaCommand { get; }
        public ICommand AggiornaDataCommand { get; }
        public ICommand AnnullaRinominaCommand { get; }
        public ICommand VerificaPercorsiCommand { get; }
        public ICommand ResetFabbricaCommand { get; }

        /// <summary>Riquadro in alto a sinistra: posizione della cartella LOG &amp; DUMP.</summary>
        public CartellaLogDumpViewModel CartellaLogDump { get; }

        public HomeViewModel()
        {
            _timer = new DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(1)
            };
            _timer.Tick += (s, e) => UpdateClock();
            UpdateClock();
            AggiornaOrologioAttivo();

            AggiornaTicketCommand = new RelayCommand(OnAggiornaTicket);
            ZipCommand = new RelayCommand(OnZip);
            LogDumpReteCommand = new RelayCommand(OnLogDumpRete);
            ImpostazioniReteCommand = new RelayCommand(_ => ApriImpostazioniRete(null));
            EliminaCommand = new RelayCommand(OnElimina);
            AggiornaDataCommand = new RelayCommand(OnAggiornaData);
            AnnullaRinominaCommand = new RelayCommand(OnAnnullaRinomina);
            VerificaPercorsiCommand = new RelayCommand(OnVerificaPercorsi);
            ResetFabbricaCommand = new RelayCommand(OnResetFabbrica);

            // Lo spostamento di LOG & DUMP usa lo stesso overlay di attesa di Zip e invio in rete.
            CartellaLogDump = new CartellaLogDumpViewModel((attesa, messaggio) =>
            {
                LoadingMessage = messaggio;
                IsLoading = attesa;
            });

            // Pagina Interventi: dettaglio con lo stesso overlay, lista filtrata e ordinata dal più vecchio.
            Dettaglio = new DettaglioIntervento((attesa, messaggio) =>
            {
                LoadingMessage = messaggio;
                IsLoading = attesa;
            });
            Interventi = new ListCollectionView(PendingItems)
            {
                Filter = o => o is PendingMaintenanceModel voce && Corrisponde(voce, TestoRicerca, FlottaFiltro),
                IsLiveSorting = true,
            };
            Interventi.SortDescriptions.Add(new SortDescription(nameof(PendingMaintenanceModel.Giorni), ListSortDirection.Descending));
            Interventi.SortDescriptions.Add(new SortDescription(nameof(PendingMaintenanceModel.TipoTreno), ListSortDirection.Ascending));
            Interventi.LiveSortingProperties.Add(nameof(PendingMaintenanceModel.Giorni));
            AggiornaVista();

            FiltraFlottaCommand = new RelayCommand(p => FlottaFiltro = p as string);
            MostraSchedaCommand = new RelayCommand(p =>
            {
                if (p is SchedaIntervento scheda) SchedaAttiva = scheda;
                else if (p is string testo && Enum.TryParse(testo, out SchedaIntervento daTesto)) SchedaAttiva = daTesto;
            });
            ApriCambioTicketCommand = new RelayCommand(_ =>
            {
                OldTicket = string.Empty;
                NewTicket = string.Empty;
                CambioTicketAperto = true;
            }, _ => SelectedItem is not null);
            ChiudiCambioTicketCommand = new RelayCommand(_ => CambioTicketAperto = false);

            // Le cartelle di LOG & DUMP sono di IMC AV Milano: con un altro cantiere aperto all'avvio si leggono al primo
            // ingresso in Milano (DESIGN_CANTIERI.md §7.3).
            if (_diCantiereAttivo) _ = LoadPendingItemsAsync();
            else _caricamentoRinviato = true;

            // Variazioni dal bus (§6.1-quinquagies): LOG & DUMP cambiata (evento di Milano, che il bus consegna solo con
            // Milano attivo), oppure la tabella flotte dei database condivisi (i tipi treno noti, usati per riconoscere le
            // cartelle), che con un altro cantiere attivo aspetta il ritorno su Milano. Orologio fermo quando nessuno lo vede.
            var bus = EventBus.Predefinito;
            _sottoscrizioni.Add(bus.Sottoscrivi<LogDumpModificato>(_ => RicaricaDaEvento()));
            _sottoscrizioni.Add(bus.SottoscriviDiCantiere<FlotteAggiornate>(SiteId.Milano, _ => RicaricaDaEvento()));
            _sottoscrizioni.Add(bus.Sottoscrivi<VisibilitaApplicazioneCambiata>(evento =>
            {
                _inVista = evento.InVista;
                AggiornaOrologioAttivo();
            }));
            _sottoscrizioni.Add(bus.Sottoscrivi<CantiereCambiato>(OnCantiereCambiato));
        }

        private static bool MilanoAttivo() => CantiereManager.Corrente is not { } cantieri || cantieri.EAttivo(SiteId.Milano);

        /// <summary>Ritorno su Milano: l'orologio riparte, e la prima lettura di LOG &amp; DUMP se era stata rinviata.</summary>
        private void OnCantiereCambiato(CantiereCambiato cambio)
        {
            _diCantiereAttivo = cambio.A == SiteId.Milano;
            AggiornaOrologioAttivo();

            if (_diCantiereAttivo && _caricamentoRinviato)
            {
                _caricamentoRinviato = false;
                _ = LoadPendingItemsAsync();
            }
        }

        private void RicaricaDaEvento() => _ = _ricaricaDaEventi.Avvia(ReloadAndPreserveStateAsync);

        /// <summary>
        /// Ferma l'orologio quando la finestra non è in vista o è attivo un altro cantiere; alla ripresa lo aggiorna subito,
        /// così l'utente non vede mai l'ora vecchia per un secondo.
        /// </summary>
        private void AggiornaOrologioAttivo()
        {
            if (!_inVista || !_diCantiereAttivo)
            {
                _timer.Stop();
                return;
            }

            UpdateClock();
            _timer.Start();
        }

        public void Dispose()
        {
            _timer.Stop();
            CartellaLogDump.Dispose();
            foreach (var sottoscrizione in _sottoscrizioni) sottoscrizione.Dispose();
            _sottoscrizioni.Clear();
            _ricaricaDaEventi.Dispose();
            GC.SuppressFinalize(this);
        }

        private void UpdateClock()
        {
            var now = DateTime.Now;
            // Ore e minuti: l'orologio sta nell'intestazione della finestra (redesign UI). Il testo cambia una volta al
            // minuto, e SetProperty non notifica nulla negli altri 59 tick.
            CurrentTime = now.ToString("HH:mm");

            // La data estesa cambia solo a mezzanotte: riformattarla a ogni secondo produceva
            // una stringa e una CultureInfo usa-e-getta al secondo, senza alcun effetto visibile.
            var today = now.Date;
            if (today != _lastRenderedDate)
            {
                _lastRenderedDate = today;
                CurrentDate = now.ToString("dddd d MMMM", ItalianCulture);
            }
        }

        /// <summary>
        /// Rilegge le cartelle di LOG &amp; DUMP fuori dal thread UI e aggiorna l'elenco a video in modo
        /// incrementale (§6.1-quinquagies): restano le stesse istanze per le cartelle che c'erano già, quindi
        /// espansione e selezione si conservano da sole e nulla viene ridisegnato se nulla è cambiato.
        /// </summary>
        /// <param name="token">Annullato se nel frattempo è partita una ricarica più recente: allora non si applica nulla.</param>
        private async System.Threading.Tasks.Task LoadPendingItemsAsync(CancellationToken token = default)
        {
            if (!Directory.Exists(AppConfig.LogAndDumpFolder))
            {
                PendingItems.Clear();
                AggiornaVista();
                return;
            }

            try
            {
                string folder = AppConfig.LogAndDumpFolder;
                var items = await System.Threading.Tasks.Task.Run(() =>
                {
                    var resultList = new System.Collections.Generic.List<PendingMaintenanceModel>();
                    var mainDirs = Directory.GetDirectories(folder);
                    var now = DateTime.Now; // letto una volta invece che a ogni cartella
                    // Per la pagina Interventi (§6.1-septuagies-quater): tipi noti e registro degli invii, letti
                    // una volta per tutta la ricarica.
                    var tipiNoti = FlotteCache.GetDistinctTipiOrderByLengthDesc();
                    var zipSulServer = Rete.CaricamentoReteLog.Predefinito().LeggiNomiSulServer();
                    foreach (var dir in mainDirs)
                    {
                        var dirInfo = new DirectoryInfo(dir);
                        var subDirs = dirInfo.GetDirectories();
                        if (subDirs.Length == 0) continue;

                        var data = dirInfo.LastWriteTime;
                        int giorni = (now - data).Days;

                        var model = new PendingMaintenanceModel
                        {
                            TipoTreno = dirInfo.Name,
                            NumeroCartelle = subDirs.Length,
                            Data = data.ToString("dd/MM/yyyy"),
                            Giorni = Math.Max(0, giorni),
                            Percorso = dirInfo.FullName
                        };

                        foreach (var subDir in subDirs)
                        {
                            // Confronto case-insensitive diretto: evita la stringa temporanea
                            // prodotta da ToUpper() per ogni sottocartella.
                            string name = subDir.Name;
                            if (name.Contains("LOG", StringComparison.OrdinalIgnoreCase) ||
                                name.Contains("DUMP", StringComparison.OrdinalIgnoreCase))
                            {
                                model.SubFolders.Add($"- {name}");
                            }
                        }

                        model.Dati = DatiIntervento.DaNomi(subDirs.Select(s => s.Name), tipiNoti);
                        if (Panoramica.AvanzamentoIntervento.Leggi(dir) is { } contenuto)
                            model.Avanzamento = Panoramica.AvanzamentoIntervento.Calcola(contenuto, zipSulServer);

                        resultList.Add(model);
                    }
                    return resultList;
                }, token);

                token.ThrowIfCancellationRequested();
                SincronizzazioneCollezione.Applica(PendingItems, items, p => p.TipoTreno, AggiornaVoce);

                // Pagina Interventi: lista, filtri e dettaglio seguono il disco. Se AggiornaVista cambia
                // l'intervento aperto, il dettaglio si è già ricaricato da solo.
                var aperto = SelectedItem;
                AggiornaVista();
                if (aperto is not null && ReferenceEquals(aperto, SelectedItem)) _ = Dettaglio.RicaricaAsync();
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                System.Diagnostics.Debug.WriteLine($"Errore caricamento Home: {ex.Message}");
            }
        }

        /// <summary>Copia in una voce già a video i valori riletti dal disco, senza toccarne espansione e selezione.</summary>
        private static void AggiornaVoce(PendingMaintenanceModel aVideo, PendingMaintenanceModel riletta)
        {
            aVideo.NumeroCartelle = riletta.NumeroCartelle;
            aVideo.Data = riletta.Data;
            aVideo.Giorni = riletta.Giorni;
            aVideo.Percorso = riletta.Percorso;
            // Confronto per contenuto: la lista riletta è sempre un oggetto nuovo, e sostituirla a ogni
            // ricarica ridisegnerebbe le sottocartelle anche quando sono le stesse.
            if (!aVideo.SubFolders.SequenceEqual(riletta.SubFolders)) aVideo.SubFolders = riletta.SubFolders;
            aVideo.Dati = riletta.Dati; // uguaglianza per contenuto: nessuna notifica se non è cambiato nulla
            if (!StessoAvanzamento(aVideo.Avanzamento, riletta.Avanzamento)) aVideo.Avanzamento = riletta.Avanzamento;
        }

        private static bool StessoAvanzamento(Panoramica.AvanzamentoIntervento? a, Panoramica.AvanzamentoIntervento? b) =>
            a is null || b is null
                ? a is null && b is null
                : a.Passi.SequenceEqual(b.Passi) && a.ZipDaInviare == b.ZipDaInviare && a.ZipPresenti == b.ZipPresenti;

        private async System.Threading.Tasks.Task ReloadAndPreserveStateAsync() =>
            await ReloadAndPreserveStateAsync(CancellationToken.None);

        private async System.Threading.Tasks.Task ReloadAndPreserveStateAsync(CancellationToken token)
        {
            var expandedItems = PendingItems.Where(p => p.IsExpanded).Select(p => p.TipoTreno).ToList();
            string? selectedTreno = SelectedItem?.TipoTreno;

            await LoadPendingItemsAsync(token);
            if (token.IsCancellationRequested) return;

            foreach (var item in PendingItems)
            {
                if (expandedItems.Contains(item.TipoTreno))
                {
                    item.IsExpanded = true;
                }
            }
            if (selectedTreno != null)
            {
                SelectedItem = PendingItems.FirstOrDefault(p => p.TipoTreno == selectedTreno);
            }
        }

        private async void OnAggiornaTicket(object? parameter)
        {
            // Operazione su file di IMC AV Milano: finché non finisce, il cantiere non si cambia (DESIGN_CANTIERI.md §7.5).
            using var operazione = Core.Cantieri.CantiereManager.SegnaOperazione(Core.Cantieri.SiteId.Milano, "rinomina del ticket di una cartella");

            if (SelectedItem == null)
                return;

            string path = SelectedItem.Percorso;
            if (!Directory.Exists(path))
                return;

            try
            {
                // Usa OldTicket come "Ticket 1" e NewTicket come "Ticket 2". Normalizzati con il
                // prefisso "SR": l'utente compila questi campi con il solo numero (es. "1234567"),
                // ma il valore sostituisce l'intero primo token del nome di cartella, che su disco è
                // "SR1234567" (invariante §5.1, grammatica SR{ticket} {LOG|DUMP} ...). Senza
                // normalizzazione il prefisso spariva dal nome risultante.
                string ticket1 = NormalizeTicketPrefix(OldTicket);
                string ticket2 = NormalizeTicketPrefix(NewTicket);

                if (string.IsNullOrWhiteSpace(ticket1) && string.IsNullOrWhiteSpace(ticket2))
                    return;

                // Calcola il piano (nessuna scrittura) su thread pool: la stessa identica funzione
                // pura usata poi per l'esecuzione, non solo per poter mostrare l'anteprima
                // (intervento 4.1, Sprint 3) prima di spostare qualunque cartella, ma anche perché
                // separarla da OnAggiornaTicket la rende testabile senza WPF (vedi
                // HomeTicketRenamePlanner). La vecchia euristica qui — raggruppare le cartelle per il
                // ticket attualmente scritto nel nome — falliva sui treni a doppia motrice quando le
                // quattro cartelle condividevano lo stesso ticket segnaposto (es. tutte "SRX …"): un
                // solo gruppo, quindi ticket2 veniva sempre ignorato. HomeTicketRenamePlanner
                // distingue le due motrici dalla loco (LogDumpFolderName.TryParse), non dal ticket.
                var plan = await System.Threading.Tasks.Task.Run(() =>
                {
                    var knownTypes = FlotteCache.GetDistinctTipiOrderByLengthDesc();
                    return HomeTicketRenamePlanner.CreatePlan(path, ticket1, ticket2, knownTypes);
                });

                if (plan.Count == 0)
                    return;

                if (!RenamePreviewDialog.Confirm(System.Windows.Application.Current?.MainWindow, plan))
                    return;

                await System.Threading.Tasks.Task.Run(() =>
                {
                    foreach (var (oldPath, newPath) in plan)
                    {
                        Directory.Move(oldPath, newPath);
                    }
                });

                // Storico inverso per l'annulla (intervento 4.3, Sprint 3).
                RenamerLog.RecordBatch(RenameBatchKind.HomeTicket, plan);
                RegistroAttivita.Predefinito.Registra(TipoAttivita.Rinomina, "Ticket aggiornato", Path.GetFileName(path));

                await ReloadAndPreserveStateAsync();

                // Ripulisci i campi
                OldTicket = string.Empty;
                NewTicket = string.Empty;
                CambioTicketAperto = false;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Errore aggiornamento ticket: {ex.Message}");
            }
        }

        /// <summary>
        /// Garantisce il prefisso "SR" richiesto dalla grammatica dei nomi di sottocartella
        /// (invariante §5.1 di PROJECT_MEMORY.md: <c>SR{ticket} {LOG|DUMP} {tipo} {loco} {software}
        /// {ddMMyy} {utente}</c>). L'utente compila i campi "Cambio ticket" con il solo numero, non
        /// con il token completo di cartella: senza normalizzazione quel numero sostituiva l'intero
        /// primo token del nome esistente, facendo sparire "SR" dal risultato.
        /// <list type="bullet">
        /// <item>"1234567" → "SR1234567" (prefisso assente, aggiunto).</item>
        /// <item>"SR1234567" → "SR1234567" (già presente, non duplicato).</item>
        /// <item>"sr1234567" → "SR1234567" (presente ma non in maiuscolo: normalizzato, perché il
        /// resto della grammatica cerca il marcatore "SR" con maiuscole esatte, senza
        /// <c>IgnoreCase</c> — vedi <c>LogDumpFolderName.FolderPrefixRegex</c>).</item>
        /// </list>
        /// </summary>
        internal static string NormalizeTicketPrefix(string? ticket)
        {
            string trimmed = ticket?.Trim() ?? string.Empty;
            if (trimmed.Length == 0) return trimmed;

            string withoutPrefix = trimmed.StartsWith("SR", StringComparison.OrdinalIgnoreCase)
                ? trimmed[2..]
                : trimmed;

            return "SR" + withoutPrefix;
        }

        private async void OnAggiornaData(object? parameter)
        {
            // Operazione su file di IMC AV Milano: finché non finisce, il cantiere non si cambia (DESIGN_CANTIERI.md §7.5).
            using var operazione = Core.Cantieri.CantiereManager.SegnaOperazione(Core.Cantieri.SiteId.Milano, "rinomina della data di una cartella");

            if (SelectedItem == null)
                return;

            string path = SelectedItem.Percorso;
            if (!Directory.Exists(path))
                return;

            try
            {
                var plan = await System.Threading.Tasks.Task.Run(() =>
                {
                    var operations = new System.Collections.Generic.List<(string OldPath, string NewPath)>();
                    var subDirs = Directory.GetDirectories(path);
                    string todayString = DateTime.Now.ToString("ddMMyy");
                    foreach (var subDir in subDirs)
                    {
                        var dirInfo = new DirectoryInfo(subDir);
                        string currentName = dirInfo.Name;

                        var match = MyDateRegex().Match(currentName);
                        if (match.Success)
                        {
                            string newName = string.Concat(currentName.AsSpan(0, match.Index), todayString, currentName.AsSpan(match.Index + match.Length));
                            string? parentFolder = dirInfo.Parent?.FullName;
                            if (parentFolder != null)
                            {
                                string newPath = Path.Combine(parentFolder, newName);
                                if (dirInfo.FullName != newPath)
                                {
                                    operations.Add((dirInfo.FullName, newPath));
                                }
                            }
                        }
                    }
                    return operations;
                });

                if (plan.Count == 0)
                    return;

                if (!RenamePreviewDialog.Confirm(System.Windows.Application.Current?.MainWindow, plan))
                    return;

                await System.Threading.Tasks.Task.Run(() =>
                {
                    foreach (var (oldPath, newPath) in plan)
                    {
                        Directory.Move(oldPath, newPath);
                    }
                });

                RenamerLog.RecordBatch(RenameBatchKind.HomeData, plan);
                RegistroAttivita.Predefinito.Registra(TipoAttivita.Rinomina, "Data aggiornata", Path.GetFileName(path));

                await ReloadAndPreserveStateAsync();
            }
            catch (Exception ex)
            {
                System.Windows.MessageBox.Show($"Errore durante l'aggiornamento della data:\n{ex.Message}", "Errore", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Error);
            }
        }

        private async void OnAnnullaRinomina(object? parameter)
        {
            // Operazione su file di IMC AV Milano: finché non finisce, il cantiere non si cambia (DESIGN_CANTIERI.md §7.5).
            using var operazione = Core.Cantieri.CantiereManager.SegnaOperazione(Core.Cantieri.SiteId.Milano, "annullamento dell'ultima rinomina");

            RenameUndoResult result;
            try
            {
                result = await System.Threading.Tasks.Task.Run(() =>
                    RenamerLog.UndoLastBatch(RenameBatchKind.HomeTicket, RenameBatchKind.HomeData, RenameBatchKind.PdfRename));
            }
            catch (Exception ex)
            {
                // Database non apribile o cartella bloccata: da questo async void l'eccezione arrivava al
                // dispatcher e chiudeva l'applicazione.
                System.Windows.MessageBox.Show($"Errore durante l'annullamento della rinomina:\n{ex.Message}", "Errore", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Error);
                return;
            }

            if (!result.BatchFound)
            {
                System.Windows.MessageBox.Show("Nessuna rinomina da annullare.", "Info", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Information);
                return;
            }

            if (result.Errors.Count > 0)
            {
                string msg = $"Ripristinati {result.Restored} nomi. Alcuni non sono stati ripristinati:\n\n" + string.Join("\n", result.Errors);
                System.Windows.MessageBox.Show(msg, "Attenzione", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Warning);
            }
            else
            {
                RegistroAttivita.Predefinito.Registra(TipoAttivita.Annullamento, "Rinomina annullata",
                    result.Restored == 1 ? "1 nome" : $"{result.Restored} nomi");
                System.Windows.MessageBox.Show($"Rinomina annullata: {result.Restored} nomi ripristinati come prima.", "Fatto", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Information);
            }

            await ReloadAndPreserveStateAsync();
        }

        private async void OnZip(object? parameter)
        {
            // Operazione su file di IMC AV Milano: finché non finisce, il cantiere non si cambia (DESIGN_CANTIERI.md §7.5).
            using var operazione = Core.Cantieri.CantiereManager.SegnaOperazione(Core.Cantieri.SiteId.Milano, "archiviazione in ZIP");

            if (SelectedItem == null)
                return;

            string path = SelectedItem.Percorso;
            if (!Directory.Exists(path))
                return;

            IsLoading = true;
            LoadingMessage = "Archiviazione in corso...";
            try
            {
                // IProgress<T> cattura il SynchronizationContext della UI al momento della
                // costruzione: Report() dal thread pool marshalla automaticamente su Dispatcher,
                // come richiesto da §6.5 (le assegnazioni a proprietà osservabili devono restare
                // sul thread giusto, qui lo sono per costruzione invece che per affidamento a WPF).
                IProgress<(int Current, int Total)> progress = new Progress<(int Current, int Total)>(p =>
                    LoadingMessage = $"Archiviazione {p.Current} di {p.Total}...");

                int cartelleArchiviabili = await System.Threading.Tasks.Task.Run(() =>
                {
                    // Solo le cartelle "SR{ticket} LOG ..." / "SR{ticket} DUMP ...": qualunque altra
                    // sottocartella (es. "ETR1000-117") resta fuori dallo ZIP.
                    var cartelle = LogDumpZipArchiver.TrovaCartelleDaArchiviare(path);
                    for (int i = 0; i < cartelle.Count; i++)
                    {
                        string zipFilePath = LogDumpZipArchiver.PercorsoArchivio(cartelle[i]);

                        // Se il file zip non esiste già, crealo
                        if (!File.Exists(zipFilePath))
                        {
                            LogDumpZipArchiver.CreaArchivio(cartelle[i], zipFilePath);
                        }
                        progress.Report((i + 1, cartelle.Count));
                    }
                    return cartelle.Count;
                });

                if (cartelleArchiviabili == 0)
                {
                    IsLoading = false;
                    System.Windows.MessageBox.Show(
                        $"Nessuna cartella LOG o DUMP da archiviare in:\n{path}\n\nVengono archiviate solo le cartelle il cui nome inizia con \"SR<ticket> LOG\" o \"SR<ticket> DUMP\". Nessun file ZIP è stato creato.",
                        "Attenzione", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Warning);
                    return;
                }

                RegistroAttivita.Predefinito.Registra(TipoAttivita.Zip, cartelleArchiviabili == 1 ? "1 cartella archiviata in ZIP" : $"{cartelleArchiviabili} cartelle archiviate in ZIP", Path.GetFileName(path));
                System.Windows.MessageBox.Show("Archiviazione Zip completata con successo!", "Successo", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                System.Windows.MessageBox.Show($"Errore durante la creazione dei file Zip:\n{ex.Message}", "Errore", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Error);
            }
            finally
            {
                IsLoading = false;
            }
        }

        /// <summary>
        /// "LOG e DUMP in rete": invia al server configurato in locale i file <c>.zip</c> presenti
        /// direttamente nella cartella madre selezionata (sottocartelle e altri file ignorati), nella
        /// sola directory iniziale del server, senza mai sovrascrivere, rinominare o eliminare nulla
        /// sul server. Le copie locali degli archivi restano dove sono.
        /// </summary>
        private async void OnLogDumpRete(object? parameter)
        {
            // Operazione su file di IMC AV Milano: finché non finisce, il cantiere non si cambia (DESIGN_CANTIERI.md §7.5).
            using var operazione = Core.Cantieri.CantiereManager.SegnaOperazione(Core.Cantieri.SiteId.Milano, "invio dei LOG e DUMP in rete");

            if (SelectedItem == null)
                return;

            string path = SelectedItem.Percorso;
            if (!Directory.Exists(path))
                return;

            var store = Rete.ConfigurazioneReteStore.Predefinito();
            if (!store.TryCarica(out var salvata, out var erroreLettura) || salvata is null || !salvata.Completa)
            {
                string avviso = erroreLettura
                    ?? "La connessione al server non è ancora configurata su questo PC. Inserisci i dati e premi \"Salva localmente\", poi l'invio partirà.";
                if (!ApriImpostazioniRete(avviso))
                    return;

                if (!store.TryCarica(out salvata, out _) || salvata is null || !salvata.Completa)
                    return;
            }

            Rete.ConfigurazioneRete configurazione = salvata;

            IReadOnlyList<string> zip;
            try
            {
                zip = await System.Threading.Tasks.Task.Run(() => Rete.CaricamentoReteService.TrovaZipDaInviare(path));
            }
            catch (Exception ex)
            {
                System.Windows.MessageBox.Show($"Impossibile leggere la cartella:\n{ex.Message}", "Errore", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Error);
                return;
            }

            if (zip.Count == 0)
            {
                System.Windows.MessageBox.Show(
                    $"Nessun file .zip nella cartella:\n{path}\n\nEsegui prima \"Zip\". Non è stata aperta alcuna connessione al server.",
                    "Attenzione", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Warning);
                return;
            }

            var conferma = System.Windows.MessageBox.Show(
                $"Verranno inviati {zip.Count} file .zip nella cartella iniziale del server ({Rete.ConfigurazioneRete.Etichetta(configurazione.Protocollo)}):\n\n" +
                ElencoPuntato(zip.Select(Path.GetFileName).OfType<string>().ToList(), 15) +
                "\n\nI file già presenti sul server verranno saltati: sul server nessun file viene sovrascritto, rinominato o eliminato.\n\nProcedere?",
                "Conferma invio", System.Windows.MessageBoxButton.YesNo, System.Windows.MessageBoxImage.Question);
            if (conferma != System.Windows.MessageBoxResult.Yes)
                return;

            var log = Rete.CaricamentoReteLog.Predefinito();
            var servizio = new Rete.CaricamentoReteService(log);
            var dispatcher = System.Windows.Application.Current.Dispatcher;
            var finestra = System.Windows.Application.Current.MainWindow;

            // Chiamata dal thread della connessione quando il server presenta un'identità non ancora
            // approvata: la domanda va sul thread UI, e un "Sì" viene ricordato nel file locale.
            bool Approva(Rete.IdentitaServer identita) => dispatcher.Invoke(() =>
            {
                bool approvata = Rete.ApprovazioneIdentitaServer.Chiedi(finestra, configurazione, identita);
                if (approvata)
                {
                    try
                    {
                        store.Salva(configurazione with { ImprontaServer = identita.Impronta });
                    }
                    catch (Exception ex)
                    {
                        log.Scrivi($"IMPRONTA NON SALVATA | {ex.Message}");
                    }
                }
                return approvata;
            });

            IProgress<Rete.AvanzamentoInvio> avanzamento = new Progress<Rete.AvanzamentoInvio>(a =>
                LoadingMessage = $"Invio {a.Indice} di {a.Totale}: {a.Nome} ({a.Percentuale}%)");

            IsLoading = true;
            LoadingMessage = "Connessione al server...";
            Rete.RiepilogoInvio riepilogo;
            try
            {
                riepilogo = await System.Threading.Tasks.Task.Run(() => servizio.Invia(configurazione, zip, Approva, avanzamento));
            }
            catch (Exception ex)
            {
                System.Windows.MessageBox.Show($"Errore durante l'invio:\n{ex.Message}", "Errore", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Error);
                return;
            }
            finally
            {
                IsLoading = false;
            }

            if (riepilogo.Inviati.Count > 0)
            {
                RegistroAttivita.Predefinito.Registra(TipoAttivita.Rete,
                    riepilogo.Inviati.Count == 1 ? "1 ZIP inviato in rete" : $"{riepilogo.Inviati.Count} ZIP inviati in rete", Path.GetFileName(path));

                // Anche nel centro notifiche: l'invio può durare minuti, e intanto si è passati ad altro.
                int errori = riepilogo.Errori.Count;
                CentroNotifiche.Predefinito.Aggiungi(
                    riepilogo.Inviati.Count == 1 ? "1 ZIP inviato in rete" : $"{riepilogo.Inviati.Count} ZIP inviati in rete",
                    Path.GetFileName(path) + (errori == 0 ? " · nessun errore" : errori == 1 ? " · 1 non inviato" : $" · {errori} non inviati"),
                    IconeNotifica.InvioRete, errori == 0 ? TonoNotifica.Successo : TonoNotifica.Attenzione,
                    new DestinazioneNotifica("interventi", path), cantiere: Core.Cantieri.SiteId.Milano);
            }
            MostraRiepilogoInvio(riepilogo, log.Percorso);

            // Il registro degli invii non è in LOG & DUMP, quindi nessun evento lo segnala: avanzamento e stato degli ZIP
            // ("Sul server") si rileggono qui.
            await ReloadAndPreserveStateAsync();
        }

        private static void MostraRiepilogoInvio(Rete.RiepilogoInvio riepilogo, string percorsoRegistro)
        {
            if (riepilogo.ErroreConnessione is not null)
            {
                System.Windows.MessageBox.Show(
                    $"Connessione al server non riuscita:\n{riepilogo.ErroreConnessione}\n\nNessun file è stato inviato.",
                    "Errore di connessione", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Error);
                return;
            }

            var testo = new System.Text.StringBuilder();
            testo.AppendLine($"Inviati al server: {riepilogo.Inviati.Count} di {riepilogo.Totale}");

            if (riepilogo.GiaPresenti.Count > 0)
            {
                testo.AppendLine();
                testo.AppendLine($"Già presenti sul server, saltati e lasciati intatti: {riepilogo.GiaPresenti.Count}");
                testo.AppendLine(ElencoPuntato(riepilogo.GiaPresenti, 10));
            }

            if (riepilogo.Errori.Count > 0)
            {
                testo.AppendLine();
                testo.AppendLine($"Non inviati per errore: {riepilogo.Errori.Count}");
                testo.AppendLine(ElencoPuntato(riepilogo.Errori.Select(e => $"{e.Nome}: {e.Motivo}").ToList(), 10));
            }

            testo.AppendLine();
            testo.Append($"Registro: {percorsoRegistro}");

            System.Windows.MessageBox.Show(
                testo.ToString(),
                "Esito LOG e DUMP in rete",
                System.Windows.MessageBoxButton.OK,
                riepilogo.Errori.Count > 0 ? System.Windows.MessageBoxImage.Warning : System.Windows.MessageBoxImage.Information);
        }

        private static string ElencoPuntato(IReadOnlyList<string> voci, int massimo)
        {
            string elenco = string.Join("\n", voci.Take(massimo).Select(v => "• " + v));
            return voci.Count > massimo ? $"{elenco}\n… e altri {voci.Count - massimo}" : elenco;
        }

        /// <summary>
        /// Apre la finestra delle impostazioni di connessione. Restituisce <see langword="true"/> se
        /// l'utente ha salvato.
        /// </summary>
        private static bool ApriImpostazioniRete(string? avviso)
        {
            var dialog = new Rete.ImpostazioniReteDialog(Rete.ConfigurazioneReteStore.Predefinito(), avviso)
            {
                Owner = System.Windows.Application.Current?.MainWindow
            };
            return dialog.ShowDialog() == true;
        }

        /// <summary>
        /// Apre il dialog di verifica percorsi (Interventi 1.6/4.4 di PROJECT_MEMORY.md §6). La
        /// scansione vera e propria gira dentro <see cref="HealthCheckPathsDialog"/> stesso (thread
        /// pool, con il proprio overlay di attesa): qui il comando si limita a mostrare la finestra
        /// modale, senza duplicare la logica di caricamento.
        /// </summary>
        private void OnVerificaPercorsi(object? parameter)
        {
            var dialog = new HealthCheckPathsDialog
            {
                Owner = System.Windows.Application.Current?.MainWindow
            };
            dialog.ShowDialog();
        }

        /// <summary>
        /// Reset a fabbrica: conferma esplicita, poi <see cref="FactoryResetService.AvviaReset"/> e
        /// chiusura immediata dell'applicazione — l'helper esterno attende la fine di questo processo
        /// prima di spostare la cartella dati e riavviare l'eseguibile.
        ///
        /// <para>
        /// Nessuna scrittura né altro dialog dopo <c>AvviaReset</c>: da quel momento l'helper è già in
        /// attesa, e qualunque cosa toccasse ancora la cartella dati rischierebbe di tenerne occupato un
        /// file proprio mentre va spostata.
        /// </para>
        /// </summary>
        private void OnResetFabbrica(object? parameter)
        {
            var conferma = System.Windows.MessageBox.Show(
                "Verranno rimossi tutti i dati locali di questa applicazione:\n\n" +
                "• destinatari mail configurati\n" +
                "• scorciatoie, percorsi Hitachi e Verifiche\n" +
                "• database locali (flotte, rubrica)\n" +
                "• storico delle rinomine\n\n" +
                "L'applicazione si chiuderà e si riaprirà come al primo avvio su un PC nuovo, con i dati " +
                "predefiniti di questa versione.\n\n" +
                "La cartella attuale non viene cancellata: resta come copia di sicurezza datata, accanto a quella dati.\n\n" +
                "Procedere?",
                "Reset a fabbrica",
                System.Windows.MessageBoxButton.YesNo,
                System.Windows.MessageBoxImage.Warning,
                System.Windows.MessageBoxResult.No);

            if (conferma != System.Windows.MessageBoxResult.Yes) return;

            try
            {
                FactoryResetService.AvviaReset();
            }
            catch (Exception ex)
            {
                System.Windows.MessageBox.Show(
                    $"Reset a fabbrica non eseguito:\n{ex.Message}\n\nNessun dato è stato modificato.",
                    "Errore",
                    System.Windows.MessageBoxButton.OK,
                    System.Windows.MessageBoxImage.Error);
                return;
            }

            System.Windows.Application.Current?.Shutdown();
        }

        /// <summary>
        /// <c>internal</c> (era <c>private</c>) solo perché <see cref="PathHealthCheckService"/> la
        /// riusa per verificare la stessa cartella di rete invece di duplicarne la logica di
        /// risoluzione multi-radice.
        ///
        /// <para>
        /// La scansione delle radici candidate (Desktop, userProfile, variabili d'ambiente OneDrive,
        /// cartelle <c>OneDrive*</c>) è delegata a <see cref="Core.HitachiPathResolver.CandidateBaseRoots"/>
        /// invece di restare duplicata qui (§6.1-quadragies di PROJECT_MEMORY.md: la stessa logica
        /// serviva anche a <c>HitachiPathsManager</c> e <c>VerifichePathsManager</c>, con il rischio già
        /// visto altrove in questo file di farle divergere in silenzio). Restano proprie di questo
        /// metodo solo le due varianti di sotto-percorso — con e senza <c>"Hitachi Group"</c> in mezzo —
        /// perché <c>HitachiPathResolver.ResolveRoot</c> conosce solo la prima forma.
        /// </para>
        /// </summary>
        internal static string GetLogDumpReteBasePath()
        {
            string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string[] subPaths = [
                Path.Combine("Hitachi Group", "SSB_SST - LOG_DUMP_per_Reale"),
                "SSB_SST - LOG_DUMP_per_Reale"
            ];

            foreach (var root in Core.HitachiPathResolver.CandidateBaseRoots())
            {
                foreach (var sub in subPaths)
                {
                    string candidate = Path.Combine(root, sub);
                    if (Directory.Exists(candidate))
                        return candidate;
                }
            }

            return Path.Combine(userProfile, "Hitachi Group", "SSB_SST - LOG_DUMP_per_Reale");
        }

        private async void OnElimina(object? parameter)
        {
            // Operazione su file di IMC AV Milano: finché non finisce, il cantiere non si cambia (DESIGN_CANTIERI.md §7.5).
            using var operazione = Core.Cantieri.CantiereManager.SegnaOperazione(Core.Cantieri.SiteId.Milano, "eliminazione di una cartella");

            if (SelectedItem == null)
                return;

            string path = SelectedItem.Percorso;
            
            var result = System.Windows.MessageBox.Show(
                $"Sei sicuro di voler eliminare definitivamente la cartella '{SelectedItem.TipoTreno}' e tutto il suo contenuto?\n\nL'operazione non può essere annullata.", 
                "Conferma Eliminazione", 
                System.Windows.MessageBoxButton.YesNo, 
                System.Windows.MessageBoxImage.Warning);
                
            if (result == System.Windows.MessageBoxResult.Yes)
            {
                IsLoading = true;
                LoadingMessage = "Eliminazione in corso...";
                try
                {
                    // L'intera eliminazione (scansione ricorsiva degli attributi + Directory.Delete)
                    // girava sul thread UI: su una cartella LOG/DUMP con migliaia di file la
                    // finestra restava congelata e Windows la marcava "Non risponde".
                    // Spostata sul thread pool; le eccezioni risalgono comunque all'await e
                    // finiscono nello stesso catch di prima.
                    // Nessun conteggio "N di M" qui (a differenza di zip/spostamento rete, §6, punto
                    // 4.2): Directory.Delete(path, true) è una singola chiamata indivisibile, ed
                    // enumerare prima i file solo per calcolare un totale raddoppierebbe l'I/O senza
                    // un beneficio reale di percezione — l'operazione è già la più veloce delle tre.
                    await System.Threading.Tasks.Task.Run(() =>
                    {
                        if (!Directory.Exists(path)) return;

                        // Rimuovi l'attributo di sola lettura dai file e dalle cartelle (spesso impostato da OneDrive o da file scaricati)
                        var dirInfo = new DirectoryInfo(path);
                        foreach (var file in dirInfo.EnumerateFiles("*", SearchOption.AllDirectories))
                        {
                            file.Attributes &= ~FileAttributes.ReadOnly;
                        }
                        foreach (var dir in dirInfo.EnumerateDirectories("*", SearchOption.AllDirectories))
                        {
                            dir.Attributes &= ~FileAttributes.ReadOnly;
                        }
                        dirInfo.Attributes &= ~FileAttributes.ReadOnly;

                        // Il 'true' serve per eliminare la cartella e tutto il suo contenuto (file zip, sottocartelle, ecc.)
                        Directory.Delete(path, true);
                    });

                    RegistroAttivita.Predefinito.Registra(TipoAttivita.Eliminazione, "Cartella eliminata", Path.GetFileName(path));

                    // Ricarichiamo la lista per far sparire la cartella eliminata dalla UI
                    await LoadPendingItemsAsync();
                }
                catch (Exception ex)
                {
                    System.Windows.MessageBox.Show($"Errore durante l'eliminazione:\n{ex.Message}", "Errore", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Error);
                }
                finally
                {
                    IsLoading = false;
                }
            }
        }
    }
}
