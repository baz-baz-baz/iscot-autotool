using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using PersonalAutomationTool.Sites.ImcFiorenza.Componenti;
using Xunit;

namespace PersonalAutomationTool.Tests.Siti.ImcFiorenza.Componenti
{
    /// <summary>Cercare e scegliere un apparato: solo dal catalogo del treno, nome e PN sempre insieme. Prima il modello, poi il controllo vero.</summary>
    public sealed class SceltaComponenteTests
    {
        private readonly List<VoceComponente?> _scelte = [];

        private SceltaComponenteViewModel Crea(FamigliaTreni? famiglia, string nome = "", string pn = "", Func<VoceComponente, string?>? rifiuta = null)
        {
            var scelta = new SceltaComponenteViewModel(CataloghiDiProva.Di, _scelte.Add, rifiuta);
            scelta.Mostra(famiglia, nome, pn);
            return scelta;
        }

        [Fact]
        public void SenzaTreno_NonSiCerca()
        {
            var scelta = Crea(null);
            Assert.Equal((false, SceltaComponenteViewModel.SenzaTreno), (scelta.Abilitato, scelta.Guida));
            scelta.Apri();
            scelta.Nome = "PIASTRA";
            Assert.False(scelta.Aperto);
            Assert.Empty(scelta.Risultati);

            var senza = new SceltaComponenteViewModel(_ => null, _scelte.Add);
            senza.Mostra(FamigliaTreni.Etr521, "", "");
            Assert.Equal((false, "Il catalogo ETR 521 non c'è ancora: arriva da «componenti_fiorenza.db» nella cartella SharePoint"), (senza.Abilitato, senza.Guida));
        }

        /// <summary>Ogni treno vede solo il suo, scrivendo il nome o il PN.</summary>
        [Theory]
        [InlineData(FamigliaTreni.Etr421522, CataloghiDiProva.Solo421522, "al.1", CataloghiDiProva.Solo521, "be.2", "Nessun componente trovato per 421/522")]
        [InlineData(FamigliaTreni.Etr521, CataloghiDiProva.Solo521, "be.2", CataloghiDiProva.Solo421522, "al.1", "Nessun componente trovato per 521")]
        public void OgniTreno_SoloIlSuoCatalogo(FamigliaTreni famiglia, string suo, string suoPn, string altrui, string altruiPn, string nessuno)
        {
            var scelta = Crea(famiglia);
            scelta.Apri();
            Assert.Contains(scelta.Risultati, v => v.Nome == suo);
            Assert.DoesNotContain(scelta.Risultati, v => v.Nome == altrui);

            scelta.Nome = suo[..4].ToLowerInvariant();
            Assert.Equal([suo], scelta.Risultati.Select(v => v.Nome));
            scelta.Annulla();
            scelta.Pn = suoPn;
            Assert.Equal([suo], scelta.Risultati.Select(v => v.Nome));
            scelta.Annulla();

            foreach (Action scrivi in new Action[] { () => scelta.Nome = altrui, () => scelta.Pn = altruiPn })
            {
                scrivi();
                Assert.Equal((true, true, nessuno), (scelta.Aperto, scelta.SenzaRisultati, scelta.TestoSenzaRisultati));
                Assert.False(scelta.Conferma());
                scelta.Lasciato();
                Assert.Equal(("", "", true), (scelta.Nome, scelta.Pn, scelta.HaErrore));
            }
            Assert.Empty(_scelte);
        }

        [Fact]
        public void Tastiera_FrecceInvioEscTab()
        {
            var scelta = Crea(FamigliaTreni.Etr421522);
            scelta.Nome = "pneumatica";
            Assert.Equal("PIASTRA PNEUMATICA N", scelta.Evidenziata!.Nome);
            scelta.Sposta(+1);
            scelta.Sposta(+1); // si ferma all'ultima
            Assert.Equal("PIASTRA PNEUMATICA R", scelta.Evidenziata!.Nome);
            scelta.Sposta(-1);
            scelta.Sposta(+1);
            Assert.True(scelta.Conferma());
            Assert.Equal(("PIASTRA PNEUMATICA R", "2/563062", false), (scelta.Nome, scelta.Pn, scelta.Aperto));
            Assert.Equal("PIASTRA PNEUMATICA R", Assert.Single(_scelte)!.Nome);
            Assert.False(scelta.Conferma()); // a elenco chiuso Invio non sceglie nulla

            // Esc: si torna alla scelta di prima.
            scelta.Pn = "AL";
            Assert.True(scelta.Annulla());
            Assert.Equal(("PIASTRA PNEUMATICA R", "2/563062", false, false), (scelta.Nome, scelta.Pn, scelta.Aperto, scelta.HaErrore));
            Assert.False(scelta.Annulla());

            // Tab: sceglie se non c'è dubbio, altrimenti lascia e basta.
            scelta.Pn = "al.1";
            scelta.Passa();
            Assert.Equal(("SCHEDA ALFA", "AL.100"), (scelta.Nome, scelta.Pn));
            scelta.Nome = "pneum";
            scelta.Passa();
            scelta.Lasciato();
            Assert.Equal(("SCHEDA ALFA", "AL.100", true), (scelta.Nome, scelta.Pn, scelta.HaErrore));
        }

        [Fact]
        public void TestoFuoriElenco_TornaLaSceltaDiPrima()
        {
            var scelta = Crea(FamigliaTreni.Etr421522, "SCHEDA ALFA", "AL.100");
            scelta.Nome = "SCHEDA AL";
            Assert.False(scelta.HaErrore); // mentre si scrive non si rimprovera
            scelta.Lasciato();
            Assert.Equal(("SCHEDA ALFA", "AL.100"), (scelta.Nome, scelta.Pn));
            Assert.Equal("«SCHEDA AL» non è una voce del catalogo ETR 421/522: è rimasto l'apparato di prima", scelta.Errore);
            Assert.Empty(_scelte);

            scelta.Nome = "";
            scelta.Lasciato(); // cancellato il nome, resta il PN della scelta di prima: l'apparato si toglie
            Assert.Equal(("", "", false), (scelta.Nome, scelta.Pn, scelta.HaErrore));
            Assert.Null(Assert.Single(_scelte));
        }

        [Fact]
        public void NomeScrittoPerIntero_ValeComeScelta_EIlPulsanteSvuota()
        {
            var scelta = Crea(FamigliaTreni.Etr521);
            Assert.False(scelta.SvuotaCommand.CanExecute(null));
            scelta.Nome = "piastra pneumatica n";
            scelta.Lasciato();
            Assert.Equal(("PIASTRA PNEUMATICA N", "2/563062"), (scelta.Nome, scelta.Pn));
            scelta.SvuotaCommand.Execute(null);
            Assert.Equal(("", "", null), (scelta.Nome, scelta.Pn, scelta.Scelta));
            Assert.Equal(2, _scelte.Count);
        }

        [Fact]
        public void DatiGiaScritti_DellAltroTreno_SiSegnalano()
        {
            var scelta = Crea(FamigliaTreni.Etr521, "SCHEDA ALFA", "AL.100");
            Assert.Null(scelta.Scelta);
            Assert.Equal("«SCHEDA ALFA» (P/N AL.100) non è nel catalogo ETR 521: sceglilo dall'elenco", scelta.Errore);
            scelta.Mostra(FamigliaTreni.Etr421522, "SCHEDA ALFA", "AL.100");
            Assert.False(scelta.HaErrore);
            Assert.NotNull(scelta.Scelta);
        }

        [Fact]
        public void VoceRifiutata_RestaQuellaDiPrima()
        {
            var scelta = Crea(FamigliaTreni.Etr421522, "PIASTRA", "1", v => v.Nome == "SCHEDA ALFA" ? "c'è già" : null);
            scelta.Pn = "AL.100";
            scelta.Conferma();
            Assert.Equal(("PIASTRA", "1", "c'è già"), (scelta.Nome, scelta.Pn, scelta.Errore));
            Assert.Empty(_scelte);
        }

        // ------------------------------------------------------------------ il controllo

        private static IEnumerable<DependencyObject> Discendenti(DependencyObject padre)
        {
            for (int n = 0; n < VisualTreeHelper.GetChildrenCount(padre); n++)
            {
                var figlio = VisualTreeHelper.GetChild(padre, n);
                yield return figlio;
                foreach (var altro in Discendenti(figlio)) yield return altro;
            }
        }

        private static void Premi(TextBox campo, Key tasto) =>
            campo.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(campo)!, 0, tasto) { RoutedEvent = Keyboard.PreviewKeyDownEvent });

        [Fact]
        public void Controllo_SiScrive_SiSceglie_NomeEPnInsieme() => AmbienteWpfTest.Esegui(() =>
        {
            var scelta = Crea(FamigliaTreni.Etr421522);
            var controllo = new ComponentSearchPicker { DataContext = scelta, Width = 700 };
            using var sorgente = new HwndSource(new HwndSourceParameters("prova") { WindowStyle = 0, Width = 720, Height = 200 }) { RootVisual = controllo };
            controllo.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle); // l'elenco si apre solo in una pagina già caricata
            Assert.Equal(("Apparato", "Part number"), (System.Windows.Automation.AutomationProperties.GetName(controllo.TxtNome), System.Windows.Automation.AutomationProperties.GetName(controllo.TxtPn)));

            controllo.TxtNome.Text = "pneum";
            Assert.True(controllo.Tendina.IsOpen);
            Assert.Equal(2, controllo.LstRisultati.Items.Count);
            controllo.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            string[] scritte = [.. Discendenti(controllo.LstRisultati).OfType<TextBlock>().Select(t => t.Text)];
            Assert.Contains("PIASTRA PNEUMATICA N", scritte);
            Assert.Contains("2/563062", scritte); // in ogni riga anche il PN

            Premi(controllo.TxtNome, Key.Down);
            Premi(controllo.TxtNome, Key.Enter);
            Assert.False(controllo.Tendina.IsOpen);
            Assert.Equal(("PIASTRA PNEUMATICA R", "2/563062"), (controllo.TxtNome.Text, controllo.TxtPn.Text));

            controllo.TxtPn.Text = "be.200"; // è dell'altro treno
            controllo.UpdateLayout();
            Assert.Equal((Visibility.Visible, "Nessun componente trovato per 421/522"), (controllo.TxtNessuno.Visibility, controllo.TxtNessuno.Text));
            Premi(controllo.TxtPn, Key.Enter);
            Assert.Single(_scelte);
            Premi(controllo.TxtPn, Key.Escape);
            Assert.Equal(("PIASTRA PNEUMATICA R", "2/563062", false), (controllo.TxtNome.Text, controllo.TxtPn.Text, controllo.Tendina.IsOpen));

            controllo.BtnSvuota.Command.Execute(null);
            Assert.Equal(("", ""), (controllo.TxtNome.Text, controllo.TxtPn.Text));

            scelta.Mostra(null, "", "");
            controllo.UpdateLayout();
            Assert.Equal((false, false, Visibility.Visible, SceltaComponenteViewModel.SenzaTreno), (controllo.TxtNome.IsEnabled, controllo.TxtPn.IsEnabled, controllo.TxtGuida.Visibility, controllo.TxtGuida.Text));
        });
    }
}
