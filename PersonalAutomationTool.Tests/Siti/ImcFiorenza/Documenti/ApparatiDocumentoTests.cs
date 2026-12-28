using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PersonalAutomationTool.Shell.Infrastruttura;
using PersonalAutomationTool.Sites.ImcFiorenza;
using PersonalAutomationTool.Sites.ImcFiorenza.Componenti;
using PersonalAutomationTool.Sites.ImcFiorenza.Documenti;
using PersonalAutomationTool.Sites.ImcFiorenza.Lavoro;
using PersonalAutomationTool.Sites.ImcFiorenza.Pagine;
using PersonalAutomationTool.Sites.ImcFiorenza.TimbroFirma;
using PersonalAutomationTool.Tests.Siti.ImcFiorenza.Componenti;
using Xunit;

namespace PersonalAutomationTool.Tests.Siti.ImcFiorenza.Documenti
{
    /// <summary>«Sostituzione componenti» nelle pagine della NC e del foglio di lavoro: il catalogo segue il treno, e nome e PN finiscono nelle celle giuste.</summary>
    public sealed class ApparatiDocumentoTests : IDisposable
    {
        private const string Treno522 = "ETR521CAB1FNM", Treno521 = "ETR521CAB1TN";

        private readonly DirectoryInfo _radice = Directory.CreateTempSubdirectory("PatTests_apparati_");
        private readonly CartellaWork _work;
        private readonly ProfiloFiorenza _profilo = new();
        private readonly List<string> _domande = [];
        private Func<FamigliaTreni, CatalogoComponenti?> _cataloghi = CataloghiDiProva.Di;
        private bool _conferma = true;

        public ApparatiDocumentoTests()
        {
            _work = new CartellaWork(Path.Combine(_radice.FullName, "sito"), () => _radice.FullName, (_, _) => { });
            _work.Assicura();
            _profilo.Carica(_radice.FullName);
        }

        public void Dispose()
        {
            try { _radice.Delete(recursive: true); } catch (IOException) { }
        }

        private async Task<(DocumentoViewModel Vm, Modulo Documento)> Apri(ComponentiDocumento dove)
        {
            var documento = new Modulo(dove);
            var vm = new DocumentoViewModel(documento, _work, _profilo, _ => new MemoryStream(), (_, _) => { },
                new DialoghiDocumento((_, domanda) => { _domande.Add(domanda); return _conferma; }, (_, _, _) => Path.Combine(_radice.FullName, "uscita.pdf"), _ => null), f => _cataloghi(f));
            await vm.MostrataAsync();
            Assert.True(vm.Pronto, vm.Messaggio);
            return (vm, documento);
        }

        private Task<(DocumentoViewModel Vm, Modulo Documento)> Nc() => Apri(NcManuale.Apparati);

        private static CampoViewModel Campo(DocumentoViewModel vm, string id) => vm.Campi.Single(c => c.Campo.Id == id);

        private static void Treno(DocumentoViewModel vm, string treno)
        {
            var campo = vm.Campi.Single(c => c.Campo.Id is "E3" or "D10");
            campo.Valore = treno;
            vm.Lasciato(campo);
        }

        private static void Scegli(SceltaComponenteViewModel riga, string testo)
        {
            riga.Nome = testo;
            Assert.True(riga.Conferma());
        }

        private static string Valori(DocumentoViewModel vm, params string[] campi) => string.Join('|', campi.Select(c => Campo(vm, c).Valore));

        [Fact]
        public async Task Nc_IlCatalogoSegueIlTreno_ENomeEPnVannoNelleCelle()
        {
            var (vm, documento) = await Nc();
            var riga = Assert.Single(vm.Apparati!.Righe);
            Assert.Equal((false, false, SceltaComponenteViewModel.SenzaTreno, "Nessun catalogo: manca il treno"), (vm.Apparati.HaCatalogo, riga.Abilitato, riga.Guida, vm.Apparati.Catalogo));

            Treno(vm, Treno522);
            Assert.Equal(("Catalogo attivo: ETR 421/522", true), (vm.Apparati.Catalogo, riga.Abilitato));
            riga.Apri();
            Assert.DoesNotContain(riga.Risultati, v => v.Nome == CataloghiDiProva.Solo521);
            Scegli(riga, "alfa");
            Assert.Equal("SCHEDA ALFA|AL.100", Valori(vm, "B11", "C11"));
            Assert.NotNull(vm.ModificheNonSalvate);
            Assert.True(Campo(vm, "B11").DalCatalogo && Campo(vm, "C11").DalCatalogo && !Campo(vm, "D11").DalCatalogo);

            await vm.GeneraAsync(".pdf");
            Assert.False(vm.Errore, vm.Messaggio);
            Assert.Equal(("SCHEDA ALFA", "AL.100"), (documento.Valori!["B11"], documento.Valori["C11"]));

            riga.Svuota();
            Assert.Equal("|", Valori(vm, "B11", "C11"));
        }

        /// <summary>Tre righe; il nome come lo scrive il foglio, il PN anche fra i pezzi installati, dove si può cambiare con uno ammesso.</summary>
        [Fact]
        public async Task Foglio_TreRighe_EPnInstallato()
        {
            var (vm, documento) = await Apri(FoglioLavoro.Apparati);
            Treno(vm, "ETR522 (521-S1) - 017 - Cab1");
            Assert.Equal(["Componente 1", "Componente 2", "Componente 3"], vm.Apparati!.Righe.Select(r => r.Titolo));
            Scegli(vm.Apparati.Righe[0], "piastra pneumatica r");
            Scegli(vm.Apparati.Righe[2], "alfa");
            Assert.Equal("Piastra Pneumatica R|2/563062|2/563062", Valori(vm, "B40", "D40", "H40"));
            Assert.Equal("|", Valori(vm, "B41", "D41"));
            Assert.Equal("Scheda ALFA|AL.100", Valori(vm, "B42", "D42"));
            Assert.Equal("PIASTRA PNEUMATICA R", vm.Apparati.Righe[0].Nome); // nel campo di ricerca resta quello del catalogo

            Campo(vm, "H42").Valore = "BE.200";
            await vm.GeneraAsync(".pdf");
            Assert.Null(documento.Valori);
            Assert.Contains("P/N installato: «Scheda ALFA» (P/N BE.200) non è nel catalogo ETR 421/522", vm.Messaggio);
            Assert.Equal(["H42"], vm.Campi.Where(c => c.DaCorreggere).Select(c => c.Campo.Id));

            Campo(vm, "H42").Valore = "AL.100";
            await vm.GeneraAsync(".pdf");
            Assert.False(vm.Errore, vm.Messaggio);
        }

        [Fact]
        public async Task CambioTreno_ApparatoEstraneo_SiToglieSoloSeConfermato()
        {
            var (vm, _) = await Nc();
            Treno(vm, Treno522);
            Scegli(vm.Apparati!.Righe[0], "alfa");
            Campo(vm, "D11").Valore = "111";

            _conferma = false;
            Treno(vm, Treno521);
            Assert.Contains("SCHEDA ALFA (P/N AL.100)", Assert.Single(_domande));
            Assert.Equal($"{Treno522}|SCHEDA ALFA|AL.100|111", Valori(vm, "E3", "B11", "C11", "D11")); // torna il treno di prima
            Assert.Equal("Catalogo attivo: ETR 421/522", vm.Apparati.Catalogo);

            _conferma = true;
            Treno(vm, Treno521);
            Assert.Equal((2, $"{Treno521}||||"), (_domande.Count, Valori(vm, "E3", "B11", "C11", "D11", "F11")));
            Assert.Equal(("Catalogo attivo: ETR 521", "", false), (vm.Apparati.Catalogo, vm.Apparati.Righe[0].Nome, vm.Apparati.Righe[0].HaErrore));
            vm.Apparati.Righe[0].Nome = "alfa";
            Assert.True(vm.Apparati.Righe[0].SenzaRisultati);
        }

        [Fact]
        public async Task CambioTreno_ApparatoInEntrambi_ResataSenzaChiedere()
        {
            var (vm, _) = await Nc();
            Treno(vm, Treno522);
            Scegli(vm.Apparati!.Righe[0], "pneumatica n");
            Treno(vm, "ETR421CAB2TN"); // stessa famiglia
            Treno(vm, Treno521); // un'altra, che ha la stessa piastra
            Treno(vm, ""); // si sta riscrivendo
            Treno(vm, Treno521);
            Assert.Empty(_domande);
            Assert.Equal("PIASTRA PNEUMATICA N|2/563062", Valori(vm, "B11", "C11"));
            Assert.Equal("Catalogo attivo: ETR 521", vm.Apparati.Catalogo);
        }

        /// <summary>Il treno si può cambiare e premere subito «Genera», senza lasciare il campo: la domanda arriva lo stesso, e nulla esce con il PN sbagliato.</summary>
        [Fact]
        public async Task Genera_ConIlTrenoAppenaCambiato_PrimaSiControlla()
        {
            var (vm, documento) = await Nc();
            Treno(vm, Treno522);
            Scegli(vm.Apparati!.Righe[0], "alfa");
            Campo(vm, "E3").Valore = Treno521;
            await vm.GeneraAsync(".pdf");
            Assert.Single(_domande);
            Assert.Equal(("", ""), (documento.Valori!["B11"], documento.Valori["C11"]));
        }

        [Fact]
        public async Task Genera_ApparatoNonDelCatalogo_NessunDocumento()
        {
            var (vm, documento) = await Nc();
            Campo(vm, "B11").Valore = "SCHEDA ALFA";
            Campo(vm, "C11").Valore = "AL.100";
            await vm.GeneraAsync(".pdf");
            Assert.Contains("non si capisce di quale treno è", vm.Messaggio);
            Assert.True(Campo(vm, "E3").DaCorreggere);

            Treno(vm, Treno522);
            Assert.Empty(_domande); // in quel catalogo c'è
            Campo(vm, "C11").Valore = "AL.999";
            await vm.GeneraAsync(".pdf");
            Assert.Equal("Documento non generato. «SCHEDA ALFA» (P/N AL.999) non è nel catalogo ETR 421/522: sceglilo dall'elenco.", vm.Messaggio);
            Assert.Equal(["B11", "C11"], vm.Campi.Where(c => c.DaCorreggere).Select(c => c.Campo.Id));

            _cataloghi = _ => null;
            await vm.GeneraAsync(".pdf");
            Assert.Contains("il catalogo ETR 421/522 non c'è ancora", vm.Messaggio);
            Assert.Null(documento.Valori);
        }

        /// <summary>«NULLA RISCONTRATO» non è un pezzo: come nel foglio, «###» in PN, seriali e revisione. Scegliendo un pezzo si tolgono.</summary>
        [Fact]
        public async Task VoceSpeciale_TreCancelletti()
        {
            var (vm, _) = await Nc();
            Treno(vm, Treno522);
            var riga = vm.Apparati!.Righe[0];
            Scegli(riga, "nulla");
            Assert.Equal("NULLA RISCONTRATO|###|###|###|###", Valori(vm, "B11", "C11", "D11", "E11", "F11"));
            Scegli(riga, "alfa");
            Assert.Equal("SCHEDA ALFA|AL.100|||", Valori(vm, "B11", "C11", "D11", "E11", "F11"));
        }

        /// <summary>Salvato un apparato nell'intervento, i dati di partenza della pagina sono quelli nuovi: ricominciando non torna quello di prima.</summary>
        [Fact]
        public async Task Collegato_DopoIlSalvataggio_RicominciaDaiDatiNuovi()
        {
            var (vm, _) = await Nc();
            var dati = new Dictionary<string, string> { ["E3"] = Treno522, ["B11"] = "SCHEDA ALFA", ["C11"] = "AL.100", ["D11"] = "111" };
            IReadOnlyDictionary<string, string>? salvate = null;
            var collegamento = new CollegamentoDocumento("NC", dati, new Dictionary<string, string>(), Path.Combine(_radice.FullName, "nc.pdf"), () => [], (_, correzioni, _) => salvate = correzioni, () => { }) { DiAdesso = () => null };
            collegamento = collegamento with
            {
                DiAdesso = () => salvate is null ? collegamento : collegamento with { Dati = new Dictionary<string, string>(dati) { ["B11"] = "PIASTRA", ["C11"] = "1" } },
            };
            Assert.True(await vm.CollegaAsync(collegamento));
            var riga = vm.Apparati!.Righe[0];
            Assert.Equal(("SCHEDA ALFA", "AL.100"), (riga.Nome, riga.Pn));
            riga.Pn = "1";
            Scegli(riga, "PIASTRA");
            await vm.GeneraAsync(".pdf");
            Assert.False(vm.Errore, vm.Messaggio);
            Assert.Equal(("PIASTRA", "1"), (salvate!["B11"], salvate["C11"]));

            Campo(vm, "D11").Valore = "999";
            vm.SvuotaCommand.Execute(null);
            Assert.Equal("PIASTRA|1|111", Valori(vm, "B11", "C11", "D11"));
            Assert.Equal("PIASTRA", riga.Nome);
        }

        [Fact]
        public async Task CatalogoCheArrivaDopo_SiUsaSubito()
        {
            _cataloghi = _ => null;
            var (vm, _) = await Nc();
            Treno(vm, Treno522);
            Assert.Equal(("Catalogo ETR 421/522 da caricare", false), (vm.Apparati!.Catalogo, vm.Apparati.Righe[0].Abilitato));
            _cataloghi = CataloghiDiProva.Di;
            vm.RileggiCataloghi();
            Assert.Equal(("Catalogo attivo: ETR 421/522", true), (vm.Apparati.Catalogo, vm.Apparati.Righe[0].Abilitato));
        }

        private CollegamentoDocumento Collegamento(Dictionary<string, string> dati, Dictionary<string, string>? correzioni = null, Action<IReadOnlyDictionary<string, string>>? salva = null) =>
            new("Report", dati, correzioni ?? [], Path.Combine(_radice.FullName, "report.pdf"), () => [], (_, scritte, _) => salva?.Invoke(scritte), () => { }) { DiAdesso = () => Collegamento(dati, correzioni, salva) };

        /// <summary>
        /// Il Report di un intervento ha gli apparati dai «Dati»: niente riquadro sopra la pagina, e una vecchia correzione su nome e PN non conta più, perché
        /// da qui non si potrebbe togliere. Seriali e revisione si correggono ancora. Da solo il foglio ha il riquadro, e la NC sempre.
        /// </summary>
        [Fact]
        public async Task Foglio_DiUnIntervento_GliApparatiVengonoDaiDati()
        {
            var (vm, documento) = await Apri(FoglioLavoro.Apparati);
            Assert.True(vm.HaApparati);
            Assert.Contains("qui sopra", Campo(vm, "B40").Suggerimento);

            IReadOnlyDictionary<string, string>? salvate = null;
            Dictionary<string, string> dati = new() { ["D10"] = "ETR522 (521-S1) - 017 - Cab1", ["B40"] = "Scheda ALFA", ["D40"] = "AL.100", ["H40"] = "AL.100", ["F40"] = "111" };
            var cambiate = new List<string?>();
            vm.PropertyChanged += (_, e) => cambiate.Add(e.PropertyName);
            await vm.CollegaAsync(Collegamento(dati, new() { ["B40"] = "", ["D40"] = "2/563062", ["F40"] = "999" }, c => salvate = c));
            Assert.False(vm.HaApparati);
            Assert.Contains(nameof(vm.HaApparati), cambiate);
            Assert.Equal("Scheda ALFA|AL.100|999", Valori(vm, "B40", "D40", "F40"));
            Assert.Equal("B40: si sceglie nei «Dati» dell'intervento", Campo(vm, "B40").Suggerimento);
            Assert.Null(vm.ModificheNonSalvate);

            await vm.GeneraAsync(".pdf");
            Assert.False(vm.Errore, vm.Messaggio);
            Assert.Equal("Scheda ALFA", documento.Valori!["B40"]);
            Assert.Equal(["F40"], salvate!.Keys); // le vecchie correzioni sugli apparati se ne vanno salvando

            _cataloghi = _ => CataloghiDiProva.Crea(FamigliaTreni.Etr421522, ("MODULO BETA", "BE.200"));
            await vm.GeneraAsync(".pdf");
            Assert.EndsWith("Gli apparati si scelgono nei «Dati» dell'intervento.", vm.Messaggio);

            vm.ScollegaCommand.Execute(null);
            Assert.True(vm.HaApparati);
            Assert.Contains("qui sopra", Campo(vm, "B40").Suggerimento);

            var (nc, _) = await Nc();
            await nc.CollegaAsync(Collegamento(new() { ["E3"] = Treno522 }));
            Assert.True(nc.HaApparati);
        }

        /// <summary>La pagina vera: il riquadro sta sopra il documento, e le celle che riempie non si scrivono a mano.</summary>
        [Fact]
        public void Vista_RiquadroEBadge() => AmbienteWpfTest.Esegui(() =>
        {
            var vm = Apri(NcManuale.Apparati).GetAwaiter().GetResult().Vm;
            Treno(vm, Treno522);
            var vista = new DocumentoView { DataContext = vm };
            vista.Measure(new Size(1000, 1400));
            vista.Arrange(new Rect(0, 0, 1000, 1400));
            vista.UpdateLayout();
            Assert.Equal((Visibility.Visible, 1), (vista.RiquadroComponenti.Visibility, vista.ElencoComponenti.Items.Count));
            Assert.Contains(Discendenti(vista).OfType<TextBlock>(), t => t.Text == "Catalogo attivo: ETR 421/522" && t.IsVisible | t.ActualWidth > 0);
            var picker = Discendenti(vista).OfType<ComponentSearchPicker>().Single();
            Assert.True(picker.TxtNome.ActualWidth > 250 && picker.TxtPn.ActualWidth > 150);
            Assert.Equal(["B11", "C11"], Discendenti(vista).OfType<TextBox>().Where(t => t.IsReadOnly && t.DataContext is CampoViewModel).Select(t => ((CampoViewModel)t.DataContext).Campo.Id));

            var foglio = Apri(FoglioLavoro.Apparati).GetAwaiter().GetResult().Vm;
            vista.DataContext = foglio;
            vista.UpdateLayout();
            Assert.Equal(Visibility.Visible, vista.RiquadroComponenti.Visibility);
            Assert.True(foglio.CollegaAsync(Collegamento(new() { ["D10"] = "ETR522 (521-S1) - 017 - Cab1" })).GetAwaiter().GetResult());
            vista.UpdateLayout();
            Assert.Equal(Visibility.Collapsed, vista.RiquadroComponenti.Visibility);
        });

        private static IEnumerable<DependencyObject> Discendenti(DependencyObject padre)
        {
            for (int n = 0; n < VisualTreeHelper.GetChildrenCount(padre); n++)
            {
                var figlio = VisualTreeHelper.GetChild(padre, n);
                yield return figlio;
                foreach (var altro in Discendenti(figlio)) yield return altro;
            }
        }

        /// <summary>Un modulo con i soli campi degli apparati e del treno.</summary>
        private sealed class Modulo(ComponentiDocumento dove) : IDocumento
        {
            public IReadOnlyDictionary<string, string>? Valori { get; private set; }
            public string Titolo => "Modulo";
            public string? EstensioneExcel => null;
            public ComponentiDocumento? Componenti => dove;
            public double? Corpo(CampoDocumento campo, string testo) => 10;
            public string? Riscrivi(CampoDocumento campo, string testo) => testo;
            public string? Avviso(CampoDocumento campo, string valore) => null;
            public string NomeProposto(IReadOnlyDictionary<string, string> valori) => "modulo";

            public Task<ModelloAperto> ApriAsync(string blueprints, CancellationToken annullamento)
            {
                var pagina = BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgr32, null, new byte[4], 4);
                pagina.Freeze();
                string[] campi = [dove.Treno, .. dove.Righe.SelectMany(r => r.Tutti)];
                string file = Path.Combine(blueprints, "modulo.txt");
                File.WriteAllText(file, "modulo");
                byte[] contenuto = File.ReadAllBytes(file);
                return Task.FromResult(new ModelloAperto(file, contenuto, ContenutoLetto.CalcolaImpronta(contenuto), pagina, new Size(595, 842),
                    [.. campi.Select((c, n) => new CampoDocumento(c, c, TipoCampo.Testo, new Rect(10, 10 + (20 * n), 100, 15)))]));
            }

            public Task<DocumentoGenerato> GeneraAsync(ModelloAperto modello, IReadOnlyDictionary<string, string> valori, TimbroIscot timbro, CancellationToken annullamento)
            {
                Valori = new Dictionary<string, string>(valori);
                return Task.FromResult(new DocumentoGenerato(Encoding.UTF8.GetBytes("pdf"), null));
            }
        }
    }
}
