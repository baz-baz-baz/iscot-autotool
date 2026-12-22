# Audit «Zero condivisione»: IMC AV Milano e IMC Fiorenza (Blocco 1)

Stato: **audit concluso (Blocco 1), Blocchi 2–5 realizzati (§10–§13).** Le due decisioni del §9 sono prese. Questo
documento sostituisce, per la parte di isolamento, le scelte di `DESIGN_CANTIERI.md` che tenevano in comune i database
(D-DB) e il profilo utente (D7). La guida stabile per chi scrive codice è `ARCHITECTURE_SITES.md`.

Regola di arrivo: i due cantieri non condividono **niente**. Né database, né tabelle, né logica di dominio, né stato
in memoria, né Event Bus, né configurazioni, né cartelle locali, né thread o watcher attivi. La shell è un contenitore
neutro che non sa che cosa sia un ETR1000, una scadenza francese o il tabulato REALTIME.

---

## 0. Esito in breve

| | Oggi |
|---|---|
| Progetti | **Uno solo** (`PersonalAutomationTool`, ~34.400 righe: `core/` + `main/` 14.300, `modules/` 20.200). Ogni file vede ogni altro: l'isolamento esiste solo per convenzione. |
| Dominio di Milano dentro `core/` | **~6.400 righe** in 15 file e nella cartella `RealtimeImc/` (§1, A2). |
| `core/` che dipende da `modules/` | Sì: `FlotteCache` e `RenamerLog` aprono `Modules.Database.DatabaseManager` (A3). |
| Shell che importa moduli di dominio | `MainWindow` usa 8 namespace di moduli, `ShellViewModel` 5 e riceve `HomeViewModel` nel costruttore (A4). |
| Rami sul cantiere (`SiteId.Milano`, `EMilano`, `PercorsiCantiere.Milano`) | **66 occorrenze in 30 file** (A5). |
| Riferimenti incrociati fra i due cantieri | **1**: la pagina Sviluppo (di Milano) mostra `DestinatariFiorenzaView` (A6). |
| Database | **Condivisi**: `train_software.db` ed `emails.db` in `modules\database\` alla radice dei dati (§3). |
| Stato statico di processo | 9 singleton `Predefinito`/`Corrente`, 7 cache statiche, un Event Bus unico (§2). |
| Servizi in background | 11, tutti di Milano. 4 partono ancora in `App.AvviaAsync` per qualunque cantiere: sorveglianza dei database, `FlotteCache`, allineamento del seed, rubrica SharePoint (§4). |
| GitHub | Tracciati solo il seed `train_software.db` (controllato: nessun indirizzo email, IP o percorso utente) e un file d'esempio. Il `.gitignore` non ha però regole generiche per DB, log, `.dat` e cartelle dei siti (§6). |

**Proposta:** quattro progetti, così il confine lo fa rispettare il compilatore e non solo un test (§7.1).

---

## 1. Codice e import incrociati

**A1. Un solo assembly.** `core/`, `main/` e `modules/` stanno nello stesso progetto. `internal` non separa nulla e
`InternalsVisibleTo` apre tutto ai test. Nessun confine fra i cantieri è verificato dal compilatore.

**A2. Dominio di Milano dentro `core/`** (che dovrebbe essere neutro):

| File | Righe | Che cosa sa di Milano |
|---|---:|---|
| `RealtimeImc/*` (10 file) | 3.539 | Tabulato `REALTIME IMC AV Milano.pdf`, Outlook ogni 30 minuti, presenze treno |
| `MigrazioneCartellaLogDump.cs` | 815 | Struttura di `LOG & DUMP` |
| `RenamerLog.cs` | 240 | Tabelle `renamer_*` di `train_software.db` |
| `HitachiPathResolver.cs`, `HitachiPathsManager.cs` | 424 | Percorsi Hitachi, `paths_config.json` |
| `LogDumpPathManager.cs` | 214 | `log_dump_path.json` |
| `FlotteCache.cs` | 207 | Tabella `flotte` (tipo, treno, loco, software) |
| `AppWatcher.cs` | 183 | Watcher ricorsivo di `LOG & DUMP` |
| `Naming/LogDumpFolderName.cs` | 172 | Nomi `SR… LOG ETR700 117 …` |
| `Sorgenti/MonitorDatabase.cs`, `Sorgenti/MonitorConfigurazione.cs` | 248 | Sorveglianza di `modules\database` e dei JSON di Milano |
| `Eventi/EventiApplicazione.cs` | 123 | Eventi `VerificheAggiornate`, `TreniConVerificheEntrati`, `LogDumpModificato`… |
| `Attivita/RegistroAttivita.cs` | 98 | «Attività recenti» dei moduli di Milano |
| `AppConfig.cs` | 62 | Cartella `LOG & DUMP`, avvio della migrazione |
| `Converters/ColoreFlottaConverter.cs` | 42 | Colori per flotta |
| `AppPaths.cs` (in parte) | — | `modules\database`, nome del seed, `DatabaseFile()` |
| `CrashReporter.cs` (in parte) | — | Testi che citano `LOG & DUMP` |

**A3. `core/` dipende da `modules/`.** `FlotteCache` e `RenamerLog` creano `Modules.Database.DatabaseManager`.
`AppPaths` conosce la cartella `modules\database` e il nome del seed.

**A4. La shell importa il dominio.**
- `main/MainWindow.xaml.cs` importa `Modules.Home`, `Cartelle`, `Verifiche`, `Impostazioni`, `PassaggioConsegne`,
  `Sviluppo`, `Panoramica` e `Fiorenza`.
- La ricerca della finestra usa `Modules.Email.FlotteEmail.DaCartella`.
- `main/ShellViewModel.cs` importa `Home`, `Home.Rete`, `PassaggioConsegne`, `Sviluppo` e `Verifiche`. Riceve
  `HomeViewModel` nel costruttore e ne espone le proprietà alla barra di stato.

**A5. Rami sul cantiere: 66 occorrenze in 30 file.** Quelli che spariscono, perché decidono **quale** cantiere:
- `SezioniShell.DisponibileIn` / `Iniziale` (`switch` sul cantiere);
- `ServiziCantieri.Crea` (`if (contesto.Id == SiteId.Milano)`);
- i `DataTrigger` su `Cantiere.EMilano` in `MainWindow.xaml` (6), che mostrano o nascondono le voci della barra
  laterale e il suggerimento «In background con la X»;
- `Ctrl+N` abilitato solo se `EMilano`;
- `SelettoreCantiere` e `CatalogoCantieri`, che elencano a mano i due cantieri;
- `EventiApplicazione` (4).

Gli altri sono `PercorsiCantiere.Milano` dentro il codice di Milano: restano, ma diventano `PercorsiMilano`, la
cartella **propria** del sito, che il sito riceve dalla shell e non calcola da sé (§7.3).

**A6. Riferimento incrociato fra i due cantieri.** `modules/sviluppo/SviluppoView.xaml.cs` (Database e Destinatari
mail di Milano) sceglie in base al cantiere fra `DestinatariMailView` e `DestinatariFiorenzaView`. Sviluppo è oggi una
pagina **condivisa con un ramo sul cantiere**, proprio ciò che la regola vieta.

**A7. Fiorenza è già pulita.** `modules/fiorenza` (Panoramica e segnaposto Destinatari) usa solo `Core` e
`Core.Cantieri` (`TurnoCantiere`, `DefinizioneCantiere`). Nessun modulo di Milano la referenzia, tranne A6 e la shell.

**A8. Infrastruttura cantieri dei Blocchi 2–4** (`core/Cantieri/`).
- `ContestoCantiere`, `ServizioCantiere`, la barriera di `EventiCantiere` e `CantiereManager` sono tecnici: diventano
  la base della shell.
- `CatalogoCantieri` e `DefinizioneCantiere` invece contengono **i dati di tutti e due** i siti: nomi, turni e
  sottotitoli. Ogni sito si porterà la propria definizione e la shell li conoscerà solo tramite `SiteRegistry`.

---

## 2. Stato globale, singleton ed Event Bus

| Statico | Che cosa tiene | Destinazione |
|---|---|---|
| `EventBus.Predefinito` | Un bus unico di processo, usato da `App` (6 punti) e da 20 file di Milano | La **classe** `EventBus` resta nella shell come strumento tecnico. Ogni sito fa `new EventBus()` in `AttivaAsync` e lo chiude in `DisattivaAsync`. La shell ne ha uno suo, solo per i propri eventi. `Predefinito` sparisce. |
| `CantiereManager.Corrente` | Il cantiere attivo | Shell (`GestoreSiti`) |
| `CentroNotifiche.Predefinito` | Le notifiche | Shell, neutro: aggiunge il prefisso `[Nome sito]` e instrada il clic al modulo del sito |
| `GestoreTema.Corrente` | Il tema, in `tema.json` alla radice | Shell; la preferenza va in `global_prefs.json` |
| `ProfiloUtenteCorrente.Predefinito` | Nome e cognome, in `profilo_utente.json` alla radice | Uno per sito (§9, Q2): ogni sito ha il proprio, nella propria cartella |
| `RegistroAttivita.Predefinito` | Attività recenti | Milano |
| `LogDumpPathManager.Corrente` | Cartella `LOG & DUMP` | Milano |
| `StatoRealtimeImc.Predefinito`, `_istanza` di `MonitorRealtimeImc` e `ScaricatoreRealtimeImc`, `ArchivioRealtimeOutlook.Predefinito()` | Realtime | Milano |
| `StatoPercorsiHitachi.Predefinito` | Percorsi Hitachi | Milano |
| `VerificheViewModel.Instance` / `Corrente` | La pagina Verifiche | Milano |
| Cache statiche: `FlotteCache`, `HitachiPathsManager`, `DestinatariManager` (+ `_predefiniti`), `ShortcutsManager`, `VerifichePathsManager`, regex di `ExcelFolderParser` | Dati letti da file o DB di Milano | Milano |
| `DatiCondivisiSharePoint._avviato`, `MonitorDatabase._sorveglianza`, `CaricamentoReteLog` / `ConfigurazioneReteStore.Predefinito()` | Servizi di Milano | Milano |
| `PassaggioConsegnePdfExporter._fontInizializzati` | Il risolutore dei font di PDFsharp, globale **della libreria** | Milano. Vincolo noto: se un giorno Fiorenza userà PDFsharp, il risolutore resterà unico per processo, per come è fatta la libreria. |
| `CacheViste` (in `MainWindow` e in Sviluppo) | Le pagine già create, con le modifiche non salvate | Shell, ma svuotata e smaltita a ogni cambio di sito (§7.5) |
| `MouseWheelScrollBehavior`, `SingleInstanceGuard`, `AutoUpdateService` | Tecnici | Shell |

**Regola proposta (Z6).** Uno statico è ammesso solo dentro l'assembly di un sito, e `DisattivaAsync` deve
riportarlo allo stato iniziale. Un test lo verifica: dopo la disattivazione non restano cache piene né watcher o timer
vivi. Convertire tutti gli statici di Milano a istanze iniettate vorrebbe dire riscrivere ~20.000 righe senza
guadagnare isolamento: il confine fra i siti lo fa già l'assembly.

---

## 3. Database e persistenza

### 3.1 File nella cartella dati (`%LOCALAPPDATA%\iscot-autotool\`)

| File | Oggi | Proprietario | Destinazione |
|---|---|---|---|
| `app_prefs.json` | radice | shell | `global_prefs.json` (rinominato, con dentro anche il tema) |
| `tema.json` | radice | shell | assorbito in `global_prefs.json` |
| `crash.log` | radice | shell | resta in radice, solo per i crash del processo (Z4) |
| `profilo_utente.json` | radice | ciascun sito (Q2) | `sites\imc_av_milano\profilo_utente.json` e una copia in `sites\imc_fiorenza\profilo_utente.json`, poi indipendenti |
| `modules\database\train_software.db` (+ backup, `-wal`, `-shm`) | radice, condiviso | Milano | `sites\imc_av_milano\database\train_software.db` |
| `modules\database\emails.db` (+ backup) | radice, condiviso | Milano | `sites\imc_av_milano\database\emails.db` |
| `destinatari.json`, `hitachi_paths.json`, `realtime_outlook.json` / `.log`, `shortcuts.json`, `verifiche_paths.json` | già copiati in `sites\imc_av_milano\` (Blocco 2); originali ancora in radice | Milano | restano in `sites\imc_av_milano\`; gli originali vanno in archivio (§7.7) |
| `log_dump_path.json`, `paths_config.json`, `network_config.dat` (cifrato DPAPI, «LOG e DUMP in rete»), `network_upload.log` | in `sites\imc_av_milano\` quando configurati | Milano | invariati |
| `temp\` | radice (`AppPaths.TempFolder`) | Milano | `sites\imc_av_milano\temp\` |
| `%TEMP%\iscot-autotool-realtime\` | temporaneo di sistema | Milano | `sites\imc_av_milano\temp\realtime\` |

Fuori dalla cartella dati, di Milano e invariati:
- la cartella `LOG & DUMP` e i suoi `info_ticket.json`;
- i file della cartella SharePoint sincronizzata (`emails.db`, `destinatari_predefiniti.json`).

Fiorenza non ne avrà nessuno.

### 3.2 Chi apre i database

`DatabaseManager` viene aperto da `FlotteCache`, `RenamerLog`, `DatabaseSeedSyncService`, `DatabaseView`,
`RubricaDialog` e `DatiCondivisiSharePoint`. Passano tutti da `AppPaths.DatabaseFile(...)`, che diventerà
`PercorsiMilano.Database(...)`, visibile solo dentro Milano.

### 3.3 Schema di Milano (non cambia)

- `train_software.db`:
  - `flotte(id, tipo TEXT, treno INTEGER, loco INTEGER, software TEXT)`;
  - `renamer_config`, `renamer_log`, `renamer_queue`.
- `emails.db`: `indirizzi_email(id, nome, email, categoria)`.

Solo il percorso cambia: nessun dato e nessuna colonna vengono toccati.

---

## 4. Processi in background

| Servizio | Tipo | Avvio oggi | Destinazione |
|---|---|---|---|
| Sorveglianza della configurazione (`MonitorConfigurazione`) | FileSystemWatcher | servizi di Milano | Milano |
| Sorveglianza di `LOG & DUMP` (`AppWatcher`) | FileSystemWatcher ricorsivo | servizi di Milano | Milano |
| Tabulato REALTIME (`MonitorRealtimeImc`) | FileSystemWatcher | servizi di Milano | Milano |
| Scaricamento del Realtime da Outlook (`ScaricatoreRealtimeImc`) | COM, ogni 30 minuti | servizi di Milano | Milano |
| File VERIFICHE (`VerificheViewModel`, `VerificheExcelReader`) | FileSystemWatcher | servizi di Milano | Milano |
| Controllo dei percorsi Hitachi | attività una tantum | servizi di Milano | Milano |
| **Sorveglianza dei database (`MonitorDatabase`)** | FileSystemWatcher su `modules\database` | **`App.AvviaAsync`, per tutti i cantieri** | Milano |
| **`FlotteCache.Collega` + `EnsureIndices`** | sottoscrizione + `Task.Run` | **`App.AvviaAsync`, per tutti i cantieri** | Milano |
| **Allineamento del seed (`DatabaseSeedSyncService`)** | all'avvio | **`App.AvviaAsync`, prima di tutto** | Milano, alla prima attivazione |
| **Rubrica SharePoint (`DatiCondivisiSharePoint`)** | `Task.Run` | **`App.AvviaAsync`** | Milano |
| Watcher di Excel, timer di Interventi, debounce di Nuovo intervento | di pagina | pagine di Milano | Milano |
| Outlook COM (`EmailService`, `PassaggioConsegneEmailService`, `SorgenteOutlookRealtimeImc`) | COM | a richiesta | Milano |
| Orologio della cornice (`OrologioCornice`) | `DispatcherTimer` 1 s | shell | shell; il turno in corso lo calcola dai turni che il sito dichiara |
| Istanza unica (`SingleInstanceGuard`) | Mutex + EventWaitHandle | shell | shell |
| Icona di notifica (`TrayIcon`), aggiornamento (`AutoUpdateService`), `CrashReporter` | — | shell | shell |

`ContestoCantiere` (Blocco 3) dà già a ogni sito il suo `CancellationTokenSource` e l'avvio e l'arresto in ordine
dei servizi. Diventa lo strumento tecnico con cui ogni modulo gestisce i propri. In Fiorenza oggi non c'è nessun
servizio e nessun `Task.Run`: CPU a riposo.

---

## 5. Interfaccia

| Elemento | Oggi | Destinazione |
|---|---|---|
| Barra laterale | Voci di Milano e di Fiorenza scritte a mano in `MainWindow.xaml`, mostrate o nascoste da `DataTrigger` su `EMilano` | Generata dalle `VociNavigazione` del modulo attivo |
| Marchio + ComboBox | `SelettoreCantiere` su `CatalogoCantieri` | Sui descrittori di `SiteRegistry` |
| Contatori (badge) | `VerificheNuove`, interventi in sospeso (`Home.PendingItems`) | `Badge` di ogni voce + `ContatoreBadge` del modulo |
| Orologio e turno | `OrologioCornice` + `TurnoInCorso` dai turni del catalogo | Orologio della shell; turni da `Intestazione` |
| Barra di stato | `Home.CartellaLogDump.CartellaAttiva` / `NonRaggiungibile` (Milano) | `VociBarraStato` del modulo |
| Titolo della finestra, suggerimento dell'icona di notifica | `Cantiere.TitoloFinestra` | Dal descrittore del sito |
| Notifiche | `CentroNotifiche` con `cantiere:`; il clic viene instradato in `MainWindow` con uno `switch` sulle sezioni di Milano | La shell cambia sito se serve, poi chiama `GestisciClicNotifica` del modulo |
| Ricerca rapida (`Ctrl+K`) | Sezioni e interventi di Milano | Voci di navigazione + elementi ricercabili forniti dal modulo |
| `Ctrl+N` | Nuovo intervento di Milano, se `EMilano` | Scorciatoia dichiarata dalla voce del modulo |
| Impostazioni | Una pagina che mescola parti della shell (profilo, esci, reset a fabbrica) e parti di Milano (`LOG & DUMP`, rete, Hitachi) | Pagina della shell con la sezione generale + la sezione fornita dal modulo attivo |
| Sviluppo | Una pagina condivisa (password in `AccessoSviluppo`), con un ramo verso `DestinatariFiorenzaView` (A6) | Una pagina **per sito**, creata dal modulo, titolo `Sviluppo — <sito>`, chiusa e bloccata al cambio |
| Pagine già aperte (`CacheViste`) | Restano in memoria dopo il cambio di cantiere | Smaltite al cambio (§7.5) |

---

## 6. GitHub e dati sensibili

- **Tracciati:**
  - `PersonalAutomationTool/modules/database/train_software.db`, il seed incorporato nell'eseguibile: tabelle
    `flotte` e `renamer_config`. Controllato: nessun indirizzo email, nessun IP, nessun percorso `C:\Users\…`.
  - `destinatari_predefiniti.esempio.json`, un esempio.
  - Nessun altro DB o file di configurazione operativo.
- **Mancano regole generiche nel `.gitignore`** contro un file di dati copiato per sbaglio nel repository: `*.db`
  (eccetto il seed, con `!`), `*.db-wal`, `*.db-shm`, `*.dat`, `*.log`, `global_prefs.json`, `app_prefs.json`,
  `profilo_utente.json`, `network_config*`, e una cartella `sites/` fuori dal codice. Aggiunte nel Blocco 5 (§13).
- **Password di Sviluppo** (`AccessoSviluppo`, in chiaro nel codice). È documentata come blocco contro le modifiche
  accidentali, non come misura di sicurezza, e non protegge dati. Resta com'è, una copia per sito (Z10).

---

## 7. Architettura proposta

### 7.1 Progetti

```
iscot-autotool.sln
├─ PersonalAutomationTool/                     Host (WinExe). Nome dell'eseguibile invariato: l'aggiornamento
│  │                                           automatico continua a riconoscerlo.
│  ├─ App.xaml / App.xaml.cs                   Avvio, istanza unica, splash, chiusura
│  ├─ Composizione/SiteRegistry.cs             L'UNICO punto che conosce i due siti
│  └─ Resources/app_icon.ico
│     → riferimenti: Shell, Sites.ImcAvMilano, Sites.ImcFiorenza
│
├─ PersonalAutomationTool.Shell/               Libreria neutra (nessun dominio)
│  ├─ Siti/                                    ISiteModule, SiteDescriptor, SiteHost, SiteNavItem,
│  │                                           SiteHeaderInfo, SiteStatusBarItem, DestinazioneNotifica,
│  │                                           GestoreSiti (cambio a caldo), ContestoServizi (ex ContestoCantiere)
│  ├─ Finestra/                                MainWindow, ShellViewModel, SelettoreSito, RicercaRapida,
│  │                                           UpdateSplashWindow, OrologioCornice
│  ├─ Preferenze/                              GlobalPrefsStore (global_prefs.json), MigrazionePreferenze
│  ├─ Impostazioni/                            Pagina Impostazioni (parte generale)
│  ├─ Infrastruttura/                          EventBus (classe), Debouncer, SorveglianzaConFirma,
│  │                                           FileOperationRetry, LetturaFileCondivisa, NativeMethods,
│  │                                           SingleInstanceGuard, TrayIcon, CentroNotifiche, CrashReporter,
│  │                                           AutoUpdateService, FactoryResetService, RelayCommand,
│  │                                           ViewModelBase, CacheViste, MouseWheelScrollBehavior
│  ├─ Controlli/ e Convertitori/               Solo quelli neutri (ProgressOverlay, InverseBoolean…, …)
│  └─ Stili/                                   Tema.xaml, TemaScuro.xaml, FinestraApplicazione.xaml, GestoreTema
│     → nessun riferimento ai siti
│
├─ PersonalAutomationTool.Sites.ImcAvMilano/   Tutto il dominio di Milano
│  ├─ ImcAvMilanoSiteModule.cs                 Implementa ISiteModule
│  ├─ core/                                    Il dominio oggi in core/: RealtimeImc, LogDump, Hitachi,
│  │                                           FlotteCache, RenamerLog, Attivita, Eventi, Naming, Sorgenti,
│  │                                           ColoreFlottaConverter, PercorsiMilano, ServiziMilano
│  ├─ modules/                                 Le cartelle di oggi, invariate: cartelle, database (+ seed),
│  │                                           destinatari_mail, email, excel, home, impostazioni (sezione di
│  │                                           Milano), panoramica, passaggio_consegne, pdf, sviluppo, verifiche
│  └─ Assets/                                  logo del passaggio consegne
│     → riferimento: solo Shell
│
├─ PersonalAutomationTool.Sites.ImcFiorenza/   Il dominio di Fiorenza, da costruire piano piano
│  ├─ ImcFiorenzaSiteModule.cs
│  ├─ Dati/                                    DatabaseFiorenza (schema versionato), repository
│  ├─ Pagine/                                  Panoramica, Impostazioni (sezione di Fiorenza), Sviluppo
│  └─ Turni/                                   I due turni di Fiorenza
│     → riferimento: solo Shell
│
└─ PersonalAutomationTool.Tests/
   ├─ Shell/  Sites/ImcAvMilano/  Sites/ImcFiorenza/
   └─ Architettura/                            Test di confine (§7.9)
```

**Perché quattro progetti e non quattro cartelle.**
- Milano non può nominare un tipo di Fiorenza, e viceversa, perché non hanno un riferimento fra loro: l'errore è di
  compilazione, non di un test che qualcuno potrebbe saltare.
- La shell non può importare un sito perché non lo referenzia. Solo l'host lo fa, in `SiteRegistry`. È esattamente
  l'eccezione chiesta.
- La pubblicazione a file singolo impacchetta i quattro assembly in un solo `.exe`, come oggi.

**Namespace.** Sostituzione meccanica del prefisso:
- `PersonalAutomationTool.Modules.X` → `PersonalAutomationTool.Sites.ImcAvMilano.Modules.X`;
- il dominio di `PersonalAutomationTool.Core.X` → `PersonalAutomationTool.Sites.ImcAvMilano.Core.X`;
- la parte neutra di `PersonalAutomationTool.Core.X` → `PersonalAutomationTool.Shell.X`.

I file si spostano con `git mv`, così Git ne conserva la storia.

**Risorse.**
- `App.xaml` unisce gli stili della shell con `/PersonalAutomationTool.Shell;component/Stili/Tema.xaml`.
- Le `StaticResource` e `DynamicResource` delle pagine dei siti si risolvono sulle risorse dell'applicazione come
  oggi.
- Il seed e il logo restano `EmbeddedResource` dell'assembly di Milano, letti con `typeof(...).Assembly`.

### 7.2 Che cosa va dove

| Oggi | Shell | Milano |
|---|---|---|
| `core/` | `AutoUpdateService`, `CacheViste`, `CrashReporter` (testi neutri), `Debouncer`, `Eventi/EventBus`, `Eventi/SincronizzazioneCollezione`, `Eventi/UltimoVince`, `FactoryResetService`, `FileOperationRetry`, `GestoreTema`, `LetturaFileCondivisa`, `MouseWheelScrollBehavior`, `NativeMethods` (parte Win32), `Notifiche/`, `OrologioCornice`, `RelayCommand`, `SingleInstanceGuard`, `Sorgenti/SorveglianzaConFirma`, `TrayIcon`, `ViewModelBase`, `Controls/`, `Converters/` neutri, `Dialogs/RenamePreviewDialog` (generico), `Stili/`, `Cantieri/` tecnici (`ContestoCantiere`, `ServizioCantiere`, `EventiCantiere`, `CantiereManager`, `AppPrefsStore`, `SiteId`) | Tutto A2, `NativeMethods` (parte Outlook COM), `Converters/ColoreFlottaConverter`, `MigrazioneCantieri` (diventa la migrazione di Milano) |
| `main/` | `App` (host), `MainWindow`, `ShellViewModel`, `SelettoreCantiere`, `RicercaRapida`, `UpdateSplashWindow` | `ServiziCantieri.Milano` → `ServiziMilano` |
| `modules/` | — | Tutto tranne `fiorenza/` |
| `modules/fiorenza/` | — | → progetto Fiorenza |
| `core/Profilo/` | — | Una copia in Milano e una in Fiorenza (Q2) |

### 7.3 Contratto dei siti

Nomi in italiano come il resto del codice. Corrispondenza con il contratto del prompt: `activate` → `AttivaAsync`,
`deactivate` → `DisattivaAsync`, `dispose` → `DisposeAsync`, `getNavItems` → `VociNavigazione`, `getHeaderInfo` →
`Intestazione`, `getStatusBarItems` → `VociBarraStato`, `getBadgeCount` → `ContatoreBadge`, `hasUnsavedChanges` →
`ModificheNonSalvate`, `handleNotificationClick` → `GestisciClicNotifica`, `openDevWindow` → `CreaPaginaSviluppo`
(Z2).

```csharp
namespace PersonalAutomationTool.Shell.Siti;

/// Identità del sito: l'unica cosa che la shell sa di lui prima di attivarlo.
public sealed record SiteDescriptor(
    string Id,                 // "imc_av_milano": nome della sua cartella in sites\ e valore in global_prefs.json
    string Nome,               // "IMC AV Milano": ComboBox, titolo, prefisso delle notifiche
    string Sottotitolo,        // i turni, sotto il nome nella ComboBox
    IReadOnlyList<TurnoSito> Turni);

/// Quello che la shell mette a disposizione del sito attivo. Il sito non riceve la radice dei dati:
/// solo la propria cartella, già risolta.
public interface ISiteHost
{
    string CartellaSito { get; }                         // %LOCALAPPDATA%\iscot-autotool\sites\<Id>\
    Dispatcher Dispatcher { get; }
    void Notifica(string titolo, string testo, IconaNotifica icona, TonoNotifica tono,
                  DestinazioneNotifica? destinazione);   // la shell aggiunge "[Nome sito]"
    void ApriVoce(string chiaveVoce);                    // navigazione richiesta dal sito
    void StatoCambiato();                                // ricalcola intestazione, badge, barra di stato
}

public interface ISiteModule : IAsyncDisposable
{
    SiteDescriptor Descrittore { get; }

    /// Crea repository, Event Bus, CancellationTokenSource, watcher, timer, code e logger del sito.
    /// Mai eccezioni per "non configurato": in quel caso non avvia nulla.
    Task AttivaAsync(ISiteHost host, CancellationToken annullamento);

    /// Ferma e smaltisce tutto ciò che AttivaAsync ha creato; riporta gli statici del sito allo stato iniziale.
    Task DisattivaAsync();

    IReadOnlyList<SiteNavItem> VociNavigazione { get; }   // chiave, testo, icona, scorciatoia, badge, gruppo
    string VoceIniziale { get; }
    FrameworkElement CreaPagina(string chiaveVoce);
    SiteHeaderInfo Intestazione { get; }                  // titolo della finestra, sottotitolo, turno
    IReadOnlyList<SiteStatusBarItem> VociBarraStato { get; }
    int ContatoreBadge { get; }

    /// Null se non c'è niente da perdere; altrimenti che cosa si perderebbe, in una riga per il messaggio di conferma.
    string? ModificheNonSalvate();

    void GestisciClicNotifica(DestinazioneNotifica destinazione);
    FrameworkElement? CreaSezioneImpostazioni();
    FrameworkElement CreaPaginaSviluppo();                // titolo "Sviluppo — <Nome>", password propria
    IEnumerable<ElementoRicercabile> ElementiRicercabili(string testo);
}
```

```csharp
// PersonalAutomationTool (host), Composizione/SiteRegistry.cs: l'unico file che nomina i due siti.
internal static class SiteRegistry
{
    public const string Predefinito = "imc_av_milano";

    public static IReadOnlyList<Func<ISiteModule>> Fabbriche { get; } =
    [
        () => new ImcAvMilanoSiteModule(),
        () => new ImcFiorenzaSiteModule(),
    ];
}
```

Un modulo è un oggetto per attivazione: al cambio la shell smaltisce l'istanza uscente e ne crea una nuova. Nessuno
stato sopravvive in memoria fra due visite allo stesso sito, salvo ciò che il sito scrive nella propria cartella.

### 7.4 Preferenze globali

`%LOCALAPPDATA%\iscot-autotool\global_prefs.json`, scritto in modo atomico (temporaneo + `File.Replace`), come oggi
`app_prefs.json`:

```json
{ "SchemaVersion": 2, "ActiveSiteId": "imc_av_milano", "Tema": "chiaro" }
```

Ci vanno solo il sito attivo e preferenze della finestra. Al primo avvio vale `imc_av_milano`; poi l'ultima scelta.
Un `ActiveSiteId` sconosciuto (file modificato a mano, sito rimosso) vale `imc_av_milano`.

### 7.5 Cambio a caldo

`GestoreSiti.CambiaAsync(id)`, serializzato: un secondo cambio chiesto mentre il primo è in corso attende.

1. `ModificheNonSalvate()` del modulo uscente. Se c'è qualcosa, la shell chiede conferma; con «Annulla» il cambio
   non avviene e la bozza resta dov'è.
2. La pagina Sviluppo si chiude e si blocca. Le pagine del sito escono da `CacheViste` e vengono smaltite.
3. `DisattivaAsync()`: annulla il token, ferma i servizi in ordine inverso, chiude il bus del sito, svuota le cache.
   Poi `DisposeAsync()`.
4. `global_prefs.json` aggiornato.
5. Nuova istanza del modulo entrante e `AttivaAsync`. Fiorenza non configurata: nessun watcher, nessun timer, CPU a
   riposo.
6. La shell rilegge descrittore, voci, intestazione, badge e barra di stato. Aggiorna titolo della finestra,
   suggerimento dell'icona di notifica e ComboBox, poi apre `VoceIniziale`.

Se `AttivaAsync` fallisce, la shell mostra il sito con le sole Impostazioni e Sviluppo, registra l'errore e non torna
indietro da sola: l'utente vede che cosa non va e può cambiare di nuovo.

### 7.6 Disco

```
%LOCALAPPDATA%\iscot-autotool\
├─ global_prefs.json
├─ crash.log                          solo crash del processo (shell)
├─ archivio_pre_siti\<data>\          originali spostati dopo la copia verificata (§7.7), mai cancellati in automatico
└─ sites\
   ├─ imc_av_milano\
   │  ├─ database\train_software.db, emails.db (+ backup storici)
   │  ├─ destinatari.json, shortcuts.json, hitachi_paths.json, verifiche_paths.json, paths_config.json
   │  ├─ log_dump_path.json, network_config.dat (DPAPI), network_upload.log
   │  ├─ realtime_outlook.json, realtime_outlook.log
   │  ├─ profilo_utente.json
   │  ├─ logs\                        anomalie del sito
   │  ├─ temp\
   │  └─ .migrazione.json
   └─ imc_fiorenza\
      ├─ database\imc_fiorenza.db     schema: §7.8
      ├─ profilo_utente.json         copia di quello di oggi, poi indipendente
      ├─ logs\
      └─ temp\
```

Nessun sito conosce il percorso dell'altro: ognuno riceve `CartellaSito` dalla shell.

### 7.7 Migrazione dei file (Blocco 3)

Gira una volta, all'avvio, prima di attivare qualunque sito. È idempotente: rifatta dopo un'interruzione, riparte da
dove si era fermata. Realizzata nel Blocco 3 con le differenze elencate nel §11.

1. `app_prefs.json` + `tema.json` → `global_prefs.json`.
2. `profilo_utente.json` → `sites\imc_av_milano\` e, se Fiorenza non ne ha già uno, una copia in
   `sites\imc_fiorenza\`.
3. Database di Milano: copia con l'API di backup di SQLite (`SqliteConnection.BackupDatabase`), che include le
   pagine ancora nel `-wal`. Sul file copiato, `PRAGMA integrity_check` e confronto del numero di righe di ogni
   tabella con l'originale. Solo se tutto coincide la copia viene rinominata nel nome definitivo. I backup storici
   (`*_backup_*.db`) si copiano byte per byte con verifica SHA-256.
4. JSON già copiati nel Blocco 2: si verifica che la copia nel sito coincida (SHA-256).
5. `.migrazione.json` di Milano registra la versione dello schema delle cartelle (2).
6. Solo dopo che 2–5 sono riusciti, gli originali vanno in `archivio_pre_siti\<data>\`: spostati, mai cancellati.
7. Se un passo fallisce, gli originali restano dove sono. Milano parte con le Impostazioni che spiegano il problema e
   `crash.log` riporta il dettaglio. Nessun dato viene perso: l'originale si sposta solo dopo la verifica della copia.

### 7.8 Database di Fiorenza (Blocco 4)

- File proprio: `sites\imc_fiorenza\database\imc_fiorenza.db`. Creato vuoto alla prima attivazione, nessun seed,
  niente copiato da Milano.
- Versione dello schema in `PRAGMA user_version` e migrazioni numerate: aggiungere colonne man mano che si costruisce
  Fiorenza non richiede di ricreare il file.
- Schema iniziale, scelto in §9 (Q1): minimo e nuovo, senza le colonne pensate per i treni di Milano.

```sql
CREATE TABLE flotte (
  id          INTEGER PRIMARY KEY AUTOINCREMENT,
  nome        TEXT NOT NULL UNIQUE,
  descrizione TEXT
);
CREATE TABLE treni (
  id        INTEGER PRIMARY KEY AUTOINCREMENT,
  flotta_id INTEGER NOT NULL REFERENCES flotte(id),
  numero    TEXT NOT NULL,      -- testo: le sigle di Fiorenza possono contenere lettere
  note      TEXT,
  UNIQUE (flotta_id, numero)
);
CREATE TABLE indirizzi_email (  -- la rubrica di Fiorenza, vuota
  id        INTEGER PRIMARY KEY AUTOINCREMENT,
  nome      TEXT,
  email     TEXT,
  categoria TEXT
);
PRAGMA user_version = 1;
```

- `PRAGMA foreign_keys = ON` a ogni connessione: un treno non può puntare a una flotta che non esiste.

### 7.9 Guardie (Blocco 5)

Realizzate nel Blocco 5 con le differenze elencate nel §13.

- Compilatore: i riferimenti fra progetti (§7.1).
- Test in `Tests/Architettura/`:
  - **Progetti.** I `.csproj` dei siti referenziano solo `Shell`; `Shell` non referenzia nessun sito.
  - **Codice.** Nei sorgenti di Milano nessun `Sites.ImcFiorenza`, nessun `imc_fiorenza`, nessun `IMC Fiorenza`; lo
    stesso a parti invertite. Nella shell nessun termine di dominio: `ETR`, `1000 IF`, `Scadenze Francesi`,
    `REALTIME`, `LOG & DUMP`, `flotte`, `SELECT`/`INSERT`, regex ferroviarie. Ammessi solo i nomi dei file della shell
    in un elenco esplicito.
  - **Assembly.** Riflessione: nessun tipo dell'assembly di Milano referenzia l'assembly di Fiorenza, e viceversa.
  - **Ciclo di vita.** Dopo `DisattivaAsync`, nessun watcher o timer vivo; dopo Milano → Fiorenza, CPU a riposo
    (nessun servizio di Fiorenza attivo da non configurata).
- `.gitignore`: regole del §6.
- `ARCHITECTURE_SITES.md`: guida stabile («dove va un file nuovo», contratto, guardie).

### 7.10 Piano dei blocchi

| Blocco | Contenuto | Verifica |
|---|---|---|
| 2 | Progetto `Shell` con il contratto, `GestoreSiti`, `global_prefs.json` e la sua migrazione, ComboBox sui descrittori, `SiteRegistry` nell'host. `MainWindow` generata dal modulo attivo. Milano e Fiorenza ancora nel progetto host, dietro due `ISiteModule`. | Suite verde; avvio a schermo su entrambi i siti |
| 3 | Progetto `Sites.ImcAvMilano`: `git mv` di `modules/` e del dominio di `core/`, namespace, Event Bus del sito, servizi spostati da `App` al modulo, statici azzerati in `DisattivaAsync`, migrazione dei database (§7.7) | Suite verde; migrazione provata su una copia della cartella dati; nessuna riga persa |
| 4 | Progetto `Sites.ImcFiorenza`: modulo, database proprio, Panoramica, Impostazioni, Sviluppo | Suite verde; Fiorenza da non configurata con CPU a riposo |
| 5 | Sviluppo per sito, test di architettura, test del cambio a caldo, `.gitignore`, `ARCHITECTURE_SITES.md` | Suite verde; prova a schermo del cambio con Sviluppo aperto e con una bozza non salvata |

Un commit per blocco, sul ramo `feature/cantieri` (PR #1). Ogni blocco lascia l'app funzionante.

**Rischi principali.**
- Blocco 3: migliaia di righe toccate dal cambio di namespace. Mitigazione: sostituzione meccanica del prefisso,
  build e suite intera dopo ogni passo, nessuna modifica di logica nello stesso commit.
- XAML: `x:Class`, `xmlns:local` e le risorse con il nome dell'assembly vanno aggiornati insieme. Ogni pagina viene
  aperta da un test WPF esistente o nuovo.

---

## 8. Decisioni prese in questo blocco

- **Z1. Quattro progetti** (§7.1).
- **Z2. Sviluppo resta una pagina**, non torna finestra: lo è dallo Sprint 59, per scelta. `openDevWindow` diventa
  `CreaPaginaSviluppo`. Titolo `Sviluppo — <sito>` nell'intestazione della pagina e nel titolo della finestra
  finché è aperta. Il cambio di sito la chiude e la blocca.
- **Z3. Il tema** va in `global_prefs.json`: è una preferenza della finestra.
- **Z4. `crash.log` resta in radice** solo per i crash del processo, che possono avvenire prima che un sito sia
  attivo. Le anomalie di un sito vanno in `sites\<id>\logs\`.
- **Z5. Il seed `train_software.db` resta nel repository.** Sono i dati di prodotto con cui l'eseguibile crea e
  allinea la tabella `flotte`, non il database operativo. Controllato: nessun dato personale.
- **Z6. Statici solo dentro il proprio assembly**, azzerati da `DisattivaAsync` e verificati da un test (§2).
- **Z7. «Reset a fabbrica» resta della shell**: sposta tutta la cartella dati, tutti e due i siti, come oggi.
- **Z8. La rubrica SharePoint e i destinatari predefiniti sono solo di Milano.** Fiorenza ha la propria rubrica,
  vuota. *Superata il 22/12/2026: anche Fiorenza legge treni e rubrica da SharePoint, con file, codice e copie locali suoi
  (`ARCHITECTURE_SITES.md` §8-bis). I destinatari per azione restano solo di Milano.*
- **Z9. Nessuna pagina sopravvive al cambio di sito** (§7.5). Tornare su Milano ricarica le pagine dai file.
- **Z10. La password di Sviluppo** resta un blocco contro le modifiche accidentali, una copia per sito.

## 9. Decisioni del committente (18/12/2026)

- **Q1. Schema del database di Fiorenza: minimo e nuovo** (§7.8). Tabelle `flotte`, `treni` e `indirizzi_email`,
  versione in `PRAGMA user_version`. Scartate la forma di Milano (`tipo`, `treno`, `loco`, `software`) e il file con
  la sola rubrica.
- **Q2. Profilo utente: uno per sito, copiato una volta.** Supera D7 di `DESIGN_CANTIERI.md`. Alla migrazione il
  profilo di oggi va a Milano e una copia a Fiorenza; da lì sono due file indipendenti. Il codice del profilo esiste
  in due copie, una per sito.

## 10. Blocco 2 realizzato

Shell neutra, contratto dei siti, `global_prefs.json`, ComboBox costruita dall'elenco dei siti, finestra generata dal sito
attivo. Milano e Fiorenza stanno ancora nel progetto host (come previsto dal §7.10), ma ciascuno dietro il proprio
`ISiteModule`, in due cartelle che non si importano a vicenda.

**Progetto `PersonalAutomationTool.Shell`** (libreria WPF, nessun riferimento all'host):
- `Siti/`: `ISiteModule`, `ISiteHost` (con `HostSpento`), `SiteDescriptor`, `SiteId`, `TurnoSito`, `VoceNavigazione`,
  `ContestoServizi`/`ServizioSito` e `GestoreSiti`;
- `Finestra/`: `MainWindow`, `ShellViewModel`, `SelettoreSito`, `HostDiSito`, `ImpostazioniView` (solo profilo, reset a
  fabbrica, uscita e la sezione del sito), `RicercaRapida`, `OrologioCornice`, `UpdateSplashWindow`;
- `Preferenze/GlobalPrefsStore`: `global_prefs.json` con `SchemaVersion`, `ActiveSiteId` e `Tema`, scritto in modo
  atomico; `ImportaPreferenzeStoriche` ricava una sola volta sito e tema da `app_prefs.json` e `tema.json`;
- `Notifiche/CentroNotifiche`: prefisso `[Nome sito]` dal descrittore, clic instradato al modulo del sito;
- `Infrastruttura/`, `Stili/`, `Controlli/`, `Convertitori/`: helper tecnici, tema, mutex, icona di sistema,
  `crash.log`. `CrashReporter.AggiungiContesto` lascia a un sito le sue righe: Milano vi mette la cartella LOG & DUMP
  finché è attivo.

**Host.**
- `Composizione/SiteRegistry.cs`: l'unico punto che conosce i due siti. Crea un modulo nuovo a ogni attivazione.
- `siti/imc_av_milano/`:
  - `ImcAvMilanoSiteModule`, `CorniceMilano` e `ImpostazioniMilanoView` (le schede di Milano);
  - `ServiziMilano`: i 7 servizi in background, compresi la sorveglianza dei database e `FlotteCache`, tolti da `App`;
  - `NotificheMilano`, `ProfiloMilano`, `SitoImcAvMilano` (descrittore e `OperazioniMilano`).
- `siti/imc_fiorenza/`: modulo senza servizi, Panoramica con i due turni, profilo in `sites\imc_fiorenza\`, Sviluppo con
  la propria password.
- Eliminati: `CantiereManager`, `AppPrefsStore`, `DefinizioneCantiere`/`CatalogoCantieri`, `EventiCantiere` con la
  barriera `IEventoDiCantiere` nel bus, `main/ServiziCantieri.cs`. Gli eventi del bus di Milano non hanno più bisogno di
  un `SiteId`: i loro produttori esistono solo mentre Milano è attivo.

**Cambio a caldo** (`GestoreSiti.CambiaAsync`), nell'ordine del §7.5:
1. rifiuto se c'è `OperazioneInCorso`;
2. conferma se ci sono `ModificheNonSalvate()`;
3. `DisattivaAsync` e `DisposeAsync` del vecchio modulo (un modulo creato e non preso viene comunque smaltito);
4. `global_prefs.json` (se non si salva, il cambio vale lo stesso e l'utente viene avvisato);
5. `AttivaAsync` del nuovo;
6. la finestra si ricostruisce: barra laterale, titolo, pagine, sezione di Impostazioni, Sviluppo.

Durante il cambio la pagina vecchia è disattivata. All'uscita dall'applicazione il sito attivo si ferma entro 3 s.

**Ancora condiviso, per il Blocco 3:**
- `DatabaseSeedSyncService` e `DatiCondivisiSharePoint` partono ancora in `App.AvviaAsync` per qualunque sito;
- il codice di Milano sta ancora in `modules/` e `core/` dell'host;
- i database stanno ancora in `modules\database\`;
- gli statici di Milano non vengono ancora azzerati in `DisattivaAsync` (Z6).

**Verifica.** Suite da 1666 a 1662 test, tutti verdi (tolti i test di `CantiereManager` e della barriera, aggiunti quelli
di shell, contratto, `global_prefs.json`, cambio a caldo con siti finti e con la finestra vera). Build a 0 warning di
codice.

Provato a schermo:
- Milano → Fiorenza dalla ricerca rapida, Fiorenza → Milano dalla ComboBox;
- Impostazioni e Sviluppo di Fiorenza senza nulla di Milano;
- notifica con prefisso;
- uscita pulita, `global_prefs.json` con le sole chiavi previste, `crash.log` senza errori.

---

## 11. Blocco 3 realizzato

Milano è un progetto a sé, con i suoi file e i suoi database in `sites\imc_av_milano\`. La migrazione della cartella
dati gira all'avvio ed è verificata.

**Progetto `PersonalAutomationTool.Sites.ImcAvMilano`** (libreria WPF, 115 file `.cs`):
- `git mv` di `modules/`, del dominio di `core/` e di `siti/imc_av_milano/`. Namespace
  `PersonalAutomationTool.Sites.ImcAvMilano.*`, con una sostituzione meccanica del prefisso (517 in 229 file) e nessuna
  modifica di logica nello stesso passo;
- pacchetti, seed incorporati (`Seed.train_software.db`) e risorse di Milano stanno nel suo `.csproj`. L'host tiene
  solo MaterialDesign e SQLite, che servono ad `App`;
- l'host nomina Milano in due file soltanto: `Composizione/SiteRegistry.cs` e `Composizione/MigrazioneSiti.cs`. Milano
  non nomina Fiorenza.

**Percorsi.**
- `AppPaths` è eliminato.
- La radice e le cartelle di sistema sono della shell (`CartellaDati`).
- I file di Milano passano da `PercorsiMilano`: `Cartella`, `DataFile`, `DatabaseFile`, `TempFile`. Accettano solo nomi
  semplici.
- Anche le cartelle temporanee sono di Milano: `sites\imc_av_milano\temp\` con `realtime`, `condivisi` e
  `passaggio_consegne`.
- Le vecchie `%TEMP%\iscot-autotool-realtime` e `%TEMP%\iscot-autotool-condivisi` non si usano più; nessuno le
  cancella.

**Avvio.**
- `App` fa solo: cartella dati, `global_prefs.json`, SQLite nativo, `MigrazioneSiti`, aggiornamento automatico.
- Seed dei database (`DatabaseSeedSyncService.PreparaDatabase`), cartella LOG & DUMP e rubrica SharePoint partono in
  `ImcAvMilanoSiteModule.AttivaAsync`, quindi solo con Milano. Il seed non scrive mai sopra un file esistente.

**Statici (Z6).**
- `StatoMilano.Azzera()` gira alla fine di `DisattivaAsync`:
  - bus e registro attività nuovi; il vecchio bus è chiuso (`EventBus.Chiudi`) e scarta le pubblicazioni tardive;
  - profilo, percorsi LOG & DUMP, stato del realtime e dei percorsi Hitachi, Verifiche a `null`;
  - le cache di destinatari, flotte, scorciatoie e percorsi svuotate.
- I test che sostituivano il bus di `AppWatcher` usano `AppWatcher.BusSostitutivo`, così non trattengono un bus vecchio.

**Migrazione.**
- Il flusso:
  1. `Composizione/MigrazioneSiti` chiama `MigrazioneMilano` (nel progetto di Milano) e `MigrazioneFiorenza` (profilo
     copiato se manca);
  2. se riescono entrambe, sposta gli originali in `archivio_pre_siti\<aaaa-MM-gg_hh-mm-ss>\`, con lo stesso percorso
     relativo;
  3. le cartelle rimaste vuote si tolgono.
- File: copia temporanea, SHA-256, rinomina senza sovrascrivere, 3 tentativi.
- Database:
  - copia con `BackupDatabase`, che include le pagine nel `-wal`;
  - verifica sulla copia di `integrity_check`, delle stesse tabelle e delle righe di ogni tabella;
  - poi rinomina in `database\`.
- I backup storici e gli altri file di `modules\database\` si copiano byte per byte.
- `.migrazione.json` versione 2 elenca ogni file con il suo esito. La versione 1 del Blocco 2 fa ripartire la migrazione.

Differenze dal §7.7:
- un JSON già copiato nel sito dal Blocco 2 non si confronta con l'originale. Vale la copia del sito, che Milano può
  aver aggiornato nel frattempo (succede con `realtime_outlook.log`), e l'originale va in archivio;
- se una copia non riesce, non si ferma Milano:
  - per quella sessione usa l'originale nella radice (`PercorsiMilano.FileRimastiInRadice`);
  - all'attivazione avvisa con «Dati di Milano non ancora spostati»;
  - al prossimo avvio riprova; il dettaglio è in `crash.log`;
- un file che manca nella radice si cerca anche nella cartella della 2.0.0 (`%APPDATA%\PersonalAutomationTool`) e accanto
  all'eseguibile, come faceva `AppPaths`. Queste origini si copiano ma non si archiviano;
- in archivio vanno anche:
  - `temp\` della radice;
  - i `-wal`/`-shm` dei database;
  - `app_prefs.json` e `tema.json`, ma questi due solo se `global_prefs.json` esiste.

**Verifica.**
- Suite da 1662 a 1663 test, verde due volte di fila. Tolti i test di `AppPaths` e della migrazione dei cantieri; aggiunti
  `MigrazioneMilanoTests`, `MigrazioneSitiTests`, `PercorsiMilanoTests`, `StatoMilanoTests` e i test del seed. Build a 0
  warning di codice.
- Migrazione provata su due copie della cartella dati del PC di sviluppo. Per ogni tabella, righe prima = nel sito = in
  archivio:
  - `train_software.db` 4 tabelle, 279 righe;
  - `emails.db` 23 righe;
  - i tre backup storici identici byte per byte;
  - nella radice restano solo `crash.log`, `global_prefs.json`, `sites\` e `archivio_pre_siti\`.
- A schermo:
  - Milano si avvia dalle cartelle nuove: Panoramica, Verifiche, tabulato REALTIME;
  - Milano → Fiorenza → Milano dalla ComboBox, con servizi spenti e riaccesi;
  - `crash.log` senza righe nuove.
- La prova a schermo è partita da un ambiente con `%LOCALAPPDATA%` virtualizzato. La migrazione ha lavorato su quella
  copia; la cartella dati vera migra al primo avvio normale.

**Ancora condiviso, per il Blocco 4:**
- Fiorenza sta ancora nell'host (`siti/imc_fiorenza/`, con `MigrazioneFiorenza`);
- Fiorenza non ha ancora un database.

---

## 12. Blocco 4 realizzato

Fiorenza è un progetto a sé, con il suo database. I due siti adesso sono due assembly che referenziano solo la shell.

**Progetto `PersonalAutomationTool.Sites.ImcFiorenza`** (libreria WPF):
- `git mv` da `siti/imc_fiorenza/` dell'host, che non ha più la cartella `siti/`. Namespace
  `PersonalAutomationTool.Sites.ImcFiorenza`, con `.Dati`, `.Pagine` e `.Turni` per le cartelle del §7.1;
- in radice il modulo, il descrittore, `ProfiloFiorenza` e `MigrazioneFiorenza`;
- `Dati/DatabaseFiorenza`, `Pagine/` (Panoramica, sezione delle Impostazioni, Sviluppo), `Turni/TurniFiorenza` (i due
  turni, letti dal descrittore);
- pacchetti: soltanto `Microsoft.Data.Sqlite` e il motore SQLite;
- l'host nomina Fiorenza solo in `SiteRegistry` e `MigrazioneSiti`, come Milano. Milano non nomina Fiorenza e
  viceversa: non hanno un riferimento fra loro.

**Database** (§7.8, decisione Q1):
- `sites\imc_fiorenza\database\imc_fiorenza.db`, creato alla prima attivazione di Fiorenza. Nessun seed, niente da
  Milano. Lo schema è quello del §7.8, colonna per colonna.
- `DatabaseFiorenza.Schema` elenca i passi numerati (`PassoSchema`), la versione sta in `PRAGMA user_version`.
  `Prepara`:
  - prende il blocco in scrittura (`BEGIN IMMEDIATE`) e rilegge la versione, così due preparazioni insieme non
    applicano due volte lo stesso passo;
  - applica i passi mancanti nella stessa transazione che aggiorna la versione: se un passo fallisce, il file resta
    com'era;
  - rifiuta una sequenza di versioni con buchi.
- Un file a una versione più recente dell'app, o che non è un database, non si tocca e non si ricrea.
- Connessioni senza pool e con `ForeignKeys`: un treno non può puntare a una flotta che non esiste. Fra un'operazione e
  l'altra nessun handle resta aperto sul file, quindi lasciando Fiorenza non c'è niente da rilasciare.

**Impostazioni.**
- La sezione «Database di IMC Fiorenza» mostra lo stato («Pronto» / «Non disponibile»), il file, la versione con le righe
  di ogni tabella e il pulsante «Apri la cartella».
- Se il database non è disponibile, Fiorenza parte lo stesso:
  - la sezione dice perché;
  - il pallino accanto a Impostazioni si accende;
  - il dettaglio va in `crash.log`.
- Il testo del reset a fabbrica non cambia: un test lo vuole uguale a quello di sempre.

**Pacchetti.** `SQLitePCLRaw.bundle_e_sqlite3` 3.0.3 è fissato anche nei due progetti dei siti, come nell'eseguibile.
Da soli si portavano dietro la 2.1.11, che ha una vulnerabilità nota di gravità alta (NU1903). Questo vale anche per
Milano dal Blocco 3. La build ora ha solo i NU1902/NU1903 di `System.Security.Cryptography.Pkcs` nel progetto di test, già
presenti prima.

**Verifica.**
- Suite da 1663 a 1686 test, verde più volte di fila:
  - `DatabaseFiorenzaTests`: schema, vincoli, aggiornamento 1 → 2, passo che fallisce, versione più recente, file non
    SQLite, nessun handle, preparazioni contemporanee;
  - `ImpostazioniFiorenzaTests`;
  - tre test nuovi del modulo.
- Due prove instabili trovate con la suite intera:
  - `DatabaseSeedSyncServiceTests` registra di proposito un'anomalia ma non stava nella collezione del log degli errori.
    Ora ci sta, e il test del modulo non pretende più un log vuoto;
  - `DebouncerTests.UnaRafficaDiSegnaliProduceUnaSolaEsecuzione` aspettava un tempo fisso dopo la raffica, e sotto carico
    il timer arrivava dopo. Ora aspetta la prima esecuzione (fino a 10 s), poi controlla che non ne arrivi una seconda.
- A schermo:
  - con Fiorenza attiva la sezione mostra il database pronto, alla versione 1 e vuoto;
  - CPU del processo a 0 ms in 20 s;
  - il file del database apribile in esclusiva da fuori;
  - «Sviluppo — IMC Fiorenza»;
  - ritorno su Milano;
  - `crash.log` invariato.

**Per il Blocco 5**, oltre a quanto previsto dal §7.10:
- `logs\` per sito (Z4) non c'è ancora: le anomalie di tutti e due i siti vanno ancora nel `crash.log` della radice;
- `.gitignore` del repository: aggiungere `.claude/settings.local.json` e `.claude/worktrees/`, oggi ignorati solo dalla
  configurazione locale di chi sviluppa.

---

## 13. Blocco 5 realizzato

Ultimo blocco: log per sito, Sviluppo per sito, guardie, `.gitignore` e guida. Con questo blocco l'isolamento del §7 è
completo.

**Log per sito (Z4).**
- `Shell/Infrastruttura/RegistroAnomalie`:
  - un registro per sito, creato dal sito sulla propria cartella: `sites\<id>\logs\anomalie.log`;
  - stesso formato di `crash.log`, rotazione in `anomalie.old.log` oltre 1 MB;
  - la cartella `logs` nasce con la prima voce. Se il file non è scrivibile, la voce va in `crash.log` con il percorso
    che non ha funzionato.
- **Milano**: `AnomalieMilano`, uno statico del suo assembly.
  - Si accende per primo in `AttivaAsync` e si spegne per ultimo in `StatoMilano.Azzera`.
  - Fuori da un'attivazione scrive in `crash.log`: un lavoro finito dopo il cambio di sito non scrive nella cartella
    di un sito che non è più attivo.
  - Le 38 chiamate di Milano passano da lì, compresa la traccia `DIAGNOSTICA` del Report Interventi. Restano su
    `CrashReporter` la migrazione all'avvio, che gira prima che un sito sia attivo, e l'errore a video di
    `AppConfig`.
- **Fiorenza**: un registro per attivazione. Il testo d'errore del database ora indica il file in cui è finito il
  dettaglio, invece di «crash.log».
- `ContestoServizi` accetta il registro del sito: un servizio che non parte o non si ferma finisce nel log del sito.
- In `crash.log` restano i crash del processo, le anomalie della shell e la migrazione. Anche il codice della shell
  usato da un sito (es. `CacheViste`, `EventBus`) scrive ancora lì: è codice neutro, e non sa per quale sito lavora.

**Sviluppo per sito (Z2, §7.5).**
- Mentre Sviluppo è a video, il titolo della finestra è `Personal Automation Tool — Sviluppo — <sito>`
  (`ShellViewModel.TitoloFinestra`).
- Al cambio di sito `GestoreSiti` blocca Sviluppo del sito lasciato prima di `DisattivaAsync`. Prima lo faceva solo
  il modulo, se se ne ricordava.
- Le due password sono già copie separate (Z10).

**La shell senza dominio.**
- Gli otto colori `BrushFlotta…` del tema della shell diventano `ColoriFlotte` di Milano: pennelli congelati, uguali
  nei due temi come prima.
- Dai commenti della shell spariscono gli esempi di Milano (`train_software.db`, «tabella flotte», `imc_av_milano`,
  Report Interventi, treni e loco nella ricerca).
- Milano non nomina più Fiorenza, nemmeno nei commenti.

**Guardie** (`Tests/Architettura/ArchitetturaSitiTests.cs`, §7.9):
- **Progetti**: i siti referenziano solo la shell, la shell nessun progetto, l'eseguibile shell e siti.
- **Assembly**: nei metadati compilati nessun sito riferisce l'altro o l'eseguibile, e la shell nessuno dei tre. Ogni
  sito del registro vive nel suo assembly.
- **Codice**: i termini vietati per Milano, Fiorenza, shell ed eseguibile. Messa alla prova con un termine piantato in
  un file di Milano e in uno della shell: tutte e due le guardie scattano.
- **Ciclo di vita**: Fiorenza non ha campi statici modificabili, né watcher o timer. *(Dal 22/12/2026 watcher e timer sono
  ammessi solo nella sua `SincronizzazioneSharePoint`.)*

**Differenze dal §7.9.**
- **Il nome a video «IMC AV Milano» resta ammesso in Fiorenza.** Le sue pagine spiegano all'utente che cosa è separato
  («Separato da IMC AV Milano», il profilo, la rubrica). La guardia vieta i riferimenti tecnici: namespace, tipi,
  cartella e file di Milano. Milano invece non nomina Fiorenza in nessuna forma.
- **Nessun elenco di file ammessi nella shell**: tolti gli esempi dai commenti, non serve nessuna eccezione.
- **Ciclo di vita**: nessun test nuovo per Milano, perché i servizi sospesi senza watcher e gli statici azzerati sono
  già coperti da `ServiziMilanoTests` e `StatoMilanoTests`. La CPU a riposo con Fiorenza si misura a schermo, non nella
  suite: con i test in parallelo la misura non sarebbe affidabile.

**Altri test nuovi.**
- `MainWindowSitiTests.CambioConBozzaESviluppoSbloccato_NoTieneTutto_SiChiudeEBlocca`:
  - con «No» non cambia nulla, né la bozza né Sviluppo;
  - con «Sì» Sviluppo si blocca e si chiude e Fiorenza parte bloccato;
  - tornando indietro c'è un modulo nuovo, senza bozza.
- `RegistroAnomalieTests`, `AnomalieMilanoTests`, il servizio che non parte in `ContestoServiziTests`, il registro
  spento in `StatoMilanoTests`, il titolo della finestra con Sviluppo.

**`.gitignore`** (§6), in aggiunta alle regole che c'erano:
- `*.db`, `*.db-journal`, `*.sqlite`, `*.sqlite3`, con l'eccezione del seed di Milano;
- `global_prefs*.json`, `/sites/`, `archivio_pre_siti/`;
- `destinatari.json`, `shortcuts.json`, `hitachi_paths*.json`, `verifiche_paths*.json`, `paths_config*.json`;
- `.claude/settings.local.json` e `.claude/worktrees/`.

Nessun file tracciato risulta ignorato, e il seed resta tracciato.

**`ARCHITECTURE_SITES.md`**: la regola, i progetti, «dove va un file nuovo», il contratto, il cambio a caldo, il
disco con i log, gli statici, i database, come aggiungere un sito, le guardie e le regole del repository pubblico.

**Verifica.**
- Suite da 1686 a 1713 test, verde più volte di fila. Build a 0 warning di codice.
- A schermo, con Sviluppo di IMC AV Milano sbloccato e una cella di DATABASE modificata e non salvata:
  - titolo «Personal Automation Tool — Sviluppo — IMC AV Milano»;
  - scegliendo IMC Fiorenza arriva la conferma, che nomina «modifiche non salvate in Sviluppo › Database»;
  - con «No» si resta su Milano, con la cella modificata e Sviluppo ancora sbloccato;
  - con «Sì» si apre la Panoramica di Fiorenza, e la sua pagina Sviluppo è protetta;
  - tornando su Milano, Sviluppo è di nuovo protetto e la cella ha il valore di prima.
- Con Fiorenza attiva: CPU del processo a 16 ms in 20 s; `emails.db`, `train_software.db` e `imc_fiorenza.db` apribili in
  esclusiva da fuori.
- I colori delle flotte in Verifiche sono quelli di prima.
- `crash.log` invariato e nessuna cartella `logs` creata: durante la prova non ci sono state anomalie. La scrittura nel
  log del sito è coperta dai test, non dalla prova a schermo.
