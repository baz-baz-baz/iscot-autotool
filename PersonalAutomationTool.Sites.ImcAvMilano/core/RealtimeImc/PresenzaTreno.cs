using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace PersonalAutomationTool.Sites.ImcAvMilano.Core.RealtimeImc
{
    /// <summary>Dove si trova un treno secondo il tabulato, in una parola.</summary>
    public enum StatoPresenza
    {
        /// <summary>Il treno non compare nel tabulato.</summary>
        NonNelTabulato,

        /// <summary>Il treno non si può cercare: il suo numero non si riconosce (es. "Y05", o ETR1000 senza numero risolto).</summary>
        NonConfrontabile,

        /// <summary>La prossima riga ancora aperta è un ingresso: il treno deve entrare.</summary>
        InArrivo,

        /// <summary>
        /// Il treno è in cantiere: la prossima riga aperta è un'uscita, oppure non ce ne sono e l'ultima chiusa con
        /// l'orario è un ingresso.
        /// </summary>
        InCantiere,

        /// <summary>Nessuna riga aperta e l'ultima chiusa con l'orario è un'uscita.</summary>
        Uscito,

        /// <summary>
        /// Righe tutte chiuse (grigie) senza che gli orari dicano come è finita: il foglio segna in grigio sia
        /// l'ingresso sia l'uscita sia il servizio girato, senza dire quale.
        /// </summary>
        Chiuso,
    }

    /// <summary>
    /// La presenza di un treno nel tabulato, pronta da mostrare: <see cref="Titolo"/> e <see cref="Dettaglio"/>
    /// brevi per una cella, <see cref="Descrizione"/> con tutte le sue righe per un suggerimento.
    /// </summary>
    public sealed record PresenzaTreno(StatoPresenza Stato, string Titolo, string Dettaglio, string Descrizione)
    {
        /// <summary>
        /// Ora da cui comincia la giornata del tabulato: gli orari prima di questa (gli ingressi dopo la mezzanotte in
        /// fondo al foglio) vengono dopo quelli della sera, non prima di quelli del mattino.
        /// </summary>
        internal const int OraInizioGiornata = 3;

        /// <summary>Per un treno che il tabulato non nomina.</summary>
        public static PresenzaTreno NonNelTabulato(string treno) => new(StatoPresenza.NonNelTabulato, "—",
            "non nel tabulato", $"{treno} non compare nel tabulato.");

        /// <summary>Per una verifica il cui treno non si riconosce: <paramref name="treno"/> è il testo della colonna TRENO.</summary>
        public static PresenzaTreno NonConfrontabile(string treno) => new(StatoPresenza.NonConfrontabile, "—",
            "treno non riconosciuto",
            string.IsNullOrWhiteSpace(treno)
                ? "La verifica non indica il numero del treno: non si può cercare nel tabulato."
                : $"«{treno.Trim()}» non è un numero di treno: non si può cercare nel tabulato.");

        /// <summary>Dove si trova <paramref name="materiale"/> secondo <paramref name="tabulato"/>.</summary>
        public static PresenzaTreno Calcola(TabulatoRealtimeImc tabulato, MaterialeRotabile materiale)
        {
            ArgumentNullException.ThrowIfNull(tabulato);
            ArgumentNullException.ThrowIfNull(materiale);

            var righe = tabulato.RighePer(materiale);
            string nome = righe.Select(r => r.NomeTreno).FirstOrDefault(n => n is not null && n.Contains("I-F", StringComparison.Ordinal))
                ?? materiale.Nome;
            if (righe.Count == 0) return NonNelTabulato(nome);

            var (stato, dettaglio) = Riassumi(righe);
            string descrizione = string.Join("\n",
                righe.Select(DescriviRiga).Prepend(string.Create(CultureInfo.InvariantCulture,
                    $"{nome} nel tabulato del {tabulato.UltimaModificaFile:dd/MM} alle {tabulato.UltimaModificaFile:HH:mm}:")));
            return new PresenzaTreno(stato, TitoloDi(stato), dettaglio, descrizione);
        }

        private static string TitoloDi(StatoPresenza stato) => stato switch
        {
            StatoPresenza.InArrivo => "IN ARRIVO",
            StatoPresenza.InCantiere => "IN CANTIERE",
            StatoPresenza.Uscito => "USCITO",
            StatoPresenza.Chiuso => "RIGA CHIUSA",
            _ => "—",
        };

        /// <summary>
        /// Lo stato dalle righe del treno. Conta la prossima riga ancora aperta (la più vicina per orario previsto):
        /// un ingresso vuol dire che il treno deve arrivare, un'uscita che è in cantiere. Senza righe aperte conta
        /// l'ultima chiusa con l'orario reale; se una riga chiusa senza orario potrebbe averla seguita (un'uscita
        /// grigia dopo un ingresso, o il contrario) il foglio non basta per dirlo.
        /// </summary>
        private static (StatoPresenza Stato, string Dettaglio) Riassumi(IReadOnlyList<RigaTabulatoRealtimeImc> righe)
        {
            var aperte = righe.Where(r => r.Conclusa != true).OrderBy(r => Minuti(r.OrarioPrevisto)).ToList();
            var datate = righe.Where(r => r.Conclusa == true && r.OrarioReale is not null).OrderBy(r => Minuti(r.OrarioReale)).ToList();
            var ultima = datate.LastOrDefault();

            if (aperte.Count > 0)
            {
                var prossima = aperte[0];
                if (prossima.InIngresso)
                {
                    return (StatoPresenza.InArrivo, Unisci(
                        Orario("previsto", prossima.IngressoPrevisto),
                        Binario(prossima),
                        ultima is { InIngresso: false } ? Orario("uscito", ultima.UscitaReale) : null));
                }

                return (StatoPresenza.InCantiere, Unisci(
                    ultima is { InIngresso: true } ? Orario("entrato", ultima.IngressoReale) : null,
                    Orario("esce", prossima.UscitaPrevista),
                    Binario(prossima) ?? Binario(ultima)));
            }

            bool senzaOrarioDiAltroTipo = ultima is not null &&
                righe.Any(r => r.Conclusa == true && r.OrarioReale is null && r.InIngresso != ultima.InIngresso);
            if (ultima is null || senzaOrarioDiAltroTipo)
                return (StatoPresenza.Chiuso, "senza orario");

            return ultima.InIngresso
                ? (StatoPresenza.InCantiere, Unisci(Orario("entrato", ultima.IngressoReale), Binario(ultima)))
                : (StatoPresenza.Uscito, Unisci(Orario("alle", ultima.UscitaReale), Destinazione(ultima)));
        }

        /// <summary>
        /// Minuti dall'inizio della giornata del tabulato (<see cref="OraInizioGiornata"/>); senza orario, dopo
        /// tutti gli altri. L'ordinamento è stabile: a parità vale l'ordine del foglio.
        /// </summary>
        internal static int Minuti(TimeOnly? orario)
        {
            if (orario is not { } o) return int.MaxValue;
            int minuti = o.Hour * 60 + o.Minute;
            return o.Hour < OraInizioGiornata ? minuti + 24 * 60 : minuti;
        }

        /// <summary>Una riga del tabulato in parole, per il suggerimento della cella.</summary>
        internal static string DescriviRiga(RigaTabulatoRealtimeImc riga)
        {
            var parti = new List<string?>
            {
                riga.Sezione switch
                {
                    SezioneTabulato.TagliDaServizio => "Ingresso (taglio da servizio)",
                    SezioneTabulato.Ingressi => "Ingresso",
                    SezioneTabulato.UlterioriUscite => "Uscita (ulteriori uscite)",
                    _ => "Uscita",
                },
                riga.Servizio is { } servizio ? $"serv. {servizio}" : null,
                Orario(riga.InIngresso ? "previsto" : "prevista", riga.OrarioPrevisto),
                riga.OrarioReale is { } reale ? Orario(riga.InIngresso ? "entrato" : "uscito", reale)
                    : riga.Conclusa == true ? "chiusa senza orario (entrato, servizio girato o uscito)"
                    : null,
                Orario("PDM", riga.OrarioPdm),
                Binario(riga),
                riga.Visita is { } visita ? $"VIS {visita}" : null,
                Destinazione(riga),
                riga.Note is { } note ? $"note: {note}" : null,
            };
            return "• " + string.Join(" · ", parti.Where(p => p is not null));
        }

        private static string? Orario(string etichetta, TimeOnly? orario) =>
            orario is { } o ? string.Create(CultureInfo.InvariantCulture, $"{etichetta} {o:HH:mm}") : null;

        private static string? Binario(RigaTabulatoRealtimeImc? riga) => riga?.Binario is { } bin ? $"BIN {bin}" : null;

        private static string? Destinazione(RigaTabulatoRealtimeImc riga) => riga.Destinazione is { } per ? $"per {per}" : null;

        private static string Unisci(params string?[] parti) => string.Join(" · ", parti.Where(p => p is not null));
    }
}
