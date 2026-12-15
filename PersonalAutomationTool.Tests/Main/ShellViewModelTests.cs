using System;
using System.IO;
using PersonalAutomationTool.Core.Eventi;
using PersonalAutomationTool.Core.Profilo;
using PersonalAutomationTool.Modules.Home;
using Xunit;

namespace PersonalAutomationTool.Tests.Main
{
    /// <summary>
    /// Cornice della finestra (redesign UI): i testi della barra di stato e del riquadro profilo che dipendono
    /// solo da data, ora e versione (funzioni pure), e il salvataggio del profilo dal riquadro in basso a sinistra.
    /// </summary>
    public sealed class ShellViewModelTests
    {
        private static readonly DateTime Adesso = new(2026, 12, 13, 9, 30, 0);

        [Fact]
        public void Tabulato_Assente_PuntoSpento()
        {
            var (testo, livello) = ShellViewModel.DescriviTabulato(null, Adesso);

            Assert.Equal("Tabulato REALTIME assente", testo);
            Assert.Equal(LivelloStato.Spento, livello);
        }

        [Fact]
        public void Tabulato_DiOggi_OraEPuntoVerde()
        {
            var (testo, livello) = ShellViewModel.DescriviTabulato(new DateTime(2026, 12, 13, 7, 5, 0), Adesso);

            Assert.Equal("Tabulato REALTIME · oggi 07:05", testo);
            Assert.Equal(LivelloStato.Ok, livello);
        }

        [Fact]
        public void Tabulato_DiIeri_DataEPuntoGiallo()
        {
            var (testo, livello) = ShellViewModel.DescriviTabulato(new DateTime(2026, 12, 12, 18, 0, 0), Adesso);

            Assert.Equal("Tabulato REALTIME · del 12/12", testo);
            Assert.Equal(LivelloStato.Attenzione, livello);
        }

        [Fact]
        public void Tabulato_DopoMezzanotte_NonEPiuDiOggi()
        {
            var (_, livello) = ShellViewModel.DescriviTabulato(
                new DateTime(2026, 12, 12, 23, 59, 0), new DateTime(2026, 12, 13, 0, 1, 0));

            Assert.Equal(LivelloStato.Attenzione, livello);
        }

        [Theory]
        [InlineData(6, 0, "1° Turno · 06:00–14:00")]
        [InlineData(13, 59, "1° Turno · 06:00–14:00")]
        [InlineData(14, 0, "2° Turno · 14:00–22:00")]
        [InlineData(21, 59, "2° Turno · 14:00–22:00")]
        [InlineData(22, 0, "3° Turno · 22:00–06:00")]
        [InlineData(0, 0, "3° Turno · 22:00–06:00")]
        [InlineData(5, 59, "3° Turno · 22:00–06:00")]
        public void Turno_DallOra(int ore, int minuti, string atteso)
        {
            Assert.Equal(atteso, ShellViewModel.DescriviTurno(new TimeOnly(ore, minuti)));
        }

        [Fact]
        public void Versione_TreNumeri()
        {
            Assert.Equal("v2.0.13", ShellViewModel.FormattaVersione(new Version(2, 0, 13, 0)));
        }

        [Fact]
        public void Versione_SenzaBuild_ZeroFinale()
        {
            Assert.Equal("v2.1.0", ShellViewModel.FormattaVersione(new Version(2, 1)));
        }

        [Fact]
        public void Versione_Assente_TestoVuoto()
        {
            Assert.Equal(string.Empty, ShellViewModel.FormattaVersione(null));
        }

        /// <summary>
        /// Dal riquadro del profilo: senza cognome non si salva (è l'"Utente"), con il cognome si salva su disco e
        /// una sessione nuova del programma — come dopo aver spento il PC — lo ritrova già impostato.
        /// </summary>
        [Fact]
        public void SalvaProfilo_ServeIlCognome_PoiRestaDopoIlRiavvio()
        {
            var radice = Directory.CreateTempSubdirectory("ShellProfilo_");
            string file = Path.Combine(radice.FullName, ProfiloUtenteStore.NomeFile);
            try
            {
                AmbienteWpfTest.Esegui(() =>
                {
                    var home = new HomeView();
                    var bus = new EventBus(azione => azione());
                    var shell = new ShellViewModel((HomeViewModel)home.DataContext,
                        new ProfiloUtenteCorrente(new ProfiloUtenteStore(file), bus), bus, () => false);
                    try
                    {
                        Assert.True(shell.ProfiloMancante);
                        shell.ApriProfiloCommand.Execute(null);
                        shell.ModificaNome = "Mario";
                        shell.ModificaCognome = "  ";

                        shell.SalvaProfiloCommand.Execute(null);

                        Assert.Contains("cognome", shell.ErroreProfilo);
                        Assert.True(shell.PopupProfiloAperto);
                        Assert.False(File.Exists(file));

                        shell.ModificaCognome = "Rossi";
                        shell.SalvaProfiloCommand.Execute(null);

                        Assert.Equal(string.Empty, shell.ErroreProfilo);
                        Assert.False(shell.PopupProfiloAperto);
                        Assert.Equal("Mario Rossi", shell.NomeVisualizzato);
                    }
                    finally
                    {
                        shell.Dispose();
                        home.Dispose();
                    }
                });

                // Riavvio: oggetti nuovi, niente in memoria.
                var dopoIlRiavvio = new ProfiloUtenteCorrente(new ProfiloUtenteStore(file), bus: null);
                Assert.Equal("Rossi", dopoIlRiavvio.Profilo.Utente);
                Assert.Equal("Mario", dopoIlRiavvio.Profilo.Nome);
            }
            finally
            {
                try { radice.Delete(recursive: true); } catch { }
            }
        }

        /// <summary>
        /// SVILUPPO (§6.1-septuagies-quater): restare sulla pagina la lascia sbloccata, andare su qualunque altra la
        /// blocca, così al rientro serve di nuovo la password.
        /// </summary>
        [Fact]
        public void LasciareSviluppo_LaBlocca()
        {
            AmbienteWpfTest.Esegui(() =>
            {
                var home = new HomeView();
                var bus = new EventBus(azione => azione());
                var shell = new ShellViewModel((HomeViewModel)home.DataContext,
                    new ProfiloUtenteCorrente(new ProfiloUtenteStore(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "p.json")), bus),
                    bus, () => false);
                try
                {
                    shell.ImpostaSezione(SezioniShell.Sviluppo, "Sviluppo");
                    Assert.True(shell.Sviluppo.Sblocca("12345"));

                    shell.ImpostaSezione(SezioniShell.Sviluppo, "Sviluppo");
                    Assert.True(shell.Sviluppo.Sbloccato);

                    shell.ImpostaSezione(SezioniShell.Verifiche, "Verifiche");
                    Assert.False(shell.Sviluppo.Sbloccato);
                }
                finally
                {
                    shell.Dispose();
                    home.Dispose();
                }
            });
        }

        /// <summary>La campanella apre e chiude il pannello; "Segna tutte come lette" spegne il pallino del centro della cornice.</summary>
        [Fact]
        public void Campanella_ApreEChiudeIlPannello_ESegnaTutteLette()
        {
            AmbienteWpfTest.Esegui(() =>
            {
                var home = new HomeView();
                var bus = new EventBus(azione => azione());
                var centro = new PersonalAutomationTool.Core.Notifiche.CentroNotifiche();
                var shell = new ShellViewModel((HomeViewModel)home.DataContext,
                    new ProfiloUtenteCorrente(new ProfiloUtenteStore(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "p.json")), bus),
                    bus, () => false, centro);
                try
                {
                    centro.Aggiungi("Verifiche aggiornate", "ETR700: 1 nuova", "\uE9D5", PersonalAutomationTool.Core.Notifiche.TonoNotifica.Primario);
                    Assert.Same(centro, shell.Notifiche);
                    Assert.False(shell.NotificheAperte);

                    shell.ApriNotificheCommand.Execute(null);
                    Assert.True(shell.NotificheAperte);
                    Assert.True(shell.Notifiche.HaNonLette);

                    shell.SegnaTutteLetteCommand.Execute(null);
                    Assert.False(shell.Notifiche.HaNonLette);

                    shell.ApriNotificheCommand.Execute(null);
                    Assert.False(shell.NotificheAperte);
                    shell.ApriNotificheCommand.Execute(null);
                    shell.ChiudiNotificheCommand.Execute(null);
                    Assert.False(shell.NotificheAperte);
                }
                finally
                {
                    shell.Dispose();
                    home.Dispose();
                }
            });
        }
    }
}
