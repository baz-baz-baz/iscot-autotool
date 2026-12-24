using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using PersonalAutomationTool.Sites.ImcFiorenza.Documenti;
using PersonalAutomationTool.Sites.ImcFiorenza.Posta;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Interventi
{
    /// <summary>Un documento che un intervento deve avere, con i dati per compilarlo.</summary>
    /// <param name="Pagina">La chiave della pagina che lo compila (<see cref="ImcFiorenzaSiteModule"/>).</param>
    /// <param name="Chiave">Lo distingue dagli altri dell'intervento: con questa si ritrovano le correzioni del tecnico.</param>
    /// <param name="Nome">Per i messaggi, es. «Report Cab1 e Cab2».</param>
    /// <param name="File">Dove va, dentro «work»: due cabine dello stesso treno hanno lo stesso documento con due nomi, uno per mail.</param>
    public sealed record DocumentoPrevisto(string Pagina, string Chiave, string Nome, IReadOnlyDictionary<string, string> Dati, IReadOnlyList<string> File);

    public enum StatoDocumento
    {
        Mancante,

        /// <summary>Com'è uscito dal programma, con i dati di adesso.</summary>
        Pronto,

        /// <summary>Com'è uscito dal programma, ma l'intervento è cambiato dopo: si può rifare senza perdere nulla.</summary>
        Superato,

        /// <summary>Qualcuno ci ha lavorato, di solito per firmarlo: non si sovrascrive.</summary>
        Firmato,

        /// <summary>Firmato, e poi l'intervento è cambiato: decide il tecnico.</summary>
        FirmatoSuperato,
    }

    /// <summary>I documenti di un intervento: quali servono e a che punto sono.</summary>
    public static class DocumentiIntervento
    {
        /// <param name="profilo">Se l'intervento è di chi usa il programma, i documenti hanno il suo nome per intero e la matricola; altrimenti solo il
        /// tecnico scritto nell'intervento, mai i dati di un altro.</param>
        public static IReadOnlyList<DocumentoPrevisto> Previsti(Intervento i, ProfiloFiorenza profilo)
        {
            ArgumentNullException.ThrowIfNull(i);
            ArgumentNullException.ThrowIfNull(profilo);
            bool mio = profilo.Cognome.Length > 0 && i.Tecnico == NomiFiorenza.Tecnico(profilo.Cognome, profilo.Nome);
            string nomeTecnico = mio ? $"{profilo.Cognome} {profilo.Nome}".Trim() : i.Tecnico;
            IReadOnlyDictionary<string, string> DelTecnico(IReadOnlyDictionary<string, string> dati, string campo) =>
                mio ? dati : new Dictionary<string, string>(dati) { [campo] = i.Tecnico };

            var documenti = new List<DocumentoPrevisto>();
            foreach (var lavori in i.PerTreno())
            {
                string cabine = string.Join(" e ", lavori.Select(l => $"Cab{l.Cabina}"));
                if (i.Lavori.Any(l => l.Treno != lavori[0].Treno)) cabine = $"{NomiFiorenza.Treno(i.Tipo, lavori[0].Treno)} {cabine}";
                IReadOnlyList<string> File(Func<Intervento, LavoroCabina, string> nome) => [.. lavori.Select(l => Path.Combine(i.CartellaDi(l), nome(i, l)))];

                documenti.Add(new(ImcFiorenzaSiteModule.ChiaveFoglio, ChiaveReport(lavori[0]), $"Report {cabine}",
                    Uniti(DelTecnico(Precompilazione.Foglio(i, lavori, nomeTecnico), "D13"), i.Abituali.Where(c => Precompilazione.Abituali.Contains(c.Key)).ToDictionary(c => c.Key, c => c.Value)), File(NomiFiorenza.Report)));
                documenti.Add(new(ImcFiorenzaSiteModule.ChiaveDdc, $"ddc/{lavori[0].Treno}", $"DDC {cabine}", Precompilazione.Ddc(i, lavori), File(NomiFiorenza.Ddc)));
                documenti.AddRange(lavori.SelectMany(l => l.Sostituzioni.Select((_, n) => new DocumentoPrevisto(ImcFiorenzaSiteModule.ChiaveNc, ChiaveNc(l, n),
                    $"NC Cab{l.Cabina}" + (l.Sostituzioni.Count == 1 ? string.Empty : $" {NomiFiorenza.RiferimentoNc(l, n)}"),
                    DelTecnico(Precompilazione.Nc(i, l, n), "D5"), [Path.Combine(i.CartellaDi(l), NomiFiorenza.Nc(i, l, n))]))));
            }
            return documenti;
        }

        internal const string PrefissoReport = "report/";

        internal static string ChiaveReport(LavoroCabina l) => PrefissoReport + l.Treno;

        /// <summary>La chiave della NC di un apparato sostituito, da zero.</summary>
        internal static string ChiaveNc(LavoroCabina l, int n) => $"nc/{l.Treno}/{l.Cabina}" + (n == 0 ? string.Empty : $"/{n + 1}");

        /// <summary>Le correzioni che il tecnico ha già fatto a mano su questo documento.</summary>
        public static IReadOnlyDictionary<string, string> Correzioni(Intervento i, DocumentoPrevisto d) =>
            i.Correzioni.GetValueOrDefault(d.Chiave) ?? new Dictionary<string, string>();

        /// <summary>L'impronta di tutto ciò che si scrive nel documento: cambia se cambia un dato, una correzione o il tecnico.</summary>
        public static string ImprontaDati(Intervento i, DocumentoPrevisto d, ProfiloFiorenza profilo)
        {
            ArgumentNullException.ThrowIfNull(profilo);
            var testo = new StringBuilder(profilo.Manutentore);
            foreach (var (campo, valore) in Uniti(d.Dati, Correzioni(i, d)).OrderBy(v => v.Key, StringComparer.Ordinal)) testo.Append('\0').Append(campo).Append('\0').Append(valore);
            return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(testo.ToString())));
        }

        /// <summary>Tocca il disco: fuori dal thread UI.</summary>
        public static StatoDocumento Stato(Intervento i, DocumentoPrevisto d, string work, string improntaDati)
        {
            bool superato = false, firmato = false;
            foreach (string relativo in d.File)
            {
                if (!File.Exists(Path.Combine(work, relativo))) return StatoDocumento.Mancante;
                var fatto = i.Generati.FirstOrDefault(g => string.Equals(g.Key, relativo, StringComparison.OrdinalIgnoreCase)).Value;
                // Un file che non è nato qui, messo a mano con il nome giusto, vale come uno firmato.
                if (fatto is null || fatto.Impronta != AllegatiMail.Impronta(Path.Combine(work, relativo))) firmato = true;
                if (fatto is not null && fatto.Dati != improntaDati) superato = true;
            }
            return (firmato, superato) switch
            {
                (true, true) => StatoDocumento.FirmatoSuperato,
                (true, false) => StatoDocumento.Firmato,
                (false, true) => StatoDocumento.Superato,
                _ => StatoDocumento.Pronto,
            };
        }

        /// <summary>Tutti i campi del modello: ciò che c'è scritto di suo, poi i dati dell'intervento, poi le correzioni del tecnico.</summary>
        public static IReadOnlyDictionary<string, string> Valori(ModelloAperto modello, Intervento i, DocumentoPrevisto d, ProfiloFiorenza profilo)
        {
            ArgumentNullException.ThrowIfNull(modello);
            var scritti = Uniti(d.Dati, Correzioni(i, d));
            return modello.Campi.ToDictionary(c => c.Id, c => scritti.TryGetValue(c.Id, out var valore) && Ammesso(c, valore) ? valore : c.Partenza(profilo));
        }

        /// <summary>Una voce che nel menu del modello non c'è non si può scegliere.</summary>
        internal static bool Ammesso(CampoDocumento campo, string valore) => campo.Tipo != TipoCampo.Scelta || campo.Scelte.Contains(valore);

        private static Dictionary<string, string> Uniti(IReadOnlyDictionary<string, string> dati, IReadOnlyDictionary<string, string> correzioni)
        {
            var uniti = dati.ToDictionary(v => v.Key, v => v.Value);
            foreach (var (campo, valore) in correzioni) uniti[campo] = valore;
            return uniti;
        }
    }
}
