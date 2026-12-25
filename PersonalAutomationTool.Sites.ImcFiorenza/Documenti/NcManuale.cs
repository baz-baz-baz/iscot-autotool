using System.Collections.Generic;
using System.Globalization;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Documenti
{
    /// <summary>
    /// Il rapporto di non conformità di cantiere, «NC manuale» (Excel senza macro). Il modello in Blueprints è un rapporto già compilato:
    /// restano le voci uguali per ogni intervento — luogo, ente tecnico, posizione — e il resto parte vuoto
    /// (<see cref="CellaModulo.Esempio"/>). Data e tempo sono valori veri di Excel, non testo: li scrive per esteso il formato della cella.
    /// </summary>
    public sealed class NcManuale() : ModuloExcel(Schema)
    {
        internal static readonly SchemaModulo Schema = new("rapporto di non conformità", "Piastra Pneu.", "A1:F12", ".xlsx")
        {
            Celle =
            [
                new("F1", "Numero del rapporto") { Prefisso = "N." },
                new("A3:B3", "Tempo effettivo intervento", TipoCampo.Ora) { Esempio = true },
                new("C3", "Luogo"),
                new("D3", "Ticket") { Esempio = true },
                new("E3", "Veicolo") { Esempio = true },
                new("F3", "Numero del veicolo") { Esempio = true },
                new("A5:B5", "Data", TipoCampo.Data) { Esempio = true },
                new("C5", "Ente tecnico"),
                new("D5:F5", "Tecnico MIS/CNT") { Esempio = true, DalProfilo = p => p.Tecnico },
                new("A7:F7", "Descrizione della non conformità", TipoCampo.TestoLungo) { Esempio = true },
                new("A11", "Posizione"),
                new("B11", "Descrizione apparato") { Esempio = true },
                // Nel modello è l'unica della riga con il testo in basso: per il resto (bordi, carattere, a capo) è uguale a F11.
                new("C11", "Part number") { Esempio = true, StileDi = "F11" },
                new("D11", "Componente rimosso: serial number") { Esempio = true },
                new("E11", "Componente installato: serial number") { Esempio = true },
                new("F11", "Componente installato: revisione HW") { Esempio = true },
            ],
            Etichette = new Dictionary<string, string>
            {
                ["C1"] = "RAPPORTO DI NON CONFORMITA' DI CANTIERE", ["A2"] = "TEMPO EFFETTIVO INTERVENTO:", ["C2"] = "LUOGO:", ["D2"] = "Ticket",
                ["E2"] = "VEICOLO:", ["F2"] = "N°.", ["A4"] = "DATA", ["C4"] = "ENTE TECNICO", ["D4"] = "TECNICO MIS/CNT",
                ["A6"] = "INTERVENTO DI MANUTENZIONE:  DESCRIZIONE NON CONFORMITA'", ["B9"] = "Componente Rimosso / Removed Component",
                ["E9"] = "Componente Installato / Installed Component", ["A10"] = "Posizione", ["B10"] = "Descrizione Apparato",
                ["C10"] = "Part Number", ["D10"] = "Serial Number", ["E10"] = "Serial Number", ["F10"] = "Rew HW",
            },
        };

        internal static readonly ComponentiDocumento Apparati = new("E3", [new RigaApparato("B11", "C11", PnInstallato: null, "D11", "E11", "F11")]);

        public override string Titolo => "NC manuale";

        public override ComponentiDocumento? Componenti => Apparati;

        public override string NomeProposto(IReadOnlyDictionary<string, string> valori) =>
            ModelliBlueprints.NomeFile("NC manuale", valori.GetValueOrDefault("E3"), valori.GetValueOrDefault("F3"),
                DataOra.Data(valori.GetValueOrDefault("A5") ?? string.Empty)?.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture));
    }
}
