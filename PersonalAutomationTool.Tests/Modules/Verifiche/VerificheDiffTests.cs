using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Linq;
using PersonalAutomationTool.Sites.ImcAvMilano.Modules.Verifiche;
using Xunit;

namespace PersonalAutomationTool.Tests.Modules.Verifiche
{
    /// <summary>
    /// Tier 1: il motore di confronto di VERIFICHE (§6.1-quadragies-novies di PROJECT_MEMORY.md) — cosa è
    /// un'aggiunta, cosa una rimozione, cosa non è una variazione affatto — e l'allineamento della
    /// collezione a video, con le barre rosse al loro posto e senza mai svuotarla.
    /// </summary>
    public sealed class VerificheDiffTests
    {
        private static VerificheModel Riga(string treno, string loco, string avaria, int numeroRiga = 0,
            string flotta = "500", string file = @"C:\Hitachi Group\Verifiche ETR500.xlsx") => new()
        {
            Treno = treno,
            Loco = loco,
            Avaria = avaria,
            SourceTreno = treno,
            SourceLoco = loco,
            SourceRowNumber = numeroRiga,
            SourceFilePath = file,
            FleetIdentifier = flotta,
        };

        /// <summary>Una nuova lettura: righe nuove di zecca con lo stesso contenuto, come le produce il lettore.</summary>
        private static List<VerificheModel> Rilettura(IEnumerable<VerificheModel> righe) =>
            righe.Select((r, i) => Riga(r.Treno, r.Loco, r.Avaria, i + 2, r.FleetIdentifier, r.SourceFilePath)).ToList();

        // ------------------------------------------------------------------------------------------
        // Confronta
        // ------------------------------------------------------------------------------------------

        [Fact]
        public void FileRisalvatoSenzaModifiche_NessunaVariazione_StesseIstanze()
        {
            var prima = new List<VerificheModel> { Riga("1", "A", "x", 2), Riga("2", "B", "y", 3) };

            var esito = VerificheDiff.Confronta(prima, Rilettura(prima));

            Assert.False(esito.HaVariazioni);
            Assert.Same(prima[0], esito.Righe[0]);
            Assert.Same(prima[1], esito.Righe[1]);
        }

        [Fact]
        public void RigaAggiunta_RiconosciutaNellaSuaPosizione()
        {
            var prima = new List<VerificheModel> { Riga("1", "A", "x"), Riga("3", "C", "z") };
            var dopo = new List<VerificheModel> { Riga("1", "A", "x"), Riga("2", "B", "y"), Riga("3", "C", "z") };

            var esito = VerificheDiff.Confronta(prima, dopo);

            Assert.Same(dopo[1], Assert.Single(esito.Aggiunte));
            Assert.Empty(esito.Rimosse);
            Assert.Equal(["1", "2", "3"], esito.Righe.Select(r => r.Treno));
        }

        [Fact]
        public void RigaRimossa_Riconosciuta()
        {
            var prima = new List<VerificheModel> { Riga("1", "A", "x"), Riga("2", "B", "y"), Riga("3", "C", "z") };
            var dopo = new List<VerificheModel> { Riga("1", "A", "x"), Riga("3", "C", "z") };

            var esito = VerificheDiff.Confronta(prima, dopo);

            Assert.Same(prima[1], Assert.Single(esito.Rimosse));
            Assert.Empty(esito.Aggiunte);
        }

        [Fact]
        public void RigaTolta_LeSuccessiveCambianoNumeroDiRigaMaNonSonoVariazioni()
        {
            // Il numero di riga non fa parte della chiave: togliere la riga 3 sposta in su tutte le altre.
            var prima = new List<VerificheModel> { Riga("1", "A", "x", 2), Riga("2", "B", "y", 3), Riga("3", "C", "z", 4) };
            var dopo = new List<VerificheModel> { Riga("1", "A", "x", 2), Riga("3", "C", "z", 3) };

            var esito = VerificheDiff.Confronta(prima, dopo);

            Assert.Single(esito.Rimosse);
            Assert.Empty(esito.Aggiunte);
            // L'istanza rimasta porta il numero di riga NUOVO: è quello che usa "Verifica Eseguita".
            Assert.Same(prima[2], esito.Righe[1]);
            Assert.Equal(3, prima[2].SourceRowNumber);
        }

        [Fact]
        public void FileRinominatoDaVerificaEseguita_NonEUnaVariazione_ProvenienzaAggiornata()
        {
            var prima = new List<VerificheModel> { Riga("1", "A", "x", file: @"C:\H\Verifiche ETR500 240826 14_31 Rossi.xlsx") };
            var dopo = new List<VerificheModel> { Riga("1", "A", "x", file: @"C:\H\Verifiche ETR500 250826 09_10 Bianchi.xlsx") };

            var esito = VerificheDiff.Confronta(prima, dopo);

            Assert.False(esito.HaVariazioni);
            Assert.Equal(@"C:\H\Verifiche ETR500 250826 09_10 Bianchi.xlsx", prima[0].SourceFilePath);
        }

        [Fact]
        public void SoloSpaziOMaiuscoleDiversi_NonEUnaVariazione_TestoAggiornato()
        {
            var prima = new List<VerificheModel> { Riga("ETR 500", "A", "porta  bloccata") };
            var dopo = new List<VerificheModel> { Riga("etr 500 ", "a", " Porta\nbloccata") };

            var esito = VerificheDiff.Confronta(prima, dopo);

            Assert.False(esito.HaVariazioni);
            Assert.Equal(" Porta\nbloccata", prima[0].Avaria);
        }

        [Fact]
        public void AvariaModificata_RimossaEAggiunta()
        {
            var prima = new List<VerificheModel> { Riga("1", "A", "porta bloccata") };
            var dopo = new List<VerificheModel> { Riga("1", "A", "porta bloccata e finestrino rotto") };

            var esito = VerificheDiff.Confronta(prima, dopo);

            Assert.Single(esito.Aggiunte);
            Assert.Single(esito.Rimosse);
        }

        [Fact]
        public void RigheIdentiche_SonoContateUnaPerUna()
        {
            var prima = new List<VerificheModel> { Riga("1", "A", "x"), Riga("1", "A", "x") };
            var dopo = new List<VerificheModel> { Riga("1", "A", "x") };

            var esito = VerificheDiff.Confronta(prima, dopo);

            Assert.Same(prima[1], Assert.Single(esito.Rimosse));
            Assert.Same(prima[0], Assert.Single(esito.Righe));
        }

        [Fact]
        public void Flotta1000_TrenoRisoltoDalDatabase_NonCambiaLaChiave()
        {
            // A video "31" (dal database), nel foglio "ETR1000": la chiave usa il valore del foglio.
            var aVideo = Riga("ETR1000", "831", "x", flotta: "1000");
            aVideo.Treno = "31";
            var riletta = Riga("ETR1000", "831", "x", flotta: "1000");

            var esito = VerificheDiff.Confronta([aVideo], [riletta]);

            Assert.False(esito.HaVariazioni);
        }

        [Fact]
        public void StessoContenutoInFlotteDiverse_NonSiConfondono()
        {
            Assert.NotEqual(
                VerificheDiff.Chiave(Riga("1", "A", "x", flotta: "500")),
                VerificheDiff.Chiave(Riga("1", "A", "x", flotta: "700")));
        }

        [Theory]
        [InlineData("  porta \t bloccata\r\n ", "PORTA BLOCCATA")]
        [InlineData("", "")]
        [InlineData("   ", "")]
        [InlineData("Àbc", "ÀBC")]
        public void Normalizza_SpaziEMaiuscole(string testo, string atteso) =>
            Assert.Equal(atteso, VerificheDiff.Normalizza(testo));

        // ------------------------------------------------------------------------------------------
        // Applica
        // ------------------------------------------------------------------------------------------

        private static ObservableCollection<VerificheModel> Collezione(params VerificheModel[] righe) => new(righe);

        [Fact]
        public void Applica_NonSvuotaMaiLaCollezione()
        {
            var a = Riga("1", "A", "x");
            var b = Riga("2", "B", "y");
            var collezione = Collezione(a, b);
            var azioni = new List<NotifyCollectionChangedAction>();
            collezione.CollectionChanged += (_, e) => azioni.Add(e.Action);

            var c = Riga("3", "C", "z");
            VerificheDiff.Applica(collezione, VerificheDiff.Confronta([a, b], [Riga("1", "A", "x"), c]), conBarreRosse: true);

            Assert.DoesNotContain(NotifyCollectionChangedAction.Reset, azioni);
            Assert.DoesNotContain(NotifyCollectionChangedAction.Remove, azioni); // b resta come barra rossa
        }

        [Fact]
        public void Applica_RimossaDiventaBarraRossaNelPuntoInCuiStava()
        {
            var a = Riga("1", "A", "x");
            var b = Riga("2", "B", "y");
            var c = Riga("3", "C", "z");
            var collezione = Collezione(a, b, c);

            VerificheDiff.Applica(collezione, VerificheDiff.Confronta([a, b, c], Rilettura([a, c])), conBarreRosse: true);

            Assert.Equal([a, b, c], collezione);
            Assert.Equal(StatoVisivoVerifica.Rimossa, b.StatoVisivo);
            Assert.False(b.PuoEssereArchiviata);
        }

        [Fact]
        public void Applica_SenzaBarreRosse_LaRimossaEsceSubito()
        {
            var a = Riga("1", "A", "x");
            var b = Riga("2", "B", "y");
            var collezione = Collezione(a, b);

            VerificheDiff.Applica(collezione, VerificheDiff.Confronta([a, b], Rilettura([a])), conBarreRosse: false);

            Assert.Equal([a], collezione);
        }

        [Fact]
        public void Applica_AggiuntaInseritaNellaPosizioneDelFile()
        {
            var a = Riga("1", "A", "x");
            var c = Riga("3", "C", "z");
            var collezione = Collezione(a, c);
            var nuova = Riga("2", "B", "y");

            VerificheDiff.Applica(collezione, VerificheDiff.Confronta([a, c], [Riga("1", "A", "x"), nuova, Riga("3", "C", "z")]), conBarreRosse: true);

            Assert.Equal([a, nuova, c], collezione);
        }

        [Fact]
        public void Applica_RigheRiordinate_SpostateNonRicreate()
        {
            var a = Riga("1", "A", "x");
            var b = Riga("2", "B", "y");
            var c = Riga("3", "C", "z");
            var collezione = Collezione(a, b, c);
            var azioni = new List<NotifyCollectionChangedAction>();
            collezione.CollectionChanged += (_, e) => azioni.Add(e.Action);

            VerificheDiff.Applica(collezione, VerificheDiff.Confronta([a, b, c], Rilettura([c, a, b])), conBarreRosse: true);

            Assert.Equal([c, a, b], collezione);
            Assert.All(azioni, azione => Assert.Equal(NotifyCollectionChangedAction.Move, azione));
        }

        [Fact]
        public void Applica_AggiornamentiRavvicinati_LeBarreRossePrecedentiRestanoAlLoroPosto()
        {
            var a = Riga("1", "A", "x");
            var b = Riga("2", "B", "y");
            var c = Riga("3", "C", "z");
            var collezione = Collezione(a, b, c);

            // Primo aggiornamento: tolta b.
            VerificheDiff.Applica(collezione, VerificheDiff.Confronta([a, b, c], Rilettura([a, c])), conBarreRosse: true);
            // Secondo, prima che la barra rossa di b sia sparita: aggiunta d in fondo, tolta a.
            var reali = collezione.Where(r => !r.IsRimossa).ToList();
            var d = Riga("4", "D", "w");
            VerificheDiff.Applica(collezione, VerificheDiff.Confronta(reali, [Riga("3", "C", "z"), d]), conBarreRosse: true);

            Assert.Equal([a, b, c, d], collezione);
            Assert.True(a.IsRimossa);
            Assert.True(b.IsRimossa);
            Assert.Equal([c, d], collezione.Where(r => !r.IsRimossa));
        }

        [Fact]
        public void Applica_RigaRiaggiuntaMentreLaSuaBarraRossaEAncoraAVideo_ENuovaEDistinta()
        {
            var a = Riga("1", "A", "x");
            var collezione = Collezione(a);
            VerificheDiff.Applica(collezione, VerificheDiff.Confronta([a], []), conBarreRosse: true);

            var riaggiunta = Riga("1", "A", "x");
            var esito = VerificheDiff.Confronta(collezione.Where(r => !r.IsRimossa).ToList(), [riaggiunta]);
            VerificheDiff.Applica(collezione, esito, conBarreRosse: true);

            Assert.Same(riaggiunta, Assert.Single(esito.Aggiunte));
            Assert.Equal([a, riaggiunta], collezione);
        }

        // ------------------------------------------------------------------------------------------
        // ValutaLettura: niente falsi "tutte le verifiche rimosse"
        // ------------------------------------------------------------------------------------------

        [Fact]
        public void LetturaNonAttendibile_Scartata() =>
            Assert.Equal(VerificheDiff.Decisione.Scarta,
                VerificheDiff.ValutaLettura(baseAcquisita: true, 1, 0, affidabile: false, fileNellaLettura: 1));

        [Fact]
        public void PrimaLetturaSenzaFile_Applicata() =>
            Assert.Equal(VerificheDiff.Decisione.Applica,
                VerificheDiff.ValutaLettura(baseAcquisita: false, 0, 0, affidabile: true, fileNellaLettura: 0));

        [Fact]
        public void FileScomparsi_LaPrimaVoltaSiAttendeConferma() =>
            Assert.Equal(VerificheDiff.Decisione.AttendiConferma,
                VerificheDiff.ValutaLettura(baseAcquisita: true, 1, 0, affidabile: true, fileNellaLettura: 0));

        [Fact]
        public void FileScomparsi_ConfermatiDaUnaSecondaLettura_Applicata() =>
            Assert.Equal(VerificheDiff.Decisione.Applica,
                VerificheDiff.ValutaLettura(baseAcquisita: true, 1, 1, affidabile: true, fileNellaLettura: 0));

        [Fact]
        public void LetturaNormale_Applicata() =>
            Assert.Equal(VerificheDiff.Decisione.Applica,
                VerificheDiff.ValutaLettura(baseAcquisita: true, 1, 0, affidabile: true, fileNellaLettura: 1));
    }
}
