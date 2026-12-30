using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Input;
using PersonalAutomationTool.Shell.Infrastruttura;
using PersonalAutomationTool.Shell.Siti;
using PersonalAutomationTool.Sites.ImcFiorenza.Componenti;
using PersonalAutomationTool.Sites.ImcFiorenza.Documenti;
using PersonalAutomationTool.Sites.ImcFiorenza.Interventi;
using PersonalAutomationTool.Sites.ImcFiorenza.Posta;
using PersonalAutomationTool.Sites.ImcFiorenza.Strumenti;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Pagine
{
    /// <summary>Le schede di un intervento, nell'ordine in cui si lavora.</summary>
    public enum SchedaIntervento
    {
        /// <summary>Anche gli strumenti usati e i documenti che si compilano da qui.</summary>
        Dati,
        Report,
        Email,

        /// <summary>Per ultima: non è sempre richiesta, e senza l'intervento si chiude lo stesso.</summary>
        LogDump,
    }

    /// <summary>La linguetta di una scheda: è anche un passo del lavoro, con a che punto è.</summary>
    public sealed class PassoIntervento(SchedaIntervento scheda, string nome) : ViewModelBase
    {
        public SchedaIntervento Scheda => scheda;
        public string Numero => ((int)scheda + 1).ToString(CultureInfo.InvariantCulture);
        public string Nome => nome;

        private LivelloStato _livello = LivelloStato.Spento;
        public LivelloStato Livello { get => _livello; private set { if (SetProperty(ref _livello, value)) OnPropertyChanged(nameof(Fatto)); } }
        public bool Fatto => Livello == LivelloStato.Ok;

        private string _stato = string.Empty;
        public string Stato { get => _stato; private set => SetProperty(ref _stato, value); }

        private bool _prossimo;
        /// <summary>È il primo che resta da fare.</summary>
        public bool Prossimo { get => _prossimo; internal set => SetProperty(ref _prossimo, value); }

        private bool _aperta;
        /// <summary>È la scheda a video.</summary>
        public bool Aperta { get => _aperta; internal set => SetProperty(ref _aperta, value); }

        /// <summary>Per il suggerimento e per chi usa un lettore di schermo.</summary>
        public string Descrizione => $"{Nome}: {Stato}";

        internal void Mostra(LivelloStato livello, string stato)
        {
            (Livello, Stato) = (livello, stato);
            OnPropertyChanged(nameof(Descrizione));
        }
    }

    /// <summary>Una riga di «A che punto è»: un documento, gli archivi, la rete, la mail.</summary>
    /// <param name="Gruppo">La scheda in cui compare.</param>
    /// <param name="Apri">Apre il file; null se non c'è.</param>
    /// <param name="Correggi">Apre la pagina che lo compila; null se la riga non è un documento.</param>
    /// <param name="Nota">Una riga in più, es. l'oggetto della mail.</param>
    public sealed record RigaPasso(SchedaIntervento Gruppo, LivelloStato Livello, string Titolo, string Stato, ICommand? Apri = null, ICommand? Correggi = null, string Nota = "")
    {
        public bool HaNota => Nota.Length > 0;
        public bool Apribile => Apri is not null;
        public bool Correggibile => Correggi is not null;
    }

    /// <summary>Una mail com'è adesso l'intervento: l'oggetto e la tabella, cella per cella.</summary>
    public sealed record AnteprimaMail(string Oggetto, IReadOnlyList<CellaMail> Tabella);

    /// <summary>Un apparato sostituito in una cabina: ognuno ha la sua NC.</summary>
    public sealed class SostituzioneViewModel : ViewModelBase
    {
        private readonly LavoroViewModel _lavoro;
        private readonly int _posto;

        internal SostituzioneViewModel(LavoroViewModel lavoro, int posto)
        {
            (_lavoro, _posto) = (lavoro, posto);
            TogliCommand = new RelayCommand(_ => lavoro.TogliSostituzione(posto));
            Scelta = new SceltaComponenteViewModel(lavoro.Cataloghi, Scegli, voce => lavoro.GiaSostituito(posto, voce));
            Scelta.Mostra(lavoro.Famiglia, Apparato, PartNumber);
        }

        /// <summary>Nome e PN, dal catalogo di questo treno.</summary>
        public SceltaComponenteViewModel Scelta { get; }

        public ICommand TogliCommand { get; }


        private Sostituzione Dati => _lavoro.Lavoro.Sostituzioni.ElementAtOrDefault(_posto) ?? Sostituzione.Vuota;

        public string Apparato => Dati.Apparato;
        public string PartNumber => Dati.PartNumber;
        public string SerialRimosso { get => Dati.SerialRimosso; set => Modifica(s => s with { SerialRimosso = value ?? string.Empty }); }
        public string SerialInstallato { get => Dati.SerialInstallato; set => Modifica(s => s with { SerialInstallato = value ?? string.Empty }); }
        public string Revisione { get => Dati.Revisione; set => Modifica(s => s with { Revisione = value ?? string.Empty }); }

        /// <summary>Il ticket della NC: quello della cabina, se non se ne scrive un altro.</summary>
        public string Ticket
        {
            get => Dati.Ticket;
            set => Modifica(s => s with { Ticket = (value ?? string.Empty).Trim() is var t && t.StartsWith("SR", StringComparison.OrdinalIgnoreCase) ? t[2..].Trim() : t });
        }

        public string TicketDellaCabina => _lavoro.Lavoro.Ticket;

        /// <summary>
        /// Nome e PN cambiano insieme. Una voce che non è un pezzo ha «###» al posto dei seriali, come nel foglio; tornando a un pezzo si tolgono.
        /// </summary>
        private void Scegli(VoceComponente? voce)
        {
            const string Senza = VoceComponente.SenzaCodice;
            string Seriale(string attuale) => voce is { Speciale: true } ? Senza : attuale == Senza ? string.Empty : attuale;
            Modifica(s => s with
            {
                Apparato = voce?.Nome ?? string.Empty, PartNumber = voce?.Pn ?? string.Empty,
                SerialRimosso = Seriale(s.SerialRimosso), SerialInstallato = Seriale(s.SerialInstallato), Revisione = Seriale(s.Revisione),
            });
        }

        private void Modifica(Func<Sostituzione, Sostituzione> modifica)
        {
            if (modifica(Dati) != Dati) _lavoro.ModificaSostituzione(_posto, modifica);
        }

        internal void Aggiorna()
        {
            Scelta.Mostra(_lavoro.Famiglia, Apparato, PartNumber);
            OnPropertyChanged(string.Empty);
        }
    }

    /// <summary>L'avviso e l'ordine di lavoro del cliente: di una cabina, o di tutto il treno se è una scadenza.</summary>
    public sealed class OrdineViewModel : ViewModelBase
    {
        private readonly Action<Func<Intervento, Intervento>> _modifica;
        private readonly string _tipo;
        private IReadOnlyList<LavoroCabina> _lavori;

        internal OrdineViewModel(string tipo, IReadOnlyList<LavoroCabina> lavori, Action<Func<Intervento, Intervento>> modifica, Action<OrdineViewModel> scegli)
        {
            (_tipo, _lavori, _modifica) = (tipo, lavori, modifica);
            ScegliOrdineCommand = new RelayCommand(_ => scegli(this));
            TogliOrdineCommand = new RelayCommand(_ => _modifica(i => Con(i, l => l with { OrdineDiLavoro = null }).ConOrdineUnico()));
        }

        /// <summary>Le cabine per cui vale.</summary>
        internal IReadOnlyList<LavoroCabina> Lavori
        {
            get => _lavori;
            set
            {
                if (_lavori.SequenceEqual(value)) return;
                _lavori = value;
                OnPropertyChanged(string.Empty);
            }
        }

        public ICommand ScegliOrdineCommand { get; }

        /// <summary>L'OdL non si allega più; il file resta nella cartella del treno.</summary>
        public ICommand TogliOrdineCommand { get; }

        public string Titolo => $"{NomiFiorenza.Treno(_tipo, _lavori[0].Treno)} · {string.Join(" e ", _lavori.Select(l => $"Cab{l.Cabina}"))}";
        public string Sottotitolo => string.Join(" · ", new[]
        {
            string.Join(" e ", _lavori.SelectMany(l => l.AltriTicket.Prepend(l.Ticket)).Distinct().Select(t => $"SR{t}")),
            string.Join(" e ", _lavori.Select(l => l.Software).Where(s => s.Length > 0).Distinct()),
        }.Where(t => t.Length > 0));

        public string Avviso
        {
            get => _lavori[0].Avviso;
            set
            {
                string avviso = (value ?? string.Empty).Trim();
                if (avviso != Avviso) _modifica(i => Con(i, l => l with { Avviso = avviso }));
            }
        }

        public string OrdineDiLavoro => _lavori[0].OrdineDiLavoro ?? "Nessuno: trascina qui il PDF, o sceglilo";
        public bool HaOrdine => _lavori[0].OrdineDiLavoro is not null;
        public string ScegliOrdine => HaOrdine ? "Sostituisci…" : "Scegli il PDF…";

        private Intervento Con(Intervento i, Func<LavoroCabina, LavoroCabina> modifica) => _lavori.Aggregate(i, (attuale, l) => attuale.Con(l, modifica));
    }

    /// <summary>Il lavoro su una cabina: gli apparati sostituiti.</summary>
    public sealed class LavoroViewModel : ViewModelBase
    {
        private readonly Action<Func<Intervento, Intervento>> _modifica;
        private readonly string _tipo;
        private LavoroCabina _lavoro;

        internal LavoroViewModel(string tipo, LavoroCabina lavoro, Action<Func<Intervento, Intervento>> modifica, Func<FamigliaTreni, CatalogoComponenti?> cataloghi)
        {
            (_tipo, _lavoro, _modifica, Cataloghi) = (tipo, lavoro, modifica, cataloghi);
            Famiglia = Famiglie.Di(tipo);
            AltroApparatoCommand = new RelayCommand(_ => Modifica(l => l with { Sostituzioni = [.. l.Sostituzioni, TestiRicorrenti.Prossimo(l, Famiglia is { } famiglia ? cataloghi(famiglia) : null)] }));
            Sostituzioni = Viste();
        }

        internal Func<FamigliaTreni, CatalogoComponenti?> Cataloghi { get; }

        /// <summary>Decide il catalogo in cui si cerca.</summary>
        internal FamigliaTreni? Famiglia { get; }

        /// <summary>«Catalogo attivo: ETR 421/522».</summary>
        public string Catalogo => ApparatiDocumentoViewModel.EtichettaCatalogo(Famiglia, Cataloghi);
        public bool HaCatalogo => Famiglia is { } famiglia && Cataloghi(famiglia) is not null;

        /// <summary>Nella stessa cabina un apparato si sostituisce una volta sola: lo vieta anche il foglio del cantiere.</summary>
        internal string? GiaSostituito(int posto, VoceComponente voce) =>
            _lavoro.Sostituzioni.Where((s, n) => n != posto && VoceComponente.Normalizza(s.Apparato) == VoceComponente.Normalizza(voce.Nome)).Any()
                ? $"«{voce.Nome}» è già fra i componenti di Cab{_lavoro.Cabina}" : null;

        internal void RileggiCataloghi()
        {
            foreach (var s in Sostituzioni) s.Aggiorna();
            OnPropertyChanged(nameof(Catalogo));
            OnPropertyChanged(nameof(HaCatalogo));
        }

        internal LavoroCabina Lavoro
        {
            get => _lavoro;
            set
            {
                if (_lavoro == value) return;
                _lavoro = value;
                if (Sostituzioni.Count != value.Sostituzioni.Count) Sostituzioni = Viste(); // solo se cambiano di numero: chi scrive non perde il cursore
                else foreach (var s in Sostituzioni) s.Aggiorna();
                OnPropertyChanged(string.Empty); // tutte: i campi già uguali non si accorgono di nulla
            }
        }

        public ICommand AltroApparatoCommand { get; }

        public string Titolo => $"{NomiFiorenza.Treno(_tipo, _lavoro.Treno)} · Cab{_lavoro.Cabina}";

        public bool SenzaComponenti => _lavoro.Sostituzioni.Count == 0;

        /// <summary>Gli apparati sostituiti: di solito uno, a volte la piastra normale e quella di riserva.</summary>
        public IReadOnlyList<SostituzioneViewModel> Sostituzioni { get; private set; }

        private IReadOnlyList<SostituzioneViewModel> Viste() => [.. _lavoro.Sostituzioni.Select((_, n) => new SostituzioneViewModel(this, n))];

        internal void ModificaSostituzione(int posto, Func<Sostituzione, Sostituzione> modifica) =>
            Modifica(l => l with { Sostituzioni = [.. l.Sostituzioni.Select((s, n) => n == posto ? modifica(s) : s)] });

        internal void TogliSostituzione(int posto) => _modifica(i => i.SenzaSostituzione(_lavoro, posto));

        private void Modifica(Func<LavoroCabina, LavoroCabina> modifica)
        {
            if (modifica(_lavoro) != _lavoro) _modifica(i => i.Con(_lavoro, modifica));
        }
    }

    /// <summary>
    /// L'intervento aperto nella pagina «Interventi». Non tiene niente di suo: ogni campo legge e scrive l'archivio, che salva da sé. Dal thread UI.
    /// </summary>
    public sealed class DettaglioInterventoViewModel : ViewModelBase
    {
        private readonly ArchivioInterventi _archivio;
        private readonly ProfiloFiorenza _profilo;
        private readonly Func<FamigliaTreni, CatalogoComponenti?> _cataloghi;
        private Dictionary<(string Pagina, string Documento), string> _compilati;
        private Intervento _intervento;
        private StatoIntervento? _stato;
        private readonly Func<string, bool> _conferma;
        private readonly Action<OrdineViewModel> _scegliOrdine;
        private bool _componenti;

        internal DettaglioInterventoViewModel(ArchivioInterventi archivio, Intervento intervento, Action<OrdineViewModel> scegliOrdine, Action<string> togliAllegato, SceltaStrumentiViewModel strumenti,
                                              Func<FamigliaTreni, CatalogoComponenti?> cataloghi, ProfiloFiorenza profilo, Func<string, bool> conferma)
        {
            (_archivio, _intervento, Strumenti, _cataloghi, _profilo, _conferma, _scegliOrdine) = (archivio, intervento, strumenti, cataloghi, profilo, conferma, scegliOrdine);
            _compilati = Impronte(intervento);
            _componenti = HaComponenti(intervento);
            AllineaStrumenti(sempre: true);
            strumenti.Cambiata += () => Modifica(i => i with { Strumenti = strumenti.Usati });
            AllineaPassi();
            Lavori = [.. intervento.Lavori.Select(l => new LavoroViewModel(intervento.Tipo, l, Modifica, cataloghi))];
            AllineaOrdini();
            AvariaCommand = new RelayCommand(t => { if (t is TestoRicorrente testo) Applica(testo); });
            DescrizioneCommand = new RelayCommand(t => { if (t is TestoRicorrente testo) Descrizione = testo.Testo; });
            AvariaOggiCommand = new RelayCommand(_ => DataAvaria = DateTime.Today);
            TogliAllegatoCommand = new RelayCommand(a => { if (a is string allegato) togliAllegato(allegato); });
        }

        public string Id => _intervento.Id;

        internal Intervento Intervento => _intervento;

        /// <summary>Da quando è a video, o dall'ultima volta che si sono compilati, è cambiato qualcosa che si legge nei documenti, nome dei file compreso.</summary>
        internal bool DocumentiCambiati => Impronte(_intervento) is var adesso && (adesso.Count != _compilati.Count || adesso.Any(d => _compilati.GetValueOrDefault(d.Key) != d.Value));

        /// <summary>Di ogni documento, che nome ha e da quali dati nasce.</summary>
        private Dictionary<(string Pagina, string Documento), string> Impronte(Intervento i) =>
            DocumentiIntervento.Previsti(i, _profilo).ToDictionary(d => (d.Pagina, d.Chiave), d => $"{string.Join('|', d.File)} {DocumentiIntervento.ImprontaDati(i, d, _profilo)}");

        /// <summary>I documenti adesso dicono ciò che dice questo: da qui in poi si guarda che cosa cambia.</summary>
        /// <param name="pagina">Si sono compilati solo quelli di quella pagina; null per tutti.</param>
        internal void Confronta(Intervento compilato, string? pagina = null) =>
            _compilati = _compilati.Where(d => pagina is not null && d.Key.Pagina != pagina).Concat(Impronte(compilato).Where(d => pagina is null || d.Key.Pagina == pagina)).ToDictionary();

        /// <summary>L'intervento è cambiato, qui o altrove.</summary>
        internal void Aggiorna(Intervento intervento)
        {
            if (ReferenceEquals(intervento, _intervento)) return;
            _intervento = intervento;
            _componenti |= HaComponenti(intervento); // aggiunti dalla pagina della NC; tolto l'ultimo, la sezione resta aperta
            foreach (var (vista, lavoro) in Lavori.Zip(intervento.Lavori)) vista.Lavoro = lavoro;
            AllineaOrdini();
            AllineaStrumenti(sempre: false);
            AllineaPassi();
            OnPropertyChanged(string.Empty);
        }

        private void Modifica(Func<Intervento, Intervento> modifica)
        {
            if (_archivio.Modifica(Id, modifica) is { } nuovo) Aggiorna(nuovo);
        }

        /// <summary>Le righe si rifanno solo quando cambiano le cabine di una: chi scrive l'avviso non perde il cursore.</summary>
        private void AllineaOrdini()
        {
            IReadOnlyList<LavoroCabina>[] gruppi = [.. _intervento.PerOrdine()];
            static IEnumerable<string> Cabine(IEnumerable<IReadOnlyList<LavoroCabina>> gruppi) => gruppi.Select(g => string.Join("|", g.Select(l => $"{l.Treno} {l.Cabina}")));
            if (!Cabine(gruppi).SequenceEqual(Cabine(Ordini.Select(o => o.Lavori)))) Ordini = [.. gruppi.Select(g => new OrdineViewModel(_intervento.Tipo, g, Modifica, _scegliOrdine))];
            else foreach (var (vista, lavori) in Ordini.Zip(gruppi)) vista.Lavori = lavori;
        }

        private CatalogoComponenti? Catalogo => Famiglie.Di(_intervento.Tipo) is { } famiglia ? _cataloghi(famiglia) : null;

        /// <summary>Un catalogo è cambiato: si cerca in quello nuovo, e gli apparati già scritti si ricontrollano.</summary>
        internal void RileggiCataloghi()
        {
            foreach (var lavoro in Lavori) lavoro.RileggiCataloghi();
            AllineaPassi();
        }

        // ------------------------------------------------------------------ dati

        public string Titolo => _intervento.Titolo;

        public IReadOnlyList<string> Impianti => Interventi.Impianti.Tutti;
        public string Impianto { get => _intervento.Impianto; set { if (value is not null && value != Impianto) Modifica(i => i with { Impianto = Interventi.Impianti.Valido(value) }); } }

        /// <summary>Il giorno nei documenti e nei nomi dei file. Le cartelle già create non cambiano nome.</summary>
        public DateTime? Giorno { get => _intervento.Giorno; set { if (value is { } giorno && giorno.Date != Giorno) Modifica(i => i with { Giorno = giorno.Date }); } }

        /// <summary>«Rossi M»: la forma dei file e della mail.</summary>
        public string Tecnico { get => _intervento.Tecnico; set { if (value != Tecnico) Modifica(i => i with { Tecnico = value ?? string.Empty }); } }

        public IReadOnlyList<TestoRicorrente> Avarie => TestiRicorrenti.Avarie;
        public IReadOnlyList<TestoRicorrente> Descrizioni => TestiRicorrenti.Descrizioni;

        /// <summary>Un clic scrive l'avaria, la sua descrizione e il tipo di intervento.</summary>
        public ICommand AvariaCommand { get; }
        public ICommand DescrizioneCommand { get; }

        /// <summary>Con l'avaria arrivano il tipo di intervento e, per i lavori sempre uguali, la descrizione.</summary>
        public string Avaria { get => _intervento.Avaria; set { if (value != Avaria) Modifica(i => TestiRicorrenti.Applica(i, value ?? string.Empty).ConOrdineUnico()); } }
        public string Descrizione { get => _intervento.Descrizione; set { if (value != Descrizione) Modifica(i => i with { Descrizione = value ?? string.Empty }); } }

        private void Applica(TestoRicorrente avaria)
        {
            bool sostituisci = !TestiRicorrenti.DescrizioneSua(_intervento) ||
                _conferma($"Sostituire la descrizione che hai scritto con quella di «{avaria.Etichetta}»?\n\n{TestiRicorrenti.Proponi(avaria.Testo).Descrizione}\n\nCon «No» resta la tua.");
            Modifica(i => TestiRicorrenti.Applica(i, avaria, sostituisci).ConOrdineUnico());
        }

        public IReadOnlyList<string> Tipi => TipiIntervento.Tutti;
        public string TipoIntervento { get => _intervento.TipoIntervento; set { if (value is not null && value != TipoIntervento) Modifica(i => (i with { TipoIntervento = value }).ConOrdineUnico()); } }

        // ------------------------------------------------------------------ date e orari

        private MomentoAvaria Momento => MomentoAvaria.Leggi(_intervento.DataAvaria);

        public DateTime? DataAvaria { get => Momento.Giorno; set => Scrivi(Momento with { Giorno = value?.Date, Libero = string.Empty }); }
        public string OraAvaria { get => Momento.Ora; set => Scrivi(Momento with { Ora = value ?? string.Empty, Libero = string.Empty }); }
        public ICommand AvariaOggiCommand { get; }

        /// <summary>Una data scritta a mano quando il campo era uno solo, e che non si capisce: va nei documenti finché non se ne sceglie una. Vuota se non c'è.</summary>
        public string DataAvariaLibera => Momento.Libero.Length == 0 ? string.Empty : $"Nei documenti c'è scritto «{Momento.Libero}», finché non scegli data e ora.";
        public bool HaDataAvariaLibera => DataAvariaLibera.Length > 0;

        private void Scrivi(MomentoAvaria momento)
        {
            if (momento != Momento) Modifica(i => i with { DataAvaria = momento.Testo });
        }

        public string OraInizio { get => _intervento.OraInizio; set { if (value != OraInizio) Modifica(i => i with { OraInizio = value ?? string.Empty }); } }
        public string OraFine { get => _intervento.OraFine; set { if (value != OraFine) Modifica(i => i with { OraFine = value ?? string.Empty }); } }

        /// <summary>Passata la mezzanotte si finisce il giorno dopo, e i documenti lo scrivono; vuota altrimenti.</summary>
        public string FineIlGiornoDopo => Precompilazione.FineGiorno(_intervento) is var fine && fine != _intervento.Giorno ? $"del {fine.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)}, passata la mezzanotte" : string.Empty;
        public bool HaFineIlGiornoDopo => FineIlGiornoDopo.Length > 0;

        /// <summary>Il tempo effettivo si scrive a mano, partendo da quello calcolato; tornando indietro lo ridanno gli orari.</summary>
        public bool TempoManuale
        {
            get => _intervento.TempoManuale is not null;
            set { if (value != TempoManuale) Modifica(i => i with { TempoManuale = value ? TempoScritto(i) : null }); }
        }

        /// <summary>«02:45»: dagli orari, o come l'ha scritto il tecnico. Vuoto se manca.</summary>
        public string TempoEffettivo
        {
            get => _intervento.TempoManuale ?? TempoScritto(_intervento);
            set { if (TempoManuale && value != TempoEffettivo) Modifica(i => i with { TempoManuale = value ?? string.Empty }); }
        }

        private static string TempoScritto(Intervento i) => Precompilazione.Durata(i) is { } durata ? DataOra.Testo(durata) : string.Empty;

        // ------------------------------------------------------------------ cabine e componenti

        /// <summary>Avviso e ordine di lavoro: una riga per cabina, una sola per tutto il treno se è una scadenza.</summary>
        public IReadOnlyList<OrdineViewModel> Ordini { get; private set; } = [];

        public IReadOnlyList<LavoroViewModel> Lavori { get; }
        public bool PiuLavori => Lavori.Count > 1;

        /// <summary>
        /// La spunta in fondo ai dati. Senza, l'intervento non ha componenti sostituiti: niente righe nel foglio di lavoro, niente NC, niente nella mail e nel
        /// Report Interventi. Con la spunta ma senza ancora un componente è uguale: resta solo aperta la sezione. Toglierla li toglie, e se c'è già
        /// scritto qualcosa si chiede.
        /// </summary>
        public bool SostituzioneComponente
        {
            get => _componenti;
            set
            {
                if (value == _componenti) return;
                if (value)
                {
                    _componenti = true;
                    Modifica(i => i with { Lavori = [.. i.Lavori.Select(l => l with { Sostituzioni = TestiRicorrenti.Componenti(i, l, Catalogo) })] });
                }
                else if (!ComponentiCompilati || _conferma("Togliere i componenti sostituiti già scritti?\n\nSpariscono da Report, NC e mail, con ciò che è stato corretto a mano su di loro. I documenti già generati restano nella cartella del treno."))
                {
                    _componenti = false;
                    Modifica(i => i.SenzaSostituzioni());
                }
                OnPropertyChanged(); // anche con un «No»: la casella torna spuntata
            }
        }

        private static bool HaComponenti(Intervento i) => i.Lavori.Any(l => l.Sostituzioni.Count > 0);

        /// <summary>Il tecnico ci ha messo del suo: non sono solo le righe comparse con la spunta.</summary>
        private bool ComponentiCompilati => _intervento.Lavori.Any(l => l.Sostituzioni.Any(s => s != Sostituzione.Vuota) && !l.Sostituzioni.SequenceEqual(TestiRicorrenti.Componenti(_intervento, l, Catalogo)));

        /// <summary>Le mail come usciranno, una per cabina: seguono ogni modifica.</summary>
        public IReadOnlyList<AnteprimaMail> Anteprime => [.. _intervento.Lavori.Select(l => new AnteprimaMail(NomiFiorenza.Oggetto(_intervento, l), ComposizioneMail.Tabella(_intervento, l)))];

        public IReadOnlyList<string> Allegati => _intervento.Allegati;
        public bool HaAllegati => Allegati.Count > 0;
        public ICommand TogliAllegatoCommand { get; }

        /// <summary>Ciò che nei documenti resterebbe vuoto; vuoto se nulla.</summary>
        public string Vuoti => CatenaIntervento.Vuoti(_intervento) is { Count: > 0 } vuoti ? $"Nei documenti resterà vuoto: {string.Join(", ", vuoti)}." : string.Empty;
        public bool HaVuoti => Vuoti.Length > 0;

        /// <summary>Ciò che mancherà nel riquadro «Timbro e Firma», detto prima di generare i documenti; vuoto se nulla.</summary>
        public string AvvisoTimbro => DocumentiIntervento.AvvisoTimbro(_intervento, _profilo) ?? string.Empty;
        public bool HaAvvisoTimbro => AvvisoTimbro.Length > 0;

        // ------------------------------------------------------------------ strumenti

        /// <summary>Gli strumenti di misura usati: un clic li aggiunge al foglio di lavoro, il report che si allega alla mail.</summary>
        public SceltaStrumentiViewModel Strumenti { get; }

        /// <summary>Il modello ha un numero fisso di righe: quelli in più non ci entrano, e va detto dove si scelgono.</summary>
        public string StrumentiDiTroppo => _intervento.Strumenti.Count <= Precompilazione.RigheStrumenti ? string.Empty
            : $"Nel foglio di lavoro ci sono {Precompilazione.RigheStrumenti} righe per gli strumenti: ci vanno i primi {Precompilazione.RigheStrumenti} di questo elenco, gli altri nelle «Note aggiuntive». Con le frecce scegli quali.";
        public bool HaStrumentiDiTroppo => StrumentiDiTroppo.Length > 0;

        private void AllineaStrumenti(bool sempre)
        {
            var giorno = DateOnly.FromDateTime(_intervento.Giorno);
            if (sempre || giorno != Strumenti.Giorno || !Strumenti.Usati.SequenceEqual(_intervento.Strumenti)) Strumenti.Mostra(_intervento.Strumenti, giorno);
            if (_intervento.Strumenti.Count > 0) return;
            Strumenti.Proponi(_archivio.Tutti.FirstOrDefault(i => i.Id != Id && i.Strumenti.Count > 0 && i.TipoIntervento == _intervento.TipoIntervento && HaComponenti(i) == HaComponenti(_intervento))?.Strumenti ?? []);
        }

        // ------------------------------------------------------------------ stato

        /// <summary>Le linguette in alto: i passi del lavoro, nell'ordine in cui si fanno.</summary>
        public IReadOnlyList<PassoIntervento> Schede { get; } =
        [
            new(SchedaIntervento.Dati, "Dati"), new(SchedaIntervento.Report, "Report Interventi"), new(SchedaIntervento.Email, "Email"),
            new(SchedaIntervento.LogDump, "LOG e DUMP"),
        ];

        /// <summary>I dati e i documenti che ne escono sono un passo solo: è fatto quando i documenti sono pronti, e la DDC firmata.</summary>
        private (LivelloStato Livello, string Testo) StatoDati()
        {
            if (CatenaIntervento.Manca(_intervento) is not null) return (LivelloStato.Attenzione, "da compilare");
            if (ApparatiIntervento.FuoriCatalogo(_intervento, _cataloghi) is not null) return (LivelloStato.Attenzione, "componente da controllare");
            if (_stato?.Documenti is not { } documenti) return (LivelloStato.Spento, "…");
            // Con le mail già preparate i documenti sono quelli partiti: una firma con i dati di prima, o un file di un altro intervento arrivato dopo, non chiede niente.
            return !_intervento.Concluso && documenti.Any(d => d.Stato is StatoDocumento.FirmatoSuperato or StatoDocumento.DiUnAltro or StatoDocumento.InUso) ? (LivelloStato.Errore, "documenti da controllare")
                : documenti.Any(d => d.Stato == StatoDocumento.Mancante) ? (LivelloStato.Attenzione, "documenti da compilare")
                : documenti.Any(d => d.Stato is StatoDocumento.Superato or StatoDocumento.AltroTimbro) ? (LivelloStato.Attenzione, "documenti da rifare")
                : documenti.Any(d => d.DaFirmare) ? (LivelloStato.Attenzione, "DDC da firmare") : (LivelloStato.Ok, "completi");
        }

        private void AllineaPassi()
        {
            void Mostra(SchedaIntervento scheda, LivelloStato livello, string stato) => Schede[(int)scheda].Mostra(livello, stato);

            var (livello, fase) = StatoDati();
            Mostra(SchedaIntervento.Dati, livello, fase);

            Mostra(SchedaIntervento.Report, _intervento.ReportScritto ? LivelloStato.Ok : LivelloStato.Spento, _intervento.ReportScritto ? "scritto" : _intervento.TicketNelReport.Count > 0 ? "scritto in parte" : "da scrivere");

            bool indietro = _intervento.Lavori.Any(l => l.BozzaIndietro);
            Mostra(SchedaIntervento.Email, !_intervento.Concluso ? LivelloStato.Spento : indietro ? LivelloStato.Attenzione : LivelloStato.Ok, !_intervento.Concluso ? "da preparare" : indietro ? "da ricontrollare" : "in Outlook");

            // Non è mai un avviso, e diventa «il prossimo» solo se c'è qualcosa di scaricato.
            bool daMandare = _intervento.InRete is null && _stato is { DaMandare: true };
            Mostra(SchedaIntervento.LogDump, _intervento.InRete is not null ? LivelloStato.Ok : LivelloStato.Spento,
                _intervento.InRete is not null ? "in rete" : _stato is null ? "…" : !daMandare ? "solo se richiesti" : _stato.Compressi ? "da inviare" : "ZIP da creare");

            var prossimo = Schede.FirstOrDefault(s => !s.Fatto && (s.Scheda != SchedaIntervento.LogDump || daMandare));
            foreach (var scheda in Schede) scheda.Prossimo = scheda == prossimo;
        }

        private IReadOnlyList<RigaPasso> _passi = [];
        public IReadOnlyList<RigaPasso> Passi
        {
            get => _passi;
            private set
            {
                if (!SetProperty(ref _passi, value)) return;
                foreach (string proprieta in new[] { nameof(PassiLogDump), nameof(PassiDocumenti), nameof(PassiEmail) }) OnPropertyChanged(proprieta);
            }
        }
        public IEnumerable<RigaPasso> PassiLogDump => Passi.Where(p => p.Gruppo == SchedaIntervento.LogDump);
        public IEnumerable<RigaPasso> PassiDocumenti => Passi.Where(p => p.Gruppo == SchedaIntervento.Dati);
        public IEnumerable<RigaPasso> PassiEmail => Passi.Where(p => p.Gruppo == SchedaIntervento.Email);

        /// <summary>Che cosa resta da fare; vuoto finché «work» non è stata guardata.</summary>
        public string ProssimoPasso => _stato is null ? string.Empty
            : CatenaIntervento.Manca(_intervento) is null && ApparatiIntervento.FuoriCatalogo(_intervento, _cataloghi) is { } fuori ? fuori : _stato.ProssimoPasso(_intervento);

        internal void Mostra(StatoIntervento stato, string work, Action<string> apri, Action<DocumentoPrevisto> correggi)
        {
            _stato = stato;
            int previste = _intervento.CartelleLogDump().Count();
            var passi = new List<RigaPasso>
            {
                new(SchedaIntervento.LogDump, stato.Cartelle < previste || stato.Vuote > 0 ? LivelloStato.Spento : LivelloStato.Ok, "Cartelle LOG e DUMP",
                    stato.Cartelle < previste ? $"ne mancano {previste - stato.Cartelle} in work"
                    : stato.Vuote == 0 ? "con i file scaricati"
                    : stato.Cartelle == 1 ? "vuota: se servono, copiaci i file scaricati" : $"{(stato.Vuote == 1 ? "1 vuota" : $"{stato.Vuote} vuote")} su {stato.Cartelle}: se servono, copiaci i file scaricati"),
            };
            passi.AddRange(stato.Documenti.Select(r =>
            {
                char fine = r.Documento.Finale;
                var (livello, testo) = r.Stato switch
                {
                    StatoDocumento.Mancante => (LivelloStato.Spento, r.Manca is { } manca ? $"manca «{manca}»: {(_intervento.Concluso ? "se serve, premi di nuovo «Prepara mail»" : "si rifà da solo")}" : "da compilare"),
                    StatoDocumento.Pronto => r.DaFirmare ? (LivelloStato.Attenzione, "compilata, da firmare") : (LivelloStato.Ok, $"compilat{fine}{(r.Documento.Pagina == ImcFiorenzaSiteModule.ChiaveDdc ? " e firmata" : string.Empty)}"),
                    StatoDocumento.Superato => (LivelloStato.Attenzione, "da rifare: l'intervento è cambiato"),
                    StatoDocumento.AltroTimbro => (LivelloStato.Attenzione, "da rifare: CID o firma sono cambiati"),
                    StatoDocumento.Firmato when r.DaFirmare => (LivelloStato.Attenzione, $"da firmare «{Path.GetFileName(r.File)}»"),
                    StatoDocumento.Firmato when r.GiaDi is { } altro => (_intervento.Concluso ? LivelloStato.Ok : LivelloStato.Attenzione, $"può essere di un altro intervento, {FileDocumento.Chi(altro)}: controlla"),
                    StatoDocumento.Firmato when r.AMano => (_intervento.Concluso ? LivelloStato.Ok : LivelloStato.Attenzione, $"era già nella cartella: controlla che sia firmat{fine} e di questo lavoro"),
                    StatoDocumento.Firmato => (LivelloStato.Ok, r.Documento.Pagina == ImcFiorenzaSiteModule.ChiaveDdc ? "firmata" : $"modificat{fine} a mano"),
                    StatoDocumento.DiUnAltro when _intervento.Concluso => (LivelloStato.Spento, "nella cartella adesso c'è il file di un altro intervento"),
                    StatoDocumento.DiUnAltro => (LivelloStato.Errore, r.Altrui?.Parentela switch
                    {
                        Parentela.RifattoDopo => $"rifatt{fine} in un altro intervento: prepara la mail da lì",
                        Parentela.CominciatoPrima => "è di un intervento cominciato prima: se lo hai rifatto qui, togli quello dall'elenco",
                        Parentela.GiaSpedito => $"è già partit{fine} con un altro intervento",
                        _ => "nella cartella c'è il file di un altro intervento: spostalo",
                    }),
                    StatoDocumento.InUso => (LivelloStato.Attenzione, "in uso in un altro programma: chiudilo"),
                    _ => (_intervento.Concluso ? LivelloStato.Spento : LivelloStato.Errore, $"firmat{fine} con i dati di prima{(r.DaFirmare ? $", e «{Path.GetFileName(r.File)}» è da firmare" : string.Empty)}"),
                };
                if (DocumentiIntervento.SopraIDati(_intervento, r.Documento) is > 0 and int aMano)
                    testo += $" · {(aMano == 1 ? "1 correzione a mano vale" : $"{aMano} correzioni a mano valgono")} più dei «Dati»: si cambia con «Correggi…»";
                string file = Path.Combine(work, r.File);
                return new RigaPasso(SchedaIntervento.Dati, livello, r.Documento.Nome, testo, r.Stato == StatoDocumento.Mancante ? null : new RelayCommand(_ => apri(file)), new RelayCommand(_ => correggi(r.Documento)));
            }));
            passi.Add(new(SchedaIntervento.LogDump, stato.Compressi ? LivelloStato.Ok : LivelloStato.Spento, "Archivi ZIP",
                stato.Archivi == 0 ? "da creare" : $"{stato.Archivi} su {previste}"));
            passi.Add(new(SchedaIntervento.LogDump, _intervento.InRete is null ? LivelloStato.Spento : LivelloStato.Ok, "LOG e DUMP in rete", Quando(_intervento.InRete, "inviati", "da inviare")));
            passi.AddRange(_intervento.Lavori.Select(l => new RigaPasso(SchedaIntervento.Email, l.Bozza is null ? LivelloStato.Spento : l.BozzaIndietro ? LivelloStato.Attenzione : LivelloStato.Ok,
                _intervento.Lavori.Count == 1 ? "Mail" : $"Mail {NomiFiorenza.Treno(_intervento.Tipo, l.Treno)} Cab{l.Cabina}", Quando(l.Bozza, "bozza aperta in Outlook", "da preparare") + (l.BozzaIndietro ? ", ma dati o documenti sono cambiati dopo" : string.Empty), Nota: NomiFiorenza.Oggetto(_intervento, l))));
            Passi = passi;
            AllineaPassi();
            foreach (string proprieta in new[] { nameof(ProssimoPasso), nameof(AvvisoTimbro), nameof(HaAvvisoTimbro) }) OnPropertyChanged(proprieta);
        }

        private static string Quando(DateTime? quando, string fatto, string daFare) =>
            quando is { } q ? $"{fatto} il {q.ToString("dd/MM 'alle' HH:mm", CultureInfo.InvariantCulture)}" : daFare;
    }
}
