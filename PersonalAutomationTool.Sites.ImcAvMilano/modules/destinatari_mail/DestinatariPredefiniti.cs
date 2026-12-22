using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace PersonalAutomationTool.Sites.ImcAvMilano.Modules.DestinatariMail
{
    /// <summary>Destinatari predefiniti di un'azione di una flotta.</summary>
    internal sealed record DestinatariAzione(string Flotta, string Azione, string A, string Cc);

    /// <summary>
    /// Un cambio di destinatari chiesto dal committente: si applica a un <c>destinatari.json</c> esistente solo se
    /// l'azione ha ancora il valore vecchio (mai a una personalizzazione fatta a mano).
    /// </summary>
    internal sealed record AggiornamentoDestinatari(string Flotta, string Azione, string VecchioA, string VecchioCc, string NuovoA, string NuovoCc);

    /// <summary>
    /// Destinatari predefiniti e aggiornamenti noti, cioè indirizzi email reali: <b>fuori dal codice e dall'eseguibile
    /// pubblici</b>. Vivono in <c>destinatari_predefiniti.json</c> nella cartella SharePoint condivisa e arrivano al
    /// programma con <see cref="PersonalAutomationTool.Sites.ImcAvMilano.Core.Condivisi.SincronizzazioneSharePoint"/>
    /// (§6.1-sexagies-quinquies di PROJECT_MEMORY.md). Il formato è in <c>destinatari_predefiniti.esempio.json</c>
    /// (indirizzi finti), accanto a questo file.
    /// </summary>
    internal sealed class DatiDestinatariPredefiniti
    {
        public static DatiDestinatariPredefiniti Vuoti { get; } = new([], []);

        public DatiDestinatariPredefiniti(IReadOnlyList<DestinatariAzione> destinatari, IReadOnlyList<AggiornamentoDestinatari> aggiornamenti)
        {
            Destinatari = destinatari ?? throw new ArgumentNullException(nameof(destinatari));
            Aggiornamenti = aggiornamenti ?? throw new ArgumentNullException(nameof(aggiornamenti));
        }

        public IReadOnlyList<DestinatariAzione> Destinatari { get; }
        public IReadOnlyList<AggiornamentoDestinatari> Aggiornamenti { get; }

        /// <summary>I destinatari di <paramref name="azione"/> per <paramref name="flotta"/> (maiuscole indifferenti), se ci sono.</summary>
        public DestinatariAzione? Trova(string flotta, string azione) =>
            Destinatari.FirstOrDefault(d =>
                d.Flotta.Equals(flotta, StringComparison.OrdinalIgnoreCase) &&
                d.Azione.Equals(azione, StringComparison.OrdinalIgnoreCase));

        /// <summary>
        /// Legge il formato di <c>destinatari_predefiniti.json</c>: <c>destinatari</c> (flotta, azione, a, cc) e
        /// <c>aggiornamenti</c> (flotta, azione, vecchioA, vecchioCc, nuovoA, nuovoCc). Le voci senza flotta o azione
        /// sono ignorate; un campo assente vale stringa vuota. Lancia <see cref="JsonException"/> su un JSON non valido.
        /// </summary>
        public static DatiDestinatariPredefiniti Analizza(string json)
        {
            using var documento = JsonDocument.Parse(json);
            var radice = documento.RootElement;
            if (radice.ValueKind != JsonValueKind.Object) throw new JsonException("Il file deve contenere un oggetto JSON.");

            var destinatari = new List<DestinatariAzione>();
            foreach (var voce in Voci(radice, "destinatari"))
            {
                string flotta = Testo(voce, "flotta"), azione = Testo(voce, "azione");
                if (flotta.Length > 0 && azione.Length > 0)
                    destinatari.Add(new DestinatariAzione(flotta, azione, Testo(voce, "a"), Testo(voce, "cc")));
            }

            var aggiornamenti = new List<AggiornamentoDestinatari>();
            foreach (var voce in Voci(radice, "aggiornamenti"))
            {
                string flotta = Testo(voce, "flotta"), azione = Testo(voce, "azione");
                if (flotta.Length > 0 && azione.Length > 0)
                    aggiornamenti.Add(new AggiornamentoDestinatari(flotta, azione,
                        Testo(voce, "vecchioA"), Testo(voce, "vecchioCc"), Testo(voce, "nuovoA"), Testo(voce, "nuovoCc")));
            }

            return new DatiDestinatariPredefiniti(destinatari, aggiornamenti);
        }

        private static IEnumerable<JsonElement> Voci(JsonElement radice, string chiave) =>
            radice.TryGetProperty(chiave, out var elenco) && elenco.ValueKind == JsonValueKind.Array
                ? elenco.EnumerateArray().Where(v => v.ValueKind == JsonValueKind.Object).ToArray()
                : [];

        private static string Testo(JsonElement oggetto, string chiave) =>
            oggetto.TryGetProperty(chiave, out var valore) && valore.ValueKind == JsonValueKind.String
                ? valore.GetString() ?? string.Empty
                : string.Empty;
    }
}
