using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using PersonalAutomationTool.Shell.Infrastruttura;
using PersonalAutomationTool.Sites.ImcFiorenza.Condivisi;
using PersonalAutomationTool.Sites.ImcFiorenza.Interventi;
using PersonalAutomationTool.Sites.ImcFiorenza.Pagine;
using PersonalAutomationTool.Sites.ImcFiorenza.Posta;
using Xunit;

namespace PersonalAutomationTool.Tests.Siti.ImcFiorenza.Posta
{
    /// <summary>I destinatari delle «Consegna materiale», un elenco per impianto: il file, la copia su questo PC e la scheda di Sviluppo.</summary>
    public sealed class DestinatariConsegnaTests : IDisposable
    {
        private readonly DirectoryInfo _sito = Directory.CreateTempSubdirectory("PatTests_consegna_");
        private readonly List<string> _anomalie = [];
        private readonly PostaFinta _posta = new();
        private string Esportato => Path.Combine(_sito.FullName, "esportato.json");

        public void Dispose()
        {
            try { _sito.Delete(recursive: true); } catch (IOException) { }
        }

        private static byte[] Utf8(string testo) => Encoding.UTF8.GetBytes(testo);
        private static DestinatariMail Solo(string a) => new([a], []);
        private FonteDestinatariConsegna Fonte() => new(_sito.FullName, (contesto, _) => _anomalie.Add(contesto));
        private DestinatariConsegnaViewModel Scheda(FonteDestinatariConsegna fonte) => new(fonte, _posta, nome => { Assert.Equal("destinatari_fiorenza_consegna_materiale.json", nome); return Esportato; });

        [Fact]
        public void File_UnElencoPerImpianto()
        {
            var letti = DestinatariConsegna.Leggi(Utf8("""{ "Fiorenza": { "a": ["uno@example.com", "due@example.com"], "cc": ["tre@example.com"] }, "camnago": { "a": "quattro@example.com" }, "novate": null, /* nota */ }"""));
            Assert.Equal(["uno@example.com", "due@example.com"], letti.Per(Impianti.Fiorenza).A);
            Assert.Equal(["tre@example.com"], letti.Per(Impianti.Fiorenza).Cc);
            Assert.Equal(["quattro@example.com"], letti.Per(Impianti.Camnago).A);
            Assert.Equal(letti.Scrivi(), DestinatariConsegna.Leggi(letti.Scrivi()).Scrivi());
        }

        /// <summary>Novate finché non ha destinatari suoi usa quelli di Fiorenza; Camnago no, perché il cliente è un altro.</summary>
        [Fact]
        public void Novate_ComeFiorenza_FinoAiSuoi()
        {
            var destinatari = DestinatariConsegna.Nessuno;
            Assert.False(destinatari.DaFiorenza(Impianti.Novate)); // non ce ne sono neanche a Fiorenza

            destinatari = destinatari.Con(Impianti.Fiorenza, Solo("uno@example.com"));
            Assert.Equal((true, "uno@example.com"), (destinatari.DaFiorenza(Impianti.Novate), destinatari.Per(Impianti.Novate).A.Single()));
            Assert.Equal((false, true), (destinatari.DaFiorenza(Impianti.Camnago), destinatari.Per(Impianti.Camnago).Vuoti));

            destinatari = destinatari.Con(Impianti.Novate, Solo("due@example.com"));
            Assert.Equal((false, "due@example.com"), (destinatari.DaFiorenza(Impianti.Novate), destinatari.Per(Impianti.Novate).A.Single()));
            Assert.True(destinatari.Con(Impianti.Novate, DestinatariMail.Nessuno).DaFiorenza(Impianti.Novate));
        }

        /// <summary>Il motivo finisce nel log: non deve ripetere gli indirizzi.</summary>
        [Theory]
        [InlineData("[]", "non è un oggetto JSON")]
        [InlineData("{}", "serve almeno un impianto con i suoi destinatari")]
        [InlineData("""{ "a": ["uno@example.com"] }""", "gli impianti sono fiorenza, camnago, novate: ce n'è uno con un altro nome")]
        [InlineData("""{ "camnago": ["uno@example.com"] }""", "IMC Camnago: servono gli elenchi «a» e «cc»")]
        [InlineData("""{ "fiorenza": { "a": ["uno@example.com"] }, "camnago": { "a": ["segreto"] } }""", "IMC Camnago: l'indirizzo 1 in A non è valido")]
        [InlineData("""{ "fiorenza": { "cc": ["uno@example.com"] } }""", "IMC Fiorenza: serve almeno un destinatario in A")]
        public void File_NonValido_DicePerche(string json, string motivo) =>
            Assert.Equal(motivo, Assert.Throws<InvalidDataException>(() => DestinatariConsegna.Leggi(Utf8(json))).Message);

        /// <summary>Due file diversi: cambiare chi riceve le consegne non tocca chi riceve le «DDC &amp; Report».</summary>
        [Fact]
        public void Copia_SeparataDaDdcEReport()
        {
            var ddc = new FonteDestinatari(_sito.FullName, (contesto, _) => _anomalie.Add(contesto));
            ddc.SalvaQui(Solo("ddc@example.com"));
            Fonte().SalvaQui(DestinatariConsegna.Nessuno.Con(Impianti.Camnago, Solo("camnago@example.com")));

            Assert.Equal("camnago@example.com", Fonte().Attuali.Per(Impianti.Camnago).A.Single());
            Assert.Equal("ddc@example.com", new FonteDestinatari(_sito.FullName, (_, _) => { }).Attuali.A.Single());
            Assert.Equal(["destinatari_fiorenza.json", "destinatari_fiorenza_consegna_materiale.json"],
                Directory.GetFiles(Path.Combine(_sito.FullName, FonteTabella.NomeCartellaSnapshot)).Select(f => Path.GetFileName(f)!).Order(StringComparer.Ordinal));
            Assert.Empty(_anomalie);
        }

        [Fact]
        public async Task Scheda_UnImpiantoAllaVolta_SalvaEdEsporta()
        {
            var fonte = Fonte();
            int avvisati = 0;
            var scheda = new DestinatariConsegnaViewModel(fonte, _posta, _ => Esportato) { Salvati = () => avvisati++ };
            Assert.Equal((Impianti.Tutti, Impianti.Fiorenza, true, false), (scheda.Impianti, scheda.Impianto, scheda.HaImpianti, scheda.EsportaCommand.CanExecute(null)));
            await scheda.PrendiDaUltimaMailAsync();
            Assert.Equal((true, "Nella Posta inviata non c'è nessuna mail «Consegna…» per IMC Fiorenza."), (scheda.Errore, scheda.Messaggio));

            _posta.UltimeConsegne[Impianti.Fiorenza] = new DestinatariMail(["uno@example.com", "due@example.com"], ["tre@example.com"]);
            await scheda.PrendiDaUltimaMailAsync();
            Assert.Equal($"uno@example.com{Environment.NewLine}due@example.com", scheda.A);
            scheda.Impianto = Impianti.Camnago;
            Assert.Equal(("", "", true), (scheda.A, scheda.Cc, scheda.Modificati)); // quelli di Fiorenza aspettano ancora di essere salvati
            Assert.Contains("vanno scritti a mano", scheda.NotaImpianto);
            scheda.A = "camnago@example.com";
            scheda.SalvaCommand.Execute(null);

            Assert.Equal((false, 1, ""), (scheda.Modificati, avvisati, scheda.NotaImpianto));
            Assert.Equal((2, "camnago@example.com"), (fonte.Attuali.Per(Impianti.Fiorenza).A.Count, fonte.Attuali.Per(Impianti.Camnago).A.Single()));
            scheda.EsportaCommand.Execute(null);
            Assert.Equal(fonte.Attuali.Scrivi(), File.ReadAllBytes(Esportato));

            scheda.Impianto = Impianti.Novate;
            Assert.Contains("partono da quelli di IMC Fiorenza", scheda.NotaImpianto);
            scheda.A = "sbagliato";
            scheda.SalvaCommand.Execute(null);
            Assert.Equal((true, "Non salvati: IMC Novate: l'indirizzo 1 in A non è valido.", true), (scheda.Errore, scheda.Messaggio, scheda.Modificati));

            scheda.Impianto = Impianti.Fiorenza;
            await scheda.PrendiDaUltimaMailAsync();
            Assert.Contains("c'erano già questi", scheda.Messaggio);
        }

        /// <summary>Il file per SharePoint ha gli elenchi salvati: con modifiche ancora a video darebbe a tutti quelli di prima.</summary>
        [Fact]
        public void Esporta_ConModificheNonSalvate_ChiedeDiSalvarle()
        {
            var fonte = Fonte();
            fonte.SalvaQui(DestinatariConsegna.Nessuno.Con(Impianti.Fiorenza, Solo("vecchio@example.com")));
            var scheda = Scheda(fonte);
            scheda.A = "nuovo@example.com";
            scheda.Impianto = Impianti.Camnago; // anche se quelle non salvate sono di un altro impianto

            scheda.EsportaCommand.Execute(null);
            Assert.Equal((true, "Non esportato: ci sono modifiche non salvate (IMC Fiorenza). Premi prima «Salva su questo PC»."), (scheda.Errore, scheda.Messaggio));
            Assert.False(File.Exists(Esportato));

            scheda.SalvaCommand.Execute(null);
            scheda.EsportaCommand.Execute(null);
            Assert.False(scheda.Errore);
            Assert.Equal("nuovo@example.com", DestinatariConsegna.Leggi(File.ReadAllBytes(Esportato)).Per(Impianti.Fiorenza).A.Single());
        }

        [Fact]
        public void Scheda_DaSharePoint_SolaLettura()
        {
            var fonte = Fonte();
            var scheda = Scheda(fonte);
            scheda.A = "a.mano@example.com";
            fonte.Accetta(new ContenutoLetto(Utf8("""{ "fiorenza": { "a": ["uno@example.com"] } }"""), "impronta", DateTime.UtcNow));
            fonte.Stato = new StatoFonte(OrigineDati.SharePoint, DateTime.Now, null, []);
            scheda.Rileggi();

            Assert.Equal(("uno@example.com", false, false), (scheda.A, scheda.Modificabili, scheda.Modificati));
            Assert.False(scheda.SalvaCommand.CanExecute(null) || scheda.UltimaMailCommand.CanExecute(null));
            Assert.True(scheda.EsportaCommand.CanExecute(null));
            foreach (string impianto in new[] { Impianti.Novate, Impianti.Camnago }) // qui non si possono salvare: si dice dove aggiungerli
            {
                scheda.Impianto = impianto;
                Assert.Contains("finché non si aggiungono a «destinatari_fiorenza_consegna_materiale.json» nella cartella condivisa", scheda.NotaImpianto);
            }
        }

        /// <summary>Copiati da Outlook gli indirizzi hanno davanti il nome, a volte con la virgola: resta solo l'indirizzo.</summary>
        [Theory]
        [InlineData("Rossi Mario <uno@example.com>; due@example.com", "uno@example.com", "due@example.com")]
        [InlineData("Rossi, Mario <uno@example.com>;\"Bianchi, Anna\" <due@example.com>", "uno@example.com", "due@example.com")]
        [InlineData("'uno@example.com' <UNO@example.com>\r\n<due@example.com>", "uno@example.com", "due@example.com")]
        [InlineData("uno@example.com, due@example.com uno@example.com", "uno@example.com", "due@example.com")]
        [InlineData("Magazzino; o'neil@example.com", "Magazzino", "o'neil@example.com")]
        [InlineData("Rossi Mario <uno@example.com>, due.example.com", "uno@example.com", "due.example.com")] // manca la @: resta, e lo si segnala
        [InlineData("<uno>", "<uno>")]
        [InlineData("uno@example.com<mailto:uno@example.com>; Bianchi Anna <mailto:due@example.com>", "uno@example.com", "due@example.com")] // da una mail in testo semplice
        [InlineData("MAILTO:uno@example.com", "uno@example.com")]
        public void Elenco_AncheCopiatoDaOutlook(string testo, params string[] attesi) => Assert.Equal(attesi, DestinatariMail.Elenco(testo));

        /// <summary>Anche nel file per SharePoint, che si può scrivere a mano: in Outlook «mailto:» davanti a un indirizzo non è un indirizzo.</summary>
        [Fact]
        public void Leggi_SenzaMailto() => Assert.Equal(["uno@example.com"], DestinatariMail.Leggi("""{ "a": ["mailto:uno@example.com", "uno@example.com"] }"""u8.ToArray()).A);

        /// <summary>In Sviluppo › Destinatari mail le due schede sono separate, ognuna con la sua origine.</summary>
        [Fact]
        public void Sviluppo_DueSchedeSeparate()
        {
            AmbienteWpfTest.Esegui(() =>
            {
                var fonte = Fonte();
                fonte.SalvaQui(DestinatariConsegna.Nessuno.Con(Impianti.Fiorenza, Solo("magazzino@example.com")));
                var ddc = new FonteDestinatari(_sito.FullName, (_, _) => { });
                ddc.SalvaQui(Solo("ddc@example.com"));
                var stato = new StatoDatiCondivisi(() => null, _ => true, () => new DateTime(2026, 12, 27, 15, 0, 0));
                stato.Applica(new OrigineDatiCambiata(StatoFonte.Iniziale, StatoFonte.Iniziale, LetturaInCorso: false,
                    Destinatari: new StatoFonte(OrigineDati.SharePoint, new DateTime(2026, 12, 27, 14, 30, 0), null, []),
                    Consegna: new StatoFonte(OrigineDati.MemoriaLocale, null, "manca", [], FileAssente: true)));

                var vista = new DestinatariFiorenzaView();
                vista.OrigineDati.DataContext = stato;
                vista.Mostra(new DestinatariFiorenzaViewModel(ddc, _posta, _ => null), Scheda(fonte));
                vista.Measure(new Size(1000, 1400));
                vista.Arrange(new Rect(0, 0, 1000, 1400));
                vista.UpdateLayout();

                Assert.Equal(("ddc@example.com", "Destinatari: SharePoint (aggiornato 14:30)", Visibility.Collapsed),
                    (vista.SchedaDestinatari.TxtA.Text, vista.SchedaDestinatari.TxtOrigine.Text, vista.SchedaDestinatari.LstImpianti.Visibility));
                Assert.Equal(("magazzino@example.com", "Destinatari: Memoria locale (su SharePoint non c'è ancora il file)", 3),
                    (vista.SchedaConsegna.TxtA.Text, vista.SchedaConsegna.TxtOrigine.Text, vista.SchedaConsegna.LstImpianti.Items.Count));
                Assert.Same(stato.RicaricaCommand, vista.SchedaConsegna.BtnRicarica.Command);

                vista.Mostra(null, null);
                Assert.Equal(Visibility.Collapsed, vista.SchedaConsegna.Visibility);
            });
        }

        [Fact]
        public void Outlook_CercaSoloLeConsegneDellImpianto()
        {
            const string Oggetto = "\"urn:schemas:httpmail:subject\"";
            Assert.Equal($"{Oggetto} LIKE 'Consegna%' AND NOT ({Oggetto} LIKE '%Camnago%') AND NOT ({Oggetto} LIKE '%Novate%')", Outlook.FiltroConsegna(Impianti.Fiorenza));
            Assert.Equal($"{Oggetto} LIKE 'Consegna%' AND {Oggetto} LIKE '%Camnago%'", Outlook.FiltroConsegna(Impianti.Camnago));
        }
    }
}
