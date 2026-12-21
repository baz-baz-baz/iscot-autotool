using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using PersonalAutomationTool.Sites.ImcAvMilano.Core;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.Percorsi;
using PersonalAutomationTool.Sites.ImcAvMilano.Modules.DestinatariMail;
using PersonalAutomationTool.Sites.ImcAvMilano.Modules.Verifiche;
using PersonalAutomationTool.Shell.Infrastruttura;

namespace PersonalAutomationTool.Sites.ImcAvMilano.Modules.Database
{
    /// <summary>Esito della lettura di un dato condiviso (rubrica o destinatari predefiniti) da SharePoint.</summary>
    public enum StatoDatoCondiviso
    {
        /// <summary>La cartella condivisa non c'è su questo PC (radice "Hitachi Group" non trovata o non sincronizzata).</summary>
        CartellaNonTrovata,
        /// <summary>La cartella c'è, il file no.</summary>
        FileMancante,
        /// <summary>Il file non si è potuto leggere: OneDrive non connesso, download troppo lento, accesso negato.</summary>
        NonRaggiungibile,
        /// <summary>Il file c'è ma non è valido (non è un database SQLite, JSON rovinato): i dati locali restano.</summary>
        NonValido,
        /// <summary>Rubrica locale assente: copiata da quella condivisa.</summary>
        Copiato,
        /// <summary>Dati locali aggiornati da quelli condivisi.</summary>
        Aggiornato,
        /// <summary>Rubrica locale già alla versione condivisa (o più avanti): niente da fare.</summary>
        GiaAggiornato,
        /// <summary>Sincronizzazione della rubrica non riuscita (database bloccato, errore SQLite).</summary>
        Errore,
    }

    public sealed record EsitoDatiCondivisi(StatoDatoCondiviso Rubrica, StatoDatoCondiviso Destinatari, string? Cartella, string? Dettaglio = null);

    internal sealed class OpzioniDatiCondivisi
    {
        /// <summary>La cartella condivisa già risolta, o <see langword="null"/> se la radice "Hitachi Group" non c'è.</summary>
        public required string? Cartella { get; init; }

        /// <summary>La rubrica di questo PC: <c>%LOCALAPPDATA%\iscot-autotool\modules\database\emails.db</c>.</summary>
        public required string RubricaLocale { get; init; }

        /// <summary>
        /// Dove copiare la rubrica condivisa prima di leggerla: mai aperta direttamente su SharePoint. Nei file di lavoro di
        /// IMC AV Milano (<c>sites\imc_av_milano\temp\condivisi</c>), non nel temporaneo di Windows.
        /// </summary>
        public string CartellaTemporanea { get; init; } = Path.Combine(PercorsiMilano.TempFolder, "condivisi");

        /// <summary>Oltre questo tempo una lettura da OneDrive si considera non riuscita (file solo online, rete lenta).</summary>
        public TimeSpan AttesaMassima { get; init; } = TimeSpan.FromSeconds(30);

        public Action<string, string> Copia { get; init; } = static (da, a) => File.Copy(da, a, overwrite: true);
        public Func<string, string> LeggiTesto { get; init; } = static percorso => File.ReadAllText(percorso, Encoding.UTF8);
    }

    /// <summary>
    /// Rubrica (<c>emails.db</c>) e destinatari predefiniti (<c>destinatari_predefiniti.json</c>) arrivano ai tecnici
    /// da una cartella aziendale SharePoint, sincronizzata da OneDrive sotto "Hitachi Group", e non più dall'eseguibile
    /// pubblicato su GitHub, che chiunque può scaricare (§6.1-sexagies-quinquies di PROJECT_MEMORY.md).
    ///
    /// <para>
    /// <b>Sola lettura.</b> Il programma non scrive mai nella cartella condivisa: la rubrica viene copiata in un file
    /// temporaneo e da lì sincronizzata nella rubrica locale, con le stesse regole del vecchio seed incorporato
    /// (<see cref="DatabaseSeedSyncService.SincronizzaSeNecessario"/>: solo se il <c>PRAGMA user_version</c> condiviso è
    /// più alto, e solo la tabella <c>indirizzi_email</c>). Per distribuire una modifica alla rubrica si aumenta quindi
    /// <c>user_version</c> nel file condiviso.
    /// </para>
    ///
    /// <para>
    /// <b>In background, con un tempo massimo.</b> I file sincronizzati da OneDrive di solito sono "solo online": la prima
    /// lettura li scarica. Senza rete, o con OneDrive fermo, la lettura fallisce o resta appesa: per questo gira su un
    /// thread del pool, una sola volta all'avvio, e si arrende dopo <see cref="OpzioniDatiCondivisi.AttesaMassima"/>.
    /// Senza i dati condivisi il programma usa quelli già sul PC; su un'installazione nuova la rubrica resta vuota e
    /// <c>destinatari.json</c> non viene creato finché i predefiniti non arrivano (<see cref="DestinatariManager.LoadConfig"/>).
    /// </para>
    /// </summary>
    public static class DatiCondivisiSharePoint
    {
        /// <summary>Sottocartella di "Hitachi Group" scelta dal committente per i dati condivisi.</summary>
        internal static readonly string[] Segmenti = ["SSB_SST - Interventi ETR500", "OLD MAGAZZINO ETR500 MILANO"];

        public const string NomeRubrica = "emails.db";
        public const string NomeDestinatari = "destinatari_predefiniti.json";

        private static readonly string[] TabelleRubrica = ["indirizzi_email"];
        private static readonly byte[] IntestazioneSqlite = Encoding.ASCII.GetBytes("SQLite format 3\0");
        private static int _avviato;

        /// <summary>Alla disattivazione di Milano: la prossima attivazione riprende rubrica e destinatari da SharePoint.</summary>
        internal static void Azzera() => Interlocked.Exchange(ref _avviato, 0);

        /// <summary>La cartella condivisa sotto <paramref name="radiceHitachi"/>, o <see langword="null"/> se la radice manca.</summary>
        public static string? Cartella(string? radiceHitachi) =>
            radiceHitachi is null ? null : Path.Combine([radiceHitachi, .. Segmenti]);

        /// <summary>
        /// Il percorso di un file condiviso come lo mostra "Verifica Percorsi Hitachi": anche senza radice trovata, il posto
        /// dove il programma se lo aspetterebbe (stessa regola di <see cref="HitachiPathResolver.CombinaSottoPercorso"/>).
        /// </summary>
        public static string PercorsoAtteso(string userProfile, string? radiceHitachi, string nomeFile) =>
            HitachiPathResolver.CombinaSottoPercorso(userProfile, radiceHitachi, [HitachiPathResolver.NomeCartellaRadice, .. Segmenti, nomeFile]);

        /// <summary>
        /// Avvio dell'applicazione: legge i dati condivisi in background, una sola volta per processo. Non lancia mai e non
        /// blocca il chiamante.
        /// </summary>
        public static void AvviaAggiornamento()
        {
            if (Interlocked.Exchange(ref _avviato, 1) == 1) return;

            _ = Task.Run(async () =>
            {
                try
                {
                    var esito = await AggiornaAsync(new OpzioniDatiCondivisi
                    {
                        Cartella = Cartella(HitachiPathResolver.ResolveRoot()),
                        RubricaLocale = PercorsiMilano.DatabaseFile(NomeRubrica),
                    }).ConfigureAwait(false);

                    Debug.WriteLine($"Dati condivisi: rubrica {esito.Rubrica}, destinatari {esito.Destinatari} ({esito.Dettaglio})");
                    if (esito.Rubrica is StatoDatoCondiviso.NonValido or StatoDatoCondiviso.Errore || esito.Destinatari == StatoDatoCondiviso.NonValido)
                    {
                        AnomalieMilano.Registra(
                            $"Dati condivisi SharePoint: rubrica {esito.Rubrica}, destinatari {esito.Destinatari} — {esito.Dettaglio}");
                    }
                }
                catch (Exception ex)
                {
                    AnomalieMilano.Registra("Dati condivisi SharePoint: aggiornamento non riuscito", ex);
                }
            });
        }

        /// <summary>
        /// Legge destinatari predefiniti e rubrica dalla cartella condivisa. Prima i destinatari: pochi KB, e servono anche
        /// se la rubrica non si scarica. Non lancia per problemi di file o di rete: li riporta nell'esito.
        /// </summary>
        internal static async Task<EsitoDatiCondivisi> AggiornaAsync(OpzioniDatiCondivisi opzioni)
        {
            PulisciTemporanei(opzioni.CartellaTemporanea);

            string? cartella = opzioni.Cartella;
            if (cartella is null || !Directory.Exists(cartella))
                return new(StatoDatoCondiviso.CartellaNonTrovata, StatoDatoCondiviso.CartellaNonTrovata, cartella);

            var (statoDestinatari, dettaglioDestinatari) = await AggiornaDestinatariAsync(Path.Combine(cartella, NomeDestinatari), opzioni).ConfigureAwait(false);
            var (statoRubrica, dettaglioRubrica) = await AggiornaRubricaAsync(Path.Combine(cartella, NomeRubrica), opzioni).ConfigureAwait(false);

            string? dettaglio = (dettaglioRubrica, dettaglioDestinatari) switch
            {
                (null, null) => null,
                (string r, null) => $"rubrica: {r}",
                (null, string d) => $"destinatari: {d}",
                (string r, string d) => $"rubrica: {r}; destinatari: {d}",
            };
            return new(statoRubrica, statoDestinatari, cartella, dettaglio);
        }

        private static async Task<(StatoDatoCondiviso, string?)> AggiornaDestinatariAsync(string percorso, OpzioniDatiCondivisi opzioni)
        {
            if (!File.Exists(percorso)) return (StatoDatoCondiviso.FileMancante, null);

            string json;
            try
            {
                json = await ConAttesaMassima(() => opzioni.LeggiTesto(percorso), opzioni.AttesaMassima).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                return (StatoDatoCondiviso.NonRaggiungibile, $"lettura oltre {opzioni.AttesaMassima.TotalSeconds:0} s");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return (StatoDatoCondiviso.NonRaggiungibile, ex.Message);
            }

            try
            {
                DestinatariManager.Predefiniti = DatiDestinatariPredefiniti.Analizza(json);
                return (StatoDatoCondiviso.Aggiornato, null);
            }
            catch (JsonException ex)
            {
                return (StatoDatoCondiviso.NonValido, ex.Message);
            }
        }

        private static async Task<(StatoDatoCondiviso, string?)> AggiornaRubricaAsync(string percorso, OpzioniDatiCondivisi opzioni)
        {
            if (!File.Exists(percorso)) return (StatoDatoCondiviso.FileMancante, null);

            string copia = Path.Combine(opzioni.CartellaTemporanea, $"{NomeRubrica}.{Guid.NewGuid():N}.tmp");
            try
            {
                try
                {
                    Directory.CreateDirectory(opzioni.CartellaTemporanea);
                    await ConAttesaMassima(() => { opzioni.Copia(percorso, copia); return true; }, opzioni.AttesaMassima).ConfigureAwait(false);
                }
                catch (TimeoutException)
                {
                    // La copia può ancora finire: il temporaneo lo toglie PulisciTemporanei al prossimo avvio.
                    return (StatoDatoCondiviso.NonRaggiungibile, $"download oltre {opzioni.AttesaMassima.TotalSeconds:0} s");
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    return (StatoDatoCondiviso.NonRaggiungibile, ex.Message);
                }

                if (!EDatabaseSqlite(copia)) return (StatoDatoCondiviso.NonValido, "il file condiviso non è un database SQLite");

                if (!File.Exists(opzioni.RubricaLocale))
                {
                    try
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(opzioni.RubricaLocale)!);
                        File.Move(copia, opzioni.RubricaLocale);
                        return (StatoDatoCondiviso.Copiato, null);
                    }
                    catch (IOException) when (File.Exists(opzioni.RubricaLocale))
                    {
                        // Creata nel frattempo (la schermata DATABASE crea una rubrica vuota): si sincronizza sotto.
                    }
                }

                var esito = DatabaseSeedSyncService.SincronizzaSeNecessario(opzioni.RubricaLocale, copia, TabelleRubrica);
                return esito.Esito switch
                {
                    EsitoSincronizzazioneSeed.Eseguita => (StatoDatoCondiviso.Aggiornato, $"versione {esito.VersioneLocale} → {esito.VersioneSeed}"),
                    EsitoSincronizzazioneSeed.NonNecessaria => (StatoDatoCondiviso.GiaAggiornato, null),
                    _ => (StatoDatoCondiviso.Errore, esito.Errore),
                };
            }
            finally
            {
                EliminaSenzaErrori(copia);
            }
        }

        /// <summary>
        /// Esegue <paramref name="lettura"/> sul pool con un tempo massimo. Se scade, la lettura continua da sola: il suo
        /// esito viene comunque osservato, perché un'eccezione mai osservata finirebbe nel crash report
        /// (<c>TaskScheduler.UnobservedTaskException</c>).
        /// </summary>
        private static async Task<T> ConAttesaMassima<T>(Func<T> lettura, TimeSpan attesaMassima)
        {
            Task<T> compito = Task.Run(lettura);
            _ = compito.ContinueWith(static t => _ = t.Exception, CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            return await compito.WaitAsync(attesaMassima).ConfigureAwait(false);
        }

        private static bool EDatabaseSqlite(string percorso)
        {
            try
            {
                using var file = File.OpenRead(percorso);
                var intestazione = new byte[IntestazioneSqlite.Length];
                return file.ReadAtLeast(intestazione, intestazione.Length, throwOnEndOfStream: false) == intestazione.Length
                    && intestazione.AsSpan().SequenceEqual(IntestazioneSqlite);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }

        private static void PulisciTemporanei(string cartella)
        {
            try
            {
                if (!Directory.Exists(cartella)) return;
                foreach (string file in Directory.GetFiles(cartella, "*.tmp")) EliminaSenzaErrori(file);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Debug.WriteLine($"Pulizia dei temporanei dei dati condivisi non riuscita: {ex.Message}");
            }
        }

        private static void EliminaSenzaErrori(string percorso)
        {
            try { if (File.Exists(percorso)) File.Delete(percorso); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Debug.WriteLine($"Temporaneo dei dati condivisi non eliminato ({percorso}): {ex.Message}");
            }
        }
    }
}
