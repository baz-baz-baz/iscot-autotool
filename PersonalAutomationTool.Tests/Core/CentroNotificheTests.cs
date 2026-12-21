using System;
using System.Linq;
using Xunit;
using PersonalAutomationTool.Shell.Notifiche;
using PersonalAutomationTool.Shell.Siti;
using PersonalAutomationTool.Sites.ImcAvMilano;
using PersonalAutomationTool.Sites.ImcFiorenza;

namespace PersonalAutomationTool.Tests.Core
{
    public sealed class CentroNotificheTests
    {
        private static Notifica Aggiungi(CentroNotifiche centro, string titolo, object? contesto = null) =>
            centro.Aggiungi(titolo, "testo", IconeNotifica.Aggiorna, TonoNotifica.Primario, contesto);

        [Fact]
        public void LaPiuRecente_StaInCima_ENonELetta()
        {
            var centro = new CentroNotifiche();
            Aggiungi(centro, "prima");
            Aggiungi(centro, "seconda");

            Assert.Equal(["seconda", "prima"], centro.Voci.Select(v => v.Titolo));
            Assert.Equal(2, centro.NonLette);
            Assert.True(centro.HaNonLette);
            Assert.False(centro.Vuoto);
        }

        [Fact]
        public void OltreIlMassimo_EsconoLePiuVecchie()
        {
            var centro = new CentroNotifiche();
            for (int i = 0; i < CentroNotifiche.Massimo + 5; i++) Aggiungi(centro, $"n{i}");

            Assert.Equal(CentroNotifiche.Massimo, centro.Voci.Count);
            Assert.Equal($"n{CentroNotifiche.Massimo + 4}", centro.Voci[0].Titolo);
            Assert.Equal("n5", centro.Voci[^1].Titolo);
        }

        [Fact]
        public void SegnaTutteLette_AzzeraIlPallino()
        {
            var centro = new CentroNotifiche();
            Aggiungi(centro, "a");
            Aggiungi(centro, "b");
            var cambiate = new System.Collections.Generic.List<string?>();
            centro.PropertyChanged += (_, e) => cambiate.Add(e.PropertyName);

            centro.SegnaTutteLette();

            Assert.Equal(0, centro.NonLette);
            Assert.False(centro.HaNonLette);
            Assert.All(centro.Voci, v => Assert.True(v.Letta));
            Assert.Contains(nameof(CentroNotifiche.HaNonLette), cambiate);
            Assert.Contains(nameof(CentroNotifiche.TestoNonLette), cambiate);
        }

        [Fact]
        public void IlClicSullAvvisoDiWindows_SegnaLettaLaStessaVoce()
        {
            // L'avviso di Windows porta con sé la voce del centro (App.Notifica): il clic segna letta proprio quella.
            var centro = new CentroNotifiche();
            var altra = Aggiungi(centro, "altra");
            var stessa = Aggiungi(centro, "stessa");

            centro.SegnaLetta(stessa);
            centro.SegnaLetta(stessa);

            Assert.True(stessa.Letta);
            Assert.False(altra.Letta);
            Assert.Equal(1, centro.NonLette);
        }

        [Theory]
        [InlineData(3, "3")]
        [InlineData(9, "9")]
        [InlineData(10, "9+")]
        public void IlPallino_SiFermaA9Piu(int quante, string atteso)
        {
            var centro = new CentroNotifiche();
            for (int i = 0; i < quante; i++) Aggiungi(centro, $"n{i}");

            Assert.Equal(atteso, centro.TestoNonLette);
        }

        [Fact]
        public void LOra_DiOggiDiIeriEPrima()
        {
            var adesso = new DateTime(2026, 12, 14, 10, 0, 0);

            Assert.Equal("08:05", Notifica.DescriviOra(new DateTime(2026, 12, 14, 8, 5, 0), adesso));
            Assert.Equal("ieri 23:40", Notifica.DescriviOra(new DateTime(2026, 12, 13, 23, 40, 0), adesso));
            Assert.Equal("11/12 07:00", Notifica.DescriviOra(new DateTime(2026, 12, 11, 7, 0, 0), adesso));
        }

        [Fact]
        public void VuotoAllInizio()
        {
            var centro = new CentroNotifiche();

            Assert.True(centro.Vuoto);
            Assert.Equal("0", centro.TestoNonLette);
            Assert.False(centro.HaNonLette);
        }

        /// <summary>AUDIT_SITI.md §2: la notifica di un sito lo dice nel titolo e se lo ricorda per il clic.</summary>
        [Fact]
        public void NotificaDiUnSito_TitoloConPrefissoESito()
        {
            var centro = new CentroNotifiche();

            var milano = centro.Aggiungi("Verifiche aggiornate", "ETR700: 1 nuova", IconeNotifica.Aggiorna, TonoNotifica.Primario, sito: SitoImcAvMilano.Descrittore);
            var fiorenza = centro.Aggiungi("Prova", "testo", IconeNotifica.Avviso, TonoNotifica.Neutro, sito: SitoImcFiorenza.Descrittore);

            Assert.Equal("[IMC AV Milano] Verifiche aggiornate", milano.Titolo);
            Assert.Equal(SitoImcAvMilano.Id, milano.Sito);
            Assert.Equal("[IMC Fiorenza] Prova", fiorenza.Titolo);
            Assert.Equal(SitoImcFiorenza.Id, fiorenza.Sito);
        }

        [Fact]
        public void AvvisoDellApplicazione_SenzaPrefisso()
        {
            var notifica = Aggiungi(new CentroNotifiche(), "Personal Automation Tool è ancora attivo");

            Assert.Equal("Personal Automation Tool è ancora attivo", notifica.Titolo);
            Assert.Null(notifica.Sito);
        }

        [Fact]
        public void QualunqueSito_PrefissoDalSuoNome()
        {
            var sito = new SiteDescriptor(SiteId.Da("imc_altro"), "IMC Altro", "Ruolo", [], []);

            var notifica = new CentroNotifiche().Aggiungi("Titolo", "testo", IconeNotifica.Avviso, TonoNotifica.Neutro, sito: sito);

            Assert.Equal("[IMC Altro] Titolo", notifica.Titolo);
            Assert.Equal(sito.Id, notifica.Sito);
        }
    }
}
