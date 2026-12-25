using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Componenti
{
    /// <summary>
    /// Ricava il catalogo di una famiglia di treni dal suo file Excel, come fa il file stesso quando si apre: i menu a tendina del foglio «Rapporto di
    /// non Conformità» prendono i nomi dalla colonna «Descrizione Prodotto» dei fogli <c>Rapporto1_1</c> e <c>Rapporto1_2</c>, e scegliendone uno il PN
    /// arriva dalla colonna «Part Number Prodotto» della stessa riga (PROJECT_MEMORY.md §6.1-nonagies-quinquies).
    ///
    /// <para>
    /// <b>Un apparato ha un PN solo, quello del menu.</b> Il foglio <c>ATTREZZAGGIO_HW</c> ne elenca altri per la stessa posizione, ma li segna non validi
    /// (<c>FL_VALIDO</c> = «N»): non si leggono, e così i numeri di serie.
    /// </para>
    /// </summary>
    internal static class EstrattoreCatalogo
    {
        private const string ColonnaNome = "Descrizione Prodotto", ColonnaPn = "Part Number Prodotto";

        /// <summary>I fogli dei nomi, con la prima riga di apparati: nel primo la riga 2 è il treno.</summary>
        private static readonly (string Foglio, int PrimaRiga)[] Elenchi = [("Rapporto1_1", 3), ("Rapporto1_2", 2)];

        /// <summary>Le voci che il menu offre in cima e che non sono pezzi: il foglio ne scrive «###» in PN e seriali.</summary>
        private static readonly string[] SenzaPezzo = ["NULLA RISCONTRATO", "CABLAGGIO"];

        /// <summary>Come <see cref="Estrai"/>, da un file: si legge soltanto, anche se Excel lo tiene aperto.</summary>
        /// <exception cref="InvalidDataException">Non è un file di questi; il messaggio dice quale e perché.</exception>
        public static CatalogoComponenti Leggi(string percorso)
        {
            using var flusso = new FileStream(percorso, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            byte[] contenuto = new byte[flusso.Length];
            flusso.ReadExactly(contenuto);
            try { return Estrai(CartellaXls.Leggi(contenuto)); }
            catch (InvalidDataException ex) { throw new InvalidDataException($"«{Path.GetFileName(percorso)}»: {ex.Message}", ex); }
        }

        /// <summary>Il catalogo della famiglia del treno che c'è scritto nel file, qualunque sia il nome del file.</summary>
        /// <exception cref="InvalidDataException">Non è uno di questi file; il messaggio si mostra così com'è.</exception>
        public static CatalogoComponenti Estrai(CartellaXls file)
        {
            ArgumentNullException.ThrowIfNull(file);
            var primo = file.Foglio(Elenchi[0].Foglio) ?? throw new InvalidDataException($"manca il foglio «{Elenchi[0].Foglio}»");
            string veicolo = Pulito(primo[2, Colonna(primo, Elenchi[0].Foglio, ColonnaNome)]);
            if (Famiglie.Di(veicolo) is not { } famiglia) throw new InvalidDataException("non si capisce di quale treno è il file");

            var voci = Speciali(file, famiglia).ToList();
            var avvisi = new List<string>();
            foreach (var (nome, primaRiga) in Elenchi)
            {
                var foglio = file.Foglio(nome) ?? throw new InvalidDataException($"manca il foglio «{nome}»");
                int colonnaNome = Colonna(foglio, nome, ColonnaNome), colonnaPn = Colonna(foglio, nome, ColonnaPn);
                for (int riga = primaRiga; foglio[riga, colonnaNome].Trim().Length > 0; riga++) // come il menu: fino alla prima riga vuota
                {
                    string apparato = Pulito(foglio[riga, colonnaNome]), pn = Pulito(foglio[riga, colonnaPn]);
                    if (pn.Length == 0)
                    {
                        avvisi.Add($"«{apparato}» non ha PN: non si può scegliere");
                        continue;
                    }
                    voci.Add(new(apparato, pn, famiglia));
                }
            }
            return voci.Any(v => !v.Speciale) ? new CatalogoComponenti(famiglia, voci, avvisi) : throw new InvalidDataException("nel file non c'è nessun apparato");
        }

        /// <summary>Solo se il file le ha davvero: l'elenco di partenza del menu è nel foglio stesso.</summary>
        private static IEnumerable<VoceComponente> Speciali(CartellaXls file, FamigliaTreni famiglia)
        {
            if (file.Fogli.FirstOrDefault(f => f.StartsWith("Rapporto di non Conformit", StringComparison.OrdinalIgnoreCase)) is not { } nome || file.Foglio(nome) is not { } foglio) return [];
            const int Elenco = 12; // la colonna L
            var presenti = Enumerable.Range(1, foglio.UltimaRiga).Select(r => Pulito(foglio[r, Elenco])).ToHashSet(StringComparer.OrdinalIgnoreCase);
            return SenzaPezzo.Where(presenti.Contains).Select(v => new VoceComponente(v, VoceComponente.SenzaCodice, famiglia));
        }

        private static int Colonna(FoglioXls foglio, string nome, string intestazione) =>
            foglio.Colonna(intestazione) is > 0 and var colonna ? colonna : throw new InvalidDataException($"nel foglio «{nome}» manca la colonna «{intestazione}»");

        /// <summary>Il nome resta com'è nel menu, spazi doppi compresi; si tolgono solo quelli attorno.</summary>
        private static string Pulito(string testo) => testo.Replace('\u00A0', ' ').Trim();
    }
}
