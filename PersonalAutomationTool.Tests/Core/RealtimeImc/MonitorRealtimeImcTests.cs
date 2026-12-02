using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;
using PersonalAutomationTool.Core;
using PersonalAutomationTool.Core.Eventi;
using PersonalAutomationTool.Core.RealtimeImc;
using Xunit;

namespace PersonalAutomationTool.Tests.Core.RealtimeImc
{
    /// <summary>
    /// Tier 2, con <see cref="FileSystemWatcher"/> reale su cartelle temporanee: la sorveglianza del tabulato
    /// REALTIME IMC (§6.1-quinquagies-sexies di PROJECT_MEMORY.md). Cosa conta: ogni contenuto nuovo produce
    /// <b>un</b> evento, un contenuto già letto nessuno, il file non viene mai toccato e, al cambio di
    /// cartella, la vecchia viene rilasciata e la nuova controllata subito.
    ///
    /// <para>
    /// Le anomalie finiscono nel log degli errori, che è globale: la classe sta nella collection
    /// serializzata "CrashReporterLog" e lo reindirizza nella propria cartella temporanea.
    /// </para>
    /// </summary>
    [Collection("CrashReporterLog")]
    public sealed class MonitorRealtimeImcTests : IDisposable
    {
        private static readonly TimeSpan AttesaMassima = TimeSpan.FromSeconds(10);

        /// <summary>Ben oltre il debounce di prova (150 ms): basta a far emergere eventi tardivi o doppi.</summary>
        private static readonly TimeSpan OltreIlDebounce = TimeSpan.FromSeconds(1);

        private static readonly DateTimeOffset Adesso = new(2026, 3, 14, 9, 26, 53, TimeSpan.FromHours(1));

        private readonly DirectoryInfo _radice = Directory.CreateTempSubdirectory("PatTests_RealtimeImc_");
        private readonly string _cartellaA;
        private readonly string _cartellaB;
        private volatile string? _cartellaCorrente;

        private readonly EventBus _bus = new(azione => azione());
        private readonly StatoRealtimeImc _stato = new();
        private readonly ConcurrentQueue<TabulatoRealtimeImcAggiornato> _eventi = new();
        private readonly ConcurrentQueue<EsitoElaborazioneRealtimeImc> _esiti = new();
        private MonitorRealtimeImc? _monitor;

        public MonitorRealtimeImcTests()
        {
            CrashReporter.PercorsoLogSostitutivo = Path.Combine(_radice.FullName, "crash.log");
            _cartellaA = Directory.CreateDirectory(Path.Combine(_radice.FullName, "A", "LOG & DUMP")).FullName;
            _cartellaB = Directory.CreateDirectory(Path.Combine(_radice.FullName, "B", "LOG & DUMP")).FullName;
            _cartellaCorrente = _cartellaA;
            _bus.Sottoscrivi<TabulatoRealtimeImcAggiornato>(_eventi.Enqueue, Consegna.Immediata);
        }

        public void Dispose()
        {
            _monitor?.Dispose();
            CrashReporter.PercorsoLogSostitutivo = null;
            try { _radice.Delete(recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        private static OpzioniMonitorRealtimeImc Opzioni => new()
        {
            Ritardo = TimeSpan.FromMilliseconds(150),
            Tentativi = 5,
            AttesaTraTentativi = TimeSpan.FromMilliseconds(100),
            Adesso = () => Adesso,
        };

        private MonitorRealtimeImc CreaMonitor(OpzioniMonitorRealtimeImc? opzioni = null)
        {
            _monitor = new MonitorRealtimeImc(() => _cartellaCorrente, _bus, _stato, opzioni ?? Opzioni);
            _monitor.ElaborazioneConclusa += _esiti.Enqueue;
            return _monitor;
        }

        private MonitorRealtimeImc AvviaMonitor(OpzioniMonitorRealtimeImc? opzioni = null)
        {
            var monitor = CreaMonitor(opzioni);
            monitor.Avvia();
            return monitor;
        }

        private static string Percorso(string cartella) => Path.Combine(cartella, MonitorRealtimeImc.NomeFile);

        private static string Impronta(byte[] dati) => Convert.ToHexString(SHA256.HashData(dati));

        /// <summary>Un tabulato diverso a ogni chiamata (PDFsharp mette data e identificativo nel file).</summary>
        private static byte[] Tabulato(string servizio = "9951") =>
            TabulatoPdfFinto.Esempio().Ingresso(servizio, "700-015", "16:00", "", "", "", "").Crea();

        private static async Task<bool> AttendiFinoA(Func<bool> condizione)
        {
            var cronometro = Stopwatch.StartNew();
            while (cronometro.Elapsed < AttesaMassima)
            {
                if (condizione()) return true;
                await Task.Delay(25);
            }
            return condizione();
        }

        private Task<bool> AttendiEsito(EsitoElaborazioneRealtimeImc esito, int quanti = 1) =>
            AttendiFinoA(() => _esiti.Count(e => e == esito) >= quanti);

        private Task<bool> AttendiEventi(int quanti) => AttendiFinoA(() => _eventi.Count >= quanti);

        // ------------------------------------------------------------------------------------------
        // Lettura
        // ------------------------------------------------------------------------------------------

        [Fact]
        public async Task FilePresenteAllAvvio_LettoSubito_StatoEventoERegistro()
        {
            byte[] pdf = TabulatoPdfFinto.Esempio().Crea();
            File.WriteAllBytes(Percorso(_cartellaA), pdf);
            DateTime modifica = File.GetLastWriteTime(Percorso(_cartellaA));

            AvviaMonitor();

            Assert.True(await AttendiEventi(1), "il tabulato presente all'avvio non è stato letto");
            var tabulato = Assert.Single(_eventi).Tabulato;
            Assert.Same(tabulato, _stato.Ultimo);
            Assert.Equal(MonitorRealtimeImc.NomeFile, tabulato.NomeFile);
            Assert.Equal(Impronta(pdf), tabulato.Impronta);
            Assert.Equal(modifica, tabulato.UltimaModificaFile);
            Assert.Equal(Adesso, tabulato.LettoAlle);
            Assert.Equal(8, tabulato.Righe.Count);
            Assert.Equal(5, tabulato.Ingressi.Count());
            Assert.Equal(3, tabulato.Uscite.Count());
            Assert.Equal(6, tabulato.Materiali.Count);
            Assert.Equal("9901", Assert.Single(tabulato.RighePer(new MaterialeRotabile("700", 3))).Servizio);

            // Il PDF resta dov'era, identico: nessuno lo sposta né lo cancella.
            Assert.Equal(pdf, File.ReadAllBytes(Percorso(_cartellaA)));

            // Una riga sintetica nel registro accanto al PDF.
            string registro = File.ReadAllText(Path.Combine(_cartellaA, RegistroLettureRealtimeImc.NomeFile));
            Assert.Equal(
                $"2026-03-14 09:26:53 · {MonitorRealtimeImc.NomeFile} del {modifica:dd/MM HH:mm:ss} · " +
                $"5 ingressi (2 arrivati), 3 uscite (1 uscito) · 6 treni · impronta {Impronta(pdf)[..12]}",
                registro.TrimEnd('\r', '\n'));
        }

        [Fact]
        public async Task FileCreatoDopoLAvvio_Letto()
        {
            AvviaMonitor();
            Assert.True(await AttendiEsito(EsitoElaborazioneRealtimeImc.FileAssente));
            Assert.Null(_stato.Ultimo);
            Assert.Equal(_cartellaA, _monitor!.CartellaSorvegliata);

            File.WriteAllBytes(Percorso(_cartellaA), Tabulato());

            Assert.True(await AttendiEventi(1), "il tabulato comparso dopo l'avvio non è stato letto");
        }

        [Fact]
        public async Task StessoContenutoRiscritto_Invariato_ContenutoNuovo_UnAltroEvento()
        {
            byte[] primo = Tabulato("9951");
            File.WriteAllBytes(Percorso(_cartellaA), primo);
            AvviaMonitor();
            Assert.True(await AttendiEventi(1));

            // Riscritto identico (es. Outlook che salva di nuovo lo stesso allegato): nessun evento.
            File.WriteAllBytes(Percorso(_cartellaA), primo);
            Assert.True(await AttendiEsito(EsitoElaborazioneRealtimeImc.Invariato), "la riscrittura non è stata osservata");
            await Task.Delay(OltreIlDebounce);
            Assert.Single(_eventi);

            byte[] secondo = Tabulato("9953");
            File.WriteAllBytes(Percorso(_cartellaA), secondo);
            Assert.True(await AttendiEventi(2), "il contenuto nuovo non è stato letto");
            await Task.Delay(OltreIlDebounce);

            Assert.Equal(2, _eventi.Count);
            Assert.Equal(Impronta(secondo), _stato.Ultimo!.Impronta);
            Assert.Contains(_stato.Ultimo.Righe, r => r.Servizio == "9953");
            Assert.Equal(2, File.ReadAllLines(Path.Combine(_cartellaA, RegistroLettureRealtimeImc.NomeFile)).Length);
        }

        [Fact]
        public async Task RafficaDiScritture_UnaSolaLettura()
        {
            AvviaMonitor();
            Assert.True(await AttendiEsito(EsitoElaborazioneRealtimeImc.FileAssente));

            // Versioni diverse a pochi millisecondi l'una dall'altra: il debounce aspetta l'ultima.
            byte[] ultimo = [];
            for (int i = 0; i < 5; i++)
            {
                ultimo = Tabulato($"99{60 + i}");
                File.WriteAllBytes(Percorso(_cartellaA), ultimo);
                await Task.Delay(20);
            }

            Assert.True(await AttendiEventi(1));
            await Task.Delay(OltreIlDebounce);

            var evento = Assert.Single(_eventi);
            Assert.Equal(Impronta(ultimo), evento.Tabulato.Impronta);
        }

        [Fact]
        public async Task NomeConMaiuscoleDiverse_Riconosciuto()
        {
            const string nome = "realtime imc av MILANO.PDF";
            AvviaMonitor();
            Assert.True(await AttendiEsito(EsitoElaborazioneRealtimeImc.FileAssente));

            File.WriteAllBytes(Path.Combine(_cartellaA, nome), Tabulato());

            Assert.True(await AttendiEventi(1), "il nome con maiuscole diverse non è stato riconosciuto");
            Assert.Equal(nome, _stato.Ultimo!.NomeFile);
        }

        [Fact]
        public async Task AltriFileNellaCartella_Ignorati()
        {
            AvviaMonitor();
            Assert.True(await AttendiEsito(EsitoElaborazioneRealtimeImc.FileAssente));

            File.WriteAllBytes(Path.Combine(_cartellaA, "REALTIME IMC AV Milano (1).pdf"), Tabulato());
            File.WriteAllBytes(Path.Combine(_cartellaA, "REALTIME IMC AV Milano.pdf.bak"), Tabulato());
            File.WriteAllBytes(Path.Combine(_cartellaA, "turni.pdf"), Tabulato());
            Directory.CreateDirectory(Path.Combine(_cartellaA, "ETR700 15"));
            File.WriteAllBytes(Path.Combine(_cartellaA, "ETR700 15", MonitorRealtimeImc.NomeFile), Tabulato());
            await Task.Delay(OltreIlDebounce);

            // Solo il controllo iniziale: nessun file estraneo, nemmeno omonimo in una sottocartella, fa leggere.
            Assert.Equal([EsitoElaborazioneRealtimeImc.FileAssente], _esiti);
            Assert.Empty(_eventi);
        }

        [Fact]
        public async Task SostituitoConRinomina_Letto()
        {
            File.WriteAllBytes(Percorso(_cartellaA), Tabulato("9951"));
            AvviaMonitor();
            Assert.True(await AttendiEventi(1));

            // Chi scarica spesso scrive un file temporaneo e lo rinomina sopra quello vecchio.
            byte[] nuovo = Tabulato("9955");
            string temporaneo = Path.Combine(_cartellaA, "~REALTIME.tmp");
            File.WriteAllBytes(temporaneo, nuovo);
            File.Move(temporaneo, Percorso(_cartellaA), overwrite: true);

            Assert.True(await AttendiEventi(2), "la rinomina sul nome del tabulato non è stata vista");
            Assert.Equal(Impronta(nuovo), _stato.Ultimo!.Impronta);
        }

        [Fact]
        public async Task FileAncoraAgganciatoDaChiLoScrive_RiprovatoSenzaBloccarlo()
        {
            var monitor = AvviaMonitor();
            Assert.True(await AttendiEsito(EsitoElaborazioneRealtimeImc.FileAssente));

            byte[] pdf = Tabulato();
            var scrittore = new FileStream(Percorso(_cartellaA), FileMode.Create, FileAccess.Write, FileShare.None);
            Task<EsitoElaborazioneRealtimeImc> lettura;
            try
            {
                scrittore.Write(pdf);
                scrittore.Flush();

                // Il primo tentativo trova il file agganciato in esclusiva: deve riprovare, non fallire.
                lettura = monitor.ElaboraAsync();
                await Task.Delay(150);
            }
            finally
            {
                scrittore.Dispose();
            }

            Assert.Equal(EsitoElaborazioneRealtimeImc.Pubblicato, await lettura);
            Assert.Equal(Impronta(pdf), _stato.Ultimo!.Impronta);
            await Task.Delay(OltreIlDebounce);
            Assert.Single(_eventi);
            Assert.DoesNotContain(EsitoElaborazioneRealtimeImc.Fallito, _esiti);
        }

        [Fact]
        public async Task PdfAMetaScrittura_RiprovatoFinoAlFileCompleto_UnSoloEvento()
        {
            var monitor = AvviaMonitor(Opzioni with { AttesaTraTentativi = TimeSpan.FromMilliseconds(300) });
            Assert.True(await AttendiEsito(EsitoElaborazioneRealtimeImc.FileAssente));

            byte[] pdf = Tabulato();
            File.WriteAllBytes(Percorso(_cartellaA), pdf[..(pdf.Length / 3)]);
            var lettura = monitor.ElaboraAsync();
            await Task.Delay(100);
            File.WriteAllBytes(Percorso(_cartellaA), pdf);

            Assert.Equal(EsitoElaborazioneRealtimeImc.Pubblicato, await lettura);
            Assert.Equal(Impronta(pdf), _stato.Ultimo!.Impronta);
            await Task.Delay(OltreIlDebounce);
            Assert.Single(_eventi);
            Assert.DoesNotContain(EsitoElaborazioneRealtimeImc.Fallito, _esiti);
            Assert.DoesNotContain(EsitoElaborazioneRealtimeImc.NonRiconosciuto, _esiti);
        }

        [Fact]
        public async Task CopiaLentaOltreITentativi_NessunErroreSegnalato_PoiLetta()
        {
            // Trovato collaudando il PDF reale: una copia lenta (rete) che dura più dei tentativi finiva come
            // "NON LETTO: PDF danneggiato" nel registro e come anomalia, anche se il file poi arrivava intero.
            var monitor = AvviaMonitor(Opzioni with { Tentativi = 3 });
            Assert.True(await AttendiEsito(EsitoElaborazioneRealtimeImc.FileAssente));
            byte[] pdf = Tabulato();

            using (var scrittore = new FileStream(Percorso(_cartellaA), FileMode.Create, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete))
            {
                int passo = pdf.Length / 8;
                scrittore.Write(pdf, 0, passo);
                scrittore.Flush();
                var lettura = monitor.ElaboraAsync();
                for (int i = 1; i < 6; i++)
                {
                    await Task.Delay(60);
                    scrittore.Write(pdf, i * passo, passo);
                    scrittore.Flush();
                }

                Assert.Equal(EsitoElaborazioneRealtimeImc.InScrittura, await lettura);
                scrittore.Write(pdf, 6 * passo, pdf.Length - 6 * passo);
            }

            Assert.True(await AttendiEventi(1), "il file completo non è stato letto");
            await Task.Delay(OltreIlDebounce);
            Assert.Single(_eventi);
            Assert.Equal(Impronta(pdf), _stato.Ultimo!.Impronta);
            Assert.DoesNotContain(EsitoElaborazioneRealtimeImc.Fallito, _esiti);
            Assert.DoesNotContain(File.ReadAllLines(Path.Combine(_cartellaA, RegistroLettureRealtimeImc.NomeFile)), r => r.Contains("NON LETTO"));
            Assert.False(File.Exists(Path.Combine(_radice.FullName, "crash.log")), "una copia in corso non è un'anomalia");
        }

        [Fact]
        public async Task PdfTroncatoCheNonCambiaPiu_SegnalatoNelRegistro()
        {
            File.WriteAllBytes(Percorso(_cartellaA), Tabulato("9951"));
            AvviaMonitor(Opzioni with { Tentativi = 2, AttesaTraTentativi = TimeSpan.FromMilliseconds(50) });
            Assert.True(await AttendiEventi(1));

            byte[] pdf = Tabulato("9953");
            File.WriteAllBytes(Percorso(_cartellaA), pdf[..(pdf.Length / 2)]);

            Assert.True(await AttendiEsito(EsitoElaborazioneRealtimeImc.Fallito), "il PDF rotto e fermo non è stato segnalato");
            string errore = Assert.Single(File.ReadAllLines(Path.Combine(_cartellaA, RegistroLettureRealtimeImc.NomeFile)), r => r.Contains("NON LETTO"));
            Assert.Contains("NON LETTO: il PDF è danneggiato o incompleto", errore);
            Assert.True(File.Exists(Path.Combine(_radice.FullName, "crash.log")), "il dettaglio tecnico va nel log degli errori");
            Assert.Single(_eventi);
        }

        [Fact]
        public async Task PdfDiAltroFormato_SegnalatoUnaVolta_StatoInvariato()
        {
            byte[] valido = Tabulato();
            File.WriteAllBytes(Percorso(_cartellaA), valido);
            AvviaMonitor();
            Assert.True(await AttendiEventi(1));

            byte[] altro = TabulatoPdfFinto.AltroDocumento();
            File.WriteAllBytes(Percorso(_cartellaA), altro);
            Assert.True(await AttendiEsito(EsitoElaborazioneRealtimeImc.NonRiconosciuto));

            // Lo stesso file riscritto non viene segnalato di nuovo.
            File.WriteAllBytes(Percorso(_cartellaA), altro);
            Assert.True(await AttendiEsito(EsitoElaborazioneRealtimeImc.Invariato));
            await Task.Delay(OltreIlDebounce);

            Assert.Single(_esiti, e => e == EsitoElaborazioneRealtimeImc.NonRiconosciuto);
            Assert.Single(_eventi);
            Assert.Equal(Impronta(valido), _stato.Ultimo!.Impronta); // resta valido l'ultimo tabulato buono
            string[] registro = File.ReadAllLines(Path.Combine(_cartellaA, RegistroLettureRealtimeImc.NomeFile));
            Assert.Equal(2, registro.Length);
            Assert.Equal(
                $"2026-03-14 09:26:53 · {MonitorRealtimeImc.NomeFile} · NON LETTO: {RegistroLettureRealtimeImc.Motivo(new TabulatoNonRiconosciutoException("x"))}. " +
                "Resta valido il tabulato letto il 14/03 alle 09:26:53.",
                registro[1]);
        }

        [Fact]
        public async Task FileApertoInUnVisualizzatore_LettoAlPrimoTentativo()
        {
            // Un lettore PDF tiene il file aperto in lettura e ne vieta la scrittura (FileShare.Read): la lettura
            // del monitor deve riuscire subito, senza riprove né errori.
            var monitor = AvviaMonitor(Opzioni with { Tentativi = 1 });
            Assert.True(await AttendiEsito(EsitoElaborazioneRealtimeImc.FileAssente));
            byte[] pdf = Tabulato();
            File.WriteAllBytes(Percorso(_cartellaA), pdf);

            using (new FileStream(Percorso(_cartellaA), FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                Assert.Equal(EsitoElaborazioneRealtimeImc.Pubblicato, await monitor.ElaboraAsync());
            }
            Assert.Equal(Impronta(pdf), _stato.Ultimo!.Impronta);
        }

        [Fact]
        public async Task FileBloccatoPerTuttiITentativi_RegistroSpiegaIlMotivo()
        {
            File.WriteAllBytes(Percorso(_cartellaA), Tabulato("9951"));
            var monitor = AvviaMonitor(Opzioni with { Tentativi = 2, AttesaTraTentativi = TimeSpan.FromMilliseconds(50) });
            Assert.True(await AttendiEventi(1));

            File.WriteAllBytes(Percorso(_cartellaA), Tabulato("9953"));
            EsitoElaborazioneRealtimeImc esito;
            using (new FileStream(Percorso(_cartellaA), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                esito = await monitor.ElaboraAsync();
            }

            Assert.Equal(EsitoElaborazioneRealtimeImc.Fallito, esito);
            string errore = File.ReadAllLines(Path.Combine(_cartellaA, RegistroLettureRealtimeImc.NomeFile)).First(r => r.Contains("NON LETTO"));
            Assert.Contains("NON LETTO: il file è bloccato da un altro programma", errore);
            Assert.EndsWith("Resta valido il tabulato letto il 14/03 alle 09:26:53.", errore);

            // Sbloccato, la modifica successiva viene letta.
            File.WriteAllBytes(Percorso(_cartellaA), Tabulato("9955"));
            Assert.True(await AttendiFinoA(() => _stato.Ultimo!.Righe.Any(r => r.Servizio == "9955")), "il file sbloccato non è stato riletto");
        }

        // ------------------------------------------------------------------------------------------
        // Cartella dinamica
        // ------------------------------------------------------------------------------------------

        [Fact]
        public async Task CartellaCambiata_SorveglianzaSpostata_NuovaCartellaControllataSubito()
        {
            File.WriteAllBytes(Percorso(_cartellaA), Tabulato("9951"));
            var monitor = AvviaMonitor();
            Assert.True(await AttendiEventi(1));

            // Il tabulato è già nella nuova cartella prima del cambio: va letto senza aspettare eventi del file.
            byte[] nellaNuova = Tabulato("9971");
            File.WriteAllBytes(Percorso(_cartellaB), nellaNuova);
            _cartellaCorrente = _cartellaB;
            _bus.Pubblica(new CartellaLogDumpCambiata(_cartellaA, _cartellaB));

            Assert.True(await AttendiEventi(2), "la nuova cartella non è stata controllata subito");
            Assert.Equal(Impronta(nellaNuova), _stato.Ultimo!.Impronta);
            Assert.Equal(_cartellaB, monitor.CartellaSorvegliata);
            Assert.True(File.Exists(Path.Combine(_cartellaB, RegistroLettureRealtimeImc.NomeFile)));

            // La vecchia cartella non è più sorvegliata...
            File.WriteAllBytes(Percorso(_cartellaA), Tabulato("9973"));
            await Task.Delay(OltreIlDebounce);
            Assert.Equal(2, _eventi.Count);

            // ...e si può eliminare: nessun handle aperto su di essa.
            Directory.Delete(_cartellaA, recursive: true);

            // La nuova sì.
            File.WriteAllBytes(Percorso(_cartellaB), Tabulato("9975"));
            Assert.True(await AttendiEventi(3), "la nuova cartella non è sorvegliata");
        }

        [Fact]
        public async Task CartellaCambiataSenzaTabulato_UltimoTabulatoResta()
        {
            File.WriteAllBytes(Percorso(_cartellaA), Tabulato());
            AvviaMonitor();
            Assert.True(await AttendiEventi(1));
            var letto = _stato.Ultimo;

            _cartellaCorrente = _cartellaB;
            _bus.Pubblica(new CartellaLogDumpCambiata(_cartellaA, _cartellaB));

            Assert.True(await AttendiEsito(EsitoElaborazioneRealtimeImc.FileAssente));
            Assert.Same(letto, _stato.Ultimo);
            Assert.Equal(_cartellaB, _monitor!.CartellaSorvegliata);
        }

        [Fact]
        public async Task Sospeso_RilasciaLaCartella_AllaRipresaLoStessoFileNonRipubblica()
        {
            byte[] pdf = Tabulato();
            File.WriteAllBytes(Percorso(_cartellaA), pdf);
            var monitor = AvviaMonitor();
            Assert.True(await AttendiEventi(1));

            // Come durante lo spostamento di LOG & DUMP: sospensione, copia, eliminazione della vecchia cartella.
            monitor.Sospendi();
            Assert.Null(monitor.CartellaSorvegliata);
            File.Copy(Percorso(_cartellaA), Percorso(_cartellaB));
            File.Copy(Path.Combine(_cartellaA, RegistroLettureRealtimeImc.NomeFile), Path.Combine(_cartellaB, RegistroLettureRealtimeImc.NomeFile));
            File.WriteAllBytes(Percorso(_cartellaA), Tabulato("9981")); // ignorato: sospeso
            Directory.Delete(_cartellaA, recursive: true);
            _cartellaCorrente = _cartellaB;
            await Task.Delay(OltreIlDebounce);
            Assert.Single(_eventi);

            monitor.Riprendi();

            // Stesso contenuto copiato nella nuova cartella: già letto, nessun evento doppio.
            Assert.True(await AttendiEsito(EsitoElaborazioneRealtimeImc.Invariato));
            Assert.Equal(_cartellaB, monitor.CartellaSorvegliata);
            Assert.Single(_eventi);
            Assert.False(Directory.Exists(_cartellaA)); // nessuno l'ha ricreata scrivendo il registro

            File.WriteAllBytes(Percorso(_cartellaB), Tabulato("9983"));
            Assert.True(await AttendiEventi(2));
        }

        // ------------------------------------------------------------------------------------------
        // Cancella Realtime
        // ------------------------------------------------------------------------------------------

        [Fact]
        public async Task CancellaRealtime_FileEStatoTolti_LoStessoPdfRimessoVieneRiletto()
        {
            byte[] pdf = Tabulato();
            File.WriteAllBytes(Percorso(_cartellaA), pdf);
            var monitor = AvviaMonitor();
            Assert.True(await AttendiEventi(1));
            var cancellazioni = new ConcurrentQueue<TabulatoRealtimeImcCancellato>();
            _bus.Sottoscrivi<TabulatoRealtimeImcCancellato>(cancellazioni.Enqueue, Consegna.Immediata);

            var esito = await monitor.CancellaAsync();

            Assert.True(esito.Riuscita, esito.Messaggio);
            Assert.False(File.Exists(Percorso(_cartellaA)));
            Assert.False(File.Exists(Path.Combine(_cartellaA, RegistroLettureRealtimeImc.NomeFile)));
            Assert.Null(_stato.Ultimo);
            Assert.Single(cancellazioni);
            Assert.Equal(_cartellaA, monitor.CartellaSorvegliata); // la sorveglianza continua

            // Lo stesso identico PDF di nuovo nella cartella (es. Outlook che salva ancora lo stesso allegato):
            // senza la cancellazione sarebbe "Invariato", dopo va letto come nuovo.
            File.WriteAllBytes(Percorso(_cartellaA), pdf);
            Assert.True(await AttendiEventi(2), "il PDF rimesso dopo la cancellazione non è stato riletto");
            Assert.Equal(Impronta(pdf), _stato.Ultimo!.Impronta);
            Assert.Single(File.ReadAllLines(Path.Combine(_cartellaA, RegistroLettureRealtimeImc.NomeFile)));
        }

        [Fact]
        public async Task CancellaRealtime_DuranteLoSpostamentoDiLogDump_NienteToccato()
        {
            File.WriteAllBytes(Percorso(_cartellaA), Tabulato());
            var monitor = AvviaMonitor();
            Assert.True(await AttendiEventi(1));
            var letto = _stato.Ultimo;

            monitor.Sospendi();
            var esito = await monitor.CancellaAsync();

            Assert.False(esito.Riuscita);
            Assert.StartsWith("È in corso lo spostamento della cartella LOG & DUMP", esito.Messaggio);
            Assert.True(File.Exists(Percorso(_cartellaA)));
            Assert.True(File.Exists(Path.Combine(_cartellaA, RegistroLettureRealtimeImc.NomeFile)));
            Assert.Same(letto, _stato.Ultimo);
        }

        [Fact]
        public async Task CartellaNonDisponibile_NessunErrore_RiprendeAlCambioSuccessivo()
        {
            _cartellaCorrente = null;
            var monitor = AvviaMonitor();
            Assert.True(await AttendiEsito(EsitoElaborazioneRealtimeImc.FileAssente));
            Assert.Null(monitor.CartellaSorvegliata);

            File.WriteAllBytes(Percorso(_cartellaB), Tabulato());
            _cartellaCorrente = _cartellaB;
            _bus.Pubblica(new CartellaLogDumpCambiata(_cartellaA, _cartellaB));

            Assert.True(await AttendiEventi(1));
            Assert.Equal(_cartellaB, monitor.CartellaSorvegliata);
        }

        [Fact]
        public async Task DopoDispose_NessunaLetturaNessunaSottoscrizione()
        {
            File.WriteAllBytes(Percorso(_cartellaA), Tabulato("9951"));
            var monitor = AvviaMonitor();
            Assert.True(await AttendiEventi(1));
            int esitiPrima = _esiti.Count;

            monitor.Dispose();
            File.WriteAllBytes(Percorso(_cartellaA), Tabulato("9991"));
            File.WriteAllBytes(Percorso(_cartellaB), Tabulato("9993"));
            _cartellaCorrente = _cartellaB;
            _bus.Pubblica(new CartellaLogDumpCambiata(_cartellaA, _cartellaB));
            await Task.Delay(OltreIlDebounce);

            Assert.Single(_eventi);
            Assert.Equal(esitiPrima, _esiti.Count);
            Assert.Null(monitor.CartellaSorvegliata);
            monitor.Dispose(); // idempotente
        }
    }
}
