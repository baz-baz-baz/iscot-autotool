using System;
using System.IO;
using System.Linq;
using PersonalAutomationTool.Sites.ImcFiorenza.Interventi;
using PersonalAutomationTool.Sites.ImcFiorenza.Posta;
using PersonalAutomationTool.Tests.Siti.ImcFiorenza.Componenti;
using PersonalAutomationTool.Tests.Siti.ImcFiorenza.Interventi;
using Xunit;

namespace PersonalAutomationTool.Tests.Siti.ImcFiorenza.Posta
{
    /// <summary>La mail «DDC &amp; Report»: testo, allegati e ciò che un'avaria si porta dietro.</summary>
    public sealed class ComposizioneMailTests : IDisposable
    {
        private readonly DirectoryInfo _work = Directory.CreateTempSubdirectory("PatTests_mail_");

        public void Dispose()
        {
            try { _work.Delete(recursive: true); } catch (IOException) { }
        }

        [Fact]
        public void Componi_LaFormaDelCantiere()
        {
            var i = InterventoDiProva.Crea("2") with { Descrizione = "Prova <b> & \"altro\"" };
            var bozza = ComposizioneMail.Componi(i, i.Lavori[0], new DestinatariMail(["a@example.com"], ["b@example.com"]), ["x.pdf"], new DateTime(2026, 12, 22, 1, 0, 0));

            Assert.Equal("DDC & Report ETR522 - Cab2 017 IMC Fiorenza 211226 Verdi M", bozza.Oggetto);
            string[] inOrdine = ["Buona notte. (riferito all&#39;ora di invio della presente Email)", "Vi inoltro i file come da oggetto.", "TRENO", "CABINA", "AVARIA SEGNALATA", "DESCRIZIONE INTERVENTO",
                "TIPO DI INTERVENTO", "ETR522-017", "Cab-2", "Avviso N&#176;=100001234567 Eseguire ADR", "Prova &lt;b&gt; &amp; &quot;altro&quot;", "Correttiva", "Distinti Saluti."];
            int da = 0;
            foreach (string testo in inOrdine)
            {
                int trovato = bozza.Corpo.IndexOf(testo, da, StringComparison.Ordinal);
                Assert.True(trovato >= 0, $"manca, o è fuori posto: {testo}");
                da = trovato + testo.Length;
            }
            Assert.Contains("Ticket: 1250031", bozza.Coda);
            Assert.Contains("7.5pt", bozza.Coda);
        }

        /// <summary>La firma del tecnico, che Outlook ha già scritto, resta fra il corpo e il ticket.</summary>
        [Fact]
        public void ConFirma_FraCorpoECoda()
        {
            var bozza = new BozzaMail("o", DestinatariMail.Nessuno, "[corpo]", "[coda]", []);
            Assert.Equal("<html><BODY lang=IT>[corpo]<p>firma</p>[coda]</BODY></html>", bozza.ConFirma("<html><BODY lang=IT><p>firma</p></BODY></html>"));
            Assert.Equal("<html><body>[corpo]firma[coda]</body></html>", bozza.ConFirma("firma"));
        }

        [Theory]
        [InlineData(0, "Buona notte.")]
        [InlineData(5, "Buon giorno.")]
        [InlineData(12, "Buon pomeriggio.")]
        [InlineData(19, "Buonasera.")]
        [InlineData(23, "Buonasera.")]
        public void Saluto_DallOra(int ora, string atteso) => Assert.Equal(atteso, ComposizioneMail.Saluto(new DateTime(2026, 12, 21, ora, 0, 0)));

        [Fact]
        public void Allegati_MancantiEAvvisi()
        {
            var i = InterventoDiProva.Crea("1", "2");
            i = i with { Lavori = [i.Lavori[0] with { OrdineDiLavoro = NomiFiorenza.Ordine(i.Tipo, "17", ["1"], "100001234567"), Sostituzioni = [new("a", "b", "c", "d", "e")] }, i.Lavori[1]], Allegati = ["collaudo.pdf", "sparito.pdf"] };
            string treno = Path.Combine(_work.FullName, i.CartellaDi(i.Lavori[0]));
            Directory.CreateDirectory(treno);

            Assert.Equal(["la dichiarazione di conformità", "il foglio di lavoro (Report)"], AllegatiMail.Cerca(i, i.Lavori[0], _work.FullName).Mancanti);

            foreach (string nome in new[] { NomiFiorenza.Ddc(i, i.Lavori[0]), NomiFiorenza.Report(i, i.Lavori[0]), NomiFiorenza.Nc(i, i.Lavori[0], 0), i.Lavori[0].OrdineDiLavoro!, "collaudo.pdf" })
                File.WriteAllText(Path.Combine(treno, nome), nome);
            var allegati = AllegatiMail.Cerca(i, i.Lavori[0], _work.FullName);

            Assert.Empty(allegati.Mancanti);
            Assert.Equal([NomiFiorenza.Ddc(i, i.Lavori[0]), NomiFiorenza.Nc(i, i.Lavori[0], 0), i.Lavori[0].OrdineDiLavoro, NomiFiorenza.Report(i, i.Lavori[0]), "collaudo.pdf"], allegati.File.Select(Path.GetFileName));
            Assert.Equal(["«sparito.pdf» non è più nella cartella del treno"], allegati.Avvisi);
            Assert.Equal(2, AllegatiMail.Cerca(i, i.Lavori[1], _work.FullName).Mancanti.Count); // quelli di Cab1 non valgono per Cab2
        }

        /// <summary>Prima di inviare si sa se un nome non è quello giusto, o se l'avviso non torna.</summary>
        [Theory]
        [InlineData("scan.pdf", "100001234567", "L'OdL di Cab2 si chiama ancora «scan.pdf» e non «OdL N°=100001234567 ETR 522 (521-S1)-817 CAB2.pdf»: se è aperto chiudilo, poi riprova")]
        [InlineData("OdL ETR 522 (521-S1)-817 CAB2.pdf", "", "Manca il numero dell'avviso di Cab2: scrivilo, e l'OdL prende da solo il nome completo")]
        [InlineData("OdL N°=10000123456 ETR 522 (521-S1)-817 CAB2.pdf", "10000123456", "L'avviso di Cab2 non è di 12 cifre che cominciano per 1000: controllalo, è anche nel nome dell'OdL")]
        [InlineData("OdL N°=100001234567 ETR 522 (521-S1)-817 CAB2.pdf", "100001234567", null)]
        public void Allegati_IlNomeDellOrdine(string nome, string avviso, string? atteso)
        {
            var i = InterventoDiProva.Crea("2");
            i = i with { Lavori = [i.Lavori[0] with { OrdineDiLavoro = nome, Avviso = avviso }], Allegati = ["scan0002.pdf"] };
            string treno = Path.Combine(_work.FullName, i.CartellaDi(i.Lavori[0]));
            Directory.CreateDirectory(treno);
            foreach (string file in new[] { nome, "scan0002.pdf" }) File.WriteAllText(Path.Combine(treno, file), file);

            string[] attesi = [.. new[] { atteso, "«scan0002.pdf» si allega con un nome che non dice che cos'è" }.OfType<string>()];
            Assert.Equal(attesi, AllegatiMail.Cerca(i, i.Lavori[0], _work.FullName).Avvisi);
        }

        [Fact]
        public void Ddc_ComeEUscitaDalProgramma_NonEFirmata()
        {
            var i = InterventoDiProva.Crea();
            string ddc = Path.Combine(i.CartellaDi(i.Lavori[0]), NomiFiorenza.Ddc(i, i.Lavori[0]));
            Directory.CreateDirectory(Path.Combine(_work.FullName, i.CartellaDi(i.Lavori[0])));
            File.WriteAllText(Path.Combine(_work.FullName, ddc), "generata");
            i = i with { Generati = new System.Collections.Generic.Dictionary<string, DocumentoFatto> { [ddc] = new(AllegatiMail.Impronta(Path.Combine(_work.FullName, ddc))!, "") } };

            Assert.Contains("La DDC di Cab2 non è ancora firmata", AllegatiMail.Cerca(i, i.Lavori[0], _work.FullName).Avvisi);
            File.AppendAllText(Path.Combine(_work.FullName, ddc), " e firmata");
            Assert.DoesNotContain(AllegatiMail.Cerca(i, i.Lavori[0], _work.FullName).Avvisi, a => a.Contains("firmata"));
        }

        [Theory]
        [InlineData("Scadenza 12 mesi", "Programmata", "Eseguiti controlli 12 mesi come da Check-list con esito positivo", 0)]
        [InlineData("Eseguire ADR dopo tornitura", "Correttiva", "Eseguita ADR SCMT con esito positivo.", 0)]
        [InlineData("Piastra pneumatica in scadenza di revisione", "Correttiva", "Eseguita sostituzione piastra pneumatica N/R per prossima scadenza con esito positivo.", 1)]
        [InlineData("Piastre pneumatiche in scadenza", "Correttiva", "Eseguita sostituzione piastra pneumatica N e R per prossima scadenza con esito positivo.", 2)]
        [InlineData("SCMT guasto a bordo", "Correttiva", "", 0)] // un guasto lo descrive chi l'ha riparato
        [InlineData("Quadro anomalo", "Correttiva", "", 0)]
        public void Avaria_PortaTipoEDescrizione(string avaria, string tipo, string descrizione, int nc)
        {
            var vuoto = InterventoDiProva.Crea("1") with { Avaria = "", Descrizione = "" };
            var i = TestiRicorrenti.Applica(vuoto, avaria, CataloghiDiProva.Etr421522);
            Assert.Equal((avaria, tipo, descrizione, nc), (i.Avaria, i.TipoIntervento, i.Descrizione, i.Lavori[0].Sostituzioni.Count));

            var tornato = TestiRicorrenti.Applica(i, "", CataloghiDiProva.Etr421522);
            Assert.Equal(("Correttiva", "", 0), (tornato.TipoIntervento, tornato.Descrizione, tornato.Lavori[0].Sostituzioni.Count));
        }

        [Fact]
        public void Avaria_NonToccaCioCheHaScrittoIlTecnico()
        {
            var i = TestiRicorrenti.Applica(InterventoDiProva.Crea("1") with { Avaria = "", Descrizione = "scritta a mano" }, "Scadenza 6 mesi", CataloghiDiProva.Etr421522);
            Assert.Equal(("scritta a mano", "Programmata"), (i.Descrizione, i.TipoIntervento));

            i = TestiRicorrenti.Applica(i with { Avaria = "", Descrizione = "" }, "Piastra pneumatica in scadenza", CataloghiDiProva.Etr421522);
            i = i.Con(i.Lavori[0], l => l with { Sostituzioni = [l.Sostituzioni[0] with { SerialRimosso = "111" }] });
            Assert.Equal("111", TestiRicorrenti.Applica(i, "SCMT guasto a bordo", CataloghiDiProva.Etr421522).Lavori[0].Sostituzioni.Single().SerialRimosso);
        }

        /// <summary>Due ticket sulla stessa cabina: due piastre, ognuna con il suo; e a mano dopo una piastra viene l'altra.</summary>
        [Fact]
        public void Piastre_DueTicketDellaStessaCabina()
        {
            var i = InterventoDiProva.Crea("1") with { Avaria = "", Descrizione = "" };
            i = i with { Lavori = [i.Lavori[0] with { AltriTicket = ["1250099"] }] };

            var piastre = TestiRicorrenti.Applica(i, "Piastra pneumatica in scadenza di revisione", CataloghiDiProva.Etr421522).Lavori[0];
            Assert.Equal([("PIASTRA PNEUMATICA N", ""), ("PIASTRA PNEUMATICA R", "1250099")], piastre.Sostituzioni.Select(s => (s.Apparato, s.Ticket)));
            Assert.Equal(("", ""), (TestiRicorrenti.Prossimo(piastre, CataloghiDiProva.Etr421522).Apparato, TestiRicorrenti.Prossimo(piastre, CataloghiDiProva.Etr421522).Ticket));

            var una = piastre with { Sostituzioni = [piastre.Sostituzioni[0]] };
            Assert.Equal(piastre.Sostituzioni[1], TestiRicorrenti.Prossimo(una, CataloghiDiProva.Etr421522));
        }
    }
}
