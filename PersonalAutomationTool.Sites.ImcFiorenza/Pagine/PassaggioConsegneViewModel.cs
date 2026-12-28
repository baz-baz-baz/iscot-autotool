using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;
using PersonalAutomationTool.Shell.Infrastruttura;
using PersonalAutomationTool.Sites.ImcFiorenza.Consegne;
using PersonalAutomationTool.Sites.ImcFiorenza.Interventi;
using PersonalAutomationTool.Sites.ImcFiorenza.Posta;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Pagine
{
    /// <summary>Un intervento da raccontare a chi arriva.</summary>
    /// <param name="Quando">«di questo turno» o «ancora aperto».</param>
    /// <param name="Aggiunto">La sua riga è già nel testo.</param>
    public sealed record VoceConsegna(string Titolo, string Quando, string Riga, bool Aggiunto);

    /// <summary>
    /// «Passaggio consegne»: le novità del turno già scritte dagli interventi, da ritoccare, e un pulsante che apre in Outlook la mail pronta. Outlook si
    /// legge solo quando lo si preme. Dal thread UI.
    /// </summary>
    public sealed class PassaggioConsegneViewModel : ViewModelBase
    {
        private const int TurniProposti = 3;

        private readonly ArchivioInterventi _archivio;
        private readonly IPosta _posta;
        private readonly Func<DateTime> _adesso;
        private readonly Func<string, IDisposable> _iniziaOperazione;
        private readonly Action<string, Exception?> _anomalia;

        /// <summary>Il testo ricavato dagli interventi l'ultima volta: se a video ce n'è un altro, l'ha scritto il tecnico.</summary>
        private string _ricavato = string.Empty;

        internal PassaggioConsegneViewModel(ArchivioInterventi archivio, IPosta posta, Func<DateTime> adesso, Func<string, IDisposable> iniziaOperazione, Action<string, Exception?> anomalia)
        {
            (_archivio, _posta, _adesso, _iniziaOperazione, _anomalia) = (archivio, posta, adesso, iniziaOperazione, anomalia);
            PreparaCommand = new RelayCommand(_ => _ = PreparaAsync(), _ => !InCorso);
            AggiungiCommand = new RelayCommand(v => { if (v is VoceConsegna voce) Testo = $"{Testo.TrimEnd()}\n{voce.Riga}".TrimStart('\n'); });
            RifaiCommand = new RelayCommand(_ => Ricava());
            Aggiorna();
        }

        /// <summary>Apre in Outlook la mail pronta: non la invia.</summary>
        public ICommand PreparaCommand { get; }

        /// <summary>Aggiunge al testo la riga di un intervento.</summary>
        public ICommand AggiungiCommand { get; }

        /// <summary>Riscrive il testo dagli interventi del turno.</summary>
        public ICommand RifaiCommand { get; }

        private IReadOnlyList<TurnoLavorato> _turni = [];
        public IReadOnlyList<TurnoLavorato> Turni { get => _turni; private set => SetProperty(ref _turni, value); }

        private TurnoLavorato? _turno;
        public TurnoLavorato? Turno
        {
            get => _turno;
            set
            {
                if (value is null || !SetProperty(ref _turno, value)) return;
                if (!Modificato) Ricava();
                else AllineaVoci();
            }
        }

        private string _testo = string.Empty;
        /// <summary>Le novità del turno, una per riga.</summary>
        public string Testo
        {
            get => _testo;
            set
            {
                if (!SetProperty(ref _testo, value ?? string.Empty)) return;
                OnPropertyChanged(nameof(Modificato));
                AllineaVoci();
            }
        }

        /// <summary>Il testo a video l'ha cambiato il tecnico: non si riscrive da solo.</summary>
        public bool Modificato => Testo.ReplaceLineEndings("\n").Trim() != _ricavato;

        /// <summary>Il testo è stato cambiato e non c'è ancora una mail che lo contiene.</summary>
        internal bool DaPreparare => Modificato && Testo.Trim().Length > 0 && Testo != _preparato;
        private string? _preparato;

        private IReadOnlyList<VoceConsegna> _voci = [];
        /// <summary>Gli interventi del turno e quelli ancora aperti.</summary>
        public IReadOnlyList<VoceConsegna> Voci { get => _voci; private set { if (SetProperty(ref _voci, value)) OnPropertyChanged(nameof(HaVoci)); } }
        public bool HaVoci => Voci.Count > 0;

        private bool _inCorso;
        public bool InCorso { get => _inCorso; private set { if (SetProperty(ref _inCorso, value)) CommandManager.InvalidateRequerySuggested(); } }

        private IReadOnlyList<VoceEsito> _esiti = [];
        public IReadOnlyList<VoceEsito> Esiti { get => _esiti; private set => SetProperty(ref _esiti, value); }

        /// <summary>La pagina torna a video: turni e interventi di adesso. Ciò che il tecnico ha scritto resta.</summary>
        internal void Aggiorna()
        {
            var scelto = _turno;
            var turni = TurnoLavorato.Ultimi(SitoImcFiorenza.Descrittore.Turni, _adesso(), TurniProposti);
            bool nuovo = !turni.SequenceEqual(Turni);
            Turni = turni;
            if (nuovo || scelto is null)
            {
                _turno = scelto is not null && Modificato && turni.Contains(scelto) ? scelto : turni[0];
                OnPropertyChanged(nameof(Turno));
            }
            if (!Modificato) Ricava();
            else AllineaVoci();
        }

        private void Ricava()
        {
            _ricavato = string.Join("\n", _archivio.Tutti.Where(i => _turno!.Comprende(i)).Reverse().Select(PassaggioConsegne.Riga));
            Testo = _ricavato;
            OnPropertyChanged(nameof(Modificato));
            AllineaVoci();
        }

        private void AllineaVoci()
        {
            var interventi = _archivio.Tutti.Select(i => (Intervento: i, Suo: _turno!.Comprende(i))).Where(v => v.Suo || !v.Intervento.Concluso).OrderByDescending(v => v.Suo)
                .Select(v => (v.Intervento, v.Suo, Riga: PassaggioConsegne.Riga(v.Intervento))).ToList();

            // Un inizio di riga racconta un intervento solo, ma due sullo stesso treno e cabina cominciano uguale: prima chi ha la sua riga com'era, poi gli altri, dal turno.
            List<string> righe = [.. Testo.Split('\n').Select(r => r.Trim())];
            HashSet<string> aggiunti = [.. interventi.Where(v => righe.Remove(v.Riga)).Select(v => v.Intervento.Id)];
            foreach (var v in interventi.Where(v => !aggiunti.Contains(v.Intervento.Id)))
            {
                string inizio = Inizio(v.Riga);
                if (righe.FindIndex(r => r.Contains(inizio, StringComparison.OrdinalIgnoreCase)) is not (>= 0 and var n)) continue;
                righe[n] = righe[n].Remove(righe[n].IndexOf(inizio, StringComparison.OrdinalIgnoreCase), inizio.Length); // il resto può raccontarne un altro
                aggiunti.Add(v.Intervento.Id);
            }

            VoceConsegna[] voci =
            [
                .. interventi.Select(v => new VoceConsegna(v.Intervento.Titolo, v.Suo ? "di questo turno" : $"ancora aperto, del {v.Intervento.Giorno.ToString("dd/MM", CultureInfo.InvariantCulture)}",
                    v.Riga, aggiunti.Contains(v.Intervento.Id))),
            ];
            if (!voci.SequenceEqual(Voci)) Voci = voci; // ridisegnarle a ogni lettera rallenta chi scrive
        }

        /// <summary>«ETR522-017 Cab1 =»: il resto della riga il tecnico può averlo cambiato.</summary>
        private static string Inizio(string riga) => riga[..(riga.IndexOf('=') + 1)];

        internal async Task PreparaAsync()
        {
            if (InCorso) return;
            InCorso = true;
            Esiti = [];
            using var segnata = _iniziaOperazione("preparazione del passaggio consegne");
            string testo = Testo;
            try
            {
                var precedente = await _posta.UltimoPassaggioAsync();
                await _posta.ApriAsync([PassaggioConsegne.Componi(testo, precedente)]);
                _preparato = testo;
                Esiti = precedente is null
                    ? [new(TonoEsito.Avviso, "Mail aperta in Outlook. Non ho trovato un passaggio consegne precedente: destinatari e attività in sospeso vanno scritti a mano")]
                    :
                    [
                        new(TonoEsito.Fatto, $"Mail aperta in Outlook, sopra a quella del {precedente.Quando.ToString("dd/MM 'alle' HH:mm", CultureInfo.InvariantCulture)}: togli ciò che non serve più, controlla e invia"),
                        .. precedente.Destinatari.Vuoti ? new VoceEsito[] { new(TonoEsito.Avviso, "I destinatari non si sono potuti leggere: scrivili a mano") } : [],
                    ];
            }
            catch (PostaException ex)
            {
                _anomalia("IMC Fiorenza: passaggio consegne", ex);
                Esiti = [new(TonoEsito.Errore, ex.Message)];
            }
            finally
            {
                InCorso = false;
            }
        }
    }
}
