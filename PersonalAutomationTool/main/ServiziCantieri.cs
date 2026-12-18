using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using PersonalAutomationTool.Core;
using PersonalAutomationTool.Core.Cantieri;
using PersonalAutomationTool.Core.Eventi;
using PersonalAutomationTool.Core.Notifiche;
using PersonalAutomationTool.Core.RealtimeImc;
using PersonalAutomationTool.Core.Sorgenti;
using PersonalAutomationTool.Modules.Verifiche;

namespace PersonalAutomationTool;

/// <summary>
/// I servizi in background di ciascun cantiere (DESIGN_CANTIERI.md §7.3), consegnati a <see cref="CantiereManager"/> da
/// <c>AppConfig.Initialize</c>: partono quando il loro cantiere diventa attivo e si fermano, rilasciando watcher, timer e
/// file, quando lo si lascia. Al ritorno ne vengono creati di nuovi.
///
/// <para>
/// <b>IMC AV Milano</b> ha i servizi di sempre, che fino alla 2.0.16 partivano in <c>App.AvviaAsync</c> e si fermavano
/// solo in <c>App.OnExit</c>; il loro funzionamento interno non cambia. <b>IMC Fiorenza</b>, per ora, non ne ha nessuno:
/// con Fiorenza attiva nessun watcher, nessun timer, nessuna ricerca in Outlook, CPU a riposo.
/// </para>
///
/// <para>
/// Restano di tutti, fuori da qui: la sorveglianza dei database condivisi (<see cref="MonitorDatabase"/>,
/// <c>FlotteCache</c>) e la sincronizzazione della rubrica da SharePoint.
/// </para>
/// </summary>
internal static class ServiziCantieri
{
    /// <summary>Attesa prima del controllo dei percorsi Hitachi: l'avvio si assesta, poi un controllo in sola lettura.</summary>
    private static readonly TimeSpan RitardoControlloHitachi = TimeSpan.FromSeconds(20);

    /// <summary>I servizi di <paramref name="contesto"/>, creati di nuovo a ogni attivazione.</summary>
    public static IReadOnlyList<IServizioCantiere> Crea(ContestoCantiere contesto)
    {
        ArgumentNullException.ThrowIfNull(contesto);
        if (contesto.Id == SiteId.Milano) return Milano(EventBus.Predefinito);
        return [];
    }

    /// <summary>
    /// I servizi di IMC AV Milano, nell'ordine di avvio di sempre; si fermano in ordine inverso (prima Verifiche e
    /// Outlook, per ultima la sorveglianza della configurazione).
    /// </summary>
    internal static IReadOnlyList<IServizioCantiere> Milano(EventBus bus) =>
    [
        // I JSON di configurazione di Milano (destinatari, percorsi, paths_config) nella sua cartella di cantiere.
        new ServizioCantiere("sorveglianza della configurazione",
            avvia: (contesto, _) =>
            {
                MonitorConfigurazione.Avvia(contesto.Percorsi.AssicuraCartella(), contesto.Id, bus);
                return Task.CompletedTask;
            },
            ferma: () =>
            {
                MonitorConfigurazione.Ferma();
                return Task.CompletedTask;
            }),

        // LOG & DUMP: un watcher ricorsivo. Al ritorno su Milano le viste rimaste in memoria rileggono la cartella, che
        // nel frattempo nessuno sorvegliava.
        new ServizioCantiere("sorveglianza di LOG & DUMP",
            avvia: (contesto, _) =>
            {
                AppWatcher.Initialize();
                if (contesto.Attivazioni > 1) contesto.Pubblica(new LogDumpModificato());
                return Task.CompletedTask;
            },
            ferma: () =>
            {
                AppWatcher.Stop();
                return Task.CompletedTask;
            }),

        // Tabulato REALTIME IMC in LOG & DUMP: se il file c'è già viene letto subito (e pubblicato solo se diverso
        // dall'ultimo di questa sessione). All'arresto si attende la fine di una lettura già in corso.
        new ServizioCantiere("sorveglianza del tabulato REALTIME IMC",
            avvia: () => MonitorRealtimeImc.Avvia(bus),
            ferma: () =>
            {
                MonitorRealtimeImc.SospendiIstanza();
                MonitorRealtimeImc.Ferma();
            }),

        // Lo stesso tabulato preso da Outlook ogni 30 minuti (§6.1-sexagies-ter): la prima verifica 20 secondi dopo
        // l'attivazione. All'arresto si attende la fine di una scrittura in LOG & DUMP già iniziata.
        new ServizioCantiere("scaricamento del Realtime da Outlook",
            avvia: () => ScaricatoreRealtimeImc.Avvia(bus),
            ferma: () =>
            {
                ScaricatoreRealtimeImc.SospendiIstanza();
                ScaricatoreRealtimeImc.Ferma();
            }),

        // File VERIFICHE (§6.1-quadragies-novies): il ViewModel si crea sul thread UI la prima volta; poi a ogni cambio
        // di cantiere si sospende e riprende, tenendo in memoria l'ultima lettura per notificare solo le variazioni vere.
        new ServizioCantiere("sorveglianza dei file VERIFICHE",
            avvia: (_, _) => SulThreadUi(() =>
            {
                if (VerificheViewModel.Instance is { } verifiche) verifiche.Riprendi();
                else _ = VerificheViewModel.Corrente;
            }),
            ferma: () => VerificheViewModel.Instance?.SospendiAsync() ?? Task.CompletedTask),

        // Percorsi Hitachi verificati una volta, poco dopo l'attivazione: il pallino di Impostazioni li segnala prima che
        // servano a Report Excel o a Verifiche (§6.1-septuagies-quater).
        new ServizioCantiere("controllo dei percorsi Hitachi",
            avvia: (contesto, arresto) =>
            {
                _ = ControllaPercorsiHitachiAsync(arresto);
                return Task.CompletedTask;
            },
            // Nulla da rilasciare: il controllo legge soltanto, e l'annullamento del token lo ferma.
            ferma: () => Task.CompletedTask),
    ];

    /// <summary>
    /// La verifica dei percorsi Hitachi (in sola lettura, fuori dal thread UI): aspetta che l'attivazione si sia
    /// assestata, poi aggiorna il pallino di Impostazioni. Problemi nuovi vanno anche nel centro notifiche, non in un
    /// avviso di Windows: non sono urgenti. Lasciato il cantiere prima della fine, non segnala nulla.
    /// </summary>
    private static async Task ControllaPercorsiHitachiAsync(CancellationToken arresto)
    {
        try
        {
            await Task.Delay(RitardoControlloHitachi, arresto).ConfigureAwait(false);

            // Il pallino e il centro notifiche sono legati alla UI: il controllo parte dal thread UI, come prima dei
            // cantieri (la lettura dei percorsi va in background dentro ControllaAsync).
            var dispatcher = Application.Current?.Dispatcher;
            if (dispatcher is null || dispatcher.HasShutdownStarted || arresto.IsCancellationRequested) return;

            await dispatcher.InvokeAsync(async () =>
            {
                var stato = Modules.Home.StatoPercorsiHitachi.Predefinito;
                if (await stato.ControllaAsync() && !arresto.IsCancellationRequested)
                {
                    CentroNotifiche.Predefinito.Aggiungi("Percorsi Hitachi da controllare",
                        Modules.Home.StatoPercorsiHitachi.Descrivi(stato.Errori, stato.Avvisi) + ": i dettagli in Impostazioni › Percorsi Hitachi",
                        IconeNotifica.Avviso, TonoNotifica.Attenzione, new DestinazioneNotifica("impostazioni"), cantiere: SiteId.Milano);
                }
            }).Task.Unwrap().ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Cantiere lasciato o applicazione in chiusura.
        }
        catch (Exception ex)
        {
            CrashReporter.RegistraAnomalia("Controllo dei percorsi Hitachi dopo l'attivazione di IMC AV Milano non riuscito", ex);
        }
    }

    /// <summary>Esegue <paramref name="azione"/> sul thread UI e ne attende la fine; senza applicazione (test) subito.</summary>
    private static Task SulThreadUi(Action azione)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess())
        {
            azione();
            return Task.CompletedTask;
        }

        return dispatcher.InvokeAsync(azione).Task;
    }
}
