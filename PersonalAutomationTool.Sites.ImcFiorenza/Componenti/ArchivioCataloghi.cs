using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using PersonalAutomationTool.Shell.Infrastruttura;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Componenti
{
    /// <summary>
    /// La copia locale dei cataloghi, un file per famiglia in <c>sites\imc_fiorenza\cataloghi\</c>, e i file Excel scelti a mano. Contiene solo nomi e
    /// PN: niente numeri di serie. Resta su questo PC e non va mai nel repository.
    /// </summary>
    internal sealed class ArchivioCataloghi(string cartellaSito, Action<string, Exception?> anomalia)
    {
        private static readonly JsonSerializerOptions Opzioni = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

        private readonly object _lock = new();

        private sealed record VoceSalvata(string Nome, string Pn, string TrainGroup, string SearchKey);

        private sealed record CatalogoSalvato(int Versione, string TrainGroup, string File, string Impronta, DateTime ModificatoUtc, DateTime Letto, IReadOnlyList<string> Avvisi, IReadOnlyList<VoceSalvata> Voci);

        public string Cartella { get; } = Path.Combine(cartellaSito, "cataloghi");

        internal string File(FamigliaTreni famiglia) => Path.Combine(Cartella, $"catalogo_{famiglia.Codice().ToLowerInvariant()}.json");

        private string FileScelti => Path.Combine(Cartella, "cataloghi_config.json");

        /// <summary>La copia locale; null se manca, se è di un'altra versione del programma o se non è della famiglia chiesta.</summary>
        public CatalogoComponenti? Carica(FamigliaTreni famiglia)
        {
            string codice = famiglia.Codice();
            if (Leggi<CatalogoSalvato>(File(famiglia)) is not { Voci.Count: > 0 } salvato || salvato.Versione != EstrattoreCatalogo.Versione) return null;
            if (salvato.TrainGroup != codice || salvato.Voci.Any(v => v.TrainGroup != codice))
            {
                anomalia($"IMC Fiorenza: la copia locale del catalogo {famiglia.Nome()} contiene voci di un altro treno e non si usa", null);
                return null;
            }
            try
            {
                return new CatalogoComponenti(famiglia, salvato.Voci.Select(v => new VoceComponente(v.Nome, v.Pn, famiglia)),
                    new OrigineCatalogo(salvato.File, salvato.Impronta, salvato.ModificatoUtc, salvato.Letto), salvato.Avvisi);
            }
            catch (Exception ex) when (ex is ArgumentException or NullReferenceException)
            {
                anomalia($"IMC Fiorenza: copia locale del catalogo {famiglia.Nome()} non valida", ex);
                return null;
            }
        }

        public void Salva(CatalogoComponenti catalogo)
        {
            string codice = catalogo.Famiglia.Codice();
            var origine = catalogo.Origine;
            Scrivi(File(catalogo.Famiglia), new CatalogoSalvato(EstrattoreCatalogo.Versione, codice, origine.File, origine.Impronta, origine.ModificatoUtc, origine.Letto, catalogo.Avvisi,
                [.. catalogo.Voci.Select(v => new VoceSalvata(v.Nome, v.Pn, codice, v.SearchKey))]));
        }

        /// <summary>Il file Excel scelto a mano per una famiglia; null se si cerca da sé.</summary>
        public string? Scelto(FamigliaTreni famiglia) => Leggi<Dictionary<string, string>>(FileScelti)?.GetValueOrDefault(famiglia.Codice());

        public void Scegli(FamigliaTreni famiglia, string? percorso)
        {
            lock (_lock)
            {
                var scelti = Leggi<Dictionary<string, string>>(FileScelti) ?? [];
                if (percorso is null) scelti.Remove(famiglia.Codice());
                else scelti[famiglia.Codice()] = percorso;
                Scrivi(FileScelti, scelti);
            }
        }

        private T? Leggi<T>(string file) where T : class
        {
            try
            {
                return System.IO.File.Exists(file) ? JsonSerializer.Deserialize<T>(System.IO.File.ReadAllBytes(file), Opzioni) : null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                anomalia($"IMC Fiorenza: «{Path.GetFileName(file)}» non letto", ex);
                return null;
            }
        }

        private void Scrivi<T>(string file, T contenuto)
        {
            Directory.CreateDirectory(Cartella);
            ScritturaAtomica.Scrivi(file, JsonSerializer.SerializeToUtf8Bytes(contenuto, Opzioni));
        }
    }
}
