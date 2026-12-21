using System;
using System.IO;
using System.Linq;
using PersonalAutomationTool.Sites.ImcAvMilano.Core;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.RealtimeImc;
using Xunit;
using PersonalAutomationTool.Shell.Infrastruttura;

namespace PersonalAutomationTool.Tests.Core.RealtimeImc
{
    /// <summary>
    /// Il registro accanto al PDF è l'unica cosa del tabulato che una persona legge: le righe devono dire in
    /// parole semplici cosa è successo e cosa resta valido, senza messaggi tecnici (che vanno nel log degli errori).
    /// </summary>
    public sealed class RegistroLettureRealtimeImcTests : IDisposable
    {
        private static readonly DateTimeOffset Quando = new(2026, 3, 14, 9, 30, 0, TimeSpan.FromHours(1));

        private readonly DirectoryInfo _cartella = Directory.CreateTempSubdirectory("PatTests_RegistroRealtime_");

        public void Dispose()
        {
            try { _cartella.Delete(recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        private static TabulatoRealtimeImc Tabulato(params RigaTabulatoRealtimeImc[] righe) => new()
        {
            NomeFile = MonitorRealtimeImc.NomeFile,
            Impronta = "3F2A9C01B7D4E5F60718293A4B5C6D7E8F90A1B2C3D4E5F60718293A4B5C6D7E",
            UltimaModificaFile = new DateTime(2026, 3, 14, 9, 29, 58),
            LettoAlle = Quando,
            Righe = righe,
            Annotazioni = [],
        };

        private static RigaTabulatoRealtimeImc Riga(SezioneTabulato sezione, StatoMovimento stato, string materiale) => new()
        {
            Sezione = sezione,
            Stato = stato,
            MaterialeTesto = materiale,
            Materiale = MaterialeRotabile.Interpreta(materiale),
        };

        [Fact]
        public void RigaLettura_ConteggiPerStatoETreni()
        {
            var tabulato = Tabulato(
                Riga(SezioneTabulato.Ingressi, StatoMovimento.Arrivato, "700-031"),
                Riga(SezioneTabulato.Ingressi, StatoMovimento.InArrivo, "1000-058"),
                Riga(SezioneTabulato.TagliDaServizio, StatoMovimento.Arrivato, "500-061"),
                Riga(SezioneTabulato.Uscite, StatoMovimento.Uscito, "700-031"),
                Riga(SezioneTabulato.UlterioriUscite, StatoMovimento.InUscita, "500-062"));

            Assert.Equal(
                "2026-03-14 09:30:00 · REALTIME IMC AV Milano.pdf del 14/03 09:29:58 · 3 ingressi (2 arrivati), 2 uscite (1 uscito) · 4 treni · impronta 3F2A9C01B7D4",
                RegistroLettureRealtimeImc.RigaLettura(tabulato));
        }

        [Fact]
        public void RigaLettura_Singolare()
        {
            var tabulato = Tabulato(Riga(SezioneTabulato.Ingressi, StatoMovimento.Arrivato, "700-031"));

            Assert.Contains("· 1 ingresso (1 arrivato), 0 uscite (0 usciti) · 1 treno ·", RegistroLettureRealtimeImc.RigaLettura(tabulato));
        }

        [Fact]
        public void RigaErrore_SenzaTabulatoPrecedente_LoDice()
        {
            string riga = RegistroLettureRealtimeImc.RigaErrore(Quando, MonitorRealtimeImc.NomeFile, new InvalidDataException("xref"), precedente: null);

            Assert.Equal(
                "2026-03-14 09:30:00 · REALTIME IMC AV Milano.pdf · NON LETTO: il PDF è danneggiato o incompleto (forse ancora in scrittura); " +
                "sarà riletto alla prossima modifica. Nessun tabulato disponibile finché il file non viene letto.",
                riga);
        }

        [Fact]
        public void RigaErrore_ConTabulatoPrecedente_DiceQualeRestaValido()
        {
            string riga = RegistroLettureRealtimeImc.RigaErrore(Quando.AddMinutes(20), MonitorRealtimeImc.NomeFile,
                new UnauthorizedAccessException("Access to the path is denied."), Tabulato());

            Assert.Equal(
                "2026-03-14 09:50:00 · REALTIME IMC AV Milano.pdf · NON LETTO: accesso al file negato (permessi della cartella). " +
                "Resta valido il tabulato letto il 14/03 alle 09:30:00.",
                riga);
        }

        [Fact]
        public void Motivo_ErroriDellaLibreriaPdf_SenzaTestoTecnicoInInglese()
        {
            // I messaggi di PdfPig sono in inglese e parlano di xref e oggetti: non servono a chi apre il registro.
            string motivo = RegistroLettureRealtimeImc.Motivo(new InvalidOperationException("Could not find the cross reference table"));

            Assert.Equal("il PDF è danneggiato o incompleto (forse ancora in scrittura); sarà riletto alla prossima modifica", motivo);
        }

        [Fact]
        public void Motivo_FormatoDiverso_EFileSparito()
        {
            Assert.StartsWith("il PDF non contiene le tabelle del tabulato",
                RegistroLettureRealtimeImc.Motivo(new TabulatoNonRiconosciutoException("x")));
            Assert.Equal("il file è sparito durante la lettura",
                RegistroLettureRealtimeImc.Motivo(new FileNotFoundException("x")));
        }

        [Fact]
        public void Motivo_FileBloccatoDaUnAltroProgramma_ErroreVeroDiWindows()
        {
            string percorso = Path.Combine(_cartella.FullName, MonitorRealtimeImc.NomeFile);
            File.WriteAllBytes(percorso, [1, 2, 3]);

            Exception errore;
            using (new FileStream(percorso, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                errore = Assert.ThrowsAny<IOException>(() => LetturaFileCondivisa.CopiaInMemoria(percorso));

            Assert.Equal("il file è bloccato da un altro programma; sarà riletto alla prossima modifica o al prossimo avvio",
                RegistroLettureRealtimeImc.Motivo(errore));
        }

        [Fact]
        public void Scrivi_Utf8ConBomSoloAllaCreazione_LeggibileNelBloccoNote()
        {
            RegistroLettureRealtimeImc.Scrivi(_cartella.FullName, "prima · è");
            RegistroLettureRealtimeImc.Scrivi(_cartella.FullName, "dopo · à");

            byte[] contenuto = File.ReadAllBytes(Path.Combine(_cartella.FullName, RegistroLettureRealtimeImc.NomeFile));
            byte[] bom = [0xEF, 0xBB, 0xBF];
            Assert.Equal(bom, contenuto[..3]);
            Assert.Equal(1, Enumerable.Range(0, contenuto.Length - 2).Count(i => contenuto.AsSpan(i, 3).SequenceEqual(bom)));
            Assert.Equal(["prima · è", "dopo · à"], File.ReadAllLines(Path.Combine(_cartella.FullName, RegistroLettureRealtimeImc.NomeFile)));
        }

        [Fact]
        public void Scrivi_OltreLaDimensioneMassima_RuotaIlRegistro()
        {
            string registro = Path.Combine(_cartella.FullName, RegistroLettureRealtimeImc.NomeFile);
            File.WriteAllText(registro, new string('x', (int)RegistroLettureRealtimeImc.DimensioneMassima + 1));

            RegistroLettureRealtimeImc.Scrivi(_cartella.FullName, "riga nuova");

            Assert.Equal(["riga nuova"], File.ReadAllLines(registro));
            string precedente = Path.Combine(_cartella.FullName, RegistroLettureRealtimeImc.NomeFilePrecedente);
            Assert.Equal(RegistroLettureRealtimeImc.DimensioneMassima + 1, new FileInfo(precedente).Length);
            Assert.Equal(2, _cartella.GetFiles().Length);
        }

        [Fact]
        public void Scrivi_RegistroApertoInUnEditor_AggiungeComunque()
        {
            string registro = Path.Combine(_cartella.FullName, RegistroLettureRealtimeImc.NomeFile);
            File.WriteAllText(registro, "prima" + Environment.NewLine);

            // Un editor (Blocco note) apre il file in lettura e lascia scrivere gli altri.
            using (new FileStream(registro, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                RegistroLettureRealtimeImc.Scrivi(_cartella.FullName, "dopo");

            Assert.Equal(["prima", "dopo"], File.ReadAllLines(registro));
        }
    }
}
