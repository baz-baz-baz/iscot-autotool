using System;
using System.IO;
using System.Linq;
using PersonalAutomationTool.Shell.Finestra;
using PersonalAutomationTool.Shell.Notifiche;
using PersonalAutomationTool.Shell.Preferenze;
using PersonalAutomationTool.Shell.Siti;
using PersonalAutomationTool.Shell.Stili;
using Xunit;

namespace PersonalAutomationTool.Tests.Shell
{
    /// <summary>
    /// La cornice della finestra (AUDIT_SITI.md §7.2): ciò che mostra viene dal sito attivo — voci, barra di stato,
    /// profilo, Sviluppo, testi della X — e al cambio di sito non resta nulla del precedente. Siti di prova, sul thread WPF.
    /// </summary>
    public sealed class ShellViewModelTests : IDisposable
    {
        private static readonly DateTime Adesso = new(2026, 12, 13, 9, 30, 0);

        private readonly DirectoryInfo _cartella = Directory.CreateTempSubdirectory("PatTests_cornice_");
        private readonly Diario _diario = new();

        public void Dispose()
        {
            try { _cartella.Delete(recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        private GlobalPrefsStore Preferenze() => new(() => Path.Combine(_cartella.FullName, GlobalPrefsStore.NomeFile));

        /// <summary>Gestore e cornice sul thread WPF; i siti di prova si attivano e si cambiano senza attese.</summary>
        private (GestoreSiti Gestore, ShellViewModel Cornice) Crea()
        {
            var gestore = new GestoreSiti(
                [
                    new RegistrazioneSito(SitiDiProva.Alfa, () => new ModuloDiProva(SitiDiProva.Alfa, _diario)),
                    new RegistrazioneSito(SitiDiProva.Beta, () => new ModuloDiProva(SitiDiProva.Beta, _diario)),
                ],
                Preferenze(), SitiDiProva.Host);
            var cornice = new ShellViewModel(gestore, "v2.0.16", new CentroNotifiche(), new GestoreTema(Preferenze()),
                avvisa: messaggio => throw new InvalidOperationException($"Avviso non atteso: {messaggio}"), conferma: _ => true,
                adesso: () => Adesso);
            return (gestore, cornice);
        }

        private static void Completa(System.Threading.Tasks.Task compito)
        {
            Assert.True(compito.IsCompleted, "I siti di prova si attivano e si fermano senza attese");
            compito.GetAwaiter().GetResult();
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

        [Fact]
        public void PrimaDellAvvio_CorniceVuota()
        {
            AmbienteWpfTest.Esegui(() =>
            {
                var (gestore, cornice) = Crea();
                using (cornice)
                {
                    Assert.Empty(cornice.VociNavigazione);
                    Assert.Empty(cornice.VociBarraStato);
                    Assert.Null(cornice.Profilo);
                    Assert.Null(cornice.Sviluppo);
                    Assert.True(cornice.ProfiloMancante);
                    Assert.Equal("Imposta il tuo nome", cornice.NomeVisualizzato);
                    Assert.False(cornice.ApriProfiloCommand.CanExecute(null));
                    Assert.Equal("Cerca…", cornice.SegnapostoRicerca);
                    Assert.Equal("Personal Automation Tool — Sito Alfa", cornice.SuggerimentoIcona);
                }
                Completa(gestore.FermaAsync());
            });
        }

        /// <summary>Voci, barra di stato, turno, ricerca e testi della X vengono dal sito attivo; al cambio, tutti dal nuovo.</summary>
        [Fact]
        public void Cornice_SegueIlSitoAttivo()
        {
            AmbienteWpfTest.Esegui(() =>
            {
                var (gestore, cornice) = Crea();
                using (cornice)
                {
                    Completa(gestore.AvviaAsync());
                    var alfa = Assert.IsType<ModuloDiProva>(gestore.Modulo);

                    Assert.Same(alfa.VociNavigazione, cornice.VociNavigazione);
                    Assert.Same(alfa.VociBarraStato, cornice.VociBarraStato);
                    Assert.Same(alfa.Profilo, cornice.Profilo);
                    Assert.Same(alfa.Sviluppo, cornice.Sviluppo);
                    Assert.Equal("Turno unico · 08:00–17:00", cornice.TurnoInCorso);
                    Assert.Equal("Cerca in Sito Alfa…", cornice.SegnapostoRicerca);
                    Assert.Equal("Cerca in Sito Alfa… (Ctrl+K)", cornice.SuggerimentoRicerca);
                    Assert.Equal("Chiude del tutto il programma", cornice.SuggerimentoEsci);

                    alfa.Lavoro = "sorvegliare la cartella";
                    alfa.Badge = 3;
                    cornice.RileggiStato();
                    Assert.Equal("Chiude del tutto il programma: smette di sorvegliare la cartella", cornice.SuggerimentoEsci);
                    Assert.Contains("continua a sorvegliare la cartella", cornice.SuggerimentoInBackground);
                    Assert.Equal("Personal Automation Tool — Sito Alfa · 3 novità", cornice.SuggerimentoIcona);

                    Completa(gestore.CambiaAsync(SitiDiProva.Beta.Id, _ => true));
                    var beta = Assert.IsType<ModuloDiProva>(gestore.Modulo);

                    Assert.Same(beta.VociNavigazione, cornice.VociNavigazione);
                    Assert.DoesNotContain(cornice.VociNavigazione, v => v.Testo.Contains("Alfa"));
                    Assert.Same(beta.Profilo, cornice.Profilo);
                    Assert.Equal("Fuori turno", cornice.TurnoInCorso);
                    Assert.Equal(0, cornice.ContatoreBadge);
                    Assert.Null(cornice.LavoroInBackground);
                    Assert.Equal("Chiude del tutto il programma", cornice.SuggerimentoEsci);
                    Assert.Equal("Personal Automation Tool — Sito Beta", cornice.SuggerimentoIcona);
                    Assert.Equal("Cerca in Sito Beta…", cornice.SegnapostoRicerca);
                }
                Completa(gestore.FermaAsync());
            });
        }

        /// <summary>Il nome scritto in un sito resta lì: nell'altro il riquadro chiede di nuovo il nome (profilo per sito).</summary>
        [Fact]
        public void Profilo_ServeIlCognome_ERestaNelSuoSito()
        {
            AmbienteWpfTest.Esegui(() =>
            {
                var (gestore, cornice) = Crea();
                using (cornice)
                {
                    Completa(gestore.AvviaAsync());
                    Assert.True(cornice.ProfiloMancante);

                    cornice.ApriProfiloCommand.Execute(null);
                    Assert.True(cornice.PopupProfiloAperto);
                    cornice.ModificaNome = "Mario";
                    cornice.ModificaCognome = "  ";
                    cornice.SalvaProfiloCommand.Execute(null);

                    Assert.Equal("Scrivi il cognome.", cornice.ErroreProfilo);
                    Assert.True(cornice.PopupProfiloAperto);

                    cornice.ModificaCognome = "Rossi";
                    cornice.SalvaProfiloCommand.Execute(null);

                    Assert.Equal(string.Empty, cornice.ErroreProfilo);
                    Assert.False(cornice.PopupProfiloAperto);
                    Assert.False(cornice.ProfiloMancante);
                    Assert.Equal("Mario Rossi", cornice.NomeVisualizzato);
                    Assert.Equal("Mario Rossi", cornice.NomeECid); // il CID è facoltativo
                    Assert.Equal("MR", cornice.Iniziali);

                    cornice.ApriProfiloCommand.Execute(null);
                    cornice.ModificaCid = "0012345";
                    cornice.SalvaProfiloCommand.Execute(null);
                    Assert.Equal("Mario Rossi", cornice.NomeVisualizzato);
                    Assert.Equal("Mario Rossi · CID 0012345", cornice.NomeECid);

                    cornice.ModificaCid = "scritto e non salvato";
                    cornice.ApriProfiloCommand.Execute(null);
                    Assert.Equal("0012345", cornice.ModificaCid);
                    Completa(gestore.CambiaAsync(SitiDiProva.Beta.Id, _ => true));

                    Assert.False(cornice.PopupProfiloAperto);
                    Assert.True(cornice.ProfiloMancante);
                    Assert.Equal("Imposta il tuo nome", cornice.NomeVisualizzato);
                    Assert.Equal("Imposta il tuo nome", cornice.NomeECid);
                }
                Completa(gestore.FermaAsync());
            });
        }

        /// <summary>Sviluppo resta sbloccato finché si resta sulla sua pagina; qualunque altra pagina la blocca.</summary>
        [Fact]
        public void LasciareSviluppo_LaBlocca()
        {
            AmbienteWpfTest.Esegui(() =>
            {
                var (gestore, cornice) = Crea();
                using (cornice)
                {
                    Completa(gestore.AvviaAsync());
                    var sblocco = Assert.IsType<ModuloDiProva>(gestore.Modulo).SbloccoDiProva;

                    cornice.ImpostaPagina(ChiaviShell.Sviluppo, "Sviluppo — Sito Alfa");
                    sblocco.Sblocca();
                    cornice.ImpostaPagina(ChiaviShell.Sviluppo, "Sviluppo — Sito Alfa");
                    Assert.True(sblocco.Sbloccato);

                    cornice.ImpostaPagina(ModuloDiProva.ChiaveSecondaria, "Seconda", voceEvidenziata: ModuloDiProva.ChiaveSecondaria);
                    Assert.False(sblocco.Sbloccato);
                    Assert.Equal("Seconda", cornice.Titolo);
                    Assert.True(cornice.VociNavigazione.Single(v => v.Chiave == ModuloDiProva.ChiaveSecondaria).Selezionata);
                    Assert.False(cornice.VociNavigazione.Single(v => v.Chiave == ModuloDiProva.ChiaveIniziale).Selezionata);
                }
                Completa(gestore.FermaAsync());
            });
        }

        /// <summary>La campanella apre e chiude il pannello; ogni notifica porta il prefisso del suo sito.</summary>
        [Fact]
        public void Campanella_PannelloPrefissoESegnaTutteLette()
        {
            AmbienteWpfTest.Esegui(() =>
            {
                var (gestore, cornice) = Crea();
                using (cornice)
                {
                    Completa(gestore.AvviaAsync());
                    var voce = cornice.Notifiche.Aggiungi("Verifiche aggiornate", "ETR700: 1 nuova", IconeNotifica.Aggiorna,
                        TonoNotifica.Primario, sito: SitiDiProva.Alfa);
                    Assert.Equal("[Sito Alfa] Verifiche aggiornate", voce.Titolo);
                    Assert.Equal(SitiDiProva.Alfa.Id, voce.Sito);

                    cornice.ApriNotificheCommand.Execute(null);
                    Assert.True(cornice.NotificheAperte);
                    Assert.True(cornice.Notifiche.HaNonLette);

                    cornice.SegnaTutteLetteCommand.Execute(null);
                    Assert.False(cornice.Notifiche.HaNonLette);

                    cornice.ApriNotificheCommand.Execute(null);
                    Assert.False(cornice.NotificheAperte);
                    cornice.ApriNotificheCommand.Execute(null);

                    // Il cambio di sito chiude il pannello: le notifiche restano, ciascuna con il suo prefisso.
                    Completa(gestore.CambiaAsync(SitiDiProva.Beta.Id, _ => true));
                    Assert.False(cornice.NotificheAperte);
                    Assert.Single(cornice.Notifiche.Voci);
                }
                Completa(gestore.FermaAsync());
            });
        }
    }
}
