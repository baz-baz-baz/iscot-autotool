using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using PersonalAutomationTool.Sites.ImcAvMilano.Core;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.Eventi;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.RealtimeImc;
using Xunit;
using PersonalAutomationTool.Sites.ImcAvMilano.Modules.Verifiche;
using PersonalAutomationTool.Shell.Infrastruttura;

namespace PersonalAutomationTool.Tests.Core.RealtimeImc
{
    /// <summary>
    /// Scaricamento del Realtime da Outlook (§6.1-sexagies-ter di PROJECT_MEMORY.md), con un Outlook finto e cartelle
    /// temporanee vere. Cosa conta: una versione nuova arriva in LOG &amp; DUMP con una sola rinomina e senza lasciare
    /// temporanei; una versione già presente non viene né riscaricata né riscritta; un file mancante viene rimesso;
    /// Outlook assente, bloccato o lento non produce eccezioni né blocca; mai due verifiche insieme; la cartella si
    /// chiede a ogni verifica.
    /// </summary>
    [Collection("CrashReporterLog")]
    public sealed class ScaricatoreRealtimeImcTests : IDisposable
    {
        private static readonly TimeSpan AttesaMassima = TimeSpan.FromSeconds(10);
        private static readonly DateTime Adesso = new(2026, 12, 13, 10, 0, 0);
        private static readonly AllegatoRealtimeOutlook MailDelleNove = new("ENTRY-A", new DateTime(2026, 12, 13, 9, 0, 0), 4321);
        private static readonly AllegatoRealtimeOutlook MailDelleNoveEMezza = new("ENTRY-B", new DateTime(2026, 12, 13, 9, 30, 0), 4321);
        private static readonly CartellaOutlook Gruppo = new("STORE-G", "ENTRY-G", "Service_Esempio");

        private readonly DirectoryInfo _radice = Directory.CreateTempSubdirectory("PatTests_RealtimeOutlook_");
        private readonly string _cartellaA;
        private readonly string _cartellaB;
        private readonly string _temporanei;
        private volatile string? _cartellaCorrente;

        private readonly EventBus _bus = new(azione => azione());
        private readonly ConcurrentQueue<VerificaRealtimeOutlookConclusa> _pubblicati = new();
        private readonly OutlookFinto _outlook = new();
        private readonly ArchivioRealtimeOutlook _archivio;
        private readonly RegistroRealtimeOutlook _registro;
        private ScaricatoreRealtimeImc? _scaricatore;
        private MonitorRealtimeImc? _monitor;

        public ScaricatoreRealtimeImcTests()
        {
            CrashReporter.PercorsoLogSostitutivo = Path.Combine(_radice.FullName, "crash.log");
            _cartellaA = Directory.CreateDirectory(Path.Combine(_radice.FullName, "A", "LOG & DUMP")).FullName;
            _cartellaB = Directory.CreateDirectory(Path.Combine(_radice.FullName, "B", "LOG & DUMP")).FullName;
            _temporanei = Path.Combine(_radice.FullName, "temp");
            _cartellaCorrente = _cartellaA;
            _archivio = new ArchivioRealtimeOutlook(Path.Combine(_radice.FullName, "dati", ArchivioRealtimeOutlook.NomeFile));
            _registro = new RegistroRealtimeOutlook(Path.Combine(_radice.FullName, "dati", RegistroRealtimeOutlook.NomeFile));
            _bus.Sottoscrivi<VerificaRealtimeOutlookConclusa>(_pubblicati.Enqueue, Consegna.Immediata);
        }

        public void Dispose()
        {
            _outlook.Sblocca();
            _scaricatore?.Dispose();
            _monitor?.Dispose();
            CrashReporter.PercorsoLogSostitutivo = null;
            try { _radice.Delete(recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        private OpzioniScaricatoreRealtimeImc Opzioni => new()
        {
            PrimaVerifica = TimeSpan.FromHours(1),
            Intervallo = TimeSpan.FromHours(1),
            RitardoDopoCambioCartella = TimeSpan.FromMilliseconds(50),
            AttesaMassimaOutlook = TimeSpan.FromSeconds(10),
            CartellaTemporanea = _temporanei,
            TentativiSostituzione = 2,
            AttesaInizialeSostituzioneMs = 20,
            Adesso = () => Adesso,
        };

        private ScaricatoreRealtimeImc Crea(OpzioniScaricatoreRealtimeImc? opzioni = null) =>
            _scaricatore = new ScaricatoreRealtimeImc(() => _cartellaCorrente, _outlook, _archivio, _registro, _bus, opzioni ?? Opzioni);

        private static string Percorso(string cartella) => Path.Combine(cartella, MonitorRealtimeImc.NomeFile);

        private static string Impronta(byte[] dati) => Convert.ToHexString(SHA256.HashData(dati));

        /// <summary>Un PDF diverso a ogni chiamata.</summary>
        private static byte[] Pdf(string servizio = "9951") =>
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

        private string[] FileIn(string cartella) =>
            Directory.EnumerateFiles(cartella).Select(Path.GetFileName).OfType<string>().Order(StringComparer.Ordinal).ToArray();

        // ------------------------------------------------------------------------------------------
        // Versione nuova
        // ------------------------------------------------------------------------------------------

        [Fact]
        public async Task MailNuova_PdfInLogDumpSenzaTemporanei_VersioneRicordataEAnnunciata()
        {
            byte[] pdf = Pdf();
            _outlook.Allegato = MailDelleNove;
            _outlook.Contenuto = pdf;

            var esito = await Crea().VerificaAsync();

            Assert.Equal(StatoVerificaRealtimeOutlook.Scaricato, esito.Stato);
            Assert.True(esito.NuovaVersione);
            Assert.Equal("Nuovo REALTIME IMC AV Milano.pdf scaricato da Outlook (mail del 13/12 09:00).", esito.Messaggio);
            Assert.Equal(pdf, File.ReadAllBytes(Percorso(_cartellaA)));
            Assert.Equal(new[] { MonitorRealtimeImc.NomeFile }, FileIn(_cartellaA));
            Assert.Empty(Directory.EnumerateFiles(_temporanei));

            var ultima = _archivio.Carica().UltimaVersione;
            Assert.NotNull(ultima);
            Assert.True(ultima!.StessoAllegato(MailDelleNove));
            Assert.Equal(Impronta(pdf), ultima.Sha256);
            Assert.Equal(Adesso, ultima.ScaricataIl);

            Assert.Same(esito, Assert.Single(_pubblicati).Esito);
            string registro = File.ReadAllText(_registro.PercorsoFile);
            Assert.Contains("Scaricato", registro);
        }

        [Fact]
        public async Task Outlook_SuUnThreadStaDedicato_ConIParametriDellaRicerca()
        {
            _archivio.AggiornaCartelle([Gruppo], []);
            _outlook.Allegato = MailDelleNove;
            _outlook.Contenuto = Pdf();

            await Crea().VerificaAsync();

            Assert.Equal(ApartmentState.STA, _outlook.Appartamento);
            Assert.NotEqual(Environment.CurrentManagedThreadId, _outlook.IdThread);
            var parametri = _outlook.UltimiParametri!;
            Assert.Equal(MonitorRealtimeImc.NomeFile, parametri.NomeAllegato);
            Assert.Equal(Gruppo, Assert.Single(parametri.CartelleRicordate));
            Assert.Equal(Adesso.AddHours(-72), parametri.NonPrimaDi);
            Assert.Equal(100, parametri.ElementiMassimi);
        }

        // ------------------------------------------------------------------------------------------
        // Gruppi di Microsoft 365: le cartelle fuori dalla casella imparate dalle finestre di Outlook
        // ------------------------------------------------------------------------------------------

        [Fact]
        public async Task CartellaScopertaDallaRicerca_Ricordata_ELaVoltaDopoCercataDiNuovo()
        {
            _outlook.Allegato = MailDelleNove;
            _outlook.Contenuto = Pdf();
            _outlook.Scoperte = [Gruppo];
            var scaricatore = Crea();

            Assert.Equal(StatoVerificaRealtimeOutlook.Scaricato, (await scaricatore.VerificaAsync()).Stato);
            Assert.Equal(Gruppo, Assert.Single(_archivio.Carica().Cartelle));

            _outlook.Scoperte = [];
            await scaricatore.VerificaAsync();
            Assert.Equal(Gruppo, Assert.Single(_outlook.UltimiParametri!.CartelleRicordate));
            Assert.True(_archivio.Carica().UltimaVersione!.StessoAllegato(MailDelleNove)); // la versione non si perde
        }

        [Fact]
        public async Task CartellaRicordataSparita_Dimenticata()
        {
            var altro = new CartellaOutlook("STORE-G", "ENTRY-ALTRO", "Service_Altro");
            _archivio.AggiornaCartelle([Gruppo, altro], []);
            _outlook.Sparite = [Gruppo with { Nome = "nome cambiato" }];

            var esito = await Crea().VerificaAsync();

            Assert.Equal(StatoVerificaRealtimeOutlook.NessunAllegato, esito.Stato);
            Assert.Equal(altro, Assert.Single(_archivio.Carica().Cartelle));
        }

        [Fact]
        public async Task CartelleAperte_SoloQuelleNuove_UnaVoltaFinoAllaVerificaDopo()
        {
            var vuota = new CartellaOutlook("STORE-X", "ENTRY-X", "Condivisa senza Realtime");
            _archivio.AggiornaCartelle([Gruppo], []);
            _outlook.CartelleAperte = [(Gruppo, true), (vuota, false)];
            var scaricatore = Crea();

            // Il gruppo è già ricordato: lo guarda ogni verifica, non l'occhiata. L'altra si guarda una volta sola.
            Assert.False(await scaricatore.GuardaCartelleAperteAsync());
            Assert.False(await scaricatore.GuardaCartelleAperteAsync());
            Assert.Equal(new[] { vuota }, _outlook.Guardate.ToArray());

            // Dopo una verifica completa si riguarda: nel frattempo il Realtime può essere arrivato anche lì.
            await scaricatore.VerificaAsync();
            Assert.False(await scaricatore.GuardaCartelleAperteAsync());
            Assert.Equal(new[] { vuota, vuota }, _outlook.Guardate.ToArray());
            Assert.Equal(Gruppo, Assert.Single(_archivio.Carica().Cartelle));
        }

        [Fact]
        public async Task CartellaApertaConIlRealtime_Ricordata()
        {
            _outlook.CartelleAperte = [(Gruppo, true)];

            Assert.True(await Crea().GuardaCartelleAperteAsync());

            Assert.Equal(Gruppo, Assert.Single(_archivio.Carica().Cartelle));
            Assert.Equal(ApartmentState.STA, _outlook.Appartamento);
        }

        [Fact]
        public async Task Ciclo_SenzaRealtime_UnGruppoAppenaApertoFaPartireSubitoLaVerifica()
        {
            var scaricatore = Crea(Opzioni with
            {
                PrimaVerifica = TimeSpan.FromMilliseconds(20),
                Intervallo = TimeSpan.FromHours(1),
                IntervalloCartelleAperte = TimeSpan.FromMilliseconds(50),
            });
            scaricatore.Avvia();
            Assert.True(await AttendiFinoA(() => _outlook.Ricerche == 1), "la prima verifica non è partita");
            Assert.True(await AttendiFinoA(() => _outlook.Occhiate >= 2), "nessuna occhiata alle cartelle aperte");
            Assert.Equal(1, _outlook.Ricerche);

            // L'utente apre in Outlook il gruppo in cui arriva il Realtime.
            _outlook.Allegato = MailDelleNove;
            _outlook.Contenuto = Pdf();
            _outlook.CartelleAperte = [(Gruppo, true)];

            Assert.True(await AttendiFinoA(() => File.Exists(Percorso(_cartellaA))), "il Realtime del gruppo non è stato scaricato");
            Assert.Equal(2, _outlook.Ricerche);
            Assert.Equal(Gruppo, Assert.Single(_archivio.Carica().Cartelle));

            // Trovato: niente più occhiate fino alla prossima verifica, fra un'ora.
            int occhiate = _outlook.Occhiate;
            await Task.Delay(300);
            Assert.Equal(occhiate, _outlook.Occhiate);
        }

        [Fact]
        public async Task Ciclo_RealtimeTrovato_NessunaOcchiata()
        {
            _outlook.Allegato = MailDelleNove;
            _outlook.Contenuto = Pdf();
            var scaricatore = Crea(Opzioni with
            {
                PrimaVerifica = TimeSpan.FromMilliseconds(20),
                IntervalloCartelleAperte = TimeSpan.FromMilliseconds(20),
            });
            scaricatore.Avvia();

            Assert.True(await AttendiFinoA(() => File.Exists(Percorso(_cartellaA))));
            await Task.Delay(300);
            Assert.Equal(0, _outlook.Occhiate);
        }

        [Fact]
        public async Task NienteDiNuovo_IlRealtimePresenteNonVieneMaiToccato()
        {
            byte[] presente = Pdf();
            File.WriteAllBytes(Percorso(_cartellaA), presente);
            DateTime scritto = File.GetLastWriteTimeUtc(Percorso(_cartellaA));
            var scaricatore = Crea();

            Assert.Equal(StatoVerificaRealtimeOutlook.NessunAllegato, (await scaricatore.VerificaAsync()).Stato);
            _outlook.Forza = StatoRicercaOutlook.OutlookNonDisponibile;
            Assert.Equal(StatoVerificaRealtimeOutlook.OutlookNonDisponibile, (await scaricatore.VerificaAsync()).Stato);

            Assert.Equal(presente, File.ReadAllBytes(Percorso(_cartellaA)));
            Assert.Equal(scritto, File.GetLastWriteTimeUtc(Percorso(_cartellaA)));
        }

        [Fact]
        public async Task AllegatoSparitoPrimaDelSalvataggio_ErroreNonGiaAggiornato()
        {
            _outlook.Allegato = MailDelleNove;
            _outlook.NonSalva = true;

            var esito = await Crea().VerificaAsync();

            Assert.Equal(StatoVerificaRealtimeOutlook.Errore, esito.Stato);
            Assert.Contains("non si è lasciata salvare", esito.Messaggio);
            Assert.False(File.Exists(Percorso(_cartellaA)));
        }

        // ------------------------------------------------------------------------------------------
        // Deduplica
        // ------------------------------------------------------------------------------------------

        [Fact]
        public async Task StessaMail_PdfPresente_NienteScaricamentoNeScrittura()
        {
            _outlook.Allegato = MailDelleNove;
            _outlook.Contenuto = Pdf();
            var scaricatore = Crea();
            await scaricatore.VerificaAsync();
            DateTime scritto = File.GetLastWriteTimeUtc(Percorso(_cartellaA));

            var esito = await scaricatore.VerificaAsync();

            Assert.Equal(StatoVerificaRealtimeOutlook.GiaAggiornato, esito.Stato);
            Assert.True(esito.Riuscita);
            Assert.Equal(1, _outlook.Salvataggi);
            Assert.Equal(scritto, File.GetLastWriteTimeUtc(Percorso(_cartellaA)));
        }

        [Fact]
        public async Task StessaMail_PdfCancellato_RiscaricatoSubito()
        {
            byte[] pdf = Pdf();
            _outlook.Allegato = MailDelleNove;
            _outlook.Contenuto = pdf;
            var scaricatore = Crea();
            await scaricatore.VerificaAsync();

            File.Delete(Percorso(_cartellaA)); // cancellato a mano
            var esito = await scaricatore.VerificaAsync();

            Assert.Equal(StatoVerificaRealtimeOutlook.Scaricato, esito.Stato);
            Assert.Equal(2, _outlook.Salvataggi);
            Assert.Equal(pdf, File.ReadAllBytes(Percorso(_cartellaA)));
        }

        [Fact]
        public async Task MailNuovaConLoStessoPdf_FileNonRiscritto_MailRicordata()
        {
            byte[] pdf = Pdf();
            _outlook.Allegato = MailDelleNove;
            _outlook.Contenuto = pdf;
            var scaricatore = Crea();
            await scaricatore.VerificaAsync();
            DateTime scritto = File.GetLastWriteTimeUtc(Percorso(_cartellaA));

            _outlook.Allegato = MailDelleNoveEMezza;
            var esito = await scaricatore.VerificaAsync();

            Assert.Equal(StatoVerificaRealtimeOutlook.StessoContenuto, esito.Stato);
            Assert.False(esito.NuovaVersione);
            Assert.Equal(scritto, File.GetLastWriteTimeUtc(Percorso(_cartellaA)));
            Assert.True(_archivio.Carica().UltimaVersione!.StessoAllegato(MailDelleNoveEMezza));

            // E la volta dopo non si riscarica più nemmeno quella.
            Assert.Equal(StatoVerificaRealtimeOutlook.GiaAggiornato, (await scaricatore.VerificaAsync()).Stato);
            Assert.Equal(2, _outlook.Salvataggi);
        }

        [Fact]
        public async Task PdfMessoAManoUgualeAllAllegato_NonRiscritto()
        {
            byte[] pdf = Pdf();
            File.WriteAllBytes(Percorso(_cartellaA), pdf);
            DateTime scritto = File.GetLastWriteTimeUtc(Percorso(_cartellaA));
            _outlook.Allegato = MailDelleNove;
            _outlook.Contenuto = pdf;

            var esito = await Crea().VerificaAsync();

            Assert.Equal(StatoVerificaRealtimeOutlook.StessoContenuto, esito.Stato);
            Assert.Equal(scritto, File.GetLastWriteTimeUtc(Percorso(_cartellaA)));
        }

        [Fact]
        public async Task MailNuovaConUnPdfDiverso_Sostituito()
        {
            _outlook.Allegato = MailDelleNove;
            _outlook.Contenuto = Pdf("9951");
            var scaricatore = Crea();
            await scaricatore.VerificaAsync();

            byte[] nuovo = Pdf("9955");
            _outlook.Allegato = MailDelleNoveEMezza;
            _outlook.Contenuto = nuovo;
            var esito = await scaricatore.VerificaAsync();

            Assert.Equal(StatoVerificaRealtimeOutlook.Scaricato, esito.Stato);
            Assert.Equal(nuovo, File.ReadAllBytes(Percorso(_cartellaA)));
            Assert.Equal(new[] { MonitorRealtimeImc.NomeFile }, FileIn(_cartellaA));
        }

        [Fact]
        public async Task MailPiuVecchiaDellUltimaScaricata_Ignorata()
        {
            _outlook.Allegato = MailDelleNoveEMezza;
            _outlook.Contenuto = Pdf("9955");
            var scaricatore = Crea();
            await scaricatore.VerificaAsync();

            // La mail delle 9:30 è stata cancellata: la più recente rimasta è quella delle 9:00.
            _outlook.Allegato = MailDelleNove;
            _outlook.Contenuto = Pdf("9951");
            var esito = await scaricatore.VerificaAsync();

            Assert.Equal(StatoVerificaRealtimeOutlook.GiaAggiornato, esito.Stato);
            Assert.Equal(1, _outlook.Salvataggi);
        }

        [Theory]
        [InlineData("ENTRY-A", 9, 0, 4321, true, DecisioneAllegatoRealtime.GiaScaricato)]
        [InlineData("ENTRY-A", 9, 0, 4321, false, DecisioneAllegatoRealtime.Scarica)]
        [InlineData("ENTRY-A", 9, 0, 9999, true, DecisioneAllegatoRealtime.Scarica)]
        [InlineData("ENTRY-B", 9, 30, 4321, true, DecisioneAllegatoRealtime.Scarica)]
        [InlineData("ENTRY-B", 8, 0, 4321, true, DecisioneAllegatoRealtime.PiuVecchio)]
        [InlineData("ENTRY-B", 8, 0, 4321, false, DecisioneAllegatoRealtime.Scarica)]
        public void Decidi_SoloConIMetadati(string entryId, int ora, int minuti, long dimensione, bool filePresente, DecisioneAllegatoRealtime attesa)
        {
            var ultima = new VersioneRealtimeScaricata("ENTRY-A", new DateTime(2026, 12, 13, 9, 0, 0), 4321, "AB", Adesso);
            var trovato = new AllegatoRealtimeOutlook(entryId, new DateTime(2026, 12, 13, ora, minuti, 0), dimensione);

            Assert.Equal(attesa, DeduplicaRealtimeOutlook.Decidi(trovato, ultima, filePresente));
        }

        [Fact]
        public void Decidi_MaiScaricatoPrima_Scarica()
        {
            Assert.Equal(DecisioneAllegatoRealtime.Scarica, DeduplicaRealtimeOutlook.Decidi(MailDelleNove, null, filePresente: true));
        }

        // ------------------------------------------------------------------------------------------
        // Errori: mai eccezioni, sempre una riga nel registro, si riprova dopo
        // ------------------------------------------------------------------------------------------

        [Fact]
        public async Task OutlookChiuso_NessunaEccezione_RegistratoERiprovatoDopo()
        {
            _outlook.Forza = StatoRicercaOutlook.OutlookNonDisponibile;
            var scaricatore = Crea();

            var esito = await scaricatore.VerificaAsync();

            Assert.Equal(StatoVerificaRealtimeOutlook.OutlookNonDisponibile, esito.Stato);
            Assert.False(esito.Riuscita);
            Assert.Contains("Outlook non è aperto", esito.Messaggio);
            Assert.False(File.Exists(Percorso(_cartellaA)));
            Assert.Contains("OutlookNonDisponibile", File.ReadAllText(_registro.PercorsoFile));
            Assert.False(File.Exists(CrashReporter.PercorsoLogSostitutivo));

            _outlook.Forza = null;
            _outlook.Allegato = MailDelleNove;
            _outlook.Contenuto = Pdf();
            Assert.Equal(StatoVerificaRealtimeOutlook.Scaricato, (await scaricatore.VerificaAsync()).Stato);
        }

        [Fact]
        public async Task SoloIlNuovoOutlookAperto_DettoChiaramente()
        {
            _outlook.Forza = StatoRicercaOutlook.SoloNuovoOutlook;

            var esito = await Crea().VerificaAsync();

            Assert.Equal(StatoVerificaRealtimeOutlook.OutlookNonDisponibile, esito.Stato);
            Assert.Contains("serve Outlook classico aperto", esito.Messaggio);
        }

        /// <summary>
        /// Con Outlook vero, se questo PC ne ha uno: la ricerca reale non deve mai lanciare, qualunque sia lo stato di
        /// Outlook (chiuso, solo il nuovo, classico aperto). Non scrive in LOG &amp; DUMP: salva, se trova l'allegato, solo
        /// nella cartella temporanea del test, e mai avvia Outlook.
        /// </summary>
        [Fact]
        public void OutlookVero_MaiEccezioni_MaiAvviato()
        {
            bool classicoApertoPrima = Process.GetProcessesByName("OUTLOOK").Length > 0;
            string destinazione = Path.Combine(_radice.FullName, "dall-outlook-vero.pdf");
            RicercaOutlook? ricerca = null;
            IReadOnlyList<CartellaOutlook>? aperte = null;
            var parametri = new ParametriRicercaOutlook(MonitorRealtimeImc.NomeFile, DateTime.Now.AddHours(-72), 100)
            {
                // Un identificativo che non porta a nulla: la ricerca deve saltarlo, non fermarsi.
                CartelleRicordate = [new CartellaOutlook("00", "00", "inesistente")],
            };
            var thread = new Thread(() =>
            {
                var sorgente = new SorgenteOutlookRealtimeImc();
                ricerca = sorgente.Cerca(parametri, _ => false, destinazione);
                aperte = sorgente.CercaCartelleAperte(parametri, _ => true);
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            Assert.True(thread.Join(TimeSpan.FromMinutes(2)), "la ricerca in Outlook non è finita");

            Assert.NotNull(ricerca);
            Assert.False(ricerca!.Salvato);
            Assert.NotNull(aperte);
            Assert.False(File.Exists(destinazione));
            if (!classicoApertoPrima)
            {
                Assert.True(ricerca.Stato is StatoRicercaOutlook.OutlookNonDisponibile or StatoRicercaOutlook.SoloNuovoOutlook, ricerca.Stato.ToString());
                Assert.Empty(Process.GetProcessesByName("OUTLOOK"));
            }
        }

        [Fact]
        public async Task NessunaMailConLAllegato_NienteDaFare()
        {
            var esito = await Crea().VerificaAsync();

            Assert.Equal(StatoVerificaRealtimeOutlook.NessunAllegato, esito.Stato);
            Assert.True(esito.Riuscita);
            Assert.StartsWith("Nessuna mail delle ultime 72 ore con REALTIME IMC AV Milano.pdf in Outlook. Se arriva in un gruppo", esito.Messaggio);
        }

        [Fact]
        public async Task AllegatoCheNonEUnPdf_IlRealtimePresenteResta()
        {
            byte[] presente = Pdf();
            File.WriteAllBytes(Percorso(_cartellaA), presente);
            _outlook.Allegato = MailDelleNove;
            _outlook.Contenuto = Encoding.UTF8.GetBytes("<html>accesso negato</html>");

            var esito = await Crea().VerificaAsync();

            Assert.Equal(StatoVerificaRealtimeOutlook.Errore, esito.Stato);
            Assert.Equal(presente, File.ReadAllBytes(Percorso(_cartellaA)));
            Assert.Null(_archivio.Carica().UltimaVersione);
            Assert.Empty(Directory.EnumerateFiles(_temporanei));
        }

        [Fact]
        public async Task PdfApertoInUnAltroProgramma_Errore_NessunTemporaneo_PoiRiesce()
        {
            File.WriteAllBytes(Percorso(_cartellaA), Pdf("9951"));
            byte[] nuovo = Pdf("9955");
            _outlook.Allegato = MailDelleNove;
            _outlook.Contenuto = nuovo;
            var scaricatore = Crea();

            EsitoVerificaRealtimeOutlook esito;
            using (new FileStream(Percorso(_cartellaA), FileMode.Open, FileAccess.Read, FileShare.None))
                esito = await scaricatore.VerificaAsync();

            Assert.Equal(StatoVerificaRealtimeOutlook.Errore, esito.Stato);
            Assert.Contains("è aperto in un altro programma", esito.Messaggio);
            Assert.Equal(new[] { MonitorRealtimeImc.NomeFile }, FileIn(_cartellaA));
            Assert.Null(_archivio.Carica().UltimaVersione);

            Assert.Equal(StatoVerificaRealtimeOutlook.Scaricato, (await scaricatore.VerificaAsync()).Stato);
            Assert.Equal(nuovo, File.ReadAllBytes(Percorso(_cartellaA)));
        }

        [Fact]
        public async Task OutlookCheNonRisponde_NonBlocca_NeApreUnSecondoThread()
        {
            _outlook.Allegato = MailDelleNove;
            _outlook.Contenuto = Pdf();
            _outlook.Blocca();
            var scaricatore = Crea(Opzioni with { AttesaMassimaOutlook = TimeSpan.FromMilliseconds(200) });

            var esito = await scaricatore.VerificaAsync();
            Assert.Equal(StatoVerificaRealtimeOutlook.OutlookNonDisponibile, esito.Stato);
            Assert.Equal("Outlook non risponde: si riprova alla prossima verifica.", esito.Messaggio);

            // Il thread di prima aspetta ancora Outlook: la verifica successiva non ne apre un altro.
            var seconda = await scaricatore.VerificaAsync();
            Assert.Equal(StatoVerificaRealtimeOutlook.OutlookNonDisponibile, seconda.Stato);
            Assert.Equal(1, _outlook.Ricerche);

            // Outlook si sblocca: l'allegato salvato in ritardo non arriva in LOG & DUMP e viene tolto alla verifica dopo.
            _outlook.Sblocca();
            Assert.True(await AttendiFinoA(() => _outlook.Salvataggi == 1));
            await Task.Delay(200); // il thread STA di prima finisce di uscire
            Assert.False(File.Exists(Percorso(_cartellaA)));
            Assert.Equal(StatoVerificaRealtimeOutlook.Scaricato, (await scaricatore.VerificaAsync()).Stato);
            Assert.Empty(Directory.EnumerateFiles(_temporanei));
        }

        // ------------------------------------------------------------------------------------------
        // Una verifica alla volta; sospensione durante lo spostamento di LOG & DUMP
        // ------------------------------------------------------------------------------------------

        [Fact]
        public async Task DueVerificheInsieme_LaSecondaNonParte()
        {
            _outlook.Allegato = MailDelleNove;
            _outlook.Contenuto = Pdf();
            _outlook.Blocca();
            var scaricatore = Crea();

            var prima = scaricatore.VerificaAsync();
            Assert.True(await AttendiFinoA(() => _outlook.Ricerche == 1));

            var seconda = await scaricatore.VerificaAsync();
            Assert.Equal(StatoVerificaRealtimeOutlook.InCorso, seconda.Stato);
            Assert.True(seconda.Riuscita);

            _outlook.Sblocca();
            Assert.Equal(StatoVerificaRealtimeOutlook.Scaricato, (await prima).Stato);
            Assert.Equal(1, _outlook.Ricerche);
        }

        [Fact]
        public async Task DuranteLoSpostamentoDiLogDump_NessunaScrittura_PoiRiprende()
        {
            _outlook.Allegato = MailDelleNove;
            _outlook.Contenuto = Pdf();
            var scaricatore = Crea();

            scaricatore.Sospendi();
            var esito = await scaricatore.VerificaAsync();
            Assert.Equal(StatoVerificaRealtimeOutlook.CartellaLogDumpNonDisponibile, esito.Stato);
            Assert.False(File.Exists(Percorso(_cartellaA)));

            scaricatore.Riprendi();
            Assert.Equal(StatoVerificaRealtimeOutlook.Scaricato, (await scaricatore.VerificaAsync()).Stato);
        }

        [Fact]
        public async Task CartellaSpostata_SiScriveSubitoNellaNuova()
        {
            byte[] pdf = Pdf();
            _outlook.Allegato = MailDelleNove;
            _outlook.Contenuto = pdf;
            var scaricatore = Crea();
            await scaricatore.VerificaAsync();

            _cartellaCorrente = _cartellaB;
            var esito = await scaricatore.VerificaAsync();

            // Nella nuova cartella il PDF non c'è ancora: stessa mail, ma va rimesso al suo posto.
            Assert.Equal(StatoVerificaRealtimeOutlook.Scaricato, esito.Stato);
            Assert.Equal(pdf, File.ReadAllBytes(Percorso(_cartellaB)));
        }

        [Fact]
        public async Task CartellaNonConfigurata_NessunaEccezione()
        {
            _cartellaCorrente = null;
            var esito = await Crea().VerificaAsync();
            Assert.Equal(StatoVerificaRealtimeOutlook.CartellaLogDumpNonDisponibile, esito.Stato);
            Assert.Equal(0, _outlook.Ricerche);
        }

        // ------------------------------------------------------------------------------------------
        // Pianificazione
        // ------------------------------------------------------------------------------------------

        [Fact]
        public async Task Avvia_PrimaVerificaPoiPeriodica_DisposeLaFerma()
        {
            var scaricatore = Crea(Opzioni with { PrimaVerifica = TimeSpan.FromMilliseconds(50), Intervallo = TimeSpan.FromMilliseconds(150) });
            scaricatore.Avvia();
            scaricatore.Avvia(); // idempotente: un solo ciclo

            Assert.True(await AttendiFinoA(() => _outlook.Ricerche >= 3), "le verifiche periodiche non sono partite");
            scaricatore.Dispose();
            await Task.Delay(300); // una verifica già partita può ancora finire
            int dopoLoStop = _outlook.Ricerche;
            await Task.Delay(600);
            Assert.Equal(dopoLoStop, _outlook.Ricerche);
        }

        [Fact]
        public async Task CartellaLogDumpCambiata_VerificaPocoDopo()
        {
            var scaricatore = Crea();
            scaricatore.Avvia();
            await Task.Delay(100);
            Assert.Equal(0, _outlook.Ricerche); // la prima verifica automatica è fra un'ora

            _bus.Pubblica(new CartellaLogDumpCambiata(_cartellaA, _cartellaB));

            Assert.True(await AttendiFinoA(() => _outlook.Ricerche == 1), "lo spostamento di LOG & DUMP non ha fatto partire una verifica");
        }

        // ------------------------------------------------------------------------------------------
        // Con il monitor vero: il PDF scaricato viene letto come uno salvato a mano
        // ------------------------------------------------------------------------------------------

        [Fact]
        public async Task PdfScaricato_LettoDalMonitorConUnSoloEvento()
        {
            var eventi = new ConcurrentQueue<TabulatoRealtimeImcAggiornato>();
            _bus.Sottoscrivi<TabulatoRealtimeImcAggiornato>(eventi.Enqueue, Consegna.Immediata);
            _monitor = new MonitorRealtimeImc(() => _cartellaCorrente, _bus, new StatoRealtimeImc(), new OpzioniMonitorRealtimeImc
            {
                Ritardo = TimeSpan.FromMilliseconds(150),
                Tentativi = 5,
                AttesaTraTentativi = TimeSpan.FromMilliseconds(100),
                ScriviRegistro = false,
            });
            _monitor.Avvia();

            byte[] pdf = Pdf("9958");
            _outlook.Allegato = MailDelleNove;
            _outlook.Contenuto = pdf;
            await Crea().VerificaAsync();

            Assert.True(await AttendiFinoA(() => !eventi.IsEmpty), "il monitor non ha letto il PDF scaricato");
            Assert.Equal(Impronta(pdf), Assert.Single(eventi).Tabulato.Impronta);
            await Task.Delay(TimeSpan.FromSeconds(1));
            Assert.Single(eventi);
        }

        // ------------------------------------------------------------------------------------------
        // Archivio e registro locali
        // ------------------------------------------------------------------------------------------

        [Fact]
        public void Archivio_VersioneECartelle_SiConservanoAVicenda()
        {
            var versione = new VersioneRealtimeScaricata("ENTRY-A", new DateTime(2026, 12, 13, 9, 0, 0), 4321, "ABCDEF", Adesso);
            var altro = new CartellaOutlook("STORE-G", "ENTRY-ALTRO", "Service_Altro");

            Assert.True(_archivio.AggiornaCartelle([Gruppo], []));
            _archivio.SalvaUltimaVersione(versione);
            Assert.False(_archivio.AggiornaCartelle([Gruppo with { Nome = "altro nome" }], [])); // già ricordata: file non riscritto
            Assert.True(_archivio.AggiornaCartelle([altro], [Gruppo]));

            var dati = new ArchivioRealtimeOutlook(_archivio.PercorsoFile).Carica();
            Assert.Equal(altro, Assert.Single(dati.Cartelle));
            Assert.Equal(versione, dati.UltimaVersione);
            Assert.False(File.Exists(_archivio.PercorsoFile + ".tmp"));
        }

        [Fact]
        public void Archivio_DellaVersionePrecedente_SottocartellaIgnorataVersioneTenuta()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_archivio.PercorsoFile)!);
            File.WriteAllText(_archivio.PercorsoFile, """
                {
                  "sottocartellaPostaInArrivo": "Report\\Realtime",
                  "ultimaVersione": { "entryId": "ENTRY-A", "ricevuta": "2026-12-13T09:00:00", "dimensione": 4321,
                                      "sha256": "ABCDEF", "scaricataIl": "2026-12-13T10:00:00" }
                }
                """);

            var dati = _archivio.Carica();

            Assert.Empty(dati.Cartelle);
            Assert.True(dati.UltimaVersione!.StessoAllegato(MailDelleNove));

            _archivio.AggiornaCartelle([Gruppo], []);
            Assert.DoesNotContain("sottocartella", File.ReadAllText(_archivio.PercorsoFile));
        }

        [Theory]
        [InlineData("")]
        [InlineData("{ rotto")]
        [InlineData("[1, 2]")]
        [InlineData("{\"ultimaVersione\": {\"entryId\": \"X\"}}")]
        [InlineData("{\"cartelleGruppi\": [{\"storeId\": \"S\"}, 3, \"x\"]}")]
        public void Archivio_AssenteORovinato_DatiVuoti(string contenuto)
        {
            if (contenuto.Length > 0)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_archivio.PercorsoFile)!);
                File.WriteAllText(_archivio.PercorsoFile, contenuto);
            }

            var dati = _archivio.Carica();

            Assert.Empty(dati.Cartelle);
            Assert.Null(dati.UltimaVersione);
        }


        [Fact]
        public void Registro_RuotatoOltreLaDimensioneMassima()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_registro.PercorsoFile)!);
            File.WriteAllText(_registro.PercorsoFile, new string('x', (int)RegistroRealtimeOutlook.DimensioneMassima + 1));

            _registro.Scrivi(new EsitoVerificaRealtimeOutlook(StatoVerificaRealtimeOutlook.NessunAllegato, "riga\nnuova", Adesso));

            string precedente = Path.Combine(Path.GetDirectoryName(_registro.PercorsoFile)!, RegistroRealtimeOutlook.NomeFilePrecedente);
            Assert.True(File.Exists(precedente));
            Assert.Equal("2026-12-13 10:00:00  NessunAllegato — riga nuova" + Environment.NewLine,
                File.ReadAllText(_registro.PercorsoFile));
        }

        [Theory]
        [InlineData("%PDF-1.7\n...", true)]
        [InlineData("﻿%PDF-1.4", true)]
        [InlineData("<html></html>", false)]
        [InlineData("%PDF", false)]
        [InlineData("", false)]
        public void EPdf_RiconosceLaFirma(string inizio, bool atteso)
        {
            Assert.Equal(atteso, ScaricatoreRealtimeImc.EPdf(Encoding.UTF8.GetBytes(inizio)));
        }

        // ------------------------------------------------------------------------------------------

        /// <summary>
        /// Outlook finto: l'allegato da restituire, o lo stato da forzare; può restare "appeso" a comando. Per i gruppi: le
        /// cartelle da dare come scoperte o sparite in una ricerca, e quelle aperte nelle finestre (con o senza Realtime).
        /// </summary>
        private sealed class OutlookFinto : ISorgenteRealtimeOutlook
        {
            private readonly ManualResetEventSlim _via = new(initialState: true);
            private int _ricerche;
            private int _salvataggi;
            private int _occhiate;

            public volatile AllegatoRealtimeOutlook? Allegato;
            public volatile byte[] Contenuto = [];
            public StatoRicercaOutlook? Forza;
            public volatile bool NonSalva;
            public volatile CartellaOutlook[] Scoperte = [];
            public volatile CartellaOutlook[] Sparite = [];
            public volatile (CartellaOutlook Cartella, bool ConRealtime)[] CartelleAperte = [];
            public ConcurrentQueue<CartellaOutlook> Guardate { get; } = new();

            public int Ricerche => Volatile.Read(ref _ricerche);
            public int Salvataggi => Volatile.Read(ref _salvataggi);
            public int Occhiate => Volatile.Read(ref _occhiate);
            public ApartmentState? Appartamento { get; private set; }
            public int IdThread { get; private set; }
            public ParametriRicercaOutlook? UltimiParametri { get; private set; }

            public void Blocca() => _via.Reset();
            public void Sblocca() => _via.Set();

            public RicercaOutlook Cerca(ParametriRicercaOutlook parametri, Func<AllegatoRealtimeOutlook, bool> daScaricare, string percorsoFile)
            {
                Interlocked.Increment(ref _ricerche);
                Appartamento = Thread.CurrentThread.GetApartmentState();
                IdThread = Environment.CurrentManagedThreadId;
                UltimiParametri = parametri;
                _via.Wait(TimeSpan.FromSeconds(20));

                if (Forza is { } stato) return new RicercaOutlook(stato, Dettaglio: "finto");
                var gruppi = (Scoperte: (IReadOnlyList<CartellaOutlook>)Scoperte, Sparite: (IReadOnlyList<CartellaOutlook>)Sparite);
                if (Allegato is not { } allegato)
                    return new RicercaOutlook(StatoRicercaOutlook.NessunAllegato) { Scoperte = gruppi.Scoperte, Sparite = gruppi.Sparite };
                if (!daScaricare(allegato) || NonSalva)
                    return new RicercaOutlook(StatoRicercaOutlook.Trovato, allegato) { Scoperte = gruppi.Scoperte, Sparite = gruppi.Sparite };

                File.WriteAllBytes(percorsoFile, Contenuto);
                Interlocked.Increment(ref _salvataggi);
                return new RicercaOutlook(StatoRicercaOutlook.Trovato, allegato, Salvato: true) { Scoperte = gruppi.Scoperte, Sparite = gruppi.Sparite };
            }

            public IReadOnlyList<CartellaOutlook> CercaCartelleAperte(ParametriRicercaOutlook parametri, Func<CartellaOutlook, bool> daGuardare)
            {
                Interlocked.Increment(ref _occhiate);
                Appartamento = Thread.CurrentThread.GetApartmentState();
                var trovate = new List<CartellaOutlook>();
                foreach (var (cartella, conRealtime) in CartelleAperte)
                {
                    if (!daGuardare(cartella)) continue;
                    Guardate.Enqueue(cartella);
                    if (conRealtime) trovate.Add(cartella);
                }
                return trovate;
            }
        }
    }
}
