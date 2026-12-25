using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Componenti
{
    /// <summary>Le celle con un valore di un foglio. Righe e colonne si contano da 1, come in Excel.</summary>
    internal sealed class FoglioXls(IReadOnlyDictionary<(int Riga, int Colonna), string> celle)
    {
        public string this[int riga, int colonna] => celle.GetValueOrDefault((riga, colonna), string.Empty);

        public int UltimaRiga { get; } = celle.Count == 0 ? 0 : celle.Keys.Max(c => c.Riga);

        /// <summary>La colonna con quella intestazione nella prima riga; 0 se non c'è.</summary>
        public int Colonna(string intestazione) =>
            celle.Where(c => c.Key.Riga == 1 && c.Value.Trim().Equals(intestazione, StringComparison.OrdinalIgnoreCase)).Select(c => c.Key.Colonna).Order().FirstOrDefault();
    }

    /// <summary>
    /// Il testo delle celle di un file Excel <c>.xls</c> (Excel 97–2003), letto da una copia in memoria: senza avviare Excel, senza eseguirne le
    /// macro e senza toccare il file. Legge solo valori: né formati, né formule, né macro.
    ///
    /// <para>
    /// I file del cantiere hanno la struttura protetta, e per questo Excel li cifra con la password che usa da sé quando l'utente non ne ha messa
    /// una: si aprono senza chiedere nulla, e così anche qui. Un file con una password vera non si legge.
    /// </para>
    /// </summary>
    internal sealed class CartellaXls
    {
        private const int Bof = 0x809, Eof = 0x0A, Foglio0 = 0x85, Testi = 0xFC, Continua = 0x3C, CellaTesto = 0xFD, CellaEtichetta = 0x204, CellaNumero = 0x203, CellaRk = 0x27E, CelleRk = 0xBD,
            Formula = 0x06, TestoFormula = 0x207;

        private readonly byte[] _flusso;
        private readonly List<(string Nome, int Posizione)> _fogli = [];
        private readonly List<string> _testi = [];

        private CartellaXls(byte[] flusso) => _flusso = flusso;

        /// <exception cref="InvalidDataException">Non è un <c>.xls</c>, è danneggiato o ha una password; il messaggio dice quale.</exception>
        public static CartellaXls Leggi(byte[] file)
        {
            ArgumentNullException.ThrowIfNull(file);
            return Sorvegliata(() =>
            {
                byte[] flusso = new ContenitoreXls(file).Flusso("Workbook") ?? throw new InvalidDataException("non è un file Excel .xls (97–2003)");
                var cartella = new CartellaXls(CifraturaXls.Decifra(flusso));
                cartella.LeggiIndice();
                return cartella;
            });
        }

        public IReadOnlyList<string> Fogli => [.. _fogli.Select(f => f.Nome)];

        /// <summary>Null se il foglio non c'è.</summary>
        /// <exception cref="InvalidDataException">Il foglio è danneggiato.</exception>
        public FoglioXls? Foglio(string nome)
        {
            int n = _fogli.FindIndex(f => f.Nome.Equals(nome, StringComparison.OrdinalIgnoreCase));
            return n < 0 ? null : Sorvegliata(() => LeggiFoglio(_fogli[n].Posizione));
        }

        /// <summary>Un file danneggiato porta fuori dai suoi limiti: si dice così, e non con l'errore di un indice.</summary>
        private static T Sorvegliata<T>(Func<T> lettura)
        {
            try { return lettura(); }
            catch (Exception ex) when (ex is IndexOutOfRangeException or ArgumentException or OverflowException) { throw new InvalidDataException("il file Excel è danneggiato o incompleto", ex); }
        }

        /// <summary>I record da una posizione alla fine del foglio (o dell'indice) che comincia lì; i grafici che contiene si saltano.</summary>
        private IEnumerable<(int Tipo, int Inizio, int Lunghezza)> Record(int posizione)
        {
            int profondita = 0;
            while (posizione + 4 <= _flusso.Length)
            {
                int tipo = BitConverter.ToUInt16(_flusso, posizione), lunghezza = BitConverter.ToUInt16(_flusso, posizione + 2), inizio = posizione + 4;
                if (inizio + lunghezza > _flusso.Length) throw new InvalidDataException("il file Excel è danneggiato o incompleto");
                if (tipo == Bof) profondita++;
                else if (tipo == Eof && --profondita <= 0) yield break;
                else if (profondita <= 1) yield return (tipo, inizio, lunghezza);
                posizione = inizio + lunghezza;
            }
        }

        private void LeggiIndice()
        {
            List<ArraySegment<byte>>? testi = null;
            bool dopoTesti = false;
            foreach (var (tipo, inizio, lunghezza) in Record(0))
            {
                var dati = new ArraySegment<byte>(_flusso, inizio, lunghezza);
                if (tipo == Foglio0) _fogli.Add((new TestiXls([dati[6..]]).Testo(lunghezzaCorta: true), BitConverter.ToInt32(_flusso, inizio)));
                else if (tipo == Testi) testi = [dati];
                else if (tipo == Continua && dopoTesti) testi!.Add(dati);
                dopoTesti = tipo == Testi || (dopoTesti && tipo == Continua);
            }
            if (_fogli.Count == 0) throw new InvalidDataException("il file Excel non ha fogli");
            if (testi is null) return;
            var lettore = new TestiXls(testi);
            lettore.Intero();
            for (int quanti = lettore.Intero(); quanti > 0; quanti--) _testi.Add(lettore.Testo());
        }

        private FoglioXls LeggiFoglio(int posizione)
        {
            var celle = new Dictionary<(int, int), string>();
            (int, int)? formula = null;
            foreach (var (tipo, inizio, lunghezza) in Record(posizione))
            {
                if (tipo == TestoFormula && formula is { } sua)
                {
                    Metti(sua, new TestiXls([new ArraySegment<byte>(_flusso, inizio, lunghezza)]).Testo());
                    formula = null;
                }
                if (tipo is not (CellaTesto or CellaEtichetta or CellaNumero or CellaRk or CelleRk or Formula)) continue;

                int riga = BitConverter.ToUInt16(_flusso, inizio) + 1, colonna = BitConverter.ToUInt16(_flusso, inizio + 2) + 1;
                switch (tipo)
                {
                    case CellaTesto: Metti((riga, colonna), _testi[BitConverter.ToInt32(_flusso, inizio + 6)]); break;
                    case CellaEtichetta: Metti((riga, colonna), new TestiXls([new ArraySegment<byte>(_flusso, inizio + 6, lunghezza - 6)]).Testo()); break;
                    case CellaNumero: Metti((riga, colonna), Numero(BitConverter.ToDouble(_flusso, inizio + 6))); break;
                    case CellaRk: Metti((riga, colonna), Numero(Rk(inizio + 6))); break;
                    case CelleRk:
                        for (int n = 0; n < (lunghezza - 6) / 6; n++) Metti((riga, colonna + n), Numero(Rk(inizio + 6 + (6 * n))));
                        break;
                    case Formula when BitConverter.ToUInt16(_flusso, inizio + 12) != 0xFFFF: Metti((riga, colonna), Numero(BitConverter.ToDouble(_flusso, inizio + 6))); break;
                    case Formula when _flusso[inizio + 6] == 0: formula = (riga, colonna); break; // il testo è nel record che segue
                }
            }
            return new FoglioXls(celle);

            void Metti((int, int) cella, string testo)
            {
                if (testo.Length > 0) celle[cella] = testo;
            }
        }

        private static string Numero(double valore) => valore.ToString("G15", CultureInfo.InvariantCulture);

        /// <summary>Un numero nella forma corta di Excel: un intero o i 30 bit alti di un numero con la virgola, eventualmente diviso per 100.</summary>
        private double Rk(int posizione)
        {
            int dato = BitConverter.ToInt32(_flusso, posizione);
            double valore = (dato & 2) != 0 ? dato >> 2 : BitConverter.Int64BitsToDouble((long)(uint)(dato & ~3) << 32);
            return (dato & 1) != 0 ? valore / 100 : valore;
        }
    }

    /// <summary>Legge i testi di un <c>.xls</c>: un testo lungo può continuare nel record successivo, e lì cambiare codifica.</summary>
    internal sealed class TestiXls(IReadOnlyList<ArraySegment<byte>> pezzi)
    {
        private int _pezzo, _posto;

        public int Intero() => Byte() | (Byte() << 8) | (Byte() << 16) | (Byte() << 24);

        public string Testo(bool lunghezzaCorta = false)
        {
            int quanti = lunghezzaCorta ? Byte() : Corto(), opzioni = Byte();
            int formati = (opzioni & 8) != 0 ? Corto() : 0, estesi = (opzioni & 4) != 0 ? Intero() : 0;
            bool largo = (opzioni & 1) != 0;
            var testo = new StringBuilder(quanti);
            while (testo.Length < quanti)
            {
                if (_posto >= pezzi[_pezzo].Count)
                {
                    (_pezzo, _posto) = (_pezzo + 1, 0);
                    largo = (Byte() & 1) != 0;
                }
                testo.Append((char)(largo ? Corto() : Byte()));
            }
            for (long salto = (4L * formati) + estesi; salto > 0; salto--) Byte();
            return testo.ToString();
        }

        private int Corto() => Byte() | (Byte() << 8);

        private int Byte()
        {
            while (_posto >= pezzi[_pezzo].Count) (_pezzo, _posto) = (_pezzo + 1, 0);
            return pezzi[_pezzo][_posto++];
        }
    }
}
