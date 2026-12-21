using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using PersonalAutomationTool.Sites.ImcAvMilano.Core;
using PersonalAutomationTool.Sites.ImcAvMilano.Modules.Email;
using PersonalAutomationTool.Sites.ImcAvMilano.Modules.Email.Dialogs;
using PersonalAutomationTool.Tests.Core;
using Xunit;

namespace PersonalAutomationTool.Tests.Modules.Email
{
    /// <summary>
    /// La Chiusura Ticket aperta direttamente dalla griglia delle flotte (Sprint 58, PROJECT_MEMORY.md
    /// §6.1-septuagies-bis): in testa cartella (la più recente della flotta) e prefisso ND, a destra le macro di
    /// "Avaria Segnalata" sopra quelle di "Descrizione Intervento". La finestra viene costruita, mai mostrata;
    /// LOG &amp; DUMP è una cartella temporanea e le scorciatoie sono fisse, così il vero <c>shortcuts.json</c>
    /// non viene né letto né creato. Gira nella collezione dello stato globale di LOG &amp; DUMP, da sola.
    /// </summary>
    [Collection(CollezioneStatoGlobaleLogDump.Nome)]
    public sealed class ChiusuraTicketDialogTests : IDisposable
    {
        private static readonly List<string> Scorciatoie = ["Nulla Riscontrato", "SIM-GIT"];

        private readonly DirectoryInfo _radice = Directory.CreateTempSubdirectory("PatTests_ChiusuraTicket_");
        private readonly string _logDump;

        public ChiusuraTicketDialogTests()
        {
            string desktop = Directory.CreateDirectory(Path.Combine(_radice.FullName, "Desktop")).FullName;
            var gestore = new LogDumpPathManager(
                Path.Combine(_radice.FullName, "appdata", LogDumpPathManager.NomeFileConfigurazione), () => desktop, TimeSpan.Zero);
            LogDumpPathManager.ImpostaCorrentePerTest(gestore);
            _logDump = AppConfig.LogAndDumpFolder;

            CreaCartella("E404P 12", new DateTime(2026, 12, 1), "SR1111111 LOG E404P 610 04.02HR 011226 Verdi");
            CreaCartella("E404P 34", new DateTime(2026, 12, 10), "SR1247654 LOG E404P 650 04.02HR 101226 Bianchi");
            CreaCartella("ETR700 117", new DateTime(2026, 12, 12), "SR2222222 LOG ETR700 117 04.02HR 121226 Neri");
            CreaCartella("ETR1000 I-F 5", new DateTime(2026, 12, 5), "SR3333333 LOG ETR1000 I-F 5 BISTANDARD 2.1 051226 Rossi");
            CreaCartella("ETR1000IF 9", new DateTime(2026, 12, 11), "SR4444444 LOG ETR1000IF 9 2.1 111226 Rossi");
        }

        public void Dispose()
        {
            LogDumpPathManager.ImpostaCorrentePerTest(null);
            try { _radice.Delete(recursive: true); } catch { /* pulizia best-effort */ }
        }

        private void CreaCartella(string madre, DateTime creazione, string sottocartellaLog)
        {
            string percorso = Directory.CreateDirectory(Path.Combine(_logDump, madre)).FullName;
            Directory.CreateDirectory(Path.Combine(percorso, sottocartellaLog));
            Directory.SetCreationTime(percorso, creazione);
        }

        private static List<string> LeggiScorciatoie(string trainType) => [.. Scorciatoie];

        private static List<T> DiscendentiVisivi<T>(DependencyObject radice) where T : DependencyObject
        {
            var trovati = new List<T>();
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(radice); i++)
            {
                var figlio = VisualTreeHelper.GetChild(radice, i);
                if (figlio is T cercato) trovati.Add(cercato);
                trovati.AddRange(DiscendentiVisivi<T>(figlio));
            }
            return trovati;
        }

        [Fact]
        public void AperturaDiretta_E404P_CartellaPiuRecenteDellaFlotta_LocoDallaCartella_SenzaPrefissoNd()
        {
            AmbienteWpfTest.Esegui(() =>
            {
                var dialog = new ChiusuraTicketDialog(FlotteEmail.E404P, LeggiScorciatoie);

                Assert.Equal(Visibility.Visible, dialog.PnlIntestazione.Visibility);
                Assert.Equal("Chiusura Ticket E404P", dialog.TxtFlotta.Text);
                Assert.Equal(["E404P 12", "E404P 34"], ((IEnumerable<string>)dialog.CmbCartella.ItemsSource).OrderBy(n => n));
                Assert.Equal("E404P 34", dialog.CmbCartella.SelectedItem);
                Assert.Equal("E404P 34", dialog.CartellaSelezionata);
                Assert.Equal(["650"], dialog.LocoGroups.Select(g => g.GroupLocoName));

                Assert.Equal(Visibility.Collapsed, dialog.PnlPrefissoNd.Visibility);
                Assert.False(dialog.PrefissoNd);

                dialog.Close();
            });
        }

        [Fact]
        public void AperturaDiretta_Etr700_InterruttoreNdVisibileESpento()
        {
            AmbienteWpfTest.Esegui(() =>
            {
                var dialog = new ChiusuraTicketDialog(FlotteEmail.Etr700, LeggiScorciatoie);

                Assert.Equal("ETR700 117", dialog.CartellaSelezionata);
                Assert.Equal(Visibility.Visible, dialog.PnlPrefissoNd.Visibility);
                Assert.False(dialog.ChkPrefissoNd.IsChecked);
                Assert.Equal("OFF", dialog.TxtPrefissoNd.Text);

                dialog.ChkPrefissoNd.IsChecked = true;
                Assert.True(dialog.PrefissoNd);
                Assert.Equal("ON", dialog.TxtPrefissoNd.Text);

                dialog.Close();
            });
        }

        [Fact]
        public void DallaSottoVistaIF_CartellaEPrefissoNdSceltiLaRestano()
        {
            AmbienteWpfTest.Esegui(() =>
            {
                var dialog = new ChiusuraTicketDialog("ETR1000 I-F 5", "ETR1000IF", isNd: true, "Chiusura Ticket", LeggiScorciatoie);

                Assert.Equal("ETR1000 I-F 5", dialog.CmbCartella.SelectedItem);
                Assert.Equal("ETR1000 I-F 5", dialog.CartellaSelezionata);
                Assert.Contains("ETR1000IF 9", (IEnumerable<string>)dialog.CmbCartella.ItemsSource);
                Assert.True(dialog.ChkPrefissoNd.IsChecked);
                Assert.True(dialog.PrefissoNd);

                // Le macro di "Avaria Segnalata" sono quelle dell'ETR1000 (§6.1-septuagies-quater).
                Assert.Equal(CatalogoMacroAvaria.PerFlotta(FlotteEmail.Etr1000), dialog.AvariaShortcuts);
                Assert.Equal(Visibility.Visible, dialog.SezioneMacroAvaria.Visibility);

                dialog.Close();
            });
        }

        [Fact]
        public void TipoDiTrenoSconosciuto_IntestazioneNascosta_CartellaPassataUsataComeSempre()
        {
            AmbienteWpfTest.Esegui(() =>
            {
                var dialog = new ChiusuraTicketDialog("E404P 12", "TRENO-PROVA", isNd: false, "Chiusura Ticket", LeggiScorciatoie);

                Assert.Equal(Visibility.Collapsed, dialog.PnlIntestazione.Visibility);
                Assert.Equal("E404P 12", dialog.CartellaSelezionata);
                Assert.Equal(["610"], dialog.LocoGroups.Select(g => g.GroupLocoName));

                dialog.Close();
            });
        }

        [Fact]
        public void CambiaCartella_RicostruisceIRiquadriDalleLocoDellaNuova()
        {
            AmbienteWpfTest.Esegui(() =>
            {
                var dialog = new ChiusuraTicketDialog(FlotteEmail.E404P, LeggiScorciatoie);
                var gruppi = dialog.LocoGroups;

                dialog.CambiaCartella("E404P 12");

                Assert.Equal("E404P 12", dialog.CartellaSelezionata);
                Assert.Same(gruppi, dialog.LocoGroups); // stessa collezione legata allo XAML, svuotata e riempita
                Assert.Equal(["610"], dialog.LocoGroups.Select(g => g.GroupLocoName));

                dialog.Close();
            });
        }

        [Fact]
        public void MacroAvaria_NellaColonnaDiDestra_StessoStileEStessaRigaDelleMacroIntervento()
        {
            AmbienteWpfTest.Esegui(() =>
            {
                var dialog = new ChiusuraTicketDialog(FlotteEmail.Etr1000, LeggiScorciatoie);

                var macroFlotta = CatalogoMacroAvaria.PerFlotta(FlotteEmail.Etr1000);
                Assert.Equal(macroFlotta, dialog.AvariaShortcuts);
                Assert.Equal(Visibility.Visible, dialog.SezioneMacroAvaria.Visibility);
                Assert.Equal(Scorciatoie, dialog.TrainShortcuts);

                // Finestra mai mostrata: i binding degli elenchi si attivano con priorità DataBind, quindi prima si
                // lascia lavorare il dispatcher, poi si misura la sola colonna per generare i pulsanti dei modelli.
                Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
                dialog.PnlMacro.Measure(new Size(900, 3000));
                dialog.PnlMacro.Arrange(new Rect(0, 0, 900, 3000));
                dialog.PnlMacro.UpdateLayout();

                var inserisciAvaria = DiscendentiVisivi<Button>(dialog.ElencoMacroAvaria);
                var inserisciIntervento = DiscendentiVisivi<Button>(dialog.ElencoMacroIntervento);

                Assert.Equal(macroFlotta.Count, inserisciAvaria.Count);
                Assert.Equal(Scorciatoie.Count, inserisciIntervento.Count);

                var stileIntervento = inserisciIntervento[0].Style;
                Assert.NotNull(stileIntervento);
                Assert.All(inserisciAvaria, p =>
                {
                    Assert.Equal("Inserisci", p.Content);
                    Assert.Same(stileIntervento, p.Style);
                    Assert.False(p.Focusable); // il fuoco resta nella casella in cui inserire
                });

                var etichette = DiscendentiVisivi<TextBlock>(dialog.ElencoMacroAvaria).Select(t => t.Text).ToList();
                Assert.Equal(["Scadenza 6 mesi", "Scadenza 12 mesi"], etichette.Where(t => t != "Inserisci"));

                // Avaria sopra, Intervento sotto, nello stesso pannello.
                var figli = dialog.PnlMacro.Children.Cast<UIElement>().ToList();
                Assert.True(figli.IndexOf(dialog.SezioneMacroAvaria) >= 0);
                Assert.True(figli.IndexOf(dialog.SezioneMacroAvaria) < figli.IndexOf(dialog.ElencoMacroIntervento));

                dialog.Close();
            });
        }

        [Fact]
        public void MacroAvaria_SoloDellaFlottaAperta_NessunaSezioneSenzaScadenze()
        {
            AmbienteWpfTest.Esegui(() =>
            {
                var e404p = new ChiusuraTicketDialog(FlotteEmail.E404P, LeggiScorciatoie);
                Assert.Equal(["Scadenza 6 mesi", "Scadenza 12 mesi", "Scadenza V.I", "Scadenza V.T"],
                    e404p.AvariaShortcuts.Select(m => m.Etichetta));
                Assert.All(e404p.AvariaShortcuts, m => Assert.Equal(["ETR500"], m.Flotte));
                Assert.Equal(Visibility.Visible, e404p.SezioneMacroAvaria.Visibility);
                e404p.Close();

                var etr700 = new ChiusuraTicketDialog(FlotteEmail.Etr700, LeggiScorciatoie);
                Assert.Empty(etr700.AvariaShortcuts);
                Assert.Equal(Visibility.Collapsed, etr700.SezioneMacroAvaria.Visibility);
                Assert.Equal(Visibility.Visible, etr700.ElencoMacroIntervento.Visibility);
                etr700.Close();
            });
        }

        [Fact]
        public void HaDatiInseriti_SoloConUnCampoCompilato()
        {
            var gruppo = new LocoGroupModel { GroupLocoName = "650" };
            gruppo.Inputs.Add(new TicketInputModel { SelectedLoco = "650", Avaria = "  " });
            Assert.False(ChiusuraTicketDialog.HaDatiInseriti([gruppo]));

            gruppo.Inputs.Add(new TicketInputModel { DataOra = "2026-12-14 08:00" });
            Assert.True(ChiusuraTicketDialog.HaDatiInseriti([gruppo]));
        }
    }
}
