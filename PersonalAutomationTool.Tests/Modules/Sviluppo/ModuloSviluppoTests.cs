using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using PersonalAutomationTool.Modules.Sviluppo;
using Xunit;

namespace PersonalAutomationTool.Tests.Modules.Sviluppo
{
    /// <summary>
    /// Tier 1: quando la finestra SVILUPPO si apre, si riusa e si chiude (§6.1-quinquagies-bis di
    /// PROJECT_MEMORY.md), con dialog e finestra simulati. La parte WPF (aspetto, focus, viste che
    /// sopravvivono alla chiusura) è Tier 3: verificata sull'app reale.
    /// </summary>
    public sealed class ModuloSviluppoTests
    {
        private sealed class FinestraFinta : IFinestraSviluppo
        {
            public event EventHandler? Closed;

            public int Aperture { get; private set; }

            public int PrimiPiani { get; private set; }

            public int Chiusure { get; private set; }

            public void Show() => Aperture++;

            public void MostraInPrimoPiano() => PrimiPiani++;

            public void Close()
            {
                Chiusure++;
                Closed?.Invoke(this, EventArgs.Empty);
            }
        }

        private readonly List<FinestraFinta> _finestre = [];
        private bool _passwordCorretta = true;
        private int _richiestePassword;

        private ModuloSviluppo CreaModulo() => new(
            autentica: () =>
            {
                _richiestePassword++;
                return _passwordCorretta;
            },
            creaFinestra: () =>
            {
                var finestra = new FinestraFinta();
                _finestre.Add(finestra);
                return finestra;
            });

        [Fact]
        public void PasswordNonSuperata_NessunaFinestra()
        {
            _passwordCorretta = false;

            CreaModulo().Apri();

            Assert.Equal(1, _richiestePassword);
            Assert.Empty(_finestre);
        }

        [Fact]
        public void PasswordCorretta_ApreLaFinestra()
        {
            CreaModulo().Apri();

            Assert.Equal(1, Assert.Single(_finestre).Aperture);
        }

        [Fact]
        public void GiaAperta_RichiedeLaPasswordELaPortaInPrimoPianoSenzaDuplicarla()
        {
            ModuloSviluppo modulo = CreaModulo();

            modulo.Apri();
            modulo.Apri();

            FinestraFinta finestra = Assert.Single(_finestre);
            Assert.Equal(2, _richiestePassword);
            Assert.Equal(1, finestra.Aperture);
            Assert.Equal(1, finestra.PrimiPiani);
        }

        [Fact]
        public void GiaAperta_PasswordNonSuperata_NonLaPortaInPrimoPiano()
        {
            ModuloSviluppo modulo = CreaModulo();
            modulo.Apri();

            _passwordCorretta = false;
            modulo.Apri();

            Assert.Equal(0, Assert.Single(_finestre).PrimiPiani);
        }

        [Fact]
        public void ChiusaDallUtente_IlClicSuccessivoNeApreUnaNuova()
        {
            ModuloSviluppo modulo = CreaModulo();
            modulo.Apri();
            _finestre[0].Close();

            modulo.Apri();

            Assert.Equal(2, _finestre.Count);
            Assert.Equal(0, _finestre[0].PrimiPiani);
            Assert.Equal(1, _finestre[1].Aperture);
        }

        [Fact]
        public void ChiusuraDellApplicazione_ChiudeAncheLaFinestra()
        {
            ModuloSviluppo modulo = CreaModulo();
            modulo.Apri();

            modulo.Dispose();
            modulo.Dispose();

            Assert.Equal(1, _finestre[0].Chiusure);
        }

        [Fact]
        public void ChiusuraDellApplicazione_SenzaFinestraAperta_NonFaNulla()
        {
            ModuloSviluppo modulo = CreaModulo();
            modulo.Apri();
            _finestre[0].Close();

            modulo.Dispose();

            Assert.Equal(1, _finestre[0].Chiusure); // solo quella dell'utente
        }

        [Fact]
        public void ApplicazioneChiusaMentreSiChiedeLaPassword_NonApreNulla()
        {
            ModuloSviluppo? modulo = null;
            modulo = new ModuloSviluppo(
                autentica: () =>
                {
                    modulo!.Dispose(); // "Esci definitivamente" con il dialog della password ancora aperto
                    return true;
                },
                creaFinestra: () => throw new InvalidOperationException("la finestra non va creata"));

            modulo.Apri();
        }

        [Fact]
        public void FinestraNonCostruita_IlClicSuccessivoRiprova()
        {
            bool fallisci = true;
            var modulo = new ModuloSviluppo(
                autentica: () => true,
                creaFinestra: () =>
                {
                    if (fallisci) throw new InvalidOperationException("costruzione non riuscita");
                    _finestre.Add(new FinestraFinta());
                    return _finestre[^1];
                });

            Assert.Throws<InvalidOperationException>(modulo.Apri);
            fallisci = false;
            modulo.Apri();

            Assert.Equal(1, Assert.Single(_finestre).Aperture);
        }

        /// <summary>
        /// I pulsanti con un nome, dai campi che il compilatore XAML genera: nessuna finestra viene costruita.
        /// </summary>
        private static string[] PulsantiDi(Type finestra) =>
            finestra.GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
                .Where(campo => campo.FieldType.Name == "Button")
                .Select(campo => campo.Name)
                .Order()
                .ToArray();

        [Fact]
        public void FinestraSviluppo_HaSoloIDueSottomoduli() =>
            Assert.Equal(["BtnDatabase", "BtnDestinatariMail"], PulsantiDi(typeof(SviluppoWindow)));

        [Fact]
        public void BarraPrincipale_HaSviluppoENonISuoiSottomoduli()
        {
            string[] pulsanti = PulsantiDi(typeof(MainWindow));

            Assert.Contains("BtnSviluppo", pulsanti);
            Assert.DoesNotContain("BtnDestinatariMail", pulsanti);
            Assert.DoesNotContain("BtnDatabase", pulsanti);
        }
    }
}
