using System;

namespace PersonalAutomationTool.Sites.ImcAvMilano.Modules.Email.Dialogs
{
    /// <summary>
    /// Il meccanismo con cui una macro della Chiusura Ticket entra nella casella di testo: lo stesso per
    /// "Descrizione Intervento" e, dallo Sprint 58, per "Avaria Segnalata" (PROJECT_MEMORY.md §6.1-septuagies-bis).
    /// Estratto dal gestore del clic senza cambiarne il comportamento, per poterlo verificare senza finestre.
    /// </summary>
    internal static class InserimentoMacro
    {
        /// <summary>
        /// Inserisce <paramref name="macro"/> in <paramref name="testo"/> alla posizione del cursore. Se la casella
        /// ha già un testo che non finisce con uno spazio o con un a capo, e il cursore non è all'inizio, la macro
        /// viene preceduta da uno spazio. Restituisce il nuovo testo e la posizione del cursore subito dopo la macro.
        /// </summary>
        public static (string Testo, int Cursore) Inserisci(string? testo, int cursore, string macro)
        {
            ArgumentNullException.ThrowIfNull(macro);

            string attuale = testo ?? string.Empty;
            int posizione = Math.Clamp(cursore, 0, attuale.Length);

            string daInserire = macro;
            if (!string.IsNullOrEmpty(attuale) && !attuale.EndsWith(' ') && !attuale.EndsWith('\n') && posizione > 0)
            {
                daInserire = " " + daInserire;
            }

            return (attuale.Insert(posizione, daInserire), posizione + daInserire.Length);
        }
    }
}
