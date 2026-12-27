using System;
using System.IO;
using PersonalAutomationTool.Shell.Infrastruttura;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Condivisi
{
    /// <summary>Il contenuto di un file JSON del cantiere su SharePoint.</summary>
    internal interface IContenutoFile<T> where T : class, IContenutoFile<T>
    {
        static abstract T Nessuno { get; }

        /// <exception cref="InvalidDataException">Non valido. Il messaggio finisce nel log: non ripete gli indirizzi.</exception>
        static abstract T Leggi(byte[] contenuto);

        byte[] Scrivi();

        /// <summary>Che cosa non va, o null.</summary>
        string? Difetto();
    }

    /// <summary>Un file JSON del cantiere nella cartella condivisa, come lo vede la <see cref="SincronizzazioneSharePoint"/>.</summary>
    /// <param name="nome">Come si chiama nel log.</param>
    internal abstract class FonteFile(string file, string nome)
    {
        /// <summary>Il nome del file, su SharePoint e nella copia di questo PC.</summary>
        public string File { get; } = file;

        public string Nome { get; } = nome;

        public StatoFonte Stato { get; set; } = StatoFonte.Iniziale;

        public LettoreFileSincronizzato Lettore { get; init; } = new();

        /// <summary>Una versione letta da SharePoint: diventa quella in uso e la copia di riserva.</summary>
        /// <returns>Vero se è cambiata.</returns>
        /// <exception cref="InvalidDataException">Non valida: resta quella di prima.</exception>
        public abstract bool Accetta(ContenutoLetto contenuto);
    }

    /// <summary>
    /// Il contenuto in uso: quello del file su SharePoint, se si legge; altrimenti l'ultima copia su questo PC, in <c>condivisi\</c>, che si può anche
    /// scrivere a mano finché su SharePoint non c'è nulla. Thread-safe.
    /// </summary>
    internal abstract class FonteFile<T> : FonteFile where T : class, IContenutoFile<T>
    {
        private readonly string _copia;
        private readonly Action<string, Exception?> _anomalia;
        private volatile T _attuali;

        protected FonteFile(string cartellaSito, string file, string nome, Action<string, Exception?> anomalia) : base(file, nome)
        {
            _copia = Path.Combine(cartellaSito, FonteTabella.NomeCartellaSnapshot, file);
            _anomalia = anomalia ?? throw new ArgumentNullException(nameof(anomalia));
            _attuali = LeggiCopia();
        }

        public T Attuali => _attuali;

        public override bool Accetta(ContenutoLetto contenuto)
        {
            var nuovi = T.Leggi(contenuto.Byte);
            byte[] scritti = nuovi.Scrivi();
            if (scritti.AsSpan().SequenceEqual(_attuali.Scrivi())) return false;
            _attuali = nuovi;
            try { ScritturaAtomica.Scrivi(_copia, scritti); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _anomalia($"Dati condivisi · {Nome}: copia locale non scritta", ex); }
            return true;
        }

        /// <summary>Scritti su questo PC. Valgono finché non arriva un file da SharePoint.</summary>
        /// <exception cref="InvalidDataException">Non validi: il messaggio dice perché.</exception>
        /// <exception cref="IOException">Non salvati.</exception>
        /// <exception cref="UnauthorizedAccessException">Non salvati.</exception>
        public void SalvaQui(T contenuto)
        {
            if (contenuto.Difetto() is { } difetto) throw new InvalidDataException(difetto);
            ScritturaAtomica.Scrivi(_copia, contenuto.Scrivi());
            _attuali = contenuto;
        }

        private T LeggiCopia()
        {
            try
            {
                if (System.IO.File.Exists(_copia)) return T.Leggi(System.IO.File.ReadAllBytes(_copia));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                _anomalia($"Dati condivisi · {Nome}: copia locale illeggibile, si aspetta SharePoint", ex);
            }
            return T.Nessuno;
        }
    }
}
