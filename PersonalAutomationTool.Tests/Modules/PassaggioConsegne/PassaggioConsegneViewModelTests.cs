using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.Eventi;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.Profilo;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.RealtimeImc;
using PersonalAutomationTool.Sites.ImcAvMilano.Modules.PassaggioConsegne;
using PersonalAutomationTool.Sites.ImcAvMilano.Modules.Verifiche;
using Xunit;
using T = PersonalAutomationTool.Tests.Core.RealtimeImc.PresenzaTrenoTests;
using PersonalAutomationTool.Shell.Infrastruttura;
using PersonalAutomationTool.Tests.Core.RealtimeImc;

namespace PersonalAutomationTool.Tests.Modules.PassaggioConsegne
{
    /// <summary>
    /// Tier 1: il ViewModel del modulo PASSAGGIO CONSEGNE, con PDF, Outlook e finestre di dialogo
    /// sostituiti da implementazioni finte.
    ///
    /// <para>
    /// <b>Perché il flusso "Genera Mail" è verificabile qui.</b> Nella prima versione del modulo
    /// l'esportazione partiva da un gestore <c>Click</c> nel code-behind che catturava la vista WPF:
    /// non c'era modo di provarla senza aprire una finestra e Outlook. Ora PDF, posta e notifiche
    /// passano da tre interfacce iniettate, quindi la sequenza completa — cattura dello snapshot,
    /// generazione del PDF, apertura della bozza con oggetto e destinatari giusti — si verifica in
    /// memoria, in millisecondi.
    /// </para>
    /// </summary>
    public sealed class PassaggioConsegneViewModelTests
    {
        // ------------------------------------------------------------------
        // Struttura del modulo
        // ------------------------------------------------------------------

        [Fact]
        public void EspoleTreSchede_UnaPerFlotta()
        {
            var vm = CreaViewModel();

            Assert.Equal(["ETR 500", "ETR 700", "ETR 1000"], vm.Rapportini.Select(r => r.TipoTreno));
        }

        [Fact]
        public void AllApertura_LaPrimaSchedaEQuellaSelezionata() =>
            Assert.Equal("ETR 500", CreaViewModel().RapportinoSelezionato.TipoTreno);

        [Theory]
        [InlineData("ETR 500", "500", "E404P", "Passaggio Consegne IMC AV Milano ETR 500")]
        [InlineData("ETR 700", "700", "ETR700", "Passaggio Consegne IMC AV Milano ETR 700")]
        [InlineData("ETR 1000", "1000", "ETR1000", "Passaggio Consegne IMC AV Milano ETR 1000")]
        public void OgniSchedaHaFlottaDestinatariEOggettoCorretti(
            string tipoTreno, string fleetId, string destinatariKey, string oggetto)
        {
            var rapportino = CreaViewModel().Rapportini.Single(r => r.TipoTreno == tipoTreno);

            Assert.Equal(fleetId, rapportino.FleetId);
            Assert.Equal(destinatariKey, rapportino.DestinatariKey);
            Assert.Equal(oggetto, rapportino.OggettoEmail);
        }

        [Fact]
        public void LaSchedaEtr500UsaLaChiaveDestinatariE404P()
        {
            // La flotta si chiama "ETR 500" nell'interfaccia ma "E404P" in destinatari.json: è lo
            // scostamento di nomi descritto in §5.3 di PROJECT_MEMORY.md, e sbagliarlo significa
            // mandare il rapportino a nessuno.
            var etr500 = CreaViewModel().Rapportini.First();

            Assert.Equal("E404P", etr500.DestinatariKey);
        }

        // ------------------------------------------------------------------
        // Popolamento da VERIFICHE
        // ------------------------------------------------------------------

        [Fact]
        public void ApplicaVerifiche_UnaRigaPerTreno_ConLeLocoRaggruppate()
        {
            var rapportino = PassaggioConsegneModelsTests.CreaRapportino();
            var verifiche = new List<VerificheModel>
            {
                new() { Treno = "ETR700 12", Loco = "101", Avaria = "SSB" },
                new() { Treno = "ETR700 12", Loco = "102", Avaria = "Altro" },
                new() { Treno = "ETR700 15", Loco = "150", Avaria = "SSB" }
            };

            PassaggioConsegneViewModel.ApplicaVerifiche(rapportino, verifiche);

            Assert.Equal("ETR700 12", rapportino.Movimenti[0].Treno);
            Assert.Equal("101 - 102", rapportino.Movimenti[0].Loco);
            Assert.Equal("ETR700 15", rapportino.Movimenti[1].Treno);
            Assert.Equal("150", rapportino.Movimenti[1].Loco);
        }

        [Fact]
        public void ApplicaVerifiche_LeQuattroColonneDiMovimentoPartonoDaNo()
        {
            var rapportino = PassaggioConsegneModelsTests.CreaRapportino();

            PassaggioConsegneViewModel.ApplicaVerifiche(rapportino,
                [new VerificheModel { Treno = "ETR700 12", Loco = "101" }]);

            var riga = rapportino.Movimenti[0];
            Assert.Equal("No", riga.DataIngresso);
            Assert.Equal("No", riga.OraIngresso);
            Assert.Equal("No", riga.DataUscita);
            Assert.Equal("No", riga.OraUscita);
        }

        [Fact]
        public void ApplicaVerifiche_LeRigheInEccessoRestanoCompletamenteVuote()
        {
            // Le righe non usate non devono riempirsi di "No": nel PDF apparirebbero come attività
            // esistenti e mai movimentate.
            var rapportino = PassaggioConsegneModelsTests.CreaRapportino();

            PassaggioConsegneViewModel.ApplicaVerifiche(rapportino,
                [new VerificheModel { Treno = "ETR700 12", Loco = "101" }]);

            foreach (var riga in rapportino.Movimenti.Skip(1))
            {
                Assert.Equal(string.Empty, riga.Treno);
                Assert.Equal(string.Empty, riga.DataIngresso);
            }
        }

        [Fact]
        public void ApplicaVerifiche_MantieneLeDieciRigheDelTemplateAncheConPochiTreni()
        {
            var rapportino = PassaggioConsegneModelsTests.CreaRapportino();

            PassaggioConsegneViewModel.ApplicaVerifiche(rapportino,
                [new VerificheModel { Treno = "ETR700 12", Loco = "101" }]);

            Assert.Equal(10, rapportino.Movimenti.Count);
        }

        [Fact]
        public void ApplicaVerifiche_LaTabellaCresceSeITreniSuperanoLeRigheDelTemplate()
        {
            var rapportino = PassaggioConsegneModelsTests.CreaRapportino();
            var verifiche = Enumerable.Range(1, 14)
                .Select(i => new VerificheModel { Treno = $"ETR700 {i}", Loco = $"{100 + i}" })
                .ToList();

            PassaggioConsegneViewModel.ApplicaVerifiche(rapportino, verifiche);

            Assert.Equal(14, rapportino.Movimenti.Count);
            Assert.Equal(Enumerable.Range(1, 14), rapportino.Movimenti.Select(m => m.Numero));
        }

        [Fact]
        public void ApplicaVerifiche_TreniSenzaNomeVengonoIgnorati()
        {
            var rapportino = PassaggioConsegneModelsTests.CreaRapportino();

            PassaggioConsegneViewModel.ApplicaVerifiche(rapportino,
            [
                new VerificheModel { Treno = "   ", Loco = "999" },
                new VerificheModel { Treno = "ETR700 12", Loco = "101" }
            ]);

            Assert.Equal("ETR700 12", rapportino.Movimenti[0].Treno);
        }

        [Fact]
        public void ApplicaVerifiche_LocoDuplicateVengonoRaccolteUnaVoltaSola()
        {
            var rapportino = PassaggioConsegneModelsTests.CreaRapportino();

            PassaggioConsegneViewModel.ApplicaVerifiche(rapportino,
            [
                new VerificheModel { Treno = "ETR700 12", Loco = "101" },
                new VerificheModel { Treno = "ETR700 12", Loco = "101" }
            ]);

            Assert.Equal("101", rapportino.Movimenti[0].Loco);
        }

        [Fact]
        public void ApplicaVerifiche_ElencoNullo_NonSollevaEccezioni()
        {
            var rapportino = PassaggioConsegneModelsTests.CreaRapportino();

            PassaggioConsegneViewModel.ApplicaVerifiche(rapportino, null);

            Assert.Equal(10, rapportino.Movimenti.Count);
            Assert.All(rapportino.Movimenti, m => Assert.Equal(string.Empty, m.Treno));
        }

        // ------------------------------------------------------------------
        // Genera Mail
        // ------------------------------------------------------------------

        [Fact]
        public async Task GeneraMail_EsportaIlPdfEApreLaBozza()
        {
            var pdf = new PdfExporterFinto();
            var posta = new MailServiceFinto();
            var vm = CreaViewModel(pdf, posta);

            await vm.GeneraMailAsync();

            Assert.Equal(1, pdf.Chiamate);
            Assert.Equal(1, posta.Chiamate);
            Assert.Equal(pdf.PercorsoRestituito, posta.UltimoPercorsoPdf);
        }

        [Fact]
        public async Task GeneraMail_UsaOggettoEDestinatariDellaSchedaSelezionata()
        {
            var posta = new MailServiceFinto();
            var vm = CreaViewModel(mailService: posta);
            vm.RapportinoSelezionato = vm.Rapportini.Single(r => r.TipoTreno == "ETR 1000");

            await vm.GeneraMailAsync();

            Assert.Equal("Passaggio Consegne IMC AV Milano ETR 1000", posta.UltimoOggetto);
            Assert.Equal("ETR1000", posta.UltimaChiaveDestinatari);
        }

        [Fact]
        public async Task GeneraMail_LoSnapshotRiflettteIDatiCompilati()
        {
            var posta = new MailServiceFinto();
            var vm = CreaViewModel(mailService: posta);
            var rapportino = vm.RapportinoSelezionato;
            rapportino.Nome = "Alessio";
            rapportino.Cognome = "Rossetti";
            rapportino.TurnoSelezionato = TurnoPredefinito.Primo;
            rapportino.Interventi[0].TrenoLoco = "E404P 618";
            rapportino.Interventi[0].CompilazioneOdl = true;

            await vm.GeneraMailAsync();

            var snapshot = posta.UltimoSnapshot!;
            Assert.Equal("Alessio", snapshot.Nome);
            Assert.Equal("06:00", snapshot.OraInizio);
            Assert.Equal("14:00", snapshot.OraFine);
            Assert.Equal("Si", snapshot.Interventi[0].CompilazioneOdl);
            Assert.Equal("No", snapshot.Interventi[0].ChiusuraTicket);
        }

        [Fact]
        public async Task GeneraMail_LeRigheNonCompilateRestanoVuoteNelloSnapshot()
        {
            var posta = new MailServiceFinto();
            var vm = CreaViewModel(mailService: posta);
            // Una spunta su una riga senza TRENO-LOCO né DESCRIZIONE: nel PDF non deve produrre "Si".
            vm.RapportinoSelezionato.Interventi[2].CompReport = true;

            await vm.GeneraMailAsync();

            var riga = posta.UltimoSnapshot!.Interventi[2];
            Assert.Equal(string.Empty, riga.CompReport);
            Assert.Equal(string.Empty, riga.CompilazioneOdl);
        }

        [Fact]
        public async Task GeneraMail_ChiedeLoStatoEDoLoPassaAllaMail()
        {
            var posta = new MailServiceFinto();
            var statoDialog = new StatoTurnoDialogServiceFinto { Risposta = StatoTurno.AttivitaImminentiOInCorso };
            var vm = CreaViewModel(mailService: posta, statoTurnoDialog: statoDialog);

            await vm.GeneraMailAsync();

            Assert.Equal(1, statoDialog.Chiamate);
            Assert.Equal(StatoTurno.AttivitaImminentiOInCorso, posta.UltimoStato);
        }

        [Fact]
        public async Task GeneraMail_SeIlDialogDiStatoVieneAnnullato_NonGeneraNePdfNeEmail()
        {
            var pdf = new PdfExporterFinto();
            var posta = new MailServiceFinto();
            var statoDialog = new StatoTurnoDialogServiceFinto { Risposta = null };
            var vm = CreaViewModel(pdf, posta, statoTurnoDialog: statoDialog);

            await vm.GeneraMailAsync();

            Assert.Equal(1, statoDialog.Chiamate);
            Assert.Equal(0, pdf.Chiamate);
            Assert.Equal(0, posta.Chiamate);
        }

        [Fact]
        public async Task GeneraMail_SeIlPdfFallisce_NonSiApreAlcunaBozzaEVieneSegnalato()
        {
            var posta = new MailServiceFinto();
            var notifica = new NotificaFinta();
            var vm = CreaViewModel(new PdfExporterFinto { Eccezione = new InvalidOperationException("disco pieno") },
                posta, notifica);

            await vm.GeneraMailAsync();

            Assert.Equal(0, posta.Chiamate);
            Assert.Single(notifica.Errori);
            Assert.Contains("disco pieno", notifica.Errori[0]);
        }

        [Fact]
        public async Task GeneraMail_SeOutlookFallisce_IlPercorsoDelPdfVieneComunicato()
        {
            // Il turno non deve andare perso solo perché Outlook non è disponibile: il PDF esiste già
            // e il tecnico deve sapere dove trovarlo.
            var pdf = new PdfExporterFinto();
            var notifica = new NotificaFinta();
            var vm = CreaViewModel(pdf, new MailServiceFinto { Eccezione = new InvalidOperationException("Outlook assente") }, notifica);

            await vm.GeneraMailAsync();

            Assert.Single(notifica.Errori);
            Assert.Contains("Outlook assente", notifica.Errori[0]);
            Assert.Contains(pdf.PercorsoRestituito, notifica.Errori[0]);
        }

        [Fact]
        public async Task GeneraMail_AlTermineIlModuloNonRestaOccupato()
        {
            var vm = CreaViewModel();

            await vm.GeneraMailAsync();

            Assert.False(vm.IsBusy);
            Assert.Equal(string.Empty, vm.StatoOperazione);
        }

        [Fact]
        public async Task GeneraMail_DopoInvioRiuscito_SvuotaIlRapportino()
        {
            // Il modulo non ha persistenza e resta in memoria per tutta la sessione: se l'app non
            // viene chiusa fra un turno e il successivo, un secondo "Genera Mail" premuto ore dopo
            // senza aggiornare i campi riprodurrebbe silenziosamente lo stesso identico rapportino
            // del collega smontante. Svuotare i dati a invio riuscito rende l'errore visibile subito
            // (rapportino vuoto), non nella casella di posta (mail duplicata con nome sbagliato).
            var vm = CreaViewModel();
            var rapportino = vm.RapportinoSelezionato;
            rapportino.Nome = "Alessio";
            rapportino.Cognome = "Rossetti";
            rapportino.TurnoSelezionato = TurnoPredefinito.Primo;
            rapportino.Interventi[0].TrenoLoco = "E404P 618";
            rapportino.Interventi[0].ChiusuraTicket = true;

            await vm.GeneraMailAsync();

            Assert.Equal(string.Empty, rapportino.Nome);
            Assert.Equal(string.Empty, rapportino.Cognome);
            Assert.Null(rapportino.TurnoSelezionato);
            Assert.Equal(string.Empty, rapportino.Interventi[0].TrenoLoco);
            Assert.False(rapportino.Interventi[0].ChiusuraTicket);
        }

        [Fact]
        public async Task GeneraMail_SeOutlookFallisce_IlRapportinoNonVieneSvuotato()
        {
            // Il turno non deve andare perso: se la bozza non si apre l'operatore deve poter
            // riprovare "Genera Mail" senza aver perso i dati già compilati.
            var posta = new MailServiceFinto { Eccezione = new InvalidOperationException("Outlook assente") };
            var vm = CreaViewModel(mailService: posta);
            var rapportino = vm.RapportinoSelezionato;
            rapportino.Nome = "Alessio";
            rapportino.Interventi[0].TrenoLoco = "E404P 618";

            await vm.GeneraMailAsync();

            Assert.Equal("Alessio", rapportino.Nome);
            Assert.Equal("E404P 618", rapportino.Interventi[0].TrenoLoco);
        }

        // ------------------------------------------------------------------
        // Righe e reset
        // ------------------------------------------------------------------

        [Fact]
        public void AggiungiIntervento_AggiungeUnaRigaAllaSchedaSelezionata()
        {
            var vm = CreaViewModel();
            int prima = vm.RapportinoSelezionato.Interventi.Count;

            vm.AggiungiInterventoCommand.Execute(null);

            Assert.Equal(prima + 1, vm.RapportinoSelezionato.Interventi.Count);
        }

        [Fact]
        public void RimuoviIntervento_ConParametro_RimuoveLaRigaIndicata()
        {
            var vm = CreaViewModel();
            var riga = vm.RapportinoSelezionato.Interventi[1];
            riga.TrenoLoco = "da rimuovere";

            vm.RimuoviInterventoCommand.Execute(riga);

            Assert.DoesNotContain(riga, vm.RapportinoSelezionato.Interventi);
        }

        [Fact]
        public void AggiungiERimuoviInterventoNonSvolto_MantieneLaNumerazioneSenzaBuchi()
        {
            var vm = CreaViewModel();

            vm.AggiungiInterventoNonSvoltoCommand.Execute(null);
            vm.RimuoviInterventoNonSvoltoCommand.Execute(vm.RapportinoSelezionato.InterventiNonSvolti[3]);

            Assert.Equal(
                Enumerable.Range(1, vm.RapportinoSelezionato.InterventiNonSvolti.Count),
                vm.RapportinoSelezionato.InterventiNonSvolti.Select(n => n.Numero));
        }

        [Fact]
        public void Reset_Confermato_SvuotaLaSchedaERiportaLaDataAOggi()
        {
            var vm = CreaViewModel(notifica: new NotificaFinta { RispostaConferma = true });
            var r = vm.RapportinoSelezionato;
            r.Nome = "Alessio";
            r.Data = new DateTime(2020, 1, 1);
            r.Interventi[0].TrenoLoco = "E404P 618";

            vm.ResetCommand.Execute(null);

            Assert.Equal(string.Empty, r.Nome);
            Assert.Equal(DateTime.Today, r.Data);
            Assert.Equal(string.Empty, r.Interventi[0].TrenoLoco);
        }

        [Fact]
        public void Reset_Annullato_NonToccaNulla()
        {
            var vm = CreaViewModel(notifica: new NotificaFinta { RispostaConferma = false });
            vm.RapportinoSelezionato.Nome = "Alessio";

            vm.ResetCommand.Execute(null);

            Assert.Equal("Alessio", vm.RapportinoSelezionato.Nome);
        }

        [Fact]
        public void Reset_AgisceSoloSullaSchedaSelezionata()
        {
            var vm = CreaViewModel(notifica: new NotificaFinta { RispostaConferma = true });
            vm.Rapportini[0].Nome = "Primo";
            vm.Rapportini[1].Nome = "Secondo";
            vm.RapportinoSelezionato = vm.Rapportini[0];

            vm.ResetCommand.Execute(null);

            Assert.Equal(string.Empty, vm.Rapportini[0].Nome);
            Assert.Equal("Secondo", vm.Rapportini[1].Nome);
        }

        // ------------------------------------------------------------------
        // Avviso "verifiche nuove" (§6.1-quinquagies)
        // ------------------------------------------------------------------

        private static VerificheAggiornate VariazioneDiProva() =>
            new(new VerificheVariazioni([new VariazioneFlotta("700", 1, 0, [@"C:\H\Verifiche ETR700.xlsx"])]), Notificabile: true);

        [Fact]
        public async Task VerificheCambiate_AvvisoAcceso_TabelleIntatte_ConfermaLoSpegne()
        {
            var bus = new EventBus(azione => azione());
            int letture = 0;
            using var vm = new PassaggioConsegneViewModel(new PdfExporterFinto(), new MailServiceFinto(),
                new NotificaFinta { RispostaConferma = true }, new StatoTurnoDialogServiceFinto(),
                _ => { letture++; return null; }, caricaVerificheAllAvvio: false, bus: bus);
            Assert.False(vm.VerificheNuoveDisponibili);

            bus.Pubblica(VariazioneDiProva());

            // Solo l'avviso: le tabelle non vengono riscritte (date e orari scritti a mano durante il turno).
            Assert.True(vm.VerificheNuoveDisponibili);
            Assert.Equal(0, letture);

            vm.AggiornaDaVerificheCommand.Execute(null);
            await AttendiFinoA(() => !vm.VerificheNuoveDisponibili);

            Assert.False(vm.VerificheNuoveDisponibili);
            Assert.True(letture > 0);
        }

        [Fact]
        public void VerificheCambiate_AggiornamentoRifiutato_AvvisoResta()
        {
            var bus = new EventBus(azione => azione());
            using var vm = new PassaggioConsegneViewModel(new PdfExporterFinto(), new MailServiceFinto(),
                new NotificaFinta { RispostaConferma = false }, new StatoTurnoDialogServiceFinto(),
                _ => null, caricaVerificheAllAvvio: false, bus: bus);

            bus.Pubblica(VariazioneDiProva());
            vm.AggiornaDaVerificheCommand.Execute(null);

            Assert.True(vm.VerificheNuoveDisponibili);
        }

        [Fact]
        public void Dispose_RilasciaLaSottoscrizione()
        {
            var bus = new EventBus(azione => azione());
            var vm = new PassaggioConsegneViewModel(new PdfExporterFinto(), new MailServiceFinto(),
                new NotificaFinta(), new StatoTurnoDialogServiceFinto(), _ => null, caricaVerificheAllAvvio: false, bus: bus);

            vm.Dispose();
            bus.Pubblica(VariazioneDiProva());

            Assert.False(vm.VerificheNuoveDisponibili);
            Assert.Equal(0, bus.ContaSottoscrizioni<VerificheAggiornate>());
        }

        private static async Task AttendiFinoA(Func<bool> condizione)
        {
            var limite = DateTime.UtcNow.AddSeconds(5);
            while (!condizione() && DateTime.UtcNow < limite) await Task.Delay(20);
        }

        // ------------------------------------------------------------------
        // Supporto
        // ------------------------------------------------------------------

        // ------------------------------------------------------------------
        // Profilo utente: nome e cognome precompilati
        // ------------------------------------------------------------------

        private static readonly ProfiloUtente MarcoRossi = new("Marco", "Rossi");

        [Fact]
        public void Profilo_AllAvvio_PrecompilaTuttiETreIRapportini()
        {
            var vm = CreaViewModel(profilo: () => MarcoRossi);

            Assert.All(vm.Rapportini, r =>
            {
                Assert.Equal("Marco", r.Nome);
                Assert.Equal("Rossi", r.Cognome);
            });
        }

        [Fact]
        public void ProfiloVuoto_NessunaPrecompilazione()
        {
            var vm = CreaViewModel(profilo: () => ProfiloUtente.Vuoto);

            Assert.All(vm.Rapportini, r => Assert.Equal(string.Empty, r.Nome));
        }

        [Fact]
        public void Profilo_ICampiRestanoModificabili()
        {
            var vm = CreaViewModel(profilo: () => MarcoRossi);

            vm.RapportinoSelezionato.Cognome = "Bianchi";

            Assert.Equal("Bianchi", vm.RapportinoSelezionato.Cognome);
        }

        [Fact]
        public async Task Profilo_DopoInvioRiuscito_IlRapportinoRestaVuoto()
        {
            // §6.1-quadragies-ter: dopo un invio il rapportino si svuota, nome compreso, anche con il profilo
            // impostato. Ripartire precompilati riaprirebbe la strada al rapportino mandato da un collega con
            // il nome di chi ha smontato.
            var vm = CreaViewModel(profilo: () => MarcoRossi);
            var rapportino = vm.RapportinoSelezionato;
            rapportino.Interventi[0].TrenoLoco = "E404P 618";

            await vm.GeneraMailAsync();

            Assert.Equal(string.Empty, rapportino.Nome);
            Assert.Equal(string.Empty, rapportino.Cognome);
        }

        [Fact]
        public async Task UsaProfilo_DopoInvio_RicompilaNomeECognomeInUnClic()
        {
            var vm = CreaViewModel(profilo: () => MarcoRossi);
            await vm.GeneraMailAsync();

            vm.UsaProfiloCommand.Execute(null);

            Assert.Equal("Marco", vm.RapportinoSelezionato.Nome);
            Assert.Equal("Rossi", vm.RapportinoSelezionato.Cognome);
        }

        [Fact]
        public void Reset_ConfermatoDallOperatore_RipartiDalProfilo()
        {
            var vm = CreaViewModel(notifica: new NotificaFinta { RispostaConferma = true }, profilo: () => MarcoRossi);
            vm.RapportinoSelezionato.Cognome = "Bianchi";
            vm.RapportinoSelezionato.Interventi[0].TrenoLoco = "E404P 618";

            vm.ResetCommand.Execute(null);

            Assert.Equal("Rossi", vm.RapportinoSelezionato.Cognome);
            Assert.Equal(string.Empty, vm.RapportinoSelezionato.Interventi[0].TrenoLoco);
        }

        [Fact]
        public void ProfiloCambiato_AggiornaSoloICampiNonModificatiAMano()
        {
            var bus = new EventBus(azione => azione());
            using var vm = new PassaggioConsegneViewModel(new PdfExporterFinto(), new MailServiceFinto(),
                new NotificaFinta(), new StatoTurnoDialogServiceFinto(), _ => null,
                caricaVerificheAllAvvio: false, bus: bus, profilo: () => MarcoRossi);
            vm.Rapportini[1].Cognome = "Bianchi";   // ETR 700: compilato per un collega

            bus.Pubblica(new ProfiloUtenteCambiato(MarcoRossi, new ProfiloUtente("Luca", "Verdi")));

            Assert.Equal("Verdi", vm.Rapportini[0].Cognome);
            Assert.Equal("Luca", vm.Rapportini[0].Nome);
            Assert.Equal("Bianchi", vm.Rapportini[1].Cognome);
            Assert.Equal("Luca", vm.Rapportini[1].Nome);
            Assert.Equal("Verdi", vm.ProfiloAttuale.Cognome);
        }

        // ------------------------------------------------------------------
        // Realtime (§6.1-septuagies): attività previste in "Genera Mail", orari nella tabella movimenti
        // ------------------------------------------------------------------

        private static readonly DateTime OggiAlleDieci = RealtimePassaggioConsegneTests.OggiAlleDieci;

        /// <summary>Verifiche ETR700: il 31 con due, il 13 con una.</summary>
        private static IReadOnlyList<VerificheModel>? VerificheEtr700(string flotta) => flotta == "700"
            ?
            [
                new() { Treno = "31", Loco = "2031", Avaria = "Sostituzione filtro", FleetIdentifier = "700" },
                new() { Treno = "31", Loco = "2031", Avaria = "Controllo pantografo", FleetIdentifier = "700" },
                new() { Treno = "13", Loco = "2013", Avaria = "Perdita aria", FleetIdentifier = "700" },
            ]
            : [];

        /// <summary>Il 31 deve entrare alle 18:40, il 13 è entrato alle 08:05.</summary>
        private static TabulatoRealtimeImc TabulatoConIl31InArrivo() => T.Tabulato(
            T.Ingresso("700-031", "18:40", binario: "FAP 7"),
            T.Ingresso("700-013", "08:00", "08:05"));

        [Fact]
        public async Task GeneraMail_TreniConVerificheInArrivo_ProposteNelDialogEScritteNellaMail()
        {
            var dialog = new StatoTurnoDialogServiceFinto { Risposta = StatoTurno.AttivitaPreviste };
            var posta = new MailServiceFinto();
            var vm = CreaViewModel(mailService: posta, statoTurnoDialog: dialog,
                leggiVerifiche: VerificheEtr700, tabulato: TabulatoConIl31InArrivo);
            vm.RapportinoSelezionato = vm.Rapportini[1]; // ETR 700

            await vm.GeneraMailAsync();

            var treno = Assert.Single(dialog.UltimoSuggerimento!.Treni);
            Assert.Equal("ETR700 31", treno.Treno);
            Assert.Equal(2, treno.Verifiche.Count);
            Assert.Same(dialog.UltimoSuggerimento, posta.UltimePreviste);
            Assert.Equal(StatoTurno.AttivitaPreviste, posta.UltimoStato);
            Assert.False(vm.IsBusy);
        }

        [Fact]
        public async Task GeneraMail_SceltoNessunaAttivita_NienteElencoNellaMail()
        {
            var dialog = new StatoTurnoDialogServiceFinto { Risposta = StatoTurno.NessunaAttivita };
            var posta = new MailServiceFinto();
            var vm = CreaViewModel(mailService: posta, statoTurnoDialog: dialog,
                leggiVerifiche: VerificheEtr700, tabulato: TabulatoConIl31InArrivo);
            vm.RapportinoSelezionato = vm.Rapportini[1];

            await vm.GeneraMailAsync();

            Assert.NotNull(dialog.UltimoSuggerimento);
            Assert.Null(posta.UltimePreviste);
        }

        [Fact]
        public async Task GeneraMail_AltraFlotta_NessunSuggerimento()
        {
            var dialog = new StatoTurnoDialogServiceFinto();
            var vm = CreaViewModel(statoTurnoDialog: dialog, leggiVerifiche: VerificheEtr700, tabulato: TabulatoConIl31InArrivo);
            // Scheda ETR 500: le sue verifiche (nessuna) non hanno treni in arrivo.

            await vm.GeneraMailAsync();

            Assert.Equal(1, dialog.Chiamate);
            Assert.Null(dialog.UltimoSuggerimento);
        }

        [Fact]
        public async Task GeneraMail_TabulatoNonDiOggiOAssente_ComePrima_SenzaLeggereLeVerifiche()
        {
            int letture = 0;
            var ieri = RealtimePassaggioConsegneTests.TabulatoDel(OggiAlleDieci.AddDays(-1), T.Ingresso("700-031", "18:40"));
            foreach (var tabulato in new Func<TabulatoRealtimeImc?>[] { () => ieri, () => null })
            {
                var dialog = new StatoTurnoDialogServiceFinto();
                var vm = CreaViewModel(statoTurnoDialog: dialog, tabulato: tabulato,
                    leggiVerifiche: f => { letture++; return VerificheEtr700(f); });
                vm.RapportinoSelezionato = vm.Rapportini[1];

                await vm.GeneraMailAsync();

                Assert.Equal(1, dialog.Chiamate);
                Assert.Null(dialog.UltimoSuggerimento);
            }
            Assert.Equal(0, letture);
        }

        [Fact]
        public async Task GeneraMail_LetturaVerificheFallita_MailComunque()
        {
            var dialog = new StatoTurnoDialogServiceFinto();
            var posta = new MailServiceFinto();
            var vm = CreaViewModel(mailService: posta, statoTurnoDialog: dialog, tabulato: TabulatoConIl31InArrivo,
                leggiVerifiche: _ => throw new System.IO.IOException("OneDrive non risponde"));
            vm.RapportinoSelezionato = vm.Rapportini[1];

            await vm.GeneraMailAsync();

            Assert.Null(dialog.UltimoSuggerimento);
            Assert.Equal(1, posta.Chiamate);
        }

        [Fact]
        public async Task Movimenti_CaricatiDaVerifiche_PrendonoGliOrariDelRealtime_EPoiOgniNuovoTabulato()
        {
            var bus = new EventBus(azione => azione());
            var tabulato = TabulatoConIl31InArrivo();
            using var vm = CreaViewModel(leggiVerifiche: VerificheEtr700, tabulato: () => tabulato, bus: bus);

            vm.AggiornaDaVerificheCommand.Execute(null);
            var etr700 = vm.Rapportini[1];
            await AttendiFinoA(() => etr700.Movimenti.Any(m => m.Treno == "13"));

            var il13 = etr700.Movimenti.Single(m => m.Treno == "13");
            var il31 = etr700.Movimenti.Single(m => m.Treno == "31");
            Assert.Equal(("14/03/2026", "08:05"), (il13.DataIngresso, il13.OraIngresso));
            Assert.Equal("No", il31.OraIngresso);

            // Il 31 entra: il nuovo tabulato aggiorna la tabella da solo.
            bus.Pubblica(new TabulatoRealtimeImcAggiornato(T.Tabulato(
                T.Ingresso("700-031", "18:40", "18:52", binario: "FAP 7"),
                T.Ingresso("700-013", "08:00", "08:05"))));

            Assert.Equal(("14/03/2026", "18:52"), (il31.DataIngresso, il31.OraIngresso));
        }

        [Fact]
        public void Dispose_RilasciaAncheLaSottoscrizioneAlTabulato()
        {
            var bus = new EventBus(azione => azione());
            var vm = CreaViewModel(bus: bus);
            vm.Rapportini[1].Movimenti[0].PopolaDaVerifiche("31", "2031");

            vm.Dispose();
            bus.Pubblica(new TabulatoRealtimeImcAggiornato(T.Tabulato(T.Ingresso("700-031", "08:42", "08:58"))));

            Assert.Equal("No", vm.Rapportini[1].Movimenti[0].OraIngresso);
        }

        private static PassaggioConsegneViewModel CreaViewModel(
            IRapportinoPdfExporter? pdfExporter = null,
            IRapportinoMailService? mailService = null,
            INotificaUtente? notifica = null,
            IStatoTurnoDialogService? statoTurnoDialog = null,
            Func<string, IReadOnlyList<VerificheModel>?>? leggiVerifiche = null,
            Func<ProfiloUtente>? profilo = null,
            Func<TabulatoRealtimeImc?>? tabulato = null,
            EventBus? bus = null) =>
            new(pdfExporter ?? new PdfExporterFinto(),
                mailService ?? new MailServiceFinto(),
                notifica ?? new NotificaFinta(),
                statoTurnoDialog ?? new StatoTurnoDialogServiceFinto(),
                leggiVerifiche ?? (_ => null),
                caricaVerificheAllAvvio: false,
                bus: bus,
                profilo: profilo,
                tabulato: tabulato,
                adesso: () => OggiAlleDieci);

        private sealed class PdfExporterFinto : IRapportinoPdfExporter
        {
            public string PercorsoRestituito { get; init; } = @"C:\temp\rapportino.pdf";
            public Exception? Eccezione { get; init; }
            public int Chiamate { get; private set; }

            public string Esporta(RapportinoSnapshot rapportino)
            {
                Chiamate++;
                if (Eccezione != null) throw Eccezione;
                return PercorsoRestituito;
            }
        }

        private sealed class MailServiceFinto : IRapportinoMailService
        {
            public Exception? Eccezione { get; init; }
            public int Chiamate { get; private set; }
            public RapportinoSnapshot? UltimoSnapshot { get; private set; }
            public string? UltimoPercorsoPdf { get; private set; }
            public string? UltimaChiaveDestinatari { get; private set; }
            public string? UltimoOggetto { get; private set; }
            public StatoTurno? UltimoStato { get; private set; }
            public AttivitaPrevisteRealtime? UltimePreviste { get; private set; }

            public void ApriBozza(RapportinoSnapshot rapportino, string percorsoPdf, string destinatariKey, string oggetto, StatoTurno stato,
                AttivitaPrevisteRealtime? previste = null)
            {
                UltimePreviste = previste;
                Chiamate++;
                UltimoSnapshot = rapportino;
                UltimoPercorsoPdf = percorsoPdf;
                UltimaChiaveDestinatari = destinatariKey;
                UltimoOggetto = oggetto;
                UltimoStato = stato;
                if (Eccezione != null) throw Eccezione;
            }
        }

        private sealed class StatoTurnoDialogServiceFinto : IStatoTurnoDialogService
        {
            /// <summary>Risposta simulata; <c>null</c> riproduce "Annulla" o la chiusura del dialog.</summary>
            public StatoTurno? Risposta { get; init; } = StatoTurno.NessunaAttivita;
            public int Chiamate { get; private set; }
            public AttivitaPrevisteRealtime? UltimoSuggerimento { get; private set; }

            public StatoTurno? ChiediStato(AttivitaPrevisteRealtime? suggerimento = null)
            {
                Chiamate++;
                UltimoSuggerimento = suggerimento;
                return Risposta;
            }
        }

        private sealed class NotificaFinta : INotificaUtente
        {
            public bool RispostaConferma { get; init; } = true;
            public List<string> Errori { get; } = [];
            public List<string> Informazioni { get; } = [];

            public void Errore(string messaggio, string titolo) => Errori.Add(messaggio);
            public void Informazione(string messaggio, string titolo) => Informazioni.Add(messaggio);
            public bool Conferma(string messaggio, string titolo) => RispostaConferma;
        }
    }
}
