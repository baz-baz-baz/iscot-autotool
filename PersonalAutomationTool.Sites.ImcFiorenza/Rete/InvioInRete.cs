using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Rete
{
    /// <param name="DaControllare">Sul server c'è un file con quel nome che non è questo, o che può essere incompleto.</param>
    public sealed record NonInviato(string Nome, string Motivo, bool DaControllare = false);

    /// <summary>A che punto è un invio.</summary>
    public sealed record AvanzamentoInvio(string Nome, int Numero, int Totale, int Percento);

    /// <summary>Com'è andato un invio.</summary>
    /// <param name="GiaPresenti">Sul server c'era già un file con quel nome e della stessa grandezza: non è stato toccato.</param>
    /// <param name="Connessione">Perché non ci si è riusciti a collegare; null se la connessione c'è stata.</param>
    public sealed record EsitoInvio(IReadOnlyList<string> Inviati, IReadOnlyList<string> GiaPresenti, IReadOnlyList<NonInviato> NonInviati, string? Connessione = null)
    {
        /// <summary>Ogni file è sul server, intero, inviato adesso o in passato.</summary>
        public bool Completo => Connessione is null && NonInviati.Count == 0 && Inviati.Count + GiaPresenti.Count > 0;
    }

    /// <summary>
    /// Aggiunge gli archivi <c>.zip</c> alla cartella iniziale del server di IMC Fiorenza. Prima di ogni file controlla che il nome non ci sia
    /// già; se c'è lo salta. Sul server non cancella, non rinomina e non sovrascrive: <see cref="IClientSoloAggiunta"/> non ne è capace.
    ///
    /// <para>
    /// Il nome non basta a dire che un archivio è in rete: un invio interrotto ne lascia uno a metà, e uno rifatto dopo l'invio non è più quello.
    /// Si confronta sempre anche la grandezza, e se è diversa lo si dice: è il tecnico a sistemare il server.
    /// </para>
    ///
    /// <para>
    /// Tutto fuori dal thread dell'interfaccia, un invio alla volta; la sessione si chiude sempre, anche dopo un errore. Con «Annulla» un server che
    /// tace si aspetta al massimo per <see cref="Pazienza"/>. Ogni passo va in <c>logs\network_upload.log</c>, senza host, utente e password.
    /// </para>
    /// </summary>
    public sealed class InvioInRete
    {
        /// <summary>Dove dire che il registro degli invii non si riesce a scrivere: l'invio prosegue lo stesso.</summary>
        public Action<string, Exception?> Anomalia { get; init; } = (_, _) => { };

        internal const string NomeLog = "network_upload.log";
        private const long GrandezzaMassimaLog = 1024 * 1024;

        /// <summary>Quanto si aspetta, dopo «Annulla», che la libreria di rete si fermi.</summary>
        private static readonly TimeSpan Pazienza = TimeSpan.FromSeconds(3);

        private readonly Func<ConfigurazioneRete, Func<IdentitaServer, bool>, CancellationToken, IClientSoloAggiunta> _crea;
        private readonly string _log;
        private readonly SemaphoreSlim _turno = new(1, 1);

        public InvioInRete(string cartellaSito) : this(cartellaSito, CreaClient)
        {
        }

        internal InvioInRete(string cartellaSito, Func<ConfigurazioneRete, Func<IdentitaServer, bool>, CancellationToken, IClientSoloAggiunta> crea)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(cartellaSito);
            _crea = crea ?? throw new ArgumentNullException(nameof(crea));
            _log = Path.Combine(cartellaSito, "logs", NomeLog);
        }

        internal static IClientSoloAggiunta CreaClient(ConfigurazioneRete configurazione, Func<IdentitaServer, bool> approva, CancellationToken annullamento) =>
            configurazione.Protocollo == ProtocolloRete.Sftp ? new ClientSftp(configurazione, approva, annullamento) : new ClientFtp(configurazione, approva, annullamento);

        /// <summary>I <c>.zip</c> che stanno direttamente in <paramref name="cartella"/>. Tutto il resto, sottocartelle comprese, si ignora.</summary>
        /// <exception cref="IOException">La cartella non si legge.</exception>
        public static IReadOnlyList<string> Archivi(string cartella) =>
        [
            // Con il filtro «*.zip» Windows troverebbe anche estensioni più lunghe che iniziano così.
            .. Directory.EnumerateFiles(cartella).Where(f => Path.GetExtension(f).Equals(".zip", StringComparison.OrdinalIgnoreCase)).Order(StringComparer.OrdinalIgnoreCase),
        ];

        /// <summary>Non lancia, tranne che per l'annullamento: ogni problema è nell'esito.</summary>
        /// <param name="file">I percorsi degli archivi su questo PC.</param>
        /// <param name="approva">Chiede se fidarsi del server. Da un thread del pool.</param>
        public async Task<EsitoInvio> InviaAsync(ConfigurazioneRete configurazione, IReadOnlyList<string> file, Func<IdentitaServer, bool> approva,
                                                 IProgress<AvanzamentoInvio>? avanzamento, CancellationToken annullamento)
        {
            ArgumentNullException.ThrowIfNull(configurazione);
            ArgumentNullException.ThrowIfNull(file);
            await _turno.WaitAsync(annullamento).ConfigureAwait(false);
            try
            {
                // «Annulla» arriva dal thread dell'interfaccia: le librerie si avvisano da un altro, perché lì non si fermino e non lancino. La libreria
                // SFTP in certi momenti non si lascia interrompere: finirà per conto suo, e il suo esito non lo guarda più nessuno.
                var ferma = new CancellationTokenSource();
                using var basta = new CancellationTokenSource();
                using var premuto = annullamento.Register(() =>
                {
                    Lascia(ferma.CancelAsync());
                    basta.CancelAfter(Pazienza);
                });
                var lavoro = Task.Run(() => Invia(configurazione, file, approva, avanzamento, ferma.Token), CancellationToken.None);
                Lascia(lavoro);
                try { return await lavoro.WaitAsync(basta.Token).ConfigureAwait(false); }
                catch (OperationCanceledException) when (annullamento.IsCancellationRequested)
                {
                    if (!lavoro.IsCompleted) Registra(configurazione, "INTERROTTO: il server non risponde, la sessione si chiuderà da sola");
                    throw new OperationCanceledException(annullamento);
                }
            }
            finally { _turno.Release(); }
        }

        /// <summary>L'errore di un compito che forse nessuno aspetterà: non deve finire fra quelli non gestiti del programma.</summary>
        private static void Lascia(Task compito) => compito.ContinueWith(c => c.Exception, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);

        private EsitoInvio Invia(ConfigurazioneRete configurazione, IReadOnlyList<string> file, Func<IdentitaServer, bool> approva,
                                 IProgress<AvanzamentoInvio>? avanzamento, CancellationToken annullamento)
        {
            List<string> inviati = [], presenti = [];
            var problemi = new List<NonInviato>();
            var validi = file.Where(f => NomeRemoto.Valido(Path.GetFileName(f))).ToList();
            problemi.AddRange(file.Except(validi).Select(f => new NonInviato(Path.GetFileName(f), "il nome non è quello di un semplice file .zip")));
            // Senza archivi non si apre nessuna connessione.
            if (validi.Count == 0) return new EsitoInvio(inviati, presenti, problemi);

            Registra(configurazione, $"INIZIO {configurazione}, {validi.Count} file");
            IClientSoloAggiunta? client = null;
            string? inInvio = null;
            var guardia = new Guardia(approva, annullamento);
            try
            {
                try
                {
                    client = _crea(configurazione, guardia.Approva, annullamento);
                    client.Connetti();
                }
                catch (Exception ex) when (!annullamento.IsCancellationRequested)
                {
                    Registra(configurazione, $"CONNESSIONE NON RIUSCITA: {ErroreDiRete.Dettaglio(ex)}");
                    return new EsitoInvio(inviati, presenti, problemi, guardia.Spiega(ex, collegato: false));
                }

                for (int i = 0; i < validi.Count; i++)
                {
                    annullamento.ThrowIfCancellationRequested();
                    string nome = Path.GetFileName(validi[i]);
                    int numero = i + 1;
                    avanzamento?.Report(new AvanzamentoInvio(nome, numero, validi.Count, 0));
                    try
                    {
                        bool aggiunto = false;
                        if (!client.Esiste(nome))
                        {
                            inInvio = nome;
                            aggiunto = Aggiungi(client, validi[i], nome, p => avanzamento?.Report(new AvanzamentoInvio(nome, numero, validi.Count, p)), annullamento);
                            annullamento.ThrowIfCancellationRequested();
                            inInvio = null;
                        }
                        if (Differenza(client, nome, new FileInfo(validi[i]).Length, aggiunto) is { } differenza)
                        {
                            problemi.Add(new NonInviato(nome, differenza, DaControllare: true));
                            Registra(configurazione, $"DA CONTROLLARE SUL SERVER: {nome}: {differenza}");
                        }
                        else if (!aggiunto)
                        {
                            presenti.Add(nome);
                            Registra(configurazione, $"GIÀ PRESENTE, SALTATO: {nome}");
                        }
                        else
                        {
                            inviati.Add(nome);
                            Registra(configurazione, $"INVIATO: {nome}");
                        }
                    }
                    catch (Exception ex) when (!annullamento.IsCancellationRequested)
                    {
                        bool? rimasto = RestaSulServer(client, nome);
                        bool resta = rimasto == true;
                        string motivo = guardia.Spiega(ex, collegato: true, caduto: rimasto is null) + (resta ? " Sul server ora c'è un file con questo nome, forse incompleto: va controllato a mano, il programma non lo tocca." : string.Empty);
                        problemi.Add(new NonInviato(nome, motivo, resta));
                        inInvio = null;
                        Registra(configurazione, $"NON INVIATO: {nome}: {motivo} ({ErroreDiRete.Dettaglio(ex)})");
                    }
                }
                return new EsitoInvio(inviati, presenti, problemi);
            }
            catch (Exception) when (annullamento.IsCancellationRequested)
            {
                Registra(configurazione, inInvio is null ? "INTERROTTO" : $"INTERROTTO durante l'invio di {inInvio}: sul server può esserne rimasta una parte");
                throw new OperationCanceledException(annullamento);
            }
            finally
            {
                Chiudi(client, configurazione);
                Registra(configurazione, $"FINE: inviati {inviati.Count}, già presenti {presenti.Count}, non inviati {problemi.Count}");
            }
        }

        private static bool Aggiungi(IClientSoloAggiunta client, string file, string nome, Action<int> percento, CancellationToken annullamento)
        {
            using var contenuto = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16, FileOptions.SequentialScan);
            long totale = contenuto.Length;
            int ultimo = 0;
            return client.Aggiungi(contenuto, nome, inviati =>
            {
                int adesso = totale == 0 ? 100 : (int)Math.Min(100, inviati * 100 / totale);
                if (adesso == ultimo || annullamento.IsCancellationRequested) return;
                percento(ultimo = adesso);
            });
        }

        /// <summary>
        /// Perché il file sul server non è lo stesso di questo PC; null se lo è. Di uno appena inviato ci si fida anche se il server non sa dire
        /// quanto è grande; di uno che c'era già, no.
        /// </summary>
        private static string? Differenza(IClientSoloAggiunta client, string nome, long qui, bool appenaInviato)
        {
            const string AMano = "Il programma non lo tocca: va controllato a mano sul server, poi si può rifare l'invio.";
            if (client.Dimensione(nome) is not { } la)
                return appenaInviato ? null : $"Sul server c'è già un file con questo nome, ma il server non dice quanto è grande e non si può sapere se è intero. {AMano}";
            return la == qui ? null
                : $"Sul server c'è un file con questo nome, ma è di {Byte(la)} invece di {Byte(qui)}: {(la < qui ? "è rimasto a metà, oppure è di una versione precedente" : "è di un'altra versione")}. {AMano}";
        }

        private static string Byte(long quanti) => $"{quanti.ToString("N0", CultureInfo.GetCultureInfo("it-IT"))} byte";

        /// <summary>Dopo un errore un file può essere rimasto a metà sul server. Il programma non lo elimina: lo dice. Null se il server non risponde più.</summary>
        private static bool? RestaSulServer(IClientSoloAggiunta client, string nome)
        {
            try { return client.Esiste(nome); }
            catch (Exception ex) when (ErroreDiRete.HaRisposto(ex)) { return false; } // non lo lascia guardare, ma il collegamento c'è
            catch (Exception) { return null; } // la connessione è caduta: al prossimo invio lo dirà la grandezza
        }

        /// <summary>«Testa connessione»: entra, guarda la cartella iniziale, esce. Non scrive nulla sul server.</summary>
        /// <returns>Quanti elementi ci sono, oppure il problema.</returns>
        public async Task<(int Elementi, string? Problema)> ProvaAsync(ConfigurazioneRete configurazione, Func<IdentitaServer, bool> approva)
        {
            ArgumentNullException.ThrowIfNull(configurazione);
            await _turno.WaitAsync().ConfigureAwait(false);
            try
            {
                return await Task.Run<(int, string?)>(() =>
                {
                    IClientSoloAggiunta? client = null;
                    var guardia = new Guardia(approva, CancellationToken.None);
                    bool collegato = false;
                    try
                    {
                        client = _crea(configurazione, guardia.Approva, CancellationToken.None);
                        client.Connetti();
                        collegato = true;
                        int elementi = client.Elenca().Count;
                        Registra(configurazione, $"PROVA RIUSCITA {configurazione}");
                        return (elementi, null);
                    }
                    catch (Exception ex)
                    {
                        Registra(configurazione, $"PROVA NON RIUSCITA {configurazione}: {ErroreDiRete.Dettaglio(ex)}");
                        return (0, guardia.Spiega(ex, collegato));
                    }
                    finally
                    {
                        Chiudi(client, configurazione);
                    }
                }).ConfigureAwait(false);
            }
            finally { _turno.Release(); }
        }

        /// <summary>
        /// Chiede se fidarsi del server e ricorda il no: la libreria poi direbbe soltanto che la connessione è fallita. Dopo «Annulla» non chiede più.
        /// </summary>
        private sealed class Guardia(Func<IdentitaServer, bool> approva, CancellationToken annullamento)
        {
            private bool _rifiutata;

            public bool Approva(IdentitaServer identita)
            {
                if (annullamento.IsCancellationRequested) return false;
                bool fidata = approva(identita);
                _rifiutata = !fidata;
                return fidata;
            }

            public string Spiega(Exception errore, bool collegato, bool caduto = false) => _rifiutata ? "L'identità del server non è stata approvata." : ErroreDiRete.Spiega(errore, collegato, caduto);
        }

        private void Chiudi(IClientSoloAggiunta? client, ConfigurazioneRete configurazione)
        {
            try { client?.Dispose(); }
            catch (Exception ex) { Registra(configurazione, $"CHIUSURA DELLA SESSIONE NON RIUSCITA: {ex.Message}"); } // non copre l'esito
        }

        // ------------------------------------------------------------------ registro

        /// <summary>Una riga nel registro locale. I messaggi di rete a volte ripetono host e utente: si tolgono.</summary>
        private void Registra(ConfigurazioneRete configurazione, string testo)
        {
            testo = Ripulisci(testo, configurazione).ReplaceLineEndings(" ");
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_log)!);
                if (File.Exists(_log) && new FileInfo(_log).Length > GrandezzaMassimaLog) File.Move(_log, Path.ChangeExtension(_log, ".1.log"), overwrite: true);
                File.AppendAllText(_log, $"{DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)} {testo}{Environment.NewLine}");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Anomalia($"IMC Fiorenza: {NomeLog} non scritto", ex); // l'invio conta più del registro
            }
        }

        internal static string Ripulisci(string testo, ConfigurazioneRete c)
        {
            // Dal più lungo: un utente contenuto nella password ne lascerebbe leggere il resto.
            foreach (var (valore, nome) in new[] { (c.Password, "[password]"), (c.Host.Trim(), "[server]"), (c.Utente.Trim(), "[utente]") }.OrderByDescending(v => v.Item1.Length))
                if (valore.Length > 0) testo = testo.Replace(valore, nome, StringComparison.OrdinalIgnoreCase);
            return testo;
        }
    }
}
