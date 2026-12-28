using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using PersonalAutomationTool.Sites.ImcFiorenza;
using PersonalAutomationTool.Sites.ImcFiorenza.Consegne;
using PersonalAutomationTool.Sites.ImcFiorenza.Interventi;
using PersonalAutomationTool.Sites.ImcFiorenza.Pagine;
using PersonalAutomationTool.Sites.ImcFiorenza.Posta;
using PersonalAutomationTool.Tests.Siti.ImcFiorenza.Interventi;
using Xunit;

namespace PersonalAutomationTool.Tests.Siti.ImcFiorenza.Consegne
{
    /// <summary>La mail di fine turno: gli interventi del turno, il passaggio di prima ripreso senza firma, la bozza in Outlook (finto).</summary>
    public sealed class PassaggioConsegneTests : IDisposable
    {
        private readonly CantiereDiProva _c = new();
        private readonly List<string> _operazioni = [];

        public void Dispose() => _c.Dispose();

        private static readonly DestinatariMail Destinatari = new(["squadra@example.com"], ["capo@example.com"]);

        /// <summary>Una mail com'è fatta davvero: stili, novità, elenco, tabella con un numero di telefono, note, firma con il logo.</summary>
        private const string Precedente =
            "<html><head><style><!-- p.MsoNormal {margin:0cm} --></style></head><body lang=IT><div class=WordSection1>" +
            "<p class=MsoNormal><b>ETR421-033 = Disponibile la 6 mesi</b></p><p class=MsoNormal><u>Attività in sospeso:</u></p><ol><li class=MsoNormal>Chiudere le carte</li></ol>" +
            "<table><tr><td><p class=MsoNormal>421-051</p></td><td><p class=MsoNormal>Tel 02 000000 e-mail ditta@example.com</p></td></tr></table>" +
            "<p class=MsoNormal><b>INFO INTERNE</b>:</p><ul><li class=MsoNormal>Le CFG sono al solito posto</li></ul><p class=MsoNormal>&nbsp;</p>" +
            "<p class=MsoNormal><b>Verdi Mario</b><br>Maintenance</p><p class=MsoNormal>Mob 000 0000000<br>E-mail mario.verdi@example.com</p><p class=MsoNormal><img src=\"cid:logo\"></p><p class=MsoNormal>Ditta S.p.A.</p>" +
            "</div></body></html>";

        [Theory]
        [InlineData("2026-12-22T02:00", "2° Turno del 21/12", "1° Turno del 21/12", "2° Turno del 20/12")]
        [InlineData("2026-12-22T07:30", "2° Turno del 21/12", "1° Turno del 21/12", "2° Turno del 20/12")]
        [InlineData("2026-12-22T18:20", "1° Turno del 22/12", "2° Turno del 21/12", "1° Turno del 21/12")]
        public void Turni_DaQuelloAppenaFinito(string adesso, params string[] attesi) =>
            Assert.Equal(attesi, TurnoLavorato.Ultimi(SitoImcFiorenza.Descrittore.Turni, DateTime.Parse(adesso, System.Globalization.CultureInfo.InvariantCulture), 3).Select(t => t.Nome));

        /// <summary>Nel turno di notte la data può essere quella di prima o quella di dopo la mezzanotte.</summary>
        [Theory]
        [InlineData("2026-12-21", "22:30", true)]
        [InlineData("2026-12-21", "1:15", true)]
        [InlineData("2026-12-22", "1:15", true)]
        [InlineData("2026-12-21", "20:30", true)] // è arrivato prima
        [InlineData("2026-12-21", "", true)]
        [InlineData("2026-12-21", "10:00", false)] // è del 1° Turno
        [InlineData("2026-12-22", "10:00", false)]
        [InlineData("2026-12-20", "23:00", false)]
        public void Turno_ComprendeIntervento(string giorno, string ora, bool atteso)
        {
            var notte = TurnoLavorato.Ultimi(SitoImcFiorenza.Descrittore.Turni, new DateTime(2026, 12, 22, 5, 40, 0), 1).Single();
            var intervento = InterventoDiProva.Crea() with { Giorno = DateTime.Parse(giorno, System.Globalization.CultureInfo.InvariantCulture), OraInizio = ora };
            Assert.Equal(atteso, notte.Comprende(intervento));
        }

        [Fact]
        public void Riga_CheCosaSiEFattoECheCosaResta()
        {
            var intervento = InterventoDiProva.Crea("1", "2");
            Assert.Equal("ETR522-017 Cab1 e Cab2 = Eseguita ADR con esito positivo. Resta da fare: Report Interventi, mail DDC e Report.", PassaggioConsegne.Riga(intervento));
            Assert.EndsWith("Resta da fare: Report Interventi, mail DDC e Report, LOG e DUMP in rete.", PassaggioConsegne.Riga(intervento with { Scaricati = true })); // solo se c'è qualcosa di scaricato

            var finito = intervento with { Scaricati = true, InRete = InterventoDiProva.Giorno, Impianto = Impianti.Camnago, Descrizione = " ", Lavori = [.. intervento.Lavori.Select(l => l with { Bozza = InterventoDiProva.Giorno })] };
            Assert.Equal("ETR522-017 Cab1 e Cab2 (Camnago) = Eseguire ADR. Resta da fare: Report Interventi.", PassaggioConsegne.Riga(finito));
        }

        [Fact]
        public void Componi_NovitaInCima_PassaggioDiPrimaSenzaFirma()
        {
            var bozza = PassaggioConsegne.Componi("ETR522-017 = Fatta <b>ADR</b>\r\n\r\nPortare la chiave", new PassaggioPrecedente(DateTime.Today, Destinatari, Precedente));
            Assert.Equal(("Passaggio Consegne IMC Fiorenza", Destinatari, string.Empty), (bozza.Oggetto, bozza.Destinatari, bozza.Coda));
            Assert.Empty(bozza.Allegati);
            Assert.StartsWith("<p class=MsoNormal><b>ETR522-017 = Fatta &lt;b&gt;ADR&lt;/b&gt;</b></p><p class=MsoNormal>&nbsp;</p><p class=MsoNormal><b>Portare la chiave</b></p>", bozza.Corpo);
            Assert.All(new[] { "421-033 = Disponibile", "Chiudere le carte", "Tel 02 000000", "INFO INTERNE", "Le CFG sono al solito posto" }, testo => Assert.Contains(testo, bozza.Corpo));
            Assert.All(new[] { "Verdi Mario", "mario.verdi", "cid:", "Ditta S.p.A.", "<body", "<style" }, testo => Assert.DoesNotContain(testo, bozza.Corpo));
            Assert.Equal(bozza.Corpo.Split("<div").Length, bozza.Corpo.Split("</div>").Length);

            string mail = bozza.ConFirma("<html><head><title></title></head><body><p>FIRMA NUOVA</p></body></html>");
            Assert.True(mail.IndexOf("p.MsoNormal {margin", StringComparison.Ordinal) < mail.IndexOf("</head>", StringComparison.Ordinal));
            Assert.True(mail.IndexOf("INFO INTERNE", StringComparison.Ordinal) < mail.IndexOf("FIRMA NUOVA", StringComparison.Ordinal));
        }

        /// <summary>Una firma che non si riconosce resta: non si perde mai una riga del passaggio consegne.</summary>
        [Fact]
        public void SenzaFirma_NonRiconosciuta_RestaTutto()
        {
            const string Corpo = "<div><p>Attività in sospeso:</p><p>421-051 = manca la SIM</p><p>Mario</p></div>";
            Assert.Equal(Corpo, PassaggioConsegne.SenzaFirma(Corpo));

            // Il nome sopra ai recapiti va via, una riga di consegna no.
            const string Recapiti = "<p>Mob 000 E-mail a@example.com</p>";
            Assert.Equal("<div><p>421-051 = manca la SIM</p></div>", PassaggioConsegne.SenzaFirma($"<div><p>421-051 = manca la SIM</p><p>Verdi Mario</p>{Recapiti}</div>"));

            // In una risposta il messaggio citato sta sotto alla firma: resta, senza il logo che non c'è più.
            Assert.Equal("<div><p>421-051 = manca la SIM</p><div><p>Da: Rossi Luca</p><p>ETR522-075 = due ordinativi</p></div></div>",
                PassaggioConsegne.SenzaFirma($"<div><p>421-051 = manca la SIM</p><p>Verdi Mario</p>{Recapiti}<div><p>Da: Rossi Luca</p><p>ETR522-075 = due ordinativi<img src=\"cid:logo\"></p></div></div>"));
        }

        private const string FirmaVerdi = "<p>&nbsp;</p><p><b>Verdi Mario</b></p><p>Maintenance</p><p>Mob 000 0000000<br>E-mail mario.verdi@example.com</p><p><img src=\"cid:logo\"></p><p>Ditta S.p.A.</p>";

        /// <summary>Le righe brevi sopra alla firma, senza «=» né «:», le ha scritte un collega: restano, e della firma va via tutto.</summary>
        [Theory]
        [InlineData("<p>Attività in sospeso:</p><p>421-051 = manca la SIM</p><p>Ritirare le chiavi dal magazzino</p>")]
        [InlineData("<p>Attività in sospeso:</p><p>Ordinare i guanti</p><p>Portare il PC in sede</p>")]
        [InlineData("<p>INFO INTERNE</p><ul><li>Il tester è in riparazione</li></ul>")]
        [InlineData("<p>INFO INTERNE</p><p class=MsoListParagraph>· Il tester è in riparazione</p>")]
        [InlineData("<p>421-051 = attendere la ditta, tel. 02 000000, e-mail ditta@example.com</p><p>421-012 = sostituire la batteria entro venerdì</p>")] // quei recapiti non sono una firma
        [InlineData("<p>Chiamare la ditta, tel. 02 000000, e-mail ditta@example.com</p><p>Portare il PC in sede</p>")]
        public void SenzaFirma_LeRigheDeiColleghiRestano(string righe)
        {
            Assert.Equal($"<div>{righe}<p>&nbsp;</p></div>", PassaggioConsegne.SenzaFirma($"<div>{righe}{FirmaVerdi}</div>"));
            Assert.Equal($"<div>{righe}</div>", PassaggioConsegne.SenzaFirma($"<div>{righe}{FirmaVerdi["<p>&nbsp;</p>".Length..]}</div>")); // anche se sono attaccate al nome

            // Senza una firma che si riconosce resta tutto, recapiti di altri compresi.
            string senza = $"<div>{righe}<p>Portare la chiave</p><p>Mario</p></div>";
            Assert.Equal(senza, PassaggioConsegne.SenzaFirma(senza));
        }

        /// <summary>La firma va via intera anche se è fatta in un altro modo: il suo inizio è il nome, che sta anche nell'indirizzo.</summary>
        [Theory]
        [InlineData("<p>Verdi Mario</p><p>&nbsp;</p><p>Ditta S.p.A.</p><p>Mob 000 E-mail mario.verdi@example.com</p>")]
        [InlineData("<p>Mario Verdi</p><p>Maintenance</p><p>Reparto SSB</p><p>Ditta S.p.A.</p><p>Tel 000 E-mail m.verdi@example.com</p>")]
        [InlineData("<p>Verdi Mario<br>Maintenance<br>Mob 000<br>E-mail mario.verdi@example.com</p>")]
        [InlineData("<p>Verdi Mario</p><p>Maintenance</p><p>Mob 000 E-mail officina@example.com</p>")] // il nome non sta nell'indirizzo: è quello attaccato ai recapiti
        [InlineData("<p>Verdi Nicolò</p><p>Maintenance</p><p>Reparto SSB</p><p>Mob 000 E-mail nicolo.verdi@example.com</p>")] // nell'indirizzo gli accenti non ci sono
        [InlineData("<p>D’Amico Mario<br>Maintenance<br>Mob 000<br>E-mail mario.damico@example.com</p>")]
        [InlineData("<p>Maria Grazia De Luca</p><p>&nbsp;</p><p>Mob 000 E-mail mariagrazia.deluca@example.com</p>")]
        [InlineData("<p>Mario Verdi</p><p>&nbsp;</p><p>Maintenance</p><p>Mob 000 E-mail mverdi@example.com</p>")]
        [InlineData("<p>Verdi Mario</p><p>Maintenance</p><p>Ufficio 02 000 Mob 000 E-mail mario.verdi@example.com</p><p>Ditta S.p.A.</p>")]
        [InlineData("<p>Cordiali saluti,<br>Ing. Mario Verdi<br>Maintenance</p><p>Mob 000 E-mail mario.verdi@example.com</p>")]
        [InlineData("<p>Cordiali saluti,</p><p>&nbsp;</p><p>Verdi Mario</p><p>Mob 000 E-mail mario.verdi@example.com</p>")] // altrimenti se ne aggiunge uno a ogni turno
        public void SenzaFirma_AltreForme(string firma)
        {
            const string Righe = "<p>Attività in sospeso:</p><p>Ordinare i guanti</p><p>&nbsp;</p>";
            Assert.Equal($"<div>{Righe}</div>", PassaggioConsegne.SenzaFirma($"<div>{Righe}{firma}</div>"));
        }

        /// <summary>L'indirizzo non dice di chi è la firma: dal nome in giù, e nessuna riga di un collega, neanche se nomina quella casella o sta sotto ai recapiti di una ditta.</summary>
        [Theory]
        [InlineData("<p>Ritirare le chiavi dal magazzino</p><p>Cambiare la batteria</p>", "<p>Verdi Mario</p><p>Mob 000 E-mail magazzino@example.com</p>", "")]
        [InlineData("<p>In officina il tester è guasto</p><p>&nbsp;</p>", "<p>Verdi Mario</p><p>Maintenance</p><p>Mob 000 E-mail officina@example.com</p>", "")]
        [InlineData("<p>Chiamare la ditta:</p><p>Tel 02 000000 e-mail ditta@example.com</p>", "", "<p>Ritirare le chiavi</p><p>Mario</p>")]
        [InlineData("<p>Ordinare i guanti</p>", "<p>Verdi Mario</p><p>Mob 000 E-mail officina@example.com</p>", "<p>Ritirare le chiavi</p>")]
        public void SenzaFirma_CasellaDiReparto_LeRigheRestano(string sopra, string firma, string sotto) =>
            Assert.Equal($"<div>{sopra}{sotto}</div>", PassaggioConsegne.SenzaFirma($"<div>{sopra}{firma}{sotto}</div>"));

        /// <summary>Partita da una risposta, la mail tiene in mezzo il messaggio citato con la sua firma: turno dopo turno va via solo quella in fondo.</summary>
        [Fact]
        public void SenzaFirma_SottoAlMessaggioCitato_SoloQuellaInFondo()
        {
            const string Citato = "<p>421-051 = manca la SIM</p><p>Da: Rossi Luca</p><p>Portare la chiave</p><p>Rossi Luca</p><p>Mob 000 E-mail luca.rossi@example.com</p>";
            Assert.Equal($"<div>{Citato}<p>&nbsp;</p></div>", PassaggioConsegne.SenzaFirma($"<div>{Citato}{FirmaVerdi}</div>"));
        }

        /// <summary>Il giro vero di due turni: la prima mail del programma, qualcuno scrive sotto «Attività in sospeso:», il collega prepara la sua.</summary>
        [Fact]
        public void Componi_DueTurniDiFila_LeAttivitaRestano()
        {
            string firma = $"<html><head></head><body lang=IT><div class=WordSection1>{FirmaVerdi}</div></body></html>";
            string inviata = PassaggioConsegne.Componi("ETR522-017 Cab1 = Eseguita ADR.", null).ConFirma(firma)
                .Replace("Attività in sospeso:</u></b></p>", "Attività in sospeso:</u></b></p><p>Ritirare le chiavi dal magazzino</p><p>Cambiare la batteria del tester</p>");
            string dopo = PassaggioConsegne.Componi("ETR421-005 Cab2 = Sostituita la BTM.", new PassaggioPrecedente(DateTime.Today, Destinatari, inviata)).ConFirma(firma);
            Assert.All(new[] { "ETR421-005", "ETR522-017", "Ritirare le chiavi", "batteria del tester" }, testo => Assert.Contains(testo, dopo));
            Assert.Equal(2, dopo.Split("Verdi Mario").Length); // una firma sola, quella nuova
        }

        /// <summary>L'a capo manuale di Word (Maiusc+Invio) resta nel testo incollato: non deve attaccare le parole.</summary>
        [Fact]
        public void Componi_ACapoDiWord()
        {
            Assert.StartsWith("ETR522-017 Cab1 = Riga uno Riga due.", PassaggioConsegne.Riga(InterventoDiProva.Crea("1") with { Descrizione = "Riga uno\vRiga due" }));
            Assert.StartsWith("<p class=MsoNormal><b>Riga uno</b></p><p class=MsoNormal><b>Riga due</b></p>", PassaggioConsegne.Componi("Riga uno\vRiga due", null).Corpo);
        }

        [Fact]
        public void Componi_SenzaPrecedente_SoloLIntestazione()
        {
            var bozza = PassaggioConsegne.Componi("Tutto fatto", null);
            Assert.True(bozza.Destinatari.Vuoti);
            Assert.Contains("Attività in sospeso:", bozza.Corpo);
        }

        // ------------------------------------------------------------------ La pagina

        private PassaggioConsegneViewModel Pagina() => new(_c.Archivio, _c.Posta, () => _c.Adesso, operazione => { _operazioni.Add(operazione); return new Fine(); }, _c.Anomalia);

        private sealed class Fine : IDisposable
        {
            public void Dispose() { }
        }

        [Fact]
        public void Pagina_IlTestoEGiaScritto_ESiPuoRitoccare()
        {
            AmbienteWpfTest.Esegui(() =>
            {
                var vm = Pagina();
                Assert.Equal((string.Empty, false, false), (vm.Testo, vm.Modificato, vm.HaVoci));

                var intervento = _c.Comincia("1");
                var vecchio = _c.Archivio.Aggiungi(InterventoDiProva.Crea("2") with { Giorno = new DateTime(2026, 12, 15) });
                vm.Aggiorna();
                Assert.Equal(PassaggioConsegne.Riga(intervento), vm.Testo);
                Assert.Equal([("ETR522-017 Cab1", "di questo turno", true), ("ETR522-017 Cab2", "ancora aperto, del 15/12", false)], vm.Voci.Select(v => (v.Titolo, v.Quando, v.Aggiunto)));

                // L'intervento va avanti: finché il testo è quello ricavato, lo segue.
                _c.Archivio.Modifica(intervento.Id, i => i with { Scaricati = true });
                vm.Aggiorna();
                Assert.Contains("in rete", vm.Testo);
                _c.Archivio.Modifica(intervento.Id, i => i with { InRete = _c.Adesso });
                vm.Aggiorna();
                Assert.DoesNotContain("in rete", vm.Testo);
                Assert.False(vm.DaPreparare);

                vm.AggiungiCommand.Execute(vm.Voci[1]);
                vm.Testo += "\nPortare la chiave";
                Assert.True(vm.Modificato && vm.DaPreparare && vm.Voci.All(v => v.Aggiunto));
                _c.Archivio.Modifica(intervento.Id, i => i with { Descrizione = "Altro" });
                vm.Aggiorna();
                vm.Turno = vm.Turni[1];
                Assert.EndsWith("Portare la chiave", vm.Testo); // ciò che ha scritto il tecnico non si tocca

                vm.RifaiCommand.Execute(null);
                Assert.Equal((string.Empty, false), (vm.Testo, vm.Modificato)); // nel 1° Turno del 21/12 non c'era nulla
                vm.Turno = vm.Turni[0];
                Assert.StartsWith("ETR522-017 Cab1 = Altro.", vm.Testo);

                var vista = new PassaggioConsegneView { DataContext = vm };
                vista.Measure(new Size(900, 900));
                vista.Arrange(new Rect(0, 0, 900, 900));
                vista.UpdateLayout();
                Assert.Equal((vm.Testo, 3, 2), (vista.TxtNovita.Text, vista.LstTurni.Items.Count, vista.ElencoVoci.Items.Count));
            });
        }

        /// <summary>Due interventi sullo stesso treno e cabina cominciano uguale: una riga del testo ne racconta uno solo.</summary>
        [Fact]
        public void Pagina_StessoTrenoECabina_OgniRigaValePerUno()
        {
            var vecchio = _c.Archivio.Aggiungi(InterventoDiProva.Crea("1") with { Giorno = new DateTime(2026, 12, 15), Descrizione = "Radio muta, attesa ricambio" });
            var nuovo = _c.Comincia("1");
            var vm = Pagina();
            Assert.Equal(PassaggioConsegne.Riga(nuovo), vm.Testo);
            Assert.Equal([("di questo turno", true), ("ancora aperto, del 15/12", false)], vm.Voci.Select(v => (v.Quando, v.Aggiunto)));

            vm.AggiungiCommand.Execute(vm.Voci[1]);
            Assert.EndsWith(PassaggioConsegne.Riga(vecchio), vm.Testo);
            Assert.All(vm.Voci, v => Assert.True(v.Aggiunto));

            vm.Testo = PassaggioConsegne.Riga(vecchio); // tolta l'altra, resta segnata quella che c'è
            Assert.Equal([false, true], vm.Voci.Select(v => v.Aggiunto));
            vm.Testo = "- ETR522-017 Cab1 = ritoccata a mano"; // non si sa di quale: prima il turno
            Assert.Equal([true, false], vm.Voci.Select(v => v.Aggiunto));

            var altro = _c.Archivio.Aggiungi(InterventoDiProva.Crea("2") with { Giorno = new DateTime(2026, 12, 15) });
            vm.Testo = $"{PassaggioConsegne.Riga(nuovo)} {PassaggioConsegne.Riga(altro)}"; // due righe unite a mano: ci sono tutti e due
            Assert.Equal([("ETR522-017 Cab1", true), ("ETR522-017 Cab2", true), ("ETR522-017 Cab1", false)], vm.Voci.Select(v => (v.Titolo, v.Aggiunto)));
        }

        /// <summary>L'elenco si ridisegna solo se cambia: con tanti interventi aperti ogni lettera costerebbe.</summary>
        [Fact]
        public void Pagina_Scrivendo_LElencoNonSiRifa()
        {
            _c.Comincia("1");
            _c.Archivio.Aggiungi(InterventoDiProva.Crea("2") with { Giorno = new DateTime(2026, 12, 15) });
            var vm = Pagina();
            int rifatto = 0;
            vm.PropertyChanged += (_, e) => rifatto += e.PropertyName == nameof(vm.Voci) ? 1 : 0;

            foreach (char lettera in "\nPortare la chiave") vm.Testo += lettera;
            vm.Aggiorna();
            Assert.Equal(0, rifatto);
            vm.AggiungiCommand.Execute(vm.Voci[1]);
            Assert.Equal((1, true), (rifatto, vm.Voci[1].Aggiunto));
        }

        [Fact]
        public void Prepara_ApreLaBozza_ConIDestinatariDiSempre()
        {
            AmbienteWpfTest.Esegui(() =>
            {
                _c.Posta.Passaggio = new PassaggioPrecedente(new DateTime(2026, 12, 21, 18, 15, 0), Destinatari, Precedente);
                var vm = Pagina();
                vm.Testo = "Portare la chiave";
                Attendi(vm.PreparaAsync());
                var bozza = Assert.Single(_c.Posta.Aperte);
                Assert.Same(Destinatari, bozza.Destinatari);
                Assert.Contains("Portare la chiave", bozza.Corpo);
                Assert.Equal(TonoEsito.Fatto, Assert.Single(vm.Esiti).Tono);
                Assert.Contains("21/12 alle 18:15", vm.Esiti[0].Testo);
                Assert.False(vm.DaPreparare || vm.InCorso);
                Assert.Equal(["preparazione del passaggio consegne"], _operazioni);

                _c.Posta.Passaggio = null;
                Attendi(vm.PreparaAsync());
                Assert.Equal(TonoEsito.Avviso, Assert.Single(vm.Esiti).Tono);

                _c.Posta.Errore = "Outlook non c'è";
                vm.Testo = "Altro";
                Attendi(vm.PreparaAsync());
                Assert.Equal((TonoEsito.Errore, "Outlook non c'è"), (vm.Esiti[0].Tono, vm.Esiti[0].Testo));
                Assert.True(vm.DaPreparare); // la mail non si è aperta: il testo serve ancora
                Assert.False(vm.InCorso);
            });
        }

        private static void Attendi(Task compito)
        {
            var attesa = new DispatcherFrame();
            _ = compito.ContinueWith(_ => attesa.Continue = false, TaskScheduler.Default);
            Dispatcher.PushFrame(attesa);
            compito.GetAwaiter().GetResult();
        }
    }
}
