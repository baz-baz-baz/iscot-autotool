using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Text;

namespace PersonalAutomationTool.Sites.ImcAvMilano.Modules.Verifiche
{
    /// <summary>
    /// Motore di confronto fra lo stato a video del modulo VERIFICHE e una nuova lettura dei file Excel
    /// (§6.1-quadragies-novies di PROJECT_MEMORY.md). Nessuna dipendenza da WPF né dal disco: tutto ciò che
    /// decide "cosa è cambiato" è qui, ed è verificato da <c>VerificheDiffTests</c>.
    ///
    /// <para>
    /// <b>La chiave di una riga è il suo contenuto, non la sua posizione.</b> Flotta, treno e loco come
    /// scritti nel foglio e testo dell'avaria, normalizzati (spazi e maiuscole). Il numero di riga Excel
    /// non può farne parte: togliere la riga 5 sposta di uno tutte le successive, e un confronto per
    /// posizione le vedrebbe tutte "rimosse e riaggiunte". Il file di provenienza nemmeno: "Verifica
    /// Eseguita" <b>rinomina</b> il file a ogni archiviazione (<c>VerificheArchivioNaming</c>), e ogni riga
    /// sembrerebbe nuova.
    /// </para>
    ///
    /// <para>
    /// <b>Multiinsieme, non insieme.</b> Nei file reali esistono righe identiche (stesso treno, stessa
    /// loco, stessa avaria, inserite due volte): ogni chiave conta le proprie occorrenze, così una delle
    /// due copie che sparisce è una rimozione, non "nessuna variazione".
    /// </para>
    ///
    /// <para>
    /// <b>Le righe rimaste sono le stesse istanze di prima.</b> Il confronto non sostituisce gli oggetti
    /// che non sono cambiati: ne aggiorna la provenienza (file e numero di riga, che possono essere
    /// cambiati) e li rimette al loro posto. Per la tabella a video significa nessuna riga ricostruita,
    /// nessuno sfarfallio, scorrimento e selezione intatti; per "Verifica Eseguita" significa che il
    /// numero di riga usato per archiviare è sempre quello dell'ultima lettura.
    /// </para>
    /// </summary>
    internal static class VerificheDiff
    {
        /// <summary>Risultato di un confronto.</summary>
        /// <param name="Righe">Il nuovo elenco, nell'ordine del file: istanze riusate per le righe rimaste, nuove per le aggiunte.</param>
        /// <param name="Aggiunte">Righe che prima non c'erano, nell'ordine del file.</param>
        /// <param name="Rimosse">Righe che non ci sono più, nell'ordine che avevano.</param>
        internal sealed record Esito(
            IReadOnlyList<VerificheModel> Righe,
            IReadOnlyList<VerificheModel> Aggiunte,
            IReadOnlyList<VerificheModel> Rimosse)
        {
            /// <summary>
            /// Falso quando il file è stato solo aperto e risalvato, o riordinato: nessuna notifica,
            /// nessuna evidenziazione.
            /// </summary>
            public bool HaVariazioni => Aggiunte.Count > 0 || Rimosse.Count > 0;
        }

        /// <summary>Che cosa fare di una nuova lettura di una flotta.</summary>
        internal enum Decisione
        {
            /// <summary>La lettura è attendibile: confrontarla con lo stato a video e applicarla.</summary>
            Applica,

            /// <summary>La lettura non è attendibile: lo stato a video resta quello precedente.</summary>
            Scarta,

            /// <summary>
            /// Non c'è più alcun file sorgente, dove prima c'era: può essere vero, o può essere l'istante
            /// del salvataggio di Excel in cui il file è rinominato. Lo stato resta quello precedente
            /// finché una seconda lettura non lo conferma.
            /// </summary>
            AttendiConferma,
        }

        /// <summary>
        /// Chiave di contenuto di una riga. Usa il treno <b>grezzo</b> del foglio quando c'è: per la flotta
        /// 1000 quello mostrato a video viene sostituito con il numero risolto dal database, che non deve
        /// poter far sembrare cambiata una riga identica.
        /// </summary>
        internal static string Chiave(VerificheModel riga)
        {
            string treno = string.IsNullOrEmpty(riga.SourceTreno) ? riga.Treno : riga.SourceTreno;
            string loco = string.IsNullOrEmpty(riga.SourceLoco) ? riga.Loco : riga.SourceLoco;

            return string.Join('\u001F', riga.FleetIdentifier, Normalizza(treno), Normalizza(loco), Normalizza(riga.Avaria));
        }

        /// <summary>
        /// Spazi iniziali, finali e ripetuti (compresi gli a capo dentro la cella) ridotti a uno, e
        /// maiuscole: una cella ritoccata solo in questo non è una verifica diversa.
        /// </summary>
        internal static string Normalizza(string? testo)
        {
            if (string.IsNullOrWhiteSpace(testo)) return string.Empty;

            var risultato = new StringBuilder(testo.Length);
            bool spazioInSospeso = false;
            foreach (char c in testo.Trim())
            {
                if (char.IsWhiteSpace(c))
                {
                    spazioInSospeso = true;
                    continue;
                }

                if (spazioInSospeso) risultato.Append(' ');
                spazioInSospeso = false;
                risultato.Append(char.ToUpperInvariant(c));
            }

            return risultato.ToString();
        }

        /// <summary>
        /// Confronta lo stato precedente (<paramref name="precedenti"/>, solo righe reali: niente barre
        /// rosse) con una nuova lettura. Le istanze di <paramref name="precedenti"/> rimaste vengono
        /// aggiornate con la provenienza e il testo della nuova lettura e riusate.
        /// </summary>
        internal static Esito Confronta(IReadOnlyList<VerificheModel> precedenti, IReadOnlyList<VerificheModel> nuove)
        {
            ArgumentNullException.ThrowIfNull(precedenti);
            ArgumentNullException.ThrowIfNull(nuove);

            var disponibili = new Dictionary<string, Queue<VerificheModel>>(StringComparer.Ordinal);
            foreach (var riga in precedenti)
            {
                string chiave = Chiave(riga);
                if (!disponibili.TryGetValue(chiave, out var coda))
                {
                    coda = new Queue<VerificheModel>();
                    disponibili[chiave] = coda;
                }
                coda.Enqueue(riga);
            }

            var righe = new List<VerificheModel>(nuove.Count);
            var aggiunte = new List<VerificheModel>();
            var riusate = new HashSet<VerificheModel>(ReferenceEqualityComparer.Instance);

            foreach (var nuova in nuove)
            {
                if (disponibili.TryGetValue(Chiave(nuova), out var coda) && coda.Count > 0)
                {
                    var esistente = coda.Dequeue();
                    AggiornaDallaNuovaLettura(esistente, nuova);
                    righe.Add(esistente);
                    riusate.Add(esistente);
                }
                else
                {
                    righe.Add(nuova);
                    aggiunte.Add(nuova);
                }
            }

            var rimosse = precedenti.Where(p => !riusate.Contains(p)).ToList();
            return new Esito(righe, aggiunte, rimosse);
        }

        /// <summary>
        /// Una riga rimasta prende dalla nuova lettura tutto ciò che può essere cambiato senza cambiarne
        /// l'identità: provenienza (file rinominato, riga spostata) e testo esatto (spazi, maiuscole, treno
        /// risolto dal database).
        /// </summary>
        private static void AggiornaDallaNuovaLettura(VerificheModel esistente, VerificheModel nuova)
        {
            esistente.SourceFilePath = nuova.SourceFilePath;
            esistente.SourceRowNumber = nuova.SourceRowNumber;
            esistente.SourceTreno = nuova.SourceTreno;
            esistente.SourceLoco = nuova.SourceLoco;
            esistente.Treno = nuova.Treno;
            esistente.Loco = nuova.Loco;
            esistente.Avaria = nuova.Avaria;
        }

        /// <summary>
        /// Porta <paramref name="collezione"/> — quella legata alla tabella a video, che può contenere
        /// barre rosse di aggiornamenti precedenti — a corrispondere a <see cref="Esito.Righe"/>, con il
        /// minimo di operazioni e <b>senza mai svuotarla</b>: niente <c>Clear()</c>, quindi niente tabella
        /// che lampeggia vuota e niente scorrimento che torna in cima.
        ///
        /// <para>
        /// Le righe rimosse, se <paramref name="conBarreRosse"/>, non escono dalla collezione: diventano
        /// <see cref="StatoVisivoVerifica.Rimossa"/> esattamente dove si trovano, così la barra rossa compare
        /// nel punto in cui la verifica stava. Le barre rosse già presenti restano dove sono e vengono
        /// scavalcate nell'allineamento. Senza barre rosse (prima lettura) le rimosse escono e basta.
        /// </para>
        /// </summary>
        internal static void Applica(ObservableCollection<VerificheModel> collezione, Esito esito, bool conBarreRosse)
        {
            ArgumentNullException.ThrowIfNull(collezione);
            ArgumentNullException.ThrowIfNull(esito);

            var rimosse = new HashSet<VerificheModel>(esito.Rimosse, ReferenceEqualityComparer.Instance);
            for (int i = collezione.Count - 1; i >= 0; i--)
            {
                var riga = collezione[i];
                if (!rimosse.Contains(riga)) continue;

                if (conBarreRosse) riga.StatoVisivo = StatoVisivoVerifica.Rimossa;
                else collezione.RemoveAt(i);
            }

            int posizione = 0;
            foreach (var riga in esito.Righe)
            {
                while (posizione < collezione.Count && collezione[posizione].IsRimossa) posizione++;

                if (posizione < collezione.Count && ReferenceEquals(collezione[posizione], riga))
                {
                    posizione++;
                    continue;
                }

                int attuale = IndiceDi(collezione, riga, posizione + 1);
                if (attuale >= 0) collezione.Move(attuale, posizione);
                else collezione.Insert(posizione, riga);
                posizione++;
            }

            // Righe reali oltre l'ultima attesa: non dovrebbero esistere (le rimosse sono già state
            // trattate sopra), ma una collezione modificata da fuori non deve lasciare dati spuri a video.
            for (int i = collezione.Count - 1; i >= posizione; i--)
            {
                if (!collezione[i].IsRimossa) collezione.RemoveAt(i);
            }
        }

        private static int IndiceDi(ObservableCollection<VerificheModel> collezione, VerificheModel riga, int da)
        {
            for (int i = da; i < collezione.Count; i++)
            {
                if (ReferenceEquals(collezione[i], riga)) return i;
            }
            return -1;
        }

        /// <summary>
        /// Decide se una nuova lettura di una flotta va applicata (§6.1-quadragies-novies, "falsi allarmi").
        /// Una lettura non attendibile — una cartella non enumerabile, un file che non si è riusciti a
        /// interpretare neppure dopo le riprove — non deve mai diventare "tutte le verifiche rimosse".
        /// </summary>
        /// <param name="baseAcquisita">Vero se una lettura attendibile di questa flotta è già stata applicata.</param>
        /// <param name="fileNellaLetturaPrecedente">Quanti file sorgente aveva l'ultima lettura applicata.</param>
        /// <param name="lettureSenzaFileConsecutive">Quante letture consecutive, prima di questa, non hanno trovato alcun file.</param>
        /// <param name="affidabile">Esito della lettura corrente.</param>
        /// <param name="fileNellaLettura">Quanti file sorgente ha trovato la lettura corrente.</param>
        internal static Decisione ValutaLettura(
            bool baseAcquisita, int fileNellaLetturaPrecedente, int lettureSenzaFileConsecutive,
            bool affidabile, int fileNellaLettura)
        {
            if (!affidabile) return Decisione.Scarta;

            bool fileScomparsi = baseAcquisita && fileNellaLetturaPrecedente > 0 && fileNellaLettura == 0;
            if (fileScomparsi && lettureSenzaFileConsecutive == 0) return Decisione.AttendiConferma;

            return Decisione.Applica;
        }
    }
}
