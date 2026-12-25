using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Componenti
{
    /// <summary>Un apparato che si può scegliere: Nome e Part Number insieme, perché lo stesso PN può servire a più apparati (N e R).</summary>
    /// <param name="Nome">Com'è scritto nel menu a tendina del foglio.</param>
    /// <param name="Pn">Senza spazi attorno; <see cref="SenzaCodice"/> per le voci del menu che non sono un pezzo.</param>
    /// <param name="TrainGroup">Il catalogo a cui appartiene.</param>
    public sealed record VoceComponente(string Nome, string Pn, FamigliaTreni TrainGroup)
    {
        /// <summary>Ciò che il foglio scrive da sé in PN, seriali e revisione di «NULLA RISCONTRATO» e «CABLAGGIO».</summary>
        public const string SenzaCodice = "###";

        /// <summary>Nome e PN pronti per la ricerca: minuscoli, senza accenti né spazi doppi.</summary>
        public string SearchKey { get; } = Normalizza($"{Nome} {Pn}");

        /// <summary>Una voce del menu che non è un pezzo: non ha PN né seriali.</summary>
        public bool Speciale => Pn == SenzaCodice;

        internal static string Normalizza(string testo)
        {
            var pulito = new StringBuilder(testo.Length);
            foreach (char c in testo.Normalize(NormalizationForm.FormD))
            {
                if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
                if (!char.IsWhiteSpace(c)) pulito.Append(char.ToLowerInvariant(c));
                else if (pulito.Length > 0 && pulito[^1] != ' ') pulito.Append(' ');
            }
            return pulito.ToString().TrimEnd();
        }

        public override string ToString() => $"{Nome}, {Pn}"; // è il nome della riga per chi usa un lettore di schermo
    }

    /// <summary>Da quale file viene un catalogo.</summary>
    /// <param name="File">Solo il nome.</param>
    /// <param name="Impronta">SHA-256 del contenuto: finché è la stessa, il file non si rilegge.</param>
    /// <param name="Letto">Quando se ne sono ricavate le voci.</param>
    public sealed record OrigineCatalogo(string File, string Impronta, DateTime ModificatoUtc, DateTime Letto);

    /// <summary>
    /// Gli apparati di una famiglia di treni, ognuno con un PN solo. Immutabile, tutto in memoria: cercare non tocca il disco. Un catalogo contiene
    /// solo voci della sua famiglia, e non c'è modo di averne uno con entrambe.
    /// </summary>
    public sealed class CatalogoComponenti
    {
        /// <exception cref="ArgumentException">Una voce è di un'altra famiglia, o non ha nome o PN.</exception>
        public CatalogoComponenti(FamigliaTreni famiglia, IEnumerable<VoceComponente> voci, OrigineCatalogo origine, IReadOnlyList<string>? avvisi = null)
        {
            ArgumentNullException.ThrowIfNull(voci);
            (Famiglia, Origine, Avvisi) = (famiglia, origine, avvisi ?? []);
            Voci = [.. voci.DistinctBy(v => VoceComponente.Normalizza(v.Nome))]; // come il menu: di un nome scritto due volte vale la prima riga
            if (Voci.FirstOrDefault(v => v.TrainGroup != famiglia) is { } altra) throw new ArgumentException($"«{altra.Nome}» è del catalogo {altra.TrainGroup.Nome()}, non {famiglia.Nome()}.", nameof(voci));
            if (Voci.Any(v => v.Nome.Trim().Length == 0 || v.Pn.Trim().Length == 0)) throw new ArgumentException("Un apparato non ha nome o PN.", nameof(voci));
        }

        public FamigliaTreni Famiglia { get; }

        public OrigineCatalogo Origine { get; }

        /// <summary>Nell'ordine del foglio.</summary>
        public IReadOnlyList<VoceComponente> Voci { get; }

        /// <summary>Ciò che nel file è strano, o che non si è potuto usare.</summary>
        public IReadOnlyList<string> Avvisi { get; }

        /// <summary>Quanti apparati, senza contare le voci che non sono pezzi.</summary>
        public int Apparati => Voci.Count(v => !v.Speciale);

        /// <summary>
        /// Le voci che contengono tutte le parole scritte, nel nome o nel PN, in qualunque ordine. Tutte, se non si è scritto nulla. Prima quelle in cui
        /// ogni parola ne comincia una: con «piastra r» la prima è la «R», anche se la lettera è pure dentro «piastra».
        /// </summary>
        public IReadOnlyList<VoceComponente> Cerca(string testo)
        {
            string[] parole = VoceComponente.Normalizza(testo ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries);
            return parole.Length == 0 ? Voci
                : [.. Voci.Where(v => parole.All(p => v.SearchKey.Contains(p, StringComparison.Ordinal))).OrderBy(v => parole.All(p => $" {v.SearchKey}".Contains($" {p}", StringComparison.Ordinal)) ? 0 : 1)];
        }

        /// <summary>La voce con quel nome e quel PN, senza badare a maiuscole e spazi doppi; null se in questo catalogo non c'è.</summary>
        /// <param name="scritto">Come un documento scrive i nomi del catalogo, se in un altro modo: anche quello vale, purché dica una voce sola.</param>
        public VoceComponente? Trova(string nome, string pn, Func<string, string>? scritto = null)
        {
            string cercata = VoceComponente.Normalizza($"{nome} {pn}"), codice = VoceComponente.Normalizza(pn);
            if (Voci.FirstOrDefault(v => v.SearchKey == cercata && VoceComponente.Normalizza(v.Pn) == codice) is { } voce) return voce;
            if (scritto is null || codice.Length == 0) return null;
            string breve = VoceComponente.Normalizza(nome);
            var simili = Voci.Where(v => VoceComponente.Normalizza(v.Pn) == codice && VoceComponente.Normalizza(scritto(v.Nome)) == breve).Take(2).ToList();
            return simili.Count == 1 ? simili[0] : null;
        }

        /// <summary>L'apparato con quel nome; null se in questo catalogo non c'è.</summary>
        public VoceComponente? PerNome(string nome)
        {
            string cercato = VoceComponente.Normalizza(nome);
            return Voci.FirstOrDefault(v => VoceComponente.Normalizza(v.Nome) == cercato);
        }

        /// <summary>L'unica voce che si può intendere con un testo scritto per intero: un nome del menu, o un PN che ha un solo apparato.</summary>
        public VoceComponente? Esatta(string testo)
        {
            if (PerNome(testo) is { } nome) return nome;
            string cercato = VoceComponente.Normalizza(testo);
            return cercato.Length > 0 && Voci.Where(v => !v.Speciale && VoceComponente.Normalizza(v.Pn) == cercato).Take(2).ToArray() is [var unica] ? unica : null;
        }
    }
}
