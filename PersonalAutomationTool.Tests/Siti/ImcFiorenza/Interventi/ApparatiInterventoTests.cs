using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using PersonalAutomationTool.Sites.ImcFiorenza;
using PersonalAutomationTool.Sites.ImcFiorenza.Componenti;
using PersonalAutomationTool.Sites.ImcFiorenza.Documenti;
using PersonalAutomationTool.Sites.ImcFiorenza.Interventi;
using PersonalAutomationTool.Sites.ImcFiorenza.Posta;
using PersonalAutomationTool.Tests.Siti.ImcFiorenza.Componenti;
using Xunit;

namespace PersonalAutomationTool.Tests.Siti.ImcFiorenza.Interventi
{
    /// <summary>Gli apparati di un intervento: solo del treno giusto, e gli stessi nella mail, nel foglio di lavoro e nella NC.</summary>
    public sealed class ApparatiInterventoTests : IDisposable
    {
        private static readonly Sostituzione Alfa = new("SCHEDA ALFA", "AL.100", "111", "222", "03");

        private readonly CantiereDiProva _c = new();

        public ApparatiInterventoTests() => _c.Destinatari.SalvaQui(new DestinatariMail(["uno@example.com"], []));

        public void Dispose() => _c.Dispose();

        private Intervento Comincia(params Sostituzione[] sostituzioni)
        {
            var i = _c.Comincia("1");
            return _c.Archivio.Modifica(i.Id, x => x.Con(x.Lavori[0], l => l with { Sostituzioni = sostituzioni }))!;
        }

        private Intervento Adesso(Intervento i) => _c.Archivio.Trova(i.Id)!;
        private string Testo(Intervento i, string inizio) => File.ReadAllText(Directory.GetFiles(_c.Treno(i), inizio + "*.pdf").Single());
        private DocumentoPrevisto Previsto(Intervento i, string pagina) => DocumentiIntervento.Previsti(Adesso(i), _c.Profilo).Single(d => d.Pagina == pagina);
        private void Correggi(Intervento i, string pagina, Dictionary<string, string> correzioni) => _c.Catena.Correggi(i.Id, Previsto(i, pagina), new DocumentoGenerato(Encoding.UTF8.GetBytes("pdf corretto"), Excel: null), correzioni, _c.Catena.Intoccabili(i.Id, Previsto(i, pagina)));

        /// <summary>Doppia uscita: nome, PN, seriali e revisione identici nella mail, nel foglio e nella NC.</summary>
        [Fact]
        public async Task MailFoglioENc_StessoApparato()
        {
            var i = Comincia(Alfa);
            await _c.PreparaMail(i);
            Assert.Contains("B11=SCHEDA ALFA\nC11=AL.100\nD11=111\nE11=222\nF11=03", Testo(i, "NC"));
            Assert.Contains("B40=Scheda ALFA\nD40=AL.100\nF40=111\nH40=AL.100\nJ40=222\nL40=03", Testo(i, "Report"));
            _c.Firma(i);
            var mail = await _c.Catena.MailAsync(i.Id, _ => { }, CancellationToken.None);

            Assert.DoesNotContain(mail, e => e.Tono == TonoEsito.Errore);
            var bozza = _c.Posta.Aperte.Single();
            const string Riga = "Componente sostituito: SCHEDA ALFA - P/N AL.100 - S/N rimosso 111 - S/N installato 222 - Rev. 03";
            Assert.Contains(Riga, WebUtility.HtmlDecode(bozza.Corpo));
            // L'anteprima dice le stesse parole della mail, cella per cella.
            Assert.All(ComposizioneMail.Tabella(Adesso(i), i.Lavori[0]), cella => Assert.All(cella.Testo.Split('\n'), riga => Assert.Contains(riga, WebUtility.HtmlDecode(bozza.Corpo))));
        }

        /// <summary>La tabella resta quella di sempre: senza sostituzioni la mail non cambia di una virgola.</summary>
        [Fact]
        public void Mail_SenzaSostituzioni_ComePrima()
        {
            var i = InterventoDiProva.Crea("1");
            Assert.Equal(["TRENO", "CABINA", "AVARIA SEGNALATA", "DESCRIZIONE INTERVENTO", "TIPO DI INTERVENTO"], ComposizioneMail.Tabella(i, i.Lavori[0]).Select(c => c.Titolo));
            Assert.Equal("Eseguita ADR con esito positivo.", ComposizioneMail.Tabella(i, i.Lavori[0])[3].Testo);

            string Descrizione(params Sostituzione[] s) => ComposizioneMail.Tabella(i, i.Lavori[0] with { Sostituzioni = s })[3].Testo;
            Assert.Equal("Eseguita ADR con esito positivo.", Descrizione(Sostituzione.Vuota));
            Assert.Equal("Eseguita ADR con esito positivo.\nComponente sostituito: SCHEDA ALFA - P/N AL.100\nComponente: CABLAGGIO",
                Descrizione(new("SCHEDA ALFA", "AL.100", "", "", ""), new("CABLAGGIO", "###", "###", "###", "###")));
        }

        [Theory]
        [InlineData("MODULO BETA", "BE.200")] // è del 521
        [InlineData("SCHEDA ALFA", "AL.999")]
        [InlineData("SCHEDA INVENTATA", "1")]
        public async Task ApparatoSbagliato_NienteDocumentiNeMail(string nome, string pn)
        {
            var i = Comincia(Alfa with { Apparato = nome, PartNumber = pn });
            string motivo = $"In Cab1 «{nome}» (P/N {pn}) non è nel catalogo ETR 421/522: sceglilo dall'elenco.";

            var documenti = await _c.Catena.DocumentiAsync(i.Id, _ => { }, CancellationToken.None);
            var mail = await _c.Catena.MailAsync(i.Id, _ => { }, CancellationToken.None);
            Assert.Equal([$"Documenti non compilati. {motivo}", $"Mail non preparata. {motivo}"], documenti.Concat(mail).Select(e => e.Testo));
            Assert.Equal((0, 0, 0), (_c.Nc.Generazioni, _c.Report.Generazioni, _c.Posta.Aperte.Count));
        }

        [Fact]
        public async Task SenzaCatalogo_SiFermaSoloChiHaApparati()
        {
            _c.Cataloghi = _ => null;
            var con = Comincia(Alfa);
            Assert.Contains("il catalogo ETR 421/522 non c'è ancora", (await _c.Catena.DocumentiAsync(con.Id, _ => { }, CancellationToken.None)).Single().Testo);
            _c.Archivio.Modifica(con.Id, x => x.Con(x.Lavori[0], l => l with { Sostituzioni = [] }));
            Assert.DoesNotContain(await _c.Catena.DocumentiAsync(con.Id, _ => { }, CancellationToken.None), e => e.Tono == TonoEsito.Errore);
        }

        /// <summary>Corretto nella pagina della NC, l'apparato cambia nell'intervento: la mail e il foglio dicono lo stesso.</summary>
        [Fact]
        public async Task CorrettoNellaNc_ValeAncheAltrove()
        {
            var i = Comincia(Alfa);
            Correggi(i, ImcFiorenzaSiteModule.ChiaveNc, new() { ["B11"] = "PIASTRA PNEUMATICA R", ["C11"] = "2/563062", ["E11"] = "999", ["D3"] = "a mano" });

            Assert.Equal(new Sostituzione("PIASTRA PNEUMATICA R", "2/563062", "111", "999", "03"), Adesso(i).Lavori[0].Sostituzioni.Single());
            Assert.Equal(new Dictionary<string, string> { ["D3"] = "a mano" }, Adesso(i).Correzioni[Previsto(i, ImcFiorenzaSiteModule.ChiaveNc).Chiave]);
            await _c.Catena.DocumentiAsync(i.Id, _ => { }, CancellationToken.None);
            Assert.Contains("D40=2/563062", Testo(i, "Report"));
            Assert.Equal("pdf corretto", Testo(i, "NC")); // la NC è già quella giusta: non si rifà
        }

        /// <summary>Il foglio scrive «Piastra Pneumatica R»: nell'intervento, e quindi nella NC, torna il nome del catalogo.</summary>
        [Fact]
        public void CorrettoNelFoglio_TornaIlNomeDelCatalogo()
        {
            var i = Comincia(Alfa, Alfa with { Apparato = "PIASTRA PNEUMATICA N", PartNumber = "2/563062" });
            Correggi(i, ImcFiorenzaSiteModule.ChiaveFoglio, new() { ["B41"] = "Piastra Pneumatica R", ["F41"] = "777", ["B49"] = "nota" });
            var sostituzioni = Adesso(i).Lavori[0].Sostituzioni;
            Assert.Equal((Alfa, "PIASTRA PNEUMATICA R", "2/563062", "777"), (sostituzioni[0], sostituzioni[1].Apparato, sostituzioni[1].PartNumber, sostituzioni[1].SerialRimosso));
            Assert.Equal(["B49"], Adesso(i).Correzioni.Values.Single().Keys);
        }

        /// <summary>Un nome che nel foglio non entra: lì è accorciato, nella NC e nella mail è intero, e una correzione del foglio non lo accorcia altrove.</summary>
        [Fact]
        public async Task NomeLungo_AccorciatoSoloNelFoglio()
        {
            const string Lungo = "MODULO RADIO-N ASSEMBLY BOARD", Altro = "MODULO RADIO-R ASSEMBLY BOARD";
            _c.Cataloghi = f => CataloghiDiProva.Crea(f, (Lungo, "M.1"), (Altro, "M.2"));
            var i = Comincia(Alfa with { Apparato = Lungo, PartNumber = "M.1" });
            Assert.DoesNotContain(await _c.Catena.DocumentiAsync(i.Id, _ => { }, CancellationToken.None), e => e.Tono == TonoEsito.Errore);
            Assert.Contains("B40=Modulo RADIO-N\nD40=M.1", Testo(i, "Report"));
            Assert.Contains($"B11={Lungo}\nC11=M.1", Testo(i, "NC"));

            Correggi(i, ImcFiorenzaSiteModule.ChiaveFoglio, new() { ["B40"] = "Modulo RADIO-R", ["D40"] = "M.2", ["H40"] = "M.2" });
            Assert.Equal((Altro, "M.2"), (Adesso(i).Lavori[0].Sostituzioni.Single().Apparato, Adesso(i).Lavori[0].Sostituzioni.Single().PartNumber));
            Assert.Contains($"Componente sostituito: {Altro} - P/N M.2", ComposizioneMail.Tabella(Adesso(i), Adesso(i).Lavori[0])[3].Testo);
        }

        /// <summary>Una correzione che cancella l'apparato, o che cambia il treno della NC, non passa in silenzio.</summary>
        [Fact]
        public async Task CorrezioniCheNonTornano_FermanoTutto()
        {
            var i = Comincia(Alfa);
            Correggi(i, ImcFiorenzaSiteModule.ChiaveNc, new() { ["B11"] = "", ["C11"] = "" });
            var esito = (await _c.Catena.MailAsync(i.Id, _ => { }, CancellationToken.None)).Single();
            Assert.Contains("corretto a mano, dice «» (P/N ), l'intervento «SCHEDA ALFA» (P/N AL.100)", esito.Testo);

            Assert.EndsWith("aprilo con «Correggi», scegli quello giusto e salvalo.", esito.Testo);
            Correggi(i, ImcFiorenzaSiteModule.ChiaveNc, []);
            Correggi(i, ImcFiorenzaSiteModule.ChiaveFoglio, new() { ["B40"] = "", ["D40"] = "" }); // il P/N installato è rimasto
            const string Rimedio = "aprilo con «Correggi» e salvalo, riprende gli apparati dai «Dati».";
            Assert.EndsWith($"sceglilo dall'elenco. Per rimediare {Rimedio}", (await _c.Catena.MailAsync(i.Id, _ => { }, CancellationToken.None)).Single().Testo);
            Correggi(i, ImcFiorenzaSiteModule.ChiaveFoglio, new() { ["B40"] = "", ["D40"] = "", ["H40"] = "" });
            Assert.EndsWith($"l'intervento «Scheda ALFA» (P/N AL.100): {Rimedio}", (await _c.Catena.MailAsync(i.Id, _ => { }, CancellationToken.None)).Single().Testo);
            Correggi(i, ImcFiorenzaSiteModule.ChiaveFoglio, []);

            Correggi(i, ImcFiorenzaSiteModule.ChiaveNc, new() { ["E3"] = "ETR521CAB1TN" });
            esito = (await _c.Catena.MailAsync(i.Id, _ => { }, CancellationToken.None)).Single();
            Assert.Contains("«SCHEDA ALFA» (P/N AL.100) non è nel catalogo ETR 521", esito.Testo);
        }

        /// <summary>
        /// La mail segue l'intervento com'è adesso: una NC compilata prima dell'ultima modifica può dire un altro apparato. Non parte con quella, e la si rifà; se è
        /// firmata resta com'è, e si avvisa.
        /// </summary>
        [Fact]
        public async Task ApparatoCambiatoDopoIDocumenti_LaMailAvvisa()
        {
            var i = Comincia(Alfa);
            await _c.PreparaMail(i);
            _c.Firma(i);
            _c.Archivio.Modifica(i.Id, x => x.Con(x.Lavori[0], l => l with { Sostituzioni = [Alfa with { SerialInstallato = "333" }] }));
            var esiti = await _c.Catena.MailAsync(i.Id, _ => { }, CancellationToken.None);
            Assert.Equal("Mail non preparata: i «Dati» sono cambiati dopo aver compilato Report Cab1 e NC Cab1. Premi di nuovo «Prepara mail».", Assert.Single(esiti, e => e.Tono == TonoEsito.Errore).Testo);
            Assert.Empty(_c.Posta.Aperte);

            foreach (string f in Directory.GetFiles(_c.Treno(i), "NC*.pdf")) File.AppendAllText(f, "firma");
            (esiti, _) = await _c.PreparaMail(i);
            Assert.Contains(esiti, e => e.Tono == TonoEsito.Avviso && e.Testo.StartsWith("NC Cab1: l'intervento è cambiato dopo averlo compilato", StringComparison.Ordinal));
            Assert.Contains("333", File.ReadAllText(Assert.Single(_c.Posta.Aperte).Allegati.Single(a => Path.GetFileName(a).StartsWith("Report", StringComparison.Ordinal))));
        }

        /// <summary>I tre tipi del database, ognuno con il suo catalogo.</summary>
        [Theory]
        [InlineData("ETR421", "SCHEDA ALFA", "AL.100", "MODULO BETA", "BE.200")]
        [InlineData("ETR521-S1", "SCHEDA ALFA", "AL.100", "MODULO BETA", "BE.200")]
        [InlineData("ETR521", "MODULO BETA", "BE.200", "SCHEDA ALFA", "AL.100")]
        public void OgniTipo_IlSuoCatalogo(string tipo, string suo, string suoPn, string altrui, string altruiPn)
        {
            Intervento Con(string nome, string pn) => InterventoDiProva.Crea("1") is var i ? i with { Tipo = tipo, Lavori = [i.Lavori[0] with { Sostituzioni = [new(nome, pn, "1", "2", "3")] }] } : i;
            Assert.Null(ApparatiIntervento.FuoriCatalogo(Con(suo, suoPn), CataloghiDiProva.Di));
            Assert.NotNull(ApparatiIntervento.FuoriCatalogo(Con(altrui, altruiPn), CataloghiDiProva.Di));

            // Le celle da cui la NC e il foglio capiscono il treno dicono la stessa famiglia.
            var giusto = Con(suo, suoPn);
            Assert.Equal(Famiglie.Di(tipo), Famiglie.Di(Precompilazione.Nc(giusto, giusto.Lavori[0], 0)["E3"]));
            Assert.Equal(Famiglie.Di(tipo), Famiglie.Di(Precompilazione.Foglio(giusto, giusto.Lavori, "Verdi Mario")["D10"]));
        }

        [Fact]
        public void Piastre_DalCatalogo_NonDalProgramma()
        {
            var i = InterventoDiProva.Crea("1") with { Avaria = "Piastre pneumatiche in scadenza" };
            var altro = CataloghiDiProva.Crea(FamigliaTreni.Etr421522, ("PIASTRA PNEUMATICA N", "2/NUOVO"));
            Assert.Equal([("PIASTRA PNEUMATICA N", "2/NUOVO"), ("", "")], TestiRicorrenti.Componenti(i, i.Lavori[0], altro).Select(s => (s.Apparato, s.PartNumber))); // la R lì non c'è: la sceglie il tecnico
            Assert.Equal([Sostituzione.Vuota, Sostituzione.Vuota], TestiRicorrenti.Componenti(i, i.Lavori[0], catalogo: null));
        }
    }
}
