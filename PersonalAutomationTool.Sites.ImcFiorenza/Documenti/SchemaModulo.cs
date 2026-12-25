using System;
using System.Collections.Generic;
using System.Linq;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Documenti
{
    /// <summary>Un campo di un modulo Excel: la sua cella, unita o no.</summary>
    /// <param name="Intervallo">La cella (<c>J21</c>) o le celle unite (<c>D10:G11</c>).</param>
    internal sealed record CellaModulo(string Intervallo, string Etichetta, TipoCampo Tipo = TipoCampo.Testo)
    {
        /// <summary>La cella in alto a sinistra: è lì che Excel tiene il valore.</summary>
        public string Id { get; } = Intervallo.Split(':')[0];

        /// <inheritdoc cref="CampoDocumento.DalProfilo"/>
        public Func<ProfiloFiorenza, string>? DalProfilo { get; init; }

        /// <summary>
        /// Nel modello c'è il valore di un intervento passato, lasciato come esempio: il campo parte vuoto. In un documento con valore
        /// legale un vecchio numero di serie dimenticato sarebbe peggio di un vuoto.
        /// </summary>
        public bool Esempio { get; init; }

        /// <summary>La scritta del modulo che divide la cella con il valore, es. «N.»: non si può cancellare. Vuota per nessuna.</summary>
        public string Prefisso { get; init; } = string.Empty;

        /// <summary>La cella da cui prendere lo stile, dove quello del modello è una svista di allineamento; null per lasciare il suo.</summary>
        public string? StileDi { get; init; }
    }

    /// <summary>Com'è fatto un modulo Excel: dove stanno i campi e da che cosa si riconosce. Descrive la struttura, mai i dati del modello.</summary>
    /// <param name="Nome">Il modulo nei messaggi, al maschile: «foglio di lavoro».</param>
    /// <param name="Foglio">Il nome del foglio nel file.</param>
    /// <param name="AreaDiStampa">Le celle che Excel stampa.</param>
    /// <param name="Estensione">L'estensione del file, con il punto.</param>
    internal sealed record SchemaModulo(string Nome, string Foglio, string AreaDiStampa, string Estensione)
    {
        public required IReadOnlyList<CellaModulo> Celle { get; init; }

        /// <summary>Le scritte che dicono che il modulo è quello, ognuna nella sua cella.</summary>
        public required IReadOnlyDictionary<string, string> Etichette { get; init; }

        /// <summary>Il modulo ha il riquadro «Timbro e Firma» di ISCOT.</summary>
        public bool ConTimbro { get; init; }

        /// <summary>
        /// La cella «ISCOT» e, sulla stessa riga, quella con «Timbro e Firma», unite com'è unito il modulo. Si cercano le parole e non le
        /// coordinate; null se di coppie così non ce n'è una sola.
        /// </summary>
        public (string Etichetta, string Riquadro)? CelleTimbro(CartellaExcel excel)
        {
            var testi = excel.Celle(Foglio);
            var unioni = excel.Unioni(Foglio);
            static string Riga(string cella) => cella.TrimStart([.. Enumerable.Range('A', 26).Select(c => (char)c)]);
            string Intervallo(string cella) => unioni.FirstOrDefault(u => u.StartsWith(cella + ":", StringComparison.Ordinal)) ?? cella;
            var coppie = testi.Where(t => StessaEtichetta(t.Value, "ISCOT")).SelectMany(_ => testi.Where(t => StessaEtichetta(t.Value, "Timbro e Firma")), (iscot, timbro) => (iscot.Key, timbro.Key))
                .Where(c => Riga(c.Item1) == Riga(c.Item2)).ToList();
            return coppie.Count == 1 ? (Intervallo(coppie[0].Item1), Intervallo(coppie[0].Item2)) : null;
        }

        /// <summary>Le celle con lo stile di un'altra (<see cref="CellaModulo.StileDi"/>).</summary>
        public IReadOnlyDictionary<string, string> Stili => Celle.Where(c => c.StileDi is not null).ToDictionary(c => c.Id, c => c.StileDi!);

        /// <summary>I menu a tendina: la cella su cui poggiano e il loro nome.</summary>
        public IReadOnlyDictionary<string, string> Menu { get; init; } = new Dictionary<string, string>();

        /// <summary>Da una versione all'altra dello stesso modulo cambiano maiuscole e due punti («Ticket», «TICKET:»), non la voce.</summary>
        internal static bool StessaEtichetta(string scritta, string attesa) => string.Equals(scritta.Trim().TrimEnd(':').TrimEnd(), attesa.TrimEnd(':').TrimEnd(), StringComparison.OrdinalIgnoreCase);

        /// <summary>In che cosa il file differisce dal modulo che il programma conosce; null se è quello.</summary>
        public string? Differenza(CartellaExcel excel)
        {
            if (!excel.HaFoglio(Foglio)) return $"manca il foglio «{Foglio}».";
            var testi = excel.Celle(Foglio);
            foreach (var (cella, atteso) in Etichette)
                if (!StessaEtichetta(testi.GetValueOrDefault(cella, string.Empty), atteso)) return $"nella cella {cella} non c'è «{atteso}».";
            var unioni = excel.Unioni(Foglio);
            foreach (var cella in Celle.Where(c => c.Intervallo.Contains(':')))
                if (!unioni.Contains(cella.Intervallo)) return $"le celle {cella.Intervallo} ({cella.Etichetta}) non sono unite.";
            var menu = excel.MenuATendina(Foglio).Select(m => m.Cella).Order().ToList();
            return menu.SequenceEqual(Menu.Keys.Order()) ? null : "i menu a tendina non sono quelli attesi.";
        }
    }
}
