using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Data;
using System.Windows.Input;
using PersonalAutomationTool.Shell.Infrastruttura;
using PersonalAutomationTool.Shell.Siti;
using PersonalAutomationTool.Sites.ImcFiorenza.Interventi;
using PersonalAutomationTool.Sites.ImcFiorenza.Lavoro;
using PersonalAutomationTool.Sites.ImcFiorenza.ReportInterventi;
using PersonalAutomationTool.Sites.ImcFiorenza.Strumenti;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Pagine
{
    /// <summary>Un intervento nell'elenco.</summary>
    public sealed class VoceIntervento : ViewModelBase
    {
        private Intervento _intervento;
        private FaseIntervento _fase;
        private bool _concluso;

        internal VoceIntervento(Intervento intervento) => (_intervento, _fase, _concluso) = (intervento, FaseIntervento.Di(intervento), intervento.Concluso);

        public string Id => _intervento.Id;
        public string Titolo => _intervento.Titolo;
        public string Dettagli => $"{_intervento.Giorno.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)} · {_intervento.Impianto}";
        public string Ticket => string.Join(" e ", _intervento.Lavori.Select(l => $"SR{l.Ticket}"));
        public string Stato => _fase.Testo;
        public LivelloStato Livello => _fase.Livello;
        public bool Concluso => _concluso;

        /// <summary>Tutte le parole cercate sono da qualche parte: treno, ticket, impianto, giorno, tecnico, avaria.</summary>
        internal bool Corrisponde(string ricerca) => ricerca.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .All(p => $"{Titolo} {Ticket} {Dettagli} {Stato} {_intervento.Tipo} {_intervento.Tecnico} {_intervento.Avaria}".Contains(p, StringComparison.CurrentCultureIgnoreCase));

        internal void Aggiorna(Intervento intervento)
        {
            if (ReferenceEquals(intervento, _intervento)) return;
            (_intervento, _fase, _concluso) = (intervento, FaseIntervento.Di(intervento), intervento.Concluso);
            OnPropertyChanged(string.Empty);
        }

        public override string ToString() => $"{Titolo}, {Stato}"; // è il nome della riga per chi usa un lettore di schermo
    }

    /// <summary>Ciò che la pagina «Interventi» chiede a Windows.</summary>
    /// <param name="Conferma">Una domanda Sì/No; vero per Sì.</param>
    /// <param name="ScegliFile">Uno o più file; vuoto se l'utente annulla.</param>
    /// <param name="Apri">Apre un file o una cartella; null se si è aperto, altrimenti il motivo.</param>
    /// <param name="Avvisa">Dice com'è andata, e aspetta che l'utente lo legga.</param>
    internal sealed record DialoghiInterventi(Func<string, bool> Conferma, Func<string, IReadOnlyList<string>> ScegliFile, Func<string, string?> Apri, Action<string, TonoEsito> Avvisa)
    {
        public static DialoghiInterventi DiWindows() => new(
            Conferma: domanda => MessageBox.Show(domanda, "Interventi", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes,
            ScegliFile: titolo =>
            {
                var dialogo = new Microsoft.Win32.OpenFileDialog { Title = titolo, Filter = "Documenti PDF (*.pdf)|*.pdf|Tutti i file (*.*)|*.*", Multiselect = true };
                bool? scelta = Application.Current?.MainWindow is { } finestra ? dialogo.ShowDialog(finestra) : dialogo.ShowDialog();
                return scelta == true ? dialogo.FileNames : [];
            },
            Apri: DialoghiWork.DiWindows().Apri,
            Avvisa: (testo, tono) => MessageBox.Show(testo, tono switch { TonoEsito.Fatto => "Successo", TonoEsito.Avviso => "Attenzione", _ => "Errore" }, MessageBoxButton.OK,
                tono switch { TonoEsito.Fatto => MessageBoxImage.Information, TonoEsito.Avviso => MessageBoxImage.Warning, _ => MessageBoxImage.Error }));
    }

    /// <summary>
    /// La pagina «Interventi» di IMC Fiorenza: i lavori cominciati con «Nuovo intervento», i dati di quello scelto e i comandi che ne ricavano
    /// documenti, archivi, invio in rete e mail, uno alla volta o tutti insieme. Vive quanto l'attivazione del sito. Dal thread UI; disco, Excel,
    /// rete e Outlook fuori.
    /// </summary>
    public sealed class InterventiViewModel : ViewModelBase
    {
        private static readonly TimeSpan AttesaScrittura = TimeSpan.FromMilliseconds(250);

        private readonly ArchivioInterventi _archivio;
        private readonly CatenaIntervento _catena;
        private readonly Func<IReadOnlyList<Strumento>> _strumenti;
        private readonly CartellaWork _work;
        private readonly ProfiloFiorenza _profilo;
        private readonly Func<string, IDisposable> _iniziaOperazione;
        private readonly Action<string, Exception?> _anomalia;
        private readonly DialoghiInterventi _dialoghi;
        private readonly List<IDisposable> _sottoscrizioni = [];
        private CancellationTokenSource? _annullamento;
        private Task _lavoro = Task.CompletedTask;
        private int _richiestaStato;
        private bool _fermato;

        /// <param name="iniziaOperazione">Segna un lavoro in corso: finché dura, il cantiere non si può lasciare.</param>
        /// <param name="strumenti">Gli strumenti del cantiere, dal database.</param>
        internal InterventiViewModel(ArchivioInterventi archivio, CatenaIntervento catena, GestioneReport report, Func<IReadOnlyList<Strumento>> strumenti, CartellaWork work, ProfiloFiorenza profilo, EventBus bus,
                                     Func<string, IDisposable> iniziaOperazione, Action<string, Exception?> anomalia, DialoghiInterventi dialoghi)
        {
            (_archivio, _catena, _work, _profilo, _iniziaOperazione, _anomalia, _dialoghi) = (archivio, catena, work, profilo, iniziaOperazione, anomalia, dialoghi);
            _strumenti = strumenti;
            Report = new ReportInterventiViewModel(report, dialoghi, () => NomiFiorenza.Tecnico(profilo.Cognome, profilo.Nome), iniziaOperazione, anomalia, ScrittoNelReport);
            Visibili = CollectionViewSource.GetDefaultView(Elenco);
            Visibili.Filter = v => ((VoceIntervento)v).Corrisponde(Ricerca);

            CompletaCommand = Comando("completamento di un intervento", async (id, avanzamento, annullamento) =>
            {
                var (esiti, daFirmare) = await _catena.TuttoAsync(id, avanzamento, annullamento);
                foreach (string file in daFirmare) _dialoghi.Apri(file); // si apre da sola la DDC da firmare
                return esiti;
            });
            DocumentiCommand = Comando("compilazione dei documenti", _catena.DocumentiAsync);
            ArchiviCommand = Comando("compressione di LOG e DUMP", _catena.ArchiviAsync);
            ReteCommand = Comando("invio di LOG e DUMP in rete", _catena.ReteAsync);
            MailCommand = Comando("preparazione delle mail", _catena.MailAsync);
            ApriSchedaCommand = new RelayCommand(p => { if (p is PassoIntervento passo) Scheda = passo.Scheda; });
            AnnullaCommand = new RelayCommand(_ => _annullamento?.Cancel(), _ => InCorso);
            ApriCartellaCommand = new RelayCommand(_ => ApriCartella(), _ => Dettaglio is not null);
            AllegaCommand = new RelayCommand(_ => _ = AggiungiFileAsync(_dialoghi.ScegliFile("Scegli gli ordini di lavoro e gli altri file da allegare")), _ => Dettaglio is not null && !InCorso);
            TogliCommand = new RelayCommand(_ => Togli(), _ => Dettaglio is not null && !InCorso);

            Allinea();
            _sottoscrizioni.Add(bus.Sottoscrivi<InterventiCambiati>(OnCambiati));
        }

        public ICommand CompletaCommand { get; }
        public ICommand DocumentiCommand { get; }
        public ICommand ArchiviCommand { get; }
        public ICommand ReteCommand { get; }
        public ICommand MailCommand { get; }
        public ICommand AnnullaCommand { get; }
        public ICommand ApriCartellaCommand { get; }
        public ICommand AllegaCommand { get; }
        public ICommand TogliCommand { get; }

        /// <summary>«Nuovo intervento».</summary>
        public ICommand? NuovoCommand { get; init; }

        /// <summary>L'icona accanto a «Invia in rete»: la finestra della connessione.</summary>
        public ICommand? ConfiguraReteCommand { get; init; }

        /// <summary>Apre la pagina di un documento con i dati dell'intervento.</summary>
        internal Action<Intervento, DocumentoPrevisto>? Correggi { get; init; }

        /// <summary>Un lavoro è finito: intervento e resoconto, per la notifica.</summary>
        internal Action<Intervento, IReadOnlyList<VoceEsito>>? Finito { get; init; }

        /// <summary>Quanti sono ancora aperti è cambiato.</summary>
        internal Action<int>? ApertiCambiati { get; init; }

        /// <summary>La scheda del Report Interventi.</summary>
        public ReportInterventiViewModel Report { get; }

        private SchedaIntervento _scheda;
        /// <summary>La scheda aperta: resta quella anche passando a un altro intervento.</summary>
        public SchedaIntervento Scheda
        {
            get => _scheda;
            set
            {
                _scheda = value;
                foreach (var scheda in Dettaglio?.Schede ?? []) scheda.Aperta = scheda.Scheda == value;
                MostraReport();
            }
        }

        /// <summary>Apre la scheda nel parametro (<see cref="PassoIntervento"/>).</summary>
        public ICommand ApriSchedaCommand { get; }

        /// <summary>Dal più recente.</summary>
        public ObservableCollection<VoceIntervento> Elenco { get; } = [];

        /// <summary>Quelli che corrispondono alla ricerca.</summary>
        public ICollectionView Visibili { get; }

        private string _ricerca = string.Empty;
        public string Ricerca
        {
            get => _ricerca;
            set
            {
                if (!SetProperty(ref _ricerca, value ?? string.Empty)) return;
                Visibili.Refresh();
                OnPropertyChanged(nameof(Scelto)); // tornato visibile, è di nuovo la riga accesa
                OnPropertyChanged(nameof(NessunoTrovato));
            }
        }
        public bool NessunoTrovato => Elenco.Count > 0 && Visibili.IsEmpty;

        /// <summary>I primi ancora da finire, per la Panoramica.</summary>
        public IReadOnlyList<VoceIntervento> Aperti => [.. Elenco.Where(v => !v.Concluso).Take(5)];
        public int NumeroAperti => Elenco.Count(v => !v.Concluso);
        public bool HaAperti => NumeroAperti > 0;
        public bool Vuoto => Elenco.Count == 0;

        private VoceIntervento? _scelto;
        public VoceIntervento? Scelto
        {
            get => _scelto;
            set
            {
                if (value is null && _scelto is not null && Elenco.Contains(_scelto)) return; // la ricerca l'ha nascosto: resta aperto
                if (!SetProperty(ref _scelto, value)) return;
                if (!InCorso) Esiti = [];
                Dettaglio = value is not null && _archivio.Trova(value.Id) is { } intervento
                    ? new DettaglioInterventoViewModel(_archivio, intervento, l => _ = ScegliOrdineAsync(l), TogliAllegato, new SceltaStrumentiViewModel(_strumenti, _anomalia)) : null;
                Scheda = _scheda;
                _ = AggiornaStatoAsync();
            }
        }

        private DettaglioInterventoViewModel? _dettaglio;
        public DettaglioInterventoViewModel? Dettaglio { get => _dettaglio; private set { if (SetProperty(ref _dettaglio, value)) OnPropertyChanged(nameof(HaDettaglio)); } }
        public bool HaDettaglio => Dettaglio is not null;

        private bool _inCorso;
        public bool InCorso { get => _inCorso; private set { if (SetProperty(ref _inCorso, value)) CommandManager.InvalidateRequerySuggested(); } }

        private string _avanzamento = string.Empty;
        public string Avanzamento { get => _avanzamento; private set => SetProperty(ref _avanzamento, value); }

        private IReadOnlyList<VoceEsito> _esiti = [];
        /// <summary>Com'è andato l'ultimo lavoro sull'intervento a video.</summary>
        public IReadOnlyList<VoceEsito> Esiti { get => _esiti; private set => SetProperty(ref _esiti, value); }

        // ------------------------------------------------------------------ elenco

        /// <summary>Un intervento appena creato: diventa quello a video.</summary>
        internal void Comincia(Intervento intervento, string messaggio)
        {
            var aggiunto = _archivio.Aggiungi(intervento);
            Allinea();
            Ricerca = string.Empty;
            Scegli(aggiunto.Id);
            Scheda = SchedaIntervento.Dati;
            Esiti = [new(TonoEsito.Fatto, messaggio)];
        }

        internal void Scegli(string id)
        {
            if (Elenco.FirstOrDefault(v => v.Id == id) is { } voce) Scelto = voce;
        }

        private void OnCambiati(InterventiCambiati evento)
        {
            if (_fermato) return;
            Allinea();
            if (Dettaglio is not { } dettaglio || dettaglio.Id != evento.Id || _archivio.Trova(evento.Id) is not { } intervento) return;
            dettaglio.Aggiorna(intervento);
            _ = AggiornaStatoAsync(conCalma: true);
        }

        /// <summary>L'elenco a video come l'archivio, toccando solo ciò che è diverso: la riga scelta resta scelta.</summary>
        private void Allinea()
        {
            var interventi = _archivio.Tutti;
            for (int n = 0; n < interventi.Count; n++)
            {
                if (n < Elenco.Count && Elenco[n].Id == interventi[n].Id)
                {
                    Elenco[n].Aggiorna(interventi[n]);
                    continue;
                }
                var voce = Elenco.Skip(n).FirstOrDefault(v => v.Id == interventi[n].Id);
                if (voce is null) Elenco.Insert(n, new VoceIntervento(interventi[n]));
                else
                {
                    Elenco.Move(Elenco.IndexOf(voce), n);
                    voce.Aggiorna(interventi[n]);
                }
            }
            while (Elenco.Count > interventi.Count) Elenco.RemoveAt(Elenco.Count - 1);

            if (Scelto is null || !Elenco.Contains(Scelto)) Scelto = Elenco.FirstOrDefault();
            foreach (string proprieta in new[] { nameof(Aperti), nameof(NumeroAperti), nameof(HaAperti), nameof(Vuoto), nameof(NessunoTrovato) }) OnPropertyChanged(proprieta);
            ApertiCambiati?.Invoke(NumeroAperti);
        }

        private void Togli()
        {
            if (Dettaglio is not { } dettaglio ||
                !_dialoghi.Conferma($"Togliere «{dettaglio.Titolo}» dall'elenco?\n\nCartelle, documenti e archivi in work restano dove sono.")) return;
            _archivio.Togli(dettaglio.Id);
            Allinea();
        }

        // ------------------------------------------------------------------ stato

        /// <summary>
        /// Riguarda che cosa c'è in «work»: quando la pagina è a video, quando si torna sulla finestra (es. dopo aver firmato la DDC) e a ogni
        /// modifica. Le richieste ravvicinate si riducono all'ultima.
        /// </summary>
        /// <param name="conCalma">Chi scrive in un campo non fa rileggere il disco a ogni tasto.</param>
        public async Task AggiornaStatoAsync(bool conCalma = false)
        {
            int richiesta = ++_richiestaStato;
            if (_fermato) return;
            if (conCalma) await Task.Delay(AttesaScrittura);
            if (richiesta != _richiestaStato || Dettaglio is not { } dettaglio) return;

            MostraReport();
            var intervento = dettaglio.Intervento;
            string work = _work.Percorso;
            StatoIntervento stato;
            try { stato = await Task.Run(() => StatoIntervento.Leggi(intervento, _profilo, work)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                _anomalia("IMC Fiorenza: stato di un intervento non letto", ex);
                return;
            }
            if (richiesta != _richiestaStato || _fermato || !ReferenceEquals(dettaglio, Dettaglio)) return;
            dettaglio.Mostra(stato, work, Apri, d => Correggi?.Invoke(dettaglio.Intervento, d));
            // Lo si annota adesso: a lavoro finito le cartelle possono non esserci più.
            if (stato.Scaricati && !dettaglio.Intervento.Scaricati) _archivio.Modifica(dettaglio.Id, i => i with { Scaricati = true });
        }

        private void Apri(string percorso)
        {
            if (_dialoghi.Apri(percorso) is { } motivo) Esiti = [new(TonoEsito.Errore, $"«{Path.GetFileName(percorso)}» non si apre: {motivo}")];
        }

        private void ApriCartella()
        {
            if (Dettaglio?.Intervento is not { } intervento) return;
            Apri(intervento.Cartelle.Count == 1 ? Path.Combine(_work.Percorso, intervento.Cartelle[0].Nome) : _work.Percorso);
        }

        // ------------------------------------------------------------------ file

        private async Task ScegliOrdineAsync(LavoroViewModel lavoro)
        {
            if (_dialoghi.ScegliFile($"Scegli l'ordine di lavoro di {lavoro.Titolo}") is [var file, ..]) await AggiungiFileAsync([file], lavoro.Lavoro);
        }

        /// <summary>
        /// File lasciati sulla pagina, o scelti: un ordine di lavoro va alla sua cabina e ne porta l'avviso, il resto si allega alle mail. Tutti si
        /// copiano nella cartella del treno.
        /// </summary>
        /// <param name="scelto">La cabina di cui sono gli ordini di lavoro, qualunque nome abbiano; null per leggerla dal nome.</param>
        internal async Task AggiungiFileAsync(IReadOnlyList<string> file, LavoroCabina? scelto = null)
        {
            if (file.Count == 0 || Dettaglio?.Intervento is not { } intervento) return;
            var esiti = new List<VoceEsito>();
            foreach (string percorso in file)
            {
                string nome = Path.GetFileName(percorso);
                if (Directory.Exists(percorso))
                {
                    esiti.Add(new(TonoEsito.Avviso, $"«{nome}» è una cartella: si allegano solo file."));
                    continue;
                }
                var ordine = OrdineDiLavoro.Leggi(percorso);
                LavoroCabina[] suoi = scelto is not null ? [scelto]
                    : ordine is null ? [] : [.. intervento.Lavori.Where(l => ordine.Tipo == intervento.Tipo && l.Treno == ordine.Treno && ordine.Cabine.Contains(l.Cabina))];
                if (ordine is not null && suoi.Length == 0)
                {
                    esiti.Add(new(TonoEsito.Avviso, $"«{nome}» è l'ordine di lavoro di un altro treno o di un'altra cabina: non è stato aggiunto."));
                    continue;
                }

                try
                {
                    string[] cartelle = [.. (suoi.Length > 0 ? suoi : [.. intervento.Lavori]).Select(intervento.CartellaDi).Distinct().Select(c => Path.Combine(_work.Percorso, c))];
                    await Task.Run(() => { foreach (string cartella in cartelle) FileIntervento.Copia(percorso, cartella); });
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    esiti.Add(new(TonoEsito.Errore, $"«{nome}» non aggiunto: {ex.Message}"));
                    continue;
                }

                _archivio.Modifica(intervento.Id, i => suoi.Length == 0
                    ? i.Allegati.Contains(nome, StringComparer.OrdinalIgnoreCase) ? i : i with { Allegati = [.. i.Allegati, nome] }
                    : suoi.Aggregate(i, (attuale, l) => attuale.Con(l, v => v with { OrdineDiLavoro = nome, Avviso = v.Avviso.Length == 0 && ordine is not null ? ordine.Avviso : v.Avviso })));
                esiti.Add(new(TonoEsito.Fatto, suoi.Length == 0 ? $"«{nome}» si allegherà alle mail" : $"OdL di {string.Join(" e ", suoi.Select(l => $"Cab{l.Cabina}"))}: {nome}"));
            }
            if (Dettaglio?.Id == intervento.Id) Esiti = esiti;
        }

        /// <summary>Il file resta nella cartella del treno: non si allega più.</summary>
        private void TogliAllegato(string nome)
        {
            if (Dettaglio is { } dettaglio) _archivio.Modifica(dettaglio.Id, i => i with { Allegati = [.. i.Allegati.Where(a => a != nome)] });
        }

        // ------------------------------------------------------------------ lavori

        private RelayCommand Comando(string operazione, Func<string, Action<string>, CancellationToken, Task<IReadOnlyList<VoceEsito>>> lavoro) =>
            new(_ => _ = EseguiAsync(operazione, lavoro), _ => Dettaglio is not null && !InCorso);

        /// <summary>Il report si legge solo con la sua scheda aperta: aprirlo costa, e chi lavora sulle altre non ne ha bisogno.</summary>
        private void MostraReport()
        {
            if (Scheda == SchedaIntervento.Report && Dettaglio is { } dettaglio && !_fermato) _ = Report.MostraAsync(dettaglio.Intervento);
        }

        private void ScrittoNelReport(string id, string ticket, string dove)
        {
            if (_archivio.Modifica(id, i => i.TicketNelReport.Contains(ticket) ? i : i with { TicketNelReport = [.. i.TicketNelReport, ticket] }) is { } intervento)
                Finito?.Invoke(intervento, [new(TonoEsito.Fatto, $"Report Interventi scritto: {dove}")]);
        }

        /// <summary>Gli strumenti nel database sono cambiati.</summary>
        internal void RileggiStrumenti() => Dettaglio?.Strumenti.Rileggi();

        internal Task EseguiAsync(string operazione, Func<string, Action<string>, CancellationToken, Task<IReadOnlyList<VoceEsito>>> lavoro) =>
            InCorso || _fermato || Dettaglio is not { } dettaglio ? _lavoro : _lavoro = EseguiOraAsync(dettaglio.Id, operazione, lavoro);

        private async Task EseguiOraAsync(string id, string operazione, Func<string, Action<string>, CancellationToken, Task<IReadOnlyList<VoceEsito>>> lavoro)
        {
            using var annullamento = _annullamento = new CancellationTokenSource();
            using var segnata = _iniziaOperazione(operazione);
            IProgress<string> avanzamento = new Progress<string>(testo => { if (InCorso) Avanzamento = testo; });
            Avanzamento = "Un momento…";
            Esiti = [];
            InCorso = true;
            IReadOnlyList<VoceEsito> esiti;
            try
            {
                esiti = await lavoro(id, avanzamento.Report, annullamento.Token);
                if (_archivio.Trova(id) is { } intervento) Finito?.Invoke(intervento, esiti);
            }
            catch (OperationCanceledException)
            {
                esiti = [new(TonoEsito.Avviso, "Interrotto: ciò che era già fatto resta.")];
            }
            catch (Exception ex)
            {
                _anomalia($"IMC Fiorenza: {operazione}", ex);
                esiti = [new(TonoEsito.Errore, ex.Message)];
            }
            finally
            {
                _annullamento = null;
                InCorso = false;
            }
            if (Dettaglio?.Id == id) Esiti = esiti;
            await AggiornaStatoAsync();
        }

        /// <summary>Lasciando il sito: ciò che è in corso si interrompe e si attende.</summary>
        public Task FermaAsync()
        {
            _fermato = true;
            foreach (var sottoscrizione in _sottoscrizioni) sottoscrizione.Dispose();
            _annullamento?.Cancel();
            return Task.WhenAll(_lavoro, Report.FermaAsync());
        }
    }
}
