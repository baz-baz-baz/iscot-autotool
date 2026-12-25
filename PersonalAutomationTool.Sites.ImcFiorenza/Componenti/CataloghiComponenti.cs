using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using PersonalAutomationTool.Shell.Infrastruttura;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Componenti
{
    /// <summary>Da dove viene il catalogo in uso.</summary>
    public enum ProvenienzaCatalogo
    {
        /// <summary>Il catalogo non c'è: nessun file letto, né adesso né prima.</summary>
        Nessuna,

        /// <summary>Quella salvata dall'ultima lettura: il file Excel adesso non si trova, o non si può usare.</summary>
        CopiaLocale,
        SceltoAMano,
        SharePoint,
        Download,
    }

    /// <summary>Il catalogo di una famiglia di treni in un certo istante. Immutabile.</summary>
    /// <param name="Catalogo">Null finché nessun file è stato letto.</param>
    /// <param name="Scelto">Il file Excel scelto a mano; null se si cerca da sé.</param>
    /// <param name="Problema">Perché un file non si è potuto usare; null se va tutto bene.</param>
    public sealed record StatoCatalogo(FamigliaTreni Famiglia, CatalogoComponenti? Catalogo, ProvenienzaCatalogo Provenienza, string? Scelto = null, string? Problema = null);

    /// <summary>Il catalogo di una famiglia, o da dove viene, è cambiato. Sul bus di Fiorenza.</summary>
    public sealed record CatalogoCambiato(StatoCatalogo Stato);

    /// <summary>
    /// I cataloghi degli apparati, uno per famiglia di treni e mai insieme: chi cerca un apparato dice sempre di quale famiglia. Ognuno ha il suo file
    /// Excel, la sua copia locale e il suo stato; un problema con uno non tocca l'altro.
    ///
    /// <para>
    /// Il file si cerca, nell'ordine: quello scelto a mano nelle Impostazioni, la cartella SharePoint del cantiere, la cartella Download. Si legge da una
    /// copia in memoria, senza bloccarlo e senza Excel, e solo se è cambiato (data e dimensione, poi SHA-256). Se nessuno si può usare resta la copia
    /// locale. Nessuna sorveglianza continua: si riguarda all'avvio, tornando sulla finestra e aprendo le pagine che ne hanno bisogno.
    /// </para>
    ///
    /// <para>Thread-safe; ogni lettura del disco è fuori dal thread di chi chiama.</para>
    /// </summary>
    internal sealed class CataloghiComponenti
    {
        private readonly ArchivioCataloghi _archivio;
        private readonly IReadOnlyDictionary<FamigliaTreni, Fonte> _fonti;
        private readonly CancellationTokenSource _arresto = new();

        /// <param name="sharePoint">La cartella SharePoint in cui cercare i file.</param>
        /// <param name="download">La cartella Download; null per non cercarci: i test non leggono mai quella vera.</param>
        public CataloghiComponenti(string cartellaSito, Func<string> sharePoint, Func<string>? download, EventBus bus, Action<string, Exception?> anomalia)
        {
            _archivio = new ArchivioCataloghi(cartellaSito, anomalia);
            _fonti = Famiglie.Tutte.ToDictionary(f => f, f => new Fonte(f, _archivio, sharePoint, download, stato => bus.Pubblica(new CatalogoCambiato(stato)), anomalia));
        }

        /// <summary>La cartella Download dell'utente.</summary>
        public static string CartellaDownload() => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");

        /// <summary>Il catalogo di una famiglia; null se non c'è ancora. Non tocca il disco.</summary>
        public CatalogoComponenti? Di(FamigliaTreni famiglia) => _fonti[famiglia].Stato.Catalogo;

        public StatoCatalogo Stato(FamigliaTreni famiglia) => _fonti[famiglia].Stato;

        /// <summary>Le copie locali, subito: due piccoli file. Il resto arriva con <see cref="AggiornaAsync"/>.</summary>
        public void Carica()
        {
            foreach (var fonte in _fonti.Values) fonte.Carica();
        }

        /// <summary>Riguarda i file Excel e rilegge quelli cambiati. Non lancia.</summary>
        /// <param name="rileggi">Anche quelli che sembrano uguali: l'ha chiesto l'utente.</param>
        public Task AggiornaAsync(bool rileggi = false) => Task.WhenAll(_fonti.Values.Select(f => f.AggiornaAsync(rileggi, _arresto.Token)));

        /// <summary>Usa il file indicato, da adesso in poi. Se non è adatto a quella famiglia non cambia nulla.</summary>
        /// <returns>Perché non si può usare; null se è andata bene.</returns>
        public Task<string?> ScegliAsync(FamigliaTreni famiglia, string percorso) => _fonti[famiglia].ScegliAsync(percorso, _arresto.Token);

        /// <summary>Torna a cercare il file da sé.</summary>
        public Task TogliSceltaAsync(FamigliaTreni famiglia) => _fonti[famiglia].TogliSceltaAsync(_arresto.Token);

        /// <summary>Lasciando il sito: le letture in corso si interrompono e si attendono.</summary>
        public Task FermaAsync()
        {
            _arresto.Cancel();
            return Task.WhenAll(_fonti.Values.Select(f => f.FermaAsync()));
        }

        /// <summary>I nomi che un file può avere: quello di sempre, anche scaricato una seconda volta («521 (1).xls»).</summary>
        internal static Regex Nomi(FamigliaTreni famiglia) => new(
            $@"^(?:ETR\s*)?{(famiglia == FamigliaTreni.Etr421522 ? @"421\s*[-_ ]\s*522" : "521")}(?:\s*\(\d+\))?\.xls$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <summary>Il catalogo di una sola famiglia.</summary>
        private sealed class Fonte(FamigliaTreni famiglia, ArchivioCataloghi archivio, Func<string> sharePoint, Func<string>? download, Action<StatoCatalogo> cambiato, Action<string, Exception?> anomalia)
        {
            private readonly SemaphoreSlim _uno = new(1, 1);
            private readonly LettoreFileSincronizzato _lettore = new();
            private readonly Regex _nomi = Nomi(famiglia);
            private volatile StatoCatalogo _stato = new(famiglia, null, ProvenienzaCatalogo.Nessuna);

            /// <summary>L'ultimo file usato e quelli rifiutati, per percorso: finché sono gli stessi non si riaprono.</summary>
            private Firma? _usato;
            private readonly Dictionary<string, (Firma Firma, string Motivo)> _rifiutati = new(StringComparer.OrdinalIgnoreCase);

            private sealed record Firma(string Percorso, DateTime ModificatoUtc, long Lunghezza);

            public StatoCatalogo Stato => _stato;

            public void Carica()
            {
                var catalogo = archivio.Carica(famiglia);
                _stato = new(famiglia, catalogo, catalogo is null ? ProvenienzaCatalogo.Nessuna : ProvenienzaCatalogo.CopiaLocale, archivio.Scelto(famiglia));
            }

            public Task AggiornaAsync(bool rileggi, CancellationToken arresto) => UnoAllaVoltaAsync(() => CercaAsync(rileggi, arresto), arresto);

            public async Task<string?> ScegliAsync(string percorso, CancellationToken arresto)
            {
                string? motivo = "la lettura non è riuscita";
                await UnoAllaVoltaAsync(async () =>
                {
                    if (Guarda(percorso) is not { } firma)
                    {
                        motivo = "il file non c'è";
                        return;
                    }
                    var (catalogo, perche) = await LeggiAsync(firma, arresto).ConfigureAwait(false);
                    if (catalogo is null)
                    {
                        motivo = perche;
                        return;
                    }
                    archivio.Scegli(famiglia, percorso);
                    Usa(firma, catalogo, ProvenienzaCatalogo.SceltoAMano, problema: null);
                    motivo = null;
                }, arresto).ConfigureAwait(false);
                return motivo;
            }

            public Task TogliSceltaAsync(CancellationToken arresto) => UnoAllaVoltaAsync(() =>
            {
                archivio.Scegli(famiglia, percorso: null);
                return CercaAsync(rileggi: true, arresto);
            }, arresto);

            /// <summary>Attende ciò che è in corso.</summary>
            public async Task FermaAsync()
            {
                await _uno.WaitAsync().ConfigureAwait(false);
                _uno.Release();
            }

            private async Task UnoAllaVoltaAsync(Func<Task> lavoro, CancellationToken arresto)
            {
                try
                {
                    await _uno.WaitAsync(arresto).ConfigureAwait(false);
                    try { await Task.Run(lavoro, arresto).ConfigureAwait(false); }
                    finally { _uno.Release(); }
                }
                catch (OperationCanceledException) when (arresto.IsCancellationRequested)
                {
                    // Il sito si sta chiudendo: resta ciò che c'era.
                }
                catch (Exception ex)
                {
                    anomalia($"IMC Fiorenza: catalogo {famiglia.Nome()} non aggiornato", ex);
                    Mostra(_stato with { Problema = ex.Message });
                }
            }

            private async Task CercaAsync(bool rileggi, CancellationToken arresto)
            {
                string? scelto = archivio.Scelto(famiglia);
                var problemi = new List<string>();
                if (scelto is not null && Guarda(scelto) is null) problemi.Add($"il file scelto non si trova: {scelto}");
                foreach (var (firma, provenienza) in Candidati(scelto))
                {
                    if (!rileggi && firma == _usato && _stato.Catalogo is not null)
                    {
                        Mostra(_stato with { Provenienza = provenienza, Scelto = scelto, Problema = Unisci(problemi) });
                        return;
                    }
                    if (!rileggi && _rifiutati.TryGetValue(firma.Percorso, out var gia) && gia.Firma == firma)
                    {
                        problemi.Add(gia.Motivo);
                        continue;
                    }
                    var (catalogo, motivo) = await LeggiAsync(firma, arresto).ConfigureAwait(false);
                    if (catalogo is not null)
                    {
                        Usa(firma, catalogo, provenienza, Unisci(problemi));
                        return;
                    }
                    problemi.Add(motivo!);
                }
                // Il file non c'è più: ciò che se ne era ricavato resta valido, ma va detto da dove viene.
                _usato = null;
                Mostra(_stato with { Provenienza = _stato.Catalogo is null ? ProvenienzaCatalogo.Nessuna : ProvenienzaCatalogo.CopiaLocale, Scelto = scelto, Problema = Unisci(problemi) });
            }

            private static string? Unisci(List<string> problemi) => problemi.Count == 0 ? null : string.Join("; ", problemi);

            /// <summary>I file da provare, nell'ordine; nella stessa cartella prima il più recente.</summary>
            private IEnumerable<(Firma, ProvenienzaCatalogo)> Candidati(string? scelto)
            {
                if (scelto is not null && Guarda(scelto) is { } suo) yield return (suo, ProvenienzaCatalogo.SceltoAMano);
                foreach (var firma in Dentro(sharePoint)) yield return (firma, ProvenienzaCatalogo.SharePoint);
                if (download is null) yield break;
                foreach (var firma in Dentro(download)) yield return (firma, ProvenienzaCatalogo.Download);
            }

            private Firma[] Dentro(Func<string> cartella)
            {
                try
                {
                    var trovata = new DirectoryInfo(cartella());
                    return trovata.Exists ? [.. trovata.EnumerateFiles("*.xls").Where(f => _nomi.IsMatch(f.Name)).OrderByDescending(f => f.LastWriteTimeUtc).Select(f => new Firma(f.FullName, f.LastWriteTimeUtc, f.Length))] : [];
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
                {
                    return []; // la cartella non si raggiunge adesso: si prova la prossima
                }
            }

            private static Firma? Guarda(string percorso)
            {
                try
                {
                    var file = new FileInfo(percorso);
                    return file.Exists ? new Firma(file.FullName, file.LastWriteTimeUtc, file.Length) : null;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
                {
                    return null;
                }
            }

            /// <returns>Il catalogo, o perché non si può usare.</returns>
            private async Task<(CatalogoComponenti? Catalogo, string? Motivo)> LeggiAsync(Firma firma, CancellationToken arresto)
            {
                string nome = Path.GetFileName(firma.Percorso);
                var esito = await _lettore.LeggiAsync(firma.Percorso, arresto).ConfigureAwait(false);
                arresto.ThrowIfCancellationRequested();
                if (esito.Contenuto is not { } contenuto) return (null, $"«{nome}» non si legge: {EsitoLettura.Descrivi(esito.Motivo ?? MotivoNonLetto.ErroreDiLettura)}"); // passa da solo: si riprova la prossima volta
                if (_stato.Catalogo is { } attuale && attuale.Origine.Impronta == contenuto.Impronta) return (attuale, null);
                try
                {
                    var catalogo = EstrattoreCatalogo.Estrai(CartellaXls.Leggi(contenuto.Byte), famiglia, new OrigineCatalogo(nome, contenuto.Impronta, contenuto.ModificatoUtc, DateTime.Now));
                    return (catalogo, null);
                }
                catch (InvalidDataException ex)
                {
                    string motivo = $"«{nome}» non è adatto al catalogo {famiglia.Nome()}: {ex.Message}";
                    if (_rifiutati.GetValueOrDefault(firma.Percorso).Firma != firma) anomalia($"IMC Fiorenza: {motivo}", ex);
                    _rifiutati[firma.Percorso] = (firma, motivo);
                    return (null, motivo);
                }
            }

            private void Usa(Firma firma, CatalogoComponenti catalogo, ProvenienzaCatalogo provenienza, string? problema)
            {
                bool nuovo = !ReferenceEquals(catalogo, _stato.Catalogo);
                _usato = firma;
                _rifiutati.Remove(firma.Percorso);
                Mostra(new StatoCatalogo(famiglia, catalogo, provenienza, archivio.Scelto(famiglia), problema));
                if (!nuovo) return;
                try { archivio.Salva(catalogo); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    anomalia($"IMC Fiorenza: copia locale del catalogo {famiglia.Nome()} non salvata", ex); // il catalogo in memoria c'è: si riprova al prossimo file
                }
            }

            private void Mostra(StatoCatalogo stato)
            {
                if (stato == _stato) return;
                _stato = stato;
                cambiato(stato);
            }
        }
    }
}
