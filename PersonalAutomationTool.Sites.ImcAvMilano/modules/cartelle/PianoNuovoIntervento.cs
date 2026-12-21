using System;
using System.Collections.Generic;
using System.Linq;
using PersonalAutomationTool.Sites.ImcAvMilano.Modules.Verifiche;

namespace PersonalAutomationTool.Sites.ImcAvMilano.Modules.Cartelle
{
    /// <summary>Ciò che il tecnico ha scritto in NUOVO INTERVENTO, già ripulito dagli spazi esterni.</summary>
    /// <param name="Data">Data nel formato dei nomi, <c>ddMMyy</c>.</param>
    public sealed record DatiNuovoIntervento(
        string Tipo,
        string Ticket1,
        string Loco1,
        string Ticket2,
        string Loco2,
        string Software,
        string Utente,
        string ScadenzaFrancia,
        bool CreaLog,
        bool CreaDump,
        string Data);

    /// <summary>Una cartella madre che "Crea cartelle" userà, con ciò che ci metterà dentro.</summary>
    /// <param name="Nome">Nome della cartella madre (<c>{tipo} {treno}</c>, o <c>{tipo} {loco}</c> se il treno non è nel database).</param>
    /// <param name="Sottocartelle">Nomi delle sottocartelle SR… LOG/DUMP da creare.</param>
    /// <param name="FileScadenza">Nome del file .txt della scadenza Francia, se c'è.</param>
    public sealed record CartellaMadrePrevista(string Nome, IReadOnlyList<string> Sottocartelle, string? FileScadenza);

    /// <summary>Esito di un controllo dell'anteprima: spunta verde, avviso giallo o semplice informazione.</summary>
    public enum EsitoControllo
    {
        Ok,
        Attenzione,
        Info,
    }

    public sealed record ControlloNuovoIntervento(EsitoControllo Esito, string Testo);

    /// <summary>
    /// Nomi che NUOVO INTERVENTO crea in LOG &amp; DUMP, in un punto solo: li usano sia l'anteprima dal vivo sia
    /// "Crea cartelle" (redesign UI, §6.1-septuagies-quater di PROJECT_MEMORY.md), così l'anteprima mostra
    /// esattamente ciò che verrà creato. Funzioni pure.
    ///
    /// <para>
    /// La grammatica è quella di sempre (<c>Core.Naming.LogDumpFolderName</c>): ogni valore va nel nome così com'è, e
    /// il nome intero perde solo gli spazi esterni. Un campo vuoto lascia quindi due spazi consecutivi: per questo
    /// l'anteprima lo mostra come segnaposto (‹software›) e i controlli lo segnalano.
    /// </para>
    /// </summary>
    public static class PianoNuovoIntervento
    {
        public static string NomeSottocartella(string ticket, string genere, string tipo, string loco, string software, string data, string utente) =>
            $"SR{ticket} {genere} {tipo} {loco} {software} {data} {utente}".Trim();

        /// <summary><c>{tipo} {treno}</c> se il treno è nel database flotte, altrimenti <c>{tipo} {loco}</c>.</summary>
        public static string NomeCartellaMadre(string tipo, string? treno, string loco) =>
            !string.IsNullOrWhiteSpace(treno) ? $"{tipo} {treno}".Trim() : $"{tipo} {loco}".Trim();

        /// <summary>La loco della seconda serie di cartelle: Loco 2, o Loco 1 se Loco 2 è vuota.</summary>
        public static string Loco2Effettiva(DatiNuovoIntervento dati) =>
            string.IsNullOrWhiteSpace(dati.Loco2) ? dati.Loco1 : dati.Loco2;

        /// <summary>
        /// Le cartelle madri e il loro contenuto. Con il Ticket 2, la seconda serie va nella cartella madre della sua
        /// loco: se è la stessa della prima, tutto finisce in una cartella sola.
        /// </summary>
        /// <param name="treno1">Treno della Loco 1 dal database flotte, o <see langword="null"/>.</param>
        /// <param name="treno2">Treno della loco della seconda serie, o <see langword="null"/>.</param>
        public static IReadOnlyList<CartellaMadrePrevista> Cartelle(DatiNuovoIntervento dati, string? treno1, string? treno2)
        {
            ArgumentNullException.ThrowIfNull(dati);

            string? scadenza = string.IsNullOrWhiteSpace(dati.ScadenzaFrancia) ? null : $"{dati.ScadenzaFrancia}.txt";
            var cartelle = new List<(string Nome, List<string> Sotto)>();

            void Aggiungi(string madre, string ticket, string loco)
            {
                var sotto = new List<string>();
                if (dati.CreaLog) sotto.Add(NomeSottocartella(ticket, "LOG", dati.Tipo, loco, dati.Software, dati.Data, dati.Utente));
                if (dati.CreaDump) sotto.Add(NomeSottocartella(ticket, "DUMP", dati.Tipo, loco, dati.Software, dati.Data, dati.Utente));

                int esistente = cartelle.FindIndex(c => string.Equals(c.Nome, madre, StringComparison.OrdinalIgnoreCase));
                if (esistente >= 0) cartelle[esistente].Sotto.AddRange(sotto);
                else cartelle.Add((madre, sotto));
            }

            Aggiungi(NomeCartellaMadre(dati.Tipo, treno1, dati.Loco1), dati.Ticket1, dati.Loco1);

            if (!string.IsNullOrWhiteSpace(dati.Ticket2))
            {
                string loco2 = Loco2Effettiva(dati);
                Aggiungi(NomeCartellaMadre(dati.Tipo, treno2, loco2), dati.Ticket2, loco2);
            }

            return cartelle.Select(c => new CartellaMadrePrevista(c.Nome, c.Sotto, scadenza)).ToList();
        }

        /// <summary>
        /// Ciò che l'anteprima dice sotto l'albero, nell'ordine dei campi: ticket, treno e loco, software, tecnico,
        /// quante cartelle. Non blocca nulla: "Crea cartelle" rifiuta solo il Ticket 1 mancante, come prima.
        /// </summary>
        /// <param name="softwareNonTrovato">Vero se il software automatico non c'è nel database ("Non trovato", "Errore").</param>
        public static IReadOnlyList<ControlloNuovoIntervento> Controlli(DatiNuovoIntervento dati, string? treno1, bool softwareNonTrovato, int sottocartelle)
        {
            ArgumentNullException.ThrowIfNull(dati);
            var controlli = new List<ControlloNuovoIntervento>();

            if (dati.Ticket1.Length == 0)
                controlli.Add(new(EsitoControllo.Attenzione, "Inserisci almeno il Ticket 1"));
            else if (dati.Ticket2.Length > 0)
                controlli.Add(new(EsitoControllo.Ok, $"Ticket SR{dati.Ticket1} e SR{dati.Ticket2}"));
            else
                controlli.Add(new(EsitoControllo.Ok, $"Ticket SR{dati.Ticket1}"));

            if (dati.Tipo.Length == 0)
                controlli.Add(new(EsitoControllo.Attenzione, "Scegli il treno"));
            else if (dati.Loco1.Length == 0)
                controlli.Add(new(EsitoControllo.Attenzione, "Inserisci la loco"));
            else if (!string.IsNullOrWhiteSpace(treno1))
                controlli.Add(new(EsitoControllo.Ok, $"Loco trovata nel database flotte: {dati.Tipo} {treno1}"));
            else
                controlli.Add(new(EsitoControllo.Info, "Loco non nel database flotte: la cartella madre userà il numero della loco"));

            if (dati.Software.Length == 0 || softwareNonTrovato)
                controlli.Add(new(EsitoControllo.Attenzione, "Software non disponibile: togli «Automatico dal database» e scrivilo"));
            else
                controlli.Add(new(EsitoControllo.Ok, $"Software {dati.Software}"));

            controlli.Add(dati.Utente.Length == 0
                ? new(EsitoControllo.Attenzione, "Manca il cognome del tecnico")
                : new(EsitoControllo.Ok, $"Tecnico {dati.Utente}"));

            controlli.Add(sottocartelle switch
            {
                0 => new(EsitoControllo.Attenzione, "Nessuna cartella da creare"),
                1 => new(EsitoControllo.Ok, "Verrà creata 1 cartella"),
                _ => new(EsitoControllo.Ok, $"Verranno create {sottocartelle} cartelle"),
            });

            return controlli;
        }

        /// <summary>Il valore, o il segnaposto se è vuoto: solo per l'anteprima.</summary>
        public static string ConSegnaposto(string valore, string segnaposto) =>
            string.IsNullOrWhiteSpace(valore) ? $"‹{segnaposto}›" : valore;
    }
}
