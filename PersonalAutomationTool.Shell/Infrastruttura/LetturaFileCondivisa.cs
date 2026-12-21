using System;
using System.IO;
using System.Threading;

namespace PersonalAutomationTool.Shell.Infrastruttura
{
    /// <summary>
    /// Lettura "a zero lock" di un file che altri stanno usando — tipicamente un <c>.xlsx</c> aperto in
    /// Excel da un collega, in una cartella OneDrive/SharePoint (§6.1-quadragies-novies di
    /// PROJECT_MEMORY.md).
    ///
    /// <para>
    /// <b>Il file non viene mai consegnato alla libreria di parsing.</b> Viene aperto in sola lettura con
    /// la condivisione più ampia che Windows consente (<c>FileShare.ReadWrite | FileShare.Delete</c>:
    /// chiunque altro può aprirlo, scriverlo, rinominarlo o cancellarlo mentre lo leggiamo), i suoi byte
    /// vengono copiati in un <see cref="MemoryStream"/>, e l'handle sul disco si chiude <b>prima</b> che
    /// cominci l'interpretazione. L'aggancio al file dura quindi il tempo di una copia (millisecondi per
    /// un file di qualche centinaio di KB), non quello del parsing; e nessuna libreria può aprirlo per
    /// conto suo con una condivisione più restrittiva. È il motivo per cui un collega che salva da Excel
    /// non riceve mai "file in uso" a causa di questa applicazione.
    /// </para>
    ///
    /// <para>
    /// <b>Riprova con backoff, solo per ciò che passa da solo.</b> Nell'istante esatto in cui arriva la
    /// notifica di modifica Excel può avere il file ancora agganciato (violazione di condivisione), può
    /// trovarsi a metà della sequenza "rinomina l'originale, rinomina il temporaneo al suo posto" (file
    /// momentaneamente assente) oppure il client di sincronizzazione può star ancora scrivendo (pacchetto
    /// zip troncato, illeggibile). Sono condizioni che durano centinaia di millisecondi: si attende
    /// 250 ms, poi 500, poi 1000. Un accesso negato per permessi o una cartella che non esiste più non
    /// migliorano aspettando e falliscono subito.
    /// </para>
    /// </summary>
    public static class LetturaFileCondivisa
    {
        /// <summary>Tentativi complessivi (il primo più le riprove): circa 1,75 s di attesa cumulativa nel caso peggiore.</summary>
        public const int TentativiPredefiniti = 4;

        /// <summary>Attesa prima della prima riprova; raddoppia a ogni tentativo successivo.</summary>
        public const int AttesaInizialePredefinitaMs = 250;

        private const int DimensioneBufferCopia = 64 * 1024;

        /// <summary>
        /// Copia l'intero contenuto di <paramref name="percorso"/> in memoria e chiude subito il file.
        /// Il flusso restituito è posizionato all'inizio e appartiene al chiamante.
        /// </summary>
        public static MemoryStream CopiaInMemoria(string percorso)
        {
            using var file = new FileStream(percorso, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete, DimensioneBufferCopia, FileOptions.SequentialScan);

            long lunghezza = file.Length;
            var memoria = new MemoryStream(lunghezza is > 0 and < int.MaxValue ? (int)lunghezza : 0);
            file.CopyTo(memoria, DimensioneBufferCopia);
            memoria.Position = 0;
            return memoria;
        }

        /// <summary>
        /// Copia il file in memoria e lo passa a <paramref name="interpreta"/>, riprovando con backoff
        /// finché l'errore è transitorio (vedi <see cref="EErroreTransitorio"/>, più quanto indicato da
        /// <paramref name="ancheTransitorio"/>). All'ultimo tentativo l'eccezione originale si propaga
        /// intatta, con il suo messaggio di sistema, per la diagnostica.
        /// </summary>
        /// <param name="interpreta">Riceve la copia in memoria, già posizionata all'inizio. Il file su disco è già chiuso.</param>
        /// <param name="ancheTransitorio">
        /// Errori dell'interpretazione da trattare come transitori — per un <c>.xlsx</c>, un pacchetto
        /// che non si apre perché il file è ancora in scrittura.
        /// </param>
        /// <param name="attendi">Sostituibile solo dai test, per non aspettare davvero.</param>
        public static T LeggiEInterpreta<T>(
            string percorso,
            Func<MemoryStream, T> interpreta,
            Func<Exception, bool>? ancheTransitorio = null,
            int tentativi = TentativiPredefiniti,
            int attesaInizialeMs = AttesaInizialePredefinitaMs,
            Action<int>? attendi = null)
        {
            ArgumentNullException.ThrowIfNull(percorso);
            ArgumentNullException.ThrowIfNull(interpreta);
            if (tentativi < 1) throw new ArgumentOutOfRangeException(nameof(tentativi));

            int attesa = attesaInizialeMs;
            for (int tentativo = 1; ; tentativo++)
            {
                try
                {
                    using MemoryStream copia = CopiaInMemoria(percorso);
                    return interpreta(copia);
                }
                catch (Exception ex) when (tentativo < tentativi &&
                                           (EErroreTransitorio(ex) || ancheTransitorio?.Invoke(ex) == true))
                {
                    (attendi ?? Thread.Sleep)(attesa);
                    attesa *= 2;
                }
            }
        }

        /// <summary>
        /// Vero per gli errori di accesso al file che tipicamente spariscono da soli entro un secondo.
        /// L'ordine dei casi conta: <see cref="DirectoryNotFoundException"/> e
        /// <see cref="FileNotFoundException"/> sono a loro volta <see cref="IOException"/>.
        /// </summary>
        public static bool EErroreTransitorio(Exception eccezione) => eccezione switch
        {
            // La cartella non c'è più (sincronizzazione scollegata, unità di rete persa): non torna da sola.
            DirectoryNotFoundException => false,
            // Il file manca per un istante durante il salvataggio di Excel, fra le due rinomine.
            FileNotFoundException => true,
            // Violazione di condivisione o di blocco, lettura interrotta.
            IOException => true,
            // Pacchetto zip troncato: il file è ancora in scrittura.
            InvalidDataException => true,
            _ => false,
        };
    }
}
