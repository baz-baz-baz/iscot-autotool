using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using PersonalAutomationTool.Sites.ImcAvMilano.Core;
using PersonalAutomationTool.Sites.ImcAvMilano.Modules.Database;
using PersonalAutomationTool.Sites.ImcAvMilano.Modules.DestinatariMail;
using Xunit;

namespace PersonalAutomationTool.Tests.Modules.Database
{
    /// <summary>
    /// Rubrica e destinatari predefiniti dalla cartella SharePoint condivisa invece che dall'eseguibile pubblico
    /// (PROJECT_MEMORY.md §6.1-sexagies-quinquies). Cartella condivisa e rubrica locale sono cartelle temporanee: la
    /// cartella vera è toccata solo da <see cref="SharePointVero_SeRaggiungibile_LettoInSolaLettura"/>, in lettura.
    /// Nella collezione condivisa perché imposta <see cref="DestinatariManager.Predefiniti"/>, statico.
    /// </summary>
    [Collection("SharedAppDataState")]
    public sealed class DatiCondivisiSharePointTests : IDisposable
    {
        private static readonly DatiDestinatariPredefiniti Sentinella = new([new DestinatariAzione("E404P", "R2", "sentinella@example.com", "")], []);

        private const string JsonCondiviso = """
            {
              "destinatari": [ { "flotta": "ETR700", "azione": "Chiusura Ticket", "a": "analisi.etr700@example.com", "cc": "turno.imc@example.com" } ],
              "aggiornamenti": []
            }
            """;

        private readonly string _radice;
        private readonly string _condivisa;
        private readonly string _rubricaLocale;
        private readonly string _temporanei;
        private readonly DatiDestinatariPredefiniti? _predefinitiPrecedenti = DestinatariManager.Predefiniti;

        public DatiCondivisiSharePointTests()
        {
            _radice = Path.Combine(Path.GetTempPath(), "PAT_DatiCondivisi_" + Guid.NewGuid().ToString("N"));
            _condivisa = Path.Combine(_radice, "condivisa");
            _rubricaLocale = Path.Combine(_radice, "locale", "modules", "database", "emails.db");
            _temporanei = Path.Combine(_radice, "temporanei");
            Directory.CreateDirectory(_condivisa);
            DestinatariManager.Predefiniti = Sentinella;
        }

        public void Dispose()
        {
            DestinatariManager.Predefiniti = _predefinitiPrecedenti;
            SqliteConnection.ClearAllPools();
            try { Directory.Delete(_radice, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        /// <summary>Segnaposto per "la cartella condivisa del test" (<see langword="null"/> vuol dire: nessuna cartella).</summary>
        private const string CartellaDelTest = "<condivisa del test>";

        private OpzioniDatiCondivisi Opzioni(string? cartella = CartellaDelTest, TimeSpan? attesa = null,
            Action<string, string>? copia = null, Func<string, string>? leggi = null)
        {
            var reali = new OpzioniDatiCondivisi { Cartella = null, RubricaLocale = _rubricaLocale };
            return new OpzioniDatiCondivisi
            {
                Cartella = cartella == CartellaDelTest ? _condivisa : cartella,
                RubricaLocale = _rubricaLocale,
                CartellaTemporanea = _temporanei,
                AttesaMassima = attesa ?? TimeSpan.FromSeconds(30),
                Copia = copia ?? reali.Copia,
                LeggiTesto = leggi ?? reali.LeggiTesto,
            };
        }

        private string RubricaCondivisa => Path.Combine(_condivisa, DatiCondivisiSharePoint.NomeRubrica);
        private string DestinatariCondivisi => Path.Combine(_condivisa, DatiCondivisiSharePoint.NomeDestinatari);

        // ------------------------------------------------------------------------------------------
        // Percorsi
        // ------------------------------------------------------------------------------------------

        [Fact]
        public void Cartella_SottoLaRadiceHitachi_NellaCartellaScelta()
        {
            string radice = Path.Combine(@"C:\Users\tecnico", "Hitachi Group");

            Assert.Equal(Path.Combine(radice, "SSB_SST - Interventi ETR500", "OLD MAGAZZINO ETR500 MILANO"), DatiCondivisiSharePoint.Cartella(radice));
            Assert.Null(DatiCondivisiSharePoint.Cartella(null));
        }

        [Fact]
        public void PercorsoAtteso_AncheSenzaRadice_PuntaDoveCiSarebbe()
        {
            string atteso = DatiCondivisiSharePoint.PercorsoAtteso(@"C:\Users\tecnico", null, "emails.db");

            Assert.Equal(@"C:\Users\tecnico\Hitachi Group\SSB_SST - Interventi ETR500\OLD MAGAZZINO ETR500 MILANO\emails.db", atteso);
        }

        // ------------------------------------------------------------------------------------------
        // Cartella o file mancanti
        // ------------------------------------------------------------------------------------------

        [Fact]
        public async Task SenzaRadiceHitachi_NonToccaNulla()
        {
            var esito = await DatiCondivisiSharePoint.AggiornaAsync(Opzioni(cartella: null));

            Assert.Equal(StatoDatoCondiviso.CartellaNonTrovata, esito.Rubrica);
            Assert.Equal(StatoDatoCondiviso.CartellaNonTrovata, esito.Destinatari);
            Assert.False(File.Exists(_rubricaLocale));
            Assert.Same(Sentinella, DestinatariManager.Predefiniti);
        }

        [Fact]
        public async Task CartellaSenzaFile_FileMancante()
        {
            var esito = await DatiCondivisiSharePoint.AggiornaAsync(Opzioni());

            Assert.Equal(StatoDatoCondiviso.FileMancante, esito.Rubrica);
            Assert.Equal(StatoDatoCondiviso.FileMancante, esito.Destinatari);
            Assert.Same(Sentinella, DestinatariManager.Predefiniti);
        }

        // ------------------------------------------------------------------------------------------
        // Rubrica
        // ------------------------------------------------------------------------------------------

        [Fact]
        public async Task RubricaLocaleAssente_Copiata_LaCondivisaResteIntatta()
        {
            CreaRubrica(RubricaCondivisa, 2, ("Analisi ETR700", "analisi.etr700@example.com"), ("Turno IMC", "turno.imc@example.com"));
            File.WriteAllText(DestinatariCondivisi, JsonCondiviso);
            string impronta = Impronta(RubricaCondivisa);

            var esito = await DatiCondivisiSharePoint.AggiornaAsync(Opzioni());

            Assert.Equal(StatoDatoCondiviso.Copiato, esito.Rubrica);
            var (versione, email) = LeggiRubrica(_rubricaLocale);
            Assert.Equal(2, versione);
            Assert.Equal(new[] { "analisi.etr700@example.com", "turno.imc@example.com" }, email);

            Assert.Equal(impronta, Impronta(RubricaCondivisa));
            Assert.Equal(new[] { DatiCondivisiSharePoint.NomeDestinatari, DatiCondivisiSharePoint.NomeRubrica },
                Directory.GetFiles(_condivisa).Select(Path.GetFileName).Order());
            Assert.Empty(Directory.GetFiles(_temporanei));
        }

        [Fact]
        public async Task RubricaLocaleVecchia_SincronizzataAllaVersioneCondivisa()
        {
            CreaRubrica(RubricaCondivisa, 3, ("Nuovo referente", "nuovo.referente@example.com"));
            CreaRubrica(_rubricaLocale, 2, ("Vecchio referente", "vecchio.referente@example.com"));

            var esito = await DatiCondivisiSharePoint.AggiornaAsync(Opzioni());

            Assert.Equal(StatoDatoCondiviso.Aggiornato, esito.Rubrica);
            var (versione, email) = LeggiRubrica(_rubricaLocale);
            Assert.Equal(3, versione);
            Assert.Equal(new[] { "nuovo.referente@example.com" }, email);
            Assert.Empty(Directory.GetFiles(_temporanei));
        }

        [Fact]
        public async Task RubricaLocaleStessaVersione_LeModificheDelTecnicoRestano()
        {
            CreaRubrica(RubricaCondivisa, 2, ("Analisi ETR700", "analisi.etr700@example.com"));
            CreaRubrica(_rubricaLocale, 2, ("Aggiunto dal tecnico", "aggiunto@example.com"));

            var esito = await DatiCondivisiSharePoint.AggiornaAsync(Opzioni());

            Assert.Equal(StatoDatoCondiviso.GiaAggiornato, esito.Rubrica);
            Assert.Equal(new[] { "aggiunto@example.com" }, LeggiRubrica(_rubricaLocale).Email);
        }

        [Fact]
        public async Task RubricaLocaleVuotaCreataDallaSchermataDatabase_Riempita()
        {
            // La schermata DATABASE crea una rubrica vuota, mai versionata, se manca: alla prima lettura riuscita si riempie.
            CreaRubrica(RubricaCondivisa, 2, ("Analisi ETR700", "analisi.etr700@example.com"));
            CreaRubrica(_rubricaLocale, 0);

            var esito = await DatiCondivisiSharePoint.AggiornaAsync(Opzioni());

            Assert.Equal(StatoDatoCondiviso.Aggiornato, esito.Rubrica);
            Assert.Equal(new[] { "analisi.etr700@example.com" }, LeggiRubrica(_rubricaLocale).Email);
        }

        [Fact]
        public async Task RubricaCondivisaNonSqlite_LaLocaleResta()
        {
            File.WriteAllText(RubricaCondivisa, "non è un database");
            CreaRubrica(_rubricaLocale, 2, ("Locale", "locale@example.com"));

            var esito = await DatiCondivisiSharePoint.AggiornaAsync(Opzioni());

            Assert.Equal(StatoDatoCondiviso.NonValido, esito.Rubrica);
            Assert.Equal(new[] { "locale@example.com" }, LeggiRubrica(_rubricaLocale).Email);
            Assert.Empty(Directory.GetFiles(_temporanei));
        }

        [Fact]
        public async Task ErroreDiLettura_NonRaggiungibile()
        {
            CreaRubrica(RubricaCondivisa, 2, ("Analisi ETR700", "analisi.etr700@example.com"));
            File.WriteAllText(DestinatariCondivisi, JsonCondiviso);

            var esito = await DatiCondivisiSharePoint.AggiornaAsync(Opzioni(
                copia: (_, _) => throw new IOException("Il provider di file nel cloud non è in esecuzione."),
                leggi: _ => throw new UnauthorizedAccessException("Accesso negato.")));

            Assert.Equal(StatoDatoCondiviso.NonRaggiungibile, esito.Rubrica);
            Assert.Equal(StatoDatoCondiviso.NonRaggiungibile, esito.Destinatari);
            Assert.Contains("cloud", esito.Dettaglio);
            Assert.False(File.Exists(_rubricaLocale));
            Assert.Same(Sentinella, DestinatariManager.Predefiniti);
        }

        [Fact]
        public async Task OneDriveLento_SiArrendeEntroIlTempoMassimo()
        {
            CreaRubrica(RubricaCondivisa, 2, ("Analisi ETR700", "analisi.etr700@example.com"));
            File.WriteAllText(DestinatariCondivisi, JsonCondiviso);
            using var sblocca = new ManualResetEventSlim();

            var cronometro = Stopwatch.StartNew();
            var esito = await DatiCondivisiSharePoint.AggiornaAsync(Opzioni(
                attesa: TimeSpan.FromMilliseconds(200),
                copia: (_, _) => { sblocca.Wait(TimeSpan.FromSeconds(10)); throw new IOException("download annullato"); },
                leggi: _ => { sblocca.Wait(TimeSpan.FromSeconds(10)); throw new IOException("download annullato"); }));
            cronometro.Stop();
            sblocca.Set();

            Assert.Equal(StatoDatoCondiviso.NonRaggiungibile, esito.Rubrica);
            Assert.Equal(StatoDatoCondiviso.NonRaggiungibile, esito.Destinatari);
            Assert.True(cronometro.Elapsed < TimeSpan.FromSeconds(5), $"atteso entro il tempo massimo, durata {cronometro.Elapsed}");
            Assert.False(File.Exists(_rubricaLocale));
            Assert.Same(Sentinella, DestinatariManager.Predefiniti);
        }

        [Fact]
        public async Task TemporaneiDiUnAvvioPrecedente_Rimossi()
        {
            Directory.CreateDirectory(_temporanei);
            string residuo = Path.Combine(_temporanei, "emails.db.vecchio.tmp");
            File.WriteAllText(residuo, "copia abbandonata");

            await DatiCondivisiSharePoint.AggiornaAsync(Opzioni());

            Assert.False(File.Exists(residuo));
        }

        // ------------------------------------------------------------------------------------------
        // Destinatari predefiniti
        // ------------------------------------------------------------------------------------------

        [Fact]
        public async Task DestinatariCondivisi_DiventanoIPredefiniti()
        {
            File.WriteAllText(DestinatariCondivisi, JsonCondiviso);

            var esito = await DatiCondivisiSharePoint.AggiornaAsync(Opzioni());

            Assert.Equal(StatoDatoCondiviso.Aggiornato, esito.Destinatari);
            Assert.Equal("analisi.etr700@example.com", DestinatariManager.Predefiniti!.Trova("ETR700", "Chiusura Ticket")!.A);
        }

        [Fact]
        public async Task DestinatariRovinati_PredefinitiInvariati_LaRubricaArrivaLoStesso()
        {
            File.WriteAllText(DestinatariCondivisi, "{ rotto");
            CreaRubrica(RubricaCondivisa, 2, ("Analisi ETR700", "analisi.etr700@example.com"));

            var esito = await DatiCondivisiSharePoint.AggiornaAsync(Opzioni());

            Assert.Equal(StatoDatoCondiviso.NonValido, esito.Destinatari);
            Assert.Same(Sentinella, DestinatariManager.Predefiniti);
            Assert.Equal(StatoDatoCondiviso.Copiato, esito.Rubrica);
        }

        // ------------------------------------------------------------------------------------------
        // Su questo PC e nell'eseguibile
        // ------------------------------------------------------------------------------------------

        /// <summary>
        /// La cartella condivisa vera, se questo PC la sincronizza: i due file devono essere leggibili e validi. Solo
        /// lettura — la rubrica viene copiata nella cartella temporanea del test, mai in quella dell'applicazione.
        /// </summary>
        [Fact]
        public async Task SharePointVero_SeRaggiungibile_LettoInSolaLettura()
        {
            string? cartella = DatiCondivisiSharePoint.Cartella(HitachiPathResolver.ResolveRoot());
            if (cartella is null || !File.Exists(Path.Combine(cartella, DatiCondivisiSharePoint.NomeRubrica))) return;

            var esito = await DatiCondivisiSharePoint.AggiornaAsync(Opzioni(cartella: cartella));

            Assert.Equal(StatoDatoCondiviso.Copiato, esito.Rubrica);
            Assert.Equal(StatoDatoCondiviso.Aggiornato, esito.Destinatari);
            Assert.NotEmpty(LeggiRubrica(_rubricaLocale).Email);
            Assert.NotEmpty(DestinatariManager.Predefiniti!.Destinatari);
        }

        /// <summary>
        /// L'eseguibile si scarica liberamente da GitHub: nel programma compilato non deve esserci nessun indirizzo
        /// email che non sia d'esempio (codice, stringhe, risorse incorporate).
        /// </summary>
        [Fact]
        public void IlProgrammaCompilatoNonContieneIndirizziReali()
        {
            byte[] assembly = File.ReadAllBytes(typeof(DatiCondivisiSharePoint).Assembly.Location);
            string testo = Encoding.Latin1.GetString(assembly) + "\n" + Encoding.Unicode.GetString(assembly) + "\n" + Encoding.Unicode.GetString(assembly, 1, assembly.Length - 1);

            var reali = Regex.Matches(testo, @"[A-Za-z0-9._%+-]+@[A-Za-z0-9-]+(\.[A-Za-z0-9-]+)*\.[A-Za-z]{2,}")
                .Select(m => m.Value)
                .Where(e => !Regex.IsMatch(e, @"@(example\.(com|org)|esempio\.(com|it))$", RegexOptions.IgnoreCase))
                .Distinct()
                .ToList();

            Assert.True(reali.Count == 0, $"indirizzi non d'esempio nel programma: {reali.Count}");
        }

        // ------------------------------------------------------------------------------------------

        private static void CreaRubrica(string percorso, int versione, params (string Nome, string Email)[] righe)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(percorso)!);
            using (var connessione = new SqliteConnection($"Data Source={percorso}"))
            {
                connessione.Open();
                Esegui(connessione, "CREATE TABLE indirizzi_email (id INTEGER PRIMARY KEY AUTOINCREMENT, nome TEXT, email TEXT, categoria TEXT)");
                foreach (var (nome, email) in righe)
                {
                    using var comando = connessione.CreateCommand();
                    comando.CommandText = "INSERT INTO indirizzi_email (nome, email, categoria) VALUES ($nome, $email, 'Test')";
                    comando.Parameters.AddWithValue("$nome", nome);
                    comando.Parameters.AddWithValue("$email", email);
                    comando.ExecuteNonQuery();
                }
                Esegui(connessione, $"PRAGMA user_version = {versione}");
            }
            SqliteConnection.ClearAllPools();
        }

        private static (int Versione, List<string> Email) LeggiRubrica(string percorso)
        {
            using var connessione = new SqliteConnection($"Data Source={percorso};Mode=ReadOnly");
            connessione.Open();
            using var versione = connessione.CreateCommand();
            versione.CommandText = "PRAGMA user_version";
            int v = Convert.ToInt32(versione.ExecuteScalar());

            var email = new List<string>();
            using var lettura = connessione.CreateCommand();
            lettura.CommandText = "SELECT email FROM indirizzi_email ORDER BY email";
            using (var lettore = lettura.ExecuteReader())
            {
                while (lettore.Read()) email.Add(lettore.GetString(0));
            }

            connessione.Close();
            SqliteConnection.ClearAllPools();
            return (v, email);
        }

        private static void Esegui(SqliteConnection connessione, string sql)
        {
            using var comando = connessione.CreateCommand();
            comando.CommandText = sql;
            comando.ExecuteNonQuery();
        }

        private static string Impronta(string percorso) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(percorso)));
    }
}
