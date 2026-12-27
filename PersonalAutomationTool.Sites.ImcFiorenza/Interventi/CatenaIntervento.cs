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
                    .Select(l => $"i dati dell'apparato sostituito in Cab{l.Cabina}"),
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
                .. i.Lavori.Select(l => (pagina != ImcFiorenzaSiteModule.ChiaveNc && l.Avviso.Length == 0, $"l'avviso di Cab{l.Cabina}")),
                (foglio && i.TipoIntervento == TipiIntervento.Correttiva && MomentoAvaria.Leggi(i.DataAvaria) is { Giorno: null, Libero: "" }, "la data dell'avaria"),
                (foglio && Precompilazione.DagliOrari(i) is null, "l'ora di inizio e di fine"),
                (pagina == ImcFiorenzaSiteModule.ChiaveNc ? Precompilazione.Durata(i) is null : foglio && i.TempoManuale is not null && Precompilazione.Durata(i) is null, "il tempo effettivo"),
                .. i.Lavori.Select(l => ((foglio || nc) && l.Sostituzioni.Any(s => s.Scritta && s.Revisione.Trim().Length == 0), $"la revisione dell'apparato di Cab{l.Cabina}")),
                (pagina == ImcFiorenzaSiteModule.ChiaveFoglio && i.Lavori.SelectMany(l => l.Sostituzioni).ToArray() is { Length: > 0 } righe && !righe.Any(s => s.Scritta), "i componenti sostituiti, ancora da scegliere"),
                (foglio && i.PerTreno().Any(t => Precompilazione.SenzaStrumenti(i, t)), "gli strumenti utilizzati (si scelgono con un clic nella scheda «Dati»)"),
                (foglio && i.PerTreno().Any(t => t.Sum(l => l.Sostituzioni.Count) > Precompilazione.RigheApparati), $"nel foglio di lavoro, gli apparati dopo il {Precompilazione.RigheApparati}° (non ha altre righe)"),
                (foglio && i.Strumenti.Count > Precompilazione.RigheStrumenti, $"nel foglio di lavoro, gli strumenti dopo il {Precompilazione.RigheStrumenti}° (non ha altre righe)"),
            ];
            return [.. vuoti.Where(v => v.Vale).Select(v => v.Nome)];
        }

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
        /// Documenti, mail e per ultimi LOG e DUMP, che non sono sempre richiesti: le mail non li aspettano. Con la dichiarazione ancora da firmare ci si
        /// ferma prima delle mail.
        /// </summary>
        /// <returns>Il resoconto, e i documenti da firmare: percorsi completi, vuoto se non ce n'è.</returns>
        public async Task<(IReadOnlyList<VoceEsito> Esiti, IReadOnlyList<string> DaFirmare)> TuttoAsync(string id, Action<string> avanzamento, CancellationToken annullamento)
        {
            var esiti = new List<VoceEsito>(await DocumentiAsync(id, avanzamento, annullamento).ConfigureAwait(false));
            if (esiti.All(e => e.Tono != TonoEsito.Errore) && _archivio.Trova(id) is { } intervento)
            {
                await Task.Run(() => Allinea(intervento), annullamento).ConfigureAwait(false);
                var daFirmare = await Task.Run(() => DaFirmare(intervento), annullamento).ConfigureAwait(false);
                if (daFirmare.Count > 0)
                {
                    esiti.Add(new(TonoEsito.Avviso, "Firma la DDC e salvala con lo stesso nome, poi premi di nuovo «Completa intervento»: si apriranno le mail."));
                    return (esiti, daFirmare);
                }
                esiti.AddRange((await MailAsync(id, avanzamento, annullamento).ConfigureAwait(false)).Except(esiti)); // la stessa cosa non si dice due volte
            }
            esiti.AddRange(await LogDumpAsync(id, avanzamento, annullamento).ConfigureAwait(false));
            return (esiti, []);
        }

        /// <summary>
        /// ZIP e invio in rete, se c'è qualcosa di scaricato. Le mail a questo punto sono già aperte: qualunque cosa succeda qui, interruzione compresa,
        /// diventa una riga del resoconto e non lo cancella.
        /// </summary>
        private async Task<IReadOnlyList<VoceEsito>> LogDumpAsync(string id, Action<string> avanzamento, CancellationToken annullamento)
        {
            if (_archivio.Trova(id) is not { } intervento) return [];
            var esiti = new List<VoceEsito>();
            try
            {
                var stato = await Task.Run(() => StatoIntervento.Leggi(intervento, _profilo, _work.Percorso), annullamento).ConfigureAwait(false);
                if (!stato.DaMandare) return [new(TonoEsito.Fatto, "LOG e DUMP: nessun file scaricato, niente da inviare")];
                esiti.AddRange(await ArchiviAsync(id, avanzamento, annullamento).ConfigureAwait(false));
                esiti.AddRange(await ReteAsync(id, avanzamento, annullamento).ConfigureAwait(false));
            }
            catch (OperationCanceledException)
            {
                esiti.Add(new(TonoEsito.Avviso, "LOG e DUMP: interrotti. Se servono, si riprendono dalla loro scheda"));
            }
            catch (Exception ex)
            {
                _anomalia("IMC Fiorenza: LOG e DUMP non completati", ex);
                esiti.Add(new(TonoEsito.Errore, $"LOG e DUMP: {ex.Message}"));
            }
            return esiti;
        }

        private List<string> DaFirmare(Intervento i) =>
        [
            .. DocumentiIntervento.Previsti(i, _profilo).Where(d => d.Pagina == ImcFiorenzaSiteModule.ChiaveDdc)
                .Where(d => d.File.All(f => DocumentiIntervento.SenzaFirma(i, f, _work.Percorso)))
                .Select(d => Path.Combine(_work.Percorso, d.File[0])),
        ];

        private bool ComeGenerato(Intervento i, string relativo) =>
            AllegatiMail.ImprontaGenerata(i, relativo) is { } generata && generata == AllegatiMail.Impronta(Path.Combine(_work.Percorso, relativo));

        /// <summary>
        /// Un treno con due cabine ha lo stesso documento con due nomi: firmatone uno, l'altro ne diventa una copia. Solo se era ancora com'è uscito
        /// dal programma, dagli stessi dati.
        /// </summary>
        private void Allinea(Intervento i)
        {
            foreach (var documento in DocumentiIntervento.Previsti(i, _profilo).Where(d => d.File.Count > 1))
            {
                string[] firmati = [.. documento.File.Where(f => File.Exists(Path.Combine(_work.Percorso, f)) && !ComeGenerato(i, f))];
                string[] altri = [.. documento.File.Where(f => ComeGenerato(i, f))];
                if (firmati.Length != 1 || altri.Any(f => i.Generati.GetValueOrDefault(f)?.Dati != i.Generati.GetValueOrDefault(firmati[0])?.Dati)) continue;
                try
                {
                    byte[] firmato = File.ReadAllBytes(Path.Combine(_work.Percorso, firmati[0]));
                    foreach (string altro in altri) ScritturaAtomica.Scrivi(Path.Combine(_work.Percorso, altro), firmato);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    _anomalia($"IMC Fiorenza: {documento.Nome}, copia firmata non allineata", ex); // la mail avviserà che quella cabina non è firmata
                }
            }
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
                    var stato = await Task.Run(() => DocumentiIntervento.Stato(intervento, previsto, work, dati), annullamento).ConfigureAwait(false);
                    if (stato is StatoDocumento.Pronto or StatoDocumento.Firmato) continue;
                    if (stato == StatoDocumento.FirmatoSuperato)
                    {
                        esiti.Add(new(TonoEsito.Avviso, $"{previsto.Nome}: l'intervento è cambiato dopo la firma. Il file firmato non è stato toccato: se va rifatto, eliminalo e riprova."));
                        continue;
                    }

                    avanzamento($"Compilo {previsto.Nome}…");
                    if (!_documenti.TryGetValue(previsto.Pagina, out var documento)) continue;
                    if (!modelli.TryGetValue(previsto.Pagina, out var modello))
                        modelli[previsto.Pagina] = modello = await documento.ApriAsync(_work.Blueprints, annullamento).ConfigureAwait(false);
                    // Un modello in cui il riquadro di ISCOT non si riconosce esce senza firma, e lo si dice: mai una firma nel riquadro di un altro.
                    bool nonRiconosciuto = !previsto.Timbro.Assente && modello.ProblemaTimbro is not null;
                    var timbro = nonRiconosciuto ? TimbroIscot.Vuoto : previsto.Timbro;
                    var generato = await documento.GeneraAsync(modello, DocumentiIntervento.Valori(modello, intervento, previsto, _profilo), timbro, annullamento).ConfigureAwait(false);
                    await Task.Run(() => Salva(id, previsto, generato, dati, correzioni: null), annullamento).ConfigureAwait(false);
                    esiti.Add(new(TonoEsito.Fatto, $"{previsto.Nome}: compilato{(generato.Timbro.Firma is null ? string.Empty : " e firmato")}"));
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

        /// <summary>Scrive un documento con tutti i suoi nomi e lo annota nell'intervento.</summary>
        /// <param name="correzioni">Ciò che il tecnico ha cambiato a mano; null per lasciare quelle che ci sono.</param>
        /// <exception cref="IOException">Non salvato.</exception>
        /// <exception cref="UnauthorizedAccessException">Non salvato.</exception>
        public void Salva(string id, DocumentoPrevisto previsto, DocumentoGenerato generato, string? improntaDati, IReadOnlyDictionary<string, string>? correzioni)
        {
            string impronta = ContenutoLetto.CalcolaImpronta(generato.Pdf);
            foreach (string file in previsto.File) ScritturaAtomica.Scrivi(Path.Combine(_work.Percorso, file), generato.Pdf);
            _archivio.Modifica(id, i =>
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
                var generati = new Dictionary<string, DocumentoFatto>(i.Generati, StringComparer.OrdinalIgnoreCase);
                foreach (string file in previsto.File) generati[file] = fatto;
                return i with { Generati = generati };
            });
        }

        /// <summary>
        /// Cambiando impianto, giorno o tecnico i documenti cambiano nome: quelli con il nome di prima, se sono ancora come li ha scritti il
        /// programma, si tolgono. In una cartella con due Report diversi si allegherebbe quello sbagliato.
        /// </summary>
        /// <param name="pagina">Solo i documenti di quella pagina; null per tutti.</param>
        private List<VoceEsito> TogliSuperati(string id, string work, string? pagina)
        {
            var esiti = new List<VoceEsito>();
            if (_archivio.Trova(id) is not { } intervento) return esiti;
            var validi = DocumentiIntervento.Previsti(intervento, _profilo).SelectMany(d => d.File).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var vecchi = intervento.Generati.Where(g => !validi.Contains(g.Key) && (pagina is null || NomiFiorenza.Pagina(g.Key) == pagina)).ToDictionary(g => g.Key, g => g.Value);
            foreach (var (file, fatto) in vecchi)
            {
                string percorso = Path.Combine(work, file);
                if (!File.Exists(percorso)) continue;
                if (AllegatiMail.Impronta(percorso) != fatto.Impronta)
                {
                    esiti.Add(new(TonoEsito.Avviso, $"«{Path.GetFileName(file)}» ha il nome di prima ed è firmato: è rimasto nella cartella, controlla se serve ancora."));
                    continue;
                }
                try { File.Delete(percorso); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    esiti.Add(new(TonoEsito.Avviso, $"«{Path.GetFileName(file)}» ha il nome di prima ma non si riesce a eliminare: {ex.Message}"));
                }
            }
            if (vecchi.Count > 0)
                _archivio.Modifica(id, i => i with { Generati = i.Generati.Where(g => !vecchi.ContainsKey(g.Key)).ToDictionary(g => g.Key, g => g.Value) });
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
            if (StatoIntervento.Leggi(intervento, _profilo, _work.Percorso).Scaricati) _archivio.Modifica(id, i => i with { Scaricati = true });
        }

        // ------------------------------------------------------------------ mail

        /// <summary>Gli ordini di lavoro prendono il nome che va nelle mail, con l'avviso scritto adesso nell'intervento. Tocca il disco: fuori dal thread UI.</summary>
        /// <returns>L'intervento com'è dopo; null se non c'è più.</returns>
        internal Intervento? RinominaOrdini(string id) =>
            _archivio.Trova(id) is not { } intervento ? null
            : OrdiniInCartella.Rinomina(intervento, _work.Percorso) is { } modifica ? _archivio.Modifica(id, modifica) : intervento;

        /// <summary>Apre in Outlook una bozza per cabina, con destinatari, testo e allegati. La invia il tecnico.</summary>
        public async Task<IReadOnlyList<VoceEsito>> MailAsync(string id, Action<string> avanzamento, CancellationToken annullamento)
        {
            if (_archivio.Trova(id) is not { } intervento) return [];
            if (Ferma(intervento) is { } manca) return [new(TonoEsito.Errore, $"Mail non preparata. {manca}")];

            var esiti = new List<VoceEsito>();
            string work = _work.Percorso;
            avanzamento("Preparo le mail…");
            intervento = await Task.Run(() => RinominaOrdini(id), annullamento).ConfigureAwait(false) ?? intervento;
            var cercati = await Task.Run(() =>
            {
                Allinea(intervento);
                return intervento.Lavori.Select(l => (Lavoro: l, Allegati: AllegatiMail.Cerca(intervento, l, work))).ToList();
            }, annullamento).ConfigureAwait(false);
            esiti.AddRange(await Task.Run(() => ApparatiSuperati(intervento, work), annullamento).ConfigureAwait(false));
            foreach (var (lavoro, allegati) in cercati)
            {
                if (allegati.Mancanti.Count > 0) esiti.Add(new(TonoEsito.Errore, $"Mail {Cabina(intervento, lavoro)} non preparata: manca {string.Join(" e ", allegati.Mancanti)}"));
                else esiti.AddRange(allegati.Avvisi.Select(a => new VoceEsito(TonoEsito.Avviso, a)));
            }
            var pronti = cercati.Where(c => c.Allegati.Mancanti.Count == 0).ToList();
            if (pronti.Count == 0) return esiti;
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
            _archivio.Modifica(id, i => pronti.Aggregate(i, (attuale, p) => attuale.Con(p.Lavoro, l => l with { Bozza = adesso })));
            esiti.Add(new(TonoEsito.Fatto, pronti.Count == 1 ? "Mail pronta in Outlook: controllala e inviala" : $"{pronti.Count} mail pronte in Outlook, una per cabina: controllale e inviale"));
            return esiti;
        }

        /// <summary>
        /// La mail elenca gli apparati sostituiti com'è l'intervento adesso: un Report o una NC compilati prima dell'ultima modifica possono dirne altri.
        /// </summary>
        private IEnumerable<VoceEsito> ApparatiSuperati(Intervento i, string work) => i.Lavori.All(l => l.Sostituzioni.Count == 0) ? [] :
        [
            .. DocumentiIntervento.Previsti(i, _profilo).Where(d => _documenti.GetValueOrDefault(d.Pagina)?.Componenti is not null)
                .Where(d => DocumentiIntervento.Stato(i, d, work, DocumentiIntervento.ImprontaDati(i, d, _profilo)) is StatoDocumento.Superato or StatoDocumento.FirmatoSuperato)
                .Select(d => new VoceEsito(TonoEsito.Avviso, $"{d.Nome}: l'intervento è cambiato dopo averlo compilato. Controlla che dica gli stessi apparati della mail")),
        ];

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
