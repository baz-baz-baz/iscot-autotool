using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using Microsoft.Data.Sqlite;
using PersonalAutomationTool.Shell.Infrastruttura;
using PersonalAutomationTool.Sites.ImcFiorenza.Condivisi;
using PersonalAutomationTool.Sites.ImcFiorenza.Strumenti;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Pagine
{
    /// <summary>Uno strumento in un elenco, con la sua taratura detta a parole e a colori.</summary>
    /// <param name="giorno">Quello in cui si guarda la taratura.</param>
    /// <param name="intervento">Vero se è il giorno di un intervento, che di solito non è oggi.</param>
    public sealed class StrumentoInElenco(Strumento strumento, DateOnly giorno, bool intervento = false)
    {
        public Strumento Strumento { get; } = strumento;
        public string Nome => Strumento.Nome;
        public string Seriale => Strumento.Seriale;
        public string Scadenza => Strumento.TestoScadenza.Length == 0 ? "—" : Strumento.TestoScadenza;
        public string Note => Strumento.Note;
        public bool HaNote => Note.Length > 0;
        public StatoTaratura Stato { get; } = strumento.Stato(giorno);
        public string DescrizioneStato { get; } = intervento ? Strumento.DescriviPerIntervento(strumento.Scadenza, giorno) : Strumento.Descrivi(strumento.Scadenza, giorno);

        /// <summary>Ciò che si è scritto nella ricerca compare nel nome o nel numero di serie, comunque sia scritto.</summary>
        public bool Corrisponde(string ricerca)
        {
            string chiave = Strumento.ChiaveDi(ricerca);
            return ricerca.Trim().Length == 0 || Nome.Contains(ricerca.Trim(), StringComparison.CurrentCultureIgnoreCase) ||
                   (chiave.Length > 0 && (Strumento.Chiave.Contains(chiave, StringComparison.Ordinal) || Strumento.ChiaveDi(Nome).Contains(chiave, StringComparison.Ordinal)));
        }
    }

    /// <summary>Uno strumento trovato nei Report, prima di registrarlo.</summary>
    public sealed class StrumentoTrovato
    {
        internal StrumentoTrovato(StrumentoConsolidato trovato, Strumento? presente, DateOnly giorno)
        {
            // Ciò che c'è già resta com'è scritto: dai Report arriva solo una scadenza più recente.
            Nuovo = presente is null;
            Cambia = Nuovo || (trovato.Strumento.Scadenza is { } nuova && (presente!.Scadenza is not { } attuale || nuova > attuale));
            DaSalvare = presente is null ? trovato.Strumento : presente with { Scadenza = Cambia ? trovato.Strumento.Scadenza : presente.Scadenza };
            Elemento = new StrumentoInElenco(DaSalvare, giorno);
            Esito = Nuovo ? "Nuovo" : Cambia ? $"Scadenza aggiornata, era {(presente!.TestoScadenza.Length == 0 ? "vuota" : presente.TestoScadenza)}" : "C'è già";
            Dettaglio = string.Join(" · ", trovato.Anomalie.Prepend(trovato.Citazioni.Count == 1 ? "1 documento" : $"{trovato.Citazioni.Count} documenti"));
            HaAnomalie = trovato.Anomalie.Count > 0;
        }

        internal Strumento DaSalvare { get; }
        public StrumentoInElenco Elemento { get; }
        public bool Nuovo { get; }
        public bool Cambia { get; }
        public string Esito { get; }
        public string Dettaglio { get; }
        public bool HaAnomalie { get; }

        /// <summary>Da registrare: chi importa può togliere la spunta.</summary>
        public bool Scelto { get; set; } = true;
    }

    /// <summary>Le finestre di Windows che la scheda apre; i test ne danno di finte.</summary>
    internal sealed record DialoghiStrumenti(Func<string, string?> DoveEsportare, Func<string?> ScegliCartella, Func<string, bool> Conferma)
    {
        public static DialoghiStrumenti DiWindows() => new(
            nome =>
            {
                var dialogo = new Microsoft.Win32.SaveFileDialog { Title = "Esporta gli strumenti per SharePoint", FileName = nome, DefaultExt = ".db", Filter = "Database (*.db)|*.db", OverwritePrompt = true };
                return Apri(dialogo) ? dialogo.FileName : null;
            },
            () =>
            {
                var dialogo = new Microsoft.Win32.OpenFolderDialog { Title = "La cartella con i Report in PDF" };
                return Apri(dialogo) ? dialogo.FolderName : null;
            },
            domanda => MessageBox.Show(domanda, "Strumentazioni", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes);

        private static bool Apri(Microsoft.Win32.CommonDialog dialogo) =>
            (Application.Current?.MainWindow is { } finestra ? dialogo.ShowDialog(finestra) : dialogo.ShowDialog()) == true;
    }

    /// <summary>
    /// Sviluppo › Strumentazioni di IMC Fiorenza: gli strumenti di misura con la scadenza della taratura. Si cercano, si aggiungono, si correggono e si
    /// tolgono; ogni modifica è controllata e salvata subito nel database del cantiere. «Cerca nei Report» li ricava dai PDF già firmati e mostra ciò che
    /// non torna prima di registrarli. Il programma non scrive mai su SharePoint: «Esporta» prepara il file da metterci. Dal thread UI.
    /// </summary>
    public sealed class StrumentazioniViewModel : ViewModelBase
    {
        private readonly ArchivioStrumenti _archivio;
        private readonly EventBus _bus;
        private readonly Action<string, Exception?> _anomalia;
        private readonly DialoghiStrumenti _dialoghi;
        private readonly Func<DateOnly> _oggi;
        private readonly CancellationTokenSource _arresto = new();
        private IReadOnlyList<StrumentoInElenco> _tutti = [];

        internal StrumentazioniViewModel(ArchivioStrumenti archivio, StatoDatiCondivisi condivisi, EventBus bus, Action<string, Exception?> anomalia, DialoghiStrumenti dialoghi, Func<DateOnly>? oggi = null)
        {
            (_archivio, Condivisi, _bus, _anomalia, _dialoghi) = (archivio, condivisi, bus, anomalia, dialoghi);
            _oggi = oggi ?? (() => DateOnly.FromDateTime(DateTime.Now));
            NuovoCommand = new RelayCommand(_ => Apri(new Strumento(0, string.Empty, string.Empty, null, string.Empty)), _ => !InCorso);
            ModificaCommand = new RelayCommand(e => Apri(((StrumentoInElenco)e!).Strumento), e => e is StrumentoInElenco && !InCorso);
            EliminaCommand = new RelayCommand(e => Elimina(((StrumentoInElenco)e!).Strumento), e => e is StrumentoInElenco && !InCorso);
            SalvaCommand = new RelayCommand(_ => Salva(), _ => InModifica && !InCorso);
            AnnullaCommand = new RelayCommand(_ => Chiudi());
            EsportaCommand = new RelayCommand(_ => Esporta(), _ => _tutti.Count > 0 && !InCorso);
            CercaNeiReportCommand = new RelayCommand(_ => _ = CercaNeiReportAsync(), _ => !InCorso);
            RegistraCommand = new RelayCommand(_ => Registra(), _ => Trovati.Any(t => t.Cambia) && !InCorso);
            LasciaCommand = new RelayCommand(_ => Trovati = []);
            Rileggi();
        }

        /// <summary>Da dove vengono i dati, «Ricarica da SharePoint» e «Usa la versione di SharePoint».</summary>
        public StatoDatiCondivisi Condivisi { get; }

        public ICommand NuovoCommand { get; }
        public ICommand ModificaCommand { get; }
        public ICommand EliminaCommand { get; }
        public ICommand SalvaCommand { get; }
        public ICommand AnnullaCommand { get; }
        public ICommand EsportaCommand { get; }
        public ICommand CercaNeiReportCommand { get; }
        public ICommand RegistraCommand { get; }
        public ICommand LasciaCommand { get; }

        // ------------------------------------------------------------------ elenco

        public ObservableCollection<StrumentoInElenco> Strumenti { get; } = [];

        private string _ricerca = string.Empty;
        public string Ricerca { get => _ricerca; set { if (SetProperty(ref _ricerca, value ?? string.Empty)) Filtra(); } }

        private string _riepilogo = string.Empty;
        /// <summary>«10 strumenti · 6 validi, 4 scaduti».</summary>
        public string Riepilogo { get => _riepilogo; private set => SetProperty(ref _riepilogo, value); }

        public bool Vuoto => Strumenti.Count == 0;
        public string TestoVuoto => _tutti.Count > 0
            ? "Nessuno strumento corrisponde alla ricerca."
            : $"Non c'è ancora nessuno strumento. Arrivano da «{CartellaCondivisa.NomeStrumenti}» nella cartella condivisa, oppure aggiungili qui.";

        /// <summary>Righe cambiate, qui o su SharePoint, o la scheda appena aperta: le scadenze si ricalcolano su oggi.</summary>
        internal void Rileggi()
        {
            try
            {
                var oggi = _oggi();
                _tutti = [.. _archivio.Leggi().Select(s => new StrumentoInElenco(s, oggi))];
            }
            catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException)
            {
                _anomalia("Strumentazioni: elenco non letto", ex);
                Di($"Elenco non letto: {ex.Message}", errore: true);
                return;
            }
            string[] stati =
            [
                .. new[] { (StatoTaratura.Valida, "in regola"), (StatoTaratura.InScadenza, "in scadenza"), (StatoTaratura.Scaduta, "con la taratura scaduta"), (StatoTaratura.SenzaScadenza, "senza scadenza") }
                    .Select(v => (Quanti: _tutti.Count(s => s.Stato == v.Item1), Testo: v.Item2)).Where(v => v.Quanti > 0).Select(v => $"{v.Quanti} {v.Testo}"),
            ];
            Riepilogo = _tutti.Count == 0 ? string.Empty : $"{(_tutti.Count == 1 ? "1 strumento" : $"{_tutti.Count} strumenti")}: {string.Join(", ", stati)}";
            Filtra();
        }

        private void Filtra()
        {
            Strumenti.Clear();
            foreach (var s in _tutti.Where(s => s.Corrisponde(Ricerca))) Strumenti.Add(s);
            OnPropertyChanged(nameof(Vuoto));
            OnPropertyChanged(nameof(TestoVuoto));
            CommandManager.InvalidateRequerySuggested();
        }

        // ------------------------------------------------------------------ aggiunta e modifica

        private Strumento? _inModifica;
        public bool InModifica => _inModifica is not null;
        public string TitoloModifica => _inModifica is { Id: 0 } ? "Nuovo strumento" : "Modifica strumento";

        private string _nome = string.Empty, _seriale = string.Empty, _scadenza = string.Empty, _note = string.Empty;
        public string Nome { get => _nome; set => SetProperty(ref _nome, value ?? string.Empty); }
        public string Seriale { get => _seriale; set => SetProperty(ref _seriale, value ?? string.Empty); }
        /// <summary>GG/MM/AAAA; vuota se non si conosce.</summary>
        public string Scadenza { get => _scadenza; set => SetProperty(ref _scadenza, value ?? string.Empty); }
        public string Note { get => _note; set => SetProperty(ref _note, value ?? string.Empty); }

        /// <summary>C'è uno strumento aperto con dati diversi da quelli salvati.</summary>
        internal bool Modificato => _inModifica is { } s && (Nome.Trim() != s.Nome || Seriale.Trim() != s.Seriale || Scadenza.Trim() != s.TestoScadenza || Note.Trim() != s.Note);

        private void Apri(Strumento strumento)
        {
            _inModifica = strumento;
            (Nome, Seriale, Scadenza, Note) = (strumento.Nome, strumento.Seriale, strumento.TestoScadenza, strumento.Note);
            Di(string.Empty, errore: false);
            Aggiorna();
        }

        private void Chiudi()
        {
            _inModifica = null;
            Aggiorna();
        }

        private void Aggiorna()
        {
            OnPropertyChanged(nameof(InModifica));
            OnPropertyChanged(nameof(TitoloModifica));
            CommandManager.InvalidateRequerySuggested();
        }

        private void Salva()
        {
            if (_inModifica is not { } s) return;
            var scadenza = Strumento.LeggiData(Scadenza);
            if (scadenza is null && Scadenza.Trim().Length > 0)
            {
                Di($"«{Scadenza.Trim()}» non è una data: scrivila come 08/04/2027.", errore: true);
                return;
            }
            var salvato = s;
            if (!Prova("Non salvato", () =>
                {
                    // Solo ciò che si è cambiato qui: il resto intanto può averlo aggiornato SharePoint.
                    var attuale = _archivio.Leggi().FirstOrDefault(a => a.Id == s.Id) ?? s;
                    salvato = _archivio.Salva(attuale with
                    {
                        Nome = Nome.Trim() == s.Nome ? attuale.Nome : Nome,
                        Seriale = Seriale.Trim() == s.Seriale ? attuale.Seriale : Seriale,
                        Scadenza = scadenza == s.Scadenza ? attuale.Scadenza : scadenza,
                        Note = Note.Trim() == s.Note ? attuale.Note : Note,
                    });
                })) return;
            Di(salvato.Scadenza is null ? "Salvato, ma senza scadenza: nei documenti la taratura resterà vuota." : "Salvato.", errore: salvato.Scadenza is null);
            Chiudi();
            Cambiati();
        }

        private void Elimina(Strumento s)
        {
            if (!_dialoghi.Conferma($"Togliere «{s.Nome}» ({s.Seriale}) dall'elenco di questo PC?\n\nI documenti già fatti non cambiano. Finché è nel file su SharePoint, gli altri PC continuano a vederlo.")) return;
            if (!Prova("Non eliminato", () => _archivio.Elimina(s.Id))) return;
            if (_inModifica?.Id == s.Id) Chiudi();
            Di($"«{s.Nome}» ({s.Seriale}) tolto.", errore: false);
            Cambiati();
        }

        private void Esporta()
        {
            if (_dialoghi.DoveEsportare(CartellaCondivisa.NomeStrumenti) is not { } file) return;
            if (Prova("Non esportato", () => _archivio.Esporta(file)))
                Di($"Esportato in {file}. Mettilo nella cartella condivisa con il nome «{CartellaCondivisa.NomeStrumenti}»: arriverà da solo a tutti.", errore: false);
        }

        private void Cambiati()
        {
            Rileggi();
            _bus.Pubblica(new DatiFiorenzaModificati(ArchivioStrumenti.Tabella, DaSharePoint: false));
        }

        // ------------------------------------------------------------------ dai Report

        private IReadOnlyList<StrumentoTrovato> _trovati = [];
        /// <summary>Gli strumenti trovati nei Report, da controllare prima di registrarli; vuoto se non si sta importando.</summary>
        public IReadOnlyList<StrumentoTrovato> Trovati
        {
            get => _trovati;
            private set { if (SetProperty(ref _trovati, value)) { OnPropertyChanged(nameof(HaTrovati)); CommandManager.InvalidateRequerySuggested(); } }
        }
        public bool HaTrovati => Trovati.Count > 0;

        internal async Task CercaNeiReportAsync()
        {
            if (_dialoghi.ScegliCartella() is not { } cartella) return;
            InCorso = true;
            Trovati = [];
            Di("Leggo i Report…", errore: false);
            try
            {
                var (letti, esito) = await Task.Run(() =>
                {
                    var letti = LettoreStrumenti.Leggi(cartella, _arresto.Token);
                    return (letti, ConsolidaStrumenti.Consolida(letti.Citazioni));
                }, _arresto.Token);
                var presenti = _archivio.Leggi().ToLookup(s => s.Chiave);
                var oggi = _oggi();
                Trovati = [.. esito.Strumenti.Select(s => new StrumentoTrovato(s, presenti[s.Strumento.Chiave].FirstOrDefault(), oggi))];
                foreach (string riga in esito.Strumenti.SelectMany(s => s.Anomalie.Select(a => $"{s.Strumento.Nome} {s.Strumento.Seriale}: {a}")).Concat(esito.Scartate).Concat(letti.Errori))
                    _anomalia($"Strumentazioni · dai Report · {riga}", null);

                string resto = letti.SenzaTesto.Count == 0 ? string.Empty : $" {letti.SenzaTesto.Count} sono scansioni o altri documenti, e non si leggono da sole.";
                Di(Trovati.Count == 0 ? $"Nessuno strumento nei {letti.Letti} fogli di lavoro letti.{resto}"
                    : $"Letti {letti.Letti} fogli di lavoro: controlla gli strumenti qui sotto e registrali.{resto}", errore: Trovati.Count == 0);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException)
            {
                _anomalia("Strumentazioni: Report non letti", ex);
                Di($"Report non letti: {ex.Message}", errore: true);
            }
            finally
            {
                InCorso = false;
            }
        }

        private void Registra()
        {
            var scelti = Trovati.Where(t => t is { Cambia: true, Scelto: true }).Select(t => t.DaSalvare).ToList();
            if (scelti.Count == 0)
            {
                Di("Non hai scelto nessuno strumento da registrare.", errore: true);
                return;
            }
            if (!Prova("Non registrati", () => _archivio.Salva(scelti))) return;
            Trovati = [];
            Di(scelti.Count == 1 ? "Registrato 1 strumento." : $"Registrati {scelti.Count} strumenti.", errore: false);
            Cambiati();
        }

        // ------------------------------------------------------------------ esito

        private bool _inCorso;
        public bool InCorso { get => _inCorso; private set { if (SetProperty(ref _inCorso, value)) CommandManager.InvalidateRequerySuggested(); } }

        private string _messaggio = string.Empty;
        public string Messaggio { get => _messaggio; private set { if (SetProperty(ref _messaggio, value)) OnPropertyChanged(nameof(HaMessaggio)); } }
        public bool HaMessaggio => Messaggio.Length > 0;

        private bool _errore;
        public bool Errore { get => _errore; private set => SetProperty(ref _errore, value); }

        private void Di(string messaggio, bool errore) => (Errore, Messaggio) = (errore, messaggio);

        private bool Prova(string seNonRiesce, Action azione)
        {
            try
            {
                azione();
                return true;
            }
            catch (InvalidDataException ex) // un dato da correggere, non un'anomalia
            {
                Di($"{ex.Message}.", errore: true);
            }
            catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException)
            {
                _anomalia($"Strumentazioni: {seNonRiesce}", ex);
                Di($"{seNonRiesce}: {ex.Message}", errore: true);
            }
            return false;
        }

        internal void Ferma()
        {
            _arresto.Cancel();
            _arresto.Dispose();
        }
    }
}
