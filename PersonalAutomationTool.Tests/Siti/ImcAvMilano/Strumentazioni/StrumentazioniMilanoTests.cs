using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using PersonalAutomationTool.Shell.Infrastruttura;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.Condivisi;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.Eventi;
using PersonalAutomationTool.Sites.ImcAvMilano.Modules.Strumentazioni;
using Xunit;

namespace PersonalAutomationTool.Tests.Siti.ImcAvMilano.Strumentazioni
{
    /// <summary>Gli strumenti di misura di Milano: un database suo, che nasce vuoto.</summary>
    public sealed class StrumentazioniMilanoTests : IDisposable
    {
        private static readonly DateOnly Oggi = new(2026, 12, 23);

        private readonly DirectoryInfo _cartella = Directory.CreateTempSubdirectory("PatStrumentiMi_");
        private readonly ArchivioStrumenti _archivio;
        private readonly EventBus _bus = new(azione => azione());
        private readonly List<string> _anomalie = [];

        public StrumentazioniMilanoTests() => _archivio = new ArchivioStrumenti(Percorso);

        public void Dispose() => _cartella.Delete(recursive: true);

        private string Percorso => Path.Combine(_cartella.FullName, "database", CartellaCondivisa.NomeStrumenti);

        private StrumentazioniViewModel Nuovo(string? dove = null) => new(_archivio, new StatoDatiCondivisi(_ => true), _bus, (contesto, _) => _anomalie.Add(contesto),
            new DialoghiStrumenti(_ => dove, _ => true), () => Oggi);

        private static Strumento Voce(string seriale, DateOnly? scadenza = null) => new(0, "Tester", seriale, scadenza, string.Empty);

        [Fact]
        public void NasceVuoto_ELeggereNonCreaIlFile()
        {
            using var vm = Nuovo();

            Assert.True(vm.Vuoto);
            Assert.False(vm.EsportaCommand.CanExecute(null));
            Assert.False(File.Exists(Percorso));
            Assert.Equal("strumenti_milano.db", CartellaCondivisa.NomeStrumenti);
        }

        [Fact]
        public void AggiungeControllaEdElimina()
        {
            using var vm = Nuovo();
            vm.NuovoCommand.Execute(null);
            (vm.Nome, vm.Seriale, vm.Scadenza) = ("Tester", "AB 1", "20/01/2027");
            vm.SalvaCommand.Execute(null);

            Assert.Equal((StatoTaratura.InScadenza, "Scade fra 28 giorni"), vm.Strumenti.Select(s => (s.Stato, s.DescrizioneStato)).Single());
            Assert.Throws<InvalidDataException>(() => _archivio.Salva(Voce("ab-1")));

            vm.EliminaCommand.Execute(vm.Strumenti[0]);
            Assert.True(vm.Vuoto);
            Assert.Empty(_anomalie);
        }

        /// <summary>Una modifica arrivata da SharePoint o da un altro programma si vede da sola.</summary>
        [Fact]
        public void DatabaseModificato_LElencoSiAggiorna()
        {
            using var vm = Nuovo();
            _archivio.Salva(Voce("1"));

            _bus.Pubblica(new DatabaseModificato("altro.db"));
            Assert.True(vm.Vuoto);
            _bus.Pubblica(new DatabaseModificato(CartellaCondivisa.NomeStrumenti));
            Assert.Single(vm.Strumenti);
        }

        [Fact]
        public void Esporta_SoloGliStrumenti()
        {
            _archivio.Salva(Voce("1", new DateOnly(2027, 1, 2)));
            string file = Path.Combine(_cartella.FullName, "esportato.db");
            using var vm = Nuovo(file);

            vm.EsportaCommand.Execute(null);

            Assert.Equal(["Tester|1|2027-01-02|"], DatabaseDiProva.Leggi(file, "SELECT nome, serial_number, data_scadenza, note FROM strumenti"));
        }

        [Fact]
        public void Vista_SiCostruisceCollegata()
        {
            AmbienteWpfTest.Esegui(() =>
            {
                using var scheda = new StrumentazioniView();
                scheda.Measure(new Size(1100, 800));
                scheda.Arrange(new Rect(0, 0, 1100, 800));
                scheda.UpdateLayout();
                Assert.False(scheda.Modificato);
            });
        }
    }
}
