using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using PersonalAutomationTool.Sites.ImcFiorenza;
using PersonalAutomationTool.Sites.ImcFiorenza.TimbroFirma;
using Xunit;

namespace PersonalAutomationTool.Tests.Siti.ImcFiorenza.TimbroFirma
{
    /// <summary>CID e firma nelle Impostazioni: restano nella cartella del sito, e valgono anche quando il file scelto non c'è più.</summary>
    public sealed class TimbroFirmaImpostazioniTests : IDisposable
    {
        private readonly DirectoryInfo _radice = Directory.CreateTempSubdirectory("PatTests_timbro_");
        private readonly ProfiloFiorenza _profilo = new();
        private readonly List<string> _anomalie = [], _domande = [];
        private string? _scelto;
        private bool _conferma = true;

        public TimbroFirmaImpostazioniTests() => _profilo.Carica(Sito);

        public void Dispose() => _radice.Delete(recursive: true);

        private string Sito => Directory.CreateDirectory(Path.Combine(_radice.FullName, "sito")).FullName;
        private string Copia => Path.Combine(Sito, "signature", "user_signature.png");
        private string ProfiloSalvato => Path.Combine(Sito, ProfiloFiorenza.NomeFile);

        private TimbroFirmaViewModel Crea() => new(_profilo, () => _scelto, domanda => { _domande.Add(domanda); return _conferma; }, (contesto, _) => _anomalie.Add(contesto));

        private string FileScelto(byte[]? contenuto = null)
        {
            string file = Path.Combine(_radice.FullName, "la mia firma.png");
            File.WriteAllBytes(file, contenuto ?? FirmaDiProva.Png());
            return file;
        }

        private ProfiloFiorenza Riaperto()
        {
            var profilo = new ProfiloFiorenza();
            profilo.Carica(Sito, (contesto, _) => _anomalie.Add(contesto));
            return profilo;
        }

        [Fact]
        public void Cid_MaiuscoloSalvandoELeggendo()
        {
            var vm = Crea();
            vm.Cid = "  ab1234  ";

            Assert.Equal(("AB1234", "AB1234", "CID salvato: AB1234.", false), (vm.Cid, _profilo.Timbro.Cid, vm.Messaggio, vm.Errore));
            Assert.Equal("AB1234", Riaperto().Cid);

            // Anche se il file lo si cambia a mano.
            File.WriteAllText(ProfiloSalvato, """{ "nome": "Mario", "cognome": "Verdi", "cid": "  cd9876 " }""");
            var riletto = Riaperto();
            Assert.Equal(("CD9876", "CD9876", "Verdi Mario - CD9876"), (riletto.Cid, riletto.Timbro.Cid, riletto.Manutentore));
        }

        /// <summary>Il CID è uno solo: cambiato nella finestra del profilo, cambia anche qui; e il nome resta.</summary>
        [Fact]
        public void Cid_LoStessoDelProfilo()
        {
            var vm = Crea();
            var cambiate = new List<string?>();
            vm.PropertyChanged += (_, e) => cambiate.Add(e.PropertyName);
            _profilo.Salva("Mario", "Verdi", "ab1");
            Assert.Equal("AB1", vm.Cid);
            Assert.Contains(nameof(vm.Cid), cambiate);

            vm.Cid = "ab2";
            Assert.Equal(("Mario", "Verdi", "AB2"), (_profilo.Nome, _profilo.Cognome, _profilo.Cid));

            vm.Ferma();
            cambiate.Clear();
            _profilo.Salva("Mario", "Verdi", "ab3");
            Assert.Empty(cambiate);
        }

        [Fact]
        public async Task Firma_CopiataNelSito_LOriginaleNonServePiu()
        {
            var vm = Crea();
            Assert.Equal((false, "Nessuna firma caricata", false), (vm.HaFirma, vm.Stato, vm.RimuoviCommand.CanExecute(null)));
            Assert.Contains("resta vuoto", vm.Manca);
            vm.Cid = "ab1234";
            Assert.Contains("solo il CID", vm.Manca);

            _scelto = FileScelto();
            await vm.CaricaAsync();
            Assert.Equal((true, "Firma caricata", false, false), (vm.HaFirma, vm.Stato, vm.Errore, vm.HaManca));
            File.Delete(_scelto);

            var riaperto = Riaperto();
            Assert.Equal(_profilo.Timbro.Impronta, riaperto.Timbro.Impronta);
            Assert.NotNull(riaperto.Timbro.Firma);
            Assert.DoesNotContain(_radice.FullName.Replace("\\", "\\\\"), File.ReadAllText(ProfiloSalvato)); // nessun percorso di questo PC
            Assert.Contains("signature/user_signature.png", File.ReadAllText(ProfiloSalvato));

            // Cambiare il nome o il CID non tocca la firma.
            _profilo.Salva("Mario", "Verdi", "ab9999");
            Assert.NotNull(Riaperto().Timbro.Firma);
            Assert.Empty(_anomalie);
        }

        [Fact]
        public async Task Firma_NonValida_RestaQuellaDiPrima()
        {
            var vm = Crea();
            _scelto = FileScelto();
            await vm.CaricaAsync();
            byte[] prima = File.ReadAllBytes(Copia);

            _scelto = FileScelto([1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12]);
            await vm.CaricaAsync();
            Assert.True(vm.Errore);
            Assert.StartsWith("Firma non caricata. Il file non è un'immagine PNG", vm.Messaggio);
            Assert.Equal((true, true), (vm.HaFirma, prima.SequenceEqual(File.ReadAllBytes(Copia))));

            _scelto = Path.Combine(_radice.FullName, "non c'è.png");
            await vm.CaricaAsync();
            Assert.True(vm.Errore);
            Assert.Single(_anomalie);

            _scelto = null; // annullata la scelta non cambia nulla
            string messaggio = vm.Messaggio;
            await vm.CaricaAsync();
            Assert.Equal(messaggio, vm.Messaggio);
        }

        [Fact]
        public async Task Firma_Rimossa_NonRestaSulPc()
        {
            var vm = Crea();
            vm.Cid = "ab1234";
            _scelto = FileScelto();
            await vm.CaricaAsync();

            _conferma = false;
            vm.RimuoviCommand.Execute(null);
            Assert.True(File.Exists(Copia));

            _conferma = true;
            vm.RimuoviCommand.Execute(null);
            Assert.Equal((false, false, "Firma rimossa da questo PC."), (File.Exists(Copia), vm.HaFirma, vm.Messaggio));
            Assert.Equal(2, _domande.Count);
            Assert.Equal(("AB1234", null), (Riaperto().Timbro.Cid, Riaperto().Timbro.Firma));
            Assert.True(File.Exists(_scelto)); // il file del tecnico non si tocca
        }

        /// <summary>La copia rovinata o sparita non ferma il programma: lo si dice, e si può ricaricare o togliere.</summary>
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task Firma_CopiaIllegibile_SiDiceESenzaFermarsi(bool sparita)
        {
            _profilo.Salva("Mario", "Verdi", "ab1234");
            Assert.Null(_profilo.SalvaFirma(FirmaDiProva.Immagine()));
            if (sparita) File.Delete(Copia);
            else File.WriteAllText(Copia, "rovinata");

            _profilo.Carica(Sito, (contesto, _) => _anomalie.Add(contesto));
            var vm = Crea();
            Assert.Equal(("AB1234", false, true, true), (vm.Cid, vm.HaFirma, vm.HaProblema, vm.RimuoviCommand.CanExecute(null)));
            Assert.Single(_anomalie);

            _scelto = FileScelto();
            await vm.CaricaAsync();
            Assert.Equal((true, false), (vm.HaFirma, vm.HaProblema));
        }

        [Fact]
        public void Vista_StatoAnteprimaECampo() => AmbienteWpfTest.Esegui(() =>
        {
            var vm = Crea();
            var vista = new TimbroFirmaView { DataContext = vm };
            void Disponi()
            {
                vista.Measure(new Size(820, 600));
                vista.Arrange(new Rect(0, 0, 820, 600));
                vista.UpdateLayout();
                Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
            }
            Disponi();
            Assert.Equal(("Nessuna firma caricata", Visibility.Collapsed, Visibility.Collapsed), (vista.TxtStatoFirma.Text, vista.RiquadroAnteprima.Visibility, vista.BtnRimuoviFirma.Visibility));

            vista.TxtCid.Text = "  ab1234 ";
            vista.TxtCid.GetBindingExpression(System.Windows.Controls.TextBox.TextProperty).UpdateSource();
            Assert.Equal(("AB1234", "AB1234"), (_profilo.Cid, vista.TxtCid.Text));
            Assert.Equal(System.Windows.Controls.CharacterCasing.Upper, vista.TxtCid.CharacterCasing); // maiuscolo già mentre si scrive

            Assert.Null(_profilo.SalvaFirma(FirmaDiProva.Immagine()));
            Disponi();
            Assert.Equal(("Firma caricata", Visibility.Visible, Visibility.Visible, Visibility.Collapsed), (vista.TxtStatoFirma.Text, vista.RiquadroAnteprima.Visibility, vista.BtnRimuoviFirma.Visibility, vista.TxtManca.Visibility));
            var firma = _profilo.Timbro.Firma!;
            Assert.Equal(firma.Proporzioni, vista.ImgFirma.ActualWidth / vista.ImgFirma.ActualHeight, 2);
        });
    }
}
