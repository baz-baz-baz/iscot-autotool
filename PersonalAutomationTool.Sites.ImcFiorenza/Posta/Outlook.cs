using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using PersonalAutomationTool.Sites.ImcFiorenza.Condivisi;
using PersonalAutomationTool.Sites.ImcFiorenza.Consegne;
using PersonalAutomationTool.Sites.ImcFiorenza.Interventi;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Posta
{
    /// <summary>Outlook non c'è o non risponde: il messaggio è per chi usa il programma.</summary>
    public sealed class PostaException(string messaggio, Exception? causa = null) : Exception(messaggio, causa);

    /// <summary>Ciò che Fiorenza chiede alla posta. Non esiste un metodo per inviare: a farlo è sempre il tecnico.</summary>
    internal interface IPosta
    {
        /// <summary>Apre le bozze, una finestra ciascuna: o tutte o nessuna.</summary>
        /// <exception cref="PostaException">Outlook non c'è o non risponde.</exception>
        Task ApriAsync(IReadOnlyList<BozzaMail> bozze);

        /// <summary>I destinatari dell'ultima «DDC &amp; Report» inviata; null se non ce n'è nessuna. Legge soltanto.</summary>
        /// <exception cref="PostaException">Outlook non c'è o non risponde.</exception>
        Task<DestinatariMail?> UltimiDestinatariAsync();

        /// <summary>I destinatari dell'ultima mail «Consegna…» inviata per un impianto; null se non ce n'è nessuna. Legge soltanto.</summary>
        /// <exception cref="PostaException">Outlook non c'è o non risponde.</exception>
        Task<DestinatariMail?> UltimaConsegnaAsync(string impianto);

        /// <summary>L'ultima mail «Passaggio Consegne IMC Fiorenza», ricevuta o inviata; null se non ce n'è nessuna. Legge soltanto.</summary>
        /// <exception cref="PostaException">Outlook non c'è o non risponde.</exception>
        Task<PassaggioPrecedente?> UltimoPassaggioAsync();
    }

    /// <summary>
    /// Outlook classico su questo PC. Prepara le mail e le mostra: <b>non le invia mai</b> e non tocca quelle già ricevute. Ogni operazione ha
    /// un suo thread, perché avviare Outlook può richiedere qualche secondo.
    /// </summary>
    internal sealed class Outlook : IPosta
    {
        private const int CartellaInviata = 5, CartellaArrivo = 6, MailRicevuta = 43, Mail = 0, PerConoscenza = 2, Destinatario = 1, SenzaSalvare = 1;
        private const string IndirizzoSmtp = "http://schemas.microsoft.com/mapi/proptag/0x39FE001E", OggettoMail = "\"urn:schemas:httpmail:subject\"";

        public Task ApriAsync(IReadOnlyList<BozzaMail> bozze) => EseguiAsync<object?>(outlook =>
        {
            Apri(outlook, bozze);
            return null;
        });

        /// <summary>Prima si preparano tutte, poi si mostrano: se Outlook ne rifiuta una non ne resta aperta un'altra, e riprovando non ce ne sono due uguali.</summary>
        internal static void Apri(dynamic outlook, IReadOnlyList<BozzaMail> bozze)
        {
            var mails = new List<dynamic>();
            var finestre = new List<object?>();
            bool tutte = false;
            try
            {
                foreach (var bozza in bozze)
                {
                    dynamic? allegati = null;
                    try
                    {
                        dynamic mail = outlook.CreateItem(Mail);
                        mails.Add(mail);
                        finestre.Add(mail.GetInspector); // a questo punto Outlook ha scritto la firma del tecnico
                        mail.Subject = bozza.Oggetto;
                        mail.To = string.Join("; ", bozza.Destinatari.A);
                        mail.CC = string.Join("; ", bozza.Destinatari.Cc);
                        mail.HTMLBody = bozza.ConFirma((string?)mail.HTMLBody ?? string.Empty);
                        allegati = mail.Attachments;
                        foreach (string file in bozza.Allegati) Rilascia(allegati.Add(file));
                    }
                    finally
                    {
                        Rilascia(allegati);
                    }
                }
                foreach (dynamic pronta in mails) pronta.Display(false);
                tutte = true;
            }
            finally
            {
                foreach (dynamic mail in mails)
                {
                    try { if (!tutte) mail.Close(SenzaSalvare); } // anche quelle già a video: riprovando si aprono di nuovo
                    catch (Exception) { } // conta l'errore di prima, e vanno chiuse anche le altre
                    Rilascia(mail);
                }
                foreach (object? finestra in finestre) Rilascia(finestra);
            }
        }

        public Task<DestinatariMail?> UltimiDestinatariAsync() => DellUltimaInviataAsync($"{OggettoMail} LIKE 'DDC & Report%'");

        public Task<DestinatariMail?> UltimaConsegnaAsync(string impianto) => DellUltimaInviataAsync(FiltroConsegna(impianto));

        /// <summary>Le mail nuove, non le risposte. Il nome dell'impianto sta nell'oggetto, tranne quello di IMC Fiorenza: senza un altro impianto è lei.</summary>
        internal static string FiltroConsegna(string impianto)
        {
            static string Nome(string impianto) => impianto[(impianto.LastIndexOf(' ') + 1)..];
            string diChi = impianto == Impianti.Fiorenza
                ? string.Concat(Impianti.Tutti.Where(i => i != Impianti.Fiorenza).Select(i => $" AND NOT ({OggettoMail} LIKE '%{Nome(i)}%')"))
                : $" AND {OggettoMail} LIKE '%{Nome(impianto)}%'";
            return $"{OggettoMail} LIKE 'Consegna%'{diChi}";
        }

        private static Task<DestinatariMail?> DellUltimaInviataAsync(string filtro) => EseguiAsync(outlook =>
        {
            dynamic? sessione = null, ultima = null;
            try
            {
                sessione = outlook.GetNamespace("MAPI");
                ultima = Prima(sessione, CartellaInviata, filtro);
                return ultima is null || Destinatari(ultima) is not DestinatariMail { A.Count: > 0 } destinatari ? null : destinatari;
            }
            finally
            {
                Rilascia(ultima);
                Rilascia(sessione);
            }
        });

        public Task<PassaggioPrecedente?> UltimoPassaggioAsync() => EseguiAsync<PassaggioPrecedente?>(outlook =>
        {
            // Una risposta ha il testo più recente, ma va a chi ha scritto: i destinatari di sempre sono quelli dell'ultima mail nuova.
            string tutte = $"{OggettoMail} LIKE '%{PassaggioConsegne.Oggetto}'", nuove = $"{OggettoMail} LIKE '{PassaggioConsegne.Oggetto}'";
            dynamic? sessione = null, ultima = null, modello = null;
            try
            {
                sessione = outlook.GetNamespace("MAPI");
                ultima = PiuRecente(sessione, tutte);
                if (ultima is null) return null;
                modello = PiuRecente(sessione, nuove);
                return new PassaggioPrecedente((DateTime)ultima.SentOn, modello is null ? DestinatariMail.Nessuno : (DestinatariMail)Destinatari(modello), (string?)ultima.HTMLBody ?? string.Empty);
            }
            finally
            {
                Rilascia(modello);
                Rilascia(ultima);
                Rilascia(sessione);
            }
        });

        /// <summary>La più recente fra posta in arrivo e inviata.</summary>
        private static dynamic? PiuRecente(dynamic sessione, string filtro)
        {
            dynamic? arrivata = Prima(sessione, CartellaArrivo, filtro), inviata = Prima(sessione, CartellaInviata, filtro);
            if (arrivata is null || inviata is null) return arrivata ?? inviata;
            bool laArrivata = (DateTime)arrivata.SentOn > (DateTime)inviata.SentOn;
            Rilascia(laArrivata ? inviata : arrivata);
            return laArrivata ? arrivata : inviata;
        }

        /// <summary>La mail più recente di una cartella fra quelle del filtro; null se nessuna.</summary>
        private static dynamic? Prima(dynamic sessione, int quale, string filtro)
        {
            dynamic? cartella = null, tutte = null, trovate = null;
            try
            {
                cartella = sessione.GetDefaultFolder(quale);
                tutte = cartella.Items;
                trovate = tutte.Restrict($"@SQL={filtro}");
                trovate.Sort("[SentOn]", true);
                dynamic? voce = trovate.GetFirst();
                while (voce is not null && (int)voce.Class != MailRicevuta) // una convocazione o una ricevuta con lo stesso oggetto
                {
                    Rilascia(voce);
                    voce = trovate.GetNext();
                }
                return voce;
            }
            finally
            {
                foreach (object? oggetto in new object?[] { trovate, tutte, cartella }) Rilascia(oggetto);
            }
        }

        private static DestinatariMail Destinatari(dynamic mail)
        {
            List<string> a = [], cc = [];
            dynamic? elenco = null;
            try
            {
                elenco = mail.Recipients;
                for (int i = 1; i <= (int)elenco.Count; i++)
                {
                    dynamic voce = elenco.Item(i);
                    try
                    {
                        string indirizzo = Indirizzo(voce);
                        if (!FonteRubrica.EIndirizzo(indirizzo)) continue;
                        if ((int)voce.Type == Destinatario) a.Add(indirizzo);
                        else if ((int)voce.Type == PerConoscenza) cc.Add(indirizzo);
                    }
                    finally
                    {
                        Rilascia(voce);
                    }
                }
                return new DestinatariMail(a, cc);
            }
            finally
            {
                Rilascia(elenco);
            }
        }

        /// <summary>L'indirizzo SMTP anche per un contatto aziendale, che Outlook tiene in un'altra forma.</summary>
        private static string Indirizzo(dynamic destinatario)
        {
            dynamic? proprieta = null;
            try
            {
                proprieta = destinatario.PropertyAccessor;
                return ((string)proprieta.GetProperty(IndirizzoSmtp)).Trim();
            }
            catch (COMException)
            {
                return ((string?)destinatario.Address ?? string.Empty).Trim();
            }
            finally
            {
                Rilascia(proprieta);
            }
        }

        private static Task<T> EseguiAsync<T>(Func<dynamic, T> lavoro)
        {
            var esito = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            var thread = new Thread(() =>
            {
                object? outlook = null;
                try
                {
                    var tipo = Type.GetTypeFromProgID("Outlook.Application")
                        ?? throw new PostaException("Su questo PC non c'è Outlook classico: il nuovo Outlook non permette ai programmi di preparare le mail.");
                    outlook = Activator.CreateInstance(tipo)!; // se Outlook è già aperto è lui
                    esito.SetResult(lavoro(outlook));
                }
                catch (PostaException ex)
                {
                    esito.SetException(ex);
                }
                catch (Exception ex)
                {
                    esito.SetException(new PostaException($"Outlook non ha risposto come previsto: {ex.Message} Chiudi le sue finestre di dialogo aperte e riprova.", ex));
                }
                finally
                {
                    Rilascia(outlook);
                }
            })
            { IsBackground = true, Name = "Outlook di IMC Fiorenza" };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            return esito.Task;
        }

        private static void Rilascia(object? oggetto)
        {
            if (oggetto is not null && Marshal.IsComObject(oggetto)) Marshal.ReleaseComObject(oggetto);
        }
    }
}
