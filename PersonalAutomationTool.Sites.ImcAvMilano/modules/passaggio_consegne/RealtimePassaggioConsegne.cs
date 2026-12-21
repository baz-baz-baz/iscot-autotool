using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.RealtimeImc;
using PersonalAutomationTool.Sites.ImcAvMilano.Modules.Verifiche;

namespace PersonalAutomationTool.Sites.ImcAvMilano.Modules.PassaggioConsegne
{
    /// <summary>Una verifica aperta di un treno che il Realtime dà in arrivo.</summary>
    /// <param name="Loco">Colonna LOCO della verifica; vuota se il foglio non la indica.</param>
    /// <param name="Avaria">Colonna AVARIA: che cosa c'è da fare.</param>
    public sealed record VerificaPrevista(string Loco, string Avaria)
    {
        /// <summary>Es. "loco 2031: sostituzione filtro", o solo l'avaria se manca la loco.</summary>
        public string Testo => string.IsNullOrWhiteSpace(Loco) ? Avaria : $"loco {Loco}: {Avaria}";
    }

    /// <summary>Un treno con verifiche aperte che, secondo il Realtime, deve ancora entrare in impianto.</summary>
    /// <param name="Treno">Es. "ETR700 31", "ETR1000 I-F 84".</param>
    /// <param name="Previsto">IN PREV del prossimo ingresso; <see langword="null"/> se il foglio non lo scrive.</param>
    /// <param name="Binario">BIN del prossimo ingresso.</param>
    /// <param name="Visita">VIS del prossimo ingresso (tipo di visita, es. "MC").</param>
    /// <param name="Verifiche">Tutte le verifiche aperte del treno, nell'ordine dei file VERIFICHE.</param>
    public sealed record TrenoConVerificheInArrivo(
        string Treno, TimeOnly? Previsto, string? Binario, string? Visita, IReadOnlyList<VerificaPrevista> Verifiche)
    {
        /// <summary>Es. "ETR700 31 · previsto 18:40 · BIN FAP 7 · VIS MC".</summary>
        public string Intestazione
        {
            get
            {
                var parti = new List<string> { Treno };
                if (Previsto is { } previsto) parti.Add(string.Create(CultureInfo.InvariantCulture, $"previsto {previsto:HH:mm}"));
                if (!string.IsNullOrWhiteSpace(Binario)) parti.Add($"BIN {Binario}");
                if (!string.IsNullOrWhiteSpace(Visita)) parti.Add($"VIS {Visita}");
                return string.Join(" · ", parti);
            }
        }

        /// <summary>Es. "ETR700 31 · previsto 18:40 · BIN FAP 7 · VIS MC · 2 verifiche": una riga per il pop-up.</summary>
        public string Riassunto =>
            $"{Intestazione} · {(Verifiche.Count == 1 ? "1 verifica" : $"{Verifiche.Count} verifiche")}";
    }

    /// <summary>
    /// Le attività previste di una flotta secondo il Realtime (§6.1-septuagies di PROJECT_MEMORY.md): i treni con
    /// verifiche aperte che il tabulato dà in arrivo. Proposte nel pop-up di "Genera Mail" e scritte nel corpo della mail.
    /// </summary>
    /// <param name="TabulatoDel">Data e ora del tabulato da cui vengono (ultima modifica del PDF).</param>
    /// <param name="Treni">Almeno uno, in ordine di orario previsto.</param>
    public sealed record AttivitaPrevisteRealtime(DateTime TabulatoDel, IReadOnlyList<TrenoConVerificheInArrivo> Treni)
    {
        /// <summary>Es. "Realtime del 14/12 alle 16:18: 2 treni con verifiche in arrivo".</summary>
        public string Titolo => string.Create(CultureInfo.InvariantCulture,
            $"Realtime del {TabulatoDel:dd/MM} alle {TabulatoDel:HH:mm}: ") +
            (Treni.Count == 1 ? "1 treno con verifiche in arrivo" : $"{Treni.Count} treni con verifiche in arrivo");
    }

    /// <summary>
    /// L'incrocio fra il tabulato REALTIME IMC e il passaggio consegne (§6.1-septuagies di PROJECT_MEMORY.md). Senza
    /// stato e senza WPF:
    /// <list type="bullet">
    /// <item>le colonne DATA/ORA INGRESSO e DATA/ORA USCITA della tabella "Attività richieste da ingegneria" prendono
    /// gli orari reali del tabulato (IN REAL, OUT REAL), senza mai toccare ciò che il tecnico ha scritto a mano;</item>
    /// <item>i treni con verifiche aperte ancora da entrare diventano le "attività previste" della mail.</item>
    /// </list>
    /// </summary>
    internal static class RealtimePassaggioConsegne
    {
        /// <summary>
        /// Il giorno a cui appartiene un istante, con la giornata del tabulato che comincia alle
        /// <see cref="PresenzaTreno.OraInizioGiornata"/>: alle 01:30 vale ancora il giorno prima, come gli ingressi
        /// dopo la mezzanotte in fondo al foglio.
        /// </summary>
        internal static DateTime Giornata(DateTime istante) =>
            istante.Hour < PresenzaTreno.OraInizioGiornata ? istante.Date.AddDays(-1) : istante.Date;

        /// <summary>La data di un orario del tabulato: dopo la mezzanotte, il giorno dopo quello del foglio.</summary>
        internal static DateTime DataDi(TabulatoRealtimeImc tabulato, TimeOnly orario)
        {
            DateTime giornata = Giornata(tabulato.UltimaModificaFile);
            return orario.Hour < PresenzaTreno.OraInizioGiornata ? giornata.AddDays(1) : giornata;
        }

        /// <summary>
        /// Vero se il tabulato è della giornata di <paramref name="adesso"/>: solo allora "in arrivo" vuol dire
        /// davvero in arrivo. Un tabulato di ieri annuncerebbe treni ormai entrati.
        /// </summary>
        internal static bool DiOggi(TabulatoRealtimeImc tabulato, DateTime adesso) =>
            Giornata(tabulato.UltimaModificaFile) == Giornata(adesso);

        /// <summary>
        /// Riporta nelle 4 colonne data/ora della tabella movimenti l'ultimo ingresso e l'ultima uscita con l'orario
        /// reale di ogni treno, come dicono le intestazioni: DATA INGRESSO e ORA INGRESSO da IN REAL, DATA USCITA e
        /// ORA USCITA da OUT REAL. Dove il tabulato non ha orario reale la cella resta com'è ("No" se il treno non
        /// si è mosso); una cella scritta a mano non viene mai toccata
        /// (<see cref="MovimentoTrenoRow.AggiornaDaRealtime"/>). Vero se almeno una cella è cambiata.
        /// </summary>
        public static bool AggiornaMovimenti(RapportinoTurno rapportino, TabulatoRealtimeImc? tabulato)
        {
            ArgumentNullException.ThrowIfNull(rapportino);
            if (tabulato is null) return false;

            bool cambiata = false;
            foreach (var riga in rapportino.Movimenti)
            {
                var materiale = MaterialeRotabile.DaVerifica(rapportino.FleetId, riga.Treno);
                if (materiale is null) continue;

                var righe = tabulato.RighePer(materiale);
                var ingresso = UltimaConOrarioReale(righe.Where(r => r.InIngresso));
                var uscita = UltimaConOrarioReale(righe.Where(r => !r.InIngresso));

                cambiata |= riga.AggiornaDaRealtime(
                    Data(tabulato, ingresso), Ora(ingresso),
                    Data(tabulato, uscita), Ora(uscita));
            }
            return cambiata;
        }

        /// <summary>
        /// Le attività previste di una flotta: i treni delle sue verifiche aperte che il tabulato dà
        /// <see cref="StatoPresenza.InArrivo"/>, ognuno con tutte le sue verifiche. <see langword="null"/> se non ce
        /// ne sono, se il tabulato manca o se non è di oggi (<see cref="DiOggi"/>).
        /// </summary>
        public static AttivitaPrevisteRealtime? VerifichePreviste(
            string fleetId, IEnumerable<VerificheModel>? verifiche, TabulatoRealtimeImc? tabulato, DateTime adesso)
        {
            if (tabulato is null || verifiche is null || !DiOggi(tabulato, adesso)) return null;

            var treni = new List<(int Ordine, TrenoConVerificheInArrivo Treno)>();
            var perTreno = verifiche
                .Where(v => !v.IsRimossa)
                .Select(v => (Verifica: v, Materiale: MaterialeRotabile.DaVerifica(fleetId, v.Treno)))
                .Where(x => x.Materiale is not null)
                .GroupBy(x => x.Materiale!);

            foreach (var gruppo in perTreno)
            {
                if (PresenzaTreno.Calcola(tabulato, gruppo.Key).Stato != StatoPresenza.InArrivo) continue;

                var righe = tabulato.RighePer(gruppo.Key);
                var prossimo = righe
                    .Where(r => r.InIngresso && r.Conclusa != true)
                    .OrderBy(r => PresenzaTreno.Minuti(r.IngressoPrevisto))
                    .FirstOrDefault();
                string nome = righe.Select(r => r.NomeTreno).FirstOrDefault(n => n is not null && n.Contains("I-F", StringComparison.Ordinal))
                    ?? gruppo.Key.Nome;

                var elenco = gruppo
                    .Select(x => new VerificaPrevista(x.Verifica.Loco.Trim(), x.Verifica.Avaria.Trim()))
                    .ToList();
                treni.Add((PresenzaTreno.Minuti(prossimo?.IngressoPrevisto),
                    new TrenoConVerificheInArrivo(nome, prossimo?.IngressoPrevisto, Pulito(prossimo?.Binario), Pulito(prossimo?.Visita), elenco)));
            }

            if (treni.Count == 0) return null;
            return new AttivitaPrevisteRealtime(tabulato.UltimaModificaFile,
                treni.OrderBy(t => t.Ordine).ThenBy(t => t.Treno.Treno, StringComparer.Ordinal).Select(t => t.Treno).ToList());
        }

        /// <summary>L'ultima riga con l'orario reale scritto, nella giornata del tabulato (dopo la mezzanotte viene dopo la sera).</summary>
        private static RigaTabulatoRealtimeImc? UltimaConOrarioReale(IEnumerable<RigaTabulatoRealtimeImc> righe) =>
            righe.Where(r => r.OrarioReale is not null).OrderBy(r => PresenzaTreno.Minuti(r.OrarioReale)).LastOrDefault();

        private static string? Data(TabulatoRealtimeImc tabulato, RigaTabulatoRealtimeImc? riga) =>
            riga?.OrarioReale is { } orario
                ? DataDi(tabulato, orario).ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)
                : null;

        private static string? Ora(RigaTabulatoRealtimeImc? riga) =>
            riga?.OrarioReale is { } orario ? orario.ToString("HH:mm", CultureInfo.InvariantCulture) : null;

        private static string? Pulito(string? testo) => string.IsNullOrWhiteSpace(testo) ? null : testo.Trim();
    }
}
