using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace PersonalAutomationTool.Shell.Infrastruttura
{
    /// <summary>
    /// Aggiornamento incrementale ("delta") di una collezione legata alla UI (§6.1-quinquagies di
    /// PROJECT_MEMORY.md): porta <c>collezione</c> a corrispondere a un nuovo elenco toccando <b>solo</b> gli
    /// elementi aggiunti, rimossi, spostati o cambiati, invece di <c>Clear()</c> e riempimento.
    ///
    /// <para>
    /// <b>Perché.</b> Con <c>Clear()</c> ogni ricarica — anche quando non era cambiato nulla — distruggeva e
    /// ricreava tutti gli elementi a video: la lista lampeggiava vuota, lo scorrimento tornava in cima, la
    /// selezione e le sezioni espanse andavano ricostruite a mano, e WPF rifaceva layout e rendering di
    /// tutto. Qui una ricarica identica non genera alcuna notifica, e un elemento rimasto conserva la
    /// propria istanza (quindi selezione ed espansione).
    /// </para>
    ///
    /// <para>
    /// Due modalità per gli elementi rimasti: <c>aggiorna</c> copia i valori nuovi nell'istanza esistente
    /// (per modelli che notificano le proprie proprietà); senza, se <c>uguali</c> dice che sono diversi,
    /// l'elemento viene sostituito al suo posto (notifica <c>Replace</c> di quel solo elemento).
    /// </para>
    /// </summary>
    public static class SincronizzazioneCollezione
    {
        /// <param name="collezione">La collezione a video. Va chiamato sul suo thread (UI).</param>
        /// <param name="nuovi">Il nuovo elenco, nell'ordine desiderato.</param>
        /// <param name="chiave">Identità di un elemento (es. il percorso della cartella). Chiavi ripetute ammesse: si abbinano in ordine.</param>
        /// <param name="aggiorna">Facoltativo: copia i valori di un elemento nuovo in quello esistente con la stessa chiave.</param>
        /// <param name="uguali">Facoltativo, usato solo senza <paramref name="aggiorna"/>: falso se l'elemento esistente va sostituito.</param>
        /// <returns>Vero se la collezione è stata modificata.</returns>
        public static bool Applica<T, TChiave>(
            ObservableCollection<T> collezione,
            IReadOnlyList<T> nuovi,
            Func<T, TChiave> chiave,
            Action<T, T>? aggiorna = null,
            Func<T, T, bool>? uguali = null)
            where T : class
            where TChiave : notnull
        {
            ArgumentNullException.ThrowIfNull(collezione);
            ArgumentNullException.ThrowIfNull(nuovi);
            ArgumentNullException.ThrowIfNull(chiave);

            var disponibili = new Dictionary<TChiave, Queue<T>>();
            foreach (var esistente in collezione)
            {
                var k = chiave(esistente);
                if (!disponibili.TryGetValue(k, out var coda))
                {
                    coda = new Queue<T>();
                    disponibili[k] = coda;
                }
                coda.Enqueue(esistente);
            }

            // Elemento finale per ogni posizione: l'istanza esistente quando la chiave c'era già.
            var finali = new List<T>(nuovi.Count);
            var daSostituire = new HashSet<int>();
            foreach (var nuovo in nuovi)
            {
                if (disponibili.TryGetValue(chiave(nuovo), out var coda) && coda.Count > 0)
                {
                    var esistente = coda.Dequeue();
                    if (aggiorna != null)
                    {
                        aggiorna(esistente, nuovo);
                        finali.Add(esistente);
                    }
                    else if (uguali != null && !uguali(esistente, nuovo))
                    {
                        daSostituire.Add(finali.Count);
                        finali.Add(esistente); // sostituito dopo l'allineamento, al suo posto
                    }
                    else
                    {
                        finali.Add(esistente);
                    }
                }
                else
                {
                    finali.Add(nuovo);
                }
            }

            bool modificata = false;
            var tenuti = new HashSet<object?>(ReferenceEqualityComparer.Instance);
            foreach (var elemento in finali) tenuti.Add(elemento);

            for (int i = collezione.Count - 1; i >= 0; i--)
            {
                if (tenuti.Contains(collezione[i])) continue;
                collezione.RemoveAt(i);
                modificata = true;
            }

            for (int i = 0; i < finali.Count; i++)
            {
                var atteso = finali[i];
                if (i < collezione.Count && ReferenceEquals(collezione[i], atteso)) continue;

                int attuale = IndiceDi(collezione, atteso, i + 1);
                if (attuale >= 0) collezione.Move(attuale, i);
                else collezione.Insert(i, atteso);
                modificata = true;
            }

            foreach (int indice in daSostituire)
            {
                collezione[indice] = nuovi[indice];
                modificata = true;
            }

            return modificata;
        }

        private static int IndiceDi<T>(ObservableCollection<T> collezione, T elemento, int da) where T : class
        {
            for (int i = da; i < collezione.Count; i++)
            {
                if (ReferenceEquals(collezione[i], elemento)) return i;
            }
            return -1;
        }
    }
}
