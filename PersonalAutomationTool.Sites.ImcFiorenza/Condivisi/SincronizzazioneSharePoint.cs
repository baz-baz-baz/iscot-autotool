using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using PersonalAutomationTool.Shell.Infrastruttura;
using PersonalAutomationTool.Sites.ImcFiorenza.Dati;
using PersonalAutomationTool.Sites.ImcFiorenza.Posta;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Condivisi
{
    /// <summary>I tempi della sincronizzazione; i test li accorciano.</summary>
    internal sealed record TempiSincronizzazione
    {
        /// <summary>Silenzio richiesto dopo l'ultimo evento sui file condivisi.</summary>
        public TimeSpan Debounce { get; init; } = TimeSpan.FromMilliseconds(500);

        /// <summary>Solo in ripiego sulla copia locale: ogni quanto si riprova, se nessun evento lo fa prima.</summary>
        public TimeSpan RitentativoInRipiego { get; init; } = TimeSpan.FromMinutes(10);

        /// <summary>Un contenuto non valido può essere un salvataggio a metà: si rilegge una volta dopo questa attesa.</summary>
        public TimeSpan AttesaContenutoNonValido { get; init; } = TimeSpan.FromSeconds(1.5);

        /// <summary>Tornando sulla finestra non si riprova più spesso di così.</summary>
        public TimeSpan IntervalloMinimoFinestra { get; init; } = TimeSpan.FromSeconds(30);
    }

    /// <summary>
    /// I dati condivisi di IMC Fiorenza, prima da SharePoint e altrimenti da ciò che c'è già su questo PC: treni, rubrica,
    /// strumenti e i due elenchi di destinatari delle mail, ognuno per conto suo.
    ///
    /// <para>
    /// <b>Lettura.</b> All'attivazione, quando un file condiviso cambia (watcher con debounce), e su richiesta. Un contenuto
    /// identico a quello già applicato (SHA-256) si ferma lì. Uno nuovo si valida, poi si fonde nel database in una
    /// transazione; da lì arriva alle pagine con <see cref="DatiFiorenzaModificati"/>, sul bus di Fiorenza. Il programma non
    /// scrive mai nella cartella condivisa.
    /// </para>
    ///
    /// <para>
    /// <b>Ripiego.</b> Se la lettura non riesce, per qualunque motivo, non cambia nulla: restano i dati in uso, il motivo va nel
    /// log di Fiorenza e l'indicatore diventa giallo. Il ritorno è automatico: un watcher sul primo livello esistente della
    /// cartella, il ritorno sulla finestra, «Ricarica da SharePoint» e, solo finché si è in ripiego, un tentativo ogni 10 minuti.
    /// </para>
    ///
    /// <para>Una per attivazione. Thread-safe: le letture si mettono in coda, una alla volta.</para>
    /// </summary>
    internal sealed class SincronizzazioneSharePoint : IDisposable
    {
        private readonly EventBus _bus;
        private readonly Func<string> _cartella;
        private readonly FonteTabella _treni, _rubrica;
        private readonly FonteTabella? _strumenti;
        private readonly FonteFile? _destinatari, _consegna;
        private readonly TempiSincronizzazione _tempi;
        private readonly SorveglianzaCartellaSincronizzata _sorveglianza;
        private readonly Timer _ritentativo;
        private readonly SemaphoreSlim _turno = new(1, 1);
        private readonly CancellationTokenSource _arresto = new();
        private readonly List<IDisposable> _sottoscrizioni = [];
        private readonly string _cartellaSnapshot;
        private readonly RegistroAnomalie _anomalie;
        private long _ultimoTentativo;
        private int _fermata;

        /// <param name="cartella">La cartella condivisa, risolta di nuovo a ogni lettura.</param>
        internal SincronizzazioneSharePoint(EventBus bus, Func<string> cartella, string cartellaSnapshot, FonteTabella treni, FonteTabella rubrica,
                                            RegistroAnomalie anomalie, TempiSincronizzazione? tempi = null, FonteDestinatari? destinatari = null,
                                            FonteTabella? strumenti = null, FonteDestinatariConsegna? consegna = null)
        {
            (_destinatari, _consegna) = (destinatari, consegna);
            _strumenti = strumenti;
            _bus = bus ?? throw new ArgumentNullException(nameof(bus));
            _cartella = cartella ?? throw new ArgumentNullException(nameof(cartella));
            _cartellaSnapshot = cartellaSnapshot;
            (_treni, _rubrica) = (treni, rubrica);
            _anomalie = anomalie ?? throw new ArgumentNullException(nameof(anomalie));
            _tempi = tempi ?? new TempiSincronizzazione();
            _sorveglianza = new SorveglianzaCartellaSincronizzata(
                nome => Fonti.Select(f => f.NomeFile).Concat(Elenchi.Select(e => e.File)).Contains(nome, StringComparer.OrdinalIgnoreCase),
                () => _ = AggiornaAsync("file condivisi cambiati"), _tempi.Debounce,
                (contesto, ex) => _anomalie.RegistraAnomalia($"Dati condivisi · {contesto}", ex));
            _ritentativo = new Timer(_ => _ = AggiornaAsync("ritentativo periodico"), null, Timeout.Infinite, Timeout.Infinite);
        }

        /// <summary>La sincronizzazione vera, sul database del cantiere.</summary>
        /// <param name="cartellaSito">La cartella di IMC Fiorenza: ci stanno gli snapshot e l'eventuale configurazione del percorso.</param>
        /// <param name="cartellaCondivisa">Sostituisce la ricerca della cartella SharePoint; null per quella vera.</param>
        /// <param name="destinatari">Chi riceve le mail «DDC &amp; Report»; null per non leggerli.</param>
        /// <param name="consegna">Chi riceve le mail «Consegna materiale»; null per non leggerli.</param>
        internal static SincronizzazioneSharePoint Crea(EventBus bus, string cartellaSito, DatabaseFiorenza database, RegistroAnomalie anomalie,
                                                        Func<string>? cartellaCondivisa = null, FonteDestinatari? destinatari = null, FonteDestinatariConsegna? consegna = null)
        {
            string snapshot = Path.Combine(cartellaSito, FonteTabella.NomeCartellaSnapshot);
            cartellaCondivisa ??= new CartellaCondivisa(cartellaSito, (contesto, ex) => anomalie.RegistraAnomalia(contesto, ex)).Risolvi;
            return new SincronizzazioneSharePoint(bus, cartellaCondivisa, snapshot,
                new FonteTreni(snapshot, database, anomalie), new FonteRubrica(snapshot, database, anomalie), anomalie, destinatari: destinatari,
                strumenti: new FonteStrumenti(snapshot, database, anomalie), consegna: consegna);
        }

        private IReadOnlyList<FonteTabella> Fonti => _strumenti is { } strumenti ? [_treni, _rubrica, strumenti] : [_treni, _rubrica];

        /// <summary>I file che non finiscono nel database: gli elenchi di destinatari.</summary>
        private IEnumerable<FonteFile> Elenchi => new[] { _destinatari, _consegna }.OfType<FonteFile>();

        // ------------------------------------------------------------------ ciclo di vita

        /// <summary>Carica gli snapshot (pochi KB) e fa partire la prima lettura in background: non attende SharePoint.</summary>
        internal void Avvia()
        {
            PulisciTemporanei();
            foreach (var fonte in Fonti)
            {
                if (fonte.CaricaSnapshot()) _bus.Pubblica(new DatiFiorenzaModificati(fonte.Tabella, DaSharePoint: true));
                fonte.Stato = fonte.Stato with { AggiornataAlle = fonte.UltimaLettura };
                RicalcolaModifiche(fonte);
            }

            // Una modifica fatta a mano in Sviluppo › Database: cambia l'elenco di ciò che differisce da SharePoint.
            _sottoscrizioni.Add(_bus.Sottoscrivi<DatiFiorenzaModificati>(e => { if (!e.DaSharePoint) _ = DopoModificaLocaleAsync(); }, Consegna.Immediata));

            Pubblica(letturaInCorso: true);
            _ = AggiornaAsync("avvio");
        }

        /// <summary>Niente più letture, watcher o timer; attende la lettura in corso, che si interrompe da sola.</summary>
        internal async Task FermaAsync()
        {
            Dispose();
            if (await _turno.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false)) _turno.Release();
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _fermata, 1) != 0) return;
            _arresto.Cancel();
            _sorveglianza.Dispose();
            _ritentativo.Dispose();
            foreach (var sottoscrizione in _sottoscrizioni) sottoscrizione.Dispose();
        }

        // ------------------------------------------------------------------ richieste

        /// <summary>«Ricarica da SharePoint»: subito, anche se niente sembra cambiato.</summary>
        internal Task RicaricaAsync() => AggiornaAsync("richiesta dell'utente", manuale: true);

        /// <summary>«Usa la versione di SharePoint»: butta le modifiche locali dei treni, o della rubrica.</summary>
        internal Task UsaSharePointAsync(bool treni) =>
            UsaSharePointAsync(treni ? _treni : _rubrica);

        /// <summary>Come <see cref="UsaSharePointAsync(bool)"/>, per gli strumenti.</summary>
        internal Task UsaSharePointStrumentiAsync() => _strumenti is { } strumenti ? UsaSharePointAsync(strumenti) : Task.CompletedTask;

        private Task UsaSharePointAsync(FonteTabella scelta) =>
            AggiornaAsync("modifiche locali sostituite dall'utente", manuale: true, vince: f => f == scelta);

        /// <summary>L'utente è tornato sulla finestra: buon momento per riprovare, se si è in ripiego o la cartella è sparita.</summary>
        internal void Ricontrolla()
        {
            if (_fermata != 0 || Environment.TickCount64 - Interlocked.Read(ref _ultimoTentativo) < _tempi.IntervalloMinimoFinestra.TotalMilliseconds) return;
            _ = Task.Run(() =>
            {
                bool serve = InRipiego() || !Directory.Exists(_cartella());
                return serve ? AggiornaAsync("ritorno sulla finestra") : Task.CompletedTask;
            });
        }

        // ------------------------------------------------------------------ lettura

        internal async Task AggiornaAsync(string perche, bool manuale = false, Func<FonteTabella, bool>? vince = null)
        {
            try
            {
                await _turno.WaitAsync(_arresto.Token).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException)
            {
                return;
            }

            try
            {
                Interlocked.Exchange(ref _ultimoTentativo, Environment.TickCount64);
                if (manuale) Pubblica(letturaInCorso: true);

                // Fuori dal thread di chi chiama, che può essere quello dell'interfaccia.
                await Task.Run(async () =>
                {
                    string cartella = _cartella();
                    _sorveglianza.Sorveglia(cartella); // prima di leggere: una modifica durante la lettura non va persa
                    foreach (var fonte in Fonti)
                    {
                        await AggiornaFonteAsync(fonte, Path.Combine(cartella, fonte.NomeFile), perche, manuale, vince?.Invoke(fonte) == true).ConfigureAwait(false);
                        Pubblica(letturaInCorso: true); // ognuna appena pronta: un file lento non trattiene gli altri
                    }
                    foreach (var elenco in Elenchi)
                    {
                        await AggiornaElencoAsync(elenco, Path.Combine(cartella, elenco.File), perche, manuale).ConfigureAwait(false);
                        Pubblica(letturaInCorso: true);
                    }
                }, _arresto.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return; // Fiorenza lasciato: nessun evento, nessun cambiamento
            }
            catch (Exception ex)
            {
                _anomalie.RegistraAnomalia("Dati condivisi: aggiornamento da SharePoint non riuscito", ex);
            }
            finally
            {
                try { if (_fermata == 0) _ritentativo.Change(InRipiego() ? _tempi.RitentativoInRipiego : Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan); }
                catch (ObjectDisposedException) { }
                _turno.Release();
            }

            Pubblica(letturaInCorso: false);
        }

        private async Task AggiornaFonteAsync(FonteTabella fonte, string percorso, string perche, bool manuale, bool vince)
        {
            for (int tentativo = 1; ; tentativo++)
            {
                var esito = await fonte.Lettore.LeggiAsync(percorso, _arresto.Token).ConfigureAwait(false);
                _arresto.Token.ThrowIfCancellationRequested();
                if (esito.Contenuto is not { } contenuto)
                {
                    Ripiega(fonte, EsitoLettura.Descrivi(esito.Motivo ?? MotivoNonLetto.ErroreDiLettura), esito.Dettaglio, perche,
                        fileAssente: fonte.PuoMancare && esito.Motivo == MotivoNonLetto.FileMancante);
                    return;
                }

                try
                {
                    if (!vince && contenuto.Impronta == fonte.Impronta && !fonte.LocaleVuota())
                    {
                        DaSharePoint(fonte, "hash invariato", perche, manuale);
                        return;
                    }

                    if (fonte.Accetta(contenuto, vince)) _bus.Pubblica(new DatiFiorenzaModificati(fonte.Tabella, DaSharePoint: true));
                    DaSharePoint(fonte, $"nuova versione applicata, file del {contenuto.ModificatoUtc.ToLocalTime():dd/MM/yyyy HH:mm}", perche, registra: true);
                    return;
                }
                catch (InvalidDataException) when (tentativo == 1)
                {
                    await Task.Delay(_tempi.AttesaContenutoNonValido, _arresto.Token).ConfigureAwait(false);
                }
                catch (InvalidDataException ex)
                {
                    Ripiega(fonte, "contenuto non valido", $"errore schema in '{percorso}': {ex.Message}", perche, fileRaggiunto: true);
                    return;
                }
                catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException)
                {
                    // La transazione è tornata indietro: il database è rimasto com'era.
                    Ripiega(fonte, "copia locale non aggiornabile", ex.Message, perche, fileRaggiunto: true);
                    return;
                }
            }
        }

        /// <summary>
        /// Qualcosa manca da SharePoint e può tornare. Un file che nessuno ha ancora messo (destinatari, strumenti) non conta: quando arriverà lo
        /// dirà il watcher, e intanto non serve riprovare a intervalli.
        /// </summary>
        private bool InRipiego() => Fonti.Select(f => f.Stato).Concat(Elenchi.Select(e => e.Stato)).Any(s => s is { Origine: not OrigineDati.SharePoint, FileAssente: false });

        private async Task AggiornaElencoAsync(FonteFile fonte, string percorso, string perche, bool registra)
        {
            for (int tentativo = 1; ; tentativo++)
            {
                var prima = fonte.Stato;
                var esito = await fonte.Lettore.LeggiAsync(percorso, _arresto.Token).ConfigureAwait(false);
                _arresto.Token.ThrowIfCancellationRequested();
                try
                {
                    if (esito.Contenuto is { } contenuto)
                    {
                        bool nuovi = fonte.Accetta(contenuto);
                        fonte.Stato = new StatoFonte(OrigineDati.SharePoint, DateTime.Now, null, []);
                        if (registra || nuovi || prima.Origine != OrigineDati.SharePoint)
                            _anomalie.RegistraDiagnostica($"Dati condivisi · {fonte.Nome}: {Origine(prima)} → SharePoint ({(nuovi ? "nuova versione applicata" : "nessuna differenza")}; {perche})");
                        return;
                    }
                    fonte.Stato = prima with
                    {
                        Origine = OrigineDati.MemoriaLocale, Motivo = EsitoLettura.Descrivi(esito.Motivo ?? MotivoNonLetto.ErroreDiLettura),
                        FileRaggiunto = false, FileAssente = esito.Motivo == MotivoNonLetto.FileMancante,
                    };
                }
                catch (InvalidDataException) when (tentativo == 1)
                {
                    await Task.Delay(_tempi.AttesaContenutoNonValido, _arresto.Token).ConfigureAwait(false); // forse un salvataggio a metà
                    continue;
                }
                catch (InvalidDataException ex)
                {
                    fonte.Stato = prima with { Origine = OrigineDati.MemoriaLocale, Motivo = $"contenuto non valido: {ex.Message}", FileRaggiunto = true, FileAssente = false };
                }
                if (prima.Origine != OrigineDati.MemoriaLocale || prima.Motivo != fonte.Stato.Motivo)
                    _anomalie.RegistraDiagnostica($"Dati condivisi · {fonte.Nome}: {Origine(prima)} → copia locale ({fonte.Stato.Motivo}; {perche}). {esito.Dettaglio}");
                return;
            }
        }

        private void DaSharePoint(FonteTabella fonte, string esito, string perche, bool registra)
        {
            if (registra || fonte.Stato.Origine != OrigineDati.SharePoint)
                _anomalie.RegistraDiagnostica($"Dati condivisi · {fonte.Nome}: {Origine(fonte.Stato)} → SharePoint ({esito}; {perche})");
            fonte.SegnaLettura();
            fonte.Stato = fonte.Stato with { Origine = OrigineDati.SharePoint, AggiornataAlle = fonte.UltimaLettura, Motivo = null, FileAssente = false };
            RicalcolaModifiche(fonte);
        }

        private void Ripiega(FonteTabella fonte, string motivo, string? dettaglio, string perche, bool fileRaggiunto = false, bool fileAssente = false)
        {
            // Una riga per passaggio, non una per tentativo: lo stesso motivo due volte di fila non aggiunge nulla.
            if (fonte.Stato.Origine != OrigineDati.MemoriaLocale || fonte.Stato.Motivo != motivo)
                _anomalie.RegistraDiagnostica(
                    $"Dati condivisi · {fonte.Nome}: {Origine(fonte.Stato)} → copia locale ({motivo}; {perche}). {dettaglio}");
            fonte.Stato = fonte.Stato with { Origine = OrigineDati.MemoriaLocale, Motivo = motivo, FileRaggiunto = fileRaggiunto, FileAssente = fileAssente };
        }

        private static string Origine(StatoFonte stato) => stato.Origine switch
        {
            OrigineDati.SharePoint => "SharePoint",
            OrigineDati.MemoriaLocale => "copia locale",
            _ => "avvio",
        };

        // ------------------------------------------------------------------ modifiche locali e stato

        private async Task DopoModificaLocaleAsync()
        {
            try
            {
                await _turno.WaitAsync(_arresto.Token).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException)
            {
                return;
            }

            bool cambiate = false;
            try { foreach (var fonte in Fonti) cambiate |= RicalcolaModifiche(fonte); }
            finally { _turno.Release(); }
            if (cambiate) Pubblica(letturaInCorso: false);
        }

        private bool RicalcolaModifiche(FonteTabella fonte)
        {
            try
            {
                IReadOnlyList<string> modifiche = fonte.ModificheLocali(), daControllare = fonte.DaControllare();
                if (modifiche.SequenceEqual(fonte.Stato.ModificheLocali) && daControllare.SequenceEqual(fonte.Stato.DaControllare ?? [])) return false;
                fonte.Stato = fonte.Stato with { ModificheLocali = modifiche, DaControllare = daControllare };
                return true;
            }
            catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException)
            {
                _anomalie.RegistraAnomalia($"Dati condivisi · {fonte.Nome}: confronto con SharePoint non riuscito", ex);
                return false;
            }
        }

        /// <summary>«Mail» a Fiorenza è la rubrica; chi riceve le «DDC &amp; Report» è a parte.</summary>
        internal StatoFonte StatoMail() => _rubrica.Stato;

        internal StatoFonte StatoTreni() => _treni.Stato;

        private void Pubblica(bool letturaInCorso)
        {
            if (_fermata == 0) _bus.Pubblica(new OrigineDatiCambiata(StatoTreni(), StatoMail(), letturaInCorso, _destinatari?.Stato, _strumenti?.Stato, _consegna?.Stato));
        }

        /// <summary>Le copie di lavoro di un'attivazione interrotta a metà.</summary>
        private void PulisciTemporanei()
        {
            try
            {
                if (!Directory.Exists(_cartellaSnapshot)) return;
                foreach (string file in Directory.GetFiles(_cartellaSnapshot, "*.tmp")) File.Delete(file);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _anomalie.RegistraAnomalia("Dati condivisi: file di lavoro non eliminati", ex);
            }
        }
    }
}
