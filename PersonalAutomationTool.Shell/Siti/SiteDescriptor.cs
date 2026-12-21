using System;
using System.Collections.Generic;
using System.Linq;

namespace PersonalAutomationTool.Shell.Siti
{
    /// <summary>
    /// L'identità di un sito: ciò che la shell sa di lui prima ancora di attivarlo (AUDIT_SITI.md §7.3). Lo dichiara il
    /// sito stesso, nel proprio codice; la shell lo mostra nella scelta del cantiere, nel titolo della finestra, nel turno
    /// in corso e nel prefisso delle notifiche. Immutabile, senza stato: condivisibile fra thread.
    /// </summary>
    /// <param name="Id">Identificatore stabile: nome della cartella del sito in <c>sites\</c> e valore in <c>global_prefs.json</c>.</param>
    /// <param name="Nome">Il nome mostrato all'utente, es. <c>Cantiere Nord</c>.</param>
    /// <param name="Ruolo">Il ruolo di chi lavora nel sito, dopo il nome nel sottotitolo, es. <c>Tecnico SSB</c>.</param>
    /// <param name="Turni">I turni di lavoro, in ordine di inizio.</param>
    /// <param name="DatiLocali">
    /// Che cosa il sito tiene sul PC, una riga per voce (es. <c>• database locali</c>): la conferma del reset a fabbrica le
    /// elenca, perché il reset li rimuove tutti.
    /// </param>
    public sealed record SiteDescriptor(SiteId Id, string Nome, string Ruolo, IReadOnlyList<TurnoSito> Turni, IReadOnlyList<string> DatiLocali)
    {
        /// <summary>Testo mostrato quando l'ora non cade in nessun turno del sito.</summary>
        public const string FuoriTurno = "Fuori turno";

        /// <summary>Il nome dell'applicazione, all'inizio del titolo della finestra.</summary>
        public const string NomeApplicazione = "Personal Automation Tool";

        public SiteId Id { get; } = Id.IsVuoto ? throw new ArgumentException("Sito senza identificatore.", nameof(Id)) : Id;

        public string Nome { get; } = string.IsNullOrWhiteSpace(Nome) ? throw new ArgumentException("Sito senza nome.", nameof(Nome)) : Nome;

        /// <summary>Il turno che contiene <paramref name="ora"/>, o <see langword="null"/> se è fuori turno.</summary>
        public TurnoSito? TurnoAlle(TimeOnly ora) => Turni.FirstOrDefault(t => t.Contiene(ora));

        /// <summary>Es. <c>2° Turno · 22:00–06:00</c>, oppure <see cref="FuoriTurno"/>.</summary>
        public string DescriviTurno(TimeOnly ora) => TurnoAlle(ora)?.Descrizione ?? FuoriTurno;

        /// <summary>Il sottotitolo sotto il nome dell'applicazione, es. <c>Cantiere Nord · Tecnico</c>.</summary>
        public string Sottotitolo => $"{Nome} · {Ruolo}";

        /// <summary>Prefisso dei titoli delle notifiche, es. <c>[Cantiere Nord]</c>.</summary>
        public string PrefissoNotifiche => $"[{Nome}]";

        /// <summary>Il titolo della finestra principale e dell'icona accanto all'orologio, es. <c>Personal Automation Tool — Cantiere Nord</c>.</summary>
        public string TitoloFinestra => $"{NomeApplicazione} — {Nome}";

        /// <summary>Gli orari dei turni in breve, per la scelta del cantiere: es. <c>09:00–18:00 · 22:00–06:00</c>.</summary>
        public string RiepilogoTurni => string.Join(" · ", Turni.Select(t => t.Orario));

        /// <summary>Il nome, per le voci della ComboBox lette dagli strumenti di accessibilità.</summary>
        public override string ToString() => Nome;
    }

    /// <summary>
    /// Un sito come lo registra l'eseguibile in <c>SiteRegistry</c>: la sua identità e come crearne il modulo. Un modulo
    /// vive per una sola attivazione: a ogni ingresso nel sito se ne crea uno nuovo (AUDIT_SITI.md §7.3).
    /// </summary>
    public sealed record RegistrazioneSito(SiteDescriptor Descrittore, Func<ISiteModule> CreaModulo);
}
