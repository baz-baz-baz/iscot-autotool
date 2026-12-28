using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Interventi
{
    /// <summary>
    /// Gli ordini di lavoro già nella cartella del treno: il loro nome segue l'avviso scritto nell'intervento, perché nelle mail i due numeri sono
    /// sempre lo stesso. Una scansione aggiunta prima di sapere l'avviso prende il nome giusto appena lo si scrive.
    /// </summary>
    internal static class OrdiniInCartella
    {
        /// <summary>Il nome che deve avere l'ordine di quel lavoro. Senza un avviso intero nell'intervento, tiene il numero che ha già.</summary>
        public static string NomeGiusto(Intervento i, LavoroCabina lavoro)
        {
            string attuale = lavoro.OrdineDiLavoro ?? string.Empty;
            LavoroCabina[] suoi = [.. i.Lavori.Where(l => l.Treno == lavoro.Treno && string.Equals(l.OrdineDiLavoro, attuale, StringComparison.OrdinalIgnoreCase))];
            var letto = OrdineDiLavoro.Leggi(attuale);
            if (letto is not null && (letto.Tipo != i.Tipo || letto.Treno != lavoro.Treno)) letto = null;

            string[] scritti = [.. suoi.SelectMany(l => OrdineDiLavoro.Avvisi(l.Avviso)).Distinct()];
            // Di due avvisi della stessa cabina, quelli che non hanno già il loro ordine fra gli allegati.
            string[] liberi = [.. scritti.Except(i.Allegati.Select(OrdineDiLavoro.Leggi).Where(o => o is not null && o.Treno == lavoro.Treno).Select(o => o!.Avviso))];
            string avviso = letto is { Avviso.Length: > 0 } && OrdineDiLavoro.Avvisi(letto.Avviso) is { Count: > 0 } suoiAvvisi && suoiAvvisi.All(scritti.Contains) ? letto.Avviso
                : liberi.Length > 0 ? OrdineDiLavoro.Unisci(liberi)
                : letto?.Avviso ?? OrdineDiLavoro.Unisci(OrdineDiLavoro.Avvisi(attuale));

            // Un ordine di tutte e due le cabine resta tale anche se l'intervento ne ha una.
            var cabine = suoi.Select(l => l.Cabina).Concat(letto is { CabinaScritta: true } && suoi.All(l => letto.Cabine.Contains(l.Cabina)) ? letto.Cabine : []);
            return NomiFiorenza.Ordine(i.Tipo, lavoro.Treno, cabine, avviso, (suoi.FirstOrDefault() ?? lavoro).Ticket);
        }

        /// <summary>L'intervento ha fra i suoi quel file della cartella di quel treno.</summary>
        internal static bool Ha(Intervento i, string tipo, string treno, string nome) => i.Tipo == tipo && i.Lavori.Any(l => l.Treno == treno)
            && i.Lavori.Where(l => l.Treno == treno).Select(l => l.OrdineDiLavoro).Concat(i.Allegati).Contains(nome, StringComparer.OrdinalIgnoreCase);

        /// <summary>Anche un altro intervento dell'elenco ha fra i suoi quel file della cartella del treno.</summary>
        internal static bool AncheDiUnAltro(Intervento i, string treno, string nome, IReadOnlyList<Intervento> archivio) => archivio.Any(a => a.Id != i.Id && !a.Tolto && Ha(a, i.Tipo, treno, nome));

        /// <summary>
        /// Fino alla 2.0.21 il nome provvisorio non diceva il ticket: due interventi sulla stessa cabina finivano sullo stesso file, che è l'ordine di uno dei due. Quale, lo sa solo
        /// il tecnico, scegliendolo per il suo. Vuoto se non è così, o se hanno davvero lo stesso ordine.
        /// </summary>
        /// <param name="lavoro">Con il file di cui si chiede fra i suoi.</param>
        /// <param name="archivio">Anche gli interventi tolti dall'elenco: il file può essere il loro.</param>
        internal static IReadOnlyList<Intervento> Contesi(Intervento i, LavoroCabina lavoro, IReadOnlyList<Intervento> archivio) =>
            lavoro.OrdineDiLavoro is not { } nome || OrdineDiLavoro.Leggi(nome) is not { Avviso.Length: 0 } || nome.Contains($"SR{lavoro.Ticket}", StringComparison.Ordinal) ? []
            : [.. archivio.Where(a => a.Id != i.Id && Ha(a, i.Tipo, lavoro.Treno, nome)
                && !a.Lavori.Any(l => l.Treno == lavoro.Treno && l.OrdineDiLavoro == nome && (l.Ticket == lavoro.Ticket || NomeGiusto(a, l) == NomeGiusto(i, lavoro))))];

        /// <summary>Che cosa non va nell'ordine di quel lavoro, prima di allegarlo; null se è a posto.</summary>
        /// <param name="archivio">Tutti gli interventi: il file può essere l'ordine di un altro.</param>
        public static string? Problema(Intervento i, LavoroCabina lavoro, IReadOnlyList<Intervento> archivio)
        {
            // In una scadenza avviso e ordine sono gli stessi per le due cabine: si dice di tutte e due.
            string cabina = string.Join(" e ", i.Lavori.Where(l => (l.Treno, l.Avviso, l.OrdineDiLavoro) == (lavoro.Treno, lavoro.Avviso, lavoro.OrdineDiLavoro)).Select(i.Cabina).Order(StringComparer.Ordinal));
            if (Contesi(i, lavoro, archivio) is [var altro, ..])
                return $"«{lavoro.OrdineDiLavoro}» è anche l'OdL di un altro intervento, {FileDocumento.Chi(altro)}: aprilo, poi con il pulsante dell'OdL nei «Dati» scegli quello di {cabina}, anche se è questo";
            if (lavoro.Avviso.Trim().Length == 0) return $"Manca il numero dell'avviso di {cabina}: scrivilo, e l'OdL prende da solo il nome completo";
            if (OrdineDiLavoro.Avvisi(lavoro.Avviso).Count == 0) return $"L'avviso di {cabina} non è di 12 cifre che cominciano per 1000: controllalo, è anche nel nome dell'OdL";
            string giusto = NomeGiusto(i, lavoro);
            if (!string.Equals(giusto, lavoro.OrdineDiLavoro, StringComparison.Ordinal)) return $"L'OdL di {cabina} si chiama ancora «{lavoro.OrdineDiLavoro}» e non «{giusto}»: se è aperto chiudilo, poi riprova";
            return OrdineDiLavoro.Leggi(giusto) is not { Avviso.Length: > 0 } ? $"Il nome dell'OdL di {cabina} non dice di quale avviso è: «{giusto}»" : null;
        }

        /// <summary>
        /// Dà il nome giusto a quelli che non ce l'hanno. Un file che non si può rinominare (di solito è aperto) resta com'è: lo dirà
        /// <see cref="Problema"/>. Tocca il disco: fuori dal thread UI.
        /// </summary>
        /// <param name="archivio">Tutti gli interventi, anche quelli tolti: un file che è anche di un altro si copia, così gli resta.</param>
        /// <param name="messoDaParte">Un file che aveva già il nome giusto adesso ne ha un altro: treno, nome di prima, nome di adesso.</param>
        /// <returns>Le modifiche da riportare nell'intervento; null se non è cambiato nulla.</returns>
        public static Func<Intervento, Intervento>? Rinomina(Intervento i, string work, IReadOnlyList<Intervento> archivio, Action<string, string, string> messoDaParte)
        {
            var fatti = new List<(string Treno, string Da, string A)>();
            foreach (var lavoro in i.Lavori.Where(l => l.OrdineDiLavoro is not null).DistinctBy(l => (l.Treno, l.OrdineDiLavoro)))
            {
                string attuale = lavoro.OrdineDiLavoro!, giusto = NomeGiusto(i, lavoro), cartella = Path.Combine(work, i.CartellaDi(lavoro));
                if (attuale == giusto || i.Allegati.Contains(giusto, StringComparer.OrdinalIgnoreCase) || Contesi(i, lavoro, archivio).Count > 0) continue;
                string da = Path.Combine(cartella, attuale), a = Path.Combine(cartella, giusto);
                try
                {
                    if (File.Exists(da))
                    {
                        if (FileIntervento.MettiOrdine(da, cartella, giusto, diUnAltra: AncheDiUnAltro(i, lavoro.Treno, attuale, archivio)) is { } daParte) messoDaParte(lavoro.Treno, giusto, daParte);
                    }
                    else if (!File.Exists(a)) continue; // già rinominato vale: è successo un attimo fa, o a mano
                    if (File.Exists(a)) fatti.Add((lavoro.Treno, attuale, giusto));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
            return fatti.Count == 0 ? null : attuale => attuale with
            {
                Lavori = [.. attuale.Lavori.Select(l => fatti.FirstOrDefault(f => f.Treno == l.Treno && f.Da == l.OrdineDiLavoro).A is { } nome ? l with { OrdineDiLavoro = nome } : l)],
            };
        }
    }
}
