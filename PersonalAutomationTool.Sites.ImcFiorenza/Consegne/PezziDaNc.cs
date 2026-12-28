using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using PersonalAutomationTool.Sites.ImcFiorenza.Componenti;
using PersonalAutomationTool.Sites.ImcFiorenza.Documenti;
using PersonalAutomationTool.Sites.ImcFiorenza.Interventi;
using PersonalAutomationTool.Sites.ImcFiorenza.Lavoro;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Consegne
{
    /// <summary>Un pezzo tolto da un treno, con ciò che ne dice la sua NC.</summary>
    /// <param name="Intervento">L'<see cref="Intervento.Id"/>.</param>
    /// <param name="Lavoro">Quale lavoro dell'intervento, da zero.</param>
    /// <param name="Posto">Quale degli apparati sostituiti in quella cabina, da zero.</param>
    /// <param name="Cabina">«ETR522-017 Cab2».</param>
    /// <param name="Consegna">Quando è stato consegnato; null se è ancora da consegnare.</param>
    /// <param name="Materiale">Già pronto per la mail.</param>
    public sealed record PezzoDaNc(string Intervento, int Lavoro, int Posto, Sostituzione Sostituzione, DateTime Giorno, string Cabina, string Impianto, DateTime? Consegna, MaterialeConsegnato Materiale)
    {
        /// <summary>È lo stesso pezzo, anche se nel frattempo è cambiato.</summary>
        internal bool Stesso(PezzoDaNc altro) => Sostituzione.Id is { } id ? id == altro.Sostituzione.Id : altro.Sostituzione.Id is null && (Intervento, Lavoro, Posto) == (altro.Intervento, altro.Lavoro, altro.Posto);
    }

    /// <summary>Il PDF di una NC nella cartella del treno.</summary>
    internal sealed record DocumentoNc(PezzoDaNc Pezzo, string File, StatoDocumento Stato);

    /// <summary>
    /// Il materiale da consegnare ricavato dagli interventi: ogni apparato sostituito ha la sua NC, e il pezzo tolto va consegnato una volta sola. Che lo sia già stato si
    /// segna nell'intervento, accanto al pezzo, così resta vero anche se poi lo si corregge. Dal thread UI; solo <see cref="DocumentiAsync"/> tocca il disco, da un altro.
    /// </summary>
    internal sealed class PezziDaNc(ArchivioInterventi archivio, CartellaWork work, ProfiloFiorenza profilo)
    {
        /// <summary>I pezzi con S/N ancora da consegnare, dall'intervento più recente. Le voci che non sono un pezzo («CABLAGGIO») non ci sono.</summary>
        public IReadOnlyList<PezzoDaNc> DaConsegnare() =>
        [
            .. Tutti().Where(v => Consegna(v.Intervento, v.Pezzo) is null && v.Pezzo.PartNumber.Trim() != VoceComponente.SenzaCodice).Select(Pezzo)
                .Where(p => p.Materiale is { Nome.Length: > 0, Pn.Length: > 0, Sn.Length: > 0 }).OrderByDescending(p => p.Giorno),
        ];

        /// <summary>
        /// Il pezzo di una riga: quello con lo stesso P/N e S/N, comunque la riga sia nata; fra più di uno quello della sua NC, o uno da consegnare. Se nessuno li ha (li si è
        /// corretti solo da una parte) resta quello della sua NC. Null se non c'è neanche quello.
        /// </summary>
        public PezzoDaNc? Trova(MaterialeConsegnato materiale)
        {
            var (pn, sn, nc) = (Codice(materiale.Pn), Codice(materiale.Sn), materiale.Nc);
            bool codici = pn.Length > 0 && sn.Any(char.IsAsciiDigit);
            return Tutti().Where(v => (nc.Length > 0 && v.Pezzo.Id == nc) || (codici && Codici(v.Pezzo) == (pn, sn)))
                .OrderBy(v => codici && Codici(v.Pezzo) != (pn, sn)).ThenBy(v => nc.Length == 0 || v.Pezzo.Id != nc).ThenBy(v => Consegna(v.Intervento, v.Pezzo) is not null).Select(Pezzo).FirstOrDefault();
        }

        private static string Codice(string testo) => testo.Trim().ToUpperInvariant();

        private static (string Pn, string Sn) Codici(Sostituzione pezzo) => (Codice(pezzo.PartNumber), Codice(pezzo.SerialRimosso));

        /// <summary>Consegnato con questa NC o, nello stesso intervento, con quella che c'era prima di togliere il componente e riscriverlo.</summary>
        private static DateTime? Consegna(Intervento intervento, Sostituzione pezzo) => pezzo.Consegna ?? intervento.GiaConsegnate.LastOrDefault(g => Codici(g) == Codici(pezzo))?.Consegna;

        /// <summary>Lo stesso pezzo con un nome suo (<see cref="MaterialeConsegnato.Nc"/>), da scrivere nella consegna; null se nel frattempo l'intervento è cambiato.</summary>
        public PezzoDaNc? Collega(PezzoDaNc pezzo) => pezzo.Sostituzione.Id is null
            ? Cambia(pezzo, s => s with { Id = Guid.NewGuid().ToString("N") })
            : Trova(pezzo.Materiale) is { } adesso && adesso.Sostituzione == pezzo.Sostituzione ? adesso : null;

        /// <summary>Questo materiale è stato consegnato. I pezzi che lo erano già restano con il loro giorno.</summary>
        /// <returns>I pezzi segnati adesso, per <see cref="Riproponi"/>.</returns>
        public IReadOnlyList<string> Segna(IEnumerable<MaterialeConsegnato> materiali, DateTime quando)
        {
            List<string> segnati = [];
            foreach (var materiale in materiali)
                if (Trova(materiale) is { Consegna: null } pezzo && Cambia(pezzo, s => s with { Id = s.Id ?? Guid.NewGuid().ToString("N"), Consegna = quando }) is { } segnato)
                    segnati.Add(segnato.Materiale.Nc);
            return segnati;
        }

        /// <summary>La consegna non c'è stata: i pezzi tornano fra quelli da consegnare.</summary>
        public void Riproponi(IEnumerable<string> nc)
        {
            foreach (string pezzo in nc)
            {
                if (Trova(new MaterialeConsegnato(string.Empty, Nc: pezzo)) is { } trovato) Cambia(trovato, s => s with { Consegna = null });
                else if (archivio.Tutti.FirstOrDefault(i => i.GiaConsegnate.Any(g => g.Id == pezzo)) is { } suo) archivio.Modifica(suo.Id, i => i with { GiaConsegnate = [.. i.GiaConsegnate.Where(g => g.Id != pezzo)] });
            }
        }

        /// <summary>Dove sono, o dovrebbero essere, i PDF delle NC di questi pezzi, e se sono aggiornati.</summary>
        public Task<IReadOnlyList<DocumentoNc>> DocumentiAsync(IEnumerable<PezzoDaNc> pezzi)
        {
            string cartella = work.Percorso;
            var interventi = archivio.ConTolti;
            var previsti = pezzi.Select(p => (Pezzo: p, Previsto: Previsto(p))).Where(p => p.Previsto is not null).Select(p => (p.Pezzo, p.Previsto!.Value.Intervento, p.Previsto.Value.Documento)).ToArray();
            return Task.Run(IReadOnlyList<DocumentoNc> () =>
                [.. previsti.Select(p => new DocumentoNc(p.Pezzo, Path.Combine(cartella, p.Documento.File[0]), DocumentiIntervento.Stato(p.Intervento, p.Documento, cartella, DocumentiIntervento.ImprontaDati(p.Intervento, p.Documento, profilo), interventi)))]);
        }

        /// <summary>Il PDF della NC di un pezzo, che ci sia o no; null se nell'intervento il pezzo non c'è più.</summary>
        public string? File(PezzoDaNc pezzo) => Previsto(pezzo) is { } previsto ? Path.Combine(work.Percorso, previsto.Documento.File[0]) : null;

        private (Intervento Intervento, DocumentoPrevisto Documento)? Previsto(PezzoDaNc pezzo)
        {
            if (archivio.Trova(pezzo.Intervento) is not { } i || i.Lavori.ElementAtOrDefault(pezzo.Lavoro) is not { } l) return null;
            return DocumentiIntervento.Previsti(i, profilo).FirstOrDefault(d => d.Chiave == DocumentiIntervento.ChiaveNc(l, pezzo.Posto)) is { } previsto ? (i, previsto) : null;
        }

        private IEnumerable<(Intervento Intervento, int Lavoro, LavoroCabina Cabina, int Posto, Sostituzione Pezzo)> Tutti() =>
            archivio.Tutti.SelectMany(i => i.Lavori.SelectMany((l, lavoro) => l.Sostituzioni.Select((s, posto) => (i, lavoro, l, posto, s))));

        /// <summary>Ciò che dice la NC, con le correzioni che il tecnico ci ha fatto a mano.</summary>
        private static PezzoDaNc Pezzo((Intervento Intervento, int Lavoro, LavoroCabina Cabina, int Posto, Sostituzione Pezzo) v)
        {
            var (i, lavoro, l, posto, s) = v;
            var nc = Precompilazione.Nc(i, l, posto);
            var correzioni = i.Correzioni.GetValueOrDefault(DocumentiIntervento.ChiaveNc(l, posto));
            string Voce(string campo) => string.Join(' ', (correzioni?.GetValueOrDefault(campo) ?? nc[campo]).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            string treno = NomiFiorenza.Treno(i.Tipo, Voce("F3") is { Length: > 0 } numero ? numero : l.Treno);
            string impianto = Impianti.Tutti.FirstOrDefault(p => p.Equals(Voce("C3"), StringComparison.OrdinalIgnoreCase)) ?? i.Impianto;
            return new PezzoDaNc(i.Id, lavoro, posto, s, i.Giorno, $"{treno} Cab{l.Cabina}", impianto, Consegna(i, s),
                new MaterialeConsegnato(Voce("B11"), Pn: Voce("C11"), Sn: Voce("D11"), Treno: treno.Replace("ETR", string.Empty, StringComparison.Ordinal), Ticket: Voce("D3"), Note: Voce("A7"), Nc: s.Id ?? string.Empty).Pulito());
        }

        private PezzoDaNc? Cambia(PezzoDaNc pezzo, Func<Sostituzione, Sostituzione> modifica)
        {
            bool trovato = false;
            var dopo = archivio.Modifica(pezzo.Intervento, i =>
            {
                trovato = i.Lavori.ElementAtOrDefault(pezzo.Lavoro)?.Sostituzioni.ElementAtOrDefault(pezzo.Posto) == pezzo.Sostituzione;
                return !trovato ? i : i with
                {
                    Lavori = [.. i.Lavori.Select((l, n) => n != pezzo.Lavoro ? l : l with { Sostituzioni = [.. l.Sostituzioni.Select((s, k) => k == pezzo.Posto ? modifica(s) : s)] })],
                };
            });
            return trovato && dopo is not null ? Pezzo((dopo, pezzo.Lavoro, dopo.Lavori[pezzo.Lavoro], pezzo.Posto, dopo.Lavori[pezzo.Lavoro].Sostituzioni[pezzo.Posto])) : null;
        }
    }
}
