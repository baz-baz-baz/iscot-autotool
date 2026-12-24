using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using Microsoft.Data.Sqlite;
using PersonalAutomationTool.Shell.Infrastruttura;
using PersonalAutomationTool.Sites.ImcFiorenza.Dati;
using PersonalAutomationTool.Sites.ImcFiorenza.Interventi;
using PersonalAutomationTool.Sites.ImcFiorenza.Lavoro;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Pagine
{
    /// <summary>Una riga dell'albero dell'anteprima.</summary>
    /// <param name="Livello">0 = work, 1 = cartella del treno, 2 = cartella LOG o DUMP.</param>
    /// <param name="Stato">«nuova» o «esistente»; null per non dire nulla.</param>
    public sealed record RigaAnteprima(string Testo, int Livello, string? Stato = null)
    {
        public Thickness Rientro => new(Livello * 20, 0, 0, 0);
        public bool HaStato => Stato is not null;
        public bool Nuova => Stato == "nuova";
    }

    /// <summary>
    /// «Nuovo intervento» di IMC Fiorenza: ticket, treno, software e tecnico diventano le cartelle LOG e DUMP dentro «work», con i nomi di
    /// <see cref="PianoIntervento"/>. Tipi, treni e software vengono dal database del cantiere; il cognome dal profilo. L'anteprima si
    /// aggiorna a ogni tasto e mostra ciò che si creerà.
    ///
    /// <para>
    /// Impianto e avviso non finiscono nei nomi delle cartelle: servono dopo, a documenti e mail. Un ordine di lavoro del cliente li porta già nel
    /// nome, con treno e cabina: lasciandolo sulla pagina si compila da sola (<see cref="CompilaDaOrdini"/>). Create le cartelle,
    /// l'intervento passa a <see cref="Creato"/> e il modulo torna vuoto.
    /// </para>
    ///
    /// <para>Vive quanto l'attivazione del sito: cambiando pagina ciò che si è scritto resta. Dal thread UI; disco e database fuori.</para>
    /// </summary>
    public sealed class NuovoInterventoViewModel : ViewModelBase
    {
        /// <summary>Ciò che si legge nel campo del software quando il database non lo sa. Non finisce mai nel nome di una cartella.</summary>
        internal const string NonTrovato = "Non trovato";

        private static readonly TimeSpan AttesaMassimaArresto = TimeSpan.FromSeconds(2);

        private readonly CartellaWork _work;
        private readonly ProfiloFiorenza _profilo;
        private readonly Func<IReadOnlyList<TrenoFiorenza>>? _leggiTreni;
        private readonly Func<string, IDisposable> _iniziaOperazione;
        private readonly Action<string, Exception?> _anomalia;
        private readonly Func<string, string?> _apri;
        private readonly Func<DateTime> _adesso;
        private readonly GiroUnico _letturaTreni;
        private readonly GiroUnico _controlloDisco;

        private IReadOnlyList<TrenoFiorenza> _treni = [];
        private IReadOnlyList<CartellaPrevista> _cartelle = [];
        private IReadOnlySet<string> _presenti = new HashSet<string>();
        private string _cognomeDelProfilo;
        private string? _daAprire;
        private Task _creazione = Task.CompletedTask;

        /// <summary>Gli ordini di lavoro da cui si è compilato: percorso e ciò che dice il nome.</summary>
        private IReadOnlyList<(string File, OrdineDiLavoro Ordine)> _ordini = [];

        /// <summary>Scansioni di ordini di lavoro con un nome che non dice il treno: entrano nell'intervento appena comincia.</summary>
        private IReadOnlyList<string> _scansioni = [];
        private bool _fermato;

        /// <param name="profilo">Il tecnico: il suo cognome riempie il campo. Seguito fino a <see cref="FermaAsync"/>.</param>
        /// <param name="leggiTreni">La tabella dei treni; null se il database del cantiere non è disponibile.</param>
        /// <param name="iniziaOperazione">Segna una creazione in corso: finché dura, il cantiere non si può lasciare.</param>
        public NuovoInterventoViewModel(CartellaWork work, ProfiloFiorenza profilo, Func<IReadOnlyList<TrenoFiorenza>>? leggiTreni,
                                        Func<string, IDisposable> iniziaOperazione, Action<string, Exception?> anomalia)
            : this(work, profilo, leggiTreni, iniziaOperazione, anomalia, DialoghiWork.DiWindows().Apri, () => DateTime.Now)
        {
        }

        internal NuovoInterventoViewModel(CartellaWork work, ProfiloFiorenza profilo, Func<IReadOnlyList<TrenoFiorenza>>? leggiTreni,
                                          Func<string, IDisposable> iniziaOperazione, Action<string, Exception?> anomalia,
                                          Func<string, string?> apri, Func<DateTime> adesso)
        {
            _work = work ?? throw new ArgumentNullException(nameof(work));
            _profilo = profilo ?? throw new ArgumentNullException(nameof(profilo));
            _leggiTreni = leggiTreni;
            _iniziaOperazione = iniziaOperazione ?? throw new ArgumentNullException(nameof(iniziaOperazione));
            _anomalia = anomalia ?? throw new ArgumentNullException(nameof(anomalia));
            _apri = apri ?? throw new ArgumentNullException(nameof(apri));
            _adesso = adesso ?? throw new ArgumentNullException(nameof(adesso));
            _letturaTreni = new GiroUnico(LeggiTreniAsync);
            _controlloDisco = new GiroUnico(ControllaDiscoAsync);

            _utente = _cognomeDelProfilo = profilo.Cognome;
            _profilo.PropertyChanged += OnProfiloCambiato;

            CreaCommand = new RelayCommand(_ => _ = CreaAsync(), _ => !InCorso);
            SvuotaCommand = new RelayCommand(_ => Svuota(), _ => !InCorso);
            SecondoTicketCommand = new RelayCommand(_ => ConSecondo = !ConSecondo);
            ApriCartellaCommand = new RelayCommand(_ => ApriCartella(), _ => _daAprire is not null);
            ScegliOrdiniCommand = new RelayCommand(_ => CompilaDaOrdini(ScegliOrdini()), _ => !InCorso);
            Ricalcola();
        }

        public ICommand CreaCommand { get; }
        public ICommand SvuotaCommand { get; }
        public ICommand SecondoTicketCommand { get; }
        public ICommand ApriCartellaCommand { get; }

        /// <summary>«Compila da OdL…»: sceglie i PDF degli ordini di lavoro.</summary>
        public ICommand ScegliOrdiniCommand { get; }

        /// <summary>Le cartelle ci sono e l'intervento comincia: riceve i suoi dati e il messaggio con ciò che si è creato. Null: resta tutto nella pagina.</summary>
        public Action<Intervento, string>? Creato { get; init; }

        /// <summary>Subito dopo <see cref="Creato"/>: le scansioni di ordini di lavoro da mettere nell'intervento.</summary>
        internal Action<IReadOnlyList<string>>? ConScansioni { get; init; }

        /// <summary>Chiede i PDF degli ordini di lavoro; vuoto se l'utente annulla.</summary>
        internal Func<IReadOnlyList<string>> ScegliOrdini { get; init; } = () =>
        {
            var dialogo = new Microsoft.Win32.OpenFileDialog { Title = "Scegli gli ordini di lavoro (OdL)", Filter = "Ordini di lavoro (*.pdf)|*.pdf", Multiselect = true };
            bool? scelta = Application.Current?.MainWindow is { } finestra ? dialogo.ShowDialog(finestra) : dialogo.ShowDialog();
            return scelta == true ? dialogo.FileNames : [];
        };

        // ------------------------------------------------------------------
        // Campi
        // ------------------------------------------------------------------

        private IReadOnlyList<string> _tipi = [];
        /// <summary>I tipi di treno del database, in ordine alfabetico.</summary>
        public IReadOnlyList<string> Tipi { get => _tipi; private set => SetProperty(ref _tipi, value); }

        private string _problemaTreni = string.Empty;
        /// <summary>Perché non c'è nessun tipo da scegliere; vuoto se ci sono, o se la prima lettura non è ancora finita.</summary>
        public string ProblemaTreni
        {
            get => _problemaTreni;
            private set
            {
                if (SetProperty(ref _problemaTreni, value)) OnPropertyChanged(nameof(HaProblemaTreni));
            }
        }
        public bool HaProblemaTreni => ProblemaTreni.Length > 0;

        private string? _tipo;
        public string? Tipo { get => _tipo; set => Cambia(ref _tipo, value); }

        /// <summary>Gli impianti in cui si lavora per il cantiere.</summary>
        public IReadOnlyList<string> Impianti { get; } = Interventi.Impianti.Tutti;

        private string _impianto = Interventi.Impianti.Fiorenza;
        public string Impianto { get => _impianto; set { if (value is not null) Cambia(ref _impianto, Interventi.Impianti.Valido(value)); } }

        private string _avviso1 = string.Empty;
        /// <summary>Il numero dell'avviso del cliente; può mancare, si aggiunge anche dopo.</summary>
        public string Avviso1 { get => _avviso1; set => Cambia(ref _avviso1, value ?? string.Empty); }

        private string _avviso2 = string.Empty;
        /// <summary>Vuoto: è lo stesso del primo.</summary>
        public string Avviso2 { get => _avviso2; set => Cambia(ref _avviso2, value ?? string.Empty); }

        private string _ordiniUsati = string.Empty;
        /// <summary>I nomi degli ordini di lavoro da copiare nella cartella del treno; vuoto se nessuno.</summary>
        public string OrdiniUsati { get => _ordiniUsati; private set { if (SetProperty(ref _ordiniUsati, value)) OnPropertyChanged(nameof(HaOrdini)); } }
        public bool HaOrdini => OrdiniUsati.Length > 0;

        private string _ticket1 = string.Empty;
        public string Ticket1 { get => _ticket1; set => Cambia(ref _ticket1, value ?? string.Empty); }

        private string _treno1 = string.Empty;
        public string Treno1 { get => _treno1; set => Cambia(ref _treno1, value ?? string.Empty); }

        private string? _cabina1;
        /// <summary>«1» o «2». Nessuna finché non la si sceglie: una cabina data per scontata finirebbe nel nome sbagliato.</summary>
        public string? Cabina1 { get => _cabina1; set => Cambia(ref _cabina1, value); }

        /// <summary>Le due cabine di un treno.</summary>
        public IReadOnlyList<string> Cabine { get; } = ["1", "2"];

        private bool _conSecondo;
        /// <summary>I campi del secondo ticket sono a video. Nasconderli li svuota: un valore che non si vede non deve creare cartelle.</summary>
        public bool ConSecondo
        {
            get => _conSecondo;
            set
            {
                if (!value)
                {
                    Ticket2 = string.Empty;
                    Treno2 = string.Empty;
                    Avviso2 = string.Empty;
                    Cabina2 = null;
                }
                Cambia(ref _conSecondo, value);
                // Con l'automatismo lo ha già scritto il database; a mano si parte da quello del primo treno.
                if (!SoftwareAutomatico) Software2 = value ? Software1 : string.Empty;
            }
        }

        private string _ticket2 = string.Empty;
        public string Ticket2 { get => _ticket2; set => Cambia(ref _ticket2, value ?? string.Empty); }

        private string _treno2 = string.Empty;
        /// <summary>Vuoto: il secondo ticket è dello stesso treno del primo.</summary>
        public string Treno2 { get => _treno2; set => Cambia(ref _treno2, value ?? string.Empty); }

        private string? _cabina2;
        public string? Cabina2 { get => _cabina2; set => Cambia(ref _cabina2, value); }

        private bool _softwareAutomatico = true;
        /// <summary>Acceso, il software di ogni treno arriva dal database; spento, lo scrive il tecnico, partendo da quello trovato.</summary>
        public bool SoftwareAutomatico
        {
            get => _softwareAutomatico;
            set
            {
                Cambia(ref _softwareAutomatico, value);
                if (value) return;
                // Dopo aver spento l'automatismo, che altrimenti lo riscriverebbe.
                if (Software1 == NonTrovato) Software1 = string.Empty;
                if (Software2 == NonTrovato) Software2 = string.Empty;
            }
        }

        private string _software1 = string.Empty;
        public string Software1 { get => _software1; set => Cambia(ref _software1, value ?? string.Empty); }

        private string _software2 = string.Empty;
        public string Software2 { get => _software2; set => Cambia(ref _software2, value ?? string.Empty); }

        private bool _creaLog = true;
        /// <summary>LOG e DUMP non si spengono mai entrambi: spegnere il secondo riaccende il primo.</summary>
        public bool CreaLog
        {
            get => _creaLog;
            set
            {
                if (!value) CreaDump = true;
                Cambia(ref _creaLog, value);
            }
        }

        private bool _creaDump;
        /// <summary>Spento di base: a Fiorenza quasi sempre si scaricano solo i LOG.</summary>
        public bool CreaDump
        {
            get => _creaDump;
            set
            {
                if (!value) CreaLog = true;
                Cambia(ref _creaDump, value);
            }
        }

        private string _utente;
        /// <summary>Il cognome nel nome delle cartelle: quello del profilo, finché non se ne scrive un altro.</summary>
        public string Utente { get => _utente; set => Cambia(ref _utente, value ?? string.Empty); }

        // ------------------------------------------------------------------
        // Anteprima ed esito
        // ------------------------------------------------------------------

        private IReadOnlyList<RigaAnteprima> _anteprima = [];
        public IReadOnlyList<RigaAnteprima> Anteprima { get => _anteprima; private set => SetProperty(ref _anteprima, value); }

        private IReadOnlyList<ControlloIntervento> _controlli = [];
        public IReadOnlyList<ControlloIntervento> Controlli { get => _controlli; private set => SetProperty(ref _controlli, value); }

        private bool _inCorso;
        public bool InCorso { get => _inCorso; private set { if (SetProperty(ref _inCorso, value)) CommandManager.InvalidateRequerySuggested(); } }

        private string _messaggio = string.Empty;
        /// <summary>Com'è andata l'ultima creazione, o che cosa manca per farla; vuoto dopo ogni modifica.</summary>
        public string Messaggio { get => _messaggio; private set { if (SetProperty(ref _messaggio, value)) OnPropertyChanged(nameof(HaMessaggio)); } }
        public bool HaMessaggio => Messaggio.Length > 0;

        private bool _errore;
        public bool Errore { get => _errore; private set => SetProperty(ref _errore, value); }

        private bool _cartellaApribile;
        /// <summary>Le cartelle ci sono: accanto al messaggio compare «Apri cartella».</summary>
        public bool CartellaApribile { get => _cartellaApribile; private set => SetProperty(ref _cartellaApribile, value); }

        private void Mostra(string messaggio, bool errore, string? daAprire = null)
        {
            _daAprire = daAprire;
            CartellaApribile = daAprire is not null;
            Errore = errore;
            Messaggio = messaggio;
        }

        /// <summary>Un campo è cambiato: il messaggio di prima non vale più, l'anteprima si rifà.</summary>
        private void Cambia<T>(ref T campo, T valore, [System.Runtime.CompilerServices.CallerMemberName] string? proprieta = null)
        {
            if (!SetProperty(ref campo, valore, proprieta)) return;
            Mostra(string.Empty, errore: false);
            Ricalcola();
        }

        private DatiIntervento Dati()
        {
            string tipo = Tipo ?? string.Empty;
            var primo = Ticket(tipo, Ticket1, Treno1, Cabina1, Software1);
            bool secondo = ConSecondo && Ticket2.Trim().Length > 0;
            return new DatiIntervento(tipo, primo,
                secondo ? Ticket(tipo, Ticket2, string.IsNullOrWhiteSpace(Treno2) ? Treno1 : Treno2, Cabina2, Software2) : null,
                Utente.Trim(), CreaLog, CreaDump, _adesso());
        }

        private TicketIntervento Ticket(string tipo, string ticket, string treno, string? cabina, string software)
        {
            ticket = ticket.Trim();
            // «SR» è già scritto davanti al campo: chi incolla il ticket intero non lo raddoppia.
            if (ticket.StartsWith("SR", StringComparison.OrdinalIgnoreCase)) ticket = ticket[2..].TrimStart();
            var trovato = Trova(tipo, treno);
            return new TicketIntervento(ticket, trovato?.Numero.ToString(CultureInfo.InvariantCulture) ?? treno.Trim(), cabina ?? string.Empty, trovato is not null,
                software == NonTrovato ? string.Empty : software.Trim());
        }

        /// <summary>Il treno scritto, cercato per numero: «018» è il 18.</summary>
        private TrenoFiorenza? Trova(string? tipo, string treno) =>
            long.TryParse(treno.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out long numero)
                ? _treni.FirstOrDefault(t => t.Numero == numero && (tipo is null || t.Tipo == tipo))
                : null;

        private string SoftwareDalDatabase(string treno)
        {
            if (string.IsNullOrEmpty(Tipo) || string.IsNullOrWhiteSpace(treno)) return string.Empty;
            return Trova(Tipo, treno) is { Software.Length: > 0 } trovato ? trovato.Software : NonTrovato;
        }

        private void Ricalcola()
        {
            if (SoftwareAutomatico)
            {
                SetProperty(ref _software1, SoftwareDalDatabase(Treno1), nameof(Software1));
                SetProperty(ref _software2, ConSecondo ? SoftwareDalDatabase(string.IsNullOrWhiteSpace(Treno2) ? Treno1 : Treno2) : string.Empty, nameof(Software2));
            }
            Componi();
            _ = _controlloDisco.Richiedi();
        }

        /// <summary>Anteprima e controlli, con ciò che si sa del disco. Se si può creare, l'albero è alla lettera ciò che si creerà.</summary>
        private void Componi()
        {
            var dati = Dati();
            bool completi = PianoIntervento.Impedimento(dati) is null;
            _cartelle = completi ? PianoIntervento.Cartelle(dati) : [];

            var righe = new List<RigaAnteprima> { new(CartellaWork.NomeCartella, 0) };
            foreach (var madre in completi ? _cartelle : PianoIntervento.Cartelle(PianoIntervento.ConSegnaposti(dati)))
            {
                righe.Add(new RigaAnteprima(madre.Nome, 1, !completi ? null : _presenti.Contains(madre.Nome) ? "esistente" : "nuova"));
                righe.AddRange(madre.Sottocartelle.Select(s =>
                    new RigaAnteprima(s, 2, completi && _presenti.Contains(Path.Combine(madre.Nome, s)) ? "esistente" : null)));
            }
            Anteprima = righe;

            int totale = CreazioneCartelle.Sottocartelle(_cartelle).Count(), esistenti = CreazioneCartelle.Sottocartelle(_cartelle).Count(_presenti.Contains);
            Controlli = PianoIntervento.Controlli(dati, SoftwareAutomatico,
                ticketMancante: ConSecondo && Ticket2.Trim().Length == 0 && Treno2.Trim().Length > 0,
                altroTipo: treno => Trova(tipo: null, treno)?.Tipo, totale - esistenti, esistenti);
        }

        // ------------------------------------------------------------------
        // Disco e database, fuori dal thread UI
        // ------------------------------------------------------------------

        /// <summary>«work» può essere cambiata (una cartella creata o eliminata a mano, uno spostamento): si ricontrolla che cosa esiste già.</summary>
        public Task AggiornaAnteprimaAsync() => _controlloDisco.Richiedi();

        private async Task ControllaDiscoAsync()
        {
            if (_fermato) return;
            string work = _work.Percorso;
            var cartelle = _cartelle;
            var presenti = cartelle.Count == 0 ? new HashSet<string>() : await Task.Run(() => CreazioneCartelle.Presenti(work, cartelle));
            if (_fermato || presenti.SetEquals(_presenti)) return;
            _presenti = presenti;
            Componi();
        }

        /// <summary>
        /// Rilegge i treni: quando la pagina è a video e a ogni modifica del database, da SharePoint o a mano. Il tipo scelto resta, se
        /// esiste ancora.
        /// </summary>
        public Task RileggiTreniAsync() => _letturaTreni.Richiedi();

        private async Task LeggiTreniAsync()
        {
            if (_fermato) return;
            if (_leggiTreni is not { } leggi)
            {
                ProblemaTreni = "Il database di IMC Fiorenza non è disponibile: il motivo è nelle Impostazioni.";
                return;
            }

            IReadOnlyList<TrenoFiorenza> treni;
            try
            {
                treni = await Task.Run(leggi);
            }
            catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException or InvalidCastException)
            {
                _anomalia("IMC Fiorenza: treni non letti per Nuovo intervento", ex);
                if (_treni.Count == 0) ProblemaTreni = $"I treni non si leggono dal database: {ex.Message}";
                return;
            }
            if (_fermato) return;

            ProblemaTreni = treni.Count == 0 ? "Nel database di IMC Fiorenza non c'è ancora nessun treno: si aggiungono in Sviluppo › Database." : string.Empty;
            if (treni.SequenceEqual(_treni)) return;
            _treni = treni;

            string[] tipi = [.. treni.Select(t => t.Tipo).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
            if (!tipi.SequenceEqual(Tipi))
            {
                // Cambiando l'elenco la pagina perde la selezione: la si rimette.
                string? scelto = Tipo;
                Tipi = tipi;
                _tipo = scelto is not null && tipi.Contains(scelto) ? scelto : null;
                OnPropertyChanged(nameof(Tipo));
            }
            Ricalcola();
        }

        private void OnProfiloCambiato(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName != nameof(ProfiloFiorenza.Cognome)) return;
            // Solo se nessuno ha scritto un altro nome: capita di creare le cartelle per un collega.
            if (Utente.Trim().Length == 0 || Utente.Trim() == _cognomeDelProfilo) Utente = _profilo.Cognome;
            _cognomeDelProfilo = _profilo.Cognome;
        }

        // ------------------------------------------------------------------
        // Azioni
        // ------------------------------------------------------------------

        /// <summary>Riporta il modulo com'era all'apertura; il cognome torna quello del profilo.</summary>
        private void Svuota()
        {
            Tipo = null;
            Impianto = Interventi.Impianti.Fiorenza;
            Ticket1 = Treno1 = Avviso1 = string.Empty;
            TogliOrdini();
            Cabina1 = null;
            ConSecondo = false;
            SoftwareAutomatico = true;
            SoloLog();
            Utente = _profilo.Cognome;
            Mostra(string.Empty, errore: false);
        }

        private void TogliOrdini()
        {
            _ordini = [];
            _scansioni = [];
            OrdiniUsati = string.Empty;
        }

        /// <summary>
        /// Riempie tipo, treno, cabina e avviso dal nome degli ordini di lavoro: uno, o due per due cabine o due treni dello stesso tipo. Restano da
        /// scrivere i ticket. I PDF si copiano nella cartella del treno quando nasce, con il nome che hanno nelle mail. Una scansione che si chiama in
        /// un altro modo non riempie nulla, ma entra anche lei.
        /// </summary>
        public void CompilaDaOrdini(IReadOnlyList<string> file)
        {
            ArgumentNullException.ThrowIfNull(file);
            if (file.Count == 0 || InCorso) return;
            var letti = file.Select(f => (File: f, Ordine: OrdineDiLavoro.Leggi(f))).ToList();
            string[] scansioni = [.. letti.Where(l => l.Ordine is null && OrdineDiLavoro.PuoEssere(l.File)).Select(l => l.File)];
            if (letti.FirstOrDefault(l => l.Ordine is null && !scansioni.Contains(l.File)).File is { } estraneo)
            {
                Mostra($"«{Path.GetFileName(estraneo)}» non ha il nome di un ordine di lavoro, es. «OdL N°=100001234567 ETR 421-018 CAB1.pdf».", errore: true);
                return;
            }

            void Annota()
            {
                _scansioni = scansioni;
                OrdiniUsati = string.Join("\n", _ordini.Select(o => o.File).Concat(_scansioni).Select(Path.GetFileName));
            }
            var ordini = letti.Where(l => l.Ordine is not null).Select(l => (l.File, Ordine: l.Ordine!)).ToList();
            if (ordini.Count == 0)
            {
                Annota();
                Mostra("Il nome della scansione non dice il treno: compila tu i campi. Creando le cartelle, l'OdL entra nell'intervento e prende il nome giusto.", errore: false);
                return;
            }
            var lavori = ordini.SelectMany(o => o.Ordine.Cabine.Select(c => (o.Ordine.Treno, Cabina: c, o.Ordine.Avviso))).GroupBy(l => (l.Treno, l.Cabina))
                .Select(g => (g.Key.Treno, g.Key.Cabina, Avviso: OrdineDiLavoro.Unisci(g.Select(l => l.Avviso)))).OrderBy(l => l.Treno, StringComparer.Ordinal).ThenBy(l => l.Cabina, StringComparer.Ordinal).ToList();
            if (ordini.Select(o => o.Ordine.Tipo).Distinct().Count() > 1 || lavori.Count > 2)
            {
                Mostra("Un intervento ha al massimo due cabine, o due treni dello stesso tipo: scegli solo i suoi ordini di lavoro.", errore: true);
                return;
            }
            string tipo = ordini[0].Ordine.Tipo;
            if (Tipi.Count > 0 && !Tipi.Contains(tipo))
            {
                Mostra($"L'ordine di lavoro è di un {tipo}, che nel database di IMC Fiorenza non c'è.", errore: true);
                return;
            }

            Tipo = tipo;
            (Treno1, Cabina1, Avviso1) = lavori[0];
            ConSecondo = lavori.Count == 2;
            if (ConSecondo)
            {
                Treno2 = lavori[1].Treno == Treno1 ? string.Empty : lavori[1].Treno;
                Cabina2 = lavori[1].Cabina;
                Avviso2 = lavori[1].Avviso == Avviso1 ? string.Empty : lavori[1].Avviso;
            }
            _ordini = ordini;
            Annota();
        }

        /// <summary>L'intervento che comincia con queste cartelle. Gli ordini di lavoro che dicono un altro treno non si usano: il modulo è cambiato dopo.</summary>
        /// <returns>Anche i PDF da copiare: da dove, con che nome, di quali lavori.</returns>
        private (Intervento Intervento, IReadOnlyList<(string File, string Nome, IReadOnlyList<LavoroCabina> Suoi)> Ordini) Comincia(DatiIntervento dati, IReadOnlyList<CartellaPrevista> cartelle)
        {
            LavoroCabina Lavoro(TicketIntervento t, string avviso) => new(t.Ticket, t.Treno, t.Cabina, t.Software, avviso);
            string primo = Avviso1.Trim(), secondo = Avviso2.Trim();
            // Due ticket sulla stessa cabina sono un lavoro solo, con una mail sola: di solito due apparati sostituiti, uno per NC.
            LavoroCabina[] lavori = dati.Secondo is not { } altro ? [Lavoro(dati.Primo, primo)]
                : (altro.Treno, altro.Cabina) != (dati.Primo.Treno, dati.Primo.Cabina) ? [Lavoro(dati.Primo, primo), Lavoro(altro, secondo.Length == 0 ? primo : secondo)]
                : [Lavoro(dati.Primo, OrdineDiLavoro.Unisci([primo, secondo])) with { AltriTicket = altro.Ticket == dati.Primo.Ticket ? [] : [altro.Ticket] }];
            var ordini = _ordini.Select(o => (o.File, o.Ordine, Suoi: o.Ordine.Suoi(dati.Tipo, lavori))).Where(o => o.Suoi.Count > 0)
                .Select(o => (o.File, Nome: o.Ordine.NomeGiusto(o.Suoi), o.Suoi)).DistinctBy(o => o.Nome, StringComparer.OrdinalIgnoreCase).ToList();
            lavori = [.. lavori.Select(l => l with { OrdineDiLavoro = ordini.FirstOrDefault(o => o.Suoi.Any(s => (s.Treno, s.Cabina) == (l.Treno, l.Cabina))).Nome })];
            // Una cabina ha un ordine di lavoro; se ne arrivano altri, si allegano alle mail.
            string[] altriOrdini = [.. ordini.Select(o => o.Nome).Except(lavori.Select(l => l.OrdineDiLavoro ?? string.Empty))];
            return (new Intervento
            {
                Tipo = dati.Tipo,
                Impianto = Impianto,
                Giorno = dati.Giorno.Date,
                Tecnico = dati.Utente == _profilo.Cognome ? NomiFiorenza.Tecnico(_profilo.Cognome, _profilo.Nome) : dati.Utente,
                Cartelle = cartelle,
                Lavori = lavori,
                Allegati = altriOrdini,
            }, ordini);
        }

        /// <summary>La scelta di base: LOG acceso, DUMP spento. In quest'ordine, perché non si spengono mai entrambi.</summary>
        private void SoloLog()
        {
            CreaLog = true;
            CreaDump = false;
        }

        internal Task CreaAsync() => InCorso || _fermato ? _creazione : _creazione = CreaOraAsync();

        private async Task CreaOraAsync()
        {
            Componi(); // con la data di adesso: la pagina può essere aperta da prima di mezzanotte
            var dati = Dati();
            if (PianoIntervento.Impedimento(dati) is { } motivo)
            {
                Mostra(motivo, errore: true);
                return;
            }
            var (intervento, ordini) = Comincia(dati, _cartelle);
            var scansioni = _scansioni;

            var cartelle = _cartelle;
            InCorso = true;
            try
            {
                using var operazione = _iniziaOperazione("creazione delle cartelle di un intervento");
                var esito = await Task.Run(() => CreazioneCartelle.Esegui(_work, cartelle));

                // Il DUMP acceso vale per una creazione: la prossima riparte dal solo LOG, senza una scelta dimenticata.
                SoloLog();
                string messaggio = Descrivi(esito, cartelle);
                if (Creato is not { } creato)
                {
                    Mostra(messaggio, errore: false, esito.DaAprire);
                    return;
                }

                // Le cartelle ci sono: un ordine di lavoro che non si copia non impedisce di cominciare.
                foreach (var (file, nome, suoi) in ordini)
                {
                    try
                    {
                        string cartella = Path.Combine(_work.Percorso, intervento.CartellaDi(suoi[0]));
                        if (await Task.Run(() => FileIntervento.MettiOrdine(file, cartella, nome)) is { } daParte) messaggio += $" Nella cartella c'era già un altro OdL con lo stesso nome: è rimasto come «{daParte}».";
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        _anomalia("IMC Fiorenza: ordine di lavoro non copiato", ex);
                        intervento = intervento with { Allegati = [.. intervento.Allegati.Where(a => a != nome)] };
                        foreach (var lavoro in intervento.Lavori) intervento = intervento.Con(lavoro, l => l.OrdineDiLavoro == nome ? l with { OrdineDiLavoro = null } : l);
                        messaggio += $" L'OdL non è stato copiato: {ex.Message}";
                    }
                }
                Svuota();
                creato(intervento, messaggio);
                if (scansioni.Count > 0) ConScansioni?.Invoke(scansioni);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                _anomalia("IMC Fiorenza: cartelle di un intervento non create", ex);
                Mostra($"Le cartelle non sono state create tutte: {ex.Message} Sistemato il problema, premi di nuovo «Crea cartelle»: quelle già create non si toccano.", errore: true);
            }
            finally
            {
                InCorso = false;
                await _controlloDisco.Richiedi();
            }
        }

        private static string Descrivi(EsitoCreazione esito, IReadOnlyList<CartellaPrevista> cartelle)
        {
            static string Dove(IEnumerable<string> treni) => string.Join(" e ", treni.Select(t => $"«{t}»"));
            if (esito.Create == 0) return $"Le cartelle c'erano già in {Dove(cartelle.Select(c => c.Nome))}: non è cambiato nulla.";
            return (esito.Create == 1 ? "Creata 1 cartella" : $"Create {esito.Create} cartelle") + $" in {Dove(esito.CreateIn)}" +
                   esito.Esistenti switch { 0 => ".", 1 => "; 1 c'era già.", int n => $"; {n} c'erano già." };
        }

        private void ApriCartella()
        {
            if (_daAprire is { } cartella && _apri(cartella) is { } motivo) Mostra($"La cartella non si apre: {motivo}", errore: true, cartella);
        }

        /// <summary>Lasciando il sito: niente più letture né controlli, e quelli in corso si attendono per poco (un percorso di rete può non rispondere).</summary>
        public Task FermaAsync()
        {
            _fermato = true;
            _profilo.PropertyChanged -= OnProfiloCambiato;
            var inCorso = Task.WhenAll(_creazione, _letturaTreni.InCorso, _controlloDisco.InCorso);
            return inCorso.IsCompleted ? Task.CompletedTask : Task.WhenAny(inCorso, Task.Delay(AttesaMassimaArresto));
        }

        /// <summary>Un giro alla volta: le richieste arrivate mentre uno è in corso ne fanno partire uno solo, appena finisce. Dal thread UI.</summary>
        private sealed class GiroUnico(Func<Task> giro)
        {
            private bool _richiesto;

            public Task InCorso { get; private set; } = Task.CompletedTask;

            public Task Richiedi()
            {
                _richiesto = true;
                return InCorso.IsCompleted ? InCorso = CicloAsync() : InCorso;
            }

            private async Task CicloAsync()
            {
                while (_richiesto)
                {
                    _richiesto = false;
                    await giro();
                }
            }
        }
    }
}
