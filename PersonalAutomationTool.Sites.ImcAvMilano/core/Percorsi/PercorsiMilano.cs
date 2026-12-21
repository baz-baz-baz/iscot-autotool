using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using PersonalAutomationTool.Shell.Infrastruttura;

namespace PersonalAutomationTool.Sites.ImcAvMilano.Core.Percorsi
{
    /// <summary>
    /// Dove vivono i file di IMC AV Milano (AUDIT_SITI.md §7.6): tutti nella cartella del sito,
    /// <c>%LOCALAPPDATA%\iscot-autotool\sites\imc_av_milano\</c>, che la shell assegna al sito. Configurazioni e registri
    /// alla sua radice, i database in <c>database\</c>, i file di lavoro in <c>temp\</c>. Nessun altro sito legge o
    /// scrive qui, e Milano non conosce la cartella di nessun altro.
    ///
    /// <para>
    /// <b>File rimasti alla radice.</b> Se la migrazione di un file dalla vecchia radice della cartella dati non riesce
    /// (<see cref="Migrazione.MigrazioneMilano"/>), per quella sessione Milano continua a usare l'originale dove si trova:
    /// meglio un file ancora alla radice che una configurazione vuota. Al prossimo avvio la migrazione ci riprova.
    /// </para>
    ///
    /// <para>Thread-safe: i percorsi si ricalcolano a ogni chiamata dalla cartella dati della shell.</para>
    /// </summary>
    public static class PercorsiMilano
    {
        /// <summary>La sottocartella dei database: <c>train_software.db</c>, <c>emails.db</c> e i loro backup.</summary>
        public const string NomeCartellaDatabase = "database";

        /// <summary>La sottocartella dei file di lavoro (copie temporanee del Report Interventi, tabulato scaricato…).</summary>
        public const string NomeCartellaTemp = "temp";

        // Chiave: percorso relativo alla cartella del sito (es. "destinatari.json", "database\emails.db").
        // Valore: il percorso completo dell'originale che resta in uso per questa sessione.
        private static readonly ConcurrentDictionary<string, string> _rimastiInRadice = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>La cartella del sito. Non la crea: per scriverci usa <see cref="AssicuraCartella"/> o un metodo *File.</summary>
        public static string Cartella => CartellaDati.CartellaSito(SitoImcAvMilano.Id);

        /// <summary>La cartella dei database, creata se manca.</summary>
        public static string DatabaseFolder => Assicura(Path.Combine(Cartella, NomeCartellaDatabase));

        /// <summary>La cartella dei file di lavoro, creata se manca.</summary>
        public static string TempFolder => Assicura(Path.Combine(Cartella, NomeCartellaTemp));

        /// <summary>I file che per questa sessione restano alla vecchia radice, con il loro percorso relativo al sito.</summary>
        public static IReadOnlyDictionary<string, string> FileRimastiInRadice => _rimastiInRadice;

        /// <summary>
        /// Un file di configurazione o di registro del sito, es. <c>destinatari.json</c>. Crea la cartella del sito se manca.
        /// </summary>
        /// <exception cref="ArgumentException">Se <paramref name="nomeFile"/> non è un nome di file semplice.</exception>
        public static string DataFile(string nomeFile)
        {
            VerificaNomeSemplice(nomeFile);
            if (_rimastiInRadice.TryGetValue(nomeFile, out string? originale)) return originale;
            return Path.Combine(AssicuraCartella(), nomeFile);
        }

        /// <summary>Un database del sito, es. <c>train_software.db</c>, in <see cref="NomeCartellaDatabase"/>.</summary>
        /// <exception cref="ArgumentException">Se <paramref name="nomeFile"/> non è un nome di file semplice.</exception>
        public static string DatabaseFile(string nomeFile)
        {
            VerificaNomeSemplice(nomeFile);
            if (_rimastiInRadice.TryGetValue(Path.Combine(NomeCartellaDatabase, nomeFile), out string? originale)) return originale;
            return Path.Combine(DatabaseFolder, nomeFile);
        }

        /// <summary>Un file di lavoro in <see cref="NomeCartellaTemp"/>.</summary>
        /// <exception cref="ArgumentException">Se <paramref name="nomeFile"/> non è un nome di file semplice.</exception>
        public static string TempFile(string nomeFile)
        {
            VerificaNomeSemplice(nomeFile);
            return Path.Combine(TempFolder, nomeFile);
        }

        /// <summary>Crea la cartella del sito se manca e la restituisce. Un errore di disco emerge alla lettura o scrittura che segue.</summary>
        public static string AssicuraCartella() => Assicura(Cartella);

        /// <summary>
        /// Dalla migrazione: i file che non si sono potuti copiare nella cartella del sito e restano in uso dove sono, per
        /// questa sessione. Sostituisce l'elenco precedente.
        /// </summary>
        /// <param name="rimasti">Percorso relativo al sito (es. <c>database\emails.db</c>) → percorso completo dell'originale.</param>
        internal static void ImpostaRimastiInRadice(IEnumerable<KeyValuePair<string, string>> rimasti)
        {
            ArgumentNullException.ThrowIfNull(rimasti);
            _rimastiInRadice.Clear();
            foreach (var (relativo, originale) in rimasti)
            {
                if (!Path.IsPathFullyQualified(originale))
                    throw new ArgumentException($"Il percorso dell'originale di '{relativo}' non è completo.", nameof(rimasti));
                _rimastiInRadice[relativo] = originale;
            }
        }

        /// <summary>
        /// Per i test: nessun file alla radice. Non va chiamato alla disattivazione del sito: la migrazione gira una volta
        /// all'avvio, e il suo elenco vale per tutta la sessione, anche tornando su Milano da un altro sito.
        /// </summary>
        internal static void AzzeraPerTest() => _rimastiInRadice.Clear();

        // CreateDirectory su una cartella che esiste costa un solo controllo: niente cache, che resterebbe vera anche
        // dopo che qualcuno ha cancellato la cartella.
        private static string Assicura(string cartella)
        {
            try
            {
                Directory.CreateDirectory(cartella);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // La lettura o la scrittura che segue fallirà con il suo errore, gestito da chi la fa.
                System.Diagnostics.Debug.WriteLine($"Cartella di IMC AV Milano non creata '{cartella}': {ex.Message}");
            }
            return cartella;
        }

        private static void VerificaNomeSemplice(string nomeFile)
        {
            if (string.IsNullOrWhiteSpace(nomeFile) || nomeFile != Path.GetFileName(nomeFile) || nomeFile is "." or "..")
                throw new ArgumentException($"'{nomeFile}' non è un nome di file semplice.", nameof(nomeFile));
        }
    }
}
