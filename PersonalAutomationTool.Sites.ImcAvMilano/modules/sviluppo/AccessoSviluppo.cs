using PersonalAutomationTool.Shell.Infrastruttura;

namespace PersonalAutomationTool.Sites.ImcAvMilano.Modules.Sviluppo
{
    /// <summary>
    /// Password del modulo SVILUPPO: l'unico punto in cui è definita e confrontata.
    ///
    /// <para>
    /// <b>Che cosa protegge.</b> È una barriera contro l'accesso accidentale alle schermate DESTINATARI MAIL
    /// e DATABASE, non una misura di sicurezza: nel codice c'è solo l'impronta della password, ma i file
    /// che quelle schermate modificano restano normali file della cartella dati.
    /// </para>
    /// </summary>
    public static class AccessoSviluppo
    {
        /// <summary>Per cambiarla, vedi <see cref="ImprontaPassword.Crea"/>.</summary>
        private const string Impronta = "210000.dEthHgnj+oKDgy6LUgDAYQ==.3gYW16399VIj5M6O5/I0IO8INPf+/WuSm7BAFpAaoiU=";

        /// <summary>Vero solo se <paramref name="inserita"/> coincide esattamente con la password.</summary>
        public static bool Verifica(string? inserita) => ImprontaPassword.Verifica(inserita, Impronta);
    }
}
