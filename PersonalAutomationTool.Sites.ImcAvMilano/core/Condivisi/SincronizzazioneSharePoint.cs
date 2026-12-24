using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using PersonalAutomationTool.Shell.Infrastruttura;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.Eventi;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.Percorsi;

namespace PersonalAutomationTool.Sites.ImcAvMilano.Core.Condivisi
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
    /// I dati condivisi di IMC AV Milano, prima da SharePoint e altrimenti da ciò che c'è già sul PC: treni, rubrica,
    /// destinatari e strumenti, ognuno per conto suo.
    ///
    /// <para>
    /// <b>Lettura.</b> All'attivazione, quando un file condiviso cambia (watcher con debounce), e su richiesta. Un contenuto
    /// identico a quello già applicato (SHA-256) si ferma lì. Uno nuovo si valida, poi si fonde nella copia locale in una
    /// transazione; da lì arriva ai moduli con gli eventi di sempre (<see cref="FlotteAggiornate"/>,
    /// <see cref="DatabaseModificato"/>, <see cref="ConfigurazioneModificata"/>). Il programma non scrive mai nella cartella condivisa.
    /// </para>
    ///
    /// <para>
    /// <b>Ripiego.</b> Se la lettura non riesce, per qualunque motivo, non cambia nulla: restano i dati in uso, il motivo va nel
    /// log di Milano e l'indicatore diventa giallo. Il ritorno è automatico: un watcher sul primo livello esistente della
    /// cartella, il ritorno sulla finestra, «Ricarica da SharePoint» e, solo finché si è in ripiego, un tentativo ogni 10 minuti.
    /// </para>
    ///
    /// <para>Una per attivazione. Thread-safe: le letture si mettono in coda, una alla volta.</para>
    /// </summary>
    internal sealed class SincronizzazioneSharePoint : IDisposable
    {
        private readonly EventBus _bus;
        private readonly Func<string> _cartella;
        private readonly FonteCondivisa _treni, _rubrica, _destinatari;
        private readonly FonteCondivisa? _strumenti;
        private readonly TempiSincronizzazione _tempi;
        private readonly SorveglianzaCartellaSincronizzata _sorveglianza;
        private readonly Timer _ritentativo;
        private readonly SemaphoreSlim _turno = new(1, 1);
        private readonly CancellationTokenSource _arresto = new();
        private readonly List<IDisposable> _sottoscrizioni = [];
        private readonly string _cartellaSnapshot;
        private long _ultimoTentativo;
        private int _fermata;

        /// <summary>Quella di Milano mentre è attivo: ci arrivano i comandi dell'interfaccia. Null fuori da un'attivazione.</summary>
        internal static SincronizzazioneSharePoint? Corrente { get; private set; }

        /// <param name="cartella">La cartella condivisa, risolta di nuovo a ogni lettura.</param>
        internal SincronizzazioneSharePoint(EventBus bus, Func<string> cartella, string cartellaSnapshot, FonteCondivisa treni, FonteCondivisa rubrica,
                                            FonteCondivisa destinatari, TempiSincronizzazione? tempi = null, FonteCondivisa? strumenti = null)
        {
            _bus = bus ?? throw new ArgumentNullException(nameof(bus));
            _cartella = cartella ?? throw new ArgumentNullException(nameof(cartella));
            _cartellaSnapshot = cartellaSnapshot;
            (_treni, _rubrica, _destinatari, _strumenti) = (treni, rubrica, destinatari, strumenti);
            _tempi = tempi ?? new TempiSincronizzazione();
            _sorveglianza = new SorveglianzaCartellaSincronizzata(
                nome => Fonti.Any(f => f.NomeFile.Equals(nome, StringComparison.OrdinalIgnoreCase)),
                () => _ = AggiornaAsync("file condivisi cambiati"), _tempi.Debounce,
                (contesto, ex) => AnomalieMilano.Registra($"Dati condivisi · {contesto}", ex));
            _ritentativo = new Timer(_ => _ = AggiornaAsync("ritentativo periodico"), null, Timeout.Infinite, Timeout.Infinite);
        }

        /// <summary>La sincronizzazione vera, sui file di Milano.</summary>
        internal static SincronizzazioneSharePoint Crea(EventBus bus)
        {
            string snapshot = Path.Combine(PercorsiMilano.AssicuraCartella(), FonteCondivisa.NomeCartellaSnapshot);
            return new SincronizzazioneSharePoint(bus, CartellaCondivisa.Risolvi, snapshot,
                new FonteTreni(snapshot, PercorsiMilano.DatabaseFile(CartellaCondivisa.NomeTreni), () => FlotteCache.RicaricaEAnnuncia(bus)),
                new FonteRubrica(snapshot, PercorsiMilano.DatabaseFile(CartellaCondivisa.NomeRubrica)),
                new FonteDestinatari(snapshot, PercorsiMilano.DataFile(NomeDestinatariLocali)),
                strumenti: new FonteStrumenti(snapshot, PercorsiMilano.DatabaseFile(CartellaCondivisa.NomeStrumenti)));
        }

        internal const string NomeDestinatariLocali = "destinatari.json";

        private IReadOnlyList<FonteCondivisa> Fonti => _strumenti is { } strumenti ? [_treni, _rubrica, _destinatari, strumenti] : [_treni, _rubrica, _destinatari];

        // ------------------------------------------------------------------ ciclo di vita

        /// <summary>Carica gli snapshot (pochi KB) e fa partire la prima lettura in background: non attende SharePoint.</summary>
        internal void Avvia()
        {
            Corrente = this;
            PulisciTemporanei();
            foreach (var fonte in Fonti)
            {
                fonte.CaricaSnapshot();
                RicalcolaModifiche(fonte);
            }

            // Una modifica fatta a mano, qui o da un altro programma: cambia l'elenco di ciò che differisce da SharePoint.
            _sottoscrizioni.Add(_bus.Sottoscrivi<DatabaseModificato>(e =>
                _ = DopoModificaLocaleAsync(Fonti.FirstOrDefault(f => f != _destinatari && f.NomeFile.Equals(e.NomeFile, StringComparison.OrdinalIgnoreCase))),
                Consegna.Immediata));
            _sottoscrizioni.Add(_bus.Sottoscrivi<ConfigurazioneModificata>(e =>
            {
                if (e.NomeFile.Equals(NomeDestinatariLocali, StringComparison.OrdinalIgnoreCase)) _ = DopoModificaLocaleAsync(_destinatari);
                else if (e.NomeFile.Equals(HitachiPathResolver.NomeFileConfigurazione, StringComparison.OrdinalIgnoreCase))
                    _ = AggiornaAsync("percorso cambiato in " + e.NomeFile);
            }, Consegna.Immediata));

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
            if (ReferenceEquals(Corrente, this)) Corrente = null;
            _arresto.Cancel();
            _sorveglianza.Dispose();
            _ritentativo.Dispose();
            foreach (var sottoscrizione in _sottoscrizioni) sottoscrizione.Dispose();
        }

        // ------------------------------------------------------------------ richieste

        /// <summary>«Ricarica da SharePoint»: subito, anche se niente sembra cambiato.</summary>
        internal Task RicaricaAsync() => AggiornaAsync("richiesta dell'utente", manuale: true);

        /// <summary>«Usa la versione di SharePoint»: butta le modifiche locali dei treni, o di rubrica e destinatari.</summary>
        internal Task UsaSharePointAsync(bool treni) =>
            AggiornaAsync("modifiche locali sostituite dall'utente", manuale: true, vince: f => f != _strumenti && (f == _treni) == treni);

        /// <summary>Come <see cref="UsaSharePointAsync"/>, per gli strumenti.</summary>
        internal Task UsaSharePointStrumentiAsync() =>
            AggiornaAsync("modifiche locali sostituite dall'utente", manuale: true, vince: f => f == _strumenti);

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

        internal async Task AggiornaAsync(string perche, bool manuale = false, Func<FonteCondivisa, bool>? vince = null)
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
                }, _arresto.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return; // Milano lasciato: nessun evento, nessun cambiamento
            }
            catch (Exception ex)
            {
                AnomalieMilano.Registra("Dati condivisi: aggiornamento da SharePoint non riuscito", ex);
            }
            finally
            {
                try { if (_fermata == 0) _ritentativo.Change(InRipiego() ? _tempi.RitentativoInRipiego : Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan); }
                catch (ObjectDisposedException) { }
                _turno.Release();
            }

            Pubblica(letturaInCorso: false);
        }

        private async Task AggiornaFonteAsync(FonteCondivisa fonte, string percorso, string perche, bool manuale, bool vince)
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

                    fonte.Accetta(contenuto, vince);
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
                    // La transazione è tornata indietro: copia locale e memoria sono rimaste com'erano.
                    Ripiega(fonte, "copia locale non aggiornabile", ex.Message, perche, fileRaggiunto: true);
                    return;
                }
            }
        }

        /// <summary>
        /// Qualcosa manca da SharePoint e può tornare. Un file che nessuno ha ancora messo (strumenti) non conta: quando arriverà lo dirà il watcher,
        /// e intanto non serve riprovare a intervalli.
        /// </summary>
        private bool InRipiego() => Fonti.Any(f => f.Stato is { Origine: not OrigineDati.SharePoint, FileAssente: false });

        private void DaSharePoint(FonteCondivisa fonte, string esito, string perche, bool registra)
        {
            if (registra || fonte.Stato.Origine != OrigineDati.SharePoint)
                AnomalieMilano.RegistraDiagnostica($"Dati condivisi · {fonte.Nome}: {Origine(fonte.Stato)} → SharePoint ({esito}; {perche})");
            fonte.Stato = fonte.Stato with { Origine = OrigineDati.SharePoint, AggiornataAlle = DateTime.Now, Motivo = null, FileAssente = false };
            RicalcolaModifiche(fonte);
        }

        private static void Ripiega(FonteCondivisa fonte, string motivo, string? dettaglio, string perche, bool fileRaggiunto = false, bool fileAssente = false)
        {
            // Una riga per passaggio, non una per tentativo: lo stesso motivo due volte di fila non aggiunge nulla.
            if (fonte.Stato.Origine != OrigineDati.MemoriaLocale || fonte.Stato.Motivo != motivo)
                AnomalieMilano.RegistraDiagnostica(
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

        private async Task DopoModificaLocaleAsync(FonteCondivisa? fonte)
        {
            if (fonte is null) return;
            try
            {
                await _turno.WaitAsync(_arresto.Token).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException)
            {
                return;
            }

            bool cambiate;
            try { cambiate = RicalcolaModifiche(fonte); }
            finally { _turno.Release(); }
            if (cambiate) Pubblica(letturaInCorso: false);
        }

        private static bool RicalcolaModifiche(FonteCondivisa fonte)
        {
            try
            {
                var modifiche = fonte.ModificheLocali();
                if (modifiche.SequenceEqual(fonte.Stato.ModificheLocali)) return false;
                fonte.Stato = fonte.Stato with { ModificheLocali = modifiche };
                return true;
            }
            catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException)
            {
                AnomalieMilano.Registra($"Dati condivisi · {fonte.Nome}: confronto con SharePoint non riuscito", ex);
                return false;
            }
        }

        /// <summary>Rubrica e destinatari insieme sono «Mail»: da SharePoint solo se lo sono entrambi.</summary>
        internal StatoFonte StatoMail()
        {
            FonteCondivisa[] fonti = [_rubrica, _destinatari];
            var inRipiego = fonti.Where(f => f.Stato.Origine == OrigineDati.MemoriaLocale).ToList();
            return new StatoFonte(
                inRipiego.Count > 0 ? OrigineDati.MemoriaLocale
                    : fonti.Any(f => f.Stato.Origine == OrigineDati.InLettura) ? OrigineDati.InLettura : OrigineDati.SharePoint,
                fonti.Min(f => f.Stato.AggiornataAlle),
                inRipiego.Count == 0 ? null : string.Join(", ", inRipiego.Select(f => $"{f.Nome.ToLower(CultureInfo.CurrentCulture)}: {f.Stato.Motivo}")),
                [.. fonti.SelectMany(f => f.Stato.ModificheLocali)],
                FileRaggiunto: inRipiego.Count > 0 && inRipiego.All(f => f.Stato.FileRaggiunto));
        }

        internal StatoFonte StatoTreni() => _treni.Stato;

        private void Pubblica(bool letturaInCorso)
        {
            if (_fermata == 0) _bus.Pubblica(new OrigineDatiCambiata(StatoTreni(), StatoMail(), letturaInCorso, _strumenti?.Stato));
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
                AnomalieMilano.Registra("Dati condivisi: file di lavoro non eliminati", ex);
            }
        }
    }
}
