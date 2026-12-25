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
        Dati,
        LogDump,
        Report,
        Documenti,
        Email,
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

        /// <summary>Il primo si toglie spegnendo l'interruttore.</summary>
        public bool Toglibile => _posto > 0;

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

    /// <summary>Il lavoro su una cabina: avviso, ordine di lavoro, apparati sostituiti.</summary>
    public sealed class LavoroViewModel : ViewModelBase
    {
        private readonly Action<Func<Intervento, Intervento>> _modifica;
        private readonly string _tipo;
        private LavoroCabina _lavoro;

        internal LavoroViewModel(string tipo, LavoroCabina lavoro, Action<Func<Intervento, Intervento>> modifica, Action<LavoroViewModel> scegliOrdine, Func<FamigliaTreni, CatalogoComponenti?> cataloghi)
        {
            (_tipo, _lavoro, _modifica, Cataloghi) = (tipo, lavoro, modifica, cataloghi);
            Famiglia = Famiglie.Di(tipo);
            ScegliOrdineCommand = new RelayCommand(_ => scegliOrdine(this));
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

        public ICommand ScegliOrdineCommand { get; }
        public ICommand AltroApparatoCommand { get; }

        public string Titolo => $"{NomiFiorenza.Treno(_tipo, _lavoro.Treno)} · Cab{_lavoro.Cabina}";
        public string Sottotitolo => string.Join(" · ", new[] { string.Join(" e ", _lavoro.AltriTicket.Prepend(_lavoro.Ticket).Select(t => $"SR{t}")), _lavoro.Software }.Where(t => t.Length > 0));

        public string Avviso { get => _lavoro.Avviso; set => Modifica(l => l with { Avviso = (value ?? string.Empty).Trim() }); }

        public string OrdineDiLavoro => _lavoro.OrdineDiLavoro ?? "Nessuno: trascina qui il PDF, o sceglilo";
        public bool HaOrdine => _lavoro.OrdineDiLavoro is not null;

        /// <summary>Con una sostituzione il programma prepara anche la NC manuale di questa cabina.</summary>
        public bool ConSostituzione
        {
            get => _lavoro.Sostituzioni.Count > 0;
            set
            {
                if (value == ConSostituzione) return;
                if (value) Modifica(l => l with { Sostituzioni = [Sostituzione.Vuota] });
                else _modifica(i => i.SenzaSostituzione(_lavoro));
            }
        }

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
        private Intervento _intervento;
        private StatoIntervento? _stato;

        internal DettaglioInterventoViewModel(ArchivioInterventi archivio, Intervento intervento, Action<LavoroViewModel> scegliOrdine, Action<string> togliAllegato, SceltaStrumentiViewModel strumenti,
                                              Func<FamigliaTreni, CatalogoComponenti?> cataloghi, ProfiloFiorenza profilo)
        {
            (_archivio, _intervento, Strumenti, _cataloghi, _profilo) = (archivio, intervento, strumenti, cataloghi, profilo);
            AllineaStrumenti(sempre: true);
            strumenti.Cambiata += () => Modifica(i => i with { Strumenti = strumenti.Usati });
            AllineaPassi();
            Lavori = [.. intervento.Lavori.Select(l => new LavoroViewModel(intervento.Tipo, l, Modifica, scegliOrdine, cataloghi))];
            AvariaCommand = new RelayCommand(t => { if (t is TestoRicorrente testo) Avaria = testo.Testo; });
            DescrizioneCommand = new RelayCommand(t => { if (t is TestoRicorrente testo) Descrizione = testo.Testo; });
            TogliAllegatoCommand = new RelayCommand(a => { if (a is string allegato) togliAllegato(allegato); });
        }

        public string Id => _intervento.Id;

        internal Intervento Intervento => _intervento;

        /// <summary>L'intervento è cambiato, qui o altrove.</summary>
        internal void Aggiorna(Intervento intervento)
        {
            if (ReferenceEquals(intervento, _intervento)) return;
            _intervento = intervento;
            foreach (var (vista, lavoro) in Lavori.Zip(intervento.Lavori)) vista.Lavoro = lavoro;
            AllineaStrumenti(sempre: false);
            AllineaPassi();
            OnPropertyChanged(string.Empty);
        }

        private void Modifica(Func<Intervento, Intervento> modifica)
        {
            if (_archivio.Modifica(Id, modifica) is { } nuovo) Aggiorna(nuovo);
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

        /// <summary>I ticket e le cartelle dei treni.</summary>
        public string Sottotitolo => $"{string.Join(" e ", _intervento.Lavori.Select(l => $"SR{l.Ticket}"))} · {string.Join(" e ", _intervento.Cartelle.Select(c => c.Nome))}";

        public IReadOnlyList<string> Impianti => Interventi.Impianti.Tutti;
        public string Impianto { get => _intervento.Impianto; set { if (value is not null && value != Impianto) Modifica(i => i with { Impianto = Interventi.Impianti.Valido(value) }); } }

        /// <summary>Il giorno nei documenti e nei nomi dei file. Le cartelle già create non cambiano nome.</summary>
        public DateTime? Giorno { get => _intervento.Giorno; set { if (value is { } giorno && giorno.Date != Giorno) Modifica(i => i with { Giorno = giorno.Date }); } }

        /// <summary>«Rossi M»: la forma dei file e della mail.</summary>
        public string Tecnico { get => _intervento.Tecnico; set { if (value != Tecnico) Modifica(i => i with { Tecnico = value ?? string.Empty }); } }

        public IReadOnlyList<TestoRicorrente> Avarie => TestiRicorrenti.Avarie;
        public IReadOnlyList<TestoRicorrente> Descrizioni => TestiRicorrenti.Descrizioni;
        public ICommand AvariaCommand { get; }
        public ICommand DescrizioneCommand { get; }

        /// <summary>Con l'avaria arrivano il tipo di intervento e, per i lavori sempre uguali, la descrizione.</summary>
        public string Avaria { get => _intervento.Avaria; set { if (value != Avaria) Modifica(i => TestiRicorrenti.Applica(i, value ?? string.Empty, Catalogo)); } }
        public string Descrizione { get => _intervento.Descrizione; set { if (value != Descrizione) Modifica(i => i with { Descrizione = value ?? string.Empty }); } }

        public IReadOnlyList<string> Tipi => TipiIntervento.Tutti;
        public string TipoIntervento { get => _intervento.TipoIntervento; set { if (value is not null && value != TipoIntervento) Modifica(i => i with { TipoIntervento = value }); } }

        public string DataAvaria { get => _intervento.DataAvaria; set { if (value != DataAvaria) Modifica(i => i with { DataAvaria = value ?? string.Empty }); } }
        public string OraInizio { get => _intervento.OraInizio; set { if (value != OraInizio) Modifica(i => i with { OraInizio = value ?? string.Empty }); } }
        public string OraFine { get => _intervento.OraFine; set { if (value != OraFine) Modifica(i => i with { OraFine = value ?? string.Empty }); } }

        /// <summary>Calcolata dagli orari, com'è scritta nel foglio di lavoro.</summary>
        public string Durata => Precompilazione.Durata(_intervento) is { } durata ? $"{(int)durata.TotalHours} H - {durata.Minutes} M" : "—";

        public IReadOnlyList<LavoroViewModel> Lavori { get; }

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
            : $"Nel foglio di lavoro c'è posto per {Precompilazione.RigheStrumenti} strumenti: ci vanno i primi {Precompilazione.RigheStrumenti} di questo elenco. Con le frecce scegli quali.";
        public bool HaStrumentiDiTroppo => StrumentiDiTroppo.Length > 0;

        private void AllineaStrumenti(bool sempre)
        {
            var giorno = DateOnly.FromDateTime(_intervento.Giorno);
            if (sempre || giorno != Strumenti.Giorno || !Strumenti.Usati.SequenceEqual(_intervento.Strumenti)) Strumenti.Mostra(_intervento.Strumenti, giorno);
            if (_intervento.Strumenti.Count > 0) return;
            bool ConApparati(Intervento i) => i.Lavori.Any(l => l.Sostituzioni.Count > 0);
            Strumenti.Proponi(_archivio.Tutti.FirstOrDefault(i => i.Id != Id && i.Strumenti.Count > 0 && i.TipoIntervento == _intervento.TipoIntervento && ConApparati(i) == ConApparati(_intervento))?.Strumenti ?? []);
        }

        // ------------------------------------------------------------------ stato

        /// <summary>Le linguette in alto: i passi del lavoro, nell'ordine in cui si fanno.</summary>
        public IReadOnlyList<PassoIntervento> Schede { get; } =
        [
            new(SchedaIntervento.Dati, "Dati"), new(SchedaIntervento.LogDump, "LOG e DUMP"), new(SchedaIntervento.Report, "Report Interventi"),
            new(SchedaIntervento.Documenti, "Documenti"), new(SchedaIntervento.Email, "Email"),
        ];

        private void AllineaPassi()
        {
            void Mostra(SchedaIntervento scheda, LivelloStato livello, string stato) => Schede[(int)scheda].Mostra(livello, stato);

            bool completi = CatenaIntervento.Manca(_intervento) is null, compilati = completi && ApparatiIntervento.FuoriCatalogo(_intervento, _cataloghi) is null;
            Mostra(SchedaIntervento.Dati, compilati ? LivelloStato.Ok : LivelloStato.Attenzione, compilati ? "completi" : completi ? "componente da controllare" : "da compilare");

            int previste = _intervento.CartelleLogDump().Count();
            var (logDump, testo) = _intervento.InRete is not null ? (LivelloStato.Ok, "in rete")
                : _stato is not { } stato ? (LivelloStato.Spento, "…")
                : !stato.Scaricati ? (LivelloStato.Attenzione, "da scaricare")
                : stato.Archivi < previste ? (LivelloStato.Attenzione, "ZIP da creare") : (LivelloStato.Attenzione, "da inviare");
            Mostra(SchedaIntervento.LogDump, logDump, testo);

            Mostra(SchedaIntervento.Report, _intervento.ReportScritto ? LivelloStato.Ok : LivelloStato.Spento, _intervento.ReportScritto ? "scritto" : _intervento.TicketNelReport.Count > 0 ? "scritto in parte" : "da scrivere");

            var documenti = _stato?.Documenti ?? [];
            var (livello, fase) = documenti.Count == 0 || documenti.Any(d => d.Stato == StatoDocumento.Mancante) ? (compilati ? LivelloStato.Attenzione : LivelloStato.Spento, "da compilare")
                : documenti.Any(d => d.Stato == StatoDocumento.FirmatoSuperato) ? (LivelloStato.Errore, "da controllare")
                : documenti.Any(d => d.Stato is StatoDocumento.Superato or StatoDocumento.AltroTimbro) ? (LivelloStato.Attenzione, "da rifare")
                : documenti.Any(d => d.DaFirmare) ? (LivelloStato.Attenzione, "DDC da firmare") : (LivelloStato.Ok, "pronti");
            Mostra(SchedaIntervento.Documenti, livello, fase);

            Mostra(SchedaIntervento.Email, _intervento.Concluso ? LivelloStato.Ok : LivelloStato.Spento, _intervento.Concluso ? "in Outlook" : "da preparare");

            var prossimo = Schede.FirstOrDefault(s => !s.Fatto);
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
        public IEnumerable<RigaPasso> PassiDocumenti => Passi.Where(p => p.Gruppo == SchedaIntervento.Documenti);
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
                new(SchedaIntervento.LogDump, stato.Cartelle < previste || stato.Vuote > 0 ? LivelloStato.Attenzione : LivelloStato.Ok, "Cartelle LOG e DUMP",
                    stato.Cartelle < previste ? $"ne mancano {previste - stato.Cartelle} in work"
                    : stato.Vuote == 0 ? "con i file scaricati"
                    : stato.Cartelle == 1 ? "vuota: copiaci i file scaricati" : $"{(stato.Vuote == 1 ? "1 vuota" : $"{stato.Vuote} vuote")} su {stato.Cartelle}: copiaci i file scaricati"),
            };
            passi.AddRange(stato.Documenti.Select(r =>
            {
                var (livello, testo) = r.Stato switch
                {
                    StatoDocumento.Mancante => (LivelloStato.Spento, "da compilare"),
                    StatoDocumento.Pronto => r.DaFirmare ? (LivelloStato.Attenzione, "compilata, da firmare") : (LivelloStato.Ok, r.Documento.Pagina == ImcFiorenzaSiteModule.ChiaveDdc ? "compilata e firmata" : "compilato"),
                    StatoDocumento.Superato => (LivelloStato.Attenzione, "da rifare: l'intervento è cambiato"),
                    StatoDocumento.AltroTimbro => (LivelloStato.Attenzione, "da rifare: CID o firma sono cambiati"),
                    StatoDocumento.Firmato => (LivelloStato.Ok, r.Documento.Pagina == ImcFiorenzaSiteModule.ChiaveDdc ? "firmata" : "modificato a mano"),
                    _ => (LivelloStato.Errore, "firmato, ma poi l'intervento è cambiato"),
                };
                string file = Path.Combine(work, r.Documento.File[0]);
                return new RigaPasso(SchedaIntervento.Documenti, livello, r.Documento.Nome, testo, r.Stato == StatoDocumento.Mancante ? null : new RelayCommand(_ => apri(file)), new RelayCommand(_ => correggi(r.Documento)));
            }));
            passi.Add(new(SchedaIntervento.LogDump, stato.Archivi == 0 ? LivelloStato.Spento : stato.Archivi < previste ? LivelloStato.Attenzione : LivelloStato.Ok, "Archivi ZIP",
                stato.Archivi == 0 ? "da creare" : $"{stato.Archivi} su {previste}"));
            passi.Add(new(SchedaIntervento.LogDump, _intervento.InRete is null ? LivelloStato.Spento : LivelloStato.Ok, "LOG e DUMP in rete", Quando(_intervento.InRete, "inviati", "da inviare")));
            passi.AddRange(_intervento.Lavori.Select(l => new RigaPasso(SchedaIntervento.Email, l.Bozza is null ? LivelloStato.Spento : LivelloStato.Ok,
                _intervento.Lavori.Count == 1 ? "Mail" : $"Mail {NomiFiorenza.Treno(_intervento.Tipo, l.Treno)} Cab{l.Cabina}", Quando(l.Bozza, "bozza aperta in Outlook", "da preparare"), Nota: NomiFiorenza.Oggetto(_intervento, l))));
            Passi = passi;
            AllineaPassi();
            foreach (string proprieta in new[] { nameof(ProssimoPasso), nameof(AvvisoTimbro), nameof(HaAvvisoTimbro) }) OnPropertyChanged(proprieta);
        }

        private static string Quando(DateTime? quando, string fatto, string daFare) =>
            quando is { } q ? $"{fatto} il {q.ToString("dd/MM 'alle' HH:mm", CultureInfo.InvariantCulture)}" : daFare;
    }
}
