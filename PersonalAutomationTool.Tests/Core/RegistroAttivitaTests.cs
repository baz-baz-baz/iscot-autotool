using System;
using System.Collections.Generic;
using System.Linq;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.Attivita;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.Eventi;
using Xunit;
using PersonalAutomationTool.Shell.Infrastruttura;

namespace PersonalAutomationTool.Tests.Core
{
    /// <summary>Il registro delle operazioni riuscite per "Attività recenti": in memoria, al massimo otto, dalla più recente.</summary>
    public sealed class RegistroAttivitaTests
    {
        private readonly EventBus _bus = new(azione => azione());
        private DateTime _adesso = new(2026, 12, 14, 9, 0, 0);

        private RegistroAttivita Nuovo() => new(_bus, () => _adesso);

        [Fact]
        public void DallaPiuRecente_AnnunciataSulBus()
        {
            var annunciate = new List<Attivita>();
            using var _ = _bus.Sottoscrivi<AttivitaRegistrata>(e => annunciate.Add(e.Attivita));
            var registro = Nuovo();

            registro.Registra(TipoAttivita.Cartelle, "Cartelle create", " ETR700 31 ");
            _adesso = _adesso.AddMinutes(5);
            registro.Registra(TipoAttivita.Zip, "2 cartelle archiviate in ZIP");

            Assert.Equal(["2 cartelle archiviate in ZIP", "Cartelle create"], registro.Recenti.Select(a => a.Testo));
            Assert.Equal("ETR700 31", registro.Recenti[1].Oggetto);
            Assert.Equal(string.Empty, registro.Recenti[0].Oggetto);
            Assert.Equal(new DateTime(2026, 12, 14, 9, 5, 0), registro.Recenti[0].Quando);
            Assert.Equal(registro.Recenti.Reverse(), annunciate);
        }

        [Fact]
        public void AlMassimoOtto_LePiuVecchieEsconoDalFondo()
        {
            var registro = Nuovo();

            for (int i = 1; i <= 11; i++) registro.Registra(TipoAttivita.Pdf, $"operazione {i}");

            Assert.Equal(RegistroAttivita.Massimo, registro.Recenti.Count);
            Assert.Equal("operazione 11", registro.Recenti[0].Testo);
            Assert.Equal("operazione 4", registro.Recenti[^1].Testo);
        }

        [Fact]
        public void TestoVuoto_NonRegistraNulla()
        {
            int annunci = 0;
            using var _ = _bus.Sottoscrivi<AttivitaRegistrata>(_ => annunci++);
            var registro = Nuovo();

            registro.Registra(TipoAttivita.Email, "  ");

            Assert.Empty(registro.Recenti);
            Assert.Equal(0, annunci);
        }
    }
}
