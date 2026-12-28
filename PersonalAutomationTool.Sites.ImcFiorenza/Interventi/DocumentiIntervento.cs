using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using PersonalAutomationTool.Sites.ImcFiorenza.Documenti;
using PersonalAutomationTool.Sites.ImcFiorenza.Posta;
using PersonalAutomationTool.Sites.ImcFiorenza.TimbroFirma;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Interventi
{
    /// <summary>Un documento che un intervento deve avere, con i dati per compilarlo.</summary>
    /// <param name="Pagina">La chiave della pagina che lo compila (<see cref="ImcFiorenzaSiteModule"/>).</param>
    /// <param name="Chiave">Lo distingue dagli altri dell'intervento: con questa si ritrovano le correzioni del tecnico.</param>
    /// <param name="Nome">Per i messaggi, es. «Report Cab1 e Cab2».</param>
    /// <param name="File">Dove va, dentro «work»: due cabine dello stesso treno hanno lo stesso documento con due nomi, uno per mail.</param>
    public sealed record DocumentoPrevisto(string Pagina, string Chiave, string Nome, IReadOnlyDictionary<string, string> Dati, IReadOnlyList<string> File)
    {
        /// <summary>CID e firma per il riquadro di ISCOT: di chi usa il programma, e solo se l'intervento è suo.</summary>
        public TimbroIscot Timbro { get; init; } = TimbroIscot.Vuoto;

        /// <summary>«o» per il Report, «a» per la DDC e la NC: «compilato», «compilata».</summary>
        internal char Finale => Pagina == ImcFiorenzaSiteModule.ChiaveFoglio ? 'o' : 'a';
    }

    public enum StatoDocumento
    {
        Mancante,

        /// <summary>Com'è uscito dal programma, con i dati di adesso.</summary>
        Pronto,

        /// <summary>Com'è uscito dal programma, ma l'intervento è cambiato dopo: si può rifare senza perdere nulla.</summary>
        Superato,

        /// <summary>Com'è uscito dal programma, ma nelle Impostazioni CID o firma adesso sono altri: si rifà senza perdere nulla.</summary>
        AltroTimbro,

        /// <summary>Qualcuno ci ha lavorato, di solito per firmarlo: non si sovrascrive.</summary>
        Firmato,

        /// <summary>Firmato, e poi l'intervento è cambiato: decide il tecnico.</summary>
        FirmatoSuperato,

        /// <summary>Con quel nome c'è il documento di un altro intervento (<see cref="FileDocumento"/>): non si allega e non si tocca.</summary>
        DiUnAltro,

        /// <summary>Un altro programma non lo lascia nemmeno leggere: non si sa se è firmato.</summary>
        InUso,
    }

    /// <summary>I documenti di un intervento: quali servono e a che punto sono.</summary>
    public static class DocumentiIntervento
    {
        /// <param name="profilo">Se l'intervento è di chi usa il programma, i documenti hanno il suo nome per intero e la matricola; altrimenti solo il
        /// tecnico scritto nell'intervento, mai i dati di un altro.</param>
        public static IReadOnlyList<DocumentoPrevisto> Previsti(Intervento i, ProfiloFiorenza profilo)
        {
            ArgumentNullException.ThrowIfNull(i);
            ArgumentNullException.ThrowIfNull(profilo);
            bool mio = Suo(i, profilo);
            var timbro = mio ? profilo.Timbro : TimbroIscot.Vuoto;
            string nomeTecnico = mio ? $"{profilo.Cognome} {profilo.Nome}".Trim() : i.Tecnico;
            IReadOnlyDictionary<string, string> DelTecnico(IReadOnlyDictionary<string, string> dati, string campo) =>
                mio ? dati : new Dictionary<string, string>(dati) { [campo] = i.Tecnico };

            var documenti = new List<DocumentoPrevisto>();
            foreach (var lavori in i.PerTreno())
            {
                string cabine = string.Join(" e ", lavori.Select(l => $"Cab{l.Cabina}"));
                if (i.Lavori.Any(l => l.Treno != lavori[0].Treno)) cabine = $"{NomiFiorenza.Treno(i.Tipo, lavori[0].Treno)} {cabine}";
                IReadOnlyList<string> File(Func<Intervento, LavoroCabina, string> nome) => [.. lavori.Select(l => Path.Combine(i.CartellaDi(l), nome(i, l)))];

                documenti.Add(new(ImcFiorenzaSiteModule.ChiaveFoglio, ChiaveReport(lavori[0]), $"Report {cabine}",
                    Uniti(DelTecnico(Precompilazione.Foglio(i, lavori, nomeTecnico), "D13"), i.Abituali.Where(c => Precompilazione.Abituali.Contains(c.Key)).ToDictionary(c => c.Key, c => c.Value)), File(NomiFiorenza.Report)) { Timbro = timbro });
                documenti.Add(new(ImcFiorenzaSiteModule.ChiaveDdc, $"ddc/{lavori[0].Treno}", $"DDC {cabine}", Precompilazione.Ddc(i, lavori), File(NomiFiorenza.Ddc)) { Timbro = timbro });
                documenti.AddRange(lavori.SelectMany(l => l.Sostituzioni.Select((_, n) => new DocumentoPrevisto(ImcFiorenzaSiteModule.ChiaveNc, ChiaveNc(l, n),
                    $"NC Cab{l.Cabina}" + (l.Sostituzioni.Count == 1 ? string.Empty : $" {NomiFiorenza.RiferimentoNc(l, n)}"),
                    DelTecnico(Precompilazione.Nc(i, l, n), "D5"), [Path.Combine(i.CartellaDi(l), NomiFiorenza.Nc(i, l, n))]))));
            }
            return documenti;
        }

        /// <summary>L'intervento è di chi usa il programma: solo allora ci vanno il suo nome, il suo CID e la sua firma.</summary>
        internal static bool Suo(Intervento i, ProfiloFiorenza profilo) => profilo.Cognome.Length > 0 && i.Tecnico == NomiFiorenza.Tecnico(profilo.Cognome, profilo.Nome);

        /// <summary>Che cosa mancherà nel riquadro «Timbro e Firma», da dire prima di generare; null se nulla.</summary>
        public static string? AvvisoTimbro(Intervento i, ProfiloFiorenza profilo)
        {
            ArgumentNullException.ThrowIfNull(i);
            ArgumentNullException.ThrowIfNull(profilo);
            if (Suo(i, profilo)) return profilo.Timbro.Avviso;
            return profilo.Timbro.Assente ? null : $"L'intervento è di {(i.Tecnico.Trim().Length == 0 ? "un altro tecnico" : i.Tecnico.Trim())}: il tuo CID e la tua firma non vengono inseriti.";
        }

        internal const string PrefissoReport = "report/", PrefissoNc = "nc/";

        internal static string ChiaveReport(LavoroCabina l) => PrefissoReport + l.Treno;

        /// <summary>La chiave della NC di un apparato sostituito, da zero.</summary>
        internal static string ChiaveNc(LavoroCabina l, int n) => $"{PrefissoNc}{l.Treno}/{l.Cabina}" + (n == 0 ? string.Empty : $"/{n + 1}");

        /// <summary>Le correzioni che il tecnico ha già fatto a mano su questo documento.</summary>
        public static IReadOnlyDictionary<string, string> Correzioni(Intervento i, DocumentoPrevisto d) =>
            i.Correzioni.GetValueOrDefault(d.Chiave) ?? new Dictionary<string, string>();

        /// <summary>
        /// Quante correzioni del tecnico coprono un dato diverso dell'intervento. Lì il documento non segue più i «Dati»: cambiandoli non si rifà nemmeno, e
        /// va detto dove lo si guarda.
        /// </summary>
        internal static int SopraIDati(Intervento i, DocumentoPrevisto d) => Correzioni(i, d).Count(c => d.Dati.GetValueOrDefault(c.Key)?.Trim() is { Length: > 0 } dato && dato != c.Value.Trim());

        internal static bool StessiDati(IReadOnlyDictionary<string, string> uni, IReadOnlyDictionary<string, string> altri) =>
            uni.Count == altri.Count && uni.All(v => altri.TryGetValue(v.Key, out string? altro) && altro == v.Value);

        /// <summary>L'impronta di tutto ciò che si scrive nel documento: cambia se cambia un dato, una correzione o il tecnico.</summary>
        public static string ImprontaDati(Intervento i, DocumentoPrevisto d, ProfiloFiorenza profilo)
        {
            ArgumentNullException.ThrowIfNull(profilo);
            var testo = new StringBuilder(profilo.Manutentore);
            foreach (var (campo, valore) in Uniti(d.Dati, Correzioni(i, d)).OrderBy(v => v.Key, StringComparer.Ordinal)) testo.Append('\0').Append(campo).Append('\0').Append(valore);
            return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(testo.ToString())));
        }

        /// <summary>Tocca il disco: fuori dal thread UI.</summary>
        /// <param name="archivio">Come in <see cref="FileDocumento.Guarda(Intervento, string, string, IReadOnlyList{Intervento})"/>.</param>
        public static StatoDocumento Stato(Intervento i, DocumentoPrevisto d, string work, string improntaDati, IReadOnlyList<Intervento> archivio) =>
            Stato(i, d, FileDocumento.Guarda(i, d, work, archivio), improntaDati);

        internal static StatoDocumento Stato(Intervento i, DocumentoPrevisto d, IReadOnlyList<FileDocumento> file, string improntaDati)
        {
            if (file.Any(f => f.Origine == Origine.DiUnAltro)) return StatoDocumento.DiUnAltro;
            if (file.Any(f => f.Origine == Origine.InUso)) return StatoDocumento.InUso;
            if (file.Any(f => f.Origine == Origine.Assente)) return StatoDocumento.Mancante; // si fa solo quello che manca: gli altri li protegge chi scrive

            if (DaRifare(file, improntaDati)) return StatoDocumento.Superato;
            FileDocumento[] firmati = [.. file.Where(f => f.Origine == Origine.Firmato)], altri = [.. file.Where(f => f.Origine == Origine.Programma)];
            if (firmati.Length > 0) return firmati.Any(f => DiPrima(f, improntaDati)) ? StatoDocumento.FirmatoSuperato : StatoDocumento.Firmato;
            // Con le mail già preparate i documenti sono quelli: una firma nuova vale dal prossimo intervento.
            return !i.Concluso && altri.Any(f => f.Fatto!.Timbro != d.Timbro.Impronta) ? StatoDocumento.AltroTimbro : StatoDocumento.Pronto;
        }

        /// <summary>
        /// Fra i file che ci sono, uno è com'è uscito dal programma ma con altri dati. Di due cabine una sola è firmata: l'altra ne prenderà una copia, se sono nate dagli stessi
        /// dati; altrimenti è un documento a sé, e si può rifare.
        /// </summary>
        internal static bool DaRifare(IReadOnlyList<FileDocumento> file, string improntaDati)
        {
            FileDocumento[] firmati = [.. file.Where(f => f.Origine == Origine.Firmato)];
            return file.Any(f => f.Origine == Origine.Programma && f.Fatto!.Dati != improntaDati && (firmati.Length == 0 || !SeguiranoIl(firmati, [f])));
        }

        /// <summary>Firmato, e poi i dati sono cambiati. Di uno messo a mano non si sa con quali dati è nato: vale com'è.</summary>
        internal static bool DiPrima(FileDocumento file, string improntaDati) => file is { Origine: Origine.Firmato, Fatto: { } fatto } && fatto.Dati != improntaDati;

        /// <summary>I file di un documento che nessuno ha firmato e che non saranno la copia di quello firmato: la firma la deve ancora mettere il tecnico.</summary>
        internal static IReadOnlyList<FileDocumento> DaFirmare(IReadOnlyList<FileDocumento> file)
        {
            FileDocumento[] firmati = [.. file.Where(f => f.Origine == Origine.Firmato)], senza = [.. file.Where(f => f.SenzaFirma)];
            return SeguiranoIl(firmati, senza) ? [] : senza;
        }

        /// <summary>
        /// Firmato un file, gli altri dello stesso documento ne diventano una copia: solo se sono ancora com'erano usciti dal programma, dagli stessi dati, e se quello firmato è
        /// certo di questo intervento.
        /// </summary>
        internal static bool SeguiranoIl(IReadOnlyList<FileDocumento> firmati, IReadOnlyList<FileDocumento> altri) =>
            firmati is [{ Fatto: { } firmato, GiaDi: null }] && altri.All(f => f.Fatto?.Dati == firmato.Dati);

        /// <summary>Tutti i campi del modello: ciò che c'è scritto di suo, poi i dati dell'intervento, poi le correzioni del tecnico.</summary>
        public static IReadOnlyDictionary<string, string> Valori(ModelloAperto modello, Intervento i, DocumentoPrevisto d, ProfiloFiorenza profilo)
        {
            ArgumentNullException.ThrowIfNull(modello);
            var scritti = Uniti(d.Dati, Correzioni(i, d));
            return modello.Campi.ToDictionary(c => c.Id, c => scritti.TryGetValue(c.Id, out var valore) && Ammesso(c, valore) ? valore : c.Partenza(profilo));
        }

        /// <summary>Una voce che nel menu del modello non c'è non si può scegliere.</summary>
        internal static bool Ammesso(CampoDocumento campo, string valore) => campo.Tipo != TipoCampo.Scelta || campo.Scelte.Contains(valore);

        private static Dictionary<string, string> Uniti(IReadOnlyDictionary<string, string> dati, IReadOnlyDictionary<string, string> correzioni)
        {
            var uniti = dati.ToDictionary(v => v.Key, v => v.Value);
            foreach (var (campo, valore) in correzioni) uniti[campo] = valore;
            return uniti;
        }
    }
}
