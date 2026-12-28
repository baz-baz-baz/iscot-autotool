using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using PersonalAutomationTool.Sites.ImcFiorenza;
using PersonalAutomationTool.Sites.ImcFiorenza.Consegne;
using PersonalAutomationTool.Sites.ImcFiorenza.Documenti;
using PersonalAutomationTool.Sites.ImcFiorenza.Interventi;
using PersonalAutomationTool.Sites.ImcFiorenza.Posta;
using PersonalAutomationTool.Tests.Siti.ImcFiorenza.ReportInterventi;
using PersonalAutomationTool.Tests.Siti.ImcFiorenza.TimbroFirma;
using Xunit;

namespace PersonalAutomationTool.Tests.Siti.ImcFiorenza.Interventi
{
    /// <summary>Dai dati scritti una volta a documenti, mail, archivi e rete, senza rifare né rovinare ciò che c'è già.</summary>
    public sealed class CatenaInterventoTests : IDisposable
    {
        private readonly CantiereDiProva _c = new();

        public void Dispose() => _c.Dispose();

        private static string[] Testi(IEnumerable<VoceEsito> esiti) => [.. esiti.Select(e => $"{e.Tono}: {e.Testo}")];

        /// <summary>Uno strumento scaduto finisce in un documento legale: lo si dice a ogni giro, una volta sola, e solo se lo era il giorno dell'intervento.</summary>
        [Fact]
        public async Task TaraturaScaduta_DettaPrimaDelleMail()
        {
            var i = _c.Comincia("2");
            var giorno = DateOnly.FromDateTime(i.Giorno);
            _c.Archivio.Modifica(i.Id, x => x with { Strumenti = [new(1, "Multimetro", "PROVA-1", giorno.AddDays(-1), ""), new(2, "Tester", "PROVA-2", giorno, "")] });

            var (esiti, _) = await _c.PreparaMail(i);
            Assert.Contains("Multimetro PROVA-1", Assert.Single(esiti, e => e.Testo.Contains("Taratura già scaduta")).Testo);
            Assert.DoesNotContain(esiti, e => e.Testo.Contains("PROVA-2"));

            _c.Firma(i);
            (esiti, _) = await _c.PreparaMail(i);
            Assert.Single(_c.Posta.Aperte);
            Assert.Single(esiti, e => e.Testo.Contains("Taratura già scaduta"));
            Assert.Contains(await _c.Catena.MailAsync(i.Id, _ => { }, System.Threading.CancellationToken.None), e => e.Tono == TonoEsito.Avviso && e.Testo.Contains("PROVA-1"));
        }

        [Fact]
        public async Task DueCabine_UnReportEUnaDdc_DueMail()
        {
            _c.ConfiguraRete();
            _c.Destinatari.SalvaQui(new DestinatariMail(["uno@example.com"], ["due@example.com"]));
            var i = _c.Comincia("1", "2");
            File.WriteAllText(Path.Combine(_c.Treno(i), "OdL.pdf"), "odl"); // un nome qualunque: per la mail prende il suo
            i = _c.Archivio.Modifica(i.Id, x => x with { Lavori = [.. x.Lavori.Select(l => l with { OrdineDiLavoro = "OdL.pdf" })] })!;

            string interventi = ReportDiProva.SuDisco(_c.Work.Percorso);
            byte[] comEra = File.ReadAllBytes(interventi);

            var (esiti, daFirmare) = await _c.PreparaMail(i);

            // Un documento per treno, con il nome di ogni cabina.
            Assert.Equal((1, 1, 0), (_c.Report.Generazioni, _c.Ddc.Generazioni, _c.Nc.Generazioni));
            Assert.Equal(
            [
                "Fatto: Report Cab1 e Cab2: compilato", "Fatto: DDC Cab1 e Cab2: compilata",
                "Avviso: Firma PNG non configurata: nel riquadro «Timbro e Firma» va solo il CID. Si carica in Impostazioni, «Timbro e Firma (ISCOT)».",
            ], Testi(esiti));
            Assert.Equal([Path.Combine(_c.Treno(i), "DDC ETR522-017 Cab1 IMC Fiorenza 211226 Verdi M.pdf")], daFirmare);
            Assert.Empty(_c.Posta.Aperte); // senza firma nessuna mail
            string report = File.ReadAllText(Path.Combine(_c.Treno(i), "Report ETR522-017 Cab2 IMC Fiorenza 211226 Verdi M.pdf"));
            Assert.Contains("J2=TK Cab 1 = 1250031\nTK Cab 2 = 1250032", report);
            Assert.Contains($"D13={_c.Profilo.Manutentore}", report);
            Assert.Contains("B49=del modello", report);

            // Si firma una volta sola: la copia dell'altra cabina si allinea da sé.
            _c.Firma(i);
            (esiti, daFirmare) = await _c.PreparaMail(i);

            Assert.Empty(daFirmare);
            Assert.Equal(["Fatto: I documenti erano già pronti", "Fatto: 2 mail pronte in Outlook, una per cabina: controllale e inviale"], Testi(esiti));
            Assert.True(_c.Archivio.Trova(i.Id)!.Concluso);
            Assert.Empty(_c.Server.Richieste); // LOG e DUMP si mandano dalla loro scheda, se servono
            Assert.Equal(["Fatto: Creati 2 archivi ZIP"], Testi(await _c.Catena.ArchiviAsync(i.Id, _ => { }, CancellationToken.None)));
            Assert.Equal(["Fatto: In rete: inviati 2 archivi"], Testi(await _c.Catena.ReteAsync(i.Id, _ => { }, CancellationToken.None)));
            Assert.Equal((1, 1), (_c.Report.Generazioni, _c.Ddc.Generazioni));
            Assert.Equal(["DDC & Report ETR522 - Cab1 017 IMC Fiorenza 211226 Verdi M", "DDC & Report ETR522 - Cab2 017 IMC Fiorenza 211226 Verdi M"], _c.Posta.Aperte.Select(b => b.Oggetto));
            foreach (var (bozza, cabina) in _c.Posta.Aperte.Zip(["Cab1", "Cab2"]))
            {
                Assert.Equal([$"DDC ETR522-017 {cabina} IMC Fiorenza 211226 Verdi M.pdf", "OdL N°=100001234567 ETR 522 (521-S1)-017 Cab1 & Cab2.pdf", $"Report ETR522-017 {cabina} IMC Fiorenza 211226 Verdi M.pdf"], bozza.Allegati.Select(Path.GetFileName));
                Assert.EndsWith("\nfirma", File.ReadAllText(bozza.Allegati[0]));
                Assert.Equal(("uno@example.com", "due@example.com"), (bozza.Destinatari.A[0], bozza.Destinatari.Cc[0]));
            }
            var finito = _c.Archivio.Trova(i.Id)!;
            Assert.True(finito.Concluso);
            Assert.Equal((false, true), (finito.ReportScritto, finito.Scaricati));
            Assert.Equal(comEra, File.ReadAllBytes(interventi)); // nel Report Interventi si scrive solo dalla sua scheda
            Assert.Equal(_c.Adesso, finito.InRete);

            Assert.Equal(2, _c.Server.File.Count);
            Assert.Equal([$"Fatto: In rete: già sul server e non toccati: {string.Join(", ", i.CartelleLogDump().Select(c => Path.GetFileName(c) + ".zip"))}"], Testi(await _c.Catena.ReteAsync(finito.Id, _ => { }, CancellationToken.None)));

            // Un file di log aggiunto dopo: l'archivio si rifà, e quello in rete non è più lo stesso.
            string cartella = Path.Combine(_c.Work.Percorso, finito.CartelleLogDump().First());
            File.WriteAllText(Path.Combine(cartella, "aggiunto dopo.txt"), "altro");
            await _c.Catena.ArchiviAsync(finito.Id, _ => { }, System.Threading.CancellationToken.None);
            Assert.Null(_c.Archivio.Trova(finito.Id)!.InRete);
            var rete = await _c.Catena.ReteAsync(finito.Id, _ => { }, System.Threading.CancellationToken.None);
            Assert.Contains(rete, e => e.Tono == TonoEsito.Errore && e.Testo.Contains("versione precedente"));
            Assert.Null(_c.Archivio.Trova(finito.Id)!.InRete);
            Assert.Empty(_c.Anomalie);
        }

        [Fact]
        public async Task SenzaReteESenzaDestinatari_SiVaAvanti_ESiDice()
        {
            _c.Posta.Ultimi = new DestinatariMail(["uno@example.com"], []);
            var i = _c.Comincia("1");
            await _c.PreparaMail(i);
            _c.Firma(i);

            var (esiti, _) = await _c.PreparaMail(i);

            Assert.Contains("Avviso: Manca l'OdL di Cab1", Testi(esiti));
            Assert.Contains(esiti, e => e.Testo.StartsWith("Destinatari presi dalla tua ultima mail"));
            Assert.Equal(["uno@example.com"], _c.Destinatari.Attuali.A); // da ora valgono
            Assert.Equal("Fatto: Mail pronta in Outlook: controllala e inviala", Testi(esiti)[^1]);
            Assert.Equal(["Fatto: Creato 1 archivio ZIP"], Testi(await _c.Catena.ArchiviAsync(i.Id, _ => { }, CancellationToken.None)));
            Assert.Equal(["Avviso: In rete: la connessione al server non è configurata"], Testi(await _c.Catena.ReteAsync(i.Id, _ => { }, CancellationToken.None)));
            Assert.Null(_c.Archivio.Trova(i.Id)!.InRete);
            Assert.Empty(_c.Server.Richieste);
        }

        [Fact]
        public async Task SenzaAvaria_NienteDocumenti_MaGliArchiviSi()
        {
            var i = _c.Comincia("1");
            _c.Archivio.Modifica(i.Id, x => x with { Avaria = " ", Descrizione = "" });

            var (esiti, daFirmare) = await _c.PreparaMail(i);

            Assert.Empty(daFirmare);
            Assert.Equal(["Errore: Documenti non compilati. Mancano l'avaria e la descrizione dell'intervento.", "Avviso: Mail non preparata: prima vanno sistemati i documenti."], Testi(esiti));
            Assert.Equal(["Fatto: Creato 1 archivio ZIP"], Testi(await _c.Catena.ArchiviAsync(i.Id, _ => { }, CancellationToken.None)));
            Assert.Empty(_c.Posta.Aperte);
            Assert.Single(_c.File(i));
        }

        /// <summary>Un documento firmato non si sovrascrive mai, nemmeno se l'intervento è cambiato.</summary>
        [Fact]
        public async Task CambiatoDopo_SiRifaSoloCioCheNonEFirmato()
        {
            var i = _c.Comincia("1");
            await _c.PreparaMail(i);
            _c.Firma(i);
            _c.Archivio.Modifica(i.Id, x => x with { Lavori = [x.Lavori[0] with { Avviso = "100007654321" }], Descrizione = "altra", Giorno = x.Giorno });
            // La dichiarazione riporta l'avviso solo nel modulo vero: qui basta cambiare il treno scritto a mano.
            _c.Archivio.Modifica(i.Id, x => x with { Correzioni = new Dictionary<string, IReadOnlyDictionary<string, string>> { ["ddc/17"] = new Dictionary<string, string> { ["convoglio"] = "018" } } });

            var esiti = await _c.Catena.DocumentiAsync(i.Id, _ => { }, CancellationToken.None);

            Assert.Equal((2, 1), (_c.Report.Generazioni, _c.Ddc.Generazioni));
            Assert.Contains(esiti, e => e.Tono == TonoEsito.Avviso && e.Testo.StartsWith("«DDC ETR522-017 Cab1") && e.Testo.EndsWith("è firmato con i dati di prima, e non è stato toccato: se va rifatto, eliminalo e riprova."));
            Assert.EndsWith("firma", File.ReadAllText(Path.Combine(_c.Treno(i), NomiFiorenza.Ddc(i, i.Lavori[0]))));
            Assert.Contains("B28=altra", File.ReadAllText(Path.Combine(_c.Treno(i), NomiFiorenza.Report(i, i.Lavori[0]))));
        }

        /// <summary>Cambia l'impianto e cambiano i nomi: quelli di prima si tolgono, ma uno firmato resta e si dice.</summary>
        [Fact]
        public async Task CambiaImpianto_INomiDiPrimaSiTolgono_TranneQuelliFirmati()
        {
            var i = _c.Comincia("1");
            await _c.PreparaMail(i);
            _c.Firma(i);
            _c.Archivio.Modifica(i.Id, x => x with { Impianto = Impianti.Camnago });

            var esiti = await _c.Catena.DocumentiAsync(i.Id, _ => { }, CancellationToken.None);

            Assert.Equal(
            [
                "DDC ETR522-017 Cab1 IMC Camnago 211226 Verdi M.pdf", "DDC ETR522-017 Cab1 IMC Fiorenza 211226 Verdi M.pdf", "Report ETR522-017 Cab1 IMC Camnago 211226 Verdi M.pdf",
            ], _c.File(i));
            Assert.Contains(esiti, e => e.Testo.Contains("ha il nome di prima ed è firmato"));
        }

        /// <summary>Un software che non si conosce non ha un sottosistema: si dice, finché non lo sceglie il tecnico.</summary>
        [Fact]
        public async Task SoftwareSconosciuto_IlSottosistemaSiScegliaAMano()
        {
            var i = _c.Comincia("1");
            Assert.DoesNotContain(CatenaIntervento.Vuoti(i), v => v.Contains("Sottosistema", StringComparison.Ordinal));

            i = _c.Archivio.Modifica(i.Id, x => x.Con(x.Lavori[0], l => l with { Software = "ELO 1" }))!;
            var esiti = await _c.Catena.DocumentiAsync(i.Id, ImcFiorenzaSiteModule.ChiaveFoglio, _ => { }, CancellationToken.None);
            Assert.Contains(Testi(esiti), t => t.StartsWith("Avviso: Nei documenti è rimasto vuoto: il Sottosistema SSB (il software «ELO 1» non è fra quelli conosciuti: si sceglie con «Correggi»)", StringComparison.Ordinal));
            Assert.DoesNotContain(CatenaIntervento.Vuoti(i, ImcFiorenzaSiteModule.ChiaveDdc), v => v.Contains("Sottosistema", StringComparison.Ordinal));

            i = _c.Archivio.Modifica(i.Id, x => x with { Correzioni = new Dictionary<string, IReadOnlyDictionary<string, string>> { ["report/17"] = new Dictionary<string, string> { ["B18"] = "ELO SCMT SSC" } } })!;
            Assert.DoesNotContain(CatenaIntervento.Vuoti(i), v => v.Contains("Sottosistema", StringComparison.Ordinal));
        }

        [Fact]
        public async Task Sostituzione_UnaNcPerCabina_ConISuoiDati()
        {
            var i = _c.Comincia("1", "2");
            _c.Archivio.Modifica(i.Id, x => x.Con(x.Lavori[1], l => l with { Sostituzioni = [new("PIASTRA", "1", "", "222", "")] }));
            Assert.Equal("Mancano i dati dell'apparato sostituito in Cab2.", CatenaIntervento.Manca(_c.Archivio.Trova(i.Id)!));

            _c.Archivio.Modifica(i.Id, x => x.Con(x.Lavori[1], l => l with { Sostituzioni = [l.Sostituzioni[0] with { SerialRimosso = "111" }] }));
            var esiti = await _c.Catena.DocumentiAsync(i.Id, _ => { }, CancellationToken.None);

            Assert.Equal(1, _c.Nc.Generazioni);
            Assert.Contains(Testi(esiti), t => t.StartsWith("Avviso: Nei documenti è rimasto vuoto: la revisione dell'apparato di Cab2, gli strumenti utilizzati", StringComparison.Ordinal));
            Assert.Contains("D11=111", File.ReadAllText(Path.Combine(_c.Treno(i), "NC ETR522 Cab2 SR1250032  IMC Fiorenza 211226 Verdi M.pdf")));
        }

        [Fact]
        public async Task DocumentoCheNonRiesce_SiDice_ELeMailNonSiPreparano()
        {
            _c.Report.Errore = new DocumentoException("Il testo non entra nel riquadro.");
            var i = _c.Comincia("1");

            var (esiti, _) = await _c.PreparaMail(i);
            Assert.Contains("Errore: Report Cab1: Il testo non entra nel riquadro.", Testi(esiti));
            Assert.Contains("Fatto: DDC Cab1: compilata", Testi(esiti));
            Assert.Empty(_c.Posta.Aperte);

            var mail = await _c.Catena.MailAsync(i.Id, _ => { }, CancellationToken.None);
            Assert.Equal(["Errore: Mail ETR522-017 Cab1 non preparata: manca il foglio di lavoro (Report)"], Testi(mail));
        }

        [Fact]
        public async Task OutlookNonRisponde_LIntervento_RestaAperto()
        {
            _c.Destinatari.SalvaQui(new DestinatariMail(["uno@example.com"], []));
            var i = _c.Comincia("1");
            await _c.PreparaMail(i);
            _c.Firma(i);
            _c.Posta.Errore = "Outlook non ha risposto.";

            var (esiti, _) = await _c.PreparaMail(i);

            Assert.Contains("Errore: Mail non preparata. Outlook non ha risposto.", Testi(esiti));
            Assert.False(_c.Archivio.Trova(i.Id)!.Concluso);
        }

        /// <summary>Ciò che il tecnico corregge nella pagina di un documento resta, anche rifacendolo.</summary>
        [Fact]
        public async Task Correzioni_ValgonoAncheRifacendo()
        {
            var i = _c.Comincia("1", "2");
            DocumentoPrevisto Adesso() => DocumentiIntervento.Previsti(_c.Archivio.Trova(i.Id)!, _c.Profilo)[0];
            var previsto = Adesso();
            _c.Catena.Correggi(i.Id, previsto, new DocumentoGenerato([1, 2, 3], Excel: null), new Dictionary<string, string> { ["B49"] = "nota a mano" }, []);

            var salvato = _c.Archivio.Trova(i.Id)!;
            Assert.Equal(StatoDocumento.Pronto, DocumentiIntervento.Stato(salvato, previsto, _c.Work.Percorso, DocumentiIntervento.ImprontaDati(salvato, previsto, _c.Profilo), _c.Archivio.ConTolti));
            Assert.Equal(2, _c.File(i).Length);

            _c.Archivio.Modifica(i.Id, x => x with { Descrizione = "altra" });
            await _c.Catena.DocumentiAsync(i.Id, _ => { }, CancellationToken.None);
            string report = File.ReadAllText(Path.Combine(_c.Treno(i), NomiFiorenza.Report(i, i.Lavori[0])));
            Assert.Contains("B49=nota a mano", report);
            Assert.Contains("B28=altra", report);

            // Una correzione su un dato dell'intervento vale ancora quando il dato cambia: il documento non lo segue, e la sua riga lo dice.
            Assert.Equal(0, DocumentiIntervento.SopraIDati(_c.Archivio.Trova(i.Id)!, previsto)); // la nota non copre nessun dato
            previsto = Adesso();
            _c.Catena.Correggi(i.Id, previsto, new DocumentoGenerato([1], Excel: null), new Dictionary<string, string> { ["B28"] = "corretta a mano" }, []);
            _c.Archivio.Modifica(i.Id, x => x with { Descrizione = "cambiata dopo", OraFine = "3:00" });
            await _c.Catena.DocumentiAsync(i.Id, _ => { }, CancellationToken.None);
            Assert.Contains("B28=corretta a mano", File.ReadAllText(Path.Combine(_c.Treno(i), NomiFiorenza.Report(i, i.Lavori[0]))));
            salvato = _c.Archivio.Trova(i.Id)!;
            Assert.Equal([1, 0], DocumentiIntervento.Previsti(salvato, _c.Profilo).Select(d => DocumentiIntervento.SopraIDati(salvato, d)));

            _c.Catena.Correggi(i.Id, Adesso(), new DocumentoGenerato([1], Excel: null), new Dictionary<string, string>(), []);
            Assert.Empty(_c.Archivio.Trova(i.Id)!.Correzioni);
        }

        [Fact]
        public async Task Annullato_SiFerma()
        {
            var i = _c.Comincia("1");
            using var annullamento = new CancellationTokenSource();
            annullamento.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _c.Catena.DocumentiEMailAsync(i.Id, _ => { }, annullamento.Token));
            Assert.Empty(_c.File(i));
        }

        // ------------------------------------------------------------------ un documento alla volta

        private Task<IReadOnlyList<VoceEsito>> Compila(Intervento i, string? pagina) => _c.Catena.DocumentiAsync(i.Id, pagina, _ => { }, CancellationToken.None);

        /// <summary>Ogni pulsante fa solo il suo documento, per tutte le cabine: gli altri file non si creano e non si toccano.</summary>
        [Fact]
        public async Task UnoAllaVolta_GliAltriNonSiToccano()
        {
            Assert.Null(_c.Profilo.Salva("Mario", "Verdi", "ab1234"));
            Assert.Null(_c.Profilo.SalvaFirma(FirmaDiProva.Immagine()));
            var i = _c.Comincia("1", "2");
            _c.Archivio.Modifica(i.Id, x => x with { Strumenti = [new(1, "Chiave", "ABC 123", new DateOnly(2027, 7, 16), "")] });
            string[] Suoi(string che) => [.. _c.File(i).Where(f => f.StartsWith(che + " ", StringComparison.Ordinal))];
            string Testo(string file) => File.ReadAllText(Path.Combine(_c.Treno(i), file));

            Assert.Contains("Fatto: Report Cab1 e Cab2: compilato e firmato", Testi(await Compila(i, ImcFiorenzaSiteModule.ChiaveFoglio)));
            Assert.Equal((2, 0, 0), (Suoi("Report").Length, Suoi("DDC").Length, _c.Ddc.Generazioni));
            Assert.Contains("G45=ABC 123", Testo(Suoi("Report")[0]));
            Assert.Contains("ISCOT=AB1234 [firma]", Testo(Suoi("Report")[0]));

            string prima = Testo(Suoi("Report")[0]);
            _c.Archivio.Modifica(i.Id, x => x with { Descrizione = "altra" }); // il Report è da rifare, ma non lo chiede nessuno
            var ddc = Testi(await Compila(i, ImcFiorenzaSiteModule.ChiaveDdc));
            Assert.Equal(["Fatto: DDC Cab1 e Cab2: compilata e firmata"], ddc);
            Assert.Equal((2, 1, 1), (Suoi("DDC").Length, _c.Report.Generazioni, _c.Ddc.Generazioni));
            Assert.Equal(prima, Testo(Suoi("Report")[0]));

            // Rifatto dal modello: CID e firma restano uno solo. Una seconda volta non serve.
            await Compila(i, ImcFiorenzaSiteModule.ChiaveFoglio);
            Assert.Contains("B28=altra", Testo(Suoi("Report")[0]));
            Assert.Equal(2, Testo(Suoi("Report")[0]).Split("ISCOT=").Length);
            Assert.Equal(["Fatto: Report Cab1 e Cab2: già a posto, niente da rifare"], Testi(await Compila(i, ImcFiorenzaSiteModule.ChiaveFoglio)));
            Assert.Equal((2, 1, 0), (_c.Report.Generazioni, _c.Ddc.Generazioni, _c.Nc.Generazioni));
        }

        /// <summary>Un dato che manca ferma solo il documento a cui serve.</summary>
        [Fact]
        public async Task UnoAllaVolta_OgnunoControllaSoloISuoiDati()
        {
            var i = _c.Comincia("1");
            _c.Archivio.Modifica(i.Id, x => x with { Avaria = "", Descrizione = "" });
            Assert.Equal(["Errore: Report non compilato. Mancano l'avaria e la descrizione dell'intervento."], Testi(await Compila(i, ImcFiorenzaSiteModule.ChiaveFoglio)));
            Assert.Contains("Fatto: DDC Cab1: compilata", Testi(await Compila(i, ImcFiorenzaSiteModule.ChiaveDdc)));
            Assert.StartsWith("Avviso: Nessuna NC da compilare", Testi(await Compila(i, ImcFiorenzaSiteModule.ChiaveNc)).Single());

            void Componenti(params Sostituzione[] righe) => _c.Archivio.Modifica(i.Id, x => x.Con(x.Lavori[0], l => l with { Sostituzioni = righe }));
            _c.Archivio.Modifica(i.Id, x => x with { Avaria = "Guasto", Descrizione = "Riparato" });
            Componenti(Sostituzione.Vuota); // appena messa la spunta
            Assert.Equal(["Errore: NC non compilata. Mancano i dati dell'apparato sostituito in Cab1."], Testi(await Compila(i, ImcFiorenzaSiteModule.ChiaveNc)));
            var report = Testi(await Compila(i, ImcFiorenzaSiteModule.ChiaveFoglio));
            Assert.Equal("Fatto: Report Cab1: compilato", report[0]);
            Assert.Contains("i componenti sostituiti, ancora da scegliere", report[1]);

            // Una riga a metà nel foglio di lavoro si vedrebbe: ferma il Report, non la DDC.
            Componenti(new Sostituzione("PIASTRA", "1", "", "", ""));
            Assert.Equal(["Errore: Report non compilato. Mancano i dati dell'apparato sostituito in Cab1."], Testi(await Compila(i, ImcFiorenzaSiteModule.ChiaveFoglio)));
            Componenti(new Sostituzione("MAI VISTO", "9", "1", "2", "3"));
            Assert.Contains("non è nel catalogo", Testi(await Compila(i, ImcFiorenzaSiteModule.ChiaveFoglio)).Single());
            _c.Archivio.Modifica(i.Id, x => x with { Giorno = x.Giorno.AddDays(1) });
            Assert.Contains("Fatto: DDC Cab1: compilata", Testi(await Compila(i, ImcFiorenzaSiteModule.ChiaveDdc)));

            Componenti(new("PIASTRA", "1", "111", "222", ""), new("PIASTRA", "1", "333", "444", "", "1250099"));
            var nc = Testi(await Compila(i, ImcFiorenzaSiteModule.ChiaveNc));
            Assert.Equal((2, 1), (_c.Nc.Generazioni, _c.Report.Generazioni));
            Assert.Equal("Avviso: Nei documenti è rimasto vuoto: la revisione dell'apparato di Cab1", nc[^1]); // degli strumenti la NC non parla
            Assert.NotNull(CatenaIntervento.Manca(_c.Archivio.Trova(i.Id)! with { Avaria = "" }, ImcFiorenzaSiteModule.ChiaveNc));
            Assert.Null(CatenaIntervento.Manca(_c.Archivio.Trova(i.Id)! with { Descrizione = "" }, ImcFiorenzaSiteModule.ChiaveNc));
        }

        /// <summary>Cambiati i nomi, il file di prima se ne va con il suo documento, non con un altro. Uno firmato a mano resta sempre.</summary>
        [Fact]
        public async Task UnoAllaVolta_INomiDiPrimaSoloDelSuoDocumento()
        {
            var i = _c.Comincia("1");
            await _c.Catena.DocumentiAsync(i.Id, _ => { }, CancellationToken.None);
            _c.Archivio.Modifica(i.Id, x => x with { Impianto = Impianti.Camnago });

            await Compila(i, ImcFiorenzaSiteModule.ChiaveFoglio);
            Assert.Equal(["DDC ETR522-017 Cab1 IMC Fiorenza 211226 Verdi M.pdf", "Report ETR522-017 Cab1 IMC Camnago 211226 Verdi M.pdf"], _c.File(i));
            await Compila(i, ImcFiorenzaSiteModule.ChiaveDdc);
            Assert.Equal(["DDC ETR522-017 Cab1 IMC Camnago 211226 Verdi M.pdf", "Report ETR522-017 Cab1 IMC Camnago 211226 Verdi M.pdf"], _c.File(i));

            _c.Firma(i);
            _c.Archivio.Modifica(i.Id, x => x with { Lavori = [x.Lavori[0] with { Treno = x.Lavori[0].Treno, Avviso = "100007654321" }], Correzioni = new Dictionary<string, IReadOnlyDictionary<string, string>> { ["ddc/17"] = new Dictionary<string, string> { ["convoglio"] = "018" } } });
            Assert.StartsWith("Avviso: «DDC ETR522-017 Cab1 IMC Camnago 211226 Verdi M.pdf» è firmato con i dati di prima", Testi(await Compila(i, ImcFiorenzaSiteModule.ChiaveDdc)).Single());
            Assert.EndsWith("firma", File.ReadAllText(Path.Combine(_c.Treno(i), _c.File(i)[0])));
        }

        /// <summary>Con la sola DDC l'intervento è ancora da completare: la mail vuole anche il Report, e la NC se c'è un componente.</summary>
        [Fact]
        public async Task UnoAllaVolta_LaMailSoloConTutti()
        {
            var i = _c.Comincia("1", "2");
            _c.Archivio.Modifica(i.Id, x => x.Con(x.Lavori[1], l => l with { Sostituzioni = [new("PIASTRA", "1", "111", "222", "3")] }));
            Intervento Adesso() => _c.Archivio.Trova(i.Id)!;
            Assert.Equal(DocumentiIntervento.Previsti(Adesso(), _c.Profilo).SelectMany(d => d.File).Order(StringComparer.Ordinal), NomiFiorenza.FileDeiDocumenti(Adesso()).Order(StringComparer.Ordinal));
            Assert.All(DocumentiIntervento.Previsti(Adesso(), _c.Profilo), d => Assert.All(d.File, f => Assert.Equal(d.Pagina, NomiFiorenza.Pagina(f))));

            foreach (string pagina in new[] { ImcFiorenzaSiteModule.ChiaveDdc, ImcFiorenzaSiteModule.ChiaveFoglio, ImcFiorenzaSiteModule.ChiaveNc })
            {
                Assert.Equal("Da completare", FaseIntervento.Di(Adesso()).Testo);
                await Compila(i, pagina);
            }
            Assert.Equal("Mail da preparare", FaseIntervento.Di(Adesso()).Testo);
            Assert.Empty(AllegatiMail.Cerca(Adesso(), Adesso().Lavori[1], _c.Work.Percorso).Mancanti);
            Assert.Equal(["DDC", "NC", "Report"], AllegatiMail.Cerca(Adesso(), Adesso().Lavori[1], _c.Work.Percorso).File.Select(f => Path.GetFileName(f).Split(' ')[0]).Order(StringComparer.Ordinal));
        }

        // ------------------------------------------------------------------ due file, uno solo firmato; e i file di un altro intervento

        private string Percorso(Intervento i, string inizio, int lavoro = 0) =>
            Path.Combine(_c.Work.Percorso, DocumentiIntervento.Previsti(_c.Archivio.Trova(i.Id)!, _c.Profilo).Single(d => d.Nome.StartsWith(inizio, StringComparison.Ordinal)).File[lavoro]);

        private StatoDocumento Stato(Intervento i, string inizio) =>
            StatoIntervento.Leggi(_c.Archivio.Trova(i.Id)!, _c.Profilo, _c.Work.Percorso, _c.Archivio.ConTolti).Documenti.Single(d => d.Documento.Nome.StartsWith(inizio, StringComparison.Ordinal)).Stato;

        /// <summary>Firmata la DDC di una cabina, l'altra non c'è più: si rifà solo quella che manca, e per la mail è una copia di quella firmata.</summary>
        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        public async Task DueCabine_UnaFirmataEUnaSparita_LaFirmaResta(int firmata)
        {
            _c.Destinatari.SalvaQui(new DestinatariMail(["uno@example.com"], []));
            var i = _c.Comincia("1", "2");
            await Compila(i, null);
            _c.Firma(i, firmata);
            byte[] firma = File.ReadAllBytes(Percorso(i, "DDC", firmata));
            File.Delete(Percorso(i, "DDC", 1 - firmata));
            Assert.Equal(Path.GetFileName(Percorso(i, "DDC", 1 - firmata)), StatoIntervento.Leggi(_c.Archivio.Trova(i.Id)!, _c.Profilo, _c.Work.Percorso, _c.Archivio.ConTolti).Documenti.Single(d => d.Documento.Nome.StartsWith("DDC", StringComparison.Ordinal)).Manca);

            var esiti = await Compila(i, null);

            Assert.Equal(firma, File.ReadAllBytes(Percorso(i, "DDC", firmata)));
            Assert.Equal("Fatto: DDC Cab1 e Cab2: compilata", Testi(esiti)[0]);
            Assert.DoesNotContain(Testi(esiti), e => e.Contains("Non è stato toccato")); // quella firmata dice già ciò che dice l'intervento: non c'è niente da controllare
            Assert.Equal(StatoDocumento.Firmato, Stato(i, "DDC"));
            await _c.PreparaMail(i);
            Assert.Equal(2, _c.Posta.Aperte.Count);
            Assert.All(_c.Posta.Aperte, m => Assert.Equal(firma, File.ReadAllBytes(m.Allegati.Single(a => Path.GetFileName(a).StartsWith("DDC", StringComparison.Ordinal)))));
        }

        /// <summary>La scansione firmata di una cabina messa a mano prima di compilare, e quella firmata mentre Excel lavora: nessuna delle due si riscrive.</summary>
        [Fact]
        public async Task FirmataPrimaODuranteLaCompilazione_NonSiRiscrive()
        {
            var i = _c.Comincia("1", "2");
            File.WriteAllText(Percorso(i, "DDC", 1), "scansione firmata");
            await Compila(i, ImcFiorenzaSiteModule.ChiaveDdc);
            Assert.Equal(("scansione firmata", true), (File.ReadAllText(Percorso(i, "DDC", 1)), File.Exists(Percorso(i, "DDC"))));

            await Compila(i, ImcFiorenzaSiteModule.ChiaveFoglio);
            _c.Archivio.Modifica(i.Id, x => x with { Descrizione = "altro" });
            _c.Report.Intanto = () => { foreach (int l in new[] { 0, 1 }) File.WriteAllText(Percorso(i, "Report", l), $"firmato ora {l}"); };
            var esiti = await Compila(i, ImcFiorenzaSiteModule.ChiaveFoglio);
            Assert.Equal(["firmato ora 0", "firmato ora 1"], new[] { 0, 1 }.Select(l => File.ReadAllText(Percorso(i, "Report", l))));
            Assert.DoesNotContain(esiti, e => e.Tono == TonoEsito.Fatto);
            Assert.Equal(2, esiti.Count(e => e.Testo.Contains("è firmato con i dati di prima, e non è stato toccato")));
        }

        /// <summary>Il file di Cab2 aperto in un altro programma: si dice quale chiudere, quello di Cab1 non passa per firmato e, chiuso l'altro, si rifanno tutti e due.</summary>
        [Fact]
        public async Task SecondoFileAperto_PoiSiRifannoTuttiEDue()
        {
            var i = _c.Comincia("1", "2");
            await Compila(i, null);
            _c.Archivio.Modifica(i.Id, x => x with { Descrizione = "dopo" });
            string seconda = Percorso(i, "Report", 1);
            using (new FileStream(seconda, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                string errore = Assert.Single(await Compila(i, ImcFiorenzaSiteModule.ChiaveFoglio), e => e.Tono == TonoEsito.Errore).Testo;
                Assert.StartsWith($"Report Cab1 e Cab2: Non salvato. ", errore);
                Assert.Contains($"«{Path.GetFileName(seconda)}»", errore);
                Assert.EndsWith("chiudilo e riprova.", errore, StringComparison.OrdinalIgnoreCase);
            }
            Assert.Equal(StatoDocumento.Superato, Stato(i, "Report"));
            await Compila(i, ImcFiorenzaSiteModule.ChiaveFoglio);
            Assert.All([0, 1], l => Assert.Contains("B28=dopo", File.ReadAllText(Percorso(i, "Report", l))));
            Assert.Equal(StatoDocumento.Pronto, Stato(i, "Report"));
            Assert.Single((await _c.PreparaMail(i)).DaFirmare); // nessuno ha firmato la DDC: si chiede ancora
        }

        /// <summary>
        /// Dimenticata una cabina si rifà «Nuovo intervento»: stesso ticket, un intervento nuovo. Il Report, com'è uscito dal programma, si rifà per tutte e due;
        /// la DDC già firmata no.
        /// </summary>
        [Fact]
        public async Task RifattoConLaCabinaCheMancava()
        {
            var primo = _c.Comincia("1");
            await Compila(primo, null);
            _c.Firma(primo);
            string firmata = File.ReadAllText(Percorso(primo, "DDC"));
            var secondo = _c.Comincia("1", "2");
            Assert.NotEqual(primo.Id, secondo.Id);

            var esiti = await Compila(secondo, null);

            Assert.Equal(firmata, File.ReadAllText(Percorso(secondo, "DDC")));
            Assert.Contains(esiti, e => e.Tono == TonoEsito.Avviso && e.Testo.Contains("Cab1") && e.Testo.Contains("è firmato con i dati di prima, e non è stato toccato"));
            Assert.Equal(File.ReadAllText(Percorso(secondo, "Report")), File.ReadAllText(Percorso(secondo, "Report", 1)));
            Assert.Contains("1250032", File.ReadAllText(Percorso(secondo, "Report")));
            Assert.DoesNotContain(esiti, e => e.Tono == TonoEsito.Errore);
        }

        /// <summary>
        /// Due lavori con ticket diversi, stessa cabina e stesso giorno: i documenti hanno lo stesso nome. La mail del secondo non parte con quelli del primo; spostati
        /// quelli, compila i suoi. Una cabina in più non cambia nulla.
        /// </summary>
        [Theory]
        [InlineData("1")]
        [InlineData("1", "2")]
        public async Task DueInterventiStessaCabina_NonSiScambianoIDocumenti(params string[] cabine)
        {
            _c.Destinatari.SalvaQui(new DestinatariMail(["uno@example.com"], []));
            var primo = _c.Comincia("1");
            await Compila(primo, null);
            _c.Firma(primo);
            string[] suoi = [Percorso(primo, "Report"), Percorso(primo, "DDC")];
            string[] comErano = [.. suoi.Select(File.ReadAllText)];
            var altro = InterventoDiProva.Crea(cabine);
            var secondo = _c.Archivio.Aggiungi(altro with { Id = "secondo", Descrizione = "LAVORO DEL SECONDO", Lavori = [.. altro.Lavori.Select(l => l with { Ticket = "9" + l.Ticket })] });

            var stato = StatoIntervento.Leggi(secondo, _c.Profilo, _c.Work.Percorso, _c.Archivio.ConTolti);
            Assert.All(stato.Documenti, d => Assert.Equal(StatoDocumento.DiUnAltro, d.Stato));
            Assert.Contains("nella cartella c'è il file di un altro intervento", stato.ProssimoPasso(secondo));
            var (esiti, _) = await _c.PreparaMail(secondo);
            Assert.Empty(_c.Posta.Aperte);
            Assert.Equal(2, esiti.Count(e => e.Tono == TonoEsito.Errore && e.Testo.Contains($"è già il documento di un altro intervento, {primo.Titolo} (SR1250031). Non è stato toccato: spostalo in un'altra cartella")));
            Assert.Equal(comErano, suoi.Select(File.ReadAllText));

            string parte = Directory.CreateDirectory(Path.Combine(_c.Treno(primo), "già inviati")).FullName;
            foreach (string file in suoi) File.Move(file, Path.Combine(parte, Path.GetFileName(file)));
            await Compila(secondo, null);
            Assert.Contains("LAVORO DEL SECONDO", File.ReadAllText(suoi[0]));
            Assert.Equal((StatoDocumento.Pronto, StatoDocumento.DiUnAltro), (Stato(secondo, "Report"), Stato(primo, "Report"))); // un file è di uno solo
            await _c.PreparaMail(primo);
            Assert.Contains("LAVORO DEL SECONDO", File.ReadAllText(suoi[0]));
            Assert.Empty(_c.Posta.Aperte);
        }

        /// <summary>Un documento firmato che non dice più ciò che dice l'intervento: «Documenti pronti» sarebbe falso.</summary>
        [Fact]
        public async Task FirmatoESuperato_IlProssimoPassoLoDice()
        {
            var i = _c.Comincia("1");
            await Compila(i, null);
            File.AppendAllText(Percorso(i, "Report"), "a mano");
            i = _c.Archivio.Modifica(i.Id, x => x with { Descrizione = "altro" })!;
            Assert.StartsWith("«Report ETR522-017 Cab1 IMC Fiorenza 211226 Verdi M.pdf» è firmato con i dati di prima: controllalo e, se va rifatto, eliminalo.", StatoIntervento.Leggi(i, _c.Profilo, _c.Work.Percorso, _c.Archivio.ConTolti).ProssimoPasso(i));
        }

        // ------------------------------------------------------------------ LOG e DUMP: per ultimi, e solo se richiesti

        /// <summary>L'intervento si chiude con le mail: senza niente di scaricato nessun avviso, nessun collegamento, e nelle consegne non resta niente da fare.</summary>
        [Fact]
        public async Task LogDumpNonRichiesti_LInterventoSiChiude()
        {
            _c.ConfiguraRete();
            _c.Destinatari.SalvaQui(new DestinatariMail(["uno@example.com"], []));
            var i = _c.Comincia("1");
            foreach (string cartella in i.CartelleLogDump()) File.Delete(Path.Combine(_c.Work.Percorso, cartella, "scaricato.log"));
            await _c.PreparaMail(i);
            _c.Firma(i);

            var (esiti, _) = await _c.PreparaMail(i);

            Assert.Equal("Fatto: Mail pronta in Outlook: controllala e inviala", Testi(esiti)[^1]);
            Assert.DoesNotContain(esiti, e => e.Testo.Contains("LOG", StringComparison.Ordinal));
            Assert.Single(_c.Posta.Aperte);
            Assert.Empty(_c.Server.Richieste);
            var finito = _c.Archivio.Trova(i.Id)!;
            Assert.Equal((true, "Completato", null), (finito.Concluso, FaseIntervento.Di(finito).Testo, finito.InRete));
            Assert.DoesNotContain("LOG", PassaggioConsegne.Riga(finito));
        }
    }
}
