using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

namespace PersonalAutomationTool.Shell.Siti
{
    /// <summary>Le pagine che appartengono alla shell e non a un sito: chiavi riservate, nessun sito le usa per le proprie.</summary>
    public static class ChiaviShell
    {
        /// <summary>Impostazioni: la parte generale della shell più la sezione del sito attivo.</summary>
        public const string Impostazioni = "impostazioni";

        /// <summary>Sviluppo: la pagina protetta del sito attivo, con la cornice della shell.</summary>
        public const string Sviluppo = "sviluppo";

        /// <summary>Il pannello del profilo, in basso a sinistra (non una pagina: si apre sopra quella a video).</summary>
        public const string Profilo = "profilo";

        public static bool Riservata(string chiave) => chiave is Impostazioni or Sviluppo or Profilo;
    }

    /// <summary>Una pagina da mostrare nell'area centrale, con ciò che la cornice scrive sopra.</summary>
    /// <param name="Contenuto">La vista. Lo stesso oggetto a ogni richiesta della stessa pagina: il sito la tiene in memoria.</param>
    /// <param name="Titolo">Il titolo dell'intestazione, es. <c>Interventi</c>.</param>
    /// <param name="Percorso">La sezione madre prima del titolo (es. <c>Interventi</c> per una scheda); vuota se non c'è.</param>
    /// <param name="VoceEvidenziata">La voce della barra laterale da evidenziare; nulla per nessuna (azione principale).</param>
    public sealed record PaginaSito(FrameworkElement Contenuto, string Titolo, string Percorso = "", string? VoceEvidenziata = null);

    /// <summary>Una riga della ricerca rapida (Ctrl+K): una pagina, un'azione o un elemento del sito.</summary>
    /// <param name="Gruppo">L'intestazione del gruppo, così com'è (es. <c>VAI A</c>).</param>
    /// <param name="Icona">Glifo di Segoe Fluent Icons.</param>
    /// <param name="Dettaglio">Testo grigio a destra; entra nella ricerca.</param>
    /// <param name="Scorciatoia">Tasti mostrati a destra (es. <c>Ctrl N</c>); non entra nella ricerca.</param>
    public sealed record VoceRicerca(string Gruppo, string Etichetta, string Icona, Action Esegui, string Dettaglio = "", string Scorciatoia = "")
    {
        public bool HaDettaglio => Dettaglio.Length > 0;
        public bool HaScorciatoia => Dettaglio.Length == 0 && Scorciatoia.Length > 0;
    }

    /// <summary>
    /// Il profilo di chi lavora nel sito (nome, cognome e CID), mostrato in basso a sinistra e nelle Impostazioni. Ogni sito ha
    /// il proprio, nel proprio file (AUDIT_SITI.md §9, Q2): cambiarlo in un sito non tocca l'altro. Da usare dal thread UI.
    /// </summary>
    public interface IProfiloSito : INotifyPropertyChanged
    {
        string Nome { get; }
        string Cognome { get; }

        /// <summary>Il CID del tecnico, com'è stato scritto; vuoto se non c'è. Facoltativo.</summary>
        string Cid { get; }

        /// <summary>Vero finché il tecnico non ha scritto il proprio nome.</summary>
        bool Vuoto { get; }

        string NomeCompleto { get; }
        string Iniziali { get; }

        /// <summary>Il suggerimento del riquadro in basso a sinistra: a che cosa serve il profilo in questo sito.</summary>
        string Suggerimento { get; }

        /// <summary>Il testo sopra i campi, nel pannello di modifica.</summary>
        string Spiegazione { get; }

        /// <summary>Il testo dopo il nome, nella scheda «Profilo utente» delle Impostazioni.</summary>
        string SpiegazioneImpostazioni { get; }

        /// <summary>Una nota dopo l'etichetta «Cognome» (es. a che cosa serve il cognome); vuota se non serve.</summary>
        string NotaCognome { get; }

        /// <summary>Salva il profilo nel file del sito. Restituisce il messaggio d'errore da mostrare, o null se è salvato.</summary>
        string? Salva(string nome, string cognome, string cid);
    }

    /// <summary>
    /// Lo stato di blocco della pagina Sviluppo del sito: protetta da password, si sblocca entrando e si blocca uscendo.
    /// La shell ne legge lo stato per il lucchetto della barra laterale e la blocca lasciando la pagina o il sito.
    /// </summary>
    public interface ISbloccoSviluppo : INotifyPropertyChanged
    {
        bool Sbloccato { get; }

        void Blocca();
    }

    /// <summary>
    /// Il contratto fra la shell e un sito (AUDIT_SITI.md §7.3). La shell non sa nulla di ciò che il sito fa: gli chiede che
    /// cosa mostrare (voci, pagine, barra di stato, profilo) e lo avvisa dei momenti del suo ciclo di vita.
    ///
    /// <para>
    /// <b>Un oggetto per attivazione.</b> La shell crea il modulo, chiama <see cref="AttivaAsync"/>, e lasciando il sito
    /// chiama <see cref="DisattivaAsync"/> e poi <c>DisposeAsync</c>. Tornando nel sito ne crea uno nuovo: nulla
    /// sopravvive in memoria fra due visite, salvo ciò che il sito scrive nella propria cartella.
    /// </para>
    ///
    /// <para>Tutti i membri si chiamano dal thread UI, salvo dove indicato.</para>
    /// </summary>
    public interface ISiteModule : IAsyncDisposable
    {
        /// <summary>L'identità del sito; la stessa registrata in <c>SiteRegistry</c>.</summary>
        SiteDescriptor Descrittore { get; }

        /// <summary>
        /// Crea repository, Event Bus, token di arresto, watcher, timer e code del sito e ne avvia i servizi. Deve tornare
        /// presto: i servizi lenti partono in background. Mai un'eccezione per "non configurato": in quel caso non avvia
        /// nulla. <paramref name="host"/> vale solo fino a <see cref="DisattivaAsync"/>.
        /// </summary>
        Task AttivaAsync(ISiteHost host, CancellationToken annullamento);

        /// <summary>
        /// Ferma e smaltisce tutto ciò che <see cref="AttivaAsync"/> ha creato, comprese le pagine; riporta gli statici del
        /// sito allo stato iniziale. Al ritorno nessun watcher, timer o file del sito resta aperto. Non lancia.
        /// </summary>
        Task DisattivaAsync();

        /// <summary>Le voci della barra laterale, nell'ordine in cui compaiono.</summary>
        IReadOnlyList<VoceNavigazione> VociNavigazione { get; }

        /// <summary>La pagina che si apre entrando nel sito.</summary>
        string VoceIniziale { get; }

        /// <summary>
        /// La pagina con chiave <paramref name="chiave"/>, pronta da mostrare; null se il sito non la conosce. Chiamata a ogni
        /// clic, anche sulla pagina già a video: il sito può riportarla al punto di partenza.
        /// </summary>
        PaginaSito? ApriPagina(string chiave);

        /// <summary>
        /// La pagina <paramref name="chiave"/> è ora a video: una del sito o una della shell (<see cref="ChiaviShell"/>). Il
        /// sito aggiorna ciò che dipende dalla pagina aperta (avvisi già visti, sottovoci evidenziate).
        /// </summary>
        void PaginaMostrata(string chiave);

        /// <summary>Le voci della barra di stato, dopo il nome del sito.</summary>
        IReadOnlyList<VoceBarraStato> VociBarraStato { get; }

        /// <summary>I pallini accanto alla voce Impostazioni (avvisi da sistemare là).</summary>
        IReadOnlyList<PuntoStato> AvvisiImpostazioni { get; }

        /// <summary>Quante novità il sito ha da far vedere (0 per nessuna): compare nel suggerimento dell'icona di notifica.</summary>
        int ContatoreBadge { get; }

        /// <summary>Il profilo di chi lavora nel sito.</summary>
        IProfiloSito Profilo { get; }

        /// <summary>Lo stato di blocco della pagina Sviluppo del sito.</summary>
        ISbloccoSviluppo Sviluppo { get; }

        /// <summary>La pagina Sviluppo del sito, con la propria password; lo stesso oggetto a ogni richiesta.</summary>
        FrameworkElement CreaPaginaSviluppo();

        /// <summary>La sezione del sito nelle Impostazioni, sotto il profilo; null se il sito non ha impostazioni proprie.</summary>
        FrameworkElement? CreaSezioneImpostazioni();

        /// <summary>
        /// Che cosa resta al lavoro con la finestra nascosta, per il suggerimento «In background con la X» e per la scheda
        /// «Applicazione» delle Impostazioni; null se il sito non ha nulla in background.
        /// </summary>
        string? LavoroInBackground { get; }

        /// <summary>
        /// Che cosa smette di funzionare chiudendo del tutto il programma, aggiunto alla conferma di «Esci definitivamente»;
        /// null se nulla.
        /// </summary>
        string? AvvisoUscita { get; }

        /// <summary>Un'operazione che un cambio di sito non deve interrompere (ZIP, invio in rete…), o null. Da qualunque thread.</summary>
        string? OperazioneInCorso { get; }

        /// <summary>
        /// Che cosa andrebbe perso lasciando il sito ora (es. «le modifiche a una tabella non salvate»), o null se
        /// nulla: la shell chiede conferma prima di cambiare.
        /// </summary>
        string? ModificheNonSalvate();

        /// <summary>
        /// Il clic su una notifica del sito, dal centro notifiche o dall'avviso di Windows: la shell ha già portato
        /// l'applicazione su questo sito; il sito apre il punto giusto (con <see cref="ISiteHost.Naviga"/>).
        /// </summary>
        void GestisciClicNotifica(object? contesto);

        /// <summary>
        /// Le voci del sito nella ricerca rapida, lette a ogni apertura: le sue pagine (Impostazioni e Sviluppo comprese,
        /// con <see cref="ISiteHost.Naviga"/>), le azioni e gli elementi. La shell aggiunge il passaggio agli altri siti.
        /// </summary>
        IEnumerable<VoceRicerca> VociRicerca();

        /// <summary>Il testo grigio della ricerca rapida, es. «Cerca un elemento o un'azione…».</summary>
        string SegnapostoRicerca { get; }

        /// <summary>La finestra è passata da in vista a nascosta o viceversa: ciò che è solo visivo si ferma o riparte.</summary>
        void VisibilitaCambiata(bool inVista);
    }
}
