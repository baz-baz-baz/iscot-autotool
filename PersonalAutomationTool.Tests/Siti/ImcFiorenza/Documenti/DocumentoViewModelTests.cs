using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using PersonalAutomationTool.Sites.ImcFiorenza;
using PersonalAutomationTool.Sites.ImcFiorenza.Documenti;
using PersonalAutomationTool.Sites.ImcFiorenza.Lavoro;
using PersonalAutomationTool.Sites.ImcFiorenza.Pagine;
using PersonalAutomationTool.Sites.ImcFiorenza.TimbroFirma;
using PersonalAutomationTool.Tests.Siti.ImcFiorenza.Componenti;
using PersonalAutomationTool.Tests.Siti.ImcFiorenza.TimbroFirma;
using Xunit;

namespace PersonalAutomationTool.Tests.Siti.ImcFiorenza.Documenti
{
    /// <summary>La pagina di compilazione: che cosa si salva, quando non si salva nulla, e che ciò che si è scritto non si perde.</summary>
    public sealed class DocumentoViewModelTests : IDisposable
    {
        private readonly DirectoryInfo _radice = Directory.CreateTempSubdirectory("PatTests_documento_");
        private readonly CartellaWork _work;
        private readonly DocumentoFinto _documento = new();
        private readonly ProfiloFiorenza _profilo = new();
        private readonly List<string> _anomalie = [];
        private readonly List<string> _operazioni = [];
        private string? _file;
        private bool _conferma = true;

        public DocumentoViewModelTests()
        {
            _work = new CartellaWork(Path.Combine(_radice.FullName, "sito"), () => _radice.FullName, (_, _) => { });
            _work.Assicura();
            _profilo.Carica(_radice.FullName);
            File.WriteAllText(Modello, "uno");
            _file = Path.Combine(_radice.FullName, "uscita.pdf");
        }

        public void Dispose()
        {
            try { _radice.Delete(recursive: true); } catch (IOException) { }
        }

        private string Modello => Path.Combine(_work.Blueprints, "modello.bin");

        private DocumentoViewModel Crea() => new(_documento, _work, _profilo, d => { _operazioni.Add(d); return new Niente(); }, (c, _) => _anomalie.Add(c),
            new DialoghiDocumento((_, _) => _conferma, (_, _, _) => _file, _ => null), CataloghiDiProva.Di);

        private async Task<DocumentoViewModel> Aperto()
        {
            var vm = Crea();
            await vm.MostrataAsync();
            Assert.True(vm.Pronto, vm.Messaggio);
            return vm;
        }

        private static CampoViewModel Campo(DocumentoViewModel vm, string id) => vm.Campi.Single(c => c.Campo.Id == id);

        [Fact]
        public async Task Apre_ConIValoriDelModello_NullaDaSalvare()
        {
            var vm = await Aperto();

            Assert.Equal("iniziale", Campo(vm, "a").Valore);
            Assert.Null(vm.ModificheNonSalvate);
            Assert.False(vm.HaMessaggio);
            await vm.MostrataAsync();
            Assert.Equal(1, _documento.Aperture); // tornando sulla pagina non si riapre
        }

        [Fact]
        public async Task Genera_SalvaIlPdfConIValoriScritti()
        {
            var vm = await Aperto();
            Campo(vm, "a").Valore = "scritto";
            Campo(vm, "c").Spuntata = true;
            Assert.Contains("Documento finto", vm.ModificheNonSalvate);

            await vm.GeneraAsync(".pdf");

            Assert.Equal("pdf:scritto|x|", File.ReadAllText(_file!));
            Assert.True(vm.FileApribile);
            Assert.False(vm.Errore);
            Assert.Null(vm.ModificheNonSalvate);
            Assert.Single(_operazioni);

            _file = Path.Combine(_radice.FullName, "uscita.xlsm");
            await vm.GeneraAsync(".xlsm");
            Assert.Equal("excel", File.ReadAllText(_file));
        }

        [Fact]
        public async Task Annullato_NonGenera()
        {
            var vm = await Aperto();
            _file = null;
            await vm.GeneraAsync(".pdf");

            Assert.Equal(0, _documento.Generazioni);
        }

        [Fact]
        public async Task Errore_NessunFile_CampoSegnato_TestoConservato()
        {
            var vm = await Aperto();
            Campo(vm, "a").Valore = "scritto";
            _documento.Errore = new DocumentoException("non ci sta", ["a"]);

            await vm.GeneraAsync(".pdf");

            Assert.False(File.Exists(_file));
            Assert.Equal((true, "non ci sta"), (vm.Errore, vm.Messaggio));
            Assert.True(Campo(vm, "a").InErrore);
            Assert.False(Campo(vm, "b").InErrore);
            Assert.NotNull(vm.ModificheNonSalvate);
            Campo(vm, "a").Valore = "corto";
            Assert.False(Campo(vm, "a").InErrore);
        }

        [Fact]
        public async Task DentroBlueprints_NonSalva()
        {
            var vm = await Aperto();
            _file = Path.Combine(_work.Blueprints, "uscita.pdf");
            await vm.GeneraAsync(".pdf");

            Assert.Equal(0, _documento.Generazioni);
            Assert.True(vm.Errore);
            Assert.Equal([Modello], Directory.GetFiles(_work.Blueprints));
        }

        [Fact]
        public async Task ModelloCambiato_NonGenera_RiprovaConservaIlTesto()
        {
            var vm = await Aperto();
            Campo(vm, "a").Valore = "scritto";
            File.WriteAllText(Modello, "due");

            await vm.GeneraAsync(".pdf");
            Assert.False(File.Exists(_file));
            Assert.True(vm.DaRicaricare);

            await vm.RicaricaAsync();
            Assert.Equal("scritto", Campo(vm, "a").Valore);
            await vm.GeneraAsync(".pdf");
            Assert.True(File.Exists(_file));

            File.Delete(Modello);
            await vm.MostrataAsync(); // anche solo tornando sulla pagina
            Assert.True(vm.DaRicaricare);
        }

        /// <summary>Il manutentore si presenta già scritto, finisce nel PDF e non conta come «dati non salvati».</summary>
        [Fact]
        public async Task Manutentore_DalProfilo()
        {
            Assert.Null(_profilo.Salva("Mario", "Rossi", "0012345"));
            var vm = await Aperto();

            Assert.Equal("Rossi Mario - 0012345", Campo(vm, "e").Valore);
            Assert.Null(vm.ModificheNonSalvate);
            await vm.GeneraAsync(".pdf");
            Assert.EndsWith("|Rossi Mario - 0012345", File.ReadAllText(_file!));

            Campo(vm, "a").Valore = "scritto";
            vm.SvuotaCommand.Execute(null); // un modulo pulito ha di nuovo il manutentore
            Assert.Equal("Rossi Mario - 0012345", Campo(vm, "e").Valore);
            Assert.Null(vm.ModificheNonSalvate);
        }

        /// <summary>Il campo segue il profilo finché nessuno lo tocca; il nome di un collega scritto a mano resta.</summary>
        [Fact]
        public async Task Manutentore_SegueIlProfilo_NonSeCambiatoAMano()
        {
            var vm = await Aperto();
            Assert.Equal("", Campo(vm, "e").Valore); // profilo vuoto: niente da scrivere

            _profilo.Salva("Mario", "Rossi", "");
            Assert.Equal("Rossi Mario", Campo(vm, "e").Valore);
            _profilo.Salva("Mario", "Rossi", "12345");
            Assert.Equal("Rossi Mario - 12345", Campo(vm, "e").Valore);
            Assert.Null(vm.ModificheNonSalvate);

            Campo(vm, "e").Valore = "Verdi Luca - 777";
            Assert.NotNull(vm.ModificheNonSalvate);
            _profilo.Salva("Anna", "Bianchi", "999");
            Assert.Equal("Verdi Luca - 777", Campo(vm, "e").Valore);
            await vm.RicaricaAsync();
            Assert.Equal("Verdi Luca - 777", Campo(vm, "e").Valore);

            Campo(vm, "e").Valore = ""; // svuotato di proposito: resta vuoto anche riaprendo il modello
            await vm.RicaricaAsync();
            Assert.Equal("", Campo(vm, "e").Valore);
            vm.SvuotaCommand.Execute(null);
            Assert.Equal("Bianchi Anna - 999", Campo(vm, "e").Valore);

            var campo = Campo(vm, "e");
            await vm.FermaAsync();
            _profilo.Salva("Mario", "Rossi", "12345");
            Assert.Equal("Bianchi Anna - 999", campo.Valore); // lasciato il sito, nessuno ascolta più il profilo
        }

        /// <summary>Uscendo da un campo si legge il testo come sarà nel PDF; se non si capisce, il campo diventa rosso e il testo resta.</summary>
        [Fact]
        public async Task CampoLasciato_ComeSaraNelDocumento()
        {
            var vm = await Aperto();
            var campo = Campo(vm, "a");

            campo.Valore = "breve";
            Assert.Equal("breve", campo.Valore); // mentre si scrive non cambia nulla
            campo.Lasciato();
            Assert.Equal("per esteso", campo.Valore);
            Assert.False(campo.InErrore);

            campo.Valore = "incomprensibile";
            campo.Lasciato();
            Assert.Equal("incomprensibile", campo.Valore);
            Assert.True(campo.InErrore);
            campo.Valore = "altro";
            Assert.False(campo.InErrore);
        }

        /// <summary>Se nel modello il manutentore è già scritto, il profilo non lo copre.</summary>
        [Fact]
        public async Task Manutentore_GiaNelModello_VinceIlModello()
        {
            _profilo.Salva("Mario", "Rossi", "12345");
            _documento.Manutentore = "Scritto nel modello";
            var vm = await Aperto();

            Assert.Equal("Scritto nel modello", Campo(vm, "e").Valore);
            _profilo.Salva("Anna", "Bianchi", "999");
            Assert.Equal("Scritto nel modello", Campo(vm, "e").Valore);
        }

        /// <summary>Spostata «work», il modello è lo stesso in un altro posto.</summary>
        [Fact]
        public async Task WorkSpostata_SiGeneraLoStesso()
        {
            var vm = await Aperto();
            string nuova = Path.Combine(_radice.FullName, "altrove");
            Directory.CreateDirectory(nuova);
            Directory.Move(_work.Percorso, Path.Combine(nuova, CartellaWork.NomeCartella));
            _work.ImpostaCartellaBase(nuova);

            await vm.GeneraAsync(".pdf");

            Assert.True(File.Exists(_file), vm.Messaggio);
        }

        [Fact]
        public async Task ModelloAssente_MotivoERiprova()
        {
            _documento.ErroreApertura = new DocumentoException("manca");
            var vm = Crea();
            await vm.MostrataAsync();
            Assert.False(vm.Pronto);
            Assert.Equal((true, "manca"), (vm.DaRicaricare, vm.Messaggio));

            _documento.ErroreApertura = null;
            await vm.RicaricaAsync();
            Assert.True(vm.Pronto);
            Assert.False(vm.HaMessaggio);
        }

        [Fact]
        public async Task Ricomincia_SoloSeConfermato()
        {
            var vm = await Aperto();
            Campo(vm, "a").Valore = "scritto";
            _conferma = false;
            vm.SvuotaCommand.Execute(null);
            Assert.Equal("scritto", Campo(vm, "a").Valore);

            _conferma = true;
            vm.SvuotaCommand.Execute(null);
            Assert.Equal("iniziale", Campo(vm, "a").Valore);
            Assert.Null(vm.ModificheNonSalvate);
        }

        [Fact]
        public async Task LasciandoIlSito_LAperturaSiInterrompe()
        {
            _documento.Blocca = true;
            var vm = Crea();
            var apertura = vm.MostrataAsync();
            Assert.True(vm.InCorso);

            await vm.FermaAsync().WaitAsync(TimeSpan.FromSeconds(5));

            Assert.True(apertura.IsCompleted);
            Assert.False(vm.InCorso);
            Assert.Empty(_anomalie);
        }

        /// <summary>I campi a video stanno dove staranno nel PDF, e ciò che si scrive nel controllo è ciò che si genera.</summary>
        [Fact]
        public void Pagina_CampiAlLoroPosto_LaRotellaNonCambiaUnMenu()
        {
            AmbienteWpfTest.Esegui(() =>
            {
                var vm = Crea();
                var vista = new DocumentoView { DataContext = vm };
                var apertura = vm.MostrataAsync();
                AttendiSulThreadWpf(apertura);
                Assert.True(vm.Pronto, vm.Messaggio);
                vista.Measure(new Size(1000, 900));
                vista.Arrange(new Rect(0, 0, 1000, 900));
                vista.UpdateLayout();

                var pagina = Discendenti<Canvas>(vista).Single(c => c.Children.Count == vm.Campi.Count);
                var testi = Discendenti<TextBox>(vista).ToList();
                Assert.Equal(["a", "b", "e"], testi.Select(t => ((CampoViewModel)t.DataContext).Campo.Id));
                Assert.Equal("c", ((CampoViewModel)Discendenti<CheckBox>(vista).Single().DataContext).Campo.Id);
                var menu = Discendenti<ComboBox>(vista).Single();
                Assert.Equal(new Rect(100, 60, 80, 12), menu.TransformToAncestor(pagina).TransformBounds(new Rect(menu.RenderSize)));
                Assert.Equal(new Rect(0, 20, 10, 10), testi[1].TransformToAncestor(pagina).TransformBounds(new Rect(testi[1].RenderSize)));

                testi[1].Text = "dalla casella";
                Assert.Equal("dalla casella", Campo(vm, "b").Valore);

                void Lascia(IInputElement? verso) => testi[1].RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, 0, testi[1], verso) { RoutedEvent = Keyboard.LostKeyboardFocusEvent });
                testi[1].Text = "breve";
                Lascia(verso: null); // un'altra finestra in primo piano: si sta ancora scrivendo
                Assert.Equal("breve", Campo(vm, "b").Valore);
                Lascia(verso: menu);
                Assert.Equal("per esteso", testi[1].Text);

                Discendenti<CheckBox>(vista).Single().IsChecked = true;
                Assert.Equal(CampoDocumento.Spuntata, Campo(vm, "c").Valore);

                // Tutto il menu risponde al clic, freccia compresa: lo stile dell'app dà ai ToggleButton una larghezza fissa.
                Assert.Empty(new[] { 0.02, 0.25, 0.5, 0.75, 0.98 }.Where(x =>
                {
                    var colpito = VisualTreeHelper.HitTest(menu, new Point(menu.ActualWidth * x, menu.ActualHeight / 2))?.VisualHit;
                    while (colpito is not null and not ToggleButton) colpito = VisualTreeHelper.GetParent(colpito);
                    return colpito is null;
                }));

                var rotella = new MouseWheelEventArgs(Mouse.PrimaryDevice, 0, -120) { RoutedEvent = UIElement.PreviewMouseWheelEvent };
                menu.RaiseEvent(rotella);
                Assert.True(rotella.Handled);
                Assert.Equal("due", Campo(vm, "d").Valore);
                menu.SelectedItem = "tre";
                Assert.Equal("tre", Campo(vm, "d").Valore);
                vista.DataContext = null;
            });
        }

        private static void AttendiSulThreadWpf(Task compito)
        {
            var attesa = new DispatcherFrame();
            _ = compito.ContinueWith(_ => attesa.Continue = false, TaskScheduler.Default);
            Dispatcher.PushFrame(attesa);
        }

        private static IEnumerable<T> Discendenti<T>(DependencyObject radice) where T : DependencyObject
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(radice); i++)
            {
                var figlio = VisualTreeHelper.GetChild(radice, i);
                if (figlio is T trovato) yield return trovato;
                foreach (var altro in Discendenti<T>(figlio)) yield return altro;
            }
        }

        // ------------------------------------------------------------------ dentro un intervento

        private readonly List<(byte[] Pdf, IReadOnlyDictionary<string, string> Correzioni)> _salvati = [];
        private bool _firmato;

        private CollegamentoDocumento Collegamento(Dictionary<string, string> dati, Dictionary<string, string>? correzioni = null, Action? torna = null) =>
            new("Report Cab1 · SR1250031", dati, correzioni ?? [], Path.Combine(_work.Percorso, "ETR", "Report.pdf"), () => _firmato ? ["«Report.pdf» è stato modificato dopo averlo generato: di solito è la firma."] : [], (generato, scritte, _) => _salvati.Add((generato.Pdf, scritte)), torna ?? (() => { })) { DiAdesso = () => Collegamento(dati, correzioni, torna) };

        /// <summary>I dati dell'intervento riempiono la pagina; ciò che si corregge torna all'intervento, e solo quello.</summary>
        [Fact]
        public async Task Collegato_SalvaNellIntervento_ConLeSoleCorrezioni()
        {
            var vm = Crea();
            bool tornato = false;
            _file = null; // non chiede dove salvare

            Assert.True(await vm.CollegaAsync(Collegamento(new() { ["a"] = "breve", ["d"] = "tre", ["inesistente"] = "x" }, new() { ["b"] = "a mano" }, () => tornato = true)));

            Assert.Equal((true, "Report Cab1 · SR1250031", "Salva nell'intervento"), (vm.Collegato, vm.Collegamento, vm.TestoGeneraPdf));
            Assert.Equal(("breve", "a mano", "tre"), (Campo(vm, "a").Valore, Campo(vm, "b").Valore, Campo(vm, "d").Valore));
            Assert.Null(vm.ModificheNonSalvate);

            Campo(vm, "a").Valore = "per esteso"; // passando dal campo si riscrive da sé: non è una correzione
            Assert.Null(vm.ModificheNonSalvate);
            Campo(vm, "c").Spuntata = true;
            Assert.NotNull(vm.ModificheNonSalvate);
            await vm.GeneraAsync(".pdf");

            Assert.False(vm.Errore, vm.Messaggio);
            Assert.Equal(new Dictionary<string, string> { ["b"] = "a mano", ["c"] = "x" }, _salvati.Single().Correzioni);
            Assert.Equal("pdf:per esteso|x|a mano", System.Text.Encoding.UTF8.GetString(_salvati[0].Pdf));
            Assert.Null(vm.ModificheNonSalvate);
            vm.TornaCommand.Execute(null);
            Assert.True(tornato);

            vm.SvuotaCommand.Execute(null); // via le correzioni, restano i dati dell'intervento
            Assert.Equal(("breve", "", false), (Campo(vm, "a").Valore, Campo(vm, "b").Valore, Campo(vm, "c").Spuntata));
            vm.ScollegaCommand.Execute(null);
            Assert.Equal((false, "iniziale", "due"), (vm.Collegato, Campo(vm, "a").Valore, Campo(vm, "d").Valore));
        }

        [Fact]
        public async Task Collegato_GiaFirmato_PrimaSiChiede()
        {
            var vm = await Aperto();
            await vm.CollegaAsync(Collegamento(new() { ["a"] = "dato" }));
            (_firmato, _conferma) = (true, false);
            await vm.GeneraAsync(".pdf");
            Assert.Empty(_salvati);
            _conferma = true;
            await vm.GeneraAsync(".pdf");
            Assert.Single(_salvati);
        }

        // ------------------------------------------------------------------
        // Timbro e firma
        // ------------------------------------------------------------------

        [Fact]
        public async Task Timbro_InAnteprimaENelDocumento_SoloConLeImpostazioni()
        {
            _documento.Spazio = new SpazioTimbro(new Rect(300, 600, 160, 22), 620, "Arial", 10, Grassetto: false);
            _profilo.Salva("Anna", "Bianchi", "ab1234");
            var vm = await Aperto();
            Assert.StartsWith("Firma PNG non configurata", vm.Avvisi);
            Assert.Equal(("AB1234", null), (vm.AnteprimaTimbro!.Timbro.Cid, vm.AnteprimaTimbro.Timbro.Firma));

            Assert.Null(_profilo.SalvaFirma(FirmaDiProva.Immagine())); // dalle Impostazioni, con la pagina aperta
            Assert.False(vm.HaAvvisi);
            Assert.True(vm.AnteprimaTimbro!.Firma.Left > vm.AnteprimaTimbro.Cid.Right);
            await vm.GeneraAsync(".pdf");
            Assert.Equal("AB1234", _documento.Timbro!.Cid);
            Assert.NotNull(_documento.Timbro.Firma);
            Assert.Contains("CID e firma nel riquadro di ISCOT", vm.Messaggio);
        }

        [Fact]
        public async Task Timbro_InterventoDiUnAltro_Niente()
        {
            _documento.Spazio = new SpazioTimbro(new Rect(300, 600, 160, 22), 620, "Arial", 10, Grassetto: false);
            _profilo.Salva("Anna", "Bianchi", "ab1234");
            _profilo.SalvaFirma(FirmaDiProva.Immagine());
            var vm = await Aperto();
            Assert.NotNull(vm.AnteprimaTimbro);

            await vm.CollegaAsync(Collegamento([]) with { Proprio = () => false });
            Assert.Null(vm.AnteprimaTimbro);
            Assert.Contains("altro tecnico", vm.Avvisi);
            await vm.GeneraAsync(".pdf");
            Assert.True(_documento.Timbro!.Assente);
        }

        /// <summary>Se il riquadro di ISCOT non si riconosce si chiede: o senza firma, o niente.</summary>
        [Fact]
        public async Task Timbro_RiquadroNonRiconosciuto_SiChiede()
        {
            _documento.ProblemaTimbro = "CID e firma non inseriti: il riquadro è di HR-STS.";
            _profilo.Salva("Anna", "Bianchi", "ab1234");
            var vm = await Aperto();
            Assert.Null(vm.AnteprimaTimbro);
            Assert.Contains("HR-STS", vm.Avvisi);

            _conferma = false;
            await vm.GeneraAsync(".pdf");
            Assert.Equal(0, _documento.Generazioni);
            _conferma = true;
            await vm.GeneraAsync(".pdf");
            Assert.True(_documento.Timbro!.Assente);
        }

        /// <summary>Aprire un altro documento non butta via ciò che si stava scrivendo senza chiederlo.</summary>
        [Fact]
        public async Task Collega_ConDatiNonSalvati_PrimaSiChiede()
        {
            var vm = await Aperto();
            Campo(vm, "a").Valore = "scritto";
            _conferma = false;
            Assert.False(await vm.CollegaAsync(Collegamento(new() { ["a"] = "dato" })));
            Assert.Equal(("scritto", false), (Campo(vm, "a").Valore, vm.Collegato));
            _conferma = true;
            Assert.True(await vm.CollegaAsync(Collegamento(new() { ["a"] = "dato" })));
            Assert.Equal("dato", Campo(vm, "a").Valore);
        }

        private sealed class Niente : IDisposable
        {
            public void Dispose() { }
        }

        internal sealed class DocumentoFinto : IDocumento
        {
            public int Aperture, Generazioni;
            public Exception? Errore, ErroreApertura;
            public bool Blocca;
            public string Manutentore = string.Empty;
            public SpazioTimbro? Spazio;
            public string? ProblemaTimbro;
            public TimbroIscot? Timbro;

            public bool ConTimbro => Spazio is not null || ProblemaTimbro is not null;

            public string Titolo => "Documento finto";
            public string? EstensioneExcel => ".xlsm";
            public string? Riscrivi(CampoDocumento campo, string testo) => testo == "incomprensibile" ? null : testo.Replace("breve", "per esteso");
            public double? Corpo(CampoDocumento campo, string testo) => testo.Length > 50 ? null : 10;
            public string? Avviso(CampoDocumento campo, string valore) => null;
            public string NomeProposto(IReadOnlyDictionary<string, string> valori) => "nome";

            public async Task<ModelloAperto> ApriAsync(string blueprints, CancellationToken annullamento)
            {
                if (Blocca) await Task.Delay(Timeout.Infinite, annullamento);
                if (ErroreApertura is not null) throw ErroreApertura;
                Aperture++;
                string file = Path.Combine(blueprints, "modello.bin");
                byte[] contenuto = File.ReadAllBytes(file);
                var pagina = BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgr32, null, new byte[4], 4);
                pagina.Freeze();
                return new ModelloAperto(file, contenuto, Convert.ToHexString(SHA256.HashData(contenuto)), pagina, new Size(595, 842),
                [
                    new CampoDocumento("a", "Primo", TipoCampo.Testo, new Rect(0, 0, 10, 10)) { Iniziale = "iniziale" },
                    new CampoDocumento("b", "Secondo", TipoCampo.Testo, new Rect(0, 20, 10, 10)),
                    new CampoDocumento("c", "Casella", TipoCampo.Casella, new Rect(0, 40, 10, 10)),
                    new CampoDocumento("e", "Manutentore", TipoCampo.Testo, new Rect(0, 80, 10, 10)) { DalProfilo = p => p.Manutentore, Iniziale = Manutentore },
                    new CampoDocumento("d", "Menu", TipoCampo.Scelta, new Rect(100, 60, 80, 12)) { Iniziale = "due", Scelte = ["", "uno", "due", "tre"] },
                ]) { SpazioTimbro = Spazio, ProblemaTimbro = ProblemaTimbro };
            }

            public Task<DocumentoGenerato> GeneraAsync(ModelloAperto modello, IReadOnlyDictionary<string, string> valori, TimbroIscot timbro, CancellationToken annullamento)
            {
                Generazioni++;
                if (Errore is not null) throw Errore;
                Timbro = timbro;
                return Task.FromResult(new DocumentoGenerato(System.Text.Encoding.UTF8.GetBytes($"pdf:{valori["a"]}|{valori["c"]}|{valori["b"]}" + (valori["e"].Length > 0 ? $"|{valori["e"]}" : "")), "excel"u8.ToArray()) { Timbro = timbro });
            }
        }
    }
}
