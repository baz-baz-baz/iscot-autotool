using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Data.Sqlite;
using PersonalAutomationTool.Shell.Infrastruttura;

namespace PersonalAutomationTool.Sites.ImcAvMilano.Core.Condivisi
{
    /// <summary>
    /// Un file della cartella condivisa e la copia locale che alimenta. Sa validarlo, fonderlo nella copia locale senza perdere
    /// le modifiche fatte a mano, e tenere uno <b>snapshot</b>: gli ultimi byte validi ricevuti, in
    /// <c>sites\imc_av_milano\condivisi\</c>. Lo snapshot è il termine di paragone che distingue «SharePoint è cambiato» da
    /// «qualcuno ha modificato qui».
    ///
    /// <para>Non thread-safe: la usa solo <see cref="SincronizzazioneSharePoint"/>, un'operazione alla volta.</para>
    /// </summary>
    internal abstract class FonteCondivisa(string nome, string nomeFile, string cartellaSnapshot)
    {
        internal const string NomeCartellaSnapshot = "condivisi";

        /// <summary>Per il log e per i messaggi, es. <c>Treni</c>.</summary>
        public string Nome { get; } = nome;

        /// <summary>Il file nella cartella condivisa.</summary>
        public string NomeFile { get; } = nomeFile;

        /// <summary>
        /// Vero se nella cartella condivisa il file può non esserci ancora: non è un guasto, e quando qualcuno lo metterà lo dirà il watcher.
        /// </summary>
        public virtual bool PuoMancare => false;

        /// <summary>L'impronta dell'ultimo contenuto applicato; null se non se n'è ancora applicato nessuno.</summary>
        public string? Impronta { get; private set; }

        public StatoFonte Stato { get; set; } = StatoFonte.Iniziale;

        public LettoreFileSincronizzato Lettore { get; init; } = new();

        protected string CartellaSnapshot { get; } = cartellaSnapshot;

        private string PercorsoSnapshot => Path.Combine(CartellaSnapshot, NomeFile);

        /// <summary>La copia locale manca o è vuota: si riempie anche se SharePoint non è cambiato.</summary>
        public abstract bool LocaleVuota();

        /// <summary>La copia locale è stata ricreata da zero dopo l'ultimo aggiornamento: ci si rimette l'ultima versione ricevuta.</summary>
        protected virtual bool LocaleRicreata() => LocaleVuota();

        /// <summary>
        /// Valida <paramref name="contenuto"/> e lo fonde nella copia locale. O riesce per intero o non cambia nulla.
        /// </summary>
        /// <exception cref="InvalidDataException">Il contenuto non è valido: il messaggio dice che cosa non va.</exception>
        protected abstract void Applica(byte[] contenuto, bool vinceSharePoint);

        /// <summary>Ricorda <paramref name="contenuto"/>, già applicato in passato, come termine di paragone.</summary>
        /// <exception cref="InvalidDataException">Lo snapshot è rovinato.</exception>
        protected abstract void Ricorda(byte[] contenuto);

        /// <summary>Le voci che differiscono dall'ultima versione di SharePoint; vuoto se non se ne conosce ancora una.</summary>
        public abstract IReadOnlyList<string> ModificheLocali();

        /// <summary>
        /// All'attivazione: l'ultima versione ricevuta da SharePoint, se c'è. Torna nella copia locale se questa era sparita,
        /// così anche senza rete si riparte dagli ultimi dati buoni. Uno snapshot rovinato si ignora.
        /// </summary>
        public void CaricaSnapshot()
        {
            try
            {
                if (!File.Exists(PercorsoSnapshot)) return;
                byte[] contenuto = File.ReadAllBytes(PercorsoSnapshot);
                if (LocaleRicreata()) Applica(contenuto, vinceSharePoint: false);
                else Ricorda(contenuto);
                Impronta = ContenutoLetto.CalcolaImpronta(contenuto);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or SqliteException)
            {
                AnomalieMilano.Registra($"Dati condivisi · {Nome}: snapshot locale illeggibile, si riparte da SharePoint", ex);
            }
        }

        /// <summary>Applica una versione letta da SharePoint e ne aggiorna lo snapshot.</summary>
        public void Accetta(ContenutoLetto contenuto, bool vinceSharePoint)
        {
            Applica(contenuto.Byte, vinceSharePoint);
            Impronta = contenuto.Impronta;

            try
            {
                ScritturaAtomica.Scrivi(PercorsoSnapshot, contenuto.Byte);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // I dati ci sono già: senza snapshot nuovo, al prossimo avvio il confronto riparte da quello di prima.
                AnomalieMilano.Registra($"Dati condivisi · {Nome}: snapshot locale non scritto", ex);
            }
        }
    }
}
