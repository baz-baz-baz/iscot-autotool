using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using PersonalAutomationTool.Sites.ImcAvMilano.Core;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.Condivisi;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.Eventi;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.Percorsi;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.RealtimeImc;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.Sorgenti;
using PersonalAutomationTool.Sites.ImcAvMilano.Modules.Home;
using PersonalAutomationTool.Sites.ImcAvMilano.Modules.Verifiche;
using PersonalAutomationTool.Shell.Infrastruttura;
using PersonalAutomationTool.Shell.Notifiche;
using PersonalAutomationTool.Shell.Siti;

namespace PersonalAutomationTool.Sites.ImcAvMilano;

/// <summary>
/// I servizi in background di IMC AV Milano (AUDIT_SITI.md §4): partono quando Milano diventa il sito attivo e si
/// fermano, rilasciando watcher, timer e file, quando lo si lascia. A ogni ingresso ne vengono creati di nuovi. Il loro
/// funzionamento interno è quello di sempre.
///
/// <para>
/// Anche la sorveglianza dei database di Milano (<see cref="MonitorDatabase"/>) e l'ascolto della tabella flotte
/// (<see cref="FlotteCache"/>) sono qui: fino alla 2.0.16 partivano all'avvio per qualunque cantiere.
/// </para>
/// </summary>
internal static class ServiziMilano
{
    /// <summary>Attesa prima del controllo dei percorsi Hitachi: l'avvio si assesta, poi un controllo in sola lettura.</summary>
    private static readonly TimeSpan RitardoControlloHitachi = TimeSpan.FromSeconds(20);

    /// <param name="bus">Il bus di Milano.</param>
    /// <param name="host">L'host dell'attivazione: le notifiche passano da lui, con il prefisso del sito.</param>
    internal static IReadOnlyList<IServizioSito> Crea(ContestoServizi contesto, EventBus bus, ISiteHost host)
    {
        ArgumentNullException.ThrowIfNull(contesto);
        ArgumentNullException.ThrowIfNull(bus);
        ArgumentNullException.ThrowIfNull(host);

        IDisposable? flotte = null;
        SincronizzazioneSharePoint? condivisi = null;

        return
        [
            // I database di Milano: le variazioni della tabella flotte arrivano a chi mostra l'elenco dei treni, e i file
            // modificati da un altro programma vengono annunciati sul bus.
            new ServizioSito("sorveglianza dei database",
                avvia: () =>
                {
                    // Idempotente (CREATE INDEX IF NOT EXISTS): un errore qui non deve fermare la sorveglianza.
                    try { FlotteCache.EnsureIndices(); }
                    catch (Exception ex) { AnomalieMilano.Registra("Indici della tabella flotte non creati", ex); }

                    flotte = FlotteCache.Collega(bus);
                    MonitorDatabase.Avvia(PercorsiMilano.DatabaseFolder, bus);
                },
                ferma: () =>
                {
                    MonitorDatabase.Ferma();
                    Interlocked.Exchange(ref flotte, null)?.Dispose();
                }),

            // I JSON di configurazione di Milano (destinatari, percorsi, paths_config) nella sua cartella.
            new ServizioSito("sorveglianza della configurazione",
                avvia: () => MonitorConfigurazione.Avvia(PercorsiMilano.AssicuraCartella(), SitoImcAvMilano.Id, bus),
                ferma: MonitorConfigurazione.Ferma),

            // Treni, rubrica e destinatari dalla cartella SharePoint condivisa, altrimenti la copia locale. Dopo le due
            // sorveglianze qui sopra: sono loro ad annunciare alle pagine ciò che scrive. Non attende SharePoint.
            new ServizioSito("dati condivisi da SharePoint",
                avvia: (_, _) =>
                {
                    condivisi = SincronizzazioneSharePoint.Crea(bus);
                    condivisi.Avvia();
                    return Task.CompletedTask;
                },
                ferma: () => Interlocked.Exchange(ref condivisi, null)?.FermaAsync() ?? Task.CompletedTask),

            // LOG & DUMP: un watcher ricorsivo. Al ritorno su Milano le viste rileggono la cartella, che nel frattempo
            // nessuno sorvegliava.
            new ServizioSito("sorveglianza di LOG & DUMP",
                avvia: () =>
                {
                    AppWatcher.Initialize();
                    if (contesto.Attivazioni > 1) bus.Pubblica(new LogDumpModificato());
                },
                ferma: AppWatcher.Stop),

            // Tabulato REALTIME IMC in LOG & DUMP: se il file c'è già viene letto subito (e pubblicato solo se diverso
            // dall'ultimo di questa sessione). All'arresto si attende la fine di una lettura già in corso.
            new ServizioSito("sorveglianza del tabulato REALTIME IMC",
                avvia: () => MonitorRealtimeImc.Avvia(bus),
                ferma: () =>
                {
                    MonitorRealtimeImc.SospendiIstanza();
                    MonitorRealtimeImc.Ferma();
                }),

            // Lo stesso tabulato preso da Outlook ogni 30 minuti (§6.1-sexagies-ter): la prima verifica 20 secondi dopo
            // l'attivazione. All'arresto si attende la fine di una scrittura in LOG & DUMP già iniziata.
            new ServizioSito("scaricamento del Realtime da Outlook",
                avvia: () => ScaricatoreRealtimeImc.Avvia(bus),
                ferma: () =>
                {
                    ScaricatoreRealtimeImc.SospendiIstanza();
                    ScaricatoreRealtimeImc.Ferma();
                }),

            // File VERIFICHE (§6.1-quadragies-novies): il ViewModel si crea sul thread UI la prima volta; poi a ogni
            // ingresso in Milano riprende, tenendo in memoria l'ultima lettura per notificare solo le variazioni vere.
            new ServizioSito("sorveglianza dei file VERIFICHE",
                avvia: (_, _) => SulThreadUi(host.Dispatcher, () =>
                {
                    if (VerificheViewModel.Instance is { } verifiche) verifiche.Riprendi();
                    else _ = VerificheViewModel.Corrente;
                }),
                ferma: () => VerificheViewModel.Instance?.SospendiAsync() ?? Task.CompletedTask),

            // Percorsi Hitachi verificati una volta, poco dopo l'attivazione: il pallino di Impostazioni li segnala prima
            // che servano a Report Excel o a Verifiche (§6.1-septuagies-quater).
            new ServizioSito("controllo dei percorsi Hitachi",
                avvia: (servizi, arresto) =>
                {
                    _ = ControllaPercorsiHitachiAsync(host, arresto);
                    return Task.CompletedTask;
                },
                // Nulla da rilasciare: il controllo legge soltanto, e l'annullamento del token lo ferma.
                ferma: () => Task.CompletedTask),
        ];
    }

    private static async Task ControllaPercorsiHitachiAsync(ISiteHost host, CancellationToken arresto)
    {
        try
        {
            await Task.Delay(RitardoControlloHitachi, arresto).ConfigureAwait(false);

            // Il pallino è legato alla UI: il controllo parte dal thread UI (la lettura dei percorsi va in background
            // dentro ControllaAsync).
            var dispatcher = host.Dispatcher;
            if (dispatcher.HasShutdownStarted || arresto.IsCancellationRequested) return;

            await dispatcher.InvokeAsync(async () =>
            {
                var stato = StatoPercorsiHitachi.Predefinito;
                if (await stato.ControllaAsync() && !arresto.IsCancellationRequested)
                {
                    host.Notifica("Percorsi Hitachi da controllare",
                        StatoPercorsiHitachi.Descrivi(stato.Errori, stato.Avvisi) + ": i dettagli in Impostazioni › Percorsi Hitachi",
                        IconeNotifica.Avviso, TonoNotifica.Attenzione, new DestinazioneNotifica(ChiaviShell.Impostazioni),
                        avvisoDiSistema: false); // solo nel centro notifiche, come prima: il pallino di Impostazioni basta
                }
            }).Task.Unwrap().ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Milano lasciato o applicazione in chiusura.
        }
        catch (Exception ex)
        {
            AnomalieMilano.Registra("Controllo dei percorsi Hitachi dopo l'attivazione di IMC AV Milano non riuscito", ex);
        }
    }

    private static Task SulThreadUi(Dispatcher dispatcher, Action azione)
    {
        if (dispatcher.CheckAccess())
        {
            azione();
            return Task.CompletedTask;
        }

        return dispatcher.InvokeAsync(azione).Task;
    }
}
