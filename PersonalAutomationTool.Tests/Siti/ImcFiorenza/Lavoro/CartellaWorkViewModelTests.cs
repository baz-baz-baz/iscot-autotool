using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using PersonalAutomationTool.Shell.Controlli;
using PersonalAutomationTool.Sites.ImcFiorenza.Dati;
using PersonalAutomationTool.Sites.ImcFiorenza.Lavoro;
using PersonalAutomationTool.Sites.ImcFiorenza.Pagine;
using Xunit;

namespace PersonalAutomationTool.Tests.Siti.ImcFiorenza.Lavoro
{
    /// <summary>
    /// Il riquadro «Cartella work» delle Impostazioni: anteprima, conferma, spostamento, esito. Messaggi, scelta della cartella ed
    /// Esplora file sono finti; le cartelle sono vere, in una cartella temporanea. Sul thread WPF, come nel programma.
    /// </summary>
    public sealed class CartellaWorkViewModelTests : IDisposable
    {
        private readonly DirectoryInfo _radice = Directory.CreateTempSubdirectory("PatTests_workVm_");
        private readonly string _desktop;
        private readonly string _dati;
        private readonly CartellaWork _cartella;
        private readonly List<(string Testo, MessageBoxImage Icona, bool Domanda)> _messaggi = [];
        private readonly List<string> _operazioni = [];
        private readonly List<string> _aperte = [];
        private bool _risposta = true;

        public CartellaWorkViewModelTests()
        {
            _desktop = Directory.CreateDirectory(Path.Combine(_radice.FullName, "Desktop")).FullName;
            _dati = Directory.CreateDirectory(Path.Combine(_radice.FullName, "Dati")).FullName;
            _cartella = new CartellaWork(Path.Combine(_radice.FullName, "sito"), () => _desktop, (_, _) => { });
        }

        public void Dispose()
        {
            try { _radice.Delete(recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        private string VecchiaWork => Path.Combine(_desktop, "work");
        private string NuovaWork => Path.Combine(_dati, "work");

        private CartellaWorkViewModel Nuovo(string? scelta = null, string? erroreApertura = null, SorveglianzaWork? sorveglianza = null) => new(_cartella,
            descrizione =>
            {
                _operazioni.Add("inizio: " + descrizione);
                return new Fine(() => _operazioni.Add("fine"));
            },
            new DialoghiWork(
                (testo, icona, domanda) => { _messaggi.Add((testo, icona, domanda)); return domanda && _risposta; },
                _ => scelta,
                cartella => { _aperte.Add(cartella); return erroreApertura; }), sorveglianza);

        /// <summary>Sul thread WPF, attendendo senza bloccarlo: le continuazioni passano dal dispatcher.</summary>
        private static void SulThreadWpf(Func<Task> prova) => AmbienteWpfTest.Esegui(() =>
        {
            var compito = prova();
            var attesa = new DispatcherFrame();
            _ = compito.ContinueWith(_ => attesa.Continue = false, TaskScheduler.Default);
            Dispatcher.PushFrame(attesa);
            compito.GetAwaiter().GetResult();
        });

        [Fact]
        public void AllApertura_IlDesktop_ENullaDaApplicare() => SulThreadWpf(async () =>
        {
            var vm = Nuovo();
            Assert.Equal(VecchiaWork, vm.CartellaAttiva);
            Assert.Equal(_desktop, vm.PercorsoInserito);
            Assert.False(vm.ApplicaCommand.CanExecute(null));

            await vm.VerificaAsync();

            Assert.True(Directory.Exists(Path.Combine(VecchiaWork, "Blueprints")));
            Assert.Equal(StatoWork.Pronta, vm.Stato);
            Assert.False(vm.Problema);
            Assert.Equal("Posizione predefinita (Desktop).", vm.Descrizione);
        });

        [Theory]
        [InlineData("", "—", false)]
        [InlineData("relativo", "—", true)] // lo spiega la validazione al clic
        [InlineData(@"  ""C:\Dati""  ", @"C:\Dati\work", true)]
        [InlineData(@"C:\Dati\", @"C:\Dati\work", true)]
        public void PercorsoInserito_AnteprimaEPulsante(string inserito, string risultante, bool applicabile) => SulThreadWpf(() =>
        {
            var vm = Nuovo();
            vm.PercorsoInserito = inserito;

            Assert.Equal(risultante, vm.CartellaRisultante);
            Assert.Equal(applicabile, vm.PuoApplicare);
            return Task.CompletedTask;
        });

        [Fact]
        public void Sfoglia_PropponeLaCartellaScelta_SenzaSpostareNulla() => SulThreadWpf(() =>
        {
            var vm = Nuovo(scelta: _dati);
            vm.SfogliaCommand.Execute(null);

            Assert.Equal(_dati, vm.PercorsoInserito);
            Assert.Equal(NuovaWork, vm.CartellaRisultante);
            Assert.True(vm.PuoApplicare);
            Assert.Equal(VecchiaWork, vm.CartellaAttiva);
            Assert.False(Directory.Exists(NuovaWork));
            return Task.CompletedTask;
        });

        [Fact]
        public void Applica_ConConferma_SpostaESegnaLOperazione() => SulThreadWpf(async () =>
        {
            var vm = Nuovo();
            await vm.VerificaAsync();
            File.WriteAllText(Path.Combine(VecchiaWork, "nota.txt"), "ciao");
            vm.PercorsoInserito = _dati;

            await vm.ApplicaAsync();

            Assert.Equal("ciao", File.ReadAllText(Path.Combine(NuovaWork, "nota.txt")));
            Assert.True(Directory.Exists(Path.Combine(NuovaWork, "Blueprints")));
            Assert.False(Directory.Exists(VecchiaWork)); // nemmeno la verifica finale la ricrea
            Assert.Equal(NuovaWork, vm.CartellaAttiva);
            Assert.Equal(_dati, vm.PercorsoInserito);
            Assert.Equal("Posizione personalizzata.", vm.Descrizione);
            Assert.False(vm.InCorso);
            Assert.False(vm.PuoApplicare);

            Assert.Equal(["inizio: spostamento della cartella work", "fine"], _operazioni);
            Assert.Collection(_messaggi,
                domanda =>
                {
                    Assert.True(domanda.Domanda);
                    Assert.Contains(VecchiaWork, domanda.Testo);
                    Assert.Contains(NuovaWork, domanda.Testo);
                    Assert.Contains("ELIMINATA DEFINITIVAMENTE", domanda.Testo);
                    Assert.DoesNotContain("c'è già", domanda.Testo);
                },
                esito =>
                {
                    Assert.Equal(MessageBoxImage.Information, esito.Icona);
                    Assert.Contains("File copiati e verificati: 1", esito.Testo);
                });
        });

        [Fact]
        public void Applica_SenzaConferma_NonCambiaNulla() => SulThreadWpf(async () =>
        {
            _risposta = false;
            var vm = Nuovo();
            await vm.VerificaAsync();
            vm.PercorsoInserito = _dati;

            await vm.ApplicaAsync();

            Assert.True(Assert.Single(_messaggi).Domanda);
            Assert.Empty(_operazioni);
            Assert.True(Directory.Exists(VecchiaWork));
            Assert.False(Directory.Exists(NuovaWork));
            Assert.Equal(VecchiaWork, vm.CartellaAttiva);
            Assert.True(vm.PuoApplicare); // si può riprovare
        });

        [Fact]
        public void Applica_CartellaInesistente_LoDiceSenzaChiedereConferma() => SulThreadWpf(async () =>
        {
            var vm = Nuovo();
            vm.PercorsoInserito = Path.Combine(_radice.FullName, "non-esiste");

            await vm.ApplicaAsync();

            var messaggio = Assert.Single(_messaggi);
            Assert.False(messaggio.Domanda);
            Assert.Equal("La cartella indicata non esiste o non è raggiungibile.", messaggio.Testo);
            Assert.Empty(_operazioni);
        });

        /// <summary>Nella nuova posizione c'è già «work»: la conferma lo dice, e un conflitto lascia tutto dov'era.</summary>
        [Fact]
        public void Applica_ConflittoNellaNuovaPosizione_EsitoNegativoETuttoComEra() => SulThreadWpf(async () =>
        {
            var vm = Nuovo();
            await vm.VerificaAsync();
            File.WriteAllText(Path.Combine(VecchiaWork, "nota.txt"), "una");
            Directory.CreateDirectory(NuovaWork);
            File.WriteAllText(Path.Combine(NuovaWork, "nota.txt"), "un'altra");
            vm.PercorsoInserito = _dati;

            await vm.ApplicaAsync();

            Assert.Equal(2, _messaggi.Count);
            Assert.Contains("c'è già una cartella «work»", _messaggi[0].Testo);
            Assert.Equal(MessageBoxImage.Error, _messaggi[1].Icona);
            Assert.StartsWith("Spostamento non eseguito.", _messaggi[1].Testo);
            Assert.Equal("una", File.ReadAllText(Path.Combine(VecchiaWork, "nota.txt")));
            Assert.Equal("un'altra", File.ReadAllText(Path.Combine(NuovaWork, "nota.txt")));
            Assert.Equal(VecchiaWork, vm.CartellaAttiva);
            Assert.Equal(["inizio: spostamento della cartella work", "fine"], _operazioni);
        });

        [Fact]
        public void Apri_ApreLaCartella_OSpiegaPerchéNo() => SulThreadWpf(async () =>
        {
            await Nuovo().ApriAsync();
            Assert.Equal([VecchiaWork], _aperte);
            Assert.Empty(_messaggi);

            await Nuovo(erroreApertura: "accesso negato").ApriAsync();
            Assert.Contains("accesso negato", Assert.Single(_messaggi).Testo);
        });

        [Fact]
        public void CartellaNonCreabile_NonRaggiungibile_EApriNonApre() => SulThreadWpf(async () =>
        {
            Directory.Delete(_desktop);
            File.WriteAllText(_desktop, "non è una cartella");
            var vm = Nuovo();

            await vm.ApriAsync();

            Assert.Equal(StatoWork.NonRaggiungibile, vm.Stato);
            Assert.Equal("Non raggiungibile", vm.EtichettaStato);
            Assert.Equal("Cartella non raggiungibile: unità scollegata o permessi mancanti.", vm.Descrizione);
            Assert.Empty(_aperte);
            Assert.StartsWith("La cartella non è raggiungibile", Assert.Single(_messaggi).Testo);
        });

        /// <summary>«work» stava su una chiavetta che ora è staccata: si torna sul PC, ma nessuno l'ha eliminata né copiata.</summary>
        [Fact]
        public void Applica_VecchiaWorkNonRaggiungibile_NonDiceDiAverlaEliminata() => SulThreadWpf(async () =>
        {
            string chiavetta = Directory.CreateDirectory(Path.Combine(_radice.FullName, "Chiavetta")).FullName;
            _cartella.ImpostaCartellaBase(chiavetta);
            _cartella.Assicura();
            Directory.Move(chiavetta, chiavetta + " staccata");
            File.WriteAllText(chiavetta, ""); // la cartella non si può nemmeno ricreare, come su un'unità che non c'è
            var vm = Nuovo();
            vm.PercorsoInserito = _dati;

            await vm.ApplicaAsync();

            Assert.Equal(NuovaWork, vm.CartellaAttiva);
            var (testo, icona, _) = _messaggi[^1];
            Assert.Equal(MessageBoxImage.Warning, icona);
            Assert.DoesNotContain("è stata eliminata", testo);
            Assert.DoesNotContain("File copiati", testo);
            Assert.Contains($"non si raggiunge, quindi non è stato copiato né eliminato nulla:\n{Path.Combine(chiavetta, "work")}", testo);
        });

        /// <summary>Un file chiamato Blueprints al posto della cartella: il riquadro lo spiega, e «Apri» apre work per rimediare.</summary>
        [Fact]
        public void BlueprintsNonCreabile_LoSpiega_EApriFunziona() => SulThreadWpf(async () =>
        {
            Directory.CreateDirectory(VecchiaWork);
            string intruso = Path.Combine(VecchiaWork, "Blueprints");
            File.WriteAllText(intruso, "un file");
            var vm = Nuovo();

            await vm.ApriAsync();

            Assert.True(vm.Problema);
            Assert.Equal("Manca Blueprints", vm.EtichettaStato);
            Assert.Contains("un file con lo stesso nome", vm.Descrizione);
            Assert.Equal([VecchiaWork], _aperte);

            File.Delete(intruso);
            await vm.VerificaAsync();
            Assert.False(vm.Problema);
            Assert.Equal("Posizione predefinita (Desktop).", vm.Descrizione);
        });

        /// <summary>
        /// Con la sorveglianza accesa lo spostamento non fa ricomparire la vecchia cartella, e alla fine si sorveglia la nuova.
        /// </summary>
        [Fact]
        public void Applica_ConSorveglianza_LaVecchiaNonTorna_LaNuovaÈSorvegliata() => SulThreadWpf(async () =>
        {
            CartellaWorkViewModel? vm = null;
            var dispatcher = Dispatcher.CurrentDispatcher;
            var anomalie = new List<string>();
            using var sorveglianza = new SorveglianzaWork(_cartella, () => dispatcher.BeginInvoke(() => _ = vm!.VerificaAsync()),
                (contesto, _) => { lock (anomalie) anomalie.Add(contesto); });
            vm = Nuovo(sorveglianza: sorveglianza);
            await vm.VerificaAsync();
            Assert.True(sorveglianza.Attiva);
            vm.PercorsoInserito = _dati;

            await vm.ApplicaAsync();
            await Task.Delay(SorveglianzaWork.Ritardo + SorveglianzaWork.Ritardo);

            Assert.False(Directory.Exists(VecchiaWork));
            Assert.Empty(anomalie);
            Assert.True(sorveglianza.Attiva);

            string blueprints = Path.Combine(NuovaWork, "Blueprints");
            Directory.Delete(blueprints);
            Assert.True(await Attesa.FinoA(() => Directory.Exists(blueprints)));

            await vm.FermaAsync();
            Assert.False(sorveglianza.Attiva);
        });

        /// <summary>Lasciato il cantiere, il riquadro non tocca più il disco.</summary>
        [Fact]
        public void Fermato_NonVerificaPiù() => SulThreadWpf(async () =>
        {
            var vm = Nuovo();
            await vm.FermaAsync();
            await vm.VerificaAsync();

            Assert.False(Directory.Exists(VecchiaWork));
        });

        /// <summary>Il riquadro nella sezione delle Impostazioni: visibile con la cartella, assente senza; un'attesa durante il lavoro.</summary>
        [Fact]
        public void Vista_RiquadroNelleImpostazioni() => SulThreadWpf(async () =>
        {
            var vm = Nuovo();
            await vm.VerificaAsync();

            var conWork = Carica(vm);
            Assert.Equal(Visibility.Visible, conWork.CartellaWork.Visibility);
            Assert.Equal("Raggiungibile", conWork.CartellaWork.TxtStato.Text);
            Assert.Equal(_desktop, conWork.CartellaWork.TxtPercorso.Text);
            Assert.Equal("Posizione predefinita (Desktop).", conWork.CartellaWork.TxtDescrizione.Text);
            Assert.False(conWork.CartellaWork.BtnApplica.IsEnabled);
            Assert.Contains("Blueprints", conWork.CartellaWork.TxtDescrizioneScheda.Text);

            conWork.CartellaWork.TxtPercorso.Text = _dati;
            Assert.Equal(_dati, vm.PercorsoInserito);

            bool copertaDurante = false;
            // Si guarda nel momento in cui l'attesa cambia: con un messaggio in coda, su un PC carico la fine dello spostamento arriverebbe prima.
            DependencyPropertyDescriptor.FromProperty(ProgressOverlay.IsBusyProperty, typeof(ProgressOverlay))
                .AddValueChanged(conWork.Attesa, (_, _) => copertaDurante |= conWork.Attesa.IsBusy && _operazioni.Count == 1);
            await vm.ApplicaAsync();
            Assert.True(copertaDurante);
            Assert.False(conWork.Attesa.IsBusy);

            var senzaWork = Carica(null);
            Assert.Equal(Visibility.Collapsed, senzaWork.CartellaWork.Visibility);
            Assert.False(senzaWork.Attesa.IsBusy);
        });

        private static ImpostazioniFiorenzaView Carica(CartellaWorkViewModel? work)
        {
            const string Sito = @"C:\Users\tecnico\AppData\Local\iscot-autotool\sites\imc_fiorenza";
            var vista = new ImpostazioniFiorenzaView
            {
                DataContext = new ImpostazioniFiorenzaViewModel(Sito, Sito + @"\database\imc_fiorenza.db", new StatoDatabaseFiorenza(1, 0, 0, 0), null) { Work = work }
            };
            vista.Measure(new Size(900, 900));
            vista.Arrange(new Rect(0, 0, 900, 900));
            vista.UpdateLayout();
            return vista;
        }

        private sealed class Fine(Action azione) : IDisposable
        {
            public void Dispose() => azione();
        }
    }
}
