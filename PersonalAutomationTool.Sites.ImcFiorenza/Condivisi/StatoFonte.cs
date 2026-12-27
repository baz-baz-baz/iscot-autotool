using System;
using System.Collections.Generic;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Condivisi
{
    /// <summary>Da dove vengono i dati che Fiorenza sta usando.</summary>
    public enum OrigineDati
    {
        /// <summary>Attivazione appena cominciata: si usa il database locale mentre SharePoint si legge.</summary>
        InLettura,
        /// <summary>L'ultima lettura della cartella condivisa è riuscita.</summary>
        SharePoint,
        /// <summary>SharePoint non è leggibile: si usa ciò che c'è già nel database del cantiere.</summary>
        MemoriaLocale,
        /// <summary>Il database del cantiere non si apre: non c'è dove mettere i dati, né una copia da usare.</summary>
        NonDisponibile,
    }

    /// <summary>Lo stato di una fonte di dati condivisi (treni, mail) in un certo istante. Immutabile.</summary>
    /// <param name="AggiornataAlle">Quando SharePoint è stato letto con successo l'ultima volta, anche in un avvio precedente.</param>
    /// <param name="Motivo">Perché non si usa SharePoint, in poche parole; null se lo si usa.</param>
    /// <param name="ModificheLocali">Le voci cambiate a mano su questo PC che su SharePoint sono diverse.</param>
    /// <param name="FileRaggiunto">In ripiego: il file è stato letto, ma non si è potuto usare (non valido, database bloccato).</param>
    /// <param name="FileAssente">In ripiego: la cartella condivisa si legge, ma il file nessuno ce l'ha ancora messo.</param>
    /// <param name="DaControllare">Voci valide ma strane, ognuna con il perché: le si usa lo stesso. Null se nessuno le ha cercate.</param>
    public sealed record StatoFonte(OrigineDati Origine, DateTime? AggiornataAlle, string? Motivo, IReadOnlyList<string> ModificheLocali,
                                    bool FileRaggiunto = false, bool FileAssente = false, IReadOnlyList<string>? DaControllare = null)
    {
        public static StatoFonte Iniziale { get; } = new(OrigineDati.InLettura, null, null, []);
        public static StatoFonte NonDisponibile { get; } = new(OrigineDati.NonDisponibile, null, null, []);
    }

    /// <summary>
    /// L'origine dei treni o delle mail è cambiata, o SharePoint è stato appena riletto. Sul bus di Fiorenza, che nasce e
    /// finisce con la sua attivazione.
    /// </summary>
    /// <param name="Mail">La rubrica.</param>
    /// <param name="Destinatari">Chi riceve le mail «DDC &amp; Report»; null se non lo si sa ancora.</param>
    /// <param name="Strumenti">Gli strumenti di misura; null se non li si legge.</param>
    /// <param name="Consegna">Chi riceve le mail «Consegna materiale»; null se non lo si sa ancora.</param>
    public sealed record OrigineDatiCambiata(StatoFonte Treni, StatoFonte Mail, bool LetturaInCorso, StatoFonte? Destinatari = null, StatoFonte? Strumenti = null, StatoFonte? Consegna = null);

    /// <summary>Righe del database del cantiere scritte: da SharePoint, o a mano in Sviluppo › Database.</summary>
    /// <param name="Tabella">Quella cambiata, se la si conosce.</param>
    public sealed record DatiFiorenzaModificati(string? Tabella, bool DaSharePoint);
}
