using System;
using System.Windows.Threading;
using PersonalAutomationTool.Shell.Notifiche;

namespace PersonalAutomationTool.Shell.Siti
{
    /// <summary>
    /// Ciò che la shell offre al sito attivo (AUDIT_SITI.md §7.3). Vale solo fra <see cref="ISiteModule.AttivaAsync"/> e
    /// <see cref="ISiteModule.DisattivaAsync"/>: dopo, ogni chiamata viene ignorata, così un lavoro del sito che finisce in
    /// ritardo non tocca la finestra del sito successivo.
    /// </summary>
    public interface ISiteHost
    {
        /// <summary>
        /// La cartella del sito, <c>%LOCALAPPDATA%\iscot-autotool\sites\&lt;id&gt;</c>, già creata: l'unico posto in cui il
        /// sito scrive (database, configurazioni, log, cache). Il sito non conosce le cartelle degli altri.
        /// </summary>
        string CartellaSito { get; }

        /// <summary>Il dispatcher della finestra: dove aggiornare voci, contatori e pagine.</summary>
        Dispatcher Dispatcher { get; }

        /// <summary>Vero mentre la finestra principale è in vista (non nascosta nell'area di notifica, non ridotta a icona).</summary>
        bool FinestraInVista { get; }

        /// <summary>
        /// Una notifica nel centro notifiche e, se <paramref name="avvisoDiSistema"/>, anche come avviso di Windows. La
        /// shell aggiunge al titolo il prefisso del sito (es. <c>[Cantiere Nord]</c>) e, al clic, riporta l'applicazione su
        /// questo sito e chiama <see cref="ISiteModule.GestisciClicNotifica"/> con <paramref name="contesto"/>. Da
        /// qualunque thread.
        /// </summary>
        /// <param name="icona">Glifo di Segoe Fluent Icons (vedi <see cref="IconeNotifica"/>).</param>
        /// <param name="avvisoDiSistema">Falso per ciò che basta ritrovare nella campanella, senza disturbare.</param>
        void Notifica(string titolo, string testo, string icona, TonoNotifica tono = TonoNotifica.Info, object? contesto = null,
                      bool avvisoDiSistema = true);

        /// <summary>Apre la pagina <paramref name="chiave"/> del sito (o una pagina della shell). Dal thread UI.</summary>
        void Naviga(string chiave);

        /// <summary>
        /// Il sito ha cambiato qualcosa che la cornice legge e che non è osservabile da sola (contatore del badge, lavoro in
        /// background, avvisi): la shell lo rilegge. Dal thread UI.
        /// </summary>
        void StatoCambiato();

        /// <summary>
        /// Fa lampeggiare il pulsante dell'applicazione nella barra delle applicazioni finché l'utente non la porta in
        /// primo piano (es. dopo una notifica importante). Non fa nulla a finestra già in primo piano o nascosta. Dal thread UI.
        /// </summary>
        void SegnalaInBarra();
    }

    /// <summary>
    /// Una piccola utilità per i siti: un <see cref="ISiteHost"/> che non fa nulla, per i test e per il momento fra due
    /// attivazioni. Thread-safe.
    /// </summary>
    public sealed class HostSpento : ISiteHost
    {
        public HostSpento(string cartellaSito, Dispatcher dispatcher)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(cartellaSito);
            CartellaSito = cartellaSito;
            Dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        }

        public string CartellaSito { get; }
        public Dispatcher Dispatcher { get; }
        public bool FinestraInVista => false;
        public void Notifica(string titolo, string testo, string icona, TonoNotifica tono = TonoNotifica.Info, object? contesto = null,
                             bool avvisoDiSistema = true) { }
        public void Naviga(string chiave) { }
        public void StatoCambiato() { }
        public void SegnalaInBarra() { }
    }
}
