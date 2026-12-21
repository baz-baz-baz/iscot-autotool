using System;
using System.Collections.ObjectModel;
using System.Windows.Input;
using PersonalAutomationTool.Shell.Infrastruttura;

namespace PersonalAutomationTool.Shell.Siti
{
    /// <summary>Colore di un pallino di stato (barra laterale, barra di stato): lo traduce in colore <c>LivelloStatoBrushConverter</c>.</summary>
    public enum LivelloStato
    {
        Spento,
        Ok,
        Attenzione,
        Errore,
    }

    /// <summary>Come la barra laterale disegna una <see cref="VoceNavigazione"/>.</summary>
    public enum TipoVoce
    {
        /// <summary>Il pulsante pieno in cima, l'azione più frequente del sito (es. un nuovo lavoro). Non resta evidenziato.</summary>
        AzionePrincipale,
        /// <summary>Una pagina del sito: resta evidenziata mentre è a video.</summary>
        Voce,
        /// <summary>Una scheda di una pagina, rientrata sotto la sua voce; la evidenzia il sito.</summary>
        Sottovoce,
        /// <summary>Un'intestazione di gruppo in maiuscolo, es. <c>LAVORO QUOTIDIANO</c>. Non si clicca.</summary>
        Intestazione,
        /// <summary>Una riga di testo tenue, es. per spiegare che le sezioni arriveranno. Non si clicca.</summary>
        Nota,
    }

    /// <summary>
    /// Un pallino accanto a una voce (barra laterale) con il suo suggerimento: lo crea e lo aggiorna il sito, la shell lo
    /// disegna. Da aggiornare dal thread UI.
    /// </summary>
    public sealed class PuntoStato : ViewModelBase
    {
        public PuntoStato(LivelloStato livello = LivelloStato.Ok, string? suggerimento = null, bool visibile = true)
        {
            _livello = livello;
            _suggerimento = suggerimento;
            _visibile = visibile;
        }

        private LivelloStato _livello;
        public LivelloStato Livello { get => _livello; set => SetProperty(ref _livello, value); }

        private string? _suggerimento;
        public string? Suggerimento { get => _suggerimento; set => SetProperty(ref _suggerimento, value); }

        private bool _visibile;
        public bool Visibile { get => _visibile; set => SetProperty(ref _visibile, value); }
    }

    /// <summary>
    /// Una voce della barra laterale (AUDIT_SITI.md §5, <c>getNavItems</c>). Il sito crea le proprie e ne aggiorna contatori
    /// e pallini; la shell le disegna e, al clic, chiede al sito la pagina con la stessa <see cref="Chiave"/>. Da aggiornare
    /// dal thread UI.
    /// </summary>
    public sealed class VoceNavigazione : ViewModelBase
    {
        /// <param name="chiave">La pagina che apre (vuota per intestazioni e note), unica nel sito.</param>
        /// <param name="icona">Glifo di Segoe Fluent Icons; nullo per sottovoci, intestazioni e note.</param>
        /// <param name="scorciatoia">I tasti come si leggono, es. <c>Ctrl N</c>; il tasto vero è <paramref name="gesto"/>.</param>
        public VoceNavigazione(TipoVoce tipo, string chiave, string testo, string? icona = null, string? suggerimento = null,
                               string? scorciatoia = null, KeyGesture? gesto = null, double spazioSopra = 0)
        {
            if (tipo is TipoVoce.AzionePrincipale or TipoVoce.Voce or TipoVoce.Sottovoce)
                ArgumentException.ThrowIfNullOrWhiteSpace(chiave);
            ArgumentNullException.ThrowIfNull(testo);

            Tipo = tipo;
            Chiave = chiave ?? string.Empty;
            Testo = testo;
            Icona = icona;
            Suggerimento = suggerimento;
            Scorciatoia = scorciatoia;
            Gesto = gesto;
            SpazioSopra = spazioSopra;
        }

        public TipoVoce Tipo { get; }
        public string Chiave { get; }
        public string Testo { get; }
        public string? Icona { get; }
        public string? Suggerimento { get; }
        public string? Scorciatoia { get; }
        public KeyGesture? Gesto { get; }

        /// <summary>Spazio in più sopra la voce, in pixel, per staccarla dal gruppo precedente.</summary>
        public double SpazioSopra { get; }

        public bool HaScorciatoia => !string.IsNullOrEmpty(Scorciatoia);

        public bool Cliccabile => Tipo is TipoVoce.AzionePrincipale or TipoVoce.Voce or TipoVoce.Sottovoce;

        private bool _selezionata;
        /// <summary>Evidenziata: per le voci la imposta la shell (pagina a video), per le sottovoci il sito.</summary>
        public bool Selezionata { get => _selezionata; set => SetProperty(ref _selezionata, value); }

        private bool _visibile = true;
        public bool Visibile { get => _visibile; set => SetProperty(ref _visibile, value); }

        private string? _badge;
        /// <summary>Il contatore a destra (es. <c>3</c> o <c>2 nuove</c>); nullo per nasconderlo.</summary>
        public string? Badge
        {
            get => _badge;
            set
            {
                if (SetProperty(ref _badge, value)) OnPropertyChanged(nameof(HaBadge));
            }
        }

        public bool HaBadge => !string.IsNullOrEmpty(Badge);

        private bool _badgeEvidenziato;
        /// <summary>Contatore pieno, nel colore primario (novità da guardare), invece che tenue (un semplice conteggio).</summary>
        public bool BadgeEvidenziato { get => _badgeEvidenziato; set => SetProperty(ref _badgeEvidenziato, value); }

        /// <summary>Pallini a destra della voce, es. un avviso da guardare.</summary>
        public ObservableCollection<PuntoStato> Punti { get; } = [];

        private PuntoStato? _indicatore;
        /// <summary>Un pallino subito dopo il testo, es. "aggiornato in tempo reale"; nullo per nessuno.</summary>
        public PuntoStato? Indicatore { get => _indicatore; set => SetProperty(ref _indicatore, value); }

        public override string ToString() => Testo;
    }

    /// <summary>
    /// Una voce della barra di stato in basso (AUDIT_SITI.md §5, <c>getStatusBarItems</c>): ciò che lavora in background
    /// per il sito, con un pallino colorato. Il clic apre la pagina <see cref="Destinazione"/>. Da aggiornare dal thread UI.
    /// </summary>
    public sealed class VoceBarraStato : ViewModelBase
    {
        public VoceBarraStato(string destinazione, string testo, LivelloStato livello, string? suggerimento = null)
        {
            Destinazione = destinazione ?? string.Empty;
            _testo = testo ?? string.Empty;
            _livello = livello;
            _suggerimento = suggerimento;
        }

        /// <summary>La chiave della pagina da aprire al clic (una voce del sito o una pagina della shell).</summary>
        public string Destinazione { get; }

        private string _testo;
        public string Testo { get => _testo; set => SetProperty(ref _testo, value ?? string.Empty); }

        private LivelloStato _livello;
        public LivelloStato Livello { get => _livello; set => SetProperty(ref _livello, value); }

        private string? _suggerimento;
        public string? Suggerimento { get => _suggerimento; set => SetProperty(ref _suggerimento, value); }

        public override string ToString() => Testo;
    }
}
