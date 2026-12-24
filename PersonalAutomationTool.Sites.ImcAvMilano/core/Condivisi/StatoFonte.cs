using System;
using System.Collections.Generic;

namespace PersonalAutomationTool.Sites.ImcAvMilano.Core.Condivisi
{
    /// <summary>Da dove vengono i dati che il programma sta usando.</summary>
    public enum OrigineDati
    {
        /// <summary>Attivazione appena cominciata: si usa la copia locale mentre SharePoint si legge.</summary>
        InLettura,
        /// <summary>L'ultima lettura della cartella condivisa è riuscita.</summary>
        SharePoint,
        /// <summary>SharePoint non è leggibile: si usa ciò che c'è già sul PC.</summary>
        MemoriaLocale,
    }

    /// <summary>Lo stato di una fonte di dati condivisi (treni, mail) in un certo istante. Immutabile.</summary>
    /// <param name="AggiornataAlle">Quando SharePoint è stato letto con successo l'ultima volta in questa attivazione.</param>
    /// <param name="Motivo">Perché non si usa SharePoint, in poche parole; null se lo si usa.</param>
    /// <param name="ModificheLocali">Le voci cambiate a mano su questo PC che su SharePoint sono diverse.</param>
    /// <param name="FileRaggiunto">In ripiego: il file è stato letto, ma non si è potuto usare (non valido, copia locale bloccata).</param>
    /// <param name="FileAssente">In ripiego: la cartella condivisa si legge, ma il file nessuno ce l'ha ancora messo.</param>
    public sealed record StatoFonte(OrigineDati Origine, DateTime? AggiornataAlle, string? Motivo, IReadOnlyList<string> ModificheLocali,
                                    bool FileRaggiunto = false, bool FileAssente = false)
    {
        public static StatoFonte Iniziale { get; } = new(OrigineDati.InLettura, null, null, []);
    }

    /// <summary>
    /// L'origine dei treni o delle mail è cambiata, o SharePoint è stato appena riletto. Sul bus di Milano: la pubblica
    /// <see cref="SincronizzazioneSharePoint"/>, la mostrano barra di stato, Database e Destinatari mail.
    /// </summary>
    /// <param name="Strumenti">Gli strumenti di misura; null se non li si legge.</param>
    public sealed record OrigineDatiCambiata(StatoFonte Treni, StatoFonte Mail, bool LetturaInCorso, StatoFonte? Strumenti = null);
}
