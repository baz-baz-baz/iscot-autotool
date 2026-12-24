using System;
using PersonalAutomationTool.Shell.Infrastruttura;

namespace PersonalAutomationTool.Shell.Siti
{
    /// <summary>
    /// Che cosa dire prima di chiudere del tutto il programma: gli stessi controlli del cambio di cantiere, lavori in corso e modifiche non
    /// salvate, uguali per ogni «Esci definitivamente». Uscire resta sempre possibile: qui si chiede, non si impedisce.
    /// </summary>
    public static class DomandaUscita
    {
        /// <summary>Che cosa si interrompe o va perso uscendo adesso; null se nulla. Non lancia. Dal thread UI.</summary>
        public static string? Perdite(ISiteModule? modulo)
        {
            if (modulo is null) return null;
            try
            {
                string? operazione = modulo.OperazioneInCorso is { } lavoro ? $"In {modulo.Descrittore.Nome} è in corso: {lavoro}. Uscendo si interrompe." : null;
                string? modifiche = modulo.ModificheNonSalvate() is { } perse ? $"In {modulo.Descrittore.Nome} non è tutto salvato: {perse}. Uscendo si perde." : null;
                return operazione is null ? modifiche : modifiche is null ? operazione : $"{operazione}\n\n{modifiche}";
            }
            catch (Exception ex)
            {
                CrashReporter.RegistraAnomalia("Siti: modifiche non salvate non lette prima di uscire", ex);
                return null;
            }
        }

        /// <summary>La domanda, con ciò che si perde e ciò che il sito smette di fare.</summary>
        public static string Testo(string? perdite, string? avvisoSito)
        {
            string testo = "Chiudere del tutto Personal Automation Tool?";
            if (!string.IsNullOrWhiteSpace(perdite)) testo += "\n\n" + perdite;
            if (!string.IsNullOrWhiteSpace(avvisoSito)) testo += "\n\n" + avvisoSito;
            return testo;
        }
    }
}
