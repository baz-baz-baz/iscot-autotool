using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using PersonalAutomationTool.Sites.ImcFiorenza.Condivisi;
using PersonalAutomationTool.Sites.ImcFiorenza.Interventi;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Posta
{
    /// <summary>
    /// A chi vanno le mail «Consegna materiale»: un elenco per impianto, separato da quello delle «DDC &amp; Report». Mai scritti nel programma. Il file è
    /// <c>{ "fiorenza": { "a": ["…"], "cc": ["…"] }, "camnago": { … }, "novate": { … } }</c>; un impianto può mancare.
    /// </summary>
    public sealed class DestinatariConsegna : IContenutoFile<DestinatariConsegna>
    {
        private static readonly IReadOnlyDictionary<string, string> Chiavi =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["fiorenza"] = Impianti.Fiorenza, ["camnago"] = Impianti.Camnago, ["novate"] = Impianti.Novate };

        private readonly IReadOnlyDictionary<string, DestinatariMail> _perImpianto;

        /// <param name="perImpianto">Gli impianti senza nessun indirizzo si tolgono: è come non averli scritti.</param>
        public DestinatariConsegna(IReadOnlyDictionary<string, DestinatariMail> perImpianto)
        {
            ArgumentNullException.ThrowIfNull(perImpianto);
            _perImpianto = perImpianto.Where(d => !d.Value.Vuoti).ToDictionary(d => d.Key, d => d.Value);
        }

        public static DestinatariConsegna Nessuno { get; } = new(new Dictionary<string, DestinatariMail>());

        public bool Vuoti => _perImpianto.Count == 0;

        /// <summary>Quelli scritti proprio per l'impianto; vuoti se non ce ne sono.</summary>
        public DestinatariMail Suoi(string impianto) => _perImpianto.GetValueOrDefault(impianto, DestinatariMail.Nessuno);

        /// <summary>Quelli da usare. Novate, finché non ne ha di suoi, usa quelli di IMC Fiorenza: chi compone la mail lo deve sapere.</summary>
        public DestinatariMail Per(string impianto) => DaFiorenza(impianto) ? Suoi(Impianti.Fiorenza) : Suoi(impianto);

        /// <summary>L'impianto non ha destinatari suoi e usa quelli di IMC Fiorenza.</summary>
        public bool DaFiorenza(string impianto) => impianto == Impianti.Novate && Suoi(impianto).Vuoti && !Suoi(Impianti.Fiorenza).Vuoti;

        /// <summary>Gli stessi, con un impianto cambiato; un elenco vuoto lo toglie.</summary>
        public DestinatariConsegna Con(string impianto, DestinatariMail destinatari) => new(new Dictionary<string, DestinatariMail>(_perImpianto) { [impianto] = destinatari });

        public string? Difetto()
        {
            if (Vuoti) return "serve almeno un impianto con i suoi destinatari";
            foreach (string impianto in Impianti.Tutti)
                if (_perImpianto.TryGetValue(impianto, out var destinatari) && destinatari.Difetto() is { } difetto) return $"{impianto}: {difetto}";
            return null;
        }

        public byte[] Scrivi() => JsonSerializer.SerializeToUtf8Bytes(
            Chiavi.Where(c => _perImpianto.ContainsKey(c.Value)).ToDictionary(c => c.Key, c => _perImpianto[c.Value].Voci()), DestinatariMail.Formato);

        /// <exception cref="InvalidDataException">Il contenuto non è un elenco di destinatari per impianto.</exception>
        public static DestinatariConsegna Leggi(byte[] contenuto) => DestinatariMail.DaJson(contenuto, radice =>
        {
            var letti = new Dictionary<string, DestinatariMail>();
            foreach (var (chiave, valore) in radice)
            {
                if (!Chiavi.TryGetValue(chiave.Trim(), out string? impianto)) throw new InvalidDataException($"gli impianti sono {string.Join(", ", Chiavi.Keys)}: ce n'è uno con un altro nome");
                letti[impianto] = valore switch
                {
                    null => DestinatariMail.Nessuno,
                    JsonObject elenchi => DestinatariMail.Da(elenchi),
                    _ => throw new InvalidDataException($"{impianto}: servono gli elenchi «a» e «cc»"),
                };
            }
            var destinatari = new DestinatariConsegna(letti);
            return destinatari.Difetto() is { } difetto ? throw new InvalidDataException(difetto) : destinatari;
        });
    }

    /// <summary>I destinatari delle «Consegna materiale» in uso: quelli di <c>destinatari_fiorenza_consegna_materiale.json</c>.</summary>
    internal sealed class FonteDestinatariConsegna(string cartellaSito, Action<string, Exception?> anomalia)
        : FonteFile<DestinatariConsegna>(cartellaSito, CartellaCondivisa.NomeDestinatariConsegna, "destinatari consegna materiale", anomalia);
}
