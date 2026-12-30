using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.CSharp.RuntimeBinder;
using PersonalAutomationTool.Shell.Infrastruttura;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Documenti
{
    /// <summary>
    /// L'Excel di questo PC, avviato apposta e invisibile per un solo lavoro: è lui a produrre il PDF, perché solo così il foglio
    /// esce uguale a come lo stampa Excel. Quello che l'utente tiene aperto non viene toccato: questo è un processo a parte.
    ///
    /// <para>Le macro del file non si eseguono e il file si apre in sola lettura. Al termine il processo si chiude, anche in errore.</para>
    /// </summary>
    internal static class ExcelNascosto
    {
        /// <summary>Di solito bastano pochi secondi; oltre, Excel sta aspettando una risposta in una finestra che nessuno vede.</summary>
        private static readonly TimeSpan AttesaMassima = TimeSpan.FromSeconds(90);

        /// <summary>Apre <paramref name="contenuto"/> in Excel e ne esegue <paramref name="lavoro"/>, che riceve la cartella di lavoro e una cartella temporanea.</summary>
        /// <param name="estensione">Quella del file, con il punto: Excel non apre un file con l'estensione di un altro tipo.</param>
        public static async Task<T> EseguiAsync<T>(byte[] contenuto, string estensione, Func<dynamic, string, T> lavoro, CancellationToken annullamento)
        {
            annullamento.ThrowIfCancellationRequested();
            string cartella = Path.Combine(Path.GetTempPath(), "iscot-autotool", Guid.NewGuid().ToString("N"));
            Process? processo = null;
            var esito = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            var thread = new Thread(() =>
            {
                try
                {
                    Directory.CreateDirectory(cartella);
                    string file = Path.Combine(cartella, "modulo" + estensione);
                    File.WriteAllBytes(file, contenuto);
                    T risultato = Lavora(file, cartella, lavoro, avviato => Volatile.Write(ref processo, avviato));
                    esito.TrySetResult(risultato);
                }
                catch (Exception ex) when (ex is COMException or RuntimeBinderException or InvalidComObjectException)
                {
                    esito.TrySetException(new DocumentoException($"Excel non è riuscito a preparare il documento: {ex.Message}", causa: ex));
                }
                catch (Exception ex)
                {
                    esito.TrySetException(ex);
                }
                finally
                {
                    // Gli oggetti di Excel ancora in memoria terrebbero vivo il suo processo. Due giri: il primo finalizza, il
                    // secondo raccoglie ciò che quelli tenevano.
                    for (int giro = 0; giro < 2; giro++)
                    {
                        GC.Collect();
                        GC.WaitForPendingFinalizers();
                    }
                }
            })
            { IsBackground = true, Name = "Excel per i documenti di Fiorenza" };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();

            try
            {
                return await esito.Task.WaitAsync(AttesaMassima, annullamento).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                throw new DocumentoException("Excel non ha risposto in tempo. Aprilo una volta a mano, chiudi le finestre che eventualmente mostra e riprova.");
            }
            finally
            {
                await Task.Run(() =>
                {
                    thread.Join(TimeSpan.FromSeconds(5));
                    Chiudi(Volatile.Read(ref processo));
                    thread.Join(TimeSpan.FromSeconds(5)); // chiuso Excel, anche una chiamata rimasta appesa ritorna
                    EliminaCartella(cartella);
                }).ConfigureAwait(false);
            }
        }

        /// <summary>A parte e mai incorporato nel chiamante: al ritorno nessuna variabile tiene più in vita Excel.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static T Lavora<T>(string file, string cartella, Func<dynamic, string, T> lavoro, Action<Process> avviato)
        {
            var tipo = Type.GetTypeFromProgID("Excel.Application")
                       ?? throw new DocumentoException("Per questo documento serve Microsoft Excel, che su questo PC non risulta installato.");
            dynamic excel = Activator.CreateInstance(tipo)!;
            try
            {
                _ = GetWindowThreadProcessId(new IntPtr((int)excel.Hwnd), out int id);
                var processo = Process.GetProcessById(id);
                _ = processo.SafeHandle; // da qui l'oggetto indica questo processo, anche se il numero venisse riusato
                avviato(processo);
                excel.Visible = false;
                excel.DisplayAlerts = false;
                excel.EnableEvents = false;
                excel.AutomationSecurity = 3; // msoAutomationSecurityForceDisable: nessuna macro
                dynamic aperta = excel.Workbooks.Open(file, UpdateLinks: 0, ReadOnly: true, AddToMru: false);
                try
                {
                    return lavoro((object)aperta, cartella); // come dynamic la chiamata si risolverebbe a run time, e con un tipo privato nel risultato fallirebbe
                }
                finally
                {
                    aperta.Close(false);
                }
            }
            finally
            {
                excel.Quit();
                Marshal.FinalReleaseComObject(excel);
            }
        }

        /// <summary>Apre un altro file nello stesso Excel, senza avviarne uno nuovo, e ne esegue <paramref name="lavoro"/>. Solo da dentro <see cref="EseguiAsync"/>.</summary>
        /// <param name="aperta">La cartella di lavoro già aperta.</param>
        /// <param name="file">Con un nome suo: Excel non tiene aperti due file con lo stesso nome.</param>
        public static T Anche<T>(object aperta, string file, byte[] contenuto, Func<dynamic, T> lavoro)
        {
            File.WriteAllBytes(file, contenuto);
            dynamic altra = ((dynamic)aperta).Application.Workbooks.Open(file, UpdateLinks: 0, ReadOnly: true, AddToMru: false);
            try
            {
                return lavoro((object)altra);
            }
            finally
            {
                altra.Close(false);
            }
        }

        /// <summary>
        /// Aspetta che l'Excel avviato qui si chiuda; se non lo fa, lo termina: ha aperto solo una copia temporanea in sola lettura,
        /// non c'è nulla da perdere. Mai un altro Excel.
        /// </summary>
        private static void Chiudi(Process? processo)
        {
            if (processo is null) return;
            using (processo)
            {
                try
                {
                    if (!processo.WaitForExit(3000)) processo.Kill();
                }
                catch (InvalidOperationException)
                {
                    // Si è chiuso proprio adesso: è ciò che si voleva.
                }
                catch (System.ComponentModel.Win32Exception ex)
                {
                    CrashReporter.RegistraAnomalia($"IMC Fiorenza: l'Excel nascosto usato per un documento non si è chiuso (processo {processo.Id})", ex);
                }
            }
        }

        private static void EliminaCartella(string cartella)
        {
            for (int tentativo = 1; tentativo <= 5; tentativo++)
            {
                try
                {
                    if (Directory.Exists(cartella)) Directory.Delete(cartella, recursive: true);
                    return;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    if (tentativo == 5) CrashReporter.RegistraAnomalia($"IMC Fiorenza: cartella temporanea di un documento non eliminata ({cartella})", ex);
                    else Thread.Sleep(100 * tentativo); // Excel sta ancora lasciando il file
                }
            }
        }

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr finestra, out int processo);
    }
}
