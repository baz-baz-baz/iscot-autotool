using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using PersonalAutomationTool.Shell.Infrastruttura;
using PersonalAutomationTool.Sites.ImcFiorenza.Condivisi;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Lavoro
{
    /// <summary>Esito dello spostamento della cartella work.</summary>
    public sealed record EsitoSpostamentoWork
    {
        public bool Riuscita { get; init; }

        /// <summary>Perché lo spostamento non è avvenuto. In quel caso la vecchia cartella è intatta e resta quella in uso.</summary>
        public string? Errore { get; init; }

        public string VecchiaCartella { get; init; } = string.Empty;
        public string NuovaCartella { get; init; } = string.Empty;
        public int FileCopiati { get; init; }
        public long ByteCopiati { get; init; }

        /// <summary>Falso se la vecchia work non c'era o non si raggiungeva (es. un'unità scollegata): non è stato copiato né eliminato nulla.</summary>
        public bool VecchiaCartellaTrovata { get; init; }

        /// <summary>Vero se la vecchia cartella work non esiste più.</summary>
        public bool VecchiaCartellaEliminata { get; init; }

        /// <summary>Elementi rimasti nella vecchia cartella (in uso, modificati dopo la copia, ...), con il motivo.</summary>
        public IReadOnlyList<string> NonEliminati { get; init; } = [];
    }

    /// <summary>
    /// Sposta la cartella «work» di IMC Fiorenza in una nuova cartella base scelta dall'utente.
    ///
    /// <para>
    /// Sequenza: validazione → copia di ogni file con verifica SHA-256 → salvataggio del nuovo percorso → eliminazione della
    /// vecchia cartella. Se qualcosa fallisce <b>prima</b> del cambio di percorso, la copia parziale si rimuove e tutto resta
    /// com'era. La vecchia cartella si elimina solo dopo che ogni file è stato copiato e verificato, e solo se il suo nome è
    /// esattamente <c>work</c>: il Desktop o qualunque cartella superiore non si toccano mai.
    /// </para>
    /// </summary>
    public static class SpostamentoWork
    {
        private const string NomeCartella = CartellaWork.NomeCartella;

        /// <summary>La cartella in cui «work» non può finire (<see cref="Valida"/>).</summary>
        private const string CartellaDellAltroCantiere = "LOG & DUMP";

        /// <summary>Attributi copiati sui file e sulle cartelle di destinazione.</summary>
        private const FileAttributes AttributiCopiati =
            FileAttributes.ReadOnly | FileAttributes.Hidden | FileAttributes.System |
            FileAttributes.Archive | FileAttributes.NotContentIndexed;

        private static readonly EnumerationOptions TuttoRicorsivo = new()
        {
            RecurseSubdirectories = true,
            AttributesToSkip = 0, // anche i file nascosti e di sistema: altrimenti resterebbero indietro
            IgnoreInaccessible = false,
            ReturnSpecialDirectories = false
        };

        /// <summary>
        /// Controlla la nuova cartella base prima di chiedere conferma all'utente. Restituisce il
        /// messaggio da mostrare, oppure <see langword="null"/> se si può procedere.
        /// </summary>
        public static string? Valida(string cartellaBaseAttuale, string? nuovaBase)
        {
            if (string.IsNullOrWhiteSpace(nuovaBase))
                return "Indicare la cartella in cui creare «work».";

            string testo = PulisciInserimento(nuovaBase);
            if (testo.IndexOfAny(Path.GetInvalidPathChars()) >= 0 || testo.Contains('*') || testo.Contains('?'))
                return "Il percorso contiene caratteri non validi.";

            if (!Path.IsPathFullyQualified(testo))
                return "Indicare un percorso completo, ad esempio D:\\Dati.";

            string normalizzata;
            try
            {
                normalizzata = CartellaWork.Normalizza(testo);
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                return "Il percorso indicato non è valido.";
            }

            if (!Directory.Exists(normalizzata))
                return "La cartella indicata non esiste o non è raggiungibile.";

            if (CartellaWork.StessoPercorso(normalizzata, cartellaBaseAttuale))
                return "È già la cartella in uso.";

            string vecchia = Path.Combine(cartellaBaseAttuale, NomeCartella);
            string nuova = Path.Combine(normalizzata, NomeCartella);
            if (CartellaWork.StessoPercorso(nuova, vecchia) ||
                CartellaWork.ContenutoIn(nuova, vecchia) ||
                CartellaWork.ContenutoIn(vecchia, nuova))
            {
                return "La nuova posizione non può trovarsi dentro la cartella «work» attuale, né contenerla.";
            }

            // «work» è roba di questo PC, SharePoint è di tutti: lì dentro i colleghi si troverebbero LOG, DUMP e modelli, e togliendola sparirebbero a tutti.
            if (normalizzata.Split(Path.DirectorySeparatorChar).Contains(CartellaCondivisa.NomeRadice, StringComparer.OrdinalIgnoreCase) ||
                CartellaWork.StessoPercorso(normalizzata, CartellaCondivisa.Giunzione) || CartellaWork.ContenutoIn(normalizzata, CartellaCondivisa.Giunzione))
                return $"La cartella indicata è dentro «{CartellaCondivisa.NomeRadice}», che OneDrive tiene uguale a SharePoint: LOG, DUMP e documenti di work arriverebbero a tutti i colleghi. Sceglierne una solo di questo PC.";

            // Le due cartelle di lavoro non si mescolano: spostando LOG & DUMP, IMC AV Milano porterebbe via anche questa.
            if (normalizzata.Split(Path.DirectorySeparatorChar).Contains(CartellaDellAltroCantiere, StringComparer.OrdinalIgnoreCase))
                return "La cartella indicata è dentro LOG & DUMP, che è di IMC AV Milano. Sceglierne un'altra: i due cantieri restano separati.";

            return null;
        }

        /// <summary>Toglie spazi e virgolette di un percorso incollato da Esplora File ("Copia come percorso").</summary>
        public static string PulisciInserimento(string inserito) => inserito.Trim().Trim('"').Trim();

        /// <summary>
        /// Esegue lo spostamento. Non lancia eccezioni: ogni problema finisce nell'esito. Va chiamato
        /// fuori dal thread UI (copia e verifica leggono tutti i file).
        /// </summary>
        public static EsitoSpostamentoWork Esegui(CartellaWork cartella, string nuovaBase, IProgress<string>? avanzamento = null)
        {
            ArgumentNullException.ThrowIfNull(cartella);

            string vecchia = cartella.Percorso;
            string? errore = Valida(cartella.CartellaBase, nuovaBase);
            if (errore is not null)
                return new EsitoSpostamentoWork { Errore = errore, VecchiaCartella = vecchia };

            string baseNormalizzata = CartellaWork.Normalizza(PulisciInserimento(nuovaBase));
            string nuova = Path.Combine(baseNormalizzata, NomeCartella);

            CopiaVerificata copia;
            try
            {
                avanzamento?.Report("Preparazione dello spostamento...");
                copia = Copia(vecchia, nuova, avanzamento, cartella.Anomalia);
            }
            catch (Exception ex)
            {
                return new EsitoSpostamentoWork
                {
                    Errore = ex is SpostamentoWorkException ? ex.Message : $"Copia non riuscita: {ErroreDiFile.Spiega(ex)}.",
                    VecchiaCartella = vecchia,
                    NuovaCartella = nuova
                };
            }

            try
            {
                cartella.ImpostaCartellaBase(baseNormalizzata);
            }
            catch (Exception ex)
            {
                AnnullaCopia(copia);
                return new EsitoSpostamentoWork
                {
                    Errore = $"Impossibile salvare la nuova posizione: {ErroreDiFile.Spiega(ex, CartellaWork.NomeFileConfigurazione)}.",
                    VecchiaCartella = vecchia,
                    NuovaCartella = nuova
                };
            }

            // Da qui la nuova cartella è quella in uso.
            avanzamento?.Report("Eliminazione della vecchia cartella «work»...");
            IReadOnlyList<string> nonEliminati;
            try
            {
                nonEliminati = EliminaVecchiaCartella(vecchia, nuova, copia);
            }
            catch (Exception ex)
            {
                nonEliminati = [$"Vecchia cartella non eliminata: {(ex is InvalidOperationException ? ex.Message : ErroreDiFile.Spiega(ex))}"];
            }

            return new EsitoSpostamentoWork
            {
                Riuscita = true,
                VecchiaCartella = vecchia,
                NuovaCartella = nuova,
                FileCopiati = copia.File.Count,
                ByteCopiati = copia.File.Sum(f => f.Lunghezza),
                VecchiaCartellaTrovata = copia.OrigineTrovata,
                VecchiaCartellaEliminata = !Directory.Exists(vecchia),
                NonEliminati = nonEliminati
            };
        }

        // ── Copia verificata ──────────────────────────────────────────────────────────

        /// <summary>Un file copiato e verificato, con lo stato dell'originale al momento della copia.</summary>
        internal sealed record FileCopiato(string Relativo, long Lunghezza, DateTime UltimaScritturaUtc);

        /// <summary>Che cosa è stato copiato, e che cosa è stato creato (per poterlo annullare).</summary>
        internal sealed class CopiaVerificata
        {
            public List<FileCopiato> File { get; } = [];
            public List<string> CartelleRelative { get; } = [];
            public List<string> FileCreati { get; } = [];
            public List<string> CartelleCreate { get; } = [];

            /// <summary>Falso se la vecchia cartella non c'era: niente da copiare.</summary>
            public bool OrigineTrovata { get; init; }

            /// <summary>Dove finisce ciò che non cambia l'esito ma non deve sparire: un file provvisorio rimasto, una cartella non tolta.</summary>
            public Action<string, Exception?> Anomalia { get; init; } = (_, _) => { };
        }

        /// <summary>
        /// Prefisso dei file della copia in corso. Ogni file viene scritto con un nome temporaneo e
        /// rinominato solo dopo la verifica: uno spostamento interrotto (PC spento, programma chiuso)
        /// non lascia mai un file a metà con il nome vero, e al tentativo successivo i temporanei
        /// rimasti vengono riconosciuti e rimossi.
        /// </summary>
        internal const string PrefissoTemporaneo = ".iscot-copia-";

        private const string PrefissoProvaScrittura = ".iscot-prova-scrittura-";

        internal static CopiaVerificata Copia(string origine, string destinazione, IProgress<string>? avanzamento, Action<string, Exception?>? anomalia = null)
        {
            var radice = new DirectoryInfo(origine);
            var risultato = new CopiaVerificata { Anomalia = anomalia ?? ((_, _) => { }), OrigineTrovata = radice.Exists };

            // 1. Elenco completo, prima di scrivere qualunque cosa. Se la vecchia cartella non esiste
            // (mai creata, unità scollegata) non c'è nulla da copiare, ma la nuova va comunque creata
            // e provata in scrittura.
            var cartelle = new List<DirectoryInfo>();
            var file = new List<FileInfo>();
            var voci = radice.Exists ? radice.EnumerateFileSystemInfos("*", TuttoRicorsivo) : [];
            foreach (var voce in voci)
            {
                // Solo i veri collegamenti (giunzioni, link simbolici): l'enumerazione di .NET li
                // segue, quindi si copierebbe e poi si eliminerebbe il contenuto di una cartella che sta
                // altrove. Non basta l'attributo "reparse point": lo hanno anche i segnaposto di
                // OneDrive, che sono file normali da copiare.
                if (voce.Attributes.HasFlag(FileAttributes.ReparsePoint) && voce.LinkTarget is not null)
                {
                    throw new SpostamentoWorkException(
                        $"\"{Relativo(radice.FullName, voce.FullName)}\" è un collegamento (giunzione o link simbolico): " +
                        "lo spostamento automatico non lo gestisce. Spostarlo a mano e riprovare. Nessun file è stato toccato.");
                }

                if (voce is DirectoryInfo cartella) cartelle.Add(cartella);
                else if (voce is FileInfo f) file.Add(f);
            }

            // 2. File aperti in scrittura da un altro programma (es. un report aperto in Excel): ci si
            // ferma subito. Copiandoli, l'utente continuerebbe a salvare nella vecchia cartella.
            ControllaFileInUso(radice.FullName, file);

            // 3. Nessuna sovrascrittura. Se la nuova «work» esiste già, i nomi in comune sono
            // ammessi solo se il contenuto è identico (tipicamente: uno spostamento interrotto e ripreso).
            var giaPresenti = new Dictionary<string, FileCopiato>(StringComparer.OrdinalIgnoreCase);
            if (Directory.Exists(destinazione))
            {
                RimuoviTemporaneiPrecedenti(destinazione, risultato.Anomalia);

                var conflitti = new List<string>();
                foreach (var f in file)
                {
                    string relativo = Relativo(radice.FullName, f.FullName);
                    string arrivo = Path.Combine(destinazione, relativo);
                    if (System.IO.File.Exists(arrivo))
                    {
                        var identico = GiaPresenteIdentico(f, arrivo, relativo);
                        if (identico is not null) giaPresenti[relativo] = identico;
                        else conflitti.Add(relativo);
                    }
                    else if (Directory.Exists(arrivo))
                    {
                        conflitti.Add(relativo);
                    }
                }

                foreach (var c in cartelle)
                {
                    string relativo = Relativo(radice.FullName, c.FullName);
                    if (System.IO.File.Exists(Path.Combine(destinazione, relativo)))
                        conflitti.Add(relativo);
                }

                if (conflitti.Count > 0)
                {
                    throw new SpostamentoWorkException(
                        "Nella nuova posizione esiste già una cartella «work» con elementi dagli stessi nomi ma contenuto diverso:\n" +
                        Elenco(conflitti, 10) + "\n\nNessun file è stato spostato.");
                }
            }

            // 4. Spazio libero (non determinabile su percorsi di rete: in quel caso si prosegue).
            long totale = file
                .Where(f => !giaPresenti.ContainsKey(Relativo(radice.FullName, f.FullName)))
                .Sum(f => f.Length);
            ControllaSpazio(destinazione, totale);

            var progresso = new Avanzamento(avanzamento, totale, file.Count);
            try
            {
                // 5. Destinazione e prova di scrittura.
                CreaCartella(destinazione, risultato);
                string prova = Path.Combine(destinazione, $"{PrefissoProvaScrittura}{Guid.NewGuid():N}.tmp");
                System.IO.File.WriteAllBytes(prova, [0]);
                System.IO.File.Delete(prova);

                foreach (var cartella in cartelle)
                {
                    string relativo = Relativo(radice.FullName, cartella.FullName);
                    risultato.CartelleRelative.Add(relativo);
                    CreaCartella(Path.Combine(destinazione, relativo), risultato);
                }

                // 6. File: copia con hash dell'originale, poi rilettura e confronto della copia.
                for (int i = 0; i < file.Count; i++)
                {
                    var originale = file[i];
                    string relativo = Relativo(radice.FullName, originale.FullName);
                    if (giaPresenti.TryGetValue(relativo, out var identico))
                    {
                        risultato.File.Add(identico);
                        continue;
                    }

                    progresso.InizioFile(i + 1, originale.Name);
                    risultato.File.Add(CopiaFile(originale, Path.Combine(destinazione, relativo), relativo, risultato, progresso));
                }

                // 7. Date e attributi delle cartelle, dalla più profonda: copiare i file le aveva
                // aggiornate.
                foreach (var cartella in cartelle.OrderByDescending(c => c.FullName.Length))
                {
                    string copiata = Path.Combine(destinazione, Relativo(radice.FullName, cartella.FullName));
                    Directory.SetCreationTimeUtc(copiata, cartella.CreationTimeUtc);
                    Directory.SetLastWriteTimeUtc(copiata, cartella.LastWriteTimeUtc);
                    var attributi = cartella.Attributes & AttributiCopiati & ~FileAttributes.ReadOnly;
                    if (attributi != 0)
                        System.IO.File.SetAttributes(copiata, attributi);
                }
            }
            catch (Exception ex)
            {
                AnnullaCopia(risultato);
                if (ex is SpostamentoWorkException) throw;
                // I nomi provvisori della copia non dicono nulla al tecnico: è la nuova «work» che non si lascia scrivere.
                string? nome = ex.Message.Contains(PrefissoTemporaneo) || ex.Message.Contains(PrefissoProvaScrittura) ? NomeCartella : null;
                throw new SpostamentoWorkException(
                    $"Copia non riuscita: {ErroreDiFile.Spiega(ex, nome)}.\n\nLa copia parziale è stata rimossa e la cartella originale non è stata toccata.", ex);
            }

            return risultato;
        }

        private static FileCopiato CopiaFile(FileInfo originale, string destinazione, string relativo, CopiaVerificata risultato, Avanzamento progresso)
        {
            originale.Refresh();
            long lunghezzaPrima = originale.Length;
            DateTime scritturaPrima = originale.LastWriteTimeUtc;

            string temporaneo = Path.Combine(Path.GetDirectoryName(destinazione)!, $"{PrefissoTemporaneo}{Guid.NewGuid():N}.tmp");

            byte[] hashOriginale;
            long letti = 0;
            byte[] buffer = ArrayPool<byte>.Shared.Rent(1 << 16);
            try
            {
                // Lettura non bloccante (come Zip e invio): chi ha il file aperto non viene disturbato.
                using var input = new FileStream(originale.FullName, FileMode.Open, FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete, 1 << 16, FileOptions.SequentialScan);
                using var output = new FileStream(temporaneo, FileMode.CreateNew, FileAccess.Write,
                    FileShare.None, 1 << 16, FileOptions.SequentialScan);
                risultato.FileCreati.Add(temporaneo);

                using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                int n;
                while ((n = input.Read(buffer, 0, buffer.Length)) > 0)
                {
                    hash.AppendData(buffer, 0, n);
                    output.Write(buffer, 0, n);
                    letti += n;
                    progresso.Byte(n);
                }
                output.Flush(flushToDisk: true);
                hashOriginale = hash.GetHashAndReset();
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }

            // Se l'originale è cambiato durante la lettura (un programma lo sta ancora scrivendo), la
            // copia non è affidabile: meglio fermarsi che eliminare poi una versione più recente.
            originale.Refresh();
            if (letti != lunghezzaPrima || originale.Length != lunghezzaPrima || originale.LastWriteTimeUtc != scritturaPrima)
            {
                throw new SpostamentoWorkException(
                    $"\"{relativo}\" è stato modificato durante la copia (probabilmente è ancora in uso da un altro programma). " +
                    "Chiudere il programma che lo usa e riprovare. Nessun file è stato spostato.");
            }

            if (!CalcolaHash(temporaneo, FileShare.Read).AsSpan().SequenceEqual(hashOriginale))
            {
                throw new SpostamentoWorkException(
                    $"Verifica non riuscita per \"{relativo}\": la copia non coincide con l'originale. Nessun file è stato spostato.");
            }

            System.IO.File.SetCreationTimeUtc(temporaneo, originale.CreationTimeUtc);
            System.IO.File.SetLastWriteTimeUtc(temporaneo, scritturaPrima);
            var attributi = originale.Attributes & AttributiCopiati;
            if (attributi != 0)
                System.IO.File.SetAttributes(temporaneo, attributi);

            // Nome definitivo solo a copia verificata; overwrite: false, mai sopra un file comparso nel frattempo.
            System.IO.File.Move(temporaneo, destinazione, overwrite: false);
            risultato.FileCreati.Add(destinazione);

            return new FileCopiato(relativo, lunghezzaPrima, scritturaPrima);
        }

        /// <summary>
        /// Un file con lo stesso nome già presente nella nuova cartella: accettato solo se ha lo stesso
        /// contenuto (stessa lunghezza e stessa impronta SHA-256) dell'originale. In quel caso non viene
        /// ricopiato, e l'originale può essere eliminato come se lo fosse stato.
        /// </summary>
        private static FileCopiato? GiaPresenteIdentico(FileInfo originale, string arrivo, string relativo)
        {
            originale.Refresh();
            long lunghezza = originale.Length;
            DateTime scrittura = originale.LastWriteTimeUtc;

            if (new FileInfo(arrivo).Length != lunghezza)
                return null;

            byte[] hashOriginale = CalcolaHash(originale.FullName, FileShare.ReadWrite | FileShare.Delete);
            byte[] hashArrivo = CalcolaHash(arrivo, FileShare.Read);

            originale.Refresh();
            if (originale.Length != lunghezza || originale.LastWriteTimeUtc != scrittura)
                return null;

            return hashOriginale.AsSpan().SequenceEqual(hashArrivo) ? new FileCopiato(relativo, lunghezza, scrittura) : null;
        }

        /// <summary>
        /// Prova ad aprire ogni file negando agli altri la scrittura: fallisce solo se un altro
        /// programma lo tiene aperto in scrittura (o in esclusiva). Non legge nulla e lo richiude subito.
        /// </summary>
        private static void ControllaFileInUso(string radice, List<FileInfo> file)
        {
            var inUso = new List<string>();
            foreach (var f in file)
            {
                try
                {
                    using var _ = new FileStream(f.FullName, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 1, FileOptions.None);
                }
                catch (IOException ex) when (FileOperationRetry.IsSharingViolation(ex))
                {
                    inUso.Add(Relativo(radice, f.FullName));
                }
            }

            if (inUso.Count > 0)
            {
                throw new SpostamentoWorkException(
                    "Questi file sono aperti in un altro programma (ad esempio un report aperto in Excel):\n" +
                    Elenco(inUso, 10) + "\n\nChiudili e riprova. Nessun file è stato spostato.");
            }
        }

        /// <summary>Rimuove i temporanei lasciati nella destinazione da uno spostamento interrotto (solo i propri, riconosciuti dal nome).</summary>
        private static void RimuoviTemporaneiPrecedenti(string destinazione, Action<string, Exception?> anomalia)
        {
            foreach (string file in Directory.EnumerateFiles(destinazione, ".iscot-*.tmp", TuttoRicorsivo))
            {
                string nome = Path.GetFileName(file);
                if (!nome.StartsWith(PrefissoTemporaneo, StringComparison.Ordinal) &&
                    !nome.StartsWith(PrefissoProvaScrittura, StringComparison.Ordinal))
                    continue;

                try
                {
                    System.IO.File.SetAttributes(file, FileAttributes.Normal);
                    System.IO.File.Delete(file);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    anomalia($"IMC Fiorenza, spostamento di work: file provvisorio non rimosso ({file})", ex);
                }
            }
        }

        private static byte[] CalcolaHash(string percorso, FileShare condivisione)
        {
            using var flusso = new FileStream(percorso, FileMode.Open, FileAccess.Read, condivisione, 1 << 16, FileOptions.SequentialScan);
            return SHA256.HashData(flusso);
        }

        /// <summary>
        /// Messaggi di avanzamento con percentuale sui byte, al massimo uno ogni 200 ms: con migliaia
        /// di file piccoli un messaggio per file intaserebbe il thread UI.
        /// </summary>
        private sealed class Avanzamento(IProgress<string>? destinatario, long byteTotali, int fileTotali)
        {
            private readonly System.Diagnostics.Stopwatch _orologio = System.Diagnostics.Stopwatch.StartNew();
            private long _ultimoMs = long.MinValue / 2;
            private long _byteFatti;
            private int _indice;
            private string _nome = string.Empty;

            public void InizioFile(int indice, string nome)
            {
                _indice = indice;
                _nome = nome;
                Segnala();
            }

            public void Byte(int quanti)
            {
                _byteFatti += quanti;
                Segnala();
            }

            private void Segnala()
            {
                if (destinatario is null) return;
                long adesso = _orologio.ElapsedMilliseconds;
                if (adesso - _ultimoMs < 200) return;
                _ultimoMs = adesso;

                int percentuale = byteTotali > 0 ? (int)Math.Min(100, _byteFatti * 100 / byteTotali) : 100;
                destinatario.Report($"Copia e verifica {_indice} di {fileTotali} ({percentuale}%): {_nome}");
            }
        }

        private static void CreaCartella(string percorso, CopiaVerificata risultato)
        {
            if (Directory.Exists(percorso)) return;
            Directory.CreateDirectory(percorso);
            risultato.CartelleCreate.Add(percorso);
        }

        private static void ControllaSpazio(string destinazione, long necessari)
        {
            long disponibili;
            try
            {
                string? radice = Path.GetPathRoot(destinazione);
                if (string.IsNullOrEmpty(radice) || radice.StartsWith(@"\\", StringComparison.Ordinal)) return;
                disponibili = new DriveInfo(radice).AvailableFreeSpace;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                return;
            }

            // Margine di 50 MB: un disco pieno a fine copia renderebbe instabile tutto il PC.
            if (disponibili < necessari + 50L * 1024 * 1024)
            {
                throw new SpostamentoWorkException(
                    $"Spazio insufficiente nella nuova posizione: servono {FormattaByte(necessari)}, " +
                    $"disponibili {FormattaByte(disponibili)}. Nessun file è stato spostato.");
            }
        }

        /// <summary>Rimuove solo ciò che la copia ha creato (file e cartelle), mai altro.</summary>
        internal static void AnnullaCopia(CopiaVerificata copia)
        {
            foreach (string file in Enumerable.Reverse(copia.FileCreati))
            {
                try
                {
                    if (!System.IO.File.Exists(file)) continue;
                    System.IO.File.SetAttributes(file, FileAttributes.Normal);
                    System.IO.File.Delete(file);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    copia.Anomalia($"IMC Fiorenza, spostamento di work annullato: copia non rimossa ({file})", ex);
                }
            }

            foreach (string cartella in copia.CartelleCreate.OrderByDescending(c => c.Length))
            {
                try
                {
                    if (Directory.Exists(cartella) && !Directory.EnumerateFileSystemEntries(cartella).Any())
                    {
                        System.IO.File.SetAttributes(cartella, FileAttributes.Normal);
                        Directory.Delete(cartella, recursive: false);
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    copia.Anomalia($"IMC Fiorenza, spostamento di work annullato: cartella non rimossa ({cartella})", ex);
                }
            }
        }

        // ── Eliminazione della vecchia cartella ───────────────────────────────────────

        /// <summary>
        /// Elimina la vecchia «work». Solo i file copiati e verificati, e solo se nel frattempo
        /// non sono cambiati; poi le cartelle rimaste vuote; per ultima la cartella stessa. Ciò che non
        /// si può eliminare (file aperto in un altro programma, file nuovo comparso durante lo
        /// spostamento) resta al suo posto e viene restituito con il motivo.
        /// </summary>
        /// <exception cref="InvalidOperationException">Il percorso non è una cartella "work" eliminabile in sicurezza.</exception>
        internal static IReadOnlyList<string> EliminaVecchiaCartella(string vecchia, string nuova, CopiaVerificata copia)
        {
            string percorso = CartellaWork.Normalizza(vecchia);
            VerificaEliminabile(percorso, nuova);

            if (!Directory.Exists(percorso))
                return [];

            var problemi = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            foreach (var copiato in copia.File)
            {
                string file = Path.Combine(percorso, copiato.Relativo);
                var info = new FileInfo(file);
                if (!info.Exists) continue;

                if (info.Length != copiato.Lunghezza || info.LastWriteTimeUtc != copiato.UltimaScritturaUtc)
                {
                    problemi[copiato.Relativo] = "modificato dopo la copia: la nuova cartella ne contiene la versione precedente";
                    continue;
                }

                try
                {
                    ConRiprova(() =>
                    {
                        if (info.Attributes.HasFlag(FileAttributes.ReadOnly))
                            info.Attributes &= ~FileAttributes.ReadOnly;
                        info.Delete();
                    });
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    problemi[copiato.Relativo] = "in uso in un altro programma, o protetto";
                }
            }

            foreach (string relativo in copia.CartelleRelative.OrderByDescending(r => r.Length))
                EliminaSeVuota(Path.Combine(percorso, relativo), copia.Anomalia);
            EliminaSeVuota(percorso, copia.Anomalia);

            if (!Directory.Exists(percorso))
                return [];

            // Ciò che è rimasto: i file con un problema noto, più quelli comparsi dopo la copia.
            var rimasti = new List<string>();
            foreach (string file in Directory.EnumerateFiles(percorso, "*", TuttoRicorsivo))
            {
                string relativo = Relativo(percorso, file);
                rimasti.Add(problemi.TryGetValue(relativo, out string? motivo)
                    ? $"{relativo}: {motivo}"
                    : $"{relativo}: comparso durante lo spostamento, non copiato");
            }

            if (rimasti.Count == 0)
                rimasti.Add("La cartella non è stata eliminata: forse è aperta in Esplora File o in un altro programma.");

            return rimasti;
        }

        /// <summary>
        /// Garanzia contro l'eliminazione della cartella sbagliata: il nome deve essere esattamente
        /// "work", non una radice di unità, e non deve contenere la nuova cartella né esserne contenuta.
        /// </summary>
        internal static void VerificaEliminabile(string percorso, string nuova)
        {
            string normalizzato = CartellaWork.Normalizza(percorso);

            if (!string.Equals(Path.GetFileName(normalizzato), NomeCartella, StringComparison.Ordinal))
                throw new InvalidOperationException($"Eliminazione rifiutata: \"{normalizzato}\" non è una cartella \"{NomeCartella}\".");

            if (string.Equals(Path.GetPathRoot(normalizzato), normalizzato, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Eliminazione rifiutata: il percorso è la radice di un'unità.");

            if (CartellaWork.StessoPercorso(normalizzato, nuova) ||
                CartellaWork.ContenutoIn(nuova, normalizzato) ||
                CartellaWork.ContenutoIn(normalizzato, nuova))
            {
                throw new InvalidOperationException("Eliminazione rifiutata: la vecchia e la nuova cartella «work» si sovrappongono.");
            }
        }

        private static void EliminaSeVuota(string cartella, Action<string, Exception?> anomalia)
        {
            try
            {
                if (!Directory.Exists(cartella) || Directory.EnumerateFileSystemEntries(cartella).Any()) return;
                ConRiprova(() =>
                {
                    System.IO.File.SetAttributes(cartella, FileAttributes.Normal);
                    Directory.Delete(cartella, recursive: false);
                });
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                anomalia($"IMC Fiorenza, spostamento di work: vecchia cartella non eliminata ({cartella})", ex);
            }
        }

        /// <summary>
        /// Tre tentativi sulle violazioni di condivisione: antivirus, indicizzatore e anteprime di
        /// Esplora File agganciano i file per qualche centinaio di millisecondi.
        /// </summary>
        private static void ConRiprova(Action azione)
        {
            for (int tentativo = 1; ; tentativo++)
            {
                try
                {
                    azione();
                    return;
                }
                catch (IOException ex) when (FileOperationRetry.IsSharingViolation(ex) && tentativo < 3)
                {
                    Thread.Sleep(250 * tentativo);
                }
            }
        }

        // ── Utilità ───────────────────────────────────────────────────────────────────

        private static string Relativo(string radice, string percorso) => Path.GetRelativePath(radice, percorso);

        private static string Elenco(IReadOnlyList<string> voci, int massimo)
        {
            string elenco = string.Join("\n", voci.Take(massimo).Select(v => "• " + v));
            return voci.Count > massimo ? $"{elenco}\n… e altri {voci.Count - massimo}" : elenco;
        }

        public static string FormattaByte(long byteTotali) => byteTotali switch
        {
            < 1024 => $"{byteTotali} byte",
            < 1024L * 1024 => $"{byteTotali / 1024.0:0.#} KB",
            < 1024L * 1024 * 1024 => $"{byteTotali / (1024.0 * 1024):0.#} MB",
            _ => $"{byteTotali / (1024.0 * 1024 * 1024):0.##} GB"
        };
    }

    /// <summary>Errore di spostamento con un messaggio già pronto per l'utente.</summary>
    public sealed class SpostamentoWorkException : Exception
    {
        public SpostamentoWorkException(string message) : base(message) { }
        public SpostamentoWorkException(string message, Exception inner) : base(message, inner) { }
    }
}
