using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using PersonalAutomationTool.Shell.Infrastruttura;
using PersonalAutomationTool.Sites.ImcFiorenza.Componenti;
using PersonalAutomationTool.Sites.ImcFiorenza.Documenti;
using PersonalAutomationTool.Sites.ImcFiorenza.Lavoro;
using PersonalAutomationTool.Sites.ImcFiorenza.Posta;
using PersonalAutomationTool.Sites.ImcFiorenza.Rete;
using PersonalAutomationTool.Sites.ImcFiorenza.Strumenti;
using PersonalAutomationTool.Sites.ImcFiorenza.TimbroFirma;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Interventi
{
    public enum TonoEsito
    {
        Fatto,
        Avviso,
        Errore,
    }

    /// <summary>Una riga del resoconto di ciò che il programma ha fatto.</summary>
    public sealed record VoceEsito(TonoEsito Tono, string Testo);

    /// <summary>
    /// Ciò che si fa a fine lavoro, dai dati dell'intervento: documenti compilati, archivi dei LOG e DUMP, invio in rete, bozze delle mail.
    /// Ogni passo si può rifare: ciò che è già a posto non si tocca. Un passo che non riesce non impedisce quelli che non dipendono da lui.
    ///
    /// <para>
    /// Due cose restano del tecnico, perché i documenti hanno valore legale: la firma sulla dichiarazione di conformità, che mette a mano o una
    /// volta per tutte nelle Impostazioni, e l'invio della mail. Il lavoro pesante è fuori dal thread di chi chiama; i metodi non lanciano, tranne che per l'annullamento.
    /// </para>
    /// </summary>
    internal sealed class CatenaIntervento
    {
        private readonly CartellaWork _work;
        private readonly ArchivioInterventi _archivio;
        private readonly ProfiloFiorenza _profilo;
        private readonly IReadOnlyDictionary<string, IDocumento> _documenti;
        private readonly LogDumpInRete _rete;
        private readonly FonteDestinatari _destinatari;
        private readonly IPosta _posta;
        private readonly Func<DateTime> _adesso;
        private readonly Action<string, Exception?> _anomalia;
        private readonly Func<FamigliaTreni, CatalogoComponenti?> _cataloghi;

        /// <param name="documenti">I documenti che il programma sa compilare, per chiave della pagina.</param>
        /// <param name="cataloghi">Gli apparati di una famiglia di treni: nessun documento e nessuna mail con un apparato che non c'è.</param>
        public CatenaIntervento(CartellaWork work, ArchivioInterventi archivio, ProfiloFiorenza profilo, IReadOnlyDictionary<string, IDocumento> documenti, Func<FamigliaTreni, CatalogoComponenti?> cataloghi,
                                LogDumpInRete rete, FonteDestinatari destinatari, IPosta posta, Func<DateTime> adesso, Action<string, Exception?> anomalia)
        {
            (_work, _archivio, _profilo, _documenti, _cataloghi) = (work, archivio, profilo, documenti, cataloghi);
            (_rete, _destinatari, _posta, _adesso, _anomalia) = (rete, destinatari, posta, adesso, anomalia);
        }

        /// <summary>Che cosa manca nell'intervento per compilare documenti e mail, o null.</summary>
        /// <param name="pagina">Solo ciò che serve a quel documento (la chiave della sua pagina); null per tutti e per la mail.</param>
        public static string? Manca(Intervento i, string? pagina = null)
        {
            ArgumentNullException.ThrowIfNull(i);
            bool foglio = pagina is null or ImcFiorenzaSiteModule.ChiaveFoglio, nc = pagina is null or ImcFiorenzaSiteModule.ChiaveNc;
            // La DDC non parla di avaria né di apparati. Il foglio di lavoro degli apparati ha una riga ciascuno: scritta a metà no, ancora tutta vuota sì.
            bool apparati = nc || (foglio && i.Lavori.Any(l => l.Sostituzioni.Any(s => s.Scritta)));
            (bool Serve, string Valore, string Nome)[] testi = [(foglio || nc, i.Avaria, "l'avaria"), (foglio, i.Descrizione, "la descrizione dell'intervento")];
            string[] mancanti =
            [
                .. testi.Where(t => t.Serve && string.IsNullOrWhiteSpace(t.Valore)).Select(t => t.Nome),
                .. i.Lavori.Where(l => apparati && l.Sostituzioni.Any(s => new[] { s.Apparato, s.PartNumber, s.SerialRimosso, s.SerialInstallato }.Any(string.IsNullOrWhiteSpace)))
                    .Select(l => $"i dati dell'apparato sostituito in {i.Cabina(l)}"),
            ];
            bool uno = mancanti is [var unico] && !unico.StartsWith("i ", StringComparison.Ordinal);
            return mancanti.Length == 0 ? null : $"{(uno ? "Manca" : "Mancano")} {string.Join(" e ", mancanti)}.";
        }

        /// <summary>Che cosa ferma documenti e mail: un dato che manca, o un apparato che non è di quel treno; null se si può andare avanti.</summary>
        /// <param name="pagina">Come in <see cref="Manca"/>: un problema della NC non ferma la DDC.</param>
        private string? Ferma(Intervento i, string? pagina = null) =>
            Manca(i, pagina) ?? (pagina == ImcFiorenzaSiteModule.ChiaveDdc ? null : ApparatiIntervento.FuoriCatalogo(i, _cataloghi)) ?? ApparatiIntervento.Discordi(i, Previsti(i, pagina), _documenti, _cataloghi);

        private IReadOnlyList<DocumentoPrevisto> Previsti(Intervento i, string? pagina) => [.. DocumentiIntervento.Previsti(i, _profilo).Where(d => pagina is null || d.Pagina == pagina)];

        /// <summary>Ciò che nei documenti resterebbe vuoto: si può fare lo stesso, ma va detto.</summary>
        /// <param name="pagina">Solo ciò che riguarda quel documento; null per tutti.</param>
        public static IReadOnlyList<string> Vuoti(Intervento i, string? pagina = null)
        {
            ArgumentNullException.ThrowIfNull(i);
            bool foglio = pagina is null or ImcFiorenzaSiteModule.ChiaveFoglio, nc = pagina is null or ImcFiorenzaSiteModule.ChiaveNc;
            (bool Vale, string Nome)[] vuoti =
            [
                .. i.Lavori.Select(l => (pagina != ImcFiorenzaSiteModule.ChiaveNc && l.Avviso.Length == 0, $"l'avviso di {i.Cabina(l)}")),
                (foglio && i.TipoIntervento == TipiIntervento.Correttiva && MomentoAvaria.Leggi(i.DataAvaria) is { Giorno: null, Libero: "" }, "la data dell'avaria"),
                .. i.PerTreno().Select(t => (foglio && Precompilazione.Sottosistema(t[0].Software).Length == 0 && !Scritto(i, t[0], "B18"), $"il Sottosistema SSB ({(t[0].Software.Trim() is { Length: > 0 } sw ? $"il software «{sw}» non è fra quelli conosciuti" : "manca il software")}: si sceglie con «Correggi»)")),
                (foglio && Precompilazione.DagliOrari(i) is null, "l'ora di inizio e di fine"),
                (pagina == ImcFiorenzaSiteModule.ChiaveNc ? Precompilazione.Durata(i) is null : foglio && i.TempoManuale is not null && Precompilazione.Durata(i) is null, "il tempo effettivo"),
                .. i.Lavori.Select(l => ((foglio || nc) && l.Sostituzioni.Any(s => s.Scritta && s.Revisione.Trim().Length == 0), $"la revisione dell'apparato di {i.Cabina(l)}")),
                (pagina == ImcFiorenzaSiteModule.ChiaveFoglio && i.Lavori.SelectMany(l => l.Sostituzioni).ToArray() is { Length: > 0 } righe && !righe.Any(s => s.Scritta), "i componenti sostituiti, ancora da scegliere"),
                (foglio && i.PerTreno().Any(t => Precompilazione.SenzaStrumenti(i, t)), "gli strumenti utilizzati (si scelgono con un clic nella scheda «Dati»)"),
                (foglio && i.PerTreno().Any(t => t.Sum(l => l.Sostituzioni.Count) > Precompilazione.RigheApparati), $"nel foglio di lavoro, gli apparati dopo il {Precompilazione.RigheApparati}° (non ha altre righe)"),
                (foglio && i.PerTreno().Any(t => NoteSenzaStrumenti(i, t[0])), $"nel foglio di lavoro, gli strumenti dopo il {Precompilazione.RigheStrumenti}° (vanno nelle «Note aggiuntive», che hai scritto a mano)"),
            ];
            return [.. vuoti.Where(v => v.Vale).Select(v => v.Nome)];
        }

        /// <summary>Gli strumenti che andrebbero nelle note non ci sono: il tecnico le ha riscritte con «Correggi…», e ciò che scrive lui vince.</summary>
        private static bool NoteSenzaStrumenti(Intervento i, LavoroCabina lavoro) =>
            i.Correzioni.GetValueOrDefault(DocumentiIntervento.ChiaveReport(lavoro))?.GetValueOrDefault(Precompilazione.Note) is { } note
            && i.Strumenti.Skip(Precompilazione.RigheStrumenti).Any(s => !note.Contains(s.Seriale.Length > 0 ? s.Seriale : s.Nome, StringComparison.OrdinalIgnoreCase));

        /// <summary>Il tecnico ha già scritto a mano quel campo del foglio di lavoro.</summary>
        private static bool Scritto(Intervento i, LavoroCabina lavoro, string campo) =>
            (i.Correzioni.GetValueOrDefault(DocumentiIntervento.ChiaveReport(lavoro))?.GetValueOrDefault(campo) ?? string.Empty).Trim().Length > 0;

        /// <summary>
        /// Gli strumenti già scaduti il giorno dell'intervento; null se nessuno. I documenti si fanno lo stesso, perché dicono ciò che si è usato
        /// davvero, ma hanno valore legale: va detto ogni volta, prima che partano.
        /// </summary>
        public static VoceEsito? TaratureScadute(Intervento i)
        {
            ArgumentNullException.ThrowIfNull(i);
            var giorno = DateOnly.FromDateTime(i.Giorno);
            string[] scaduti = [.. i.Strumenti.Where(s => s.Stato(giorno) == StatoTaratura.Scaduta).Select(s => $"{s.Nome} {s.Seriale} (scaduta il {s.TestoScadenza})")];
            return scaduti.Length == 0 ? null
                : new(TonoEsito.Avviso, $"Taratura già scaduta il giorno dell'intervento: {string.Join(", ", scaduti)}. Controlla «Strumenti utilizzati», nella scheda «Dati», prima di inviare.");
        }

        /// <summary>
        /// Prima i documenti, così una mail non prende mai quelli di prima, poi le bozze. Con la dichiarazione ancora da firmare ci si ferma: se preparare lo
        /// stesso le mail (<see cref="MailAsync"/>) lo decide il tecnico. LOG e DUMP non sono sempre richiesti, e hanno i loro pulsanti.
        /// </summary>
        /// <returns>Il resoconto, e i documenti da firmare: percorsi completi, vuoto se non ce n'è.</returns>
        public async Task<(IReadOnlyList<VoceEsito> Esiti, IReadOnlyList<string> DaFirmare)> DocumentiEMailAsync(string id, Action<string> avanzamento, CancellationToken annullamento)
        {
            var esiti = new List<VoceEsito>(await DocumentiAsync(id, avanzamento, annullamento).ConfigureAwait(false));
            if (_archivio.Trova(id) is not { } intervento) return (esiti, []);
            if (esiti.Any(e => e.Tono == TonoEsito.Errore)) return ([.. esiti, new(TonoEsito.Avviso, "Mail non preparata: prima vanno sistemati i documenti.")], []);

            // Senza la copia firmata la seconda cabina risulterebbe da firmare, quando basta chiudere il suo file.
            if (await Task.Run(() => Allinea(intervento), annullamento).ConfigureAwait(false) is { Count: > 0 } occupati) return ([.. esiti, .. occupati], []);
            var daFirmare = await Task.Run(() => DaFirmare(intervento), annullamento).ConfigureAwait(false);
            if (daFirmare.Count > 0) return (esiti, daFirmare);
            esiti.AddRange((await MailAsync(id, avanzamento, annullamento).ConfigureAwait(false)).Except(esiti)); // la stessa cosa non si dice due volte
            return (esiti, []);
        }

        /// <summary>
        /// C'è un documento da fare, o che non dice più ciò che dice l'intervento; o uno già pronto che l'intervento non ha ancora preso. Uno firmato non conta: non si rifà.
        /// Tocca il disco: fuori dal thread UI.
        /// </summary>
        internal bool DaCompilare(Intervento i) => Previsti(i, pagina: null).Any(d =>
        {
            var file = FileDocumento.Guarda(i, d, _work.Percorso, _archivio.ConTolti);
            return DocumentiIntervento.Stato(i, d, file, DocumentiIntervento.ImprontaDati(i, d, _profilo)) is StatoDocumento.Mancante or StatoDocumento.Superato or StatoDocumento.AltroTimbro
                || file.Any(f => f.Origine is Origine.Programma or Origine.Firmato && FileDocumento.Annotato(i, f.Relativo) is not { Passato: false });
        });

        /// <summary>
        /// Perché un documento compilato per conto suo non può prendere quel nome, da mettere dopo il nome del file: è di un intervento, anche tolto dall'elenco, e finirebbe nella
        /// sua mail. Null se può. Non tocca il disco.
        /// </summary>
        internal string? DocumentoDi(string file)
        {
            string work = _work.Percorso;
            if (!CartellaWork.ContenutoIn(file, work)) return null;
            bool E(string documento) => CartellaWork.StessoPercorso(Path.Combine(work, documento), file);
            if (_archivio.Tutti.FirstOrDefault(i => NomiFiorenza.FileDeiDocumenti(i).Any(E)) is { } suo)
                return $"è un documento dell'intervento {suo.Titolo}. Per cambiarlo aprilo da lì con «Correggi…»; altrimenti scegli un altro nome.";
            return _archivio.ConTolti.FirstOrDefault(i => i.Generati.Any(g => !g.Value.Passato && E(g.Key))) is { } altro ? $"è un documento dell'intervento {FileDocumento.Chi(altro)}: scegli un altro nome." : null;
        }

        /// <summary>
        /// A che punto è l'intervento in «work». Di un file firmato si annota di chi è, prima che qualcuno lo sposti. Tocca il disco: fuori dal thread UI.
        /// </summary>
        internal StatoIntervento Leggi(Intervento i)
        {
            var stato = StatoIntervento.Leggi(i, _profilo, _work.Percorso, _archivio.ConTolti);
            Ricorda(stato.Documenti.SelectMany(d => d.Tutti));
            return stato;
        }

        /// <summary>Annota quali bozze sono rimaste indietro: lo dice anche l'elenco, che non guarda il disco. Una bozza rifatta intanto vale com'è.</summary>
        /// <param name="i">L'intervento com'era quando se ne è letto lo stato.</param>
        internal void AnnotaBozze(Intervento i, StatoIntervento stato)
        {
            var cambiate = i.Lavori.Where(l => l.BozzaIndietro != stato.BozzeIndietro.Contains(l)).ToList();
            if (cambiate.Count > 0) _archivio.Modifica(i.Id, a => cambiate.Aggregate(a, (attuale, lavoro) => attuale.Con(lavoro, l => l.Bozza == lavoro.Bozza ? l with { BozzaIndietro = !lavoro.BozzaIndietro } : l)));
        }

        /// <summary>
        /// Un file firmato è di chi aveva quel nome quando lo si è visto la prima volta: spostato e poi rimesso, quando il nome è di un altro intervento, lo si sa ancora. E una
        /// versione di prima rimessa nella cartella è quella che si firma.
        /// </summary>
        private void Ricorda(IEnumerable<FileDocumento> file)
        {
            foreach (var f in file.Where(f => f.DaRicordare is not null)) _archivio.Visto(f.DaRicordare!, f.Relativo, f.Contenuto!);
        }

        /// <summary>Le dichiarazioni senza firma, dopo <see cref="Allinea"/>. Di due cabine basta firmarne una, l'altra ne sarà la copia; se una è già firmata, serve l'altra.</summary>
        private List<string> DaFirmare(Intervento i) =>
        [
            .. DocumentiIntervento.Previsti(i, _profilo).Where(d => d.Pagina == ImcFiorenzaSiteModule.ChiaveDdc)
                .Select(d => FileDocumento.Guarda(i, d, _work.Percorso, _archivio.ConTolti).FirstOrDefault(f => f.SenzaFirma)).OfType<FileDocumento>()
                .Select(f => Path.Combine(_work.Percorso, f.Relativo)),
        ];

        /// <summary>
        /// Un treno con due cabine ha lo stesso documento con due nomi: firmatone uno, l'altro ne diventa una copia. Solo se era ancora com'è uscito
        /// dal programma, dagli stessi dati.
        /// </summary>
        /// <returns>I file che non si sono lasciati scrivere: senza la firma le mail non partono.</returns>
        private List<VoceEsito> Allinea(Intervento i)
        {
            var occupati = new List<VoceEsito>();
            foreach (var documento in DocumentiIntervento.Previsti(i, _profilo).Where(d => d.File.Count > 1))
            {
                var file = FileDocumento.Guarda(i, documento, _work.Percorso, _archivio.ConTolti);
                FileDocumento[] firmati = [.. file.Where(f => f.Origine == Origine.Firmato)], altri = [.. file.Where(f => f.Origine == Origine.Programma)];
                if (!DocumentiIntervento.SeguiranoIl(firmati, altri)) continue;
                string firmato = Path.GetFileName(firmati[0].Relativo), adesso = firmato;
                try
                {
                    byte[] contenuto = File.ReadAllBytes(Path.Combine(_work.Percorso, firmati[0].Relativo));
                    foreach (var altro in altri)
                    {
                        adesso = Path.GetFileName(altro.Relativo);
                        ScritturaAtomica.Scrivi(Path.Combine(_work.Percorso, altro.Relativo), contenuto);
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    _anomalia($"IMC Fiorenza: {documento.Nome}, copia firmata non allineata", ex);
                    occupati.Add(new(TonoEsito.Errore, $"Mail non preparata: la firma di «{firmato}» vale anche per l'altra cabina, ma {ErroreDiFile.Spiega(ex, adesso)}."));
                }
            }
            return occupati;
        }

        // ------------------------------------------------------------------ documenti

        /// <summary>
        /// Compila i documenti che mancano e quelli nati da dati poi cambiati. Uno firmato non si tocca mai. Ognuno si confronta con il modello
        /// prima di salvarlo, come quando si compila a mano.
        /// </summary>
        public Task<IReadOnlyList<VoceEsito>> DocumentiAsync(string id, Action<string> avanzamento, CancellationToken annullamento) => DocumentiAsync(id, pagina: null, avanzamento, annullamento);

        /// <param name="pagina">Solo i documenti di quella pagina, per tutte le cabine: gli altri non si controllano e non si toccano. Null per tutti.</param>
        /// <inheritdoc cref="DocumentiAsync(string, Action{string}, CancellationToken)"/>
        public async Task<IReadOnlyList<VoceEsito>> DocumentiAsync(string id, string? pagina, Action<string> avanzamento, CancellationToken annullamento)
        {
            var esiti = new List<VoceEsito>();
            if (_archivio.Trova(id) is not { } intervento) return esiti;
            var previsti = Previsti(intervento, pagina);
            if (previsti.Count == 0) return [new(TonoEsito.Avviso, "Nessuna NC da compilare: con «Sostituzione componente» aggiungi prima il componente sostituito.")];
            if (Ferma(intervento, pagina) is { } manca)
                return [new(TonoEsito.Errore, $"{pagina switch { null => "Documenti non compilati", ImcFiorenzaSiteModule.ChiaveFoglio => "Report non compilato", ImcFiorenzaSiteModule.ChiaveDdc => "DDC non compilata", _ => "NC non compilata" }}. {manca}")];

            string work = _work.Percorso;
            var modelli = new Dictionary<string, ModelloAperto>(); // aprire un modello avvia Excel: più NC di fila usano lo stesso
            foreach (var previsto in previsti)
            {
                annullamento.ThrowIfCancellationRequested();
                string dati = DocumentiIntervento.ImprontaDati(intervento, previsto, _profilo);
                try
                {
                    var file = await Task.Run(() => FileDocumento.Guarda(intervento, previsto, work, _archivio.ConTolti), annullamento).ConfigureAwait(false);
                    var stato = DocumentiIntervento.Stato(intervento, previsto, file, dati);
                    Ricorda(file.Where(f => f.Origine == Origine.DiUnAltro));
                    if (stato is StatoDocumento.DiUnAltro or StatoDocumento.InUso)
                    {
                        esiti.Add(new(TonoEsito.Errore, $"{previsto.Nome}: {Impedimento(file)}"));
                        continue;
                    }
                    esiti.AddRange(await Task.Run(() => Adotta(intervento, file, dati), annullamento).ConfigureAwait(false));
                    if (stato is StatoDocumento.Pronto or StatoDocumento.Firmato or StatoDocumento.FirmatoSuperato) continue;

                    avanzamento($"Compilo {previsto.Nome}…");
                    if (!_documenti.TryGetValue(previsto.Pagina, out var documento)) continue;
                    if (!modelli.TryGetValue(previsto.Pagina, out var modello))
                        modelli[previsto.Pagina] = modello = await documento.ApriAsync(_work.Blueprints, annullamento).ConfigureAwait(false);
                    // Un modello in cui il riquadro di ISCOT non si riconosce esce senza firma, e lo si dice: mai una firma nel riquadro di un altro.
                    bool nonRiconosciuto = !previsto.Timbro.Assente && modello.ProblemaTimbro is not null;
                    var timbro = nonRiconosciuto ? TimbroIscot.Vuoto : previsto.Timbro;
                    var generato = await documento.GeneraAsync(modello, DocumentiIntervento.Valori(modello, intervento, previsto, _profilo), timbro, annullamento).ConfigureAwait(false);
                    int scritti = await Task.Run(() => Salva(id, previsto, generato, dati), annullamento).ConfigureAwait(false);
                    if (scritti > 0) esiti.Add(new(TonoEsito.Fatto, $"{previsto.Nome}: compilat{previsto.Finale}{(generato.Timbro.Firma is null ? string.Empty : $" e firmat{previsto.Finale}")}"));
                    // Mentre Excel compilava il tecnico può averne firmato uno, o messo nella cartella la scansione.
                    if (scritti < previsto.File.Count && _archivio.Trova(id) is { } adesso)
                        esiti.AddRange((await Task.Run(() => Adotta(adesso, FileDocumento.Guarda(adesso, previsto, work, _archivio.ConTolti), dati), annullamento).ConfigureAwait(false)).Except(esiti));
                    if (nonRiconosciuto) esiti.Add(new(TonoEsito.Avviso, $"{previsto.Nome}: {modello.ProblemaTimbro} Il documento va firmato a mano."));
                }
                catch (DocumentoException ex)
                {
                    if (ex.InnerException is not null) _anomalia($"IMC Fiorenza: {previsto.Nome}", ex);
                    esiti.Add(new(TonoEsito.Errore, $"{previsto.Nome}: {ex.Message}"));
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _anomalia($"IMC Fiorenza: {previsto.Nome} non compilato", ex);
                    esiti.Add(new(TonoEsito.Errore, $"{previsto.Nome}: {ex.Message}"));
                }
            }

            if (esiti.Any(e => e.Tono == TonoEsito.Fatto) && Vuoti(intervento, pagina) is { Count: > 0 } vuoti)
                esiti.Add(new(TonoEsito.Avviso, $"Nei documenti è rimasto vuoto: {string.Join(", ", vuoti)}"));
            if (pagina != ImcFiorenzaSiteModule.ChiaveNc && esiti.Any(e => e.Tono == TonoEsito.Fatto) && DocumentiIntervento.AvvisoTimbro(intervento, _profilo) is { } avviso) esiti.Add(new(TonoEsito.Avviso, avviso));
            if (esiti.All(e => e.Tono != TonoEsito.Errore)) esiti.AddRange(await Task.Run(() => TogliSuperati(id, work, pagina), annullamento).ConfigureAwait(false));
            if (esiti.Count == 0) esiti.Add(new(TonoEsito.Fatto, pagina is null ? "I documenti erano già pronti" : $"{string.Join(", ", previsti.Select(d => d.Nome))}: già a posto, niente da rifare"));
            if (pagina is null or ImcFiorenzaSiteModule.ChiaveFoglio && TaratureScadute(intervento) is { } scadute) esiti.Add(scadute);
            return esiti;
        }

        /// <summary>
        /// Salvando da «Correggi…» si riscrivono tutti i file del documento: perché ognuno di quelli che ci sono già andrebbe lasciato stare. Le stesse frasi dicono poi
        /// a <see cref="Correggi"/> che cosa il tecnico ha accettato di sostituire. Tocca il disco: fuori dal thread UI.
        /// </summary>
        internal IReadOnlyList<string> Intoccabili(string id, DocumentoPrevisto documento) => _archivio.Trova(id) is not { } i ? []
            : [.. FileDocumento.Guarda(i, documento, _work.Percorso, _archivio.ConTolti).Select(f => f.Intoccabile()).OfType<string>()];

        /// <summary>Di un documento che non si può fare, perché e che cosa può fare il tecnico: i file di un altro intervento, o quello che non si lascia leggere.</summary>
        private static string Impedimento(IReadOnlyList<FileDocumento> file)
        {
            var origine = file.Any(f => f.Origine == Origine.DiUnAltro) ? Origine.DiUnAltro : Origine.InUso;
            return string.Join(" ", file.Where(f => f.Origine == origine).Select(f => $"{f.Intoccabile()} {f.Rimedio()}"));
        }

        /// <summary>
        /// I file che l'intervento trova già pronti da adesso sono suoi, e un altro con lo stesso nome non li prende: quelli dello stesso lavoro cominciato in un altro
        /// intervento, i suoi rimessi nella cartella, e quelli che nessuno ha mai avuto, come una scansione firmata. Di uno firmato si ricorda com'è adesso.
        /// </summary>
        /// <returns>
        /// Ciò che il tecnico deve sapere, ogni volta finché è così: i file di cui non si è sicuri, e quelli firmati con dati che poi sono cambiati. Un lavoro annullato non mostra
        /// i suoi avvisi, e detto una volta sola andrebbe perso. Anche nell'annotazione un file incerto resta tale (<see cref="DocumentoFatto.Vista"/>): può tornare all'altro.
        /// </returns>
        private IReadOnlyList<VoceEsito> Adotta(Intervento i, IReadOnlyList<FileDocumento> file, string improntaDati)
        {
            var presi = new Dictionary<string, DocumentoFatto>(StringComparer.OrdinalIgnoreCase);
            var esiti = new List<VoceEsito>();
            void Avvisa(FileDocumento f, string testo) => esiti.Add(new(TonoEsito.Avviso, $"«{Path.GetFileName(f.Relativo)}» {testo}"));
            foreach (var f in file.Where(f => f.Origine is Origine.Programma or Origine.Firmato))
            {
                string contenuto = f.Contenuto!;
                var suo = FileDocumento.Annotato(i, f.Relativo);
                var fatto = (f.Versione ?? new DocumentoFatto(contenuto, string.Empty) { AMano = true }) with { Passato = false, Lasciato = false };
                bool cambiato = !fatto.E(contenuto) && (fatto.AMano || fatto.Firma is not null);
                if (f.GiaDi is { } altro) Avvisa(f, $"ha lo stesso nome di un documento di {FileDocumento.Chi(altro)}, e può essere il suo: si allega com'è. Controlla che sia di questo lavoro.");
                else if (cambiato)
                {
                    // Di due cabine l'altra ha una copia: rifatta la firma su una, sull'altra c'è ancora quella di prima.
                    var copia = file.FirstOrDefault(g => g.Origine == Origine.Firmato && g.Relativo != f.Relativo && fatto.E(g.Contenuto!));
                    Avvisa(f, "non è più quello di prima, che era già firmato: si allega com'è. Controlla che sia firmato e di questo lavoro."
                        + (copia is null ? string.Empty : $" «{Path.GetFileName(copia.Relativo)}» è ancora quello di prima: se va cambiato anche lì, eliminalo e riprova."));
                }
                else if (fatto.AMano && (f.Sconosciuto || !i.Concluso)) Avvisa(f, "era già nella cartella, e non risulta compilato per nessun intervento: si allega com'è. Controlla che sia firmato e di questo lavoro.");
                if (!fatto.E(contenuto)) fatto = f.GiaDi is not null || cambiato ? fatto with { Vista = contenuto } : fatto with { Firma = contenuto, Vista = null };
                if (fatto != suo) presi[f.Relativo] = fatto;
            }
            if (presi.Count > 0)
            {
                // Riscritto intanto: vale quello.
                static (string?, string?, bool?) Che(Intervento di, string relativo) => FileDocumento.Annotato(di, relativo) is var fatto ? (fatto?.Impronta, fatto?.Firma, fatto?.Passato) : default;
                _archivio.Modifica(i.Id, a => a with { Generati = Uniti(a.Generati, presi.Where(p => Che(a, p.Key) == Che(i, p.Key)).Select(p => KeyValuePair.Create(p.Key, p.Value.AlPostoDi(FileDocumento.Annotato(a, p.Key))))) });
                _archivio.SoloDi(i.Id, presi.Keys);
            }
            foreach (var f in file.Where(f => DocumentiIntervento.DiPrima(f, improntaDati))) Avvisa(f, "è firmato con i dati di prima, e non è stato toccato: se va rifatto, eliminalo e riprova.");
            return esiti;
        }

        private static Dictionary<string, DocumentoFatto> Uniti(IReadOnlyDictionary<string, DocumentoFatto> generati, IEnumerable<KeyValuePair<string, DocumentoFatto>> nuovi)
        {
            var uniti = new Dictionary<string, DocumentoFatto>(generati, StringComparer.OrdinalIgnoreCase);
            foreach (var (file, fatto) in nuovi) uniti[file] = fatto;
            return uniti;
        }

        /// <summary>I dati, o i nomi dei file, non sono più quelli con cui si è cominciato: si dice così, e si rifà.</summary>
        internal const string DatiCambiati = "i «Dati» dell'intervento sono cambiati mentre si compilava, e non è stato salvato. Riprova.";

        /// <summary>
        /// Scrive un documento appena compilato con i suoi nomi e lo annota nell'intervento. Solo i file che mancano o che sono ancora com'erano usciti dal programma: due
        /// cabine hanno due file, e uno può essere già firmato.
        /// </summary>
        /// <param name="improntaDati">I dati con cui è stato compilato.</param>
        /// <returns>Quanti file si sono scritti.</returns>
        /// <exception cref="DocumentoException">Un file non si è potuto scrivere, o è di un altro intervento; o intanto sono cambiati i dati. Quelli scritti sono annotati: si
        /// riconoscono e al giro dopo si rifanno.</exception>
        internal int Salva(string id, DocumentoPrevisto previsto, DocumentoGenerato generato, string improntaDati)
        {
            // Si riguarda adesso: per compilare ci vuole qualche secondo, e intanto il tecnico può aver cambiato un dato, corretto il documento o averlo firmato.
            if (Attuale(id, previsto) is not var (adesso, suo) || DocumentiIntervento.ImprontaDati(adesso, suo, _profilo) != improntaDati) throw new DocumentoException(DatiCambiati);
            var scritti = new List<string>();
            var fermi = new List<FileDocumento>();
            try
            {
                foreach (string file in previsto.File)
                {
                    var com = FileDocumento.Guarda(adesso, file, _work.Percorso, _archivio.ConTolti);
                    if (com.Origine is Origine.DiUnAltro or Origine.InUso) fermi.Add(com);
                    if (com.Intoccabile() is not null) continue;
                    try { ScritturaAtomica.Scrivi(Path.Combine(_work.Percorso, file), generato.Pdf); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { throw NonSalvato(ex, file); }
                    scritti.Add(file);
                }
            }
            finally
            {
                if (scritti.Count > 0) Annota(id, previsto, generato, scritti, improntaDati, correzioni: null);
            }
            return fermi.Count == 0 ? scritti.Count : throw new DocumentoException(Impedimento(fermi));
        }

        /// <summary>
        /// Scrive un documento corretto a mano nella sua pagina, con tutti i suoi nomi, e ricorda le correzioni nell'intervento. O tutti i file o nessuno.
        /// </summary>
        /// <param name="previsto">Il documento con i dati che la pagina ha mostrato.</param>
        /// <param name="correzioni">Ciò che il tecnico ha cambiato.</param>
        /// <param name="accettati">Che cosa ha accettato di sostituire (<see cref="Intoccabili"/>): per generare ci vuole qualche secondo, e un file firmato intanto non si tocca.</param>
        /// <exception cref="DocumentoException">Non salvato: resta tutto com'era.</exception>
        internal void Correggi(string id, DocumentoPrevisto previsto, DocumentoGenerato generato, IReadOnlyDictionary<string, string> correzioni, IReadOnlyList<string> accettati)
        {
            if (Attuale(id, previsto) is not var (adesso, suo)) throw new DocumentoException("Non salvato: questo documento non è più fra quelli dell'intervento.");
            if (!DocumentiIntervento.StessiDati(suo.Dati, previsto.Dati)) throw new DocumentoException("Non salvato: i «Dati» dell'intervento sono cambiati. Riprova.");
            var ceRano = FileDocumento.Guarda(adesso, previsto, _work.Percorso, _archivio.ConTolti);
            if (ceRano.Select(f => f.Intoccabile()).FirstOrDefault(m => m is not null && !accettati.Contains(m)) is { } motivo)
                throw new DocumentoException($"Non salvato. {motivo} È successo mentre si generava il documento: riprova, e scegli se sostituirlo.");

            var prima = new List<(string Percorso, byte[]? Contenuto)>();
            foreach (string file in previsto.File)
            {
                string percorso = Path.Combine(_work.Percorso, file);
                try
                {
                    byte[]? contenuto = File.Exists(percorso) ? File.ReadAllBytes(percorso) : null;
                    ScritturaAtomica.Scrivi(percorso, generato.Pdf);
                    prima.Add((percorso, contenuto));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    Rimetti(prima);
                    throw NonSalvato(ex, file);
                }
            }
            Ricorda(ceRano); // quello firmato che si è sostituito: se torna, si riconosce
            Annota(id, previsto, generato, previsto.File, improntaDati: null, correzioni);
        }

        /// <summary>L'intervento e il suo documento come sono adesso; null se non ci sono più, o se il documento ha cambiato nome.</summary>
        private (Intervento, DocumentoPrevisto)? Attuale(string id, DocumentoPrevisto previsto) =>
            _archivio.Trova(id) is { } i && Previsti(i, previsto.Pagina).FirstOrDefault(d => d.Chiave == previsto.Chiave) is { } suo && suo.File.SequenceEqual(previsto.File) ? (i, suo) : null;

        private static DocumentoException NonSalvato(Exception causa, string file) => new($"Non salvato. {ErroreDiFile.Frase(causa, Path.GetFileName(file))}", causa: causa);

        /// <summary>I file come erano prima di cominciare a sostituirli: con due cabine, uno può essere già stato scritto quando l'altro non si lascia toccare.</summary>
        private void Rimetti(IEnumerable<(string Percorso, byte[]? Contenuto)> prima)
        {
            foreach (var (percorso, contenuto) in prima)
            {
                try
                {
                    if (contenuto is null) File.Delete(percorso);
                    else ScritturaAtomica.Scrivi(percorso, contenuto);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _anomalia($"IMC Fiorenza: {Path.GetFileName(percorso)} non rimesso com'era", ex); }
            }
        }

        private void Annota(string id, DocumentoPrevisto previsto, DocumentoGenerato generato, IReadOnlyList<string> scritti, string? improntaDati, IReadOnlyDictionary<string, string>? correzioni)
        {
            string impronta = ContenutoLetto.CalcolaImpronta(generato.Pdf);
            var annotato = _archivio.Modifica(id, i =>
            {
                var suo = previsto;
                if (correzioni is not null)
                {
                    (i, var rimaste) = ApparatiIntervento.Riporta(i, previsto, _documenti.GetValueOrDefault(previsto.Pagina)?.Componenti, correzioni, _cataloghi);
                    var tutte = i.Correzioni.Where(c => c.Key != previsto.Chiave).ToDictionary(c => c.Key, c => c.Value);
                    if (rimaste.Count > 0) tutte[previsto.Chiave] = rimaste;
                    i = i with { Correzioni = tutte };
                    suo = DocumentiIntervento.Previsti(i, _profilo).FirstOrDefault(d => d.Chiave == previsto.Chiave) ?? previsto;
                }
                var fatto = new DocumentoFatto(impronta, improntaDati ?? DocumentiIntervento.ImprontaDati(i, suo, _profilo),
                    (generato.Timbro.Assente ? suo.Timbro : generato.Timbro).Impronta, Firmato: generato.Timbro.Firma is not null);
                return i with { Generati = Uniti(i.Generati, scritti.Select(file => KeyValuePair.Create(file, fatto.AlPostoDi(FileDocumento.Annotato(i, file))))) };
            });
            if (annotato is not null) _archivio.SoloDi(id, scritti); // tolto dall'elenco in questo istante: il file resta di chi era
        }

        /// <summary>
        /// Cambiando impianto, giorno o tecnico i documenti cambiano nome: quelli con il nome di prima, se sono ancora come li ha scritti il
        /// programma, si tolgono. In una cartella con due Report diversi si allegherebbe quello sbagliato. Quelli firmati restano, e restano annotati: un altro
        /// intervento con quel nome non deve prenderli per i suoi.
        /// </summary>
        /// <param name="pagina">Solo i documenti di quella pagina; null per tutti.</param>
        private List<VoceEsito> TogliSuperati(string id, string work, string? pagina)
        {
            var esiti = new List<VoceEsito>();
            if (_archivio.Trova(id) is not { } intervento) return esiti;
            var validi = DocumentiIntervento.Previsti(intervento, _profilo).SelectMany(d => d.File).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var passati = new List<string>(); // eliminati, o spostati dal tecnico: se una loro versione torna, si riconosce
            var lasciati = new Dictionary<string, string>(); // con la loro impronta
            foreach (var (file, fatto) in intervento.Generati.Where(g => !g.Value.Passato && !validi.Contains(g.Key) && (pagina is null || NomiFiorenza.Pagina(g.Key) == pagina)))
            {
                string percorso = Path.Combine(work, file);
                if (File.Exists(percorso))
                {
                    if (FileDocumento.Impronta(percorso) is not { } impronta) continue; // non si legge: può essere firmato, e al giro dopo si riguarda
                    if (!fatto.Versioni.Any(v => !v.AMano && v.Impronta == impronta))
                    {
                        if (fatto.Lasciato) continue; // lo si è già detto
                        esiti.Add(new(TonoEsito.Avviso, $"«{Path.GetFileName(file)}» ha il nome di prima ed è firmato: è rimasto nella cartella, controlla se serve ancora."));
                        lasciati[file] = impronta;
                        continue;
                    }
                    try { File.Delete(percorso); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        esiti.Add(new(TonoEsito.Avviso, $"«{Path.GetFileName(file)}» ha il nome di prima ma non si riesce a eliminare: {ErroreDiFile.Spiega(ex, Path.GetFileName(file))}"));
                        continue; // al giro dopo si riprova
                    }
                }
                passati.Add(file);
            }
            if (passati.Count + lasciati.Count > 0)
                _archivio.Modifica(id, i => i with
                {
                    Generati = i.Generati.ToDictionary(g => g.Key, g => lasciati.TryGetValue(g.Key, out string? impronta) ? g.Value.ConQuello(impronta) with { Lasciato = true }
                        : passati.Contains(g.Key) ? g.Value with { Passato = true } : g.Value),
                });
            return esiti;
        }

        // ------------------------------------------------------------------ archivi e rete

        /// <summary>Comprime le cartelle LOG e DUMP di questo intervento, e solo quelle.</summary>
        public async Task<IReadOnlyList<VoceEsito>> ArchiviAsync(string id, Action<string> avanzamento, CancellationToken annullamento)
        {
            if (_archivio.Trova(id) is not { } intervento) return [];
            string work = _work.Percorso;
            avanzamento("Controllo le cartelle LOG e DUMP…");
            var esito = await Task.Run(() => ArchiviatoreLogDump.Comprimi(intervento.CartelleLogDump().Select(c => Path.Combine(work, c)), n => avanzamento($"Comprimo {n}…"), annullamento), annullamento)
                .ConfigureAwait(false);
            await Task.Run(() => AnnotaScaricati(id), CancellationToken.None).ConfigureAwait(false);
            // Un archivio rifatto non è più quello che era in rete.
            if (esito.Creati.Count > 0) _archivio.Modifica(id, i => i.InRete is null ? i : i with { InRete = null });
            return Descrivi(esito);
        }

        internal static IReadOnlyList<VoceEsito> Descrivi(EsitoArchivi esito)
        {
            var esiti = new List<VoceEsito>();
            if (esito.Creati.Count > 0) esiti.Add(new(TonoEsito.Fatto, esito.Creati.Count == 1 ? "Creato 1 archivio ZIP" : $"Creati {esito.Creati.Count} archivi ZIP"));
            if (esito.Aggiornati.Count > 0) esiti.Add(new(TonoEsito.Fatto, esito.Aggiornati.Count == 1 ? "1 archivio ZIP era già aggiornato" : $"{esito.Aggiornati.Count} archivi ZIP erano già aggiornati"));
            esiti.AddRange(esito.MessiDaParte.Select(n => new VoceEsito(TonoEsito.Avviso, $"Lo ZIP di prima conteneva file che nella cartella non ci sono: è rimasto accanto, come «{n}»")));
            esiti.AddRange(esito.NonArchiviate.Select(n => new VoceEsito(TonoEsito.Avviso, $"ZIP non creato, «{n.Nome}»: {n.Motivo}")));
            if (esiti.Count == 0) esiti.Add(new(TonoEsito.Avviso, "Nessuna cartella LOG o DUMP da comprimere"));
            return esiti;
        }

        /// <summary>Aggiunge al server gli archivi di questo intervento.</summary>
        public async Task<IReadOnlyList<VoceEsito>> ReteAsync(string id, Action<string> avanzamento, CancellationToken annullamento)
        {
            if (_archivio.Trova(id) is not { } intervento) return [];
            string[] archivi = [.. intervento.CartelleLogDump().Select(c => Path.Combine(_work.Percorso, c + ".zip")).Where(File.Exists)];
            if (archivi.Length == 0) return [new(TonoEsito.Avviso, "In rete: non c'è ancora nessun archivio ZIP da inviare")];
            if (_rete.Connessione(out string problema) is not { } connessione)
                return [new(TonoEsito.Avviso, problema.Length == 0 ? "In rete: la connessione al server non è configurata" : $"In rete: {problema}")];

            avanzamento("Mi collego al server…");
            var esito = await _rete.InviaAsync(connessione, archivi, new Avanzamento(avanzamento), annullamento).ConfigureAwait(false);
            if (esito.Completo) _archivio.Modifica(id, i => i with { InRete = _adesso() });
            else if (esito.NonInviati.Any(n => n.DaControllare)) _archivio.Modifica(id, i => i.InRete is null ? i : i with { InRete = null });
            return Descrivi(esito);
        }

        internal static IReadOnlyList<VoceEsito> Descrivi(EsitoInvio esito)
        {
            if (esito.Connessione is { } connessione) return [new(TonoEsito.Errore, $"In rete: connessione non riuscita. {connessione}")];
            var esiti = new List<VoceEsito>();
            if (esito.Inviati.Count > 0) esiti.Add(new(TonoEsito.Fatto, esito.Inviati.Count == 1 ? "In rete: inviato 1 archivio" : $"In rete: inviati {esito.Inviati.Count} archivi"));
            if (esito.GiaPresenti.Count > 0) esiti.Add(new(TonoEsito.Fatto, $"In rete: già sul server e non toccati: {string.Join(", ", esito.GiaPresenti)}"));
            esiti.AddRange(esito.NonInviati.Select(n => new VoceEsito(TonoEsito.Errore, $"In rete: «{n.Nome}» non inviato. {n.Motivo}")));
            return esiti;
        }

        /// <summary>Senza <see cref="Progress{T}"/>, che rimanderebbe gli ultimi avanzamenti a invio già finito.</summary>
        internal sealed class Avanzamento(Action<string> mostra) : IProgress<AvanzamentoInvio>
        {
            public void Report(AvanzamentoInvio a) => mostra($"Invio {a.Numero} di {a.Totale}: {a.Nome} ({a.Percento}%)");
        }

        /// <summary>
        /// Annota che nelle cartelle LOG e DUMP c'è almeno un file. Lo si guarda finché l'intervento è aperto: a lavoro finito le cartelle possono
        /// non esserci più.
        /// </summary>
        private void AnnotaScaricati(string id)
        {
            if (_archivio.Trova(id) is not { Scaricati: false } intervento) return;
            if (StatoIntervento.Leggi(intervento, _profilo, _work.Percorso, _archivio.ConTolti).Scaricati) _archivio.Modifica(id, i => i with { Scaricati = true });
        }

        // ------------------------------------------------------------------ mail

        /// <summary>Gli ordini di lavoro prendono il nome che va nelle mail, con l'avviso scritto adesso nell'intervento. Tocca il disco: fuori dal thread UI.</summary>
        /// <returns>L'intervento com'è dopo; null se non c'è più.</returns>
        internal Intervento? RinominaOrdini(string id)
        {
            if (_archivio.Trova(id) is not { } intervento) return null;
            var modifica = OrdiniInCartella.Rinomina(intervento, _work.Percorso, _archivio.ConTolti, (treno, nome, daParte) => _archivio.OrdineMessoDaParte(intervento, treno, nome, daParte));
            return modifica is null ? intervento : _archivio.Modifica(id, modifica);
        }

        /// <summary>Apre in Outlook una bozza per cabina, con destinatari, testo e allegati. La invia il tecnico.</summary>
        public async Task<IReadOnlyList<VoceEsito>> MailAsync(string id, Action<string> avanzamento, CancellationToken annullamento)
        {
            if (_archivio.Trova(id) is not { } intervento) return [];
            if (Ferma(intervento) is { } manca) return [new(TonoEsito.Errore, $"Mail non preparata. {manca}")];

            var esiti = new List<VoceEsito>();
            string work = _work.Percorso;
            avanzamento("Preparo le mail…");
            intervento = await Task.Run(() => RinominaOrdini(id), annullamento).ConfigureAwait(false) ?? intervento;
            var (cercati, avvisi) = await Task.Run(() =>
            {
                List<VoceEsito> avvisi = [.. Allinea(intervento), .. Riguarda(intervento)];
                return (intervento.Lavori.Select(l => (Lavoro: l, Allegati: AllegatiMail.Cerca(intervento, l, work, _archivio.ConTolti))).ToList(), avvisi);
            }, annullamento).ConfigureAwait(false);
            esiti.AddRange(avvisi);
            if (avvisi.Any(e => e.Tono == TonoEsito.Errore)) return esiti;
            foreach (var (lavoro, allegati) in cercati)
            {
                if (allegati.Mancanti.Count > 0) esiti.Add(new(TonoEsito.Errore, $"Mail {Cabina(intervento, lavoro)} non preparata: manca {string.Join(" e ", allegati.Mancanti)}"));
                else esiti.AddRange(allegati.Avvisi.Select(a => new VoceEsito(TonoEsito.Avviso, a)));
            }
            if (cercati.All(c => c.Allegati.Mancanti.Count > 0)) return esiti;
            var pronti = await Task.Run(() => cercati.Where(c => c.Allegati.Mancanti.Count == 0).Select(c => (c.Lavoro, c.Allegati, Impronte: AllegatiMail.Impronte(intervento, c.Allegati.File, work, _archivio.ConTolti))).ToList(), annullamento).ConfigureAwait(false);
            // Di due mail una sola è rimasta indietro: l'altra va ancora bene, e riaprirla ne lascerebbe due uguali.
            var indietro = !intervento.Concluso ? [] : await Task.Run(() => StatoIntervento.Leggi(intervento, _profilo, work, _archivio.ConTolti).BozzeIndietro, annullamento).ConfigureAwait(false);
            var ferme = indietro.Count == 0 ? [] : pronti.Where(p => !indietro.Contains(p.Lavoro)).Select(p => p.Lavoro).ToList();
            pronti = [.. pronti.Where(p => !ferme.Contains(p.Lavoro))];
            if (TaratureScadute(intervento) is { } scadute) esiti.Add(scadute);

            try
            {
                var destinatari = await DestinatariAsync(esiti).ConfigureAwait(false);
                annullamento.ThrowIfCancellationRequested();
                await _posta.ApriAsync([.. pronti.Select(p => ComposizioneMail.Componi(intervento, p.Lavoro, destinatari, p.Allegati.File, _adesso()))]).ConfigureAwait(false);
            }
            catch (PostaException ex)
            {
                _anomalia("IMC Fiorenza: mail non preparata", ex.InnerException);
                esiti.Add(new(TonoEsito.Errore, $"Mail non preparata. {ex.Message}"));
                return esiti;
            }

            DateTime adesso = _adesso();
            _archivio.Modifica(id, i => pronti.Aggregate(i, (attuale, p) => attuale.Con(p.Lavoro, l => l with { Bozza = adesso, NellaBozza = p.Impronte, TestoBozza = ComposizioneMail.Impronta(intervento, p.Lavoro), BozzaIndietro = false })));
            bool rifatte = pronti.Any(p => p.Lavoro.Bozza is not null), una = pronti.Count == 1;
            esiti.Add(new(TonoEsito.Fatto, (una ? $"Mail{(ferme.Count == 0 ? string.Empty : $" di {intervento.Cabina(pronti[0].Lavoro)}")} pronta in Outlook: controllala e inviala" : $"{pronti.Count} mail pronte in Outlook, una per cabina: controllale e inviale")
                + (!rifatte ? string.Empty : una ? ". Se c'è ancora la bozza di prima, chiudila" : ". Se ci sono ancora le bozze di prima, chiudile")));
            if (ferme.Count > 0) esiti.Add(new(TonoEsito.Fatto, $"La mail di {string.Join(" e di ", ferme.Select(intervento.Cabina))} non è cambiata, e non si è riaperta: se ti serve, premi di nuovo «Prepara mail»"));
            return esiti;
        }

        /// <summary>
        /// I documenti un attimo prima di allegarli: per compilarli, o per rispondere a una domanda, può essere passato del tempo, e la mail dice ciò che dice
        /// l'intervento adesso. Uno compilato con altri dati ferma tutto, e si rifà da solo; uno firmato resta com'è, ma lo si dice.
        /// </summary>
        private List<VoceEsito> Riguarda(Intervento i)
        {
            var esiti = new List<VoceEsito>();
            var superati = new List<string>();
            foreach (var d in Previsti(i, pagina: null))
            {
                var file = FileDocumento.Guarda(i, d, _work.Percorso, _archivio.ConTolti);
                string dati = DocumentiIntervento.ImprontaDati(i, d, _profilo);
                Ricorda(file.Where(f => f.Origine == Origine.DiUnAltro));
                esiti.AddRange(Adotta(i, file, dati));
                var stato = DocumentiIntervento.Stato(i, d, file, dati);
                if (DocumentiIntervento.DaRifare(file, dati)) superati.Add(d.Nome); // anche se all'altra cabina il suo manca
                // La mail elenca gli apparati sostituiti com'è l'intervento adesso: un Report o una NC firmati prima dell'ultima modifica possono dirne altri.
                else if (stato == StatoDocumento.FirmatoSuperato && i.Lavori.Any(l => l.Sostituzioni.Count > 0) && _documenti.GetValueOrDefault(d.Pagina)?.Componenti is not null)
                    esiti.Add(new(TonoEsito.Avviso, $"{d.Nome}: l'intervento è cambiato dopo averlo compilato. Controlla che dica gli stessi apparati della mail"));
            }
            if (superati.Count > 0) esiti.Add(new(TonoEsito.Errore, $"Mail non preparata: i «Dati» sono cambiati dopo aver compilato {string.Join(" e ", superati)}. Premi di nuovo «Prepara mail»."));
            return esiti;
        }

        /// <summary>Quelli di SharePoint o dell'ultima copia; se non ce n'è nessuno, quelli dell'ultima «DDC &amp; Report» inviata.</summary>
        private async Task<DestinatariMail> DestinatariAsync(List<VoceEsito> esiti)
        {
            var attuali = _destinatari.Attuali;
            if (!attuali.Vuoti) return attuali;
            if (await _posta.UltimiDestinatariAsync().ConfigureAwait(false) is not { } ultimi)
            {
                esiti.Add(new(TonoEsito.Avviso, "Destinatari sconosciuti: scrivili nella mail, o una volta per tutte in Sviluppo › Destinatari mail"));
                return attuali;
            }
            try { _destinatari.SalvaQui(ultimi); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { _anomalia("IMC Fiorenza: destinatari non salvati", ex); }
            esiti.Add(new(TonoEsito.Avviso, "Destinatari presi dalla tua ultima mail «DDC & Report»: controllali. Da ora il programma usa questi"));
            return ultimi;
        }

        private static string Cabina(Intervento i, LavoroCabina l) => $"{NomiFiorenza.Treno(i.Tipo, l.Treno)} Cab{l.Cabina}";
    }
}
