using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PersonalAutomationTool.Sites.ImcFiorenza.Condivisi;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Componenti
{
    /// <summary>
    /// <c>componenti_fiorenza.db</c>: i cataloghi di tutte le famiglie di treni in un file solo, una riga per apparato con la sua famiglia, il nome e il
    /// PN. Niente numeri di serie. Un file a cui manca una famiglia, o con una riga sbagliata, si rifiuta per intero: due cataloghi a metà non servono.
    /// </summary>
    internal static class DatabaseComponenti
    {
        public const string Tabella = "componenti";

        private static readonly string[] Colonne = ["famiglia", "nome", "part_number"];

        private const string Ddl =
            """
            CREATE TABLE componenti (
                id          INTEGER PRIMARY KEY AUTOINCREMENT, -- l'ordine dell'elenco
                famiglia    TEXT NOT NULL,                     -- ETR_421_522 oppure ETR_521
                nome        TEXT NOT NULL,
                part_number TEXT NOT NULL,                     -- «###» per le voci che non sono un pezzo
                UNIQUE (famiglia, nome)
            );
            """;

        /// <param name="cartellaLavoro">Dove sta, per un attimo, il file di lavoro.</param>
        /// <returns>Un catalogo per ogni famiglia.</returns>
        /// <exception cref="InvalidDataException">Il file non si può usare; il messaggio dice perché.</exception>
        public static IReadOnlyDictionary<FamigliaTreni, CatalogoComponenti> Leggi(byte[] contenuto, string cartellaLavoro)
        {
            var voci = new List<VoceComponente>();
            foreach (var (id, riga) in DatabaseCondiviso.Leggi(contenuto, Tabella, Colonne, cartellaLavoro))
            {
                var (codice, nome, pn) = (riga.Valori[0].Trim(), riga.Valori[1].Trim(), riga.Valori[2].Trim());
                if (Famiglie.DaCodice(codice) is not { } famiglia) throw Sbagliata(id, $"«{codice}» non è una famiglia di treni");
                if (nome.Length == 0) throw Sbagliata(id, "manca il nome");
                if (pn.Length == 0) throw Sbagliata(id, $"«{nome}» non ha part number");
                if (voci.Any(v => v.TrainGroup == famiglia && VoceComponente.Normalizza(v.Nome) == VoceComponente.Normalizza(nome))) throw Sbagliata(id, $"«{nome}» è già nel catalogo {famiglia.Nome()}");
                voci.Add(new VoceComponente(nome, pn, famiglia));
            }
            if (Famiglie.Tutte.Where(f => !voci.Any(v => v.TrainGroup == f && !v.Speciale)).Select(f => f.Nome()).ToList() is { Count: > 0 } mancanti)
                throw new InvalidDataException($"manca il catalogo {string.Join(" e ", mancanti)}");
            return Famiglie.Tutte.ToDictionary(f => f, f => new CatalogoComponenti(f, voci.Where(v => v.TrainGroup == f)));
        }

        /// <summary>Il file da mettere nella cartella condivisa.</summary>
        public static byte[] Crea(IEnumerable<CatalogoComponenti> cataloghi) => DatabaseCondiviso.Crea(Ddl, (connessione, transazione) =>
        {
            foreach (var voce in cataloghi.OrderBy(c => c.Famiglia).SelectMany(c => c.Voci))
                DatabaseCondiviso.Esegui(connessione, transazione, $"INSERT INTO {Tabella} ({string.Join(", ", Colonne)}) VALUES ($famiglia, $nome, $pn);",
                    ("$famiglia", voce.TrainGroup.Codice()), ("$nome", voce.Nome), ("$pn", voce.Pn));
        });

        private static InvalidDataException Sbagliata(long id, string motivo) => new($"tabella «{Tabella}», riga con id {id}: {motivo}");
    }
}
