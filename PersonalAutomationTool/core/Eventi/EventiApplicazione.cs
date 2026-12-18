using PersonalAutomationTool.Core.Cantieri;
using PersonalAutomationTool.Core.RealtimeImc;

namespace PersonalAutomationTool.Core.Eventi
{
    /// <summary>
    /// Catalogo degli eventi trasversali dell'applicazione (§6.1-quinquagies di PROJECT_MEMORY.md). Ogni
    /// evento rappresenta una variazione <b>reale</b>, già accorpata e verificata alla sorgente: chi lo
    /// riceve può ricaricare senza chiedersi se valga la pena farlo.
    ///
    /// <list type="table">
    /// <listheader><term>Evento</term><description>Chi lo pubblica → chi lo ascolta</description></listheader>
    /// <item><term><see cref="LogDumpModificato"/></term>
    /// <description><c>AppWatcher</c>, <c>MigrazioneCartellaLogDump</c> → HOME, CARTELLE, PDF, EXCEL, PANORAMICA.</description></item>
    /// <item><term><see cref="CartellaLogDumpCambiata"/></term>
    /// <description><c>MigrazioneCartellaLogDump</c> → HOME (riquadro della cartella), EXCEL (report aperto).</description></item>
    /// <item><term><see cref="DatabaseModificato"/></term>
    /// <description><c>MonitorDatabase</c> → <c>FlotteCache</c>, DATABASE, rubrica.</description></item>
    /// <item><term><see cref="FlotteAggiornate"/></term>
    /// <description><c>FlotteCache</c> → HOME, CARTELLE, PDF, EXCEL, VERIFICHE.</description></item>
    /// <item><term><see cref="ConfigurazioneModificata"/></term>
    /// <description><c>MonitorConfigurazione</c> → DESTINATARI MAIL, VERIFICHE.</description></item>
    /// <item><term><see cref="TabulatoRealtimeImcAggiornato"/></term>
    /// <description><c>MonitorRealtimeImc</c> → VERIFICHE (colonna TABULATO, ingressi in cantiere), PANORAMICA, PASSAGGIO CONSEGNE (orari reali nella tabella movimenti).</description></item>
    /// <item><term><see cref="VerificaRealtimeOutlookConclusa"/></term>
    /// <description><c>ScaricatoreRealtimeImc</c> → <c>App</c> (notifica di una nuova versione scaricata da Outlook), PANORAMICA (attività recenti).</description></item>
    /// <item><term><see cref="VisibilitaApplicazioneCambiata"/></term>
    /// <description><c>MainWindow</c> → HOME (orologio), VERIFICHE.</description></item>
    /// <item><term><c>Modules.Verifiche.VerificheAggiornate</c></term>
    /// <description><c>VerificheViewModel</c> → <c>App</c> (notifica), PASSAGGIO CONSEGNE, PANORAMICA.</description></item>
    /// <item><term><c>Modules.Verifiche.TreniConVerificheEntrati</c></term>
    /// <description><c>VerificheViewModel</c> → <c>App</c> (notifica che apre VERIFICHE), PANORAMICA (attività recenti).</description></item>
    /// <item><term><c>Attivita.AttivitaRegistrata</c></term>
    /// <description><c>RegistroAttivita</c> (operazioni riuscite di CARTELLE, PDF, EMAIL, EXCEL, HOME, VERIFICHE, PASSAGGIO
    /// CONSEGNE) → PANORAMICA (attività recenti).</description></item>
    /// <item><term><c>Profilo.ProfiloUtenteCambiato</c></term>
    /// <description><c>ProfiloUtenteCorrente</c> → cornice, CARTELLE, PASSAGGIO CONSEGNE, PANORAMICA (saluto).</description></item>
    /// </list>
    ///
    /// <para>
    /// <b>Cantieri (DESIGN_CANTIERI.md §7.4).</b> Gli eventi che nascono dallo stato di un cantiere implementano
    /// <see cref="IEventoDiCantiere"/>: il bus non li consegna più quando il loro cantiere non è quello attivo, nemmeno se
    /// erano già in coda al dispatcher. Quelli dei moduli di IMC AV Milano (LOG &amp; DUMP, Realtime, Verifiche, attività)
    /// appartengono a Milano per definizione; <see cref="ConfigurazioneModificata"/> dice da quale cartella di cantiere
    /// viene. Restano di tutti gli eventi dei database condivisi e della finestra.
    /// </para>
    /// </summary>
    public static class EventiApplicazione
    {
    }

    /// <summary>
    /// Il contenuto della cartella LOG &amp; DUMP è cambiato (cartelle o file creati, rinominati,
    /// cancellati, a qualunque profondità). Una raffica di modifiche arriva come un evento solo.
    /// </summary>
    public sealed record LogDumpModificato : IEventoDiCantiere
    {
        /// <summary>La cartella LOG &amp; DUMP sorvegliata è quella di IMC AV Milano.</summary>
        public SiteId SiteId => SiteId.Milano;
    }

    /// <summary>
    /// La cartella LOG &amp; DUMP è stata spostata dall'utente (riquadro in HOME): il contenuto è già
    /// nella nuova posizione e <see cref="AppConfig.LogAndDumpFolder"/> la restituisce. Chi conserva
    /// percorsi completi sotto la vecchia cartella deve riallinearli. Viene sempre seguito da un
    /// <see cref="LogDumpModificato"/>, così chi ricarica soltanto non deve sottoscrivere anche questo.
    /// </summary>
    public sealed record CartellaLogDumpCambiata(string VecchiaCartella, string NuovaCartella) : IEventoDiCantiere
    {
        public SiteId SiteId => SiteId.Milano;
    }

    /// <summary>
    /// Un database SQLite dell'applicazione è stato modificato — da questa applicazione o da un altro
    /// programma (DB Browser, un'altra copia dell'app) — oppure è comparso o sparito.
    /// </summary>
    /// <param name="NomeFile">Nome del file, es. <c>train_software.db</c>.</param>
    public sealed record DatabaseModificato(string NomeFile);

    /// <summary>
    /// Il contenuto della tabella <c>flotte</c> è cambiato rispetto a quello in memoria in
    /// <see cref="FlotteCache"/>: tipi, treni, loco o software possono essere diversi. Non viene pubblicato
    /// se il database è cambiato in altre tabelle (es. lo storico delle rinomine).
    /// </summary>
    public sealed record FlotteAggiornate;

    /// <summary>
    /// Un file di configurazione JSON della cartella di un cantiere è cambiato nel contenuto — salvato da
    /// un'altra schermata, modificato a mano, sostituito, creato o cancellato. Chi lo riceve controlla anche
    /// <paramref name="SiteId"/>: due cantieri possono avere un file con lo stesso nome (<c>destinatari.json</c>).
    /// </summary>
    /// <param name="SiteId">Il cantiere della cartella sorvegliata.</param>
    /// <param name="NomeFile">Nome del file, es. <c>destinatari.json</c>.</param>
    public sealed record ConfigurazioneModificata(SiteId SiteId, string NomeFile) : IEventoDiCantiere;

    /// <summary>
    /// È stata letta una nuova versione di <c>LOG &amp; DUMP\REALTIME IMC AV Milano.pdf</c>. Pubblicato solo
    /// se il contenuto è cambiato (impronta SHA-256 diversa dall'ultima letta), da un thread del pool.
    /// Lo stesso tabulato è in <see cref="StatoRealtimeImc.Ultimo"/> per chi si collega più tardi.
    /// </summary>
    public sealed record TabulatoRealtimeImcAggiornato(TabulatoRealtimeImc Tabulato) : IEventoDiCantiere
    {
        public SiteId SiteId => SiteId.Milano;
    }

    /// <summary>
    /// Conclusa una verifica su Outlook di <c>ScaricatoreRealtimeImc</c> (automatica, ogni 30 minuti e dopo
    /// uno spostamento di LOG &amp; DUMP), con qualunque esito. Se <see cref="EsitoVerificaRealtimeOutlook.NuovaVersione"/> il nuovo PDF è già
    /// in LOG &amp; DUMP: la lettura e <see cref="TabulatoRealtimeImcAggiornato"/> arrivano dal monitor, come sempre.
    /// Pubblicato da un thread del pool.
    /// </summary>
    public sealed record VerificaRealtimeOutlookConclusa(EsitoVerificaRealtimeOutlook Esito) : IEventoDiCantiere
    {
        public SiteId SiteId => SiteId.Milano;
    }

    /// <summary>
    /// La finestra principale è diventata visibile all'utente (<paramref name="InVista"/> vero) oppure è
    /// stata nascosta nell'area di notifica o ridotta a icona: il segnale per sospendere e riprendere il
    /// lavoro puramente visivo.
    /// </summary>
    public sealed record VisibilitaApplicazioneCambiata(bool InVista);
}
