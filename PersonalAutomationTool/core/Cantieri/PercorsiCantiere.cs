using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;

namespace PersonalAutomationTool.Core.Cantieri
{
    /// <summary>
    /// Dove vivono i file locali di <b>un</b> cantiere: <c>%LOCALAPPDATA%\iscot-autotool\sites\&lt;id&gt;\</c>
    /// (DESIGN_CANTIERI.md §7.2). Configurazioni, credenziali di rete cifrate, registri: tutto ciò che non è un database
    /// e non è globale di processo passa da qui, mai da <see cref="AppPaths.DataFile"/>.
    ///
    /// <para>
    /// <b>File rimasti alla radice.</b> La migrazione di Milano (<see cref="MigrazioneCantieri"/>) copia i file della
    /// vecchia cartella dati in quella del cantiere. Se un file non si è potuto copiare, per questa sessione quel solo
    /// file continua a essere letto e scritto dove era prima, alla radice: il programma non ricrea un default al posto
    /// dei dati veri (per esempio <c>destinatari.json</c> compilato a mano). Al prossimo avvio la copia si ritenta.
    /// </para>
    /// </summary>
    public sealed class PercorsiCantiere
    {
        /// <summary>Sottocartella della cartella dati che contiene le cartelle dei cantieri.</summary>
        public const string NomeCartellaCantieri = "sites";

        private readonly HashSet<string> _rimastiInRadice;
        private volatile bool _cartellaPronta;

        /// <param name="radiceDati">La cartella dati, <c>%LOCALAPPDATA%\iscot-autotool</c> (nei test una temporanea).</param>
        /// <param name="id">Il cantiere.</param>
        /// <param name="fileRimastiInRadice">Nomi dei file che la migrazione non ha copiato in questa sessione.</param>
        public PercorsiCantiere(string radiceDati, SiteId id, IEnumerable<string>? fileRimastiInRadice = null)
        {
            if (string.IsNullOrWhiteSpace(radiceDati) || !Path.IsPathFullyQualified(radiceDati))
                throw new ArgumentException("La cartella dati deve essere un percorso completo.", nameof(radiceDati));
            if (id.IsVuoto)
                throw new ArgumentException("Cantiere non indicato.", nameof(id));

            RadiceDati = radiceDati;
            Id = id;
            Cartella = CartellaDi(radiceDati, id);
            _rimastiInRadice = new HashSet<string>(fileRimastiInRadice ?? [], StringComparer.OrdinalIgnoreCase);
        }

        public SiteId Id { get; }

        public string RadiceDati { get; }

        /// <summary>La cartella del cantiere. Non viene creata finché qualcuno non chiede un file (<see cref="DataFile"/>).</summary>
        public string Cartella { get; }

        /// <summary>I file che in questa sessione restano alla radice perché la migrazione non li ha copiati.</summary>
        public IReadOnlyCollection<string> FileRimastiInRadice => _rimastiInRadice;

        /// <summary>
        /// Percorso completo di un file del cantiere, creando la cartella del cantiere se manca (chi chiede un percorso di
        /// solito sta per scriverci). <paramref name="nomeFile"/> è un nome semplice, mai un percorso.
        /// </summary>
        public string DataFile(string nomeFile)
        {
            if (string.IsNullOrWhiteSpace(nomeFile) || nomeFile != Path.GetFileName(nomeFile) || nomeFile is "." or "..")
                throw new ArgumentException($"'{nomeFile}' non è un nome di file semplice.", nameof(nomeFile));

            if (_rimastiInRadice.Contains(nomeFile))
                return Path.Combine(RadiceDati, nomeFile);

            AssicuraCartella();
            return Path.Combine(Cartella, nomeFile);
        }

        /// <summary>Crea la cartella del cantiere se manca e la restituisce. Un fallimento resta all'operazione successiva.</summary>
        public string AssicuraCartella()
        {
            if (_cartellaPronta) return Cartella;

            try
            {
                Directory.CreateDirectory(Cartella);
                _cartellaPronta = true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // La lettura o la scrittura che segue fallirà con il suo errore, gestito da chi la fa.
                System.Diagnostics.Debug.WriteLine($"Cartella del cantiere '{Id}' non creata: {ex.Message}");
            }

            return Cartella;
        }

        /// <summary><c>&lt;radice&gt;\sites\&lt;id&gt;</c>, senza toccare il disco.</summary>
        public static string CartellaDi(string radiceDati, SiteId id) => Path.Combine(radiceDati, NomeCartellaCantieri, id.Valore);

        // ── Percorsi dell'applicazione ───────────────────────────────────────────

        private static readonly ConcurrentDictionary<SiteId, string[]> _rimastiPerCantiere = new();
        private static readonly ConcurrentDictionary<(string Radice, SiteId Id), PercorsiCantiere> _istanze = new();

        /// <summary>
        /// I percorsi di <paramref name="id"/> nella cartella dati dell'applicazione (<see cref="AppPaths.DataFolder"/>).
        /// Prima di <see cref="AppPaths.Initialize"/> — solo nei test e in fase di design — usa la cartella dati
        /// predefinita, che nei test è quella temporanea: mai un percorso relativo accanto all'eseguibile.
        /// </summary>
        public static PercorsiCantiere Di(SiteId id)
        {
            string radice = string.IsNullOrEmpty(AppPaths.DataFolder) ? AppPaths.CartellaDatiPredefinita : AppPaths.DataFolder;
            return _istanze.GetOrAdd((radice, id), static chiave =>
                new PercorsiCantiere(chiave.Radice, chiave.Id, _rimastiPerCantiere.TryGetValue(chiave.Id, out var rimasti) ? rimasti : null));
        }

        /// <summary>I percorsi di IMC AV Milano nella cartella dati dell'applicazione.</summary>
        public static PercorsiCantiere Milano => Di(SiteId.Milano);

        /// <summary>I percorsi di IMC Fiorenza nella cartella dati dell'applicazione.</summary>
        public static PercorsiCantiere Fiorenza => Di(SiteId.Fiorenza);

        /// <summary>
        /// Dopo la migrazione dell'avvio: i file di <paramref name="id"/> che restano alla radice per questa sessione.
        /// Da chiamare prima che qualunque modulo chieda un percorso del cantiere.
        /// </summary>
        internal static void ImpostaRimastiInRadice(SiteId id, IEnumerable<string> nomiFile)
        {
            _rimastiPerCantiere[id] = [.. nomiFile];
            foreach (var chiave in _istanze.Keys)
            {
                if (chiave.Id == id) _istanze.TryRemove(chiave, out _);
            }
        }
    }
}
