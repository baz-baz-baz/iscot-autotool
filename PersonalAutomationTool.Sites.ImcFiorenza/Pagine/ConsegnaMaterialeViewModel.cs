using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using PersonalAutomationTool.Shell.Infrastruttura;
using PersonalAutomationTool.Sites.ImcFiorenza.Componenti;
using PersonalAutomationTool.Sites.ImcFiorenza.Condivisi;
using PersonalAutomationTool.Sites.ImcFiorenza.Consegne;
using PersonalAutomationTool.Sites.ImcFiorenza.Interventi;
using PersonalAutomationTool.Sites.ImcFiorenza.Posta;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Pagine
{
    /// <summary>Una voce di una scelta a pillole, con il nome a video.</summary>
    public sealed record Opzione<T>(T Valore, string Nome);

    /// <summary>Un file da allegare. Resta dov'è: Outlook ne prende una copia quando si apre la bozza.</summary>
    public sealed record AllegatoConsegna(string Percorso)
    {
        public string Nome => Path.GetFileName(Percorso);
    }

    /// <summary>Una voce del menu «Riprendi».</summary>
    public sealed record ConsegnaDaRiprendere(ModuloConsegna Modulo)
    {
        /// <summary>I primi pezzi; senza materiale, il tipo di consegna.</summary>
        public string Nome { get; } = Modulo.Materiali.Select(m => m.Nome.Trim().Length > 0 ? m.Nome.Trim() : m.Pn.Trim()).Where(n => n.Length > 0).ToArray() switch
        {
            [] => Modulo.Tipo.Nome(),
            { Length: <= 3 } nomi => string.Join(", ", nomi),
            var nomi => $"{string.Join(", ", nomi.Take(3))} e altri {nomi.Length - 3}",
        };

        public string Quando { get; } = Modulo.Quando.ToString("dd/MM 'alle' HH:mm", CultureInfo.InvariantCulture);
    }

    /// <summary>Un pezzo di una NC ancora da consegnare: con la spunta è in questa consegna, già compilato.</summary>
    public sealed class PezzoDaNcViewModel : ViewModelBase
    {
        private readonly Action<PezzoDaNcViewModel, bool> _scegli;
        private bool _scelto;

        internal PezzoDaNcViewModel(PezzoDaNc dati, Action<PezzoDaNcViewModel, bool> scegli) => (Dati, _scegli) = (dati, scegli);

        internal PezzoDaNc Dati { get; set; }

        public string Nome => Dati.Materiale.Nome;
        public string Codici => $"P/N {Dati.Materiale.Pn} · S/N {Dati.Materiale.Sn}";
        public string Origine => $"{Dati.Cabina} · SR{Dati.Materiale.Ticket} · {Dati.Giorno.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)} · {Dati.Impianto}";
        public string Avaria => Dati.Materiale.Note;

        public bool Scelto
        {
            get => _scelto;
            set
            {
                if (value == _scelto) return;
                _scegli(this, value);
                OnPropertyChanged(); // se non si è potuto, la spunta torna com'era
            }
        }

        internal void Allinea(bool scelto) => SetProperty(ref _scelto, scelto, nameof(Scelto));
    }

    /// <summary>Ciò che «Consegna materiale» chiede a Windows.</summary>
    /// <param name="ScegliAllegati">I file scelti; vuoto se l'utente annulla.</param>
    /// <param name="Copia">Mette negli appunti un testo e, se c'è, la sua forma HTML. Può lanciare <see cref="ExternalException"/> se un altro programma li tiene occupati.</param>
    internal sealed record DialoghiConsegna(Func<IReadOnlyList<string>> ScegliAllegati, Action<string, string?> Copia)
    {
        public static DialoghiConsegna DiWindows() => new(
            ScegliAllegati: () =>
            {
                var dialogo = new Microsoft.Win32.OpenFileDialog { Title = "Allega alla consegna", Filter = "Tutti i file (*.*)|*.*|Documenti PDF (*.pdf)|*.pdf", Multiselect = true };
                bool? scelta = Application.Current?.MainWindow is { } finestra ? dialogo.ShowDialog(finestra) : dialogo.ShowDialog();
                return scelta == true ? dialogo.FileNames : [];
            },
            Copia: (testo, html) =>
            {
                var dati = new DataObject(DataFormats.UnicodeText, testo);
                if (html is not null) dati.SetData(DataFormats.Html, AppuntiHtml.Prepara(html));
                Clipboard.SetDataObject(dati, copy: true);
            });
    }

    /// <summary>Una riga del materiale. Tutti i campi sono liberi; la mail e l'anteprima si riscrivono a ogni cambiamento.</summary>
    public sealed class RigaMaterialeViewModel : ViewModelBase
    {
        private readonly Action _cambiata;
        private MaterialeConsegnato _dati;
        private string _quantita;

        internal RigaMaterialeViewModel(MaterialeConsegnato dati, Action cambiata)
        {
            (_dati, _cambiata, _quantita) = (dati, cambiata, dati.Quantita.ToString(CultureInfo.InvariantCulture));
        }

        internal MaterialeConsegnato Dati => _dati;

        private void Scrivi(MaterialeConsegnato nuovi, [CallerMemberName] string? proprieta = null)
        {
            if (nuovi == _dati) return;
            _dati = nuovi;
            OnPropertyChanged(proprieta);
            _cambiata();
        }

        public string Nome { get => _dati.Nome; set => Scrivi(_dati with { Nome = value ?? string.Empty }); }
        public string Pn { get => _dati.Pn; set => Scrivi(_dati with { Pn = value ?? string.Empty }); }
        public string Sn { get => _dati.Sn; set => Scrivi(_dati with { Sn = value ?? string.Empty }); }
        public string Treno { get => _dati.Treno; set => Scrivi(_dati with { Treno = value ?? string.Empty }); }
        public string Ticket { get => _dati.Ticket; set => Scrivi(_dati with { Ticket = value ?? string.Empty }); }
        public string Note { get => _dati.Note; set => Scrivi(_dati with { Note = value ?? string.Empty }); }

        /// <summary>Come la si scrive: «2» o «2 pz». Se non c'è un numero, o è zero, vale 1.</summary>
        public string Quantita
        {
            get => _quantita;
            set
            {
                if (!SetProperty(ref _quantita, value ?? string.Empty)) return;
                var numeri = Regex.Matches(_quantita, "[0-9]+");
                int numero = numeri.Count == 1 && int.TryParse(numeri[0].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int letto) ? letto : 0;
                QuantitaIncerta = numero < 1 && _quantita.Trim().Length > 0;
                _dati = _dati with { Quantita = Math.Max(1, numero) };
                _cambiata();
            }
        }

        /// <summary>C'è scritto qualcosa che non è una quantità: nella mail vale 1, e va detto.</summary>
        internal bool QuantitaIncerta { get; private set; }

        /// <summary>Scelto a mano, in una consegna mista.</summary>
        public StatoMateriale Stato
        {
            get => _dati.Stato;
            set
            {
                if (value == _dati.Stato) return;
                Imposta(value);
                StatoAMano = true;
                StatoScelto?.Invoke();
            }
        }

        internal Action? StatoScelto { get; init; }
        internal bool StatoAMano { get; private set; }

        /// <summary>Lo stato che viene dal tipo di consegna.</summary>
        internal void Imposta(StatoMateriale stato)
        {
            Scrivi(_dati with { Stato = stato }, nameof(Stato));
            OnPropertyChanged(nameof(EtichettaNote));
        }

        private StatoMateriale? _delTipo;
        /// <summary>Lo stato imposto dal tipo di consegna; null in una mista, dove ogni riga ha il suo.</summary>
        internal StatoMateriale? DelTipo { get => _delTipo; set { if (!SetProperty(ref _delTipo, value)) return; OnPropertyChanged(nameof(EtichettaNote)); OnPropertyChanged(nameof(MostraStato)); } }

        /// <summary>La consegna è mista: lo stato si sceglie riga per riga.</summary>
        public bool MostraStato => DelTipo is null;

        public string EtichettaNote => (DelTipo ?? Stato).Guasto() ? "Guasto riscontrato" : "Note";

        private string _titolo = string.Empty;
        /// <summary>«Materiale 2»; vuoto quando è uno solo.</summary>
        public string Titolo { get => _titolo; internal set => SetProperty(ref _titolo, value); }
    }

    /// <summary>
    /// «Consegna materiale»: poche scelte, il materiale, e la mail nella forma che il cantiere usa sempre, con l'anteprima mentre si scrive. Si apre come bozza in
    /// Outlook: il programma non la invia mai. I pezzi arrivano dalle NC degli interventi, dal catalogo o si scrivono; i destinatari sono quelli dell'impianto e qui non
    /// si vedono. Aperta la bozza la consegna è fatta: la pagina si svuota, e quei pezzi non si propongono più. Tutto in memoria: su disco si va lasciando la pagina e
    /// aprendo la bozza. Dal thread UI.
    /// </summary>
    public sealed class ConsegnaMaterialeViewModel : ViewModelBase
    {
        /// <summary>Quanti pezzi delle NC si vedono senza chiederli tutti.</summary>
        private const int PezziInVista = 5;

        private readonly ArchivioConsegna _archivio;
        private readonly PezziDaNc _nc;
        private readonly FonteDestinatariConsegna _destinatari;
        private readonly IPosta _posta;
        private readonly Func<DateTime> _adesso;
        private readonly Func<string, IDisposable> _iniziaOperazione;
        private readonly Action<string, Exception?> _anomalia;
        private readonly DialoghiConsegna _dialoghi;

        /// <summary>I testi cambiati per questa consegna: passando a un altro tipo o impianto e tornando indietro ci sono ancora.</summary>
        private readonly Dictionary<(TipoConsegna, string), TestiConsegna> _testiScritti = [];

        /// <summary>Aumenta a ogni cambiamento; la seconda è quella già su disco, o aperta in Outlook.</summary>
        private int _versione, _salvata;

        /// <summary>Si stanno cambiando più cose insieme: l'anteprima si riscrive una volta sola, alla fine.</summary>
        private bool _sospesa;

        /// <summary>Dopo l'ultimo cambiamento: com'era <see cref="HaContenuto"/>, e se c'era del materiale.</summary>
        private bool _pieno, _conMateriale;

        /// <summary>Quale consegna è a video: la stessa finché la si corregge, un'altra da quando la si svuota.</summary>
        private Guid _id;

        /// <summary>La <see cref="_versione"/> in cui la consegna a video è com'è fra quelle da riprendere.</summary>
        private int _tenuta;

        /// <summary>Le consegne lasciate senza riuscire a scriverle su disco, e mai aperte in Outlook.</summary>
        private readonly HashSet<Guid> _soloInMemoria = [];

        /// <summary>In una consegna mista si è scelto lo stato di almeno un pezzo: da allora il tipo di consegna non li cambia più.</summary>
        private bool _statiScelti;

        internal ConsegnaMaterialeViewModel(ArchivioConsegna archivio, PezziDaNc nc, FonteDestinatariConsegna destinatari, Func<FamigliaTreni, CatalogoComponenti?> cataloghi, IPosta posta, Func<DateTime> adesso,
                                            Func<string, IDisposable> iniziaOperazione, Action<string, Exception?> anomalia, DialoghiConsegna dialoghi)
        {
            (_archivio, _nc, _destinatari, _posta, _adesso, _iniziaOperazione, _anomalia, _dialoghi) = (archivio, nc, destinatari, posta, adesso, iniziaOperazione, anomalia, dialoghi);
            _formato = Formati.First(f => f.Valore == archivio.Formato);
            Catalogo = new SceltaComponenteViewModel(cataloghi, voce => { if (voce is not null) AggiungiDalCatalogo(voce); },
                voce => voce.Speciale ? $"«{voce.Nome}» non è un pezzo del catalogo: se serve, scrivilo a mano in una riga" : null);
            Catalogo.Mostra(Famiglia.Valore, string.Empty, string.Empty);

            AggiungiCommand = new RelayCommand(_ =>
            {
                var riga = Aggiungi(Nuovo());
                Aggiunta?.Invoke(riga, false);
            });
            TogliCommand = new RelayCommand(r => { if (r is RigaMaterialeViewModel riga) Togli(riga); });
            PostoCommand = new RelayCommand(p => { if (p is PostoPronto posto) Posto = posto.Testo; });
            AllegaCommand = new RelayCommand(_ => Allega(_dialoghi.ScegliAllegati()));
            TogliAllegatoCommand = new RelayCommand(a =>
            {
                if (a is not AllegatoConsegna allegato || !Allegati.Remove(allegato)) return;
                MostraAvvisiAllegati(_avvisiAllegati.Where(v => v.File != allegato.Percorso));
                Cambiato(nameof(HaAllegati));
            });
            AllegaNcCommand = new RelayCommand(_ => _ = AllegaNcAsync());
            TuttiCommand = new RelayCommand(_ => { _tuttiInVista = !_tuttiInVista; MostraPezzi(); });
            GiaConsegnatoCommand = new RelayCommand(p => { if (p is PezzoDaNcViewModel pezzo) GiaConsegnato(pezzo); });
            RimettiCommand = new RelayCommand(_ => Rimetti());
            NonInviataCommand = new RelayCommand(_ => NonInviata(), _ => !InCorso);
            AnnullaTestiCommand = new RelayCommand(_ => { TogliTesti(); Cambiato(DeiTesti); });
            SalvaTestiCommand = new RelayCommand(_ => SalvaTesti(Testi with { Posto = DiPartenza.Posto })); // il posto è di questa consegna, non di tutte
            TestiOriginaliCommand = new RelayCommand(_ => SalvaTesti(null));
            AzzeraCommand = new RelayCommand(_ => PassaA(null), _ => !InCorso);
            RiprendiCommand = new RelayCommand(c => { if (c is ConsegnaDaRiprendere scelta) PassaA(scelta.Modulo); }, _ => !InCorso);
            ApriCommand = new RelayCommand(_ => _ = ApriAsync(), _ => !InCorso && (HaContenuto || !HaAperta)); // con un clic di troppo, dopo la bozza non se ne apre una vuota
            CopiaOggettoCommand = new RelayCommand(_ => { Aggiorna(); Copia(Anteprima.Oggetto, null, "Oggetto copiato"); });
            CopiaTestoCommand = new RelayCommand(_ => { Aggiorna(); Copia(ComposizioneConsegna.Testo(Anteprima.Corpo), ComposizioneConsegna.Html(Anteprima.Corpo), "Testo copiato: incollalo nella mail, sopra alla firma"); });

            Riempi(archivio.InCorso ?? Vuoto);
            _salvata = _versione;
            Aggiorna();
        }

        /// <summary>Una riga nuova, da mostrare con il cursore dentro; vero se arriva dal catalogo, e quindi manca solo il S/N.</summary>
        internal event Action<RigaMaterialeViewModel, bool>? Aggiunta;

        public ICommand AggiungiCommand { get; }
        public ICommand TogliCommand { get; }
        public ICommand PostoCommand { get; }
        public ICommand AllegaCommand { get; }
        public ICommand TogliAllegatoCommand { get; }

        /// <summary>Allega i PDF delle NC da cui arrivano i pezzi di questa consegna.</summary>
        public ICommand AllegaNcCommand { get; }

        /// <summary>Tutti i pezzi delle NC da consegnare, o solo i più recenti.</summary>
        public ICommand TuttiCommand { get; }

        /// <summary>Toglie dall'elenco un pezzo consegnato senza passare da qui.</summary>
        public ICommand GiaConsegnatoCommand { get; }

        /// <summary>Annulla l'ultimo <see cref="GiaConsegnatoCommand"/>: il pezzo torna nell'elenco e, se c'era, nella consegna.</summary>
        public ICommand RimettiCommand { get; }

        /// <summary>L'ultima bozza aperta non si è inviata: la consegna torna sulla pagina e i suoi pezzi fra quelli da consegnare.</summary>
        public ICommand NonInviataCommand { get; }

        public ICommand AnnullaTestiCommand { get; }

        /// <summary>I testi a video diventano quelli da cui si parte sempre, per questo tipo e questo impianto.</summary>
        public ICommand SalvaTestiCommand { get; }

        /// <summary>Toglie i testi salvati dal tecnico: tornano quelli del programma.</summary>
        public ICommand TestiOriginaliCommand { get; }

        /// <summary>Un modulo vuoto, con i testi di sempre. Ciò che c'era si può riprendere.</summary>
        public ICommand AzzeraCommand { get; }

        /// <summary>Rimette una delle consegne <see cref="DaRiprendere"/>. Quella che si stava scrivendo prende il suo posto nel menu.</summary>
        public ICommand RiprendiCommand { get; }

        /// <summary>Apre la bozza in Outlook: non la invia.</summary>
        public ICommand ApriCommand { get; }

        public ICommand CopiaTestoCommand { get; }
        public ICommand CopiaOggettoCommand { get; }

        // ------------------------------------------------------------------ le scelte

        public IReadOnlyList<Opzione<TipoConsegna>> Tipi { get; } = [.. Enum.GetValues<TipoConsegna>().Select(t => new Opzione<TipoConsegna>(t, t.Nome()))];

        private Opzione<TipoConsegna>? _tipo;
        public Opzione<TipoConsegna> Tipo
        {
            get => _tipo ??= Tipi[0];
            set
            {
                if (value is null || value == Tipo) return;
                _tipoScelto = value.Valore;
                // In una consegna mista ogni pezzo ha il suo stato: finché non se ne sceglie uno, è quello che avevano tutti nel tipo di prima.
                var prima = Tipo.Valore.Stato();
                _tipo = value;
                _sospesa = true;
                foreach (var riga in Righe)
                {
                    if (!_statiScelti) riga.Imposta(Misto ? prima : value.Valore.Stato());
                    riga.DelTipo = Misto ? null : value.Valore.Stato();
                }
                _sospesa = false;
                Cambiato([nameof(Tipo), nameof(Misto), nameof(DescrizioneTesti), .. DeiTesti]);
            }
        }

        public bool Misto => Tipo.Valore == TipoConsegna.Misto;

        public IReadOnlyList<Opzione<StatoMateriale>> Stati { get; } = [.. Enum.GetValues<StatoMateriale>().Select(s => new Opzione<StatoMateriale>(s, s.Nome()))];

        public IReadOnlyList<string> Impianti { get; } = Interventi.Impianti.Tutti;

        private string _impianto = Interventi.Impianti.Fiorenza;
        public string Impianto
        {
            get => _impianto;
            set
            {
                if (value is null || value == _impianto) return;
                (_impianto, _impiantoScelto) = (value, true);
                Cambiato([nameof(Impianto), nameof(PostiPronti), nameof(HaPostiPronti), nameof(DescrizioneTesti), .. DeiTesti]);
            }
        }

        /// <summary>Il tipo scelto a mano; null finché lo decidono i pezzi.</summary>
        private TipoConsegna? _tipoScelto;

        /// <summary>L'impianto è stato scelto a mano: i pezzi non lo cambiano.</summary>
        private bool _impiantoScelto;

        /// <summary>
        /// Tipo e impianto che vengono dai pezzi che ci sono adesso, comunque ci si sia arrivati. L'impianto è quello del primo pezzo di una NC. Le piastre da sole hanno la loro
        /// mail; insieme ad altro sono materiale guasto, anche se si era scelta quella. Ciò che si è scelto a mano resta.
        /// </summary>
        private void SeguiIPezzi()
        {
            static bool Piastra(MaterialeConsegnato m) => (m.DallaNc ?? m).Nome.TrimStart().StartsWith("PIASTRA PNEUMATICA", StringComparison.OrdinalIgnoreCase);
            MaterialeConsegnato[] pezzi = [.. Righe.Select(r => r.Dati).Where(d => !d.Vuoto)];
            if (pezzi.Length == 0) CambiaImpianto(Interventi.Impianti.Fiorenza);
            else if (pezzi.Where(p => p.Nc.Length > 0).Select(_nc.Trova).OfType<PezzoDaNc>().FirstOrDefault() is { } primo) CambiaImpianto(primo.Impianto);
            if (_tipoScelto is null) CambiaTipo(pezzi.Length > 0 && pezzi.All(Piastra) ? TipoConsegna.PiastraPneumatica : TipoConsegna.Guasto);
            else if (_tipoScelto == TipoConsegna.PiastraPneumatica) CambiaTipo(pezzi.Any(p => p.Nc.Length > 0 && !Piastra(p)) ? TipoConsegna.Guasto : TipoConsegna.PiastraPneumatica);
        }

        /// <summary>
        /// Il tipo che viene dai pezzi. Il posto scritto a mano resta: dove si trova il materiale non dipende dal tipo. Con testi scritti a mano il tipo non cambia, perché
        /// sparirebbero.
        /// </summary>
        private void CambiaTipo(TipoConsegna tipo)
        {
            if (tipo == Tipo.Valore || TestiCambiati) return;
            var (posto, scelto) = (Posto != DiPartenza.Posto ? Posto : null, _tipoScelto);
            Tipo = Tipi.First(t => t.Valore == tipo);
            _tipoScelto = scelto;
            if (posto is not null) Posto = posto;
        }

        /// <summary>L'impianto che viene dai pezzi: solo se non si è già scelto l'impianto, o scritto qualcosa che vale solo per quello.</summary>
        private void CambiaImpianto(string impianto)
        {
            if (_impiantoScelto || Testi != DiPartenza) return;
            Impianto = impianto;
            _impiantoScelto = false;
        }

        /// <summary>Il giorno scelto a mano; null finché vale <see cref="_giorno"/>, quello in cui si è cominciato a scrivere.</summary>
        private DateTime? _data;
        private DateTime _giorno;

        /// <summary>
        /// Il giorno della consegna: oggi, se non se ne sceglie un altro. Da quando si comincia a scrivere non cambia più da solo, neanche dopo mezzanotte o
        /// tornando sulla pagina il giorno dopo: la mail dice sempre il giorno che si vede, e se non è più oggi lo si avvisa.
        /// </summary>
        public DateTime? Data
        {
            get => _data ?? _giorno;
            set
            {
                var (oggi, scelto) = (_adesso().Date, value?.Date ?? _adesso().Date);
                if (scelto == Data)
                {
                    if (value is null) OnPropertyChanged(); // il campo è stato svuotato: ci torna la data
                    return;
                }
                if (scelto == oggi) (_data, _giorno) = (null, oggi);
                else _data = scelto;
                Cambiato(nameof(Data));
            }
        }

        private bool DataRimasta => _data is null && _giorno != _adesso().Date;

        /// <summary>Non si è ancora scritto nulla: il giorno è oggi.</summary>
        private void SeguiOggi()
        {
            if (_pieno || !DataRimasta) return;
            _giorno = _adesso().Date;
            OnPropertyChanged(nameof(Data));
        }

        public IReadOnlyList<Opzione<FormatoConsegna>> Formati { get; } = [new(FormatoConsegna.Elenco, "Elenco"), new(FormatoConsegna.Tabella, "Tabella")];

        private Opzione<FormatoConsegna> _formato;
        /// <summary>Resta quello scelto l'ultima volta.</summary>
        public Opzione<FormatoConsegna> Formato
        {
            get => _formato;
            set
            {
                if (value is null || value == _formato) return;
                _formato = value;
                _archivio.SalvaFormato(value.Valore);
                Mostra(nameof(Formato)); // non è di questa consegna: non c'è altro da salvare
            }
        }

        // ------------------------------------------------------------------ il materiale

        public ObservableCollection<RigaMaterialeViewModel> Righe { get; } = [];

        public IReadOnlyList<Opzione<FamigliaTreni>> FamiglieTreni { get; } = [.. Famiglie.Tutte.Select(f => new Opzione<FamigliaTreni>(f, f.Sigla()))];

        private Opzione<FamigliaTreni>? _famiglia;
        /// <summary>I treni di cui si cerca un pezzo: i due cataloghi non si mescolano mai.</summary>
        public Opzione<FamigliaTreni> Famiglia
        {
            get => _famiglia ??= FamiglieTreni[0];
            set
            {
                if (value is null || !SetProperty(ref _famiglia, value)) return;
                RileggiCataloghi();
            }
        }

        /// <summary>La ricerca nel catalogo: ciò che si sceglie diventa una riga, che poi si può correggere. Non è obbligatoria.</summary>
        public SceltaComponenteViewModel Catalogo { get; }

        internal void RileggiCataloghi() => Catalogo.Mostra(Famiglia.Valore, string.Empty, string.Empty);

        private void AggiungiDalCatalogo(VoceComponente voce)
        {
            var ultima = Righe.LastOrDefault();
            if (ultima is { Dati.Vuoto: true })
            {
                ultima.Nome = voce.Nome;
                ultima.Pn = voce.Pn;
            }
            else ultima = Aggiungi(Nuovo() with { Nome = voce.Nome, Pn = voce.Pn });
            RileggiCataloghi(); // la ricerca torna vuota, pronta per il pezzo dopo
            Aggiunta?.Invoke(ultima, true);
        }

        /// <summary>Una riga vuota, nello stato del tipo di consegna; in una mista, in quello della riga sopra.</summary>
        private MaterialeConsegnato Nuovo() => new(string.Empty) { Stato = Misto ? Righe.LastOrDefault()?.Stato ?? StatoMateriale.Guasto : Tipo.Valore.Stato() };

        private RigaMaterialeViewModel Aggiungi(MaterialeConsegnato dati, int posto = int.MaxValue)
        {
            var riga = new RigaMaterialeViewModel(dati, () => Cambiato()) { DelTipo = Misto ? null : Tipo.Valore.Stato(), StatoScelto = () => _statiScelti = true };
            Righe.Insert(Math.Min(posto, Righe.Count), riga);
            Numera();
            Cambiato();
            return riga;
        }

        /// <summary>Con la riga se ne va anche il PDF della sua NC.</summary>
        /// <returns>Il PDF tolto, se c'era.</returns>
        private string? Togli(RigaMaterialeViewModel riga)
        {
            if (!Righe.Remove(riga)) return null;
            AllegatoConsegna? suo = null;
            if (_nc.Trova(riga.Dati) is { } pezzo && !RigheDi(pezzo).Any() && _nc.File(pezzo) is { } file) suo = Allegati.FirstOrDefault(a => a.Percorso.Equals(file, StringComparison.OrdinalIgnoreCase));
            if (suo is not null) Allegati.Remove(suo);
            MostraAvvisiAllegati(_avvisiAllegati.Where(a => a.Riga != riga));
            if (Righe.Count == 0) Aggiungi(Nuovo());
            Numera();
            Cambiato(nameof(HaAllegati));
            SeguiIPezzi();
            return suo?.Percorso;
        }

        private void Numera()
        {
            for (int n = 0; n < Righe.Count; n++) Righe[n].Titolo = Righe.Count == 1 ? string.Empty : $"Materiale {n + 1}";
        }

        private string _note = string.Empty;
        /// <summary>Una frase in più, sotto al materiale.</summary>
        public string Note { get => _note; set { if (SetProperty(ref _note, value ?? string.Empty)) Cambiato(); } }

        // ------------------------------------------------------------------ i pezzi delle NC

        private IReadOnlyList<PezzoDaNcViewModel> _daConsegnare = [];
        private bool _tuttiInVista;

        private IReadOnlyList<PezzoDaNcViewModel> _pezzi = [];
        /// <summary>I pezzi tolti negli interventi e non ancora consegnati, dal più recente. Con più di <see cref="PezziInVista"/> gli altri si chiedono.</summary>
        public IReadOnlyList<PezzoDaNcViewModel> Pezzi { get => _pezzi; private set => SetProperty(ref _pezzi, value); }

        public bool HaPezzi => _daConsegnare.Count > 0;
        public bool SenzaPezzi => !HaPezzi;
        public bool HaAltriPezzi => _daConsegnare.Count > PezziInVista;
        public string AltriPezzi => _tuttiInVista ? "Mostra solo i più recenti" : $"Mostra tutti ({_daConsegnare.Count})";

        /// <summary>Gli interventi possono essere cambiati in un'altra pagina.</summary>
        private void RileggiPezzi()
        {
            var adesso = _nc.DaConsegnare();
            if (!adesso.SequenceEqual(_daConsegnare.Select(p => p.Dati))) _daConsegnare = [.. adesso.Select(p => new PezzoDaNcViewModel(p, Scegli))];
            AllineaPezzi();
            MostraPezzi();
            MostraDaRiprendere();
        }

        /// <summary>Le righe di un pezzo: di solito una, comunque ci sia arrivata.</summary>
        private IEnumerable<RigaMaterialeViewModel> RigheDi(PezzoDaNc pezzo) => Righe.Where(r => _nc.Trova(r.Dati) is { } suo && suo.Stesso(pezzo));

        private void MostraPezzi()
        {
            var inVista = _tuttiInVista ? _daConsegnare : [.. _daConsegnare.Where((p, n) => n < PezziInVista || p.Scelto)];
            if (!inVista.SequenceEqual(Pezzi)) Pezzi = inVista;
            foreach (string nome in new[] { nameof(HaPezzi), nameof(SenzaPezzi), nameof(HaAltriPezzi), nameof(AltriPezzi) }) OnPropertyChanged(nome);
        }

        /// <summary>La spunta dice se il pezzo è fra le righe, comunque ci sia arrivato.</summary>
        private void AllineaPezzi()
        {
            PezzoDaNc[] presenti = [.. Righe.Select(r => _nc.Trova(r.Dati)).OfType<PezzoDaNc>()];
            foreach (var pezzo in _daConsegnare) pezzo.Allinea(presenti.Any(pezzo.Dati.Stesso));
        }

        /// <summary>Mette nella consegna il pezzo, con tutto ciò che dice la sua NC, o lo toglie.</summary>
        private void Scegli(PezzoDaNcViewModel scelto, bool si)
        {
            if (!si)
            {
                foreach (var riga in RigheDi(scelto.Dati).ToArray()) Togli(riga);
                return;
            }
            if (_nc.Collega(scelto.Dati) is not { } pezzo)
            {
                Aggiorna(); // l'intervento è appena cambiato: l'elenco è quello di adesso
                return;
            }
            scelto.Dati = pezzo;
            // Un pezzo tolto da un treno è guasto, qualunque cosa ci sia nella riga sopra; se no si è scelto apposta nella riga vuota di cui prende il posto.
            var stato = Righe.LastOrDefault() is { Dati.Vuoto: true, StatoAMano: true } vuota ? vuota.Stato : StatoMateriale.Guasto;
            Metti(pezzo.Materiale with { Stato = stato, DallaNc = pezzo.Materiale });
        }

        private void Metti(MaterialeConsegnato materiale, int posto = int.MaxValue)
        {
            if (Righe.LastOrDefault() is { Dati.Vuoto: true } vuota) Righe.Remove(vuota);
            Aggiungi(Misto ? materiale : materiale with { Stato = Tipo.Valore.Stato() }, posto);
            SeguiIPezzi();
        }

        /// <summary>Un pezzo tolto dall'elenco con «Già consegnato», e ciò che se n'è andato con lui dalla consegna.</summary>
        /// <param name="Prima">Quale consegna era a video.</param>
        /// <param name="Dopo">Quale lo è da allora: un'altra, se era l'unico pezzo.</param>
        private sealed record PezzoTolto(PezzoDaNc Pezzo, IReadOnlyList<(int Posto, MaterialeConsegnato Dati)> Righe, IReadOnlyList<string> Allegati, Guid Prima, Guid Dopo);

        /// <summary>Quelli tolti a mano: si rimettono a uno a uno, dall'ultimo.</summary>
        private readonly Stack<PezzoTolto> _tolti = [];
        public bool HaTolto => _tolti.Count > 0;
        public string Tolto => !_tolti.TryPeek(out var ultimo) ? string.Empty
            : $"«{ultimo.Pezzo.Materiale.Nome}» S/N {ultimo.Pezzo.Materiale.Sn}: già consegnato{(_tolti.Count == 1 ? string.Empty : $" (è l'ultimo di {_tolti.Count})")}";

        private void MostraTolto()
        {
            OnPropertyChanged(nameof(Tolto));
            OnPropertyChanged(nameof(HaTolto));
        }

        private void GiaConsegnato(PezzoDaNcViewModel scelto)
        {
            if (_nc.Collega(scelto.Dati) is { } pezzo)
            {
                scelto.Dati = pezzo;
                var prima = _id;
                var righe = RigheDi(pezzo).Select(r => (Riga: r, Posto: Righe.IndexOf(r))).ToArray();
                string[] allegati = [.. righe.Select(r => Togli(r.Riga)).OfType<string>()];
                _nc.Segna([pezzo.Materiale], _adesso());
                _tolti.Push(new PezzoTolto(pezzo, [.. righe.Select(r => (r.Posto, r.Riga.Dati))], allegati, prima, _id));
                MostraTolto();
            }
            Aggiorna();
        }

        private void Rimetti()
        {
            if (!_tolti.TryPop(out var tolto)) return;
            _nc.Riproponi([tolto.Pezzo.Materiale.Nc]);
            if (_id == tolto.Dopo) // se no intanto si è passati a un'altra consegna: il pezzo torna solo nell'elenco
            {
                if (!HaMateriale) _id = tolto.Prima;
                foreach (var (posto, dati) in tolto.Righe) Metti(dati, posto);
                foreach (string file in tolto.Allegati.Except(Allegati.Select(a => a.Percorso), StringComparer.OrdinalIgnoreCase)) Allegati.Add(new AllegatoConsegna(file));
                Cambiato(nameof(HaAllegati));
            }
            MostraTolto();
            Aggiorna();
        }

        /// <summary>
        /// Ciò che non torna fra le righe e gli interventi: un pezzo già consegnato, che nell'intervento non c'è più, o diverso da com'è nella sua NC. Nome, treno
        /// e guasto si possono dire anche in un altro modo: contano solo se nell'intervento sono cambiati dopo.
        /// </summary>
        private IEnumerable<string> AvvisiNc
        {
            get
            {
                foreach (var m in Righe.Select(r => r.Dati.Pulito()))
                {
                    var pezzo = _nc.Trova(m);
                    string nome = m.Nome.Length > 0 ? m.Nome : pezzo?.Materiale.Nome ?? m.DallaNc?.Nome ?? string.Empty;
                    if (pezzo is null)
                    {
                        if (m.Nc.Length > 0) yield return $"{nome}: nell'intervento non c'è più";
                        continue;
                    }
                    if (pezzo.Consegna is { } quando) yield return $"{nome}: risulta già consegnato il {quando.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)}";
                    if (m.Nc.Length == 0) continue;
                    var (adesso, allora) = (pezzo.Materiale, m.DallaNc ?? pezzo.Materiale);
                    static bool Uguali(string uno, string altro) => uno.Equals(altro, StringComparison.OrdinalIgnoreCase);
                    string[] diversi =
                    [
                        .. new[] { ("P/N", m.Pn, adesso.Pn), ("S/N", m.Sn, adesso.Sn), ("ticket", m.Ticket, adesso.Ticket) }.Where(c => !Uguali(c.Item2, c.Item3)).Select(c => $"{c.Item1} {c.Item3}"),
                        .. new[] { (allora.Nome, m.Nome, adesso.Nome), (allora.Treno, m.Treno, adesso.Treno), (allora.Note, m.Note, adesso.Note) }.Where(c => !Uguali(c.Item1, c.Item3) && !Uguali(c.Item2, c.Item3)).Select(c => $"«{c.Item3}»"),
                    ];
                    if (diversi.Length > 0) yield return $"{nome}: nell'intervento c'è {string.Join(" e ", diversi)}";
                    if (pezzo.Impianto != Impianto) yield return $"{nome}: arriva da {pezzo.Impianto}, la consegna è per {Impianto}";
                }
            }
        }

        // ------------------------------------------------------------------ gli allegati

        public ObservableCollection<AllegatoConsegna> Allegati { get; } = [];
        public bool HaAllegati => Allegati.Count > 0;

        /// <summary>File scelti o trascinati sulla pagina. Uno già in elenco non si ripete.</summary>
        internal void Allega(IReadOnlyList<string> file)
        {
            if (file.Count == 0) return;
            string[] cartelle = [.. file.Where(Directory.Exists)];
            foreach (string percorso in file.Except(cartelle))
                if (!Allegati.Any(a => a.Percorso.Equals(percorso, StringComparison.OrdinalIgnoreCase))) Allegati.Add(new AllegatoConsegna(percorso));
            MostraAvvisiAllegati([.. _avvisiAllegati.Where(a => a.Riga is not null), .. cartelle.Select(c => new AvvisoAllegato(null, null, $"«{Path.GetFileName(c)}» è una cartella: allega i file che contiene, o un archivio .zip"))]);
            Esiti = [];
            Cambiato(nameof(HaAllegati));
        }

        /// <summary>Il pezzo di cui si può allegare la NC. Uno scritto a mano e già consegnato in passato non conta: la sua NC è di allora.</summary>
        private PezzoDaNc? ConNc(RigaMaterialeViewModel riga) => _nc.Trova(riga.Dati) is { } pezzo && (riga.Dati.Nc.Length > 0 || pezzo.Consegna is null) ? pezzo : null;

        /// <summary>C'è almeno un pezzo con la sua NC.</summary>
        public bool HaNc => Righe.Any(r => ConNc(r) is not null);

        /// <summary>Allega le NC che ci sono, e dice quali mancano o sono di prima dell'ultima modifica all'intervento.</summary>
        internal async Task AllegaNcAsync()
        {
            if (InCorso) return;
            InCorso = true;
            try { await CercaNcAsync(); }
            finally { InCorso = false; }
        }

        private async Task CercaNcAsync()
        {
            var pezzi = Righe.Select(r => (Riga: r, Pezzo: ConNc(r))).ToArray();
            var trovati = (await DocumentiAsync()).ToArray();
            // Una già allegata può non essere più la sua: nella mail andrebbe quella che c'è adesso.
            string[] no = [.. trovati.Where(t => t.Documento.Stato is StatoDocumento.DiUnAltro or StatoDocumento.InUso).Select(t => t.Documento.File)];
            foreach (var allegato in Allegati.Where(a => no.Contains(a.Percorso, StringComparer.OrdinalIgnoreCase)).ToArray()) Allegati.Remove(allegato);
            if (no.Length > 0) Cambiato(nameof(HaAllegati));
            Allega([.. trovati.Where(t => t.Documento.Stato is not (StatoDocumento.Mancante or StatoDocumento.DiUnAltro or StatoDocumento.InUso)).Select(t => t.Documento.File)]);
            MostraAvvisiAllegati(
            [
                .. trovati.Where(t => t.Documento.Stato == StatoDocumento.Mancante).Select(t => new AvvisoAllegato(t.Riga, null, $"«{t.Riga.Nome.Trim()}»: il PDF della NC non è nella cartella del treno. Se è altrove, allegalo a mano")),
                .. trovati.Where(t => t.Documento.Stato == StatoDocumento.DiUnAltro).Select(t => new AvvisoAllegato(t.Riga, null, $"«{t.Riga.Nome.Trim()}»: nella cartella del treno c'è la NC di un altro intervento. Se la sua è altrove, allegala a mano")),
                .. trovati.Where(t => t.Documento.Stato == StatoDocumento.InUso).Select(t => new AvvisoAllegato(t.Riga, null, $"«{t.Riga.Nome.Trim()}»: la NC è in uso in un altro programma, e non si può controllare di quale lavoro è. Chiudila e premi di nuovo «Allega le NC»")),
                .. trovati.Where(t => t.Documento.Stato is StatoDocumento.Superato or StatoDocumento.FirmatoSuperato)
                    .Select(t => new AvvisoAllegato(t.Riga, t.Documento.File, $"«{t.Riga.Nome.Trim()}»: l'intervento è cambiato dopo che la NC è stata compilata, controllala")),
                .. pezzi.Where(p => p.Pezzo is null && p.Riga.Dati.Nc.Length > 0).Select(p => new AvvisoAllegato(p.Riga, null, $"«{p.Riga.Nome.Trim()}»: nell'intervento non c'è più. Se la NC serve, allegala a mano")),
            ]);
        }

        /// <summary>Le NC dei pezzi a video, e a che punto sono adesso nella cartella del treno.</summary>
        private async Task<IEnumerable<(DocumentoNc Documento, RigaMaterialeViewModel Riga)>> DocumentiAsync()
        {
            var pezzi = Righe.Select(r => (Riga: r, Pezzo: ConNc(r))).ToArray();
            var documenti = await _nc.DocumentiAsync(pezzi.Select(p => p.Pezzo).OfType<PezzoDaNc>().Distinct());
            return documenti.Select(d => (d, pezzi.First(p => p.Pezzo == d.Pezzo).Riga));
        }

        /// <summary>Vale finché ci sono la riga e il file di cui parla.</summary>
        private sealed record AvvisoAllegato(RigaMaterialeViewModel? Riga, string? File, string Testo);
        private IReadOnlyList<AvvisoAllegato> _avvisiAllegati = [];

        private void MostraAvvisiAllegati(IEnumerable<AvvisoAllegato> avvisi)
        {
            _avvisiAllegati = [.. avvisi];
            OnPropertyChanged(nameof(AvvisoAllegati));
            OnPropertyChanged(nameof(HaAvvisoAllegati));
        }

        /// <summary>Ciò che non si è potuto allegare: accanto agli allegati, perché con la finestra stretta gli esiti sono più in basso.</summary>
        public string AvvisoAllegati => string.Join(Environment.NewLine, _avvisiAllegati.Select(a => a.Testo));
        public bool HaAvvisoAllegati => _avvisiAllegati.Count > 0;

        // ------------------------------------------------------------------ i destinatari

        /// <summary>Quelli dell'impianto. Sulla pagina non si vedono: si gestiscono in Sviluppo, e la bozza li ha già.</summary>
        internal DestinatariMail Destinatari => _destinatari.Attuali.Per(Impianto);

        /// <summary>L'impianto non ha destinatari suoi: chi scrive lo deve sapere prima di inviare.</summary>
        public string AvvisoImpianto
        {
            get
            {
                bool daFiorenza = _destinatari.Attuali.DaFiorenza(Impianto);
                if (!daFiorenza && Destinatari.A.Count > 0) return string.Empty;
                string dove = _destinatari.Stato.Origine == OrigineDati.SharePoint ? $"si aggiungono a «{_destinatari.File}» nella cartella condivisa" : "si salvano in Sviluppo › Destinatari mail";
                return daFiorenza ? $"{Impianto} non ha ancora destinatari suoi: la mail va a quelli di {Interventi.Impianti.Fiorenza}. Quelli giusti {dove}."
                    : $"{Impianto} non ha ancora destinatari: {dove}, oppure scrivili nella bozza.";
            }
        }
        public bool HaAvvisoImpianto => AvvisoImpianto.Length > 0;

        /// <summary>Ciò che conviene sapere del giorno, dei destinatari e dei pezzi prima di inviare: accanto al pulsante, e di nuovo quando la bozza è aperta.</summary>
        private IReadOnlyList<string> AvvisiPrimaDiInviare =>
        [
            .. DataRimasta ? new[] { $"La data è rimasta al {Data:dd/MM/yyyy}, quando hai cominciato a scrivere: controllala" } : [],
            .. !HaAvvisoImpianto ? [] : new[] { Destinatari.A.Count == 0 ? $"Nessun destinatario per {Impianto}" : $"{Impianto} usa i destinatari di {Interventi.Impianti.Fiorenza}: controllali" },
            .. AvvisiNc,
        ];

        private IEnumerable<string> AvvisiQuantita => Righe.Select((r, n) => (Riga: r, Nome: r.Nome.Trim().Length > 0 ? r.Nome.Trim() : $"Materiale {n + 1}")).Where(v => v.Riga.QuantitaIncerta)
            .Select(v => $"{v.Nome}: quantità «{v.Riga.Quantita.Trim()}» non riconosciuta, nella mail vale 1");

        // ------------------------------------------------------------------ i testi

        private static readonly string[] DeiTesti = [nameof(Oggetto), nameof(Apertura), nameof(Posto), nameof(Chiusura)];

        /// <summary>Quelli da cui si parte: del tecnico, se li ha salvati, o del programma.</summary>
        private TestiConsegna DiPartenza => _archivio.Testi(Tipo.Valore, Impianto);

        private TestiConsegna Testi => _testiScritti.GetValueOrDefault((Tipo.Valore, Impianto)) ?? DiPartenza;

        public string Oggetto { get => Testi.Oggetto; set => ScriviTesti(Testi with { Oggetto = value ?? string.Empty }); }

        /// <summary>La frase prima del materiale, con <see cref="TestiConsegna.SegnoData"/> e <see cref="TestiConsegna.SegnoPosto"/>.</summary>
        public string Apertura { get => Testi.Apertura; set => ScriviTesti(Testi with { Apertura = value ?? string.Empty }); }

        /// <summary>Dove si trova il materiale: si sceglie a ogni consegna, non è fra i testi che si salvano.</summary>
        public string Posto { get => Testi.Posto; set => ScriviTesti(Testi with { Posto = value ?? string.Empty }); }

        public string Chiusura { get => Testi.Chiusura; set => ScriviTesti(Testi with { Chiusura = value ?? string.Empty }); }

        public IReadOnlyList<PostoPronto> PostiPronti => PostoPronto.Di(Impianto);
        public bool HaPostiPronti => PostiPronti.Count > 0;

        private void ScriviTesti(TestiConsegna nuovi, [CallerMemberName] string? proprieta = null)
        {
            if (nuovi == Testi) return;
            Tieni(nuovi);
            Cambiato(proprieta!);
        }

        private void Tieni(TestiConsegna testi)
        {
            if (testi == DiPartenza) _testiScritti.Remove((Tipo.Valore, Impianto));
            else _testiScritti[(Tipo.Valore, Impianto)] = testi;
        }

        /// <summary>Oggetto, apertura e chiusura tornano quelli di partenza; il posto resta quello di questa consegna.</summary>
        private void TogliTesti() => Tieni(DiPartenza with { Posto = Posto });

        /// <summary>Oggetto, apertura o chiusura diversi da quelli da cui si parte.</summary>
        public bool TestiCambiati => Testi with { Posto = DiPartenza.Posto } != DiPartenza;

        /// <summary>Quelli da cui si parte li ha salvati il tecnico, e non se ne stanno scrivendo altri.</summary>
        public bool TestiPersonali => !TestiCambiati && _archivio.Personalizzati(Tipo.Valore, Impianto);

        public string DescrizioneTesti => $"Questi testi valgono per «{Tipo.Nome}» a {Impianto}. {TestiConsegna.SegnoData} e {TestiConsegna.SegnoPosto} diventano la data e il posto scelti sopra.";

        private void SalvaTesti(TestiConsegna? testi)
        {
            string posto = Posto;
            if (!_archivio.SalvaTesti(Tipo.Valore, Impianto, testi))
            {
                Esiti = [new(TonoEsito.Errore, "I testi non si sono potuti salvare: il motivo è nel log del cantiere. Per questa mail valgono comunque")];
                return;
            }
            Tieni(DiPartenza with { Posto = posto });
            if (testi is null) _versione++; // cambiano anche quelli a video; salvandoli, invece, la consegna è la stessa
            Mostra(DeiTesti);
            Esiti = [new(TonoEsito.Fatto, testi is null ? $"Testi originali per «{Tipo.Nome}» a {Impianto}" : $"Testi salvati: «{Tipo.Nome}» a {Impianto} partirà sempre da questi")];
        }

        // ------------------------------------------------------------------ l'anteprima

        private AnteprimaConsegna _anteprima = AnteprimaConsegna.Vuota;
        /// <summary>La mail come si aprirà in Outlook, senza la firma.</summary>
        public AnteprimaConsegna Anteprima { get => _anteprima; private set => SetProperty(ref _anteprima, value); }

        private ConsegnaMateriale Consegna => new(Tipo.Valore, Impianto, Data!.Value, Testi, Formato.Valore, [.. Righe.Select(r => r.Dati)], Note);

        private void Cambiato(params string[] proprieta)
        {
            _versione++;
            Mostra(proprieta);
        }

        private void Mostra(params string[] proprieta)
        {
            foreach (string nome in proprieta) OnPropertyChanged(nome);
            if (_sospesa) return;
            SeguiOggi();
            var (pieno, conMateriale) = (HaContenuto, HaMateriale);
            if (!_pieno && pieno) // si comincia un'altra consegna: di quella di prima non c'è più nulla da dire
            {
                Esiti = [];
                MostraAperta(null);
            }
            if ((_pieno && !pieno) || (_conMateriale && !conMateriale)) // svuotata a mano: ciò che si scrive adesso è un'altra consegna
            {
                _id = Guid.NewGuid();
                Esiti = []; // erano di quella di prima
                MostraDaRiprendere();
            }
            (_pieno, _conMateriale) = (pieno, conMateriale);
            AllineaPezzi();
            Componi();
        }

        private void Componi()
        {
            var (consegna, adesso) = (Consegna, _adesso());
            Anteprima = new AnteprimaConsegna(ComposizioneConsegna.Oggetto(consegna, adesso), ComposizioneConsegna.Corpo(consegna, adesso),
                [.. AvvisiPrimaDiInviare, .. AvvisiQuantita, .. ComposizioneConsegna.Avvisi(consegna, adesso)]);
            foreach (string nome in new[] { nameof(AvvisoImpianto), nameof(HaAvvisoImpianto), nameof(TestiCambiati), nameof(TestiPersonali), nameof(HaNc) }) OnPropertyChanged(nome);
        }

        /// <summary>
        /// La pagina o la finestra torna a video, o è cambiato l'elenco dei destinatari: il giorno, i destinatari e i pezzi da consegnare di adesso. Ciò che si è scritto resta.
        /// </summary>
        internal void Aggiorna()
        {
            SeguiOggi();
            RileggiPezzi();
            Componi();
        }

        // ------------------------------------------------------------------ azzera e riprendi

        private ModuloConsegna Modulo => new(_id, _adesso(), Tipo.Valore, Impianto, Data!.Value, _data is not null, _testiScritti.GetValueOrDefault((Tipo.Valore, Impianto)), [.. Righe.Select(r => r.Dati).Where(d => !d.Vuoto)], Note,
            [.. Allegati.Select(a => a.Percorso)]) { TipoScelto = _tipoScelto, ImpiantoScelto = _impiantoScelto };

        private ModuloConsegna Vuoto => new(Guid.NewGuid(), _adesso(), TipoConsegna.Guasto, Interventi.Impianti.Fiorenza, _adesso().Date, false, null, [], string.Empty, []);

        private bool HaMateriale => Righe.Any(r => !r.Dati.Vuoto);

        /// <summary>C'è qualcosa che, andando perso, si dovrebbe riscrivere: vale la pena poterlo riprendere.</summary>
        private bool DaTenere => HaMateriale || Note.Trim().Length > 0 || HaAllegati || TestiCambiati;

        /// <summary>Si è cominciato a scrivere: basta anche solo il posto.</summary>
        private bool HaContenuto => DaTenere || Posto != DiPartenza.Posto;

        /// <summary>Le ultime consegne, tranne quella a video e quelle di soli pezzi consegnati nel frattempo.</summary>
        public IReadOnlyList<ConsegnaDaRiprendere> DaRiprendere =>
            [.. _archivio.Ultime.Where(u => u.Id != _id && (u.Materiali.Count == 0 || !u.Materiali.All(m => ConsegnatoDopo(u, m)))).Select(u => new ConsegnaDaRiprendere(u))];
        public bool HaDaRiprendere => DaRiprendere.Count > 0;

        /// <summary>Un pezzo di una consegna messa da parte è stato consegnato con un'altra. Uno scritto a mano può essere tornato riparato: conta solo se è successo dopo.</summary>
        private bool ConsegnatoDopo(ModuloConsegna modulo, MaterialeConsegnato materiale) => _nc.Trova(materiale)?.Consegna is { } quando && (materiale.Nc.Length > 0 || quando > modulo.Quando);

        private void MostraDaRiprendere()
        {
            OnPropertyChanged(nameof(DaRiprendere));
            OnPropertyChanged(nameof(HaDaRiprendere));
        }

        /// <summary>Lascia la consegna a video, tenendola fra quelle da riprendere se è cambiata, e ne mette un'altra, senza i pezzi consegnati nel frattempo.</summary>
        /// <param name="altra">Null per un modulo vuoto.</param>
        private void PassaA(ModuloConsegna? altra)
        {
            var tenuta = DaTenere && _versione != _tenuta ? Modulo : null;
            MaterialeConsegnato[] consegnati = altra is null ? [] : [.. altra.Materiali.Where(m => ConsegnatoDopo(altra, m))];
            if (consegnati.Length > 0)
            {
                string[] nc = [.. consegnati.Select(_nc.Trova).OfType<PezzoDaNc>().Select(_nc.File).OfType<string>()];
                altra = altra! with { Materiali = [.. altra.Materiali.Where(m => !consegnati.Contains(m))], Allegati = [.. altra.Allegati.Except(nc, StringComparer.OrdinalIgnoreCase)] };
            }
            bool scritta = _archivio.Salva(tenuta, altra);
            if (!scritta && tenuta is not null) _soloInMemoria.Add(tenuta.Id);
            Riempi(altra ?? Vuoto);
            if (altra is not null) MostraAperta(null); // con la pagina vuota l'ultima bozza si può ancora annullare: non se n'è cominciata un'altra
            if (scritta) _salvata = _versione;
            if (consegnati.Length > 0) SeguiIPezzi();
            Esiti =
            [
                .. scritta || tenuta is null ? [] : new VoceEsito[] { new(TonoEsito.Avviso, "La consegna di prima non si è potuta salvare su questo PC: con «Riprendi» la ritrovi solo finché non chiudi il programma o cambi cantiere") },
                .. consegnati.Select(m => new VoceEsito(TonoEsito.Avviso, $"«{m.Nome.Trim()}» nel frattempo è stato consegnato: qui non c'è più")),
            ];
            Aggiorna();
        }

        private void Riempi(ModuloConsegna modulo)
        {
            _sospesa = true;
            try
            {
                _testiScritti.Clear();
                _tipo = Tipi.First(t => t.Valore == modulo.Tipo);
                _impianto = Interventi.Impianti.Valido(modulo.Impianto);
                (_data, _giorno, _pieno) = (modulo.DataScelta ? modulo.Data.Date : null, modulo.Data.Date, true); // il giorno è già quello giusto
                (_id, _conMateriale) = (modulo.Id, modulo.Materiali.Count > 0);
                _note = modulo.Note;
                MostraAvvisiAllegati([]);
                (_tipoScelto, _impiantoScelto) = (modulo.TipoScelto, modulo.ImpiantoScelto);
                Righe.Clear();
                _statiScelti = Misto && modulo.Materiali.Count > 0;
                foreach (var materiale in modulo.Materiali.DefaultIfEmpty(Nuovo())) Aggiungi(Misto ? materiale : materiale with { Stato = Tipo.Valore.Stato() });
                Allegati.Clear();
                foreach (string file in modulo.Allegati) Allegati.Add(new AllegatoConsegna(file));
                if (modulo.Testi is { } testi) ScriviTesti(testi);
            }
            finally
            {
                _sospesa = false;
            }
            Cambiato(string.Empty); // tutte
            _tenuta = _archivio.Ultime.Any(u => u.Id == modulo.Id && u.Quando == modulo.Quando) ? _versione : -1;
        }

        /// <summary>Si lascia la pagina, o il cantiere: ciò che si è scritto si ritrova. Senza cambiamenti non tocca il disco.</summary>
        internal void Conserva()
        {
            if (_versione == _salvata ? !_archivio.Riprova() : !_archivio.Salva(null, HaContenuto ? Modulo : null)) return;
            _salvata = _versione;
            _soloInMemoria.Clear();
        }

        /// <summary>C'è una consegna scritta che su questo PC non si riesce a salvare: uscendo andrebbe persa.</summary>
        internal bool NonSalvata
        {
            get
            {
                Conserva();
                return (HaContenuto && _versione != _salvata) || _soloInMemoria.Count > 0;
            }
        }

        // ------------------------------------------------------------------ Outlook e appunti

        private bool _inCorso;
        /// <summary>Outlook si sta aprendo, o si cercano le NC. Intanto il modulo è fermo: la bozza è ciò che si vede, e se non si apre è ancora tutto lì.</summary>
        public bool InCorso
        {
            get => _inCorso;
            private set
            {
                if (!SetProperty(ref _inCorso, value)) return;
                OnPropertyChanged(nameof(Modificabile));
                CommandManager.InvalidateRequerySuggested();
            }
        }
        public bool Modificabile => !InCorso;

        private IReadOnlyList<VoceEsito> _esiti = [];
        public IReadOnlyList<VoceEsito> Esiti { get => _esiti; private set => SetProperty(ref _esiti, value); }

        /// <summary>L'ultima consegna aperta in Outlook, con i pezzi segnati allora; null da quando se ne comincia un'altra.</summary>
        private (ModuloConsegna Modulo, IReadOnlyList<string> Segnati)? _aperta;
        public bool HaAperta => _aperta is not null;

        private void MostraAperta((ModuloConsegna, IReadOnlyList<string>)? aperta)
        {
            _aperta = aperta;
            OnPropertyChanged(nameof(HaAperta));
            CommandManager.InvalidateRequerySuggested();
        }

        private void NonInviata()
        {
            if (_aperta is not { } aperta) return;
            _nc.Riproponi(aperta.Segnati);
            PassaA(aperta.Modulo);
        }

        internal async Task ApriAsync()
        {
            if (InCorso) return;
            InCorso = true;
            Esiti = [];
            using var segnata = _iniziaOperazione("preparazione della consegna materiale");
            Aggiorna(); // dall'ultimo cambiamento può essere passata la mezzanotte
            var (avvisi, modulo, daTenere) = (AvvisiPrimaDiInviare, Modulo, DaTenere);
            string[] allegati = [.. modulo.Allegati];
            var bozza = ComposizioneConsegna.Componi(Consegna, Destinatari, allegati, modulo.Quando);
            try
            {
                string[] mancanti = await Task.Run(() => allegati.Where(f => !File.Exists(f)).ToArray()); // può essere una cartella di rete
                if (mancanti.Length > 0)
                {
                    Esiti = [.. mancanti.Select(f => new VoceEsito(TonoEsito.Errore, $"«{Path.GetFileName(f)}» non c'è più: toglilo dagli allegati, o allegalo di nuovo, e riapri la bozza"))];
                    return;
                }
                // Allegata la NC, nella cartella del treno può essere arrivata quella di un altro intervento, con lo stesso nome.
                var allegate = (await DocumentiAsync()).Where(d => allegati.Contains(d.Documento.File, StringComparer.OrdinalIgnoreCase)).ToArray();
                VoceEsito[] fermi =
                [
                    .. allegate.Where(d => d.Documento.Stato == StatoDocumento.DiUnAltro).Select(d => new VoceEsito(TonoEsito.Errore, $"«{d.Riga.Nome.Trim()}»: al posto della sua NC, nella cartella del treno adesso c'è quella di un altro intervento. Toglila dagli allegati, allega a mano quella giusta e riapri la bozza")),
                    .. allegate.Where(d => d.Documento.Stato == StatoDocumento.InUso).Select(d => new VoceEsito(TonoEsito.Errore, $"«{d.Riga.Nome.Trim()}»: la NC è in uso in un altro programma, e non si può controllare di quale lavoro è. Chiudila e riapri la bozza")),
                ];
                if (fermi.Length > 0)
                {
                    Esiti = fermi;
                    return;
                }
                avvisi = [.. avvisi, .. allegate.Where(d => d.Documento.Stato is StatoDocumento.Superato or StatoDocumento.FirmatoSuperato).Select(d => $"{d.Riga.Nome.Trim()}: l'intervento è cambiato dopo che la NC è stata compilata, controllala")];
                await _posta.ApriAsync([bozza]);
                var segnati = _nc.Segna(modulo.Materiali, modulo.Quando);
                if (daTenere) // una bozza vuota non è una consegna
                {
                    Riempi(Vuoto);
                    MostraAperta((modulo, segnati));
                    _archivio.Fatta(modulo.Id);
                    _soloInMemoria.Remove(modulo.Id);
                    _tolti.Clear();
                    MostraTolto();
                }
                Aggiorna();
                Esiti =
                [
                    new(TonoEsito.Fatto, "Bozza aperta in Outlook: controllala e inviala tu"),
                    .. segnati.Count == 0 ? [] : new VoceEsito[] { new(TonoEsito.Fatto, segnati.Count == 1 ? "Un pezzo è segnato come consegnato: non viene più proposto" : $"{segnati.Count} pezzi sono segnati come consegnati: non vengono più proposti") },
                    .. avvisi.Select(a => new VoceEsito(TonoEsito.Avviso, a)),
                ];
            }
            catch (PostaException ex)
            {
                _anomalia("IMC Fiorenza: consegna materiale", ex);
                Esiti = [new(TonoEsito.Errore, ex.Message), new(TonoEsito.Avviso, "Intanto puoi scriverla altrove: «Copia oggetto» e «Copia testo» qui accanto")];
            }
            finally
            {
                InCorso = false;
            }
        }

        private void Copia(string testo, string? html, string fatto)
        {
            try
            {
                if (testo.Length == 0) return;
                _dialoghi.Copia(testo, html);
                Esiti = [new(TonoEsito.Fatto, fatto)];
            }
            catch (ExternalException ex)
            {
                _anomalia("IMC Fiorenza: appunti occupati", ex);
                Esiti = [new(TonoEsito.Errore, "Gli appunti di Windows sono occupati da un altro programma: riprova")];
            }
        }
    }

    /// <summary>La mail come si vedrà, e ciò che conviene controllare prima di aprirla.</summary>
    public sealed record AnteprimaConsegna(string Oggetto, IReadOnlyList<BloccoMail> Corpo, IReadOnlyList<string> Avvisi)
    {
        internal static AnteprimaConsegna Vuota { get; } = new(string.Empty, [], []);

        public bool HaAvvisi => Avvisi.Count > 0;
    }
}
