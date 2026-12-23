# DESIGN_CANTIERI.md — Blocco 1: audit e design dei cantieri `IMC AV Milano` / `IMC Fiorenza`

> ⚠️ **Superato da `AUDIT_SITI.md`** (18/12/2026): i due siti non condividono più nulla, nemmeno i database e il
> profilo. Questo documento resta come storia della prima separazione (Blocchi 2–4 di allora, commit `9546cde`…`952914b`):
> `CantiereManager`, `AppPrefsStore`, la barriera degli eventi e `main/ServiziCantieri.cs` non esistono più.
>
> Stato: **revisione 2, confermata**. **Blocchi 2, 3 e 4 realizzati** sul ramo `feature/cantieri` (§11, §12, §13):
> fondamenta in `core/Cantieri/`, migrazione di Milano, file di Milano in `sites\imc_av_milano\`, servizi di Milano
> accesi e spenti dal cantiere attivo, barriera degli eventi nel bus, ComboBox del cantiere sotto il nome
> dell'applicazione, sezioni, titolo, icona di sistema, barra di stato e notifiche del cantiere attivo, prime pagine di
> IMC Fiorenza.
>
> Vincolo: i due cantieri **non condividono nulla, salvo i database** (`train_software.db`, `emails.db`).
>
> **Cosa è cambiato nella revisione 2** (risposta del committente): a Fiorenza si lavora in un modo che non ha nulla a
> che vedere con Milano, con altri tipi di treni e altri destinatari. Fiorenza **non** è "Milano con altri parametri":
> è un cantiere da costruire un pezzo alla volta. Le sezioni 6, 7, 9 e 10 sono riscritte di conseguenza; le sezioni 1–5
> (l'audit) restano valide.

---

## 0. Sintesi (audit, revisione 1)

- Lo stato dell'app oggi è **tutto globale**: un'unica cartella dati (`%LOCALAPPDATA%\iscot-autotool`), una sola
  `LOG & DUMP`, ~25 singleton statici (`Predefinito`, `Corrente`, `Instance`, cache statiche dei manager JSON).
- I servizi in background sono già quasi tutti **a istanza con dipendenze iniettate** (Realtime, monitor, bus):
  una buona base per un `CantiereContext` per cantiere.
- Ci sono **due punti in cui il vincolo "solo i DB condivisi" crea un problema reale**:
  1. la tabella `renamer_log` (in `train_software.db`, DB condiviso) contiene percorsi di file di un cantiere, e
     "Annulla ultima rinomina" prende l'**ultimo lotto globale**: da Fiorenza si annullerebbe una rinomina di Milano;
  2. la sincronizzazione SharePoint legge **insieme** la rubrica (DB, condivisa) e `destinatari_predefiniti.json`
     (non DB, specifico di Milano).
- **"IMC AV Milano" è cablato in contratti di nomenclatura** (nomi dei PDF, oggetti email, regex di avanzamento,
  oggetto del passaggio consegne, campo "Sito" del report): per Fiorenza servono valori che solo voi potete dare.

---

## 1. File di stato, configurazione, cache e preferenze locali

Cartella dati: `%LOCALAPPDATA%\iscot-autotool\` (`AppPaths.DataFolder`, fuori dal repository).
Origine di migrazione storica: `%APPDATA%\PersonalAutomationTool\` (2.0.0, mai scritta).

| File | Classe proprietaria | Contenuto | Classificazione proposta |
|---|---|---|---|
| `modules\database\train_software.db` | `DatabaseManager`, `FlotteCache`, `RenamerLog`, `DatabaseView`, `DatabaseSeedSyncService` | `flotte`, `renamer_log`, `renamer_config`, `renamer_queue` | **CONDIVISO (DB)** — vedi §4 per `renamer_log` |
| `modules\database\emails.db` | `RubricaDialog`, `DatabaseView`, `DatiCondivisiSharePoint` | `indirizzi_email` (rubrica) | **CONDIVISO (DB)** |
| `log_dump_path.json` | `LogDumpPathManager` | cartella base di LOG & DUMP | **per cantiere** |
| `destinatari.json` | `DestinatariManager` (+ `DestinatariMailView`) | To/Cc per treno × azione | **per cantiere** |
| `shortcuts.json` | `ShortcutsManager` | macro-testi "Descrizione Intervento" per treno | **per cantiere** |
| `hitachi_paths.json` | `HitachiPathsManager` | cartelle Report Interventi per treno | **per cantiere** |
| `verifiche_paths.json` | `VerifichePathsManager` | cartelle principale/OLD per "Verifica Eseguita" | **per cantiere** |
| `paths_config.json` | `HitachiPathResolver` (+ watcher di `VerificheViewModel`) | override manuale della radice "Hitachi Group" | **per cantiere** |
| `network_config.dat` | `ConfigurazioneReteStore` | SFTP/FTP: host, porta, utente, password, impronta (DPAPI CurrentUser, entropia fissa) | **per cantiere** (copiabile byte per byte: l'entropia non dipende dal percorso) |
| `network_upload.log` (+`.1`) | `CaricamentoReteLog` | registro invii, anche "zip già sul server" | **per cantiere** |
| `realtime_outlook.json` | `ArchivioRealtimeOutlook` | metadati/hash dell'ultima mail Realtime, cartelle dei gruppi | **per cantiere** |
| `realtime_outlook.log` (+`.old.log`) | `RegistroRealtimeOutlook` | esito di ogni verifica Outlook | **per cantiere** |
| `profilo_utente.json` | `ProfiloUtenteStore`/`ProfiloUtenteCorrente` | nome e cognome del tecnico (usato nei nomi cartella) | **GLOBALE, unico per i due cantieri** (decisione del committente, §9 D7) |
| `tema.json` | `GestoreTema` | chiaro/scuro | **GLOBALE**, resta alla radice com'è (§9 D8) |
| `crash.log` (+`.old.log`) | `CrashReporter` | errori di processo, anche prima che esista un cantiere | **globale di processo** (§8) |
| `temp\` | `AppPaths.TempFile` (`ReportInterventiWriter`) | copie di lavoro con nome univoco | globale (nomi univoci, nessuno stato) |
| `%TEMP%\iscot-autotool-realtime\` | `ScaricatoreRealtimeImc` | allegati scaricati prima del confronto | **per cantiere** (sottocartella `<siteId>`) |
| `%TEMP%\iscot-autotool-condivisi\` | `DatiCondivisiSharePoint` | copia temporanea della rubrica condivisa | globale (serve al DB condiviso) |
| `{LOG & DUMP}\{madre}\info_ticket.json` | `ChiusuraTicketDialog`, `EmailService`, `ExcelViewModel`, `DettaglioIntervento` | dati della Chiusura Ticket | isolato **automaticamente** (vive dentro LOG & DUMP) |
| `{LOG & DUMP}\REALTIME IMC AV Milano - letture.log` | `RegistroLettureRealtimeImc` | registro letture del tabulato | isolato automaticamente |
| `data\passaggio_consegne.json` | nessuno | residuo inerte pre-Sprint 12 | ignorato |

Stato **solo in memoria** (riparte a ogni avvio): bozze di Nuovo intervento (`CartelleView`), Passaggio consegne
(volatile per scelta del committente, §6.1-quaterdecies), centro notifiche (ultime 50), attività recenti, stato
dell'ultima verifica Hitachi, tabulato Realtime letto, istantanee delle Verifiche, cache dei PDF di `DettaglioIntervento`.

---

## 2. Percorsi e sorgenti esterne

| Sorgente | Dove si decide oggi | Specifica di Milano? |
|---|---|---|
| **LOG & DUMP** | `LogDumpPathManager.Corrente` (statico) → `AppConfig.LogAndDumpFolder`; default `Desktop\LOG & DUMP`; spostamento con `MigrazioneCartellaLogDump` (copia verificata, poi `CartellaLogDumpCambiata`) | percorso utente |
| Radice **"Hitachi Group"** (OneDrive) | `HitachiPathResolver.ResolveRoot()` — override in `paths_config.json`, poi candidati Desktop/profilo/OneDrive* | radice di macchina; le sottocartelle sotto sono di Milano |
| **Excel Verifiche** (lettura + watcher) | `VerificheViewModel.CartellePerFlotta` — **costante statica nel codice**, 3 flotte × cartelle `SSB_SST - Interventi ETR500/700/1000…` | **sì**, e non è nemmeno in un file di configurazione |
| Excel Verifiche (archiviazione "Verifica Eseguita") | `verifiche_paths.json` (default nel codice) | sì |
| **Report Excel** (Sposta/Riporta/Scrivi) | `hitachi_paths.json` (default: `REPORT INTERVENTI NAPOLI - MILANO`, `ETR1000 ITA-FR`, …) + `HitachiPathsManager.GetReportOldFolder` (sotto-percorsi per treno cablati) | sì |
| Campo **"Sito"** del report | `ExcelViewModel` riga ~802: `"Milano Martesana"`; elenco opzioni in `ExcelViewModel`/`ReportOptionsCatalog` (nessuna voce Fiorenza) | sì |
| **PDF Realtime** | `MonitorRealtimeImc.NomeFile = "REALTIME IMC AV Milano.pdf"` (costante), letto in LOG & DUMP | sì |
| **Outlook (Realtime)** | `ScaricatoreRealtimeImc` + `SorgenteOutlookRealtimeImc`: cerca l'allegato con quel nome in tutta la casella e nei gruppi, ultime 72 h | sì (nome allegato) |
| **ZIP** | `LogDumpZipArchiver`: `{cartella madre}\{SR… LOG/DUMP}.zip`, dentro LOG & DUMP | no (segue LOG & DUMP) |
| **LOG e DUMP in rete** (SFTP/FTP) | `ConfigurazioneReteStore` + `CaricamentoReteService` (solo aggiunta, cartella iniziale del server) | credenziali per utente |
| **File e PDF** (rinomina) | `PdfRenamePlanner`: `… {Tipo} {Loco} IMC AV Milano {Data} {Utente}.pdf` | **sì, nel nome file** |
| Dati condivisi SharePoint | `DatiCondivisiSharePoint.Segmenti = ["SSB_SST - Interventi ETR500", "OLD MAGAZZINO ETR500 MILANO"]`: `emails.db` + `destinatari_predefiniti.json` | sì |
| Auto-update | GitHub releases | globale |

---

## 3. Servizi in background, timer e `FileSystemWatcher`

| Servizio | Tipo | Avvio / arresto | Ambito proposto |
|---|---|---|---|
| `AppWatcher` | statico, 1 FSW ricorsivo su LOG & DUMP + `Debouncer` 500 ms | `App.AvviaAsync` / `App.OnExit` | **per cantiere** |
| `MonitorRealtimeImc` | istanza statica `_istanza`, 1 FSW filtrato sul nome del PDF + `Debouncer` | idem; sospeso/ripreso da `MigrazioneCartellaLogDump` | **per cantiere**, solo se il Realtime è configurato |
| `ScaricatoreRealtimeImc` | istanza statica, `Task.Delay` 20 s → ogni 30 min (+ occhiata ogni 2 min se non trovato), thread STA per Outlook | idem | **per cantiere**, solo se configurato |
| `VerificheViewModel` | singleton `Instance`/`Corrente`, 1 FSW per cartella di flotta + 1 FSW sulla radice "Hitachi Group", debounce 500 ms, conferma 3 s | `App.AvviaAsync` / `FermaMonitoraggio` | **per cantiere**, solo se ha cartelle |
| `MonitorConfigurazione` | statico, FSW non ricorsivo su `DataFolder` per `*.json` (firma SHA-256) | idem | **per cantiere** (cartella del cantiere attivo) |
| `MonitorDatabase` | statico, FSW su `modules\database` (`*.db`) | idem | **globale** (DB condivisi) |
| `FlotteCache` | sottoscrizione a `DatabaseModificato` | idem | **globale** (DB condiviso) |
| `DatiCondivisiSharePoint.AvviaAggiornamento` | `Task.Run` una volta all'avvio | `App.AvviaAsync` | rubrica globale; destinatari predefiniti **per cantiere** |
| `App.ControllaPercorsiHitachiAsync` | `Task.Delay` 20 s, una volta | `App.AvviaAsync` | **per cantiere** (a ogni attivazione) |
| `HomeViewModel._timer` | `DispatcherTimer` (orologio, sospeso a finestra nascosta) | costruttore | per vista |
| `CartelleView._debounceTimer` | `DispatcherTimer` (anteprima) | costruttore | per vista |
| `SingleInstanceGuard` | mutex + evento di attivazione | `App` | globale di processo |
| `AutoUpdateService` | controllo all'avvio | `App` | globale di processo |
| `TrayIcon` | icona + notifiche; tooltip fissato **solo nel costruttore** | `App` | globale, tooltip da aggiornare (serve `NIM_MODIFY`) |

Polling: l'unico è lo Scaricatore Realtime (30 min, chiesto esplicitamente). Resta così.

---

## 4. Database

| File | Tabella | Scritto da | Letto da | Note |
|---|---|---|---|---|
| `train_software.db` | `flotte(tipo, treno, loco, software)` | `DatabaseSeedSyncService` (riallineata al seed a ogni release), `DatabaseView` | `FlotteCache` → Cartelle, PDF, Email, Excel, Verifiche, Home | anagrafica: **condivisa** come da vincolo |
| | `renamer_log(id, ts, file_sig, old_path, new_path, template, result)` | `RenamerLog.LogBatch` (rinomine ticket/data e PDF), `RimappaRadice` (spostamento LOG & DUMP), `DatabaseView` | `RenamerLog.GetLastBatch` → "Annulla ultima rinomina" | ⚠️ **dato operativo di cantiere dentro un DB condiviso** (D1) |
| | `renamer_config`, `renamer_queue` | solo `DatabaseView` (inserimento manuale) | nessun modulo | residui, lasciati come sono |
| `emails.db` | `indirizzi_email(id, nome, email, categoria)` | `DatiCondivisiSharePoint` (sync per `user_version`), `DatabaseView` | `RubricaDialog` (Destinatari Mail), `DatabaseView` | **condivisa** |

**Destinatari Mail usa due cose diverse:** la rubrica (`emails.db`, DB → condivisa) e `destinatari.json` (JSON →
**per cantiere**). Nessuna tabella DB contiene destinatari per treno/azione.

**Nessuna modifica di schema è necessaria**, salvo quella eventuale di D1. I file DB restano dove sono
(`%LOCALAPPDATA%\iscot-autotool\modules\database\`), stessa gestione, stesso modulo `Sviluppo → Database`.

---

## 5. Stato globale in memoria da isolare (singleton e cache statiche)

`AppConfig.LogAndDumpFolder` / `LogDumpPathManager.Corrente` · `AppWatcher` · `MonitorConfigurazione` ·
`MonitorRealtimeImc._istanza` · `ScaricatoreRealtimeImc._istanza` · `StatoRealtimeImc.Predefinito` ·
`VerificheViewModel.Instance/Corrente` (+ `GetVerificheForFleetStatic`) · `HitachiPathsManager`, `VerifichePathsManager`,
`HitachiPathResolver`, `DestinatariManager`, `ShortcutsManager` (cache statiche su `AppPaths.DataFile`) ·
`DestinatariManager.Predefiniti` · `CentroNotifiche.Predefinito` · `RegistroAttivita.Predefinito` ·
`StatoPercorsiHitachi.Predefinito` · `ProfiloUtenteCorrente.Predefinito` · `ConfigurazioneReteStore.Predefinito()` ·
`CaricamentoReteLog.Predefinito()` · `ArchivioRealtimeOutlook.Predefinito()` / `RegistroRealtimeOutlook.Predefinito()` ·
`MainWindow` → `CacheViste` (ViewModel di Panoramica, Interventi, Nuovo intervento, Verifiche, Passaggio consegne,
Impostazioni, Sviluppo) · `ExcelViewModel` (report aperto) · `FactoryResetService` (azzera tutta la cartella dati).

Restano globali di proposito: `EventBus.Predefinito` (per gli eventi dei DB e della finestra), `FlotteCache`,
`MonitorDatabase`, `CrashReporter`, `SingleInstanceGuard`, `AutoUpdateService`, `MouseWheelScrollBehavior`.

---

## 6. Stringhe e scelte di dominio di Milano nel codice

| Dove | Uso |
|---|---|
| `PdfRenamePlanner` (3 punti) | nome dei PDF rinominati: `FL SR… ETR700 117 IMC AV Milano 300526 Verdi.pdf` |
| `AvanzamentoIntervento` (regex) | riconosce i PDF già rinominati dal testo `" IMC AV Milano "` |
| `EmailService.BuildSubject` (2 punti) | `CHIUSURA TICKET … IMC AV Milano …` |
| `PassaggioConsegneViewModel` (3 punti) | oggetto `Passaggio Consegne IMC AV Milano ETR 500/700/1000` |
| `PanoramicaViewModel`, `MainWindow.xaml` | `{turno} · IMC AV Milano`, `IMC AV Milano · Tecnico SSB` |
| `ExcelViewModel` | `Sito = "Milano Martesana"` |
| `MonitorRealtimeImc.NomeFile` e testi collegati | `REALTIME IMC AV Milano.pdf` |
| `DatiCondivisiSharePoint.Segmenti` | `OLD MAGAZZINO ETR500 MILANO` |
| `VerificheViewModel.CartellePerFlotta`, default di `hitachi_paths.json`/`verifiche_paths.json` | cartelle SharePoint di Milano |
| `FlotteEmail.Tutte`, `CatalogoMacroAvaria`, Scadenze Francesi | flotte e macro della posta di Milano |

**Revisione 2: restano tutte come sono.** Sono il modo di lavorare di Milano e vivono nei moduli di Milano, che
Fiorenza non usa. Non vanno rese parametriche: farlo vorrebbe dire indovinare oggi come lavorerà Fiorenza.
L'unica eccezione è l'intestazione della finestra, che mostra il cantiere attivo.

---

## 7. Design proposto (revisione 2)

### 7.1 Principio: un cantiere è un insieme di moduli

```csharp
public readonly record struct SiteId { … }                    // "imc_av_milano" | "imc_fiorenza", solo [a-z0-9_]

public sealed record DefinizioneCantiere(                     // Blocco 2: core/Cantieri/DefinizioneCantiere.cs
    SiteId Id,
    string Etichetta,                                         // "IMC AV Milano" | "IMC Fiorenza"
    IReadOnlyList<TurnoCantiere> Turni);                      // i turni di lavoro di QUESTO cantiere (7.10)
// Blocco 3–4: + le sezioni della barra laterale e i servizi (IServizioCantiere) di QUESTO cantiere.
```

`SiteId` è anche il nome di una cartella: accetta solo lettere minuscole, cifre e trattino basso, così un valore letto
da un file locale rovinato non può diventare un percorso. Quali cantieri esistono lo dice `CatalogoCantieri` (elenco
chiuso nel codice).

- **Milano** = tutte le sezioni e tutti i servizi di oggi, **senza cambiare il loro comportamento**. Cambia solo dove
  leggono e scrivono il proprio stato (la cartella `sites\imc_av_milano\`) e il fatto che si fermano quando si passa a
  Fiorenza.
- **Fiorenza** = un catalogo proprio, che parte quasi vuoto e cresce un modulo alla volta, in `modules/fiorenza/…`.
  Un modulo di Fiorenza non usa mai i ViewModel, i servizi o i file di configurazione di Milano. Può riusare solo
  funzioni pure senza stato (es. scrittura atomica di un file), e solo quando lo decidiamo esplicitamente.
- Barra laterale, ricerca Ctrl+K, scorciatoie (Ctrl+N) e barra di stato mostrano **solo** le sezioni del cantiere
  attivo. Con Fiorenza attiva, Nuovo intervento, Interventi, Verifiche e Passaggio consegne di Milano non compaiono.

### 7.2 Albero delle cartelle locali

```
%LOCALAPPDATA%\iscot-autotool\
├── app_prefs.json                 ← GLOBALE: { "SchemaVersion": 1, "CantiereAttivo": "imc_av_milano" }
├── profilo_utente.json            ← GLOBALE: il "log in" del tecnico, lo stesso nei due cantieri (resta dov'è oggi)
├── tema.json                      ← GLOBALE: chiaro/scuro (resta dov'è oggi)
├── crash.log, crash.old.log       ← GLOBALE di processo, ogni voce con [siteId] quando noto
├── temp\                          ← GLOBALE (copie di lavoro con nome univoco)
├── modules\database\              ← CONDIVISO: train_software.db, emails.db (stessi file, stesso modulo Database)
├── (file legacy alla radice)      ← lasciati INTATTI dopo la migrazione: copia di sicurezza, nessun cleanup
└── sites\
    ├── imc_av_milano\             ← tutto lo stato di oggi, migrato (vedi 7.6)
    │   ├── log_dump_path.json, destinatari.json, shortcuts.json
    │   ├── hitachi_paths.json, verifiche_paths.json, paths_config.json
    │   ├── network_config.dat (DPAPI), network_upload.log
    │   ├── realtime_outlook.json, realtime_outlook.log
    │   └── .migrazione.json       ← esito della migrazione: file copiati con SHA-256
    └── imc_fiorenza\              ← creata al primo ingresso
        └── destinatari.json       (quando esisteranno i treni e le azioni di Fiorenza)
```

Tutto fuori dal repository. `.gitignore` riceve comunque una rete di sicurezza: `app_prefs*.json`, `**/sites/imc_*/`,
`.migrazione.json`.

### 7.3 `CantiereContext`

Un oggetto per cantiere, che possiede il suo stato e i suoi servizi: percorsi (`sites\<id>`), stato in memoria
(centro notifiche, attività recenti, cache delle viste), servizi in background e un `CancellationTokenSource` annullato
alla sospensione.

- **`ContestoMilano`** contiene ciò che oggi è globale: `LogDumpPathManager`, sorveglianza di LOG & DUMP (l'attuale
  `AppWatcher` reso istanza), `MonitorRealtimeImc`, `ScaricatoreRealtimeImc`, monitoraggio Verifiche,
  `MonitorConfigurazione`, verifica dei percorsi Hitachi, store JSON. Le classi statiche di oggi (`DestinatariManager`,
  `ShortcutsManager`, `HitachiPathsManager`, `AppConfig.LogAndDumpFolder`, …) diventano facciate che puntano al
  contesto di Milano: i 128 punti di chiamata nei moduli di Milano non cambiano.
- **`ContestoFiorenza`** all'inizio non ha servizi in background: CPU a riposo 0, nessun watcher, nessun timer, nessuna
  chiamata a Outlook.
- `Attiva()` avvia i servizi del cantiere; `SospendiAsync()` annulla il token, chiude watcher e timer, attende le
  elaborazioni in corso (max 10 s), rilascia i file handle e scarta i dati pesanti (istantanee Verifiche, tabulato).
  Le viste del cantiere lasciato restano in memoria per la sessione, con le loro bozze.

### 7.4 `CantiereManager` ed eventi con `siteId`

- `CantiereManager.Attivo`, `CambiaAsync(SiteId)`, evento globale `CantiereCambiato(da, a)`.
- Gli eventi di cantiere (`LogDumpModificato`, `CartellaLogDumpCambiata`, `ConfigurazioneModificata`,
  `TabulatoRealtimeImcAggiornato`, `VerificaRealtimeOutlookConclusa`, `VerificheAggiornate`, `TreniConVerificheEntrati`,
  `AttivitaRegistrata`) portano `SiteId`, valorizzato da chi li pubblica.
- **Barriera nel bus** (Blocco 3): `EventBus` non consegna un `IEventoDiCantiere` il cui cantiere non è quello attivo,
  controllando sia alla pubblicazione sia **al momento della consegna** sul thread UI, così un evento di Milano accodato
  prima del cambio e consegnato dopo viene scartato. Vale per tutte le sottoscrizioni esistenti senza toccarle.
  `SottoscriviPer<T>` filtra in più per un cantiere preciso (per i tipi pubblicati da più cantieri, come
  `ConfigurazioneModificata`). I servizi controllano il proprio token prima di pubblicare (`ContestoCantiere.Pubblica`).
- Gli eventi dei moduli di Milano dichiarano `SiteId => SiteId.Milano` nel tipo stesso; `ConfigurazioneModificata`
  riceve il cantiere da `MonitorConfigurazione`.
- Restano senza `siteId` gli eventi dei DB e della finestra (`DatabaseModificato`, `FlotteAggiornate`,
  `VisibilitaApplicazioneCambiata`, `CantiereCambiato`).
- **Viste di un cantiere ed eventi globali** (Blocco 4): `SottoscriviDiCantiere<T>(cantiere, …)` consegna subito mentre
  quel cantiere è attivo; altrimenti tiene da parte l'ultimo evento e lo consegna una volta sola al ritorno. Lo usano
  HOME e CARTELLE di Milano per `FlotteAggiornate`, che altrimenti farebbe rileggere LOG & DUMP con Fiorenza attiva.

### 7.5 Cambio dalla ComboBox

0. ComboBox disabilitata durante il cambio.
1. Operazione in corso nel cantiere lasciato (ZIP, invio in rete, Scrivi report, rinomina, spostamento LOG & DUMP):
   cambio rifiutato con un messaggio, la ComboBox torna al valore precedente.
2. `vecchio.SospendiAsync()`.
3. `Attivo = nuovo`; `CantiereCambiato` sul bus.
4. `nuovo.Attiva()`.
5. La finestra mostra le sezioni del nuovo cantiere (se la sezione aperta non esiste lì: la sua pagina iniziale) e
   aggiorna header (`<Etichetta> · Tecnico SSB`), titolo (`Personal Automation Tool — <Etichetta>`), tooltip della tray,
   turno in corso (7.10), barra di stato, campanella. Il profilo del tecnico in basso a sinistra resta lo stesso.
6. `app_prefs.json` scritto in modo atomico.

All'avvio: cantiere salvato in `app_prefs.json`; file assente, illeggibile o con un cantiere sconosciuto →
`imc_av_milano`.

### 7.6 Migrazione di Milano

Al primo avvio dopo l'aggiornamento, dopo `AppPaths.Initialize()` (invariato):
1. ogni file "per cantiere" della radice (§1) che non esiste ancora in `sites\imc_av_milano\` viene copiato su `.tmp`,
   confrontato con SHA-256 e rinominato; mai sovrascrivere;
2. `profilo_utente.json`, `tema.json`, `crash.log` e i database **non** si spostano: restano alla radice, unici per i
   due cantieri;
3. `.migrazione.json` solo a migrazione completa; altrimenti si riprova al prossimo avvio e l'errore va in `crash.log`.
   Un file che non si è potuto copiare (es. bloccato da un altro programma) per quella sessione resta **in uso alla
   radice, in lettura e scrittura** (`PercorsiCantiere.FileRimastiInRadice`): nessun default rigenerato al posto dei
   dati veri (in particolare `destinatari.json`). Limite noto: in quella sessione la sorveglianza della configurazione
   guarda la cartella del cantiere, quindi una modifica esterna a quel solo file non aggiorna la vista finché non si
   riapre;
4. nessuna cancellazione dei file legacy in questa release.

Chi lavora su Milano ritrova tutto come prima, e al primo avvio l'app si apre su Milano. Tornando a una versione
precedente (2.0.16 o prima) si ritrovano i file della radice com'erano al momento della migrazione: le modifiche fatte
dopo stanno in `sites\imc_av_milano\`. Il "Reset a fabbrica" sposta l'intera cartella dati, `sites\` compresa.

### 7.7 Fiorenza al primo ingresso

Nessuna copia da Milano. Le sezioni di partenza proposte:

| Sezione | Contenuto iniziale |
|---|---|
| Panoramica | pagina "Cantiere in allestimento", senza widget di Milano; sottotitolo con il turno in corso di Fiorenza |
| Impostazioni | profilo del tecnico (lo stesso di Milano), tema (globale) |
| Sviluppo (password) | **Database**: i DB condivisi, identico a Milano. **Destinatari Mail**: quelli di Fiorenza, vuoti, con un messaggio finché treni e azioni di Fiorenza non sono definiti |

Ogni modulo successivo di Fiorenza (cartelle, mail, report, ecc.) si progetta quando sapremo come si lavora lì.

### 7.8 Database condivisi e treni di Fiorenza

I due file `.db` restano unici e condivisi: stessa posizione, stesso `DatabaseManager`, stesso `Sviluppo → Database`,
stessa rubrica `emails.db` per i due cantieri.

⚠️ **I treni di Fiorenza non devono finire nella tabella `flotte`**, per due motivi verificati nel codice:
1. Milano legge **tutti** i `tipo` di `flotte` (`FlotteCache.GetDistinctTipi…`) per le pillole di Nuovo intervento e per
   interpretare i nomi delle cartelle in Interventi, File e PDF e Report Excel: un tipo di Fiorenza comparirebbe a Milano
   e cambierebbe come vengono letti i nomi;
2. `DatabaseSeedSyncService` **svuota e riscrive `flotte`** dal seed a ogni release che ne aumenta la versione: le righe
   aggiunte a mano andrebbero perse.

Proposta: i dati di Fiorenza in **tabelle proprie dentro gli stessi file** (es. `flotte_fiorenza` in
`train_software.db`), create quando il primo modulo di Fiorenza ne avrà bisogno e con le colonne che servono a Fiorenza.
Il seed sync tocca solo `flotte` (verificato), quindi non le tocca. `Sviluppo → Database` le mostra e le modifica come le
altre.

`renamer_log` (rinomine, "Annulla ultima rinomina"): oggi lo usa solo Milano. Se un giorno Fiorenza avrà rinomine, si
aggiungerà allora una colonna `site_id` (le righe esistenti restano a Milano). Fino ad allora nessuna modifica di schema.

### 7.9 Notifiche

Titolo con prefisso `[IMC AV Milano]` / `[IMC Fiorenza]`. Il contesto della notifica porta il `SiteId`: un clic su un
avviso dell'altro cantiere esegue prima il cambio (7.5) e poi apre la vista. Il cantiere inattivo ha i servizi spenti e
non produce notifiche nuove.

### 7.10 Turni di lavoro

Ogni cantiere ha i propri turni, nella sua `DefinizioneCantiere`:

| Cantiere | Turni | Fuori dai turni |
|---|---|---|
| IMC AV Milano | invariati: 1° Turno 06:00–14:00, 2° Turno 14:00–22:00, 3° Turno 22:00–06:00 (+ Turno Centrale 08:00–16:30 nel solo Passaggio consegne) | — (coprono le 24 ore) |
| IMC Fiorenza | **1° Turno 09:00–18:00**, **2° Turno 22:00–06:00** (attraversa la mezzanotte) | 06:00–09:00 e 18:00–22:00: **"Fuori turno"** |

- `TurnoCantiere(Nome, Inizio, Fine)` con `Contiene(TimeOnly)` che gestisce la mezzanotte (`22:00–06:00` vale per le
  23:30 e per le 05:59, non per le 06:00). Funzione pura, coperta da test sui bordi (08:59/09:00, 17:59/18:00,
  21:59/22:00, 05:59/06:00).
- Il turno in corso mostrato nella barra laterale (`ShellViewModel.DescriviTurno`, oggi con i turni di Milano cablati)
  passa ai turni del cantiere attivo. Oggi si aggiorna seguendo l'orologio della pagina Interventi di Milano: diventa un
  aggiornamento della cornice stessa, una volta al minuto, sospeso a finestra nascosta come l'orologio attuale. Così
  funziona anche con Fiorenza, dove la pagina Interventi di Milano non c'è.
- I turni di Fiorenza sono pronti per i moduli futuri (per esempio un passaggio consegne di Fiorenza), senza toccare
  `TurnoPredefinito` del Passaggio consegne di Milano.

---

## 8. Cosa resta globale (processo, non cantiere)

`app_prefs.json` (cantiere da aprire) · `tema.json` · `profilo_utente.json` (il "log in" del tecnico, per decisione del
committente) · `crash.log` · auto-update, istanza singola, splash · una sola icona di
tray (tooltip aggiornato) · `temp\` · i DB e ciò che li serve (`MonitorDatabase`, `FlotteCache`, sincronizzazione della
rubrica).

Il **tema** è l'unica preferenza non-DB tenuta unica: è una preferenza della finestra, non un dato di cantiere (cambiare
cantiere non deve far cambiare i colori). I **destinatari predefiniti da SharePoint** restano solo di Milano: la
sincronizzazione aggiorna la rubrica condivisa e i destinatari del solo contesto di Milano.

---

## 9. Decisioni

| # | Decisione | Stato |
|---|---|---|
| D1 | `renamer_log` | Nessuna modifica ora; `site_id` solo se Fiorenza avrà rinomine (7.8) |
| D2–D4, D6 | Nomi file, Sito, Realtime, macro di Fiorenza | **Superate**: i moduli di Milano restano di Milano, quelli di Fiorenza si progettano da zero |
| D5 | Destinatari di Fiorenza | **Decisa dal committente**: separati, vuoti, con altri treni |
| D7 | Profilo utente ("log in") | **Decisa dal committente**: unico per i due cantieri |
| D8 | Tema | Unico (§8), in `tema.json` alla radice come oggi |
| D9 | Bozze al cambio | In memoria per la sessione |
| D10 | Notifiche del cantiere inattivo | Nessuna: servizi spenti |
| D11 | LOG & DUMP di Fiorenza | Nessuna finché non esiste un modulo di Fiorenza che la usi |
| **D12** | Dati di Fiorenza nei DB condivisi | **Da confermare**: tabelle proprie negli stessi file, mai in `flotte` (7.8) |
| D13 | Sezioni iniziali di Fiorenza | **Confermata e realizzata** (§13): Panoramica "in allestimento", Impostazioni, Sviluppo (7.7) |
| D14 | Turni di Fiorenza | **Decisa dal committente**: 1° 09:00–18:00, 2° 22:00–06:00; negli intervalli scoperti "Fuori turno" (7.10) |

---

## 10. Piano

- **Blocco 2** — `SiteId`, `DefinizioneCantiere`, `PercorsiCantiere`, `AppPrefsStore` (default Milano, ultimo
  cantiere ricordato), `CantiereManager`, migrazione verificata di Milano.
- **Blocco 3** — servizi di Milano accesi e spenti dal cantiere attivo (`ServiziCantieri`), Fiorenza senza servizi,
  eventi con `siteId` e barriera nel bus, operazioni da non interrompere (§12).
- **Blocco 4** — ComboBox nell'header, barra laterale/Ctrl+K/barra di stato per cantiere, titolo e tray, sezioni
  iniziali di Fiorenza, notifiche con prefisso, prove di cambio a caldo, controllo anti-leak prima del commit,
  aggiornamento di PROJECT_MEMORY.md (§13).

Lavoro su un ramo dedicato; build a 0 warning e suite verde (oggi 1530 test) alla fine di ogni blocco.

**Test nuovi previsti**: preferenze (default al primo avvio, ultimo cantiere ricordato, file rovinato o cantiere
sconosciuto); migrazione (copia verificata, idempotenza, mai sovrascrivere, lettura legacy se incompleta); Fiorenza attiva
= nessun watcher, nessun timer, nessun file di Milano letto o scritto; barriera eventi (evento di Milano scartato dopo il
cambio); handle rilasciati dopo la sospensione (cartella LOG & DUMP eliminabile); sezioni della barra laterale per
cantiere; nessun dato personale nei file tracciati.

---

## 11. Blocco 2 — cosa è stato fatto

**Nuovi file in `PersonalAutomationTool/core/Cantieri/`:**

| File | Contenuto |
|---|---|
| `SiteId.cs` | identificatore validato (`imc_av_milano`, `imc_fiorenza`), nome di cartella sicuro |
| `TurnoCantiere.cs` | turno con inizio incluso e fine esclusa, anche a cavallo della mezzanotte |
| `DefinizioneCantiere.cs` | `DefinizioneCantiere` (etichetta, turni, sottotitolo, prefisso notifiche) e `CatalogoCantieri` (Milano predefinito, Fiorenza con 1° 09:00–18:00 e 2° 22:00–06:00) |
| `PercorsiCantiere.cs` | `sites\<id>\<file>`, solo nomi semplici; file rimasti alla radice se la migrazione non li ha copiati |
| `AppPrefsStore.cs` | `app_prefs.json`: lettura tollerante (default Milano, mai riscritto in lettura), scrittura atomica che conserva le chiavi sconosciute |
| `MigrazioneCantieri.cs` | copia verificata SHA-256 dei 12 file di Milano, mai sovrascrivere, nessuna cancellazione, marcatore a migrazione completa, tre tentativi per file |
| `ContestoCantiere.cs` | `IServizioCantiere` e `ContestoCantiere`: servizi del cantiere creati a ogni attivazione e fermati in ordine inverso (max 10 s ciascuno), token di arresto, operazioni in corso, `Pubblica` scartata a cantiere sospeso |
| `EventiCantiere.cs` | `IEventoDiCantiere`, evento globale `CantiereCambiato`, barriera `SottoscriviCantiere<T>` / `SottoscriviPer<T>` (controllo al momento della consegna) |
| `CantiereManager.cs` | cantiere attivo, `CambiaAsync` (rifiuta se c'è un'operazione in corso o un altro cambio; sospende il vecchio, poi pubblica `CantiereCambiato`, poi attiva il nuovo, poi salva la scelta) |

**Collegamenti:** `AppConfig.Initialize` esegue la migrazione e crea `CantiereManager.Corrente` subito dopo
`AppPaths.Initialize()`. I file di Milano sono letti e scritti in `sites\imc_av_milano\`: `log_dump_path.json`,
`paths_config.json`, `hitachi_paths.json`, `destinatari.json`, `shortcuts.json`, `verifiche_paths.json`,
`network_config.dat`, `network_upload.log`, `realtime_outlook.json`/`.log`. `MonitorConfigurazione` sorveglia quella
cartella. Il turno della barra laterale viene da `CatalogoCantieri.Milano` (stesso testo di prima). `crash.log` riporta
il cantiere attivo.

**Cosa resta per i Blocchi 3–4:** i servizi di Milano (`AppWatcher`, `MonitorRealtimeImc`, `ScaricatoreRealtimeImc`,
monitoraggio Verifiche, `MonitorConfigurazione`, controllo dei percorsi Hitachi) avviati e fermati da
`ContestoCantiere` invece che da `App.AvviaAsync`/`OnExit`; `SiteId` sugli eventi di cantiere e sottoscrizioni con la
barriera; operazioni in corso segnate da ZIP, invio in rete, Scrivi report, rinomina, spostamento LOG & DUMP; ComboBox,
sezioni per cantiere, titolo, tray, turno del cantiere attivo con un proprio orologio, notifiche con prefisso.

**Test nuovi** (`PersonalAutomationTool.Tests/Core/Cantieri/`): catalogo e turni con i confini (Milano invariato,
Fiorenza con "Fuori turno" 06:00–09:00 e 18:00–22:00), preferenze, percorsi, migrazione (anche file bloccato e
ritentato), cambio a caldo, rifiuto con operazione in corso, doppio cambio, barriera su evento consegnato in ritardo,
servizio che non parte, preferenza non scrivibile. Suite: 1614 test verdi; la cartella dati vera non viene toccata.

---

## 12. Blocco 3 — cosa è stato fatto

**Servizi per cantiere.** `main/ServiziCantieri.cs` consegna a `CantiereManager` (tramite `AppConfig.Initialize`) i
servizi di ciascun cantiere, creati di nuovo a ogni attivazione e fermati in ordine inverso quando lo si lascia:

| Servizio di IMC AV Milano | Avvio | Arresto |
|---|---|---|
| sorveglianza della configurazione | `MonitorConfigurazione` sulla cartella del cantiere, eventi con il suo `SiteId` | `Ferma` |
| sorveglianza di LOG & DUMP | `AppWatcher.Initialize`; al ritorno su Milano pubblica un `LogDumpModificato` per riallineare le viste | `AppWatcher.Stop` |
| sorveglianza del tabulato REALTIME IMC | `MonitorRealtimeImc.Avvia`; un monitor nuovo non ripubblica il tabulato già letto in sessione | `SospendiIstanza` (attende la lettura in corso) + `Ferma` |
| scaricamento del Realtime da Outlook | `ScaricatoreRealtimeImc.Avvia` (prima verifica dopo 20 s) | `SospendiIstanza` (attende la scrittura in corso) + `Ferma` |
| sorveglianza dei file VERIFICHE | crea `VerificheViewModel` sul thread UI la prima volta, poi `Riprendi` | `SospendiAsync`: chiude i watcher, tiene in memoria l'ultima lettura |
| controllo dei percorsi Hitachi | dopo 20 s, sul thread UI, annullato se si lascia il cantiere | il token |

IMC Fiorenza non ha servizi: con Fiorenza attiva nessun watcher, timer o ricerca in Outlook di Milano. Restano globali in
`App`: `MonitorDatabase`, `FlotteCache`, la rubrica da SharePoint. All'uscita `App.OnExit` rilascia i servizi di Milano
direttamente (senza attese sul thread UI), poi ferma il cantiere attivo con un tempo massimo di 3 s.

**VERIFICHE sospendibile.** `VerificheViewModel` distingue *fermato* (uscita, definitivo) da *sospeso* (cambio di
cantiere, reversibile): da sospeso nessun watcher, nessuna lettura, nessun evento, anche per gli eventi globali
(`FlotteAggiornate`, ripresa dallo standby, ritorno alla finestra). Creato mentre è attivo un altro cantiere nasce
sospeso. Alla ripresa confronta con l'ultima lettura applicata: le notifiche riguardano solo ciò che è cambiato davvero.

**Operazioni da non interrompere** (`CantiereManager.SegnaOperazione`): ZIP, invio in rete, rinomina del ticket e della
data, annullamento dell'ultima rinomina, eliminazione di una cartella (HOME); scrittura, spostamento e ripristino del
report (EXCEL); rinomina dei PDF; archiviazione di una verifica; spostamento di LOG & DUMP. Mentre una è in corso il
cambio di cantiere viene rifiutato con un messaggio che la nomina.

**Test nuovi** (`Tests/Core/Cantieri/CambioCantiereServiziMilanoTests.cs`, più casi in `CantiereManagerTests`): cambio a
caldo con la sorveglianza vera di configurazione e LOG & DUMP (con Fiorenza attiva nessun evento e LOG & DUMP
eliminabile; al ritorno riallineamento e sorveglianza ripartita), avvio su Fiorenza senza servizi di Milano, operazione
in corso che blocca il cambio, VERIFICHE creata con Fiorenza attiva che non legge nulla, barriera con consegna
immediata ed eventi globali. Suite: 1622 test verdi.

**Per il Blocco 4**, oltre a quanto già previsto (§10): con Fiorenza attiva le viste di Milano rimaste in memoria non
devono reagire agli eventi globali (`FlotteAggiornate`, `ProfiloUtenteCambiato`: oggi HOME e CARTELLE rileggerebbero
LOG & DUMP); notifiche con il prefisso del cantiere e clic che riporta al cantiere giusto; turno della barra laterale
dal cantiere attivo con un proprio orologio.

---

## 13. Blocco 4 — cosa è stato fatto

**La ComboBox del cantiere** prende il posto della scritta fissa sotto "Personal Automation Tool" e mostra
`<cantiere attivo> · Tecnico SSB`. Aperta elenca i due cantieri con i loro turni e la nota "In comune ci sono solo il tuo
profilo e i database: tutto il resto è separato.". La regge `main/SelettoreCantiere.cs` (`ShellViewModel.Cantiere`):

- durante un cambio la ComboBox è disattivata, e un secondo cambio è rifiutato con "È già in corso un cambio di cantiere.";
- un cambio rifiutato (operazione in corso, §12) riporta la ComboBox al cantiere attivo e mostra il messaggio del gestore,
  che nomina l'operazione;
- un errore inatteso finisce in `crash.log`, con un messaggio che lo dice;
- un cambio riuscito ma non salvato in `app_prefs.json` avvisa che al prossimo avvio potrebbe riaprirsi l'altro cantiere;
- un cambio fatto da altrove (clic su una notifica, Ctrl+K) aggiorna la ComboBox tramite `CantiereCambiato`.

**La cornice segue il cantiere attivo:**

| Dove | Cosa |
|---|---|
| Titolo della finestra | `Personal Automation Tool — <cantiere>` (`DefinizioneCantiere.TitoloFinestra`) |
| Icona di sistema | stesso testo nel tooltip, aggiornato a ogni cambio (`TrayIcon.ImpostaTooltip`, `NIM_MODIFY`) |
| Barra laterale | sezioni di Milano (`SezioniMilano`) o di Fiorenza (`SezioniFiorenza`); i pallini di avviso su Impostazioni solo con Milano |
| Turno in corso | dai turni del cantiere attivo, aggiornato dall'orologio della cornice (`core/OrologioCornice.cs`: una volta al minuto, allo scoccare, fermo a finestra nascosta) |
| Barra di stato | prima voce il cantiere attivo (un clic apre la ComboBox); le voci di Milano solo con Milano; con Fiorenza "Nessun servizio in background"; il tooltip di "In background con la X" cita LOG & DUMP solo con Milano |
| Ctrl+N | solo con Milano (Nuovo intervento è di Milano) |
| Ctrl+K | con Fiorenza le sue pagine e "Passa a IMC AV Milano"; con Milano in più il gruppo CANTIERE con "Passa a IMC Fiorenza" |

`SezioniShell.DisponibileIn(sezione, cantiere)` dice quali pagine esistono in quale cantiere: dopo un cambio, se la pagina
aperta non esiste nel nuovo cantiere si apre la sua pagina iniziale (`SezioniShell.Iniziale`). Impostazioni e Sviluppo
esistono in tutti e due e restano aperte. L'orologio dell'intestazione ora è quello della cornice; l'orologio di HOME
gira solo con Milano attivo, perché serve solo alle pagine di Milano.

**IMC Fiorenza** (`modules/fiorenza/`), come da 7.7:

- **Panoramica** (`PanoramicaFiorenzaView`): "In allestimento", i due turni con quello in corso acceso, il "fuori turno"
  ricavato dagli orari (06:00–09:00 e 18:00–22:00), una scheda con ciò che è in comune con Milano.
- **Impostazioni**: profilo del tecnico e scheda Applicazione (tema). Le schede di Milano (LOG & DUMP, rete, percorsi
  Hitachi) sono nascoste.
- **Sviluppo**: Database (condiviso) e Destinatari mail del cantiere attivo: `DestinatariFiorenzaView` dice che non ce ne
  sono ancora e non legge né scrive file.

**Notifiche** (7.9): `CentroNotifiche.Aggiungi(…, cantiere:)` mette il prefisso `[IMC AV Milano]` / `[IMC Fiorenza]` nel
titolo e ricorda il cantiere (`Notifica.Cantiere`); gli avvisi dell'applicazione restano senza prefisso. Le notifiche di
Milano (verifiche, treni entrati, invio in rete, percorsi Hitachi) lo dichiarano. L'avviso di Windows porta con sé la
voce della campanella. Un clic, dall'avviso o dalla campanella, passa da `MainWindow.ApriDaNotificaAsync`: se la notifica
è dell'altro cantiere prima esegue il cambio (7.5), poi apre la pagina; se il cambio è rifiutato resta dov'è e lo spiega.

**Viste di Milano in memoria con Fiorenza attiva.** HOME e CARTELLE ricevono `FlotteAggiornate` con
`SottoscriviDiCantiere` (§7.4); HOME rinvia la prima lettura di LOG & DUMP finché Milano non è attivo (avvio su
Fiorenza). `ProfiloUtenteCambiato` resta immediato: il profilo è unico per i due cantieri (D7) e chi lo ascolta
aggiorna solo il nome precompilato, senza leggere file; accodarlo romperebbe il confronto fra nome precedente e nuovo.

**Restano globali, per scelta:** il "Reset a fabbrica" (sposta l'intera cartella dati, §7.6); la lettura di
`log_dump_path.json` di Milano in `AppConfig.Initialize` all'avvio (Blocco 2); tema, profilo, database e rubrica (§8).

**Test nuovi:**

- `Tests/Main/SelettoreCantiereTests.cs`: senza gestore; cambio riuscito e ricordato; rifiuto con ritorno della
  ComboBox; cambio da altrove; ComboBox disattivata durante il cambio.
- `Tests/Main/CorniceCantieriTests.cs`: pagine per cantiere; turno del cantiere attivo; file della rete di Milano mai
  letto con Fiorenza; Impostazioni e Sviluppo per cantiere.
- `Tests/Main/MainWindowCantieriTests.cs`: la finestra vera, mai mostrata. Avvio su Fiorenza, clic su una notifica di
  Milano che cambia cantiere e apre la pagina, ritorno dalla ComboBox con la pagina di Milano sostituita. In più,
  il cantiere sotto il nome dell'app si legge per intero e non sfora la barra laterale.
- `Tests/Core/Cantieri/EventiCantiereTests.cs`: eventi tenuti da parte e consegnati una volta.
- `Tests/Core/OrologioCorniceTests.cs`: l'orologio della cornice.
- `Tests/Modules/Fiorenza/PanoramicaFiorenzaTests.cs`: turni ai bordi, "fuori turno", pagine che si caricano.
- Casi nuovi in `CentroNotificheTests` per i prefissi.

Suite: 1666 test verdi, build a 0 warning di codice. La cartella dati vera non viene toccata: nessun `sites\` né
`app_prefs.json` creati dai test. Nessun dato personale nei file modificati.
