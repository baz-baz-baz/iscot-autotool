using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;

namespace PersonalAutomationTool.Tests.Siti.ImcFiorenza.Documenti
{
    /// <summary>
    /// Modelli costruiti dai test. Quelli veri contengono nomi e numeri di telefono e non stanno nel repository: qui si imitano la
    /// struttura del foglio Excel e una pagina PDF qualunque.
    /// </summary>
    internal static class ModelliFinti
    {
        private const string Principale = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        private const string Relazioni = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        private const string Tipo = "http://schemas.openxmlformats.org/package/2006/relationships";

        /// <summary>Le parti di un .xlsm con due celle unite, un menu a tendina, una macro finta e un logo finto.</summary>
        public static Dictionary<string, byte[]> Parti()
        {
            static byte[] Testo(string t) => new UTF8Encoding(false).GetBytes(t);
            return new Dictionary<string, byte[]>
            {
                ["xl/workbook.xml"] = Testo($"<workbook xmlns=\"{Principale}\" xmlns:r=\"{Relazioni}\"><sheets><sheet name=\"Modulo\" sheetId=\"1\" r:id=\"rId1\"/><sheet name=\"Tabelle\" sheetId=\"2\" r:id=\"rId2\"/></sheets></workbook>"),
                ["xl/_rels/workbook.xml.rels"] = Testo($"<Relationships xmlns=\"{Tipo}\"><Relationship Id=\"rId1\" Type=\"x\" Target=\"worksheets/sheet1.xml\"/><Relationship Id=\"rId2\" Type=\"x\" Target=\"worksheets/sheet2.xml\"/></Relationships>"),
                ["xl/sharedStrings.xml"] = Testo($"<sst xmlns=\"{Principale}\"><si><t>Etichetta</t></si><si><r><t>Valore </t></r><r><t>iniziale</t></r></si><si><t>GARANZIA</t></si><si><t>EXTRA</t></si></sst>"),
                ["xl/worksheets/sheet1.xml"] = Testo($"<worksheet xmlns=\"{Principale}\" xmlns:r=\"{Relazioni}\" xmlns:xdr=\"http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing\"><sheetData>" +
                    "<row r=\"1\"><c r=\"A1\" s=\"3\" t=\"s\"><v>0</v></c><c r=\"B1\" s=\"7\" t=\"s\"><v>1</v></c><c r=\"C1\" s=\"7\"/></row><row r=\"10\"><c r=\"B10\" s=\"9\"/><c r=\"B100\" s=\"1\"/></row></sheetData>" +
                    "<mergeCells count=\"1\"><mergeCell ref=\"B1:C1\"/></mergeCells><legacyDrawing r:id=\"rId3\"/><controls><control shapeId=\"1252\" r:id=\"rId4\" name=\"Drop Down 1\"><controlPr><anchor><from><xdr:col>1</xdr:col><xdr:colOff>5</xdr:colOff><xdr:row>9</xdr:row></from></anchor></controlPr></control></controls></worksheet>"),
                ["xl/worksheets/_rels/sheet1.xml.rels"] = Testo($"<Relationships xmlns=\"{Tipo}\"><Relationship Id=\"rId3\" Type=\"x\" Target=\"../drawings/vmlDrawing1.vml\"/><Relationship Id=\"rId4\" Type=\"x\" Target=\"../ctrlProps/ctrlProp1.xml\"/></Relationships>"),
                ["xl/worksheets/sheet2.xml"] = Testo($"<worksheet xmlns=\"{Principale}\"><sheetData><row r=\"32\"><c r=\"B32\" t=\"s\"><v>2</v></c></row><row r=\"33\"><c r=\"B33\" t=\"s\"><v>3</v></c></row></sheetData></worksheet>"),
                ["xl/ctrlProps/ctrlProp1.xml"] = Testo("<formControlPr xmlns=\"http://schemas.microsoft.com/office/spreadsheetml/2009/9/main\" objectType=\"Drop\" fmlaRange=\"Tabelle!$B$31:$B$33\" sel=\"2\" val=\"0\"/>"),
                ["xl/drawings/vmlDrawing1.vml"] = Testo("<xml xmlns:v=\"v\" xmlns:x=\"x\"><v:shape id=\"_x0000_s1252\"><x:Sel>2</x:Sel></v:shape><v:shape id=\"_x0000_s1299\"><x:Sel>2</x:Sel></v:shape></xml>"),
                ["xl/vbaProject.bin"] = [0xD0, 0xCF, 0x11, 0xE0, 1, 2, 3],
                ["xl/media/image1.jpeg"] = [0xFF, 0xD8, 9, 8, 7],
            };
        }

        public static byte[] Xlsm(Dictionary<string, byte[]>? parti = null)
        {
            var uscita = new MemoryStream();
            using (var zip = new ZipArchive(uscita, ZipArchiveMode.Create, leaveOpen: true))
            {
                foreach (var (nome, dati) in parti ?? Parti())
                {
                    using var voce = zip.CreateEntry(nome).Open();
                    voce.Write(dati);
                }
            }
            return uscita.ToArray();
        }

        public static Dictionary<string, byte[]> Estrai(byte[] xlsm)
        {
            using var zip = new ZipArchive(new MemoryStream(xlsm), ZipArchiveMode.Read);
            return zip.Entries.ToDictionary(v => v.FullName, v =>
            {
                using var flusso = v.Open();
                var copia = new MemoryStream();
                flusso.CopyTo(copia);
                return copia.ToArray();
            });
        }

        /// <summary>Un PDF di una pagina A4 con un rettangolo grigio e, se indicato, un quadrato nero in più.</summary>
        /// <returns>Il file, la posizione dell'indice e il numero del primo oggetto libero.</returns>
        public static (byte[] Pdf, long Indice, int Libero) Pdf(string disegnoInPiu = "")
        {
            string disegno = $"0.8 g 50 700 200 60 re f {disegnoInPiu}";
            string[] oggetti =
            [
                "<</Type/Catalog/Pages 2 0 R>>",
                "<</Type/Pages/Kids[3 0 R]/Count 1>>",
                "<</Type/Page/Parent 2 0 R/MediaBox[0 0 595.32 841.92]/Contents 4 0 R/Resources<</Font<<>>>>>>",
                $"<</Length {disegno.Length}>>\nstream\n{disegno}\nendstream",
            ];
            var testo = new StringBuilder("%PDF-1.7\n");
            var posizioni = new List<int>();
            for (int i = 0; i < oggetti.Length; i++)
            {
                posizioni.Add(testo.Length);
                testo.Append($"{i + 1} 0 obj\n{oggetti[i]}\nendobj\n");
            }
            int indice = testo.Length;
            testo.Append("xref\n0 5\n0000000000 65535 f \n");
            foreach (int p in posizioni) testo.Append($"{p:D10} 00000 n \n");
            testo.Append($"trailer\n<</Size 5/Root 1 0 R>>\nstartxref\n{indice}\n%%EOF\n");
            return (Encoding.Latin1.GetBytes(testo.ToString()), indice, 5);
        }
    }
}
