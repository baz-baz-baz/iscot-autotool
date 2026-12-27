using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Windows.Input;
using Microsoft.Data.Sqlite;
using PersonalAutomationTool.Shell.Infrastruttura;
using PersonalAutomationTool.Sites.ImcFiorenza.Strumenti;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Pagine
{
    /// <summary>
    /// Gli strumenti usati in un intervento: un clic su uno dell'elenco lo aggiunge, un altro lo toglie; l'ordine è quello con cui finiscono nel
    /// foglio di lavoro. La taratura si guarda nel giorno dell'intervento, non in quello in cui si compila: chi era già scaduto non si propone. Dal thread UI.
    /// </summary>
    public sealed class SceltaStrumentiViewModel : ViewModelBase
    {
        private readonly Func<IReadOnlyList<Strumento>> _leggi;
        private readonly Action<string, Exception?> _anomalia;
        private IReadOnlyList<Strumento> _tutti = [];
        private DateOnly _giorno = DateOnly.FromDateTime(DateTime.Now);

        /// <summary>Qualche strumento che ci sarebbe stato manca perché scaduto: se non ne resta nessuno, la pagina dice il motivo.</summary>
        private bool _scadutiNascosti;

        internal SceltaStrumentiViewModel(Func<IReadOnlyList<Strumento>> leggi, Action<string, Exception?> anomalia)
        {
            (_leggi, _anomalia) = (leggi, anomalia);
            AggiungiCommand = new RelayCommand(e => Cambia(() => Scelti.Add((StrumentoInElenco)e!)), e => e is StrumentoInElenco);
            TogliCommand = new RelayCommand(e => Cambia(() => Scelti.Remove((StrumentoInElenco)e!)), e => e is StrumentoInElenco);
            SuCommand = new RelayCommand(e => Sposta((StrumentoInElenco)e!, -1), e => e is StrumentoInElenco s && Scelti.IndexOf(s) > 0);
            UltimiCommand = new RelayCommand(_ => Cambia(() => { foreach (var s in Ultimi) Scelti.Add(new StrumentoInElenco(s, _giorno, intervento: true)); }), _ => HaUltimi);
            GiuCommand = new RelayCommand(e => Sposta((StrumentoInElenco)e!, 1), e => e is StrumentoInElenco s && Scelti.IndexOf(s) is >= 0 and var i && i < Scelti.Count - 1);
            Rileggi();
        }

        public ICommand AggiungiCommand { get; }
        public ICommand TogliCommand { get; }
        public ICommand SuCommand { get; }
        public ICommand GiuCommand { get; }

        /// <summary>Aggiunge in un colpo gli strumenti dell'ultimo lavoro dello stesso genere.</summary>
        public ICommand UltimiCommand { get; }

        /// <summary>Gli strumenti che si possono ancora aggiungere, filtrati dalla ricerca. Quelli scaduti non ci sono.</summary>
        public ObservableCollection<StrumentoInElenco> Disponibili { get; } = [];

        /// <summary>Quelli usati, nell'ordine in cui finiscono nei documenti.</summary>
        public ObservableCollection<StrumentoInElenco> Scelti { get; } = [];

        /// <summary>Gli stessi di <see cref="Scelti"/>, com'erano quando sono stati scelti.</summary>
        internal IReadOnlyList<Strumento> Usati => [.. Scelti.Select(s => s.Strumento)];

        /// <summary>Il giorno in cui si guarda la taratura.</summary>
        internal DateOnly Giorno => _giorno;

        /// <summary>Chi usa il programma ha aggiunto, tolto o spostato uno strumento.</summary>
        internal event Action? Cambiata;

        private string _ricerca = string.Empty;
        public string Ricerca { get => _ricerca; set { if (SetProperty(ref _ricerca, value ?? string.Empty)) Filtra(); } }

        /// <summary>Nel database c'è almeno uno strumento.</summary>
        public bool HaStrumenti => _tutti.Count > 0;
        public bool HaScelti => Scelti.Count > 0;
        public bool NessunoDisponibile => Disponibili.Count == 0;
        public string TestoNessuno => !HaStrumenti ? "Nel database non c'è ancora nessuno strumento: si aggiungono in Sviluppo › Strumentazioni."
            : _scadutiNascosti ? $"{(Ricerca.Trim().Length > 0 ? "Quelli che corrispondono alla ricerca" : "Gli altri")} avevano la taratura già scaduta il giorno dell'intervento."
            : Ricerca.Trim().Length > 0 ? "Nessun altro strumento corrisponde alla ricerca." : "Li hai già aggiunti tutti.";

        /// <summary>Che cosa non va nelle tarature degli strumenti scelti; vuoto se sono tutte in regola.</summary>
        public string Avviso => string.Join("\n", Scelti.Where(s => s.Stato != StatoTaratura.Valida).Select(s => $"{s.Nome} {s.Seriale}: {char.ToLowerInvariant(s.DescrizioneStato[0])}{s.DescrizioneStato[1..]}."));
        public bool HaAvviso => Avviso.Length > 0;

        /// <summary>Almeno uno strumento scelto aveva la taratura già scaduta il giorno dell'intervento.</summary>
        public bool HaScaduti => Scelti.Any(s => s.Stato == StatoTaratura.Scaduta);

        private IReadOnlyList<string> _chiaviUltimi = [];

        /// <summary>Gli strumenti dell'ultimo lavoro dello stesso genere, con la scadenza di adesso; chi non è più nel database, o è scaduto, non c'è.</summary>
        private IReadOnlyList<Strumento> Ultimi => [.. _chiaviUltimi.Select(c => _tutti.FirstOrDefault(s => s.Chiave == c && !Scaduto(s))).OfType<Strumento>()];
        public bool HaUltimi => Scelti.Count == 0 && Ultimi.Count > 0;
        public string TestoUltimi => $"Come l'ultima volta: {string.Join(" + ", Ultimi.Select(s => s.Seriale))}";

        /// <summary>Gli strumenti da proporre con un clic finché non se ne sceglie nessuno.</summary>
        internal void Proponi(IReadOnlyList<Strumento> ultimi)
        {
            _chiaviUltimi = [.. ultimi.Select(s => s.Chiave)];
            OnPropertyChanged(nameof(HaUltimi));
            OnPropertyChanged(nameof(TestoUltimi));
        }

        /// <summary>Mostra gli strumenti già scelti per un intervento di <paramref name="giorno"/>.</summary>
        internal void Mostra(IReadOnlyList<Strumento> scelti, DateOnly giorno)
        {
            _giorno = giorno;
            Scelti.Clear();
            foreach (var s in scelti) Scelti.Add(new StrumentoInElenco(s, giorno, intervento: true));
            Ricerca = string.Empty;
            Aggiorna();
        }

        /// <summary>L'elenco degli strumenti è cambiato. Quelli già scelti restano com'erano: sono ciò che si è usato davvero.</summary>
        internal void Rileggi()
        {
            try
            {
                _tutti = _leggi();
            }
            catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException)
            {
                _anomalia("Strumenti usati: elenco non letto", ex);
            }
            Aggiorna();
        }

        private void Sposta(StrumentoInElenco strumento, int passo) => Cambia(() =>
        {
            int da = Scelti.IndexOf(strumento);
            Scelti.Move(da, da + passo);
        });

        private void Cambia(Action azione)
        {
            azione();
            Aggiorna();
            Cambiata?.Invoke();
        }

        private void Aggiorna()
        {
            Filtra();
            OnPropertyChanged(nameof(HaStrumenti));
            OnPropertyChanged(nameof(HaScelti));
            OnPropertyChanged(nameof(Avviso));
            OnPropertyChanged(nameof(HaAvviso));
            OnPropertyChanged(nameof(HaScaduti));
            OnPropertyChanged(nameof(HaUltimi));
            OnPropertyChanged(nameof(TestoUltimi));
            CommandManager.InvalidateRequerySuggested();
        }

        private bool Scaduto(Strumento strumento) => strumento.Stato(_giorno) == StatoTaratura.Scaduta;

        private void Filtra()
        {
            var scelti = Scelti.Select(s => s.Strumento.Chiave).ToHashSet(StringComparer.Ordinal);
            var trovati = _tutti.Where(s => !scelti.Contains(s.Chiave)).Select(s => new StrumentoInElenco(s, _giorno, intervento: true)).Where(s => s.Corrisponde(Ricerca)).ToList();
            _scadutiNascosti = trovati.RemoveAll(s => Scaduto(s.Strumento)) > 0;
            Disponibili.Clear();
            foreach (var s in trovati) Disponibili.Add(s);
            OnPropertyChanged(nameof(NessunoDisponibile));
            OnPropertyChanged(nameof(TestoNessuno));
        }
    }
}
