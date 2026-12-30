using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media.Imaging;
using PersonalAutomationTool.Sites.ImcFiorenza.TimbroFirma;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Documenti
{
    public enum TipoCampo
    {
        Testo,

        /// <summary>Testo su più righe: Invio va a capo.</summary>
        TestoLungo,

        /// <summary>Un giorno; il documento lo scrive per esteso.</summary>
        Data,

        /// <summary>Ore e minuti, es. 1:30.</summary>
        Ora,

        /// <summary>Una voce di un elenco, come i menu a tendina del foglio Excel.</summary>
        Scelta,

        /// <summary>Una casella da spuntare: il valore è <see cref="CampoDocumento.Spuntata"/> o vuoto.</summary>
        Casella,
    }

    /// <summary>
    /// Un campo da compilare: dove sta sulla pagina e come ci si scrive. Le misure sono in punti (1/72 di pollice) dall'angolo in
    /// alto a sinistra della pagina, così il campo a video cade esattamente su quello stampato.
    /// </summary>
    /// <param name="Id">La cella (es. <c>D10</c>) o il nome del campo; unico nel documento.</param>
    /// <param name="Etichetta">Il nome per chi compila, usato anche negli avvisi.</param>
    public sealed record CampoDocumento(string Id, string Etichetta, TipoCampo Tipo, Rect Riquadro)
    {
        /// <summary>Il valore di una <see cref="TipoCampo.Casella"/> spuntata.</summary>
        public const string Spuntata = "x";

        /// <summary>Si compila scrivendo, non scegliendo o spuntando.</summary>
        public bool Scritto => Tipo is not (TipoCampo.Scelta or TipoCampo.Casella);

        /// <summary>Come va scritto, dove non è un testo qualunque; altrimenti vuoto.</summary>
        public string Aiuto => Tipo switch
        {
            TipoCampo.Data => "scrivi il giorno come 23/12/2026",
            TipoCampo.Ora => "scrivi ore e minuti come 1:30, fino a 23:59",
            _ => string.Empty,
        };

        public string Carattere { get; init; } = "Arial";

        /// <summary>L'altezza del carattere sulla pagina, in punti.</summary>
        public double Corpo { get; init; } = 12;

        /// <summary>Di quanti mezzi punti di Excel si può rimpicciolire il carattere, se il testo è lungo (<see cref="AdattamentoTesto"/>); 0 per mai.</summary>
        internal int Passi { get; init; }

        /// <summary>Quanto vale sulla pagina ognuno di quei passi, in punti.</summary>
        internal double Passo { get; init; } = AdattamentoTesto.Passo;

        public bool Grassetto { get; init; }

        /// <summary>Il testo va a capo da solo a fine riga.</summary>
        public bool ACapo { get; init; }

        public HorizontalAlignment Orizzontale { get; init; } = HorizontalAlignment.Left;

        public VerticalAlignment Verticale { get; init; } = VerticalAlignment.Center;

        /// <summary>Che cosa c'è scritto nel modello prima di compilare.</summary>
        public string Iniziale { get; init; } = string.Empty;

        /// <summary>
        /// Il campo chiede chi fa il lavoro, e questo è il suo nome come lo vuole il modulo: se nel modello è vuoto si presenta già
        /// scritto con il tecnico del profilo, e resta modificabile. Null per gli altri campi.
        /// </summary>
        public Func<ProfiloFiorenza, string>? DalProfilo { get; init; }

        /// <summary>Come si presenta prima di compilare: ciò che è scritto nel modello, che vince sempre, o il tecnico del profilo.</summary>
        public string Partenza(ProfiloFiorenza profilo) => DalProfilo is { } nome && Iniziale.Length == 0 ? nome(profilo) : Iniziale;

        /// <summary>Le voci di una <see cref="TipoCampo.Scelta"/>, nell'ordine del modello. Una voce vuota lascia il campo vuoto.</summary>
        public IReadOnlyList<string> Scelte { get; init; } = [];
    }

    /// <summary>Un modello letto da «Blueprints» e pronto da compilare.</summary>
    /// <param name="File">Il percorso del modello.</param>
    /// <param name="Contenuto">I byte letti: il documento finale nasce da questi, non da una seconda lettura.</param>
    /// <param name="Impronta">SHA-256 di <paramref name="Contenuto"/>, per accorgersi se il modello cambia.</param>
    /// <param name="Pagina">La pagina con i campi vuoti, com'è stampata.</param>
    /// <param name="Formato">Larghezza e altezza della pagina in punti.</param>
    public sealed record ModelloAperto(string File, byte[] Contenuto, string Impronta, BitmapSource Pagina, Size Formato,
                                       IReadOnlyList<CampoDocumento> Campi)
    {
        /// <summary>Il riquadro «Timbro e Firma» di ISCOT, riconosciuto in questo modello; null se non c'è.</summary>
        public SpazioTimbro? SpazioTimbro { get; init; }

        /// <summary>Perché il documento dovrebbe avere quel riquadro ma non lo si riconosce; altrimenti null.</summary>
        public string? ProblemaTimbro { get; init; }
    }

    /// <summary>Un documento finito e già controllato.</summary>
    /// <param name="Excel">La cartella di lavoro compilata, per i documenti che nascono da Excel; altrimenti null.</param>
    public sealed record DocumentoGenerato(byte[] Pdf, byte[]? Excel)
    {
        /// <summary>CID e firma che ci sono davvero, nel riquadro di ISCOT.</summary>
        public TimbroIscot Timbro { get; init; } = TimbroIscot.Vuoto;
    }

    /// <summary>Un documento che il programma sa compilare. Tutti i metodi si possono chiamare da qualunque thread.</summary>
    public interface IDocumento
    {
        string Titolo { get; }

        /// <summary>L'estensione del file Excel compilato, con il punto, se oltre al PDF si può salvare; altrimenti null.</summary>
        string? EstensioneExcel { get; }

        /// <summary>Cerca il modello nella cartella «Blueprints» e lo prepara. Lancia <see cref="DocumentoException"/> se manca o non è quello atteso.</summary>
        Task<ModelloAperto> ApriAsync(string blueprints, CancellationToken annullamento);

        /// <summary>
        /// Compila il modello e controlla il risultato: fuori dai campi dev'essere identico al modello, e ogni testo deve entrare
        /// nel suo riquadro. Altrimenti <see cref="DocumentoException"/>, e nessun documento.
        /// </summary>
        /// <param name="valori">I valori per <see cref="CampoDocumento.Id"/>; un campo assente è vuoto.</param>
        /// <param name="timbro">CID e firma per il riquadro di ISCOT; <see cref="TimbroIscot.Vuoto"/> per lasciarlo com'è. Se il modello non ne ha uno
        /// riconosciuto è un errore: mai una firma nel posto sbagliato.</param>
        Task<DocumentoGenerato> GeneraAsync(ModelloAperto modello, IReadOnlyDictionary<string, string> valori, TimbroIscot timbro, CancellationToken annullamento);

        /// <summary>Nel documento c'è il riquadro «Timbro e Firma» di ISCOT.</summary>
        bool ConTimbro => false;

        /// <summary>
        /// L'altezza del carattere con cui <paramref name="testo"/> sta nel campo, in punti; null se non ci sta. Serve mentre si
        /// scrive: a decidere è sempre il controllo di <see cref="GeneraAsync"/>. Dal thread UI.
        /// </summary>
        double? Corpo(CampoDocumento campo, string testo);

        /// <summary>Scrivendo <paramref name="testo"/>, il campo va a capo da solo: nel modello, o perché altrimenti non ci starebbe. Dal thread UI.</summary>
        bool ACapo(CampoDocumento campo, string testo) => campo.ACapo;

        /// <summary>
        /// Come il testo di un campo finirà nel documento: una data per esteso, una scritta del modulo che non si può togliere. Uguale
        /// se non c'è nulla da sistemare; null se non si capisce (vedi <see cref="CampoDocumento.Aiuto"/>).
        /// </summary>
        string? Riscrivi(CampoDocumento campo, string testo);

        /// <summary>Che cosa sapere su una voce scelta, prima di stampare; null se nulla.</summary>
        string? Avviso(CampoDocumento campo, string valore);

        /// <summary>Il nome proposto per il file, senza estensione.</summary>
        string NomeProposto(IReadOnlyDictionary<string, string> valori);

        /// <summary>I campi in cui il documento dice quali apparati si sono sostituiti; null se non ne parla.</summary>
        ComponentiDocumento? Componenti => null;
    }

    /// <summary>Un problema da mostrare a chi compila così com'è, con i campi da correggere se ce ne sono.</summary>
    public sealed class DocumentoException : Exception
    {
        public DocumentoException(string messaggio, IReadOnlyCollection<string>? campi = null, Exception? causa = null) : base(messaggio, causa) =>
            Campi = campi ?? [];

        /// <summary>Gli <see cref="CampoDocumento.Id"/> da correggere.</summary>
        public IReadOnlyCollection<string> Campi { get; }
    }
}
