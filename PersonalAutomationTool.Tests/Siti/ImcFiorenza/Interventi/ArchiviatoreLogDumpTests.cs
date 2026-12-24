using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using PersonalAutomationTool.Sites.ImcFiorenza.Interventi;
using Xunit;

namespace PersonalAutomationTool.Tests.Siti.ImcFiorenza.Interventi
{
    /// <summary>Lo ZIP selettivo: solo cartelle LOG e DUMP, l'originale resta, un file aperto altrove non lo ferma.</summary>
    public sealed class ArchiviatoreLogDumpTests : IDisposable
    {
        private const string Log = "SR1250031 LOG ETR421CAB1_018FNM ELO 00.00.0009 211226 Verdi", Dump = "SR1250031 DUMP ETR421CAB1_018FNM ELO 00.00.0009 211226 Verdi";
        private readonly DirectoryInfo _work = Directory.CreateTempSubdirectory("PatTests_zip_");
        private string Treno => Path.Combine(_work.FullName, "ETR421_018FNM");

        public void Dispose()
        {
            try { _work.Delete(recursive: true); } catch (IOException) { }
        }

        private string Cartella(string nome, params string[] file)
        {
            string cartella = Path.Combine(Treno, nome);
            Directory.CreateDirectory(cartella);
            foreach (string f in file)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(cartella, f))!);
                File.WriteAllText(Path.Combine(cartella, f), $"contenuto di {f}");
            }
            return cartella;
        }

        private static EsitoArchivi Comprimi(params string[] cartelle) => ArchiviatoreLogDump.Comprimi(cartelle, null, CancellationToken.None);

        [Fact]
        public void Trova_SoloLogEDump_InWorkNelTrenoOLeiStessa()
        {
            string log = Cartella(Log, "a.txt"), dump = Cartella(Dump, "a.txt");
            Cartella("Foto", "a.txt");
            Cartella("LOG vecchi", "a.txt");
            Cartella(Path.Combine(Log, "SR1250099 LOG dentro"), "a.txt");
            Directory.CreateDirectory(Path.Combine(_work.FullName, "Blueprints", "SR1 LOG finto"));

            Assert.Equal([dump, log], ArchiviatoreLogDump.Trova(_work.FullName));
            Assert.Equal([dump, log], ArchiviatoreLogDump.Trova(Treno));
            Assert.Equal([log], ArchiviatoreLogDump.Trova(log));
            Assert.Empty(ArchiviatoreLogDump.Trova(Path.Combine(Treno, "Foto")));
        }

        [Fact]
        public void Comprimi_StessoNome_OriginaleIntatto_FileApertoDaAltri()
        {
            string log = Cartella(Log, "a.txt", Path.Combine("sotto", "b.txt"));
            using var aperto = new FileStream(Path.Combine(log, "a.txt"), FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);

            var esito = Comprimi(log);

            Assert.Equal([log + ".zip"], esito.Creati);
            Assert.Empty(esito.NonArchiviate);
            using (var zip = ZipFile.OpenRead(log + ".zip"))
            {
                Assert.Equal([$"{Log}/a.txt", $"{Log}/sotto/b.txt"], zip.Entries.Select(v => v.FullName).Order(StringComparer.Ordinal));
                using var testo = new StreamReader(zip.Entries.Single(v => v.Name == "b.txt").Open());
                Assert.Equal($"contenuto di {Path.Combine("sotto", "b.txt")}", testo.ReadToEnd());
            }
            Assert.True(File.Exists(Path.Combine(log, "sotto", "b.txt")));
            Assert.Empty(Directory.GetFiles(Treno, "*.tmp"));
        }

        [Fact]
        public void Comprimi_DiNuovo_SoloSeQualcosaECambiato()
        {
            string log = Cartella(Log, "a.txt");
            Comprimi(log);
            var fatto = File.GetLastWriteTimeUtc(log + ".zip");

            Assert.Equal([log + ".zip"], Comprimi(log).Aggiornati);
            Assert.Equal(fatto, File.GetLastWriteTimeUtc(log + ".zip"));

            File.WriteAllText(Path.Combine(log, "nuovo.txt"), "altro");
            Assert.Equal([log + ".zip"], Comprimi(log).Creati);
            using var zip = ZipFile.OpenRead(log + ".zip");
            Assert.Equal(2, zip.Entries.Count);
        }

        [Fact]
        public void Comprimi_VuoteAssentiEAltreCartelle_DicePerche_SenzaFermarsi()
        {
            string vuota = Cartella(Log), dump = Cartella(Dump, "a.txt"), foto = Cartella("Foto", "a.txt");

            var esito = Comprimi(vuota, foto, Path.Combine(Treno, "SR1250099 LOG assente"), dump);

            Assert.Equal([dump + ".zip"], esito.Creati);
            Assert.Equal(["è vuota", "non è una cartella LOG o DUMP", "la cartella non c'è più"], esito.NonArchiviate.Select(n => n.Motivo));
            Assert.False(File.Exists(foto + ".zip"));
        }

        [Fact]
        public void Comprimi_Interrotto_NessunArchivioAMeta()
        {
            string log = Cartella(Log, "a.txt");
            using var annullamento = new CancellationTokenSource();

            Assert.Throws<OperationCanceledException>(() => ArchiviatoreLogDump.Comprimi([log], _ => annullamento.Cancel(), annullamento.Token));

            Assert.Equal([log], Directory.GetFileSystemEntries(Treno));
        }

        /// <summary>Uno ZIP fatto a mano con qualcosa in più non si perde, e non finisce fra quelli da inviare; se ha solo gli stessi file si sostituisce.</summary>
        [Fact]
        public void Comprimi_ZipFattoAManoConAltro_RestaAccanto()
        {
            string log = Cartella(Log, "a.txt");
            using (var aMano = ZipFile.Open(log + ".zip", ZipArchiveMode.Create))
            {
                aMano.CreateEntry("a.txt"); // solo il contenuto, senza la cartella
                using var testo = new StreamWriter(aMano.CreateEntry("foto del quadro.txt").Open());
                testo.Write("solo qui");
            }

            var esito = Comprimi(log);

            Assert.Equal([log + ".zip"], esito.Creati);
            string daParte = Path.Combine(Treno, Assert.Single(esito.MessiDaParte));
            using (var zip = ZipFile.OpenRead(daParte)) Assert.Equal(["a.txt", "foto del quadro.txt"], zip.Entries.Select(v => v.FullName));
            using (var zip = ZipFile.OpenRead(log + ".zip")) Assert.Equal([$"{Log}/a.txt"], zip.Entries.Select(v => v.FullName));
            Assert.Equal([log + ".zip"], PersonalAutomationTool.Sites.ImcFiorenza.Rete.InvioInRete.Archivi(Treno));
            Assert.Contains(CatenaIntervento.Descrivi(esito), v => v.Tono == TonoEsito.Avviso && v.Testo.Contains(Path.GetFileName(daParte)));

            File.WriteAllText(Path.Combine(log, "a.txt"), "cresciuto");
            Assert.Empty(Comprimi(log).MessiDaParte);
            Assert.Equal(2, Directory.GetFiles(Treno).Length);
        }

        [Fact]
        public void Comprimi_FileInUso_LoDiceInItaliano()
        {
            string log = Cartella(Log, "a.txt");
            using var bloccato = new FileStream(Path.Combine(log, "a.txt"), FileMode.Open, FileAccess.Read, FileShare.None);

            Assert.Equal("«a.txt» è in uso in un altro programma. Chiudilo e riprova", Assert.Single(Comprimi(log).NonArchiviate).Motivo);
            Assert.Empty(Directory.GetFiles(Treno));
        }

        [Fact]
        public void Comprimi_ArchivioRovinato_SiRifa()
        {
            string log = Cartella(Log, "a.txt");
            File.WriteAllText(log + ".zip", "non è uno zip");

            Assert.Equal([log + ".zip"], Comprimi(log).Creati);
            using var zip = ZipFile.OpenRead(log + ".zip");
            Assert.Single(zip.Entries);
        }
    }
}
