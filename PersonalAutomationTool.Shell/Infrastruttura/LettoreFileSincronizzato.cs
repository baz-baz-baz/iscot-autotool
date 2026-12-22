using System;
using System.IO;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace PersonalAutomationTool.Shell.Infrastruttura
{
    /// <summary>Perché un file di una cartella sincronizzata nel cloud non si è potuto leggere.</summary>
    public enum MotivoNonLetto
    {
        /// <summary>La cartella non c'è: sincronizzazione mai attivata, scollegata o in un altro posto.</summary>
        PercorsoMancante,
        /// <summary>La cartella c'è, il file no.</summary>
        FileMancante,
        AccessoNegato,
        /// <summary>Un altro programma lo tiene aperto in esclusiva, o lo sta ancora scrivendo.</summary>
        FileBloccato,
        /// <summary>Il file è solo online e il client di sincronizzazione non lo ha scaricato.</summary>
        SoloCloud,
        TempoScaduto,
        PercorsoTroppoLungo,
        FileVuoto,
        ErroreDiLettura,
    }

    /// <summary>I byte di un file letto per intero, con la loro impronta SHA-256.</summary>
    public sealed record ContenutoLetto(byte[] Byte, string Impronta, DateTime ModificatoUtc)
    {
        public static string CalcolaImpronta(byte[] contenuto) => Convert.ToHexString(SHA256.HashData(contenuto));
    }

    /// <summary>O il contenuto, o il motivo per cui manca con il dettaglio tecnico per il log.</summary>
    public sealed record EsitoLettura(ContenutoLetto? Contenuto, MotivoNonLetto? Motivo = null, string? Dettaglio = null)
    {
        /// <summary>Il motivo in parole, es. <c>accesso negato</c>.</summary>
        public static string Descrivi(MotivoNonLetto motivo) => motivo switch
        {
            MotivoNonLetto.PercorsoMancante => "percorso mancante",
            MotivoNonLetto.FileMancante => "file mancante",
            MotivoNonLetto.AccessoNegato => "accesso negato",
            MotivoNonLetto.FileBloccato => "file bloccato",
            MotivoNonLetto.SoloCloud => "file solo nel cloud, non scaricato",
            MotivoNonLetto.TempoScaduto => "tempo di lettura scaduto",
            MotivoNonLetto.PercorsoTroppoLungo => "percorso troppo lungo",
            MotivoNonLetto.FileVuoto => "file vuoto",
            _ => "errore di lettura",
        };
    }

    /// <summary>
    /// Legge un file di una cartella sincronizzata (OneDrive/SharePoint) senza mai disturbare chi la usa: sola lettura con la
    /// condivisione più ampia, i byte copiati in memoria, il file chiuso prima che qualcuno li interpreti.
    ///
    /// <para>
    /// <b>Non lancia per un file che non si legge</b>: restituisce il motivo esatto. Riprova da solo ciò che passa in un secondo
    /// (file bloccato, cambiato durante la lettura) e si arrende dopo un tempo massimo: un file «solo online» senza rete può
    /// restare appeso per minuti. Una lettura rimasta appesa non se ne accumula una seconda: la richiesta dopo aspetta quella.
    /// </para>
    ///
    /// <para>Uno per file. Thread-safe.</para>
    /// </summary>
    public sealed class LettoreFileSincronizzato
    {
        /// <summary>Un file più grande non è uno di quelli per cui serve questa classe: non si carica in memoria.</summary>
        internal const long DimensioneMassima = 64L * 1024 * 1024;

        private const int AttributoSuRichiesta = 0x00400000; // FILE_ATTRIBUTE_RECALL_ON_DATA_ACCESS
        private const int AttributoSuApertura = 0x00040000;  // FILE_ATTRIBUTE_RECALL_ON_OPEN

        private static readonly int[] AtteseMs = [250, 500, 1000];

        private readonly TimeSpan _attesaMassima;
        private readonly Func<string, CancellationToken, Task<ContenutoLetto>> _leggi;
        private readonly object _lock = new();
        private Task<EsitoLettura>? _inCorso;
        private string? _percorsoInCorso;

        /// <param name="attesaMassima">Oltre questo tempo la lettura si considera non riuscita; 30 secondi se non indicato.</param>
        public LettoreFileSincronizzato(TimeSpan? attesaMassima = null) : this(attesaMassima, LeggiUnaVoltaAsync)
        {
        }

        internal LettoreFileSincronizzato(TimeSpan? attesaMassima, Func<string, CancellationToken, Task<ContenutoLetto>> leggi)
        {
            _attesaMassima = attesaMassima ?? TimeSpan.FromSeconds(30);
            _leggi = leggi;
        }

        /// <exception cref="OperationCanceledException"><paramref name="arresto"/> è stato annullato.</exception>
        public async Task<EsitoLettura> LeggiAsync(string percorso, CancellationToken arresto = default)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(percorso);
            arresto.ThrowIfCancellationRequested();

            Task<EsitoLettura> lettura;
            lock (_lock)
            {
                if (_inCorso is { IsCompleted: false } appesa && percorso.Equals(_percorsoInCorso, StringComparison.OrdinalIgnoreCase))
                {
                    lettura = appesa;
                }
                else
                {
                    lettura = _inCorso = Task.Run(() => LeggiConRiproveAsync(percorso, arresto), CancellationToken.None);
                    _percorsoInCorso = percorso;
                }
            }

            try
            {
                // Il margine: di norma è la lettura stessa ad arrendersi. Qui si copre l'apertura del file, che non si annulla.
                return await lettura.WaitAsync(_attesaMassima + TimeSpan.FromSeconds(1), arresto).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                return Scaduta(percorso);
            }
        }

        private async Task<EsitoLettura> LeggiConRiproveAsync(string percorso, CancellationToken arresto)
        {
            using var scadenza = CancellationTokenSource.CreateLinkedTokenSource(arresto);
            scadenza.CancelAfter(_attesaMassima);

            for (int tentativo = 0; ; tentativo++)
            {
                try
                {
                    var contenuto = await _leggi(percorso, scadenza.Token).ConfigureAwait(false);
                    return contenuto.Byte.Length == 0
                        ? new EsitoLettura(null, MotivoNonLetto.FileVuoto, $"'{percorso}' è di 0 byte")
                        : new EsitoLettura(contenuto);
                }
                catch (OperationCanceledException)
                {
                    return arresto.IsCancellationRequested
                        ? new EsitoLettura(null, MotivoNonLetto.ErroreDiLettura, "lettura annullata")
                        : Scaduta(percorso);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
                {
                    var motivo = Classifica(ex, SoloOnline(percorso));

                    // Bloccato: passa da solo. Mancante: un salvataggio lo toglie per un istante fra due rinomine, una riprova basta.
                    int riprove = motivo switch { MotivoNonLetto.FileBloccato => AtteseMs.Length, MotivoNonLetto.FileMancante => 1, _ => 0 };
                    if (tentativo >= riprove) return new EsitoLettura(null, motivo, $"'{percorso}': {ex.Message}");

                    try { await Task.Delay(AtteseMs[tentativo], scadenza.Token).ConfigureAwait(false); }
                    catch (OperationCanceledException) { return new EsitoLettura(null, motivo, $"'{percorso}': {ex.Message}"); }
                }
            }
        }

        private EsitoLettura Scaduta(string percorso) => new(null,
            SoloOnline(percorso) ? MotivoNonLetto.SoloCloud : MotivoNonLetto.TempoScaduto,
            $"'{percorso}': nessuna risposta entro {_attesaMassima.TotalSeconds:0.#} s");

        private static async Task<ContenutoLetto> LeggiUnaVoltaAsync(string percorso, CancellationToken scadenza)
        {
            var prima = new FileInfo(percorso);
            DateTime modificato;
            byte[] contenuto;
            await using (var file = new FileStream(percorso, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete,
                             bufferSize: 64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                if (file.Length > DimensioneMassima)
                    throw new NotSupportedException($"il file è di {file.Length / (1024 * 1024)} MB, troppi per un file di dati condivisi");

                modificato = prima.LastWriteTimeUtc;
                using var memoria = new MemoryStream((int)file.Length);
                await file.CopyToAsync(memoria, scadenza).ConfigureAwait(false);
                contenuto = memoria.ToArray();
            }

            // Cambiato mentre lo si leggeva: metà di una versione e metà dell'altra. Come un file bloccato, si riprova.
            var dopo = new FileInfo(percorso);
            if (dopo.Exists && (dopo.Length != contenuto.Length || dopo.LastWriteTimeUtc != modificato))
                throw new IOException("il file è cambiato durante la lettura", ErroreCondivisione);

            return new ContenutoLetto(contenuto, ContenutoLetto.CalcolaImpronta(contenuto), modificato);
        }

        private const int ErroreCondivisione = unchecked((int)0x80070020); // ERROR_SHARING_VIOLATION

        internal static MotivoNonLetto Classifica(Exception eccezione, bool soloOnline)
        {
            int codice = eccezione.HResult & 0xFFFF;
            return eccezione switch
            {
                PathTooLongException => MotivoNonLetto.PercorsoTroppoLungo,
                DirectoryNotFoundException or DriveNotFoundException => MotivoNonLetto.PercorsoMancante,
                FileNotFoundException => MotivoNonLetto.FileMancante,
                UnauthorizedAccessException => MotivoNonLetto.AccessoNegato,
                NotSupportedException => MotivoNonLetto.ErroreDiLettura,
                _ when codice is 32 or 33 => MotivoNonLetto.FileBloccato,          // SHARING_VIOLATION, LOCK_VIOLATION
                _ when codice == 206 => MotivoNonLetto.PercorsoTroppoLungo,        // FILENAME_EXCED_RANGE
                // ERROR_CLOUD_FILE_*: client fermo (362), non sincronizzato, senza rete, richiesta annullata o scaduta…
                _ when codice is 362 or (>= 374 and <= 398) or 404 or 426 => MotivoNonLetto.SoloCloud,
                _ when soloOnline => MotivoNonLetto.SoloCloud,
                _ => MotivoNonLetto.ErroreDiLettura,
            };
        }

        /// <summary>Un segnaposto: il file si vede in Esplora file ma il contenuto è ancora solo online.</summary>
        private static bool SoloOnline(string percorso)
        {
            try
            {
                var attributi = File.GetAttributes(percorso);
                return ((int)attributi & (AttributoSuRichiesta | AttributoSuApertura)) != 0 || attributi.HasFlag(FileAttributes.Offline);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
            {
                return false;
            }
        }
    }
}
