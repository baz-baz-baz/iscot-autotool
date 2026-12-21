using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PersonalAutomationTool.Sites.ImcAvMilano.Core;
using Xunit;

namespace PersonalAutomationTool.Tests.Core
{
    /// <summary>
    /// <see cref="MigrazioneCartellaLogDump"/>: spostamento di LOG &amp; DUMP con copia verificata e
    /// cancellazione della vecchia cartella. File veri in una cartella temporanea; watcher, storico
    /// rinomine ed Event Bus sostituiti da azioni registrate (<see cref="OperazioniMigrazioneLogDump"/>).
    /// </summary>
    public sealed class MigrazioneCartellaLogDumpTests : IDisposable
    {
        private const string Madre = "ETR700 117";
        private const string SrLog = "SR1247654 LOG ETR700 117 04.02HR 300526 Rossi";
        private const string SrDump = "SR1247654 DUMP ETR700 117 04.02HR 300526 Rossi";

        private readonly DirectoryInfo _radice = Directory.CreateTempSubdirectory("MigrazioneLogDump_");
        private readonly string _desktop;
        private readonly string _nuovaBase;
        private readonly string _fileConfigurazione;
        private readonly LogDumpPathManager _gestore;
        private readonly string _vecchia;
        private readonly List<string> _operazioni = [];
        private readonly DateTime _dataMadre = new(2026, 11, 20, 8, 30, 0, DateTimeKind.Utc);
        private Action? _primaDellEliminazione;

        public MigrazioneCartellaLogDumpTests()
        {
            _desktop = Directory.CreateDirectory(Path.Combine(_radice.FullName, "Desktop")).FullName;
            _nuovaBase = Directory.CreateDirectory(Path.Combine(_radice.FullName, "Dati")).FullName;
            _fileConfigurazione = Path.Combine(_radice.FullName, "appdata", LogDumpPathManager.NomeFileConfigurazione);
            _gestore = new LogDumpPathManager(_fileConfigurazione, () => _desktop, TimeSpan.Zero);
            _vecchia = _gestore.GetLogDumpDirectory();
        }

        public void Dispose()
        {
            try
            {
                foreach (var file in _radice.EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 }))
                    file.Attributes = FileAttributes.Normal;
                _radice.Delete(recursive: true);
            }
            catch
            {
                // pulizia best-effort
            }
        }

        private string NuovaCartella => Path.Combine(_nuovaBase, "LOG & DUMP");

        private OperazioniMigrazioneLogDump Operazioni => new(
            FermaSorveglianza: () => _operazioni.Add("ferma"),
            AvviaSorveglianza: cartella => _operazioni.Add("avvia:" + cartella),
            RimappaStorico: (vecchia, nuova) =>
            {
                _operazioni.Add($"rimappa:{vecchia}->{nuova}");
                _primaDellEliminazione?.Invoke();
            },
            NotificaCambio: (vecchia, nuova) => _operazioni.Add($"notifica:{vecchia}->{nuova}"));

        /// <summary>Contenuto tipico: madre con SR LOG/DUMP, report alla radice, file nascosto, cartella vuota, file in sola lettura.</summary>
        private Dictionary<string, byte[]> Popola()
        {
            var contenuti = new Dictionary<string, byte[]>
            {
                [Path.Combine(Madre, SrLog, "log.txt")] = "riga di log\n"u8.ToArray(),
                [Path.Combine(Madre, SrDump, "dump.bin")] = Enumerable.Range(0, 1_000_000).Select(i => (byte)(i * 31)).ToArray(),
                [Path.Combine(Madre, SrDump, "sotto", "dettaglio.dat")] = [1, 2, 3],
                ["Report Interventi ETR700 011226.xlsx"] = [80, 75, 3, 4, 9, 9],
                ["desktop.ini"] = "[.ShellClassInfo]"u8.ToArray(),
                ["sola lettura.txt"] = "protetto"u8.ToArray()
            };

            foreach (var (relativo, byteFile) in contenuti)
            {
                string percorso = Path.Combine(_vecchia, relativo);
                Directory.CreateDirectory(Path.GetDirectoryName(percorso)!);
                File.WriteAllBytes(percorso, byteFile);
            }

            File.SetAttributes(Path.Combine(_vecchia, "desktop.ini"), FileAttributes.Hidden | FileAttributes.System);
            File.SetAttributes(Path.Combine(_vecchia, "sola lettura.txt"), FileAttributes.ReadOnly);
            Directory.CreateDirectory(Path.Combine(_vecchia, "ETR500 45", "vuota"));

            // La HOME calcola i "giorni" dalla data della cartella madre: deve sopravvivere allo spostamento.
            Directory.SetLastWriteTimeUtc(Path.Combine(_vecchia, Madre), _dataMadre);
            return contenuti;
        }

        // ── Validazione ───────────────────────────────────────────────────────────────

        [Fact]
        public void Valida_AccettaUnaCartellaEsistenteDiversa() =>
            Assert.Null(MigrazioneCartellaLogDump.Valida(_desktop, _nuovaBase));

        [Fact]
        public void Valida_AccettaUnPercorsoIncollatoTraVirgolette() =>
            Assert.Null(MigrazioneCartellaLogDump.Valida(_desktop, $"  \"{_nuovaBase}\"  "));

        [Theory]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("relativo\\cartella")]
        [InlineData("C:\\cartella\\con*asterisco")]
        public void Valida_RifiutaPercorsiVuotiRelativiONonValidi(string percorso) =>
            Assert.NotNull(MigrazioneCartellaLogDump.Valida(_desktop, percorso));

        [Fact]
        public void Valida_RifiutaUnaCartellaInesistente() =>
            Assert.NotNull(MigrazioneCartellaLogDump.Valida(_desktop, Path.Combine(_radice.FullName, "non-esiste")));

        [Fact]
        public void Valida_RifiutaLaCartellaGiaInUso() =>
            Assert.NotNull(MigrazioneCartellaLogDump.Valida(_desktop, _desktop + Path.DirectorySeparatorChar));

        [Fact]
        public void Valida_RifiutaUnaCartellaDentroLaVecchiaLogDump()
        {
            string interna = Directory.CreateDirectory(Path.Combine(_vecchia, Madre)).FullName;

            Assert.NotNull(MigrazioneCartellaLogDump.Valida(_desktop, interna));
            Assert.NotNull(MigrazioneCartellaLogDump.Valida(_desktop, _vecchia));
        }

        [Fact]
        public void Valida_RifiutaUnaNuovaLogDumpCheConterrebbeLaVecchia()
        {
            // Cartella base attuale: <radice>\LOG & DUMP\interna → vecchia = <radice>\LOG & DUMP\interna\LOG & DUMP.
            // Nuova base <radice> → nuova = <radice>\LOG & DUMP, che contiene la vecchia.
            string baseAttuale = Directory.CreateDirectory(Path.Combine(_radice.FullName, "LOG & DUMP", "interna")).FullName;

            Assert.NotNull(MigrazioneCartellaLogDump.Valida(baseAttuale, _radice.FullName));
        }

        // ── Spostamento ───────────────────────────────────────────────────────────────

        [Fact]
        public void Esegui_CopiaVerifica_EliminaSoloLaVecchiaLogDump_EAggiornaIlPercorso()
        {
            var contenuti = Popola();
            var avanzamento = new List<string>();

            var esito = MigrazioneCartellaLogDump.Esegui(_gestore, _nuovaBase, Operazioni, new ProgressoSincrono(avanzamento));

            Assert.True(esito.Riuscita, esito.Errore);
            Assert.Equal(contenuti.Count, esito.FileCopiati);
            Assert.Equal(contenuti.Values.Sum(v => (long)v.Length), esito.ByteCopiati);
            Assert.Empty(esito.NonEliminati);
            Assert.True(esito.VecchiaCartellaEliminata);

            // Vecchia LOG & DUMP eliminata, il Desktop che la conteneva no.
            Assert.False(Directory.Exists(_vecchia));
            Assert.True(Directory.Exists(_desktop));

            // Contenuto identico, attributi e date conservati, cartella vuota compresa.
            foreach (var (relativo, byteFile) in contenuti)
                Assert.Equal(byteFile, File.ReadAllBytes(Path.Combine(NuovaCartella, relativo)));
            Assert.True(File.GetAttributes(Path.Combine(NuovaCartella, "desktop.ini")).HasFlag(FileAttributes.Hidden));
            Assert.True(File.GetAttributes(Path.Combine(NuovaCartella, "sola lettura.txt")).HasFlag(FileAttributes.ReadOnly));
            Assert.True(Directory.Exists(Path.Combine(NuovaCartella, "ETR500 45", "vuota")));
            Assert.Equal(_dataMadre, Directory.GetLastWriteTimeUtc(Path.Combine(NuovaCartella, Madre)));

            // Percorso attivo aggiornato e salvato in locale.
            Assert.Equal(_nuovaBase, _gestore.CartellaBase);
            Assert.Equal(NuovaCartella, new LogDumpPathManager(_fileConfigurazione, () => _desktop, TimeSpan.Zero).CartellaLogDump);

            // Watcher fermato prima della copia e riavviato sulla nuova cartella; moduli avvisati per ultimi.
            Assert.Equal(
                ["ferma", $"rimappa:{_vecchia}->{NuovaCartella}", "avvia:" + NuovaCartella, $"notifica:{_vecchia}->{NuovaCartella}"],
                _operazioni);
            Assert.Contains(avanzamento, m => m.StartsWith("Copia e verifica", StringComparison.Ordinal));
        }

        [Fact]
        public void Esegui_NuovaLogDumpGiaPresenteSenzaConflitti_UnisceIContenuti()
        {
            Popola();
            string esistente = Path.Combine(NuovaCartella, "ETR1000 845", "nota.txt");
            Directory.CreateDirectory(Path.GetDirectoryName(esistente)!);
            File.WriteAllText(esistente, "già qui");

            var esito = MigrazioneCartellaLogDump.Esegui(_gestore, _nuovaBase, Operazioni);

            Assert.True(esito.Riuscita, esito.Errore);
            Assert.Equal("già qui", File.ReadAllText(esistente));
            Assert.True(File.Exists(Path.Combine(NuovaCartella, Madre, SrLog, "log.txt")));
        }

        [Fact]
        public void Esegui_ConflittoNellaNuovaPosizione_NonToccaNulla()
        {
            Popola();
            string conflitto = Path.Combine(NuovaCartella, "Report Interventi ETR700 011226.xlsx");
            Directory.CreateDirectory(NuovaCartella);
            File.WriteAllText(conflitto, "versione diversa");

            var esito = MigrazioneCartellaLogDump.Esegui(_gestore, _nuovaBase, Operazioni);

            Assert.False(esito.Riuscita);
            Assert.Contains("Report Interventi ETR700 011226.xlsx", esito.Errore);
            Assert.Equal("versione diversa", File.ReadAllText(conflitto));
            Assert.Single(Directory.EnumerateFileSystemEntries(NuovaCartella));
            Assert.True(File.Exists(Path.Combine(_vecchia, Madre, SrLog, "log.txt")));
            Assert.Equal(_desktop, _gestore.CartellaBase);
            Assert.Equal(["ferma", "avvia:" + _vecchia], _operazioni);
        }

        [Fact]
        public void Esegui_FileBloccatoInEsclusiva_SiFermaPrimaDiScrivere()
        {
            Popola();
            string bloccato = Path.Combine(_vecchia, Madre, SrDump, "dump.bin");

            EsitoMigrazioneLogDump esito;
            using (new FileStream(bloccato, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                esito = MigrazioneCartellaLogDump.Esegui(_gestore, _nuovaBase, Operazioni);
            }

            Assert.False(esito.Riuscita);
            Assert.Contains("dump.bin", esito.Errore);
            Assert.False(Directory.Exists(NuovaCartella)); // nulla è stato creato
            Assert.True(File.Exists(bloccato));
            Assert.True(File.Exists(Path.Combine(_vecchia, Madre, SrLog, "log.txt")));
            Assert.Equal(_desktop, _gestore.CartellaBase);
            Assert.False(File.Exists(_fileConfigurazione));
            Assert.Equal(["ferma", "avvia:" + _vecchia], _operazioni);
        }

        [Fact]
        public void Esegui_FileApertoInScritturaComeDaExcel_SiFermaConLElencoDeiFile()
        {
            // Excel tiene il report aperto in lettura/scrittura: copiandolo, l'utente continuerebbe a
            // salvare nella vecchia cartella. Lo spostamento deve fermarsi prima di iniziare.
            var contenuti = Popola();
            string aperto = Path.Combine(_vecchia, "Report Interventi ETR700 011226.xlsx");

            EsitoMigrazioneLogDump esito;
            using (new FileStream(aperto, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite))
            {
                esito = MigrazioneCartellaLogDump.Esegui(_gestore, _nuovaBase, Operazioni);
            }

            Assert.False(esito.Riuscita);
            Assert.Contains("aperti in un altro programma", esito.Errore);
            Assert.Contains("Report Interventi ETR700 011226.xlsx", esito.Errore);
            Assert.False(Directory.Exists(NuovaCartella));
            foreach (var relativo in contenuti.Keys)
                Assert.True(File.Exists(Path.Combine(_vecchia, relativo)));
            Assert.Equal(_desktop, _gestore.CartellaBase);
        }

        [Fact]
        public void Esegui_FileApertoInSolaLetturaComeDaUnVisualizzatore_SpostaESegnalaCioCheResta()
        {
            // Un visualizzatore (PDF, immagini) apre in sola lettura senza consentire l'eliminazione:
            // il contenuto non può cambiare, quindi lo spostamento procede e il file resta da eliminare a mano.
            Popola();
            string aperto = Path.Combine(_vecchia, "Report Interventi ETR700 011226.xlsx");

            EsitoMigrazioneLogDump esito;
            using (new FileStream(aperto, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                esito = MigrazioneCartellaLogDump.Esegui(_gestore, _nuovaBase, Operazioni);
            }

            Assert.True(esito.Riuscita, esito.Errore);
            Assert.False(esito.VecchiaCartellaEliminata);
            var rimasto = Assert.Single(esito.NonEliminati);
            Assert.StartsWith("Report Interventi ETR700 011226.xlsx", rimasto);
            Assert.True(File.Exists(aperto));
            Assert.True(File.Exists(Path.Combine(NuovaCartella, "Report Interventi ETR700 011226.xlsx")));
            Assert.False(Directory.Exists(Path.Combine(_vecchia, Madre))); // tutto il resto è stato eliminato
            Assert.Equal(_nuovaBase, _gestore.CartellaBase);
            Assert.Contains("avvia:" + NuovaCartella, _operazioni);
        }

        [Fact]
        public void Esegui_ErroreAMetaCopia_RimuoveLaCopiaParziale_ELasciaTuttoComEra()
        {
            var contenuti = Popola();
            string ultimo = Path.Combine(_vecchia, Madre, SrDump, "sotto", "dettaglio.dat");
            FileStream? blocco = null;

            // Il file viene bloccato DOPO il controllo preliminare, appena inizia la copia: il primo
            // file è già copiato quando la copia di questo fallisce.
            var avanzamento = new ProgressoSincrono([], messaggio =>
            {
                if (blocco is null && messaggio.StartsWith("Copia e verifica", StringComparison.Ordinal))
                    blocco = new FileStream(ultimo, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            });

            EsitoMigrazioneLogDump esito;
            try
            {
                esito = MigrazioneCartellaLogDump.Esegui(_gestore, _nuovaBase, Operazioni, avanzamento);
            }
            finally
            {
                blocco?.Dispose();
            }

            Assert.NotNull(blocco);
            Assert.False(esito.Riuscita);
            Assert.Contains("La copia parziale è stata rimossa", esito.Errore);
            Assert.False(Directory.Exists(NuovaCartella));
            foreach (var (relativo, byteFile) in contenuti)
                Assert.Equal(byteFile, File.ReadAllBytes(Path.Combine(_vecchia, relativo)));
            Assert.Equal(_desktop, _gestore.CartellaBase);
            Assert.Equal(["ferma", "avvia:" + _vecchia], _operazioni);
        }

        [Fact]
        public void Esegui_RipresaDopoUnoSpostamentoInterrotto_NonDaConflittiENonLasciaTemporanei()
        {
            // Stato lasciato da uno spostamento interrotto a metà (PC spento): alcuni file già copiati
            // e identici, un file temporaneo della copia in corso, la configurazione ancora sul Desktop.
            var contenuti = Popola();
            foreach (var relativo in new[] { "Report Interventi ETR700 011226.xlsx", Path.Combine(Madre, SrLog, "log.txt") })
            {
                string arrivo = Path.Combine(NuovaCartella, relativo);
                Directory.CreateDirectory(Path.GetDirectoryName(arrivo)!);
                File.WriteAllBytes(arrivo, contenuti[relativo]);
            }
            string temporaneoRimasto = Path.Combine(NuovaCartella, Madre, $"{MigrazioneCartellaLogDump.PrefissoTemporaneo}abc.tmp");
            File.WriteAllBytes(temporaneoRimasto, [1, 2]);

            var esito = MigrazioneCartellaLogDump.Esegui(_gestore, _nuovaBase, Operazioni);

            Assert.True(esito.Riuscita, esito.Errore);
            Assert.Equal(contenuti.Count, esito.FileCopiati);
            Assert.True(esito.VecchiaCartellaEliminata);
            Assert.False(File.Exists(temporaneoRimasto));
            foreach (var (relativo, byteFile) in contenuti)
                Assert.Equal(byteFile, File.ReadAllBytes(Path.Combine(NuovaCartella, relativo)));
        }

        [Fact]
        public void Esegui_NonLasciaMaiFileTemporaneiNellaNuovaCartella()
        {
            Popola();

            var esito = MigrazioneCartellaLogDump.Esegui(_gestore, _nuovaBase, Operazioni);

            Assert.True(esito.Riuscita, esito.Errore);
            Assert.Empty(Directory.EnumerateFiles(NuovaCartella, ".iscot-*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 }));
        }

        [Fact]
        public void Esegui_ConservaLaDataDiTutteLeCartelle()
        {
            Popola();
            var dateOriginali = new DirectoryInfo(_vecchia)
                .EnumerateDirectories("*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 })
                .ToDictionary(d => Path.GetRelativePath(_vecchia, d.FullName), d => d.LastWriteTimeUtc);
            // Date ben distinte dal momento della copia, così una data "di adesso" verrebbe notata.
            int i = 0;
            foreach (var relativo in dateOriginali.Keys.ToList())
            {
                var data = new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddDays(++i);
                dateOriginali[relativo] = data;
            }
            foreach (var (relativo, data) in dateOriginali.OrderByDescending(p => p.Key.Length))
                Directory.SetLastWriteTimeUtc(Path.Combine(_vecchia, relativo), data);

            var esito = MigrazioneCartellaLogDump.Esegui(_gestore, _nuovaBase, Operazioni);

            Assert.True(esito.Riuscita, esito.Errore);
            foreach (var (relativo, data) in dateOriginali)
                Assert.Equal(data, Directory.GetLastWriteTimeUtc(Path.Combine(NuovaCartella, relativo)));
        }

        [Fact]
        public void Esegui_GiunzioneDentroLogDump_RifiutataSenzaToccareIlBersaglio()
        {
            Popola();
            string bersaglio = Directory.CreateDirectory(Path.Combine(_radice.FullName, "Bersaglio esterno")).FullName;
            File.WriteAllText(Path.Combine(bersaglio, "da non eliminare.txt"), "importante");
            string giunzione = Path.Combine(_vecchia, "collegamento");
            CreaGiunzione(giunzione, bersaglio);

            try
            {
                var esito = MigrazioneCartellaLogDump.Esegui(_gestore, _nuovaBase, Operazioni);

                Assert.False(esito.Riuscita);
                Assert.Contains("collegamento", esito.Errore);
                Assert.False(Directory.Exists(NuovaCartella));
                Assert.True(File.Exists(Path.Combine(bersaglio, "da non eliminare.txt")));
                Assert.Equal(_desktop, _gestore.CartellaBase);
            }
            finally
            {
                Directory.Delete(giunzione); // rimuove solo il collegamento, non il bersaglio
            }
        }

        [Fact]
        public void Esegui_NomiConAccentiEPercorsiOltre260Caratteri()
        {
            // Nomi reali possono contenere accenti e simboli; una nuova posizione più profonda può
            // portare i percorsi oltre il vecchio limite di Windows di 260 caratteri.
            string profonda = Path.Combine(_vecchia, "Città è perché", string.Join(Path.DirectorySeparatorChar, Enumerable.Repeat("cartella-molto-lunga-per-superare-il-limite", 6)));
            Directory.CreateDirectory(profonda);
            string file = Path.Combine(profonda, "relazione – n°1 (bis) & più.txt");
            File.WriteAllText(file, "contenuto");
            string nuovaBaseProfonda = Directory.CreateDirectory(Path.Combine(_nuovaBase, "sotto-cartella-della-nuova-posizione")).FullName;

            var esito = MigrazioneCartellaLogDump.Esegui(_gestore, nuovaBaseProfonda, Operazioni);

            Assert.True(esito.Riuscita, esito.Errore);
            string arrivo = Path.Combine(nuovaBaseProfonda, "LOG & DUMP", Path.GetRelativePath(_vecchia, file));
            Assert.True(arrivo.Length > 260, $"Il percorso di prova è lungo solo {arrivo.Length} caratteri.");
            Assert.Equal("contenuto", File.ReadAllText(arrivo));
            Assert.False(Directory.Exists(_vecchia));

            // Il percorso con accenti sopravvive anche al salvataggio della configurazione.
            Assert.Equal(nuovaBaseProfonda, new LogDumpPathManager(_fileConfigurazione, () => _desktop, TimeSpan.Zero).CartellaBase);
        }

        [Fact]
        public void Esegui_MigliaiaDiFileEFileGrande_TuttoIdentico_AvanzamentoLimitato()
        {
            var contenuti = new Dictionary<string, byte[]>();
            var casuale = new Random(1234);
            for (int m = 0; m < 20; m++)
            {
                for (int s = 0; s < 10; s++)
                {
                    for (int f = 0; f < 15; f++)
                    {
                        var byteFile = new byte[casuale.Next(0, 4096)];
                        casuale.NextBytes(byteFile);
                        contenuti[Path.Combine($"ETR700 {m}", $"SR{s} LOG ETR700 {m} 04.02HR 300526 Rossi", $"log{f}.txt")] = byteFile;
                    }
                }
            }
            var grande = new byte[64 * 1024 * 1024];
            casuale.NextBytes(grande);
            contenuti[Path.Combine("ETR700 0", "dump-grande.bin")] = grande;

            foreach (var (relativo, byteFile) in contenuti)
            {
                string percorso = Path.Combine(_vecchia, relativo);
                Directory.CreateDirectory(Path.GetDirectoryName(percorso)!);
                File.WriteAllBytes(percorso, byteFile);
            }

            var messaggi = new List<string>();
            var cronometro = System.Diagnostics.Stopwatch.StartNew();
            var esito = MigrazioneCartellaLogDump.Esegui(_gestore, _nuovaBase, Operazioni, new ProgressoSincrono(messaggi));
            cronometro.Stop();

            Assert.True(esito.Riuscita, esito.Errore);
            Assert.Equal(contenuti.Count, esito.FileCopiati);
            Assert.True(esito.VecchiaCartellaEliminata);
            foreach (var (relativo, byteFile) in contenuti)
                Assert.True(byteFile.AsSpan().SequenceEqual(File.ReadAllBytes(Path.Combine(NuovaCartella, relativo))), relativo);

            // Un messaggio ogni 200 ms al massimo, non uno per file.
            Assert.True(messaggi.Count < contenuti.Count / 4, $"{messaggi.Count} messaggi per {contenuti.Count} file.");
            Assert.True(cronometro.Elapsed < TimeSpan.FromMinutes(2), $"Spostamento durato {cronometro.Elapsed}.");
        }

        [Fact]
        public void Esegui_FileModificatoDopoLaCopia_NonVieneEliminato()
        {
            Popola();
            string modificato = Path.Combine(_vecchia, Madre, SrLog, "log.txt");
            _primaDellEliminazione = () => File.AppendAllText(modificato, "riga aggiunta dopo la copia\n");

            var esito = MigrazioneCartellaLogDump.Esegui(_gestore, _nuovaBase, Operazioni);

            Assert.True(esito.Riuscita, esito.Errore);
            Assert.Contains(esito.NonEliminati, v => v.Contains("modificato dopo la copia", StringComparison.Ordinal));
            Assert.Contains("riga aggiunta dopo la copia", File.ReadAllText(modificato));
        }

        [Fact]
        public void Esegui_VecchiaCartellaInesistente_CambiaSoloIlPercorso()
        {
            Directory.Delete(_vecchia);

            var esito = MigrazioneCartellaLogDump.Esegui(_gestore, _nuovaBase, Operazioni);

            Assert.True(esito.Riuscita, esito.Errore);
            Assert.Equal(0, esito.FileCopiati);
            Assert.True(Directory.Exists(NuovaCartella));
            Assert.Equal(_nuovaBase, _gestore.CartellaBase);
        }

        [Fact]
        public void Esegui_PercorsoNonValido_NonFermaNemmenoLaSorveglianza()
        {
            var esito = MigrazioneCartellaLogDump.Esegui(_gestore, Path.Combine(_vecchia, "dentro"), Operazioni);

            Assert.False(esito.Riuscita);
            Assert.Empty(_operazioni);
        }

        // ── Garanzie sull'eliminazione ────────────────────────────────────────────────

        [Fact]
        public void VerificaEliminabile_RifiutaCartelleCheNonSiChiamanoLogDump()
        {
            Assert.Throws<InvalidOperationException>(() => MigrazioneCartellaLogDump.VerificaEliminabile(_desktop, NuovaCartella));
            Assert.Throws<InvalidOperationException>(() => MigrazioneCartellaLogDump.VerificaEliminabile(Path.GetPathRoot(_desktop)!, NuovaCartella));
            Assert.Throws<InvalidOperationException>(() => MigrazioneCartellaLogDump.VerificaEliminabile(Path.Combine(_desktop, "log & dump"), NuovaCartella));
        }

        [Fact]
        public void EliminaVecchiaCartella_SuUnaCartellaQualsiasi_NonEliminaNulla()
        {
            string altra = Directory.CreateDirectory(Path.Combine(_radice.FullName, "Altra")).FullName;
            File.WriteAllText(Path.Combine(altra, "importante.txt"), "da non perdere");
            var copia = new MigrazioneCartellaLogDump.CopiaVerificata();
            copia.File.Add(new MigrazioneCartellaLogDump.FileCopiato("importante.txt", 14, File.GetLastWriteTimeUtc(Path.Combine(altra, "importante.txt"))));

            Assert.Throws<InvalidOperationException>(() => MigrazioneCartellaLogDump.EliminaVecchiaCartella(altra, NuovaCartella, copia));
            Assert.True(File.Exists(Path.Combine(altra, "importante.txt")));
        }

        /// <summary>Crea una giunzione NTFS (non richiede privilegi di amministratore, a differenza dei link simbolici).</summary>
        private static void CreaGiunzione(string collegamento, string bersaglio)
        {
            var processo = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
                "cmd.exe", $"/c mklink /J \"{collegamento}\" \"{bersaglio}\"")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            })!;
            processo.WaitForExit();
            Assert.True(Directory.Exists(collegamento), "Giunzione di prova non creata.");
            Assert.NotNull(new DirectoryInfo(collegamento).LinkTarget);
        }

        /// <summary>
        /// <see cref="Progress{T}"/> consegna in modo asincrono: qui serve leggere i messaggi subito, e
        /// a volte agire nel momento esatto in cui arrivano (es. bloccare un file a copia iniziata).
        /// </summary>
        private sealed class ProgressoSincrono(List<string> messaggi, Action<string>? azione = null) : IProgress<string>
        {
            public void Report(string value)
            {
                messaggi.Add(value);
                azione?.Invoke(value);
            }
        }
    }
}
