using System;
using System.Collections.Generic;
using System.Linq;

namespace PersonalAutomationTool.Core.Cantieri
{
    /// <summary>
    /// Ciò che distingue un cantiere dall'altro e non cambia mai durante l'esecuzione (DESIGN_CANTIERI.md §7.1): nome,
    /// turni di lavoro e, dal Blocco 3, le sezioni e i servizi propri del cantiere. Due cantieri non condividono nulla di
    /// ciò che sta qui.
    /// </summary>
    /// <param name="Id">Identificatore stabile, anche nome della cartella locale.</param>
    /// <param name="Etichetta">Il nome mostrato all'utente: ComboBox, intestazione, titolo, notifiche.</param>
    /// <param name="Turni">I turni di lavoro del cantiere, in ordine di inizio.</param>
    public sealed record DefinizioneCantiere(SiteId Id, string Etichetta, IReadOnlyList<TurnoCantiere> Turni)
    {
        /// <summary>Testo mostrato quando l'ora non cade in nessun turno del cantiere.</summary>
        public const string FuoriTurno = "Fuori turno";

        /// <summary>Il turno che contiene <paramref name="ora"/>, o <see langword="null"/> se è fuori turno.</summary>
        public TurnoCantiere? TurnoAlle(TimeOnly ora) => Turni.FirstOrDefault(t => t.Contiene(ora));

        /// <summary>Es. <c>2° Turno · 22:00–06:00</c>, oppure <see cref="FuoriTurno"/>.</summary>
        public string DescriviTurno(TimeOnly ora) => TurnoAlle(ora)?.Descrizione ?? FuoriTurno;

        /// <summary>Il sottotitolo sotto il nome dell'applicazione, es. <c>IMC Fiorenza · Tecnico SSB</c>.</summary>
        public string Sottotitolo => $"{Etichetta} · Tecnico SSB";

        /// <summary>Prefisso dei titoli delle notifiche, es. <c>[IMC AV Milano]</c>.</summary>
        public string PrefissoNotifiche => $"[{Etichetta}]";

        /// <summary>Il titolo della finestra principale e il testo dell'icona accanto all'orologio, es. <c>Personal Automation Tool — IMC Fiorenza</c>.</summary>
        public string TitoloFinestra => $"Personal Automation Tool — {Etichetta}";

        /// <summary>Gli orari dei turni in breve, per la scelta del cantiere: es. <c>09:00–18:00 · 22:00–06:00</c>.</summary>
        public string RiepilogoTurni => string.Join(" · ", Turni.Select(t => t.Orario));
    }

    /// <summary>
    /// I cantieri che il programma conosce. Elenco chiuso, scritto qui: un cantiere non si crea dall'interfaccia, e un
    /// identificatore letto da un file locale vale solo se compare in questo elenco.
    /// </summary>
    public static class CatalogoCantieri
    {
        /// <summary>
        /// IMC AV Milano. I turni sono quelli a rotazione che la barra laterale mostrava già prima dei cantieri
        /// (<c>ShellViewModel.DescriviTurno</c>): coprono le 24 ore. Il "Turno Centrale" del Passaggio consegne si sovrappone
        /// agli altri e non si deduce dall'ora, quindi non è qui.
        /// </summary>
        public static DefinizioneCantiere Milano { get; } = new(
            SiteId.Milano,
            "IMC AV Milano",
            [
                new TurnoCantiere("1° Turno", new TimeOnly(6, 0), new TimeOnly(14, 0)),
                new TurnoCantiere("2° Turno", new TimeOnly(14, 0), new TimeOnly(22, 0)),
                new TurnoCantiere("3° Turno", new TimeOnly(22, 0), new TimeOnly(6, 0)),
            ]);

        /// <summary>
        /// IMC Fiorenza: due turni indicati dal committente. Dalle 06:00 alle 09:00 e dalle 18:00 alle 22:00 si è
        /// <see cref="DefinizioneCantiere.FuoriTurno"/>.
        /// </summary>
        public static DefinizioneCantiere Fiorenza { get; } = new(
            SiteId.Fiorenza,
            "IMC Fiorenza",
            [
                new TurnoCantiere("1° Turno", new TimeOnly(9, 0), new TimeOnly(18, 0)),
                new TurnoCantiere("2° Turno", new TimeOnly(22, 0), new TimeOnly(6, 0)),
            ]);

        /// <summary>Il cantiere aperto al primo avvio assoluto, e quando la preferenza salvata non è valida.</summary>
        public static DefinizioneCantiere Predefinito => Milano;

        /// <summary>Tutti i cantieri, nell'ordine della ComboBox.</summary>
        public static IReadOnlyList<DefinizioneCantiere> Tutti { get; } = [Milano, Fiorenza];

        /// <summary>La definizione di <paramref name="id"/>, o <see langword="null"/> se il cantiere non esiste.</summary>
        public static DefinizioneCantiere? Trova(SiteId id) => Tutti.FirstOrDefault(c => c.Id == id);

        /// <summary>La definizione di <paramref name="id"/>; un cantiere sconosciuto è un errore di programmazione.</summary>
        public static DefinizioneCantiere Ottieni(SiteId id) =>
            Trova(id) ?? throw new ArgumentException($"Cantiere sconosciuto: '{id}'.", nameof(id));
    }
}
