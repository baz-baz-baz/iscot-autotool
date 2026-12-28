using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PersonalAutomationTool.Shell.Siti;
using PersonalAutomationTool.Sites.ImcFiorenza.Posta;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Interventi
{
    /// <summary>A che punto è un intervento, in poche parole.</summary>
    public sealed record FaseIntervento(LivelloStato Livello, string Testo)
    {
        /// <summary>Senza guardare il disco: per gli elenchi.</summary>
        public static FaseIntervento Di(Intervento i)
        {
            ArgumentNullException.ThrowIfNull(i);
            if (CatenaIntervento.Manca(i) is not null) return new(LivelloStato.Attenzione, "Da compilare");
            if (i.Concluso) return i.Lavori.Any(l => l.BozzaIndietro) ? new(LivelloStato.Attenzione, "Mail da ricontrollare") : new(LivelloStato.Ok, "Completato");
            bool tutti = NomiFiorenza.FileDeiDocumenti(i).All(d => FileDocumento.Annotato(i, d) is { Passato: false }); // si compilano uno alla volta: con la sola DDC non è ora della mail
            return new(LivelloStato.Attenzione, tutti ? "Mail da preparare" : "Da completare");
        }
    }

    /// <summary>Un documento dell'intervento e a che punto è.</summary>
    /// <param name="DaFirmare">È la dichiarazione, compilata ma senza la firma: la deve mettere il tecnico.</param>
    /// <param name="Manca">Il file che manca, se gli altri ci sono: chi ha due cabine può averne già uno firmato.</param>
    public sealed record RigaDocumento(DocumentoPrevisto Documento, StatoDocumento Stato, bool DaFirmare = false, string? Manca = null)
    {
        /// <summary>Quello che chiede qualcosa al tecnico, o il primo: è quello che si apre. Dentro «work».</summary>
        public string File { get; init; } = Documento.File[0];

        /// <summary>Un file non l'ha scritto il programma: era già nella cartella, e si dà per firmato.</summary>
        public bool AMano { get; init; }

        /// <summary>L'intervento di cui può essere un file che si dà per firmato; null se si è sicuri.</summary>
        internal Intervento? GiaDi { get; init; }

        /// <summary>Il file firmato con dati che poi sono cambiati; null se non c'è. Dentro «work».</summary>
        public string? DiPrima { get; init; }

        /// <summary>Il file di un altro intervento che ha preso quel nome; null se non c'è.</summary>
        internal FileDocumento? Altrui { get; init; }

        /// <summary>Tutti i suoi file, uno per cabina.</summary>
        internal IReadOnlyList<FileDocumento> Tutti { get; init; } = [];
    }

    /// <summary>Ciò che di un intervento c'è davvero in «work».</summary>
    /// <param name="Cartelle">Le cartelle LOG e DUMP che ci sono.</param>
    /// <param name="Vuote">Quante di queste non hanno ancora nessun file.</param>
    /// <param name="Archivi">Quanti <c>.zip</c> ci sono.</param>
    public sealed record StatoIntervento(int Cartelle, int Vuote, int Archivi, IReadOnlyList<RigaDocumento> Documenti)
    {
        /// <summary>Le mail già aperte in Outlook che non dicono, o non hanno, più ciò che dovrebbero.</summary>
        internal IReadOnlyList<LavoroCabina> BozzeIndietro { get; init; } = [];

        /// <summary>In almeno una cartella c'è un file.</summary>
        public bool Scaricati => Cartelle > Vuote;

        /// <summary>C'è qualcosa di scaricato, o già compresso: solo allora LOG e DUMP sono un passo da fare. Non tutti gli interventi li richiedono.</summary>
        public bool DaMandare => Scaricati || Archivi > 0;

        /// <summary>Ogni cartella con dei file ha già il suo ZIP.</summary>
        public bool Compressi => Archivi > 0 && Archivi >= Cartelle - Vuote;

        /// <summary>Tocca il disco: fuori dal thread UI. Ciò che non si legge conta come mancante.</summary>
        /// <param name="archivio">Tutti gli interventi, anche quelli tolti (<see cref="ArchivioInterventi.ConTolti"/>).</param>
        public static StatoIntervento Leggi(Intervento i, ProfiloFiorenza profilo, string work, IReadOnlyList<Intervento> archivio)
        {
            ArgumentNullException.ThrowIfNull(i);
            int cartelle = 0, vuote = 0, archivi = 0;
            foreach (string cartella in i.CartelleLogDump().Select(c => Path.Combine(work, c)))
            {
                if (File.Exists(cartella + ".zip")) archivi++;
                if (!Directory.Exists(cartella)) continue;
                cartelle++;
                try { if (!Directory.EnumerateFiles(cartella, "*", SearchOption.AllDirectories).Any()) vuote++; }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
            RigaDocumento[] documenti = [.. DocumentiIntervento.Previsti(i, profilo).Select(d => Riga(i, d, FileDocumento.Guarda(i, d, work, archivio), DocumentiIntervento.ImprontaDati(i, d, profilo)))];
            return new StatoIntervento(cartelle, vuote, archivi, documenti)
            {
                BozzeIndietro = [.. i.Lavori.Where(l => AllegatiMail.BozzaIndietro(i, l, documenti, work, archivio) ?? l.BozzaIndietro)], // se non si può sapere, com'era
            };
        }

        private static RigaDocumento Riga(Intervento i, DocumentoPrevisto d, IReadOnlyList<FileDocumento> file, string improntaDati)
        {
            var stato = DocumentiIntervento.Stato(i, d, file, improntaDati);
            var daFirmare = d.Pagina == ImcFiorenzaSiteModule.ChiaveDdc && stato is StatoDocumento.Pronto or StatoDocumento.Firmato or StatoDocumento.FirmatoSuperato ? DocumentiIntervento.DaFirmare(file) : [];
            var altrui = file.FirstOrDefault(f => f.Origine == Origine.DiUnAltro);
            var manca = stato == StatoDocumento.Mancante && file.Any(f => f.Origine != Origine.Assente) ? file.First(f => f.Origine == Origine.Assente) : null;
            var diPrima = stato == StatoDocumento.FirmatoSuperato ? file.FirstOrDefault(f => DocumentiIntervento.DiPrima(f, improntaDati)) : null;
            var chiede = altrui ?? file.FirstOrDefault(f => f.Origine == Origine.InUso) ?? daFirmare.FirstOrDefault() ?? diPrima ?? file[0];
            return new(d, stato, daFirmare.Count > 0, manca is null ? null : Path.GetFileName(manca.Relativo)) { File = chiede.Relativo, DiPrima = diPrima?.Relativo, Altrui = altrui, AMano = file.Any(f => f is { Origine: Origine.Firmato, Fatto: null }), GiaDi = file.FirstOrDefault(f => f.GiaDi is not null)?.GiaDi, Tutti = file };
        }

        /// <summary>Che cosa resta da fare al tecnico.</summary>
        public string ProssimoPasso(Intervento i)
        {
            ArgumentNullException.ThrowIfNull(i);
            if (CatenaIntervento.Manca(i) is { } manca) return manca;
            if (!i.Concluso && Documenti.FirstOrDefault(d => d.Stato == StatoDocumento.DiUnAltro) is { } altrui)
            {
                string altro = altrui.Altrui is { Altro: { } suo } ? FileDocumento.Chi(suo) : "un altro intervento";
                return altrui.Altrui?.Parentela switch
                {
                    Parentela.RifattoDopo => $"Questo lavoro è stato rifatto in un altro intervento, {altro}: prepara la mail da lì. Quello che non serve più si toglie dall'elenco.",
                    Parentela.CominciatoPrima => $"I documenti nella cartella sono di {altro}, lo stesso lavoro cominciato prima: se lo hai rifatto qui, togli quello dall'elenco e passano a questo.",
                    Parentela.GiaSpedito => $"Questo lavoro è già partito con {altro}: se questo intervento non serve più, toglilo dall'elenco; se va rifatto, sposta quei documenti in un'altra cartella.",
                    _ => $"{altrui.Documento.Nome}: nella cartella c'è il file di un altro intervento sullo stesso treno, {altro}. Spostalo in un'altra cartella, poi premi «Prepara mail» nella scheda «Email».",
                };
            }
            if (!i.Concluso && Documenti.FirstOrDefault(d => d.Stato == StatoDocumento.InUso) is { } occupato)
                return $"«{Path.GetFileName(occupato.File)}» è in uso in un altro programma, e non si può controllare: chiudilo.";
            if (Documenti.Any(d => d.Stato is StatoDocumento.Mancante or StatoDocumento.Superato or StatoDocumento.AltroTimbro))
                return i.Concluso ? "Le mail sono già preparate, ma i documenti non sono più quelli: se servono aggiornati, premi di nuovo «Prepara mail»."
                    : "Dati completi: i documenti si compilano da soli lasciando la scheda «Dati», o con «Prepara mail».";
            if (i.Concluso && i.Lavori.Where(l => l.BozzaIndietro).ToList() is { Count: > 0 } indietro)
                return $"Dati o documenti sono cambiati dopo aver preparato {(indietro.Count > 1 ? "le mail: se non sono ancora partite, chiudi le bozze" : $"la mail{(i.Lavori.Count > 1 ? $" di {i.Cabina(indietro[0])}" : string.Empty)}: se non è ancora partita, chiudi la bozza")} in Outlook e premi di nuovo «Prepara mail» nella scheda «Email».";
            if (i.Concluso) return "Controlla le mail in Outlook e inviale.";
            if (Documenti.FirstOrDefault(d => d.Stato == StatoDocumento.FirmatoSuperato) is { } vecchio)
                return $"«{Path.GetFileName(vecchio.DiPrima)}» è firmato con i dati di prima: controllalo e, se va rifatto, eliminalo. Se va bene così, "
                    + (Documenti.FirstOrDefault(d => d.DaFirmare) is { } daFirmare ? $"firma «{Path.GetFileName(daFirmare.File)}», poi premi «Prepara mail» nella scheda «Email»." : "premi «Prepara mail» nella scheda «Email».");
            return Documenti.Any(d => d.DaFirmare) ? "Firma la DDC e salvala con lo stesso nome, poi premi «Prepara mail» nella scheda «Email»." : "Documenti pronti: premi «Prepara mail» nella scheda «Email».";
        }
    }
}
