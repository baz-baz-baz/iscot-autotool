using System;
using System.Collections.Generic;
using System.Linq;

namespace PersonalAutomationTool.Shell.Infrastruttura
{
    /// <summary>Che cosa cambia nella copia locale, e che cosa ci resta di diverso dalla copia condivisa.</summary>
    /// <param name="DaScrivere">Voci da aggiungere o aggiornare, con il valore condiviso.</param>
    /// <param name="DaTogliere">Voci tolte dalla copia condivisa.</param>
    /// <param name="ModificheLocali">Voci in cui la copia locale, dopo la fusione, differisce ancora da quella condivisa.</param>
    public sealed record EsitoFusione<TChiave, TValore>(
        IReadOnlyDictionary<TChiave, TValore> DaScrivere, IReadOnlyList<TChiave> DaTogliere, IReadOnlyList<TChiave> ModificheLocali)
        where TChiave : notnull
    {
        public bool Cambia => DaScrivere.Count > 0 || DaTogliere.Count > 0;
    }

    /// <summary>
    /// Aggiorna una copia locale da una condivisa senza perdere ciò che qualcuno ha modificato a mano nella locale. La
    /// <b>base</b> è l'ultima copia condivisa già applicata: dove la locale è ancora uguale alla base nessuno l'ha toccata, e
    /// vince la condivisa (cancellazioni comprese); dove differisce è una modifica locale, e resta. Funzione pura.
    /// </summary>
    public static class FusioneATreVie
    {
        /// <param name="baseComune">L'ultima copia condivisa applicata; null se non se ne conosce una: ogni differenza vale come modifica locale.</param>
        /// <param name="vinceLaCondivisa">Vero per buttare le modifiche locali: la copia locale diventa quella condivisa.</param>
        public static EsitoFusione<TChiave, TValore> Fondi<TChiave, TValore>(
            IReadOnlyDictionary<TChiave, TValore>? baseComune, IReadOnlyDictionary<TChiave, TValore> locale,
            IReadOnlyDictionary<TChiave, TValore> condivisa, bool vinceLaCondivisa = false)
            where TChiave : notnull
        {
            ArgumentNullException.ThrowIfNull(locale);
            ArgumentNullException.ThrowIfNull(condivisa);

            var uguali = EqualityComparer<TValore>.Default;
            var daScrivere = new Dictionary<TChiave, TValore>();
            var daTogliere = new List<TChiave>();
            var modificheLocali = new List<TChiave>();

            foreach (var (chiave, valore) in condivisa)
            {
                TValore? diBase = default;
                bool inBase = baseComune is not null && baseComune.TryGetValue(chiave, out diBase);
                bool inLocale = locale.TryGetValue(chiave, out var attuale);
                if (inLocale && uguali.Equals(attuale, valore)) continue;

                // In locale: intatta se uguale alla base. Non in locale: nuova se la base non l'aveva, altrimenti tolta a mano.
                bool intatta = inLocale ? inBase && uguali.Equals(attuale, diBase) : !inBase;
                if (vinceLaCondivisa || intatta) daScrivere[chiave] = valore;
                else modificheLocali.Add(chiave);
            }

            foreach (var (chiave, attuale) in locale)
            {
                if (condivisa.ContainsKey(chiave)) continue;
                bool intatta = baseComune is not null && baseComune.TryGetValue(chiave, out var diBase) && uguali.Equals(attuale, diBase);
                if (vinceLaCondivisa || intatta) daTogliere.Add(chiave);
                else modificheLocali.Add(chiave);
            }

            return new EsitoFusione<TChiave, TValore>(daScrivere, daTogliere, modificheLocali);
        }

        /// <summary>
        /// Le voci in chiave univoca, nell'ordine dato. Una chiave ripetuta (un doppione aggiunto a mano) prende un numero in
        /// coda invece di far sparire una delle due voci.
        /// </summary>
        public static Dictionary<string, TVoce> PerChiave<TVoce>(IEnumerable<TVoce> voci, Func<TVoce, string> chiave)
        {
            ArgumentNullException.ThrowIfNull(voci);
            ArgumentNullException.ThrowIfNull(chiave);

            var risultato = new Dictionary<string, TVoce>(StringComparer.OrdinalIgnoreCase);
            foreach (var voce in voci)
            {
                string unica = chiave(voce);
                for (int n = 2; risultato.ContainsKey(unica); n++) unica = $"{chiave(voce)} #{n}";
                risultato[unica] = voce;
            }
            return risultato;
        }
    }
}
