using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace PersonalAutomationTool.Sites.ImcAvMilano.Modules.Home.Rete
{
    /// <summary>Un file non inviato, o da controllare a mano sul server, e il motivo.</summary>
    public sealed record FileNonInviato(string Nome, string Motivo);

    /// <summary>Avanzamento mostrato nell'overlay della HOME.</summary>
    public sealed record AvanzamentoInvio(int Indice, int Totale, string Nome, int Percentuale);

    /// <summary>Esito complessivo di un invio.</summary>
    public sealed class RiepilogoInvio
    {
        public int Totale { get; init; }

        public List<string> Inviati { get; } = [];

        /// <summary>File già presenti sul server, grandi quanto quelli di questo PC: saltati, non toccati.</summary>
        public List<string> GiaPresenti { get; } = [];

        public List<FileNonInviato> Errori { get; } = [];

        /// <summary>Valorizzato se non è stato possibile connettersi: in quel caso nessun file è stato inviato.</summary>
        public string? ErroreConnessione { get; set; }

        public string? DirectoryIniziale { get; set; }
    }

    /// <summary>Esito di "Testa connessione": login, elenco della directory iniziale, disconnessione.</summary>
    public sealed record EsitoTestConnessione(bool Riuscito, string? DirectoryIniziale, int ElementiPresenti, string? Errore);

    /// <summary>
    /// Invio degli archivi <c>.zip</c> della cartella madre selezionata in HOME al server configurato
    /// in locale (pulsante "LOG e DUMP in rete").
    /// <para>
    /// <b>Regole sul server (solo aggiunta).</b> Ogni file va nella directory iniziale assegnata dal
    /// server al login e da nessun'altra parte; prima di ogni file si verifica che il nome non esista
    /// già e, se esiste, il file viene saltato senza toccare quello remoto. Un nome uguale non basta a
    /// darlo per consegnato: se la grandezza è diversa può essere rimasto a metà, e lo si dice
    /// all'utente perché lo controlli a mano. Non esiste alcun percorso
    /// di codice che elimini, rinomini, sposti, sovrascriva o cambi permessi a qualcosa sul server:
    /// <see cref="IClientCaricamento"/> non lo permette proprio.
    /// </para>
    /// </summary>
    public sealed class CaricamentoReteService
    {
        private readonly Func<ConfigurazioneRete, Func<IdentitaServer, bool>, IClientCaricamento> _creaClient;
        private readonly CaricamentoReteLog _log;

        public CaricamentoReteService(CaricamentoReteLog log)
            : this(CreaClientPredefinito, log)
        {
        }

        internal CaricamentoReteService(
            Func<ConfigurazioneRete, Func<IdentitaServer, bool>, IClientCaricamento> creaClient,
            CaricamentoReteLog log)
        {
            _creaClient = creaClient ?? throw new ArgumentNullException(nameof(creaClient));
            _log = log ?? throw new ArgumentNullException(nameof(log));
        }

        internal static IClientCaricamento CreaClientPredefinito(ConfigurazioneRete configurazione, Func<IdentitaServer, bool> approvaIdentita) =>
            configurazione.Protocollo == ProtocolloRete.Sftp
                ? new SftpClientCaricamento(configurazione, approvaIdentita)
                : new FtpClientCaricamento(configurazione, approvaIdentita);

        /// <summary>
        /// File <c>.zip</c> (estensione senza distinzione maiuscole/minuscole) direttamente dentro
        /// <paramref name="cartellaMadre"/>. Sottocartelle, file in sottocartelle e qualsiasi altro
        /// tipo di file vengono ignorati.
        /// </summary>
        public static IReadOnlyList<string> TrovaZipDaInviare(string cartellaMadre) =>
            // Niente pattern "*.zip": su Windows un'estensione di 3 lettere nel pattern trova anche
            // ".zipx" o simili. Si filtra a mano sull'estensione esatta.
            Directory.EnumerateFiles(cartellaMadre, "*", SearchOption.TopDirectoryOnly)
                .Where(file => string.Equals(Path.GetExtension(file), ".zip", StringComparison.OrdinalIgnoreCase))
                .OrderBy(file => file, StringComparer.OrdinalIgnoreCase)
                .ToList();

        /// <summary>
        /// Vero se <paramref name="nome"/> è un nome base semplice e sicuro da usare sul server: un
        /// archivio <c>.zip</c>, senza separatori di percorso (<c>/</c>, <c>\</c>), senza <c>..</c>,
        /// senza caratteri di controllo (che in FTP permetterebbero di iniettare comandi) e senza
        /// spazi iniziali o finali.
        /// </summary>
        public static bool NomeRemotoValido(string? nome) =>
            !string.IsNullOrWhiteSpace(nome)
            && nome.Length > ".zip".Length
            && string.Equals(nome, nome.Trim(), StringComparison.Ordinal)
            && nome.IndexOfAny(['/', '\\', ':']) < 0
            && !nome.Contains("..", StringComparison.Ordinal)
            && !nome.Any(char.IsControl)
            && nome.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);

        /// <summary>Difesa in profondità nei client: un nome non valido non deve mai arrivare al server.</summary>
        internal static void RichiediNomeValido(string nome)
        {
            if (!NomeRemotoValido(nome))
                throw new ArgumentException("Nome di file non ammesso per il server: deve essere un semplice nome .zip senza percorso.", nameof(nome));
        }

        /// <summary>
        /// Invia <paramref name="fileLocali"/> nella directory iniziale del server. Non lancia
        /// eccezioni: ogni problema finisce nel riepilogo e nel registro locale. La sessione viene
        /// sempre chiusa, anche in caso di errore.
        /// </summary>
        public RiepilogoInvio Invia(
            ConfigurazioneRete configurazione,
            IReadOnlyList<string> fileLocali,
            Func<IdentitaServer, bool> approvaIdentita,
            IProgress<AvanzamentoInvio>? avanzamento = null)
        {
            ArgumentNullException.ThrowIfNull(configurazione);
            ArgumentNullException.ThrowIfNull(fileLocali);
            ArgumentNullException.ThrowIfNull(approvaIdentita);

            var riepilogo = new RiepilogoInvio { Totale = fileLocali.Count };

            var daInviare = new List<string>();
            foreach (string percorso in fileLocali)
            {
                string nome = Path.GetFileName(percorso);
                if (NomeRemotoValido(nome))
                {
                    daInviare.Add(percorso);
                }
                else
                {
                    riepilogo.Errori.Add(new FileNonInviato(nome, "nome non ammesso (percorso, \"..\" o caratteri non validi)."));
                    _log.Scrivi($"NOME NON AMMESSO | {Ripulisci(nome, configurazione)}");
                }
            }

            if (daInviare.Count == 0)
                return riepilogo;

            _log.Scrivi($"INIZIO | {configurazione} | {daInviare.Count} file da inviare");

            IClientCaricamento? client = null;
            try
            {
                try
                {
                    client = _creaClient(configurazione, approvaIdentita);
                    riepilogo.DirectoryIniziale = client.Connetti();
                }
                catch (Exception ex)
                {
                    riepilogo.ErroreConnessione = ex.Message;
                    _log.Scrivi($"CONNESSIONE NON RIUSCITA | {Ripulisci(ex.Message, configurazione)}");
                    return riepilogo;
                }

                _log.Scrivi("CONNESSO | directory iniziale del server");

                for (int i = 0; i < daInviare.Count; i++)
                {
                    InviaFile(client, configurazione, daInviare[i], i + 1, daInviare.Count, riepilogo, avanzamento);
                }
            }
            finally
            {
                if (client is not null)
                {
                    client.Disconnetti();
                    client.Dispose();
                }

                _log.Scrivi($"FINE | inviati {riepilogo.Inviati.Count}, già presenti {riepilogo.GiaPresenti.Count}, errori {riepilogo.Errori.Count}");
            }

            return riepilogo;
        }

        private void InviaFile(
            IClientCaricamento client,
            ConfigurazioneRete configurazione,
            string percorso,
            int indice,
            int totale,
            RiepilogoInvio riepilogo,
            IProgress<AvanzamentoInvio>? avanzamento)
        {
            string nome = Path.GetFileName(percorso);
            avanzamento?.Report(new AvanzamentoInvio(indice, totale, nome, 0));

            try
            {
                // Controllo subito prima di ogni file (non una sola volta all'inizio): riduce al
                // minimo la finestra in cui un altro utente potrebbe creare lo stesso nome.
                if (client.Esiste(nome))
                {
                    SegnaGiaPresente(client, percorso, nome, riepilogo);
                    return;
                }

                // Lettura non bloccante del file locale, come per lo Zip.
                using var sorgente = new FileStream(
                    percorso,
                    FileMode.Open,
                    FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete,
                    bufferSize: 81920,
                    FileOptions.SequentialScan);

                long dimensione = sorgente.Length;
                int ultimaPercentuale = 0;

                var esito = client.CaricaNuovo(sorgente, nome, inviati =>
                {
                    int percentuale = dimensione > 0 ? (int)Math.Min(100, inviati * 100 / dimensione) : 100;
                    if (percentuale != ultimaPercentuale)
                    {
                        ultimaPercentuale = percentuale;
                        avanzamento?.Report(new AvanzamentoInvio(indice, totale, nome, percentuale));
                    }
                });

                if (esito == EsitoCaricamentoFile.GiaPresente)
                {
                    SegnaGiaPresente(client, percorso, nome, riepilogo);
                    return;
                }

                // Il server ha detto sì: ci si fida anche se poi non sa dire quanto è grande il file.
                if (client.Dimensione(nome) is { } arrivati && arrivati != dimensione)
                {
                    SegnaDiverso(nome, arrivati, dimensione, riepilogo);
                    return;
                }

                riepilogo.Inviati.Add(nome);
                _log.Scrivi($"{CaricamentoReteLog.Inviato} | {nome} | {dimensione} byte");
            }
            catch (Exception ex)
            {
                string motivo = ex.Message;

                // Solo lettura: dopo un errore si guarda se il nome ora c'è, per avvisare l'utente.
                // Il file non viene mai eliminato né riscritto dal programma.
                bool oraPresente = false;
                try { oraPresente = client.Esiste(nome); } catch { /* connessione probabilmente persa */ }
                if (oraPresente)
                {
                    motivo += " Il file ora risulta sul server: potrebbe essere incompleto o caricato da altri nel frattempo. " +
                              "Verificarlo manualmente (il programma non elimina né sovrascrive mai file sul server).";
                }

                riepilogo.Errori.Add(new FileNonInviato(nome, motivo));
                _log.Scrivi($"ERRORE | {nome} | {Ripulisci(motivo, configurazione)}");
            }
        }

        /// <summary>
        /// Un file con questo nome c'è già: è consegnato solo se è grande quanto quello di questo PC. Un invio interrotto
        /// lascia sul server un file con il nome giusto e il contenuto a metà.
        /// </summary>
        private void SegnaGiaPresente(IClientCaricamento client, string percorso, string nome, RiepilogoInvio riepilogo)
        {
            long qui = new FileInfo(percorso).Length;
            if (client.Dimensione(nome) is not { } sulServer)
            {
                riepilogo.Errori.Add(new FileNonInviato(nome,
                    $"sul server c'è già un file con questo nome, ma il server non dice quanto è grande e non si può sapere se è intero. {DaControllareAMano}"));
                _log.Scrivi($"{CaricamentoReteLog.GrandezzaIgnota} | {nome}");
            }
            else if (sulServer != qui)
            {
                SegnaDiverso(nome, sulServer, qui, riepilogo);
            }
            else
            {
                riepilogo.GiaPresenti.Add(nome);
                _log.Scrivi($"{CaricamentoReteLog.GiaPresente} | {nome}");
            }
        }

        private void SegnaDiverso(string nome, long sulServer, long qui, RiepilogoInvio riepilogo)
        {
            string perche = sulServer < qui ? "è rimasto a metà, oppure è di una versione precedente" : "è di un'altra versione";
            riepilogo.Errori.Add(new FileNonInviato(nome,
                $"sul server c'è un file con questo nome, ma è di {InByte(sulServer)} invece di {InByte(qui)}: {perche}. {DaControllareAMano}"));
            _log.Scrivi($"{CaricamentoReteLog.DaControllare} | {nome} | {sulServer} byte invece di {qui}");
        }

        private const string DaControllareAMano = "Il programma non lo tocca: va controllato a mano sul server.";

        private static string InByte(long quanti) => quanti.ToString("N0", CultureInfo.GetCultureInfo("it-IT")) + " byte";

        /// <summary>
        /// Login, elenco della directory iniziale e disconnessione immediata. Non scrive nulla sul
        /// server.
        /// </summary>
        public EsitoTestConnessione TestaConnessione(ConfigurazioneRete configurazione, Func<IdentitaServer, bool> approvaIdentita)
        {
            ArgumentNullException.ThrowIfNull(configurazione);
            ArgumentNullException.ThrowIfNull(approvaIdentita);

            IClientCaricamento? client = null;
            try
            {
                client = _creaClient(configurazione, approvaIdentita);
                string directory = client.Connetti();
                int elementi = client.ElencaDirectoryIniziale().Count;
                _log.Scrivi($"TEST CONNESSIONE RIUSCITO | {configurazione}");
                return new EsitoTestConnessione(true, directory, elementi, null);
            }
            catch (Exception ex)
            {
                _log.Scrivi($"TEST CONNESSIONE NON RIUSCITO | {configurazione} | {Ripulisci(ex.Message, configurazione)}");
                return new EsitoTestConnessione(false, null, 0, ex.Message);
            }
            finally
            {
                if (client is not null)
                {
                    client.Disconnetti();
                    client.Dispose();
                }
            }
        }

        /// <summary>
        /// Toglie host, utente e password da un testo destinato al registro locale: alcuni messaggi
        /// di rete li riportano (es. "impossibile connettersi a host:porta").
        /// </summary>
        internal static string Ripulisci(string testo, ConfigurazioneRete configurazione)
        {
            string risultato = testo;
            risultato = Sostituisci(risultato, configurazione.Password, "[password]");
            risultato = Sostituisci(risultato, configurazione.Host.Trim(), "[server]");
            risultato = Sostituisci(risultato, configurazione.Utente.Trim(), "[utente]");
            return risultato;

            static string Sostituisci(string testo, string valore, string segnaposto) =>
                // Sotto i 3 caratteri si rischierebbe di "ripulire" lettere a caso dal messaggio.
                valore.Length >= 3 ? testo.Replace(valore, segnaposto, StringComparison.OrdinalIgnoreCase) : testo;
        }
    }
}
