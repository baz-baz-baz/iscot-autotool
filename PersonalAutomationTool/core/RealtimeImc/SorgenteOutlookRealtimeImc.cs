using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;

namespace PersonalAutomationTool.Core.RealtimeImc
{
    /// <summary>Che cosa cercare in Outlook.</summary>
    /// <param name="NomeAllegato">Nome del file allegato, confrontato senza distinguere maiuscole e minuscole.</param>
    /// <param name="Sottocartella">Percorso sotto Posta in arrivo (<c>\</c> fra i livelli); vuoto per Posta in arrivo.</param>
    /// <param name="NonPrimaDi">Le mail ricevute prima di questo istante non si guardano.</param>
    /// <param name="ElementiMassimi">Quanti elementi della cartella (dal più recente) guardare al massimo.</param>
    internal sealed record ParametriRicercaOutlook(string NomeAllegato, string Sottocartella, DateTime NonPrimaDi, int ElementiMassimi);

    internal enum StatoRicercaOutlook
    {
        /// <summary>Trovata la mail più recente con l'allegato.</summary>
        Trovato,
        NessunAllegato,
        OutlookNonDisponibile,

        /// <summary>
        /// Outlook classico chiuso, ma è aperto il nuovo Outlook (<c>olk.exe</c>), che non ha un modello a oggetti COM:
        /// nessun programma può leggerne la posta.
        /// </summary>
        SoloNuovoOutlook,

        CartellaNonTrovata,
    }

    /// <param name="Salvato">L'allegato è stato salvato nel file chiesto (solo se la decisione era di scaricarlo).</param>
    /// <param name="Dettaglio">Per il registro: codice d'errore o numero di elementi esaminati.</param>
    internal sealed record RicercaOutlook(
        StatoRicercaOutlook Stato, AllegatoRealtimeOutlook? Allegato = null, bool Salvato = false, string? Dettaglio = null);

    /// <summary>Dove si cerca il tabulato. Nell'applicazione è Outlook (<see cref="SorgenteOutlookRealtimeImc"/>); nei test un sostituto.</summary>
    internal interface ISorgenteRealtimeOutlook
    {
        /// <summary>
        /// Cerca la mail più recente con l'allegato e si ferma lì. Se <paramref name="daScaricare"/> risponde sì, salva
        /// l'allegato in <paramref name="percorsoFile"/>. Chiamato su un thread STA dedicato, che finisce subito dopo.
        /// </summary>
        RicercaOutlook Cerca(ParametriRicercaOutlook parametri, Func<AllegatoRealtimeOutlook, bool> daScaricare, string percorsoFile);
    }

    /// <summary>
    /// Ricerca dell'allegato nell'Outlook classico già aperto, via COM in late binding (<c>dynamic</c>, come
    /// <c>EmailService</c>: nessun riferimento agli assembly di interoperabilità di Office).
    /// <list type="bullet">
    /// <item><b>Mai avviato</b>: si aggancia all'istanza in esecuzione con <see cref="NativeMethods.GetActiveObject"/>.
    /// Outlook chiuso, o il nuovo Outlook (che non ha COM), è "non disponibile": si riprova alla verifica dopo.</item>
    /// <item><b>Nessuna password, nessun indirizzo</b>: usa il profilo già aperto dall'utente e legge solo classe,
    /// ora di ricezione, EntryID e allegati; mai mittente, destinatari, oggetto o corpo (che farebbero anche scattare
    /// l'avviso di sicurezza di Outlook).</item>
    /// <item><b>Leggera</b>: elementi ordinati per <c>[ReceivedTime]</c> dal più recente, letti uno alla volta con
    /// <c>GetFirst</c>/<c>GetNext</c>; ci si ferma alla prima mail con l'allegato, alla prima più vecchia del limite
    /// di ore o dopo <see cref="ParametriRicercaOutlook.ElementiMassimi"/> elementi.</item>
    /// <item><b>Ogni oggetto COM rilasciato</b> (<see cref="Marshal.ReleaseComObject"/>), anche in caso d'errore:
    /// ogni elemento appena scartato, tutto il resto in ordine inverso alla fine.</item>
    /// </list>
    /// </summary>
    internal sealed class SorgenteOutlookRealtimeImc : ISorgenteRealtimeOutlook
    {
        private const string ProgId = "Outlook.Application";
        private const int OlFolderInbox = 6;
        private const int OlMail = 43;

        public RicercaOutlook Cerca(ParametriRicercaOutlook parametri, Func<AllegatoRealtimeOutlook, bool> daScaricare, string percorsoFile)
        {
            ArgumentNullException.ThrowIfNull(parametri);
            ArgumentNullException.ThrowIfNull(daScaricare);
            ArgumentException.ThrowIfNullOrWhiteSpace(percorsoFile);

            var daRilasciare = new Stack<object>();
            try
            {
                object? applicazione = Aggancia(out StatoRicercaOutlook seAssente, out string? motivo);
                if (applicazione is null)
                    return new RicercaOutlook(seAssente, Dettaglio: motivo);
                daRilasciare.Push(applicazione);

                dynamic outlook = applicazione;
                object spazio = Tieni(daRilasciare, (object)outlook.GetNamespace("MAPI"));
                object cartella = Tieni(daRilasciare, (object)((dynamic)spazio).GetDefaultFolder(OlFolderInbox));

                foreach (string nome in parametri.Sottocartella.Split('\\', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    object? figlia = CercaSottocartella(daRilasciare, cartella, nome);
                    if (figlia is null)
                        return new RicercaOutlook(StatoRicercaOutlook.CartellaNonTrovata, Dettaglio: $"sottocartella '{nome}' assente");
                    cartella = figlia;
                }

                object elementi = Tieni(daRilasciare, (object)((dynamic)cartella).Items);
                ((dynamic)elementi).Sort("[ReceivedTime]", true);

                int esaminati = 0;
                object? elemento = ((dynamic)elementi).GetFirst();
                try
                {
                    while (elemento is not null && esaminati < parametri.ElementiMassimi)
                    {
                        esaminati++;
                        dynamic voce = elemento;
                        if (Convert.ToInt32((object)voce.Class, CultureInfo.InvariantCulture) == OlMail)
                        {
                            DateTime ricevuta = Convert.ToDateTime((object)voce.ReceivedTime, CultureInfo.InvariantCulture);
                            // Ordinate dalla più recente: da qui in poi sono tutte più vecchie del limite.
                            if (ricevuta < parametri.NonPrimaDi) break;

                            if (CercaAllegato(elemento, ricevuta, parametri.NomeAllegato, daScaricare, percorsoFile) is { } trovata)
                                return trovata with { Dettaglio = $"{esaminati} elementi esaminati" };
                        }

                        object? successivo = ((dynamic)elementi).GetNext();
                        Rilascia(elemento);
                        elemento = successivo;
                    }
                }
                finally
                {
                    Rilascia(elemento);
                }

                return new RicercaOutlook(StatoRicercaOutlook.NessunAllegato, Dettaglio: $"{esaminati} elementi esaminati");
            }
            catch (COMException ex)
            {
                // Outlook chiuso nel frattempo, occupato (una finestra modale aperta, "server occupato"), profilo in
                // caricamento, archivio non raggiungibile: tutti casi da riprovare alla verifica successiva.
                return new RicercaOutlook(StatoRicercaOutlook.OutlookNonDisponibile, Dettaglio: Descrivi(ex));
            }
            catch (InvalidComObjectException ex)
            {
                return new RicercaOutlook(StatoRicercaOutlook.OutlookNonDisponibile, Dettaglio: ex.Message);
            }
            finally
            {
                while (daRilasciare.Count > 0) Rilascia(daRilasciare.Pop());
            }
        }

        /// <summary>L'Outlook classico già in esecuzione, oppure <see langword="null"/> con stato e motivo. Non lo avvia mai.</summary>
        private static object? Aggancia(out StatoRicercaOutlook seAssente, out string? motivo)
        {
            seAssente = StatoRicercaOutlook.OutlookNonDisponibile;

            int esito = NativeMethods.CLSIDFromProgID(ProgId, out Guid clsid);
            if (esito < 0)
            {
                if (NuovoOutlookAperto()) seAssente = StatoRicercaOutlook.SoloNuovoOutlook;
                motivo = $"Outlook classico non installato (0x{esito:X8})";
                return null;
            }

            esito = NativeMethods.GetActiveObject(ref clsid, IntPtr.Zero, out object? istanza);
            if (esito < 0 || istanza is null)
            {
                if (esito == NativeMethods.MK_E_UNAVAILABLE && NuovoOutlookAperto())
                {
                    seAssente = StatoRicercaOutlook.SoloNuovoOutlook;
                    motivo = "aperto solo il nuovo Outlook (olk.exe), Outlook classico chiuso";
                }
                else
                {
                    motivo = esito == NativeMethods.MK_E_UNAVAILABLE
                        ? "Outlook classico non è aperto"
                        : $"Outlook non raggiungibile (0x{esito:X8})";
                }
                return null;
            }

            motivo = null;
            return istanza;
        }

        /// <summary>Il nuovo Outlook per Windows è in esecuzione (processo <c>olk</c>).</summary>
        private static bool NuovoOutlookAperto()
        {
            var processi = Process.GetProcessesByName("olk");
            foreach (var processo in processi) processo.Dispose();
            return processi.Length > 0;
        }

        /// <summary>
        /// La sottocartella di nome <paramref name="nome"/> (maiuscole e minuscole indifferenti), scorrendo
        /// <c>Folders</c> invece di <c>Folders.Item(nome)</c>, che per un nome assente lancia un'eccezione.
        /// </summary>
        private static object? CercaSottocartella(Stack<object> daRilasciare, object cartella, string nome)
        {
            object figlie = Tieni(daRilasciare, (object)((dynamic)cartella).Folders);
            int quante = Convert.ToInt32((object)((dynamic)figlie).Count, CultureInfo.InvariantCulture);
            for (int i = 1; i <= quante; i++)
            {
                object figlia = ((dynamic)figlie).Item(i);
                string nomeFiglia = Convert.ToString((object)((dynamic)figlia).Name, CultureInfo.InvariantCulture) ?? string.Empty;
                if (string.Equals(nomeFiglia.Trim(), nome, StringComparison.OrdinalIgnoreCase))
                    return Tieni(daRilasciare, figlia);
                Rilascia(figlia);
            }
            return null;
        }

        /// <summary>
        /// L'allegato cercato in questa mail: decide con <paramref name="daScaricare"/> e, se serve, lo salva. Null se
        /// la mail non lo contiene. Gli oggetti COM aperti qui sono tutti rilasciati prima di uscire.
        /// </summary>
        private static RicercaOutlook? CercaAllegato(
            object mail, DateTime ricevuta, string nomeAllegato, Func<AllegatoRealtimeOutlook, bool> daScaricare, string percorsoFile)
        {
            object allegati = ((dynamic)mail).Attachments;
            try
            {
                int quanti = Convert.ToInt32((object)((dynamic)allegati).Count, CultureInfo.InvariantCulture);
                for (int i = 1; i <= quanti; i++)
                {
                    object allegato = ((dynamic)allegati).Item(i);
                    try
                    {
                        if (!string.Equals(NomeFile(allegato), nomeAllegato, StringComparison.OrdinalIgnoreCase)) continue;

                        string entryId = Convert.ToString((object)((dynamic)mail).EntryID, CultureInfo.InvariantCulture) ?? string.Empty;
                        var trovato = new AllegatoRealtimeOutlook(entryId, ricevuta, Dimensione(allegato));
                        if (!daScaricare(trovato)) return new RicercaOutlook(StatoRicercaOutlook.Trovato, trovato);

                        ((dynamic)allegato).SaveAsFile(percorsoFile);
                        return new RicercaOutlook(StatoRicercaOutlook.Trovato, trovato, Salvato: true);
                    }
                    finally
                    {
                        Rilascia(allegato);
                    }
                }
                return null;
            }
            finally
            {
                Rilascia(allegati);
            }
        }

        /// <summary>Nome del file allegato; vuoto per gli allegati che non ne hanno uno (elementi di Outlook incorporati).</summary>
        private static string NomeFile(object allegato)
        {
            try
            {
                return Convert.ToString((object)((dynamic)allegato).FileName, CultureInfo.InvariantCulture) ?? string.Empty;
            }
            catch (COMException)
            {
                return string.Empty;
            }
        }

        /// <summary>Dimensione dell'allegato secondo Outlook; 0 se non la fornisce.</summary>
        private static long Dimensione(object allegato)
        {
            try
            {
                return Convert.ToInt64((object)((dynamic)allegato).Size, CultureInfo.InvariantCulture);
            }
            catch (COMException)
            {
                return 0;
            }
        }

        private static object Tieni(Stack<object> daRilasciare, object oggetto)
        {
            daRilasciare.Push(oggetto);
            return oggetto;
        }

        private static void Rilascia(object? oggetto)
        {
            if (oggetto is null || !Marshal.IsComObject(oggetto)) return;
            try
            {
                Marshal.ReleaseComObject(oggetto);
            }
            catch (Exception ex) when (ex is InvalidComObjectException or ArgumentException)
            {
                // Già staccato da Outlook (chiuso a metà ricerca): non c'è più nulla da rilasciare.
            }
        }

        private static string Descrivi(COMException ex) =>
            ex.HResult switch
            {
                unchecked((int)0x80010001) => "Outlook occupato: chiamata rifiutata (0x80010001), probabilmente una finestra aperta",
                unchecked((int)0x8001010A) => "Outlook occupato: riprovare più tardi (0x8001010A)",
                unchecked((int)0x80010108) or unchecked((int)0x800706BA) or unchecked((int)0x80010007) =>
                    $"Outlook chiuso durante la ricerca (0x{ex.HResult:X8})",
                _ => $"errore COM 0x{ex.HResult:X8}: {ex.Message}",
            };
    }
}
