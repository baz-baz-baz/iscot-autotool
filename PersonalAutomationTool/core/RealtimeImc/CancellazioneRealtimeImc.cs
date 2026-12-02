using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using PersonalAutomationTool.Core.Eventi;

namespace PersonalAutomationTool.Core.RealtimeImc
{
    /// <summary>Che cosa è successo a un file del Realtime con "Cancella Realtime".</summary>
    public enum EsitoFileCancellato
    {
        /// <summary>C'era ed è stato eliminato.</summary>
        Eliminato,

        /// <summary>Non c'era già: non è un errore.</summary>
        Assente,

        /// <summary>Aperto in esclusiva da un altro programma (un visualizzatore PDF, Outlook che lo salva) anche dopo le riprove.</summary>
        Bloccato,

        /// <summary>Permessi della cartella insufficienti.</summary>
        AccessoNegato,

        /// <summary>Altro errore del disco.</summary>
        NonEliminato,
    }

    /// <summary>Un file del Realtime e la sua sorte. <paramref name="Dettaglio"/> è il messaggio di sistema, per <see cref="EsitoFileCancellato.NonEliminato"/>.</summary>
    public sealed record FileRealtimeCancellato(string Nome, EsitoFileCancellato Esito, string? Dettaglio = null)
    {
        /// <summary>Il file non è più nella cartella: eliminato ora, o assente già prima.</summary>
        public bool Rimosso => Esito is EsitoFileCancellato.Eliminato or EsitoFileCancellato.Assente;
    }

    /// <summary>Com'è andato "Cancella Realtime", con il messaggio da mostrare all'utente.</summary>
    public sealed record EsitoCancellazioneRealtimeImc
    {
        /// <summary>Perché non si è toccato nessun file (cartella non disponibile, spostamento di LOG &amp; DUMP in corso); <see langword="null"/> se si è proceduto.</summary>
        public string? Impedimento { get; init; }

        /// <summary>I file trattati, il PDF per primo. Se il PDF non si è potuto eliminare c'è solo lui: gli altri non sono stati toccati.</summary>
        public IReadOnlyList<FileRealtimeCancellato> EsitiFile { get; init; } = [];

        /// <summary>Il tabulato è stato tolto dall'applicazione: il PDF non è più nella cartella.</summary>
        public bool StatoAzzerato { get; init; }

        /// <summary>Nessun file del Realtime è rimasto nella cartella.</summary>
        public bool Riuscita => Impedimento is null && EsitiFile.All(f => f.Rimosso);

        /// <summary>
        /// Per l'utente: breve se è andata bene (va in un avviso che sparisce da solo), con file e motivi se qualcosa
        /// non si è potuto eliminare (va in una finestra).
        /// </summary>
        public string Messaggio
        {
            get
            {
                if (Impedimento is not null) return Impedimento;

                var eliminati = EsitiFile.Where(f => f.Esito == EsitoFileCancellato.Eliminato).ToList();
                if (Riuscita)
                {
                    return eliminati.Count == 0
                        ? "Realtime azzerato: in LOG & DUMP non c'erano file del Realtime da eliminare."
                        : $"Realtime cancellato: {Elenca(eliminati.Select(f => CancellazioneRealtimeImc.NomeBreve(f.Nome)))} " +
                          $"{(eliminati.Count == 1 ? "eliminato" : "eliminati")}.";
                }

                var righe = new List<string> { "Non è stato possibile eliminare:" };
                righe.AddRange(EsitiFile.Where(f => !f.Rimosso).Select(f => $"• {f.Nome}: {Motivo(f)}."));
                righe.Add(string.Empty);
                if (eliminati.Count > 0)
                    righe.Add($"{(eliminati.Count == 1 ? "Eliminato" : "Eliminati")}: {string.Join(", ", eliminati.Select(f => f.Nome))}.");
                righe.Add(StatoAzzerato
                    ? "Il tabulato è stato comunque tolto da VERIFICHE, perché il PDF non c'è più."
                    : "Nessun altro file è stato toccato e il tabulato resta in VERIFICHE finché il PDF è nella cartella.");
                return string.Join("\n", righe);
            }
        }

        private static string Motivo(FileRealtimeCancellato file) => file.Esito switch
        {
            EsitoFileCancellato.Bloccato =>
                "è aperto in un altro programma (per esempio un visualizzatore PDF, o Outlook che lo sta salvando). Chiudilo e riprova",
            EsitoFileCancellato.AccessoNegato => "accesso negato (permessi della cartella)",
            _ => $"errore del disco ({file.Dettaglio ?? "motivo sconosciuto"})",
        };

        /// <summary>"A", "A e B", "A, B e C".</summary>
        private static string Elenca(IEnumerable<string> voci)
        {
            var lista = voci.ToList();
            return lista.Count <= 1
                ? string.Concat(lista)
                : $"{string.Join(", ", lista.Take(lista.Count - 1))} e {lista[^1]}";
        }
    }

    /// <summary>
    /// "Cancella Realtime" (modulo VERIFICHE): elimina da LOG &amp; DUMP il tabulato REALTIME IMC e i file di testo
    /// che lo accompagnano, e toglie il tabulato dall'applicazione.
    ///
    /// <para>
    /// <b>I file.</b> Stanno nella cartella LOG &amp; DUMP attuale, che il chiamante chiede a
    /// <see cref="LogDumpPathManager"/> al momento (mai scritta nel codice). Si riconoscono per nome, senza distinguere
    /// maiuscole e minuscole:
    /// <list type="bullet">
    /// <item><c>REALTIME IMC AV Milano.pdf</c>, il tabulato;</item>
    /// <item><c>REALTIME IMC AV Milano - letture.log</c>, il registro di testo che il programma scrive accanto al PDF
    /// (<see cref="RegistroLettureRealtimeImc"/>), e la sua rotazione <c>REALTIME IMC AV Milano - letture.old.log</c>;</item>
    /// <item><c>REALTIME IMC AV Milano.txt</c>: il programma non lo crea, ma uno salvato accanto al tabulato con il suo
    /// nome va via con lui.</item>
    /// </list>
    /// Nessun altro file viene toccato, nemmeno una copia come <c>REALTIME IMC AV Milano (1).pdf</c>.
    /// </para>
    ///
    /// <para>
    /// <b>Sicurezza.</b> <see cref="MonitorRealtimeImc"/> chiama questa classe dopo aver atteso la fine di una lettura in
    /// corso: nessuno stream del parser è aperto sul PDF e il registro non viene scritto mentre lo si elimina. Un file
    /// agganciato da un altro programma si riprova per qualche centinaio di millisecondi (<see cref="FileOperationRetry"/>),
    /// poi si rinuncia senza eccezioni e l'esito dice quale file e perché. Il PDF va per primo: se non si può eliminare
    /// non si tocca nient'altro, così un secondo tentativo trova tutto com'era. Un file già assente non è un errore.
    /// </para>
    ///
    /// <para>
    /// <b>Lo stato.</b> Se alla fine il PDF non è nella cartella (eliminato ora o già assente), il tabulato viene tolto da
    /// <see cref="StatoRealtimeImc"/>, il monitor dimentica le impronte già lette (lo stesso PDF rimesso nella cartella
    /// sarà riletto) e sul bus parte <see cref="TabulatoRealtimeImcCancellato"/>. Se il PDF è rimasto, il tabulato in
    /// uso resta: corrisponde ancora al file sul disco.
    /// </para>
    /// </summary>
    internal static class CancellazioneRealtimeImc
    {
        /// <summary>Un file di testo con il nome del tabulato. Il programma non lo crea.</summary>
        public const string NomeFileTesto = "REALTIME IMC AV Milano.txt";

        /// <summary>I file che "Cancella Realtime" elimina, nell'ordine in cui li elimina: il PDF per primo.</summary>
        public static IReadOnlyList<string> NomiFile { get; } =
        [
            MonitorRealtimeImc.NomeFile,
            RegistroLettureRealtimeImc.NomeFile,
            RegistroLettureRealtimeImc.NomeFilePrecedente,
            NomeFileTesto,
        ];

        /// <summary>Tentativi su un file agganciato da un altro programma, il primo compreso: attese di 200 e 400 ms.</summary>
        internal const int TentativiEliminazione = 3;

        internal const int AttesaInizialeMs = 200;

        /// <summary>Come il file compare nell'avviso di riuscita.</summary>
        internal static string NomeBreve(string nomeFile) => nomeFile switch
        {
            MonitorRealtimeImc.NomeFile => "PDF",
            RegistroLettureRealtimeImc.NomeFile => "registro delle letture",
            RegistroLettureRealtimeImc.NomeFilePrecedente => "registro precedente",
            NomeFileTesto => "TXT",
            _ => nomeFile,
        };

        /// <summary>
        /// Elimina i file del Realtime da <paramref name="cartella"/> e, se il PDF non c'è più, toglie il tabulato. Non
        /// lancia per i problemi dei file: finiscono nell'esito. Tocca il disco: mai sul thread UI.
        /// </summary>
        /// <param name="cartella">La cartella LOG &amp; DUMP attuale; <see langword="null"/> se non si è potuta risolvere.</param>
        /// <param name="dimenticaImpronte">Per il monitor: azzera le impronte dei file già letti, chiamato prima dell'evento.</param>
        internal static async Task<EsitoCancellazioneRealtimeImc> CancellaAsync(
            string? cartella,
            StatoRealtimeImc stato,
            EventBus bus,
            Action? dimenticaImpronte = null,
            int tentativi = TentativiEliminazione,
            int attesaInizialeMs = AttesaInizialeMs)
        {
            ArgumentNullException.ThrowIfNull(stato);
            ArgumentNullException.ThrowIfNull(bus);

            if (string.IsNullOrWhiteSpace(cartella))
                return Impedito("La cartella LOG & DUMP non è disponibile: nessun file è stato eliminato.");

            Dictionary<string, string> presenti;
            try
            {
                presenti = Presenti(cartella);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                CrashReporter.RegistraAnomalia($"Cancella Realtime: cartella '{cartella}' non leggibile", ex);
                return Impedito($"La cartella LOG & DUMP non è raggiungibile ({ex.Message.TrimEnd('.', ' ')}): nessun file è stato eliminato.");
            }

            var esiti = new List<FileRealtimeCancellato>(NomiFile.Count);
            foreach (string nome in NomiFile)
            {
                var esito = presenti.TryGetValue(nome, out var percorso)
                    ? await EliminaAsync(nome, percorso, tentativi, attesaInizialeMs).ConfigureAwait(false)
                    : new FileRealtimeCancellato(nome, EsitoFileCancellato.Assente);
                esiti.Add(esito);

                // Il PDF è rimasto: il resto non si tocca, e il tabulato in uso resta valido.
                if (esiti.Count == 1 && !esito.Rimosso)
                    return new EsitoCancellazioneRealtimeImc { EsitiFile = esiti };
            }

            dimenticaImpronte?.Invoke();
            stato.Svuota();
            bus.Pubblica(new TabulatoRealtimeImcCancellato());
            return new EsitoCancellazioneRealtimeImc { EsitiFile = esiti, StatoAzzerato = true };
        }

        private static EsitoCancellazioneRealtimeImc Impedito(string motivo) => new() { Impedimento = motivo };

        /// <summary>
        /// I file del Realtime presenti nella cartella, per nome (senza distinguere maiuscole e minuscole) con il percorso
        /// scritto come sul disco. Una cartella che non c'è non ha file.
        /// </summary>
        private static Dictionary<string, string> Presenti(string cartella)
        {
            var presenti = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            string filtro = Path.GetFileNameWithoutExtension(MonitorRealtimeImc.NomeFile) + "*";
            try
            {
                foreach (string percorso in Directory.EnumerateFiles(cartella, filtro, SearchOption.TopDirectoryOnly))
                {
                    // Il filtro di Windows confronta anche i nomi brevi 8.3: conta solo il nome esatto.
                    string nome = Path.GetFileName(percorso);
                    if (NomiFile.Contains(nome, StringComparer.OrdinalIgnoreCase))
                        presenti.TryAdd(nome, percorso);
                }
            }
            catch (DirectoryNotFoundException)
            {
                // Cartella sparita: nessun file da eliminare.
            }
            return presenti;
        }

        private static async Task<FileRealtimeCancellato> EliminaAsync(string nome, string percorso, int tentativi, int attesaInizialeMs)
        {
            try
            {
                await FileOperationRetry.ExecuteAsync(() => Elimina(percorso), tentativi, attesaInizialeMs).ConfigureAwait(false);
                return new FileRealtimeCancellato(nome, EsitoFileCancellato.Eliminato);
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            {
                return new FileRealtimeCancellato(nome, EsitoFileCancellato.Assente);
            }
            catch (IOException ex) when (FileOperationRetry.IsSharingViolation(ex))
            {
                return new FileRealtimeCancellato(nome, EsitoFileCancellato.Bloccato);
            }
            catch (UnauthorizedAccessException)
            {
                return new FileRealtimeCancellato(nome, EsitoFileCancellato.AccessoNegato);
            }
            catch (IOException ex)
            {
                CrashReporter.RegistraAnomalia($"Cancella Realtime: '{nome}' non eliminato", ex);
                return new FileRealtimeCancellato(nome, EsitoFileCancellato.NonEliminato, ex.Message.TrimEnd('.', ' '));
            }
        }

        /// <summary>
        /// Elimina il file; se nel frattempo è sparito non fa nulla. Uno in sola lettura (capita con gli allegati salvati)
        /// viene prima reso scrivibile, altrimenti Windows rifiuterebbe con "accesso negato".
        /// </summary>
        private static void Elimina(string percorso)
        {
            var info = new FileInfo(percorso);
            if (!info.Exists) return;
            if (info.IsReadOnly) info.IsReadOnly = false;
            info.Delete();
        }
    }
}
