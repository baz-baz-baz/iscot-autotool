using System;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using PersonalAutomationTool.Core.Cantieri;

namespace PersonalAutomationTool.Core.Notifiche
{
    /// <summary>Colore dell'icona di una notifica nel centro notifiche.</summary>
    public enum TonoNotifica
    {
        Neutro,
        Info,
        Primario,
        Successo,
        Attenzione,
    }

    /// <summary>
    /// Dove porta il clic su una notifica che non nasce da un evento con un tipo proprio (per esempio gli ZIP inviati in
    /// rete): la sezione della cornice (gli stessi nomi di <c>SezioniShell</c>) e, se serve, la cartella dell'intervento.
    /// </summary>
    public sealed record DestinazioneNotifica(string Sezione, string? Percorso = null);

    /// <summary>I glifi (Segoe Fluent Icons) delle notifiche, gli stessi ovunque nascano.</summary>
    public static class IconeNotifica
    {
        public const string Treno = "\uE7C0";
        public const string Verifiche = "\uE9D5";
        public const string Aggiorna = "\uE895";
        public const string InvioRete = "\uE898";
        public const string Avviso = "\uE7BA";
    }

    /// <summary>
    /// Una voce del centro notifiche: ciò che è comparso, o sarebbe comparso, come avviso di Windows. Una notifica di un
    /// cantiere (DESIGN_CANTIERI.md §7.9) ha il titolo con il prefisso del cantiere, es. <c>[IMC AV Milano] Verifiche
    /// aggiornate</c>, e il clic la apre in quel cantiere.
    /// </summary>
    public sealed class Notifica : ViewModelBase
    {
        /// <param name="cantiere">Il cantiere da cui viene; <see langword="null"/> per un avviso dell'applicazione.</param>
        public Notifica(string titolo, string testo, string icona, TonoNotifica tono, DateTime ora, object? contesto, SiteId? cantiere = null)
        {
            Titolo = cantiere is { } id && CatalogoCantieri.Trova(id) is { } definizione
                ? $"{definizione.PrefissoNotifiche} {titolo}"
                : titolo;
            Testo = testo;
            Icona = icona;
            Tono = tono;
            Ora = ora;
            Contesto = contesto;
            Cantiere = cantiere;
        }

        /// <summary>Con il prefisso del cantiere, se ne ha uno.</summary>
        public string Titolo { get; }
        public string Testo { get; }

        /// <summary>Glifo di Segoe Fluent Icons.</summary>
        public string Icona { get; }

        public TonoNotifica Tono { get; }
        public DateTime Ora { get; }

        /// <summary>Che cosa aprire al clic: l'evento del bus che l'ha fatta nascere, o una <see cref="DestinazioneNotifica"/>.</summary>
        public object? Contesto { get; }

        /// <summary>Il cantiere da cui viene: il clic, con un altro cantiere attivo, porta prima lì.</summary>
        public SiteId? Cantiere { get; }

        /// <summary>"14:05" se è di oggi, "ieri 14:05", altrimenti "03/12 14:05".</summary>
        public string OraTesto => DescriviOra(Ora, DateTime.Now);

        private bool _letta;
        public bool Letta
        {
            get => _letta;
            set
            {
                if (SetProperty(ref _letta, value)) OnPropertyChanged(nameof(NonLetta));
            }
        }

        public bool NonLetta => !Letta;

        internal static string DescriviOra(DateTime ora, DateTime adesso)
        {
            string hm = ora.ToString("HH:mm", CultureInfo.InvariantCulture);
            if (ora.Date == adesso.Date) return hm;
            if (ora.Date == adesso.Date.AddDays(-1)) return "ieri " + hm;
            return ora.ToString("dd/MM", CultureInfo.InvariantCulture) + " " + hm;
        }
    }

    /// <summary>
    /// Il centro notifiche della campanella in alto a destra (redesign UI, §6.1-septuagies-quater di PROJECT_MEMORY.md):
    /// le ultime notifiche della sessione, lette e non lette. Le notifiche di Windows spariscono dopo pochi secondi, e
    /// con la finestra in vista non si vedono affatto: qui restano finché il programma è aperto.
    ///
    /// <para>
    /// Non salva nulla su disco: alla riapertura del programma si riparte da zero, come per gli avvisi di Windows. Da
    /// usare solo dal thread UI (le voci sono legate alla vista).
    /// </para>
    /// </summary>
    public sealed class CentroNotifiche : ViewModelBase
    {
        /// <summary>Le notifiche più vecchie oltre questo numero escono dall'elenco.</summary>
        internal const int Massimo = 50;

        /// <summary>Il centro notifiche dell'applicazione.</summary>
        public static CentroNotifiche Predefinito { get; } = new();

        /// <summary>Dalla più recente.</summary>
        public ObservableCollection<Notifica> Voci { get; } = [];

        public int NonLette => Voci.Count(v => !v.Letta);

        public bool HaNonLette => NonLette > 0;

        /// <summary>Il numero sul pallino della campanella: oltre 9, "9+".</summary>
        public string TestoNonLette => NonLette > 9 ? "9+" : NonLette.ToString(CultureInfo.InvariantCulture);

        public bool Vuoto => Voci.Count == 0;

        /// <param name="cantiere">Il cantiere da cui viene la notifica (prefisso nel titolo); nullo per un avviso dell'applicazione.</param>
        public Notifica Aggiungi(string titolo, string testo, string icona, TonoNotifica tono, object? contesto = null, DateTime? ora = null,
                                 SiteId? cantiere = null)
        {
            var notifica = new Notifica(titolo, testo, icona, tono, ora ?? DateTime.Now, contesto, cantiere);
            Voci.Insert(0, notifica);
            while (Voci.Count > Massimo) Voci.RemoveAt(Voci.Count - 1);
            AggiornaConteggi();
            return notifica;
        }

        public void SegnaLetta(Notifica notifica)
        {
            if (notifica.Letta) return;
            notifica.Letta = true;
            AggiornaConteggi();
        }

        public void SegnaTutteLette()
        {
            foreach (var v in Voci) v.Letta = true;
            AggiornaConteggi();
        }

        private void AggiornaConteggi()
        {
            OnPropertyChanged(nameof(NonLette));
            OnPropertyChanged(nameof(HaNonLette));
            OnPropertyChanged(nameof(TestoNonLette));
            OnPropertyChanged(nameof(Vuoto));
        }
    }
}
