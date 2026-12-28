using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using PersonalAutomationTool.Sites.ImcFiorenza.Componenti;
using PersonalAutomationTool.Sites.ImcFiorenza.Condivisi;
using PersonalAutomationTool.Sites.ImcFiorenza.Consegne;
using PersonalAutomationTool.Sites.ImcFiorenza.Interventi;
using PersonalAutomationTool.Sites.ImcFiorenza.Pagine;
using PersonalAutomationTool.Sites.ImcFiorenza.Posta;
using PersonalAutomationTool.Tests.Siti.ImcFiorenza.Componenti;
using PersonalAutomationTool.Tests.Siti.ImcFiorenza.Interventi;
using PersonalAutomationTool.Tests.Siti.ImcFiorenza.Posta;
using Xunit;

namespace PersonalAutomationTool.Tests.Siti.ImcFiorenza.Consegne
{
    /// <summary>La mail «Consegna materiale»: testi, pezzi, destinatari e bozza. Outlook, appunti e finestre di Windows sono finti: non parte mai una mail vera.</summary>
    public sealed class ConsegnaMaterialeTests : IDisposable
    {
        private readonly DirectoryInfo _sito = Directory.CreateTempSubdirectory("PatTests_materiale_");
        private readonly PostaFinta _posta = new();
        private readonly CantiereDiProva _cantiere = new();
        private readonly List<string> _anomalie = [], _operazioni = [];
        private readonly List<(string Testo, string? Html)> _copiati = [];
        private DateTime _adesso = new(2026, 12, 27, 15, 0, 0);
        private IReadOnlyList<string> _scelti = [];
        private bool _appuntiOccupati;

        public void Dispose()
        {
            _cantiere.Dispose();
            try { _sito.Delete(recursive: true); } catch (IOException) { }
        }

        private void Anomalia(string contesto, Exception? errore) => _anomalie.Add(contesto);

        private static readonly MaterialeConsegnato Scheda = new("SCHEDA ALFA", Pn: "AL.100", Sn: "2201", Note: "In blocco.");

        private static ConsegnaMateriale Consegna(TipoConsegna tipo, string impianto, FormatoConsegna formato, params MaterialeConsegnato[] materiali) =>
            new(tipo, impianto, new DateTime(2026, 12, 27), TestiConsegna.Predefiniti(tipo, impianto), formato, materiali, string.Empty);

        private string Testo(ConsegnaMateriale consegna) => ComposizioneConsegna.Testo(ComposizioneConsegna.Corpo(consegna, _adesso)).ReplaceLineEndings("\n");

        // ------------------------------------------------------------------ I testi

        /// <summary>La forma delle mail del cantiere: saluto, posto, un pezzo sotto l'altro, saluti.</summary>
        [Fact]
        public void Elenco_ComeLeMailDelCantiere()
        {
            Assert.Equal(
                "Buongiorno,\n\ncon la presente si comunica che il seguente materiale è stato posizionato in data odierna al binario 1 sullo scaffale “Materiale Guasto”.\n\n" +
                "SCHEDA ALFA – PN: AL.100, SN: 2201\nGuasto: In blocco.\nTreno: 522-000\nTicket: 1250031\n\nn° 2 MODULO BETA – SN: 11, 12\n\nSaluti",
                Testo(Consegna(TipoConsegna.Guasto, Impianti.Fiorenza, FormatoConsegna.Elenco, Scheda with { Treno = " 522-000 ", Ticket = "SR1250031" }, new(""), new("MODULO BETA", 2, Sn: "11, 12"))));
        }

        public static TheoryData<TipoConsegna, string, string, string> Casi() => new()
        {
            { TipoConsegna.Guasto, Impianti.Fiorenza, "Consegna materiale guasto", "in data odierna al binario 1 sullo scaffale “Materiale Guasto”." },
            { TipoConsegna.GuastoDaMagazzino, Impianti.Fiorenza, "Consegna materiale guasto da magazzino", "sullo scaffale “Materiale Guasto” per guasto da magazzino." },
            { TipoConsegna.DaReintegrare, Impianti.Fiorenza, "Consegna materiale da reintegrare", "al binario 1 sullo scaffale “Materiale da reintegrare”." },
            { TipoConsegna.Misto, Impianti.Fiorenza, "Consegna per invio in riparazione e reintegro in magazzino", "al binario 1, nell’apposito scaffale." },
            { TipoConsegna.PiastraPneumatica, Impianti.Fiorenza, "Consegna piastra pneumatica", "in data odierna al binario 3 Rho." },
            { TipoConsegna.Guasto, Impianti.Camnago, "Consegna materiale guasto - IMC Camnago", "in data odierna presso IMC Camnago." },
            { TipoConsegna.GuastoDaMagazzino, Impianti.Camnago, "Consegna materiale guasto da magazzino - IMC Camnago", "presso IMC Camnago per guasto da magazzino." },
            { TipoConsegna.DaReintegrare, Impianti.Novate, "Consegna materiale da reintegrare - IMC Novate", "presso IMC Novate." },
            { TipoConsegna.Misto, Impianti.Novate, "Consegna per invio in riparazione e reintegro in magazzino - IMC Novate", "presso IMC Novate." },
            { TipoConsegna.PiastraPneumatica, Impianti.Camnago, "Consegna piastra pneumatica - IMC Camnago", "presso IMC Camnago." },
        };

        /// <summary>Ogni tipo e impianto, con un pezzo e con più pezzi, in elenco e in tabella: oggetto, frase, tutti i pezzi, nessun segnaposto rimasto.</summary>
        [Theory]
        [MemberData(nameof(Casi))]
        public void Componi_OgniTipoEImpianto(TipoConsegna tipo, string impianto, string oggetto, string frase)
        {
            var destinatari = new DestinatariMail(["uno@example.com"], ["due@example.com"]);
            var altra = new MaterialeConsegnato("MODULO BETA", Pn: "BE.200", Sn: "77");
            foreach (var formato in Enum.GetValues<FormatoConsegna>())
                foreach (var materiali in new[] { new[] { Scheda }, [Scheda, altra] })
                {
                    var consegna = Consegna(tipo, impianto, formato, materiali);
                    var bozza = ComposizioneConsegna.Componi(consegna, destinatari, ["C:/prova/nc.pdf"], _adesso);
                    Assert.Equal((oggetto, destinatari, string.Empty, "C:/prova/nc.pdf"), (bozza.Oggetto, bozza.Destinatari, bozza.Coda, bozza.Allegati.Single()));
                    string testo = Testo(consegna);
                    Assert.Contains(frase, testo);
                    Assert.All(materiali, m => Assert.True(testo.Contains(m.Nome) && testo.Contains(m.Pn) && testo.Contains(m.Sn) && bozza.Corpo.Contains(m.Sn)));
                    Assert.DoesNotContain("{", testo + bozza.Corpo);
                    Assert.Equal(formato == FormatoConsegna.Tabella, bozza.Corpo.Contains("<table"));
                }
        }

        [Fact]
        public void Tabella_SoloLeColonneCheServono()
        {
            TabellaMail Tabella(TipoConsegna tipo, params MaterialeConsegnato[] materiali) =>
                ComposizioneConsegna.Corpo(Consegna(tipo, Impianti.Fiorenza, FormatoConsegna.Tabella, materiali), _adesso).OfType<TabellaMail>().Single();

            var guasti = Tabella(TipoConsegna.Guasto, Scheda with { Treno = "522-000", Ticket = "1" }, new("MODULO BETA", 3));
            Assert.Equal(["OGGETTO", "Q.TÀ", "SN", "PN", "GUASTO", "TRENO", "TICKET"], guasti.Colonne);
            Assert.Equal(["SCHEDA ALFA", "1", "2201", "AL.100", "In blocco.", "522-000", "1"], guasti.Righe[0]);
            Assert.Equal(["MODULO BETA", "3", "", "", "", "", ""], guasti.Righe[1]);

            Assert.Equal(["OGGETTO", "SN", "PN"], Tabella(TipoConsegna.DaReintegrare, Scheda with { Note = "" }).Colonne);
            Assert.Equal("NOTE", Tabella(TipoConsegna.DaReintegrare, Scheda).Colonne[^1]);
            Assert.Equal(("TICKET", "GUASTO DA MAGAZZINO"), (Tabella(TipoConsegna.GuastoDaMagazzino, Scheda).Colonne[^1], Tabella(TipoConsegna.GuastoDaMagazzino, Scheda).Righe[0][^1]));
        }

        /// <summary>Una sezione per stato, nell'ordine del cantiere; quelle vuote non ci sono.</summary>
        [Fact]
        public void Misto_UnaSezionePerStato()
        {
            string testo = Testo(Consegna(TipoConsegna.Misto, Impianti.Fiorenza, FormatoConsegna.Elenco, new("QUARTO", Stato: StatoMateriale.NonUtilizzato), new("SECONDO", Note: "nuovo", Stato: StatoMateriale.DaReintegrare),
                new MaterialeConsegnato("PRIMO", Note: "spento")));
            string[] ordine = ["RIPARAZIONE:", "PRIMO", "Guasto: spento", "REINTEGRO:", "SECONDO", "Note: nuovo", "RICONSEGNA (materiale non utilizzato):", "QUARTO"];
            Assert.Equal(ordine, ordine.OrderBy(t => testo.IndexOf(t, StringComparison.Ordinal)));
            Assert.DoesNotContain("GUASTO DA MAGAZZINO", testo);
        }

        [Theory]
        [InlineData("2026-12-27", "in data odierna")]
        [InlineData("2026-12-05", "in data 05/12/2026")]
        [InlineData("2027-01-03", "in data 03/01/2027")]
        public void Data_OggiOGiornoPerEsteso(string data, string attesa)
        {
            var consegna = Consegna(TipoConsegna.Guasto, Impianti.Fiorenza, FormatoConsegna.Elenco, Scheda) with { Data = DateTime.Parse(data, System.Globalization.CultureInfo.InvariantCulture) };
            Assert.Contains($"posizionato {attesa} al binario 1", Testo(consegna));
            Assert.Equal($"Ritiro {attesa}", ComposizioneConsegna.Oggetto(consegna with { Testi = consegna.Testi with { Oggetto = " Ritiro {DATA}\r\n" } }, _adesso));
            Assert.Equal(data.StartsWith("2027", StringComparison.Ordinal), ComposizioneConsegna.Avvisi(consegna, _adesso).Any(a => a.Contains("nel futuro")));
        }

        [Fact]
        public void Html_SicuroENoteSuPiuRighe()
        {
            _adesso = _adesso.Date.AddHours(20);
            var consegna = Consegna(TipoConsegna.Guasto, Impianti.Fiorenza, FormatoConsegna.Elenco, Scheda with { Note = "<b>&" }) with { Note = "Prima\r\nSeconda\vTerza", Testi = new("X", "Eccolo {posto}.", " ", "") };
            string html = ComposizioneConsegna.Html(ComposizioneConsegna.Corpo(consegna, _adesso));
            Assert.StartsWith("<p class=MsoNormal>Buonasera,</p><p class=MsoNormal>&nbsp;</p><p class=MsoNormal>Eccolo.</p>", html);
            Assert.Contains("Guasto: &lt;b&gt;&amp;</p>", html);
            Assert.EndsWith("<p class=MsoNormal>Prima</p><p class=MsoNormal>Seconda</p><p class=MsoNormal>Terza</p>", html);
        }

        [Fact]
        public void Avvisi_CioCheNelleMailCeSempre()
        {
            IReadOnlyList<string> Avvisi(TipoConsegna tipo, params MaterialeConsegnato[] materiali) => ComposizioneConsegna.Avvisi(Consegna(tipo, Impianti.Fiorenza, FormatoConsegna.Elenco, materiali), _adesso);
            Assert.Equal(["Non c'è ancora nessun materiale"], Avvisi(TipoConsegna.Guasto, new MaterialeConsegnato("")));
            Assert.Equal(["SCHEDA ALFA: manca il ticket", "Materiale 2: manca il nome e il S/N e il ticket"], Avvisi(TipoConsegna.Guasto, Scheda, new("", Pn: "X")));
            Assert.Empty(Avvisi(TipoConsegna.GuastoDaMagazzino, Scheda)); // un guasto da magazzino non ha un ticket
            Assert.Equal(["Il S/N 2201 compare 2 volte"], Avvisi(TipoConsegna.DaReintegrare, Scheda, Scheda));
        }

        /// <summary>Gli indici sono in byte UTF-8, non in caratteri.</summary>
        [Fact]
        public void Appunti_HtmlConGliIndiciGiusti()
        {
            const string Frammento = "<p>È “guasto”</p>";
            byte[] byteTotali = Encoding.UTF8.GetBytes(AppuntiHtml.Prepara(Frammento));
            string testo = Encoding.UTF8.GetString(byteTotali);
            int Indice(string nome) => int.Parse(testo.Split('\n').Single(r => r.StartsWith(nome + ":", StringComparison.Ordinal))[(nome.Length + 1)..], System.Globalization.CultureInfo.InvariantCulture);
            Assert.Equal(Frammento, Encoding.UTF8.GetString(byteTotali[Indice("StartFragment")..Indice("EndFragment")]));
            Assert.StartsWith("<html>", Encoding.UTF8.GetString(byteTotali[Indice("StartHTML")..]));
            Assert.Equal(byteTotali.Length, Indice("EndHTML"));
        }

        // ------------------------------------------------------------------ La pagina

        private FonteDestinatariConsegna ConDestinatari()
        {
            var fonte = new FonteDestinatariConsegna(_sito.FullName, Anomalia);
            fonte.SalvaQui(DestinatariConsegna.Nessuno.Con(Impianti.Fiorenza, new DestinatariMail(["uno@example.com", "due@example.com"], ["tre@example.com"])).Con(Impianti.Camnago, new DestinatariMail(["camnago@example.com"], [])));
            return fonte;
        }

        private ConsegnaMaterialeViewModel Pagina(FonteDestinatariConsegna? fonte = null) =>
            new(new ArchivioConsegna(_sito.FullName, Anomalia), Nc, fonte ?? ConDestinatari(), CataloghiDiProva.Di, _posta, () => _adesso, operazione => { _operazioni.Add(operazione); return new Fine(); }, Anomalia,
                new DialoghiConsegna(() => _scelti, (testo, html) =>
                {
                    if (_appuntiOccupati) throw new ExternalException("occupati");
                    _copiati.Add((testo, html));
                }));

        private PezziDaNc Nc => new(_cantiere.Archivio, _cantiere.Work, _cantiere.Profilo);

        private sealed class Fine : IDisposable
        {
            public void Dispose() { }
        }

        /// <summary>Dal menu «Riprendi»; se non si dice quale, la prima.</summary>
        private static void Riprendi(ConsegnaMaterialeViewModel vm, string? nome = null) => vm.RiprendiCommand.Execute(vm.DaRiprendere.First(d => nome is null || d.Nome == nome));

        private static IEnumerable<string> Nomi(ConsegnaMaterialeViewModel vm) => vm.DaRiprendere.Select(d => d.Nome);

        private static Opzione<T> Scelta<T>(IEnumerable<Opzione<T>> opzioni, T valore) => opzioni.Single(o => Equals(o.Valore, valore));

        [Fact]
        public void Pagina_ProntaSubito_ESegueCioCheSiScrive()
        {
            AmbienteWpfTest.Esegui(() =>
            {
                var vm = Pagina();
                Assert.Equal((TipoConsegna.Guasto, Impianti.Fiorenza, _adesso.Date, 1), (vm.Tipo.Valore, vm.Impianto, vm.Data, vm.Righe.Count));
                Assert.Equal(("Consegna materiale guasto", true), (vm.Anteprima.Oggetto, vm.SenzaPezzi));

                vm.Righe[0].Nome = "SCHEDA ALFA";
                vm.Righe[0].Sn = "2201";
                vm.Righe[0].Quantita = "2";
                Assert.Contains(vm.Anteprima.Corpo, b => b is RigaMail { Testo: "n° 2 SCHEDA ALFA – SN: 2201" });
                foreach (string scritta in new[] { "3 pz", " 3", "x3" })
                {
                    vm.Righe[0].Quantita = scritta;
                    Assert.Equal(3, vm.Righe[0].Dati.Quantita);
                }
                Assert.DoesNotContain(vm.Anteprima.Avvisi, a => a.Contains("quantità"));
                foreach (string scritta in new[] { "zero", "0", "2 o 3" })
                {
                    vm.Righe[0].Quantita = scritta;
                    Assert.Equal(1, vm.Righe[0].Dati.Quantita);
                    Assert.Contains($"SCHEDA ALFA: quantità «{scritta}» non riconosciuta, nella mail vale 1", vm.Anteprima.Avvisi);
                }
                vm.Righe[0].Quantita = "";
                Assert.DoesNotContain(vm.Anteprima.Avvisi, a => a.Contains("quantità"));
                vm.AggiungiCommand.Execute(null);
                Assert.Equal("Materiale 2", vm.Righe[1].Titolo);

                vm.Tipo = Scelta(vm.Tipi, TipoConsegna.Misto);
                Assert.True(vm.Righe.All(r => r.MostraStato && r.Stato == StatoMateriale.Guasto));
                vm.Righe[1].Stato = StatoMateriale.DaReintegrare;
                Assert.Equal(("Guasto riscontrato", "Note"), (vm.Righe[0].EtichettaNote, vm.Righe[1].EtichettaNote));
                vm.Tipo = Scelta(vm.Tipi, TipoConsegna.DaReintegrare);
                Assert.Equal(("Note", false), (vm.Righe[0].EtichettaNote, vm.Righe[0].MostraStato));
                vm.Tipo = Scelta(vm.Tipi, TipoConsegna.Misto);
                Assert.Equal([StatoMateriale.Guasto, StatoMateriale.DaReintegrare], vm.Righe.Select(r => r.Stato)); // gli stati già scelti restano

                vm.TogliCommand.Execute(vm.Righe[1]);
                vm.TogliCommand.Execute(vm.Righe[0]);
                Assert.True(vm.Righe.Single().Dati.Vuoto); // una riga da scrivere c'è sempre

                vm.Data = new DateTime(2026, 12, 5);
                Assert.Contains(vm.Anteprima.Corpo.OfType<RigaMail>(), r => r.Testo.Contains("in data 05/12/2026"));
                vm.Data = null;
                Assert.Equal(_adesso.Date, vm.Data);
            });
        }

        /// <summary>Uno stato che nessuno ha scelto segue il tipo di consegna: un pezzo buono non finisce fra i guasti. Quelli scelti restano.</summary>
        [Fact]
        public void Mista_GliStatiPartonoDalTipoDiPrima()
        {
            AmbienteWpfTest.Esegui(() =>
            {
                var vm = Pagina();
                vm.Tipo = Scelta(vm.Tipi, TipoConsegna.DaReintegrare); // la prima riga era nata «Guasto»
                vm.Righe[0].Nome = "SCHEDA ALFA";
                vm.AggiungiCommand.Execute(null);
                vm.Righe[1].Nome = "MODULO BETA";
                vm.Tipo = Scelta(vm.Tipi, TipoConsegna.Misto);
                Assert.All(vm.Righe, r => Assert.Equal(StatoMateriale.DaReintegrare, r.Stato));
                Assert.DoesNotContain(vm.Anteprima.Corpo, b => b is RigaMail { Testo: "RIPARAZIONE:" });

                foreach (var riga in vm.Righe) riga.Stato = StatoMateriale.NonUtilizzato;
                vm.Tipo = Scelta(vm.Tipi, TipoConsegna.Guasto);
                vm.Conserva();
                vm.Tipo = Scelta(vm.Tipi, TipoConsegna.Misto);
                Assert.All(vm.Righe, r => Assert.Equal(StatoMateriale.NonUtilizzato, r.Stato));
                vm.Conserva();

                vm = Pagina();
                vm.Tipo = Scelta(vm.Tipi, TipoConsegna.Guasto);
                vm.Tipo = Scelta(vm.Tipi, TipoConsegna.Misto);
                Assert.All(vm.Righe, r => Assert.Equal(StatoMateriale.NonUtilizzato, r.Stato)); // anche riaprendo
            });
        }

        /// <summary>La mail dice sempre il giorno che si vede: da quando si scrive non cambia da solo, e se non è più oggi lo si avvisa.</summary>
        [Fact]
        public void Data_ACavalloDellaMezzanotte()
        {
            AmbienteWpfTest.Esegui(() =>
            {
                const string Avviso = "La data è rimasta al 27/12/2026, quando hai cominciato a scrivere: controllala";
                static string Frase(ConsegnaMaterialeViewModel vm) => vm.Anteprima.Corpo.OfType<RigaMail>().Single(r => r.Testo.Contains("con la presente")).Testo;
                _adesso = new DateTime(2026, 12, 26, 23, 40, 0);
                var vm = Pagina();
                var vista = new ConsegnaMaterialeView { DataContext = vm };
                Disponi(vista, 1300);
                _adesso = _adesso.AddHours(1); // la pagina era rimasta aperta, vuota
                vm.Righe[0].Nome = "SCHEDA ALFA";
                Assert.Equal((new DateTime(2026, 12, 27), new DateTime(2026, 12, 27)), (vm.Data, vista.DataConsegna.SelectedDate));
                Assert.Contains("in data odierna", Frase(vm));

                _adesso = new DateTime(2026, 12, 28, 0, 10, 0);
                Attendi(vm.ApriAsync());
                Assert.Contains("in data 27/12/2026", _posta.Aperte.Single().Corpo);
                Assert.Equal((new DateTime(2026, 12, 28), Avviso), (vista.DataConsegna.SelectedDate, vm.Esiti[1].Testo)); // la prossima è di oggi
                vm.NonInviataCommand.Execute(null);
                Assert.Equal(new DateTime(2026, 12, 27), vista.DataConsegna.SelectedDate);
                vm.CopiaTestoCommand.Execute(null);
                Assert.Contains("in data 27/12/2026", _copiati[^1].Testo);

                vm.Note = "Ancora una cosa";
                vm.Aggiorna(); // si torna sulla pagina
                Assert.Equal((new DateTime(2026, 12, 27), Avviso), (vm.Data, vm.Anteprima.Avvisi[0]));
                vm.Conserva();
                vm = Pagina(); // o si riapre il programma
                Assert.Equal((new DateTime(2026, 12, 27), Avviso), (vm.Data, vm.Anteprima.Avvisi[0]));
                Assert.Contains("in data 27/12/2026", Frase(vm));
                vm.AzzeraCommand.Execute(null);
                Riprendi(vm);
                Assert.Equal((new DateTime(2026, 12, 27), Avviso), (vm.Data, vm.Anteprima.Avvisi[0]));

                vista.DataContext = vm;
                vista.DataConsegna.SelectedDate = new DateTime(2026, 12, 28);
                Assert.Contains("in data odierna", Frase(vm));
                Assert.DoesNotContain(Avviso, vm.Anteprima.Avvisi);
                vm.AzzeraCommand.Execute(null);
                _adesso = _adesso.AddDays(1);
                vm.Aggiorna();
                Assert.Equal(new DateTime(2026, 12, 29), vista.DataConsegna.SelectedDate); // vuota: è oggi
                vista.DataContext = null;
            });
        }

        /// <summary>Scritta prima di mezzanotte e lasciata lì: riaprendo il programma il giorno è quello di allora, e lo si avvisa.</summary>
        [Fact]
        public void Data_DiUnaConsegnaRipresaIlGiornoDopo()
        {
            AmbienteWpfTest.Esegui(() =>
            {
                var vm = Pagina();
                vm.Righe[0].Nome = "SCHEDA ALFA";
                vm.Conserva();
                _adesso = _adesso.AddDays(1);
                vm = Pagina();
                Assert.Equal((new DateTime(2026, 12, 27), true), (vm.Data, vm.Anteprima.Avvisi[0].StartsWith("La data è rimasta al 27/12/2026", StringComparison.Ordinal)));
                vm.AzzeraCommand.Execute(null);
                Riprendi(vm);
                Assert.Equal(new DateTime(2026, 12, 27), vm.Data); // è la stessa consegna
            });
        }

        /// <summary>I due cataloghi non si mescolano, e ciò che non c'è si scrive a mano.</summary>
        [Fact]
        public void Catalogo_FiltratoPerTreno_EScritturaLibera()
        {
            AmbienteWpfTest.Esegui(() =>
            {
                var vm = Pagina();
                List<(string, bool)> aggiunte = [];
                vm.Aggiunta += (riga, catalogo) => aggiunte.Add((riga.Nome, catalogo));

                vm.Catalogo.Nome = "ALFA";
                Assert.True(vm.Catalogo.Conferma());
                Assert.Equal((CataloghiDiProva.Solo421522, "AL.100", 1), (vm.Righe[0].Nome, vm.Righe[0].Pn, vm.Righe.Count)); // riempie la riga vuota
                Assert.Equal(("", "", false), (vm.Catalogo.Nome, vm.Catalogo.Pn, vm.Catalogo.HaErrore));

                vm.Famiglia = Scelta(vm.FamiglieTreni, FamigliaTreni.Etr521);
                vm.Catalogo.Nome = "ALFA";
                Assert.True(vm.Catalogo.SenzaRisultati);
                vm.Catalogo.Annulla();
                vm.Catalogo.Pn = "BE.200";
                Assert.True(vm.Catalogo.Conferma());
                Assert.Equal((CataloghiDiProva.Solo521, "BE.200", 2), (vm.Righe[1].Nome, vm.Righe[1].Pn, vm.Righe.Count));

                vm.Catalogo.Scegli(CataloghiDiProva.Etr521.Voci.First(v => v.Speciale));
                Assert.True(vm.Catalogo.HaErrore);
                Assert.Equal(2, vm.Righe.Count);

                vm.AggiungiCommand.Execute(null);
                vm.Righe[2].Nome = "Un pezzo che non è nel catalogo";
                Assert.Contains(vm.Anteprima.Corpo.OfType<RigaMail>(), r => r.Testo == "Un pezzo che non è nel catalogo");
                Assert.Equal([(CataloghiDiProva.Solo421522, true), (CataloghiDiProva.Solo521, true), ("", false)], aggiunte);
            });
        }

        /// <summary>Passando all'altro catalogo mentre si cerca, lo stesso testo si cerca lì; un errore sul catalogo di prima non resta.</summary>
        [Fact]
        public void Catalogo_CambiatoDuranteLaRicerca()
        {
            AmbienteWpfTest.Esegui(() =>
            {
                var vm = Pagina();
                vm.Catalogo.Nome = "BETA";
                Assert.True(vm.Catalogo.SenzaRisultati);
                vm.Famiglia = Scelta(vm.FamiglieTreni, FamigliaTreni.Etr521);
                Assert.Equal(("BETA", false, true), (vm.Catalogo.Nome, vm.Catalogo.SenzaRisultati, vm.Righe.Single().Dati.Vuoto));
                vm.Catalogo.Annulla();

                vm.Catalogo.Nome = "niente del genere";
                vm.Catalogo.Lasciato();
                Assert.True(vm.Catalogo.HaErrore);
                vm.Famiglia = Scelta(vm.FamiglieTreni, FamigliaTreni.Etr421522);
                Assert.False(vm.Catalogo.HaErrore);
            });
        }

        /// <summary>I destinatari sono quelli dell'impianto e sulla pagina non si vedono mai: ci vanno solo gli avvisi, e nella bozza ci sono.</summary>
        [Fact]
        public void Destinatari_DallElenco_MaiSullaPagina()
        {
            AmbienteWpfTest.Esegui(() =>
            {
                var fonte = ConDestinatari();
                var vm = Pagina(fonte);
                var vista = new ConsegnaMaterialeView { DataContext = vm };
                string[] Apri(string impianto)
                {
                    vm.Impianto = impianto;
                    vm.Righe[0].Nome = "SCHEDA ALFA";
                    Disponi(vista, 1300);
                    Assert.DoesNotContain(Scritte(vista), s => s.Contains('@'));
                    Attendi(vm.ApriAsync());
                    Disponi(vista, 1300);
                    Assert.DoesNotContain(Scritte(vista), s => s.Contains('@'));
                    return [.. _posta.Aperte[^1].Destinatari.A, "/", .. _posta.Aperte[^1].Destinatari.Cc];
                }

                Assert.Equal(["uno@example.com", "due@example.com", "/", "tre@example.com"], Apri(Impianti.Fiorenza));
                Assert.Equal(["camnago@example.com", "/"], Apri(Impianti.Camnago));

                // Novate usa quelli di Fiorenza finché non ne ha di suoi, e lo dice; con il file su SharePoint dice dove aggiungerli.
                vm.Impianto = Impianti.Novate;
                Assert.Contains("la mail va a quelli di IMC Fiorenza", vm.AvvisoImpianto);
                Assert.Contains("Sviluppo › Destinatari mail", vm.AvvisoImpianto);
                Assert.Equal("IMC Novate usa i destinatari di IMC Fiorenza: controllali", vm.Anteprima.Avvisi[0]);
                Assert.Equal(["uno@example.com", "due@example.com", "/", "tre@example.com"], Apri(Impianti.Novate));
                Assert.Equal([TonoEsito.Fatto, TonoEsito.Avviso], vm.Esiti.Select(e => e.Tono));
                fonte.Stato = new StatoFonte(OrigineDati.SharePoint, _adesso, null, []);
                vm.Impianto = Impianti.Novate;
                Assert.Contains("«destinatari_fiorenza_consegna_materiale.json» nella cartella condivisa", vm.AvvisoImpianto);

                // Cambiano in Sviluppo o su SharePoint: vale da subito.
                fonte.SalvaQui(fonte.Attuali.Con(Impianti.Novate, new DestinatariMail(["novate@example.com"], [])));
                vm.Aggiorna();
                Assert.False(vm.HaAvvisoImpianto);
                Assert.Equal(["novate@example.com", "/"], Apri(Impianti.Novate));
                vista.DataContext = null;
            });
        }

        [Fact]
        public void Testi_PerUnaMail_OPerSempre()
        {
            AmbienteWpfTest.Esegui(() =>
            {
                var vm = Pagina();
                vm.Posto = "al binario 9"; // è di questa consegna: non c'è nulla da salvare per sempre
                Assert.False(vm.TestiCambiati);
                vm.Oggetto = "Ritiro schede";
                vm.Chiusura = "Cordiali saluti";
                Assert.Equal(("Ritiro schede", true, false), (vm.Anteprima.Oggetto, vm.TestiCambiati, vm.TestiPersonali));
                vm.Tipo = Scelta(vm.Tipi, TipoConsegna.DaReintegrare);
                Assert.Equal(("Consegna materiale da reintegrare", false), (vm.Oggetto, vm.TestiCambiati));
                vm.Tipo = Scelta(vm.Tipi, TipoConsegna.Guasto);
                Assert.Equal("Ritiro schede", vm.Oggetto);

                vm.SalvaTestiCommand.Execute(null);
                Assert.Equal((false, true, TonoEsito.Fatto, "al binario 9"), (vm.TestiCambiati, vm.TestiPersonali, vm.Esiti.Single().Tono, vm.Posto));
                vm.Formato = Scelta(vm.Formati, FormatoConsegna.Tabella);

                var riaperta = Pagina();
                Assert.Equal(("Ritiro schede", "Cordiali saluti", FormatoConsegna.Tabella), (riaperta.Oggetto, riaperta.Chiusura, riaperta.Formato.Valore));
                Assert.Equal(TestiConsegna.Predefiniti(TipoConsegna.Guasto, Impianti.Fiorenza).Posto, riaperta.Posto);
                riaperta.PostoCommand.Execute(riaperta.PostiPronti[^1]);
                riaperta.Oggetto = "Un altro";
                Assert.Equal(("al binario 6", true), (riaperta.Posto, riaperta.TestiCambiati));
                riaperta.AnnullaTestiCommand.Execute(null);
                Assert.Equal(("Ritiro schede", "al binario 6", false), (riaperta.Oggetto, riaperta.Posto, riaperta.TestiCambiati));
                riaperta.TestiOriginaliCommand.Execute(null);
                Assert.Equal(("Consegna materiale guasto", false), (riaperta.Oggetto, riaperta.TestiPersonali));
                Assert.Equal("Consegna materiale guasto", Pagina().Oggetto);
            });
        }

        [Fact]
        public void Apri_LaBozzaInOutlook_ConGliAllegati()
        {
            AmbienteWpfTest.Esegui(() =>
            {
                string nc = Path.Combine(_sito.FullName, "NC prova.pdf");
                File.WriteAllText(nc, "nc");
                _scelti = [nc, nc.ToUpperInvariant()];
                var vm = Pagina();
                vm.Righe[0].Nome = "SCHEDA ALFA";
                vm.AllegaCommand.Execute(null);
                Assert.Equal((true, "NC prova.pdf"), (vm.HaAllegati, vm.Allegati.Single().Nome)); // lo stesso file non si ripete
                vm.Allega([_sito.FullName]);
                Assert.Equal((true, 1), (vm.HaAvvisoAllegati, vm.Allegati.Count)); // una cartella non si allega
                Assert.Contains("è una cartella", vm.AvvisoAllegati);
                vm.AllegaCommand.Execute(null);
                Assert.False(vm.HaAvvisoAllegati);

                Attendi(vm.ApriAsync());
                var bozza = Assert.Single(_posta.Aperte);
                Assert.Equal(("Consegna materiale guasto", 2, "tre@example.com", nc), (bozza.Oggetto, bozza.Destinatari.A.Count, bozza.Destinatari.Cc.Single(), bozza.Allegati.Single()));
                Assert.Contains("SCHEDA ALFA", bozza.Corpo);
                Assert.Equal((TonoEsito.Fatto, "Bozza aperta in Outlook: controllala e inviala tu"), (vm.Esiti.Single().Tono, vm.Esiti.Single().Testo));
                Assert.Equal(["preparazione della consegna materiale"], _operazioni);
                Assert.False(vm.InCorso);

                // Non inviata: torna com'era. L'allegato nel frattempo è sparito: si dice quale, e la bozza non si apre senza.
                Assert.True(vm.HaAperta && vm.Righe.Single().Dati.Vuoto);
                vm.NonInviataCommand.Execute(null);
                Assert.Equal((false, "SCHEDA ALFA", nc), (vm.HaAperta, vm.Righe.Single().Nome, vm.Allegati.Single().Percorso));
                File.Delete(nc);
                Attendi(vm.ApriAsync());
                Assert.Single(_posta.Aperte);
                Assert.Equal(TonoEsito.Errore, vm.Esiti.Single().Tono);
                Assert.Contains("«NC prova.pdf» non c'è più", vm.Esiti.Single().Testo);
                vm.TogliAllegatoCommand.Execute(vm.Allegati[0]);
                Attendi(vm.ApriAsync());
                Assert.Empty(_posta.Aperte[1].Allegati);
            });
        }

        [Fact]
        public void Apri_SenzaDestinatari_ESenzaOutlook()
        {
            AmbienteWpfTest.Esegui(() =>
            {
                var vm = Pagina(new FonteDestinatariConsegna(_sito.FullName, Anomalia));
                vm.Righe[0].Nome = "SCHEDA ALFA";
                Assert.Equal("Nessun destinatario per IMC Fiorenza", vm.Anteprima.Avvisi[0]);
                Assert.StartsWith("IMC Fiorenza non ha ancora destinatari: si salvano in Sviluppo", vm.AvvisoImpianto);
                Attendi(vm.ApriAsync());
                Assert.True(Assert.Single(_posta.Aperte).Destinatari.Vuoti);
                Assert.Equal([TonoEsito.Fatto, TonoEsito.Avviso], vm.Esiti.Select(e => e.Tono));

                _posta.Errore = "Outlook non c'è";
                vm.Righe[0].Nome = "SCHEDA ALFA";
                Attendi(vm.ApriAsync());
                Assert.Equal(("SCHEDA ALFA", false), (vm.Righe[0].Nome, vm.HaAperta)); // la bozza non c'è: la consegna resta da fare
                Assert.Equal([(TonoEsito.Errore, "Outlook non c'è"), (TonoEsito.Avviso, "Intanto puoi scriverla altrove: «Copia oggetto» e «Copia testo» qui accanto")], vm.Esiti.Select(e => (e.Tono, e.Testo)));
                Assert.False(vm.InCorso);

                vm.CopiaOggettoCommand.Execute(null);
                vm.CopiaTestoCommand.Execute(null);
                Assert.Equal(("Consegna materiale guasto", (string?)null), _copiati[0]);
                Assert.Contains("SCHEDA ALFA", _copiati[1].Testo);
                Assert.Contains("<p class=MsoNormal>SCHEDA ALFA</p>", _copiati[1].Html);
                _appuntiOccupati = true;
                vm.CopiaTestoCommand.Execute(null);
                Assert.Equal(TonoEsito.Errore, vm.Esiti.Single().Tono);
            });
        }

        /// <summary>Ciò che si scrive si ritrova riaprendo; una consegna azzerata si può riprendere, una aperta in Outlook è fatta.</summary>
        [Fact]
        public void Azzera_Riprendi_ERiapertura()
        {
            AmbienteWpfTest.Esegui(() =>
            {
                string file = Path.Combine(_sito.FullName, ArchivioConsegna.NomeFile);
                var vm = Pagina();
                vm.Conserva();
                Assert.False(File.Exists(file)); // senza cambiamenti non si scrive nulla

                vm.Impianto = Impianti.Camnago;
                vm.Righe[0].Nome = "SCHEDA ALFA";
                vm.Data = new DateTime(2026, 12, 5);
                vm.Note = "Portare la chiave";
                vm.Conserva();
                var scritto = File.GetLastWriteTimeUtc(file);
                vm.Conserva();
                Assert.Equal(scritto, File.GetLastWriteTimeUtc(file));

                _adesso = _adesso.AddDays(1);
                vm = Pagina();
                Assert.Equal((Impianti.Camnago, "SCHEDA ALFA", new DateTime(2026, 12, 5), "Portare la chiave"), (vm.Impianto, vm.Righe.Single().Nome, vm.Data, vm.Note));

                vm.Righe[0].Nome = "MODULO BETA";
                vm.AzzeraCommand.Execute(null);
                Assert.Equal((Impianti.Fiorenza, TipoConsegna.Guasto, _adesso.Date, "", true), (vm.Impianto, vm.Tipo.Valore, vm.Data, vm.Note, vm.Righe.Single().Dati.Vuoto));
                Assert.Equal(("MODULO BETA", "28/12 alle 15:00"), (vm.DaRiprendere.Single().Nome, vm.DaRiprendere.Single().Quando));
                Riprendi(vm); // azzerare per sbaglio non perde nulla
                Assert.Equal((Impianti.Camnago, "MODULO BETA", "Portare la chiave"), (vm.Impianto, vm.Righe.Single().Nome, vm.Note));

                Attendi(vm.ApriAsync()); // la mail si è aperta: la consegna è fatta, e non si propone di rifarla
                Assert.Equal((Impianti.Fiorenza, true, false, true), (vm.Impianto, vm.Righe.Single().Dati.Vuoto, vm.HaDaRiprendere, vm.HaAperta));
                vm.Conserva();
                vm = Pagina();
                Assert.Equal((true, false, false), (vm.Righe.Single().Dati.Vuoto, vm.HaDaRiprendere, vm.HaAperta));
                Assert.Empty(_anomalie);
            });
        }

        /// <summary>Riprendere una consegna mentre se ne scrive un'altra non ne perde nessuna, anche se poi si apre o si azzera quella ripresa, e anche a menu pieno.</summary>
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void Riprendi_MentreSeNeScriveUnAltra(bool apri)
        {
            AmbienteWpfTest.Esegui(() =>
            {
                var vm = Pagina();
                for (int n = 1; n <= 6; n++)
                {
                    _adesso = _adesso.AddMinutes(1);
                    vm.Righe[0].Nome = $"N{n}";
                    vm.AzzeraCommand.Execute(null);
                }
                Assert.Equal(["N6", "N5", "N4", "N3", "N2"], Nomi(vm));
                Assert.Equal("27/12 alle 15:06", vm.DaRiprendere[0].Quando);

                _adesso = _adesso.AddMinutes(1);
                vm.Righe[0].Nome = "A METÀ";
                Riprendi(vm, "N2"); // la più vecchia: resta, anche se il posto era finito
                Assert.Equal("N2", vm.Righe.Single().Nome);
                Assert.Equal(["A METÀ", "N6", "N5", "N4"], Nomi(vm));
                if (apri) Attendi(vm.ApriAsync()); // è fatta: non si riprende più
                else vm.AzzeraCommand.Execute(null);

                vm = Pagina(); // anche riaprendo il programma
                Assert.True(vm.Righe.Single().Dati.Vuoto);
                Assert.Equal(apri ? ["A METÀ", "N6", "N5", "N4"] : ["A METÀ", "N6", "N5", "N4", "N2"], Nomi(vm));
                Riprendi(vm, "A METÀ");
                Riprendi(vm, "N5"); // guardarle non cambia l'ordine
                Riprendi(vm, "A METÀ");
                Assert.Equal(("A METÀ", apri ? 3 : 4), (vm.Righe.Single().Nome, vm.DaRiprendere.Count));
            });
        }

        /// <summary>Corretta, una consegna ripresa prende il posto di com'era; svuotata a mano, ciò che si scrive dopo è un'altra.</summary>
        [Fact]
        public void Riprendi_LaStessaNonSiRipete_SvuotataEUnAltra()
        {
            AmbienteWpfTest.Esegui(() =>
            {
                var vm = Pagina();
                vm.Righe[0].Nome = "PRIMA";
                vm.Posto = "al binario 6";
                vm.AzzeraCommand.Execute(null);
                Attendi(vm.ApriAsync()); // una bozza vuota non è una consegna
                vm.Posto = "al binario 9"; // e il solo posto nemmeno
                vm.AzzeraCommand.Execute(null);
                Assert.Equal((false, "PRIMA"), (vm.HaAperta, Nomi(vm).Single()));

                // Il formato, o i testi da cui si parte sempre, non sono di questa consegna: nel menu resta com'era.
                _adesso = _adesso.AddMinutes(1);
                Riprendi(vm);
                Assert.False(vm.HaDaRiprendere); // è quella a video
                vm.Formato = Scelta(vm.Formati, FormatoConsegna.Tabella);
                vm.SalvaTestiCommand.Execute(null);
                vm.AzzeraCommand.Execute(null);
                Assert.Equal("27/12 alle 15:00", vm.DaRiprendere.Single().Quando);
                Riprendi(vm);
                vm.Note = "corretta";
                vm.AzzeraCommand.Execute(null);
                Assert.Equal("27/12 alle 15:01", vm.DaRiprendere.Single().Quando);

                // Ripresa e svuotata a mano, ma il posto e la nota restano: torna subito nel menu com'era.
                Riprendi(vm);
                Assert.Equal("corretta", vm.Note);
                vm.TogliCommand.Execute(vm.Righe[0]);
                Assert.Equal(["PRIMA"], Nomi(vm));
                vm.Conserva();
                Assert.Equal(["PRIMA"], Nomi(Pagina()));
                vm.Righe[0].Nome = "SECONDA";
                vm.AzzeraCommand.Execute(null);
                Assert.Equal(["SECONDA", "PRIMA"], Nomi(vm));

                vm.Righe[0].Nome = "SESTA";
                foreach (string nome in new[] { "UNO", "DUE", "TRE" })
                {
                    vm.AggiungiCommand.Execute(null);
                    if (nome == "DUE") vm.Righe[^1].Pn = "BE.200"; else vm.Righe[^1].Nome = nome;
                }
                vm.AzzeraCommand.Execute(null);
                Assert.Equal("SESTA, UNO, BE.200 e altri 1", Nomi(vm).First());
                vm.Note = "Solo una nota";
                vm.AzzeraCommand.Execute(null);
                Assert.Equal("Guasto", Nomi(vm).First());
            });
        }

        /// <summary>Mentre Outlook si avvia il modulo è fermo: la bozza è sempre ciò che si vede. Se poi non si apre è ancora tutto lì, e nulla è segnato come consegnato.</summary>
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void Apri_IntantoIlModuloEFermo(bool siApre)
        {
            AmbienteWpfTest.Esegui(() =>
            {
                Intervento(20, Impianti.Fiorenza, Rimossa);
                var vm = Pagina();
                var vista = new ConsegnaMaterialeView { DataContext = vm };
                Spunta(vm, "2201");
                vm.Note = "Portare la chiave";
                Disponi(vista, 1300);
                Assert.True(vista.Modulo.IsEnabled);
                _posta.Attesa = new TaskCompletionSource();
                var apertura = vm.ApriAsync();
                while (_posta.Aperte.Count == 0) Attendi(Task.Delay(5));
                Disponi(vista, 1300);
                Assert.Equal((false, true), (vista.Modulo.IsEnabled, vista.BtnCopiaTesto.IsEnabled));
                Assert.DoesNotContain(true, new[] { vm.ApriCommand, vm.AzzeraCommand, vm.RiprendiCommand, vm.NonInviataCommand }.Select(c => c.CanExecute(null)));
                Attendi(vm.AllegaNcAsync()); // già in corso altro: non fa nulla
                Assert.True(vm.InCorso);

                if (siApre) _posta.Attesa.SetResult(); else _posta.Attesa.SetException(new PostaException("Outlook non risponde"));
                Attendi(apertura);
                Disponi(vista, 1300);
                Assert.True(vista.Modulo.IsEnabled);
                Assert.Equal((siApre, siApre, siApre), (vm.HaAperta, vm.SenzaPezzi, vm.Righe.Single().Dati.Vuoto));
                Assert.Equal((siApre ? "" : "Portare la chiave", !siApre), (vm.Note, vm.ApriCommand.CanExecute(null))); // con un clic di troppo non si apre una bozza vuota
                if (siApre)
                {
                    vm.Righe[0].Nome = "UN'ALTRA"; // se ne comincia un'altra: quella di prima è andata
                    Assert.Equal((false, 0, true), (vm.HaAperta, vm.Esiti.Count, vm.ApriCommand.CanExecute(null)));
                }
                else Assert.Equal([TonoEsito.Errore, TonoEsito.Avviso], vm.Esiti.Select(e => e.Tono));
                vista.DataContext = null;
            });
        }

        /// <summary>
        /// Azioni a caso, anche chiudendo e riaprendo il programma. Una consegna azzerata o lasciata per un'altra si ritrova sempre com'era, una volta sola, finché non
        /// ce ne sono abbastanza di più recenti; una aperta in Outlook non si ritrova più, se non dicendo di non averla inviata; e la mail è sempre quella che si vede.
        /// </summary>
        [Theory]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(3)]
        [InlineData(4)]
        [InlineData(5)]
        [InlineData(6)]
        public void Riprendi_SequenzeACaso(int seme)
        {
            AmbienteWpfTest.Esegui(() =>
            {
                var caso = new Random(seme);
                var tenute = new Dictionary<string, (string Firma, DateTime Quando)>();
                var (vm, passi, numero, inCorso, cambiata) = (Pagina(), new List<string>(), 0, false, false);
                string Nome() => vm.Righe[0].Nome;
                string Firma() => string.Join("|", vm.Righe.Select(r => r.Nome).Append(vm.Note).Append(vm.Posto).Append(vm.Impianto).Append(vm.Tipo.Nome).Append($"{vm.Data:d}"));
                void Tieni()
                {
                    if (Nome().Length > 0 && cambiata) tenute[Nome()] = (Firma(), _adesso);
                    cambiata = false;
                }

                for (int passo = 0; passo < 60; passo++)
                {
                    _adesso = _adesso.AddMinutes(caso.Next(1, 90));
                    int azione = caso.Next(10);
                    passi.Add($"{azione}");
                    switch (azione)
                    {
                        case 0 or 1 when Nome().Length == 0:
                            vm.Righe[0].Nome = $"N{++numero}";
                            inCorso = cambiata = true;
                            break;
                        case 0 or 1 or 2 when Nome().Length > 0:
                            if (caso.Next(2) == 0) vm.Note = $"nota {++numero}";
                            else vm.Posto = $"al binario {++numero}";
                            if (caso.Next(4) == 0) vm.Tipo = vm.Tipi[caso.Next(vm.Tipi.Count)];
                            if (caso.Next(4) == 0) vm.Impianto = vm.Impianti[caso.Next(vm.Impianti.Count)];
                            inCorso = cambiata = true;
                            break;
                        case 3:
                            vm.Aggiorna();
                            var (vista, aperta) = ((vm.Anteprima.Oggetto, ComposizioneConsegna.Html(vm.Anteprima.Corpo)), (Nome: Nome(), Firma: Firma()));
                            Attendi(vm.ApriAsync());
                            Assert.Equal(vista, (_posta.Aperte[^1].Oggetto, _posta.Aperte[^1].Corpo));
                            if (aperta.Nome.Length == 0) break;
                            tenute.Remove(aperta.Nome);
                            Assert.Equal((string.Empty, true), (Nome(), vm.HaAperta));
                            inCorso = cambiata = caso.Next(3) == 0;
                            if (!inCorso) break;
                            vm.NonInviataCommand.Execute(null);
                            Assert.Equal(aperta, (Nome(), Firma()));
                            break;
                        case 4:
                            Tieni();
                            vm.AzzeraCommand.Execute(null);
                            Assert.Equal((string.Empty, string.Empty), (Nome(), vm.Note));
                            inCorso = false;
                            break;
                        case 5 or 6 when vm.HaDaRiprendere:
                            Tieni();
                            var scelta = vm.DaRiprendere[caso.Next(vm.DaRiprendere.Count)];
                            vm.RiprendiCommand.Execute(scelta);
                            if (Nome().Length > 0) Assert.Equal((scelta.Nome, tenute[Nome()].Firma), (Nome(), Firma()));
                            inCorso = true;
                            break;
                        case 7:
                            vm.TogliCommand.Execute(vm.Righe[0]);
                            if (caso.Next(2) == 0) vm.Note = string.Empty;
                            break;
                        case 8:
                            vm.Formato = vm.Formati[caso.Next(2)];
                            break;
                        case 9:
                            vm.Conserva();
                            var (nome, firma) = (Nome(), Firma());
                            vm = Pagina();
                            if (nome.Length > 0) Assert.Equal(inCorso ? (nome, firma) : (string.Empty, Firma()), (Nome(), Firma()));
                            break;
                    }

                    string dove = $"seme {seme}, passi {string.Join(" ", passi)}";
                    var ultime = new ArchivioConsegna(_sito.FullName, Anomalia).Ultime;
                    var conMateriale = ultime.Where(u => u.Materiali.Count > 0).ToDictionary(u => u.Materiali[0].Nome); // e nessuna due volte
                    Assert.True(ultime.Count <= 5 && Nomi(vm).All(n => n != Nome() || n.Length == 0), dove);
                    Assert.True(conMateriale.Keys.All(tenute.ContainsKey), $"rimasta: {dove}");
                    foreach (var (nome, (_, quando)) in tenute.ToArray())
                    {
                        if (conMateriale.TryGetValue(nome, out var tenuta)) Assert.True(tenuta.Quando == quando && (nome == Nome() || Nomi(vm).Contains(nome)), $"{nome}: {dove}");
                        else Assert.True(tenute.Remove(nome) && ultime.Count == 5 && ultime.All(u => u.Quando > quando || u.Id == ultime[^1].Id), $"{nome} persa: {dove}");
                    }
                }
                Assert.Empty(_anomalie);
            });
        }

        /// <summary>Il file non si può scrivere: azzerando nulla va perso finché il programma è aperto, uscendo lo si avvisa, e appena si può si scrive.</summary>
        [Fact]
        public void DiscoCheNonRisponde_NullaVaPerso()
        {
            AmbienteWpfTest.Esegui(() =>
            {
                string file = Path.Combine(_sito.FullName, ArchivioConsegna.NomeFile);
                var vm = Pagina();
                Directory.CreateDirectory(file); // al suo posto c'è una cartella: non ci si scrive
                vm.Righe[0].Nome = "SCHEDA ALFA";
                Assert.True(vm.NonSalvata);
                vm.AzzeraCommand.Execute(null);
                Assert.Equal((TonoEsito.Avviso, true, true), (vm.Esiti.Single().Tono, vm.HaDaRiprendere, vm.NonSalvata)); // c'è solo in memoria: uscendo si perderebbe
                Riprendi(vm);
                Assert.Equal(("SCHEDA ALFA", true), (vm.Righe.Single().Nome, vm.NonSalvata));
                Attendi(vm.ApriAsync());
                Assert.False(vm.NonSalvata); // è già in Outlook
                vm.Formato = Scelta(vm.Formati, FormatoConsegna.Tabella);
                vm.AzzeraCommand.Execute(null);
                Assert.False(vm.NonSalvata);
                vm.Note = "Solo una nota";
                vm.AzzeraCommand.Execute(null);
                Assert.True(vm.NonSalvata);
                Directory.Delete(file);
                Assert.False(vm.NonSalvata);
                vm = Pagina();
                Assert.Equal(["Guasto"], Nomi(vm));
                Assert.Equal((true, true, FormatoConsegna.Tabella), (vm.HaDaRiprendere, vm.Righe.Single().Dati.Vuoto, vm.Formato.Valore));
                Assert.NotEmpty(_anomalie);
            });
        }

        [Fact]
        public void Archivio_Rovinato_SiMetteDaParte()
        {
            string file = Path.Combine(_sito.FullName, ArchivioConsegna.NomeFile);
            File.WriteAllText(file, """{ "testi": [ { "tipo": "sconosciuto" } ] }""");
            var archivio = new ArchivioConsegna(_sito.FullName, Anomalia);
            Assert.Equal(TestiConsegna.Predefiniti(TipoConsegna.Guasto, Impianti.Fiorenza), archivio.Testi(TipoConsegna.Guasto, Impianti.Fiorenza));
            Assert.True(File.Exists(Path.Combine(_sito.FullName, "consegna_materiale.illeggibile.json")));
            Assert.Single(_anomalie);

            // Il file c'è ma un altro programma lo tiene chiuso: non ci si scrive sopra.
            File.WriteAllText(file, "{}");
            using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None)) archivio = new ArchivioConsegna(_sito.FullName, Anomalia);
            Assert.False(archivio.SalvaFormato(FormatoConsegna.Tabella));
            Assert.Equal("{}", File.ReadAllText(file));

            // Tenuto solo per un attimo: si riprova.
            File.WriteAllText(file, """{ "formato": "tabella" }""");
            var tenuto = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None);
            _ = Task.Run(async () =>
            {
                await Task.Delay(50);
                tenuto.Dispose();
            });
            archivio = new ArchivioConsegna(_sito.FullName, Anomalia);
            Assert.True(archivio.Formato == FormatoConsegna.Tabella && archivio.SalvaFormato(FormatoConsegna.Elenco));
        }

        // ------------------------------------------------------------------ I pezzi delle NC

        private static readonly Sostituzione Rimossa = new("SCHEDA ALFA", "AL.100", "2201", "3301", "A");

        /// <summary>Un intervento su ETR522-017 Cab2 con questi componenti sostituiti.</summary>
        private Intervento Intervento(int giorno, string impianto, params Sostituzione[] pezzi)
        {
            var i = InterventoDiProva.Crea("2");
            return _cantiere.Archivio.Aggiungi(i with { Giorno = new DateTime(2026, 12, giorno), Impianto = impianto, Avaria = " DMI  spento\r\nin cabina ", Lavori = [i.Lavori[0] with { Sostituzioni = pezzi }] });
        }

        private static string[] Pezzi(ConsegnaMaterialeViewModel vm) => [.. vm.Pezzi.Select(p => p.Dati.Materiale.Sn)];

        private static void Spunta(ConsegnaMaterialeViewModel vm, string sn, bool si = true) => vm.Pezzi.Single(p => p.Dati.Materiale.Sn == sn).Scelto = si;

        /// <summary>Uno o più pezzi, ognuno con tutto ciò che dice la sua NC; le voci che non sono un pezzo, o ancora da compilare, non si propongono.</summary>
        [Fact]
        public void Nc_CompilaUnoOPiuPezzi()
        {
            AmbienteWpfTest.Esegui(() =>
            {
                Intervento(20, Impianti.Camnago, Rimossa, new("MODULO BETA", "BE.200", "77", "78", "B", Ticket: "1250099"), new("CABLAGGIO", VoceComponente.SenzaCodice, "x", "x", ""), new("SCHEDA GAMMA", "GA.1", " ", "1", ""));
                Intervento(22, Impianti.Fiorenza, Rimossa with { SerialRimosso = "2255" });
                var vm = Pagina();
                Assert.Equal(["2255", "2201", "77"], Pezzi(vm)); // dal più recente
                Assert.Equal(("MODULO BETA", "P/N BE.200 · S/N 77", "ETR522-017 Cab2 · SR1250099 · 20/12/2026 · IMC Camnago", "DMI spento in cabina", false),
                    (vm.Pezzi[2].Nome, vm.Pezzi[2].Codici, vm.Pezzi[2].Origine, vm.Pezzi[2].Avaria, vm.Pezzi[2].Scelto));

                Spunta(vm, "2201");
                Assert.Equal((Impianti.Camnago, TipoConsegna.Guasto, 1, true), (vm.Impianto, vm.Tipo.Valore, vm.Righe.Count, vm.Pezzi[1].Scelto));
                Spunta(vm, "77");
                Spunta(vm, "2255");
                Assert.Equal(Impianti.Camnago, vm.Impianto); // è quello del primo
                Assert.Equal(["SCHEDA ALFA: arriva da IMC Fiorenza, la consegna è per IMC Camnago"], vm.Anteprima.Avvisi);
                Spunta(vm, "2255", si: false);
                Assert.Empty(vm.Anteprima.Avvisi); // non manca nulla
                Assert.Contains("SCHEDA ALFA – PN: AL.100, SN: 2201\nGuasto: DMI spento in cabina\nTreno: 522-017\nTicket: 1250031\n\nMODULO BETA – PN: BE.200, SN: 77\nGuasto: DMI spento in cabina\nTreno: 522-017\nTicket: 1250099\n\nSaluti",
                    ComposizioneConsegna.Testo(vm.Anteprima.Corpo).ReplaceLineEndings("\n"));

                // Insieme a pezzi scritti a mano; togliendo la riga si toglie anche la spunta, e viceversa.
                vm.AggiungiCommand.Execute(null);
                vm.Righe[^1].Nome = "Un cavo";
                Spunta(vm, "2255");
                Assert.Equal(["SCHEDA ALFA", "MODULO BETA", "Un cavo", "SCHEDA ALFA"], vm.Righe.Select(r => r.Nome));
                vm.TogliCommand.Execute(vm.Righe[0]);
                Assert.Equal([true, false, true], vm.Pezzi.Select(p => p.Scelto));

                // Riaprendo il programma, o riprendendola, la spunta c'è ancora.
                vm.Conserva();
                vm = Pagina();
                Assert.Equal([true, false, true], vm.Pezzi.Select(p => p.Scelto));
                vm.AzzeraCommand.Execute(null);
                Assert.DoesNotContain(vm.Pezzi, p => p.Scelto);
                Riprendi(vm);
                Assert.Equal([true, false, true], vm.Pezzi.Select(p => p.Scelto));
            });
        }

        /// <summary>Aperta la bozza, i suoi pezzi non si propongono più: nemmeno riaprendo il programma, correggendo l'intervento o togliendo un altro componente.</summary>
        [Fact]
        public void Nc_ConsegnatoNonSiProponePiu()
        {
            AmbienteWpfTest.Esegui(() =>
            {
                var i = Intervento(20, Impianti.Fiorenza, Rimossa, Rimossa with { SerialRimosso = "2202" }, Rimossa with { SerialRimosso = "2203" });
                var vm = Pagina();
                Spunta(vm, "2202");
                vm.Righe[0].Sn = "2202 bis"; // corretta qui: il pezzo è sempre quello
                Assert.Equal(["SCHEDA ALFA: nell'intervento c'è S/N 2202"], vm.Anteprima.Avvisi);
                _posta.Errore = "Outlook non c'è";
                Attendi(vm.ApriAsync());
                Assert.Equal(3, vm.Pezzi.Count); // la bozza non si è aperta: non è consegnato
                _posta.Errore = null;
                Attendi(vm.ApriAsync());
                Assert.Equal(["2201", "2203"], Pezzi(vm));
                Assert.Contains("Un pezzo è segnato come consegnato: non viene più proposto", vm.Esiti.Select(e => e.Testo));
                Assert.Equal((false, true), (vm.HaDaRiprendere, vm.Righe.Single().Dati.Vuoto));

                _cantiere.Archivio.Modifica(i.Id, x => x.Con(x.Lavori[0], l => l with { Sostituzioni = [.. l.Sostituzioni.Select(s => s with { Revisione = "B", SerialRimosso = s.SerialRimosso + "0" })] }));
                _cantiere.Archivio.Modifica(i.Id, x => x.SenzaSostituzione(x.Lavori[0], 0));
                vm.Aggiorna(); // si torna sulla pagina
                Assert.Equal(["22030"], Pezzi(vm));
                Attendi(_cantiere.Archivio.FermaAsync());
                var riaperto = new ArchivioInterventi(_cantiere.Sito, _cantiere.Bus, _cantiere.Anomalia).Trova(i.Id)!.Lavori[0].Sostituzioni;
                Assert.Equal([new DateTime(2026, 12, 27, 15, 0, 0), null], riaperto.Select(s => s.Consegna));
                Assert.Equal(2, i.Lavori[0].Sostituzioni.Count(s => s == Rimossa || s.SerialRimosso == "2203")); // l'intervento di partenza non è cambiato
            });
        }

        /// <summary>«Non l'ho inviata» rimette tutto com'era: la consegna sulla pagina e i pezzi fra quelli da consegnare.</summary>
        [Fact]
        public void Nc_NonInviata_TornaDaConsegnare()
        {
            AmbienteWpfTest.Esegui(() =>
            {
                Intervento(20, Impianti.Camnago, Rimossa, Rimossa with { SerialRimosso = "2202" });
                var vm = Pagina();
                Spunta(vm, "2201");
                Spunta(vm, "2202");
                Attendi(vm.ApriAsync());
                Assert.True(vm is { SenzaPezzi: true, HaAperta: true });
                Assert.Contains("2 pezzi sono segnati come consegnati: non vengono più proposti", vm.Esiti.Select(e => e.Testo));
                vm.NonInviataCommand.Execute(null);
                Assert.Equal((Impianti.Camnago, 2, false), (vm.Impianto, vm.Righe.Count, vm.HaAperta));
                Assert.True(vm.Pezzi.Count == 2 && vm.Pezzi.All(p => p.Scelto));
                Assert.Empty(vm.Anteprima.Avvisi);
            });
        }

        [Fact]
        public void Nc_GiaConsegnato_ESiAnnulla()
        {
            AmbienteWpfTest.Esegui(() =>
            {
                Intervento(20, Impianti.Fiorenza, Rimossa, Rimossa with { SerialRimosso = "2202" });
                var vm = Pagina();
                vm.Righe[0].Nome = "Un cavo";
                Spunta(vm, "2202");
                vm.GiaConsegnatoCommand.Execute(vm.Pezzi[0]); // le righe scritte a mano, e gli altri pezzi, restano
                Assert.Equal(["Un cavo", "SCHEDA ALFA"], vm.Righe.Select(r => r.Nome));
                vm.GiaConsegnatoCommand.Execute(vm.Pezzi[0]);
                Assert.Equal(["Un cavo"], vm.Righe.Select(r => r.Nome));
                Assert.Equal((true, true, "«SCHEDA ALFA» S/N 2202: già consegnato (è l'ultimo di 2)"), (vm.SenzaPezzi, vm.HaTolto, vm.Tolto));
                vm.RimettiCommand.Execute(null);
                Assert.Equal((true, "2202", true, "«SCHEDA ALFA» S/N 2201: già consegnato"), (vm.HaTolto, Pezzi(vm).Single(), vm.Pezzi[0].Scelto, vm.Tolto)); // si annullano a uno a uno
                Assert.Equal(["Un cavo", "SCHEDA ALFA"], vm.Righe.Select(r => r.Nome));
                vm.RimettiCommand.Execute(null);
                Assert.Equal((false, 2, false), (vm.HaTolto, vm.Pezzi.Count, vm.Pezzi[0].Scelto)); // questo non era nella consegna

                vm.GiaConsegnatoCommand.Execute(vm.Pezzi[0]);
                Attendi(vm.ApriAsync());
                Assert.Equal((false, true), (vm.HaTolto, vm.SenzaPezzi)); // aperta la bozza si annulla quella
            });
        }

        /// <summary>«Annulla» rimette tutto: la riga com'era stata corretta, al suo posto, la NC allegata, il tipo e l'impianto; e la consegna è ancora la stessa.</summary>
        [Fact]
        public void Nc_GiaConsegnato_AnnullaRimetteTutto()
        {
            AmbienteWpfTest.Esegui(() =>
            {
                var i = Intervento(20, Impianti.Camnago, new Sostituzione("PIASTRA PNEUMATICA N", "2/563062", "51", "52", "A"), Rimossa with { Ticket = "1250099" });
                Attendi(_cantiere.PreparaMail(i));
                var vm = Pagina();
                Spunta(vm, "51");
                vm.Righe[0].Note = "Perde aria";
                Attendi(vm.AllegaNcAsync());
                string nc = vm.Allegati.Single().Percorso;
                vm.AzzeraCommand.Execute(null);
                Riprendi(vm);

                vm.GiaConsegnatoCommand.Execute(vm.Pezzi.Single(p => p.Dati.Materiale.Sn == "51"));
                Assert.Equal((true, 0), (vm.Righe.Single().Dati.Vuoto, vm.Allegati.Count));
                vm.RimettiCommand.Execute(null);
                Assert.Equal(("Perde aria", nc, TipoConsegna.PiastraPneumatica, Impianti.Camnago), (vm.Righe.Single().Note, vm.Allegati.Single().Percorso, vm.Tipo.Valore, vm.Impianto));
                Assert.False(vm.HaDaRiprendere); // è quella a video, non un'altra

                vm.AggiungiCommand.Execute(null);
                vm.Righe[1].Nome = "Un cavo";
                vm.GiaConsegnatoCommand.Execute(vm.Pezzi.Single(p => p.Scelto));
                vm.RimettiCommand.Execute(null);
                Assert.Equal(["PIASTRA PNEUMATICA N", "Un cavo"], vm.Righe.Select(r => r.Nome));

                vm.GiaConsegnatoCommand.Execute(vm.Pezzi.Single(p => p.Scelto));
                vm.AzzeraCommand.Execute(null); // si passa a un'altra: il pezzo torna solo nell'elenco
                vm.RimettiCommand.Execute(null);
                Assert.Equal((true, 2, false), (vm.Righe.Single().Dati.Vuoto, vm.Pezzi.Count, vm.Pezzi.Any(p => p.Scelto)));
            });
        }

        /// <summary>Lo stesso pezzo tolto due volte, riparato e rimontato nel mezzo: sono due NC, e conta quella che si è spuntata. A mano vale quella ancora da consegnare.</summary>
        [Theory]
        [InlineData(0, 20)]
        [InlineData(1, 26)]
        public void Nc_StessoPezzoInDueInterventi(int spuntato, int resta)
        {
            AmbienteWpfTest.Esegui(() =>
            {
                Intervento(20, Impianti.Fiorenza, Rimossa);
                Intervento(26, Impianti.Fiorenza, Rimossa);
                var vm = Pagina();
                vm.Pezzi[spuntato].Scelto = true;
                Assert.Equal([spuntato == 0, spuntato == 1], vm.Pezzi.Select(p => p.Scelto));
                Attendi(vm.ApriAsync());
                Assert.Equal(new DateTime(2026, 12, resta), vm.Pezzi.Single().Dati.Giorno);

                (vm.Righe[0].Nome, vm.Righe[0].Pn, vm.Righe[0].Sn) = ("Scheda", "AL.100", "2201");
                Assert.True(vm.Pezzi.Single().Scelto);
                Assert.DoesNotContain(vm.Anteprima.Avvisi, a => a.Contains("già consegnato"));
                Attendi(vm.ApriAsync());
                Assert.True(vm.SenzaPezzi);
            });
        }

        /// <summary>Spuntato il pezzo sbagliato, si corregge il S/N nella riga: conta il pezzo con quel S/N, nella spunta, negli avvisi e quando si segna come consegnato.</summary>
        [Fact]
        public void Nc_CorrettoConIlSnDiUnAltroPezzo()
        {
            AmbienteWpfTest.Esegui(() =>
            {
                Intervento(20, Impianti.Fiorenza, Rimossa, Rimossa with { SerialRimosso = "2202", Ticket = "1250099" });
                var vm = Pagina();
                Spunta(vm, "2201");
                vm.Righe[0].Sn = "2202";
                Assert.Equal([false, true], vm.Pezzi.Select(p => p.Scelto));
                Assert.Equal(["SCHEDA ALFA: nell'intervento c'è ticket 1250099"], vm.Anteprima.Avvisi);
                Attendi(vm.ApriAsync());
                Assert.Equal(["2201"], Pezzi(vm));
            });
        }

        /// <summary>Azzerare la pagina già vuota non è cominciare un'altra consegna: l'ultima bozza si può ancora annullare.</summary>
        [Fact]
        public void Nc_AzzeraDopoLaBozza_SiAnnullaAncora()
        {
            AmbienteWpfTest.Esegui(() =>
            {
                Intervento(20, Impianti.Fiorenza, Rimossa);
                var vm = Pagina();
                Spunta(vm, "2201");
                Attendi(vm.ApriAsync());
                vm.AzzeraCommand.Execute(null);
                Assert.True(vm.HaAperta);
                vm.NonInviataCommand.Execute(null);
                Assert.Equal(("2201", true, false), (vm.Righe.Single().Sn, vm.Pezzi.Single().Scelto, vm.HaAperta));
            });
        }

        /// <summary>In un'altra cabina un componente si sposta solo togliendolo e riscrivendolo: è sempre lo stesso pezzo, sia da consegnare sia già consegnato.</summary>
        [Fact]
        public void Nc_ComponenteToltoERiscritto()
        {
            AmbienteWpfTest.Esegui(() =>
            {
                var i = Intervento(20, Impianti.Fiorenza, Rimossa, Rimossa with { SerialRimosso = "2202" });
                void Riscrivi() => _cantiere.Archivio.Modifica(i.Id, x => x.SenzaSostituzione(x.Lavori[0], 0).Con(x.Lavori[0], l => l with { Sostituzioni = [.. l.Sostituzioni, Rimossa] }));
                var vm = Pagina();
                Spunta(vm, "2201");
                Riscrivi();
                vm.Aggiorna();
                Assert.Equal([false, true], vm.Pezzi.Select(p => p.Scelto));
                Assert.Empty(vm.Anteprima.Avvisi);
                Attendi(vm.ApriAsync());
                Assert.Equal(["2202"], Pezzi(vm));

                Riscrivi(); // adesso il primo è 2202, mai consegnato
                _cantiere.Archivio.Modifica(i.Id, x => x.SenzaSostituzione(x.Lavori[0], 0));
                _cantiere.Archivio.Modifica(i.Id, x => x.Con(x.Lavori[0], l => l with { Sostituzioni = [Rimossa] }));
                vm.Aggiorna();
                Assert.True(vm.SenzaPezzi);
                _cantiere.Archivio.Modifica(i.Id, x => x.SenzaSostituzioni());
                Attendi(_cantiere.Archivio.FermaAsync());
                var riaperto = new ArchivioInterventi(_cantiere.Sito, _cantiere.Bus, _cantiere.Anomalia);
                riaperto.Modifica(i.Id, x => x.Con(x.Lavori[0], l => l with { Sostituzioni = [Rimossa, Rimossa with { SerialRimosso = "2203" }] }));
                Assert.Equal(["2203"], new PezziDaNc(riaperto, _cantiere.Work, _cantiere.Profilo).DaConsegnare().Select(p => p.Materiale.Sn));
            });
        }

        /// <summary>Tolto e riscritto fra la bozza e «Non l'ho inviata»: torna da consegnare.</summary>
        [Fact]
        public void Nc_NonInviata_DopoAverRiscrittoIlComponente()
        {
            AmbienteWpfTest.Esegui(() =>
            {
                var i = Intervento(20, Impianti.Fiorenza, Rimossa);
                var vm = Pagina();
                Spunta(vm, "2201");
                Attendi(vm.ApriAsync());
                _cantiere.Archivio.Modifica(i.Id, x => x.SenzaSostituzioni().Con(x.Lavori[0], l => l with { Sostituzioni = [Rimossa] }));
                vm.Aggiorna();
                Assert.True(vm.SenzaPezzi);
                vm.NonInviataCommand.Execute(null);
                Assert.True(vm.Pezzi.Single().Scelto);
            });
        }

        /// <summary>Un pezzo tolto da un treno è guasto, anche in una mista e qualunque sia la riga sopra; ma vale lo stato scelto apposta nella riga che riempie.</summary>
        [Fact]
        public void Nc_InUnaMista()
        {
            AmbienteWpfTest.Esegui(() =>
            {
                Intervento(20, Impianti.Fiorenza, Rimossa, Rimossa with { SerialRimosso = "2202" });
                var vm = Pagina();
                vm.Tipo = Scelta(vm.Tipi, TipoConsegna.Misto);
                (vm.Righe[0].Nome, vm.Righe[0].Stato) = ("Un cavo", StatoMateriale.NonUtilizzato);
                vm.AggiungiCommand.Execute(null);
                Spunta(vm, "2201");
                vm.AggiungiCommand.Execute(null);
                vm.Righe[^1].Stato = StatoMateriale.DaReintegrare;
                Spunta(vm, "2202");
                Assert.Equal([StatoMateriale.NonUtilizzato, StatoMateriale.Guasto, StatoMateriale.DaReintegrare], vm.Righe.Select(r => r.Stato));
            });
        }

        /// <summary>Impianto, posto e testi scelti a mano restano quando si spunta un pezzo; ciò che aveva deciso il pezzo torna com'era togliendolo.</summary>
        [Fact]
        public void Nc_NonCambiaCioCheSiEScelto()
        {
            AmbienteWpfTest.Esegui(() =>
            {
                Intervento(20, Impianti.Camnago, new Sostituzione("PIASTRA PNEUMATICA N", "PN.1", "51", "52", ""), Rimossa);
                var vm = Pagina();
                Spunta(vm, "51");
                Assert.Equal((TipoConsegna.PiastraPneumatica, Impianti.Camnago), (vm.Tipo.Valore, vm.Impianto));
                Spunta(vm, "2201"); // insieme ad altro è materiale guasto
                Spunta(vm, "51", si: false);
                Spunta(vm, "2201", si: false); // spunte sbagliate: come se non ci fossero state
                Assert.Equal((TipoConsegna.Guasto, Impianti.Fiorenza), (vm.Tipo.Valore, vm.Impianto));

                vm.Posto = "al binario 6";
                Spunta(vm, "51");
                Assert.Equal((TipoConsegna.PiastraPneumatica, Impianti.Fiorenza, "al binario 6"), (vm.Tipo.Valore, vm.Impianto, vm.Posto));
                Assert.Contains("PIASTRA PNEUMATICA N: arriva da IMC Camnago, la consegna è per IMC Fiorenza", vm.Anteprima.Avvisi);
                Spunta(vm, "51", si: false);
                Assert.Equal((TipoConsegna.Guasto, "al binario 6"), (vm.Tipo.Valore, vm.Posto));

                vm.AzzeraCommand.Execute(null);
                vm.Impianto = Impianti.Novate;
                vm.Oggetto = "Consegna di oggi";
                Spunta(vm, "51");
                Assert.Equal((TipoConsegna.Guasto, Impianti.Novate, "Consegna di oggi"), (vm.Tipo.Valore, vm.Impianto, vm.Oggetto));
            });
        }

        /// <summary>Tolto il pezzo sbagliato, tipo e impianto sono quelli dei pezzi rimasti: subito, con «Già consegnato», e anche dopo aver annullato la bozza o riaperto il programma.</summary>
        [Theory]
        [InlineData("subito")]
        [InlineData("bozza")]
        [InlineData("riaperto")]
        [InlineData("consegnato")]
        public void Nc_TipoEImpiantoDaiPezziRimasti(string come)
        {
            AmbienteWpfTest.Esegui(() =>
            {
                Intervento(20, Impianti.Camnago, Rimossa);
                Intervento(22, Impianti.Fiorenza, new Sostituzione("PIASTRA PNEUMATICA N", "PN.1", "51", "52", ""));
                var vm = Pagina();
                Spunta(vm, "2201"); // per sbaglio
                if (come != "bozza") Spunta(vm, "51");
                Assert.Equal((TipoConsegna.Guasto, Impianti.Camnago), (vm.Tipo.Valore, vm.Impianto));
                if (come == "bozza")
                {
                    Attendi(vm.ApriAsync());
                    vm.NonInviataCommand.Execute(null);
                }
                if (come == "riaperto")
                {
                    vm.Conserva();
                    vm = Pagina();
                }
                if (come == "consegnato") vm.GiaConsegnatoCommand.Execute(vm.Pezzi.Single(p => p.Dati.Materiale.Sn == "2201"));
                else Spunta(vm, "2201", si: false);
                if (come == "bozza")
                {
                    Assert.Equal((TipoConsegna.Guasto, Impianti.Fiorenza), (vm.Tipo.Valore, vm.Impianto));
                    Spunta(vm, "51");
                }
                Assert.Equal((TipoConsegna.PiastraPneumatica, Impianti.Fiorenza), (vm.Tipo.Valore, vm.Impianto));

                // Ciò che si sceglie a mano resta, anche riaprendo.
                (vm.Tipo, vm.Impianto) = (Scelta(vm.Tipi, TipoConsegna.Guasto), Impianti.Novate);
                vm.Conserva();
                vm = Pagina();
                Spunta(vm, "51", si: false);
                Spunta(vm, "51");
                Assert.Equal((TipoConsegna.Guasto, Impianti.Novate), (vm.Tipo.Valore, vm.Impianto));
            });
        }

        /// <summary>Nome, treno e guasto si possono dire in un altro modo; ma se cambiano nell'intervento dopo la spunta, un avviso lo dice.</summary>
        [Fact]
        public void Nc_NomeEGuastoCambiatiDopo()
        {
            AmbienteWpfTest.Esegui(() =>
            {
                var i = Intervento(20, Impianti.Fiorenza, Rimossa);
                var vm = Pagina();
                Spunta(vm, "2201");
                (vm.Righe[0].Nome, vm.Righe[0].Note) = ("Scheda alfa della cabina", "Monitor nero");
                Assert.Empty(vm.Anteprima.Avvisi);
                vm.Conserva();
                _cantiere.Archivio.Modifica(i.Id, x => x.Con(x.Lavori[0], l => l with { Sostituzioni = [l.Sostituzioni[0] with { Apparato = "SCHEDA BETA" }] }) with { Avaria = "Radio muta" });
                vm = Pagina(); // anche riaprendo il programma
                Assert.Equal(["Scheda alfa della cabina: nell'intervento c'è «SCHEDA BETA» e «Radio muta»"], vm.Anteprima.Avvisi);
                vm.Righe[0].Note = "Radio muta";
                Assert.Equal(["Scheda alfa della cabina: nell'intervento c'è «SCHEDA BETA»"], vm.Anteprima.Avvisi);
                vm.Righe[0].Nome = "SCHEDA BETA";
                Assert.Empty(vm.Anteprima.Avvisi);
                _cantiere.Archivio.Modifica(i.Id, x => x.Con(x.Lavori[0], l => l with { Treno = "3" })); // si era compilato il treno sbagliato
                vm.Aggiorna();
                Assert.Equal(["SCHEDA BETA: nell'intervento c'è «522-003»"], vm.Anteprima.Avvisi);
            });
        }

        /// <summary>
        /// Azioni a caso, anche chiudendo e riaprendo il programma: un pezzo è fra quelli da consegnare se e solo se non è in una bozza aperta e non
        /// lo si è detto già consegnato; nessuno finisce in due bozze; e ogni annullamento rimette ciò che aveva tolto.
        /// </summary>
        [Theory]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(3)]
        [InlineData(4)]
        [InlineData(5)]
        [InlineData(6)]
        public void Nc_SequenzeACaso(int seme)
        {
            AmbienteWpfTest.Esegui(() =>
            {
                string[] tutti = ["11", "12", "13", "14", "15"];
                Intervento(20, Impianti.Fiorenza, [.. tutti.Take(2).Select(sn => Rimossa with { SerialRimosso = sn })]);
                Intervento(21, Impianti.Camnago, [.. tutti.Skip(2).Select(sn => Rimossa with { SerialRimosso = sn })]);
                var caso = new Random(seme);
                var vm = Pagina();
                HashSet<string> consegnati = []; // com'è davvero
                string[] bozza = []; // i pezzi dell'ultima
                Stack<string> dichiarati = [];
                string[] SullaPagina() => [.. vm.Righe.Where(r => r.Sn.Length > 0).Select(r => r.Sn)];
                void Commuta()
                {
                    if (vm.Pezzi.Count == 0) return;
                    var pezzo = vm.Pezzi[caso.Next(vm.Pezzi.Count)];
                    pezzo.Scelto = !pezzo.Scelto;
                }

                for (int passo = 0; passo < 60; passo++)
                {
                    _adesso = _adesso.AddMinutes(1);
                    int azione = caso.Next(12);
                    string dove = $"seme {seme}, passo {passo}, azione {azione}";
                    string[] prima = SullaPagina();
                    switch (azione)
                    {
                        case <= 4: Commuta(); break;
                        case 5: vm.AzzeraCommand.Execute(null); break;
                        case 6 when vm.HaDaRiprendere:
                            vm.RiprendiCommand.Execute(vm.DaRiprendere[caso.Next(vm.DaRiprendere.Count)]);
                            break;
                        case 7 or 8 when prima.Length > 0:
                            _posta.Errore = caso.Next(4) == 0 ? "Outlook non c'è" : null;
                            Attendi(vm.ApriAsync());
                            if (_posta.Errore is not null)
                            {
                                Assert.Equal(prima, SullaPagina());
                                break;
                            }
                            Assert.False(prima.Intersect(consegnati).Any(), dove); // mai un pezzo già in un'altra mail
                            bozza = prima;
                            consegnati.UnionWith(bozza);
                            dichiarati.Clear();
                            Assert.True(vm.HaAperta && SullaPagina().Length == 0, dove);
                            break;
                        case 9 when vm.HaAperta:
                            vm.NonInviataCommand.Execute(null);
                            consegnati.ExceptWith(bozza);
                            Assert.Equal(bozza, SullaPagina());
                            Assert.False(vm.HaAperta, dove);
                            break;
                        case 10 when vm.Pezzi.Count > 0:
                            var dichiarato = vm.Pezzi[caso.Next(vm.Pezzi.Count)];
                            dichiarati.Push(dichiarato.Dati.Materiale.Sn);
                            consegnati.Add(dichiarato.Dati.Materiale.Sn);
                            bool scelto = dichiarato.Scelto;
                            vm.GiaConsegnatoCommand.Execute(dichiarato);
                            if (caso.Next(2) == 0) break;
                            vm.RimettiCommand.Execute(null);
                            consegnati.Remove(dichiarati.Pop());
                            Assert.Equal(prima, SullaPagina());
                            Assert.Equal(scelto, vm.Pezzi.Single(p => p.Dati.Materiale.Sn == dichiarato.Dati.Materiale.Sn).Scelto);
                            break;
                        case 11:
                            vm.Conserva();
                            vm = Pagina();
                            vm.TuttiCommand.Execute(null);
                            Assert.Equal(prima, SullaPagina());
                            dichiarati.Clear();
                            break;
                    }
                    Assert.True(tutti.Except(consegnati).Order().SequenceEqual(Pezzi(vm).Order()), $"da consegnare {string.Join(',', Pezzi(vm))}, consegnati {string.Join(',', consegnati)}: {dove}");
                    Assert.True(vm.Pezzi.All(p => p.Scelto == SullaPagina().Contains(p.Dati.Materiale.Sn)), $"spunte: {dove}");
                    Assert.False(SullaPagina().Intersect(consegnati).Any(), $"già consegnato: {dove}");
                    Assert.True(vm.Impianto == (SullaPagina().FirstOrDefault() is { } primo && Array.IndexOf(tutti, primo) >= 2 ? Impianti.Camnago : Impianti.Fiorenza), $"impianto: {dove}");
                    Assert.True(!vm.Anteprima.Avvisi.Any(a => a.Contains("già consegnato")), $"avviso di troppo: {dove}");
                }
            });
        }

        /// <summary>Riprendendo una consegna, con il pezzo consegnato intanto se ne va anche il PDF della sua NC.</summary>
        [Fact]
        public void Nc_Riprendi_SenzaIlPdfDelPezzoConsegnato()
        {
            AmbienteWpfTest.Esegui(() =>
            {
                Attendi(_cantiere.PreparaMail(Intervento(20, Impianti.Fiorenza, Rimossa, Rimossa with { SerialRimosso = "2202", Ticket = "1250099" })));
                var vm = Pagina();
                Spunta(vm, "2201");
                Spunta(vm, "2202");
                Attendi(vm.AllegaNcAsync());
                Assert.Equal(2, vm.Allegati.Count);
                vm.AzzeraCommand.Execute(null);
                Spunta(vm, "2201");
                Attendi(vm.ApriAsync());
                Riprendi(vm);
                Assert.Equal(("2202", true), (vm.Righe.Single().Sn, vm.Allegati.Single().Nome.Contains("1250099")));
            });
        }

        /// <summary>Riprendendo una consegna con un pezzo vecchio, nell'elenco lo si vede subito spuntato.</summary>
        [Fact]
        public void Nc_Riprendi_MostraIlPezzoSpuntato()
        {
            AmbienteWpfTest.Esegui(() =>
            {
                for (int n = 1; n <= 7; n++) Intervento(n, Impianti.Fiorenza, Rimossa with { SerialRimosso = $"{n}" });
                var vm = Pagina();
                vm.TuttiCommand.Execute(null);
                Spunta(vm, "1");
                vm.TuttiCommand.Execute(null);
                vm.AzzeraCommand.Execute(null);
                Assert.Equal(["7", "6", "5", "4", "3"], Pezzi(vm));
                Riprendi(vm);
                Assert.Equal(["7", "6", "5", "4", "3", "1"], Pezzi(vm));
            });
        }

        /// <summary>Un pezzo scritto a mano, o dal catalogo, ma con P/N e S/N di una NC, è lo stesso: consegnato quello, non si propone più. Il solo S/N non basta.</summary>
        [Fact]
        public void Nc_StessoPezzoScrittoAMano()
        {
            AmbienteWpfTest.Esegui(() =>
            {
                Intervento(20, Impianti.Fiorenza, Rimossa, Rimossa with { PartNumber = "ALTRO", SerialRimosso = "2201" });
                var vm = Pagina();
                (vm.Righe[0].Nome, vm.Righe[0].Pn, vm.Righe[0].Sn) = ("Scheda", " al.100", "2201 ");
                Assert.Equal([true, false], vm.Pezzi.Select(p => p.Scelto)); // è già nella consegna: non lo si aggiunge due volte
                Attendi(vm.ApriAsync());
                Assert.Equal("ALTRO", vm.Pezzi.Single().Dati.Materiale.Pn);
                (vm.Righe[0].Nome, vm.Righe[0].Pn, vm.Righe[0].Sn) = ("Scheda", "AL.100", "2201");
                Assert.Contains("Scheda: risulta già consegnato il 27/12/2026", vm.Anteprima.Avvisi);
                Assert.False(vm.HaNc); // la NC è di allora

                // Può essere tornato riparato, senza un'altra NC: scritta a mano, la consegna si può azzerare e riprendere come le altre.
                _adesso = _adesso.AddDays(20);
                vm.Righe[0].Ticket = "1250555";
                vm.AzzeraCommand.Execute(null);
                Riprendi(vm);
                Assert.Equal("1250555", vm.Righe.Single().Ticket);

                // Riparato, rimontato e tolto un'altra volta: è un'altra NC, e si consegna di nuovo.
                Intervento(27, Impianti.Fiorenza, Rimossa);
                vm.Aggiorna();
                Assert.DoesNotContain(vm.Anteprima.Avvisi, a => a.Contains("già consegnato"));
                Assert.Equal(2, vm.Pezzi.Count);
            });
        }

        /// <summary>Lo stesso pezzo in due consegne lasciate a metà: consegnata una, l'altra non lo propone di nuovo.</summary>
        [Fact]
        public void Nc_InUnaConsegnaDaRiprendere()
        {
            AmbienteWpfTest.Esegui(() =>
            {
                Intervento(20, Impianti.Fiorenza, Rimossa, Rimossa with { Apparato = "MODULO BETA", SerialRimosso = "2202" });
                var vm = Pagina();
                Spunta(vm, "2201");
                vm.AzzeraCommand.Execute(null);
                Spunta(vm, "2201");
                Spunta(vm, "2202");
                for (int n = 0; n < 2; n++)
                {
                    vm.AggiungiCommand.Execute(null);
                    vm.Righe[^1].Nome = "Un cavo";
                }
                vm.AzzeraCommand.Execute(null);
                Assert.Equal(["SCHEDA ALFA, MODULO BETA, Un cavo e altri 1", "SCHEDA ALFA"], Nomi(vm));

                Spunta(vm, "2201");
                Attendi(vm.ApriAsync());
                Assert.Single(Nomi(vm)); // l'altra era solo quel pezzo
                Riprendi(vm);
                Assert.Equal(["MODULO BETA", "Un cavo", "Un cavo"], vm.Righe.Select(r => r.Nome));
                Assert.Equal("«SCHEDA ALFA» nel frattempo è stato consegnato: qui non c'è più", vm.Esiti.Single().Testo);
            });
        }

        /// <summary>Valgono le correzioni fatte sulla NC; se l'intervento cambia mentre lo si guarda, si vede quello di adesso; se cambia dopo, un avviso lo dice.</summary>
        [Fact]
        public void Nc_SegueLIntervento()
        {
            AmbienteWpfTest.Esegui(() =>
            {
                var i = Intervento(20, Impianti.Fiorenza, Rimossa);
                _cantiere.Archivio.Modifica(i.Id, x => x with
                {
                    Correzioni = new Dictionary<string, IReadOnlyDictionary<string, string>> { [DocumentiIntervento.ChiaveNc(x.Lavori[0], 0)] = new Dictionary<string, string> { ["C3"] = "IMC Camnago", ["D3"] = "SR1250077", ["F3"] = "018", ["A7"] = "Monitor nero" } },
                });
                var vm = Pagina();
                void Seriale(string sn) => _cantiere.Archivio.Modifica(i.Id, x => x.Con(x.Lavori[0], l => l with { Sostituzioni = [l.Sostituzioni[0] with { SerialRimosso = sn }] }));

                Seriale("2209"); // la pagina non l'ha ancora riletto
                Spunta(vm, "2201");
                Assert.Equal(("2209", false, true), (Pezzi(vm).Single(), vm.Pezzi[0].Scelto, vm.Righe.Single().Dati.Vuoto));
                Spunta(vm, "2209");
                Assert.Equal(("1250077", "Monitor nero", "2209"), (vm.Righe.Single().Ticket, vm.Righe.Single().Note, vm.Righe.Single().Sn));
                Assert.Equal(("522-018", Impianti.Camnago), (vm.Righe.Single().Treno, vm.Impianto));
                Seriale("2210");
                vm.Aggiorna();
                Assert.Equal(["SCHEDA ALFA: nell'intervento c'è S/N 2210"], vm.Anteprima.Avvisi);
                Assert.True(vm.Pezzi.Single().Scelto);

                _cantiere.Archivio.Togli(i.Id); // l'intervento non c'è più: ciò che si è scritto resta
                vm.Aggiorna();
                Assert.Equal((true, false), (vm.SenzaPezzi, vm.HaNc));
                Assert.Equal(["SCHEDA ALFA: nell'intervento non c'è più"], vm.Anteprima.Avvisi);
                Attendi(vm.AllegaNcAsync());
                Assert.Equal("«SCHEDA ALFA»: nell'intervento non c'è più. Se la NC serve, allegala a mano", vm.AvvisoAllegati);
                Attendi(vm.ApriAsync());
                Assert.Contains("2209", _posta.Aperte.Single().Corpo);
            });
        }

        /// <summary>Le piastre hanno la loro mail, da sole; insieme ad altro è materiale guasto. Un tipo scelto a mano resta.</summary>
        [Fact]
        public void Nc_PiastraPneumatica()
        {
            AmbienteWpfTest.Esegui(() =>
            {
                Intervento(20, Impianti.Fiorenza, new Sostituzione("PIASTRA PNEUMATICA N", "PN.1", "51", "52", ""), Rimossa);
                var vm = Pagina();
                Spunta(vm, "51");
                Assert.Equal(TipoConsegna.PiastraPneumatica, vm.Tipo.Valore);
                Spunta(vm, "2201");
                Assert.Equal((TipoConsegna.Guasto, 2), (vm.Tipo.Valore, vm.Righe.Count));
                vm.AzzeraCommand.Execute(null);
                vm.Tipo = Scelta(vm.Tipi, TipoConsegna.DaReintegrare);
                Spunta(vm, "51");
                Assert.Equal((TipoConsegna.DaReintegrare, StatoMateriale.DaReintegrare), (vm.Tipo.Valore, vm.Righe.Single().Stato));

                vm.AzzeraCommand.Execute(null);
                vm.Tipo = Scelta(vm.Tipi, TipoConsegna.PiastraPneumatica);
                Spunta(vm, "2201"); // questa non è una piastra
                Assert.Equal(TipoConsegna.Guasto, vm.Tipo.Valore);
                Spunta(vm, "2201", si: false);
                Assert.Equal(TipoConsegna.PiastraPneumatica, vm.Tipo.Valore);
            });
        }

        /// <summary>Con tanti pezzi si vedono i più recenti, e quelli spuntati; gli altri si chiedono.</summary>
        [Fact]
        public void Nc_TantiPezzi()
        {
            AmbienteWpfTest.Esegui(() =>
            {
                for (int n = 1; n <= 7; n++) Intervento(n, Impianti.Fiorenza, Rimossa with { SerialRimosso = $"{n}" });
                var vm = Pagina();
                Assert.Equal(["7", "6", "5", "4", "3"], Pezzi(vm));
                Assert.Equal((true, "Mostra tutti (7)"), (vm.HaAltriPezzi, vm.AltriPezzi));
                vm.TuttiCommand.Execute(null);
                Assert.Equal((7, "Mostra solo i più recenti"), (vm.Pezzi.Count, vm.AltriPezzi));
                Spunta(vm, "1");
                vm.TuttiCommand.Execute(null);
                Assert.Equal(["7", "6", "5", "4", "3", "1"], Pezzi(vm));
            });
        }

        /// <summary>Le NC si allegano dalla cartella del treno: quella che manca, o di prima dell'ultima modifica, si dice. Tolto il pezzo, se ne va anche la sua.</summary>
        [Fact]
        public void Nc_AllegaIPdf()
        {
            AmbienteWpfTest.Esegui(() =>
            {
                var i = Intervento(20, Impianti.Fiorenza, Rimossa, Rimossa with { SerialRimosso = "2202", Ticket = "1250099" });
                Attendi(_cantiere.PreparaMail(i));
                i = _cantiere.Archivio.Trova(i.Id)!;
                string[] file = [.. Enumerable.Range(0, 2).Select(n => Path.Combine(_cantiere.Treno(i), NomiFiorenza.Nc(i, i.Lavori[0], n)))];
                Assert.All(file, f => Assert.True(File.Exists(f)));
                var vm = Pagina();
                Assert.False(vm.HaNc);
                Spunta(vm, "2201");
                Spunta(vm, "2202");
                Assert.True(vm.HaNc);
                Attendi(vm.AllegaNcAsync());
                Assert.Equal((file[0], file[1], false), (vm.Allegati[0].Percorso, vm.Allegati[1].Percorso, vm.HaAvvisoAllegati));

                Spunta(vm, "2201", si: false);
                Assert.Equal(file[1], vm.Allegati.Single().Percorso);
                Spunta(vm, "2201");
                File.Delete(file[0]);
                _cantiere.Archivio.Modifica(i.Id, x => x.Con(x.Lavori[0], l => l with { Sostituzioni = [l.Sostituzioni[0], l.Sostituzioni[1] with { Revisione = "Z" }] }));
                Attendi(vm.AllegaNcAsync());
                Assert.Equal(file[1], vm.Allegati.Single().Percorso);
                Assert.Equal(["«SCHEDA ALFA»: il PDF della NC non è nella cartella del treno. Se è altrove, allegalo a mano", "«SCHEDA ALFA»: l'intervento è cambiato dopo che la NC è stata compilata, controllala"], vm.AvvisoAllegati.Split(Environment.NewLine));
                vm.Allega([Path.Combine(_sito.FullName, "altro.pdf"), _sito.FullName]); // ogni avviso resta finché c'è ciò di cui parla
                Assert.Equal(3, vm.AvvisoAllegati.Split(Environment.NewLine).Length);
                vm.TogliAllegatoCommand.Execute(vm.Allegati[0]);
                Assert.StartsWith("«SCHEDA ALFA»: il PDF", vm.AvvisoAllegati);
                Spunta(vm, "2201", si: false);
                Assert.EndsWith("è una cartella: allega i file che contiene, o un archivio .zip", vm.AvvisoAllegati);
                Assert.Single(vm.AvvisoAllegati.Split(Environment.NewLine));
            });
        }

        /// <summary>Un altro lavoro, stessa cabina e stesso giorno, con la NC sullo stesso ticket: avrebbe lo stesso nome, ma quella nella cartella non è la sua.</summary>
        [Fact]
        public void Nc_DiUnAltroIntervento_NonSiAllega()
        {
            AmbienteWpfTest.Esegui(() =>
            {
                var primo = Intervento(20, Impianti.Fiorenza, Rimossa with { Ticket = "1250099" });
                Attendi(_cantiere.PreparaMail(primo));
                _cantiere.Archivio.Aggiungi(primo with { Id = "altro", Lavori = [primo.Lavori[0] with { Ticket = "9999999", Sostituzioni = [Rimossa with { SerialRimosso = "3303", Ticket = "1250099" }] }] });
                var vm = Pagina();
                Spunta(vm, "3303");
                Attendi(vm.AllegaNcAsync());
                Assert.Empty(vm.Allegati);
                Assert.Equal("«SCHEDA ALFA»: nella cartella del treno c'è la NC di un altro intervento. Se la sua è altrove, allegala a mano", vm.AvvisoAllegati);
            });
        }

        /// <summary>
        /// Allegata la NC, nella cartella arriva quella di un altro intervento con lo stesso nome, o un programma la tiene tutta per sé: «Allega le NC» la toglie, e senza ripremerlo
        /// la bozza non si apre, nemmeno per una consegna ripresa. Tolta dagli allegati, si apre.
        /// </summary>
        [Theory]
        [InlineData(true, false)]
        [InlineData(true, true)]
        [InlineData(false, false)]
        public void Nc_AllegataEPoiDiUnAltro_NonParte(bool diUnAltro, bool ripresa)
        {
            AmbienteWpfTest.Esegui(() =>
            {
                var primo = Intervento(20, Impianti.Fiorenza, Rimossa with { Ticket = "1250099" });
                Attendi(_cantiere.PreparaMail(primo));
                var vm = Pagina(ConDestinatari());
                Spunta(vm, "2201");
                Attendi(vm.AllegaNcAsync());
                string nc = Assert.Single(vm.Allegati).Percorso;
                if (ripresa)
                {
                    vm.Conserva();
                    vm = Pagina(ConDestinatari());
                }
                FileStream? aperta = null;
                if (diUnAltro)
                {
                    foreach (string f in Directory.GetFiles(_cantiere.Treno(primo))) File.Move(f, Path.Combine(_sito.FullName, Path.GetFileName(f)));
                    var altro = _cantiere.Archivio.Aggiungi(primo with { Id = "altro", Generati = new Dictionary<string, DocumentoFatto>(), Lavori = [primo.Lavori[0] with { Ticket = "9999999", Sostituzioni = [Rimossa with { SerialRimosso = "3303", Ticket = "1250099" }] }] });
                    Attendi(_cantiere.PreparaMail(altro));
                    Assert.Contains("3303", File.ReadAllText(nc));
                }
                else aperta = new FileStream(nc, FileMode.Open, FileAccess.Read, FileShare.None);
                using (aperta)
                {
                    int prima = _posta.Aperte.Count;
                    Attendi(vm.ApriAsync());
                    Assert.Equal(prima, _posta.Aperte.Count);
                    var esito = Assert.Single(vm.Esiti);
                    Assert.Equal(TonoEsito.Errore, esito.Tono);
                    Assert.StartsWith(diUnAltro ? "«SCHEDA ALFA»: al posto della sua NC, nella cartella del treno adesso c'è quella di un altro intervento." : "«SCHEDA ALFA»: la NC è in uso in un altro programma", esito.Testo);
                    Attendi(vm.AllegaNcAsync());
                    Assert.Empty(vm.Allegati);
                    Assert.True(vm.HaAvvisoAllegati);
                    Attendi(vm.ApriAsync());
                    Assert.Equal(prima + 1, _posta.Aperte.Count);
                }
            });
        }

        /// <summary>Un programma tiene tutta per sé la NC che c'è nella cartella: di chi è non si può sapere, e non si allega. Chiuso quello, sì.</summary>
        [Fact]
        public void Nc_InUso_NonSiAllega()
        {
            AmbienteWpfTest.Esegui(() =>
            {
                var i = Intervento(20, Impianti.Fiorenza, Rimossa);
                Attendi(_cantiere.PreparaMail(i));
                i = _cantiere.Archivio.Trova(i.Id)!;
                string nc = Path.Combine(_cantiere.Treno(i), NomiFiorenza.Nc(i, i.Lavori[0], 0));
                var vm = Pagina();
                Spunta(vm, "2201");
                using (new FileStream(nc, FileMode.Open, FileAccess.Read, FileShare.None)) Attendi(vm.AllegaNcAsync());
                Assert.Empty(vm.Allegati);
                Assert.Equal("«SCHEDA ALFA»: la NC è in uso in un altro programma, e non si può controllare di quale lavoro è. Chiudila e premi di nuovo «Allega le NC»", vm.AvvisoAllegati);
                Attendi(vm.AllegaNcAsync());
                Assert.Equal((nc, false), (vm.Allegati.Single().Percorso, vm.HaAvvisoAllegati));
            });
        }

        [Fact]
        public void Vista_PezziDelleNc()
        {
            AmbienteWpfTest.Esegui(() =>
            {
                var vm = Pagina();
                var vista = new ConsegnaMaterialeView { DataContext = vm };
                Disponi(vista, 1300);
                Assert.Equal((Visibility.Visible, Visibility.Collapsed, Visibility.Collapsed), (vista.TxtSenzaPezzi.Visibility, vista.ElencoPezzi.Visibility, vista.PnlNonInviata.Visibility));
                Intervento(20, Impianti.Fiorenza, Rimossa, Rimossa with { SerialRimosso = "2202" });
                vm.Aggiorna();
                Disponi(vista, 1300);
                CheckBox Casella(int n) => Figli<CheckBox>((ContentPresenter)vista.ElencoPezzi.ItemContainerGenerator.ContainerFromIndex(n)).Single();
                var casella = Casella(1);
                casella.IsChecked = true;
                Disponi(vista, 1300);
                Assert.Equal([nameof(CheckBox), nameof(Button)], Figli<Control>((ContentPresenter)vista.ElencoPezzi.ItemContainerGenerator.ContainerFromIndex(1)).Select(c => c.GetType().Name)); // è anche l'ordine di Tab
                Assert.Same(casella, Casella(1)); // l'elenco non si rifà: chi usa la tastiera resta lì
                Assert.Equal(("2202", Visibility.Visible, Visibility.Collapsed), (vm.Righe.Single().Sn, vista.BtnAllegaNc.Visibility, vista.TxtSenzaPezzi.Visibility));
                vm.TogliCommand.Execute(vm.Righe[0]);
                Assert.False(casella.IsChecked);

                var gia = Figli<Button>((ContentPresenter)vista.ElencoPezzi.ItemContainerGenerator.ContainerFromIndex(0)).Single();
                bool Ferma(int clic)
                {
                    var premuto = new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = UIElement.PreviewMouseLeftButtonDownEvent };
                    typeof(MouseButtonEventArgs).GetProperty(nameof(MouseButtonEventArgs.ClickCount))!.SetValue(premuto, clic);
                    gia.RaiseEvent(premuto);
                    return premuto.Handled;
                }
                Assert.Equal((false, true), (Ferma(1), Ferma(2))); // con un doppio clic se ne andrebbe anche il pezzo che sale al suo posto
                gia.Command.Execute(gia.CommandParameter);
                Disponi(vista, 1300);
                Assert.Equal((1, true), (vista.ElencoPezzi.Items.Count, vista.TxtTolto.Text.Contains("2201")));
                Casella(0).IsChecked = true;
                Attendi(vm.ApriAsync());
                Assert.Equal((Visibility.Visible, Visibility.Visible), (vista.TxtSenzaPezzi.Visibility, vista.PnlNonInviata.Visibility));
                vista.DataContext = null;
            });
        }

        /// <summary>Con lo schermo al 125% o al 150% WPF arrotonda misure e margini al pixel: se non tornano, in fondo a un riquadro si perde il bordo dei campi.</summary>
        [Theory]
        [InlineData(1)]
        [InlineData(1.25)]
        [InlineData(1.5)]
        [InlineData(1.75)]
        [InlineData(2)]
        public void Vista_NienteTagliatoAOgniScala(double scala)
        {
            AmbienteWpfTest.Esegui(() =>
            {
                Intervento(20, Impianti.Camnago, Rimossa, Rimossa with { SerialRimosso = "2202" }, Rimossa with { SerialRimosso = "2203" });
                var vm = Pagina();
                vm.GiaConsegnatoCommand.Execute(vm.Pezzi[2]);
                Spunta(vm, "2201");
                vm.Tipo = Scelta(vm.Tipi, TipoConsegna.Misto);
                vm.Allega(["C:/prova/nc.pdf"]);
                var vista = new ConsegnaMaterialeView { DataContext = vm, UseLayoutRounding = true };
                foreach (double larghezza in new[] { 820.0, 1300, 1633 })
                {
                    Disponi(vista, larghezza, 2400);
                    VisualTreeHelper.SetRootDpi(vista, new DpiScale(scala, scala)); // vale per ciò che c'è già
                    Assert.All(Dentro(vista).OfType<UIElement>(), e => Assert.Equal(scala, VisualTreeHelper.GetDpi(e).DpiScaleY));
                    foreach (var e in Dentro(vista).OfType<UIElement>()) e.InvalidateMeasure();
                    Disponi(vista, larghezza, 2400);
                    string[] tagliati = [.. Dentro(vista).OfType<FrameworkElement>().Where(e => LayoutInformation.GetLayoutClip(e) is { } taglio && taglio.Bounds.Height < e.ActualHeight - 0.1)
                        .Select(e => $"{e.GetType().Name} «{e.Name}» {e.ActualHeight:0.##} -> {LayoutInformation.GetLayoutClip(e).Bounds.Height:0.##}")];
                    Assert.True(tagliati.Length == 0, $"larghezza {larghezza}: {string.Join("; ", tagliati)}");
                }
                vista.DataContext = null;
            });
        }

        [Theory]
        [InlineData(1300, 0, 2)]
        [InlineData(820, 1, 0)]
        public void Vista_AnteprimaAccantoOSotto(double larghezza, int riga, int colonna)
        {
            AmbienteWpfTest.Esegui(() =>
            {
                var vm = Pagina();
                vm.Tipo = Scelta(vm.Tipi, TipoConsegna.Misto);
                vm.Formato = Scelta(vm.Formati, FormatoConsegna.Tabella);
                vm.Righe[0].Nome = "SCHEDA ALFA";
                vm.AggiungiCommand.Execute(null);
                var vista = new ConsegnaMaterialeView { DataContext = vm };
                Disponi(vista, larghezza);
                Assert.Equal((riga, colonna), (Grid.GetRow(vista.CardAnteprima), Grid.GetColumn(vista.CardAnteprima)));
                Assert.InRange(vista.CardAnteprima.ActualWidth, 380, larghezza);
                Assert.Equal((5, 3, 2, 2), (vista.LstTipi.Items.Count, vista.LstImpianti.Items.Count, vista.LstFamiglie.Items.Count, vista.ElencoRighe.Items.Count));
                Assert.Equal((vm.Anteprima.Oggetto, vm.Anteprima.Corpo.Count), (vista.AnteprimaOggetto.Text, vista.AnteprimaCorpo.Items.Count));

                vista.TxtPosto.Text = "al binario 9";
                Assert.Equal("al binario 9", vm.Posto);
                vista.DataConsegna.SelectedDate = new DateTime(2026, 12, 5);
                Assert.Equal(new DateTime(2026, 12, 5), vm.Data);
                vista.DataContext = null;
            });
        }

        [Fact]
        public void Vista_TastieraERotella_EAnteprimaInFondo()
        {
            AmbienteWpfTest.Esegui(() =>
            {
                var vm = Pagina();
                for (int n = 0; n < 12; n++) vm.AggiungiCommand.Execute(null);
                vm.Tipo = Scelta(vm.Tipi, TipoConsegna.Misto);
                var vista = new ConsegnaMaterialeView { DataContext = vm };
                Disponi(vista, 1300);

                // Con Tab si va di campo in campo: il pulsante che toglie la riga è l'ultimo.
                var riga = (ContentPresenter)vista.ElencoRighe.ItemContainerGenerator.ContainerFromIndex(0);
                Assert.Equal(["TxtNome", "TxtPn", "TxtSn", "TxtQuantita", "CmbStato", "TxtTreno", "TxtTicket", "TxtNote", "BtnTogli"], Controlli(riga).Select(c => c.Name));

                // La rotella sopra lo stato fa scorrere la pagina, e lo stato resta quello.
                var stato = Controlli(riga).OfType<ComboBox>().Single();
                var rotella = new MouseWheelEventArgs(Mouse.PrimaryDevice, 0, -120) { RoutedEvent = UIElement.PreviewMouseWheelEvent };
                stato.RaiseEvent(rotella);
                vista.UpdateLayout();
                Assert.Equal((true, StatoMateriale.Guasto, 40d), (rotella.Handled, vm.Righe[0].Stato, vista.Scorrimento.VerticalOffset));

                // Un clic sull'altro catalogo mentre si cerca: il testo resta e si cerca lì, senza lasciare il campo.
                vm.Catalogo.Nome = "BETA";
                var pillola = (ListBoxItem)vista.LstFamiglie.ItemContainerGenerator.ContainerFromIndex(1);
                var clic = new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = Mouse.PreviewMouseDownEvent };
                pillola.RaiseEvent(clic);
                Assert.Equal((true, FamigliaTreni.Etr521, "BETA", false), (clic.Handled, vm.Famiglia.Valore, vm.Catalogo.Nome, vm.Catalogo.SenzaRisultati));
                vm.Catalogo.Annulla();

                // In fondo alla pagina l'anteprima, più alta della finestra, cresce e non finisce fuori.
                Disponi(vista, 1300, 400);
                vista.Scorrimento.ScrollToEnd();
                Disponi(vista, 1300, 400);
                double prima = vista.CardAnteprima.ActualHeight;
                foreach (var pezzo in vm.Righe) pezzo.Quantita = "boh";
                Disponi(vista, 1300, 400);
                Assert.True(vista.CardAnteprima.ActualHeight > prima + 50);
                Assert.InRange(vista.Spostamento.Y + vista.CardAnteprima.ActualHeight, 0, vista.Modulo.ActualHeight + 1);
                vista.DataContext = null;
            });
        }

        /// <summary>Il menu «Riprendi»: compare quando c'è qualcosa, e una voce rimette quella consegna. Un «_» nel nome resta un «_».</summary>
        [Fact]
        public void Vista_MenuRiprendi()
        {
            AmbienteWpfTest.Esegui(() =>
            {
                var vm = Pagina();
                var vista = new ConsegnaMaterialeView { DataContext = vm };
                using var sorgente = new HwndSource(new HwndSourceParameters("prova") { WindowStyle = 0, Width = 1300, Height = 800 }) { RootVisual = vista };
                Assert.False(vista.BtnRiprendi.IsVisible);
                foreach (string nome in new[] { "SCHEDA_ALFA", "MODULO BETA" })
                {
                    vm.Righe[0].Nome = nome;
                    vm.AzzeraCommand.Execute(null);
                }
                vista.UpdateLayout();
                Assert.True(vista.BtnRiprendi.IsVisible);

                vista.BtnRiprendi.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                Assert.True(vista.MenuRiprendi.IsOpen);
                vista.MenuRiprendi.UpdateLayout(); // senza attendere: un altro test che apre un menu chiuderebbe questo
                MenuItem[] voci = [.. Enumerable.Range(0, 2).Select(n => (MenuItem)vista.MenuRiprendi.ItemContainerGenerator.ContainerFromIndex(n))];
                Assert.Equal(["MODULO BETA", "SCHEDA_ALFA"], voci.Select(v => Testi(v).First()));
                Assert.True(voci[1].Command.CanExecute(voci[1].CommandParameter));
                voci[1].Command.Execute(voci[1].CommandParameter);
                vista.MenuRiprendi.IsOpen = false;
                Assert.Equal(("SCHEDA_ALFA", "MODULO BETA"), (vm.Righe.Single().Nome, Nomi(vm).Single()));
                vista.DataContext = null;
            });

            static IEnumerable<string> Testi(DependencyObject padre) => Enumerable.Range(0, VisualTreeHelper.GetChildrenCount(padre)).Select(n => VisualTreeHelper.GetChild(padre, n))
                .SelectMany(f => f is TextBlock t && t.Text.Length > 0 ? [t.Text] : Testi(f));
        }

        /// <summary>Tutto ciò che si legge sulla pagina: scritte e campi.</summary>
        private static IEnumerable<string> Scritte(DependencyObject padre) => Enumerable.Range(0, VisualTreeHelper.GetChildrenCount(padre)).Select(n => VisualTreeHelper.GetChild(padre, n))
            .SelectMany(f => (f switch { TextBlock t => new[] { t.Text }, TextBox c => [c.Text], _ => [] }).Concat(Scritte(f)));

        /// <summary>Tutto ciò che c'è a video, a ogni livello.</summary>
        private static IEnumerable<DependencyObject> Dentro(DependencyObject padre) => Enumerable.Range(0, VisualTreeHelper.GetChildrenCount(padre)).Select(n => VisualTreeHelper.GetChild(padre, n))
            .SelectMany(f => Dentro(f).Prepend(f));

        private static IEnumerable<T> Figli<T>(DependencyObject padre) where T : DependencyObject => Enumerable.Range(0, VisualTreeHelper.GetChildrenCount(padre)).Select(n => VisualTreeHelper.GetChild(padre, n))
            .SelectMany(f => f is T suo ? [suo] : Figli<T>(f));

        /// <summary>I controlli in cui si arriva con Tab, nell'ordine.</summary>
        private static IEnumerable<Control> Controlli(DependencyObject padre)
        {
            for (int n = 0; n < VisualTreeHelper.GetChildrenCount(padre); n++)
            {
                var figlio = VisualTreeHelper.GetChild(padre, n);
                if (figlio is TextBox or ComboBox or Button) yield return (Control)figlio;
                else foreach (var controllo in Controlli(figlio)) yield return controllo;
            }
        }

        private static void Disponi(FrameworkElement vista, double larghezza, double altezza = 1000)
        {
            for (int giro = 0; giro < 2; giro++) // il primo sceglie quante colonne
            {
                vista.Measure(new Size(larghezza, altezza));
                vista.Arrange(new Rect(0, 0, larghezza, altezza));
                vista.UpdateLayout();
            }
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
