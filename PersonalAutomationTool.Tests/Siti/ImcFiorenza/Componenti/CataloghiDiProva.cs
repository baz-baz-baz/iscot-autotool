using System;
using System.Linq;
using PersonalAutomationTool.Sites.ImcFiorenza.Componenti;

namespace PersonalAutomationTool.Tests.Siti.ImcFiorenza.Componenti
{
    /// <summary>Due cataloghi inventati: le piastre ci sono in entrambi, il resto in uno solo.</summary>
    internal static class CataloghiDiProva
    {
        public const string Solo421522 = "SCHEDA ALFA", Solo521 = "MODULO BETA";

        public static readonly CatalogoComponenti Etr421522 = Crea(FamigliaTreni.Etr421522,
            ("NULLA RISCONTRATO", "###"), ("CABLAGGIO", "###"), ("PIASTRA PNEUMATICA N", "2/563062"), ("PIASTRA PNEUMATICA R", "2/563062"), (Solo421522, "AL.100"), ("PIASTRA", "1"));

        public static readonly CatalogoComponenti Etr521 = Crea(FamigliaTreni.Etr521,
            ("NULLA RISCONTRATO", "###"), ("CABLAGGIO", "###"), ("PIASTRA PNEUMATICA N", "2/563062"), ("PIASTRA PNEUMATICA R", "2/563062"), (Solo521, "BE.200"));

        public static CatalogoComponenti? Di(FamigliaTreni famiglia) => famiglia == FamigliaTreni.Etr521 ? Etr521 : Etr421522;

        public static CatalogoComponenti Crea(FamigliaTreni famiglia, params (string Nome, string Pn)[] voci) =>
            new(famiglia, voci.Select(v => new VoceComponente(v.Nome, v.Pn, famiglia)), new OrigineCatalogo(famiglia.NomeFile(), "impronta", DateTime.UnixEpoch, DateTime.UnixEpoch));
    }
}
