using System;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Windows;
using System.Windows.Threading;

namespace PersonalAutomationTool.Tests
{
    /// <summary>
    /// Thread STA con un'<see cref="Application"/> WPF che carica gli stessi dizionari MaterialDesign e del tema
    /// di <c>App.xaml</c> (alcuni controlli li usano come StaticResource), per costruire finestre e viste nei
    /// test senza mostrarle. Un'unica istanza per processo: WPF ammette una sola <see cref="Application"/>,
    /// quindi ogni classe di test che ne ha bisogno passa da qui.
    /// </summary>
    internal static class AmbienteWpfTest
    {
        private static readonly Lazy<Dispatcher> DispatcherWpf = new(Avvia, LazyThreadSafetyMode.ExecutionAndPublication);

        private static readonly string[] Dizionari =
        [
            "pack://application:,,,/MaterialDesignThemes.Wpf;component/Themes/MaterialDesignTheme.Light.xaml",
            "pack://application:,,,/MaterialDesignThemes.Wpf;component/Themes/MaterialDesignTheme.Defaults.xaml",
            "pack://application:,,,/MaterialDesignColors;component/Themes/Recommended/Primary/MaterialDesignColor.DeepPurple.xaml",
            "pack://application:,,,/MaterialDesignColors;component/Themes/Recommended/Accent/MaterialDesignColor.Lime.xaml",
            // Tema del redesign (colori, caratteri, stili Tema*): qui l'assembly va nominato, perché
            // "application" nei test è l'host dei test e non la shell.
            "pack://application:,,,/PersonalAutomationTool.Shell;component/Stili/Tema.xaml"
        ];

        /// <summary>Esegue <paramref name="azione"/> sul thread WPF e ne rilancia l'eventuale eccezione.</summary>
        public static void Esegui(Action azione)
        {
            ExceptionDispatchInfo? errore = null;
            DispatcherWpf.Value.Invoke(() =>
            {
                try { azione(); }
                catch (Exception ex) { errore = ExceptionDispatchInfo.Capture(ex); }
            });
            errore?.Throw();
        }

        private static Dispatcher Avvia()
        {
            Dispatcher? dispatcher = null;
            ExceptionDispatchInfo? errore = null;
            using var pronto = new ManualResetEventSlim();

            var thread = new Thread(() =>
            {
                try
                {
                    var applicazione = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                    foreach (string sorgente in Dizionari)
                        applicazione.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri(sorgente) });

                    // Lo stile delle finestre di App.xaml (Stili/FinestraApplicazione.xaml della shell) imposta l'icona con un URI
                    // relativo all'applicazione, che qui è l'host dei test: per costruire MainWindow basta uno stile vuoto
                    // con la stessa chiave.
                    applicazione.Resources["FinestraApplicazioneStyle"] = new Style(typeof(Window));
                    dispatcher = Dispatcher.CurrentDispatcher;
                }
                catch (Exception ex)
                {
                    errore = ExceptionDispatchInfo.Capture(ex);
                }

                pronto.Set();
                if (errore is null)
                    Dispatcher.Run();
            })
            {
                IsBackground = true,
                Name = "Test WPF"
            };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            pronto.Wait();

            errore?.Throw();
            return dispatcher!;
        }
    }
}
