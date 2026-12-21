using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;

namespace PersonalAutomationTool.Sites.ImcAvMilano.Core.RealtimeImc
{
    /// <summary>Che cosa cercare in Outlook.</summary>
    /// <param name="NomeAllegato">Nome del file allegato, confrontato senza distinguere maiuscole e minuscole.</param>
    /// <param name="NonPrimaDi">Le mail ricevute prima di questo istante non si guardano.</param>
    /// <param name="ElementiMassimi">Quanti elementi di ogni cartella (dal più recente) guardare al massimo.</param>
    internal sealed record ParametriRicercaOutlook(string NomeAllegato, DateTime NonPrimaDi, int ElementiMassimi)
    {
        /// <summary>Le cartelle fuori dalla casella personale in cui il Realtime è già stato visto (un gruppo di Microsoft 365).</summary>
        public IReadOnlyList<CartellaOutlook> CartelleRicordate { get; init; } = [];
    }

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
    }

    /// <param name="Salvato">L'allegato è stato salvato nel file chiesto (solo se la decisione era di scaricarlo).</param>
    /// <param name="Dettaglio">Per il registro: codice d'errore, cartella in cui è stato trovato, cartelle esaminate.</param>
    internal sealed record RicercaOutlook(
        StatoRicercaOutlook Stato, AllegatoRealtimeOutlook? Allegato = null, bool Salvato = false, string? Dettaglio = null)
    {
        /// <summary>Cartelle aperte in Outlook, fuori dalla casella personale, in cui c'è il Realtime: da ricordare.</summary>
        public IReadOnlyList<CartellaOutlook> Scoperte { get; init; } = [];

        /// <summary>Cartelle ricordate che Outlook non trova più (gruppo lasciato, profilo rifatto): da dimenticare.</summary>
        public IReadOnlyList<CartellaOutlook> Sparite { get; init; } = [];
    }

    /// <summary>Dove si cerca il tabulato. Nell'applicazione è Outlook (<see cref="SorgenteOutlookRealtimeImc"/>); nei test un sostituto.</summary>
    internal interface ISorgenteRealtimeOutlook
    {
        /// <summary>
        /// Cerca la mail più recente con l'allegato in tutta la casella personale, nelle cartelle ricordate e in quelle
        /// aperte nelle finestre di Outlook. Se <paramref name="daScaricare"/> risponde sì, salva l'allegato in
        /// <paramref name="percorsoFile"/>. Chiamato su un thread STA dedicato, che finisce subito dopo.
        /// </summary>
        RicercaOutlook Cerca(ParametriRicercaOutlook parametri, Func<AllegatoRealtimeOutlook, bool> daScaricare, string percorsoFile);

        /// <summary>
        /// Ricerca leggera fra una verifica e l'altra: guarda soltanto le cartelle aperte nelle finestre di Outlook, fuori
        /// dalla casella personale, per cui <paramref name="daGuardare"/> risponde sì, e restituisce quelle che contengono il
        /// Realtime. Non scarica nulla e non lancia mai. Stesso thread STA dedicato di <see cref="Cerca"/>.
        /// </summary>
        IReadOnlyList<CartellaOutlook> CercaCartelleAperte(ParametriRicercaOutlook parametri, Func<CartellaOutlook, bool> daGuardare);
    }

    /// <summary>
    /// Ricerca dell'allegato nell'Outlook classico già aperto, via COM in late binding (<c>dynamic</c>, come
    /// <c>EmailService</c>: nessun riferimento agli assembly di interoperabilità di Office).
    /// <list type="bullet">
    /// <item><b>Dove</b>: in tutte le cartelle di posta della casella personale (Posta in arrivo e ogni altra cartella,
    /// anche fuori da Posta in arrivo, dove una regola sposta il Realtime), tranne Posta eliminata, inviata, in uscita,
    /// indesiderata, Bozze, i feed RSS e le cartelle di sincronizzazione. Poi nelle cartelle ricordate e in quelle aperte
    /// nelle finestre di Outlook fuori dalla casella: è il caso dei gruppi di Microsoft 365, che Outlook non elenca fra
    /// gli archivi del profilo e che si raggiungono solo con l'identificativo di una loro cartella (§6.1-sexagies-octies).
    /// Vince la mail ricevuta più di recente, ovunque sia.</item>
    /// <item><b>Mai avviato</b>: si aggancia all'istanza in esecuzione con <see cref="NativeMethods.GetActiveObject"/>.
    /// Outlook chiuso, o il nuovo Outlook (che non ha COM), è "non disponibile": si riprova alla verifica dopo.</item>
    /// <item><b>Nessuna password, nessun indirizzo</b>: usa il profilo già aperto dall'utente e legge solo classe,
    /// ora di ricezione, EntryID e allegati; mai mittente, destinatari, oggetto o corpo (che farebbero anche scattare
    /// l'avviso di sicurezza di Outlook).</item>
    /// <item><b>Leggera</b>: in ogni cartella elementi ordinati per <c>[ReceivedTime]</c> dal più recente, letti uno alla
    /// volta con <c>GetFirst</c>/<c>GetNext</c>; ci si ferma alla prima mail con l'allegato, alla prima più vecchia del
    /// limite di ore o dopo <see cref="ParametriRicercaOutlook.ElementiMassimi"/> elementi. Una cartella senza posta
    /// recente costa un solo elemento.</item>
    /// <item><b>Ogni oggetto COM rilasciato</b> (<see cref="Marshal.ReleaseComObject"/>), anche in caso d'errore.</item>
    /// </list>
    /// </summary>
    internal sealed class SorgenteOutlookRealtimeImc : ISorgenteRealtimeOutlook
    {
        private const string ProgId = "Outlook.Application";
        private const int OlMail = 43;
        private const int OlFolder = 2;
        private const int OlMailItem = 0;

        /// <summary>Cartelle predefinite in cui il Realtime non va cercato (OlDefaultFolders).</summary>
        private static readonly int[] CartelleEscluse =
        [
            3,  // Posta eliminata
            4,  // Posta in uscita
            5,  // Posta inviata
            16, // Bozze
            19, // Conflitti
            20, // Problemi di sincronizzazione
            21, // Errori locali
            22, // Errori del server
            23, // Posta indesiderata
            25, // Feed RSS
        ];

        /// <summary>Oltre questa profondità o questo numero di cartelle la casella non si esplora più.</summary>
        private const int ProfonditaMassima = 12;
        private const int CartelleMassime = 500;

        /// <summary>MAPI_E_NOT_FOUND: l'identificativo non porta più a nessuna cartella.</summary>
        private const int MapiNonTrovato = unchecked((int)0x8004010F);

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

                object spazio = Tieni(daRilasciare, (object)((dynamic)applicazione).GetNamespace("MAPI"));
                object archivio = Tieni(daRilasciare, (object)((dynamic)spazio).DefaultStore);
                string idArchivio = Testo((object)((dynamic)archivio).StoreID);

                var ricerca = new Esplorazione(parametri);

                // 1. Tutta la casella personale.
                var escluse = EntryIdEscluse(archivio);
                object radice = Tieni(daRilasciare, (object)((dynamic)archivio).GetRootFolder());
                ricerca.EsploraAlbero(radice, idArchivio, escluse, profondita: 0);

                // 2. Le cartelle ricordate (i gruppi): aperte per identificativo, senza scendere nelle sottocartelle.
                var sparite = new List<CartellaOutlook>();
                foreach (var ricordata in parametri.CartelleRicordate)
                {
                    object? cartella = Apri(spazio, ricordata, out bool sparita);
                    if (sparita) sparite.Add(ricordata);
                    if (cartella is null) continue;
                    try
                    {
                        ricerca.EsploraCartella(cartella, ricordata.StoreId);
                    }
                    finally
                    {
                        Rilascia(cartella);
                    }
                }

                // 3. Le cartelle aperte in Outlook fuori dalla casella: un gruppo che l'utente sta guardando.
                var scoperte = new List<CartellaOutlook>();
                foreach (var aperta in CartelleAperte(applicazione, idArchivio))
                {
                    try
                    {
                        if (Contiene(parametri.CartelleRicordate, aperta.Descrizione) || Contiene(scoperte, aperta.Descrizione)) continue;
                        if (ricerca.EsploraCartella(aperta.Cartella, aperta.Descrizione.StoreId))
                            scoperte.Add(aperta.Descrizione);
                    }
                    finally
                    {
                        Rilascia(aperta.Cartella);
                    }
                }

                string esaminate = $"{ricerca.CartelleEsaminate} cartelle esaminate";
                if (ricerca.Migliore is not { } migliore)
                    return new RicercaOutlook(StatoRicercaOutlook.NessunAllegato, Dettaglio: esaminate) { Scoperte = scoperte, Sparite = sparite };

                string dettaglio = $"trovato in «{migliore.Cartella}», {esaminate}";
                if (!daScaricare(migliore.Allegato))
                    return new RicercaOutlook(StatoRicercaOutlook.Trovato, migliore.Allegato, Dettaglio: dettaglio) { Scoperte = scoperte, Sparite = sparite };

                bool salvato = Salva(spazio, migliore, parametri.NomeAllegato, percorsoFile);
                return new RicercaOutlook(StatoRicercaOutlook.Trovato, migliore.Allegato, salvato,
                    salvato ? dettaglio : dettaglio + ", allegato non più presente al salvataggio") { Scoperte = scoperte, Sparite = sparite };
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
            catch (Exception ex) when (SoloQuesta(ex))
            {
                // Una risposta inattesa di Outlook fuori dall'esplorazione delle cartelle: si riprova alla verifica dopo.
                return new RicercaOutlook(StatoRicercaOutlook.OutlookNonDisponibile, Dettaglio: $"{ex.GetType().Name}: {ex.Message}");
            }
            finally
            {
                while (daRilasciare.Count > 0) Rilascia(daRilasciare.Pop());
            }
        }

        public IReadOnlyList<CartellaOutlook> CercaCartelleAperte(ParametriRicercaOutlook parametri, Func<CartellaOutlook, bool> daGuardare)
        {
            ArgumentNullException.ThrowIfNull(parametri);
            ArgumentNullException.ThrowIfNull(daGuardare);

            var trovate = new List<CartellaOutlook>();
            var daRilasciare = new Stack<object>();
            try
            {
                object? applicazione = Aggancia(out _, out _);
                if (applicazione is null) return trovate;
                daRilasciare.Push(applicazione);

                object spazio = Tieni(daRilasciare, (object)((dynamic)applicazione).GetNamespace("MAPI"));
                object archivio = Tieni(daRilasciare, (object)((dynamic)spazio).DefaultStore);
                string idArchivio = Testo((object)((dynamic)archivio).StoreID);

                var ricerca = new Esplorazione(parametri);
                foreach (var aperta in CartelleAperte(applicazione, idArchivio))
                {
                    try
                    {
                        if (Contiene(trovate, aperta.Descrizione) || !daGuardare(aperta.Descrizione)) continue;
                        if (ricerca.EsploraCartella(aperta.Cartella, aperta.Descrizione.StoreId))
                            trovate.Add(aperta.Descrizione);
                    }
                    finally
                    {
                        Rilascia(aperta.Cartella);
                    }
                }
                return trovate;
            }
            catch (Exception ex) when (ex is COMException or InvalidComObjectException || SoloQuesta(ex))
            {
                // Outlook chiuso o occupato: se ne riparla alla prossima occhiata.
                return trovate;
            }
            finally
            {
                while (daRilasciare.Count > 0) Rilascia(daRilasciare.Pop());
            }
        }

        // ── Esplorazione delle cartelle ──────────────────────────────────────────

        /// <summary>La mail con l'allegato trovata in una cartella: abbastanza per riaprirla e salvare l'allegato.</summary>
        private sealed record Candidata(AllegatoRealtimeOutlook Allegato, string StoreId, string Cartella);

        /// <summary>Lo stato di una ricerca: la mail più recente trovata finora e quante cartelle sono state guardate.</summary>
        private sealed class Esplorazione(ParametriRicercaOutlook parametri)
        {
            public Candidata? Migliore { get; private set; }
            public int CartelleEsaminate { get; private set; }

            /// <summary>
            /// <paramref name="cartella"/> e tutte le sue sottocartelle, tranne quelle in <paramref name="escluse"/>.
            /// Le sottocartelle vengono rilasciate appena esplorate; <paramref name="cartella"/> resta al chiamante.
            /// </summary>
            public void EsploraAlbero(object cartella, string storeId, HashSet<string> escluse, int profondita)
            {
                if (CartelleEsaminate >= CartelleMassime) return;

                object figlie;
                try
                {
                    if (escluse.Contains(Testo((object)((dynamic)cartella).EntryID))) return;
                    if (EDiPosta(cartella)) EsploraCartella(cartella, storeId);
                    if (profondita >= ProfonditaMassima) return;
                    figlie = ((dynamic)cartella).Folders;
                }
                catch (Exception ex) when (SoloQuesta(ex))
                {
                    // Una cartella che non si lascia leggere (permessi, archivio scollegato): si salta lei sola.
                    return;
                }

                try
                {
                    int quante = Convert.ToInt32((object)((dynamic)figlie).Count, CultureInfo.InvariantCulture);
                    for (int i = 1; i <= quante && CartelleEsaminate < CartelleMassime; i++)
                    {
                        object figlia = ((dynamic)figlie).Item(i);
                        try
                        {
                            EsploraAlbero(figlia, storeId, escluse, profondita + 1);
                        }
                        finally
                        {
                            Rilascia(figlia);
                        }
                    }
                }
                catch (Exception ex) when (SoloQuesta(ex))
                {
                    // Elenco delle sottocartelle non leggibile: restano fuori loro, il resto della casella no.
                }
                finally
                {
                    Rilascia(figlie);
                }
            }

            /// <summary>
            /// La mail più recente con l'allegato in <paramref name="cartella"/> (senza sottocartelle): se è la più recente
            /// vista finora diventa <see cref="Migliore"/>. Vero se la cartella contiene il Realtime.
            /// </summary>
            public bool EsploraCartella(object cartella, string storeId)
            {
                CartelleEsaminate++;
                object? elementi = null;
                object? elemento = null;
                try
                {
                    elementi = ((dynamic)cartella).Items;
                    ((dynamic)elementi).Sort("[ReceivedTime]", true);
                    elemento = ((dynamic)elementi).GetFirst();
                    int esaminati = 0;
                    while (elemento is not null && esaminati < parametri.ElementiMassimi)
                    {
                        esaminati++;
                        dynamic voce = elemento;
                        if (Convert.ToInt32((object)voce.Class, CultureInfo.InvariantCulture) == OlMail)
                        {
                            DateTime ricevuta = Convert.ToDateTime((object)voce.ReceivedTime, CultureInfo.InvariantCulture);
                            // Ordinate dalla più recente: da qui in poi sono tutte più vecchie del limite.
                            if (ricevuta < parametri.NonPrimaDi) return false;

                            if (DimensioneAllegato(elemento, parametri.NomeAllegato) is { } dimensione)
                            {
                                var allegato = new AllegatoRealtimeOutlook(Testo((object)voce.EntryID), ricevuta, dimensione);
                                if (Migliore is null || allegato.Ricevuta > Migliore.Allegato.Ricevuta)
                                    Migliore = new Candidata(allegato, storeId, Testo((object)((dynamic)cartella).Name));
                                return true;
                            }
                        }

                        object? successivo = ((dynamic)elementi).GetNext();
                        Rilascia(elemento);
                        elemento = successivo;
                    }
                    return false;
                }
                catch (Exception ex) when (SoloQuesta(ex))
                {
                    // Cartella o elemento non leggibile: questa cartella resta fuori, la ricerca continua.
                    return false;
                }
                finally
                {
                    Rilascia(elemento);
                    Rilascia(elementi);
                }
            }
        }

        /// <summary>Una cartella aperta in una finestra di Outlook, fuori dalla casella personale. Il chiamante la rilascia.</summary>
        private sealed record CartellaAperta(object Cartella, CartellaOutlook Descrizione);

        /// <summary>
        /// Le cartelle mostrate nelle finestre principali di Outlook che non stanno nella casella personale (lì si cerca
        /// già ovunque) e che contengono posta. Una finestra che si sta chiudendo viene saltata.
        /// </summary>
        private static List<CartellaAperta> CartelleAperte(object applicazione, string idArchivioPersonale)
        {
            var aperte = new List<CartellaAperta>();
            object finestre = ((dynamic)applicazione).Explorers;
            try
            {
                int quante = Convert.ToInt32((object)((dynamic)finestre).Count, CultureInfo.InvariantCulture);
                for (int i = 1; i <= quante; i++)
                {
                    object? finestra = null;
                    object? cartella = null;
                    try
                    {
                        finestra = ((dynamic)finestre).Item(i);
                        cartella = ((dynamic)finestra).CurrentFolder;
                        if (cartella is null) continue;

                        string storeId = Testo((object)((dynamic)cartella).StoreID);
                        if (storeId.Length == 0 || string.Equals(storeId, idArchivioPersonale, StringComparison.OrdinalIgnoreCase) || !EDiPosta(cartella))
                            continue;

                        aperte.Add(new CartellaAperta(cartella,
                            new CartellaOutlook(storeId, Testo((object)((dynamic)cartella).EntryID), Testo((object)((dynamic)cartella).Name))));
                        cartella = null; // ora è del chiamante
                    }
                    catch (Exception ex) when (SoloQuesta(ex))
                    {
                        // Finestra in chiusura o cartella non leggibile: si passa alla prossima.
                    }
                    finally
                    {
                        Rilascia(cartella);
                        Rilascia(finestra);
                    }
                }
            }
            catch
            {
                foreach (var aperta in aperte) Rilascia(aperta.Cartella);
                throw;
            }
            finally
            {
                Rilascia(finestre);
            }
            return aperte;
        }

        /// <summary>Una cartella ricordata; null se non si apre. <paramref name="sparita"/>: Outlook dice che non esiste più.</summary>
        private static object? Apri(object spazio, CartellaOutlook ricordata, out bool sparita)
        {
            sparita = false;
            try
            {
                return ((dynamic)spazio).GetFolderFromID(ricordata.EntryId, ricordata.StoreId);
            }
            catch (Exception ex) when (SoloQuesta(ex))
            {
                // Identificativo rifiutato (profilo rifatto, file modificato a mano) o cartella che non esiste più.
                sparita = ex is ArgumentException || ex.HResult == MapiNonTrovato;
                return null;
            }
        }

        /// <summary>Riapre la mail scelta e ne salva l'allegato. Falso se nel frattempo l'allegato non c'è più.</summary>
        private static bool Salva(object spazio, Candidata migliore, string nomeAllegato, string percorsoFile)
        {
            object mail;
            try
            {
                mail = ((dynamic)spazio).GetItemFromID(migliore.Allegato.EntryId, migliore.StoreId);
            }
            catch (Exception ex) when (SoloQuesta(ex))
            {
                // Spostata o cancellata fra la ricerca e il salvataggio: la si ritrova alla verifica dopo.
                return false;
            }

            try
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
                            ((dynamic)allegato).SaveAsFile(percorsoFile);
                            return true;
                        }
                        finally
                        {
                            Rilascia(allegato);
                        }
                    }
                    return false;
                }
                finally
                {
                    Rilascia(allegati);
                }
            }
            finally
            {
                Rilascia(mail);
            }
        }

        /// <summary>Dimensione dell'allegato di nome <paramref name="nomeAllegato"/> nella mail; null se la mail non lo contiene.</summary>
        private static long? DimensioneAllegato(object mail, string nomeAllegato)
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
                        if (string.Equals(NomeFile(allegato), nomeAllegato, StringComparison.OrdinalIgnoreCase))
                            return Dimensione(allegato);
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

        /// <summary>Gli EntryID delle cartelle predefinite da saltare; quelle che questo archivio non ha non contano.</summary>
        private static HashSet<string> EntryIdEscluse(object archivio)
        {
            var escluse = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (int tipo in CartelleEscluse)
            {
                object? cartella = null;
                try
                {
                    cartella = ((dynamic)archivio).GetDefaultFolder(tipo);
                    escluse.Add(Testo((object)((dynamic)cartella).EntryID));
                }
                catch (Exception ex) when (SoloQuesta(ex))
                {
                    // Cartella che questa casella non ha (es. nessun feed RSS).
                }
                finally
                {
                    Rilascia(cartella);
                }
            }
            return escluse;
        }

        /// <summary>Una cartella che contiene posta (non calendario, contatti, attività o note).</summary>
        private static bool EDiPosta(object cartella) =>
            Convert.ToInt32((object)((dynamic)cartella).Class, CultureInfo.InvariantCulture) == OlFolder &&
            Convert.ToInt32((object)((dynamic)cartella).DefaultItemType, CultureInfo.InvariantCulture) == OlMailItem;

        private static bool Contiene(IEnumerable<CartellaOutlook> cartelle, CartellaOutlook cercata)
        {
            foreach (var cartella in cartelle)
                if (cartella.Stessa(cercata)) return true;
            return false;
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

        /// <summary>Nome del file allegato; vuoto per gli allegati che non ne hanno uno (elementi di Outlook incorporati).</summary>
        private static string NomeFile(object allegato)
        {
            try
            {
                return Testo((object)((dynamic)allegato).FileName);
            }
            catch (Exception ex) when (SoloQuesta(ex))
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
            catch (Exception ex) when (SoloQuesta(ex))
            {
                return 0;
            }
        }

        private static string Testo(object? valore) => Convert.ToString(valore, CultureInfo.InvariantCulture)?.Trim() ?? string.Empty;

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

        /// <summary>
        /// Outlook chiuso o occupato: errori che valgono per tutta la ricerca, non per una cartella o un allegato. Non si
        /// ignorano mai: arrivano fino a <see cref="Cerca"/>, che risponde "non disponibile".
        /// </summary>
        private static bool OutlookAndato(COMException ex) =>
            ex.HResult is unchecked((int)0x80010001) or unchecked((int)0x8001010A) or unchecked((int)0x80010108)
                or unchecked((int)0x800706BA) or unchecked((int)0x80010007);

        /// <summary>
        /// Un errore che riguarda solo la cartella, l'elemento o l'identificativo in esame: si salta quello e si va avanti.
        /// Outlook traduce alcuni codici in eccezioni .NET (E_INVALIDARG in <see cref="ArgumentException"/>, E_ACCESSDENIED
        /// in <see cref="UnauthorizedAccessException"/>); un valore inatteso dà <see cref="InvalidCastException"/>.
        /// </summary>
        private static bool SoloQuesta(Exception ex) => ex switch
        {
            COMException com => !OutlookAndato(com),
            ArgumentException or UnauthorizedAccessException or InvalidCastException or FormatException => true,
            _ => false,
        };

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
