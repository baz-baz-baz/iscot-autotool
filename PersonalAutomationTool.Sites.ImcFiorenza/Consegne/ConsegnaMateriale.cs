using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json.Serialization;
using PersonalAutomationTool.Sites.ImcFiorenza.Interventi;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Consegne
{
    /// <summary>Che cosa si consegna. Decide i testi di partenza della mail.</summary>
    public enum TipoConsegna
    {
        Guasto,
        GuastoDaMagazzino,
        DaReintegrare,
        /// <summary>Materiale di stati diversi: la mail ha una sezione per stato.</summary>
        Misto,
        PiastraPneumatica,
    }

    /// <summary>Perché un pezzo si consegna. L'ordine è quello delle sezioni di una mail mista.</summary>
    public enum StatoMateriale
    {
        Guasto,
        DaReintegrare,
        GuastoDaMagazzino,
        NonUtilizzato,
    }

    /// <summary>Come si elenca il materiale: righe di testo, o la tabella con i bordi.</summary>
    public enum FormatoConsegna
    {
        Elenco,
        Tabella,
    }

    /// <summary>Un pezzo da consegnare: scritto a mano, preso dal catalogo o da una NC.</summary>
    /// <param name="Note">Il guasto riscontrato, o una nota se il pezzo è buono.</param>
    /// <param name="Nc">Da quale NC arriva (<see cref="Sostituzione.Id"/>); vuoto se non arriva da una NC.</param>
    public sealed record MaterialeConsegnato(string Nome, int Quantita = 1, string Pn = "", string Sn = "", string Treno = "", string Ticket = "", string Note = "", StatoMateriale Stato = StatoMateriale.Guasto, string Nc = "")
    {
        /// <summary>Il pezzo com'era nella sua NC quando si è spuntato: se poi l'intervento cambia ce ne si accorge, senza scambiare per un cambiamento ciò che si è ritoccato qui.</summary>
        public MaterialeConsegnato? DallaNc { get; init; }

        /// <summary>Una riga appena aggiunta, in cui non si è scritto nulla.</summary>
        [JsonIgnore]
        public bool Vuoto => new[] { Nome, Pn, Sn, Treno, Ticket, Note }.All(string.IsNullOrWhiteSpace);

        /// <summary>Senza spazi attorno; il ticket senza «SR», come lo scrive il cantiere.</summary>
        internal MaterialeConsegnato Pulito()
        {
            string ticket = Ticket.Trim();
            if (ticket.StartsWith("SR", StringComparison.OrdinalIgnoreCase) && ticket[2..].Trim() is { Length: > 0 } numero && numero.All(char.IsAsciiDigit)) ticket = numero;
            return this with { Nome = Nome.Trim(), Quantita = Math.Max(1, Quantita), Pn = Pn.Trim(), Sn = Sn.Trim(), Treno = Treno.Trim(), Ticket = ticket, Note = Note.Trim() };
        }
    }

    /// <summary>
    /// I testi della mail che si possono cambiare, per una consegna o per sempre. In oggetto e apertura <see cref="SegnoData"/> e <see cref="SegnoPosto"/>
    /// diventano la data e il posto della consegna.
    /// </summary>
    /// <param name="Posto">Dove si trova il materiale: «al binario 1 sullo scaffale…».</param>
    public sealed record TestiConsegna(string Oggetto, string Apertura, string Posto, string Chiusura)
    {
        public const string SegnoData = "{data}", SegnoPosto = "{posto}";

        private const string Frase = $"con la presente si comunica che il seguente materiale è stato posizionato {SegnoData} {SegnoPosto}";

        /// <summary>I testi ricavati dalle mail che il cantiere manda da sempre. I binari sono quelli di IMC Fiorenza: gli altri impianti hanno solo il nome.</summary>
        public static TestiConsegna Predefiniti(TipoConsegna tipo, string impianto)
        {
            var testi = tipo switch
            {
                TipoConsegna.Guasto => new TestiConsegna("Consegna materiale guasto", $"{Frase}.", PostoPronto.Guasto.Testo, "Saluti"),
                TipoConsegna.GuastoDaMagazzino => new("Consegna materiale guasto da magazzino", $"{Frase} per guasto da magazzino.", PostoPronto.Guasto.Testo, "Saluti"),
                TipoConsegna.DaReintegrare => new("Consegna materiale da reintegrare", $"{Frase}.", PostoPronto.DaReintegrare.Testo, "Saluti"),
                TipoConsegna.Misto => new("Consegna per invio in riparazione e reintegro in magazzino", $"{Frase}.", "al binario 1, nell’apposito scaffale", "Saluti"),
                _ => new("Consegna piastra pneumatica", $"{Frase}.", PostoPronto.Binario3Rho.Testo, "Saluti"),
            };
            return impianto == Impianti.Fiorenza ? testi : testi with { Oggetto = $"{testi.Oggetto} - {impianto}", Posto = $"presso {impianto}" };
        }
    }

    /// <summary>Un posto di IMC Fiorenza dove si lascia il materiale, da scegliere con un clic.</summary>
    public sealed record PostoPronto(string Nome, string Testo)
    {
        public static PostoPronto Guasto { get; } = new("Scaffale guasti", "al binario 1 sullo scaffale “Materiale Guasto”");
        public static PostoPronto DaReintegrare { get; } = new("Scaffale reintegro", "al binario 1 sullo scaffale “Materiale da reintegrare”");
        public static PostoPronto Binario3Rho { get; } = new("Binario 3 Rho", "al binario 3 Rho");

        private static readonly IReadOnlyList<PostoPronto> DiFiorenza = [Guasto, DaReintegrare, Binario3Rho, new("Binario 3 Centro", "al binario 3 Centro"), new("Binario 6", "al binario 6")];

        /// <summary>I posti di un impianto; vuoto se non se ne conoscono.</summary>
        public static IReadOnlyList<PostoPronto> Di(string impianto) => impianto == Impianti.Fiorenza ? DiFiorenza : [];
    }

    /// <summary>Una consegna di materiale: tutto ciò che la mail deve dire.</summary>
    public sealed record ConsegnaMateriale(TipoConsegna Tipo, string Impianto, DateTime Data, TestiConsegna Testi, FormatoConsegna Formato, IReadOnlyList<MaterialeConsegnato> Materiali, string Note);

    /// <summary>I nomi a video. Funzioni pure.</summary>
    public static class NomiConsegna
    {
        public static string Nome(this TipoConsegna tipo) => tipo switch
        {
            TipoConsegna.Guasto => "Guasto",
            TipoConsegna.GuastoDaMagazzino => "Guasto da magazzino",
            TipoConsegna.DaReintegrare => "Da reintegrare",
            TipoConsegna.Misto => "Misto",
            _ => "Piastra pneumatica",
        };

        public static string Nome(this StatoMateriale stato) => stato switch
        {
            StatoMateriale.Guasto => "Guasto",
            StatoMateriale.GuastoDaMagazzino => "Guasto da magazzino",
            StatoMateriale.DaReintegrare => "Da reintegrare",
            _ => "Non utilizzato",
        };

        /// <summary>Lo stato dei pezzi di una consegna di un solo tipo.</summary>
        public static StatoMateriale Stato(this TipoConsegna tipo) => tipo switch
        {
            TipoConsegna.GuastoDaMagazzino => StatoMateriale.GuastoDaMagazzino,
            TipoConsegna.DaReintegrare => StatoMateriale.DaReintegrare,
            _ => StatoMateriale.Guasto,
        };

        /// <summary>Il pezzo non funziona: ciò che si scrive accanto è il guasto.</summary>
        public static bool Guasto(this StatoMateriale stato) => stato is StatoMateriale.Guasto or StatoMateriale.GuastoDaMagazzino;

        internal static string Giorno(DateTime data) => data.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
    }
}
