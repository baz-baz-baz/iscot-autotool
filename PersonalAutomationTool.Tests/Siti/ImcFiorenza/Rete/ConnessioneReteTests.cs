using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using PersonalAutomationTool.Sites.ImcFiorenza.Pagine;
using PersonalAutomationTool.Sites.ImcFiorenza.Rete;
using Xunit;

namespace PersonalAutomationTool.Tests.Siti.ImcFiorenza.Rete
{
    /// <summary>La connessione al server: vuota finché non la si scrive, cifrata su questo PC, e la finestra che la modifica.</summary>
    public sealed class ConnessioneReteTests : IDisposable
    {
        private static readonly ConfigurazioneRete Completa = new() { Host = "server.example", Utente = "tecnico", Password = "Segretissima!" };
        private readonly DirectoryInfo _sito = Directory.CreateTempSubdirectory("PatTests_connessione_");
        private readonly ServerInMemoria _server = new();
        private readonly ArchivioRete _archivio;
        private readonly List<string> _domande = [];
        private bool _conferma = true;
        private string Percorso => Path.Combine(_sito.FullName, "network_config.dat");

        public ConnessioneReteTests() => _archivio = new ArchivioRete(_sito.FullName);

        public void Dispose()
        {
            try { _sito.Delete(recursive: true); } catch (IOException) { }
        }

        private ConnessioneReteViewModel Finestra() => new(_archivio, new LogDumpInRete(_archivio, new InvioInRete(_sito.FullName, _server.Crea), (_, _) => true), (_, _) => { },
            domanda => { _domande.Add(domanda); return _conferma; });

        [Fact]
        public void Archivio_Cifrato_ERovinatoSiRiscrive()
        {
            Assert.Null(_archivio.Leggi(out string? problema));
            Assert.Null(problema);

            _archivio.Salva(Completa with { Porta = "2222", Impronta = "abc" });

            Assert.Equal(Completa with { Porta = "2222", Impronta = "abc" }, _archivio.Leggi(out _));
            byte[] scritto = File.ReadAllBytes(Percorso);
            foreach (var codifica in new[] { Encoding.UTF8, Encoding.Unicode })
                foreach (string segreto in new[] { Completa.Host, Completa.Utente, Completa.Password, "2222" })
                    Assert.True(scritto.AsSpan().IndexOf(codifica.GetBytes(segreto)) < 0, "si legge in chiaro");

            scritto[^1] ^= 0xFF;
            File.WriteAllBytes(Percorso, scritto);
            Assert.Null(_archivio.Leggi(out problema));
            Assert.NotNull(problema);
            _archivio.Cancella();
            _archivio.Cancella(); // già cancellata: va bene lo stesso
            Assert.False(File.Exists(Percorso));
        }

        [Theory]
        [InlineData("", "", "u", "p", "host")]
        [InlineData("sftp://server.example", "", "u", "p", "non è valido")]
        [InlineData("server.example/cartella", "", "u", "p", "non è valido")]
        [InlineData("server.example", "0", "u", "p", "porta")]
        [InlineData("server.example", "70000", "u", "p", "porta")]
        [InlineData("server.example", "ventidue", "u", "p", "porta")]
        [InlineData("server.example", "", " ", "p", "utente")]
        [InlineData("server.example", "", "u", "", "password")]
        [InlineData("server.example", " 2222 ", "u", "p", null)]
        public void Problema_DiceCheCosaManca(string host, string porta, string utente, string password, string? atteso)
        {
            string? problema = new ConfigurazioneRete { Host = host, Porta = porta, Utente = utente, Password = password }.Problema();
            if (atteso is null) Assert.Null(problema);
            else Assert.Contains(atteso, problema);
        }

        [Fact]
        public void Protocolli_EPorte()
        {
            Assert.Equal(["SFTP - SSH File Transfer Protocol", "FTP", "FTPS"], ConfigurazioneRete.Protocolli.Select(p => p.Value));
            Assert.Equal([22, 21, 21], ConfigurazioneRete.Protocolli.Select(p => new ConfigurazioneRete { Protocollo = p.Key }.PortaEffettiva));
            Assert.Equal(990, new ConfigurazioneRete { Protocollo = ProtocolloRete.Ftps, Porta = "990" }.PortaEffettiva);
            Assert.DoesNotContain("server.example", Completa.ToString()); // finisce nel registro
        }

        [Fact]
        public async Task Finestra_NasceVuota_Prova_Salva_Cancella()
        {
            var vm = Finestra();
            int chiusure = 0;
            vm.Chiudi += (_, _) => chiusure++;
            Assert.Equal((ProtocolloRete.Sftp, "", "", "", "", false), (vm.Protocollo, vm.Host, vm.Porta, vm.Utente, vm.Password, vm.Salvata));
            vm.SalvaCommand.Execute(null);
            Assert.Equal((true, 0, false), (vm.Errore, chiusure, File.Exists(Percorso)));

            (vm.Host, vm.Utente, vm.Password) = ("server.example", "tecnico", "Segretissima!");
            Assert.False(vm.HaMessaggio); // riguardava ciò che c'era prima
            _server.Impronta = "chiave";
            await vm.TestaAsync();
            Assert.False(vm.Errore, vm.Messaggio);
            Assert.Contains("Non è stato scritto nulla", vm.Messaggio);
            Assert.DoesNotContain(_server.Richieste, r => r.StartsWith("aggiungi"));
            Assert.False(File.Exists(Percorso)); // provare non salva

            vm.SalvaCommand.Execute(null);
            Assert.Equal((1, "chiave"), (chiusure, _archivio.Leggi(out _)!.Impronta)); // l'identità approvata nella prova non si richiede

            var riaperta = Finestra();
            Assert.Equal(("server.example", "Segretissima!", true), (riaperta.Host, riaperta.Password, riaperta.Salvata));
            riaperta.Host = "altro.example";
            riaperta.SalvaCommand.Execute(null);
            Assert.Empty(_archivio.Leggi(out _)!.Impronta); // un altro server si approva di nuovo

            _conferma = false;
            riaperta.CancellaCommand.Execute(null);
            Assert.True(File.Exists(Percorso));
            _conferma = true;
            riaperta.CancellaCommand.Execute(null);
            Assert.Equal((false, "", "", 2), (File.Exists(Percorso), riaperta.Host, riaperta.Password, _domande.Count));
        }

        [Fact]
        public async Task Finestra_ProvaNonRiuscita_LoDice()
        {
            var vm = Finestra();
            (vm.Host, vm.Utente, vm.Password) = ("server.example", "tecnico", "x");
            _server.ErroreConnessione = new IOException("rifiutata");
            await vm.TestaAsync();
            Assert.Equal((true, "Connessione non riuscita. Il server non risponde. Controlla rete, indirizzo, protocollo e porta.", false), (vm.Errore, vm.Messaggio, vm.InCorso));
        }

        /// <summary>La finestra vera: la password è mascherata e i campi arrivano al view model.</summary>
        [Fact]
        public void Finestra_SiCarica_ConLaPasswordMascherata()
        {
            AmbienteWpfTest.Esegui(() =>
            {
                _archivio.Salva(Completa);
                var vm = Finestra();
                var finestra = new ConnessioneReteWindow(vm);
                try
                {
                    var contenuto = (FrameworkElement)finestra.Content;
                    contenuto.Measure(new Size(560, 700));
                    contenuto.Arrange(new Rect(0, 0, 560, 700));
                    contenuto.UpdateLayout();
                    var password = Discendenti(contenuto).OfType<PasswordBox>().Single();
                    Assert.Equal("Segretissima!", password.Password);
                    password.Password = "nuova";
                    Assert.Equal("nuova", vm.Password);
                    Assert.DoesNotContain(Discendenti(contenuto).OfType<TextBox>(), t => t.Text.Contains("Segretissima") || t.Text.Contains("nuova"));
                    Assert.Contains(Discendenti(contenuto).OfType<TextBox>(), t => t.Text == "server.example");
                }
                finally
                {
                    finestra.Close();
                }
            });
        }

        /// <summary>La rotella sul menu del protocollo, che tiene il fuoco dopo una scelta, non lo cambia: SFTP diventerebbe FTP, con la password in chiaro.</summary>
        [Fact]
        public void Rotella_SulMenu_IlProtocolloResta()
        {
            AmbienteWpfTest.Esegui(() =>
            {
                var vm = Finestra();
                var finestra = new ConnessioneReteWindow(vm);
                try
                {
                    var rotella = new MouseWheelEventArgs(Mouse.PrimaryDevice, 0, -120) { RoutedEvent = UIElement.PreviewMouseWheelEvent };
                    finestra.CmbProtocollo.RaiseEvent(rotella);
                    Assert.Equal((true, ProtocolloRete.Sftp), (rotella.Handled, vm.Protocollo));
                }
                finally { finestra.Close(); }
            });
        }

        private static IEnumerable<DependencyObject> Discendenti(DependencyObject radice)
        {
            for (int n = 0; n < System.Windows.Media.VisualTreeHelper.GetChildrenCount(radice); n++)
            {
                var figlio = System.Windows.Media.VisualTreeHelper.GetChild(radice, n);
                yield return figlio;
                foreach (var altro in Discendenti(figlio)) yield return altro;
            }
        }
    }
}
