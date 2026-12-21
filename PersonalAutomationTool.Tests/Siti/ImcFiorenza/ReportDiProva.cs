using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ClosedXML.Excel;
using PersonalAutomationTool.Sites.ImcFiorenza.Dati;

namespace PersonalAutomationTool.Tests.Siti.ImcFiorenza
{
    /// <summary>Report interventi inventati: in memoria per le regole, su file per il lettore.</summary>
    internal static class ReportDiProva
    {
        public const string Elo0202 = "ELO_ERTMS_BL3_02.02.B06 CR2";

        /// <summary>Le righe partono dalla 2, un giorno dopo l'altro.</summary>
        public static ReportInterventi InMemoria(params (string Flotta, string Treno, string Software)[] righe) =>
            new("prova.xlsx", "impronta",
                righe.Select((r, i) => new RigaReport(i + 2, new DateOnly(2026, 1, 1).AddDays(i), r.Flotta, r.Treno, r.Software)).ToList(),
                new HashSet<int>());

        /// <summary>La stessa riga più volte.</summary>
        public static IEnumerable<(string, string, string)> Volte(int quante, string flotta, string treno, string software) =>
            Enumerable.Repeat((flotta, treno, software), quante);

        /// <summary>
        /// Un .xlsx come quello vero: colonne in mezzo che non servono, il foglio «Treni», un filtro che nasconde le righe,
        /// date vere e date scritte come testo, righe solo numerate in fondo. Senza DATA INTERVENTO c'è la DATA CHIAMATA.
        /// </summary>
        public static string SuFile(string cartella, string nome, params (object? Data, string Flotta, string Treno, string Software)[] righe)
        {
            using var libro = new XLWorkbook();
            var foglio = libro.AddWorksheet("Interventi Service");
            string[] titoli = ["N°", "DATA CHIAMATA", "SITO INTERVENTO", "DATA INTERVENTO", "ETR421\nETR521 - S1\nETR621\nETR521", "SN", "NOTE", "VERSIONE SW PRESENTE"];
            for (int c = 0; c < titoli.Length; c++) foglio.Cell(1, c + 1).Value = titoli[c];

            for (int i = 0; i < righe.Length; i++)
            {
                var (data, flotta, treno, software) = righe[i];
                int riga = i + 2;
                foglio.Cell(riga, 1).Value = i + 1;
                if (data is DateTime vera) foglio.Cell(riga, 4).Value = vera;
                else if (data is string scritta) foglio.Cell(riga, 4).Value = scritta;
                else foglio.Cell(riga, 2).Value = new DateTime(2026, 3, 9);
                foglio.Cell(riga, 5).Value = flotta;
                foglio.Cell(riga, 6).Value = treno;
                foglio.Cell(riga, 7).Value = "non importa";
                foglio.Cell(riga, 8).Value = software;
                foglio.Row(riga).Hide();
            }

            for (int i = 0; i < 3; i++) foglio.Cell(righe.Length + 2 + i, 1).Value = righe.Length + 1 + i;

            var treni = libro.AddWorksheet("Treni");
            for (int t = 1; t <= 80; t++) treni.Cell(t, 1).Value = $"Treno {t:D2} Cab 1";

            string percorso = Path.Combine(cartella, nome);
            libro.SaveAs(percorso);
            return percorso;
        }
    }
}
