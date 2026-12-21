using System;
using System.Globalization;

namespace PersonalAutomationTool.Sites.ImcAvMilano.Core.RealtimeImc
{
    /// <summary>
    /// L'allegato <c>REALTIME IMC AV Milano.pdf</c> trovato in Outlook: la mail che lo contiene e la sua dimensione
    /// secondo Outlook (la dimensione dell'allegato nel messaggio, non quella del file salvato: serve solo a
    /// confrontarlo con sé stesso). Nessun dato personale: niente mittente, oggetto o indirizzi.
    /// </summary>
    /// <param name="EntryId">Identificativo della mail nell'archivio di Outlook (cambia se la mail viene spostata).</param>
    /// <param name="Ricevuta">Data e ora di ricezione della mail, ora locale.</param>
    /// <param name="Dimensione">Dimensione dell'allegato in byte, come la riporta Outlook.</param>
    public sealed record AllegatoRealtimeOutlook(string EntryId, DateTime Ricevuta, long Dimensione);

    /// <summary>
    /// Una cartella di Outlook fuori dalla casella personale in cui arriva il Realtime: in pratica la cartella di un gruppo
    /// di Microsoft 365, che Outlook non elenca fra gli archivi del profilo e che si riapre solo con i suoi identificativi.
    /// Ricordata in <c>realtime_outlook.json</c>, sul solo PC dell'utente.
    /// </summary>
    /// <param name="StoreId">Identificativo dell'archivio, esadecimale, come lo dà Outlook.</param>
    /// <param name="EntryId">Identificativo della cartella nell'archivio.</param>
    /// <param name="Nome">Nome della cartella, solo per il registro locale.</param>
    public sealed record CartellaOutlook(string StoreId, string EntryId, string Nome)
    {
        /// <summary>La stessa cartella, qualunque sia il nome mostrato.</summary>
        public bool Stessa(CartellaOutlook altra) =>
            string.Equals(StoreId, altra.StoreId, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(EntryId, altra.EntryId, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// L'ultima versione del tabulato scaricata da Outlook e messa in LOG &amp; DUMP, ricordata fra un avvio e
    /// l'altro in <c>realtime_outlook.json</c> (cartella dati, fuori dal repository).
    /// </summary>
    /// <param name="Sha256">Impronta SHA-256 dei byte del PDF, esadecimale maiuscolo.</param>
    /// <param name="ScaricataIl">Quando è stata scaricata (o riconosciuta uguale a quella già presente).</param>
    public sealed record VersioneRealtimeScaricata(string EntryId, DateTime Ricevuta, long Dimensione, string Sha256, DateTime ScaricataIl)
    {
        /// <summary>La stessa mail e lo stesso allegato di <paramref name="allegato"/>.</summary>
        public bool StessoAllegato(AllegatoRealtimeOutlook allegato) =>
            string.Equals(EntryId, allegato.EntryId, StringComparison.Ordinal) &&
            Ricevuta == allegato.Ricevuta &&
            Dimensione == allegato.Dimensione;
    }

    /// <summary>Che cosa fare dell'allegato trovato, prima ancora di scaricarlo.</summary>
    public enum DecisioneAllegatoRealtime
    {
        /// <summary>È l'ultima versione già scaricata e il PDF è ancora in LOG &amp; DUMP: nulla da fare.</summary>
        GiaScaricato,

        /// <summary>
        /// Una mail più vecchia dell'ultima versione scaricata, con il PDF ancora presente: succede se la mail più
        /// recente è stata cancellata o spostata. Non si torna indietro.
        /// </summary>
        PiuVecchio,

        /// <summary>Nuova mail, allegato diverso, oppure il PDF non è più in LOG &amp; DUMP: va scaricato.</summary>
        Scarica,
    }

    /// <summary>Come si è conclusa una verifica su Outlook.</summary>
    public enum StatoVerificaRealtimeOutlook
    {
        /// <summary>Nuova versione salvata in LOG &amp; DUMP.</summary>
        Scaricato,

        /// <summary>L'allegato più recente è quello già scaricato (o uno più vecchio) e il PDF c'è.</summary>
        GiaAggiornato,

        /// <summary>Mail nuova, ma con lo stesso PDF già presente: ricordata, file non riscritto.</summary>
        StessoContenuto,

        /// <summary>Nessuna mail recente con l'allegato.</summary>
        NessunAllegato,

        /// <summary>Outlook non è aperto, non risponde o ha rifiutato la richiesta: si riprova alla prossima verifica.</summary>
        OutlookNonDisponibile,

        /// <summary>LOG &amp; DUMP non disponibile o in fase di spostamento: si riprova alla prossima verifica.</summary>
        CartellaLogDumpNonDisponibile,

        /// <summary>Un'altra verifica è ancora in corso: questa non è partita.</summary>
        InCorso,

        /// <summary>Scaricamento o salvataggio non riusciti.</summary>
        Errore,
    }

    /// <summary>Esito di una verifica su Outlook, con il messaggio per l'utente e per il registro.</summary>
    /// <param name="Messaggio">Per l'utente: in italiano, senza codici.</param>
    /// <param name="RicevutaIl">Ricezione della mail con l'allegato, se trovata.</param>
    /// <param name="Dettaglio">Solo per il registro locale: codice d'errore, eccezione, numero di mail esaminate.</param>
    public sealed record EsitoVerificaRealtimeOutlook(
        StatoVerificaRealtimeOutlook Stato, string Messaggio, DateTime Quando,
        DateTime? RicevutaIl = null, string? Dettaglio = null)
    {
        public bool NuovaVersione => Stato == StatoVerificaRealtimeOutlook.Scaricato;

        /// <summary>Verifica conclusa senza problemi (anche se non c'era nulla di nuovo).</summary>
        public bool Riuscita => Stato is StatoVerificaRealtimeOutlook.Scaricato or StatoVerificaRealtimeOutlook.GiaAggiornato
            or StatoVerificaRealtimeOutlook.StessoContenuto or StatoVerificaRealtimeOutlook.NessunAllegato
            or StatoVerificaRealtimeOutlook.InCorso;
    }

    /// <summary>
    /// Regola di deduplica dello scaricamento da Outlook (funzione pura). Decide con i soli metadati della mail,
    /// senza scaricare nulla: il caso comune — nessuna mail nuova — non legge né scrive alcun file.
    /// </summary>
    public static class DeduplicaRealtimeOutlook
    {
        public static DecisioneAllegatoRealtime Decidi(AllegatoRealtimeOutlook trovato, VersioneRealtimeScaricata? ultima, bool filePresente)
        {
            ArgumentNullException.ThrowIfNull(trovato);

            // Senza PDF in LOG & DUMP (mai scaricato, cancellato a mano, cartella appena cambiata) si scarica
            // sempre: è l'unico modo di rimettere il tabulato al suo posto.
            if (!filePresente || ultima is null) return DecisioneAllegatoRealtime.Scarica;

            if (ultima.StessoAllegato(trovato)) return DecisioneAllegatoRealtime.GiaScaricato;
            if (trovato.Ricevuta < ultima.Ricevuta) return DecisioneAllegatoRealtime.PiuVecchio;
            return DecisioneAllegatoRealtime.Scarica;
        }

        /// <summary>"13/12 10:32": giorno e ora di una mail, senza dipendere dalle impostazioni internazionali.</summary>
        public static string Quando(DateTime istante) => istante.ToString("dd/MM HH:mm", CultureInfo.InvariantCulture);
    }
}
