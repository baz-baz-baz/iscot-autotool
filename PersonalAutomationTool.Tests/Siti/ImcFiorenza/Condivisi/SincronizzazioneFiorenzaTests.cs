using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Threading;
using PersonalAutomationTool.Shell.Infrastruttura;
using PersonalAutomationTool.Shell.Siti;
using PersonalAutomationTool.Sites.ImcFiorenza.Condivisi;
using PersonalAutomationTool.Sites.ImcFiorenza.Dati;
using PersonalAutomationTool.Sites.ImcFiorenza.Strumenti;
using PersonalAutomationTool.Sites.ImcFiorenza.Interventi;
using PersonalAutomationTool.Sites.ImcFiorenza.Posta;
using Xunit;

namespace PersonalAutomationTool.Tests.Siti.ImcFiorenza.Condivisi
{
    /// <summary>
    /// Treni e rubrica di Fiorenza da una cartella condivisa, con ripiego sul database del cantiere. Cartelle temporanee, con
    /// watcher e database veri. La cartella SharePoint vera è toccata solo da
    /// <see cref="SharePointVero_SeRaggiungibile_LettoInSolaLettura"/>, in lettura.
    /// </summary>
    public sealed class SincronizzazioneFiorenzaTests : IAsyncLifetime
    {
        private readonly DirectoryInfo _radice = Directory.CreateTempSubdirectory("PatTests_sincroFiorenza_");
        private readonly EventBus _bus = new(azione => azione());
        private readonly DatabaseFiorenza _database;
        private readonly RegistroAnomalie _anomalie;
        private readonly List<SincronizzazioneSharePoint> _create = [];
        private readonly List<string?> _tabelleAggiornate = [];

        public SincronizzazioneFiorenzaTests()
        {
            _database = new DatabaseFiorenza(Sito);
            _database.Prepara();
            _anomalie = new RegistroAnomalie(Sito);
            _bus.Sottoscrivi<DatiFiorenzaModificati>(e => { if (e.DaSharePoint) lock (_tabelleAggiornate) _tabelleAggiornate.Add(e.Tabella); }, Consegna.Immediata);
        }

        public Task InitializeAsync() => Task.CompletedTask;

        public async Task DisposeAsync()
        {
            foreach (var sincronizzazione in _create) await sincronizzazione.FermaAsync();
            try { _radice.Delete(recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        private string Sito => Path.Combine(_radice.FullName, "imc_fiorenza");
        private string Snapshot => Path.Combine(Sito, "condivisi");
        private string Condivisa => Path.Combine(_radice.FullName, "OneDrive", "condivisa");
        private string TreniCondivisi => Path.Combine(Condivisa, CartellaCondivisa.NomeTreni);
        private string RubricaCondivisa => Path.Combine(Condivisa, CartellaCondivisa.NomeRubrica);

        private SincronizzazioneSharePoint Crea(string? cartella = null)
        {
            var sincronizzazione = new SincronizzazioneSharePoint(_bus, () => cartella ?? Condivisa, Snapshot,
                new FonteTreni(Snapshot, _database, _anomalie), new FonteRubrica(Snapshot, _database, _anomalie), _anomalie,
                new TempiSincronizzazione { Debounce = TimeSpan.FromMilliseconds(150), AttesaContenutoNonValido = TimeSpan.FromMilliseconds(50) });
            _create.Add(sincronizzazione);
            return sincronizzazione;
        }

        private async Task<SincronizzazioneSharePoint> Avvia()
        {
            var sincronizzazione = Crea();
            sincronizzazione.Avvia();
            await sincronizzazione.RicaricaAsync();
            return sincronizzazione;
        }

        /// <summary>I treni del cantiere com'escono dal database, più le istruzioni indicate.</summary>
        private static void CreaTreni(string percorso, params string[] poi) => DatabaseDiProva.Esegui(percorso,
            [
                "CREATE TABLE flotte (id INTEGER PRIMARY KEY AUTOINCREMENT, tipo TEXT NOT NULL, treno INTEGER NOT NULL, software TEXT, note TEXT, UNIQUE (tipo, treno))",
                .. DatabaseFiorenza.TreniIniziali().Select(t => $"INSERT INTO flotte (tipo, treno, software) VALUES ('{t.Tipo}', {t.Treno}, '{t.Software}')"),
                .. poi,
            ]);

        private static void CreaRubrica(string percorso, params string[] email) => DatabaseDiProva.Esegui(percorso,
            [
                "CREATE TABLE indirizzi_email (id INTEGER PRIMARY KEY AUTOINCREMENT, nome TEXT, email TEXT, categoria TEXT)",
                .. email.Select(e => $"INSERT INTO indirizzi_email (nome, email) VALUES ('Prova', '{e}')"),
            ]);

        private List<string> Rubrica() => DatabaseDiProva.Leggi(_database.Percorso, "SELECT email FROM indirizzi_email ORDER BY email");
        private string Software(int treno) => DatabaseDiProva.Leggi(_database.Percorso, $"SELECT software FROM flotte WHERE tipo = 'ETR421' AND treno = {treno}").Single();
        private string Log => File.Exists(_anomalie.Percorso) ? File.ReadAllText(_anomalie.Percorso) : string.Empty;

        [Fact]
        public async Task TreniERubrica_DaSharePoint_EUnCambiamentoArrivaDaSolo()
        {
            CreaTreni(TreniCondivisi, "UPDATE flotte SET software = '  ELO   00.00.0010 ' WHERE tipo = 'ETR421' AND treno = 18");
            CreaRubrica(RubricaCondivisa, "uno@example.com", "due@example.com");

            var sincronizzazione = await Avvia();

            Assert.Equal("ELO 00.00.0010", Software(18)); // spazi doppi del report tolti
            Assert.Equal(130, _database.LeggiStato().Treni);
            Assert.Equal(["due@example.com", "uno@example.com"], Rubrica());
            Assert.Equal(DatabaseFiorenza.VersioneCorrente, _database.LeggiStato().Versione);
            Assert.Equal(OrigineDati.SharePoint, sincronizzazione.StatoTreni().Origine);
            Assert.Equal(OrigineDati.SharePoint, sincronizzazione.StatoMail().Origine);
            Assert.Empty(sincronizzazione.StatoTreni().ModificheLocali);
            Assert.Equal(["flotte", "indirizzi_email"], _tabelleAggiornate);

            DatabaseDiProva.Sostituisci(RubricaCondivisa, p => CreaRubrica(p, "uno@example.com", "tre@example.com"));
            Assert.True(await Attesa.FinoA(() => { lock (_tabelleAggiornate) return _tabelleAggiornate.Count == 3; }));
            Assert.Equal(["tre@example.com", "uno@example.com"], Rubrica());
        }

        // ------------------------------------------------------------------ strumenti di misura

        private string StrumentiCondivisi => Path.Combine(Condivisa, CartellaCondivisa.NomeStrumenti);
        private List<string> StrumentiLocali() => DatabaseDiProva.Leggi(_database.Percorso, "SELECT serial_number, data_scadenza FROM strumenti ORDER BY serial_number");
        private static Strumento Voce(string seriale, int anno) => new(0, "Generatore", seriale, new DateOnly(anno, 4, 8), string.Empty);
        private static void CreaStrumenti(string percorso, params Strumento[] strumenti) => ScritturaAtomica.Scrivi(percorso, ArchivioStrumenti.CreaFile(strumenti));

        private async Task<SincronizzazioneSharePoint> AvviaConStrumenti(List<OrigineDatiCambiata> eventi)
        {
            _bus.Sottoscrivi<OrigineDatiCambiata>(e => { lock (eventi) eventi.Add(e); }, Consegna.Immediata);
            var sincronizzazione = new SincronizzazioneSharePoint(_bus, () => Condivisa, Snapshot, new FonteTreni(Snapshot, _database, _anomalie), new FonteRubrica(Snapshot, _database, _anomalie), _anomalie,
                new TempiSincronizzazione { Debounce = TimeSpan.FromMilliseconds(150), AttesaContenutoNonValido = TimeSpan.FromMilliseconds(50) }, strumenti: new FonteStrumenti(Snapshot, _database, _anomalie));
            _create.Add(sincronizzazione);
            sincronizzazione.Avvia();
            await sincronizzazione.RicaricaAsync();
            return sincronizzazione;
        }

        /// <summary>Finché nessuno mette il file non è un guasto; quando arriva, si aggiorna da sé e le modifiche fatte qui restano.</summary>
        [Fact]
        public async Task Strumenti_PrimaAssentiPoiDaSharePoint_LeModificheLocaliRestano()
        {
            CreaTreni(TreniCondivisi);
            CreaRubrica(RubricaCondivisa, "uno@example.com");
            var eventi = new List<OrigineDatiCambiata>();
            var sincronizzazione = await AvviaConStrumenti(eventi);
            StatoFonte Stato() { lock (eventi) return eventi[^1].Strumenti!; }
            Assert.True(Stato().FileAssente);

            CreaStrumenti(StrumentiCondivisi, Voce("ABC003", 2027), Voce("ABC005", 2026));
            Assert.True(await Attesa.FinoA(() => Stato().Origine == OrigineDati.SharePoint));
            Assert.Equal(["ABC003|2027-04-08", "ABC005|2026-04-08"], StrumentiLocali());

            DatabaseDiProva.Esegui(_database.Percorso, "UPDATE strumenti SET data_scadenza = '2028-01-01' WHERE serial_number = 'ABC005'");
            CreaStrumenti(StrumentiCondivisi, Voce("ABC 003", 2029), Voce("ABC005", 2026));
            Assert.True(await Attesa.FinoA(() => StrumentiLocali().Contains("ABC 003|2029-04-08")));
            Assert.Equal(["ABC 003|2029-04-08", "ABC005|2028-01-01"], StrumentiLocali());

            await sincronizzazione.UsaSharePointStrumentiAsync();
            Assert.Equal(["ABC 003|2029-04-08", "ABC005|2026-04-08"], StrumentiLocali());
        }

        [Fact]
        public async Task Strumenti_FileSbagliato_RestanoQuelliBuoni()
        {
            CreaTreni(TreniCondivisi);
            CreaRubrica(RubricaCondivisa, "uno@example.com");
            CreaStrumenti(StrumentiCondivisi, Voce("ABC003", 2027));
            var eventi = new List<OrigineDatiCambiata>();
            var sincronizzazione = await AvviaConStrumenti(eventi);

            DatabaseDiProva.Esegui(StrumentiCondivisi, "UPDATE strumenti SET data_scadenza = '08/04/2030'");
            await sincronizzazione.RicaricaAsync();

            lock (eventi) Assert.Equal((OrigineDati.MemoriaLocale, true, false), (eventi[^1].Strumenti!.Origine, eventi[^1].Strumenti!.FileRaggiunto, eventi[^1].Strumenti!.FileAssente));
            Assert.Equal(["ABC003|2027-04-08"], StrumentiLocali());
            Assert.Contains("non è una data", Log, StringComparison.Ordinal);
        }

        // ------------------------------------------------------------------ destinatari delle mail

        private async Task<(SincronizzazioneSharePoint Sincronizzazione, FonteDestinatari Destinatari)> AvviaConDestinatari()
        {
            var destinatari = new FonteDestinatari(Sito, (contesto, errore) => _anomalie.RegistraAnomalia(contesto, errore));
            var sincronizzazione = new SincronizzazioneSharePoint(_bus, () => Condivisa, Snapshot, new FonteTreni(Snapshot, _database, _anomalie), new FonteRubrica(Snapshot, _database, _anomalie), _anomalie,
                new TempiSincronizzazione { Debounce = TimeSpan.FromMilliseconds(150), AttesaContenutoNonValido = TimeSpan.FromMilliseconds(50) }, destinatari);
            _create.Add(sincronizzazione);
            sincronizzazione.Avvia();
            await sincronizzazione.RicaricaAsync();
            return (sincronizzazione, destinatari);
        }

        private string DestinatariCondivisi => Path.Combine(Condivisa, CartellaCondivisa.NomeDestinatari);

        /// <summary>Da SharePoint, da soli quando il file cambia; un file rovinato non cancella quelli buoni.</summary>
        [Fact]
        public async Task Destinatari_DaSharePoint_ConLaCopiaDiRiserva()
        {
            CreaTreni(TreniCondivisi);
            CreaRubrica(RubricaCondivisa, "uno@example.com");
            File.WriteAllText(DestinatariCondivisi, """{ "a": ["uno@example.com"], "cc": ["due@example.com"] }""");

            var (_, destinatari) = await AvviaConDestinatari();

            Assert.Equal((OrigineDati.SharePoint, "uno@example.com", "due@example.com"), (destinatari.Stato.Origine, destinatari.Attuali.A.Single(), destinatari.Attuali.Cc.Single()));

            File.WriteAllText(DestinatariCondivisi, """{ "a": ["tre@example.com"] }""");
            Assert.True(await Attesa.FinoA(() => destinatari.Attuali.A.Single() == "tre@example.com"));

            File.WriteAllText(DestinatariCondivisi, """{ "a": ["segreto"] }""");
            Assert.True(await Attesa.FinoA(() => destinatari.Stato.Origine == OrigineDati.MemoriaLocale));
            Assert.Equal("tre@example.com", destinatari.Attuali.A.Single());
            Assert.Equal("tre@example.com", new FonteDestinatari(Sito, (_, _) => { }).Attuali.A.Single()); // anche riaprendo, senza rete
            Assert.DoesNotContain("segreto", Log);
        }

        /// <summary>Finché nessuno ha messo il file su SharePoint valgono quelli di questo PC, senza continuare a cercarlo.</summary>
        [Fact]
        public async Task Destinatari_FileAssente_ValgonoQuelliDiQuestoPc()
        {
            CreaTreni(TreniCondivisi);
            CreaRubrica(RubricaCondivisa, "uno@example.com");
            var (sincronizzazione, destinatari) = await AvviaConDestinatari();
            destinatari.SalvaQui(new DestinatariMail(["mio@example.com"], []));

            Assert.Equal((OrigineDati.MemoriaLocale, true), (destinatari.Stato.Origine, destinatari.Stato.FileAssente));
            Assert.Equal(OrigineDati.SharePoint, sincronizzazione.StatoTreni().Origine);

            File.WriteAllText(DestinatariCondivisi, """{ "a": ["uno@example.com"] }"""); // compare: il watcher lo vede
            Assert.True(await Attesa.FinoA(() => destinatari.Attuali.A.Single() == "uno@example.com"));
        }

        /// <summary>«Consegna materiale» ha un file suo: arriva da solo quando compare, e non tocca l'elenco delle «DDC &amp; Report».</summary>
        [Fact]
        public async Task DestinatariConsegna_UnFileLoro_SeparatoDagliAltri()
        {
            CreaTreni(TreniCondivisi);
            CreaRubrica(RubricaCondivisa, "uno@example.com");
            File.WriteAllText(DestinatariCondivisi, """{ "a": ["ddc@example.com"] }""");
            StatoFonte? pubblicato = null;
            bool ddcSubito = false;
            using var ascolto = _bus.Sottoscrivi<OrigineDatiCambiata>(e =>
            {
                Volatile.Write(ref pubblicato, e.Consegna);
                if (e is { LetturaInCorso: true, Destinatari.Origine: OrigineDati.SharePoint, Consegna.FileAssente: false }) Volatile.Write(ref ddcSubito, true);
            }, Consegna.Immediata);
            var ddc = new FonteDestinatari(Sito, (_, _) => { });
            var consegna = new FonteDestinatariConsegna(Sito, (_, _) => { });
            var sincronizzazione = new SincronizzazioneSharePoint(_bus, () => Condivisa, Snapshot, new FonteTreni(Snapshot, _database, _anomalie), new FonteRubrica(Snapshot, _database, _anomalie), _anomalie,
                new TempiSincronizzazione { Debounce = TimeSpan.FromMilliseconds(150), AttesaContenutoNonValido = TimeSpan.FromMilliseconds(50) }, ddc, consegna: consegna);
            _create.Add(sincronizzazione);
            sincronizzazione.Avvia();
            await sincronizzazione.RicaricaAsync();

            // Nessuno l'ha ancora messo: valgono quelli di questo PC, e lo si dice.
            Assert.Equal((OrigineDati.MemoriaLocale, true), (consegna.Stato.Origine, consegna.Stato.FileAssente));
            Assert.True(Volatile.Read(ref ddcSubito)); // letti quelli delle «DDC & Report», si dicono subito: l'altro file può essere lento
            Assert.True(Volatile.Read(ref pubblicato) is { FileAssente: true });
            Assert.Equal(OrigineDati.SharePoint, ddc.Stato.Origine);
            consegna.SalvaQui(DestinatariConsegna.Nessuno.Con(Impianti.Fiorenza, new DestinatariMail(["mio@example.com"], [])));

            string condiviso = Path.Combine(Condivisa, CartellaCondivisa.NomeDestinatariConsegna);
            File.WriteAllText(condiviso, """{ "fiorenza": { "a": ["magazzino@example.com"] }, "camnago": { "a": ["camnago@example.com"], "cc": ["capo@example.com"] } }""");
            Assert.True(await Attesa.FinoA(() => consegna.Stato.Origine == OrigineDati.SharePoint));
            Assert.Equal(("magazzino@example.com", "camnago@example.com"), (consegna.Attuali.Per(Impianti.Fiorenza).A.Single(), consegna.Attuali.Per(Impianti.Camnago).A.Single()));
            Assert.Equal("ddc@example.com", ddc.Attuali.A.Single());

            // Un file rovinato non cancella quelli buoni, e nel log non ci sono indirizzi.
            File.WriteAllText(condiviso, """{ "fiorenza": { "a": ["segreto"] } }""");
            Assert.True(await Attesa.FinoA(() => consegna.Stato is { Origine: OrigineDati.MemoriaLocale, FileRaggiunto: true }));
            Assert.Equal("magazzino@example.com", new FonteDestinatariConsegna(Sito, (_, _) => { }).Attuali.Per(Impianti.Fiorenza).A.Single());
            Assert.DoesNotContain("segreto", Log);
            Assert.Contains("destinatari consegna materiale", Log);
        }

        [Fact]
        public async Task CartellaAssente_DatabaseIntatto_ERitornoAutomatico()
        {
            Directory.CreateDirectory(Path.Combine(_radice.FullName, "OneDrive"));
            var sincronizzazione = await Avvia();

            Assert.Equal("percorso mancante", sincronizzazione.StatoTreni().Motivo);
            Assert.Equal(OrigineDati.MemoriaLocale, sincronizzazione.StatoMail().Origine);
            Assert.Equal(130, _database.LeggiStato().Treni);
            Assert.Empty(_tabelleAggiornate);
            Assert.Single(Log.Split('\n'), r => r.Contains("Treni: avvio → copia locale (percorso mancante; avvio)"));

            CreaTreni(TreniCondivisi);
            CreaRubrica(RubricaCondivisa, "uno@example.com");
            Assert.True(await Attesa.FinoA(() => sincronizzazione.StatoTreni().Origine == OrigineDati.SharePoint &&
                                                 sincronizzazione.StatoMail().Origine == OrigineDati.SharePoint));
            Assert.Contains("Treni: copia locale → SharePoint (nuova versione applicata", Log);
        }

        /// <summary>Le regole del cantiere valgono anche per ciò che arriva da SharePoint: un file che le viola si rifiuta per intero.</summary>
        [Theory]
        [InlineData("INSERT INTO flotte (tipo, treno, software) VALUES ('ETR700', 1, 'ELO 1')", "«ETR700» non è una flotta di IMC Fiorenza")]
        [InlineData("INSERT INTO flotte (tipo, treno, software) VALUES ('ETR521-S2', 1, 'ELO 1')", "«ETR521-S2» non è una flotta di IMC Fiorenza")]
        [InlineData("UPDATE flotte SET software = 'STB 08.00.0015' WHERE tipo = 'ETR421' AND treno = 18", "software STB su un ETR421")]
        [InlineData("INSERT INTO flotte (tipo, treno, software) VALUES ('ETR521', 9999, 'ELO 1')", "software ELO su un ETR521")]
        [InlineData("DELETE FROM flotte", "la tabella «flotte» è vuota")]
        [InlineData("DROP TABLE flotte", "manca la tabella «flotte»")]
        public async Task TreniNonValidi_DatabaseIntatto_LaRubricaArrivaLoStesso(string guasto, string motivo)
        {
            CreaTreni(TreniCondivisi, "UPDATE flotte SET software = 'ELO 9' WHERE tipo = 'ETR421' AND treno = 19", guasto);
            CreaRubrica(RubricaCondivisa, "uno@example.com");
            string prima = Software(19);

            var sincronizzazione = await Avvia();

            Assert.Equal("contenuto non valido", sincronizzazione.StatoTreni().Motivo);
            Assert.Equal(prima, Software(19));
            Assert.Equal(130, _database.LeggiStato().Treni);
            Assert.Equal(["uno@example.com"], Rubrica());
            Assert.Contains(motivo, Log);
        }

        /// <summary>«015» è il treno 15: né tolto né aggiunto, e nessuna falsa modifica locale. Un software sparito si segnala.</summary>
        [Fact]
        public async Task TrenoConLoZeroDavanti_StessoTreno_ESoftwareVuotoSegnalato()
        {
            DatabaseDiProva.Esegui(TreniCondivisi,
                [
                    "CREATE TABLE flotte (id INTEGER PRIMARY KEY, tipo TEXT, treno TEXT, software TEXT, note TEXT)",
                    .. DatabaseFiorenza.TreniIniziali().Select(t => $"INSERT INTO flotte (tipo, treno, software) VALUES ('{t.Tipo}', '{t.Treno:000}', '{(t is { Tipo: "ETR421", Treno: 19 } ? "" : t.Software)}')"),
                ]);
            CreaRubrica(RubricaCondivisa, "uno@example.com");

            var sincronizzazione = await Avvia();

            Assert.Equal(OrigineDati.SharePoint, sincronizzazione.StatoTreni().Origine);
            Assert.Equal(130, _database.LeggiStato().Treni);
            Assert.Empty(sincronizzazione.StatoTreni().ModificheLocali);
            Assert.Equal(["ETR421 19 senza software"], sincronizzazione.StatoTreni().DaControllare!);
        }

        /// <summary>Riaprendo senza rete si sa ancora quando SharePoint è stato letto, anche se da allora il file non è cambiato.</summary>
        [Fact]
        public async Task RiavvioSenzaRete_LOraDellUltimaLetturaResta()
        {
            CreaTreni(TreniCondivisi);
            CreaRubrica(RubricaCondivisa, "uno@example.com");
            await (await Avvia()).FermaAsync();
            string snapshot = Path.Combine(Snapshot, CartellaCondivisa.NomeTreni);
            File.SetLastWriteTime(snapshot, DateTime.Now.AddDays(-3));

            var seconda = await Avvia(); // stesso contenuto: è comunque una lettura
            Assert.InRange(File.GetLastWriteTime(snapshot), DateTime.Now.AddMinutes(-1), DateTime.Now.AddSeconds(2));
            await seconda.FermaAsync();

            var tre = new DateTime(2026, 12, 20, 9, 5, 0);
            File.SetLastWriteTime(snapshot, tre);
            Directory.Delete(Condivisa, recursive: true);
            var terza = await Avvia();
            Assert.Equal((OrigineDati.MemoriaLocale, tre), (terza.StatoTreni().Origine, terza.StatoTreni().AggiornataAlle!.Value));
        }

        [Fact]
        public async Task ModificaAMano_Mantenuta_FinchéLUtenteNonSceglieSharePoint()
        {
            CreaTreni(TreniCondivisi);
            CreaRubrica(RubricaCondivisa, "uno@example.com");
            var sincronizzazione = await Avvia();

            DatabaseDiProva.Esegui(_database.Percorso, "UPDATE flotte SET note = 'mia' WHERE tipo = 'ETR421' AND treno = 18");
            _bus.Pubblica(new DatiFiorenzaModificati("flotte", DaSharePoint: false)); // come fa Sviluppo › Database
            Assert.True(await Attesa.FinoA(() => sincronizzazione.StatoTreni().ModificheLocali.SequenceEqual(["ETR421 18"])));

            DatabaseDiProva.Sostituisci(TreniCondivisi, p => CreaTreni(p, "UPDATE flotte SET software = 'ELO 9' WHERE tipo = 'ETR421' AND treno IN (18, 19)"));
            await sincronizzazione.RicaricaAsync();
            Assert.NotEqual("ELO 9", Software(18));
            Assert.Equal("ELO 9", Software(19));

            await sincronizzazione.UsaSharePointAsync(treni: true);
            Assert.Equal("ELO 9", Software(18));
            Assert.Empty(sincronizzazione.StatoTreni().ModificheLocali);
            Assert.Single(Directory.GetFiles(_database.Cartella, "imc_fiorenza_backup_*.db"));
        }

        /// <summary>Il database va ricreato e SharePoint non c'è: si riparte dall'ultima versione ricevuta, non dai treni di partenza.</summary>
        [Fact]
        public async Task DatabaseRicreatoSenzaRete_RipristinatoDalloSnapshot()
        {
            CreaTreni(TreniCondivisi, "UPDATE flotte SET software = 'ELO 9' WHERE tipo = 'ETR421' AND treno = 18");
            CreaRubrica(RubricaCondivisa, "uno@example.com");
            await (await Avvia()).FermaAsync();
            File.Delete(_database.Percorso);
            Directory.Delete(Condivisa, recursive: true);
            _database.Prepara();
            Assert.NotEqual("ELO 9", Software(18));

            var sincronizzazione = await Avvia();

            Assert.Equal(OrigineDati.MemoriaLocale, sincronizzazione.StatoTreni().Origine);
            Assert.Equal("ELO 9", Software(18));
            Assert.Equal(["uno@example.com"], Rubrica());
        }

        [Fact]
        public async Task Fermata_NessunaLetturaNessunHandle()
        {
            CreaTreni(TreniCondivisi);
            CreaRubrica(RubricaCondivisa, "uno@example.com");
            var sincronizzazione = await Avvia();

            await sincronizzazione.FermaAsync();
            _tabelleAggiornate.Clear();
            DatabaseDiProva.Sostituisci(RubricaCondivisa, p => CreaRubrica(p, "due@example.com"));
            await sincronizzazione.RicaricaAsync();
            await Task.Delay(500);

            Assert.Empty(_tabelleAggiornate);
            Assert.Equal(["uno@example.com"], Rubrica());
            Directory.Delete(Path.Combine(_radice.FullName, "OneDrive"), recursive: true);
            File.Delete(_database.Percorso);
        }

        [Fact]
        public void Indicatori_TestiEColori()
        {
            var adesso = new DateTime(2026, 12, 22, 15, 0, 0);
            var stato = new StatoDatiCondivisi(() => null, _ => true, () => adesso);

            stato.Applica(new OrigineDatiCambiata(new StatoFonte(OrigineDati.SharePoint, new DateTime(2026, 12, 22, 14, 30, 0), null, ["ETR421 18", "ETR421 19"]),
                new StatoFonte(OrigineDati.MemoriaLocale, null, "file mancante", []), LetturaInCorso: false));

            Assert.Equal("Treni: SharePoint (aggiornato 14:30)", stato.Treni.Voce.Testo);
            Assert.Equal(LivelloStato.Ok, stato.Treni.Voce.Livello);
            Assert.Equal("2 modifiche locali, diverse da SharePoint e mantenute: ETR421 18, ETR421 19", stato.Treni.ModificheLocali);
            Assert.Equal("Mail: Memoria locale (SharePoint non raggiungibile)", stato.Mail.Voce.Testo);
            Assert.Equal(LivelloStato.Attenzione, stato.Mail.Voce.Livello);

            adesso = adesso.AddDays(1); // il programma è rimasto aperto: l'ora di ieri vuole il giorno
            stato.Rinfresca();
            Assert.Equal("Treni: SharePoint (aggiornato 22/12 14:30)", stato.Treni.Voce.Testo);
            stato.Applica(new OrigineDatiCambiata(new StatoFonte(OrigineDati.MemoriaLocale, new DateTime(2025, 12, 31, 8, 0, 0), "file mancante", [], DaControllare: ["ETR421 19 senza software"]),
                StatoFonte.Iniziale, LetturaInCorso: false));
            Assert.Equal("Treni: Memoria locale (SharePoint non raggiungibile) · 1 da controllare", stato.Treni.Voce.Testo);
            Assert.EndsWith("Ultima lettura di SharePoint: 31/12/2025 08:00.\nDa controllare: ETR421 19 senza software", stato.Treni.Voce.Suggerimento);

            stato.Applica(new OrigineDatiCambiata(StatoFonte.NonDisponibile, StatoFonte.NonDisponibile, LetturaInCorso: false));
            Assert.Equal("Treni: non disponibili", stato.Treni.Voce.Testo);
            Assert.Equal(LivelloStato.Errore, stato.Treni.Voce.Livello);
        }

        /// <summary>«Usa la versione di SharePoint» è attivo solo se c'è qualcosa da sostituire: nascosto e attivo, Tab ci si fermerebbe lo stesso.</summary>
        [Fact]
        public void Sostituzione_SoloConModificheLocali()
        {
            AmbienteWpfTest.Esegui(() =>
            {
                var domande = new List<string>();
                var stato = new StatoDatiCondivisi(() => null, d => { domande.Add(d); return false; });
                var vista = new OrigineDatiView { DataContext = stato };
                StatoFonte pari = new(OrigineDati.SharePoint, null, null, []), diversa = pari with { ModificheLocali = ["ETR421 18"] };
                (bool, bool, bool) Attivi(StatoFonte treni, StatoFonte mail, StatoFonte strumenti, bool lettura = false)
                {
                    stato.Applica(new OrigineDatiCambiata(treni, mail, lettura, Strumenti: strumenti));
                    Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle); // i comandi si riguardano da soli
                    return (vista.LinkTreni.IsEnabled, vista.LinkMail.IsEnabled, stato.UsaSharePointStrumentiCommand.CanExecute(null));
                }

                Assert.Equal((false, false, false), Attivi(pari, pari, pari));
                Assert.Equal((true, false, false), Attivi(diversa, pari, pari));
                Assert.Equal((false, true, true), Attivi(pari, diversa, diversa));
                Assert.Equal((false, false, false), Attivi(diversa, diversa, diversa, lettura: true));
                Assert.Equal((true, true, true), Attivi(diversa, diversa, diversa));
                stato.UsaSharePointTreniCommand.Execute(null);
                Assert.StartsWith("1 modifica locale", Assert.Single(domande));
            });
        }

        // ------------------------------------------------------------------ cartella

        [Fact]
        public void Cartella_CercataSuOgniPc_EConfigurabile()
        {
            const string Sotto = @"SSB_SST - Interventi ETR500\OLD MAGAZZINO ETR500 MILANO";
            string Trova(string? indicata, string? radice, params string[] esistenti) =>
                CartellaCondivisa.Risolvi(indicata, radice, @"C:\Users\tecnico", [@"C:\Users\tecnico\Desktop", @"C:\Users\tecnico", @"C:\SP_Sync"], esistenti.Contains);

            Assert.Equal(@"C:\Users\tecnico\Hitachi Group\" + Sotto, Trova(null, null));
            Assert.Equal(@"C:\Users\tecnico\Desktop\Hitachi Group\" + Sotto, Trova(null, null, @"C:\Users\tecnico\Desktop\Hitachi Group\" + Sotto));
            Assert.Equal(@"C:\SP_Sync\" + Sotto, Trova(null, null, @"C:\SP_Sync\" + Sotto));
            Assert.Equal(@"D:\HG\" + Sotto, Trova(null, @"D:\HG", @"D:\HG\" + Sotto, @"C:\SP_Sync\" + Sotto));
            Assert.Equal(@"E:\Fiorenza", Trova(@"E:\Fiorenza", @"D:\HG", @"D:\HG\" + Sotto)); // anche se ora non c'è
        }

        /// <summary>Il Report Interventi sta sotto la stessa radice, in una cartella sua, che si indica a parte.</summary>
        [Fact]
        public void CartellaDelReport_CercataSuOgniPc_EConfigurabile()
        {
            const string Sotto = "SSB_SST - Interventi Caravaggio Ferrovie Nord Milano";
            Assert.Equal(@"D:\HG\" + Sotto, CartellaCondivisa.Risolvi(null, @"D:\HG", @"C:\Users\tecnico", [@"C:\Users\tecnico"], c => c == @"D:\HG\" + Sotto, CartellaCondivisa.SegmentiReport));

            var cartella = new CartellaCondivisa(Sito, (_, _) => { });
            Assert.EndsWith(Sotto, cartella.RisolviReport());
            File.WriteAllText(Path.Combine(Sito, CartellaCondivisa.NomeFileConfigurazione), """{ "CartellaReportInterventi": "E:\\Report" }""");
            Assert.Equal(@"E:\Report", cartella.RisolviReport());
            Assert.EndsWith("OLD MAGAZZINO ETR500 MILANO", cartella.Risolvi()); // i dati condivisi restano dove sono
        }

        [Fact]
        public void Cartella_DalFileDiConfigurazioneDelSito_EIlleggibileNonFerma()
        {
            var anomalie = new List<string>();
            var cartella = new CartellaCondivisa(Sito, (contesto, _) => anomalie.Add(contesto));
            string file = Path.Combine(Sito, CartellaCondivisa.NomeFileConfigurazione);

            File.WriteAllText(file, """{ "CartellaDatiCondivisi": "E:\\Fiorenza" }""");
            Assert.Equal(@"E:\Fiorenza", cartella.Risolvi());

            File.WriteAllText(file, "{ rotto");
            Assert.EndsWith("OLD MAGAZZINO ETR500 MILANO", cartella.Risolvi());
            Assert.Single(anomalie);
        }

        /// <summary>I file veri di Fiorenza, se questo PC sincronizza la cartella e se ci sono: leggibili e validi.</summary>
        [Fact]
        public async Task SharePointVero_SeRaggiungibile_LettoInSolaLettura()
        {
            string cartella = new CartellaCondivisa(Sito, (_, _) => { }).Risolvi();
            if (!File.Exists(Path.Combine(cartella, CartellaCondivisa.NomeTreni)) || !File.Exists(Path.Combine(cartella, CartellaCondivisa.NomeRubrica))) return;

            var sincronizzazione = Crea(cartella);
            await sincronizzazione.AggiornaAsync("prova");

            // File «solo online» e OneDrive spento: ci sono, ma nessuno può scaricarli. Non è raggiungibile.
            string soloCloud = EsitoLettura.Descrivi(MotivoNonLetto.SoloCloud);
            if (sincronizzazione.StatoTreni().Motivo == soloCloud || sincronizzazione.StatoMail().Motivo == soloCloud) return;

            Assert.Equal(OrigineDati.SharePoint, sincronizzazione.StatoTreni().Origine);
            Assert.Equal(OrigineDati.SharePoint, sincronizzazione.StatoMail().Origine);
            Assert.True(_database.LeggiStato().Treni > 100);
        }

        /// <summary>Gli strumenti veri di Fiorenza, alle stesse condizioni.</summary>
        [Fact]
        public async Task StrumentiVeri_SeRaggiungibili_LettiInSolaLettura()
        {
            string cartella = new CartellaCondivisa(Sito, (_, _) => { }).Risolvi();
            if (!File.Exists(Path.Combine(cartella, CartellaCondivisa.NomeStrumenti))) return;

            var fonte = new FonteStrumenti(Snapshot, _database, _anomalie);
            var sincronizzazione = new SincronizzazioneSharePoint(_bus, () => cartella, Snapshot, new FonteTreni(Snapshot, _database, _anomalie), new FonteRubrica(Snapshot, _database, _anomalie), _anomalie, strumenti: fonte);
            _create.Add(sincronizzazione);
            await sincronizzazione.AggiornaAsync("prova");
            if (fonte.Stato.Motivo == EsitoLettura.Descrivi(MotivoNonLetto.SoloCloud)) return;

            Assert.Equal(OrigineDati.SharePoint, fonte.Stato.Origine);
            Assert.NotEmpty(StrumentiLocali());
        }
    }
}
