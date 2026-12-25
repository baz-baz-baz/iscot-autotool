using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using PersonalAutomationTool.Sites.ImcFiorenza.Componenti;
using Xunit;

namespace PersonalAutomationTool.Tests.Siti.ImcFiorenza.Componenti
{
    /// <summary>Dal file Excel al catalogo, e come ci si cerca. I file sono inventati, con la forma di quelli veri.</summary>
    public sealed class CatalogoComponentiTests
    {
        private const string Etr522 = "ETR521CAB2FNM_099", Etr521 = "ETR521CAB1TN_001";

        private static readonly OrigineCatalogo Origine = new("prova.xls", "abc", DateTime.UnixEpoch, DateTime.UnixEpoch);

        private static CatalogoComponenti Estrai(byte[] file, FamigliaTreni famiglia) => EstrattoreCatalogo.Estrai(CartellaXls.Leggi(file), famiglia, Origine);

        private static List<(string Nome, string[][] Righe)> Export522() => ScrittoreXls.Export(Etr522,
            [("QUADRO  ÈLITE", " QE.100 "), ("PIASTRA N", "2/77"), ("SENZA CODICE", ""), ("ANTENNA €", "1234567")], [("PIASTRA R", "2/77")],
            [("FOGLIO1_1POS02", "QE0.100"), ("FOGLIO1_1POS02", "QE.300"), ("FOGLIO1_2POS01", "2/78")]);

        [Theory]
        [InlineData("ETR421", FamigliaTreni.Etr421522)]
        [InlineData("ETR522", FamigliaTreni.Etr421522)]
        [InlineData("ETR521-S1", FamigliaTreni.Etr421522)] // nel database l'ETR522 si chiama così
        [InlineData("ETR521", FamigliaTreni.Etr521)]
        [InlineData("ETR521CAB1FNM", FamigliaTreni.Etr421522)] // la NC
        [InlineData("ETR522 (521-S1) - 017 - Cab1", FamigliaTreni.Etr421522)] // il foglio di lavoro
        [InlineData("", null)]
        [InlineData(null, null)]
        [InlineData("ETR500", null)]
        public void Famiglia_DalTreno(string? treno, FamigliaTreni? attesa) => Assert.Equal(attesa, Famiglie.Di(treno));

        [Theory]
        [InlineData(false, false, 8224)]
        [InlineData(true, false, 8224)] // come i file del cantiere: struttura protetta, e quindi cifrati
        [InlineData(false, true, 8224)]
        [InlineData(true, false, 41)] // i testi continuano nel record successivo, anche a metà parola
        public void Estrae_UnPnPerApparato_QuelloDelMenu(bool cifrato, bool piccolo, int limite)
        {
            var catalogo = Estrai(ScrittoreXls.Scrivi(Export522(), cifrato, piccolo: piccolo, limite: limite), FamigliaTreni.Etr421522);

            Assert.Equal(
            [
                ("NULLA RISCONTRATO", "###"), ("CABLAGGIO", "###"), ("QUADRO  ÈLITE", "QE.100"), ("PIASTRA N", "2/77"), ("ANTENNA €", "1234567"), ("PIASTRA R", "2/77"),
            ], catalogo.Voci.Select(v => (v.Nome, v.Pn)));
            Assert.Equal((4, FamigliaTreni.Etr421522), (catalogo.Apparati, catalogo.Famiglia));
            Assert.Equal(["«SENZA CODICE» non ha PN: non si può scegliere"], catalogo.Avvisi);
            Assert.All(catalogo.Voci, v => Assert.Equal(FamigliaTreni.Etr421522, v.TrainGroup));
            Assert.DoesNotContain(catalogo.Voci, v => v.SearchKey.Contains("matricola") || v.Nome.Contains("ETR"));
        }

        [Fact]
        public void FileDellAltraFamiglia_SiRifiuta()
        {
            byte[] file521 = ScrittoreXls.Scrivi(ScrittoreXls.Export(Etr521, [("MODULO", "M.1")]));
            Assert.Single(Estrai(file521, FamigliaTreni.Etr521).Voci, v => !v.Speciale);
            Assert.Contains("il file è di un ETR 521", Assert.Throws<InvalidDataException>(() => Estrai(file521, FamigliaTreni.Etr421522)).Message);
            Assert.Contains("il file è di un ETR 421/522", Assert.Throws<InvalidDataException>(() => Estrai(ScrittoreXls.Scrivi(Export522()), FamigliaTreni.Etr521)).Message);
        }

        [Fact]
        public void FileNonAdatto_DiceChecosaManca()
        {
            string Motivo(byte[] file) => Assert.Throws<InvalidDataException>(() => Estrai(file, FamigliaTreni.Etr421522)).Message;

            Assert.Equal("manca il foglio «Rapporto1_1»", Motivo(ScrittoreXls.Scrivi([("Foglio1", [["a"]])])));
            Assert.Equal("nel foglio «Rapporto1_1» manca la colonna «Descrizione Prodotto»", Motivo(ScrittoreXls.Scrivi([("Rapporto1_1", [["a"]])])));
            Assert.Equal("non si capisce di quale treno è il file", Motivo(ScrittoreXls.Scrivi(ScrittoreXls.Export("LOCOMOTIVA", [("A", "1")]))));
            Assert.Equal("nel file non c'è nessun apparato", Motivo(ScrittoreXls.Scrivi(ScrittoreXls.Export(Etr522, []))));
            Assert.Equal("il file Excel si apre solo con una password", Motivo(ScrittoreXls.Scrivi(Export522(), cifrato: true, passwordSbagliata: true)));
            Assert.Equal("non è un file Excel .xls (97–2003)", Motivo(Encoding.UTF8.GetBytes(new string('x', 2000))));
            Assert.Equal("non è un file Excel .xls (97–2003)", Motivo([]));
        }

        /// <summary>Un file copiato a metà, o rovinato: sempre un motivo da mostrare, mai un errore d'altro genere né un ciclo senza fine.</summary>
        [Fact]
        public void FileDanneggiato_SempreUnMotivo()
        {
            byte[] intero = ScrittoreXls.Scrivi(Export522(), cifrato: true);
            var caso = new Random(7);
            for (int n = 0; n < 400; n++)
            {
                byte[] rovinato = [.. intero];
                if (n % 2 == 0) rovinato = rovinato[..caso.Next(rovinato.Length)];
                else for (int b = 0; b < 12; b++) rovinato[caso.Next(rovinato.Length)] = (byte)caso.Next(256);
                try { Estrai(rovinato, FamigliaTreni.Etr421522); }
                catch (InvalidDataException) { }
            }
        }

        /// <summary>Un vettore di prova pubblico: la cifratura è quella vera, non solo l'inverso di sé stessa.</summary>
        [Fact]
        public void Rc4_VettoreNoto() =>
            Assert.Equal("BBF316E8D940AF0AD3", Convert.ToHexString(CifraturaXls.Rc4(Encoding.ASCII.GetBytes("Key"), Encoding.ASCII.GetBytes("Plaintext"))));

        [Theory]
        [InlineData("piastra", 4)]
        [InlineData("  T   PIASTRA  ", 4)] // la «t» è anche dentro «piastra»
        [InlineData(" 7  PIASTRA ", 1)] // più parole, in qualunque ordine
        [InlineData("elite", 1)] // senza accenti
        [InlineData("562", 2)] // dentro il PN
        [InlineData("pia 563", 2)] // un pezzo del nome e uno del PN
        [InlineData("beta", 0)] // è dell'altro treno
        [InlineData("", 7)]
        public void Cerca_NomeEPn(string testo, int quanti)
        {
            var catalogo = CataloghiDiProva.Crea(FamigliaTreni.Etr421522, ("PIASTRA N", "2/563"), ("PIASTRA R", "2/563"), ("QUADRO  ÈLITE", "Q.562"), ("SCHEDA", "S.562"), ("PIASTRA V", "9"), ("ALTRO", "8"), ("PIASTRA T", "7"));
            Assert.Equal(quanti, catalogo.Cerca(testo).Count);
        }

        [Theory]
        [InlineData("piastra r", "PIASTRA PNEUMATICA R")]
        [InlineData("n pneu", "PIASTRA PNEUMATICA N")]
        [InlineData("neumatica", "PIASTRA PNEUMATICA N")] // a metà parola: l'ordine del foglio
        public void Cerca_PrimaLeParoleCheCominciano(string testo, string prima) => Assert.Equal(prima, CataloghiDiProva.Etr521.Cerca(testo)[0].Nome);

        [Fact]
        public void SearchKey_Normalizzata() => Assert.Equal("quadro elite qe.1", new VoceComponente("QUADRO  ÈLITE", "QE.1", FamigliaTreni.Etr521).SearchKey);

        [Fact]
        public void Trova_SoloNomeEPnInsieme()
        {
            var catalogo = CataloghiDiProva.Etr421522;
            Assert.Equal("PIASTRA PNEUMATICA N", catalogo.Trova("piastra  pneumatica n", "2/563062")!.Nome);
            Assert.Null(catalogo.Trova("PIASTRA PNEUMATICA N", "AL.100"));
            Assert.Null(catalogo.Trova("PIASTRA PNEUMATICA", "N 2/563062")); // non è solo il testo a dover tornare
            Assert.Null(catalogo.Trova(CataloghiDiProva.Solo521, "BE.200"));
            Assert.Equal("SCHEDA ALFA", catalogo.Esatta("al.100")!.Nome);
            Assert.Null(catalogo.Esatta("2/563062")); // è di più apparati: non si indovina
            Assert.Null(catalogo.Esatta("###"));
        }

        [Fact]
        public void NomeRipetuto_ValeLaPrimaRiga() =>
            Assert.Equal([("PIASTRA", "1"), ("ALTRO", "3")], CataloghiDiProva.Crea(FamigliaTreni.Etr521, ("PIASTRA", "1"), ("piastra ", "2"), ("ALTRO", "3")).Voci.Select(v => (v.Nome, v.Pn)));

        /// <summary>Il nome accorciato di un documento si riconosce dal PN; se potrebbe dire due apparati, non ne dice nessuno.</summary>
        [Fact]
        public void Trova_ConIlNomeScrittoDalDocumento()
        {
            var catalogo = CataloghiDiProva.Crea(FamigliaTreni.Etr521, ("MODULO RADIO PRIMO", "M.1"), ("MODULO RADIO SECONDO", "M.2"), ("MODULO RADIO TERZO", "M.2"));
            static string Breve(string nome) => nome[..12];
            Assert.Equal("MODULO RADIO PRIMO", catalogo.Trova("Modulo Radio", "M.1", Breve)?.Nome);
            Assert.Equal("MODULO RADIO TERZO", catalogo.Trova("MODULO RADIO TERZO", "M.2", Breve)?.Nome);
            Assert.Null(catalogo.Trova("MODULO RADIO", "M.2", Breve));
            Assert.Null(catalogo.Trova("MODULO RADIO", "", Breve));
            Assert.Null(catalogo.Trova("MODULO RADIO", "M.1"));
        }

        /// <summary>Un catalogo con voci di due famiglie non si può nemmeno costruire.</summary>
        [Fact]
        public void DueFamiglieInsieme_Impossibile()
        {
            var tutte = CataloghiDiProva.Etr421522.Voci.Concat(CataloghiDiProva.Etr521.Voci);
            Assert.Throws<ArgumentException>(() => new CatalogoComponenti(FamigliaTreni.Etr521, tutte, Origine));
            Assert.Throws<ArgumentException>(() => new CatalogoComponenti(FamigliaTreni.Etr521, [new("SENZA PN", " ", FamigliaTreni.Etr521)], Origine));
        }
    }
}
