using System;
using System.Collections.Generic;
using PersonalAutomationTool.Sites.ImcAvMilano.Core;
using PersonalAutomationTool.Sites.ImcAvMilano.Modules.Panoramica;
using PersonalAutomationTool.Shell.Infrastruttura;

namespace PersonalAutomationTool.Sites.ImcAvMilano.Modules.Home
{
    /// <summary>
    /// Una cartella madre di LOG &amp; DUMP, cioè un intervento. Dal redesign della pagina Interventi
    /// (§6.1-septuagies-quater di PROJECT_MEMORY.md) porta anche ciò che la lista a sinistra e l'intestazione del
    /// dettaglio mostrano: flotta, ticket, loco, software, tecnico e avanzamento, tutti ricavati dai nomi su disco
    /// (<see cref="DatiIntervento"/>).
    /// </summary>
    public class PendingMaintenanceModel : ViewModelBase
    {
        private string _tipoTreno = string.Empty;
        /// <summary>Nome della cartella madre ("ETR700 21"): è anche il titolo dell'intervento.</summary>
        public string TipoTreno
        {
            get => _tipoTreno;
            set
            {
                if (SetProperty(ref _tipoTreno, value)) OnPropertyChanged(nameof(Flotta));
            }
        }

        private int _numeroCartelle;
        public int NumeroCartelle
        {
            get => _numeroCartelle;
            set => SetProperty(ref _numeroCartelle, value);
        }

        private string _data = string.Empty;
        public string Data
        {
            get => _data;
            set => SetProperty(ref _data, value);
        }

        private int _giorni;
        public int Giorni
        {
            get => _giorni;
            set
            {
                if (!SetProperty(ref _giorni, value)) return;
                OnPropertyChanged(nameof(Eta));
                OnPropertyChanged(nameof(TonoEta));
            }
        }

        /// <summary>"9 giorni", "Da ieri", "Oggi": come nella Panoramica.</summary>
        public string Eta => CalcoloPanoramica.Eta(Giorni);

        /// <summary>Giallo oltre 7 giorni, rosso oltre 14: come nella Panoramica.</summary>
        public Tono TonoEta => CalcoloPanoramica.TonoEta(Giorni);

        private string _percorso = string.Empty;
        public string Percorso
        {
            get => _percorso;
            set => SetProperty(ref _percorso, value);
        }

        private bool _isExpanded;
        public bool IsExpanded
        {
            get => _isExpanded;
            set => SetProperty(ref _isExpanded, value);
        }

        private List<string> _subFolders = [];
        public List<string> SubFolders
        {
            get => _subFolders;
            set => SetProperty(ref _subFolders, value);
        }

        // ------------------------------------------------------------------
        // Pagina Interventi (redesign)
        // ------------------------------------------------------------------

        private DatiIntervento _dati = DatiIntervento.Vuoti;
        /// <summary>Flotta, ticket, loco, software, data e tecnico ricavati dai nomi delle sottocartelle SR.</summary>
        public DatiIntervento Dati
        {
            get => _dati;
            set
            {
                if (!SetProperty(ref _dati, value)) return;
                OnPropertyChanged(nameof(Riassunto));
                OnPropertyChanged(nameof(Flotta));
                OnPropertyChanged(nameof(TestoRicerca));
            }
        }

        /// <summary>"SR1250031 · loco 117": la riga sotto il titolo nella lista.</summary>
        public string Riassunto
        {
            get
            {
                var parti = new List<string>();
                if (Dati.Ticket.Count > 0) parti.Add(string.Join(" · ", Dati.Ticket));
                if (Dati.Loco.Count > 0) parti.Add("loco " + string.Join(", ", Dati.Loco));
                return parti.Count > 0 ? string.Join(" · ", parti) : $"{NumeroCartelle} cartelle";
            }
        }

        private AvanzamentoIntervento? _avanzamento;
        /// <summary>I cinque passi (cartelle, PDF, email, ZIP, rete) dai file della cartella; nullo se illeggibile.</summary>
        public AvanzamentoIntervento? Avanzamento
        {
            get => _avanzamento;
            set
            {
                if (!SetProperty(ref _avanzamento, value)) return;
                OnPropertyChanged(nameof(ProssimoPasso));
                OnPropertyChanged(nameof(Passi));
                OnPropertyChanged(nameof(Completo));
            }
        }

        /// <summary>I passi numerati per le tacche della lista e la pipeline del dettaglio; vuoto se illeggibile.</summary>
        public IReadOnlyList<PassoVista> Passi
        {
            get
            {
                if (Avanzamento is null) return [];
                var prossimo = Avanzamento.Prossimo;
                var passi = new List<PassoVista>(Avanzamento.Passi.Count);
                for (int i = 0; i < Avanzamento.Passi.Count; i++)
                {
                    var passo = Avanzamento.Passi[i];
                    passi.Add(new PassoVista(i + 1, passo.Nome, passo.Stato, passo.Dettaglio, ReferenceEquals(passo, prossimo), PassoVista.SchedaDi(passo.Nome)));
                }
                return passi;
            }
        }

        /// <summary>La flotta: il tipo letto dalle sottocartelle SR, altrimenti la prima parola del nome della cartella.</summary>
        public string Flotta => Dati.Flotta.Length > 0 ? Dati.Flotta : TipoTreno.Split(' ', 2)[0];

        /// <summary>Il prossimo passo detto come cosa da fare, o "Completo".</summary>
        public string ProssimoPasso => Avanzamento?.Prossimo?.Prossimo is { Length: > 0 } prossimo ? prossimo
                                     : Avanzamento is null ? string.Empty : "Completo";

        public bool Completo => Avanzamento is { Prossimo: null };

        /// <summary>Testo su cui cerca la casella della lista: nome, ticket (anche senza "SR") e loco.</summary>
        public string TestoRicerca => $"{TipoTreno} {string.Join(" ", Dati.Ticket)} {string.Join(" ", Dati.Ticket).Replace("SR", "", StringComparison.OrdinalIgnoreCase)} {string.Join(" ", Dati.Loco)}";
    }
}
