using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using PersonalAutomationTool.Core.RealtimeImc;

namespace PersonalAutomationTool.Modules.Verifiche
{
    /// <summary>
    /// Il confronto fra le verifiche aperte e il tabulato REALTIME IMC (§6.1-quinquagies-octies di
    /// PROJECT_MEMORY.md): dove si trova oggi il treno di ogni verifica, e quali treni con verifiche aperte sono
    /// appena entrati in cantiere. Senza stato e senza WPF: il modulo lo chiama a ogni nuovo tabulato e a ogni
    /// nuova lettura dei file VERIFICHE.
    /// </summary>
    internal static class ConfrontoTabulatoVerifiche
    {
        /// <summary>
        /// Dove si trova il treno di <paramref name="verifica"/>; <see langword="null"/> se il tabulato non è
        /// ancora stato letto (la colonna resta vuota). Il treno si riconosce dalla flotta e dal numero della
        /// colonna TRENO: per ETR1000 è il numero che il modulo ricava dalla loco.
        /// </summary>
        public static PresenzaTreno? PresenzaDi(VerificheModel verifica, TabulatoRealtimeImc? tabulato)
        {
            ArgumentNullException.ThrowIfNull(verifica);
            if (tabulato is null) return null;

            var materiale = MaterialeRotabile.DaVerifica(verifica.FleetIdentifier, verifica.Treno);
            return materiale is null
                ? PresenzaTreno.NonConfrontabile(verifica.Treno)
                : PresenzaTreno.Calcola(tabulato, materiale);
        }

        /// <summary>Assegna a ogni verifica la presenza del suo treno nel tabulato.</summary>
        public static void AssegnaPresenze(IEnumerable<VerificheModel> verifiche, TabulatoRealtimeImc? tabulato)
        {
            foreach (var verifica in verifiche)
                verifica.PresenzaTabulato = PresenzaDi(verifica, tabulato);
        }

        /// <summary>
        /// I treni con verifiche aperte entrati in cantiere fra <paramref name="precedente"/> e
        /// <paramref name="nuovo"/>: righe di ingresso che erano aperte e ora sono chiuse (orario reale scritto o
        /// riga grigia). Solo passaggi visti davvero: una riga già chiusa la prima volta che compare non è un
        /// ingresso appena avvenuto, e un tabulato di un altro giorno non diventa una raffica di avvisi.
        /// </summary>
        public static IReadOnlyList<IngressoTrenoConVerifiche> IngressiDaSegnalare(
            TabulatoRealtimeImc precedente, TabulatoRealtimeImc nuovo, IEnumerable<VerificheModel> verificheAperte)
        {
            ArgumentNullException.ThrowIfNull(precedente);
            ArgumentNullException.ThrowIfNull(nuovo);

            var apertePrima = precedente.Ingressi.Where(r => r.Conclusa != true).Select(ChiaveIngresso).ToHashSet(StringComparer.Ordinal);

            var verifichePerTreno = verificheAperte
                .Select(v => (Verifica: v, Materiale: MaterialeRotabile.DaVerifica(v.FleetIdentifier, v.Treno)))
                .Where(x => x.Materiale is not null)
                .GroupBy(x => x.Materiale!)
                .ToDictionary(g => g.Key, g => g.Select(x => x.Verifica).ToList());

            var ingressi = new List<IngressoTrenoConVerifiche>();
            foreach (var riga in nuovo.Ingressi)
            {
                if (riga.Materiale is null || riga.Conclusa != true) continue;
                if (!apertePrima.Contains(ChiaveIngresso(riga))) continue;
                if (!verifichePerTreno.TryGetValue(riga.Materiale, out var verifiche)) continue;

                ingressi.Add(new IngressoTrenoConVerifiche(
                    riga.NomeTreno ?? riga.Materiale.Nome, riga.IngressoReale, riga.Binario, verifiche.Count,
                    string.Create(CultureInfo.InvariantCulture, $"{nuovo.UltimaModificaFile:yyyyMMdd}|{ChiaveIngresso(riga)}")));
            }
            return ingressi;
        }

        /// <summary>
        /// La riga sopra il riassunto: di quando è il tabulato, e se non è di oggi (gli stati potrebbero essere
        /// superati). Calcolata a ogni nuovo tabulato e a ogni ritorno all'applicazione: nessun timer.
        /// </summary>
        public static (string Testo, bool NonDiOggi) DescriviTabulato(TabulatoRealtimeImc? tabulato, DateTime adesso)
        {
            if (tabulato is null)
                return ("Tabulato REALTIME IMC non ancora letto: la colonna TABULATO si riempie quando " +
                        "«REALTIME IMC AV Milano.pdf» è nella cartella LOG & DUMP.", false);

            string data = string.Create(CultureInfo.InvariantCulture,
                $"Tabulato REALTIME IMC del {tabulato.UltimaModificaFile:dd/MM} alle {tabulato.UltimaModificaFile:HH:mm}");
            return tabulato.UltimaModificaFile.Date == adesso.Date
                ? (string.Create(CultureInfo.InvariantCulture, $"{data} (letto alle {tabulato.LettoAlle:HH:mm})"), false)
                : ($"{data}: non è di oggi, gli stati potrebbero non essere aggiornati.", true);
        }

        /// <summary>
        /// Una riga di ingresso da un tabulato all'altro: servizio e orario previsto, che non cambiano quando il
        /// treno entra (il materiale invece può essere scritto solo all'arrivo).
        /// </summary>
        internal static string ChiaveIngresso(RigaTabulatoRealtimeImc riga) =>
            string.Create(CultureInfo.InvariantCulture,
                $"{riga.Sezione}|{riga.Servizio ?? "materiale " + riga.Materiale}|{riga.IngressoPrevisto:HH:mm}");
    }

    /// <summary>Un treno con verifiche aperte appena entrato in cantiere secondo il tabulato.</summary>
    /// <param name="Treno">Es. "ETR700 31", "ETR1000 I-F 84".</param>
    /// <param name="Orario">IN REAL; <see langword="null"/> se la riga è stata chiusa (ingrigita) senza orario.</param>
    /// <param name="Verifiche">Quante verifiche aperte ha il treno.</param>
    /// <param name="Chiave">Identifica l'ingresso, per non segnalarlo due volte.</param>
    public sealed record IngressoTrenoConVerifiche(string Treno, TimeOnly? Orario, string? Binario, int Verifiche, string Chiave)
    {
        /// <summary>Es. "ETR700 31 · entrato alle 10:41 · BIN FAP 2 · 2 verifiche aperte".</summary>
        public string Testo
        {
            get
            {
                string ingresso = Orario is { } o
                    ? string.Create(CultureInfo.InvariantCulture, $"entrato alle {o:HH:mm}")
                    : "ingresso chiuso senza orario (entrato o servizio girato)";
                var parti = new List<string> { Treno, ingresso };
                if (Binario is { } bin) parti.Add($"BIN {bin}");
                parti.Add(Verifiche == 1 ? "1 verifica aperta" : $"{Verifiche} verifiche aperte");
                return string.Join(" · ", parti);
            }
        }
    }

    /// <summary>
    /// Evento del bus: treni con verifiche aperte appena entrati in cantiere. <c>App</c> ne fa una notifica di
    /// sistema che, cliccata, apre VERIFICHE.
    /// </summary>
    public sealed record TreniConVerificheEntrati(IReadOnlyList<IngressoTrenoConVerifiche> Ingressi) : Core.Cantieri.IEventoDiCantiere
    {
        /// <summary>Le verifiche e il tabulato sono di IMC AV Milano.</summary>
        public Core.Cantieri.SiteId SiteId => Core.Cantieri.SiteId.Milano;

        public string Titolo => Ingressi.Count == 1
            ? Tronca($"{Ingressi[0].Treno} con verifiche è entrato in cantiere", VerificheVariazioni.MaxTitolo)
            : $"{Ingressi.Count} treni con verifiche entrati in cantiere";

        /// <summary>Una riga per treno, troncato al limite della notifica di Windows.</summary>
        public string Testo => Tronca(string.Join("\n", Ingressi.Select(i => i.Testo)), VerificheVariazioni.MaxTesto);

        private static string Tronca(string testo, int massimo) => testo.Length <= massimo ? testo : testo[..(massimo - 1)] + "…";
    }
}
