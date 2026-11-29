using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace PersonalAutomationTool.Core.Sorgenti
{
    /// <summary>
    /// Sorveglianza di un gruppo di file in una cartella, guidata solo da eventi del sistema operativo
    /// (§6.1-quinquagies di PROJECT_MEMORY.md): un <see cref="FileSystemWatcher"/> segnala che qualcosa è
    /// successo, un <see cref="Debouncer"/> per file accorpa la raffica, e solo allora si calcola una
    /// <b>firma</b> leggera del file. Il cambiamento viene notificato soltanto se la firma è diversa da
    /// quella nota: un file riscritto identico, toccato da un antivirus o dall'indicizzatore, non produce
    /// nulla.
    ///
    /// <para>
    /// <b>Zero polling.</b> Nessun timer periodico: a riposo il costo è un watcher in attesa nel kernel.
    /// La firma si calcola una volta all'avvio (stato di partenza) e poi solo dopo un evento.
    /// </para>
    ///
    /// <para>
    /// <b>Più file fisici, un file logico.</b> <paramref name="chiaveLogica"/> riconduce un nome di file
    /// alla risorsa che rappresenta (es. <c>train_software.db-wal</c> → <c>train_software.db</c>) o lo
    /// scarta (<see langword="null"/>), così il file di journal di SQLite o un file di lock non diventano
    /// "risorse" a sé.
    /// </para>
    /// </summary>
    internal sealed class SorveglianzaConFirma : IDisposable
    {
        private readonly string _cartella;
        private readonly Func<string, string?> _chiaveLogica;
        private readonly Func<string, string?> _calcolaFirma;
        private readonly Action<string> _alCambiamento;
        private readonly TimeSpan _ritardo;
        private readonly string _contesto;

        private readonly object _lock = new();
        private readonly Dictionary<string, string?> _firme = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Debouncer> _debouncer = new(StringComparer.OrdinalIgnoreCase);
        private FileSystemWatcher? _watcher;
        private bool _disposto;

        /// <param name="cartella">Cartella sorvegliata (non ricorsiva).</param>
        /// <param name="chiaveLogica">Nome di file → risorsa logica, o <see langword="null"/> per ignorarlo.</param>
        /// <param name="calcolaFirma">
        /// Risorsa logica → firma. <see langword="null"/> se non è stato possibile calcolarla (file agganciato
        /// oltre le riprove): in quel caso non si notifica nulla e si riprova al prossimo evento.
        /// </param>
        /// <param name="alCambiamento">Chiamata con la risorsa logica quando la firma cambia. Su un thread del pool.</param>
        internal SorveglianzaConFirma(
            string cartella,
            Func<string, string?> chiaveLogica,
            Func<string, string?> calcolaFirma,
            Action<string> alCambiamento,
            TimeSpan ritardo,
            string contesto)
        {
            _cartella = cartella;
            _chiaveLogica = chiaveLogica;
            _calcolaFirma = calcolaFirma;
            _alCambiamento = alCambiamento;
            _ritardo = ritardo;
            _contesto = contesto;
        }

        /// <summary>
        /// Registra lo stato di partenza di ogni risorsa presente e avvia il watcher. Tocca il disco: da
        /// chiamare fuori dal thread UI. Una cartella che non esiste non è un errore: non c'è nulla da sorvegliare.
        /// </summary>
        internal void Avvia()
        {
            if (!Directory.Exists(_cartella)) return;

            foreach (string chiave in ChiaviPresenti())
            {
                string? firma = _calcolaFirma(chiave);
                lock (_lock) _firme[chiave] = firma;
            }

            lock (_lock)
            {
                if (_disposto) return;

                var watcher = new FileSystemWatcher(_cartella)
                {
                    IncludeSubdirectories = false,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size,
                };
                watcher.Changed += OnEvento;
                watcher.Created += OnEvento;
                watcher.Deleted += OnEvento;
                watcher.Renamed += OnRinomina;
                watcher.Error += OnErrore;
                watcher.EnableRaisingEvents = true;
                _watcher = watcher;
            }
        }

        private IEnumerable<string> ChiaviPresenti()
        {
            try
            {
                return Directory.EnumerateFiles(_cartella)
                    .Select(f => _chiaveLogica(Path.GetFileName(f)))
                    .Where(k => k != null)
                    .Select(k => k!)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                CrashReporter.RegistraAnomalia($"{_contesto}: elenco dei file di '{_cartella}' non riuscito", ex);
                return [];
            }
        }

        private void OnEvento(object sender, FileSystemEventArgs e) => Segnala(e.Name);

        private void OnRinomina(object sender, RenamedEventArgs e)
        {
            Segnala(e.OldName);
            Segnala(e.Name);
        }

        private void OnErrore(object sender, ErrorEventArgs e)
        {
            // Buffer esaurito o cartella momentaneamente irraggiungibile: gli eventi persi non si
            // ricostruiscono, quindi si ricontrolla tutto ciò che si conosce e tutto ciò che c'è ora.
            CrashReporter.RegistraAnomalia($"{_contesto}: errore del watcher su '{_cartella}', ricontrollo completo", e.GetException());

            if (sender is FileSystemWatcher watcher)
            {
                try
                {
                    watcher.EnableRaisingEvents = false;
                    watcher.EnableRaisingEvents = !_disposto;
                }
                catch (Exception ex) when (ex is IOException or ArgumentException or ObjectDisposedException or UnauthorizedAccessException)
                {
                    CrashReporter.RegistraAnomalia($"{_contesto}: watcher su '{_cartella}' non riarmato", ex);
                }
            }

            List<string> chiavi;
            lock (_lock) chiavi = [.. _firme.Keys];
            foreach (string chiave in chiavi.Concat(ChiaviPresenti()).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                SegnalaChiave(chiave);
            }
        }

        private void Segnala(string? nomeFile)
        {
            if (string.IsNullOrEmpty(nomeFile)) return;

            string? chiave = _chiaveLogica(Path.GetFileName(nomeFile));
            if (chiave != null) SegnalaChiave(chiave);
        }

        private void SegnalaChiave(string chiave)
        {
            Debouncer debouncer;
            lock (_lock)
            {
                if (_disposto) return;
                if (!_debouncer.TryGetValue(chiave, out debouncer!))
                {
                    debouncer = new Debouncer(_ritardo, () => Verifica(chiave),
                        ex => CrashReporter.RegistraAnomalia($"{_contesto}: controllo di '{chiave}' non riuscito", ex));
                    _debouncer[chiave] = debouncer;
                }
            }

            debouncer.Segnala();
        }

        /// <summary>Calcola la firma attuale e notifica se è cambiata. Thread del pool.</summary>
        private void Verifica(string chiave)
        {
            string? firma = _calcolaFirma(chiave);
            if (firma == null) return; // non calcolabile ora: il prossimo evento riproverà

            lock (_lock)
            {
                if (_disposto) return;
                if (_firme.TryGetValue(chiave, out var precedente) && precedente == firma) return;
                _firme[chiave] = firma;
            }

            _alCambiamento(chiave);
        }

        public void Dispose()
        {
            FileSystemWatcher? watcher;
            List<Debouncer> debouncer;
            lock (_lock)
            {
                if (_disposto) return;
                _disposto = true;
                watcher = _watcher;
                _watcher = null;
                debouncer = [.. _debouncer.Values];
                _debouncer.Clear();
            }

            if (watcher != null)
            {
                watcher.EnableRaisingEvents = false;
                watcher.Dispose();
            }
            foreach (var d in debouncer) d.Dispose();
        }
    }
}
