using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows.Data;
using PersonalAutomationTool.Core;

namespace PersonalAutomationTool
{
    /// <summary>Una riga della ricerca rapida (Ctrl+K): una pagina, un'azione o un intervento.</summary>
    /// <param name="Gruppo">"VAI A", "AZIONI", "INTERVENTI", "AZIONI RAPIDE": l'intestazione del gruppo, così com'è.</param>
    /// <param name="Icona">Glifo di Segoe Fluent Icons.</param>
    /// <param name="Dettaglio">Testo grigio a destra (ticket e loco di un intervento); entra nella ricerca.</param>
    /// <param name="Scorciatoia">Tasti mostrati a destra (es. "Ctrl N"); non entra nella ricerca.</param>
    public sealed record VoceRicerca(string Gruppo, string Etichetta, string Icona, Action Esegui, string Dettaglio = "", string Scorciatoia = "")
    {
        public bool HaDettaglio => Dettaglio.Length > 0;
        public bool HaScorciatoia => Dettaglio.Length == 0 && Scorciatoia.Length > 0;
    }

    /// <summary>
    /// La ricerca rapida della cornice (Ctrl+K o la barra "Cerca" in alto, §6.1-septuagies-quater di PROJECT_MEMORY.md):
    /// si scrive un treno, un ticket, una loco o il nome di un'azione e si apre con Invio. Le voci le fornisce
    /// <see cref="MainWindow"/> a ogni apertura, così gli interventi sono sempre quelli del momento.
    /// </summary>
    public sealed class RicercaRapida : ViewModelBase
    {
        /// <summary>Oltre questo numero di risultati l'elenco si ferma: serve a scegliere, non a sfogliare.</summary>
        internal const int MassimoRisultati = 30;

        private readonly Func<IEnumerable<VoceRicerca>> _sorgente;
        private List<VoceRicerca> _tutte = [];
        private IReadOnlyList<VoceRicerca> _risultati = [];

        public RicercaRapida(Func<IEnumerable<VoceRicerca>> sorgente)
        {
            _sorgente = sorgente;
            Vista = CreaVista(_risultati);
        }

        private bool _aperta;
        public bool Aperta
        {
            get => _aperta;
            private set => SetProperty(ref _aperta, value);
        }

        private string _testo = string.Empty;
        public string Testo
        {
            get => _testo;
            set
            {
                if (SetProperty(ref _testo, value ?? string.Empty)) Aggiorna();
            }
        }

        /// <summary>I risultati, raggruppati per <see cref="VoceRicerca.Gruppo"/> nell'ordine in cui arrivano.</summary>
        public ICollectionView Vista { get; private set; }

        public IReadOnlyList<VoceRicerca> Risultati => _risultati;

        private int _indice = -1;
        /// <summary>La riga evidenziata, quella che Invio apre.</summary>
        public int Indice
        {
            get => _indice;
            set => SetProperty(ref _indice, value);
        }

        public bool NessunRisultato => _risultati.Count == 0;

        public string TestoNessunRisultato => $"Nessun risultato per «{Testo.Trim()}».";

        public void Apri()
        {
            _tutte = _sorgente().ToList();
            _testo = string.Empty;
            OnPropertyChanged(nameof(Testo));
            Aggiorna();
            Aperta = true;
        }

        public void Chiudi() => Aperta = false;

        /// <summary>Frecce su e giù: la riga evidenziata scorre, e dall'ultima si torna alla prima.</summary>
        public void Sposta(int passo)
        {
            if (_risultati.Count == 0) return;
            int n = _risultati.Count;
            Indice = ((Indice < 0 ? 0 : Indice) + passo % n + n) % n;
        }

        /// <summary>Invio: chiude la ricerca e poi esegue la riga evidenziata.</summary>
        public void EseguiSelezionata()
        {
            if (Indice >= 0 && Indice < _risultati.Count) Esegui(_risultati[Indice]);
        }

        public void Esegui(VoceRicerca voce)
        {
            Chiudi();
            voce.Esegui();
        }

        private void Aggiorna()
        {
            _risultati = Filtra(_tutte, Testo);
            Vista = CreaVista(_risultati);
            OnPropertyChanged(nameof(Vista));
            OnPropertyChanged(nameof(Risultati));
            OnPropertyChanged(nameof(NessunRisultato));
            OnPropertyChanged(nameof(TestoNessunRisultato));
            Indice = _risultati.Count > 0 ? 0 : -1;
        }

        private static ICollectionView CreaVista(IReadOnlyList<VoceRicerca> risultati)
        {
            var vista = new ListCollectionView(risultati.ToList());
            vista.GroupDescriptions.Add(new PropertyGroupDescription(nameof(VoceRicerca.Gruppo)));
            return vista;
        }

        /// <summary>
        /// Le voci in cui compaiono tutte le parole scritte (in qualunque ordine, maiuscole e minuscole indifferenti) fra
        /// etichetta, dettaglio e gruppo; l'ordine resta quello di partenza, quindi i gruppi restano contigui e la riga
        /// evidenziata con le frecce è quella che si vede. Testo vuoto: tutte, fino al massimo.
        /// </summary>
        internal static IReadOnlyList<VoceRicerca> Filtra(IEnumerable<VoceRicerca> voci, string? testo, int massimo = MassimoRisultati)
        {
            string[] parole = (testo ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            return voci
                .Where(v => parole.All(p => $"{v.Etichetta} {v.Dettaglio} {v.Gruppo}".Contains(p, StringComparison.OrdinalIgnoreCase)))
                .Take(massimo)
                .ToList();
        }
    }
}
