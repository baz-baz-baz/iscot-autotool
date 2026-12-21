using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using PersonalAutomationTool.Shell.Infrastruttura;
using PersonalAutomationTool.Shell.Preferenze;

namespace PersonalAutomationTool.Shell.Siti
{
    /// <summary>Come è finita una richiesta di cambio di sito.</summary>
    public enum EsitoCambioSito
    {
        /// <summary>Il nuovo sito è attivo.</summary>
        Cambiato,
        /// <summary>Era già il sito attivo: nulla da fare.</summary>
        GiaAttivo,
        /// <summary>Il sito attuale ha un'operazione in corso (ZIP, invio in rete…): resta quello attivo.</summary>
        OperazioneInCorso,
        /// <summary>L'utente ha preferito non perdere le modifiche non salvate: resta il sito attuale.</summary>
        Annullato,
        /// <summary>Un altro cambio è ancora in corso.</summary>
        CambioGiaInCorso,
        /// <summary>Il sito richiesto non è registrato.</summary>
        Sconosciuto,
    }

    /// <param name="Messaggio">Il testo da mostrare all'utente quando il cambio non è avvenuto; <see langword="null"/> altrimenti.</param>
    /// <param name="PreferenzaSalvata">Falso se il cambio è avvenuto ma l'ultima scelta non si è potuta ricordare.</param>
    public sealed record RisultatoCambioSito(EsitoCambioSito Esito, string? Messaggio = null, bool PreferenzaSalvata = true);

    /// <summary>
    /// Il sito attivo (AUDIT_SITI.md §7.5): uno solo alla volta, scelto dalla ComboBox in alto e ricordato in
    /// <c>global_prefs.json</c>. Crea il modulo del sito a ogni ingresso e lo distrugge all'uscita, nell'ordine del
    /// teardown rigido:
    /// <list type="number">
    /// <item>il sito lasciato non deve avere operazioni in corso, e le modifiche non salvate si perdono solo se l'utente lo conferma;</item>
    /// <item><see cref="ISiteModule.DisattivaAsync"/> e <c>DisposeAsync</c>: nessun watcher, timer o file del sito resta aperto;</item>
    /// <item>la scelta si ricorda in <c>global_prefs.json</c>;</item>
    /// <item>si crea e si attiva il modulo del nuovo sito, con un host nuovo;</item>
    /// <item><see cref="SitoCambiato"/>: la cornice rilegge intestazione, barra laterale, barra di stato, titolo e icona.</item>
    /// </list>
    ///
    /// <para>
    /// <b>Da usare dal thread UI</b>, come i moduli che crea. Due cambi non si sovrappongono mai. Non sa nulla di ciò che i
    /// siti fanno: li conosce solo dalla registrazione dell'eseguibile.
    /// </para>
    /// </summary>
    public sealed class GestoreSiti : IAsyncDisposable
    {
        private readonly IReadOnlyList<RegistrazioneSito> _siti;
        private readonly GlobalPrefsStore _preferenze;
        private readonly Func<SiteDescriptor, ISiteHost> _creaHost;
        private readonly SemaphoreSlim _cambio = new(1, 1);
        private readonly IDisposable _contestoLog;

        private SiteDescriptor _attivo;
        private ISiteModule? _modulo;
        private ISiteHost? _host;
        private bool _fermato;

        /// <param name="siti">I siti, nell'ordine della ComboBox; il primo è quello predefinito al primo avvio.</param>
        /// <param name="preferenze">Dove si legge e si ricorda l'ultimo sito scelto.</param>
        /// <param name="creaHost">
        /// Crea l'host di un'attivazione, con la cartella del sito già esistente. Se l'host è <see cref="IDisposable"/>, lo
        /// si smaltisce lasciando il sito: da lì ignora ogni chiamata del modulo vecchio.
        /// </param>
        public GestoreSiti(IReadOnlyList<RegistrazioneSito> siti, GlobalPrefsStore preferenze, Func<SiteDescriptor, ISiteHost> creaHost)
        {
            ArgumentNullException.ThrowIfNull(siti);
            if (siti.Count == 0) throw new ArgumentException("Nessun sito registrato.", nameof(siti));
            var doppi = siti.GroupBy(s => s.Descrittore.Id).FirstOrDefault(g => g.Count() > 1);
            if (doppi is not null) throw new ArgumentException($"Sito registrato due volte: '{doppi.Key}'.", nameof(siti));

            _siti = siti;
            _preferenze = preferenze ?? throw new ArgumentNullException(nameof(preferenze));
            _creaHost = creaHost ?? throw new ArgumentNullException(nameof(creaHost));

            // All'avvio: l'ultimo sito scelto, oppure il primo registrato (primo avvio, file rovinato, sito non più registrato).
            _attivo = (_preferenze.LeggiSitoAttivo() is { } id ? Trova(id) : null) ?? Predefinito;
            _contestoLog = CrashReporter.AggiungiContesto("Sito", () => _attivo.Id.Valore);
        }

        /// <summary>I siti registrati, nell'ordine della ComboBox.</summary>
        public IReadOnlyList<SiteDescriptor> Siti => _siti.Select(s => s.Descrittore).ToList();

        /// <summary>Il sito aperto al primo avvio.</summary>
        public SiteDescriptor Predefinito => _siti[0].Descrittore;

        /// <summary>Il sito attivo.</summary>
        public SiteDescriptor Attivo => _attivo;

        /// <summary>Il modulo del sito attivo; nullo prima di <see cref="AvviaAsync"/>, durante un cambio e dopo <see cref="FermaAsync"/>.</summary>
        public ISiteModule? Modulo => _modulo;

        /// <summary>Vero mentre un cambio è in corso.</summary>
        public bool CambioInCorso => _cambio.CurrentCount == 0;

        /// <summary>Il sito attivo è cambiato, o il suo modulo è appena stato attivato: la cornice si ridisegna. Sul thread UI.</summary>
        public event EventHandler? SitoCambiato;

        /// <summary>Il sito registrato con <paramref name="id"/>, o null.</summary>
        public SiteDescriptor? Trova(SiteId id) => _siti.FirstOrDefault(s => s.Descrittore.Id == id)?.Descrittore;

        /// <summary>Attiva il sito scelto all'avvio. Una volta sola, dopo la creazione della finestra.</summary>
        public async Task AvviaAsync()
        {
            if (_modulo is not null || _fermato) return;
            await AttivaAsync(_attivo);
            SitoCambiato?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>
        /// Porta l'applicazione sul sito <paramref name="id"/>. Non lancia per un cambio rifiutato: lo dice il risultato.
        /// </summary>
        /// <param name="confermaPerdita">
        /// Chiede all'utente se lasciare il sito perdendo ciò che il modulo dice non salvato; il testo è già pronto. Vero per
        /// procedere.
        /// </param>
        public async Task<RisultatoCambioSito> CambiaAsync(SiteId id, Func<string, bool> confermaPerdita)
        {
            ArgumentNullException.ThrowIfNull(confermaPerdita);

            if (Trova(id) is not { } nuovo)
                return new(EsitoCambioSito.Sconosciuto, $"Il cantiere '{id}' non esiste.");

            if (!_cambio.Wait(0))
                return new(EsitoCambioSito.CambioGiaInCorso, "È già in corso un cambio di cantiere.");

            try
            {
                SiteDescriptor vecchio = _attivo;
                if (vecchio.Id == id || _fermato) return new(EsitoCambioSito.GiaAttivo);

                if (_modulo?.OperazioneInCorso is { } operazione)
                {
                    return new(EsitoCambioSito.OperazioneInCorso,
                        $"In {vecchio.Nome} è in corso: {operazione}. Attendi che finisca, poi passa a {nuovo.Nome}.");
                }

                // 1. Ciò che andrebbe perso si perde solo se l'utente lo conferma.
                if (LeggiModificheNonSalvate() is { } modifiche &&
                    !confermaPerdita($"In {vecchio.Nome} ci sono {modifiche}.\n\nPassando a {nuovo.Nome} andranno perse. Continuare?"))
                {
                    return new(EsitoCambioSito.Annullato);
                }

                // 2. Il sito lasciato si ferma del tutto prima che il nuovo parta: nessun watcher né timer di due siti
                //    insieme, nessun file del vecchio ancora aperto.
                await DisattivaAsync();

                // 3. L'ultima scelta, ricordata. Un errore qui non annulla il cambio: al prossimo avvio si riaprirà il sito
                //    precedente, e lo si dice all'utente.
                bool salvata = true;
                try
                {
                    _preferenze.SalvaSitoAttivo(nuovo.Id);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
                {
                    salvata = false;
                    CrashReporter.RegistraAnomalia($"Siti: scelta di {nuovo.Nome} non ricordata in {GlobalPrefsStore.NomeFile}", ex);
                }

                // 4. Il nuovo sito, con un modulo nuovo.
                _attivo = nuovo;
                await AttivaAsync(nuovo);

                // 5. La cornice si ridisegna.
                SitoCambiato?.Invoke(this, EventArgs.Empty);
                return new(EsitoCambioSito.Cambiato, PreferenzaSalvata: salvata);
            }
            finally
            {
                _cambio.Release();
            }
        }

        /// <summary>All'uscita dell'applicazione: ferma il sito attivo e ne rilascia i file. Idempotente, non lancia.</summary>
        public async Task FermaAsync()
        {
            if (_fermato) return;
            _fermato = true;
            await DisattivaAsync();
        }

        public async ValueTask DisposeAsync()
        {
            await FermaAsync();
            _contestoLog.Dispose();
            _cambio.Dispose();
        }

        private string? LeggiModificheNonSalvate()
        {
            try
            {
                return _modulo?.ModificheNonSalvate();
            }
            catch (Exception ex)
            {
                CrashReporter.RegistraAnomalia($"Siti: modifiche non salvate di {_attivo.Nome} non lette", ex);
                return null;
            }
        }

        private async Task AttivaAsync(SiteDescriptor sito)
        {
            var registrazione = _siti.First(s => s.Descrittore.Id == sito.Id);
            ISiteModule? modulo = null;
            try
            {
                modulo = registrazione.CreaModulo();
                if (modulo.Descrittore.Id != sito.Id)
                    throw new InvalidOperationException($"Il modulo creato per '{sito.Id}' dichiara il sito '{modulo.Descrittore.Id}'.");

                Directory.CreateDirectory(CartellaDati.CartellaSito(sito.Id));
                _host = _creaHost(sito);
                _modulo = modulo;
                await modulo.AttivaAsync(_host, CancellationToken.None);
            }
            catch (Exception ex)
            {
                // Il sito resta quello scelto: la cornice mostra ciò che il modulo riesce a dare, e il dettaglio va nel log.
                CrashReporter.RegistraAnomalia($"Siti: attivazione di {sito.Nome} non riuscita", ex);

                // Un modulo creato ma mai preso in carico (sito sbagliato, cartella non creata) si smaltisce subito: nessun
                // suo oggetto resta in memoria senza che qualcuno lo fermi.
                if (modulo is not null && !ReferenceEquals(_modulo, modulo))
                {
                    try
                    {
                        await modulo.DisposeAsync();
                    }
                    catch (Exception smaltimento)
                    {
                        CrashReporter.RegistraAnomalia($"Siti: smaltimento di {sito.Nome} non riuscito", smaltimento);
                    }
                }
            }
        }

        private async Task DisattivaAsync()
        {
            ISiteModule? modulo = _modulo;
            ISiteHost? host = _host;
            _modulo = null;
            _host = null;

            if (modulo is not null)
            {
                // Per prima cosa Sviluppo si blocca (AUDIT_SITI.md §7.5): anche un sito che se ne dimenticasse non lascia la
                // sua pagina sbloccata.
                try
                {
                    modulo.Sviluppo.Blocca();
                }
                catch (Exception ex)
                {
                    CrashReporter.RegistraAnomalia($"Siti: Sviluppo di {modulo.Descrittore.Nome} non bloccato", ex);
                }

                try
                {
                    await modulo.DisattivaAsync();
                }
                catch (Exception ex)
                {
                    CrashReporter.RegistraAnomalia($"Siti: disattivazione di {modulo.Descrittore.Nome} non riuscita", ex);
                }

                try
                {
                    await modulo.DisposeAsync();
                }
                catch (Exception ex)
                {
                    CrashReporter.RegistraAnomalia($"Siti: smaltimento di {modulo.Descrittore.Nome} non riuscito", ex);
                }
            }

            (host as IDisposable)?.Dispose();
        }
    }
}
