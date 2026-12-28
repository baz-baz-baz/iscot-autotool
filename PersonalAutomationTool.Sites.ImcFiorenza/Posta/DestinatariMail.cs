using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using PersonalAutomationTool.Sites.ImcFiorenza.Condivisi;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Posta
{
    /// <summary>A chi vanno le mail «DDC &amp; Report»: gli stessi per i tre impianti e per tutte le flotte. Mai scritti nel programma.</summary>
    public sealed record DestinatariMail(IReadOnlyList<string> A, IReadOnlyList<string> Cc) : IContenutoFile<DestinatariMail>
    {
        public static DestinatariMail Nessuno { get; } = new([], []);

        public bool Vuoti => A.Count == 0 && Cc.Count == 0;

        internal static readonly JsonSerializerOptions Formato = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

        private const StringSplitOptions SenzaVuoti = StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries;

        /// <summary>
        /// Indirizzi scritti a mano, uno per riga o separati da «;» o «,», senza doppioni. Copiati da Outlook («Cognome, Nome &lt;indirizzo&gt;», a volte con
        /// «mailto:» davanti) resta l'indirizzo.
        /// </summary>
        public static IReadOnlyList<string> Elenco(string testo) =>
            [.. testo.Split([';', '\n', '\r', '\t'], SenzaVuoti).SelectMany(Indirizzi).Select(SenzaMailto).Distinct(StringComparer.OrdinalIgnoreCase)];

        private static string SenzaMailto(string indirizzo) => indirizzo.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase) ? indirizzo["mailto:".Length..] : indirizzo;

        private static IEnumerable<string> Indirizzi(string voce)
        {
            // I nomi si scartano fino all'ultimo «>»; ciò che segue resta com'è, così un indirizzo scritto male si nota.
            int fine = voce.LastIndexOf('>') + 1;
            string[] conNome = [.. voce[..fine].Split([',', ' ', '<', '>', '"', '(', ')'], SenzaVuoti).Where(p => p.Contains('@')).Select(p => p.Trim('\''))];
            return conNome.Length > 0 ? conNome.Concat(voce[fine..].Split([',', ' '], SenzaVuoti)) : voce.Split([',', ' '], SenzaVuoti);
        }

        /// <summary>Che cosa non va, o null. Senza ripetere gli indirizzi: finisce nel log.</summary>
        public string? Difetto()
        {
            if (A.Count == 0) return "serve almeno un destinatario in A";
            if (A.ToList().FindIndex(i => !FonteRubrica.EIndirizzo(i)) is >= 0 and var a) return $"l'indirizzo {a + 1} in A non è valido";
            return Cc.ToList().FindIndex(i => !FonteRubrica.EIndirizzo(i)) is >= 0 and var cc ? $"l'indirizzo {cc + 1} in CC non è valido" : null;
        }

        /// <summary>Il file condiviso: <c>{ "a": ["…"], "cc": ["…"] }</c>.</summary>
        public byte[] Scrivi() => JsonSerializer.SerializeToUtf8Bytes(Voci(), Formato);

        internal Dictionary<string, IReadOnlyList<string>> Voci() => new() { ["a"] = A, ["cc"] = Cc };

        /// <exception cref="InvalidDataException">Il contenuto non è un elenco di destinatari valido.</exception>
        public static DestinatariMail Leggi(byte[] contenuto) => DaJson(contenuto, radice =>
        {
            var destinatari = Da(radice);
            return destinatari.Difetto() is { } difetto ? throw new InvalidDataException(difetto) : destinatari;
        });

        /// <summary>Un file JSON scritto a mano: commenti, virgole di troppo e maiuscole non contano.</summary>
        internal static T DaJson<T>(byte[] contenuto, Func<JsonObject, T> leggi)
        {
            try
            {
                using var flusso = new MemoryStream(contenuto); // da uno stream il BOM si salta da solo
                return JsonNode.Parse(flusso, new JsonNodeOptions { PropertyNameCaseInsensitive = true }, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip })
                    is JsonObject radice ? leggi(radice) : throw new InvalidDataException("non è un oggetto JSON");
            }
            catch (Exception ex) when (ex is JsonException or InvalidOperationException or ArgumentException)
            {
                throw new InvalidDataException("non è un JSON leggibile", ex);
            }
        }

        /// <summary>I due elenchi di un oggetto JSON, senza controllarli.</summary>
        internal static DestinatariMail Da(JsonObject radice)
        {
            IReadOnlyList<string> Voci(string nome) => radice[nome] switch
            {
                null => [],
                JsonArray elenco => [.. elenco.Select(v => SenzaMailto(v?.GetValue<string>().Trim() ?? string.Empty)).Where(v => v.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)],
                var testo => Elenco(testo.GetValue<string>()),
            };
            return new DestinatariMail(Voci("a"), Voci("cc"));
        }
    }

    /// <summary>I destinatari delle «DDC &amp; Report» in uso: quelli di <c>destinatari_fiorenza.json</c>.</summary>
    internal sealed class FonteDestinatari(string cartellaSito, Action<string, Exception?> anomalia) : FonteFile<DestinatariMail>(cartellaSito, NomeFile, "destinatari mail", anomalia)
    {
        public static string NomeFile => CartellaCondivisa.NomeDestinatari;
    }
}
