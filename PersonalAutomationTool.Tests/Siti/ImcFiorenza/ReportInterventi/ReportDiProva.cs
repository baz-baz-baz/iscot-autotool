using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security;
using System.Text;

namespace PersonalAutomationTool.Tests.Siti.ImcFiorenza.ReportInterventi
{
    /// <summary>
    /// Un Report Interventi inventato, con la struttura di quello vero: le intestazioni, righe già scritte, il numero progressivo pronto anche sotto
    /// l'ultima, una riga più in basso con soltanto le colonne di un apparato, i menu a tendina scritti nei due modi di Excel, e altri due fogli che nessuno deve
    /// toccare: uno ha le voci dei menu.
    /// </summary>
    internal static class ReportDiProva
    {
        public const string Nome = "Report Interventi Treno Rock ETR421-521FNM 201226 08_15 Bianchi A.xlsx";

        private static readonly (string Colonna, string Testo)[] Intestazioni =
        [
            ("A", "N°"), ("B", "Data chiamata"), ("C", "Sito intervento"), ("D", "Ticket"), ("E", "Avviso / ODL"), ("F", "Cliente"), ("G", "Data intervento"), ("H", "Ora inizio"), ("I", "Ora fine"),
            ("J", "Flotta"), ("K", "Treno"), ("L", "Tipologia"), ("M", "Avaria segnalata"), ("N", "Categoria avaria"), ("O", "Scarico dati"), ("P", "Materiale"), ("Q", "Descrizione intervento"),
            ("R", "Descrizione LRU"), ("S", "S/N LRU rimossa"), ("T", "Rev"), ("U", "Descrizione LRU"), ("V", "S/N LRU installata"), ("W", "Rev"), ("X", "Tecnico"), ("Y", ""), ("Z", "Note"), ("AA", "Versione SW"),
        ];

        /// <summary>I menu: scritti nel foglio, o in un'appendice quando le voci sono altrove. La tipologia delle righe vecchie ne aveva un altro.</summary>
        private const string Menu =
            "<dataValidations count=\"4\"><dataValidation type=\"date\" sqref=\"B2:B1048576\"><formula1>1</formula1></dataValidation><dataValidation type=\"list\" sqref=\"L2 L9:L10\"><formula1>\"VECCHIA\"</formula1></dataValidation>" +
            "<dataValidation type=\"list\" sqref=\"N1 L3:L8\"><formula1>\"CORRETTIVA CON SOSTITUZIONE,CORRETTIVA SENZA SOSTITUZIONE,Manutenzione programmata\"</formula1></dataValidation><dataValidation type=\"list\" sqref=\"O2:O1048576\"><formula1>\"Si, No\"</formula1></dataValidation></dataValidations>" +
            "<extLst><ext uri=\"{CCE6A557-97BC-4b89-ADB6-D9C93CAAB3DF}\" xmlns:x14=\"http://schemas.microsoft.com/office/spreadsheetml/2009/9/main\"><x14:dataValidations count=\"3\" xmlns:xm=\"http://schemas.microsoft.com/office/excel/2006/main\">" +
            "<x14:dataValidation type=\"list\"><x14:formula1><xm:f>'Voci dei menu'!$A$1:$A$5</xm:f></x14:formula1><xm:sqref>X2:X1048576</xm:sqref></x14:dataValidation>" +
            "<x14:dataValidation type=\"list\"><x14:formula1><xm:f>'Voci dei menu'!$B$1:$B$2</xm:f></x14:formula1><xm:sqref>R2:R1048576 U2:U1048576</xm:sqref></x14:dataValidation>" +
            "<x14:dataValidation type=\"list\"><x14:formula1><xm:f>'Voci dei menu'!$C$1:$C$3</xm:f></x14:formula1><xm:sqref>J2:J1048576</xm:sqref></x14:dataValidation></x14:dataValidations></ext></extLst>";

        /// <param name="foglio">Il nome del foglio degli interventi.</param>
        /// <param name="scambiate">Le colonne D ed E sono in ordine diverso.</param>
        public static byte[] Crea(string foglio = "Interventi Service 2026", bool scambiate = false, string riga3 = "")
        {
            using var uscita = new MemoryStream();
            using (var zip = new ZipArchive(uscita, ZipArchiveMode.Create, leaveOpen: true))
            {
                void Parte(string nome, string testo)
                {
                    using var a = new StreamWriter(zip.CreateEntry(nome).Open(), new UTF8Encoding(false));
                    a.Write("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\n" + testo);
                }
                const string Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main", Rel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
                Parte("[Content_Types].xml", "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"/>");
                Parte("xl/workbook.xml", $"<workbook xmlns=\"{Main}\" xmlns:r=\"{Rel}\"><sheets><sheet name=\"Legenda\" sheetId=\"1\" r:id=\"rId1\"/><sheet name=\"{foglio}\" sheetId=\"2\" r:id=\"rId2\"/><sheet name=\"Voci dei menu\" sheetId=\"3\" r:id=\"rId3\"/></sheets></workbook>");
                Parte("xl/_rels/workbook.xml.rels", "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Target=\"worksheets/sheet1.xml\"/><Relationship Id=\"rId2\" Target=\"worksheets/sheet2.xml\"/><Relationship Id=\"rId3\" Target=\"worksheets/sheet3.xml\"/></Relationships>");
                Parte("xl/sharedStrings.xml", $"<sst xmlns=\"{Main}\"><si><t>Milano Fiorenza</t></si><si><r><t>Eseguire </t></r><r><t>ADR</t></r></si></sst>");
                Parte("xl/worksheets/sheet1.xml", $"<worksheet xmlns=\"{Main}\"><sheetData><row r=\"1\"><c r=\"A1\" t=\"inlineStr\"><is><t>Non toccare</t></is></c></row></sheetData></worksheet>");

                string[][] voci = [["Iscot - Neri B", "Altra Ditta - Verdi M", "Iscot - Verdi M.", "#N/D", " "], ["2/563062 PIASTRA PNEUMATICA N", "2/563063 PIASTRA PNEUMATICA R"], ["ETR421", "ETR521-S1", "ETR521"]];
                Parte("xl/worksheets/sheet3.xml", $"<worksheet xmlns=\"{Main}\"><sheetData>{string.Concat(Enumerable.Range(0, 5).Select(r => $"<row r=\"{r + 1}\">{string.Concat(voci.Select((v, c) => r < v.Length ? $"<c r=\"{(char)('A' + c)}{r + 1}\" t=\"inlineStr\"><is><t>{v[r]}</t></is></c>" : ""))}</row>"))}</sheetData></worksheet>");

                string Testata(string colonna, string testo) => $"<c r=\"{colonna}1\" t=\"inlineStr\"><is><t>{SecurityElement.Escape(testo)}</t></is></c>";
                var righe = new StringBuilder($"<row r=\"1\">{string.Concat(Intestazioni.Select(i => Testata(i.Colonna, scambiate && i.Colonna is "D" or "E" ? Intestazioni.First(a => a.Colonna == (i.Colonna == "D" ? "E" : "D")).Testo : i.Testo)))}</row>\n");
                righe.Append("<row r=\"2\" spans=\"1:27\" ht=\"60\"><c r=\"A2\" s=\"3\"><v>101</v></c><c r=\"B2\" s=\"4\"><v>46376</v></c><c r=\"C2\" s=\"3\" t=\"s\"><v>0</v></c><c r=\"D2\" s=\"3\"><v>1249001</v></c><c r=\"G2\" s=\"4\"><v>46376</v></c>" +
                             "<c r=\"H2\" s=\"5\"><v>0.9375</v></c><c r=\"I2\" s=\"5\"><v>5.2083333333333336E-2</v></c><c r=\"K2\" s=\"3\" t=\"inlineStr\"><is><t>Treno 17 Cab 1</t></is></c><c r=\"M2\" s=\"6\" t=\"s\"><v>1</v></c></row>\n");
                righe.Append(riga3.Length > 0 ? riga3 : "<row r=\"3\" ht=\"15\"><c r=\"A3\" s=\"3\"><v>102</v></c><c r=\"B3\" s=\"4\"/></row>");
                righe.Append("<row r=\"9\"><c r=\"A9\" s=\"3\"><v>108</v></c><c r=\"R9\" s=\"3\" t=\"inlineStr\"><is><t>solo un apparato</t></is></c></row>");
                Parte("xl/worksheets/sheet2.xml", $"<worksheet xmlns=\"{Main}\"><cols><col min=\"1\" max=\"1\" width=\"9\"/></cols><sheetData>{righe}</sheetData><autoFilter ref=\"A1:AB9\"/>{Menu}</worksheet>");
            }
            return uscita.ToArray();
        }

        public static string Parte(byte[] file, string nome)
        {
            using var zip = new ZipArchive(new MemoryStream(file), ZipArchiveMode.Read);
            using var testo = new StreamReader(zip.GetEntry(nome)!.Open());
            return testo.ReadToEnd();
        }

        /// <summary>Il report nella cartella SharePoint di prova.</summary>
        public static string SuDisco(string cartella, string nome = Nome, byte[]? contenuto = null)
        {
            string file = Path.Combine(Directory.CreateDirectory(cartella).FullName, nome);
            File.WriteAllBytes(file, contenuto ?? Crea());
            return file;
        }

        public static IEnumerable<string> Nomi(string cartella) => Directory.Exists(cartella) ? Directory.GetFiles(cartella).Select(f => Path.GetFileName(f)!).Order(StringComparer.Ordinal) : [];
    }
}
