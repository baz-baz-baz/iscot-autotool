using System.Collections.Generic;
using System.Linq;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.Attivita;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.Eventi;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.Profilo;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.RealtimeImc;
using PersonalAutomationTool.Sites.ImcAvMilano.Modules.Panoramica;
using PersonalAutomationTool.Sites.ImcAvMilano.Modules.Verifiche;
using PersonalAutomationTool.Tests.Core.RealtimeImc;
using Xunit;

namespace PersonalAutomationTool.Tests.Modules.Panoramica
{
    /// <summary>
    /// La Panoramica lavora solo a video, accorpa gli avvisi in un ricalcolo solo, rilegge le cartelle solo quando
    /// cambiano, e porta ogni pulsante alla pagina giusta.
    /// </summary>
    public sealed class PanoramicaViewModelTests
    {
        [Fact]
        public void NonAVideo_NessunCalcoloNessunaLettura()
        {
            var p = new PanoramicaDiProva();

            p.Vm.Segnala(cartelle: true);
            p.Bus.Pubblica(new LogDumpModificato());

            Assert.Empty(p.Dispatcher);
            Assert.Equal(0, p.LettureCartelle);
            Assert.Equal(string.Empty, p.Vm.Saluto);
        }

        [Fact]
        public void AVideo_CalcolaTutto()
        {
            var vm = new PanoramicaDiProva().Mostrata();

            Assert.Equal("Buongiorno, Mario", vm.Saluto);
            Assert.Equal("SABATO 14 MARZO 2026", vm.DataEstesa);
            Assert.Equal("Turno mattino · 06–14 · IMC AV Milano", vm.Sottotitolo);

            Assert.Equal(new Indicatore(3, "2 in sospeso da oltre 7 giorni", Tono.Attenzione), vm.KpiInterventi);
            Assert.Equal(new Indicatore(3, "2 nuove dall'ultimo controllo", Tono.Info), vm.KpiVerifiche);
            Assert.Equal(new Indicatore(1, "1 in arrivo", Tono.Neutro), vm.KpiTreni);
            Assert.Equal(new Indicatore(1, "Connessione non configurata", Tono.Attenzione), vm.KpiZip);

            // Dalla più vecchia.
            Assert.Equal(["ETR500 23", "ETR700 117", "ETR1000 56"], vm.Interventi.Select(r => r.Nome));
            var etr700 = vm.Interventi[1];
            Assert.Equal(("SR1247654", "9 giorni", Tono.Attenzione, "3/5", "Creare gli ZIP"),
                (etr700.Ticket, etr700.Eta, etr700.TonoEta, etr700.Avanzamento, etr700.ProssimoPasso));
            Assert.Contains("Archivio ZIP: 1 di 2", etr700.Suggerimento);
            Assert.Equal("Oggi", vm.Interventi[2].Eta);

            Assert.Equal(["ETR700 31", "ETR500 23", "ETR700 12"], vm.Treni.Select(t => t.Treno));
            Assert.Equal(string.Empty, vm.AltriTreni);
            Assert.True(vm.TabulatoPresente);

            Assert.Equal(
            [
                AzionePanoramica.ApriIntervento,  // ETR500 23, 22 giorni
                AzionePanoramica.Verifiche,       // ETR700 31 in cantiere con verifiche
                AzionePanoramica.ApriIntervento,  // ETR700 117, 9 giorni
                AzionePanoramica.Impostazioni,    // 1 ZIP da inviare senza connessione
            ], vm.DaFare.Select(v => v.Azione));
            Assert.Equal("Da fare: rinominare i PDF, compilare l'email, creare gli ZIP, inviare in rete", vm.DaFare[0].Dettaglio);
        }

        [Fact]
        public void LogDumpNonRaggiungibile_PrimaVoceERete_ConfigurataNessunAvvisoZip()
        {
            var p = new PanoramicaDiProva { LogDumpNonRaggiungibile = true, ReteConfigurata = true };

            var vm = p.Mostrata();

            Assert.Equal(Tono.Pericolo, vm.KpiInterventi.Tono);
            Assert.Equal((Tono.Pericolo, AzionePanoramica.Impostazioni), (vm.DaFare[0].Tono, vm.DaFare[0].Azione));
            Assert.Equal(new Indicatore(1, "Connessione configurata", Tono.Neutro), vm.KpiZip);
            Assert.DoesNotContain(vm.DaFare, v => v.Titolo.Contains("ZIP"));
        }

        [Fact]
        public void PiuAvvisiInsieme_UnRicalcoloSolo_CartelleRilette_SoloSeCambiate()
        {
            var p = new PanoramicaDiProva();
            p.Mostrata();
            Assert.Equal(3, p.LettureCartelle);

            p.Vm.Segnala();
            p.Vm.Segnala();
            Assert.Single(p.Dispatcher);
            p.Gira();
            Assert.Equal(3, p.LettureCartelle);

            p.Bus.Pubblica(new LogDumpModificato());
            p.Gira();
            Assert.Equal(6, p.LettureCartelle);
        }

        [Fact]
        public void TornandoAVideo_AggiornaCiòCheÈCambiatoNelFrattempo()
        {
            var p = new PanoramicaDiProva();
            p.Mostrata();

            p.Vm.InVista = false;
            p.Profilo = new("Lucia", "Bianchi");
            p.Bus.Pubblica(new ProfiloUtenteCambiato(new("Mario", "Rossi"), p.Profilo));
            Assert.Empty(p.Dispatcher);
            Assert.Equal("Buongiorno, Mario", p.Vm.Saluto);

            p.Mostrata();
            Assert.Equal("Buongiorno, Lucia", p.Vm.Saluto);
        }

        [Fact]
        public void InvioInRete_RileggeLeCartelle()
        {
            var p = new PanoramicaDiProva();
            p.Mostrata();
            p.SulServer.Add("SR1247654 LOG ETR700 117 SW 050326 Rossi.zip");

            p.Registro.Registra(TipoAttivita.Rete, "1 ZIP inviato in rete", "ETR700 117");
            p.Gira();

            Assert.Equal(0, p.Vm.KpiZip.Valore);
            Assert.Equal("1 ZIP inviato in rete", p.Vm.Attivita[0].Testo);
            Assert.Equal("10:00", p.Vm.Attivita[0].Ora);
        }

        [Fact]
        public void CartellaIlleggibile_RigaSenzaAvanzamento()
        {
            var p = new PanoramicaDiProva();
            p.Cartelle.Remove(@"C:\LD\ETR1000 56");

            var riga = p.Mostrata().Interventi.Single(r => r.Nome == "ETR1000 56");

            Assert.Equal((string.Empty, "—", "—"), (riga.Avanzamento, riga.ProssimoPasso, riga.Ticket));
            Assert.Empty(riga.Passi);
        }

        [Fact]
        public void TroppiTreni_DieciPiuIlConto()
        {
            var p = new PanoramicaDiProva();
            p.Tabulato = PresenzaTrenoTests.Tabulato(Enumerable.Range(1, 13).Select(i => PresenzaTrenoTests.Ingresso($"700-{i:000}", "11:00")).ToArray());

            var vm = p.Mostrata();

            Assert.Equal(CalcoloPanoramica.MassimoTreni, vm.Treni.Count);
            Assert.Equal("… e altri 3 treni nel tabulato, senza verifiche aperte", vm.AltriTreni);
        }

        [Fact]
        public void EventiDelBus_DiventanoAttivitaRecenti()
        {
            var p = new PanoramicaDiProva();

            p.Bus.Pubblica(new VerificheAggiornate(new VerificheVariazioni(
            [
                new VariazioneFlotta("500", 0, 1, []),
                new VariazioneFlotta("700", 2, 0, []),
                new VariazioneFlotta("1000", 0, 0, []),
            ]), Notificabile: true));
            p.Bus.Pubblica(new TreniConVerificheEntrati([new IngressoTrenoConVerifiche("ETR700 31", null, null, 2, "k")]));

            Assert.Equal(
                [("Entrato in cantiere con verifiche", "ETR700 31"), ("Verifiche aggiornate", "ETR500 −1 · ETR700 +2")],
                p.Vm.Attivita.Select(a => (a.Testo, a.Oggetto)));
            Assert.Equal(" ", p.Vm.Attivita[0].Separatore);
            Assert.False(p.Vm.NessunaAttivita);
        }

        [Fact]
        public void Pulsanti_ChiedonoLaPaginaGiusta()
        {
            var p = new PanoramicaDiProva();
            var vm = p.Mostrata();
            var richieste = new List<(AzionePanoramica, string?)>();
            vm.Richiesta += (_, r) => richieste.Add((r.Azione, r.Argomento));

            vm.VaiCommand.Execute("PassaggioConsegne");
            vm.VaiCommand.Execute("non esiste");
            vm.EseguiVoceCommand.Execute(vm.DaFare[0]);
            vm.ApriInterventoCommand.Execute(vm.Interventi[2]);

            Assert.Equal(
            [
                (AzionePanoramica.PassaggioConsegne, null),
                (AzionePanoramica.ApriIntervento, @"C:\LD\ETR500 23"),
                (AzionePanoramica.ApriIntervento, @"C:\LD\ETR1000 56"),
            ], richieste);
        }

        [Fact]
        public void Dispose_NonAscoltaPiùIlBus()
        {
            var p = new PanoramicaDiProva();
            p.Mostrata();

            p.Vm.Dispose();
            p.Bus.Pubblica(new LogDumpModificato());
            p.Registro.Registra(TipoAttivita.Pdf, "2 PDF rinominati");

            Assert.Empty(p.Dispatcher);
            Assert.Empty(p.Vm.Attivita);
        }
    }
}
