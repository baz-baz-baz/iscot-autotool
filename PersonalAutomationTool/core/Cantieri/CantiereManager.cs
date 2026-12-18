using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using PersonalAutomationTool.Core.Eventi;

namespace PersonalAutomationTool.Core.Cantieri
{
    /// <summary>Come è finita una richiesta di cambio di cantiere.</summary>
    public enum EsitoCambioCantiere
    {
        /// <summary>Il nuovo cantiere è attivo e ricordato come ultima scelta.</summary>
        Cambiato,
        /// <summary>Era già il cantiere attivo: nulla da fare.</summary>
        GiaAttivo,
        /// <summary>Il cantiere attuale ha un'operazione in corso (ZIP, invio in rete…): resta quello attivo.</summary>
        OperazioneInCorso,
        /// <summary>Un altro cambio è ancora in corso.</summary>
        CambioGiaInCorso,
        /// <summary>Il cantiere richiesto non esiste.</summary>
        Sconosciuto,
    }

    /// <param name="Messaggio">Il testo da mostrare all'utente quando il cambio non è avvenuto; <see langword="null"/> altrimenti.</param>
    /// <param name="PreferenzaSalvata">Falso se il cambio è avvenuto ma l'ultima scelta non si è potuta ricordare.</param>
    public sealed record RisultatoCambioCantiere(EsitoCambioCantiere Esito, string? Messaggio = null, bool PreferenzaSalvata = true);

    /// <summary>
    /// Il cantiere attivo (DESIGN_CANTIERI.md §7.4–7.5): uno solo alla volta, scelto dalla ComboBox in alto e ricordato in
    /// <c>app_prefs.json</c>. Possiede un <see cref="ContestoCantiere"/> per cantiere, creato al primo ingresso, e ne
    /// coordina il passaggio: prima si sospende il cantiere lasciato (servizi fermi, file rilasciati), poi si attiva il
    /// nuovo, infine si ricorda la scelta.
    ///
    /// <para>
    /// <b>Thread-safe.</b> <see cref="Attivo"/> si legge da qualunque thread. <see cref="CambiaAsync"/> si chiama dal thread
    /// UI (la ComboBox); due cambi non si sovrappongono mai.
    /// </para>
    /// </summary>
    public sealed class CantiereManager
    {
        /// <summary>Il gestore dell'applicazione, creato da <c>AppConfig.Initialize</c>. Nullo nei test e in fase di design.</summary>
        public static CantiereManager? Corrente { get; private set; }

        private readonly AppPrefsStore _preferenze;
        private readonly EventBus _bus;
        private readonly Func<DefinizioneCantiere, ContestoCantiere> _creaContesto;
        private readonly ConcurrentDictionary<SiteId, ContestoCantiere> _contesti = new();
        private readonly SemaphoreSlim _cambio = new(1, 1);

        private volatile ContestoCantiere _attivo;

        /// <param name="preferenze">Dove si legge e si ricorda l'ultimo cantiere scelto.</param>
        /// <param name="creaContesto">Crea il contesto di un cantiere al suo primo ingresso.</param>
        public CantiereManager(AppPrefsStore preferenze, EventBus bus, Func<DefinizioneCantiere, ContestoCantiere> creaContesto)
        {
            _preferenze = preferenze ?? throw new ArgumentNullException(nameof(preferenze));
            _bus = bus ?? throw new ArgumentNullException(nameof(bus));
            _creaContesto = creaContesto ?? throw new ArgumentNullException(nameof(creaContesto));

            // All'avvio: l'ultimo cantiere scelto, oppure IMC AV Milano (primo avvio assoluto, file rovinato o sconosciuto).
            _attivo = Contesto(_preferenze.LeggiCantiereAttivo().Id);

            // Da qui il bus consegna gli eventi di un cantiere solo mentre è quello attivo.
            _bus.ImpostaBarrieraCantieri(EAttivo);
        }

        /// <summary>
        /// Crea il gestore dell'applicazione: preferenze nella cartella dati, un contesto per cantiere con i suoi percorsi
        /// sotto <c>sites\</c>. I servizi non partono: li avvia <see cref="AvviaAsync"/>.
        /// </summary>
        internal static CantiereManager Inizializza(AppPrefsStore preferenze, EventBus bus,
            Func<ContestoCantiere, IReadOnlyList<IServizioCantiere>>? creaServizi = null)
        {
            var gestore = new CantiereManager(preferenze, bus,
                definizione => new ContestoCantiere(definizione, PercorsiCantiere.Di(definizione.Id), bus, creaServizi));
            Corrente = gestore;
            return gestore;
        }

        /// <summary>Il contesto del cantiere attivo.</summary>
        public ContestoCantiere Attivo => _attivo;

        /// <summary>La definizione del cantiere attivo (nome, turni).</summary>
        public DefinizioneCantiere Definizione => _attivo.Definizione;

        /// <summary>Vero se <paramref name="id"/> è il cantiere attivo in questo istante.</summary>
        public bool EAttivo(SiteId id) => _attivo.Id == id;

        /// <summary>Il contesto di <paramref name="id"/>, creato al primo uso. Non lo attiva.</summary>
        public ContestoCantiere Contesto(SiteId id)
        {
            var definizione = CatalogoCantieri.Ottieni(id);
            return _contesti.GetOrAdd(id, _ => _creaContesto(definizione));
        }

        /// <summary>Avvia i servizi del cantiere attivo. All'avvio dell'applicazione, fuori dal thread UI se possibile.</summary>
        public Task AvviaAsync() => _attivo.AttivaAsync();

        /// <summary>All'uscita: ferma i servizi del cantiere attivo e rilascia i file. Non lancia.</summary>
        public async Task FermaAsync()
        {
            try
            {
                await _attivo.SospendiAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                CrashReporter.RegistraAnomalia("Cantieri: arresto dei servizi del cantiere attivo non riuscito", ex);
            }
        }

        /// <summary>
        /// Porta l'applicazione sul cantiere <paramref name="id"/> (DESIGN_CANTIERI.md §7.5): sospende quello attuale, attiva
        /// il nuovo, pubblica <see cref="CantiereCambiato"/> e ricorda la scelta. Non lancia per un cambio rifiutato: lo dice
        /// il risultato.
        /// </summary>
        public async Task<RisultatoCambioCantiere> CambiaAsync(SiteId id)
        {
            if (CatalogoCantieri.Trova(id) is not { } definizione)
                return new(EsitoCambioCantiere.Sconosciuto, $"Il cantiere '{id}' non esiste.");

            if (!_cambio.Wait(0))
                return new(EsitoCambioCantiere.CambioGiaInCorso, "È già in corso un cambio di cantiere.");

            try
            {
                ContestoCantiere vecchio = _attivo;
                if (vecchio.Id == id) return new(EsitoCambioCantiere.GiaAttivo);

                if (vecchio.OperazioneInCorso is { } operazione)
                {
                    return new(EsitoCambioCantiere.OperazioneInCorso,
                        $"In {vecchio.Definizione.Etichetta} è in corso: {operazione}. Attendi che finisca, poi passa a {definizione.Etichetta}.");
                }

                ContestoCantiere nuovo = Contesto(id);

                // 1. Il cantiere lasciato si ferma del tutto prima che il nuovo parta: nessun watcher né timer di due
                //    cantieri insieme, nessun file handle del vecchio ancora aperto.
                await vecchio.SospendiAsync().ConfigureAwait(false);

                // 2. Da qui la barriera scarta ogni evento del vecchio cantiere, anche quelli già in coda al dispatcher.
                _attivo = nuovo;
                _bus.Pubblica(new CantiereCambiato(vecchio.Id, nuovo.Id));

                // 3. I servizi del nuovo cantiere: solo quelli che ha (Fiorenza, oggi, nessuno).
                await nuovo.AttivaAsync().ConfigureAwait(false);

                // 4. Ultima scelta ricordata. Un errore qui non annulla il cambio: al prossimo avvio si riaprirà il cantiere
                //    precedente, e lo si dice all'utente.
                bool salvata = true;
                try
                {
                    _preferenze.SalvaCantiereAttivo(nuovo.Id);
                }
                catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
                {
                    salvata = false;
                    CrashReporter.RegistraAnomalia($"Cantieri: scelta di {definizione.Etichetta} non ricordata in {AppPrefsStore.NomeFile}", ex);
                }

                return new(EsitoCambioCantiere.Cambiato, PreferenzaSalvata: salvata);
            }
            finally
            {
                _cambio.Release();
            }
        }

        /// <summary>
        /// Segna un'operazione di <paramref name="cantiere"/> che un cambio di cantiere non deve interrompere (ZIP, invio
        /// in rete, scrittura del report, rinomina, spostamento di LOG &amp; DUMP…): finché il risultato non viene rilasciato,
        /// <see cref="CambiaAsync"/> rifiuta di lasciare il cantiere. Senza gestore dell'applicazione (test) non fa nulla.
        /// Da usare con <c>using</c>.
        /// </summary>
        public static IDisposable SegnaOperazione(SiteId cantiere, string descrizione) =>
            Corrente?.Contesto(cantiere).IniziaOperazione(descrizione) ?? NessunaOperazione.Istanza;

        private sealed class NessunaOperazione : IDisposable
        {
            public static NessunaOperazione Istanza { get; } = new();
            public void Dispose() { }
        }

        /// <summary>Solo per i test: sostituisce il gestore dell'applicazione.</summary>
        internal static void ImpostaCorrentePerTest(CantiereManager? gestore) => Corrente = gestore;
    }
}
