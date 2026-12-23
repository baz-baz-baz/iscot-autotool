using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PersonalAutomationTool.Sites.ImcFiorenza.Lavoro;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Interventi
{
    /// <summary>Quante cartelle LOG e DUMP sono nate e quante c'erano già.</summary>
    /// <param name="CreateIn">Le cartelle dei treni in cui ne è nata almeno una.</param>
    /// <param name="DaAprire">Quella del treno; «work» se i treni sono due.</param>
    public sealed record EsitoCreazione(int Create, int Esistenti, IReadOnlyList<string> CreateIn, string DaAprire);

    /// <summary>
    /// Scrive in «work» le cartelle di un <see cref="PianoIntervento"/>. Crea soltanto: ciò che c'è già non si tocca, quindi rifarlo dopo
    /// un errore completa quello che manca. Tocca il disco: fuori dal thread UI.
    /// </summary>
    public static class CreazioneCartelle
    {
        /// <exception cref="IOException">«work» non è raggiungibile, o una cartella non si può creare (es. c'è un file con quel nome).</exception>
        /// <exception cref="UnauthorizedAccessException">Permessi mancanti.</exception>
        public static EsitoCreazione Esegui(CartellaWork work, IReadOnlyList<CartellaPrevista> cartelle)
        {
            ArgumentNullException.ThrowIfNull(work);
            ArgumentNullException.ThrowIfNull(cartelle);
            if (work.Assicura() == StatoWork.NonRaggiungibile)
                throw new IOException($"La cartella work non è raggiungibile: {work.Percorso}.");

            string radice = work.Percorso;
            int esistenti = 0;
            var createIn = new List<string>();
            foreach (var madre in cartelle)
            {
                foreach (string sotto in madre.Sottocartelle)
                {
                    string percorso = Path.Combine(radice, madre.Nome, sotto);
                    if (Directory.Exists(percorso))
                    {
                        esistenti++;
                        continue;
                    }
                    Directory.CreateDirectory(percorso); // con lei nasce la cartella del treno
                    createIn.Add(madre.Nome);
                }
            }
            return new EsitoCreazione(createIn.Count, esistenti, [.. createIn.Distinct()], cartelle.Count == 1 ? Path.Combine(radice, cartelle[0].Nome) : radice);
        }

        /// <summary>Quali cartelle del piano ci sono già, madri e sottocartelle, con il percorso dentro «work». Non lancia.</summary>
        public static IReadOnlySet<string> Presenti(string radice, IReadOnlyList<CartellaPrevista> cartelle) =>
            cartelle.Select(c => c.Nome).Concat(Sottocartelle(cartelle))
                .Where(c => Directory.Exists(Path.Combine(radice, c)))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

        /// <summary>Le cartelle LOG e DUMP con il percorso dentro «work», es. <c>ETR421_018FNM\SR… LOG …</c>.</summary>
        internal static IEnumerable<string> Sottocartelle(IEnumerable<CartellaPrevista> cartelle) =>
            cartelle.SelectMany(c => c.Sottocartelle.Select(s => Path.Combine(c.Nome, s)));
    }
}
