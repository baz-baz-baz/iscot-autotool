using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using PersonalAutomationTool.Shell.Infrastruttura;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Consegne
{
    /// <summary>Il modulo «Consegna materiale» com'era: per ritrovarlo riaprendo il programma, o riprenderlo dopo averlo azzerato.</summary>
    /// <param name="Id">Sempre lo stesso finché si scrive, si corregge o si riprende la stessa consegna.</param>
    /// <param name="Data">Il giorno a video.</param>
    /// <param name="DataScelta">Il giorno si è scelto a mano; se no è quello in cui si è cominciato a scrivere, e quando non è più oggi va detto.</param>
    /// <param name="Testi">Null se erano quelli predefiniti.</param>
    public sealed record ModuloConsegna(Guid Id, DateTime Quando, TipoConsegna Tipo, string Impianto, DateTime Data, bool DataScelta, TestiConsegna? Testi, IReadOnlyList<MaterialeConsegnato> Materiali, string Note,
                                        IReadOnlyList<string> Allegati)
    {
        /// <summary>Il tipo scelto a mano; null se lo decidono i pezzi delle NC.</summary>
        public TipoConsegna? TipoScelto { get; init; }

        /// <summary>L'impianto è stato scelto a mano, e non viene dai pezzi.</summary>
        public bool ImpiantoScelto { get; init; }
    }

    /// <summary>
    /// Ciò che «Consegna materiale» ricorda su questo PC, in <c>sites\imc_fiorenza\consegna_materiale.json</c>: i testi che il tecnico ha cambiato per sempre,
    /// il formato, la consegna in corso e le ultime. Si scrive solo quando qualcosa cambia; mai su SharePoint. Dal thread UI.
    /// </summary>
    internal sealed class ArchivioConsegna
    {
        public const string NomeFile = "consegna_materiale.json";
        private const string NomeIllegibile = "consegna_materiale.illeggibile.json";

        /// <summary>Quante consegne si possono riprendere.</summary>
        private const int Massime = 5;

        private static readonly JsonSerializerOptions Formati = new()
        {
            WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }, RespectNullableAnnotations = true, RespectRequiredConstructorParameters = true,
        };

        private readonly string _file;
        private readonly Action<string, Exception?> _anomalia;
        private Contenuto _contenuto;

        /// <summary>Il file c'è ma non si è potuto leggere: scriverci sopra perderebbe i testi del tecnico.</summary>
        private bool _bloccato;

        /// <summary>L'ultima scrittura non è riuscita: su disco manca qualcosa che qui c'è.</summary>
        private bool _daScrivere;

        public ArchivioConsegna(string cartellaSito, Action<string, Exception?> anomalia)
        {
            _file = Path.Combine(cartellaSito, NomeFile);
            _anomalia = anomalia ?? throw new ArgumentNullException(nameof(anomalia));
            _contenuto = Leggi();
        }

        /// <summary>I testi da cui parte una consegna: quelli del tecnico, se li ha cambiati, altrimenti quelli del programma.</summary>
        public TestiConsegna Testi(TipoConsegna tipo, string impianto) => Personali(tipo, impianto)?.Testi ?? TestiConsegna.Predefiniti(tipo, impianto);

        public bool Personalizzati(TipoConsegna tipo, string impianto) => Personali(tipo, impianto) is not null;

        /// <summary>Null, o testi uguali a quelli del programma, toglie la personalizzazione.</summary>
        /// <returns>Falso se non si è potuto scrivere: è rimasto tutto com'era.</returns>
        public bool SalvaTesti(TipoConsegna tipo, string impianto, TestiConsegna? testi)
        {
            var altri = _contenuto.Testi.Where(t => t.Tipo != tipo || t.Impianto != impianto);
            return Scrivi(_contenuto with { Testi = testi is null || testi == TestiConsegna.Predefiniti(tipo, impianto) ? [.. altri] : [.. altri, new(tipo, impianto, testi)] });
        }

        public FormatoConsegna Formato => _contenuto.Formato;

        public bool SalvaFormato(FormatoConsegna formato) => formato == Formato || Ricorda(_contenuto with { Formato = formato });

        /// <summary>La consegna che si stava scrivendo quando il cantiere si è chiuso; null se non ce n'era una.</summary>
        public ModuloConsegna? InCorso => _contenuto.InCorso;

        /// <summary>Quelle da riprendere, dall'ultima: azzerate, o lasciate a metà per riprenderne un'altra. Riprendendola una consegna ci resta, com'era; aperta in Outlook è fatta, e se ne va.</summary>
        public IReadOnlyList<ModuloConsegna> Ultime => _contenuto.Ultime;

        /// <summary>Ciò che si ritroverà riaprendo il programma.</summary>
        /// <param name="tenuta">Diventa la prima di <see cref="Ultime"/>, al posto di com'era se c'era già; null se non c'è nulla da tenere.</param>
        /// <param name="inCorso">Quella a video; null se il modulo è vuoto.</param>
        /// <returns>Falso se non si è potuto scrivere: fino alla chiusura del programma si ritrova comunque.</returns>
        public bool Salva(ModuloConsegna? tenuta, ModuloConsegna? inCorso)
        {
            if (tenuta is null && inCorso is null && InCorso is null && !_daScrivere) return true;
            List<ModuloConsegna> ultime = tenuta is null ? [.. Ultime] : [tenuta, .. Ultime.Where(u => u.Id != tenuta.Id)];
            while (ultime.Count > Massime) ultime.RemoveAt(ultime.FindLastIndex(u => u.Id != inCorso?.Id)); // la più vecchia, ma non quella a video
            return Ricorda(_contenuto with { InCorso = inCorso, Ultime = ultime });
        }

        /// <summary>La consegna in corso è in Outlook: non è più né a video né fra quelle da riprendere.</summary>
        public void Fatta(Guid id) => Ricorda(_contenuto with { InCorso = null, Ultime = [.. Ultime.Where(u => u.Id != id)] });

        /// <summary>Se l'ultima volta non ci si era riusciti, si riprova a scrivere.</summary>
        /// <returns>Vero se adesso è tutto su disco.</returns>
        public bool Riprova() => !_daScrivere || Scrivi(_contenuto);

        /// <summary>Una consegna non si perde perché il disco non risponde: vale anche se per ora non si riesce a scriverla.</summary>
        private bool Ricorda(Contenuto nuovo)
        {
            if (Scrivi(nuovo)) return true;
            (_contenuto, _daScrivere) = (nuovo, true);
            return false;
        }

        private TestiPersonali? Personali(TipoConsegna tipo, string impianto) => _contenuto.Testi.FirstOrDefault(t => t.Tipo == tipo && t.Impianto == impianto);

        private bool Scrivi(Contenuto nuovo)
        {
            if (_bloccato) return false;
            try
            {
                ScritturaAtomica.Scrivi(_file, JsonSerializer.SerializeToUtf8Bytes(nuovo, Formati));
                (_contenuto, _daScrivere) = (nuovo, false);
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _anomalia($"Consegna materiale: {NomeFile} non scritto", ex);
                return false;
            }
        }

        private Contenuto Leggi()
        {
            try
            {
                if (!File.Exists(_file)) return new Contenuto();
                byte[] letto = [];
                FileOperationRetry.Execute(() => letto = File.ReadAllBytes(_file), maxAttempts: 4, initialDelayMs: 100); // un antivirus lo tiene per un attimo
                return JsonSerializer.Deserialize<Contenuto>(letto, Formati) ?? new Contenuto();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _bloccato = true;
                _anomalia($"Consegna materiale: {NomeFile} illeggibile, in questa sessione non si salva nulla", ex);
            }
            catch (Exception ex) when (ex is JsonException or NotSupportedException or ArgumentException)
            {
                // Si riparte dai testi del programma, ma quelli del tecnico si possono ancora recuperare a mano.
                _anomalia($"Consegna materiale: {NomeFile} non valido, messo da parte in {NomeIllegibile}", ex);
                try { File.Move(_file, Path.Combine(Path.GetDirectoryName(_file)!, NomeIllegibile), overwrite: true); }
                catch (Exception altra) when (altra is IOException or UnauthorizedAccessException) { _anomalia($"Consegna materiale: {NomeFile} non spostato", altra); }
            }
            return new Contenuto();
        }

        private sealed record TestiPersonali(TipoConsegna Tipo, string Impianto, TestiConsegna Testi);

        private sealed record Contenuto
        {
            public FormatoConsegna Formato { get; init; }
            public IReadOnlyList<TestiPersonali> Testi { get; init; } = [];
            public ModuloConsegna? InCorso { get; init; }
            public IReadOnlyList<ModuloConsegna> Ultime { get; init; } = [];
        }
    }
}
