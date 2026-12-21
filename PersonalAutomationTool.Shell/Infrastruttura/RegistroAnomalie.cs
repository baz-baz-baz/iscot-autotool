using System;
using System.IO;

namespace PersonalAutomationTool.Shell.Infrastruttura
{
    /// <summary>
    /// Il registro delle anomalie di un sito: <c>sites\&lt;id&gt;\logs\anomalie.log</c> (AUDIT_SITI.md §8, Z4). Le voci hanno
    /// lo stesso formato di <c>crash.log</c> (<see cref="CrashReporter"/>) e ruotano in <c>anomalie.old.log</c> oltre 1 MB.
    ///
    /// <para>
    /// <b>Che cosa va dove.</b> Qui le anomalie gestite e le tracce diagnostiche del codice di un sito, mentre il sito è
    /// attivo. In <c>crash.log</c> della radice restano i crash del processo, ciò che succede prima che un sito sia attivo
    /// (la migrazione all'avvio) e le anomalie della shell. Così i problemi di un cantiere non si mescolano con quelli
    /// dell'altro.
    /// </para>
    ///
    /// <para>
    /// Uno per attivazione, creato dal sito sulla propria cartella: due siti non scrivono mai lo stesso file. La cartella
    /// <c>logs</c> nasce con la prima voce. Se il file non è scrivibile la voce va in <c>crash.log</c>, con il percorso che
    /// non ha funzionato: un'anomalia non si perde. Thread-safe; non lancia mai.
    /// </para>
    /// </summary>
    public sealed class RegistroAnomalie
    {
        /// <summary>La sottocartella della cartella del sito.</summary>
        public const string NomeCartella = "logs";

        /// <summary>Il file delle anomalie, nella sottocartella <see cref="NomeCartella"/>.</summary>
        public const string NomeFile = "anomalie.log";

        /// <param name="cartellaSito">La cartella del sito (<c>ISiteHost.CartellaSito</c>), con il percorso completo.</param>
        /// <exception cref="ArgumentException">Se <paramref name="cartellaSito"/> è vuota o relativa.</exception>
        public RegistroAnomalie(string cartellaSito)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(cartellaSito);
            if (!Path.IsPathFullyQualified(cartellaSito))
                throw new ArgumentException("La cartella del sito deve avere il percorso completo.", nameof(cartellaSito));

            Percorso = Path.Combine(cartellaSito, NomeCartella, NomeFile);
        }

        /// <summary>Il file delle anomalie del sito. Può non esistere ancora: nasce con la prima voce.</summary>
        public string Percorso { get; }

        /// <summary>Un problema già gestito che non deve passare inosservato, come <see cref="CrashReporter.RegistraAnomalia"/>.</summary>
        /// <returns>
        /// Il file in cui è finita la voce: <see cref="Percorso"/>, o <c>crash.log</c> se il log del sito non era scrivibile;
        /// <c>null</c> se nessuno dei due lo era.
        /// </returns>
        public string? RegistraAnomalia(string contesto, Exception? eccezione = null) =>
            CrashReporter.RegistraIn(Percorso, "ANOMALIA GESTITA", contesto, eccezione);

        /// <summary>La traccia di un'operazione riuscita, come <see cref="CrashReporter.RegistraDiagnostica"/>.</summary>
        public string? RegistraDiagnostica(string contesto) =>
            CrashReporter.RegistraIn(Percorso, "DIAGNOSTICA", contesto, null);
    }
}
