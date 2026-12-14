using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text.Json;
using PersonalAutomationTool.Core;
using PersonalAutomationTool.Modules.DestinatariMail;
using Xunit;

namespace PersonalAutomationTool.Tests.Modules.DestinatariMail
{
    /// <summary>
    /// Copre l'aggiornamento dei destinatari "Passaggio di consegne" per E404P (ETR500), ETR700 ed
    /// ETR1000 (Sprint 33, PROJECT_MEMORY.md §6.1-tricies-quinquies). Come per il rename
    /// "ETR1000FH" → "ETR1001FH" (<see cref="DestinatariManagerEtr1001FhTests"/>), un
    /// <c>destinatari.json</c> già in uso su una macchina reale deve ricevere il nuovo valore SOLO se
    /// è ancora quello di default precedente — una personalizzazione fatta a mano dal tecnico su
    /// questa stessa azione non deve essere sovrascritta.
    ///
    /// <para>
    /// Gli indirizzi reali non sono nel codice pubblico (§6.1-sexagies-quater): qui
    /// <see cref="DestinatariManager.Predefiniti"/> è sostituito da indirizzi finti, con la stessa forma dei veri
    /// (nuovi valori solo per E404P, ETR700 ed ETR1000).
    /// </para>
    /// </summary>
    [Collection("SharedAppDataState")]
    public sealed class DestinatariManagerRecipientUpdateTests : IDisposable
    {
        private const string Turno = "turno.imc@example.com";
        private const string AnalisiEtr700 = "analisi.etr700@example.com";
        private const string AnalisiEtr1000 = "analisi.etr1000@example.com";
        private const string VecchioCcAnalisi = "turno.imc@example.com; referente.uno@example.com; referente.tre@example.com; supporto@example.org";
        private const string NuovoCcE404P = "referente.uno@example.com; referente.due@example.com; coordinatore@example.org";
        private const string NuovoCc = "referente.uno@example.com; referente.due@example.com; coordinatore@example.org; referente.quattro@example.com";

        private static readonly DatiDestinatariPredefiniti Finti = new(
            [
                new DestinatariAzione("E404P", "Passaggio di consegne", Turno, NuovoCcE404P),
                new DestinatariAzione("ETR700", "Passaggio di consegne", Turno, NuovoCc),
                new DestinatariAzione("ETR700", "Chiusura Ticket", AnalisiEtr700, VecchioCcAnalisi),
                new DestinatariAzione("ETR1000", "Passaggio di consegne", Turno, NuovoCc),
                new DestinatariAzione("ETR1000IF", "Passaggio di consegne", AnalisiEtr1000, VecchioCcAnalisi),
            ],
            [
                new AggiornamentoDestinatari("E404P", "Passaggio di consegne",
                    "referente.uno@example.com; referente.due@example.com", Turno, Turno, NuovoCcE404P),
                new AggiornamentoDestinatari("ETR700", "Passaggio di consegne", AnalisiEtr700, VecchioCcAnalisi, Turno, NuovoCc),
                new AggiornamentoDestinatari("ETR1000", "Passaggio di consegne", AnalisiEtr1000, VecchioCcAnalisi, Turno, NuovoCc),
            ]);

        private readonly string _configPath;
        private readonly string? _preexistingContent;
        private readonly DatiDestinatariPredefiniti? _predefinitiPrecedenti;

        public DestinatariManagerRecipientUpdateTests()
        {
            AppPaths.Initialize();
            _configPath = AppPaths.DataFile("destinatari.json");

            if (File.Exists(_configPath))
            {
                _preexistingContent = File.ReadAllText(_configPath);
                File.Delete(_configPath);
            }

            _predefinitiPrecedenti = DestinatariManager.Predefiniti;
            DestinatariManager.Predefiniti = Finti;
        }

        public void Dispose()
        {
            DestinatariManager.Predefiniti = _predefinitiPrecedenti;
            try
            {
                if (_preexistingContent != null) File.WriteAllText(_configPath, _preexistingContent);
                else if (File.Exists(_configPath)) File.Delete(_configPath);
            }
            catch { /* pulizia best-effort */ }
        }

        [Theory]
        [InlineData("E404P", Turno, NuovoCcE404P)]
        [InlineData("ETR700", Turno, NuovoCc)]
        [InlineData("ETR1000", Turno, NuovoCc)]
        public void LoadConfig_DefaultConfig_UsaINuoviDestinatariPassaggioDiConsegne(string trainName, string expectedTo, string expectedCc)
        {
            // Nessun file esistente: LoadConfig genera il default, che deve già usare i nuovi valori.
            var config = DestinatariManager.LoadConfig();

            var azione = config.Single(t => t.TrainName == trainName).Actions
                .Single(a => a.ActionName == "Passaggio di consegne");

            Assert.Equal(expectedTo, azione.ToRecipients);
            Assert.Equal(expectedCc, azione.CcRecipients);
        }

        [Fact]
        public void LoadConfig_DefaultConfig_StrutturaDiSempre_DestinatariVuotiSeNonPrevisti()
        {
            var config = DestinatariManager.LoadConfig();

            Assert.Equal(new[] { "E404P", "ETR700", "ETR1000", "ETR1000IF", "ETR1001FH" }, config.Select(t => t.TrainName));
            Assert.Equal(
                new[] { "Passaggio di consegne", "Chiusura Ticket", "Log Dump", "Scadenza 6 Mesi", "Scadenza 12 Mesi", "Scadenza V.I", "Scadenza V.T", "R2" },
                config[0].Actions.Select(a => a.ActionName));
            Assert.Equal(24, config.Sum(t => t.Actions.Count));

            var senzaPredefiniti = config.Single(t => t.TrainName == "ETR1001FH").Actions.Single(a => a.ActionName == "Chiusura Ticket");
            Assert.Equal(string.Empty, senzaPredefiniti.ToRecipients);
            Assert.Equal(string.Empty, senzaPredefiniti.CcRecipients);
        }

        [Fact]
        public void LoadConfig_SenzaDestinatariPredefiniti_StessaStrutturaTuttaVuota()
        {
            DestinatariManager.Predefiniti = DatiDestinatariPredefiniti.Vuoti;

            var config = DestinatariManager.LoadConfig();

            Assert.Equal(24, config.Sum(t => t.Actions.Count));
            Assert.All(config.SelectMany(t => t.Actions), a =>
            {
                Assert.Equal(string.Empty, a.ToRecipients);
                Assert.Equal(string.Empty, a.CcRecipients);
            });
        }

        [Fact]
        public void LoadConfig_PredefinitiNonAncoraArrivati_StrutturaSenzaCreareIlFile()
        {
            // SharePoint non ancora letto (o OneDrive offline) su un'installazione nuova: la struttura serve subito, ma un
            // destinatari.json salvato vuoto resterebbe vuoto per sempre (§6.1-sexagies-quinquies).
            DestinatariManager.Predefiniti = null;

            var config = DestinatariManager.LoadConfig();

            Assert.Equal(24, config.Sum(t => t.Actions.Count));
            Assert.All(config.SelectMany(t => t.Actions), a => Assert.Equal(string.Empty, a.ToRecipients));
            Assert.Equal(string.Empty, DestinatariManager.GetRecipients("ETR700", "Passaggio di consegne")!.ToRecipients);
            Assert.False(File.Exists(_configPath));
        }

        [Fact]
        public void LoadConfig_PredefinitiArrivatiDopo_IlFileNasceCompleto()
        {
            DestinatariManager.Predefiniti = null;
            DestinatariManager.LoadConfig();

            DestinatariManager.Predefiniti = Finti;
            var config = DestinatariManager.LoadConfig();

            Assert.True(File.Exists(_configPath));
            Assert.Equal(Turno, config.Single(t => t.TrainName == "ETR700").Actions.Single(a => a.ActionName == "Passaggio di consegne").ToRecipients);
            Assert.Contains("referente.quattro@example.com", File.ReadAllText(_configPath));
        }

        [Fact]
        public void LoadConfig_FileGiaPresente_PredefinitiNonArrivati_NonToccaNulla()
        {
            // Installazione esistente, SharePoint non raggiungibile: il destinatari.json del tecnico resta com'è.
            const string json = """[ { "TrainName": "ETR700", "Actions": [ { "ActionName": "Passaggio di consegne", "ToRecipients": "tecnico@example.com", "CcRecipients": "" } ] } ]""";
            File.WriteAllText(_configPath, json);
            DestinatariManager.Predefiniti = null;

            var config = DestinatariManager.LoadConfig();

            Assert.Equal("tecnico@example.com", config.Single().Actions.Single().ToRecipients);
            Assert.Equal(json, File.ReadAllText(_configPath));
        }

        [Fact]
        public void LoadConfig_AggiornaAzioneAlValoreVecchio_EPersisteSuDisco()
        {
            // Simula un destinatari.json reale, ancora al valore di default precedente il fix.
            File.WriteAllText(_configPath, $$"""
                [
                  {
                    "TrainName": "ETR700",
                    "Actions": [
                      { "ActionName": "Passaggio di consegne", "ToRecipients": "{{AnalisiEtr700}}", "CcRecipients": "{{VecchioCcAnalisi}}" }
                    ]
                  }
                ]
                """);

            var config = DestinatariManager.LoadConfig();

            var azione = config.Single(t => t.TrainName == "ETR700").Actions.Single();
            Assert.Equal(Turno, azione.ToRecipients);
            Assert.Equal(NuovoCc, azione.CcRecipients);

            // Persistito, non solo in memoria: una lettura successiva deve vedere già il nuovo valore.
            string savedJson = File.ReadAllText(_configPath);
            Assert.Contains("referente.quattro@example.com", savedJson);
            Assert.DoesNotContain(AnalisiEtr700, savedJson);
        }

        [Fact]
        public void ApplyKnownRecipientUpdates_NonTocca_UnaPersonalizzazioneDelTecnico()
        {
            // Il tecnico ha già personalizzato a mano questa azione: il valore non coincide né con
            // il vecchio default né con il nuovo, quindi non deve essere toccato.
            var config = new ObservableCollection<TrainConfig>
            {
                new()
                {
                    TrainName = "ETR700",
                    Actions =
                    [
                        new() { ActionName = "Passaggio di consegne", ToRecipients = "tecnico.custom@example.com", CcRecipients = "" }
                    ]
                }
            };

            bool changed = DestinatariManager.ApplyKnownRecipientUpdates(config);

            Assert.False(changed);
            var azione = config.Single().Actions.Single();
            Assert.Equal("tecnico.custom@example.com", azione.ToRecipients);
            Assert.Equal("", azione.CcRecipients);
        }

        [Fact]
        public void ApplyKnownRecipientUpdates_NonTocca_ETR1000IFEETR1001FH()
        {
            // Il committente ha chiesto l'aggiornamento solo per E404P, ETR700 ed ETR1000: le altre
            // due flotte del report ETR1000 (ETR1000IF, ETR1001FH) devono restare come prima.
            var config = new ObservableCollection<TrainConfig>
            {
                new() { TrainName = "ETR1000IF", Actions = [new() { ActionName = "Passaggio di consegne", ToRecipients = AnalisiEtr1000, CcRecipients = VecchioCcAnalisi }] },
                new() { TrainName = "ETR1001FH", Actions = [new() { ActionName = "Passaggio di consegne", ToRecipients = AnalisiEtr1000, CcRecipients = VecchioCcAnalisi }] }
            };

            bool changed = DestinatariManager.ApplyKnownRecipientUpdates(config);

            Assert.False(changed);
            Assert.All(config, t =>
            {
                var azione = t.Actions.Single();
                Assert.Equal(AnalisiEtr1000, azione.ToRecipients);
                Assert.Equal(VecchioCcAnalisi, azione.CcRecipients);
            });
        }

        [Fact]
        public void ApplyKnownRecipientUpdates_SenzaDestinatariPredefiniti_NonToccaNulla()
        {
            DestinatariManager.Predefiniti = DatiDestinatariPredefiniti.Vuoti;
            var config = new ObservableCollection<TrainConfig>
            {
                new() { TrainName = "ETR700", Actions = [new() { ActionName = "Passaggio di consegne", ToRecipients = AnalisiEtr700, CcRecipients = VecchioCcAnalisi }] }
            };

            Assert.False(DestinatariManager.ApplyKnownRecipientUpdates(config));
            Assert.Equal(AnalisiEtr700, config.Single().Actions.Single().ToRecipients);
        }

        // ------------------------------------------------------------------------------------------
        // Il file destinatari_predefiniti.json
        // ------------------------------------------------------------------------------------------

        [Fact]
        public void Analizza_LeggeDestinatariEAggiornamenti_IgnoraLeVociIncomplete()
        {
            var dati = DatiDestinatariPredefiniti.Analizza("""
                {
                  "destinatari": [
                    { "flotta": "E404P", "azione": "Log Dump", "a": "a@example.com", "cc": "b@example.com" },
                    { "flotta": "E404P", "azione": "R2", "a": "c@example.com" },
                    { "flotta": "", "azione": "Senza flotta", "a": "x@example.com" },
                    "non un oggetto"
                  ],
                  "aggiornamenti": [
                    { "flotta": "ETR700", "azione": "Chiusura Ticket", "vecchioA": "v@example.com", "vecchioCc": "", "nuovoA": "n@example.com", "nuovoCc": "m@example.com" }
                  ]
                }
                """);

            Assert.Equal(2, dati.Destinatari.Count);
            Assert.Equal(new DestinatariAzione("E404P", "Log Dump", "a@example.com", "b@example.com"), dati.Trova("e404p", "LOG DUMP"));
            Assert.Equal(string.Empty, dati.Trova("E404P", "R2")!.Cc);
            Assert.Null(dati.Trova("ETR700", "Log Dump"));
            Assert.Equal(new AggiornamentoDestinatari("ETR700", "Chiusura Ticket", "v@example.com", "", "n@example.com", "m@example.com"),
                Assert.Single(dati.Aggiornamenti));
        }

        [Theory]
        [InlineData("{ rotto")]
        [InlineData("[]")]
        public void Analizza_JsonNonValido_Eccezione(string json)
        {
            Assert.ThrowsAny<JsonException>(() => DatiDestinatariPredefiniti.Analizza(json));
        }

        [Fact]
        public void FileDiEsempio_NelFormatoGiusto_SoloIndirizziFinti()
        {
            string esempio = Path.Combine(CartellaSorgenti(), "destinatari_predefiniti.esempio.json");
            string json = File.ReadAllText(esempio);

            var dati = DatiDestinatariPredefiniti.Analizza(json);

            Assert.NotEmpty(dati.Destinatari);
            Assert.NotEmpty(dati.Aggiornamenti);
            Assert.All(dati.Destinatari.SelectMany(d => (d.A + ";" + d.Cc).Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)),
                indirizzo => Assert.EndsWith("@example.com", indirizzo));
        }

        private static string CartellaSorgenti()
        {
            var cartella = new DirectoryInfo(AppContext.BaseDirectory);
            while (cartella is not null && !File.Exists(Path.Combine(cartella.FullName, "iscot-autotool.sln")))
                cartella = cartella.Parent;
            Assert.NotNull(cartella);
            return Path.Combine(cartella!.FullName, "PersonalAutomationTool", "modules", "destinatari_mail");
        }
    }
}
