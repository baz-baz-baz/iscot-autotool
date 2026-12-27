using System.Collections.Generic;
using System.Linq;
using PersonalAutomationTool.Sites.ImcFiorenza.Interventi;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Documenti
{
    /// <summary>Il foglio di lavoro Hitachi (Excel con macro, che il programma non esegue mai).</summary>
    public sealed class FoglioLavoro() : ModuloExcel(Schema)
    {
        internal static readonly SchemaModulo Schema = new("foglio di lavoro", "Modulo", "B1:L54", ".xlsm")
        {
            ConTimbro = true,
            Celle =
            [
                new("J2:L2", "Service Request"),
                new("K3:L3", "Data"),
                new("H7:L8", "Nome e contatto telefonico cliente"),
                new("D10:G11", "Tipo rotabile e matricola"),
                new("H10:J11", "Documento di riferimento STS"),
                new("K10:L11", "Revisione"),
                new("B13:C14", "Numero di telefono"),
                new("D13:G14", "Nome manutentore, matricola e abilitazione") { DalProfilo = p => p.Manutentore },
                new("H13:L14", "Deposito / officina riparazione"),
                new("D18:G19", "SW SSB"),
                new("H18:J19", "Tipo di intervento"),
                new("K18:L19", "Data avaria"),
                new("B21:H23", "Sintomo e descrizione avaria", TipoCampo.TestoLungo),
                new("J21", "Codice errore MIM: CT, prima colonna"),
                new("L21", "Codice errore MIM: CT, seconda colonna"),
                new("J22", "Codice errore MIM: PC, prima colonna"),
                new("L22", "Codice errore MIM: PC, seconda colonna"),
                new("J23", "Codice errore MIM: CE, prima colonna"),
                new("L23", "Codice errore MIM: CE, seconda colonna"),
                new("E24:L24", "OdL e/o richiesta NR"),
                new("B28:F35", "Analisi e descrizione dettagliata dell'intervento", TipoCampo.TestoLungo),
                new("G28:H28", "Data inizio"),
                new("I28:J28", "Data fine"),
                new("K28:L28", "Giorni effettivi"),
                new("G30:H30", "Ora inizio"),
                new("I30:J30", "Ora fine"),
                new("K30:L30", "Tempo effettivo"),
                new("G31:L35", "Riquadro sotto gli orari", TipoCampo.TestoLungo),
                .. Enumerable.Range(40, 3).SelectMany(r => new CellaModulo[]
                {
                    new($"B{r}:C{r}", $"Componente {r - 39}: descrizione"),
                    new($"D{r}:E{r}", $"Componente {r - 39} rimosso: part number"),
                    new($"F{r}:G{r}", $"Componente {r - 39} rimosso: serial number"),
                    new($"H{r}:I{r}", $"Componente {r - 39} installato: part number"),
                    new($"J{r}:K{r}", $"Componente {r - 39} installato: serial number"),
                    new($"L{r}", $"Componente {r - 39} installato: revisione"),
                }),
                .. Enumerable.Range(45, 2).SelectMany(r => new CellaModulo[]
                {
                    new($"C{r}:D{r}", $"Strumento {r - 44}: tipo"),
                    new($"G{r}:H{r}", $"Strumento {r - 44}: numero di serie"),
                    new($"K{r}:L{r}", $"Strumento {r - 44}: data scadenza"),
                }),
                new("B49:L52", "Note aggiuntive", TipoCampo.TestoLungo),
            ],
            Menu = new Dictionary<string, string>
            {
                ["B7"] = "Cliente / WBS",
                ["B10"] = "Tipo di lavorazione",
                ["B18"] = "Sottosistema SSB",
            },
            Etichette = new Dictionary<string, string>
            {
                ["E1"] = "FOGLIO DI LAVORO", ["J1"] = "Service Request", ["J3"] = "Data:", ["B6"] = "CLIENTE / WBS", ["H6"] = "Nome e Contatto Telefonico Cliente",
                ["B9"] = "Tipo di lavorazione", ["D9"] = "Tipo Rotabile-Matricola", ["H9"] = "Doc. di riferimento STS", ["K9"] = "Revisione",
                ["B12"] = "Numero di telefono", ["D12"] = "Nome Manutentore-Matr./Abilitazione", ["H12"] = "Deposito /Officina Riparazione",
                ["B17"] = "Sottosistema SSB", ["D17"] = "SW SSB", ["H17"] = "TIPO DI INTERVENTO", ["K17"] = "DATA AVARIA",
                ["B20"] = "Sintomo e Descrizione Avaria", ["I20"] = "Codice Errore MIM", ["I21"] = "CT:", ["K21"] = "CT:", ["I22"] = "PC:", ["K22"] = "PC:",
                ["I23"] = "CE:", ["K23"] = "CE:", ["G27"] = "Data Inizio", ["I27"] = "Data Fine", ["K27"] = "Giorni Effettivi",
                ["G29"] = "Ora inizio", ["I29"] = "Ora Fine", ["K29"] = "Tempo Effettivo", ["D38"] = "Componente Rimosso", ["H38"] = "Componente Installato",
                ["B45"] = "Tipo:", ["E45"] = "Numero di serie:", ["I45"] = "Data Scadenza:", ["B47"] = "NOTE AGGIUNTIVE",
            },
        };

        internal static readonly ComponentiDocumento Apparati = new("D10",
            [.. Enumerable.Range(40, Precompilazione.RigheApparati).Select(r => new RigaApparato($"B{r}", $"D{r}", $"H{r}", $"F{r}", $"J{r}", $"L{r}"))], NomiFiorenza.ApparatoNelFoglio) { DaiDati = true };

        public override string Titolo => "Foglio di lavoro";

        public override ComponentiDocumento? Componenti => Apparati;

        public override string NomeProposto(IReadOnlyDictionary<string, string> valori) =>
            ModelliBlueprints.NomeFile("Foglio di lavoro", valori.GetValueOrDefault("D10"), valori.GetValueOrDefault("K3"));
    }
}
