using PersonalAutomationTool.Sites.ImcAvMilano.Core.Attivita;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.Profilo;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.RealtimeImc;
using PersonalAutomationTool.Sites.ImcAvMilano.Modules.Database;
using PersonalAutomationTool.Sites.ImcAvMilano.Modules.DestinatariMail;
using PersonalAutomationTool.Sites.ImcAvMilano.Modules.Email.Dialogs;
using PersonalAutomationTool.Sites.ImcAvMilano.Modules.Home;
using PersonalAutomationTool.Sites.ImcAvMilano.Modules.Verifiche;

namespace PersonalAutomationTool.Sites.ImcAvMilano.Core
{
    /// <summary>
    /// Lo stato statico di IMC AV Milano (AUDIT_SITI.md §8, Z6): vive solo nell'assembly di Milano, e alla disattivazione
    /// del sito torna com'era prima della prima attivazione. Mentre un altro sito è attivo, di Milano in memoria non resta
    /// nulla: né il bus con le sue sottoscrizioni, né le istanze uniche, né le cache dei file.
    ///
    /// <para>
    /// Restano soltanto i dati che valgono per tutta la sessione e non dipendono dall'attivazione: l'elenco dei file rimasti
    /// alla vecchia radice dopo la migrazione (<see cref="Percorsi.PercorsiMilano.FileRimastiInRadice"/>, calcolato una
    /// volta all'avvio) e i font registrati in PDFsharp, che sono dell'intero processo.
    /// </para>
    /// </summary>
    internal static class StatoMilano
    {
        /// <summary>
        /// Da <c>ImcAvMilanoSiteModule.DisattivaAsync</c>, a servizi già fermi e pagine già chiuse. Il bus si rinnova per
        /// primo: le istanze ricreate subito dopo (registro delle attività) si appoggiano a quello nuovo.
        /// </summary>
        internal static void Azzera()
        {
            BusApplicazione.Rinnova();
            RegistroAttivita.Rinnova();

            ProfiloUtenteCorrente.Azzera();
            LogDumpPathManager.Azzera();
            StatoRealtimeImc.Azzera();
            StatoPercorsiHitachi.Azzera();
            VerificheViewModel.Azzera();
            DatiCondivisiSharePoint.Azzera();

            DestinatariManager.Azzera();
            FlotteCache.Azzera();
            HitachiPathsManager.Azzera();
            ShortcutsManager.Azzera();
            VerifichePathsManager.Azzera();

            // Per ultimo: fino a qui un'anomalia di Milano va ancora nel suo log, da qui in crash.log.
            AnomalieMilano.Azzera();
        }
    }
}
