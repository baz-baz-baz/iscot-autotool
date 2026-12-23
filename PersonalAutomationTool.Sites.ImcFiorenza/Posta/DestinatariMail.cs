using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using PersonalAutomationTool.Shell.Infrastruttura;
using PersonalAutomationTool.Sites.ImcFiorenza.Condivisi;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Posta
{
    /// <summary>A chi vanno le mail «DDC &amp; Report»: gli stessi per i tre impianti e per tutte le flotte. Mai scritti nel programma.</summary>
    public sealed record DestinatariMail(IReadOnlyList<string> A, IReadOnlyList<string> Cc)
    {
        public static DestinatariMail Nessuno { get; } = new([], []);

        public bool Vuoti => A.Count == 0 && Cc.Count == 0;

        private static readonly JsonSerializerOptions Formato = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

        /// <summary>Indirizzi scritti a mano, uno per riga o separati da «;» o «,», senza doppioni.</summary>
        public static IReadOnlyList<string> Elenco(string testo) =>
            [.. testo.Split([';', ',', '\n', '\r', '\t', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.OrdinalIgnoreCase)];

        /// <summary>Che cosa non va, o null. Senza ripetere gli indirizzi: finisce nel log.</summary>
        public string? Difetto()
        {
            if (A.Count == 0) return "serve almeno un destinatario in A";
            if (A.ToList().FindIndex(i => !FonteRubrica.EIndirizzo(i)) is >= 0 and var a) return $"l'indirizzo {a + 1} in A non è valido";
            return Cc.ToList().FindIndex(i => !FonteRubrica.EIndirizzo(i)) is >= 0 and var cc ? $"l'indirizzo {cc + 1} in CC non è valido" : null;
        }

        /// <summary>Il file condiviso: <c>{ "a": ["…"], "cc": ["…"] }</c>.</summary>
        public byte[] Scrivi() => JsonSerializer.SerializeToUtf8Bytes(new Dictionary<string, IReadOnlyList<string>> { ["a"] = A, ["cc"] = Cc }, Formato);

        /// <exception cref="InvalidDataException">Il contenuto non è un elenco di destinatari valido.</exception>
        public static DestinatariMail Leggi(byte[] contenuto)
        {
            try
            {
                using var flusso = new MemoryStream(contenuto); // da uno stream il BOM si salta da solo
                if (JsonNode.Parse(flusso, new JsonNodeOptions { PropertyNameCaseInsensitive = true }, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip })
                    is not JsonObject radice) throw new InvalidDataException("non è un oggetto JSON");
                IReadOnlyList<string> Voci(string nome) => radice[nome] switch
                {
                    null => [],
                    JsonArray elenco => [.. elenco.Select(v => v?.GetValue<string>().Trim() ?? string.Empty).Where(v => v.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)],
                    var testo => Elenco(testo.GetValue<string>()),
                };
                var destinatari = new DestinatariMail(Voci("a"), Voci("cc"));
                return destinatari.Difetto() is { } difetto ? throw new InvalidDataException(difetto) : destinatari;
            }
            catch (Exception ex) when (ex is JsonException or InvalidOperationException or ArgumentException)
            {
                throw new InvalidDataException("non è un JSON leggibile", ex);
            }
        }
    }

    /// <summary>
    /// I destinatari in uso: quelli del file su SharePoint, se si legge; altrimenti l'ultima copia su questo PC, che si può anche scrivere a
    /// mano finché su SharePoint non c'è nulla. La copia è <c>condivisi\destinatari_fiorenza.json</c>. Thread-safe.
    /// </summary>
    internal sealed class FonteDestinatari
    {
        private readonly string _copia;
        private readonly Action<string, Exception?> _anomalia;
        private volatile DestinatariMail _attuali;

        public FonteDestinatari(string cartellaSito, Action<string, Exception?> anomalia)
        {
            _copia = Path.Combine(cartellaSito, FonteTabella.NomeCartellaSnapshot, NomeFile);
            _anomalia = anomalia ?? throw new ArgumentNullException(nameof(anomalia));
            _attuali = LeggiCopia();
        }

        public static string NomeFile => CartellaCondivisa.NomeDestinatari;

        public DestinatariMail Attuali => _attuali;

        public StatoFonte Stato { get; set; } = StatoFonte.Iniziale;

        public LettoreFileSincronizzato Lettore { get; init; } = new();

        /// <summary>Una versione letta da SharePoint: diventa quella in uso e la copia di riserva.</summary>
        /// <returns>Vero se sono cambiati.</returns>
        /// <exception cref="InvalidDataException">Non valida: restano quelli di prima.</exception>
        public bool Accetta(ContenutoLetto contenuto)
        {
            var nuovi = DestinatariMail.Leggi(contenuto.Byte);
            var prima = _attuali;
            if (nuovi.A.SequenceEqual(prima.A) && nuovi.Cc.SequenceEqual(prima.Cc)) return false;
            _attuali = nuovi;
            try { ScritturaAtomica.Scrivi(_copia, nuovi.Scrivi()); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _anomalia("Destinatari mail: copia locale non scritta", ex); }
            return true;
        }

        /// <summary>Scritti su questo PC. Valgono finché non arriva un file da SharePoint.</summary>
        /// <exception cref="InvalidDataException">Non validi: il messaggio dice perché.</exception>
        /// <exception cref="IOException">Non salvati.</exception>
        /// <exception cref="UnauthorizedAccessException">Non salvati.</exception>
        public void SalvaQui(DestinatariMail destinatari)
        {
            if (destinatari.Difetto() is { } difetto) throw new InvalidDataException(difetto);
            ScritturaAtomica.Scrivi(_copia, destinatari.Scrivi());
            _attuali = destinatari;
        }

        private DestinatariMail LeggiCopia()
        {
            try
            {
                if (File.Exists(_copia)) return DestinatariMail.Leggi(File.ReadAllBytes(_copia));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                _anomalia("Destinatari mail: copia locale illeggibile, si aspetta SharePoint", ex);
            }
            return DestinatariMail.Nessuno;
        }
    }
}
