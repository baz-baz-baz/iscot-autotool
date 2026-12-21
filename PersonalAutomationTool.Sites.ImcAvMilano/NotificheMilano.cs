using System.Threading;
using PersonalAutomationTool.Shell.Notifiche;
using PersonalAutomationTool.Shell.Siti;

namespace PersonalAutomationTool.Sites.ImcAvMilano
{
    /// <summary>
    /// Le notifiche di IMC AV Milano, consegnate all'host dell'attivazione in corso: la shell le mette nel centro notifiche
    /// con il prefisso <c>[IMC AV Milano]</c>. Fuori da un'attivazione (Milano lasciato, test) non vanno da nessuna parte.
    /// Thread-safe.
    /// </summary>
    public static class NotificheMilano
    {
        /// <summary>Treno entrato in cantiere con verifiche aperte.</summary>
        public const string IconaTreno = "\uE7C0";

        /// <summary>Variazioni nei file VERIFICHE.</summary>
        public const string IconaVerifiche = "\uE9D5";

        /// <summary>ZIP inviati in rete.</summary>
        public const string IconaInvioRete = "\uE898";

        private static ISiteHost? _host;

        /// <summary>Una notifica di Milano; con <paramref name="avvisoDiSistema"/> anche come avviso di Windows.</summary>
        public static void Aggiungi(string titolo, string testo, string icona, TonoNotifica tono, object? contesto = null,
                                    bool avvisoDiSistema = true) =>
            Volatile.Read(ref _host)?.Notifica(titolo, testo, icona, tono, contesto, avvisoDiSistema);

        /// <summary>All'attivazione di Milano il suo host; alla disattivazione <see langword="null"/>.</summary>
        internal static void Imposta(ISiteHost? host) => Volatile.Write(ref _host, host);
    }
}
