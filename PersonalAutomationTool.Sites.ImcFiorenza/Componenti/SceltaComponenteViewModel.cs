using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Input;
using PersonalAutomationTool.Shell.Infrastruttura;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Componenti
{
    /// <summary>
    /// La scelta di un apparato dal catalogo della famiglia di treni su cui si lavora, scrivendone il nome o il PN. È la stessa nell'intervento e nelle
    /// pagine dei documenti (<see cref="ComponentSearchPicker"/> la mostra).
    ///
    /// <para>
    /// Nome e PN cambiano solo insieme, e solo scegliendo una voce del catalogo: ciò che si sta scrivendo è una ricerca, e finché non diventa una scelta
    /// non arriva a chi usa questo oggetto. Lasciando il campo con un testo che non è una voce torna la scelta di prima, e si dice perché.
    /// Tutto in memoria, dal thread UI.
    /// </para>
    /// </summary>
    public sealed class SceltaComponenteViewModel : ViewModelBase
    {
        /// <summary>Senza treno non si sa quale catalogo usare.</summary>
        public const string SenzaTreno = "Seleziona prima un treno (421/522 o 521)";

        private readonly Func<FamigliaTreni, CatalogoComponenti?> _cataloghi;
        private readonly Action<VoceComponente?> _scelto;
        private readonly Func<VoceComponente, string?>? _rifiuta;
        private FamigliaTreni? _famiglia;
        private CatalogoComponenti? _catalogo;
        private string _nomeScelto = string.Empty, _pnScelto = string.Empty;
        private string? _avviso;
        private bool _cercando, _navigato;

        /// <param name="cataloghi">Il catalogo di una famiglia; null se non c'è ancora.</param>
        /// <param name="scelto">Riceve la voce scelta, o null quando si svuota.</param>
        /// <param name="rifiuta">Perché una voce del catalogo qui non si può scegliere; null se si può.</param>
        internal SceltaComponenteViewModel(Func<FamigliaTreni, CatalogoComponenti?> cataloghi, Action<VoceComponente?> scelto, Func<VoceComponente, string?>? rifiuta = null)
        {
            (_cataloghi, _scelto, _rifiuta) = (cataloghi, scelto, rifiuta);
            SvuotaCommand = new RelayCommand(_ => Svuota(), _ => HaTesto);
            ScegliCommand = new RelayCommand(v => { if (v is VoceComponente voce) Scegli(voce); });
        }

        /// <summary>Il pulsante × accanto ai campi.</summary>
        public ICommand SvuotaCommand { get; }

        /// <summary>Sceglie la voce nel parametro: un clic nell'elenco.</summary>
        public ICommand ScegliCommand { get; }

        /// <summary>Es. «Componente 2»; vuoto quando è uno solo.</summary>
        public string Titolo { get; init; } = string.Empty;
        public bool HaTitolo => Titolo.Length > 0;

        // ------------------------------------------------------------------ ciò che si vede

        private string _nome = string.Empty;
        /// <summary>Il campo del nome: scrivendoci si cerca.</summary>
        public string Nome { get => _nome; set { if (SetProperty(ref _nome, value ?? string.Empty)) Cerca(); } }

        private string _pn = string.Empty;
        /// <summary>Il campo del PN: scrivendoci si cerca.</summary>
        public string Pn { get => _pn; set { if (SetProperty(ref _pn, value ?? string.Empty)) Cerca(); } }

        public bool HaTesto => Nome.Length > 0 || Pn.Length > 0;

        private IReadOnlyList<VoceComponente> _risultati = [];
        public IReadOnlyList<VoceComponente> Risultati
        {
            get => _risultati;
            private set
            {
                if (SetProperty(ref _risultati, value)) OnPropertyChanged(nameof(SenzaRisultati));
            }
        }
        public bool SenzaRisultati => Risultati.Count == 0;

        private VoceComponente? _evidenziata;
        /// <summary>La riga accesa: quella che Invio sceglie.</summary>
        public VoceComponente? Evidenziata { get => _evidenziata; set => SetProperty(ref _evidenziata, value); }

        private bool _aperto;
        /// <summary>L'elenco è a video.</summary>
        public bool Aperto { get => _aperto; set => SetProperty(ref _aperto, value && Abilitato); }

        /// <summary>Si può cercare: si sa il treno, e il suo catalogo c'è.</summary>
        public bool Abilitato => _catalogo is not null;

        /// <summary>Perché non si può cercare; vuoto se si può.</summary>
        public string Guida => _famiglia is not { } famiglia ? SenzaTreno
            : _catalogo is null ? $"Il catalogo {famiglia.Nome()} non c'è ancora: arriva da «{Condivisi.CartellaCondivisa.NomeComponenti}» nella cartella SharePoint" : string.Empty;
        public bool HaGuida => Guida.Length > 0;

        /// <summary>Al posto dell'elenco, quando non c'è nulla.</summary>
        public string TestoSenzaRisultati => _famiglia is { } famiglia ? $"Nessun componente trovato per {famiglia.Sigla()}" : SenzaTreno;

        /// <summary>Perché ciò che c'è scritto non va bene; vuoto se va bene.</summary>
        public string Errore => _avviso ?? (_cercando ? string.Empty : ControlloApparati.Problema(_ => _catalogo, _famiglia, _nomeScelto, _pnScelto) ?? string.Empty);
        public bool HaErrore => Errore.Length > 0;

        /// <summary>La voce scelta; null se non c'è, o se nome e PN non sono nel catalogo di questi treni.</summary>
        public VoceComponente? Scelta => _nomeScelto.Length + _pnScelto.Length == 0 ? null : _catalogo?.Trova(_nomeScelto, _pnScelto);

        // ------------------------------------------------------------------ da fuori

        /// <summary>I dati dell'apparato, o il treno, sono quelli indicati. Ciò che si sta scrivendo non si tocca, se i dati sono gli stessi.</summary>
        internal void Mostra(FamigliaTreni? famiglia, string nome, string pn)
        {
            var catalogo = famiglia is { } sua ? _cataloghi(sua) : null;
            bool altroCatalogo = famiglia != _famiglia || !ReferenceEquals(catalogo, _catalogo), altriDati = (nome, pn) != (_nomeScelto, _pnScelto);
            if (!altroCatalogo && !altriDati) return;
            (_famiglia, _catalogo, _nomeScelto, _pnScelto) = (famiglia, catalogo, nome, pn);
            if (altroCatalogo) _avviso = null; // parlava dell'altro
            if (altriDati || famiglia is null || catalogo is null) Ripristina();
            else if (_cercando) Cerca();
            Aggiorna();
        }

        // ------------------------------------------------------------------ tastiera e mouse

        /// <summary>Ciò che si è scritto di nuovo, in uno dei campi o in tutti e due: il testo della voce già scelta non è una ricerca.</summary>
        private string Scritto => string.Join(' ', new[] { Nome == _nomeScelto ? string.Empty : Nome, Pn == _pnScelto ? string.Empty : Pn }).Trim();

        private void Cerca()
        {
            if (_catalogo is null) return;
            (_cercando, _navigato, _avviso) = (Nome != _nomeScelto || Pn != _pnScelto, false, null);
            Risultati = _catalogo.Cerca(_cercando ? Scritto : Nome);
            Evidenziata = Risultati.FirstOrDefault();
            Aperto = true;
            Aggiorna();
        }

        /// <summary>Tutto il catalogo, con la voce già scelta accesa.</summary>
        public void Apri()
        {
            if (_catalogo is null || Aperto) return;
            if (!_cercando) Risultati = _catalogo.Voci;
            Evidenziata = Scelta is { } scelta && Risultati.Contains(scelta) ? scelta : Risultati.FirstOrDefault();
            _navigato = false;
            Aperto = true;
        }

        /// <summary>Le frecce: una riga più su o più giù. A elenco chiuso lo aprono.</summary>
        public void Sposta(int righe)
        {
            if (!Aperto)
            {
                Apri();
                return;
            }
            if (Risultati.Count == 0) return;
            int posto = Evidenziata is null ? -1 : Risultati.ToList().IndexOf(Evidenziata);
            Evidenziata = Risultati[Math.Clamp(posto + righe, 0, Risultati.Count - 1)];
            _navigato = true;
        }

        /// <summary>Invio: sceglie la riga accesa.</summary>
        /// <returns>Falso se non c'era nulla da scegliere.</returns>
        public bool Conferma()
        {
            if (!Aperto || Evidenziata is not { } voce) return false;
            Scegli(voce);
            return true;
        }

        /// <summary>Tab: sceglie solo se non c'è dubbio, cioè se è rimasta una riga sola o ci si è arrivati con le frecce. Poi il campo si lascia.</summary>
        public void Passa()
        {
            if (Aperto && (_navigato || (_cercando && Risultati.Count == 1))) Conferma();
        }

        /// <summary>Esc: chiude l'elenco e torna alla scelta di prima.</summary>
        /// <returns>Falso se non c'era nulla da annullare.</returns>
        public bool Annulla()
        {
            if (!Aperto && !_cercando) return false;
            Ripristina();
            _avviso = null;
            Aggiorna();
            return true;
        }

        /// <summary>Il pulsante ×: nessun apparato.</summary>
        public void Svuota()
        {
            (_nomeScelto, _pnScelto, _avviso) = (string.Empty, string.Empty, null);
            Ripristina();
            Aggiorna();
            _scelto(null);
        }

        /// <summary>
        /// Si passa ad altro. Un nome o un PN scritto per intero vale come una scelta; cancellare tutto toglie l'apparato; qualunque altra cosa si
        /// scarta e torna la scelta di prima.
        /// </summary>
        public void Lasciato()
        {
            if (!_cercando)
            {
                Aperto = false;
                return;
            }
            string scritto = Scritto;
            if (scritto.Length == 0)
            {
                Svuota();
                return;
            }
            if ((_catalogo?.Trova(Nome, Pn) ?? _catalogo?.Esatta(scritto)) is { } voce)
            {
                Scegli(voce);
                return;
            }
            Ripristina();
            _avviso = $"«{scritto}» non è una voce del catalogo {_famiglia!.Value.Nome()}: " + (HaTesto ? "è rimasto l'apparato di prima" : "scegline una dall'elenco");
            Aggiorna();
        }

        internal void Scegli(VoceComponente voce)
        {
            if (_catalogo is null || !_catalogo.Voci.Contains(voce)) return; // una riga di un elenco già cambiato
            if (_rifiuta?.Invoke(voce) is { } motivo)
            {
                Ripristina();
                _avviso = motivo;
                Aggiorna();
                return;
            }
            bool uguale = (voce.Nome, voce.Pn) == (_nomeScelto, _pnScelto);
            (_nomeScelto, _pnScelto, _avviso) = (voce.Nome, voce.Pn, null);
            Ripristina();
            Aggiorna();
            if (!uguale) _scelto(voce);
        }

        /// <summary>I campi come la scelta, a elenco chiuso.</summary>
        private void Ripristina()
        {
            _cercando = _navigato = false;
            Aperto = false;
            SetProperty(ref _nome, _nomeScelto, nameof(Nome));
            SetProperty(ref _pn, _pnScelto, nameof(Pn));
        }

        private void Aggiorna()
        {
            foreach (string proprieta in new[] { nameof(HaTesto), nameof(Abilitato), nameof(Guida), nameof(HaGuida), nameof(TestoSenzaRisultati), nameof(Errore), nameof(HaErrore), nameof(Scelta) })
                OnPropertyChanged(proprieta);
        }
    }
}
