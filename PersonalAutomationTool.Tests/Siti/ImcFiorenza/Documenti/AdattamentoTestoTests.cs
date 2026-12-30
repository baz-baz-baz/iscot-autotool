using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using PersonalAutomationTool.Sites.ImcFiorenza.Documenti;
using Xunit;

namespace PersonalAutomationTool.Tests.Siti.ImcFiorenza.Documenti
{
    /// <summary>
    /// Un testo lungo si fa stare nel suo riquadro senza toglierne nulla: prima a capo, poi con il carattere più piccolo. Le misure dei riquadri sono quelle dei
    /// moduli veri, e quante righe ci stanno è ciò che si è letto nei PDF fatti da Excel.
    /// </summary>
    public sealed class AdattamentoTestoTests
    {
        private const double Scala = 0.975; // dai punti di Excel a quelli della pagina

        private static CampoDocumento Campo(double larghezza, double altezza, double corpo, bool aCapo, bool grassetto = false, VerticalAlignment verticale = VerticalAlignment.Center, TipoCampo tipo = TipoCampo.Testo) =>
            new("X1", "Campo", tipo, new Rect(100, 100, larghezza, altezza))
            {
                Carattere = "Tahoma", Corpo = corpo * Scala, Passi = AdattamentoTesto.Passi(corpo), Passo = AdattamentoTesto.Passo * Scala, ACapo = aCapo, Grassetto = grassetto, Verticale = verticale,
            };

        private static readonly CampoDocumento Strumento = Campo(96.3, 19.4, 8, aCapo: true, grassetto: true);
        private static readonly CampoDocumento DataAvaria = Campo(96.3, 23.8, 8, aCapo: false);
        private static readonly CampoDocumento Avaria = Campo(336.9, 74.7, 10, aCapo: true, verticale: VerticalAlignment.Top, tipo: TipoCampo.TestoLungo);
        private static readonly CampoDocumento Descrizione = Campo(240.7, 132.8, 10, aCapo: true, verticale: VerticalAlignment.Top, tipo: TipoCampo.TestoLungo);

        private static string Righe(int quante) => string.Join("\n", Enumerable.Repeat("riga", quante));

        [Theory]
        [InlineData(10, 10)]
        [InlineData(8, 6)]
        [InlineData(5, 0)]
        [InlineData(4, 0)] // un modello già più piccolo del minimo resta com'è
        public void Passi_FinoAlCarattereMinimo(double corpo, int passi) => Assert.Equal(passi, AdattamentoTesto.Passi(corpo));

        [Theory]
        [InlineData("SIMGIT")]
        [InlineData("Generatore di codici RSC")]
        [InlineData("Chiave dinamometrica Beta 606/6")]
        [InlineData("")]
        public void CiStaGia_RestaComeNelModello(string nome) => Assert.Equal(new Adattamento(0, ACapo: true), AdattamentoTesto.Per(Strumento, nome));

        [Fact]
        public void NomeLungo_SiRimpicciolisceQuantoBasta()
        {
            var lungo = AdattamentoTesto.Per(Strumento, "MANOMETRO DIGITALE CAMPIONE PER IMPIANTO");
            var piuLungo = AdattamentoTesto.Per(Strumento, "Generatore di codici RSC portatile con sonda di prova per impianti SCMT");

            Assert.NotNull(lungo);
            Assert.NotNull(piuLungo);
            Assert.InRange(lungo.Value.Passi, 1, piuLungo.Value.Passi);
            Assert.True(AdattamentoTesto.Corpo(Strumento, piuLungo.Value) >= AdattamentoTesto.CorpoMinimo * Scala - 0.001);
        }

        /// <summary>Dove il modello non va a capo, prima di rimpicciolire si va a capo: se il riquadro è alto, il carattere resta quello.</summary>
        [Fact]
        public void RiquadroSenzaACapo_PrimaVaACapo()
        {
            Assert.Equal(new Adattamento(0, ACapo: false), AdattamentoTesto.Per(DataAvaria, "18/12/2026 - 08:27"));
            Assert.Equal(new Adattamento(0, ACapo: true), AdattamentoTesto.Per(DataAvaria, "21/12/2026 - Scadenza 12 mesi"));
        }

        /// <summary>Una data vera è un numero: Excel non la manda a capo, si può solo rimpicciolire.</summary>
        [Fact]
        public void Data_NonVaMaiACapo()
        {
            var data = Campo(30, 20, 8, aCapo: false, tipo: TipoCampo.Data);

            var adattamento = AdattamentoTesto.Per(data, "21/12/2026");
            Assert.True(adattamento is null or { Passi: > 0, ACapo: false });
            for (var p = AdattamentoTesto.Prossimo(data, "21/12/2026", null); p is not null; p = AdattamentoTesto.Prossimo(data, "21/12/2026", p)) Assert.False(p.Value.ACapo);
        }

        /// <summary>Una parola più larga del riquadro si spezza, ma solo se nemmeno con il carattere più piccolo resta intera.</summary>
        [Fact]
        public void ParolaSenzaSpazi_SiSpezzaPerUltimo()
        {
            Assert.InRange(AdattamentoTesto.Per(DataAvaria, "ELO_ERTMS_BL3_02.02.B06")!.Value.Passi, 1, 6);
            Assert.True(AdattamentoTesto.Per(DataAvaria, new string('W', 25)) is { ACapo: true });
        }

        /// <summary>Quante righe tiene davvero Excel, con l'ultima intera: a carattere pieno, l'undicesima della descrizione e la sesta dell'avaria uscivano tagliate dal bordo.</summary>
        [Fact]
        public void Righe_QuanteNeStampaExcel()
        {
            Assert.Equal(0, AdattamentoTesto.Per(Descrizione, Righe(10))!.Value.Passi);
            Assert.InRange(AdattamentoTesto.Per(Descrizione, Righe(11))!.Value.Passi, 1, 2);
            Assert.Equal(0, AdattamentoTesto.Per(Avaria, Righe(5))!.Value.Passi);
            Assert.InRange(AdattamentoTesto.Per(Avaria, Righe(6))!.Value.Passi, 1, 2);
            Assert.InRange(AdattamentoTesto.Per(Avaria, Righe(7))!.Value.Passi, 3, 5);
            Assert.NotNull(AdattamentoTesto.Per(Strumento, Righe(3)));
            Assert.Null(AdattamentoTesto.Per(Strumento, Righe(4)));
        }

        /// <summary>Quando la stima non basta, si va avanti di un passo alla volta e si finisce: mai due volte lo stesso tentativo.</summary>
        [Fact]
        public void Prossimo_SempreAvanti_FinoAlMinimo()
        {
            foreach (var (campo, testo) in new[] { (Strumento, "Chiave"), (Strumento, Righe(9)), (DataAvaria, "21/12/2026 - Scadenza 12 mesi"), (Descrizione, Righe(12)) })
            {
                var provati = new List<Adattamento>();
                for (var p = AdattamentoTesto.Prossimo(campo, testo, null); p is not null; p = AdattamentoTesto.Prossimo(campo, testo, p)) provati.Add(p.Value);

                Assert.InRange(provati.Count, 1, campo.Passi + 1);
                Assert.Equal(provati.Count, provati.Distinct().Count());
                Assert.Equal(provati.Select(p => p.Passi).Order(), provati.Select(p => p.Passi));
                Assert.Equal(campo.Passi, provati[^1].Passi);
                Assert.DoesNotContain(new Adattamento(0, campo.ACapo), provati); // è quello del modello, già provato
            }
        }

        [Fact]
        public void TestoEnorme_NonCiSta_ESiDiceDiQuanto()
        {
            string enorme = string.Join(" ", Enumerable.Repeat("Testo oltre ogni soglia.", 300));

            Assert.Null(AdattamentoTesto.Per(Descrizione, enorme));
            string eccedenza = AdattamentoTesto.Eccedenza(Descrizione, enorme);
            Assert.Matches(@"^anche con il carattere più piccolo occupa \d+ righe e il riquadro ne tiene \d+, \d+ di troppo\. Togli almeno \d+ caratteri su \d+$", eccedenza);

            // Seguito il consiglio, ci sta.
            int daTogliere = int.Parse(eccedenza.Split("almeno ")[1].Split(' ')[0]);
            Assert.NotNull(AdattamentoTesto.Per(Descrizione, enorme[..^daTogliere]));
            Assert.Null(AdattamentoTesto.Per(Descrizione, enorme[..^(daTogliere / 2)]));
        }

        [Fact]
        public void TanteRigheCorte_SiConsigliaDiAndareACapoMeno() =>
            Assert.EndsWith(", o vai a capo meno volte", AdattamentoTesto.Eccedenza(Strumento, Righe(6)));

        /// <summary>Si tolgono solo gli spazi che non dicono nulla: ogni parola, ogni riga e una riga vuota fra due paragrafi restano.</summary>
        [Theory]
        [InlineData("uno  due   tre", "uno due tre")]
        [InlineData("uno  \ndue", "uno\ndue")]
        [InlineData("uno\n\n\n\ndue", "uno\n\ndue")]
        [InlineData("uno\n\ndue", "uno\n\ndue")]
        [InlineData("  uno\n- due", "uno\n- due")]
        public void Compatta_SoloSpaziSuperflui(string testo, string atteso)
        {
            Assert.Equal(atteso, AdattamentoTesto.Compatta(testo));
            Assert.Equal(testo.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries), AdattamentoTesto.Compatta(testo).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        }
    }
}
