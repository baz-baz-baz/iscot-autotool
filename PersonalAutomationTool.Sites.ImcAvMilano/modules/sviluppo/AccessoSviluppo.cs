using System;

namespace PersonalAutomationTool.Sites.ImcAvMilano.Modules.Sviluppo
{
    /// <summary>
    /// Password del modulo SVILUPPO: l'unico punto in cui è definita e confrontata.
    ///
    /// <para>
    /// <b>Che cosa protegge.</b> È una barriera contro l'accesso accidentale alle schermate DESTINATARI MAIL
    /// e DATABASE, non una misura di sicurezza: la password è in chiaro nel codice e nell'eseguibile, e i file
    /// che quelle schermate modificano restano normali file della cartella dati.
    /// </para>
    /// </summary>
    public static class AccessoSviluppo
    {
        private const string Password = "12345";

        /// <summary>Vero solo se <paramref name="inserita"/> coincide esattamente con la password.</summary>
        public static bool Verifica(string? inserita) => string.Equals(inserita, Password, StringComparison.Ordinal);
    }
}
