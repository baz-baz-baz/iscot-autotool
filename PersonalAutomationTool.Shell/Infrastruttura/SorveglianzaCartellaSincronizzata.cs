using System;
using System.Collections.Generic;
using System.IO;

namespace PersonalAutomationTool.Shell.Infrastruttura
{
    /// <summary>
    /// Sorveglia alcuni file di una cartella che <b>può non esserci ancora</b>, o sparire e tornare: una cartella sincronizzata da
    /// OneDrive. Se c'è, la sorveglia; in ogni caso sorveglia il primo livello esistente sopra di lei, e si accorge quando il
    /// pezzo mancante compare o scompare. Solo eventi del sistema operativo, accorpati da un <see cref="Debouncer"/>: nessun
    /// controllo periodico, a riposo non costa nulla.
    ///
    /// <para>
    /// Segnala soltanto che conviene rileggere: che cosa sia cambiato davvero lo decide chi legge, dall'impronta del contenuto.
    /// Dopo ogni segnale va richiamato <see cref="Sorveglia"/>, che si sposta sul livello giusto. Thread-safe.
    /// </para>
    /// </summary>
    public sealed class SorveglianzaCartellaSincronizzata : IDisposable
    {
        private readonly Func<string, bool> _interessa;
        private readonly Action<string, Exception?> _anomalia;
        private readonly NotifyFilters _eventi;
        private readonly Debouncer _segnale;
        private readonly object _lock = new();
        private readonly List<FileSystemWatcher> _watcher = [];
        private string? _armataSu;
        private bool _smaltita;

        /// <param name="interessa">Nome di un elemento della cartella → vero se è uno di quelli da seguire.</param>
        /// <param name="alCambiamento">Dopo <paramref name="ritardo"/> di silenzio dall'ultimo evento, su un thread del pool.</param>
        /// <param name="anomalia">Un watcher che non parte o che si è interrotto, per il log di chi sorveglia.</param>
        /// <param name="eventi">Che cosa seguire dentro la cartella: per difetto i file, il loro nome e il contenuto.</param>
        public SorveglianzaCartellaSincronizzata(Func<string, bool> interessa, Action alCambiamento, TimeSpan ritardo,
                                                 Action<string, Exception?> anomalia,
                                                 NotifyFilters eventi = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size)
        {
            _eventi = eventi;
            _interessa = interessa ?? throw new ArgumentNullException(nameof(interessa));
            _anomalia = anomalia ?? throw new ArgumentNullException(nameof(anomalia));
            _segnale = new Debouncer(ritardo, alCambiamento, ex => anomalia("Rilettura dopo un cambiamento non riuscita", ex));
        }

        /// <summary>Quanti watcher sono aperti: zero prima di <see cref="Sorveglia"/> e dopo <see cref="Dispose"/>.</summary>
        internal int WatcherAperti
        {
            get { lock (_lock) return _watcher.Count; }
        }

        /// <summary>
        /// Sorveglia <paramref name="cartella"/>, o il livello più vicino che esiste. Non fa nulla se è già sul posto giusto.
        /// Tocca il disco: fuori dal thread UI.
        /// </summary>
        public void Sorveglia(string cartella)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(cartella);
            cartella = Path.TrimEndingDirectorySeparator(Path.GetFullPath(cartella));

            bool presente = Directory.Exists(cartella);
            string segmento = cartella;
            string? sopra = Path.GetDirectoryName(cartella);
            while (sopra is not null && !Directory.Exists(sopra))
            {
                segmento = sopra;
                sopra = Path.GetDirectoryName(sopra);
            }

            string posizione = $"{cartella}|{(presente ? "presente" : segmento)}";
            lock (_lock)
            {
                if (_smaltita || posizione.Equals(_armataSu, StringComparison.OrdinalIgnoreCase)) return;
                Rilascia();

                try
                {
                    if (sopra is not null)
                    {
                        string nome = Path.GetFileName(segmento);
                        Arma(sopra, NotifyFilters.DirectoryName, n => n.Equals(nome, StringComparison.OrdinalIgnoreCase), sopra: true);
                    }
                    if (presente) Arma(cartella, _eventi, _interessa, sopra: false);
                    _armataSu = posizione;
                }
                catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException)
                {
                    // Sparita fra il controllo e l'avvio: la prossima chiamata ricomincia da capo.
                    Rilascia();
                    _anomalia($"Sorveglianza di '{cartella}' non avviata", ex);
                }
            }
        }

        /// <param name="sopra">
        /// Il livello sopra la cartella: un suo evento dice che la cartella è un'altra, anche se il nome è lo stesso. Rinominata e
        /// ricreata, il watcher di prima seguirebbe quella rinominata: alla prossima <see cref="Sorveglia"/> ci si riarma.
        /// </param>
        private void Arma(string cartella, NotifyFilters filtro, Func<string, bool> interessa, bool sopra)
        {
            var watcher = new FileSystemWatcher(cartella) { IncludeSubdirectories = false, NotifyFilter = filtro };
            _watcher.Add(watcher);

            void Segnala()
            {
                if (sopra)
                {
                    lock (_lock)
                    {
                        if (_watcher.Contains(watcher)) _armataSu = null;
                    }
                }
                _segnale.Segnala();
            }

            void Evento(object mittente, FileSystemEventArgs e)
            {
                if (e.Name is { } nome && interessa(nome)) Segnala();
            }

            watcher.Created += Evento;
            watcher.Changed += Evento;
            watcher.Deleted += Evento;
            watcher.Renamed += (_, e) =>
            {
                if ((e.Name is { } nuovo && interessa(nuovo)) || (e.OldName is { } vecchio && interessa(vecchio))) Segnala();
            };
            watcher.Error += (mittente, e) =>
            {
                // Cartella eliminata sotto il watcher, o troppi eventi insieme: si rilegge, e Sorveglia si riarma.
                lock (_lock)
                {
                    if (_smaltita || mittente is not FileSystemWatcher suo || !_watcher.Contains(suo)) return;
                    _armataSu = null;
                }
                _anomalia($"Sorveglianza di '{cartella}' interrotta: si ricontrolla", e.GetException());
                _segnale.Segnala();
            };
            watcher.EnableRaisingEvents = true;
        }

        private void Rilascia()
        {
            _armataSu = null;
            foreach (var watcher in _watcher)
            {
                watcher.EnableRaisingEvents = false;
                watcher.Dispose();
            }
            _watcher.Clear();
        }

        public void Dispose()
        {
            lock (_lock)
            {
                if (_smaltita) return;
                _smaltita = true;
                Rilascia();
            }
            _segnale.Dispose();
        }
    }
}
