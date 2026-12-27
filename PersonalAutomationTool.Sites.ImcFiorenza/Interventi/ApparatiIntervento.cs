using System;
using System.Collections.Generic;
using System.Linq;
using PersonalAutomationTool.Sites.ImcFiorenza.Componenti;
using PersonalAutomationTool.Sites.ImcFiorenza.Documenti;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Interventi
{
    /// <summary>
    /// Gli apparati sostituiti di un intervento sono gli stessi nella mail, nel foglio di lavoro e nella NC: qui si controlla che siano del treno giusto
    /// e che dicano tutti la stessa cosa. Funzioni pure.
    /// </summary>
    internal static class ApparatiIntervento
    {
        /// <summary>Il primo apparato che non è nel catalogo del treno; null se vanno bene tutti.</summary>
        public static string? FuoriCatalogo(Intervento i, Func<FamigliaTreni, CatalogoComponenti?> cataloghi)
        {
            ArgumentNullException.ThrowIfNull(i);
            var famiglia = Famiglie.Di(i.Tipo);
            return i.Lavori.SelectMany(l => l.Sostituzioni.Select(s => (l.Cabina, Problema: ControlloApparati.Problema(cataloghi, famiglia, s.Apparato, s.PartNumber))))
                .Where(p => p.Problema is not null).Select(p => $"In Cab{p.Cabina} {p.Problema}.").FirstOrDefault();
        }

        /// <summary>
        /// Un documento che, per una correzione fatta a mano, nomina un apparato di un altro treno o diverso da quello dell'intervento, e quindi della
        /// mail; null se vanno bene tutti.
        /// </summary>
        public static string? Discordi(Intervento i, IEnumerable<DocumentoPrevisto> previsti, IReadOnlyDictionary<string, IDocumento> documenti, Func<FamigliaTreni, CatalogoComponenti?> cataloghi)
        {
            foreach (var previsto in previsti)
            {
                if (documenti.GetValueOrDefault(previsto.Pagina)?.Componenti is not { } dove || DocumentiIntervento.Correzioni(i, previsto) is not { Count: > 0 } correzioni) continue;
                var valori = new Dictionary<string, string>(previsto.Dati);
                foreach (var (campo, valore) in correzioni) valori[campo] = valore;
                string rimedio = dove.DaiDati ? "aprilo con «Correggi» e salvalo, riprende gli apparati dai «Dati»" : "aprilo con «Correggi», scegli quello giusto e salvalo";
                if (dove.Problema(valori, cataloghi) is { } problema) return $"{previsto.Nome}, corretto a mano: {problema.Motivo}.{(dove.DaiDati ? $" Per rimediare {rimedio}." : string.Empty)}";
                foreach (var riga in dove.Righe.Where(r => previsto.Dati.ContainsKey(r.Nome)))
                {
                    string Voce(IReadOnlyDictionary<string, string> da) => VoceComponente.Normalizza($"{da.GetValueOrDefault(riga.Nome)} {da.GetValueOrDefault(riga.Pn)}");
                    if (Voce(valori) != Voce(previsto.Dati))
                        return $"{previsto.Nome}, corretto a mano, dice «{valori.GetValueOrDefault(riga.Nome)}» (P/N {valori.GetValueOrDefault(riga.Pn)}), l'intervento «{previsto.Dati[riga.Nome]}» (P/N {previsto.Dati.GetValueOrDefault(riga.Pn)}): {rimedio}.";
                }
            }
            return null;
        }

        /// <summary>
        /// Ciò che si è corretto sugli apparati nella pagina di un documento torna nell'intervento, da cui nascono la mail e gli altri documenti: la stessa
        /// cosa non si scrive due volte, e non può essere diversa. Il resto rimane una correzione di quel documento.
        /// </summary>
        /// <param name="dove">Dove quel documento parla di apparati; null se non ne parla.</param>
        /// <returns>L'intervento aggiornato e le correzioni rimaste.</returns>
        public static (Intervento Intervento, IReadOnlyDictionary<string, string> Correzioni) Riporta(Intervento i, DocumentoPrevisto previsto, ComponentiDocumento? dove,
                                                                                                    IReadOnlyDictionary<string, string> correzioni, Func<FamigliaTreni, CatalogoComponenti?> cataloghi)
        {
            var rimaste = correzioni.ToDictionary(c => c.Key, c => c.Value);
            if (dove is null || Famiglie.Di(i.Tipo) is not { } famiglia) return (i, rimaste);
            foreach (var (riga, (lavoro, posto)) in dove.Righe.Zip(Di(i, previsto)))
            {
                // Senza nome o senza PN non è più un apparato: resta una correzione, e chi compila il documento la vede.
                bool Tolto(string campo) => rimaste.TryGetValue(campo, out var valore) && valore.Trim().Length == 0;
                if (Tolto(riga.Nome) || Tolto(riga.Pn)) continue;

                var suo = lavoro.Sostituzioni[posto];
                string? Prendi(string campo) => rimaste.TryGetValue(campo, out var valore) && valore.Trim().Length > 0 && rimaste.Remove(campo) ? valore.Trim() : null;
                string nome = Prendi(riga.Nome) ?? suo.Apparato, pn = Prendi(riga.Pn) ?? suo.PartNumber;
                if (cataloghi(famiglia)?.Trova(nome, pn, dove.Scrivi) is { } voce) (nome, pn) = (voce.Nome, voce.Pn); // il foglio di lavoro lo scrive in un altro modo
                else if (VoceComponente.Normalizza(nome) == VoceComponente.Normalizza(suo.Apparato)) nome = suo.Apparato;
                var nuovo = suo with
                {
                    Apparato = nome, PartNumber = pn, SerialRimosso = Prendi(riga.SerialRimosso) ?? suo.SerialRimosso, SerialInstallato = Prendi(riga.SerialInstallato) ?? suo.SerialInstallato,
                    Revisione = Prendi(riga.Revisione) ?? suo.Revisione,
                };
                if (riga.PnInstallato is { } installato && rimaste.GetValueOrDefault(installato) == pn) rimaste.Remove(installato);
                i = i.Con(lavoro, l => l with { Sostituzioni = [.. l.Sostituzioni.Select((s, n) => n == posto ? nuovo : s)] });
            }
            return (i, rimaste);
        }

        /// <summary>Gli apparati di cui parla un documento, nell'ordine in cui li scrive.</summary>
        private static IEnumerable<(LavoroCabina Lavoro, int Posto)> Di(Intervento i, DocumentoPrevisto previsto)
        {
            var tutti = i.Lavori.SelectMany(l => l.Sostituzioni.Select((_, n) => (Lavoro: l, Posto: n)));
            return previsto.Pagina == ImcFiorenzaSiteModule.ChiaveNc ? tutti.Where(a => DocumentiIntervento.ChiaveNc(a.Lavoro, a.Posto) == previsto.Chiave)
                : i.PerTreno().Where(t => DocumentiIntervento.ChiaveReport(t[0]) == previsto.Chiave).SelectMany(t => t.SelectMany(l => l.Sostituzioni.Select((_, n) => (l, n))));
        }
    }
}
