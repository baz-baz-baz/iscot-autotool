using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using PersonalAutomationTool.Shell.Infrastruttura;
using PersonalAutomationTool.Sites.ImcFiorenza.Interventi;
using PersonalAutomationTool.Sites.ImcFiorenza.Lavoro;
using PersonalAutomationTool.Sites.ImcFiorenza.Rete;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Pagine
{
    /// <summary>Ciò che i comandi su LOG e DUMP chiedono a Windows. A parte, così i test provano tutto il giro senza finestre.</summary>
    /// <param name="ScegliCartella">Dal titolo e dalla cartella iniziale a quella scelta; null se l'utente annulla.</param>
    /// <param name="Conferma">Una domanda Sì/No; vero per Sì.</param>
    /// <param name="Configura">Apre la finestra della connessione e attende che si chiuda.</param>
    internal sealed record DialoghiLogDump(Func<string, string, string?> ScegliCartella, Func<string, bool> Conferma, Action Configura)
    {
        public static DialoghiLogDump DiWindows(Action configura) => new(
            ScegliCartella: (titolo, iniziale) =>
            {
                var dialogo = new Microsoft.Win32.OpenFolderDialog { Title = titolo, Multiselect = false, InitialDirectory = iniziale };
                bool? scelta = Application.Current?.MainWindow is { } finestra ? dialogo.ShowDialog(finestra) : dialogo.ShowDialog();
                return scelta == true ? dialogo.FolderName : null;
            },
            Conferma: domanda => MessageBox.Show(domanda, "LOG e DUMP in rete", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.Yes) == MessageBoxResult.Yes,
            Configura: configura);
    }

    /// <summary>
    /// «Comprimi LOG e DUMP» e «LOG e DUMP in rete» su una cartella a scelta, senza passare da un intervento. Comprimere tocca solo le cartelle
    /// SR… LOG e SR… DUMP; in rete vanno solo i <c>.zip</c> che stanno direttamente nella cartella scelta. Dal thread UI; disco e rete fuori.
    /// </summary>
    public sealed class LogDumpViewModel : ViewModelBase
    {
        private const int NomiElencati = 12;

        private readonly CartellaWork _work;
        private readonly LogDumpInRete _rete;
        private readonly Func<string, IDisposable> _iniziaOperazione;
        private readonly Action<string, Exception?> _anomalia;
        private readonly Action<string, IReadOnlyList<VoceEsito>> _finito;
        private readonly DialoghiLogDump _dialoghi;
        private CancellationTokenSource? _annullamento;
        private Task _lavoro = Task.CompletedTask;

        /// <param name="iniziaOperazione">Segna un lavoro in corso: finché dura, il cantiere non si può lasciare.</param>
        /// <param name="finito">Riceve titolo e resoconto di un lavoro finito, per la notifica.</param>
        internal LogDumpViewModel(CartellaWork work, LogDumpInRete rete, Func<string, IDisposable> iniziaOperazione, Action<string, Exception?> anomalia,
                                  Action<string, IReadOnlyList<VoceEsito>> finito, DialoghiLogDump dialoghi)
        {
            (_work, _rete, _iniziaOperazione, _anomalia, _finito, _dialoghi) = (work, rete, iniziaOperazione, anomalia, finito, dialoghi);
            ComprimiCommand = new RelayCommand(_ => _ = ComprimiAsync(), _ => !InCorso);
            InviaCommand = new RelayCommand(_ => _ = InviaAsync(), _ => !InCorso);
            ConfiguraCommand = new RelayCommand(_ => _dialoghi.Configura(), _ => !InCorso);
            AnnullaCommand = new RelayCommand(_ => _annullamento?.Cancel(), _ => InCorso);
        }

        public ICommand ComprimiCommand { get; }
        public ICommand InviaCommand { get; }
        public ICommand ConfiguraCommand { get; }
        public ICommand AnnullaCommand { get; }

        private bool _inCorso;
        public bool InCorso { get => _inCorso; private set { if (SetProperty(ref _inCorso, value)) CommandManager.InvalidateRequerySuggested(); } }

        private string _avanzamento = string.Empty;
        public string Avanzamento { get => _avanzamento; private set => SetProperty(ref _avanzamento, value); }

        private IReadOnlyList<VoceEsito> _esiti = [];
        /// <summary>Com'è andato l'ultimo lavoro.</summary>
        public IReadOnlyList<VoceEsito> Esiti { get => _esiti; private set => SetProperty(ref _esiti, value); }

        internal Task ComprimiAsync()
        {
            if (InCorso || _dialoghi.ScegliCartella("Scegli una cartella LOG o DUMP, un treno o tutta work", _work.Percorso) is not { } cartella) return Task.CompletedTask;
            return _lavoro = EseguiAsync("ZIP dei LOG e DUMP", "compressione di LOG e DUMP", async (avanzamento, annullamento) =>
            {
                var esito = await Task.Run(() =>
                {
                    var trovate = ArchiviatoreLogDump.Trova(cartella);
                    return trovate.Count == 0 ? null : ArchiviatoreLogDump.Comprimi(trovate, n => avanzamento($"Comprimo {n}…"), annullamento);
                }, annullamento);
                return esito is null ? [new(TonoEsito.Avviso, $"In «{Nome(cartella)}» non c'è nessuna cartella LOG o DUMP di IMC Fiorenza (SR… LOG … oppure SR… DUMP …).")] : CatenaIntervento.Descrivi(esito);
            });
        }

        /// <summary>Senza connessione la chiede prima; senza archivi si ferma prima di collegarsi.</summary>
        internal async Task InviaAsync()
        {
            if (InCorso) return;
            if (_rete.Connessione(out _) is null)
            {
                _dialoghi.Configura();
                if (_rete.Connessione(out string problema) is null)
                {
                    Esiti = [new(TonoEsito.Avviso, problema.Length == 0 ? "Per inviare LOG e DUMP serve la connessione al server: si scrive una volta sola." : problema)];
                    return;
                }
            }
            if (_dialoghi.ScegliCartella("Scegli la cartella che contiene i file .zip da inviare", _work.Percorso) is not { } cartella) return;

            IReadOnlyList<string> archivi;
            try { archivi = await Task.Run(() => InvioInRete.Archivi(cartella)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Esiti = [new(TonoEsito.Errore, $"La cartella non si legge: {ErroreDiFile.Spiega(ex)}.")];
                return;
            }
            if (archivi.Count == 0)
            {
                Esiti = [new(TonoEsito.Avviso, $"In «{Nome(cartella)}» non c'è nessun file .zip: non è stato inviato nulla.")];
                return;
            }
            string elenco = string.Join("\n", archivi.Take(NomiElencati).Select(a => "• " + Path.GetFileName(a))) + (archivi.Count > NomiElencati ? $"\n… e altri {archivi.Count - NomiElencati}" : string.Empty);
            if (InCorso || !_dialoghi.Conferma($"Inviare al server {(archivi.Count == 1 ? "questo archivio" : $"questi {archivi.Count} archivi")}?\n\n{elenco}\n\nQuelli che ci sono già non vengono toccati.")) return;
            if (_rete.Connessione(out _) is not { } connessione) return;

            await (_lavoro = EseguiAsync("LOG e DUMP in rete", "invio di LOG e DUMP in rete", async (avanzamento, annullamento) =>
            {
                avanzamento("Mi collego al server…");
                return CatenaIntervento.Descrivi(await _rete.InviaAsync(connessione, archivi, new CatenaIntervento.Avanzamento(avanzamento), annullamento));
            }));
        }

        private static string Nome(string cartella) => Path.GetFileName(Path.TrimEndingDirectorySeparator(cartella)) is { Length: > 0 } nome ? nome : cartella;

        private async Task EseguiAsync(string titolo, string operazione, Func<Action<string>, CancellationToken, Task<IReadOnlyList<VoceEsito>>> lavoro)
        {
            using var annullamento = _annullamento = new CancellationTokenSource();
            using var segnata = _iniziaOperazione(operazione);
            IProgress<string> avanzamento = new Progress<string>(testo => { if (InCorso) Avanzamento = testo; });
            Esiti = [];
            Avanzamento = "Un momento…";
            InCorso = true;
            try
            {
                Esiti = await lavoro(avanzamento.Report, annullamento.Token);
                _finito(titolo, Esiti);
            }
            catch (OperationCanceledException)
            {
                Esiti = [new(TonoEsito.Avviso, "Interrotto: ciò che era già fatto resta.")];
            }
            catch (Exception ex)
            {
                _anomalia($"IMC Fiorenza: {operazione}", ex);
                Esiti = [new(TonoEsito.Errore, ex is IOException or UnauthorizedAccessException ? $"Non riuscito: {ErroreDiFile.Spiega(ex)}." : ex.Message)];
            }
            finally
            {
                _annullamento = null;
                InCorso = false;
            }
        }

        /// <summary>Lasciando il sito: ciò che è in corso si interrompe e si attende.</summary>
        public Task FermaAsync()
        {
            _annullamento?.Cancel();
            return _lavoro;
        }
    }
}
