using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using PersonalAutomationTool.Sites.ImcFiorenza.Documenti;
using PersonalAutomationTool.Sites.ImcFiorenza.Posta;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Consegne
{
    /// <summary>Un pezzo del corpo della mail: lo stesso a video, in Outlook e negli appunti.</summary>
    public abstract record BloccoMail;

    /// <summary>Una riga di testo; vuota per lasciare uno spazio.</summary>
    public sealed record RigaMail(string Testo, bool Grassetto = false) : BloccoMail;

    /// <summary>Una tabella con i bordi, la prima riga in grassetto.</summary>
    public sealed record TabellaMail(IReadOnlyList<string> Colonne, IReadOnlyList<IReadOnlyList<string>> Righe) : BloccoMail;

    /// <summary>
    /// La mail «Consegna materiale», nella forma che il cantiere usa: saluto, dove si trova il materiale, un pezzo sotto l'altro o in tabella. Da qui escono
    /// l'anteprima, la bozza di Outlook e il testo da copiare, che così dicono sempre la stessa cosa. Funzioni pure.
    /// </summary>
    public static class ComposizioneConsegna
    {
        private const int PrimaOraDiSera = 18;
        private static readonly RigaMail Spazio = new(string.Empty);

        public static string Oggetto(ConsegnaMateriale consegna, DateTime adesso) => TestoIncollato.ACapo(Riempi(consegna.Testi.Oggetto, consegna, adesso), " ").Trim();

        public static IReadOnlyList<BloccoMail> Corpo(ConsegnaMateriale consegna, DateTime adesso)
        {
            ArgumentNullException.ThrowIfNull(consegna);
            List<BloccoMail> corpo = [new RigaMail(adesso.Hour >= PrimaOraDiSera ? "Buonasera," : "Buongiorno,")];
            Aggiungi(corpo, Riempi(consegna.Testi.Apertura, consegna, adesso));

            bool misto = consegna.Tipo == TipoConsegna.Misto;
            var materiali = Materiali(consegna);
            if (!misto) Elenca(corpo, materiali, consegna.Formato);
            else
                foreach (var sezione in materiali.GroupBy(m => m.Stato).OrderBy(g => g.Key))
                {
                    corpo.AddRange([Spazio, new RigaMail(Titolo(sezione.Key), Grassetto: true)]);
                    Elenca(corpo, [.. sezione], consegna.Formato);
                }

            Aggiungi(corpo, consegna.Note);
            Aggiungi(corpo, consegna.Testi.Chiusura);
            return corpo;
        }

        /// <summary>I pezzi scritti, ripuliti. In una consegna di un solo tipo lo stato è quello del tipo.</summary>
        internal static IReadOnlyList<MaterialeConsegnato> Materiali(ConsegnaMateriale consegna) =>
        [
            .. consegna.Materiali.Where(m => !m.Vuoto).Select(m => consegna.Tipo == TipoConsegna.Misto ? m.Pulito() : m.Pulito() with { Stato = consegna.Tipo.Stato() }),
        ];

        public static BozzaMail Componi(ConsegnaMateriale consegna, DestinatariMail destinatari, IReadOnlyList<string> allegati, DateTime adesso) =>
            new(Oggetto(consegna, adesso), destinatari, Html(Corpo(consegna, adesso)), string.Empty, allegati);

        // ------------------------------------------------------------------ i pezzi

        private static string Titolo(StatoMateriale stato) => stato switch
        {
            StatoMateriale.Guasto => "RIPARAZIONE:",
            StatoMateriale.DaReintegrare => "REINTEGRO:",
            StatoMateriale.GuastoDaMagazzino => "GUASTO DA MAGAZZINO:",
            _ => "RICONSEGNA (materiale non utilizzato):",
        };

        private static void Elenca(List<BloccoMail> corpo, IReadOnlyList<MaterialeConsegnato> materiali, FormatoConsegna formato)
        {
            if (materiali.Count == 0) return;
            if (formato == FormatoConsegna.Tabella)
            {
                corpo.AddRange([Spazio, Tabella(materiali)]);
                return;
            }
            foreach (var m in materiali)
            {
                corpo.Add(Spazio);
                string codici = string.Join(", ", new[] { ("PN", m.Pn), ("SN", m.Sn) }.Where(c => c.Item2.Length > 0).Select(c => $"{c.Item1}: {c.Item2}"));
                string nome = (m.Quantita > 1 ? $"n° {m.Quantita.ToString(CultureInfo.InvariantCulture)} " : string.Empty) + m.Nome;
                if (nome.Length + codici.Length > 0) corpo.Add(new RigaMail(string.Join(" – ", new[] { nome.Trim(), codici }.Where(t => t.Length > 0))));
                foreach (var (etichetta, testo) in new[] { (m.Stato.Guasto() ? "Guasto" : "Note", m.Note), ("Treno", m.Treno), ("Ticket", m.Ticket) })
                    if (testo.Length > 0) corpo.Add(new RigaMail($"{etichetta}: {testo}"));
            }
        }

        /// <summary>Le colonne del cantiere; quelle che resterebbero vuote non ci sono, tranne le prime tre.</summary>
        private static TabellaMail Tabella(IReadOnlyList<MaterialeConsegnato> materiali)
        {
            bool daMagazzino = materiali[0].Stato == StatoMateriale.GuastoDaMagazzino;
            (string Titolo, Func<MaterialeConsegnato, string> Cella, bool Sempre)[] colonne =
            [
                ("OGGETTO", m => m.Nome, true),
                ("Q.TÀ", m => m.Quantita.ToString(CultureInfo.InvariantCulture), materiali.Any(m => m.Quantita > 1)),
                ("SN", m => m.Sn, true),
                ("PN", m => m.Pn, true),
                (materiali[0].Stato.Guasto() ? "GUASTO" : "NOTE", m => m.Note, materiali.Any(m => m.Note.Length > 0)),
                ("TRENO", m => m.Treno, materiali.Any(m => m.Treno.Length > 0)),
                ("TICKET", m => m.Ticket.Length == 0 && daMagazzino ? "GUASTO DA MAGAZZINO" : m.Ticket, daMagazzino || materiali.Any(m => m.Ticket.Length > 0)),
            ];
            var usate = colonne.Where(c => c.Sempre).ToArray();
            return new TabellaMail([.. usate.Select(c => c.Titolo)], [.. materiali.Select(m => (IReadOnlyList<string>)[.. usate.Select(c => c.Cella(m))])]);
        }

        /// <summary>Un testo scritto a mano, preceduto da uno spazio; niente se è vuoto.</summary>
        private static void Aggiungi(List<BloccoMail> corpo, string testo)
        {
            if (testo.Trim().Length == 0) return;
            corpo.Add(Spazio);
            corpo.AddRange(TestoIncollato.ACapo(testo.Trim()).Split('\n').Select(r => new RigaMail(r.TrimEnd())));
        }

        private static string Riempi(string testo, ConsegnaMateriale consegna, DateTime adesso)
        {
            string posto = consegna.Testi.Posto.Trim();
            if (posto.Length == 0) testo = testo.Replace($" {TestiConsegna.SegnoPosto}", string.Empty, StringComparison.OrdinalIgnoreCase);
            return testo
                .Replace(TestiConsegna.SegnoData, consegna.Data.Date == adesso.Date ? "in data odierna" : $"in data {NomiConsegna.Giorno(consegna.Data)}", StringComparison.OrdinalIgnoreCase)
                .Replace(TestiConsegna.SegnoPosto, posto, StringComparison.OrdinalIgnoreCase);
        }

        // ------------------------------------------------------------------ dal corpo alla mail

        /// <summary>L'HTML prima della firma: il carattere è quello che il tecnico usa in Outlook.</summary>
        public static string Html(IReadOnlyList<BloccoMail> corpo)
        {
            const string Cella = "<td style=\"border:1px solid black;padding:3pt 5pt\">";
            var html = new StringBuilder();
            foreach (var blocco in corpo)
            {
                if (blocco is RigaMail riga) html.Append(Paragrafo(riga.Testo, riga.Grassetto));
                else if (blocco is TabellaMail tabella)
                {
                    html.Append("<table border=1 cellspacing=0 cellpadding=0 style=\"border-collapse:collapse\">");
                    foreach (var (celle, titolo) in tabella.Righe.Select(r => (r, false)).Prepend((tabella.Colonne, true)))
                        html.Append("<tr>").AppendJoin(string.Empty, celle.Select(c => $"{Cella}{Paragrafo(c, titolo)}</td>")).Append("</tr>");
                    html.Append("</table>");
                }
            }
            return html.ToString();
        }

        private static string Paragrafo(string testo, bool grassetto)
        {
            string html = testo.Length == 0 ? "&nbsp;" : ComposizioneMail.Html(testo);
            return $"<p class=MsoNormal>{(grassetto ? $"<b>{html}</b>" : html)}</p>";
        }

        /// <summary>Il testo da incollare in un'altra posta: le celle di una tabella separate da tabulazioni.</summary>
        public static string Testo(IReadOnlyList<BloccoMail> corpo) => string.Join(Environment.NewLine, corpo.SelectMany(b => b switch
        {
            TabellaMail tabella => tabella.Righe.Prepend(tabella.Colonne).Select(r => string.Join('\t', r)),
            RigaMail riga => [riga.Testo],
            _ => [],
        }));

        // ------------------------------------------------------------------ che cosa manca

        /// <summary>Ciò che nelle mail del cantiere c'è sempre e qui non c'è. Nulla di tutto questo impedisce di aprire la bozza.</summary>
        public static IReadOnlyList<string> Avvisi(ConsegnaMateriale consegna, DateTime adesso)
        {
            ArgumentNullException.ThrowIfNull(consegna);
            List<string> avvisi = [];
            var materiali = Materiali(consegna);
            if (Oggetto(consegna, adesso).Length == 0) avvisi.Add("L'oggetto è vuoto");
            if (materiali.Count == 0) avvisi.Add("Non c'è ancora nessun materiale");
            for (int n = 0; n < materiali.Count; n++)
            {
                var m = materiali[n];
                string[] mancanti = [.. new[] { m.Nome.Length == 0 ? "il nome" : null, m.Sn.Length == 0 ? "il S/N" : null, m.Stato == StatoMateriale.Guasto && m.Ticket.Length == 0 ? "il ticket" : null }.OfType<string>()];
                if (mancanti.Length > 0) avvisi.Add($"{(m.Nome.Length == 0 ? $"Materiale {n + 1}" : m.Nome)}: manca {string.Join(" e ", mancanti)}");
            }
            avvisi.AddRange(materiali.Where(m => m.Sn.Length > 0).GroupBy(m => (m.Pn.ToUpperInvariant(), m.Sn.ToUpperInvariant())).Where(g => g.Count() > 1).Select(g => $"Il S/N {g.First().Sn} compare {g.Count()} volte"));
            if (consegna.Data.Date > adesso.Date) avvisi.Add($"La data di consegna è nel futuro ({NomiConsegna.Giorno(consegna.Data)}), ma il testo dice che il materiale è già stato consegnato");
            return avvisi;
        }
    }
}
