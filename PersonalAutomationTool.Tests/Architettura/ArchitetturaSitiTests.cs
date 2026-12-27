using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using PersonalAutomationTool.Composizione;
using PersonalAutomationTool.Shell.Infrastruttura;
using PersonalAutomationTool.Shell.Siti;
using PersonalAutomationTool.Sites.ImcAvMilano;
using PersonalAutomationTool.Sites.ImcFiorenza;
using Xunit;
using CondivisiFiorenza = PersonalAutomationTool.Sites.ImcFiorenza.Condivisi;
using CondivisiMilano = PersonalAutomationTool.Sites.ImcAvMilano.Core.Condivisi;

namespace PersonalAutomationTool.Tests.Architettura
{
    /// <summary>
    /// Le guardie della «zero condivisione» fra i siti (AUDIT_SITI.md §7.9): ciò che il compilatore da solo non impedisce.
    /// Leggono i file del repository e i metadati degli assembly; non avviano nulla.
    ///
    /// <para>
    /// Se una fallisce, la correzione è quasi sempre spostare il codice nel progetto giusto (ARCHITECTURE_SITES.md, «Dove va
    /// un file nuovo»), non aggiungere un'eccezione qui.
    /// </para>
    /// </summary>
    public sealed class ArchitetturaSitiTests
    {
        private const string Shell = "PersonalAutomationTool.Shell";
        private const string Milano = "PersonalAutomationTool.Sites.ImcAvMilano";
        private const string Fiorenza = "PersonalAutomationTool.Sites.ImcFiorenza";
        private const string Eseguibile = "PersonalAutomationTool";

        private static readonly Lazy<string> _radice = new(() =>
        {
            var cartella = new DirectoryInfo(AppContext.BaseDirectory);
            while (cartella is not null && !File.Exists(Path.Combine(cartella.FullName, "iscot-autotool.sln")))
                cartella = cartella.Parent;
            return cartella?.FullName ?? throw new InvalidOperationException("Cartella del repository non trovata.");
        });

        // ------------------------------------------------------------------
        // Progetti
        // ------------------------------------------------------------------

        [Theory]
        [InlineData(Milano)]
        [InlineData(Fiorenza)]
        public void Progetti_UnSitoReferenziaSoloLaShell(string progetto)
        {
            Assert.Equal([Shell], RiferimentiDiProgetto(progetto));
        }

        [Fact]
        public void Progetti_LaShellNonReferenziaNessunProgetto()
        {
            Assert.Empty(RiferimentiDiProgetto(Shell));
        }

        /// <summary>L'avvio leggero si distribuisce come file unico: un progetto o un pacchetto in più gli metterebbe accanto delle DLL.</summary>
        [Fact]
        public void Progetti_LAvvioLeggeroNonReferenziaNulla()
        {
            const string avvio = "PersonalAutomationTool.Avvio";

            Assert.Empty(RiferimentiDiProgetto(avvio));
            Assert.DoesNotContain(XDocument.Load(Path.Combine(_radice.Value, avvio, avvio + ".csproj")).Descendants(), e => e.Name.LocalName == "PackageReference");
        }

        [Fact]
        public void Progetti_LEseguibileComponeShellESiti()
        {
            Assert.Equal([Shell, Milano, Fiorenza], RiferimentiDiProgetto(Eseguibile));
        }

        // ------------------------------------------------------------------
        // Assembly
        // ------------------------------------------------------------------

        public static TheoryData<string, string[]> AssemblyEVietati => new()
        {
            { Milano, [Fiorenza, Eseguibile] },
            { Fiorenza, [Milano, Eseguibile] },
            { Shell, [Milano, Fiorenza, Eseguibile] },
        };

        /// <summary>Dai metadati compilati: nessun tipo di un sito usa un tipo dell'altro, né la shell uno dei siti.</summary>
        [Theory]
        [MemberData(nameof(AssemblyEVietati))]
        public void Assembly_NessunRiferimentoVietato(string assembly, string[] vietati)
        {
            var riferiti = Assembly(assembly).GetReferencedAssemblies().Select(a => a.Name).ToHashSet(StringComparer.Ordinal);

            Assert.Empty(vietati.Where(riferiti.Contains));
        }

        /// <summary>
        /// IMC Fiorenza non configurato non tiene nulla in memoria fra un'attivazione e l'altra (AUDIT_SITI.md §8, Z6): i suoi
        /// campi statici sono soltanto costanti o valori in sola lettura.
        /// </summary>
        [Fact]
        public void Statici_FiorenzaSoloInSolaLettura()
        {
            var modificabili = (
                from tipo in Assembly(Fiorenza).GetTypes()
                where tipo.GetCustomAttribute<CompilerGeneratedAttribute>() is null
                from campo in tipo.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
                where !campo.IsLiteral && !campo.IsInitOnly
                select $"{tipo.FullName}.{campo.Name}").ToList();

            Assert.Empty(modificabili);
        }

        /// <summary>
        /// In IMC Fiorenza lavorano in background due cose, e lasciando il sito si fermano tutte e due: la sincronizzazione dei
        /// dati condivisi, che nasce in un <see cref="IServizioSito"/> di <see cref="ContestoServizi"/>, e la sorveglianza della
        /// cartella di lavoro, che il modulo spegne con <c>CartellaWorkViewModel.FermaAsync</c>. Un watcher o un timer altrove
        /// sopravviverebbe al cambio di cantiere.
        /// </summary>
        [Fact]
        public void CicloDiVita_FiorenzaWatcherETimerSoloDoveSiFermano()
        {
            Type[] vietati =
            [
                typeof(FileSystemWatcher), typeof(System.Threading.Timer), typeof(System.Timers.Timer),
                typeof(System.Windows.Threading.DispatcherTimer), typeof(System.Threading.PeriodicTimer),
                typeof(SorveglianzaCartellaSincronizzata), typeof(SorveglianzaConFirma), typeof(Debouncer),
            ];

            var trovati = (
                from tipo in Assembly(Fiorenza).GetTypes()
                from campo in tipo.GetFields(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic |
                                             BindingFlags.DeclaredOnly)
                where vietati.Any(v => v.IsAssignableFrom(campo.FieldType))
                select $"{tipo.Name}.{campo.Name} ({campo.FieldType.Name})").ToList();

            const string Servizio = nameof(CondivisiFiorenza.SincronizzazioneSharePoint);
            Assert.Equal(
                [$"{Servizio}._ritentativo (Timer)", $"{Servizio}._sorveglianza ({nameof(SorveglianzaCartellaSincronizzata)})",
                 $"{nameof(PersonalAutomationTool.Sites.ImcFiorenza.Lavoro.SorveglianzaWork)}._sorveglianza ({nameof(SorveglianzaCartellaSincronizzata)})"],
                trovati.Order(StringComparer.Ordinal));
        }

        /// <summary>
        /// Oggi i due cantieri leggono dalla stessa cartella SharePoint: a tenerli separati sono i nomi dei file, che non devono
        /// mai coincidere.
        /// </summary>
        [Fact]
        public void DatiCondivisi_NessunFileInComune()
        {
            string[] milano = [CondivisiMilano.CartellaCondivisa.NomeTreni, CondivisiMilano.CartellaCondivisa.NomeRubrica, CondivisiMilano.CartellaCondivisa.NomeDestinatari,
                               CondivisiMilano.CartellaCondivisa.NomeStrumenti];
            string[] fiorenza = [CondivisiFiorenza.CartellaCondivisa.NomeTreni, CondivisiFiorenza.CartellaCondivisa.NomeRubrica, CondivisiFiorenza.CartellaCondivisa.NomeDestinatari, CondivisiFiorenza.CartellaCondivisa.NomeDestinatariConsegna,
                                 CondivisiFiorenza.CartellaCondivisa.NomeStrumenti, CondivisiFiorenza.CartellaCondivisa.NomeComponenti];

            Assert.Empty(milano.Intersect(fiorenza, StringComparer.OrdinalIgnoreCase));
            Assert.All(fiorenza, nome => Assert.Contains("fiorenza", nome, StringComparison.Ordinal));
        }

        [Fact]
        public void Registro_OgniSitoNelSuoAssembly()
        {
            var assemblyDeiSiti = SiteRegistry.Siti
                .Select(s => s.CreaModulo().GetType().Assembly.GetName().Name)
                .ToList();

            Assert.Equal([Milano, Fiorenza], assemblyDeiSiti);
        }

        // ------------------------------------------------------------------
        // Codice
        // ------------------------------------------------------------------

        /// <summary>Milano non sa che esistono altri siti: nessun nome, namespace, tipo o cartella di Fiorenza.</summary>
        [Fact]
        public void Codice_MilanoNonNominaFiorenza()
        {
            AssertNessunTermine(Milano, [(@"(?i)fiorenza", "IMC Fiorenza")]);
        }

        /// <summary>
        /// Fiorenza non usa nulla di Milano: né namespace o tipi, né la sua cartella, né i suoi file. Il nome a video
        /// «IMC AV Milano» resta ammesso nei testi che spiegano all'utente che cosa è separato.
        /// </summary>
        [Fact]
        public void Codice_FiorenzaNonUsaNullaDiMilano()
        {
            AssertNessunTermine(Fiorenza,
            [
                (@"ImcAvMilano", "un namespace o un tipo di Milano"),
                (@"(?i)imc_av_milano", "la cartella di Milano"),
                (@"(?i)train_software|emails\.db|destinatari\.json", "un file di Milano"),
                (@"PercorsiMilano|BusApplicazione|AnomalieMilano", "un servizio di Milano"),
            ]);
        }

        /// <summary>
        /// Il repository è pubblico: nei sorgenti nessun percorso della cartella di un utente vero. Le radici si risolvono sul PC
        /// (<c>Environment.SpecialFolder</c>); negli esempi si scrive <c>C:\Users\tecnico</c> o <c>utente</c>.
        /// </summary>
        [Theory]
        [InlineData(Shell)]
        [InlineData(Milano)]
        [InlineData(Fiorenza)]
        [InlineData(Eseguibile)]
        public void Codice_NessunPercorsoPersonale(string progetto)
        {
            AssertNessunTermine(progetto, [(@"(?i)[a-z]:\\{1,2}Users\\{1,2}(?!(?:tecnico|utente|X|Public)\b)[^\\\s""<>|]+", "la cartella di un utente")]);
        }

        /// <summary>La shell non conosce nessun sito e nessun dominio: niente flotte, treni, cartelle di lavoro o SQL.</summary>
        [Fact]
        public void Codice_ShellSenzaSitiNeDominio()
        {
            AssertNessunTermine(Shell,
            [
                (@"(?i)milano|fiorenza|imc_", "il nome o l'id di un sito"),
                (@"\bETR\s?\d|\bE404P\b|(?i:\b1000\s?I-?F\b)", "una flotta"),
                (@"(?i)\bflott[ae]\b|\btren[oi]\b", "flotte e treni"),
                (@"(?i)scadenze francesi|report interventi|hitachi", "una sezione di lavoro"),
                (@"\bREALTIME\b|LOG (?:&|&amp;) DUMP|VERIFICHE", "una cartella di lavoro"),
                (@"\bSELECT\b|\bINSERT\b|\bUPDATE\s+\w+\s+SET\b", "SQL"),
                (@"(?i)train_software|emails\.db", "un database di un sito"),
            ]);
        }

        /// <summary>
        /// L'eseguibile nomina i siti solo dove li compone: il registro, la migrazione all'avvio e i riferimenti del suo
        /// progetto (controllati da <see cref="Progetti_LEseguibileComponeShellESiti"/>).
        /// </summary>
        [Fact]
        public void Codice_LEseguibileNominaISitiSoloNellaComposizione()
        {
            string[] ammessi =
            [
                Path.Combine("Composizione", "SiteRegistry.cs"), Path.Combine("Composizione", "MigrazioneSiti.cs"),
                Eseguibile + ".csproj",
            ];
            string cartella = Path.Combine(_radice.Value, Eseguibile);

            var fuoriPosto = Violazioni(Eseguibile, [(@"ImcAvMilano|ImcFiorenza|imc_av_milano|imc_fiorenza", "un sito")])
                .Where(v => !ammessi.Any(a => v.StartsWith(a + ":", StringComparison.OrdinalIgnoreCase)))
                .ToList();

            Assert.True(fuoriPosto.Count == 0, "Siti nominati fuori dalla composizione:\n" + string.Join("\n", fuoriPosto));
            Assert.All(ammessi, a => Assert.True(File.Exists(Path.Combine(cartella, a)), a));
        }

        // ------------------------------------------------------------------
        // Strumenti
        // ------------------------------------------------------------------

        private static Assembly Assembly(string nome) => nome switch
        {
            Shell => typeof(ISiteModule).Assembly,
            Milano => typeof(ImcAvMilanoSiteModule).Assembly,
            Fiorenza => typeof(ImcFiorenzaSiteModule).Assembly,
            Eseguibile => typeof(SiteRegistry).Assembly,
            _ => throw new ArgumentOutOfRangeException(nameof(nome)),
        };

        /// <summary>I progetti referenziati da <paramref name="progetto"/>, per nome, in ordine alfabetico.</summary>
        private static IReadOnlyList<string> RiferimentiDiProgetto(string progetto)
        {
            string percorso = Path.Combine(_radice.Value, progetto, progetto + ".csproj");
            return XDocument.Load(percorso).Descendants()
                .Where(e => e.Name.LocalName == "ProjectReference")
                .Select(e => Path.GetFileNameWithoutExtension(((string?)e.Attribute("Include") ?? string.Empty).Replace('\\', '/')))
                .Order(StringComparer.Ordinal)
                .ToList();
        }

        private static void AssertNessunTermine(string progetto, (string Espressione, string Cosa)[] vietati)
        {
            var violazioni = Violazioni(progetto, vietati);
            Assert.True(violazioni.Count == 0, $"{progetto} contiene ciò che non è suo:\n" + string.Join("\n", violazioni));
        }

        /// <summary>
        /// Ogni riga dei sorgenti (<c>.cs</c>, <c>.xaml</c>, <c>.csproj</c>, commenti compresi) di <paramref name="progetto"/>
        /// che contiene un termine vietato, come <c>percorso\relativo:riga: cosa («testo»)</c>.
        /// </summary>
        private static List<string> Violazioni(string progetto, (string Espressione, string Cosa)[] vietati)
        {
            string cartella = Path.Combine(_radice.Value, progetto);
            var espressioni = vietati.Select(v => (Regex: new Regex(v.Espressione, RegexOptions.CultureInvariant), v.Cosa)).ToList();
            var violazioni = new List<string>();

            foreach (string file in Sorgenti(cartella))
            {
                string relativo = Path.GetRelativePath(cartella, file);
                string[] righe = File.ReadAllLines(file);
                for (int i = 0; i < righe.Length; i++)
                {
                    foreach (var (regex, cosa) in espressioni)
                    {
                        if (regex.Match(righe[i]) is { Success: true } trovato)
                            violazioni.Add($"{relativo}:{i + 1}: {cosa} («{trovato.Value}»)");
                    }
                }
            }

            return violazioni;
        }

        private static IEnumerable<string> Sorgenti(string cartella)
        {
            Assert.True(Directory.Exists(cartella), cartella);
            string[] estensioni = [".cs", ".xaml", ".csproj"];
            return Directory.EnumerateFiles(cartella, "*", SearchOption.AllDirectories)
                .Where(f => estensioni.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase))
                .Where(f =>
                {
                    string relativo = Path.GetRelativePath(cartella, f);
                    string primo = relativo.Split(Path.DirectorySeparatorChar)[0];
                    return primo is not ("bin" or "obj");
                });
        }
    }
}
