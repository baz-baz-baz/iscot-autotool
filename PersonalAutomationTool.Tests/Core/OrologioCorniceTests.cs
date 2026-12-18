using System;
using System.Collections.Generic;
using PersonalAutomationTool.Core;
using PersonalAutomationTool.Core.Eventi;
using Xunit;

namespace PersonalAutomationTool.Tests.Core
{
    /// <summary>
    /// L'orologio della cornice (DESIGN_CANTIERI.md §7.10): si sveglia allo scoccare del minuto, notifica solo quando il
    /// minuto cambia (la data solo quando cambia il giorno) e resta fermo mentre la finestra non è in vista.
    /// </summary>
    public sealed class OrologioCorniceTests
    {
        [Theory]
        [InlineData(0, 0, 60.05)]
        [InlineData(30, 0, 30.05)]
        [InlineData(59, 900, 0.15)]
        public void Attesa_FinoAlProssimoMinuto(int secondi, int millisecondi, double attesaSecondi)
        {
            var adesso = new DateTime(2026, 12, 18, 14, 5, secondi, millisecondi);

            Assert.Equal(TimeSpan.FromSeconds(attesaSecondi), OrologioCornice.AttesaAlProssimoMinuto(adesso));
        }

        [Fact]
        public void Aggiorna_NotificaSoloAlCambioDiMinutoEDiGiorno()
        {
            AmbienteWpfTest.Esegui(() =>
            {
                var adesso = new DateTime(2026, 12, 18, 23, 58, 10);
                var bus = new EventBus(azione => azione());
                using var orologio = new OrologioCornice(bus, () => adesso);
                var notificate = new List<string?>();
                orologio.PropertyChanged += (_, e) => notificate.Add(e.PropertyName);

                Assert.Equal("23:58", orologio.Ora);
                Assert.Equal("venerdì 18 dicembre", orologio.Data);

                adesso = adesso.AddSeconds(30);
                orologio.Aggiorna();
                Assert.Empty(notificate);

                adesso = new DateTime(2026, 12, 18, 23, 59, 0);
                orologio.Aggiorna();
                Assert.Equal([nameof(OrologioCornice.Adesso), nameof(OrologioCornice.Ora)], notificate);

                notificate.Clear();
                adesso = new DateTime(2026, 12, 19, 0, 0, 1);
                orologio.Aggiorna();
                Assert.Equal([nameof(OrologioCornice.Adesso), nameof(OrologioCornice.Ora), nameof(OrologioCornice.Data)], notificate);
                Assert.Equal("00:00", orologio.Ora);
                Assert.Equal("sabato 19 dicembre", orologio.Data);
            });
        }

        [Fact]
        public void FinestraNascosta_TimerFermo_AllaRipresaOraGiusta()
        {
            AmbienteWpfTest.Esegui(() =>
            {
                var adesso = new DateTime(2026, 12, 18, 9, 0, 0);
                var bus = new EventBus(azione => azione());
                using var orologio = new OrologioCornice(bus, () => adesso);
                Assert.True(orologio.Acceso);

                bus.Pubblica(new VisibilitaApplicazioneCambiata(InVista: false));
                Assert.False(orologio.Acceso);

                adesso = new DateTime(2026, 12, 18, 11, 30, 0);
                bus.Pubblica(new VisibilitaApplicazioneCambiata(InVista: true));
                Assert.True(orologio.Acceso);
                Assert.Equal("11:30", orologio.Ora);
            });
        }
    }
}
