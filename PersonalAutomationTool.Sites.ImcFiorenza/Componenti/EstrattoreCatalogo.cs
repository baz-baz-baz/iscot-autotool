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
        /// <summary>Cambia quando cambia ciò che si ricava da uno stesso file: la copia locale di una versione diversa si rifà.</summary>
        public const int Versione = 2;

        private const string ColonnaNome = "Descrizione Prodotto", ColonnaPn = "Part Number Prodotto";

        /// <summary>I fogli dei nomi, con la prima riga di apparati: nel primo la riga 2 è il treno.</summary>
        private static readonly (string Foglio, int PrimaRiga)[] Elenchi = [("Rapporto1_1", 3), ("Rapporto1_2", 2)];

        /// <summary>Le voci che il menu offre in cima e che non sono pezzi: il foglio ne scrive «###» in PN e seriali.</summary>
        private static readonly string[] SenzaPezzo = ["NULLA RISCONTRATO", "CABLAGGIO"];

        /// <param name="attesa">La famiglia di cui si vuole il catalogo.</param>
        /// <exception cref="InvalidDataException">Il file è di un'altra famiglia, o non è uno di questi; il messaggio si mostra così com'è.</exception>
        public static CatalogoComponenti Estrai(CartellaXls file, FamigliaTreni attesa, OrigineCatalogo origine)
        {
            ArgumentNullException.ThrowIfNull(file);
            var primo = file.Foglio(Elenchi[0].Foglio) ?? throw new InvalidDataException($"manca il foglio «{Elenchi[0].Foglio}»");
            string veicolo = Pulito(primo[2, Colonna(primo, Elenchi[0].Foglio, ColonnaNome)]);
            if (Famiglie.Di(veicolo) is not { } trovata) throw new InvalidDataException("non si capisce di quale treno è il file");
            if (trovata != attesa) throw new InvalidDataException($"il file è di un {trovata.Nome()} ({veicolo}), non di un {attesa.Nome()}");

            var voci = Speciali(file, attesa).ToList();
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
                    voci.Add(new(apparato, pn, attesa));
                }
            }
            return voci.Any(v => !v.Speciale) ? new CatalogoComponenti(attesa, voci, origine, avvisi) : throw new InvalidDataException("nel file non c'è nessun apparato");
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
