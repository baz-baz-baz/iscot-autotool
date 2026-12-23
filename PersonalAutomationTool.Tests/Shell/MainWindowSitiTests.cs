using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using PersonalAutomationTool.Composizione;
using PersonalAutomationTool.Shell.Finestra;
using PersonalAutomationTool.Shell.Notifiche;
using PersonalAutomationTool.Shell.Preferenze;
using PersonalAutomationTool.Shell.Siti;
using PersonalAutomationTool.Shell.Stili;
using PersonalAutomationTool.Sites.ImcFiorenza;
using PersonalAutomationTool.Sites.ImcFiorenza.Pagine;
using Xunit;

namespace PersonalAutomationTool.Tests.Shell
{
    /// <summary>
    /// Cambio di sito a caldo nella finestra vera (AUDIT_SITI.md §7.5): un sito di prova e IMC Fiorenza vero. Barra
    /// laterale, titolo, pagine, Impostazioni e Sviluppo sono del sito attivo; dopo il cambio non resta nulla del precedente,
    /// e il clic su una notifica dell'altro sito porta prima lì. La finestra non viene mai mostrata.
    /// </summary>
    public sealed class MainWindowSitiTests : IDisposable
    {
        private static readonly TimeSpan AttesaMassima = TimeSpan.FromSeconds(10);

        private readonly DirectoryInfo _cartella = Directory.CreateTempSubdirectory("PatTests_finestraSiti_");
        private readonly Diario _diario = new();
        private readonly List<ModuloDiProva> _moduliAlfa = [];
        private readonly List<string> _avvisi = [];

        public void Dispose()
        {
            try { _cartella.Delete(recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        private GlobalPrefsStore Preferenze() => new(() => Path.Combine(_cartella.FullName, GlobalPrefsStore.NomeFile));

        /// <param name="conferma">La risposta alla domanda sulle modifiche non salvate; per difetto «No».</param>
        private MainWindow CreaFinestra(Func<string, bool>? conferma = null)
        {
            var registrazioni = new[]
            {
                new RegistrazioneSito(SitiDiProva.Alfa, () =>
                {
                    var modulo = new ModuloDiProva(SitiDiProva.Alfa, _diario);
                    _moduliAlfa.Add(modulo);
                    return modulo;
                }),
                // Fiorenza vero, ma con la cartella di lavoro e quella condivisa nella cartella del test, mai sul Desktop.
                new RegistrazioneSito(SitoImcFiorenza.Descrittore, () => new ImcFiorenzaSiteModule(
                    cartellaCondivisa: () => Path.Combine(_cartella.FullName, "condivisa"),
                    desktop: () => Path.Combine(_cartella.FullName, "Desktop"))),
            };
            return new MainWindow(registrazioni, Preferenze(), gestore => new ShellViewModel(gestore, "v0.0.0", new CentroNotifiche(),
                new GestoreTema(Preferenze()), avvisa: messaggio => _avvisi.Add(messaggio), conferma: conferma ?? (_ => false),
                adesso: () => new DateTime(2026, 12, 13, 10, 0, 0)));
        }

        private static async Task AttendiFinoA(Func<bool> condizione, Func<string>? stato = null)
        {
            var cronometro = Stopwatch.StartNew();
            while (cronometro.Elapsed < AttesaMassima)
            {
                bool vero = false;
                AmbienteWpfTest.Esegui(() => vero = condizione());
                if (vero) return;
                await Task.Delay(25);
            }
            string descrizione = string.Empty;
            if (stato is not null) AmbienteWpfTest.Esegui(() => descrizione = stato());
            Assert.Fail("Condizione non raggiunta in tempo. " + descrizione);
        }

        /// <summary>Per i messaggi di errore: dove si trovano ComboBox e selettore. Sul thread WPF.</summary>
        private static string DescriviSelettore(MainWindow finestra) =>
            $"ComboBox={(finestra.CmbSito.SelectedItem as SiteDescriptor)?.Nome}, selezionato={finestra.Shell.Sito.Selezionato.Nome}, " +
            $"attivo={finestra.Shell.Sito.Attivo.Nome}, cambio in corso={finestra.Shell.Sito.CambioInCorso}";

        private static async Task SulThreadWpf(Func<MainWindow, Task> azione, MainWindow finestra)
        {
            Task compito = Task.CompletedTask;
            AmbienteWpfTest.Esegui(() => compito = azione(finestra));
            await compito.WaitAsync(AttesaMassima);
        }

        private static async Task Chiudi(MainWindow? finestra)
        {
            if (finestra is null) return;
            Task arresto = Task.CompletedTask;
            AmbienteWpfTest.Esegui(() =>
            {
                arresto = finestra.Shell.Siti.FermaAsync();
                finestra.Close();
            });
            await arresto.WaitAsync(AttesaMassima);
        }

        private static string? Testo(object? contenuto) => (contenuto as TextBlock)?.Text;

        [Fact]
        public async Task CambioACaldo_BarraLateraleTitoloEPagineDelSitoAttivo()
        {
            MainWindow? finestra = null;
            AmbienteWpfTest.Esegui(() => finestra = CreaFinestra());
            try
            {
                await SulThreadWpf(f => f.AvviaSitoAsync(), finestra!);

                // 1. Il sito di prova, primo dell'elenco: le sue voci, il suo titolo, la sua pagina iniziale.
                AmbienteWpfTest.Esegui(() =>
                {
                    SmaltisciCodaWpf();
                    var f = finestra!;
                    var alfa = _moduliAlfa.Single();
                    Assert.Equal("Personal Automation Tool — Sito Alfa", f.Title);
                    Assert.Same(SitiDiProva.Alfa, f.CmbSito.SelectedItem);
                    Assert.Same(alfa.VociNavigazione, f.VociSito.ItemsSource);
                    Assert.Equal("inizio di Sito Alfa", Testo(f.MainContentControl.Content));
                    Assert.Equal("Inizio", f.Shell.Titolo);
                    Assert.Contains(ModuloDiProva.ChiaveIniziale, alfa.PagineMostrate);

                    f.ApriVoce(ModuloDiProva.ChiaveSecondaria);
                    Assert.Equal("seconda di Sito Alfa", Testo(f.MainContentControl.Content));

                    f.ApriVoce(ChiaviShell.Sviluppo);
                    Assert.Equal("Sviluppo di Sito Alfa", Testo(f.MainContentControl.Content));
                    Assert.Equal("Sviluppo — Sito Alfa", f.Shell.Titolo);
                    Assert.True(f.RbSviluppo.IsChecked);

                    f.ApriVoce(ChiaviShell.Impostazioni);
                    var impostazioni = Assert.IsType<ImpostazioniView>(f.MainContentControl.Content);
                    Assert.Equal("Impostazioni di Sito Alfa", Testo(impostazioni.SezioneSito.Content));
                    Assert.False(f.RbSviluppo.IsChecked);
                });

                // 2. IMC Fiorenza dalla ComboBox: tutto il sito di prova se ne va, compresa la sua sezione di Impostazioni.
                AmbienteWpfTest.Esegui(() =>
                {
                    SmaltisciCodaWpf();
                    finestra!.CmbSito.SelectedItem = SitoImcFiorenza.Descrittore;
                });
                await AttendiFinoA(() => finestra!.Shell.Sito.Attivo == SitoImcFiorenza.Descrittore && !finestra.Shell.Sito.CambioInCorso,
                    () => $"{DescriviSelettore(finestra!)}, avvisi=[{string.Join(" | ", _avvisi)}], diario=[{string.Join(", ", _diario.Righe)}]");

                AmbienteWpfTest.Esegui(() =>
                {
                    SmaltisciCodaWpf();
                    var f = finestra!;
                    Assert.True(_moduliAlfa.Single().Smaltito);
                    Assert.Equal("Personal Automation Tool — IMC Fiorenza", f.Title);
                    Assert.Same(SitoImcFiorenza.Descrittore, f.CmbSito.SelectedItem);
                    Assert.IsType<PanoramicaFiorenzaView>(f.MainContentControl.Content);
                    Assert.True(f.MainContentControl.IsEnabled);
                    Assert.Same(f.Shell.VociNavigazione, f.VociSito.ItemsSource);
                    Assert.DoesNotContain(f.Shell.VociNavigazione, v => v.Testo.Contains("Alfa"));
                    Assert.Equal("1° Turno · 09:00–18:00", f.Shell.TurnoInCorso);

                    // Una pagina che Fiorenza non conosce non apre nulla.
                    f.ApriVoce(ModuloDiProva.ChiaveSecondaria);
                    Assert.IsType<PanoramicaFiorenzaView>(f.MainContentControl.Content);

                    f.ApriVoce(ChiaviShell.Impostazioni);
                    var impostazioni = Assert.IsType<ImpostazioniView>(f.MainContentControl.Content);
                    // La sezione del sito di prova non c'è più: al suo posto quella di Fiorenza, con il suo database.
                    Assert.IsType<ImpostazioniFiorenzaView>(impostazioni.SezioneSito.Content);

                    f.ApriVoce(ChiaviShell.Sviluppo);
                    Assert.IsType<SviluppoFiorenzaView>(f.MainContentControl.Content);
                    Assert.Equal("Sviluppo — IMC Fiorenza", f.Shell.Titolo);
                    // Anche la barra delle applicazioni dice di quale sito è lo Sviluppo aperto (AUDIT_SITI.md §8, Z2).
                    Assert.Equal("Personal Automation Tool — Sviluppo — IMC Fiorenza", f.Title);
                });
                Assert.Equal(SitoImcFiorenza.Id, Preferenze().LeggiSitoAttivo());

                // 3. Clic su una notifica del sito di prova mentre è attivo Fiorenza: prima il cambio, poi la notifica,
                //    consegnata a un modulo nuovo.
                Notifica? notifica = null;
                AmbienteWpfTest.Esegui(() => notifica = finestra!.Shell.Notifiche.Aggiungi("Da controllare", "1 avviso",
                    IconeNotifica.Avviso, TonoNotifica.Attenzione, "contesto di prova", sito: SitiDiProva.Alfa));
                Assert.Equal("[Sito Alfa] Da controllare", notifica!.Titolo);

                await SulThreadWpf(f => f.ApriDaNotificaAsync(notifica), finestra!);

                AmbienteWpfTest.Esegui(() =>
                {
                    SmaltisciCodaWpf();
                    var f = finestra!;
                    Assert.Same(SitiDiProva.Alfa, f.Shell.Sito.Attivo);
                    Assert.Equal(2, _moduliAlfa.Count);
                    Assert.Equal(["contesto di prova"], _moduliAlfa[1].ClicNotifiche);
                    Assert.Empty(_moduliAlfa[0].ClicNotifiche);
                    Assert.Equal("inizio di Sito Alfa", Testo(f.MainContentControl.Content));
                    Assert.Same(_moduliAlfa[1], ((TextBlock)f.MainContentControl.Content).Tag);
                    // Sviluppo di Fiorenza si è chiuso con il cambio: il titolo torna quello del sito.
                    Assert.Equal("Personal Automation Tool — Sito Alfa", f.Title);
                });
                Assert.Empty(_avvisi);
            }
            finally
            {
                await Chiudi(finestra);
            }
        }

        /// <summary>
        /// Un cambio rifiutato (operazione in corso) lascia tutto com'era: la ComboBox torna al sito attivo, la pagina resta
        /// utilizzabile, e l'utente legge perché.
        /// </summary>
        /// <summary>
        /// Il cambio a caldo con una bozza non salvata e Sviluppo aperto e sbloccato (AUDIT_SITI.md §7.5, §7.10). «No» lascia
        /// tutto com'era; «Sì» blocca e chiude Sviluppo, ferma il sito e apre Fiorenza con il suo Sviluppo bloccato. Tornando
        /// indietro non resta nulla del modulo di prima (Z9).
        /// </summary>
        [Fact]
        public async Task CambioConBozzaESviluppoSbloccato_NoTieneTutto_SiChiudeEBlocca()
        {
            var domande = new List<string>();
            bool risposta = false;
            MainWindow? finestra = null;
            AmbienteWpfTest.Esegui(() => finestra = CreaFinestra(domanda =>
            {
                domande.Add(domanda);
                return risposta;
            }));
            try
            {
                await SulThreadWpf(f => f.AvviaSitoAsync(), finestra!);
                AmbienteWpfTest.Esegui(() =>
                {
                    SmaltisciCodaWpf();
                    var f = finestra!;
                    var alfa = _moduliAlfa.Single();
                    alfa.Modifiche = "una nota non salvata";
                    f.ApriVoce(ChiaviShell.Sviluppo);
                    alfa.SbloccoDiProva.Sblocca();
                    Assert.Equal("Personal Automation Tool — Sviluppo — Sito Alfa", f.Title);
                    f.CmbSito.SelectedItem = SitoImcFiorenza.Descrittore;
                });

                // 1. «No»: niente cambia, la bozza resta e Sviluppo resta aperto e sbloccato.
                await AttendiFinoA(() => domande.Count == 1 && !finestra!.Shell.Sito.CambioInCorso,
                    () => $"{DescriviSelettore(finestra!)}, domande={domande.Count}, diario=[{string.Join(", ", _diario.Righe)}]");
                AmbienteWpfTest.Esegui(() =>
                {
                    SmaltisciCodaWpf();
                    var f = finestra!;
                    var alfa = _moduliAlfa.Single();
                    Assert.Equal("In Sito Alfa ci sono una nota non salvata.\n\nPassando a IMC Fiorenza andranno perse. Continuare?", domande[0]);
                    Assert.Same(SitiDiProva.Alfa, f.Shell.Sito.Attivo);
                    Assert.Same(SitiDiProva.Alfa, f.CmbSito.SelectedItem);
                    Assert.False(alfa.Smaltito);
                    Assert.Equal("una nota non salvata", alfa.Modifiche);
                    Assert.True(alfa.SbloccoDiProva.Sbloccato);
                    Assert.Equal("Sviluppo di Sito Alfa", Testo(f.MainContentControl.Content));
                    Assert.True(f.MainContentControl.IsEnabled);
                    Assert.Equal("Personal Automation Tool — Sviluppo — Sito Alfa", f.Title);

                    risposta = true;
                    f.CmbSito.SelectedItem = SitoImcFiorenza.Descrittore;
                });

                // 2. «Sì»: Sviluppo si blocca e si chiude, il sito di prova si ferma, Fiorenza parte bloccato.
                await AttendiFinoA(() => finestra!.Shell.Sito.Attivo == SitoImcFiorenza.Descrittore && !finestra.Shell.Sito.CambioInCorso,
                    () => $"{DescriviSelettore(finestra!)}, domande={domande.Count}, diario=[{string.Join(", ", _diario.Righe)}]");
                AmbienteWpfTest.Esegui(() =>
                {
                    SmaltisciCodaWpf();
                    var f = finestra!;
                    var alfa = _moduliAlfa.Single();
                    Assert.Equal(2, domande.Count);
                    Assert.True(alfa.Smaltito);
                    Assert.False(alfa.SbloccoDiProva.Sbloccato);
                    Assert.NotEqual(true, f.RbSviluppo.IsChecked);
                    Assert.IsType<PanoramicaFiorenzaView>(f.MainContentControl.Content);
                    Assert.Equal("Personal Automation Tool — IMC Fiorenza", f.Title);
                    Assert.False(f.Shell.Sviluppo!.Sbloccato);

                    f.CmbSito.SelectedItem = SitiDiProva.Alfa;
                });

                // 3. Di nuovo sul sito di prova: un modulo nuovo, senza bozza e con Sviluppo bloccato. Fiorenza non aveva
                //    nulla da perdere, quindi nessuna domanda.
                await AttendiFinoA(() => finestra!.Shell.Sito.Attivo == SitiDiProva.Alfa && !finestra.Shell.Sito.CambioInCorso,
                    () => $"{DescriviSelettore(finestra!)}, diario=[{string.Join(", ", _diario.Righe)}]");
                AmbienteWpfTest.Esegui(() =>
                {
                    SmaltisciCodaWpf();
                    var f = finestra!;
                    Assert.Equal(2, _moduliAlfa.Count);
                    var nuovo = _moduliAlfa[1];
                    Assert.Null(nuovo.Modifiche);
                    Assert.False(nuovo.SbloccoDiProva.Sbloccato);
                    Assert.Same(nuovo, ((TextBlock)f.MainContentControl.Content).Tag);
                    Assert.Equal("Personal Automation Tool — Sito Alfa", f.Title);
                    Assert.Equal(2, domande.Count);
                });
                Assert.Empty(_avvisi);
            }
            finally
            {
                await Chiudi(finestra);
            }
        }

        [Fact]
        public async Task CambioRifiutato_TuttoComEra()
        {
            MainWindow? finestra = null;
            AmbienteWpfTest.Esegui(() => finestra = CreaFinestra());
            try
            {
                await SulThreadWpf(f => f.AvviaSitoAsync(), finestra!);
                string dopoLaScelta = string.Empty;
                AmbienteWpfTest.Esegui(() =>
                {
                    // Come nell'app vera, la scelta arriva a finestra ferma: prima finisce il lavoro rimasto in coda dall'avvio.
                    // Senza, con molti test WPF in parallelo sullo stesso thread, la scelta a volte non partiva.
                    SmaltisciCodaWpf();
                    _moduliAlfa.Single().Operazione = "invio in rete";
                    finestra!.CmbSito.SelectedItem = SitoImcFiorenza.Descrittore;
                    dopoLaScelta = DescriviSelettore(finestra);
                });

                await AttendiFinoA(() => _avvisi.Count > 0 && !finestra!.Shell.Sito.CambioInCorso, () =>
                    $"Subito dopo la scelta: {dopoLaScelta}. Ora: {DescriviSelettore(finestra!)}, " +
                    $"avvisi=[{string.Join(" | ", _avvisi)}], diario=[{string.Join(", ", _diario.Righe)}]");

                AmbienteWpfTest.Esegui(() =>
                {
                    SmaltisciCodaWpf();
                    var f = finestra!;
                    Assert.Equal(["In Sito Alfa è in corso: invio in rete. Attendi che finisca, poi passa a IMC Fiorenza."], _avvisi);
                    Assert.Same(SitiDiProva.Alfa, f.CmbSito.SelectedItem);
                    Assert.Same(SitiDiProva.Alfa, f.Shell.Sito.Attivo);
                    Assert.True(f.MainContentControl.IsEnabled);
                    Assert.Equal("inizio di Sito Alfa", Testo(f.MainContentControl.Content));
                    Assert.False(_moduliAlfa.Single().Smaltito);
                });
            }
            finally
            {
                await Chiudi(finestra);
            }
        }

        /// <summary>
        /// Il sito sotto il nome dell'applicazione si legge per intero, con entrambi i siti: lo stile implicito di
        /// MaterialDesign per i ToggleButton (34 px) lo aveva ridotto a "I…", e la barra laterale non deve sforare.
        /// </summary>
        [Fact]
        public async Task SottotitoloDelSito_NonTagliato()
        {
            MainWindow? finestra = null;
            AmbienteWpfTest.Esegui(() => finestra = CreaFinestra());
            try
            {
                await SulThreadWpf(f => f.AvviaSitoAsync(), finestra!);
                AmbienteWpfTest.Esegui(() => VerificaSottotitolo(finestra!, "Sito Alfa · Ruolo Alfa"));

                Task<bool> cambio = Task.FromResult(false);
                AmbienteWpfTest.Esegui(() => cambio = finestra!.Shell.Sito.CambiaAsync(SitoImcFiorenza.Id));
                Assert.True(await cambio.WaitAsync(AttesaMassima));
                AmbienteWpfTest.Esegui(() => VerificaSottotitolo(finestra!, "IMC Fiorenza · Tecnico SSB"));
            }
            finally
            {
                await Chiudi(finestra);
            }
        }

        private static void VerificaSottotitolo(MainWindow finestra, string atteso)
        {
            SmaltisciCodaWpf();
            var contenuto = (FrameworkElement)finestra.Content;
            contenuto.Measure(new Size(1500, 800));
            contenuto.Arrange(new Rect(0, 0, 1500, 800));
            contenuto.UpdateLayout();

            var testo = Discendenti(finestra.CmbSito).OfType<TextBlock>().Single(t => t.Text == atteso);
            var perIntero = new TextBlock { Text = testo.Text, FontSize = testo.FontSize, FontFamily = testo.FontFamily, FontWeight = testo.FontWeight };
            perIntero.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Assert.True(testo.ActualWidth >= perIntero.DesiredSize.Width - 0.5,
                $"'{atteso}' tagliato: {testo.ActualWidth:0.0} px su {perIntero.DesiredSize.Width:0.0}");

            // Dentro la barra laterale: il bordo destro della ComboBox non oltrepassa la sua area utile.
            var barra = (FrameworkElement)VisualTreeHelper.GetParent(VisualTreeHelper.GetParent(finestra.VociSito));
            double destra = finestra.CmbSito.TransformToAncestor(barra).Transform(new Point(finestra.CmbSito.ActualWidth, 0)).X;
            Assert.True(destra <= barra.ActualWidth - 12 + 0.5, $"La ComboBox sfora la barra laterale: {destra:0.0} px su {barra.ActualWidth:0.0}");
        }

        private static IEnumerable<DependencyObject> Discendenti(DependencyObject radice)
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(radice); i++)
            {
                var figlio = VisualTreeHelper.GetChild(radice, i);
                yield return figlio;
                foreach (var discendente in Discendenti(figlio)) yield return discendente;
            }
        }

        /// <summary>
        /// Lascia lavorare WPF prima delle verifiche: i binding di una finestra appena costruita (es. il titolo) si
        /// agganciano con priorità DataBind, dopo le chiamate dei test; nel programma accade prima che la finestra si mostri.
        /// </summary>
        private static void SmaltisciCodaWpf() =>
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
    }
}
