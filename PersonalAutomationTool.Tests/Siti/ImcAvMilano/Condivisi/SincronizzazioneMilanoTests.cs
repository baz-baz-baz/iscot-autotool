using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using PersonalAutomationTool.Shell.Infrastruttura;
using PersonalAutomationTool.Sites.ImcAvMilano.Core;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.Condivisi;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.Eventi;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.Percorsi;
using PersonalAutomationTool.Sites.ImcAvMilano.Modules.DestinatariMail;
using PersonalAutomationTool.Sites.ImcAvMilano.Modules.Strumentazioni;
using PersonalAutomationTool.Tests.Core;
using Xunit;

namespace PersonalAutomationTool.Tests.Siti.ImcAvMilano.Condivisi
{
    /// <summary>
    /// Treni, rubrica e destinatari di Milano da una cartella condivisa, con ripiego sulla copia locale. Cartelle temporanee,
    /// watcher e database veri; la cartella SharePoint vera è toccata solo da <see cref="SharePointVero_SeRaggiungibile_LettoInSolaLettura"/>,
    /// in lettura. Nella collezione non parallela: <see cref="DestinatariManager"/> e il log di Milano sono statici.
    /// </summary>
    [Collection(CollezioneStatoGlobaleLogDump.Nome)]
    public sealed class SincronizzazioneMilanoTests : IAsyncLifetime
    {
        private const string JsonCondiviso = """
            {
              "destinatari": [
                { "flotta": "E404P", "azione": "Chiusura Ticket", "a": "ticket@example.com", "cc": "" },
                { "flotta": "ETR700", "azione": "Chiusura Ticket", "a": "analisi.etr700@example.com", "cc": "turno.imc@example.com" }
              ],
              "aggiornamenti": []
            }
            """;

        private readonly string _radice = Path.Combine(Path.GetTempPath(), "PAT_SincroMilano_" + Guid.NewGuid().ToString("N"));
        private readonly DatiDestinatariPredefiniti? _predefinitiPrecedenti = DestinatariManager.Predefiniti;
        private readonly byte[]? _destinatariPrecedenti;
        private readonly EventBus _bus = new(azione => azione());
        private readonly List<SincronizzazioneSharePoint> _create = [];
        private readonly RegistroAnomalie _log;
        private int _treniAnnunciati;

        public SincronizzazioneMilanoTests()
        {
            _log = AnomalieMilano.Attiva(_radice);
            PercorsiMilano.AssicuraCartella();
            _destinatariPrecedenti = File.Exists(DestinatariLocali) ? File.ReadAllBytes(DestinatariLocali) : null;
            File.Delete(DestinatariLocali);
            DestinatariManager.Azzera();
        }

        public Task InitializeAsync() => Task.CompletedTask;

        public async Task DisposeAsync()
        {
            foreach (var sincronizzazione in _create) await sincronizzazione.FermaAsync();
            AnomalieMilano.Azzera();
            DestinatariManager.Azzera();
            DestinatariManager.Predefiniti = _predefinitiPrecedenti;
            if (_destinatariPrecedenti is null) File.Delete(DestinatariLocali);
            else File.WriteAllBytes(DestinatariLocali, _destinatariPrecedenti);
            try { Directory.Delete(_radice, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        private string Condivisa => Path.Combine(_radice, "OneDrive", "condivisa");
        private string TreniCondivisi => Path.Combine(Condivisa, CartellaCondivisa.NomeTreni);
        private string RubricaCondivisa => Path.Combine(Condivisa, CartellaCondivisa.NomeRubrica);
        private string DestinatariCondivisi => Path.Combine(Condivisa, CartellaCondivisa.NomeDestinatari);
        private string TreniLocali => Path.Combine(_radice, "locale", "train_software.db");
        private string RubricaLocale => Path.Combine(_radice, "locale", "emails.db");
        private string Snapshot => Path.Combine(_radice, "snapshot");
        private static string DestinatariLocali => PercorsiMilano.DataFile(SincronizzazioneSharePoint.NomeDestinatariLocali);

        private SincronizzazioneSharePoint Crea(string? cartella = null)
        {
            var sincronizzazione = new SincronizzazioneSharePoint(_bus, () => cartella ?? Condivisa, Snapshot,
                new FonteTreni(Snapshot, TreniLocali, () => Interlocked.Increment(ref _treniAnnunciati)),
                new FonteRubrica(Snapshot, RubricaLocale), new FonteDestinatari(Snapshot, DestinatariLocali),
                new TempiSincronizzazione
                {
                    Debounce = TimeSpan.FromMilliseconds(150), AttesaContenutoNonValido = TimeSpan.FromMilliseconds(50),
                    IntervalloMinimoFinestra = TimeSpan.Zero,
                });
            _create.Add(sincronizzazione);
            return sincronizzazione;
        }

        /// <summary>Avviata, con la prima lettura già conclusa.</summary>
        private async Task<SincronizzazioneSharePoint> Avvia()
        {
            var sincronizzazione = Crea();
            sincronizzazione.Avvia();
            await sincronizzazione.RicaricaAsync();
            return sincronizzazione;
        }

        private static void CreaTreni(string percorso, params (string Tipo, int Treno, int Loco, string Software)[] righe) => DatabaseDiProva.Esegui(percorso,
            [
                "CREATE TABLE flotte (id INTEGER PRIMARY KEY AUTOINCREMENT, tipo TEXT NOT NULL, treno INTEGER NOT NULL, loco INTEGER NOT NULL, software TEXT NOT NULL)",
                .. righe.Select(r => $"INSERT INTO flotte (tipo, treno, loco, software) VALUES ('{r.Tipo}', {r.Treno}, {r.Loco}, '{r.Software}')"),
            ]);

        private static void CreaRubrica(string percorso, int versione, params (string Nome, string Email)[] righe) => DatabaseDiProva.Esegui(percorso,
            [
                "CREATE TABLE indirizzi_email (id INTEGER PRIMARY KEY AUTOINCREMENT, nome TEXT, email TEXT, categoria TEXT)",
                .. righe.Select(r => $"INSERT INTO indirizzi_email (nome, email, categoria) VALUES ('{r.Nome}', '{r.Email}', 'Test')"),
                $"PRAGMA user_version = {versione}",
            ]);

        private void CreaCondivisa()
        {
            CreaTreni(TreniCondivisi, ("ETR700", 1, 101, "SW 1"), ("ETR700", 2, 102, "SW 1"));
            CreaRubrica(RubricaCondivisa, 2, ("Analisi", "analisi@example.com"), ("Turno", "turno@example.com"));
            File.WriteAllText(DestinatariCondivisi, JsonCondiviso);
        }

        private List<string> Treni() => DatabaseDiProva.Leggi(TreniLocali, "SELECT tipo, treno, loco, software FROM flotte ORDER BY loco");
        private List<string> Rubrica() => DatabaseDiProva.Leggi(RubricaLocale, "SELECT email FROM indirizzi_email ORDER BY email");
        private Dictionary<string, string> ImpronteCondivise() => Directory.GetFiles(Condivisa)
            .ToDictionary(f => Path.GetFileName(f), f => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f))));

        // ------------------------------------------------------------------ lettura

        [Fact]
        public async Task PcNuovo_TuttoDaSharePoint_ELaCartellaCondivisaRestaIntatta()
        {
            CreaCondivisa();
            var prima = ImpronteCondivise();

            var sincronizzazione = await Avvia();

            Assert.Equal(["ETR700|1|101|SW 1", "ETR700|2|102|SW 1"], Treni());
            Assert.Equal(["analisi@example.com", "turno@example.com"], Rubrica());
            Assert.Equal("ticket@example.com", DestinatariManager.GetRecipients("E404P", "Chiusura Ticket")!.ToRecipients);
            Assert.Equal(1, _treniAnnunciati);
            Assert.Equal(OrigineDati.SharePoint, sincronizzazione.StatoTreni().Origine);
            Assert.Equal(OrigineDati.SharePoint, sincronizzazione.StatoMail().Origine);
            Assert.NotNull(sincronizzazione.StatoMail().AggiornataAlle);
            Assert.Empty(sincronizzazione.StatoTreni().ModificheLocali);
            Assert.Empty(sincronizzazione.StatoMail().ModificheLocali);
            Assert.Equal(prima, ImpronteCondivise());
            Assert.Empty(Directory.GetFiles(Snapshot, "*.tmp"));
        }

        [Fact]
        public async Task FileCambiato_ArrivaDaSolo_ERiscrittoUgualeNonCambiaNulla()
        {
            CreaCondivisa();
            await Avvia();

            DatabaseDiProva.Sostituisci(TreniCondivisi, p => CreaTreni(p, ("ETR700", 1, 101, "SW 2"), ("ETR700", 3, 103, "SW 1")));
            Assert.True(await Attesa.FinoA(() => Volatile.Read(ref _treniAnnunciati) == 2));
            Assert.Equal(["ETR700|1|101|SW 2", "ETR700|3|103|SW 1"], Treni());

            var lettura = new TaskCompletionSource();
            using var ascolto = _bus.Sottoscrivi<OrigineDatiCambiata>(e => { if (!e.LetturaInCorso) lettura.TrySetResult(); }, Consegna.Immediata);
            File.SetLastWriteTimeUtc(TreniCondivisi, DateTime.UtcNow);
            await lettura.Task.WaitAsync(Attesa.Massima);
            Assert.Equal(2, _treniAnnunciati);
        }

        [Fact]
        public async Task DatabaseCondivisoInModalitaWal_SiLeggeLoStesso()
        {
            CreaCondivisa();
            DatabaseDiProva.Esegui(TreniCondivisi, "PRAGMA journal_mode = WAL", "UPDATE flotte SET software = 'SW 9'", "PRAGMA wal_checkpoint(TRUNCATE)");

            await Avvia();

            Assert.Equal(["ETR700|1|101|SW 9", "ETR700|2|102|SW 9"], Treni());
        }

        // ------------------------------------------------------------------ strumenti di misura

        /// <summary>Milano parte senza strumenti: il file può mancare, può essere vuoto, e quando si riempie arriva da solo.</summary>
        [Fact]
        public async Task Strumenti_AssentiPoiVuotiPoiPieni()
        {
            CreaCondivisa();
            string locale = Path.Combine(_radice, "locale", CartellaCondivisa.NomeStrumenti), condiviso = Path.Combine(Condivisa, CartellaCondivisa.NomeStrumenti);
            StatoFonte? stato = null;
            using var ascolto = _bus.Sottoscrivi<OrigineDatiCambiata>(e => Volatile.Write(ref stato, e.Strumenti), Consegna.Immediata);
            var sincronizzazione = new SincronizzazioneSharePoint(_bus, () => Condivisa, Snapshot, new FonteTreni(Snapshot, TreniLocali, () => { }), new FonteRubrica(Snapshot, RubricaLocale),
                new FonteDestinatari(Snapshot, DestinatariLocali), new TempiSincronizzazione { Debounce = TimeSpan.FromMilliseconds(150), AttesaContenutoNonValido = TimeSpan.FromMilliseconds(50) },
                new FonteStrumenti(Snapshot, locale));
            _create.Add(sincronizzazione);
            sincronizzazione.Avvia();
            await sincronizzazione.RicaricaAsync();
            Assert.True(Volatile.Read(ref stato)!.FileAssente);
            Assert.Equal(OrigineDati.SharePoint, sincronizzazione.StatoMail().Origine); // non trascina le altre fonti

            ScritturaAtomica.Scrivi(condiviso, ArchivioStrumenti.CreaFile([]));
            Assert.True(await Attesa.FinoA(() => Volatile.Read(ref stato)!.Origine == OrigineDati.SharePoint));
            Assert.Empty(new ArchivioStrumenti(locale).Leggi());

            ScritturaAtomica.Scrivi(condiviso, ArchivioStrumenti.CreaFile([new Strumento(0, "Tester", "1", new DateOnly(2027, 1, 2), string.Empty)]));
            Assert.True(await Attesa.FinoA(() => new ArchivioStrumenti(locale).Leggi().Count == 1));
        }

        // ------------------------------------------------------------------ ripiego

        [Fact]
        public async Task CartellaAssente_DatiLocaliIntatti_ERitornoAutomaticoQuandoCompare()
        {
            CreaTreni(TreniLocali, ("ETR700", 1, 101, "locale"));
            Directory.CreateDirectory(_radice);

            var sincronizzazione = await Avvia();

            Assert.Equal(OrigineDati.MemoriaLocale, sincronizzazione.StatoTreni().Origine);
            Assert.Equal("percorso mancante", sincronizzazione.StatoTreni().Motivo);
            Assert.False(sincronizzazione.StatoTreni().FileRaggiunto);
            Assert.Equal(["ETR700|1|101|locale"], Treni());
            Assert.False(File.Exists(RubricaLocale));
            Assert.False(File.Exists(DestinatariLocali));

            CreaCondivisa(); // OneDrive è tornato: nessuno preme nulla
            Assert.True(await Attesa.FinoA(() => sincronizzazione.StatoTreni().Origine == OrigineDati.SharePoint &&
                                                 sincronizzazione.StatoMail().Origine == OrigineDati.SharePoint));
        }

        [Fact]
        public async Task UnFileManca_GliAltriSiAggiornanoLoStesso()
        {
            CreaCondivisa();
            File.Delete(RubricaCondivisa);

            var sincronizzazione = await Avvia();

            Assert.Equal(OrigineDati.SharePoint, sincronizzazione.StatoTreni().Origine);
            Assert.Equal(OrigineDati.MemoriaLocale, sincronizzazione.StatoMail().Origine);
            Assert.Equal("rubrica: file mancante", sincronizzazione.StatoMail().Motivo);
            Assert.Equal("ticket@example.com", DestinatariManager.GetRecipients("E404P", "Chiusura Ticket")!.ToRecipients);
        }

        public static TheoryData<string, string> TreniNonValidi => new()
        {
            { "non è un database SQLite", "testo" },
            { "file incompleto", "troncato" },
            { "manca la tabella", "CREATE TABLE altro (id INTEGER)" },
            { "manca la colonna «software»", "CREATE TABLE flotte (id INTEGER, tipo TEXT, treno INTEGER, loco INTEGER)" },
            { "è vuota", "CREATE TABLE flotte (id INTEGER, tipo TEXT, treno INTEGER, loco INTEGER, software TEXT)" },
            { "manca il tipo", "CREATE TABLE flotte AS SELECT 1 AS id, ' ' AS tipo, 1 AS treno, 1 AS loco, 'SW' AS software" },
            { "non è un numero valido", "CREATE TABLE flotte AS SELECT 1 AS id, 'ETR700' AS tipo, 1 AS treno, 'abc' AS loco, 'SW' AS software" },
            { "ripete una riga", "CREATE TABLE flotte AS SELECT 1 AS id, 'ETR700' AS tipo, 1 AS treno, 101 AS loco, 'A' AS software UNION ALL SELECT 2, 'ETR700', 1, 101, 'B'" },
        };

        /// <summary>Un file rovinato, incompleto o con lo schema sbagliato non sostituisce nulla, e il motivo finisce nel log.</summary>
        [Theory]
        [MemberData(nameof(TreniNonValidi))]
        public async Task ContenutoNonValido_DatiInUsoIntatti(string motivo, string contenuto)
        {
            CreaCondivisa();
            var sincronizzazione = await Avvia();
            await sincronizzazione.FermaAsync(); // senza watcher: si prova solo la lettura qui sotto
            sincronizzazione = Crea();
            File.Delete(_log.Percorso);

            if (contenuto == "testo") File.WriteAllText(TreniCondivisi, new string('x', 500));
            else if (contenuto == "troncato") File.WriteAllBytes(TreniCondivisi, File.ReadAllBytes(TreniCondivisi)[..5000]);
            else DatabaseDiProva.Sostituisci(TreniCondivisi, p => DatabaseDiProva.Esegui(p, contenuto));
            await sincronizzazione.AggiornaAsync("prova");

            Assert.Equal(OrigineDati.MemoriaLocale, sincronizzazione.StatoTreni().Origine);
            Assert.Equal("contenuto non valido", sincronizzazione.StatoTreni().Motivo);
            Assert.True(sincronizzazione.StatoTreni().FileRaggiunto);
            Assert.Equal(OrigineDati.SharePoint, sincronizzazione.StatoMail().Origine);
            Assert.Equal(["ETR700|1|101|SW 1", "ETR700|2|102|SW 1"], Treni());
            string log = File.ReadAllText(_log.Percorso);
            Assert.Contains("Dati condivisi · Treni: avvio → copia locale (contenuto non valido; prova)", log);
            Assert.Contains(motivo, log);
        }

        [Fact]
        public async Task DestinatariRovinati_RestanoQuelliInUso()
        {
            CreaCondivisa();
            var sincronizzazione = await Avvia();

            foreach (string rovinato in new[] { "{ rotto", "{}", JsonCondiviso.Replace("ticket@example.com", "senza chiocciola"), JsonCondiviso.Replace("ETR700", "E404P") })
            {
                File.WriteAllText(DestinatariCondivisi, rovinato);
                await sincronizzazione.RicaricaAsync();
                Assert.Equal("destinatari: contenuto non valido", sincronizzazione.StatoMail().Motivo);
                Assert.Equal("ticket@example.com", DestinatariManager.GetRecipients("E404P", "Chiusura Ticket")!.ToRecipients);
            }
        }

        /// <summary>Senza rete e con i database spariti si riparte dall'ultima versione ricevuta, non da zero.</summary>
        [Fact]
        public async Task AvvioSenzaRete_CopiaLocaleSparita_RipristinataDalloSnapshot()
        {
            CreaCondivisa();
            await (await Avvia()).FermaAsync();
            File.Delete(TreniLocali);
            File.Delete(RubricaLocale);
            File.Delete(DestinatariLocali);
            Directory.Delete(Condivisa, recursive: true);
            DestinatariManager.Azzera();

            var sincronizzazione = await Avvia();

            Assert.Equal(OrigineDati.MemoriaLocale, sincronizzazione.StatoTreni().Origine);
            Assert.Equal(["ETR700|1|101|SW 1", "ETR700|2|102|SW 1"], Treni());
            Assert.Equal(["analisi@example.com", "turno@example.com"], Rubrica());
            Assert.Equal("ticket@example.com", DestinatariManager.GetRecipients("E404P", "Chiusura Ticket")!.ToRecipients);
        }

        // ------------------------------------------------------------------ modifiche locali

        [Fact]
        public async Task ModificheAMano_Mantenute_FinchéLUtenteNonSceglieSharePoint()
        {
            CreaCondivisa();
            var sincronizzazione = await Avvia();
            DatabaseDiProva.Esegui(TreniLocali, "UPDATE flotte SET software = 'mio' WHERE loco = 101", "CREATE TABLE renamer_log (testo TEXT)",
                "INSERT INTO renamer_log VALUES ('storico')");
            var configurazione = DestinatariManager.LoadConfig();
            configurazione.Single(t => t.TrainName == "E404P").Actions.Single(a => a.ActionName == "Chiusura Ticket").ToRecipients = "mio@example.com";
            DestinatariManager.SaveConfig(configurazione);

            DatabaseDiProva.Sostituisci(TreniCondivisi, p => CreaTreni(p, ("ETR700", 1, 101, "SW 2"), ("ETR700", 2, 102, "SW 2")));
            await sincronizzazione.RicaricaAsync();

            Assert.Equal(["ETR700|1|101|mio", "ETR700|2|102|SW 2"], Treni());
            Assert.Equal(["ETR700 101"], sincronizzazione.StatoTreni().ModificheLocali);
            Assert.Equal(["E404P · Chiusura Ticket"], sincronizzazione.StatoMail().ModificheLocali);
            Assert.Equal(OrigineDati.SharePoint, sincronizzazione.StatoTreni().Origine);
            Assert.Equal("mio@example.com", DestinatariManager.GetRecipients("E404P", "Chiusura Ticket")!.ToRecipients);

            await sincronizzazione.UsaSharePointAsync(treni: true);
            Assert.Equal(["ETR700|1|101|SW 2", "ETR700|2|102|SW 2"], Treni());
            Assert.Empty(sincronizzazione.StatoTreni().ModificheLocali);
            Assert.Equal(["storico"], DatabaseDiProva.Leggi(TreniLocali, "SELECT testo FROM renamer_log"));
            string copia = Assert.Single(Directory.GetFiles(Path.GetDirectoryName(TreniLocali)!, "train_software_backup_*.db"));
            Assert.Equal(["mio"], DatabaseDiProva.Leggi(copia, "SELECT software FROM flotte WHERE loco = 101"));
            Assert.Equal("mio@example.com", DestinatariManager.GetRecipients("E404P", "Chiusura Ticket")!.ToRecipients); // le mail no

            await sincronizzazione.UsaSharePointAsync(treni: false);
            Assert.Equal("ticket@example.com", DestinatariManager.GetRecipients("E404P", "Chiusura Ticket")!.ToRecipients);
        }

        /// <summary>
        /// Prima volta con questa versione su un PC che ha già i suoi dati: i treni ancora uguali al seed seguono SharePoint, la
        /// rubrica più vecchia si sostituisce, i destinatari scritti a mano restano.
        /// </summary>
        [Fact]
        public async Task PrimaVolta_SoloCioCheNonESatoToccatoSiAggiorna()
        {
            using (var seed = typeof(FonteTreni).Assembly.GetManifestResourceStream("Seed.train_software.db")!)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(TreniLocali)!);
                using var file = File.Create(TreniLocali);
                seed.CopyTo(file);
            }
            Directory.CreateDirectory(Condivisa);
            File.Copy(TreniLocali, TreniCondivisi);
            string[] due = [.. DatabaseDiProva.Leggi(TreniLocali, "SELECT id FROM flotte ORDER BY id LIMIT 2")];
            DatabaseDiProva.Esegui(TreniCondivisi, $"UPDATE flotte SET software = 'nuovo' WHERE id IN ({due[0]}, {due[1]})", "PRAGMA wal_checkpoint(TRUNCATE)");
            DatabaseDiProva.Esegui(TreniLocali, $"UPDATE flotte SET software = 'mio' WHERE id = {due[1]}", "PRAGMA wal_checkpoint(TRUNCATE)");
            CreaRubrica(RubricaCondivisa, 3, ("Nuovo", "nuovo@example.com"));
            CreaRubrica(RubricaLocale, 2, ("Vecchio", "vecchio@example.com"));
            File.WriteAllText(DestinatariCondivisi, JsonCondiviso);
            DestinatariManager.SaveConfig([new TrainConfig { TrainName = "E404P", Actions = [new EmailActionConfig { ActionName = "Chiusura Ticket", ToRecipients = "mio@example.com" }] }]);

            var sincronizzazione = await Avvia();

            Assert.Equal(["nuovo", "mio"], DatabaseDiProva.Leggi(TreniLocali, $"SELECT software FROM flotte WHERE id IN ({due[0]}, {due[1]}) ORDER BY id"));
            Assert.Single(sincronizzazione.StatoTreni().ModificheLocali);
            Assert.Equal(["nuovo@example.com"], Rubrica());
            Assert.Equal("mio@example.com", DestinatariManager.GetRecipients("E404P", "Chiusura Ticket")!.ToRecipients);
            Assert.Equal("analisi.etr700@example.com", DestinatariManager.GetRecipients("ETR700", "Chiusura Ticket")!.ToRecipients);
        }

        [Fact]
        public async Task DestinatariLocaliBloccati_NonRiscritti()
        {
            CreaCondivisa();
            var sincronizzazione = await Avvia();
            byte[] prima = File.ReadAllBytes(DestinatariLocali);
            File.WriteAllText(DestinatariCondivisi, JsonCondiviso.Replace("ticket@", "nuovo@"));

            using (new FileStream(DestinatariLocali, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                await sincronizzazione.RicaricaAsync();
                Assert.Equal("destinatari: copia locale non aggiornabile", sincronizzazione.StatoMail().Motivo);
            }
            Assert.Equal(prima, File.ReadAllBytes(DestinatariLocali));

            await sincronizzazione.RicaricaAsync();
            Assert.Equal("nuovo@example.com", DestinatariManager.GetRecipients("E404P", "Chiusura Ticket")!.ToRecipients);
        }

        // ------------------------------------------------------------------ ciclo di vita

        [Fact]
        public async Task Fermata_NessunaLetturaNessunEventoNessunHandle()
        {
            CreaCondivisa();
            var sincronizzazione = await Avvia();
            Assert.Same(sincronizzazione, SincronizzazioneSharePoint.Corrente);

            await sincronizzazione.FermaAsync();

            Assert.Null(SincronizzazioneSharePoint.Corrente);
            Assert.Equal(0, _bus.ContaSottoscrizioni<DatabaseModificato>());
            int eventi = 0;
            using var ascolto = _bus.Sottoscrivi<OrigineDatiCambiata>(_ => eventi++, Consegna.Immediata);
            DatabaseDiProva.Sostituisci(TreniCondivisi, p => CreaTreni(p, ("ETR700", 9, 109, "SW 9")));
            await sincronizzazione.RicaricaAsync();
            await Task.Delay(500);
            Assert.Equal(0, eventi);
            Assert.Equal(["ETR700|1|101|SW 1", "ETR700|2|102|SW 1"], Treni());
            Directory.Delete(Path.Combine(_radice, "OneDrive"), recursive: true); // nessun watcher la trattiene
        }

        [Fact]
        public void Indicatori_TestiEColori()
        {
            var ora = new DateTime(2026, 12, 22, 9, 5, 0);
            var stato = new StatoDatiCondivisi(_ => true);

            stato.Applica(new OrigineDatiCambiata(
                new StatoFonte(OrigineDati.SharePoint, ora, null, ["ETR700 101"]),
                new StatoFonte(OrigineDati.MemoriaLocale, null, "rubrica: accesso negato", []), LetturaInCorso: false));

            Assert.Equal("Treni: SharePoint (aggiornato 09:05)", stato.Treni.Voce.Testo);
            Assert.Equal(PersonalAutomationTool.Shell.Siti.LivelloStato.Ok, stato.Treni.Voce.Livello);
            Assert.Equal("1 modifica locale, diversa da SharePoint e mantenuta: ETR700 101", stato.Treni.ModificheLocali);
            Assert.Equal("Mail: Memoria locale (SharePoint non raggiungibile)", stato.Mail.Voce.Testo);
            Assert.Equal(PersonalAutomationTool.Shell.Siti.LivelloStato.Attenzione, stato.Mail.Voce.Livello);
            Assert.Contains("rubrica: accesso negato", stato.Mail.Voce.Suggerimento);
            Assert.True(stato.RicaricaCommand.CanExecute(null));

            stato.Applica(new OrigineDatiCambiata(new StatoFonte(OrigineDati.MemoriaLocale, ora, "contenuto non valido", [], FileRaggiunto: true),
                StatoFonte.Iniziale, LetturaInCorso: true));
            Assert.Equal("Treni: Memoria locale (file di SharePoint non utilizzabile)", stato.Treni.Voce.Testo);
            Assert.False(stato.RicaricaCommand.CanExecute(null));
        }

        // ------------------------------------------------------------------ su questo PC e nell'eseguibile

        /// <summary>
        /// La cartella condivisa vera, se questo PC la sincronizza: ogni file che c'è deve essere leggibile e valido, e resta
        /// identico. Solo lettura: treni e rubrica finiscono nella cartella temporanea del test.
        /// </summary>
        [Fact]
        public async Task SharePointVero_SeRaggiungibile_LettoInSolaLettura()
        {
            string cartella = CartellaCondivisa.Risolvi();
            if (!File.Exists(Path.Combine(cartella, CartellaCondivisa.NomeRubrica))) return;

            var sincronizzazione = Crea(cartella);
            await sincronizzazione.AggiornaAsync("prova");

            // File «solo online» e OneDrive spento: ci sono, ma nessuno può scaricarli. Non è raggiungibile.
            string soloCloud = EsitoLettura.Descrivi(MotivoNonLetto.SoloCloud);
            if (sincronizzazione.StatoTreni().Motivo == soloCloud || sincronizzazione.StatoMail().Motivo == soloCloud) return;

            Assert.Equal(OrigineDati.SharePoint, sincronizzazione.StatoMail().Origine);
            Assert.NotEmpty(Rubrica());
            Assert.NotEmpty(DestinatariManager.Predefiniti!.Destinatari);
            if (!File.Exists(Path.Combine(cartella, CartellaCondivisa.NomeTreni))) return;
            Assert.Equal(OrigineDati.SharePoint, sincronizzazione.StatoTreni().Origine);
            Assert.True(Treni().Count > 200);
        }

        /// <summary>Gli strumenti veri di Milano, alle stesse condizioni. Il file può essere vuoto: è così che nasce.</summary>
        [Fact]
        public async Task StrumentiVeri_SeRaggiungibili_LettiInSolaLettura()
        {
            string cartella = CartellaCondivisa.Risolvi(), locale = Path.Combine(_radice, "locale", CartellaCondivisa.NomeStrumenti);
            if (!File.Exists(Path.Combine(cartella, CartellaCondivisa.NomeStrumenti))) return;

            var fonte = new FonteStrumenti(Snapshot, locale);
            var sincronizzazione = new SincronizzazioneSharePoint(_bus, () => cartella, Snapshot, new FonteTreni(Snapshot, TreniLocali, () => { }), new FonteRubrica(Snapshot, RubricaLocale),
                new FonteDestinatari(Snapshot, DestinatariLocali), strumenti: fonte);
            _create.Add(sincronizzazione);
            await sincronizzazione.AggiornaAsync("prova");
            if (fonte.Stato.Motivo == EsitoLettura.Descrivi(MotivoNonLetto.SoloCloud)) return;

            Assert.Equal(OrigineDati.SharePoint, fonte.Stato.Origine);
        }

        /// <summary>
        /// L'eseguibile si scarica liberamente da GitHub: nel programma compilato, di tutti e due i cantieri, non deve esserci
        /// nessun indirizzo email che non sia d'esempio (codice, stringhe, risorse incorporate).
        /// </summary>
        [Theory]
        [InlineData(typeof(CartellaCondivisa))]
        [InlineData(typeof(PersonalAutomationTool.Sites.ImcFiorenza.ImcFiorenzaSiteModule))]
        public void IlProgrammaCompilatoNonContieneIndirizziReali(Type tipo)
        {
            byte[] assembly = File.ReadAllBytes(tipo.Assembly.Location);
            string testo = Encoding.Latin1.GetString(assembly) + "\n" + Encoding.Unicode.GetString(assembly) + "\n" + Encoding.Unicode.GetString(assembly, 1, assembly.Length - 1);

            var reali = Regex.Matches(testo, @"[A-Za-z0-9._%+-]+@[A-Za-z0-9-]+(\.[A-Za-z0-9-]+)*\.[A-Za-z]{2,}")
                .Select(m => m.Value)
                .Where(e => !Regex.IsMatch(e, @"@(example\.(com|org)|esempio\.(com|it))$", RegexOptions.IgnoreCase))
                .Distinct()
                .ToList();

            Assert.True(reali.Count == 0, $"indirizzi non d'esempio nel programma: {reali.Count}");
        }
    }
}
