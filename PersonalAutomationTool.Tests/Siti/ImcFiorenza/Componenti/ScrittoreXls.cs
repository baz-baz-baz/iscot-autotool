using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using PersonalAutomationTool.Sites.ImcFiorenza.Componenti;

namespace PersonalAutomationTool.Tests.Siti.ImcFiorenza.Componenti
{
    /// <summary>
    /// Scrive piccoli <c>.xls</c> inventati, con la forma degli export del cantiere: i file veri non stanno nel repository. Un testo di sole cifre
    /// diventa un numero, come fa Excel.
    /// </summary>
    internal static class ScrittoreXls
    {
        private const string Rapporto = "Rapporto di non Conformità";

        /// <summary>Un export con i suoi apparati: i primi nel primo elenco, gli altri nel secondo.</summary>
        /// <param name="treno">La prima riga del primo elenco, es. «ETR521CAB1FNM_001».</param>
        /// <param name="nonValidi">Altri PN della stessa posizione, che il file segna non validi, es. («FOGLIO1_1POS02», «X.1»).</param>
        public static List<(string Nome, string[][] Righe)> Export(string treno, (string Nome, string Pn)[] primi, (string Nome, string Pn)[]? secondi = null, (string Posizione, string Pn)[]? nonValidi = null)
        {
            string[] testata = ["Part Number Prodotto", "Serial Number Prodotto", "Rev", "Descrizione Prodotto"];
            string[] Riga((string Nome, string Pn) voce) => [voce.Pn, "MATRICOLA-SEGRETA", "01", voce.Nome];
            return
            [
                ("Rapporto1_1", [testata, Riga((treno, "0")), .. primi.Select(Riga)]),
                ("Rapporto1_2", [testata, .. (secondi ?? []).Select(Riga)]),
                ("ATTREZZAGGIO_HW", [["ID", "DS_ORDINE", "PN_FIGLIO", "FL_VALIDO"], .. (nonValidi ?? []).Select((a, n) => new[] { $"{n + 1}", a.Posizione, a.Pn, "N" })]),
                (Rapporto, [[], ["", "", "", "", "", "", "", "", "", "", "", "NULLA RISCONTRATO"], ["", "", "", "", "", "", "", "", "", "", "", "CABLAGGIO"]]),
            ];
        }

        public static byte[] Scrivi(IReadOnlyList<(string Nome, string[][] Righe)> fogli, bool cifrato = false, bool passwordSbagliata = false, bool piccolo = false, int limite = 8224) =>
            Contenitore(Flusso(fogli, cifrato, passwordSbagliata, limite), piccolo);

        // ------------------------------------------------------------------ i record di Excel

        private static byte[] Flusso(IReadOnlyList<(string Nome, string[][] Righe)> fogli, bool cifrato, bool passwordSbagliata, int limite)
        {
            string[] testi = [.. fogli.SelectMany(f => f.Righe).SelectMany(r => r).Where(t => t.Length > 0 && !Numero(t)).Distinct()];
            using var flusso = new MemoryStream();
            void Record(int tipo, params byte[] dati) => flusso.Write([.. BitConverter.GetBytes((ushort)tipo), .. BitConverter.GetBytes((ushort)dati.Length), .. dati]);

            Record(0x809, [0, 6, 5, 0, .. new byte[12]]);
            if (cifrato) Record(0x2F, Protezione(passwordSbagliata));
            var posizioni = new List<long>();
            foreach (var (nome, _) in fogli)
            {
                posizioni.Add(flusso.Position + 4);
                Record(0x85, [.. new byte[6], (byte)nome.Length, 1, .. Encoding.Unicode.GetBytes(nome)]);
            }
            foreach (var (tipo, dati) in Tabella(testi, limite)) Record(tipo, dati);
            Record(0x0A);

            foreach (var ((_, righe), posizione) in fogli.Zip(posizioni))
            {
                long inizio = flusso.Position;
                flusso.Position = posizione;
                flusso.Write(BitConverter.GetBytes((int)inizio));
                flusso.Position = inizio;
                Record(0x809, [0, 6, 0x10, 0, .. new byte[12]]);
                for (int r = 0; r < righe.Length; r++)
                    for (int c = 0; c < righe[r].Length; c++)
                    {
                        if (righe[r][c] is not { Length: > 0 } testo) continue;
                        byte[] cella = [.. BitConverter.GetBytes((ushort)r), .. BitConverter.GetBytes((ushort)c), 0, 0];
                        if (Numero(testo)) Record(0x203, [.. cella, .. BitConverter.GetBytes(double.Parse(testo))]);
                        else Record(0xFD, [.. cella, .. BitConverter.GetBytes(Array.IndexOf(testi, testo))]);
                    }
                Record(0x0A);
            }
            // La cifratura è uno XOR: toglierla da un testo in chiaro è lo stesso che metterla.
            return cifrato && !passwordSbagliata ? CifraturaXls.Decifra(flusso.ToArray()) : flusso.ToArray();
        }

        private static bool Numero(string testo) => testo.All(char.IsAsciiDigit) && (testo.Length == 1 || testo[0] != '0');

        /// <summary>I testi di tutta la cartella; oltre il limite continuano nel record successivo, anche a metà di una parola.</summary>
        private static List<(int Tipo, byte[] Dati)> Tabella(string[] testi, int limite)
        {
            var pezzi = new List<List<byte>> { new([.. BitConverter.GetBytes(testi.Length), .. BitConverter.GetBytes(testi.Length)]) };
            foreach (string testo in testi)
            {
                bool largo = testo.Any(c => c > 255);
                byte opzioni = (byte)(largo ? 1 : 0);
                if (pezzi[^1].Count + 4 > limite) pezzi.Add([]);
                pezzi[^1].AddRange([.. BitConverter.GetBytes((ushort)testo.Length), opzioni]);
                foreach (char c in testo)
                {
                    if (pezzi[^1].Count + 2 > limite) pezzi.Add([opzioni]);
                    pezzi[^1].AddRange(largo ? BitConverter.GetBytes(c) : [(byte)c]);
                }
            }
            return [.. pezzi.Select((p, n) => (n == 0 ? 0xFC : 0x3C, p.ToArray()))];
        }

        /// <summary>L'intestazione della cifratura che Excel applica da sé, con la sua password di sempre.</summary>
        private static byte[] Protezione(bool passwordSbagliata)
        {
            byte[] sale = [.. Enumerable.Range(1, 16).Select(n => (byte)n)], prova = [.. Enumerable.Range(50, 16).Select(n => (byte)n)];
            byte[] corta = MD5.HashData(Encoding.Unicode.GetBytes(passwordSbagliata ? "un'altra" : "VelvetSweatshop"))[..5];
            byte[] radice = MD5.HashData([.. Enumerable.Range(0, 16).SelectMany(_ => corta.Concat(sale))])[..5];
            byte[] chiave = MD5.HashData([.. radice, 0, 0, 0, 0]);
            return [1, 0, 1, 0, 1, 0, .. sale, .. CifraturaXls.Rc4(chiave, [.. prova, .. MD5.HashData(prova)])];
        }

        // ------------------------------------------------------------------ il contenitore

        /// <param name="piccolo">Il flusso nella parte per i file sotto i 4 KB, che ha una sua tabella.</param>
        private static byte[] Contenitore(byte[] flusso, bool piccolo)
        {
            const int Settore = 512, Fine = -2;
            if (piccolo && flusso.Length >= 4096) throw new ArgumentException("È troppo lungo per essere piccolo.", nameof(piccolo));
            if (!piccolo && flusso.Length < 4096) flusso = [.. flusso, .. new byte[4096 - flusso.Length]];
            int settori = (flusso.Length + Settore - 1) / Settore, altri = piccolo ? 2 : 1, tabelle = 1;
            while (tabelle * 128 < tabelle + altri + settori) tabelle++;

            // Nell'ordine: le tabelle, l'indice, la tabella dei piccoli, il flusso.
            var catena = new List<int>(Enumerable.Repeat(-3, tabelle)) { Fine };
            if (piccolo) catena.Add(Fine);
            int primo = catena.Count;
            for (int n = 0; n < settori; n++) catena.Add(n == settori - 1 ? Fine : primo + n + 1);
            while (catena.Count % 128 != 0) catena.Add(-1);

            byte[] Voce(string nome, byte tipo, int inizio, int lunghezza)
            {
                byte[] voce = new byte[128];
                Encoding.Unicode.GetBytes(nome).CopyTo(voce, 0);
                BitConverter.GetBytes((ushort)((nome.Length + 1) * 2)).CopyTo(voce, 64);
                (voce[66], voce[67]) = (tipo, 1);
                foreach (int legame in new[] { 68, 72, 76 }) BitConverter.GetBytes(-1).CopyTo(voce, legame);
                if (tipo == 5) BitConverter.GetBytes(1).CopyTo(voce, 76);
                BitConverter.GetBytes(inizio).CopyTo(voce, 116);
                BitConverter.GetBytes(lunghezza).CopyTo(voce, 120);
                return voce;
            }

            byte[] testata = new byte[Settore];
            new byte[] { 0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1 }.CopyTo(testata, 0);
            foreach (var (dove, valore) in new[] { (24, 0x3E), (26, 3), (28, 0xFFFE), (30, 9), (32, 6) }) BitConverter.GetBytes((ushort)valore).CopyTo(testata, dove);
            foreach (var (dove, valore) in new[] { (44, tabelle), (48, tabelle), (56, 4096), (60, piccolo ? tabelle + 1 : Fine), (64, piccolo ? 1 : 0), (68, Fine) }) BitConverter.GetBytes(valore).CopyTo(testata, dove);
            for (int n = 0; n < 109; n++) BitConverter.GetBytes(n < tabelle ? n : -1).CopyTo(testata, 76 + (4 * n));

            using var file = new MemoryStream();
            file.Write(testata);
            foreach (int settore in catena) file.Write(BitConverter.GetBytes(settore));
            file.Write([.. Voce("Root Entry", 5, piccolo ? primo : Fine, piccolo ? flusso.Length : 0), .. Voce("Workbook", 2, piccolo ? 0 : primo, flusso.Length), .. new byte[256]]);
            if (piccolo)
            {
                int quanti = (flusso.Length + 63) / 64;
                for (int n = 0; n < 128; n++) file.Write(BitConverter.GetBytes(n < quanti - 1 ? n + 1 : n == quanti - 1 ? Fine : -1));
            }
            file.Write(flusso);
            file.Write(new byte[(settori * Settore) - flusso.Length]);
            return file.ToArray();
        }
    }
}
