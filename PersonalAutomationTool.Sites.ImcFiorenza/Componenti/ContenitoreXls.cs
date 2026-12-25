using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Componenti
{
    /// <summary>Il contenitore dei file Office 97–2003 (Compound File Binary): un piccolo disco con i suoi settori, da cui si prende un flusso.</summary>
    internal sealed class ContenitoreXls
    {
        private const int VoceDellIndice = 128, FlussoDati = 2;

        private readonly byte[] _file;
        private readonly int _settore, _settorino, _soglia;
        private readonly List<int> _catena = [];
        private readonly byte[] _indice;

        /// <exception cref="InvalidDataException">Non è un file di questo tipo.</exception>
        public ContenitoreXls(byte[] file)
        {
            _file = file;
            if (file.Length < 512 || !file.AsSpan(0, 8).SequenceEqual((ReadOnlySpan<byte>)[0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1]))
                throw new InvalidDataException("non è un file Excel .xls (97–2003)");
            int potenza = BitConverter.ToUInt16(file, 30), potenzaPiccola = BitConverter.ToUInt16(file, 32);
            if (potenza is < 9 or > 12 || potenzaPiccola is < 4 or > 9) throw new InvalidDataException("il file Excel è danneggiato o incompleto");
            (_settore, _settorino, _soglia) = (1 << potenza, 1 << potenzaPiccola, Intero(56));

            var tabelle = new List<int>();
            int quante = Intero(44);
            for (int n = 0; n < 109 && tabelle.Count < quante; n++) tabelle.Add(Intero(76 + (4 * n)));
            for (int altro = Intero(68), giri = 0; altro >= 0 && tabelle.Count < quante && giri < file.Length / _settore; giri++)
            {
                int inizio = Inizio(altro);
                for (int n = 0; n < (_settore / 4) - 1 && tabelle.Count < quante; n++) tabelle.Add(Intero(inizio + (4 * n)));
                altro = Intero(inizio + _settore - 4);
            }
            foreach (int tabella in tabelle)
                for (int n = 0; n < _settore / 4; n++) _catena.Add(Intero(Inizio(tabella) + (4 * n)));
            _indice = Segui(Intero(48));
        }

        /// <summary>Il flusso con quel nome; null se non c'è.</summary>
        public byte[]? Flusso(string nome)
        {
            for (int voce = 0; voce + VoceDellIndice <= _indice.Length; voce += VoceDellIndice)
            {
                int lettere = BitConverter.ToUInt16(_indice, voce + 64);
                if (_indice[voce + 66] != FlussoDati || lettere is < 2 or > 64 || !Encoding.Unicode.GetString(_indice, voce, lettere - 2).Equals(nome, StringComparison.OrdinalIgnoreCase)) continue;

                int primo = BitConverter.ToInt32(_indice, voce + 116), lunghezza = BitConverter.ToInt32(_indice, voce + 120);
                byte[] dati = lunghezza >= _soglia ? Segui(primo) : SeguiPiccoli(primo);
                return lunghezza <= dati.Length ? dati[..lunghezza] : throw new InvalidDataException("il file Excel è danneggiato o incompleto");
            }
            return null;
        }

        private int Intero(int posizione) => BitConverter.ToInt32(_file, posizione);
        private int Inizio(int settore) => checked((settore + 1) * _settore);

        private byte[] Segui(int settore)
        {
            using var dati = new MemoryStream();
            for (int giri = 0; settore >= 0; settore = _catena[settore])
            {
                if (giri++ > _catena.Count) throw new InvalidDataException("il file Excel è danneggiato o incompleto");
                int inizio = Inizio(settore);
                dati.Write(_file, inizio, Math.Min(_settore, _file.Length - inizio)); // l'ultimo settore può essere corto
            }
            return dati.ToArray();
        }

        /// <summary>I flussi piccoli stanno tutti insieme nel primo dell'indice, divisi in settori più piccoli.</summary>
        private byte[] SeguiPiccoli(int settore)
        {
            byte[] insieme = Segui(BitConverter.ToInt32(_indice, 116)), catena = Segui(Intero(60));
            using var dati = new MemoryStream();
            for (int giri = 0; settore >= 0; settore = BitConverter.ToInt32(catena, 4 * settore))
            {
                if (giri++ > catena.Length / 4) throw new InvalidDataException("il file Excel è danneggiato o incompleto");
                dati.Write(insieme, settore * _settorino, Math.Min(_settorino, insieme.Length - (settore * _settorino)));
            }
            return dati.ToArray();
        }
    }
}
