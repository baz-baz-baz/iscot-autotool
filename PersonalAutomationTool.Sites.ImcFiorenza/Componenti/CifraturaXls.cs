using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Componenti
{
    /// <summary>
    /// Toglie a un <c>.xls</c> la cifratura che Excel applica da sé quando si protegge la struttura della cartella senza scegliere una password
    /// (specifica pubblica [MS-OFFCRYPTO], §2.3.6 e §2.3.5). Non è una protezione: Excel apre quei file senza chiedere niente. Con una password
    /// messa da qualcuno il controllo non torna e il file si rifiuta: non se ne provano altre.
    /// </summary>
    internal static class CifraturaXls
    {
        private const string PasswordDiExcel = "VelvetSweatshop"; // la costante pubblica della specifica, uguale in ogni Excel
        private const int Blocco = 1024, Protezione = 0x2F, Foglio = 0x85;

        /// <summary>I record che restano in chiaro anche in un file cifrato.</summary>
        private static bool InChiaro(int tipo) => tipo is 0x809 or Protezione or 0xE1 or 0x194 or 0x195 or 0x196 or 0x138;

        /// <exception cref="InvalidDataException">Il file ha una password, o una cifratura che non si conosce.</exception>
        public static byte[] Decifra(byte[] flusso)
        {
            for (int posizione = 0; posizione + 4 <= flusso.Length;)
            {
                int tipo = BitConverter.ToUInt16(flusso, posizione), lunghezza = BitConverter.ToUInt16(flusso, posizione + 2);
                if (tipo == Protezione) return Decifra(flusso, Chiave(flusso.AsSpan(posizione + 4, lunghezza)));
                if (tipo == 0x0A) break; // l'indice è finito: il file non è cifrato
                posizione += 4 + lunghezza;
            }
            return flusso;
        }

        private static byte[] Decifra(byte[] flusso, Func<int, byte[]> chiave)
        {
            byte[] chiaro = [.. flusso];
            int attuale = -1;
            byte[] maschera = [];
            for (int posizione = 0; posizione + 4 <= flusso.Length;)
            {
                int tipo = BitConverter.ToUInt16(flusso, posizione), lunghezza = BitConverter.ToUInt16(flusso, posizione + 2), fine = Math.Min(flusso.Length, posizione + 4 + lunghezza);
                // La posizione dei fogli resta in chiaro: è l'unico modo per trovarli.
                for (int n = posizione + 4 + (tipo == Foglio ? 4 : 0); n < fine && !InChiaro(tipo); n++)
                {
                    if (n / Blocco != attuale) maschera = Rc4(chiave(attuale = n / Blocco), new byte[Blocco]);
                    chiaro[n] ^= maschera[n % Blocco];
                }
                posizione += 4 + lunghezza;
            }
            return chiaro;
        }

        /// <summary>Come si ricava la chiave di ogni blocco, dopo aver controllato che la password sia quella di Excel.</summary>
        private static Func<int, byte[]> Chiave(ReadOnlySpan<byte> protezione)
        {
            if (protezione.Length < 54 || BitConverter.ToUInt16(protezione) != 1) throw Sconosciuta();
            byte[] password = Encoding.Unicode.GetBytes(PasswordDiExcel);
            int maggiore = BitConverter.ToUInt16(protezione[2..]), minore = BitConverter.ToUInt16(protezione[4..]);

            Func<int, byte[]> chiave;
            bool torna;
            if ((maggiore, minore) == (1, 1))
            {
                byte[] sale = protezione.Slice(6, 16).ToArray(), corta = MD5.HashData(password)[..5];
                byte[] radice = MD5.HashData([.. Enumerable.Repeat<byte[]>([.. corta, .. sale], 16).SelectMany(b => b)])[..5];
                chiave = blocco => MD5.HashData([.. radice, .. BitConverter.GetBytes(blocco)]);
                byte[] controllo = Rc4(chiave(0), protezione.Slice(22, 32).ToArray());
                torna = MD5.HashData(controllo.AsSpan(0, 16)).AsSpan().SequenceEqual(controllo.AsSpan(16, 16));
            }
            else if (maggiore is 2 or 3 or 4 && minore == 2)
            {
                int intestazione = BitConverter.ToInt32(protezione[10..]), bit = BitConverter.ToInt32(protezione[30..]); // 14 + 16: la lunghezza della chiave
                var verifica = protezione[(14 + intestazione)..];
                byte[] radice = SHA1.HashData([.. verifica.Slice(4, 16), .. password]);
                int lunga = bit == 0 ? 5 : bit / 8;
                chiave = blocco =>
                {
                    byte[] sua = SHA1.HashData([.. radice, .. BitConverter.GetBytes(blocco)])[..lunga];
                    return lunga == 5 ? [.. sua, .. new byte[11]] : sua;
                };
                byte[] controllo = Rc4(chiave(0), [.. verifica.Slice(20, 16), .. verifica.Slice(40, 20)]);
                torna = SHA1.HashData(controllo.AsSpan(0, 16)).AsSpan().SequenceEqual(controllo.AsSpan(16, 20));
            }
            else throw Sconosciuta();

            return torna ? chiave : throw new InvalidDataException("il file Excel si apre solo con una password");
        }

        private static InvalidDataException Sconosciuta() => new("il file Excel è cifrato in un modo che non si conosce");

        internal static byte[] Rc4(byte[] chiave, byte[] dati)
        {
            byte[] stato = [.. Enumerable.Range(0, 256).Select(n => (byte)n)], uscita = new byte[dati.Length];
            for (int i = 0, j = 0; i < 256; i++)
            {
                j = (j + stato[i] + chiave[i % chiave.Length]) & 255;
                (stato[i], stato[j]) = (stato[j], stato[i]);
            }
            for (int n = 0, i = 0, j = 0; n < dati.Length; n++)
            {
                i = (i + 1) & 255;
                j = (j + stato[i]) & 255;
                (stato[i], stato[j]) = (stato[j], stato[i]);
                uscita[n] = (byte)(dati[n] ^ stato[(stato[i] + stato[j]) & 255]);
            }
            return uscita;
        }
    }
}
