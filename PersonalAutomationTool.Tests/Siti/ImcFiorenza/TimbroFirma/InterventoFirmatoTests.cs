using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using PersonalAutomationTool.Sites.ImcFiorenza;
using PersonalAutomationTool.Sites.ImcFiorenza.Interventi;
using PersonalAutomationTool.Sites.ImcFiorenza.Posta;
using PersonalAutomationTool.Tests.Siti.ImcFiorenza.Interventi;
using Xunit;

namespace PersonalAutomationTool.Tests.Siti.ImcFiorenza.TimbroFirma
{
    /// <summary>«Prepara mail» con CID e firma nelle Impostazioni: Report e DDC escono firmati, e la mail non aspetta più.</summary>
    public sealed class InterventoFirmatoTests : IDisposable
    {
        private readonly CantiereDiProva _c = new();

        public InterventoFirmatoTests()
        {
            _c.Destinatari.SalvaQui(new DestinatariMail(["uno@example.com"], []));
            _c.Profilo.Salva("Mario", "Verdi", " ab1234 ");
        }

        public void Dispose() => _c.Dispose();

        private void CaricaFirma(int larghezza = 300) => Assert.Null(_c.Profilo.SalvaFirma(FirmaDiProva.Immagine(larghezza)));
        private string Testo(Intervento i, string inizio) => File.ReadAllText(Directory.GetFiles(_c.Treno(i), inizio + "*.pdf").First());

        private StatoDocumento Stato(Intervento i, string pagina)
        {
            var adesso = _c.Archivio.Trova(i.Id)!;
            var d = DocumentiIntervento.Previsti(adesso, _c.Profilo).First(p => p.Pagina == pagina);
            return DocumentiIntervento.Stato(adesso, d, _c.Work.Percorso, DocumentiIntervento.ImprontaDati(adesso, d, _c.Profilo), _c.Archivio.ConTolti);
        }

        [Fact]
        public async Task ConLaFirma_ReportEDdcFirmati_LaMailSiApreSubito()
        {
            CaricaFirma();
            var i = _c.Comincia("1");

            var (esiti, daFirmare) = await _c.PreparaMail(i);

            Assert.EndsWith("ISCOT=AB1234 [firma]", Testo(i, "Report"));
            Assert.EndsWith("ISCOT=AB1234 [firma]", Testo(i, "DDC"));
            Assert.Empty(daFirmare);
            var bozza = Assert.Single(_c.Posta.Aperte);
            Assert.Contains(bozza.Allegati, a => Path.GetFileName(a).StartsWith("DDC", StringComparison.Ordinal));
            Assert.Contains(esiti, e => e.Testo.StartsWith("DDC", StringComparison.Ordinal) && e.Testo.EndsWith("compilata e firmata", StringComparison.Ordinal));
            Assert.DoesNotContain(esiti, e => e.Testo.Contains("Firma la DDC") || e.Testo.Contains("non configurata") || e.Testo.Contains("non è ancora firmata"));
            Assert.DoesNotContain("AB1234", bozza.Oggetto);
        }

        [Fact]
        public async Task SoloCid_SiAvvisa_ELaDdcRestaDaFirmare()
        {
            var i = _c.Comincia("1");
            var (esiti, daFirmare) = await _c.PreparaMail(i);

            Assert.EndsWith("ISCOT=AB1234", Testo(i, "DDC"));
            Assert.Single(daFirmare);
            Assert.Empty(_c.Posta.Aperte);
            Assert.Single(esiti, e => e.Tono == TonoEsito.Avviso && e.Testo.StartsWith("Firma PNG non configurata", StringComparison.Ordinal));
        }

        [Fact]
        public async Task SenzaCidESenzaFirma_ComePrima_ConUnAvviso()
        {
            _c.Profilo.Salva("Mario", "Verdi", "");
            var i = _c.Comincia("1");
            var (esiti, daFirmare) = await _c.PreparaMail(i);

            Assert.DoesNotContain("ISCOT", Testo(i, "Report") + Testo(i, "DDC"));
            Assert.Single(daFirmare);
            Assert.DoesNotContain(esiti, e => e.Tono == TonoEsito.Errore);
            Assert.Single(esiti, e => e.Testo.StartsWith("CID e firma PNG non impostati", StringComparison.Ordinal));
        }

        /// <summary>Caricata la firma dopo, i documenti si rifanno da capo: mai due firme, e mai sopra uno firmato a mano.</summary>
        [Fact]
        public async Task FirmaCaricataDopo_SiRifannoDaCapo_QuelloFirmatoAManoNo()
        {
            var i = _c.Comincia("1");
            await _c.PreparaMail(i);
            _c.Firma(i); // la DDC a mano
            string firmataAMano = Testo(i, "DDC");
            CaricaFirma();

            Assert.Equal((StatoDocumento.AltroTimbro, StatoDocumento.Firmato), (Stato(i, ImcFiorenzaSiteModule.ChiaveFoglio), Stato(i, ImcFiorenzaSiteModule.ChiaveDdc)));
            await _c.Catena.DocumentiAsync(i.Id, _ => { }, CancellationToken.None);

            string report = Testo(i, "Report");
            Assert.EndsWith("ISCOT=AB1234 [firma]", report);
            Assert.Equal(1, report.Split("ISCOT=").Length - 1);
            Assert.Equal(firmataAMano, Testo(i, "DDC"));
            Assert.Equal((2, 1), (_c.Report.Generazioni, _c.Ddc.Generazioni));

            // La stessa firma ricaricata non rifà nulla; una diversa sì.
            CaricaFirma();
            await _c.Catena.DocumentiAsync(i.Id, _ => { }, CancellationToken.None);
            Assert.Equal(2, _c.Report.Generazioni);
            CaricaFirma(larghezza: 400);
            Assert.Equal(StatoDocumento.AltroTimbro, Stato(i, ImcFiorenzaSiteModule.ChiaveFoglio));
        }

        /// <summary>Con le mail già preparate i documenti sono quelli: cambiare firma non li fa tornare «da rifare».</summary>
        [Fact]
        public async Task InterventoConcluso_LaFirmaNuovaNonLoRiapre()
        {
            CaricaFirma();
            var i = _c.Comincia("1");
            await _c.PreparaMail(i);
            Assert.True(_c.Archivio.Trova(i.Id)!.Concluso);

            CaricaFirma(larghezza: 400);
            Assert.Equal(StatoDocumento.Pronto, Stato(i, ImcFiorenzaSiteModule.ChiaveDdc));
        }

        /// <summary>L'intervento di un altro tecnico non prende mai la firma di chi usa il programma.</summary>
        [Fact]
        public async Task InterventoDiUnAltro_NienteCidENienteFirma()
        {
            CaricaFirma();
            var i = _c.Comincia("1");
            _c.Archivio.Modifica(i.Id, x => x with { Tecnico = "Neri L" });

            var esiti = await _c.Catena.DocumentiAsync(i.Id, _ => { }, CancellationToken.None);

            Assert.DoesNotContain("ISCOT", string.Concat(Directory.GetFiles(_c.Treno(i), "*.pdf").Select(File.ReadAllText)));
            Assert.Contains(esiti, e => e.Tono == TonoEsito.Avviso && e.Testo.Contains("Neri L") && e.Testo.Contains("non vengono inseriti"));
        }

        /// <summary>Un modello in cui il riquadro di ISCOT non si riconosce: il documento esce senza firma e lo si dice, mai nel posto sbagliato.</summary>
        [Fact]
        public async Task RiquadroNonRiconosciuto_SenzaFirma_ESiDice()
        {
            CaricaFirma();
            _c.Ddc.ProblemaTimbro = "CID e firma non inseriti: il riquadro è di Hitachi.";
            var i = _c.Comincia("1");

            var (esiti, daFirmare) = await _c.PreparaMail(i);

            Assert.EndsWith("ISCOT=AB1234 [firma]", Testo(i, "Report"));
            Assert.DoesNotContain("ISCOT", Testo(i, "DDC"));
            Assert.Single(daFirmare);
            Assert.Contains(esiti, e => e.Tono == TonoEsito.Avviso && e.Testo.Contains("il riquadro è di Hitachi") && e.Testo.Contains("firmato a mano"));

            await _c.Catena.DocumentiAsync(i.Id, _ => { }, CancellationToken.None);
            Assert.Equal(1, _c.Ddc.Generazioni); // non si rifà a ogni giro
        }
    }
}
