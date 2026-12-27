using System;
using System.Collections.Generic;
using System.Linq;
using PersonalAutomationTool.Sites.ImcFiorenza.Componenti;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Documenti
{
    /// <summary>I campi di un documento che parlano di un apparato sostituito.</summary>
    /// <param name="Nome">La descrizione dell'apparato.</param>
    /// <param name="Pn">Il part number, quello rimosso se il documento ne vuole due.</param>
    /// <param name="PnInstallato">Il part number installato; null se il documento ne vuole uno solo.</param>
    public sealed record RigaApparato(string Nome, string Pn, string? PnInstallato, string SerialRimosso, string SerialInstallato, string Revisione)
    {
        /// <summary>Quelli che si scrivono a mano, leggendoli sull'apparato.</summary>
        public IReadOnlyList<string> DallaTarghetta => [SerialRimosso, SerialInstallato, Revisione];

        public IEnumerable<string> Tutti => [Nome, Pn, .. PnInstallato is null ? Array.Empty<string>() : [PnInstallato], .. DallaTarghetta];
    }

    /// <summary>Dove un documento dice quali apparati si sono sostituiti, e su quale treno: serve a scegliere il catalogo e a controllarli. Funzioni pure.</summary>
    /// <param name="Treno">Il campo da cui si capisce di quale famiglia è il treno.</param>
    /// <param name="Righe">Una per apparato, nell'ordine del documento.</param>
    /// <param name="Scrivi">Il nome del catalogo come lo vuole questo documento; null se è lo stesso.</param>
    public sealed record ComponentiDocumento(string Treno, IReadOnlyList<RigaApparato> Righe, Func<string, string>? Scrivi = null)
    {
        /// <summary>Aperto da un intervento, nome e PN si leggono soltanto: si scelgono nei suoi «Dati», e sopra la pagina non c'è il riquadro per cercarli.</summary>
        public bool DaiDati { get; init; }

        internal string NomeScritto(string nome) => Scrivi?.Invoke(nome) ?? nome;

        /// <summary>Il primo apparato che in questo documento non può stare: perché, e in quali campi. Null se vanno bene tutti.</summary>
        internal (string Motivo, IReadOnlyList<string> Campi)? Problema(IReadOnlyDictionary<string, string> valori, Func<FamigliaTreni, CatalogoComponenti?> cataloghi)
        {
            string Letto(string campo) => (valori.GetValueOrDefault(campo) ?? string.Empty).Trim();
            var famiglia = Famiglie.Di(Letto(Treno));
            foreach (var riga in Righe)
            {
                if (ControlloApparati.Problema(cataloghi, famiglia, Letto(riga.Nome), Letto(riga.Pn), Scrivi) is { } motivo) return (motivo, famiglia is null ? [Treno] : [riga.Nome, riga.Pn]);
                if (riga.PnInstallato is { } installato && Letto(installato).Length > 0 && ControlloApparati.Problema(cataloghi, famiglia, Letto(riga.Nome), Letto(installato), Scrivi) is { } altro)
                    return ($"P/N installato: {altro}", famiglia is null ? [Treno] : [installato]);
            }
            return null;
        }
    }
}
