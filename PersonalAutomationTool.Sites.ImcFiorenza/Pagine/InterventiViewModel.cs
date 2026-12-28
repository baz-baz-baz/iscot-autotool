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
using PersonalAutomationTool.Sites.ImcFiorenza.Componenti;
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
    /// <param name="ScegliFile">Titolo, cartella da cui cominciare (null: decide Windows) e se se ne possono scegliere più d'uno; vuoto se l'utente annulla.</param>
    /// <param name="Apri">Apre un file o una cartella; null se si è aperto, altrimenti il motivo.</param>
    /// <param name="Avvisa">Dice com'è andata, e aspetta che l'utente lo legga.</param>
    internal sealed record DialoghiInterventi(Func<string, bool> Conferma, Func<string, string?, bool, IReadOnlyList<string>> ScegliFile, Func<string, string?> Apri, Action<string, TonoEsito> Avvisa)
    {
        public static DialoghiInterventi DiWindows() => new(
            Conferma: domanda => MessageBox.Show(domanda, "Interventi", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes,
            ScegliFile: (titolo, cartella, molti) =>
            {
                var dialogo = new Microsoft.Win32.OpenFileDialog { Title = titolo, Filter = "Documenti PDF (*.pdf)|*.pdf|Tutti i file (*.*)|*.*", Multiselect = molti, InitialDirectory = cartella };
                bool? scelta = Application.Current?.MainWindow is { } finestra ? dialogo.ShowDialog(finestra) : dialogo.ShowDialog();
                return scelta == true ? dialogo.FileNames : [];
            },
            Apri: DialoghiWork.DiWindows().Apri,
            Avvisa: (testo, tono) => MessageBox.Show(testo, tono switch { TonoEsito.Fatto => "Successo", TonoEsito.Avviso => "Attenzione", _ => "Errore" }, MessageBoxButton.OK,
                tono switch { TonoEsito.Fatto => MessageBoxImage.Information, TonoEsito.Avviso => MessageBoxImage.Warning, _ => MessageBoxImage.Error }));
    }

    /// <summary>
    /// La pagina «Interventi» di IMC Fiorenza: i lavori cominciati con «Nuovo intervento», i dati di quello scelto e i comandi che ne ricavano
    /// documenti, archivi, invio in rete e mail. Vive quanto l'attivazione del sito. Dal thread UI; disco, Excel,
    /// rete e Outlook fuori.
    /// </summary>
    public sealed class InterventiViewModel : ViewModelBase
    {
        private static readonly TimeSpan AttesaScrittura = TimeSpan.FromMilliseconds(250), AttesaCartella = TimeSpan.FromSeconds(4);

        private readonly ArchivioInterventi _archivio;
        private readonly CatenaIntervento _catena;
        private readonly Func<IReadOnlyList<Strumento>> _strumenti;
        private readonly Func<FamigliaTreni, CatalogoComponenti?> _cataloghi;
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
        /// <param name="cataloghi">Gli apparati di una famiglia di treni; null se non c'è ancora.</param>
        internal InterventiViewModel(ArchivioInterventi archivio, CatenaIntervento catena, GestioneReport report, Func<IReadOnlyList<Strumento>> strumenti, Func<FamigliaTreni, CatalogoComponenti?> cataloghi,
                                     CartellaWork work, ProfiloFiorenza profilo, EventBus bus, Func<string, IDisposable> iniziaOperazione, Action<string, Exception?> anomalia, DialoghiInterventi dialoghi)
        {
            (_archivio, _catena, _work, _profilo, _iniziaOperazione, _anomalia, _dialoghi) = (archivio, catena, work, profilo, iniziaOperazione, anomalia, dialoghi);
            (_strumenti, _cataloghi) = (strumenti, cataloghi);
            Report = new ReportInterventiViewModel(report, dialoghi, () => NomiFiorenza.Tecnico(profilo.Cognome, profilo.Nome), iniziaOperazione, anomalia, ScrittoNelReport);
            Visibili = CollectionViewSource.GetDefaultView(Elenco);
            Visibili.Filter = v => ReferenceEquals(v, _scelto) || ((VoceIntervento)v).Corrisponde(Ricerca);

            RelayCommand Compila(string pagina, string che) => Comando($"compilazione {che}", async (id, avanzamento, annullamento) =>
            {
                var intervento = _archivio.Trova(id);
                var esiti = await _catena.DocumentiAsync(id, pagina, avanzamento, annullamento);
                Confronta(intervento, esiti, pagina);
                return esiti;
            });
            (CompilaReportCommand, CompilaDdcCommand, CompilaNcCommand) = (Compila(ImcFiorenzaSiteModule.ChiaveFoglio, "del Report"), Compila(ImcFiorenzaSiteModule.ChiaveDdc, "della DDC"), Compila(ImcFiorenzaSiteModule.ChiaveNc, "della NC"));
            ArchiviCommand = Comando("compressione di LOG e DUMP", _catena.ArchiviAsync);
            ReteCommand = Comando("invio di LOG e DUMP in rete", _catena.ReteAsync);
            MailCommand = Comando("preparazione delle mail", PreparaMailAsync);
            ApriSchedaCommand = new RelayCommand(p =>
            {
                if (p is not PassoIntervento passo) return;
                bool lasciaIDati = Scheda == SchedaIntervento.Dati && passo.Scheda != SchedaIntervento.Dati;
                Scheda = passo.Scheda;
                if (lasciaIDati) _ = AggiornaDocumentiAsync();
            });
            AnnullaCommand = new RelayCommand(_ => _annullamento?.Cancel(), _ => InCorso);
            ApriCartellaCommand = new RelayCommand(p => ApriCartella(Di(p)), p => Di(p) is not null);
            AllegaCommand = new RelayCommand(_ => _ = ScegliFileAsync("Scegli gli ordini di lavoro e gli altri file da allegare", molti: true, file => AggiungiFileAsync(file)), _ => Dettaglio is not null && !InCorso);
            TogliCommand = new RelayCommand(p => Togli(Di(p)), p => !InCorso && Di(p) is not null);
            ChiudiEsitiCommand = new RelayCommand(_ => Esiti = []);

            Allinea();
            _sottoscrizioni.Add(bus.Sottoscrivi<InterventiCambiati>(OnCambiati));
            _sottoscrizioni.Add(bus.Sottoscrivi<CataloghiCambiati>(_ => { if (!_fermato) Dettaglio?.RileggiCataloghi(); }));
        }

        /// <summary>Ognuno compila solo il suo documento, per tutte le cabine: gli altri non si controllano e non si toccano.</summary>
        public ICommand CompilaReportCommand { get; }
        public ICommand CompilaDdcCommand { get; }
        public ICommand CompilaNcCommand { get; }

        public ICommand ArchiviCommand { get; }
        public ICommand ReteCommand { get; }
        public ICommand MailCommand { get; }
        public ICommand AnnullaCommand { get; }

        /// <summary>Apre la cartella dell'intervento nel parametro (una riga dell'elenco), o di quello a video.</summary>
        public ICommand ApriCartellaCommand { get; }

        public ICommand AllegaCommand { get; }

        /// <summary>Toglie dall'elenco l'intervento nel parametro, o quello a video.</summary>
        public ICommand TogliCommand { get; }

        /// <summary>Letto il resoconto, il suo posto torna alla pagina.</summary>
        public ICommand ChiudiEsitiCommand { get; }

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

        /// <summary>Apre la scheda nel parametro (<see cref="PassoIntervento"/>). Lasciando i «Dati», i documenti si aggiornano da soli.</summary>
        public ICommand ApriSchedaCommand { get; }

        /// <summary>Dal più recente.</summary>
        public ObservableCollection<VoceIntervento> Elenco { get; } = [];

        /// <summary>Quelli che corrispondono alla ricerca, e sempre quello a video: la pagina non ha un titolo, che cosa si sta compilando lo dice la sua riga.</summary>
        public ICollectionView Visibili { get; }

        private string _ricerca = string.Empty;
        public string Ricerca
        {
            get => _ricerca;
            set
            {
                if (!SetProperty(ref _ricerca, value ?? string.Empty)) return;
                Visibili.Refresh();
                OnPropertyChanged(nameof(Scelto)); // resta la riga accesa
                OnPropertyChanged(nameof(NessunoTrovato));
            }
        }
        public bool NessunoTrovato => Elenco.Count > 0 && !Elenco.Any(v => v.Corrisponde(Ricerca));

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
                if (value is null && _scelto is not null && Elenco.Contains(_scelto)) return; // mentre l'elenco si ridisegna: resta aperto
                if (!SetProperty(ref _scelto, value)) return;
                if (value is not null && !Visibili.Contains(value)) // scelto da un'altra pagina, con una ricerca che lo nascondeva
                {
                    Visibili.Refresh();
                    OnPropertyChanged();
                }
                Esiti = []; // il resoconto è di un intervento solo; un lavoro in corso scriverà il suo alla fine
                Dettaglio = value is not null && _archivio.Trova(value.Id) is { } intervento
                    ? new DettaglioInterventoViewModel(_archivio, intervento, ScegliOrdine, TogliAllegato, new SceltaStrumentiViewModel(_strumenti, _anomalia), _cataloghi, _profilo, _dialoghi.Conferma) : null;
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
            Esiti = [new(TonoEsito.Fatto, messaggio), .. NonPresi(intervento, aggiunto)];
        }

        /// <summary>Le stesse cartelle create di nuovo, ma con un OdL che l'intervento non ha preso: ne ha già uno, o ha un altro avviso. Il file è nella cartella del treno.</summary>
        private static IEnumerable<VoceEsito> NonPresi(Intervento nuovo, Intervento aggiunto) => nuovo.Lavori.Where(l => l.OrdineDiLavoro is { } odl
                && !aggiunto.Lavori.Any(a => string.Equals(a.OrdineDiLavoro, odl, StringComparison.OrdinalIgnoreCase)) && !aggiunto.Allegati.Contains(odl, StringComparer.OrdinalIgnoreCase))
            .DistinctBy(l => l.OrdineDiLavoro)
            .Select(l => new VoceEsito(TonoEsito.Avviso, $"L'intervento c'era già, e «{l.OrdineDiLavoro}» non è stato preso: per Cab{l.Cabina} c'è già {(aggiunto.Lavori.First(a => (a.Treno, a.Cabina) == (l.Treno, l.Cabina)) is { OrdineDiLavoro: null } suo ? $"l'avviso {suo.Avviso}" : "un altro OdL")}. Se è quello giusto, sceglilo con il pulsante dell'OdL nei «Dati»."));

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

        private Intervento? Di(object? voce) => voce is VoceIntervento { Id: var id } ? _archivio.Trova(id) : Dettaglio?.Intervento;

        private void Togli(Intervento? intervento)
        {
            if (intervento is null || !_dialoghi.Conferma($"Togliere «{intervento.Titolo}» dall'elenco?\n\nCartelle, documenti e archivi in work restano dove sono.")) return;
            _archivio.Togli(intervento.Id);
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
            bool ordini = !InCorso && !intervento.Concluso; // scritto l'avviso, l'OdL prende il suo nome: lo si vede subito
            StatoIntervento stato;
            try
            {
                stato = await Task.Run(() =>
                {
                    if (ordini) _catena.RinominaOrdini(intervento.Id);
                    return _catena.Leggi(intervento);
                });
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                _anomalia("IMC Fiorenza: stato di un intervento non letto", ex);
                return;
            }
            if (richiesta != _richiestaStato || _fermato || !ReferenceEquals(dettaglio, Dettaglio)) return;
            _catena.AnnotaBozze(intervento, stato);
            if (_archivio.Trova(intervento.Id) is { } adesso) dettaglio.Aggiorna(adesso);
            dettaglio.Mostra(stato, work, Apri, d => Correggi?.Invoke(dettaglio.Intervento, d));
            // Lo si annota adesso: a lavoro finito le cartelle possono non esserci più.
            if (stato.Scaricati && !dettaglio.Intervento.Scaricati) _archivio.Modifica(dettaglio.Id, i => i with { Scaricati = true });
        }

        private void Apri(string percorso)
        {
            if (_dialoghi.Apri(percorso) is { } motivo) Esiti = [new(TonoEsito.Errore, $"«{Path.GetFileName(percorso)}» non si apre: {motivo}")];
        }

        private void ApriCartella(Intervento? intervento)
        {
            if (intervento is null) return;
            Apri(intervento.Cartelle.Count == 1 ? Path.Combine(_work.Percorso, intervento.Cartelle[0].Nome) : _work.Percorso);
        }

        // ------------------------------------------------------------------ file

        private void ScegliOrdine(OrdineViewModel ordine) => _ = ScegliFileAsync($"Scegli l'ordine di lavoro di {ordine.Titolo}", molti: false, file => AggiungiFileAsync(file, ordine.Lavori));

        private bool _scegliendo;

        /// <summary>
        /// Chiede dei file cominciando da «work». Se non c'è si comincia dalla cartella più vicina, e una riga nel resoconto lo dice; se non risponde
        /// (un disco di rete staccato) sceglie Windows. Una finestra sola, anche con un doppio clic.
        /// </summary>
        private async Task ScegliFileAsync(string titolo, bool molti, Func<IReadOnlyList<string>, Task> aggiungi)
        {
            if (_scegliendo || Dettaglio is not { } dettaglio) return;
            _scegliendo = true;
            try
            {
                string work = _work.Percorso;
                string? cartella = null;
                try { cartella = await Task.Run(_work.PiuVicina).WaitAsync(AttesaCartella); }
                catch (TimeoutException) { }
                VoceEsito? avviso = cartella is not null && CartellaWork.StessoPercorso(cartella, work) ? null
                    : new(TonoEsito.Avviso, $"La cartella work non si trova in «{Path.GetDirectoryName(work)}»: " + (cartella is null ? "cerca il file da un'altra parte." : $"si comincia da «{cartella}»."));
                if (!ReferenceEquals(dettaglio, Dettaglio)) return; // nel frattempo si è passati a un altro intervento
                if (avviso is not null) Esiti = [avviso];
                if (_dialoghi.ScegliFile(titolo, cartella, molti) is not { Count: > 0 } file) return;
                await aggiungi(file);
                if (avviso is not null) Esiti = [avviso, .. Esiti];
            }
            catch (Exception ex) // nessuno aspetta questo lavoro: senza, il pulsante sembrerebbe non fare nulla
            {
                _anomalia("IMC Fiorenza: scelta di un file", ex);
                Esiti = [new(TonoEsito.Errore, $"Il file non è stato aggiunto: {(ex is IOException or UnauthorizedAccessException ? ErroreDiFile.Spiega(ex) : ex.Message)}")];
            }
            finally { _scegliendo = false; }
        }

        /// <summary>
        /// File lasciati sulla pagina, o scelti: un ordine di lavoro va alla sua cabina, ne porta l'avviso e prende il nome che ha nelle mail, comunque
        /// l'abbia chiamato lo scanner; il resto si allega alle mail. Tutti si copiano nella cartella del treno.
        ///
        /// <para>In una scadenza l'ordine di lavoro vale per tutto il treno, anche se il nome dice una cabina sola. Due lasciati insieme invece sono uno per
        /// cabina: il secondo non deve prendere il posto del primo.</para>
        /// </summary>
        /// <param name="scelti">Le cabine di cui è l'ordine di lavoro scelto con il pulsante; null per capirle dal nome, o chiederle.</param>
        /// <param name="ordini">Si sa già che sono ordini di lavoro: arrivano da «Nuovo intervento».</param>
        internal async Task AggiungiFileAsync(IReadOnlyList<string> file, IReadOnlyList<LavoroCabina>? scelti = null, bool ordini = false)
        {
            if (file.Count == 0 || Dettaglio?.Id is not { } id) return;
            var prima = Esiti;
            var esiti = new List<VoceEsito>(ordini ? prima : []);
            bool unoSolo = file.Count(f => OrdineDiLavoro.Leggi(f) is not null || OrdineDiLavoro.PuoEssere(f)) == 1;
            foreach (string percorso in file)
            {
                if (_archivio.Trova(id) is not { } intervento) return;
                string nome = Path.GetFileName(percorso);
                if (Directory.Exists(percorso))
                {
                    esiti.Add(new(TonoEsito.Avviso, $"«{nome}» è una cartella: si allegano solo file."));
                    continue;
                }
                if (OrdineDiLavoro.SembraDocumento(percorso))
                {
                    esiti.Add(new(TonoEsito.Avviso, $"«{nome}» non è stato aggiunto: Report, DDC e NC si allegano da soli dalla cartella del treno. La copia firmata va salvata lì, con lo stesso nome."));
                    continue;
                }
                var ordine = OrdineDiLavoro.Leggi(percorso);
                IReadOnlyList<LavoroCabina>[] gruppi = [.. unoSolo ? intervento.PerOrdine() : intervento.Lavori.Select(IReadOnlyList<LavoroCabina> (l) => [l])];
                IReadOnlyList<LavoroCabina> suoi = ordine is not null ? ordine.Suoi(intervento.Tipo, scelti ?? intervento.Lavori) : scelti ?? await DiQualeCabinaAsync(percorso, intervento, gruppi, ordini);
                bool altrui = ordine is not null && suoi.Count == 0;
                if (altrui)
                {
                    // Scelto apposta per questo treno può essere il file giusto con il nome sbagliato: decide il tecnico. Trascinato, no.
                    string diChi = $"{NomiFiorenza.Treno(ordine!.Tipo, ordine.Treno)} {string.Join(" e ", ordine.Cabine.Select(c => $"Cab{c}"))}";
                    if (scelti is null || !_dialoghi.Conferma($"Dal nome, «{nome}» è l'OdL di {diChi}, non di {Di(intervento, scelti)}.\n\nUsarlo lo stesso?\n\nCon «Sì» entra nella cartella del treno con il nome giusto per {Di(intervento, scelti)}; il numero dell'avviso resta quello scritto nell'intervento."))
                    {
                        esiti.Add(new(TonoEsito.Avviso, $"«{nome}» è l'ordine di lavoro di un altro treno o di un'altra cabina ({diChi}): non è stato aggiunto." + (scelti is null ? " Se è quello giusto con il nome sbagliato, sceglilo con il pulsante dell'OdL nei «Dati»." : string.Empty)));
                        continue;
                    }
                }
                if (suoi.Count > 0 || altrui) suoi = scelti ?? [.. gruppi.Where(g => g.Any(l => suoi.Any(s => (s.Treno, s.Cabina) == (l.Treno, l.Cabina)))).SelectMany(g => g)];
                if (suoi.Count > 0 && !OrdineDiLavoro.EPdf(percorso))
                {
                    esiti.Add(new(TonoEsito.Avviso, $"«{nome}» non è un PDF, e nelle mail l'OdL lo è sempre: scansionalo in PDF e aggiungilo di nuovo."));
                    continue;
                }

                try
                {
                    if (suoi.Count > 0) esiti.AddRange(await AggiungiOrdineAsync(percorso, ordine, intervento, suoi, altrui));
                    else esiti.Add(await AllegaAsync(percorso, intervento));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    esiti.Add(new(TonoEsito.Errore, $"«{nome}» non aggiunto: {ErroreDiFile.Spiega(ex, nome)}"));
                }
            }
            _archivio.Modifica(id, i => i.ConOrdineUnico()); // di due scansioni una sola era un OdL
            if (Dettaglio?.Id == id) Esiti = [.. esiti, .. Esiti.Except(prima).Except(esiti)]; // con una domanda a video un lavoro può essere finito
        }

        /// <summary>«ETR522-017 Cab1 e Cab2».</summary>
        private static string Di(Intervento intervento, IReadOnlyList<LavoroCabina> lavori) => $"{NomiFiorenza.Treno(intervento.Tipo, lavori[0].Treno)} {Cabine(lavori)}";

        private static string Cabine(IEnumerable<LavoroCabina> lavori) => string.Join(" e ", lavori.Select(l => $"Cab{l.Cabina}"));

        /// <summary>
        /// Una scansione che non dice di quale treno è: se il nome dice che è un ordine di lavoro e può essere di una cabina sola, è di quella; altrimenti si
        /// chiede. Vuoto se non è un ordine di lavoro.
        /// </summary>
        /// <param name="gruppi">Le cabine che hanno un ordine solo: si chiede una volta per tutte.</param>
        private async Task<IReadOnlyList<LavoroCabina>> DiQualeCabinaAsync(string percorso, Intervento intervento, IReadOnlyList<IReadOnlyList<LavoroCabina>> gruppi, bool ordini)
        {
            string nome = Path.GetFileNameWithoutExtension(percorso);
            if (!OrdineDiLavoro.EPdf(percorso) || !(ordini || OrdineDiLavoro.PuoEssere(percorso))) return [];
            bool certo = ordini || OrdineDiLavoro.SoloOrdine(percorso);
            string[] cabine = OrdineDiLavoro.CabineNelNome(nome);
            IReadOnlyList<LavoroCabina>[] possibili = [.. gruppi.Where(g => cabine.Length == 0 || g.Any(l => cabine.Contains(l.Cabina)))];
            IReadOnlyList<LavoroCabina>[] stessoAvviso = [.. possibili.Where(g => g.Any(l => OrdineDiLavoro.Avvisi(l.Avviso).Intersect(OrdineDiLavoro.Avvisi(nome)).Any()))];
            IReadOnlyList<LavoroCabina>[] senza = [.. possibili.Where(g => g.All(l => l.OrdineDiLavoro is null))];
            if (stessoAvviso.Length > 0) possibili = stessoAvviso;
            else if (senza.Length > 0 || !certo) possibili = senza;
            if (certo && (possibili.Length == 1 || stessoAvviso.Length > 0 || cabine.Length > 1)) return [.. possibili.SelectMany(g => g)];

            await Task.Yield(); // la domanda non tiene fermo il programma da cui si è trascinato il file
            foreach (var gruppo in possibili)
                if (_dialoghi.Conferma($"«{Path.GetFileName(percorso)}» è la scansione dell'OdL di {Di(intervento, gruppo)}?\n\nCon «Sì» entra nella cartella del treno con il nome che ha nelle mail.")) return gruppo;
            return [];
        }

        /// <param name="altrui">Il nome del file parla di un altro treno: il suo numero d'avviso non vale qui.</param>
        private async Task<IReadOnlyList<VoceEsito>> AggiungiOrdineAsync(string percorso, OrdineDiLavoro? ordine, Intervento intervento, IReadOnlyList<LavoroCabina> suoi, bool altrui)
        {
            string nome = Path.GetFileName(percorso), cabine = Cabine(suoi);
            string? avviso = altrui ? null : (ordine?.Avviso ?? OrdineDiLavoro.Unisci(OrdineDiLavoro.Avvisi(nome))) is { Length: > 0 } letto ? letto : null;
            // Nelle mail l'avviso e il nome dell'OdL dicono sempre lo stesso numero: se qui sono diversi, uno dei due è sbagliato.
            if (avviso is not null && suoi.FirstOrDefault(l => l.Avviso.Length > 0 && !l.Avviso.Contains(avviso, StringComparison.Ordinal)) is { } diverso)
            {
                await Task.Yield();
                if (!_dialoghi.Conferma($"«{nome}» è dell'avviso {avviso}, ma per {cabine} nell'intervento c'è scritto {diverso.Avviso}.\n\nUsare quello dell'OdL?\n\nCon «No» resta quello dell'intervento, e il file prende quel numero.")) avviso = null;
            }

            Intervento Con(Intervento i, string odl) => suoi.Aggregate(i, (attuale, l) => attuale.Con(l, v => v with
            {
                OrdineDiLavoro = odl, Avviso = avviso is null || v.Avviso.Contains(avviso, StringComparison.Ordinal) ? v.Avviso : avviso,
            }));
            var conQuesto = Con(intervento, altrui ? string.Empty : nome);
            string giusto = OrdiniInCartella.NomeGiusto(conQuesto, conQuesto.Lavori.First(l => (l.Treno, l.Cabina) == (suoi[0].Treno, suoi[0].Cabina))), cartella = Path.Combine(_work.Percorso, intervento.CartellaDi(suoi[0]));
            bool eraQui = string.Equals(Path.GetDirectoryName(Path.GetFullPath(percorso)), Path.GetFullPath(cartella), StringComparison.OrdinalIgnoreCase);
            // Il file che si sceglie dalla cartella può essere già di un'altra cabina, o di un altro intervento sullo stesso treno: gli resta.
            bool Suo(Intervento i, LavoroCabina l) => i.Id == intervento.Id && suoi.Any(s => (s.Treno, s.Cabina) == (l.Treno, l.Cabina));
            // Se il suo nome è di due interventi, scegliendolo il tecnico dice di chi è: all'altro manca. Uno già finito, o che ce l'ha fra gli allegati, resta com'è.
            Intervento[] contesi = !eraQui ? [] : [.. OrdiniInCartella.Contesi(intervento, suoi[0] with { OrdineDiLavoro = nome }, _archivio.Tutti).Where(i => !i.Concluso && !i.Allegati.Contains(nome, StringComparer.OrdinalIgnoreCase))];
            bool diUnAltra = eraQui && _archivio.Tutti.Any(i => contesi.All(c => c.Id != i.Id) && i.Tipo == intervento.Tipo && i.Lavori.Any(l => l.Treno == suoi[0].Treno && !Suo(i, l)
                && (string.Equals(l.OrdineDiLavoro, nome, StringComparison.OrdinalIgnoreCase) || (i.Id != intervento.Id && i.Allegati.Contains(nome, StringComparer.OrdinalIgnoreCase)))));
            string? daParte = await Task.Run(() => FileIntervento.MettiOrdine(percorso, cartella, giusto, diUnAltra));
            IReadOnlyList<Intervento> altri = daParte is null ? [] : _archivio.OrdineMessoDaParte(intervento, suoi[0].Treno, giusto, daParte);
            foreach (var altro in contesi) _archivio.Modifica(altro.Id, i => i with { Lavori = [.. i.Lavori.Select(l => l.Treno == suoi[0].Treno && string.Equals(l.OrdineDiLavoro, nome, StringComparison.OrdinalIgnoreCase) ? l with { OrdineDiLavoro = null } : l)] });
            // Scelto fra i file già nella cartella, ha cambiato nome: con quello di prima non si allega più.
            var dopo = _archivio.Modifica(intervento.Id, i => Con(i, giusto) with { Allegati = eraQui && i.Allegati.Contains(nome) ? [.. i.Allegati.Where(a => a != nome)] : i.Allegati });

            var esiti = new List<VoceEsito> { new(TonoEsito.Fatto, $"OdL di {cabine}: {giusto}" + (nome == giusto ? string.Empty : $" (era «{nome}»)")) };
            if (altri.Count > 0) esiti.Add(new(TonoEsito.Avviso, $"Aveva lo stesso nome l'OdL di un altro intervento, {string.Join(" e ", altri.Select(FileDocumento.Chi))}: adesso il suo si chiama «{daParte}»"));
            else if (daParte is not null) esiti.Add(new(TonoEsito.Avviso, $"L'OdL di prima è rimasto nella cartella come «{daParte}»: non si allega"));
            if (contesi.Length > 0) esiti.Add(new(TonoEsito.Avviso, $"«{nome}» era anche l'OdL di {string.Join(" e di ", contesi.Select(FileDocumento.Chi))}: lì adesso manca, aggiungi il suo"));
            if (dopo?.Lavori.Where(l => l.OrdineDiLavoro == giusto).Select(l => OrdiniInCartella.Problema(dopo, l, _archivio.ConTolti)).FirstOrDefault(p => p is not null) is { } problema) esiti.Add(new(TonoEsito.Avviso, problema));
            return esiti;
        }

        private async Task<VoceEsito> AllegaAsync(string percorso, Intervento intervento)
        {
            string nome = Path.GetFileName(percorso);
            string[] cartelle = [.. intervento.Lavori.Select(intervento.CartellaDi).Distinct().Select(c => Path.Combine(_work.Percorso, c))];
            await Task.Run(() => { foreach (string cartella in cartelle) FileIntervento.Copia(percorso, cartella); });
            _archivio.Modifica(intervento.Id, i => i.Allegati.Contains(nome, StringComparer.OrdinalIgnoreCase) ? i : i with { Allegati = [.. i.Allegati, nome] });
            return OrdineDiLavoro.SenzaSignificato(nome)
                ? new(TonoEsito.Avviso, $"«{nome}» si allegherà alle mail con questo nome, che non dice che cos'è: per cambiarlo toglilo, rinominalo e aggiungilo di nuovo")
                : new(TonoEsito.Fatto, $"«{nome}» si allegherà alle mail");
        }

        /// <summary>Il file resta nella cartella del treno: non si allega più.</summary>
        private void TogliAllegato(string nome)
        {
            if (Dettaglio is { } dettaglio) _archivio.Modifica(dettaglio.Id, i => i with { Allegati = [.. i.Allegati.Where(a => a != nome)] });
        }

        // ------------------------------------------------------------------ documenti e mail

        /// <summary>
        /// Compila i documenti che mancano e quelli che non dicono più ciò che dicono i «Dati»: lo si fa da sé lasciando quella scheda, non a ogni tasto, perché
        /// ognuno avvia Excel. Se è già tutto a posto non si vede nulla. Uno firmato, o cambiato a mano, non si tocca.
        ///
        /// <para>Con le mail già preparate i documenti sono quelli spediti: si rifanno solo se i dati sono stati cambiati adesso, e si dice di rifare anche le mail.</para>
        /// </summary>
        internal async Task AggiornaDocumentiAsync()
        {
            if (Dettaglio is not { } dettaglio) return;
            await _lavoro; // cambiati i dati mentre si compilava: si riguarda appena ha finito
            bool Serve() => !_fermato && !InCorso && Scheda != SchedaIntervento.Dati && ReferenceEquals(dettaglio, Dettaglio);
            if (!Serve()) return;
            var intervento = dettaglio.Intervento;
            try
            {
                if ((intervento.Concluso && !dettaglio.DocumentiCambiati) || !await Task.Run(() => _catena.DaCompilare(intervento)) || !Serve()) return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                _anomalia("IMC Fiorenza: documenti di un intervento non controllati", ex);
                return;
            }
            if (CatenaIntervento.Manca(intervento) is { } manca)
            {
                Esiti = [new(TonoEsito.Avviso, $"Documenti non ancora compilati: lo saranno da soli quando i «Dati» sono completi. {manca}")];
                return;
            }
            await EseguiAsync("compilazione dei documenti", async (id, avanzamento, annullamento) =>
            {
                var esiti = await _catena.DocumentiAsync(id, avanzamento, annullamento);
                // Tornati nei «Dati» mentre si compilava: lasciandoli si ricomincia, e non c'è niente da fare.
                if (esiti.Any(e => e.Testo.EndsWith(CatenaIntervento.DatiCambiati, StringComparison.Ordinal)))
                    esiti = [.. esiti.Where(e => !e.Testo.EndsWith(CatenaIntervento.DatiCambiati, StringComparison.Ordinal)), new(TonoEsito.Avviso, "I «Dati» sono cambiati mentre si compilava: i documenti si rifanno da soli lasciando la scheda «Dati», o con «Prepara mail».")];
                Confronta(intervento, esiti);
                // Rimessi i dati com'erano, le mail vanno ancora bene. Di quelle preparate con le versioni di prima non si sa che cosa hanno.
                return intervento.Concluso && esiti.Any(e => e.Tono == TonoEsito.Fatto) && _archivio.Trova(id) is { } adesso
                    && (adesso.Lavori.Any(l => l.NellaBozza is null) || await Task.Run(() => _catena.Leggi(adesso).BozzeIndietro.Count > 0))
                    ? [.. esiti, new(TonoEsito.Avviso, "Le mail già aperte in Outlook hanno i documenti di prima: preparale di nuovo con «Prepara mail».")] : esiti;
            });
        }

        /// <summary>Compilati senza errori, i documenti dicono ciò che diceva l'intervento quando si è cominciato.</summary>
        private void Confronta(Intervento? compilato, IReadOnlyList<VoceEsito> esiti, string? pagina = null)
        {
            if (compilato is not null && Dettaglio is { } dettaglio && dettaglio.Id == compilato.Id && esiti.All(e => e.Tono != TonoEsito.Errore)) dettaglio.Confronta(compilato, pagina);
        }

        /// <summary>Con la DDC ancora da firmare si chiede: di solito si firma prima, ma la mail si può preparare lo stesso.</summary>
        private async Task<IReadOnlyList<VoceEsito>> PreparaMailAsync(string id, Action<string> avanzamento, CancellationToken annullamento)
        {
            var intervento = _archivio.Trova(id);
            var (esiti, daFirmare) = await _catena.DocumentiEMailAsync(id, avanzamento, annullamento);
            Confronta(intervento, esiti);
            if (daFirmare.Count == 0) return esiti;
            // Con più cabine o treni va detto quale manca: una può essere già firmata.
            bool una = daFirmare.Count == 1;
            string quali = _archivio.Trova(id) is { Lavori.Count: 1 } ? "La DDC" : string.Join(" e ", daFirmare.Select(f => $"«{Path.GetFileName(f)}»"));
            if (_dialoghi.Conferma($"{quali} non {(una ? "è ancora firmata" : "sono ancora firmate")}. Preparare lo stesso la mail?\n\nCon «No» si {(una ? "apre: firmala e salvala" : "aprono: firmale e salvale")} con lo stesso nome, poi premi di nuovo «Prepara mail»."))
                return [.. esiti, .. (await _catena.MailAsync(id, avanzamento, annullamento)).Except(esiti)];
            var nonAperte = daFirmare.Select(file => (Nome: Path.GetFileName(file), Motivo: _dialoghi.Apri(file))).Where(f => f.Motivo is not null).ToList();
            return
            [
                .. esiti, new(TonoEsito.Avviso, "Mail non preparata: firma la DDC e salvala con lo stesso nome, poi premi di nuovo «Prepara mail»."),
                .. nonAperte.Select(f => new VoceEsito(TonoEsito.Errore, $"«{f.Nome}» non si apre: {f.Motivo}")),
            ];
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
            if (Dettaglio?.Id == id) Esiti = [.. Esiti, .. esiti.Except(Esiti)]; // intanto può averne scritti un file lasciato sulla pagina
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
