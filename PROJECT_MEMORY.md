# PROJECT_MEMORY.md — Personal Automation Tool (iscot-autotool)

> **Scopo di questo file.** Documento di passaggio di consegne verso qualsiasi sessione futura (umana o AI).
> Contiene tutto ciò che serve per lavorare sul progetto senza doverlo ri-esplorare da zero: architettura,
> vincoli, invarianti da non rompere e stato del lavoro svolto.
>
> **Ultimo aggiornamento:** 14 settembre 2026 — Sprint 29 (§6.1-tricies-semel): ⚠️⚠️ **emergenza
> post-distribuzione della 2.0.0**, corretta nella **2.0.1** (pubblicata in `Release_Dist`, **non ancora
> rilasciata su GitHub**). Causa radice: `StartupUri` in `App.xaml` + `async void OnStartup` → con
> l'eseguibile dal nome reale WPF costruiva `MainWindow` al primo `await` del controllo aggiornamenti,
> **prima** di `AppConfig.Initialize()`: watcher di LOG & DUMP mai avviato (niente auto-refresh), HOME
> vuota, `Application.MainWindow` nulla (pulsanti treno di EMAIL inerti), percorsi relativi accanto
> all'exe. Lo smoke test dello Sprint 28 non poteva vederlo perché **rinominava** l'eseguibile. Aggiunti
> `Core.CrashReporter` (tre intercettori globali, log in `%LOCALAPPDATA%\iscot-autotool\crash.log` — **la
> prima cosa da chiedere dopo un crash**) e `Core.Debouncer`; cartella dati spostata in
> `%LOCALAPPDATA%\iscot-autotool` con migrazione automatica e non distruttiva dalla 2.0.0. 573/573 test,
> 0 warning, verificato prima/dopo sul pacchetto pubblicato pilotando la UI con UI Automation.
> Precede questo lo **Sprint 28** (§6.1-tricies): **release di produzione
> 2.0.0**. `dotnet clean` + `dotnet test` (538/538) + `dotnet publish -r win-x64 -o ./Release_Dist` →
> un unico `PersonalAutomationTool.exe` da **81,2 MB**, `FileVersion 2.0.0.0`, icona verificata
> riestraendola dal binario. Il `.csproj` non è stato toccato (era già completo dallo Sprint 16); il
> `.pdb` prodotto accanto all'exe **va rimosso prima della consegna**, e `Release_Dist/` è stata
> aggiunta al `.gitignore` perché `[Rr]elease/` non la copriva. ⚠️ **`<Version>` nel `.csproj` e il tag
> Git della release devono coincidere** (oggi `2.0.0` → tag `v2.0.0`, con l'`.exe` allegato come
> asset): se divergono, l'auto-update di §6.1-vicies-septies o reinstalla in loop o non si accorge mai
> della nuova versione. Pacchetto **eseguito**, non solo compilato: con la cartella dati azzerata
> l'`.exe` si avvia e seeda `train_software.db` con le 278 righe e i 54 `ETR1001FH` di §6.1-vicies-novies.
> Trucco utile: **rinominare l'eseguibile disattiva l'auto-update** (controlla il proprio nome file),
> quindi è il modo pulito per provare un pacchetto di release in locale — ⚠️ **ma salta il percorso di
> avvio asincrono**, ed è così che il difetto della 2.0.0 è sfuggito: lo smoke test finale va rifatto
> anche con il nome file reale (§6.1-tricies-semel).
> Precede questo lo **Sprint 27** (§6.1-vicies-novies) ⚠️⚠️ **da leggere prima
> di fidarsi di qualunque controllo su `%APPDATA%\PersonalAutomationTool` fatto dal terminale di
> Claude**: l'app Claude Desktop è un pacchetto Windows (MSIX), e Windows può virtualizzare
> silenziosamente `%APPDATA%` per i processi lanciati da dentro questa sessione, reindirizzandoli a una
> copia privata sotto `AppData\Local\Packages\Claude_...\LocalCache\Roaming\...` **senza cambiare il
> percorso mostrato a video**. In questa sessione ha fatto perdere tempo a un'intera indagine: un
> confronto byte-per-byte fra il seed del repository e `%APPDATA%` risultava sempre identico, dando
> l'impressione che 52 rotabili ETR1001FH aggiunti dal committente fossero andati persi — non lo
> erano, esistevano nel file vero, invisibile solo da dentro questa sessione. **Verificato SEMPRE
> chiedendo al committente di eseguire lo stesso comando dalla propria PowerShell**, non deducendolo da
> un controllo di Claude, per quanto incrociato con altri controlli fatti allo stesso modo (anche
> quelli finiscono nello stesso ambiente virtualizzato). Il repository sotto `Documents\GitHub\...` non
> ha mostrato lo stesso problema in questa sessione (build/test/git coerenti per tutta la durata), ma
> non darlo per scontato in futuro. Aggiornato il seed `train_software.db` con i dati reali (228→278
> righe in `flotte`, 54 `ETR1001FH`) e svuotata `renamer_log` (cronologia reale ma specifica di quella
> macchina, non adatta come stato iniziale di un'altra installazione). Nello stesso sprint, corretto
> anche un bug reale e indipendente in `DatabaseView.xaml.cs` — §6.1-vicies-octies, sotto.
> Precede questo lo **Sprint 26** (§6.1-vicies-octies): bug segnalato dal
> committente, **"Nuova Riga" nella schermata DATABASE perdeva in silenzio le modifiche non salvate**.
> Aggiungere un rotabile, compilarne i campi e cliccare di nuovo "Nuova Riga" (o cambiare
> tabella/database) prima di "Salva Modifiche" cancellava senza avviso i dati appena digitati — una
> ventina di ETR1001FH aggiunti dal committente sono andati persi così, **non recuperabili** (nessun
> log delle righe mai salvate). Prova non da un confronto di contenuto ma **forense**: il contatore
> `sqlite_sequence` di `flotte` era a 480 con solo 228 righe realmente presenti. Corretto estraendo la
> logica di salvataggio in `DatabaseView.SalvaModifichePendenti()`, richiamata prima di ogni azione
> che ricarica la griglia (nuova riga, elimina riga, cambio tabella, cambio database) — "Ricarica Dati"
> resta l'unico punto che scarta le modifiche, perché è l'unico il cui scopo è proprio quello.
> Precede questo lo **Sprint 25** (§6.1-vicies-septies): **auto-update
> zero-click all'avvio**. All'apertura, l'app confronta da sola la propria versione (`<Version>` nel
> `.csproj`, ora obbligatoria da allineare a ogni release) con l'ultima release su
> `github.com/baz-baz-baz/iscot-autotool`; se più recente la scarica e si sostituisce da sola tramite
> uno script `.cmd` di hot-swap lanciato appena prima di uscire, senza alcuna conferma dell'utente e
> senza mai bloccare l'avvio se la rete manca. Nessuna interazione con il pattern istanza singola di
> §6.1-vicies-bis: il `Mutex` viene rilasciato esplicitamente da `App.xaml.cs` prima di terminare, così
> il binario riavviato dallo script lo trova libero. **Non verificato in questo ambiente** il flusso
> end-to-end con una release GitHub reale — vedi il riquadro finale di §6.1-vicies-septies.
> Prima di questo, sessione di audit e ottimizzazione per hardware Windows datato,
> secondo giro con le modifiche a comportamento visibile approvate dal committente (§4-bis), terzo giro
> con l'avvio dello Sprint 1 della roadmap strategica (§6.1: `LogDumpFolderName`, primo progetto di test,
> prima estrazione di percorsi hardcoded), quarto giro con lo **Sprint 2** (§6.1-bis: cache `flotte` in
> memoria, `PdfRenamePlanner` estratto e testato, golden-file test sulle email, PID-tracking Excel,
> indici SQLite, virtualizzazione HomeView, pulizia navbar, lock `DatabaseManager` per istanza), quinto
> giro con lo **Sprint 3** (§6.1-ter: lettura tipizzata `DatabaseManager.Query<T>`, dialog di anteprima
> rinomine in PDF e HOME, overlay di progresso riutilizzabile, storico/annulla rinomina su
> `renamer_log`), con il **fix del parsing EXCEL** (§6.1-quater: `ExcelFolderParser`), sbloccato
> dai nomi di cartella reali finalmente forniti dal committente — la scoperta #1 dello Sprint 2, rimasta
> aperta per due sprint, è **risolta** — e infine con il **bug di duplicazione VERIFICHE ETR500 +
> reversione del layout a viewport vincolate** (§6.1-quinquies: `RemoveNestedRoots`,
> `VerificheView.xaml` tornata a `ScrollViewer > StackPanel` su richiesta esplicita).
> Segue lo **Sprint 4** (§6.1-sexies), dedicato alle **prestazioni** su hardware datato: lettura SAX
> dei file Excel (intervento 3.4, misurato 4,2× più veloce e 6,1× meno memoria), criticità **E, F e G**
> di §6.4 finalmente risolte, avvio di EXCEL.EXE tolto dal thread UI, I/O OneDrive da 1+N enumerazioni
> a 1. Chiude lo **Sprint 5** (§6.1-septies), audit di **integrità strutturale** del Report Interventi:
> verificato che il percorso di scrittura attuale (Excel Interop) è già non distruttivo — in tutto il
> codice non esiste un solo `SaveAs()` di ClosedXML — più `ReportInterventiWriter` (OpenXML chirurgico,
> non sostituisce Interop) e 30 test che ispezionano il pacchetto OpenXML parte per parte. Chiude lo
> **Sprint 6** (§6.1-octies): fix del percorso Hitachi per ETR1000 I-F ("ETR1000 ITA-FRA" →
> "ETR1000 ITA-FR", il nome reale su disco), segnalato a runtime dal committente — **azione richiesta
> anche sulla macchina reale**, vedi §6.1-octies. Chiude lo **Sprint 7** (§6.1-nonies): risolto il bug
> intermittente "file in uso" su *Riporta report* — causa reale `FileShare.ReadWrite` senza
> `FileShare.Delete`, più guardia anti-ricaricamento estesa, riprova con backoff e diagnostica
> specifica. Chiude lo **Sprint 8** (§6.1-decies), due correzioni mirate su richiesta del
> committente: prefisso `"SR"` ripristinato in "Aggiorna Ticket" (HOME) e dialog di anteprima
> rimosso dalla rinomina PDF (l'overlay e lo storico su `renamer_log` restano invariati). Chiude lo
> **Sprint 9** (§6.1-undecies), tre correzioni sul modulo PASSAGGIO DI CONSEGNE: data odierna forzata
> dopo il caricamento (bug: `CaricaDati()` riportava indietro la data dell'ultimo salvataggio),
> checkbox nascoste durante l'esportazione PDF a favore del solo testo "Sì"/"No", fallback "No" nelle
> ultime 4 colonne della tabella Movimenti limitato alle sole righe già compilate — e da **quattro**
> correzioni successive sullo stesso punto 2, guidate da screenshot del committente: le prime tre
> (percorso `RelativeSource` accorciato, finestra `IsExporting` ristretta fuori dalle chiamate COM)
> erano migliorie legittime ma non la causa; la quarta e risolutiva ha eliminato le proprietà stringa
> derivate dal percorso di visualizzazione (`BoolToSiNoConverter`, legato allo stesso bool di
> `IsChecked` invece che a una proprietà separata con notifica propagata a mano) — vedi §6.1-undecies
> per la sequenza completa e la lezione su come è stata trovata. **Segue lo Sprint 10
> (§6.1-duodecies): il committente ha deciso di riprogettare da zero il modulo PASSAGGIO DI CONSEGNE
> e ha richiesto la rimozione completa di ogni residuo della vecchia implementazione prima di ricevere
> le nuove specifiche.** Rimossi fisicamente tutti i file dedicati (vista, ViewModel, modelli,
> converter, export PDF, servizio email), il pulsante/voce di navigazione in `MainWindow`, la logica
> di seed `EnsurePassaggioConsegneActions` in `DestinatariManager` (e le relative voci di default) e i
> 4 file di test dedicati. **§1, §2.1, §2.2, §2.5 e §2.7 sono stati aggiornati di conseguenza** (il
> modulo non esiste più nel codice corrente); le narrazioni storiche negli sprint precedenti (§4.13,
> §6.1-bis, §6.1-sexies, §6.1-nonies, §6.1-decies, §6.1-undecies) non sono state riscritte e restano
> come registro di ciò che fu fatto finché il codice esisteva — vedi la nota introduttiva di
> §6.1-duodecies prima di fare affidamento su un dettaglio implementativo lì descritto.
> Chiude lo **Sprint 11** (§6.1-terdecies): **igiene del repository**, il debito accumulato in §6.5
> finalmente saldato. Eliminati i progetti scratch `TestClosedXML/` e `scratch/`, i due file C# orfani
> di root (`ep_test.cs`, `test.cs`), i log di build committati e i `.DS_Store`; **669 artefatti di build
> tolti dal tracking Git** (restano su disco). Da 805 a 97 file tracciati. `MatchesTrain` — che
> `TestClosedXML` era l'unico a verificare — è stata portata in xUnit **prima** della cancellazione.
> Chiude infine lo **Sprint 12** (§6.1-quaterdecies): **riscrittura da zero del modulo PASSAGGIO
> CONSEGNE**, sulla base del template Excel reale "rapportino di turno.xlsx" fornito dal committente.
> Tre schede (ETR 500 / ETR 700 / ETR 1000), MVVM con dipendenze iniettate, e soprattutto **PDF
> vettoriale disegnato da uno snapshot immutabile** invece della cattura `RenderTargetBitmap` della
> vista: la scelta che da sola chiude le criticità **C, D, E ed F** di §6.4 e rende il modulo
> testabile: da 0 a **84 test**. Una correzione dopo segnalazione del committente: il nome
> dell'azione dei destinatari doveva essere quello storico `"Passaggio di consegne"`, non uno nuovo —
> vedi il riquadro in §6.1-quaterdecies.
> **Stato build alla chiusura sessione:** `dotnet clean` + `dotnet build` sull'intera `.sln` → **0 errori
> e 0 warning assoluti** (non più "0 salvo i 2 preesistenti in `TestClosedXML`": quel progetto non
> esiste più, e con esso i 2 NU1510 — vedi §6.1-terdecies). `dotnet test` → **336/336 superati**.
> Vista verificata a runtime con un harness WPF usa-e-getta (fuori dal repository): le tre schede si
> rendono senza eccezioni e **senza alcun errore di binding**. **Non verificati in questo ambiente:**
> l'aspetto del PDF a schermo (manca un rasterizzatore) e la bozza Outlook (manca Office) — vedi la
> checklist al punto 29 di §7.1.
> Chiude lo **Sprint 13** (§6.1-quindecies): **"Verifica Eseguita"**, la prima funzionalità dell'app
> che **scrive** nei file Excel di Hitachi. Riga archiviata nel foglio storico dell'anno, rimossa dal
> foglio principale e file rinominato, con copia di sicurezza preventiva nella cartella OLD. Sbloccata
> dai tre file reali forniti dal committente, che hanno **smentito quattro assunzioni della specifica**
> (struttura uniforme, storico grigio, 5 colonne, data `AAMMGG`) — vedi §6.1-quindecies prima di
> toccare quel codice.
> **Da leggere prima di toccare il modulo EXCEL: §5.3-bis**
> (ETR1000 / ETR1000FH / ETR1000IF sono tre treni distinti; solo in EXCEL i primi due condividono il
> report).
> Chiude lo **Sprint 14** (§6.1-sedecies): nel modulo PASSAGGIO CONSEGNE, nome fisso del PDF allegato
> (`Rapportino di Turno.pdf`), pop-up modale `StatoTurnoDialog` a tre stati prima di "Genera Mail" (con
> "Annulla" che interrompe tutto), e corpo HTML dell'email interamente ridisegnato — saluto per fascia
> oraria, etichetta di flotta colorata dallo stato, testo centrale condizionato, chiusura "Saluti". La
> fascia oraria del saluto usa una funzione **apposta separata** da `EmailService.DetermineSaluto` (che
> resta invariata, golden-test compreso) — vedi il riquadro dedicato in §6.1-sedecies prima di provare a
> unificarle. Lo stesso Sprint 14 include una correzione su segnalazione screenshot: i pulsanti di
> `StatoTurnoDialog` (e, trovato per lo stesso motivo, di `CognomeDialog` in VERIFICHE) mostravano il
> testo tagliato perché privi di `Style` esplicito ereditavano il chrome ritagliante di MaterialDesignThemes
> — **qualunque nuovo `Button` in questo repo va dichiarato con `Style="{x:Null}"` o uno `Style` con nome,
> mai senza, altrimenti rischia lo stesso difetto**. Dallo Sprint 59 (§6.1-septuagies-ter) si usa uno degli stili
> `Tema*` di `core/Stili/Tema.xaml`, che hanno un template proprio — più due aumenti successivi delle dimensioni del
> testo nel corpo email (fino a +50%) su richiesta esplicita.
> Chiude lo **Sprint 15** (§6.1-septendecies): nel modulo CARTELLE, due checkbox mutuamente esclusive
> "Non creare LOG"/"Non creare DUMP" che condizionano la creazione delle cartelle dal pulsante "Crea" e
> si azzerano da sole a operazione conclusa — `CartelleView` resta code-behind puro, nessun test xUnit
> nuovo o preesistente per questo modulo.
> Chiude lo **Sprint 16** (§6.1-duodevicies): **distribuzione stand-alone**. Icona applicativa, profilo
> di pubblicazione single-file self-contained (un solo `.exe` da 81 MB, nessun runtime .NET richiesto
> sulle macchine dei tecnici) e — soprattutto — **`Core.AppPaths`**: tutto lo stato scrivibile si è
> spostato in `%APPDATA%\PersonalAutomationTool`, con migrazione automatica al primo avvio.
> ⚠️ **Da leggere prima di scrivere qualunque percorso di configurazione o database: §2.6 e
> §6.1-duodevicies.** `AppDomain.CurrentDomain.BaseDirectory` **non** è più un posto valido dove
> scrivere: in single-file punta alla cartella temporanea di estrazione del bundle, che cambia a ogni
> release. Il difetto è stato trovato **eseguendo** il pacchetto pubblicato, non compilandolo: build
> pulita e suite verde non lo mostravano.
> Chiude lo **Sprint 17** (§6.1-undevicies): **Health-check Percorsi**, un pulsante on-demand in HOME
> che verifica in **sola lettura** — vincolo esplicito e non negoziabile del committente — lo stato di
> tutte le cartelle Hitachi/SharePoint/OneDrive già configurate (le stesse lette da EXCEL e VERIFICHE,
> non una copia) più `LOG & DUMP` locale e di rete. Chiude finalmente gli interventi **1.6/4.4**, in
> roadmap dallo Sprint 1 come "rimandati" per assenza di specifica UI. Una correzione dopo screenshot
> del committente ha aggiunto le cartelle "Report Interventi OLD" mancanti, con l'occasione di
> estrarre `HitachiPathsManager.GetReportOldFolder` invece di lasciarla duplicata — e ha fatto emergere
> **una scoperta collaterale**: due suite di test scritte prima dello Sprint 16 rischiavano di leggere o
> sovrascrivere silenziosamente `destinatari.json`/`hitachi_paths.json` **reali** del tecnico, perché
> calcolavano ancora il vecchio percorso pre-`AppPaths`. Corrette entrambe — vedi il riquadro dedicato
> in §6.1-undevicies prima di scrivere un nuovo test che tocchi un file sotto `AppPaths.DataFolder`.
> Chiude lo **Sprint 18** (§6.1-vicies): bug segnalato dal committente con screenshot — l'oggetto
> della bozza Outlook di chiusura ticket ripeteva il software una volta per locomotiva invece di
> comparire una sola volta, quando la cartella madre conteneva **due** ticket. Corretto
> `EmailService.BuildSubject`, che non aveva copertura xUnit fino a questo sprint (debito residuo dallo
> Sprint 1).
> Chiude lo **Sprint 19** (§6.1-vicies-semel): due pulsanti "-4"/"+4" sopra i campi ORA INIZIO/FINE del
> rapportino (PASSAGGIO CONSEGNE), per correggere in un clic i turni a cavallo di mezzanotte —
> `RapportinoTurno.SpostaOra`, funzione pura che avvolge oltre le 24 ore in entrambe le direzioni.
> Chiude lo **Sprint 20** (§6.1-vicies-bis): **pattern istanza singola**. Riavviare l'eseguibile mentre
> l'app è già aperta non apre più una seconda finestra: `core/SingleInstanceGuard.cs` (`Mutex Local\`
> con nome fisso, gestione esplicita di `AbandonedMutexException`) rileva la seconda istanza **prima**
> che WPF crei `MainWindow` (il controllo gira prima di `base.OnStartup`, dove `StartupUri` la
> istanzia), e `core/NativeMethods.cs` (solo P/Invoke puro verso `user32.dll`, convenzione CA1060)
> ripristina e attiva la finestra già aperta. **Verificato sul pacchetto pubblicato reale**, non solo
> sul codice: doppio avvio con chiusura silenziosa della seconda istanza, ripristino da icona +
> focus in primo piano, e riavvio pulito dopo un'istanza terminata a forza mentre deteneva il mutex.

## 1. Panoramica & Scopo

### Cos'è
Applicazione desktop **WPF (.NET 10, Windows-only)** a uso interno di un tecnico manutentore SSB
(Sotto Sistema di Bordo) che opera su flotte ferroviarie Hitachi Rail / Trenitalia presso l'**IMC AV Milano**.

Automatizza il lavoro burocratico ripetitivo che ruota attorno agli interventi di manutenzione:
creazione di cartelle con nomenclatura standard, rinomina di PDF, compilazione di report Excel,
generazione di email Outlook precompilate e produzione del rapportino di turno.

### Requisiti funzionali soddisfatti
| Necessità operativa | Modulo che la copre |
|---|---|
| Creare le cartelle LOG/DUMP con nome standard `SR{ticket} LOG {tipo} {loco} {sw} {data} {utente}` | **CARTELLE** |
| Vedere le manutenzioni in sospeso, rinominare ticket/date in blocco, zippare, spostare in rete, eliminare | **HOME** |
| Rinominare i PDF di intervento (FL / NdL / NC / ND) secondo convenzione | **PDF** |
| Generare email Outlook di chiusura ticket, log/dump e scadenze, per tipo treno | **EMAIL** (+ sotto-viste per treno) |
| Compilare e archiviare il "Report Interventi" Excel aziendale | **EXCEL** |
| Gestire l'anagrafica destinatari per treno/azione, con rubrica | **SVILUPPO → DESTINATARI MAIL** (§6.1-quinquagies-bis) |
| Consultare/editare i database SQLite locali | **SVILUPPO → DATABASE** (§6.1-quinquagies-bis) |
| Vedere le verifiche aperte estratte dai file Excel di flotta, e archiviarle a lavoro concluso | **VERIFICHE** (archiviazione: §6.1-quindecies) |
| Compilare ed esportare in PDF il rapportino di turno + email | **PASSAGGIO CONSEGNE** (riscritto da zero nello Sprint 12, §6.1-quaterdecies) |

### Flotte gestite
`E404P` (ETR500), `ETR700`, `ETR1000`, `ETR1000 I-F` (Italia-Francia / bi-standard KVB),
`ETR1000FH` / `1000FH` (alias `ETR1001`), `ETR421`, `ETR521`, `ETR522`.

> ⚠️ La stessa flotta compare con **nomi diversi** a seconda del contesto (UI, nome cartella, chiave DB,
> chiave destinatari). Vedi §5 "Invarianti".

---

## 2. Architettura & Flusso Dati

### 2.1 Struttura fisica

```
iscot-autotool.sln
├── PersonalAutomationTool/          ← APPLICAZIONE (l'unica che conta)
│   ├── main/                        App.xaml(.cs), MainWindow.xaml(.cs)
│   ├── core/                        AppConfig, AppWatcher, RelayCommand, HitachiPathsManager,
│   │                                FlotteCache (§6.1-bis), ViewModelBase, MouseWheelScrollBehavior,
│   │                                CacheViste, Stili/ (aspetto comune delle finestre), Converters/
│   │   └── core/Naming/             LogDumpFolderName — parser condiviso e testato dei nomi
│   │                                di sottocartella LOG/DUMP (vedi §6.1, §6.2 intervento 1.1)
│   ├── modules/                     un sottoalbero per modulo funzionale
│   │   ├── home/  cartelle/  excel/  verifiche/  database/
│   │   ├── pdf/                  PdfView, PdfRenamePlanner (§6.1-bis, intervento 2.1)
│   │   ├── destinatari_mail/     DestinatariManager (+ seeding azioni, §6.1-quaterdecies)
│   │   ├── sviluppo/             finestra protetta da password che ospita DESTINATARI MAIL e DATABASE
│   │   │                         (§6.1-quinquagies-bis)
│   │   ├── passaggio_consegne/   riscritto da zero nello Sprint 12 (§6.1-quaterdecies):
│   │   │                         Models, Snapshot, ViewModel, PdfExporter, EmailService,
│   │   │                         Services (interfacce), View, Assets/logo-isman.png
│   │   └── email/               EmailService, EmailView, dialogs/, trains/
│   └── modules/database/*.db        train_software.db (sotto Git); emails.db non più qui: arriva da SharePoint (§6.1-sexagies-quinquies)
├── PersonalAutomationTool.Tests/    ← xUnit, ProjectReference verso PersonalAutomationTool.
│                                       Zero dipendenza da WPF: solo classi pure sotto core/ e
│                                       modules/pdf/, più un uso mirato di InternalsVisibleTo per
│                                       EmailService.BuildHtmlBody (golden-file test, §6.1-bis).
│                                       Vedi §6.1/§6.1-bis per cosa copre oggi e §6.2 per il piano
│                                       a 3 livelli.
└── (nient'altro)                    ← §6.1-terdecies: TestClosedXML/ e scratch/ eliminati
```

**Nota (aggiornata nello Sprint 11, §6.1-terdecies).** La soluzione contiene ora **due soli progetti**,
entrambi reali: l'applicazione e la sua suite di test. I residui di sperimentazione che stavano qui —
`TestClosedXML/`, `scratch/`, `ep_test.cs`, `test.cs` — sono stati **eliminati**, e i `bin/obj` non sono
più tracciati da Git (restano su disco, rigenerati dalla build). Il repository è passato da **805 a 97
file tracciati**. Prima di aggiungere un nuovo progetto "usa e getta" alla `.sln`, si consideri che
l'ultimo è sopravvissuto per mesi accumulando 104 MB e 2 warning di build: per una verifica rapida è
quasi sempre preferibile un test in `PersonalAutomationTool.Tests`.

### 2.2 Pattern architetturale
Ibrido, **non uniforme** — è importante saperlo prima di intervenire:

| Modulo | Pattern usato |
|---|---|
| Home, Excel, Verifiche | **MVVM** (`ViewModelBase` + `RelayCommand`, DataContext creato in XAML) |
| PassaggioConsegne | **MVVM con dipendenze iniettate** — unico modulo dell'app in cui PDF, posta e finestre di dialogo passano da interfacce, quindi l'unico il cui flusso completo è verificabile da xUnit (§6.1-quaterdecies) |
| Cartelle, PDF, Database, DestinatariMail, RubricaDialog, ChiusuraTicketDialog | **Code-behind** diretto, accesso ai controlli per nome |
| Email/trains (dallo Sprint 58 solo `ETR1000IFView`, §6.1-septuagies-bis) | Code-behind sottile che delega a `TrainViewHelper` |

`ExcelView` è l'unico che istanzia il proprio VM nel costruttore C# invece che in XAML.

### 2.3 Navigazione
`MainWindow` ha una navbar orizzontale e un `ContentControl` (`MainContentControl`, `x:FieldModifier="public"`).

- `MainWindow.NavigateTo<T>()` mantiene una **cache di istanze** (`Core.CacheViste`):
  ogni vista di primo livello viene costruita **una sola volta** e ne conserva lo stato.
- Non c'è più nessuna sotto-vista fuori dalla cache: FILE E PDF, EMAIL (compresa la vecchia `ETR1000IFView`) ed EXCEL
  sono schede della pagina Interventi (§6.1-septuagies-quater), e `TrainViewHelper.NavigateBack()` non esiste più.
- **SVILUPPO** è una pagina come le altre, bloccata finché non si scrive la password e di nuovo bloccata appena la
  si lascia (`SbloccoSviluppo`, §6.1-septuagies-quater). Fino allo Sprint 59 era una seconda finestra,
  `SviluppoWindow` (§6.1-quinquagies-bis).

### 2.4 Il perno del sistema: la cartella `LOG & DUMP`

```
%USERPROFILE%\Desktop\LOG & DUMP\        ← AppConfig.LogAndDumpFolder (predefinita; la cartella base è
                                           configurabile dalla HOME, §6.1-quinquagies-quater; ricreata se manca)
└── {TIPO} {TRENO}\                      ← "cartella madre" (es. "ETR700 12")
    ├── SR1247654 LOG ETR700 117 04.02HR 300526 Verdi\
    ├── SR1247654 DUMP ETR700 117 04.02HR 300526 Verdi\
    ├── info_ticket.json                 ← cache dei dati inseriti nel dialog Chiusura Ticket
    ├── FL SR... .pdf / NdL ... .pdf / NC ... .pdf
    └── {scadenzaFrancia}.txt            ← opzionale, per le scadenze francesi
```

**Questa struttura è il database de-facto dell'applicazione.** Quasi ogni modulo la legge e ne fa
il *parsing dei nomi* per estrarre ticket, tipo treno, locomotore, versione SW, data (`ddMMyy`) e utente.

Il **flusso operativo tipico** è:

```
CARTELLE (crea)  →  [tecnico copia i log dal treno]  →  PDF (rinomina)
      ↓                                                       ↓
    HOME (zip, sposta in rete, aggiorna ticket/data)    EMAIL (chiusura ticket)
      ↓                                                       ↓
    EXCEL (report interventi)                          info_ticket.json
                                                              ↓
                                            riletto da EXCEL per l'autocompilazione
```

### 2.5 Propagazione degli aggiornamenti

> Riscritta nello Sprint 45 (§6.1-quinquagies): **un solo bus di eventi tipizzati**
> (`Core.Eventi.EventBus.Predefinito`) al posto degli eventi statici `event Action` di ogni modulo, e
> **nessun polling**. Ogni fonte di dati ha una sorgente guidata da eventi del sistema operativo, che
> accorpa le raffiche e pubblica solo variazioni reali.

| Fonte | Sorgente | Evento | Chi ascolta |
|---|---|---|---|
| Cartella `LOG & DUMP` | `Core.AppWatcher` (un `FileSystemWatcher` ricorsivo, debounce 500 ms) | `LogDumpModificato` | HOME, CARTELLE, PDF, EXCEL |
| Database SQLite (`train_software.db`, `emails.db`) | `Core.Sorgenti.MonitorDatabase` (watcher sulla cartella, debounce 300 ms, impronta del contenuto) | `DatabaseModificato` | `FlotteCache`, DATABASE, rubrica |
| Tabella `flotte` | `Core.FlotteCache` (rilegge al `DatabaseModificato`, annuncia solo se le flotte cambiano) | `FlotteAggiornate` | HOME, CARTELLE, VERIFICHE |
| JSON di configurazione | `Core.Sorgenti.MonitorConfigurazione` (watcher, debounce 300 ms, SHA-256 del contenuto) | `ConfigurazioneModificata` | DESTINATARI MAIL, VERIFICHE (`paths_config.json`) |
| File `*Verifiche*.xlsx` | `VerificheViewModel` (watcher per cartella + watcher sulla radice "Hitachi Group") | `VerificheAggiornate` | `App` (notifica), PASSAGGIO CONSEGNE (avviso) |
| Finestra principale | `MainWindow` (visibile e non ridotta a icona) | `VisibilitaApplicazioneCambiata` | HOME (orologio), VERIFICHE |
| Allegato `REALTIME IMC AV Milano.pdf` in Outlook | `Core.RealtimeImc.ScaricatoreRealtimeImc` — ⚠️ **unica eccezione al "nessun polling"**: `PeriodicTimer` ogni 30 minuti, chiesto esplicitamente (Outlook non ha eventi ascoltabili da fuori; §6.1-sexagies-ter) | `VerificaRealtimeOutlookConclusa` (il PDF scritto in LOG & DUMP lo legge poi `MonitorRealtimeImc`) | `App` (notifica) |

`AppWatcher` è avviato da `App.AvviaAsync` **dopo** `AppConfig.Initialize()` — non dal costruttore di
`MainWindow` (⚠️ nella 2.0.0 distribuita **non partiva mai**: §6.1-tricies-semel) — e ricreato da solo se va
in errore. Il bus isola ogni gestore (un errore va in `crash.log`, gli altri si aggiornano comunque).

⚠️ PASSAGGIO CONSEGNE **non ricarica da solo** le tabelle dalle verifiche: un aggiornamento automatico
sovrascriverebbe gli orari di ingresso/uscita annotati a mano durante il turno (§6.1-quaterdecies, criticità
**D** di §6.4). Da §6.1-quinquagies ascolta `VerificheAggiornate` **solo** per mostrare un avviso accanto al
pulsante "Aggiorna da VERIFICHE".

### 2.6 Persistenza

> ⚠️ **Dal Blocco 3 dei siti (§5.11, §6.1-septuagies-octies) i file di Milano passano da `PercorsiMilano`**
> (progetto `PersonalAutomationTool.Sites.ImcAvMilano`), quelli della shell da `CartellaDati`. Fino ad allora c'era
> `Core.AppPaths` (dallo Sprint 16, §6.1-duodevicies), che aveva tolto di mezzo `AppDomain.CurrentDomain.BaseDirectory`.
> La cartella dati è **`%LOCALAPPDATA%\iscot-autotool\`** (`CartellaDati.Radice`, dalla 2.0.1 — fino alla 2.0.0 era
> `%APPDATA%\PersonalAutomationTool\`, migrata in automatico e lasciata intatta: §6.1-tricies-semel). I file di Milano
> stanno in `sites\imc_av_milano\` (`PercorsiMilano.Cartella`), i suoi database in `sites\imc_av_milano\database\`
> (`PercorsiMilano.DatabaseFolder`). Nella radice restano solo `global_prefs.json`, `crash.log`, `sites\` e
> `archivio_pre_siti\`. Non ricomporre a mano un percorso di configurazione o di database: in
> pubblicazione **single-file** `BaseDirectory` è la cartella temporanea di estrazione del bundle, che
> cambia a ogni release, e usarla significa perdere i dati dei tecnici in silenzio. Il motivo completo,
> con la verifica a runtime, è in §6.1-duodevicies.

| Store | Percorso | Contenuto |
|---|---|---|
| `train_software.db` | `PercorsiMilano.DatabaseFolder` (`%LOCALAPPDATA%\iscot-autotool\sites\imc_av_milano\database\`) | tabella `flotte(tipo, treno, loco, software)` — mappa loco → treno e versione SW. Contiene anche `renamer_log` |
| `emails.db` | idem | `indirizzi_email(id, nome, email, categoria)` — rubrica. Copia locale della rubrica nella cartella SharePoint condivisa, aggiornata all'avvio per `user_version` (§6.1-sexagies-quinquies) |
| `destinatari.json` | `PercorsiMilano.Cartella` | destinatari To/Cc per **treno × azione**; auto-generato al primo avvio (struttura nel codice, indirizzi da `destinatari_predefiniti.json` su SharePoint; non creato finché non arrivano: §6.1-sexagies-quinquies) |
| `shortcuts.json` | `PercorsiMilano.Cartella` | macro-testi "Nulla Riscontrato", "SIM-GIT", … per treno |
| ~~`data\passaggio_consegne.json`~~ | `{BaseDirectory}\data\` | **non più usato da alcun codice.** Il modulo riscritto ha stato **volatile** per richiesta esplicita del committente: riparte vuoto a ogni avvio e non salva nulla su disco (§6.1-quaterdecies). Un file residuo da versioni precedenti è inerte e può essere cancellato |
| `info_ticket.json` | dentro ogni cartella madre di `LOG & DUMP` | avvisi/avarie/interventi per locomotore |
| `hitachi_paths.json` | `PercorsiMilano.Cartella` | cartella Hitachi base per treno, usata da `ExcelViewModel` (Sposta/Riporta Report); auto-generato al primo avvio — vedi §6.1 |
| `verifiche_paths.json` | `PercorsiMilano.Cartella` | cartelle principale/OLD per flotta del modulo VERIFICHE (§6.1-quindecies); auto-generato al primo avvio |
| `crash.log` | `CartellaDati.Radice` (`CrashReporter.PercorsoLog`), unico per l'app | log degli errori di `CrashReporter`: eccezioni non gestite con stack trace completo, anomalie della shell e della migrazione all'avvio, anomalie di un sito il cui log non è scrivibile; ruotato in `crash.old.log` oltre 1 MB. **È la prima cosa da chiedere al committente dopo un crash** (§6.1-tricies-semel) |
| `logs\anomalie.log` (di ogni sito) | `sites\<id>\logs\` (`RegistroAnomalie`; Milano: `AnomalieMilano`) | anomalie gestite e tracce `DIAGNOSTICA` del sito mentre è attivo (es. dove ha scritto il Report Interventi), stesso formato di `crash.log`; ruotato in `anomalie.old.log` oltre 1 MB. Nasce con la prima voce. **Dopo un problema in un cantiere, si chiede questo insieme a `crash.log`** (§5.11) |
| `log_dump_path.json` | `PercorsiMilano.Cartella` (`LogDumpPathManager`) | cartella **base** scelta per `LOG & DUMP` dal riquadro della HOME; assente = Desktop (§6.1-quinquagies-quater) |
| `network_config.dat` | `PercorsiMilano.Cartella` (`ConfigurazioneReteStore`) | configurazione di "LOG e DUMP in rete" (protocollo, host, porta, utente, password, impronta del server), **cifrata per intero con DPAPI** (utente Windows corrente). Mai nel repository (`.gitignore`) |
| `network_upload.log` | `PercorsiMilano.Cartella` (`CaricamentoReteLog`) | registro degli invii in rete, senza host, utente né password; ruotato in `network_upload.log.1` oltre 1 MB |
| `imc_fiorenza.db` | `sites\imc_fiorenza\database\` (`DatabaseFiorenza`, progetto di Fiorenza) | **solo di IMC Fiorenza**: `flotte(id, tipo, treno, software, note)`, una riga per treno, e `indirizzi_email(id, nome, email, categoria)`. Nasce alla prima attivazione di Fiorenza con i 130 treni di `Dati/flotte_iniziali.sql`; si modifica in Sviluppo › Database; versione dello schema in `PRAGMA user_version` (§5.11, §6.1-septuagies-novies, §6.1-octogies-semel) |
| `interventi.json` (Fiorenza) | `sites\imc_fiorenza\` (`ArchivioInterventi`) | gli interventi di Fiorenza, dal più recente: dati, correzioni ai documenti, impronte dei file generati (§6.1-octogies-sexies). Un file illeggibile si mette da parte, non si perde |
| `destinatari_fiorenza.json` | cartella SharePoint, copia in `sites\imc_fiorenza\condivisi\` (`FonteDestinatari`) | chi va in A e chi in CC nelle mail «DDC & Report». Mai nel repository |
| `destinatari_fiorenza_consegna_materiale.json` | come sopra (`FonteDestinatariConsegna`) | chi riceve le «Consegna materiale», un elenco per impianto. Mai nel repository |
| `sites\imc_fiorenza\consegna_materiale.json` | solo questo PC (`ArchivioConsegna`) | testi personali delle «Consegna materiale», la consegna in corso e le ultime 5 da riprendere. Mai nel repository |
| `network_config.dat`, `network_upload.log` (Fiorenza) | `sites\imc_fiorenza\` (`ArchivioRete`, `InvioInRete`) | come quelli di Milano, ma di un altro server: i due siti non si leggono a vicenda |
| `profilo_utente.json` (Fiorenza) | `sites\imc_fiorenza\` (`ProfiloFiorenza`) | nome, cognome e CID del tecnico per IMC Fiorenza, indipendenti da quelli di Milano; se c'è, la voce della firma |
| `signature\user_signature.png` | `sites\imc_fiorenza\` (`ProfiloFiorenza`) | la firma del tecnico per il riquadro «Timbro e Firma» di ISCOT: solo su questo PC |

`DatabaseManager` incapsula SQLite (`Microsoft.Data.Sqlite`) e serializza gli accessi con un `lock`
**per istanza** (era statico e condiviso fra tutte le istanze fino al §6.1-bis: si veda lì per il
motivo). Espone due API di lettura: `ExecuteQuery` (restituisce `DataTable`, per `DatabaseView` — un
browser SQLite a schema arbitrario che ne ha davvero bisogno) e `Query<T>` (proiezione tipizzata via
`SqliteDataReader`, senza `DataTable` intermedio — aggiunta nello Sprint 3, §6.1-ter, intervento 2.7,
usata da `FlotteCache`, `RubricaDialog` e `RenamerLog`).

**`FlotteCache`** (`core/FlotteCache.cs`, §6.1-bis) tiene in memoria l'intera tabella `flotte` di
`train_software.db`, invalidata su mtime+dimensione del file come i JSON sopra. **Non** è usata da
`DatabaseView`, che deve continuare a interrogare SQLite direttamente per mostrare dati sempre
aggiornati (supporta inserimento/modifica/eliminazione righe dal vivo).

### 2.7 Integrazioni esterne (COM, late-bound via `dynamic`)

| Integrazione | Dove | Uso |
|---|---|---|
| **Outlook** (`Outlook.Application`) | `EmailService`, `OutlookRapportinoMailService` | crea `MailItem`, forza l'`Inspector` per ottenere la firma, inserisce il corpo HTML **dentro** la firma via `EmailService.ComponiCorpoConFirma` (funzione pura condivisa, §6.1-quaterdecies), allega i PDF, `Display(false)` |
| **Excel** (`Excel.Application`) | `ExcelViewModel.ExecuteScriviReport` | scrive la nuova riga del report **in modo nativo** per non alterare formattazione/struttura; PID del processo tracciato per terminazione forzata di sicurezza se `Quit()` non basta (§6.1-bis, intervento 1.4) |
| **ClosedXML** | Excel, Verifiche | sola **lettura** (intestazioni, data validation, ultima riga compilata, parsing verifiche) |
| **PdfSharp** | PdfView, `PassaggioConsegnePdfExporter` | conteggio pagine PDF; **disegno vettoriale** del rapportino di turno (non più cattura bitmap — §6.1-quaterdecies). Richiede `GlobalFontSettings.UseWindowsFontsUnderWindows = true`: in PDFsharp 6 senza quella riga `XFont` non risolve alcun carattere |

> Excel è usato **due volte con due tecnologie diverse nello stesso comando**: ClosedXML per *leggere*
> l'ultima riga (file rilasciato subito), poi Interop per *scrivere*. È voluto: ClosedXML in scrittura
> riscriverebbe il file perdendo formattazione e convalide.

### 2.8 Dipendenze NuGet
`ClosedXML 0.105.0` · `EPPlus 4.5.3.3` (referenziato, **non usato** nell'app) · `MaterialDesignThemes 4.9.0`
· `Microsoft.Data.Sqlite 10.0.3` · `PDFsharp 6.2.4` · `SQLitePCLRaw.bundle_e_sqlite3 3.0.3`

---

## 3. Requisiti di Sistema & Vincoli Legacy

### Ambiente di destinazione
- **Windows** (svilupp. su Windows 11; il target reale include macchine d'officina datate).
- **.NET 10 Desktop Runtime** con supporto WPF. SDK di sviluppo verificato: **10.0.301**.
- **Microsoft Office (Outlook + Excel) installato**: senza Excel il comando "Scrivi report" mostra un
  errore esplicito; senza Outlook la generazione email si interrompe con avviso.
- **OneDrive / Hitachi Group** sincronizzato sotto `%USERPROFILE%\Hitachi Group\…`.
- Avvio: `Avvia.bat` (esegue `dotnet run`), oppure l'eseguibile compilato.

### Vincoli imposti dall'hardware datato — da tenere sempre presenti
1. **Nessun I/O sincrono sul thread UI.** Le cartelle di lavoro sono su OneDrive: una `Directory.Exists`
   su un percorso non sincronizzato può bloccare per secondi. Ogni scansione ricorsiva va su `Task.Run`.
2. **La RAM è la risorsa scarsa.** Processi COM orfani (EXCEL.EXE ≈ 100-200 MB l'uno), bitmap in
   Large Object Heap e righe DataGrid non virtualizzate sono i tre modi più rapidi per saturarla.
3. **Il render thread WPF è spesso in software rendering.** Effetti (`DropShadowEffect`), animazioni
   continue e `BitmapScalingMode="HighQuality"` costano molto più che su una macchina moderna.
4. **Il disco è lento.** Ogni `File.ReadAllText` ripetuto in un percorso caldo si sente.
5. **Le connessioni SQLite non sono gratis.** Aprirne una per riga di un foglio Excel è il classico
   errore che passa inosservato in sviluppo e paralizza in produzione.

---

## 4. Registro Modifiche Effettuate (sessione 22/08/2026)

Tutte le modifiche sono **a comportamento invariato**, salvo l'unica eccezione dichiarata al punto §4.11.
Nessuna feature aggiunta, nessuna rimossa. Build finale: 0 errori, 0 warning.

### 4.1 `VerificheViewModel` — I/O ricorsivo bloccante sul thread UI ⭐ *criticità principale*
**Prima:** il `DispatcherTimer` da 5 s eseguiva `CheckForFileUpdates()` **in linea sul thread UI**:
`Directory.GetFiles(..., SearchOption.AllDirectories)` su **5 alberi OneDrive** più una
`File.GetLastWriteTime` per ogni file trovato. L'interfaccia si bloccava a ogni tick, per sempre.
**Ora:** la scansione è delegata al thread pool, con guardia anti-rientranza (`Interlocked`) perché
le scansioni lente non si accavallino. Estratta in `ScanForFileUpdates()`, che ritorna `bool`.
Enumerazione con `EnumerateFiles` invece di `GetFiles`. Array dei percorsi promossi a `static readonly`
(prima riallocati a ogni tick).

### 4.2 `VerificheViewModel` — una connessione SQLite per riga di foglio Excel
**Prima:** `GetTrenoFromDatabase(loco)` faceva `new DatabaseManager(dbPath)` (apertura + chiusura
connessione) **per ogni riga** della flotta 1000. Un foglio da 200 righe = 200 cicli open/close.
**Ora:** connessione aperta al massimo una volta per file, in modo pigro, più una cache
`loco → treno` case-insensitive che elimina anche le query duplicate.

### 4.3 `VerificheViewModel.LoadDataForFleet` — ordinamento con syscall per confronto
**Prima:** `candidateFiles.OrderByDescending(f => File.GetLastWriteTime(f)).FirstOrDefault()` →
O(n log n) chiamate al file system per trovare un solo massimo.
**Ora:** singola passata. Il confronto usa `>` (non `>=`) per preservare l'ordinamento stabile
originale: a parità di data vince il primo file incontrato.

### 4.4 `EmailService` — riferimenti COM Outlook non rilasciati in caso di errore
**Prima:** le tre `Marshal.ReleaseComObject` erano le ultime istruzioni del blocco `try`. Qualunque
eccezione (allegato mancante, `Display` fallito, destinatari non risolti…) le saltava, lasciando
riferimenti pendenti che impediscono a OUTLOOK.EXE di chiudersi.
**Ora:** riferimenti dichiarati fuori dal `try`, rilasciati in `finally` tramite `ReleaseCom()`, che
assorbe gli errori del singolo rilascio così che i successivi vengano comunque eseguiti.
Stessa correzione applicata a **`PassaggioConsegneEmailService.OpenDraftEmail`**.

### 4.5 `EmailService` — una connessione SQLite per riga di tabella HTML
**Prima:** `ResolveTrainAndSoftware` apriva e chiudeva `train_software.db` per ogni locomotiva.
**Ora:** `OpenTrainSoftwareDatabase()` apre una connessione sola per email, passata come parametro.

### 4.6 `ExcelViewModel` — processo EXCEL.EXE orfano ⭐ *criticità principale*
**Prima:** nel `finally` dell'interop, `ExecuteComWithRetry(() => excelApp.Quit())` e i tre
`ReleaseComObject` erano istruzioni consecutive: un'eccezione su `Quit()` saltava tutti i rilasci
successivi, lasciando un processo Excel invisibile e vivo in memoria. Su una macchina con poca RAM
bastavano pochi salvataggi falliti per saturarla.
**Ora:** ogni passo di pulizia è isolato in `TryComCleanup(...)`.

### 4.7 `ExcelViewModel.ExecuteScriviReport` — celle fantasma ClosedXML
**Prima:** ogni cella veniva recuperata **due volte** (`IsEmpty()` + `GetString()`), e il look-ahead
di 20 righe interrogava celle **oltre il RangeUsed**, costringendo ClosedXML a materializzarle in
memoria (fino a 60 celle inutili per ogni riga scansionata).
**Ora:** helper locale `HasValue(sheet, row, col)` che recupera la cella una sola volta, e stop del
look-ahead a `scanLimit` (le righe oltre sono per definizione vuote → risultato identico).

### 4.8 `ExcelViewModel.LoadExcelFieldsAsync` — lavoro ripetuto per colonna
**Prima:** `worksheet.DataValidations` rienumerata da capo per ognuna delle ~26 colonne;
l'array `importantKeywords` (21 stringhe) riallocato dentro il ciclo.
**Ora:** convalide di tipo lista raccolte una volta prima del ciclo (ordine sorgente preservato →
opzioni identiche); `ImportantKeywords` promosso a `static readonly`.

### 4.9 `ExcelViewModel` — allocazioni in ciclo
- Regex del locomotore costruita **fuori** dal ciclo sulle sottocartelle (il pattern dipende solo da
  `SelectedTrain`, costante).
- `new DirectoryInfo(d).Name` → `Path.GetFileName(d)` (in un punto ne venivano creati **due** per
  cartella, uno per ciascun `Contains`).
- Ricerca log/dump: `Directory.EnumerateFiles(...).Any()` invece di materializzare l'array completo
  dei file solo per leggerne `Length`.

### 4.10 `HomeViewModel` — orologio ed eliminazione
- **Orologio:** `new CultureInfo("it-IT")` era costruita **a ogni secondo**, e `CurrentDate`
  riformattata a ogni tick pur cambiando solo a mezzanotte. Cultura promossa a `static readonly`,
  data ricalcolata solo al cambio giorno. Output visibile identico.
- **Eliminazione cartella:** la scansione ricorsiva degli attributi + `Directory.Delete(path, true)`
  giravano **sul thread UI**; su una cartella con migliaia di file Windows marcava la finestra come
  "Non risponde". Ora su `Task.Run` (le eccezioni risalgono all'`await`, stesso `catch` di prima),
  con `EnumerateFiles`/`EnumerateDirectories` invece di `GetFiles`/`GetDirectories`.
- `DateTime.Now` letto una volta invece che a ogni cartella; `ToUpper()` per sottocartella sostituito
  da confronto `OrdinalIgnoreCase`.

### 4.11 `ExcelViewModel.UpdateFolders` — doppia riapertura del workbook ⚠️ *unica deviazione dichiarata*
**Prima:** `AvailableFolders.Clear()` svuotava l'`ItemsSource` della ComboBox, il che azzerava
`SelectedFolder` e faceva partire `CheckAndLoadExistingReportAsync` una prima volta con `null`;
subito dopo la riselezione ne faceva partire una seconda. Risultato: **due aperture complete del
workbook Excel per ogni evento del FileSystemWatcher**, che scatta anche per modifiche nelle
sottocartelle, del tutto irrilevanti per l'elenco di primo livello.
**Ora:** la nuova lista è calcolata a parte; se è identica a quella corrente **e** la selezione è già
quella che verrebbe riapplicata, il ciclo Clear/riempi/riseleziona viene saltato per intero.

> **Deviazione da segnalare:** nel caso saltato, i valori eventualmente digitati a mano nel form
> **non vengono più azzerati** da una modifica non correlata in `LOG & DUMP`. Lo stato finale
> dell'elenco e della selezione è identico; cambia solo che il form non viene ricaricato a vuoto.
> Se questo azzeramento fosse un comportamento voluto, è sufficiente rimuovere il blocco
> `if (FoldersUnchanged(...) && ...) return;` in `UpdateFolders()` per tornare esattamente a prima.

### 4.12 `MouseWheelScrollBehavior` — visita ricorsiva dell'albero visuale
`FindVisualChild<T>` era ricorsiva e viene invocata **a ogni scatto di rotellina, per ogni elemento
della route** (class handler su `UIElement` con `handledEventsToo: true`).
**Ora:** stack esplicito con **identico ordine di visita pre-order** (figli inseriti in ordine inverso),
quindi risultato garantito identico, senza catena di stack frame. Aggiunta uscita immediata su
`e.Delta == 0`. *(Il problema strutturale di scorrimento moltiplicato non era ancora risolto a
questo punto della sessione: risolto poi in §4.16.)*

### 4.13 `PassaggioConsegnePdfExporter` — MemoryStream mai chiuso
Il `MemoryStream` contiene il PNG dell'intero rapportino (facilmente vari MB → Large Object Heap) e
non veniva mai rilasciato. Ora è chiuso in `finally`, **dopo** `document.Save()` — PdfSharp legge i
byte dell'immagine al momento del salvataggio, quindi non può essere chiuso prima.

### 4.14 `DestinatariManager` / `ShortcutsManager` — lettura da disco a ogni chiamata
**Prima:** `LoadConfig()` faceva `File.ReadAllText` + deserializzazione **a ogni invocazione**
(cioè a ogni email generata e a ogni popolamento di shortcut). In più
`EnsurePassaggioConsegneActions` rigenerava l'**intera** configurazione di default (5 treni × fino a
8 azioni con stringhe lunghe di destinatari) anche quando non serviva.
**Ora:**
- cache del **solo testo** del file, validata su data di modifica + dimensione, invalidata al salvataggio;
- la **deserializzazione resta per chiamata**, così ogni chiamante continua a ricevere un grafo di
  oggetti indipendente (scelta deliberata: le modifiche non salvate nella schermata "Destinatari Mail"
  restano invisibili alla generazione email, esattamente come prima);
- configurazione di default costruita in modo pigro, solo se manca davvero un'azione.

### 4.15 `ExcelView.xaml` — animazione indeterminata
`IsIndeterminate` del `ProgressBar` di caricamento era hard-coded a `True`. Ora è legato a `IsLoading`,
così l'animazione continua sul render thread è fermata in modo esplicito e non solo nascosta.

---

## 4-bis. Modifiche a comportamento visibile — approvate dal committente

Le due voci seguenti erano state deliberatamente escluse dal primo giro perché alterano il
comportamento percepito. Sono state **autorizzate esplicitamente** e applicate.

### 4.16 `MouseWheelScrollBehavior` — scorrimento moltiplicato ⭐
**Problema.** `PreviewMouseWheelEvent` è un evento in *tunneling*: la route va dalla finestra fino
all'elemento sotto il mouse. Il class handler registrato su `typeof(UIElement)` veniva quindi invocato
**per ogni elemento attraversato**, e ognuna di quelle invocazioni poteva trovare lo stesso
`ScrollViewer` e chiamare `ScrollToVerticalOffset(offset - delta/3)`. Un solo scatto di rotellina
scorreva quindi N volte, con N = profondità dell'elemento puntato: la **velocità di scorrimento
dipendeva da quanto era annidata la UI**. In più, partendo dalla finestra, la ricerca
`FindVisualChild<ScrollViewer>` restituiva il primo ScrollViewer in ordine di visita, che non è
necessariamente quello sotto il mouse.

**Correzione.**
1. La logica viene eseguita **una sola volta per evento**, sull'elemento più interno della route
   (`ReferenceEquals(sender, GetDeepestUIElement(e))`). Girando alla fine del tunnel, gli handler di
   istanza degli antenati — in particolare lo scorrimento orizzontale di `ChiusuraTicketDialog` —
   mantengono la precedenza.
2. La ricerca del contenitore non **scende** più nel sottoalbero (visita completa, ripetuta per ogni
   livello) ma **risale** l'albero visuale dal punto puntato: da O(dimensione sottoalbero × profondità)
   a O(profondità), una volta sola.
3. Registrazione con `handledEventsToo: false`: se un handler più specifico ha già gestito lo scatto,
   non interveniamo.
4. Semantica finale, quella che il codice cercava di ottenere fin dall'inizio: *se il ScrollViewer
   interno può ancora scorrere non facciamo nulla e lascia fare a WPF; solo quando è a fondo corsa
   inoltriamo lo scatto al ScrollViewer padre.*
5. `GetDeepestUIElement` gestisce anche il caso in cui l'hit-test restituisca un `ContentElement`
   (per esempio un `Run` dentro un `TextBlock`), che non comparirebbe mai come `sender`.

`FindVisualChild<T>` non è più sulla strada critica; è mantenuta come utility pubblica.

### 4.17 `VerificheView.xaml` — layout riorganizzato per abilitare la virtualizzazione ⭐

> ⚠️ **Rovesciata nello Sprint 3, su richiesta esplicita del committente** (§6.1-quinquies):
> `VerificheView` è tornata a `ScrollViewer > StackPanel`, senza viewport vincolate né
> virtualizzazione. Il resoconto sotto descrive la scelta originale e resta valido per capire *perché*
> esisteva — utile se in futuro i volumi di VERIFICHE dovessero crescere abbastanza da giustificarla
> di nuovo. **`HomeView` non è stata toccata**: la sua virtualizzazione (§3.6 dello Sprint 2) resta
> attiva.

**Problema (a monte della scelta originale).** I tre `DataGrid` stavano dentro `ScrollViewer > StackPanel`. Uno `StackPanel` concede ai
figli **altezza infinita**: nessuna griglia riceveva una viewport vincolata, quindi la virtualizzazione
WPF **non poteva attivarsi a prescindere dalle proprietà impostate**. Ogni riga di ogni griglia veniva
materializzata come `DataGridRow` completa di celle e `TextBlock`, e lo stesso valeva per i tre
`ItemsControl` del riepilogo.

**Correzione.**
- `ScrollViewer` + `StackPanel` esterni sostituiti da una `Grid` con righe `Auto / Auto / *`.
- Le tre sezioni di flotta stanno in una `Grid` interna a righe `Auto` (intestazione) + `*` (griglia,
  `MinHeight="120"`): ogni griglia ha ora una viewport propria e scorre per conto suo.
- Nuovo stile condiviso `VerificheGridStyle` con `ScrollViewer.CanContentScroll="True"`
  (era `False`, ed era quello a disattivare la virtualizzazione), `EnableRowVirtualization="True"`,
  `VirtualizingPanel.IsVirtualizing="True"`, `VirtualizationMode="Recycling"`.
  `ScrollUnit` resta il default **`Item`**: con la colonna "Avaria" a testo mandato a capo le righe
  hanno altezza variabile, e lo scorrimento per riga mantiene stabile la maniglia della barra.
- I tre elenchi del riepilogo usano `RiassuntoListStyle`, che fornisce loro via `ControlTemplate` uno
  `ScrollViewer` con `CanContentScroll="True"` e un `VirtualizingStackPanel` (un `ItemsControl` nudo
  non ha viewport e quindi non può virtualizzare). Il contenitore ha `MaxHeight="260"`: sotto quella
  soglia si dimensiona sul contenuto **esattamente come prima**, oltre fornisce la viewport vincolata.
- Definizioni di colonna e stili delle celle sono invariati; la duplicazione delle proprietà comuni
  delle tre griglie è stata fattorizzata in un unico stile.

**Impatto visivo accettato:** la pagina non è più un unico documento scorrevole ma tre aree con barra
di scorrimento propria; lo scorrimento delle griglie è per riga anziché a pixel.

---

## 5. Invarianti & Regole Critiche

> **Rompere una di queste significa rompere il lavoro quotidiano del tecnico.**

### 5.1 Nomenclatura — è un contratto, non una convenzione
```
Cartella LOG/DUMP :  SR{ticket} {LOG|DUMP} {tipo} {loco} {sw} {ddMMyy} {utente}
Cartella madre    :  {tipo} {treno}       (fallback: {tipo} {loco})
PDF principale    :  [ND ]FL SR{t1}[ - SR{t2}] {tipo} {loco} IMC AV Milano {ddMMyy} {utente}.pdf
PDF checklist     :  NdL … .pdf   oppure   Checklist {nomeTxt} {tipo} {loco} IMC AV Milano {data} {utente}.pdf
PDF non conformità:  NC … .pdf    (ticket incrementato di +1 per ogni NC successivo)
Oggetto email     :  CHIUSURA TICKET {tickets} {tipo} {locos} IMC AV Milano {data} {utente}
```
- La **data è sempre `ddMMyy`** (6 cifre) ed è il perno di quasi tutti i parser: molti algoritmi
  localizzano la data con `\b\d{6}\b` e poi ricavano loco e utente per **posizione relativa**.
- I separatori sono **spazi singoli**. `EmailService` normalizza gli spazi multipli nell'oggetto,
  ma i parser sui nomi di cartella no.
- Il marcatore `" LOG "` / `" DUMP "` è cercato **con gli spazi**: senza, il parsing fallisce.

### 5.2 Lo scostamento `I-F` / `FH`
Ricorre in **almeno 8 punti indipendenti** (`EmailService`, `TrainViewHelper`, `ChiusuraTicketDialog`, …):
```csharp
int locoStartIndex = 3;                       // o 1, a seconda del contesto
if (parts[3] è "I-F" oppure "FH") locoStartIndex = 4;   // il token in più sposta tutto
```
Qualunque modifica al parsing va replicata in **tutti** i punti, o le flotte I-F/FH si rompono in silenzio.

### 5.3 Alias dei nomi treno — non unificarli senza una mappa esplicita
| Contesto | Valore |
|---|---|
| ComboBox modulo Excel | `E404P`, `ETR700`, `ETR1000 / 1000FH`, `ETR1000 I-F` |
| Chiave `destinatari.json` | `E404P`, `ETR700`, `ETR1000`, `ETR1000IF`, `ETR1000FH` |
| Colonna `tipo` in `flotte` | `E404P`, `ETR700`, `ETR1000`, `ETR1000 I-F`, `ETR1001FH` (**verificato sul `.db` reale**) |
| **Nomi di sottocartella su disco** | `ETR1000`, **`ETR1000IF`** (attaccato, ≠ dal `tipo` in `flotte`), `ETR700`, `E404P` — vedi §6.1-quater per i nomi reali completi |
| Cartelle di rete | `ETR1001`, `ETR1000`, `1000FH`, `ETR1000_1001`, `E404P`, `ETR500`, `E404`, … |

> ⚠️ **Le etichette della ComboBox di Excel non compaiono mai come tali sui nomi di cartella.** Due
> delle quattro (`ETR1000 / 1000FH` e `ETR1000 I-F`) non corrispondono ad alcun token su disco: usarle
> come token letterale in un pattern è il difetto corretto nello Sprint 3 (§6.1-quater). La traduzione
> etichetta → token reali vive in **`ExcelFolderParser.GetDiskTokens`**: ogni nuovo codice che debba
> cercare un treno dentro un nome di cartella deve passare da lì, non interpolare `SelectedTrain`.

#### 5.3-bis `ETR1000`, `ETR1000FH` ed `ETR1000IF` sono TRE TRENI DISTINTI

Confermato dal committente (Sprint 3). Non è una sfumatura terminologica: quasi tutta l'applicazione
li tratta già come flotte separate, ed **è il solo modulo EXCEL a raggrupparne due** — per una ragione
precisa, non per svista.

| Modulo | ETR1000 | ETR1000FH | ETR1000IF |
|---|---|---|---|
| EMAIL (dallo Sprint 58, §6.1-septuagies-bis) | `FlotteEmail.Etr1000` → Chiusura Ticket diretta | `FlotteEmail.Etr1001Fh` → Chiusura Ticket diretta | `ETR1000IFView` (Chiusura Ticket, Scadenze Francesi) |
| `destinatari.json` | `ETR1000` | `ETR1000FH` | `ETR1000IF` |
| `shortcuts.json` | `ETR1000` | `ETR1000FH` | `ETR1000IF` |
| VERIFICHE (cartelle Hitachi) | `Interventi ETR1000` | `Interventi ETR1000FH` | `Interventi ETR1000IF` |
| `flotte`, colonna `tipo` | `ETR1000` (116 righe) | `ETR1001FH` (2 righe) | `ETR1000 I-F` (18 righe) |
| Nome nelle cartelle su disco | `ETR1000` | `ETR1001FH` | `ETR1000IF` (attaccato) |
| **EXCEL** | \| ← **stesso Report Interventi**, voce `ETR1000 / 1000FH` → \| | | `ETR1000 I-F` (report proprio, `maxCol` 24) |
| Voce nel menu ROTABILE del report | `ETR1000` | `ETR1001FH` | *(assente: foglio separato)* |

**Regola operativa.** In EXCEL, ETR1000 e FH condividono report, cartella Hitachi
(`SSB_SST - Interventi ETR1000`) e opzioni del form: la voce unica di ComboBox è **corretta**, non va
divisa. La I-F resta separata. **Ma condividere il report non significa essere lo stesso rotabile:**
il campo `ROTABILE` deve riportare il treno reale della cartella, non l'etichetta — vedi §6.1-quater,
punto "ROTABILE".

La normalizzazione vive in `HomeViewModel.AreTrainTypesCompatible` / `ResolveTrainTypePath`, in
`ExcelViewModel.MatchesTrain` e in `ExcelFolderParser.GetDiskTokens`.
**`ETR1000 / 1000FH` deve escludere** Italia/Francia/ITA-FRA/1000IF/I-F: le due voci portano a report
Excel con `maxCol` diverso (24 contro 27, §5.4) e a cartelle Hitachi diverse, quindi confonderle
significa scrivere nel report sbagliato. Coperto da test (`ExcelFolderParserTests`) in **entrambe** le
direzioni.

**Preferire `LogDumpFolderName.TryParse` a qualunque nuovo regex** per estrarre campi da un nome di
sottocartella: localizza per posizione e non dipende da alias né etichette. Chiamanti migrati finora:
`PdfView` (Sprint 1) ed `ExcelViewModel` via `ExcelFolderParser` (Sprint 3).

### 5.4 Excel — mai riscrivere il file con ClosedXML
Il "Report Interventi" aziendale contiene formattazione condizionale, convalide dati e named range.
**La scrittura deve restare su Excel Interop.** ClosedXML è ammesso **solo in lettura**.

> ✅ **Ora verificata da test, non solo dichiarata** (Sprint 5, §6.1-septies). Misurato: ClosedXML
> **non** elimina il VBA (timore infondato), ma **riscrive l'intero pacchetto** aggiungendo parti che
> il file non conteneva (`docProps/app.xml`, `xl/calcChain.xml`, `xl/theme/theme1.xml`, metadati di
> pacchetto). Un salvataggio ClosedXML sul percorso del report farebbe fallire
> `ReportInterventiWriterTests`. Per scrivere senza Excel esiste `ReportInterventiWriter` (OpenXML
> chirurgico, tocca il solo `<sheetData>`), che **non** sostituisce Interop come percorso predefinito.
>
> ⚠️ **Rischio che Interop non elimina:** scrivendo *oltre* l'ultima riga coperta dagli intervalli,
> convalide (`C2:C100`), formattazione condizionale, `autoFilter` e range di tabella **non si
> estendono da soli** alla riga nuova. Non è corruzione del file, ma la riga resta priva di quelle
> regole — da verificare sul report reale (punto 23 di §7.1).
Le colonne del form partono da **B (indice 2)**; l'intestazione è sulla **riga 1**.
`maxCol` = 24 per `ETR1000 I-F`, 27 per gli altri.

### 5.5 Outlook — il corpo va inserito *dentro* la firma
`mailItem.GetInspector` **deve** essere invocato per forzare Outlook a generare la firma in `HTMLBody`.
Il corpo generato va poi inserito subito dopo il tag `<body …>` della firma
(`MergeBodyWithSignature`), **non** concatenato prima: altrimenti la firma finisce in testa all'email.
`Display(false)` apre la bozza **senza inviarla** — l'invio resta sempre un'azione manuale dell'utente.

### 5.6 `LOG & DUMP in rete` — non creare mai cartelle
`HomeViewModel.OnLogDumpRete` risolve **solo cartelle esistenti** in rete
(`FindExistingLocoFolder`, `FindExistingTargetSubfolder`). Se non le trova, **salta il file e lo
segnala**. Non deve mai creare struttura sul percorso di rete condiviso.

### 5.7 Rinomina PDF — deve restare atomica
`PdfView.BtnRinomina_Click` esegue la rinomina in **due fasi** (tutti i file → nome temporaneo con GUID,
poi temporaneo → nome finale) per gestire gli scambi di nome. Prima verifica che le destinazioni
calcolate non contengano duplicati. **Non semplificare in una passata sola.**

### 5.8 Cache e stato
- `MainWindow` mantiene **una sola istanza** per vista di primo livello: i ViewModel vivono per tutta
  la sessione e i loro timer/sottoscrizioni non vengono mai rilasciati (accettabile solo grazie a questo).
  Vale anche per le viste di **SVILUPPO**: sopravvivono alla chiusura della loro finestra (§6.1-quinquagies-bis).
- `info_ticket.json` è il ponte fra il modulo EMAIL e l'autocompilazione del modulo EXCEL:
  è scritto sia da `ChiusuraTicketDialog.SaveCache()` sia da `EmailService.SaveCacheJson()`.
- `AppConfig.Initialize()` **deve** essere chiamata prima di ogni altra cosa in `App.OnStartup`, e
  comunque **prima di qualunque `await`**. ⚠️ **`App.xaml` non deve avere `StartupUri`**: con un
  `OnStartup` asincrono WPF apre quella finestra quando `OnStartup` *ritorna*, cioè al primo `await`,
  prima dell'inizializzazione. È il difetto che ha rotto la 2.0.0 distribuita (§6.1-tricies-semel).
  `MainWindow` si crea a mano, in fondo a `App.AvviaAsync`.
- **La X non chiude l'applicazione** (§6.1-quadragies-octies): nasconde `MainWindow` nell'area di
  notifica. L'uscita vera è "Esci definitivamente" dal menu dell'icona. Tre regole da non rompere:
  la chiusura dell'utente si intercetta su `WM_SYSCOMMAND`/`SC_CLOSE`, **mai** con `Closing` +
  `e.Cancel` (bloccherebbe auto-update, reset a fabbrica e logoff); `ShutdownMode` resta
  `OnMainWindowClose`; ogni rilascio di risorse all'uscita va in `App.OnExit`, non nel gestore del
  menu, perché è l'unico punto attraversato da **tutti** i percorsi di uscita.
- **VERIFICHE ha un ViewModel solo, vivo dall'avvio** (`VerificheViewModel.Corrente`,
  §6.1-quadragies-novies): la vista **non** deve tornare a crearlo nello XAML
  (`<UserControl.DataContext>`), o il monitoraggio in tempo reale girerebbe su un'istanza diversa da
  quella a video. Le collezioni `VerificheList*` **non** si svuotano mai (`Clear()`): le aggiorna
  `VerificheDiff.Applica`, e possono contenere righe `StatoVisivo = Rimossa` (le barre rosse, per
  qualche secondo). Chi legge le verifiche da fuori passa da `GetVerificheForFleetStatic`, che le
  esclude. Un file Excel sorgente non si apre mai per il parsing: si copia in memoria con
  `Core.LetturaFileCondivisa`.
- **Le variazioni viaggiano sul bus** (`Core.Eventi.EventBus.Predefinito`, §6.1-quinquagies): niente nuovi
  `static event`, niente timer che interrogano disco o database. Chi si sottoscrive per un tempo limitato
  conserva l'`IDisposable` e lo rilascia (vista: `Unloaded`/`Dispose`; dialog: `Closed`); una vista in cache
  che tiene sottoscrizioni implementa `IDisposable`, e `MainWindow.OnClosed` la rilascia. Una nuova fonte di
  dati esterna va sorvegliata con un watcher e una firma (`Core.Sorgenti.SorveglianzaConFirma`), non con un
  controllo periodico. Una lista legata alla UI si aggiorna con `SincronizzazioneCollezione`, non con
  `Clear()`.

### 5.9 Regole di lavoro sul codice
- Il codice, i commenti e i messaggi utente sono **in italiano**. Mantenere la lingua.
- I `MessageBox` con testo esatto fanno parte del comportamento atteso: non riformularli.
- Diversi `catch { }` sono **silenziosi di proposito** (parsing best-effort su nomi di cartella
  imprevedibili). Non convertirli in errori visibili senza motivo.
- `Nullable` e `ImplicitUsings` sono abilitati. La build deve restare a **0 warning**.
- **Nessun dato personale nei file tracciati** (il repository è pubblico): mai indirizzi email reali, nomi di
  colleghi o percorsi `C:\Users\<nome>`. Nei test e negli esempi: `@example.com`, cognomi inventati, `C:\Users\tecnico`.
  Gli indirizzi reali stanno solo in `destinatari_predefiniti.json` ed `emails.db` nella cartella SharePoint condivisa,
  mai nel repository né nell'eseguibile (§6.1-sexagies-quinquies).

### 5.10 `BuildHtmlBody` — sezione LOG/DUMP nel corpo della Chiusura Ticket, per treno

Nel ramo standard (non "Log Dump" puro) di `EmailService.BuildHtmlBody`, l'array `targetTrains`
decide quali flotte mostrano, subito dopo "con la presente vi invio la chiusura del ticket in
oggetto.", il paragrafo "Confermo l'inserimento in rete dei seguenti files:" con l'elenco delle
cartelle LOG/DUMP lette da `GetLogAndDumpFolders` (`allFolders`, LOG e DUMP unite e ordinate).

**Da una modifica operativa di cantiere (Sprint successivo a §6.1-vicies), E404P (ETR 500) è incluso
in `targetTrains` esattamente come ETR700/ETR1000/ETR1000FH/ETR1000I-F.** Prima, la conferma
Log & Dump per l'E404P arrivava **solo** come email separata (`actionType == "Log Dump"`, elenco
puntato invece che frase + elenco): ora la Chiusura Ticket E404P include la stessa sezione, con lo
stesso testo e formato di ETR700/ETR1000 — se in `LOG & DUMP` esistono sia la cartella LOG sia la
DUMP per il treno, compaiono entrambe (`<b>LOG…</b><br><b>DUMP…</b>`); se ne esiste solo una, compare
solo quella. Coperto da `EmailServiceHtmlGoldenTests` (`BuildHtmlBody_ChiusuraTicket_E404P_*`).

**Bottone "Log Dump" rimosso da `E404PView`** (era l'unico chiamante che passava
`actionType: "Log Dump"`): il tecnico ora genera una sola email da "Chiusura Ticket", non più due.
Il ramo `actionType == "Log Dump" && trainType == "E404P"` in `BuildSubject`/`BuildHtmlBody`
(oggetto "LOG E DUMP in rete…", corpo a elenco puntato, nessun allegato PDF) **resta nel codice**,
irraggiungibile dalla UI ma ancora testato (`EmailServiceHtmlGoldenTests`/`EmailServiceBuildSubjectTests`,
casi `"Log Dump"`) perché `EmailService.GenerateChiusuraTicketEmail` accetta `actionType` come
parametro generico riusato anche da `TrainViewHelper.GenerateScadenzaEmailWithDialog` (a sua volta tolto
nello Sprint 58 con i pulsanti di scadenza, §6.1-septuagies-bis; resta `GenerateScadenzaEmailDirect` per le
Scadenze Francesi): non è stato rimosso per non essere una rimozione più ampia di quanto richiesto. I destinatari di **"Chiusura Ticket" per E404P** in `DestinatariManager.GenerateDefaultConfig` sono
stati aggiornati per assorbire l'audience che riceveva la vecchia email "Log Dump" separata:
A: la casella di analisi diagnostica ETR500; Cc: la casella di servizio ISCOT IMC AV Milano, il
supporto ADV e quattro referenti Hitachi Rail (gli indirizzi, da §6.1-sexagies-quater, stanno in
`destinatari_predefiniti.json`, fuori da Git; forniti e
**confermati esplicitamente** dall'utente — l'indirizzo A della casella ETR500, con una
"a" in più prima di "sts", è **intenzionale** e diverso non per refuso da quello
della voce "Log Dump" sottostante). La voce `ActionName = "Log Dump"` resta nel default config,
invariata e ora irraggiungibile dal codice (§ sopra), quindi il suo destinatario non riceve più
nulla.

> ⚠️ Questo aggiornamento tocca solo il default generato dal codice (`GenerateDefaultConfig`), letto
> unicamente se **non** esiste già `%APPDATA%\PersonalAutomationTool\destinatari.json` — su questa
> macchina di sviluppo il file non esiste (verificato). Se l'app è già stata avviata altrove con un
> `destinatari.json` reale su disco, questa modifica al codice **non** lo tocca (per design, vedi
> `AppPaths.TrasferisciFileMancanti`): i destinatari di "Chiusura Ticket" per E404P vanno aggiornati
> lì manualmente o dalla schermata Destinatari Mail dell'app.

### 5.11 Siti — `IMC AV Milano` e `IMC Fiorenza` non condividono nulla

Decisione del committente (`AUDIT_SITI.md`, 18/12/2026, supera la rev2 di `DESIGN_CANTIERI.md`): né database, né
tabelle, né logica, né stato in memoria, né Event Bus, né configurazioni, né cartelle, né thread o watcher. Isolamento
prima del riuso: se Fiorenza ha bisogno di qualcosa che Milano ha già, se ne fa una copia nel suo sito.
- **La shell** (`PersonalAutomationTool.Shell`) è neutra: finestra, ComboBox, `GestoreSiti`, contratto `ISiteModule`/
  `ISiteHost`, `global_prefs.json`, tema, centro notifiche, icona di sistema, istanza singola, helper tecnici. Non
  conosce flotte, treni, tabulati né cartelle di un sito. Non importa mai un sito.
- **Un sito** è un `ISiteModule` registrato in `Composizione/SiteRegistry.cs`, che ne crea uno nuovo a ogni
  attivazione. Milano è il progetto `PersonalAutomationTool.Sites.ImcAvMilano` (namespace
  `PersonalAutomationTool.Sites.ImcAvMilano.*`); Fiorenza è il progetto `PersonalAutomationTool.Sites.ImcFiorenza`
  (`Dati/`, `Pagine/`, `Turni/`). I due referenziano solo la shell e non si importano a vicenda; l'host li nomina solo in
  `SiteRegistry` e `MigrazioneSiti`. Ogni oggetto di runtime
  (servizi, orologio, viste, profilo) nasce in `AttivaAsync` e muore in `DisattivaAsync`/`DisposeAsync`.
- **Cambio di sito** (`GestoreSiti.CambiaAsync`), in quest'ordine: rifiuto se c'è `OperazioneInCorso` → conferma se
  `ModificheNonSalvate()` → `DisattivaAsync` e `DisposeAsync` del vecchio → `global_prefs.json` → `AttivaAsync`
  del nuovo → finestra. Nessuna pagina sopravvive al cambio.
- **Servizi in background di Milano**: si registrano in `ServiziMilano.Crea` (un `ContestoServizi` per attivazione).
  Un'operazione che non va interrotta si segna con `OperazioniMilano.Segna("…")`.
- **Notifiche**: un sito chiama `ISiteHost.Notifica`; il prefisso `[IMC AV Milano]`/`[IMC Fiorenza]` lo mette la shell.
- **File**: ogni file di un sito sta in `%LOCALAPPDATA%\iscot-autotool\sites\<id>\` (`ISiteHost.CartellaSito`).
  `global_prefs.json` contiene solo `SchemaVersion`, `ActiveSiteId` e `Tema`.
- **Database**: `train_software.db` ed `emails.db` stanno in `sites\imc_av_milano\database\` (Blocco 3). Fiorenza ha
  `sites\imc_fiorenza\database\imc_fiorenza.db` (Blocco 4), creato alla sua prima attivazione. I treni di Fiorenza
  non vanno mai nella tabella `flotte` di Milano.
- **Schema di Fiorenza**: `DatabaseFiorenza.Schema` è un elenco di passi numerati (`PassoSchema`), la versione sta in
  `PRAGMA user_version`. Per una colonna o una tabella nuova si aggiunge un passo in fondo, **mai** si modifica un passo
  già distribuito. Ogni passo gira in una transazione con l'aggiornamento della versione. Le connessioni sono senza
  pool e con le chiavi esterne attive (`DatabaseFiorenza.ApriConnessione`). Un file a una versione più recente, o che
  non è un database, non si tocca: Fiorenza parte lo stesso e lo dice nelle Impostazioni. Seed e rubrica
  SharePoint partono solo con Milano, nella sua `AttivaAsync`.
- **Software dei treni di Fiorenza** (tabella `flotte`, dati iniziali in `Dati/flotte_iniziali.sql`): vince la versione **più
  recente** che il treno ha montato, mai la più frequente; `ELO` sta su ETR421 ed ETR521-S1, `STB REGIONAL` solo su
  ETR521, e le due famiglie non si confrontano. Una colonna sola, scritta com'è nel report. Regole in §6.1-octogies-semel.
- **Migrazione** (`Composizione/MigrazioneSiti`, all'avvio, prima di attivare un sito): `MigrazioneMilano` copia e
  verifica (SHA-256 per i file, API di backup di SQLite + `integrity_check` + righe per tabella per i database),
  `MigrazioneFiorenza` copia il profilo. Gli originali vanno in `archivio_pre_siti\<data>\` solo se entrambe riescono:
  mai cancellati. Se una copia non riesce, Milano usa l'originale nella radice per quella sessione
  (`PercorsiMilano.FileRimastiInRadice`) e riprova al prossimo avvio. Il marcatore è `sites\imc_av_milano\.migrazione.json`
  (versione 2).
- **Statici di Milano**: `StatoMilano.Azzera()` in `DisattivaAsync` (bus e registro attività nuovi, singleton e cache a
  null). Uno statico nuovo di Milano va aggiunto lì e al suo test (`StatoMilanoTests`). Fiorenza non ha statici
  modificabili.
- **Log di un sito** (Blocco 5, Z4): le anomalie e le tracce diagnostiche di un sito attivo vanno in
  `sites\<id>\logs\anomalie.log`, con un `RegistroAnomalie` della shell creato sulla cartella del sito. Nel codice di
  Milano si scrive `AnomalieMilano.Registra(...)` / `RegistraDiagnostica(...)`, **non** `CrashReporter.RegistraAnomalia`:
  acceso per primo in `AttivaAsync`, spento per ultimo in `StatoMilano.Azzera`, fuori da un'attivazione scrive in
  `crash.log`. Fiorenza usa il suo `_anomalie`. In `crash.log` restano i crash del processo, la shell e la migrazione
  all'avvio (`MigrazioneMilano` chiama `CrashReporter` di proposito: gira prima che un sito sia attivo).
- **Sviluppo**: una pagina per sito con la sua password. Mentre è a video il titolo della finestra è
  `Personal Automation Tool — Sviluppo — <sito>`; al cambio di sito la shell la blocca prima di `DisattivaAsync`.
- **Dove va un file nuovo** e come aggiungere un sito: `ARCHITECTURE_SITES.md`. Le guardie sono in
  `Tests/Architettura/ArchitetturaSitiTests.cs`: riferimenti fra progetti e assembly, termini vietati (Milano non
  nomina Fiorenza; Fiorenza non usa namespace, tipi, cartella o file di Milano; la shell non nomina siti né dominio;
  l'eseguibile nomina i siti solo in `SiteRegistry`, `MigrazioneSiti` e nel suo `.csproj`), statici, watcher e timer di
  Fiorenza. Se una fallisce si sposta il codice, non si aggiunge un'eccezione.
- **Colori delle flotte**: `ColoriFlotte` di Milano (pennelli congelati), non il tema della shell.
- **Nei test**: siti finti in `Tests/Shell/SitiDiProva.cs`. La cartella dati è sempre quella temporanea di
  `CartelleDiProva` (`CartellaDati.RadiceSostitutiva`). Un test che sostituisce il bus di `AppWatcher` usa
  `AppWatcher.BusSostitutivo` e lo rimette a `null`. Chi tocca gli statici di Milano sta nella collezione `CollezioneStatoGlobaleLogDump`.

---

## 6. Roadmap per le Prossime Sessioni

> **Premessa che guida le priorità (invariata dalla sessione precedente):** il rischio principale di
> questa applicazione non è il crash, è l'**output silenziosamente sbagliato**. Se un parser
> posizionale sbaglia a estrarre il locomotore da un nome di cartella, non esplode niente: parte
> un'email a Hitachi con la loco sbagliata, o si scrive una riga errata nel Report Interventi
> aziendale. I numerosi `catch { }` best-effort rendono questo scenario invisibile. È un rischio di
> processo, non di software, e detta l'ordine di tutto quello che segue.

### 6.1 Sprint 1 — Core Parsing & Test Suite — **avviato in questa sessione**

Primo sprint della roadmap in §6.2 (interventi 1.1 + 2.2, più due quick win a rischio pressoché
nullo). Obiettivo: creare l'infrastruttura di test che oggi manca del tutto, e cominciare a
sostituire — un chiamante alla volta, verificando ogni volta prima di procedere — gli otto punti
indipendenti che ridecodificano la stessa grammatica di nomi cartella.

- [x] **Progetto `PersonalAutomationTool.Tests`** aggiunto alla soluzione (xUnit,
      `Microsoft.NET.Test.Sdk`, `TargetFramework=net10.0-windows` senza `UseWPF`: zero dipendenza
      da WPF, per costruzione — dimostra che la logica estratta è davvero indipendente dalla UI).
      `ProjectReference` verso `PersonalAutomationTool.csproj`.
- [x] **`LogDumpFolderName`** (`core/Naming/LogDumpFolderName.cs`) — record immutabile con
      `TryParse(folderName, knownTypes, out result)` e `Format()`, per il formato di sottocartella
      `SR{ticket} {LOG|DUMP} {tipo} {loco} {software} {ddMMyy} {utente}`. Copre **solo** questo
      formato (non la "cartella madre" `{tipo} {treno}`, non il nome dei file ZIP spostati in
      rete: sono grammatiche diverse, vedi il commento XML del tipo). La gestione dello scostamento
      `I-F`/`FH` non richiede più codice ad hoc con indici posizionali: basta passare l'elenco dei
      `tipo` noti (da `flotte`) **ordinato per lunghezza decrescente**, e il confronto
      `StartsWith(tipo + " ")` distingue correttamente `"ETR1000 I-F"` da `"ETR1000"` — verificato
      nella DB reale (`SELECT DISTINCT tipo FROM flotte` → `E404P`, `ETR700`, `ETR1000`,
      `ETR1000 I-F`, `ETR1001FH`: quest'ultimo, si noti, **non** è `"ETR1000FH"`).
- [x] **19 test Tier 1** in `LogDumpFolderNameTests.cs`, tutti su funzioni pure (nessun file
      system): casi standard per ognuna delle 5 flotte reali, il caso critico che distingue
      `"ETR1000"` da `"ETR1000 I-F"` quando la loco è puramente numerica, software multi-parola
      (`"04.01 HR"`, valore reale delle opzioni combo in `ExcelViewModel`), software vuoto che
      produce uno spazio doppio nel nome (artefatto reale, non di laboratorio — vedi sotto), tipo
      sconosciuto (fallback identico all'originale), elenco `knownTypes` vuoto o **in ordine
      sbagliato** (test che documenta la landmine invece di nasconderla), prefisso mancante, kind
      mancante o minuscolo, data non a 6 cifre, round-trip `Format()` → `TryParse()`.
      **Risultato:** 19/19 superati al primo colpo dopo la scrittura.
      **Scoperta della sessione, non ovvia prima di scrivere i test:** se il campo "Utente" viene
      lasciato vuoto in CARTELLE, `.Trim()` sull'intera stringa interpolata rimuove lo spazio
      separatore che la grammatica richiede dopo la data, e la cartella risultante **non è più
      analizzabile da nessun parser**, né quello originale né questo — non un bug introdotto qui, un
      limite preesistente del formato su disco, ora candidato esplicito per l'intervento 1.2.
- [x] **Migrazione pilota:** `PdfView.ParseLogFolderName` (con la sua classe di supporto
      `ParsedFolderInfo` e i due `[GeneratedRegex]` `LogFolderRegex`/`LogDateRegex`, usati solo lì)
      **rimossi**, sostituiti dalla chiamata a `LogDumpFolderName.TryParse`. Verificato con build
      pulita (0 warning) che il resto del file (`SrTicketRegex`, usata per l'incremento dei ticket
      sui file NC, non toccata) resta identico.
      **Gli altri 7 chiamanti restano invariati**: `HomeViewModel` (nome cartella madre — formato
      diverso, fuori scope), `EmailService.BuildSubject`/`GetLogAndDumpFolders`,
      `TrainViewHelper.ExtractLocosFromFolder` (3 varianti interne), `ChiusuraTicketDialog.PopulateLocos`,
      `ExcelViewModel` (diversi punti di `AutoFillReportFieldsAsync`). Vanno migrati **uno alla
      volta**, verificando sul campo prima di procedere col successivo — non in blocco.
- [x] **Quick win 2.3 (percorsi Hitachi in config), applicato in forma ridotta e mirata:**
      `core/HitachiPathsManager.cs` (stesso pattern di cache "testo validato su mtime+dimensione"
      già usato da `DestinatariManager`/`ShortcutsManager`) legge `hitachi_paths.json` e sostituisce
      la cartella Hitachi base per treno, prima **duplicata identica** in
      `ExcelViewModel.ExecuteSpostaReport` **ed** `ExecuteRiportaReport`. Verificato manualmente,
      riga per riga, che i valori di `hitachiDir` prodotti per le 4 flotte (ETR700, E404P,
      ETR1000/1000FH, ETR1000 I-F) siano testualmente identici a quelli hardcoded prima.
      **Deliberatamente NON estratta** la costruzione di `targetFolder`/`trainPrefix`: ha forme non
      uniformi da treno a treno (con/senza anno nel percorso, profondità diversa, maiuscole diverse
      — "OLD REPORT" vs "OLD Report"), e forzarla in un unico schema JSON avrebbe rischiato di
      introdurre una differenza sottile senza un beneficio proporzionato. Resta inline in C#, ora
      però a partire da un `hitachiDir` centralizzato.
      **Non toccati** (fuori scope di questo intervento): i percorsi di `VerificheViewModel`
      (`PollingRelativePaths`/`WatcherRelativePaths`) e la risoluzione della cartella di rete in
      `HomeViewModel.GetLogDumpReteBasePath`.
- [x] **Quick win 3.1 (polling Verifiche):** `VerificheViewModel._refreshTimer.Interval` da 5 s a
      60 s. I `FileSystemWatcher` (§2.5) restano il canale primario; il timer è solo un backstop
      per eventi persi — a 60 s svolge la stessa funzione con un dodicesimo dell'I/O su disco.

**Build/test alla chiusura dello sprint:** `dotnet build` sull'intera `.sln` → 0 errori; 0 warning
su `PersonalAutomationTool` e `PersonalAutomationTool.Tests` (i 2 warning NU1510 residui sono
preesistenti in `TestClosedXML`, scratch fuori scope). `dotnet test` → **19/19 superati**.

### 6.1-bis Sprint 2 — esecuzione della roadmap strategica, con scoping esplicito

Il committente ha chiesto l'esecuzione **completa e sistematica** di tutte le ~20 voci rimaste in
§6.2 (le 4 macro-aree), suddivisa in 4 fasi. Prima di eseguire alla cieca, è stato investigato a
fondo l'item dichiarato a più alta priorità (1.1, migrare i restanti 7 chiamanti di
`LogDumpFolderName`): l'investigazione ha rivelato che **non** è la continuazione meccanica dello
Sprint 1 che sembrava (vedi "Scoperte" più sotto). Su queste basi lo sprint è stato **rifocalizzato**
sul sottoinsieme eseguibile con lo stesso rigore dello Sprint 1 (verifica per blocco, build+test a
0 errori/0 warning), rimandando esplicitamente — con motivazione, non per pigrizia — tutto ciò che
richiede dati reali di validazione non disponibili in questo ambiente o decisioni di prodotto/UX
che spettano al committente. Vedi il ledger "Fatto / Rimandato" in fondo a questa sezione.

**Interventi completati:**

- [x] **1.4 — PID tracking Excel.** Reinterpretato in modo più stretto e più sicuro di "isolare in un
      processo separato" (che avrebbe richiesto una vera e propria architettura a due processi):
      snapshot di `Process.GetProcessesByName("EXCEL")` prima di `Activator.CreateInstance`, PID del
      nuovo processo ricavato per differenza (Excel non espone il proprio PID quando è invisibile).
      Nel `finally`, dopo i tentativi di `Quit()`/`ReleaseComObject` già presenti dalla sessione
      precedente, rete di sicurezza finale: se il processo tracciato è ancora vivo dopo un margine di
      3 secondi, viene terminato forzatamente (`Process.Kill()`).
- [x] **3.2 — `FlotteCache` (`core/FlotteCache.cs`).** Tabella `flotte` intera in memoria, invalidata
      su mtime+dimensione del file `.db` (stesso pattern dei JSON di configurazione). Migrati **tutti
      e 6** i punti che interrogavano `flotte` via SQL: `CartelleView` (×3: elenco tipi, treno da
      tipo+loco, software da tipo+loco), `VerificheViewModel.GetTrenoFromDatabase`,
      `PdfView.GetTipiFromDbAsync`, `EmailService.ResolveTrainAndSoftware` (×2, incluso il fallback
      con loco troncata). Ogni metodo di ricerca replica **esattamente** la query che sostituisce,
      comprese le differenze fra chiamanti — **solo** `FindTrenoByLoco` (che sostituisce la query di
      `VerificheViewModel`) applica il fallback numerico su `loco`, perché era l'unica delle sei query
      originali ad averlo; gli altri restano a confronto testuale puro. `CartelleView` non ha più
      bisogno di un proprio `DatabaseManager`: il campo e la sua inizializzazione sono stati rimossi.
- [x] **3.3 — Indici SQLite.** `CREATE INDEX IF NOT EXISTS` su `flotte(tipo, loco)` e `flotte(loco)`,
      idempotente, eseguito in `App.OnStartup` via `Task.Run` (fire-and-forget, non deve ritardare
      l'apertura della finestra). Con `FlotteCache` questi indici non servono più alle ricerche di
      questa sessione, ma restano utili a `DatabaseView`, che continua a interrogare SQLite dal vivo.
- [x] **2.1 — `PdfRenamePlanner` (`modules/pdf/PdfRenamePlanner.cs`).** Logica di
      `PdfView.BtnRinomina_Click` estratta in una classe statica pura: `CreatePlan(TrainCardModel,
      knownTypes, Func<string,int> getPdfPageCount) → PdfRenamePlan`. Zero dipendenza da WPF
      (`TrainCardModel`/`FolderItemModel` non ne hanno a loro volta). Concede a sé stessa **una sola**
      eccezione di I/O: `File.Exists` in lettura per rilevare conflitti su disco — indispensabile per
      decidere correttamente il piano — ma **non esegue mai scritture**: `File.Move`/`File.Delete`
      restano nell'esecutore (`PdfView`), unico punto che deve gestire fallimenti a metà operazione.
      `PdfRenamePlan` distingue tre esiti (`Error` con `Severity` Warning/Error — per non perdere la
      distinzione di icona/titolo del `MessageBox` originale —, `NothingToDo`, `Ready` con la lista di
      `(OldPath, NewPath)`), preservando **1:1** tutti i messaggi di errore originali.
      `PdfView.BtnRinomina_Click` è ora un esecutore sottile: chiama il planner, poi esegue il piano
      con lo stesso spostamento a due fasi (nome temporaneo → nome finale) di prima.
- [x] **2.4 — 11 test Tier 2 per `PdfRenamePlanner`** (`PdfRenamePlannerTests.cs`), su alberi di
      cartelle reali (`Directory.CreateTempSubdirectory`, ripulita a fine test): FL singolo, FL+NdL
      per pagine, FL+Checklist da file .txt, NC multipli con incremento ticket, i quattro casi di
      errore (nessun PDF, troppi non spuntati, nessuna cartella LOG, nome non analizzabile), il caso
      "nulla da fare" (nome già corretto), e il conflitto con un file di destinazione già presente su
      disco (vedi "Scoperte" per come quest'ultimo ha richiesto un `TrainCardModel` costruito a mano,
      non una scansione reale).
- [x] **2.5 — Golden-file test su `BuildHtmlBody`** (`EmailServiceHtmlGoldenTests.cs`).
      `EmailService.BuildHtmlBody` reso `internal` (era `private`) con `InternalsVisibleTo` verso
      `PersonalAutomationTool.Tests` in `AssemblyInfo.cs`: nessun altro cambiamento di superficie
      dell'assembly. Il valore atteso è stato **catturato dall'esecuzione reale** (non derivato a mano
      leggendo il codice), verificato manualmente, poi congelato. Due accorgimenti per evitare falsi
      positivi: il saluto (`DetermineSaluto`, dipende dall'ora corrente) è normalizzato prima del
      confronto; le locomotive di test usano matricole chiaramente inesistenti (99999, 88888) apposta
      — con matricole reali, un aggiornamento legittimo di `train_software.db` avrebbe fatto fallire
      il test per un motivo estraneo al suo scopo (vedi "Scoperte").
- [x] **3.6 — Virtualizzazione HomeView** (solo, **non** PassaggioConsegneView — vedi "Scoperte").
      Stesso pattern di `VerificheView` (§4.17): `CanContentScroll="True"`,
      `VirtualizingPanel.IsVirtualizing="True"`, `VirtualizationMode="Recycling"`, `ScrollUnit` a
      `Item` (default) per via del `RowDetailsTemplate` a righe di altezza variabile.
- [x] **3.7 — `DropShadowEffect` rimosso dalla navbar** (`MainWindow.xaml`, era item H, `Opacity=0.05`
      quasi impercettibile). **`BitmapScalingMode` deliberatamente non toccato**: l'intera app non ha
      **nessun** elemento `<Image>` (verificato via ricerca su tutti gli `.xaml`) — MaterialDesign
      usa icone vettoriali (`PackIcon`), PdfView usa emoji come testo. Cambiare quella proprietà
      sarebbe stato un no-op cosmetico spacciato per ottimizzazione: non applicato, non un intervento
      rimandato ma **valutato e scartato** perché non avrebbe fatto nulla.
- [x] **3.5 — Configurazione `PublishReadyToRun`** nel `.csproj`, dentro
      `<PropertyGroup Condition="'$(RuntimeIdentifier)' != ''">`: si attiva **solo** quando si
      pubblica specificando un RID esplicito (`dotnet publish -r win-x64`); `dotnet build`/`run`/`test`
      non passano mai un RID, quindi il blocco è verificato inerte per il lavoro quotidiano.
      `SelfContained` lasciato a `false` di default (framework-dependent): passare a `true` è una
      scelta operativa (come vengono aggiornate le macchine dei tecnici), lasciata esplicita a chi
      pubblica. Trimming **non** abilitato (XAML e `dynamic` verso Excel/Outlook usano riflessione).
      Non è stata eseguita una pubblicazione reale di verifica in questa sessione: da fare prima del
      primo rollout.
- [x] **2.7 (parziale) — `DatabaseManager._dbLock`** da statico a per-istanza (vedi §2.6/§2.7 sopra).
      **Non fatta** la parte più grossa dell'intervento (`DataTable` → record tipizzati): tocca
      trasversalmente una decina di punti (`CartelleView`, `DatabaseView`, `EmailService`,
      `VerificheViewModel`, `PdfView`...), è un refactor a sé, non un quick win — vedi "Rimandato".

**Scoperte della sessione** (emerse investigando/testando, non richieste esplicitamente):

1. **Bug latente in `ExcelViewModel.AutoFillReportFieldsAsync`, non corretto.** Il regex che estrae
   ticket/loco dalle sottocartelle (`new Regex($@"{SelectedTrain}\s*[-_]?\s*(\d{{3,4}})")`) usa
   **l'etichetta UI composita** `SelectedTrain` (uno fra 4 valori: `"E404P"`, `"ETR700"`,
   `"ETR1000 / 1000FH"`, `"ETR1000 I-F"`) come token letterale del pattern. Per
   `SelectedTrain == "ETR1000 / 1000FH"` questo non può **mai** trovare corrispondenza: nessuna
   sottocartella reale contiene la stringa letterale `"ETR1000 / 1000FH "` (le sottocartelle usano il
   `tipo` del DB — `"ETR1000"` o `"ETR1001FH"`, mai l'etichetta composita con lo slash). L'estrazione
   ricade quindi silenziosamente sui pattern di fallback generici (`StandaloneTicketRegex`/
   `StandaloneLocoRegex`), più deboli. **Non corretto in questa sessione**: sistemarlo bene
   richiederebbe provare i singoli `tipo` reali dietro l'etichetta composita, e non è stato possibile
   validare la correzione contro cartelle `LOG & DUMP` reali in questo ambiente. Candidato per una
   sessione futura con accesso a dati reali — vedi §6.3.
2. **Il ramo "conflitto con un file di destinazione già esistente" di `PdfRenamePlanner` (ed era già
   così nel `PdfView.BtnRinomina_Click` originale) è irraggiungibile con una scansione reale.** In
   `PdfView.LoadFolders`, **ogni** `.pdf` della cartella diventa per costruzione uno degli ingressi
   del piano (checked o unchecked): il suo percorso finisce quindi sempre fra gli `OldPath` delle
   operazioni pianificate, e il controllo `isOneOfOriginals` lo esclude sempre dal conflitto. Il test
   Tier 2 corrispondente (§6.1-bis, intervento 2.4) ha dovuto costruire il `TrainCardModel` a mano
   (non con una scansione reale) per esercitare questo ramo — dichiarando nel card un solo file
   mentre sul disco reale ne esiste anche un secondo, non dichiarato. Resta comunque una protezione
   reale contro una `TrainCards` non più allineata al disco (es. un aggiornamento di `AppWatcher` non
   ancora arrivato quando l'utente preme "Rinomina"): **non è codice morto da rimuovere**, è
   difensivo per uno scenario diverso da quello con cui era stato presumibilmente concepito.
3. **`PassaggioConsegneView` non può essere virtualizzata come `HomeView`/`VerificheView`.**
   `PassaggioConsegneView.xaml` (`RapportinoSheetBorder`) viene catturata **per intero** via
   `RenderTargetBitmap` in `PassaggioConsegnePdfExporter.ExportToPdf` per produrre il PDF del
   rapportino di turno. `ScrollViewer.CanContentScroll="False"` sui suoi 3 `DataGrid` non è quindi un
   controllo mancato: è ciò che oggi **garantisce** che tutte le righe (comprese quelle fuori
   viewport, incluse quelle aggiunte dall'utente — la tabella "Interventi" ha
   `CanUserAddRows="True"`) restino materializzate nell'albero visuale al momento dello scatto.
   Abilitare la virtualizzazione lì **tronca silenziosamente il PDF esportato** alle sole righe
   visibili a schermo in quel momento — l'esatto rischio di "output sbagliato in modo silenzioso" che
   guida le priorità di questo progetto. **Non toccata, con questa motivazione tecnica concreta**, non
   per genericamente "impatto basso" come nella valutazione precedente (item C, §6.4).

**Rimandato, con motivazione esplicita** (nessuno di questi è stato "dimenticato"):

| Voce | Perché rimandata |
|---|---|
| **1.1**, restanti 6 chiamanti di `LogDumpFolderName` | Vedi scoperta #1 e la nota su `TrainViewHelper` sotto: alcuni chiamanti hanno logica bespoke che già gestisce I-F/FH correttamente senza DB; altri (Excel) usano un'etichetta UI che non corrisponde a un `tipo` reale. Migrarli alla cieca senza nomi di cartella reali su cui validare è il rischio che questo progetto vuole evitare. |
| **1.2** — validazione preventiva in CARTELLE | Richiede decisioni di UX (quali controlli bloccano la creazione, che messaggio, dove appare) che spettano al committente, non un'implementazione unilaterale. |
| ~~**1.6 / 4.4** — health-check percorsi all'avvio~~ | **Fatto nello Sprint 17 (§6.1-undevicies)**, ma non "all'avvio": il committente ha specificato un pulsante on-demand in HOME, non un controllo automatico al lancio dell'app. |
| **1.7** — wrapper tipizzato su Outlook | Impatto già valutato **Basso** in §6.2; tocca `EmailService` **e** `PassaggioConsegneEmailService`; la parte più delicata (forzare Outlook a generare la firma via `Inspector`) è intrinsecamente legata a `dynamic`/COM e si presta male a un'interfaccia pulita senza perdere quel comportamento. Rapporto costo/beneficio sfavorevole rispetto al resto dello sprint. |
| **3.4** — `OpenXmlReader` SAX per Verifiche | Riscrittura del parsing di un percorso business-critical (alimenta l'autocompilazione di Passaggio di Consegne) senza un file Excel "Verifiche" reale su cui validare la nuova logica contro l'attuale (che gestisce ricerca euristica dell'header, merge di celle, ecc.). Rischio Medio già dichiarato in §6.2: non affrontabile alla cieca. |
| **Fase 3 per intero** (4.1 anteprima rinomine, 4.2 progress overlay, 4.3 annulla rinomina, 4.5 tastiera, 4.6 ricerca) | Sono **funzionalità nuove**, non ottimizzazioni: richiedono decisioni di prodotto/UX (layout del dialog di anteprima, semantica di annullamento, dove va la barra di ricerca) che questa sessione non ha. In particolare **4.3** ripropone le tabelle `renamer_config`/`renamer_queue`/`renamer_log`, residuo di una funzione mai completata di cui non è noto il progetto originale (§6.6): riusarle per un significato nuovo senza conoscerne l'intento è speculativo. |
| **2.7**, parte `DataTable` → record tipizzati | Tocca trasversalmente ~10 punti del codice (vedi sopra): un refactor a sé, non un quick win da infilare in coda a uno sprint già ampio. |
| Griglie di `PassaggioConsegneView` (3.6) | Vedi scoperta #3: motivo tecnico concreto (troncamento del PDF esportato), non solo "impatto basso". |
| `BitmapScalingMode` (3.7) | Vedi sopra: valutato e scartato, non rimandato — l'app non ha elementi `<Image>`, il cambiamento sarebbe un no-op. |

**Build/test alla chiusura dello sprint:** `dotnet build` sull'intera `.sln` → 0 errori; 0 warning su
`PersonalAutomationTool` e `PersonalAutomationTool.Tests` (i 2 warning NU1510 restano preesistenti in
`TestClosedXML`). `dotnet test` → **32/32 superati** (19 Tier 1 `LogDumpFolderName` + 11 Tier 2
`PdfRenamePlanner` + 2 golden-file `EmailService`).

### 6.1-ter Sprint 3 — debito dati residuo + Fase 3 (UX), con scelte di prodotto ricevute dal committente

Il committente ha aperto lo Sprint 3 chiedendo tre blocchi: 1) fix del regex `ETR1000 / 1000FH` in
`ExcelViewModel` (scoperta #1, §6.1-bis), 2) completamento di 2.7 (`DataTable` → record tipizzati),
3) l'intera Fase 3 (UX), questa volta con le decisioni di prodotto che in §6.1-bis mancavano — layout
del dialog di anteprima, semantica di "annulla", uso delle tabelle `renamer_*` — fornite direttamente
nella richiesta. **Blocco 1 non eseguito**: il messaggio di apertura sprint conteneva un placeholder
(`[INSERISCI QUI 2-3 ESEMPI REALI DI NOMI CARTELLA...]`) mai compilato. Indovinare il formato reale
della flotta ETR1000/1000FH sarebbe esattamente il rischio di "output silenziosamente sbagliato" che
guida le priorità di questo progetto (vedi premessa di §6): il fix resta bloccato, invariato da
§6.1-bis/§6.3. Blocci 2 e 3 completati.

**Blocco 2 — lettura tipizzata (intervento 2.7, completamento):**

- [x] **`DatabaseManager.Query<T>(string, Func<SqliteDataReader,T>, Dictionary?)`** — legge via
      `SqliteDataReader` e proietta ogni riga con `map`, senza mai materializzare un `DataTable`
      intermedio. Stessa politica di errore non distruttiva di `ExecuteQuery` (un errore SQL produce
      lista vuota, loggata su `Debug`, mai un'eccezione verso il chiamante).
- [x] **Scoperta preliminare che ha ridimensionato lo scope:** la stima "~10 punti" di §6.1-bis/§2.6
      era già superata da `FlotteCache` (§6.1-bis, intervento 3.2), che aveva consolidato 6 dei
      chiamanti diretti di `DatabaseManager.ExecuteQuery` (CartelleView ×3, VerificheViewModel,
      PdfView, EmailService ×2). Verificato con una ricerca su tutto il codice: i soli punti che
      ancora consumavano `DataTable` erano `FlotteCache.GetAll`, `RubricaDialog.LoadContactsFromDatabase`
      e `DatabaseManager.GetTableNames` — tutti e tre migrati a `Query<T>`.
- [x] **`DatabaseView` deliberatamente esclusa, con motivo tecnico** (stesso principio delle
      esclusioni già in §6.1-bis/§6.4, es. `BitmapScalingMode`): è un browser SQLite generico a schema
      arbitrario — l'utente sceglie la tabella da un ComboBox popolato a runtime, il `DataGrid` mostra
      ed edita colonne non note a compile time, `GetChanges`/`AcceptChanges` di `DataTable` è ciò che
      rende possibile l'editing in-place. Un record C# richiede una forma nota a compile time: forzarla
      qui eliminerebbe la funzione stessa della schermata (sfogliare *qualunque* tabella, comprese
      quelle aggiunte in futuro), non la migliorerebbe. `ExecuteQuery`/`DataTable` restano l'API
      corretta per questo solo punto, non un residuo dimenticato.
- [x] **Scoperta emersa scrivendo i test, non richiesta esplicitamente:** `flotte.treno` e
      `flotte.loco` sono colonne SQLite con storage class **INTEGER** (verificato con
      `PRAGMA table_info` sul `.db` reale spedito con l'app), non TEXT come si potrebbe assumere dai
      valori che contengono di solito. `SqliteDataReader.GetString()` lancerebbe un'eccezione su
      quelle colonne; il mapping usa `GetValue(i)?.ToString()`, che replica esattamente il
      comportamento (permissivo, senza assunzioni di tipo) di `DataRow["col"]?.ToString()` usato dal
      codice `DataTable` che questo intervento sostituisce. Coperto da un test dedicato
      (`DatabaseManagerTests.Query_ColonnaIntegerLetta_NonLanciaEProduceStringa`) apposta per non
      perdere questo vincolo in una futura modifica.
- [x] **5 test Tier 2** in `DatabaseManagerTests.cs`, su un vero file SQLite temporaneo
      (`Directory.CreateTempSubdirectory`, non il database di produzione): proiezione multi-riga,
      colonna INTEGER letta senza eccezioni, tabella inesistente → lista vuota (non eccezione),
      nessuna riga → lista vuota, `GetTableNames` sul nuovo `Query<T>`.

**Blocco 3 — Fase 3 UX (interventi 4.1, 4.2, 4.3), con le scelte di prodotto ricevute:**

- [x] **4.1 — Dialog di anteprima rinomine** (`core/Dialogs/RenamePreviewDialog.xaml(.cs)`). `Window`
      modale essenziale: `DataGrid` in sola lettura a due colonne ("Nome Attuale"/"Nuovo Nome",
      popolate con `Path.GetFileName` sui percorsi del piano già calcolato — il dialog non decide
      nulla, mostra solo l'esito di un planner esistente), pulsanti Conferma/Annulla. Helper statico
      `RenamePreviewDialog.Confirm(owner, operations, subtitle?)` per non duplicare la costruzione
      degli item nei 3 punti che lo richiamano. **Richiamato prima dell'esecuzione in:**
      `PdfView.BtnRinomina_Click` (dopo `PdfRenamePlanner.CreatePlan`, prima delle due fasi di
      `File.Move`) e in **entrambe** le operazioni di rinomina di HOME,
      `HomeViewModel.OnAggiornaTicket`/`OnAggiornaData` (non solo un sottoinsieme: sono le uniche due
      operazioni di HOME che rinominano cartelle). Per questo, la logica di calcolo di
      `OnAggiornaTicket`/`OnAggiornaData` è stata separata dall'esecuzione (stesso principio
      dell'intervento 2.1 dello Sprint 2 per `PdfRenamePlanner`): un primo `Task.Run` calcola la lista
      `(OldPath, NewPath)` senza scrivere nulla, il dialog la mostra, un secondo `Task.Run` esegue solo
      se confermato. **Comportamento invariato quando l'utente conferma**: stessi identici
      `Directory.Move`, nello stesso ordine, con lo stesso identico calcolo di "quali cartelle
      rinominare" del codice originale — l'unica differenza osservabile è il passaggio di conferma in
      più. `HomeViewModel` non ha una `Window` propria: usa pragmaticamente
      `Application.Current?.MainWindow` come owner, coerente con lo stile già presente nella stessa
      classe (i `MessageBox.Show` in `OnZip`/`OnElimina` sono già chiamati direttamente dal
      ViewModel, senza servizio di dialog — vedi §2.2, pattern "ibrido, non uniforme").
- [x] **4.2 — Overlay di progresso riutilizzabile** (`core/Controls/ProgressOverlay.xaml(.cs)`).
      Estratto dall'overlay originale di `ExcelView` (stessa grafica: `ProgressBar` circolare
      MaterialDesign + messaggio sotto), ora `UserControl` con due `DependencyProperty` (`IsBusy`,
      `Message`) invece di essere legato al `DataContext` di una singola view — funziona sia da
      binding MVVM (`IsBusy="{Binding IsLoading}"`, usato da `ExcelView`/`HomeView`) sia da
      assegnazione diretta in code-behind puro (`PdfView`, che non ha un ViewModel).
      `Report(current, total, verbo)` centralizza il formato "Elaborazione 3 di 12...". Applicato a:
      - `ExcelView` — sostituito l'overlay inline con il nuovo controllo, **zero cambi di
        comportamento visibile** (stessi colori, stessa struttura, ancora legato a
        `IsLoading`/`LoadingMessage` di `ExcelViewModel`, non toccati).
      - `HomeViewModel` — nuove proprietà `IsLoading`/`LoadingMessage` (stessa forma di
        `ExcelViewModel`, per coerenza); applicate a `OnZip` (conteggio sulle sottocartelle
        archiviate) e `OnLogDumpRete` (conteggio sui file ZIP processati) via `IProgress<(int,int)>`
        — cattura il `SynchronizationContext` della UI alla costruzione, quindi `Report()` dal thread
        pool marshalla automaticamente sul dispatcher, senza bisogno di `Dispatcher.Invoke` espliciti
        (vedi il debito tecnico su questo stesso rischio in §6.5). `OnElimina` usa l'overlay **senza
        conteggio** (solo messaggio "Eliminazione in corso..."): `Directory.Delete(path, true)` è una
        singola chiamata indivisibile, ed enumerare prima i file solo per calcolare un totale
        raddoppierebbe l'I/O senza un beneficio reale — scelta deliberata, non un conteggio dimenticato.
      - `PdfView.BtnRinomina_Click` — overlay guidato da code-behind (`LoadingOverlay.IsBusy`/`.Report(...)`),
        conteggio sui due passaggi del rinomina atomica (temporaneo, poi finale — §5.7, non semplificato).
- [x] **4.3 — Annulla rinomina** (`core/RenamerLog.cs`). Le tabelle `renamer_config`/`renamer_queue`/
      `renamer_log` esistevano nel `.db` ma non erano mai scritte da nessun modulo (residuo annotato in
      §6.6): usata solo `renamer_log`, con lo schema reale verificato via `PRAGMA table_info`
      (`id, ts, file_sig, old_path, new_path, template, result` — **nessuna colonna "batch"**). Design:
      tutte le righe scritte da una singola rinomina condividono lo stesso `ts` (timestamp al decimo
      di microsecondo, generato una volta per batch), che funge da chiave di raggruppamento;
      `template` porta la categoria (`PdfRename`/`HomeTicket`/`HomeData`), per poter filtrare l'ultimo
      batch di un tipo specifico — l'annulla di PDF non deve poter annullare per sbaglio l'ultima
      rinomina di HOME, e viceversa. `UndoLastBatch` inverte `new_path → old_path` (`File.Move` per
      `PdfRename`, `Directory.Move` per le due varianti di HOME) e ripulisce il batch dal log **solo
      se tutte** le operazioni sono state ripristinate senza errori — se anche una fallisce (percorso
      spostato o modificato fuori dall'app nel frattempo), il log resta intatto per un nuovo tentativo
      dopo correzione manuale, e l'errore è riportato per nome file. Pulsante "Annulla ultima
      rinomina" aggiunto sia in `PdfView` (annulla solo `PdfRename`) sia in `HomeView`
      (`AnnullaRinominaCommand`, annulla l'ultimo fra `HomeTicket`/`HomeData`). Ogni metodo pubblico
      accetta un `dbPath` opzionale (`null` → percorso reale) per permettere ai test di puntare a un
      file temporaneo invece del database di produzione — i chiamanti applicativi non lo passano mai.
- [x] **7 test Tier 2** in `RenamerLogTests.cs`: registrazione e rilettura di un batch, filtro per
      categoria (un batch `HomeTicket` non deve comparire cercando `PdfRename`), scelta del più
      recente fra più categorie richieste, annulla di un file (`File.Move` inverso + pulizia log),
      annulla di una cartella (`Directory.Move`, non `File.Move` — verificato esplicitamente),
      destinazione mancante (percorso rinominato già spostato altrove: errore descrittivo, log **non**
      ripulito), nessun batch da annullare (esito "non trovato", non un'eccezione).

**Cosa non è stato verificato in questa sessione (limite dell'ambiente, non del codice):** l'eseguibile
è stato avviato e resta in esecuzione senza eccezioni per alcuni secondi (verifica di startup), ma
senza un tool di automazione UI Windows non è stato possibile navigare a PDF/HOME/EXCEL e verificare a
schermo il dialog di anteprima, l'overlay con conteggio e il pulsante di annulla. **La checklist
manuale in §7.1 è stata estesa con i punti 16-18 per coprire esattamente questo** prima di considerare
lo sprint chiuso sul serio.

**Build/test alla chiusura dello sprint:** `dotnet build` sull'intera `.sln` → 0 errori, 0 warning
(stessi 2 NU1510 preesistenti in `TestClosedXML`). `dotnet test` → **44/44 superati** (32 di Sprint 1+2
+ 5 `DatabaseManagerTests` + 7 `RenamerLogTests`).

### 6.1-quater Sprint 3, coda — fix del parsing EXCEL (scoperta #1, **RISOLTA**)

Il committente ha fornito i nomi di cartella reali che mancavano da due sprint, sbloccando l'intervento
con priorità più alta della §6.3. **Non è stato necessario indovinare nulla:** i quattro esempi sono
stati usati direttamente come casi di test.

**Nomi reali di riferimento** (da conservare: sono l'unica fonte verificata del formato su disco per
questa flotta):
```
SR1234567 LOG  ETR1000   119 02.02CR3    230826 Ferraro
SR1234568 DUMP ETR1000   119 02.02CR3HR  230826 Ferraro
SR1234567 LOG  ETR1000IF 128 BISTANDARD  230826 Ferraro
SR1234567 DUMP ETR1000IF 128 BISTANDARD  230826 Ferraro
```

**Il difetto era più ampio di quanto documentato.** La scoperta #1 (§6.1-bis) citava solo
`"ETR1000 / 1000FH"`. Verificando contro i nomi reali risulta che **due** delle quattro etichette della
ComboBox erano rotte, non una:

| Etichetta ComboBox | Token cercato dal pattern originale | Forma reale su disco | Esito |
|---|---|---|---|
| `E404P` | `E404P` | `E404P` | funzionava |
| `ETR700` | `ETR700` | `ETR700` | funzionava |
| `ETR1000 / 1000FH` | `ETR1000 / 1000FH` (con lo slash) | `ETR1000` | **mai un match** |
| `ETR1000 I-F` | `ETR1000 I-F` (con spazio e trattino) | `ETR1000IF` (attaccato) | **mai un match** |

In entrambi i casi rotti l'estrazione ricadeva sui fallback generici `\b\d{7,8}\b` (ticket) e
`\b\d{2,4}\b` (loco), che prendono il **primo numero della lunghezza giusta ovunque si trovi nel
nome** — compresi i numeri dentro la versione software (`02.02CR3`) o la data. Su una cartella reale
`ETR1000IF 128 BISTANDARD` il fallback loco `\b\d{2,4}\b` restituiva `128` solo per fortuna
posizionale; su `ETR1000 119 02.02CR3` poteva restituire `02` — un numero di locomotore inesistente
scritto nel Report Interventi ufficiale, in silenzio.

**La correzione (`modules/excel/ExcelFolderParser.cs`, classe pura, zero WPF).** L'estrazione non parte
più dall'etichetta UI: usa **`LogDumpFolderName.TryParse`**, il parser condiviso già adottato da
`PdfView` nello Sprint 1 — questo è **l'ottavo chiamante migrato dell'intervento 1.1**, e il primo dopo
il pilota. Il parser localizza i campi per *posizione* nella grammatica
`SR{ticket} {LOG|DUMP} {tipo} {loco} {software} {ddMMyy} {utente}` e non ha quindi bisogno di sapere
quale voce di ComboBox è selezionata: il difetto di classe "etichetta UI usata come token di ricerca"
è eliminato alla radice, non aggirato.

- **`ETR1000IF` non è in `flotte`** (la tabella registra `"ETR1000 I-F"`, con spazio e trattino:
  verificato con una query sul `.db` reale, insieme agli altri quattro tipi — `E404P`, `ETR1000`,
  `ETR1001FH`, `ETR700`). Non è un problema e **non è stato necessario modificare il database**: per un
  tipo assente dall'elenco, `TryParse` ricade sul primo token, che in questa grammatica *è* esattamente
  il tipo cercato. Verificato dai test su entrambe le forme.
- **Due guardie sulla forma dei campi estratti** (`TryExtractTicketAndLoco` restituisce `null` se il
  ticket non è di sole cifre o la loco non è 2-4 cifre). Non sono ridondanti: `LogDumpFolderName` è più
  permissivo dei regex che sostituisce (accetta un ticket `\S+`), quindi senza guardie un nome anomalo
  produrrebbe ora un valore che prima veniva scartato — un cambiamento di comportamento silenzioso su
  dati imprevisti, cioè lo stesso genere di rischio che l'intervento vuole eliminare. Con le guardie il
  risultato è **identico a prima ovunque il vecchio codice funzionasse**, e corretto dove cadeva sul
  fallback.
- **Percorso di riserva conservato.** Per i nomi fuori grammatica la logica a regex preesistente resta
  invariata, ma il pattern del treno è ora costruito da `BuildLocoRegex` sui **token reali su disco**
  (con `Regex.Escape` su ciascuno — l'etichetta veniva prima interpolata grezza in un pattern) invece
  che sull'etichetta. Applicato ai **due** punti che avevano lo stesso difetto: il ciclo sulle
  sottocartelle (`minDigits: 3`) e la ricerca del campo "SN" (`minDigits: 2`). Le due soglie diverse
  dei chiamanti originali sono preservate, non uniformate.

**Tensione con la richiesta, risolta a favore dell'invariante — da sapere.** La richiesta affermava che
l'etichetta `ETR1000 / 1000FH` «corrisponde nei percorsi disco reali a `ETR1000` o `ETR1000IF`». Presa
alla lettera unirebbe due flotte che l'applicazione tiene **deliberatamente separate**: `MatchesTrain`
esclude già oggi `1000IF`/`I-F` da quell'etichetta e li assegna alla voce distinta `ETR1000 I-F`
(§5.3), le due voci portano a report Excel con un numero di colonne diverso (`maxCol` 24 contro 27,
§5.4) e a cartelle Hitachi diverse. Unirle farebbe scrivere righe nel report sbagliato — l'esatto
"output silenziosamente sbagliato" della premessa di §6. **La separazione è stata quindi preservata** e
ogni etichetta gestisce i propri token (`ETR1000 I-F` → `ETR1000IF`, che prima non funzionava: la
richiesta è soddisfatta nella sostanza, entrambe le forme sono ora riconosciute, ciascuna sotto la
propria voce). Un test dedicato blocca la regressione in entrambe le direzioni. **Se l'intenzione fosse
davvero unificare le due voci di ComboBox, è una decisione di prodotto separata** che tocca anche
`MatchesTrain`, `maxCol` e i percorsi Hitachi: va affrontata come tale, non come effetto collaterale di
un fix di parsing.

**ROTABILE — seconda correzione, emersa dal chiarimento sulle tre flotte (§5.3-bis).** Il campo
`ROTABILE` del report veniva compilato **dall'etichetta della ComboBox invece che dal treno reale**
della cartella: sotto la voce `ETR1000 / 1000FH` una cartella `ETR1001FH` otteneva il rotabile
`ETR1000` — valore sbagliato scritto nel Report Interventi ufficiale, in silenzio. Il ramo campo-libero
(non ComboBox) era peggio: scriveva letteralmente `"ETR1000 / 1000FH"`, slash incluso, che non è il
nome di alcun rotabile. Corretto con `ResolveActualTrainType` (il `tipo` realmente presente nei nomi
delle sottocartelle, via `LogDumpFolderName.TryParse`) e `SelectRotabileOption`, che sceglie l'opzione
della convalida dati corrispondente alla variante reale. Il confronto è per *marcatori di variante*
(FH / IF) e non per sottostringa, perché `"ETR 1000 FH"` contiene `"ETR 1000"`: senza questa
distinzione l'errore si verificava anche al contrario, assegnando la variante FH a una cartella
ETR1000 pura. **Nessuna regressione possibile:** se il foglio non offre un'opzione distinta per la
variante (report che elenca solo `"ETR 1000"`), la funzione restituisce `null` e valgono esattamente
i criteri di selezione preesistenti.

**Le opzioni reali del menu ROTABILE sono state confermate dal committente** (screenshot del foglio):
il Report Interventi ETR1000 espone **esattamente due voci, `ETR1000` e `ETR1001FH`**, senza spazi
interni e senza alcuna voce Italia-Francia (che ha il proprio foglio, `maxCol` 24). Questo rende il fix
**attivo e non inerte su dati reali**: prima entrambe le flotte ottenevano `ETR1000`, perché la
selezione prendeva la prima opzione contenente quella sottostringa. Da notare, verificato da un test
dedicato: `"ETR1001FH"` **non** contiene la sottostringa `"IF"` (non ha alcuna lettera `I`), quindi non
viene scambiata per la variante Italia-Francia; ed è riconosciuta come appartenente alla famiglia
ETR1000 tramite il token `ETR1001`, non `ETR1000`. Per un tipo I-F su questo foglio la funzione
restituisce `null` — meglio nessuna scelta che la voce `ETR1000`, che sarebbe il rotabile sbagliato.

**44 test Tier 1** in `Modules/Excel/ExcelFolderParserTests.cs`, tutti su funzioni pure: i 4 nomi reali
(ticket e loco, via `[Theory]`), tipo e `LOG`/`DUMP` sugli stessi 4, software non confuso con la loco,
esclusione delle forme I-F dall'etichetta non-I-F **e** viceversa, ordinamento dei token per lunghezza
decrescente, non-cattura della loco di una cartella I-F sotto l'etichetta non-I-F, invarianza di
`ETR700` (che già funzionava), nomi fuori grammatica → `null`, le due guardie ticket/loco non numerici,
il riconoscimento della variante FH come tipo distinto da `ETR1000`, i casi ROTABILE nelle due
direzioni (FH non prende `ETR1000`; ETR1000 puro non prende la variante FH) **sulle opzioni reali del
foglio**, e il caso "foglio senza varianti → nessun cambiamento".

**Token FH confermato dal committente:** le cartelle della variante FH usano `ETR1001FH`, lo stesso
valore della colonna `tipo` in `flotte`. I test coprono anche la forma alternativa `1000FH`.

**Build/test:** `dotnet build` → 0 errori, 0 warning (stessi 2 NU1510 preesistenti in `TestClosedXML`).
`dotnet test` → **64/64 superati**.

**Cosa resta da verificare a mano** (non verificabile in questo ambiente, manca l'accesso alle cartelle
`LOG & DUMP` reali): punto 19 della checklist §7.1 — aprire EXCEL su una cartella reale delle due
flotte ETR1000 e confrontare TICKET/LOCO/SN autocompilati con quelli attesi.

### 6.1-quinquies Sprint 3, coda — bug VERIFICHE (duplicazione ETR500) + reversione layout

Il committente ha segnalato uno screenshot del modulo VERIFICHE con due problemi: le verifiche ETR500
comparivano duplicate, e ha chiesto che le tabelle tornino a espandersi per intero invece di scorrere
al proprio interno.

**1. Bug di duplicazione ETR500 — trovato e corretto, non un caso speciale.**
`VerificheViewModel.LoadDataForFleet("500", ...)` cerca in due cartelle radice:
```
Interventi ETR500\Censimento ETR500\Verifiche ETR500      ← percorso base
Interventi ETR500                                          ← aggiunta subito dopo, per fleetIdentifier == "500"
```
La seconda è la cartella **madre** della prima. Il codice scansiona ogni radice **per conto proprio**,
ricorsivamente, cercando il file `.xlsx` più recente in ciascuna. Sulla radice "madre" la scansione
ricorsiva attraversa comunque `Censimento ETR500\Verifiche ETR500` come una delle tante
sottocartelle, trova lì lo stesso identico file già trovato scansionando la radice "figlia" per
conto suo — e, essendo l'unico report della cartella, è anche il file più recente dell'intero
sottoalbero della radice "madre". Risultato: lo stesso file viene passato a `ParseExcelFile` **due
volte**, e ogni riga del foglio finisce due volte in `VerificheList500`.

**Perché non è un problema di "700"/"1000".** Le radici aggiuntive di quelle due flotte
(`ETR1000FH`/`ETR1000 FH`/`ETR1000IF` per "1000", `INTERVENTI ETR700 ELO BL3`/`Interventi ETR700` per
"700") sono cartelle **sorelle**, non annidate l'una nell'altra — verificato con un test dedicato, non
per ispezione visiva del percorso. Solo "500" ha questa relazione genitore/figlio fra le sue radici.

**La correzione (`VerificheViewModel.RemoveNestedRoots`, `internal static`, testabile via
`InternalsVisibleTo`).** Prima di scansionare, scarta dalla lista di radici quelle che sono già
contenute (come sottocartella, a qualunque profondità) in un'altra radice della stessa lista: la
scansione ricorsiva della radice più esterna copre già il contenuto di quella più interna, quindi
tenerle entrambe significa solo trovare due volte lo stesso file. **Non è un fix specifico per "500"**:
è una deduplicazione generale per annidamento, verificata anche contro le radici di "700" e "1000" —
dove, per costruzione, non toglie nulla. Il confronto è per segmenti di percorso (via separatore di
cartella), non per prefisso di stringa: `"...ETR1000"` non è trattata come antenata di
`"...ETR1000FH"` solo perché ne è prefisso testuale.

**9 test Tier 1** in `VerificheViewModelTests.cs`: il caso reale di "500" (la radice annidata viene
scartata), i casi reali di "700" e "1000" (nessuna radice scartata), radici identiche non scartate a
vicenda, annidamento a più livelli di profondità, catena di tre radici annidate (sopravvive solo la
più esterna), nomi con prefisso testuale simile ma non realmente annidati, lista vuota, radice singola,
separatori di percorso misti (`/` e `\`).

**2. Layout: reversione esplicita della virtualizzazione di §4.17.** Il committente ha chiesto che le
tabelle si espandano per intero, senza scorrimento interno — l'opposto della scelta fatta nello Sprint
2 (§4.17), dove `ScrollViewer > StackPanel` era stato sostituito da una `Grid` a viewport vincolate
apposta per abilitare la virtualizzazione, perché lo `StackPanel` originale concede ai figli altezza
infinita e quindi nessuna viewport si stabilisce mai. **Qui è stato fatto l'esatto contrario, di
proposito**: tornato a `ScrollViewer > StackPanel`, rimossi `MaxHeight="260"` dal riquadro di
riepilogo e `MinHeight="120"`/`Height="*"` dalle tre righe delle griglie di flotta, rimossi gli
attributi di virtualizzazione (`EnableRowVirtualization`, `VirtualizingPanel.*`,
`ScrollViewer.CanContentScroll`) dallo stile condiviso e il `RiassuntoListStyle` con il suo
`ScrollViewer` interno (ora un `ItemsControl` semplice, senza wrapper). **Perché è una scelta
corretta e non solo un capriccio estetico:** §4.17 ottimizzava per "migliaia di righe" — il caso
reale di VERIFICHE è invece decine di righe (vedi lo screenshot del committente: singole cifre per
flotta). A quel volume il costo di non virtualizzare è nullo, e la leggibilità di vedere tutto senza
tre riquadri di scorrimento separati vale più dell'ottimizzazione. **Non tocca `HomeView`**, che resta
virtualizzata: quella gestisce le manutenzioni in sospeso, un elenco che può davvero crescere a
centinaia di voci nel tempo, un caso diverso.

**Build/test:** `dotnet build` → 0 errori, 0 warning (stessi 2 NU1510 preesistenti in
`TestClosedXML`). `dotnet test` → **98/98 superati**. Eseguibile avviato manualmente, nessuna
eccezione allo startup.

**Cosa non è stato verificato a schermo** (limite dell'ambiente, non del codice — stesso limite già
dichiarato in §6.1-ter): non è stato possibile confermare visivamente che la duplicazione sia
davvero sparita né che il layout risulti come atteso, in assenza di un tool di automazione UI Windows
e di accesso alle cartelle Hitachi reali. Vedi il punto 21 della checklist §7.1.

### 6.1-sexies Sprint 4 — ottimizzazione prestazionale mirata (SAX Excel, I/O fuori dal dispatcher, LOH)

Il committente ha segnalato **rallentamenti reali nell'uso quotidiano** su macchine datate, in
particolare su operazioni Excel, scansioni di percorsi e caricamento dati. Interventi guidati dalla
misura, non dall'intuizione: dove il guadagno non era dimostrabile, l'ottimizzazione **non** è stata
applicata (vedi "Valutato e scartato").

#### 3.4 — Lettura SAX dei file Excel ⭐ *l'intervento con il guadagno maggiore*

Rimandato per **due sprint** perché mancava un file "Verifiche" reale su cui validare la riscrittura
(§6.1-bis). Sbloccato cambiando la strategia di validazione: la garanzia che serviva non era «funziona
su quel file» ma «**si comporta come l'implementazione precedente**», e quella è verificabile per
**equivalenza differenziale** — si esegue anche il vecchio percorso, sullo stesso file, e si
confrontano gli output riga per riga. Il file reale continua a non essere necessario.

`modules/verifiche/VerificheExcelReader.cs`: lettura in streaming con `OpenXmlReader`
(`DocumentFormat.OpenXml 3.1.1`, **già presente** come dipendenza transitiva di ClosedXML — reso
esplicito nel `.csproj`, nessun pacchetto nuovo scaricato). Sostituisce il caricamento dell'intero DOM
di `XLWorkbook`, che materializzava tutte le celle di tutti i fogli per estrarne **tre colonne**.

**Guadagno misurato** (file di prova da 101 KB, 5.000 righe dati, build Release):

| | Tempo | Memoria allocata |
|---|---|---|
| ClosedXML (prima) | 556 ms | **104 MB** |
| SAX (ora) | 131 ms | 17 MB |
| **Rapporto** | **4,2× più veloce** | **6,1× meno memoria** |

Il dato che spiega i rallentamenti percepiti: **104 MB allocati per un file da 101 KB**, gran parte in
Large Object Heap, e non una volta sola — a ogni ricarica, che è scatenata sia dai `FileSystemWatcher`
sia dal timer di backstop (§2.5). Su una macchina con poca RAM libera questo significa pause del
garbage collector percepibili come blocchi dell'interfaccia.

**Rete di sicurezza:** se la lettura SAX fallisce per qualunque motivo (pacchetto OpenXML malformato,
`.xls` legacy, formato inatteso) si ricade automaticamente sul percorso ClosedXML, rimasto invariato.
Prestazioni peggiori, **nessuna verifica persa**. La normalizzazione dei valori (incluso il lookup del
treno in `flotte` per la sola flotta "1000") è stata estratta in `BuildModel`, condivisa dai due
percorsi, così non possono divergere.

**21 test** in `VerificheExcelReaderTests.cs`, su file `.xlsx` reali generati al volo: ognuno esegue
**entrambe** le implementazioni e ne confronta l'output. Scenari costruiti sulle caratteristiche note
del formato reale: intestazione non sulla prima riga, righe vuote intercalate (che `RowsUsed()` salta
e che quindi **non** devono spostare l'indice dell'intestazione), colonne in posizione arbitraria
(individuate per numero di colonna assoluto), celle vuote dentro le righe, testo multi-riga, più fogli
(va letto il primo), stringhe ripetute (`SharedStringTable`, dove un errore di indice si manifesta con
valori scambiati fra righe), foglio senza intestazione riconoscibile, foglio da 500 righe, e la
conversione dei riferimenti di cella (`A1`→1, `AA1`→27, `BC12`→55).

#### Criticità F — freeze all'apertura di "Passaggio di Consegne"

`PassaggioConsegneViewModel` chiamava `AutoCompilaTreniDaVerifiche()` **sincronamente dal costruttore**.
Quando `VerificheViewModel.Instance` è ancora `null` — cioè aprendo "Passaggio di Consegne" **prima**
di "Verifiche", lo scenario normale al primo utilizzo — quel metodo esegue il caricamento completo di
tre flotte: enumerazione ricorsiva di alberi OneDrive più parsing Excel. Tutto sul dispatcher, con la
finestra bloccata per secondi. Ora la lettura è su `Task.Run` e **solo** l'applicazione dei risultati
(che muta `ObservableCollection` legate alla UI) resta sul dispatcher, via `ConfigureAwait(true)`
esplicito e commentato. Il costruttore non attende più: la vista si apre subito.

#### Criticità G — risoluzione percorsi di rete sul thread UI

`HomeViewModel.OnLogDumpRete` eseguiva `GetLogDumpReteBasePath()` e `ResolveTrainTypePath()` — che
fanno `Directory.Exists`/`GetDirectories` su percorsi OneDrive e di rete — **prima** di entrare nel
`Task.Run`: su rete lenta o disconnessa la finestra si bloccava già al clic del pulsante. Spostate sul
thread pool insieme all'enumerazione degli ZIP, con overlay "Ricerca cartelle di rete..." durante
l'attesa. I tre `MessageBox` di esito restano sul thread UI, con gli stessi testi di prima.

#### Criticità E — `RenderTargetBitmap` non vincolata (Large Object Heap)

`PassaggioConsegnePdfExporter` allocava una bitmap Pbgra32 della dimensione piena del rapportino: 4
byte per pixel in **un unico blocco contiguo**, quindi sempre in LOH — un rapportino 3000×4000 sono
~48 MB in un colpo solo, che su una macchina con poca RAM libera può fallire del tutto. Introdotto un
tetto di 8 milioni di pixel (~32 MB): oltre quella soglia il render avviene a DPI ridotti in modo
proporzionale. **Sotto la soglia — cioè per i rapportini di dimensione ordinaria — nulla cambia:** DPI
resta 96 e l'immagine è identica a prima. La riduzione agisce sui DPI e non sulle dimensioni in pixel,
così l'elemento non viene rimisurato e il layout catturato resta lo stesso; è inoltre esattamente ciò
che `gfx.DrawImage` faceva comunque subito dopo per adattare l'immagine alla pagina PDF.

#### Bonifica COM — avvio di Excel fuori dal thread UI

L'interop di scrittura era **già** dentro `Task.Run`, con rilascio COM protetto singolarmente (§4.6) e
PID-tracking con terminazione forzata (§6.1-bis). Restava però un residuo reale:
`Type.GetTypeFromProgID` e soprattutto **`Activator.CreateInstance`** — che *avvia il processo
EXCEL.EXE*, operazione da secondi su macchina lenta — giravano sul thread UI, prima del `Task.Run`:
la finestra si bloccava prima ancora che comparisse l'overlay. L'intera interazione COM (ProgID,
avvio, scrittura, pulizia) è ora dentro un unico `Task.Run`, che restituisce un messaggio d'errore
(`null` = successo) perché i `MessageBox` restino sul thread UI. È anche più corretto di prima dal
punto di vista COM: creazione e uso avvengono ora nello stesso apartment, mentre prima l'oggetto
veniva creato sul thread STA della UI e usato da un thread del pool.

#### I/O su OneDrive — da 1+N enumerazioni a 1

`VerificheViewModel.LoadDataForFleet` enumerava ricorsivamente **tutte** le sottocartelle dell'albero e
poi apriva una enumerazione di file per **ciascuna** (1 + N chiamate al file system, con N = numero di
sottocartelle). Sostituito da **una sola** `EnumerateFiles(..., SearchOption.AllDirectories)`.
L'esito è identico e non per approssimazione: il filtro che la versione precedente applicava alle
*cartelle* (escludendo quelle con `OLD`/`VECCH`/`ARCHIV` nel percorso) era **ridondante**, perché il
percorso completo di un file include quello della sua cartella, e il filtro sul percorso del file —
rimasto invariato — scarta già quei casi.

#### Allocazioni ripetute

`ExcelFolderParser.BuildLocoRegex` costruiva e compilava un `Regex` a ogni autocompilazione del report.
I pattern possibili sono 8 in tutto (4 etichette × 2 soglie di cifre) e non cambiano durante la
sessione: ora sono in una `ConcurrentDictionary` (thread-safe perché `AutoFillReportFieldsAsync` gira
sul thread pool).

#### Valutato e scartato — con motivo, non per dimenticanza

| Intervento richiesto | Perché non applicato |
|---|---|
| **Debounce/throttle sui watcher** (punto 2.2) | **Già presente**: `AppWatcher` 300 ms (§2.5), `VerificheViewModel.OnFileChanged` 500 ms, più la guardia anti-rientranza `Interlocked` su `CheckForFileUpdates` (§4.1). Nulla da aggiungere: rifarlo sarebbe stato lavoro fittizio. |
| **Scrittura Excel in blocco** invece che cella per cella | Le ~26 celle di una riga costano ~26 round-trip COM (stimati pochi ms in totale), trascurabili rispetto ai **secondi** dell'avvio di EXCEL.EXE che è stato invece corretto. In cambio, scrivere l'intera riga con un solo `Range.Value` sovrascriverebbe anche le celle che oggi vengono **deliberatamente saltate** quando il valore è vuoto — rischio concreto di azzerare formule o formattazione su un file business-critical (§5.4), per un guadagno non misurabile. |
| **`ArrayPool<byte>` su ZIP e PDF** | `ZipFile.CreateFromDirectory` e `PdfSharp` gestiscono i propri buffer internamente e non espongono un punto in cui iniettarne uno riusabile. L'unico buffer davvero grande e sotto il nostro controllo era la `RenderTargetBitmap`, affrontata sopra (criticità E) — che è il vero consumo LOH, non i buffer di streaming. |
| **Allocazioni nel loop di ricerca del tecnico** (`AutoFillReportFieldsAsync`) | Il loop itera sulle opzioni di una combo (~50 voci) una volta per autocompilazione: poche centinaia di stringhe temporanee. Ottimizzarlo sarebbe stata "ottimizzazione cosmetica spacciata per miglioramento", lo stesso errore già evitato per `BitmapScalingMode` (§6.4, punto I). |

**Build/test:** `dotnet build` → 0 errori, 0 warning (stessi 2 NU1510 preesistenti in `TestClosedXML`).
`dotnet test` → **119/119 superati** (98 preesistenti + 21 nuovi di equivalenza SAX): nessuna
regressione, l'output dei dati è identico al 100%. Eseguibile avviato manualmente, nessuna eccezione.

**Non verificato in questo ambiente** (stesso limite dichiarato in §6.1-ter): il guadagno percepito
sulle macchine reali, che dipende dai volumi effettivi dei file Verifiche e dalla latenza di OneDrive.
Vedi il punto 22 della checklist §7.1.

### 6.1-septies Sprint 5 — audit di integrità strutturale del Report Interventi

Il committente ha chiesto di garantire che le scritture sul Report Interventi non alterino la
struttura interna del workbook (macro VBA, convalide dati, formattazione condizionale, filtri,
tabelle, stili, formule, protezioni).

#### Esito dell'audit: **il percorso di scrittura attuale è già non distruttivo**

Ispezionati tutti i punti che toccano un file Excel. Risultato, verificato con ricerca esaustiva su
tutto il codice:

| Punto | Tecnologia | Esito |
|---|---|---|
| `ExecuteScriviReport` — scrittura riga | **Excel Interop** (`workbookInterop.Save()`) | ✅ Sicuro: è Excel stesso a riscrivere il file |
| `ExecuteScriviReport` — ultima riga compilata | ClosedXML, **sola lettura** | ✅ Nessun `Save`, `FileAccess.Read` |
| `LoadExcelFieldsAsync` — intestazioni e convalide | ClosedXML, **sola lettura** | ✅ Nessun `Save`, `FileAccess.Read` |
| `VerificheViewModel` — lettura verifiche | SAX / ClosedXML, **sola lettura** | ✅ `isEditable: false` |
| `ExecuteSpostaReport` | `File.Copy` + `File.Move` | ✅ Copia byte-per-byte, nessuna riscrittura |
| `ExecuteRiportaReport` | `File.Move` | ✅ Preserva anche l'estensione originale (`.xlsm` resta `.xlsm`) |

**In tutto il codice non esiste un solo `SaveAs()` di ClosedXML.** L'unico salvataggio Excel è
`workbookInterop.Save()`, cioè Interop. L'invariante §5.4 è quindi rispettata, e non è stato
necessario alcun refactoring correttivo del percorso di produzione.

#### Rischi residui che Interop **non** elimina — da conoscere

Excel preserva la struttura del pacchetto, ma non estende automaticamente gli intervalli quando si
scrive **oltre** l'ultima riga coperta:
- una convalida dati su `C2:C100` **non** copre la riga 101;
- lo stesso vale per la formattazione condizionale, per l'`autoFilter` e per il range di una tabella
  (ListObject).

Non è corruzione del file — è la nuova riga a restare priva di quelle regole. Verificabile solo sul
report aziendale reale: **è il punto 23 della checklist §7.1**.

#### `ReportInterventiWriter` — scrittura chirurgica OpenXML

`modules/excel/ReportInterventiWriter.cs`, **aggiunto senza sostituire Interop**, che resta il
percorso predefinito (§5.4 invariata). Esiste per due motivi concreti: rende la scrittura
verificabile in modo automatico **senza Excel installato** (impossibile contro un processo COM in un
test headless), e offre un percorso utilizzabile dove Excel manca, dove oggi "Scrivi report" mostra
solo un errore. Modifica il solo `<sheetData>`; scelte prese per non alterare nulla di implicito:
- stringhe come `InlineString`, così `sharedStrings.xml` — parte condivisa da tutti i fogli — non
  viene toccata;
- celle nuove che ereditano lo `StyleIndex` dalla riga precedente: la riga inserita ha l'aspetto
  delle altre (bordi, formato data) **senza** aggiungere stili a `styles.xml`;
- date come seriale OADate, la rappresentazione nativa di Excel;
- colonne assenti dal dizionario **non toccate**, come fa Interop per non sovrascrivere formule.

**Difetto trovato dai test, non dall'ispezione del codice.** La prima versione modificava anche
`xl/workbook.xml`: il semplice accesso a `workbookPart.Workbook` carica il DOM e l'SDK **lo riscrive
alla chiusura**, anche senza averlo modificato. Corretto leggendo `workbook.xml` come XML grezzo per
individuare il primo foglio. È esattamente il tipo di effetto collaterale invisibile che questa suite
esiste per intercettare.

#### Suite di integrità strutturale — 30 test

`ReportTemplateBuilder` costruisce un `.xlsm` che riproduce le caratteristiche del report reale:
progetto VBA binario, convalide dati, formattazione condizionale (con i `<dxfs>` corrispondenti),
`autoFilter`, tabella/ListObject, protezione foglio, formule, stili personalizzati, stringhe
condivise e nomi definiti. Serve perché il file aziendale non è disponibile né versionabile: ciò che i
test devono dimostrare non è «funziona su quel file» ma «**nessuna di queste parti viene toccata**».

`ReportInterventiWriterTests` ispeziona il pacchetto come archivio ZIP, confrontando le parti prima e
dopo — nessuna asserzione si fida di ciò che la libreria dichiara di fare:
- `vbaProject.bin` **identico byte per byte**;
- `styles.xml` e `sharedStrings.xml` identici;
- tabelle, relazioni `.rels` e `[Content_Types].xml` identici;
- nessuna parte aggiunta o rimossa dal pacchetto;
- **l'unica parte modificata è `xl/worksheets/sheet1.xml`**;
- `dataValidations`, `conditionalFormatting`, `autoFilter`, `tableParts`, `sheetProtection` presenti e
  invariati;
- dentro il foglio, le righe preesistenti sono invariate e **l'unica aggiunta è la riga nuova**;
- formula preesistente non alterata, colonna non fornita non creata, stile ereditato, data come
  seriale, testo inline, scritture ripetute che mantengono l'ordine, riscrittura di riga esistente
  senza duplicare celle.

> **Nota sul confronto XML.** `XNode.DeepEquals` tratta le dichiarazioni di namespace come attributi
> posizionali: dopo un salvataggio l'SDK può emettere `xmlns:r` prima di `r:id` anziché dopo,
> producendo XML byte-diverso ma identico per significato. I test usano quindi un confronto
> **semantico** (nome, attributi per nome, figli in ordine) che esclude solo le dichiarazioni di
> namespace: considerarle una modifica strutturale sarebbe un falso positivo.

#### Cosa fa davvero ClosedXML in scrittura — misurato, non presunto

Un test dedicato salva lo stesso file con ClosedXML e ne confronta l'esito con la scrittura
chirurgica. **Il timore più comune si rivela infondato: ClosedXML non elimina il progetto VBA**, che
resta byte-identico. Il rischio reale è un altro: **riscrive l'intero pacchetto**, aggiungendo parti
che il file non conteneva — `docProps/app.xml`, `xl/calcChain.xml`, `xl/theme/theme1.xml` e i metadati
di pacchetto — e ri-serializzando quelle esistenti. Il writer chirurgico ne modifica **una sola**.
L'invariante §5.4 passa così da regola motivata a parole a **regola verificata da un test**, che
fallirebbe se qualcuno introducesse un salvataggio ClosedXML sul percorso del report.

**Build/test:** `dotnet build` → 0 errori, 0 warning (stessi 2 NU1510 preesistenti in
`TestClosedXML`). `dotnet test` → **149/149 superati** (119 preesistenti + 30 di integrità).

### 6.1-octies Sprint 6 — fix percorso Hitachi ETR1000 I-F ("ITA-FRA" → "ITA-FR")

Il committente ha segnalato a runtime l'errore *"Cartella Hitachi non trovata:
C:\Users\<utente>\Hitachi Group\SSB_SST - Interventi ETR1000\ETR1000 ITA-FRA"*: la cartella reale su
disco si chiama **"ETR1000 ITA-FR"**, senza la "A" finale.

**Causa:** `HitachiPathsManager.CreateDefaultConfig()` (§6.1, intervento 2.3 dello Sprint 1) conteneva
il segmento di percorso sbagliato fin dalla sua introduzione. Non un refactoring che ha rotto qualcosa
di funzionante: il valore era **già** sbagliato quando è stato estratto dal codice duplicato di
`ExecuteSpostaReport`/`ExecuteRiportaReport` — l'estrazione ha copiato fedelmente un errore
preesistente, senza introdurne uno nuovo. Nessun test lo copriva: la build e i 149 test restavano
verdi perché nessuno asseriva sul *contenuto* della configurazione di default, solo sul suo
comportamento strutturale.

**Corretto in due punti**, entrambi necessari:
1. `HitachiPathsManager.cs` — il valore di default usato quando `hitachi_paths.json` non esiste.
2. Il file `hitachi_paths.json` **già generato** in questo ambiente di sviluppo
   (`PersonalAutomationTool/bin/Debug/net10.0-windows/`), che altrimenti avrebbe continuato a
   contenere il valore vecchio: la cache legge dal file se esiste, e lo rigenera dal default **solo**
   se manca. Questo file non è tracciato in git (non risulta né come modificato né come nuovo in
   `git status`): è un artefatto di build locale, non un file distribuito con l'app.

**`ExecuteSpostaReport` ed `ExecuteRiportaReport` non richiedevano modifiche**: entrambi già
costruiscono i propri percorsi (`Path.Combine(hitachiDir, "OLD Report")` per l'archiviazione,
`Path.Combine(hitachiDir, newFileName)` per il ripristino) a partire da `hitachiDir`, senza un
proprio riferimento hardcoded a "ITA-FRA" — la correzione della sola fonte del percorso li corregge
entrambi per costruzione. Verificato leggendo entrambi i metodi, non assunto.

**Deliberatamente non toccato — con motivo, non per svista.** `ExcelViewModel.MatchesTrain`
contiene due controlli `fileName.Contains("ITA-FRA", ...)` (righe ~1574 e ~1583), usati per
riconoscere a quale flotta appartiene un **nome di file di report** (`"Report Interventi*.xls*"`),
non il nome della cartella Hitachi. È un contesto diverso: un nome di file è testo libero scelto da
chi lo salva, non vincolato al nome della cartella che lo contiene, e non c'è alcuna evidenza che
quella stringa sia sbagliata nello stesso modo. La logica è inoltre già in OR con altri marcatori
(`Italia`, `Francia`, `I-F`, `1000IF`): anche se "ITA-FRA" non trovasse mai corrispondenza, gli altri
bastano a riconoscere la flotta — non è un difetto funzionale, solo un'alternativa potenzialmente
inerte. Toccarla senza un file reale su cui verificare sarebbe stato estendere la correzione oltre
l'evidenza disponibile.

> ⚠️ **Da fare sulla macchina reale del tecnico, non copribile da questa sessione.** Se
> `hitachi_paths.json` esiste già nella cartella dell'eseguibile installato (probabile: è così che si
> è manifestato l'errore), la correzione del codice sorgente **non lo corregge retroattivamente** —
> quel file, una volta creato, non viene più rigenerato dal default. Va **cancellato** (si rigenera da
> solo al prossimo avvio con il valore corretto) oppure **modificato a mano**, cambiando
> `"ETR1000 ITA-FRA"` in `"ETR1000 ITA-FR"` nella voce `"Train": "ETR1000 I-F"`.

**4 test** in `HitachiPathsManagerTests.cs` (nuovo — prima non esisteva copertura per questa classe):
regressione mirata sul percorso "ITA-FR" risultante, verifica che la cartella I-F sia annidata sotto
la stessa base di "ETR1000 / 1000FH" (un errore qui manderebbe Sposta/Riporta Report nell'albero
sbagliato), treno non configurato → `null`, presenza di tutte e quattro le voci di default.

**Build/test:** `dotnet build` → 0 errori, 0 warning. `dotnet test` → **153/153 superati**
(149 preesistenti + 4 nuovi).

### 6.1-nonies Sprint 7 — bug intermittente "file in uso" su Riporta report

Il committente ha segnalato un errore **intermittente** cliccando "Riporta report": il file non può
essere caricato perché risulta in uso da un altro processo.

#### Causa individuata: `FileShare.ReadWrite` non concede il diritto di **eliminazione**

`LoadExcelFieldsAsync` (e la lettura dell'ultima riga in `ExecuteScriviReport`) aprivano il report
con `FileShare.ReadWrite`. Quella combinazione consente ad altri processi di **leggere e scrivere** il
file, ma **non** di eliminarlo o rinominarlo — e `File.Move` richiede sul file di origine proprio il
diritto di eliminazione. Finché uno di quegli stream era aperto, lo spostamento falliva con
`ERROR_SHARING_VIOLATION` (HRESULT `0x80070020`).

**Perché intermittente.** Lo stream non è quasi mai aperto: viene aperto solo mentre si (ri)carica il
report. Ma il ricaricamento può partire da solo, per un evento di `AppWatcher` — che scatta su
**qualunque** modifica dentro `LOG & DUMP`, incluse quelle non correlate — e la finestra di
sovrapposizione con il clic dell'utente su "Riporta report" è di poche centinaia di millisecondi.
Da qui il comportamento apparentemente casuale.

**Seconda causa concorrente:** il flag di guardia `_isWritingReport`, che impedisce a
`CheckAndLoadExistingReportAsync` di riaprire il file, copriva **solo** "Scrivi report". "Riporta
report" e "Sposta report" ne erano scoperti — proprio le due operazioni che spostano il file.

#### Correzioni applicate

1. **`FileShare.ReadWrite | FileShare.Delete`** nei tre punti che aprono un file Excel in lettura
   (`LoadExcelFieldsAsync`, `ExecuteScriviReport`, `VerificheExcelReader`). Su Windows l'handle
   segue il file, non il percorso: lo stream resta valido anche se il file viene spostato mentre lo
   si legge — verificato da un test, non assunto.
2. **Guardia estesa**: `_isWritingReport` rinominato `_isReportFileOperationInProgress` e attivato
   anche in `ExecuteSpostaReport` ed `ExecuteRiportaReport`, con rilascio nel `finally`.
3. **`FileOperationRetry`** (`core/FileOperationRetry.cs`): riprova con backoff esponenziale
   (200→400→800→1600 ms, 5 tentativi, ~3 s complessivi) **solo** sulle violazioni di condivisione
   (codici Win32 32 e 33). Un file mancante o un accesso negato per permessi non migliorano
   aspettando: rilanciano subito, senza far perdere secondi all'utente. Applicato a `File.Move` di
   "Riporta report" e a `File.Copy`/`File.Move` di "Sposta report". Durante le riprove l'overlay
   mostra "File temporaneamente in uso, nuovo tentativo N di 5...".
4. **Diagnostica specifica**: se tutti i tentativi falliscono, un `catch` filtrato mostra quale file
   è bloccato, il percorso completo e le tre cause più probabili (Excel aperto, sincronizzazione
   OneDrive in corso, antivirus/indicizzatore) — invece del solo messaggio di sistema, che non indica
   né il file né una via d'uscita.
5. **`DatabaseManager.Dispose` → `SqliteConnection.ClearPool`**: `Microsoft.Data.Sqlite` mantiene un
   pool, quindi `Close()`/`Dispose()` restituiscono la connessione al pool **senza** chiudere
   l'handle nativo sul `.db` né i collaterali `-wal`/`-shm`. Il rilascio è ora deterministico. Costo
   trascurabile: gli accessi al database sono già rari e brevi, perché `FlotteCache` tiene l'intera
   tabella in memoria (§6.1-bis).

#### Sul ".db" citato nella segnalazione — nessuna evidenza che sia la causa

La segnalazione menzionava un blocco "da un file .db". **Non è stata trovata evidenza che il database
sia coinvolto nel lock del report**, e i due file non hanno alcun rapporto: `train_software.db` sta in
`{BaseDirectory}\modules\database\`, il report sta fra `LOG & DUMP` (Desktop) e la cartella Hitachi;
`ExecuteRiportaReport` non esegue alcuna query. In questo ambiente il progetto risiede in
`Documents\GitHub\`, **fuori** da OneDrive (`OneDrive - Iscot Italia S.p.A` è un percorso distinto):
i `.db` non sono quindi sincronizzati. Il `ClearPool` è stato comunque applicato perché è corretto in
sé e chiude un rilascio non deterministico reale, **ma non è la correzione del bug segnalato**: quella
è il punto 1.

> ⚠️ **Da verificare sulla macchina del tecnico**, dove l'installazione potrebbe trovarsi altrove: se
> la cartella dell'eseguibile è dentro un percorso sincronizzato (OneDrive/SharePoint, o `Documenti`
> reindirizzato con Known Folder Move), i file `.db`, `-wal` e `-shm` vengono continuamente toccati
> dal client di sincronizzazione. In quel caso **spostare l'installazione fuori dalla cartella
> sincronizzata** è la soluzione corretta: isolare il solo database (per esempio in `%LOCALAPPDATA%`)
> è possibile ma cambierebbe dove `DatabaseView` legge e scrive e dove finiscono i dati distribuiti
> con l'app — una decisione di prodotto, non un dettaglio tecnico, da prendere esplicitamente.

#### Test — 17 nuovi, con lock reali del file system

`FileOperationRetryTests` (12): il test cardine apre un file con `FileShare.ReadWrite` e verifica che
`File.Move` **fallisca** con violazione di condivisione (riproduce la causa del bug), poi che con
`FileShare.Delete` **riesca** anche a stream aperto, con lo stream ancora leggibile dopo lo
spostamento. Più: riconoscimento delle eccezioni riprovabili e non, riprova che riesce dopo il
rilascio, propagazione dopo l'ultimo tentativo, errore non riprovabile che **non** attende (misurato
con cronometro), backoff che raddoppia davvero, variante sincrona, contenuto del messaggio
diagnostico, e una prova end-to-end con un lock vero rilasciato da un altro thread dopo 250 ms.

`DatabaseManagerLockTests` (5): dopo `Dispose` il `.db` può essere spostato ed eliminato, non restano
`-wal`/`-shm`, dieci aperture consecutive non accumulano handle. Include una **controprova**: con il
`DatabaseManager` ancora aperto lo spostamento deve fallire — senza di essa gli altri test non
proverebbero nulla, perché passerebbero anche se il rilascio non funzionasse.

#### Test instabile individuato e corretto durante la sessione

Una singola esecuzione della suite ha mostrato **1 fallimento non riproducibile** (169/170), poi
scomparso. Un test che fallisce a intermittenza è un difetto del test, non rumore: indagato invece di
ignorato. Il candidato per costruzione era `HitachiPathsManagerTests`, l'unica classe che manipola
**stato globale** — il file `hitachi_paths.json` nella cartella di output condivisa più la cache
statica di `HitachiPathsManager` — mentre xUnit esegue in parallelo classi di collection diverse.
Isolata con `[Collection("SharedBaseDirectoryState")]`, che la serializza rispetto a chiunque altro
dichiari la stessa collection. **Cinque esecuzioni consecutive successive: 170/170 ogni volta.**
Non essendo stato possibile catturare il nome del test fallito prima che il sintomo sparisse, la
correlazione restava la spiegazione più probabile ma non provata in quella sessione.
> **Aggiornamento, Sprint 8 (§6.1-decies): causa reale trovata, non era questa.** Ripetendo la
> suite più volte con log completo per ogni esecuzione, il test che falliva a intermittenza
> (~3 volte su 8) era in realtà `FileOperationRetryTests.ExecuteAsync_SuFileRealmenteBloccato_RiescQuandoIlLockVieneRilasciato`,
> non un effetto di `HitachiPathsManagerTests`. Il test avviava il tentativo di spostamento senza
> attendere che il thread "locker" avesse **davvero** aperto il file: se lo spostamento correva più
> veloce dell'apertura dello stream, riusciva subito (nessun lock esisteva ancora), e il locker
> trovava poi il file già spostato — `FileNotFoundException` o `IOException` a seconda del timing
> esatto, esattamente i due messaggi di errore osservati. Corretto aggiungendo un secondo
> `ManualResetEventSlim` che segnala l'avvenuta apertura dello stream, atteso prima di avviare la
> riprova. **12 esecuzioni consecutive dopo la correzione: 181/181 ogni volta** (era ~5/8 prima).
> L'isolamento di `HitachiPathsManagerTests` in una collection propria resta comunque una buona
> pratica indipendente e non è stato rimosso, ma non era la causa di quell'episodio.

**Build/test:** `dotnet build` → 0 errori, 0 warning. `dotnet test` → **170/170 superati**
(153 preesistenti + 17 nuovi), confermati su 5 esecuzioni consecutive. Eseguibile avviato
manualmente, nessuna eccezione allo startup.

### 6.1-decies Sprint 8 — prefisso "SR" in Aggiorna Ticket + rimozione del dialog di anteprima in PDF

Due modifiche indipendenti richieste dal committente, una per modulo.

#### 1. HOME — "Aggiorna Ticket" perdeva il prefisso "SR"

**Causa.** `HomeViewModel.OnAggiornaTicket` non passa mai da `LogDumpFolderName` (è uno dei 6
chiamanti ancora non migrati all'intervento 1.1, §6.3): sostituisce direttamente il primo token del
nome di cartella (`parts[0]`, che su disco è l'intero `"SR1234567"`) con il valore digitato
nell'omonima casella di testo. L'utente digita però il **solo numero** (`"1234567"`), non l'intero
token — il prefisso `"SR"` spariva quindi dal nome risultante, violando l'invariante §5.1
(`SR{ticket} {LOG|DUMP} {tipo} {loco} {software} {ddMMyy} {utente}`).

**Correzione:** `HomeViewModel.NormalizeTicketPrefix(string?)`, funzione pura applicata a `OldTicket`
e `NewTicket` prima di essere usati come sostituzione. Antepone `"SR"` se assente; se già presente (in
qualunque combinazione di maiuscole/minuscole) non lo duplica, e lo **normalizza in maiuscolo** —
necessario perché il resto della grammatica cerca il marcatore `"SR"` con un regex senza
`IgnoreCase` (`LogDumpFolderName.FolderPrefixRegex`): un `"sr1234567"` digitato dall'utente sarebbe
altrimenti rimasto non analizzabile dal parser condiviso, pur "sembrando" corretto a vista.

**Deliberatamente non fatto:** migrare `OnAggiornaTicket` a `LogDumpFolderName.TryParse`/`Format` per
intero. È il refactoring più ampio già rimandato nella roadmap (1.1, §6.3) — qui serviva una
correzione mirata al sintomo segnalato, non l'occasione per assorbire un intervento più grande e
rischioso senza che fosse stato richiesto.

**11 test** in `HomeViewModelTests.cs` (nuovo — prima questa classe non aveva copertura): i tre casi
del committente (assente → aggiunto, presente → non duplicato) più le varianti di maiuscole/minuscole
(`sr`, `Sr`, `sR` → tutte normalizzate a `SR`), spazi iniziali/finali, valore vuoto o solo spazi →
stringa vuota (non `"SR"` da solo), e la conferma che applicare la normalizzazione due volte di
seguito non produce `"SRSR..."`.

#### 2. PDF — rimosso il dialog di conferma prima della rinomina

Rimossa la sola chiamata `RenamePreviewDialog.Confirm(...)` in `PdfView.BtnRinomina_Click`
(intervento 4.1 dello Sprint 3): la rinomina calcolata da `PdfRenamePlanner` parte ora
immediatamente alla pressione del pulsante. **Tutto il resto del metodo resta invariato**, per
richiesta esplicita: l'overlay di avanzamento (`LoadingOverlay`, intervento 4.2) continua a mostrare
"Rinomina N di M..." durante le due fasi del salvataggio atomico (§5.7), e `RenamerLog.RecordBatch`
continua a scrivere lo storico su `renamer_log` a operazione completata — quindi "Annulla ultima
rinomina" (intervento 4.3) resta pienamente funzionante ed è ora l'unica rete di sicurezza contro un
parsing sbagliato, al posto della conferma preventiva.

`RenamePreviewDialog` **non è stata eliminata** dal codice: resta usata da
`HomeViewModel.OnAggiornaTicket`/`OnAggiornaData`, non toccate da questa richiesta (limitata al solo
modulo PDF). Nessun test esistente referenziava la classe dal lato PDF (è WPF, non testabile da
xUnit per costruzione, §6.5) — non c'era quindi nulla da aggiornare in `PersonalAutomationTool.Tests`
per questa metà dell'intervento.

#### Effetto collaterale: risolto il test instabile lasciato aperto dallo Sprint 7

La verifica di questa sessione ha riprodotto l'instabilità già notata (non risolta) nello Sprint 7:
su 8 esecuzioni consecutive della suite, 3 fallivano con un test diverso ogni volta apparentemente
casuale. Ripetendo con log completo per ogni run, il colpevole si è rivelato sempre lo stesso:
`FileOperationRetryTests.ExecuteAsync_SuFileRealmenteBloccato_RiescQuandoIlLockVieneRilasciato`
(§6.1-nonies) — non `HitachiPathsManagerTests`, come ipotizzato senza prova nello sprint precedente.
**Causa:** una race condition nel test stesso, non nel codice applicativo. Il thread che avrebbe
dovuto bloccare il file veniva avviato con `Task.Run` ma il test tentava lo spostamento subito dopo,
senza attendere che quel thread avesse *davvero* aperto lo stream: se lo spostamento vinceva la
gara, riusciva immediatamente (nessun lock esisteva ancora) e il thread "locker" trovava poi il file
già spostato — da cui `FileNotFoundException` o `IOException`, a seconda di quale istante esatto
vincesse. Corretto con un secondo `ManualResetEventSlim` segnalato subito dopo l'apertura dello
stream, atteso dal thread principale prima di avviare la riprova. **12 esecuzioni consecutive dopo
la correzione: 181/181 ogni volta** (era ~5/8 prima). Vedi §6.1-nonies per la correzione del
resoconto: quella sessione aveva applicato un rimedio (isolare `HitachiPathsManagerTests` in una
collection propria) che non era sbagliato in sé ma non era la causa del sintomo osservato.

**Build/test:** `dotnet build` → 0 errori, 0 warning. `dotnet test` → **181/181 superati**
(170 preesistenti + 11 nuovi), confermati su 12 esecuzioni consecutive. Eseguibile avviato
manualmente, nessuna eccezione allo startup.

### 6.1-undecies Sprint 9 — tre correzioni sul modulo PASSAGGIO DI CONSEGNE

Il committente ha chiesto tre correzioni puntuali su `PassaggioConsegneView`/`PassaggioConsegneViewModel`.
Su un punto (§3, il fallback "No") la richiesta iniziale era ambigua sullo scope esatto: chiesto un
chiarimento invece di indovinare, dato che l'esito finisce in un documento aziendale reale mandato via
email — il committente ha risposto con uno screenshot che ha reso lo scope inequivocabile.

#### 1. Data odierna non aggiornata all'apertura

**Causa.** `RapportinoTurnoModel.Data` è inizializzata correttamente a oggi da un field initializer
(`DateTime.Now.ToString("dd/MM/yyyy")`). Ma il costruttore di `PassaggioConsegneViewModel` chiama
subito dopo `CaricaDati()`, che — se `passaggio_consegne.json` esiste da una sessione precedente —
**sostituisce l'intero oggetto** `RapportinoTurnoModel` con quello deserializzato dal file, portando
con sé anche il valore di `Data` congelato al momento dell'ultimo salvataggio. Riaprendo l'app in un
giorno diverso, la data corretta impostata dal costruttore veniva quindi silenziosamente scartata.

**Correzione:** `PassaggioConsegneViewModel.EnsureDataOdierna(RapportinoTurnoModel)`, metodo puro
(nessuna dipendenza da I/O o stato statico) che imposta `Data` a `DateTime.Today.ToString("dd/MM/yyyy")`
passando dal setter reale della proprietà — quindi la notifica di cambio proprietà scatta
correttamente e il binding `TwoWay` esistente si aggiorna senza bisogno di altre modifiche XAML.
Chiamato per tutti e tre i rapportini subito dopo `CaricaDati()` nel costruttore, incondizionatamente
(sia che un salvataggio precedente sia stato trovato sia che non lo sia stato — nel secondo caso è un
riassegnamento innocuo dello stesso valore già corretto).

**4 test** in `PassaggioConsegneViewModelTests.cs`: sovrascrittura di una data di un giorno diverso,
nessuna alterazione se la data è già odierna, notifica di `PropertyChanged` effettivamente sollevata,
applicazione indipendente a tre rapportini distinti senza interferenze reciproche.
`PassaggioConsegneViewModel` non è testata direttamente (il suo costruttore innesca I/O su disco e
sottoscrizioni a eventi statici) — stesso limite già documentato per `HomeViewModel`/`VerificheViewModel`,
da cui solo funzioni pure estratte sono coperte da test.

#### 2. Checkbox non visibili nel PDF esportato, sostituite da "Sì"/"No"

Le cinque colonne booleane di "Dettaglio interventi" (Compilazione ODL, Chiusura Ticket, Comp.
Report, Email Ingegneria, Aggiornare Verifiche) mostravano già un'etichetta testuale accanto alla
checkbox, ma nella forma `"SI"`/`"NO"` (tutto maiuscolo, senza accento) invece di `"Sì"`/`"No"` come
richiesto — corretto in `DettaglioInterventoRow` (`PassaggioConsegneModels.cs`), 5 proprietà,
getter e setter aggiornati insieme (il setter confrontava `value == "SI"`: lasciarlo con la vecchia
stringa avrebbe rotto silenziosamente la deserializzazione di dati salvati con la nuova forma).

**Il problema principale — il quadratino grafico della checkbox compariva comunque nel PDF —**
richiedeva un meccanismo di "modalità export", dato che `PassaggioConsegnePdfExporter` cattura con
`RenderTargetBitmap` esattamente ciò che è a schermo in quel momento (WYSIWYG, nessun percorso di
rendering alternativo per la stampa). Aggiunta `PassaggioConsegneViewModel.IsExporting` (bool),
`False` di default. In XAML, ogni cella booleana diventa una `Grid` con **due** elementi sovrapposti:
la `CheckBox` originale (invariata: stesso `IsChecked`, stesso `Content`) più un `TextBlock` con lo
stesso testo "Sì"/"No". Due stili condivisi (`ExportAwareCheckBoxStyle`/`ExportAwareSiNoTextStyle`)
usano un `DataTrigger` su `IsExporting` per invertirne la visibilità: normalmente si vede solo la
checkbox (comportamento a schermo identico a prima), durante l'esportazione si vede solo il
`TextBlock`. Il binding risale fino allo `UserControl` (`RelativeSource AncestorType=UserControl`)
perché il `DataContext` del `CellTemplate` di una riga `DataGrid` è la riga stessa
(`DettaglioInterventoRow`), non il ViewModel.

`PassaggioConsegneView.BtnPassaggioConsegne_Click` imposta `IsExporting = true`, esegue l'export
dentro un `try`, lo riporta a `false` in un `finally`. **Nessuno sfarfallio percepibile per
l'utente**, non per una temporizzazione ad hoc ma per una proprietà del modello di binding di WPF:
l'intero ciclo (impostare `IsExporting`, propagazione sincrona del binding/trigger, invalidazione del
layout, `Measure`/`Arrange`/`UpdateLayout` dentro `ExportToPdf`, `RenderTargetBitmap.Render`,
ripristino di `IsExporting`) avviene nello stesso blocco sincrono, senza mai un `await` o un
`Dispatcher.Invoke` di mezzo — quindi WPF non ha mai l'occasione di eseguire un passaggio di
rendering verso lo **schermo** con lo stato "esportazione" attivo, anche se quello stato esiste
realmente (e correttamente) nel momento in cui la bitmap viene catturata.

#### 3. Fallback "No" nelle celle vuote — solo ultime 4 colonne, solo righe compilate

Richiesta chiarita con il committente dopo un primo giro ambiguo (screenshot della tabella
Movimenti): il fallback si applica **solo** a DATA INGRESSO/ORA INGRESSO/DATA USCITA/ORA USCITA (non
a TRENO/LOCO, già popolate correttamente dall'autocompilazione da VERIFICHE) e **solo** sulle righe
già "compilate" — cioè con Treno o Loco presenti. Le righe fra le dieci pre-create ancora
interamente inutilizzate restano vuote anche in quelle 4 colonne.

`RowFilledEmptyToNoConverter` (`PassaggioConsegneConverters.cs`), `IMultiValueConverter` puro: prende
in ingresso `[Treno, Loco, valore del campo]` via `MultiBinding` su ciascuna delle 4 colonne. Se il
campo ha un valore lo restituisce invariato; se è vuoto restituisce `"No"` quando Treno o Loco non
sono vuoti, altrimenti stringa vuota. **Il fallback non viene mai scritto nel modello**: `ConvertBack`
scrive nella sola cella modificata (gli altri due valori del `MultiBinding`, Treno e Loco, restano
inalterati tramite `Binding.DoNothing`) esattamente ciò che il tecnico digita — `passaggio_consegne.json`
continua a contenere stringa vuota per un campo mai compilato, mai la lettera "No": il fallback resta
un fatto di presentazione, non di dati salvati. Essendo un `MultiBinding` su Treno e Loco, la cella si
riaggiorna automaticamente anche quando quei due campi vengono compilati in un momento successivo
dall'autocompilazione da VERIFICHE, non solo quando cambia la cella stessa.

**8 test** in `RowFilledEmptyToNoConverterTests.cs`: campo valorizzato restituito invariato (anche con
spazi interni, per escludere che vengano scambiati per vuoti), fallback "No" con solo Treno presente,
fallback "No" con sola Loco presente, riga interamente vuota → stringa vuota (il caso che distingue
questo converter da un fallback ingenuo "vuoto → No"), Treno/Loco fatti di soli spazi trattati come
assenti, `ConvertBack` che scrive solo il terzo valore lasciando gli altri due a `Binding.DoNothing`,
valore nullo in `ConvertBack` gestito senza eccezioni.

#### Non toccato, deliberatamente

`PassaggioConsegneViewModel.OpzioniSiNo` (`ObservableCollection<string>` con `"SI"`/`"NO"`) non è
referenziata da alcun binding XAML — verificato con una ricerca su tutto il modulo, non per
supposizione: è codice morto preesistente. Lasciata invariata perché normalizzarla non era richiesto
e avrebbe ampliato lo scope oltre quanto chiesto per una collezione che, non essendo usata, non ha
alcun effetto osservabile.

**Build/test:** `dotnet build` → 0 errori, 0 warning. `dotnet test` → **204/204 superati**
(181 preesistenti + 23 nuovi), confermati su 5 esecuzioni consecutive. Eseguibile avviato
manualmente, nessuna eccezione allo startup.

**Cosa non è stato verificato in questo ambiente** (limite dell'ambiente, non del codice — stesso
limite dichiarato più volte in sessioni precedenti): senza un tool di automazione UI Windows non è
stato possibile verificare **a schermo** che il PDF esportato mostri davvero "Sì"/"No" testuale senza
il quadratino, che il fallback "No" compaia correttamente nella tabella Movimenti, e che riaprendo
l'app con un `passaggio_consegne.json` di un giorno precedente la data mostrata sia davvero quella
odierna. Sono stati verificati: build pulita, compilazione XAML senza errori (che valida
staticamente le chiavi delle risorse, i `MultiBinding` e i `RelativeSource`), i 23 test sulla logica
pura, e l'avvio dell'app senza eccezioni. Vedi il punto 28 della checklist §7.1.

#### Correzione successiva, stessa sessione: `RelativeSource AncestorType=UserControl` inaffidabile su righe aggiunte dopo il caricamento

Il committente ha verificato il punto 2 sul campo e segnalato: le righe presenti al caricamento
mostravano correttamente "Sì"/"No" accanto alla checkbox, ma le righe aggiunte con "+ Aggiungi
Intervento" **dopo** mostravano la checkbox senza alcuna etichetta.

Il binding `{Binding DataContext.IsExporting, RelativeSource={RelativeSource AncestorType=UserControl}}`
usato nei due stili `ExportAwareCheckBoxStyle`/`ExportAwareSiNoTextStyle` risaliva un percorso lungo e
attraversato da molti livelli intermedi generati (DataGrid → righe → `Border` → `StackPanel` →
`ScrollViewer` → `UserControl`). Per le righe presenti fin dal primo caricamento, quando l'intero
albero visuale viene costruito in un'unica passata connessa dall'alto verso il basso, questo percorso
si risolve correttamente. Per una riga aggiunta **dopo**, il container della sua cella può essere
generato dal `DataGrid` prima che quella catena lunga sia interamente connessa — un problema noto di
WPF con `RelativeSource`/`AncestorType` dentro `ItemsControl` virtualizzati, non specifico di questa
applicazione.

**Corretto accorciando il percorso di risalita da `AncestorType=UserControl` a
`AncestorType=DataGrid`**: il `DataGrid` immediatamente contenitore esiste per costruzione prima che
una sua cella possa esistere, quindi la risalita a un solo livello è garantita indipendentemente da
quando la riga è stata aggiunta. È il pattern standard e documentato per raggiungere il `DataContext`
di un ViewModel da dentro un `DataGridTemplateColumn.CellTemplate`, più robusto di una risalita a un
antenato distante.

> ⚠️ **Onestà sul livello di certezza.** Non è stato possibile riprodurre il problema in questo
> ambiente (nessun tool di automazione UI Windows disponibile, §6.1-undecies): la diagnosi si basa
> su un meccanismo WPF noto e ben documentato per questa esatta combinazione (RelativeSource +
> ItemsControl virtualizzato + riga aggiunta a runtime), non su un'osservazione diretta del difetto.
> La correzione è comunque **strettamente migliorativa e a rischio nullo** — un percorso di risalita
> più corto e più standard non può peggiorare nulla — ma se il sintomo dovesse persistere dopo questo
> fix, serve sapere: (a) se accade sempre o solo a volte, (b) se scorrere la griglia o cambiare
> scheda e tornare indietro fa ricomparire l'etichetta (indicherebbe un problema di timing alla
> creazione del container, coerente con questa diagnosi) o se resta assente anche dopo (indicherebbe
> una causa diversa, probabilmente nei dati piuttosto che nel rendering).

**Build/test dopo la correzione:** `dotnet build` → 0 errori, 0 warning. `dotnet test` → 204/204
superati (nessun nuovo test: il comportamento è puramente di rendering WPF, non coperto dalla suite
per lo stesso motivo per cui `RenamePreviewDialog`/`ProgressOverlay` non lo sono, §6.5). Eseguibile
avviato manualmente, nessuna eccezione.

#### Terzo giro, stessa sessione: la causa vera non era quella sopra

Il committente ha allegato un secondo screenshot dopo il fix precedente: il sintomo era peggiorato,
non risolto — una riga mostrava **solo testo** "Sì"/"No" **senza alcuna checkbox visibile**, un'altra
non mostrava **né** checkbox **né** testo. Questo esclude direttamente l'ipotesi precedente (un
binding che fallisce a risolversi lascerebbe la checkbox visibile con la sua Content, mai il
contrario) e ha indicato la causa reale: `IsExporting` era **visibilmente `true` a schermo**, non
solo durante la cattura — la modalità "esportazione" (checkbox nascosta, solo testo) stava
comparendo nell'interfaccia normale, non nel solo PDF.

**Causa.** `BtnPassaggioConsegne_Click` teneva `IsExporting = true` per tutta la durata del blocco
`try`, che includeva **anche** `PassaggioConsegneEmailService.OpenDraftEmail` — chiamata che crea un
oggetto COM Outlook (`Activator.CreateInstance`, poi `mailItem.Display`). Una chiamata verso un
server COM STA fuori processo può **pompare internamente la coda messaggi di Windows** durante
l'attesa del marshalling — la stessa coda da cui WPF pesca i propri cicli di rendering — e questo dà
a WPF l'occasione di disegnare un frame con `IsExporting` ancora attivo mentre Outlook si avvia
(operazione da secondi, non istantanea: tempo più che sufficiente perché l'utente veda lo stato
intermedio, altro che "nessuno sfarfallio"). L'assunto scritto nel commento della proprietà —
"tutto resta sincrono quindi nessuno sfarfallio" — era vero **solo** per `ExportToPdf` (I/O e
rendering WPF puri, nessuna chiamata COM, nessun pompaggio messaggi) e falso includendo
`OpenDraftEmail`, che invece ci stava dentro. La seconda riga senza né checkbox né testo era
probabilmente un frame "strappato", catturato a metà di un passaggio di layout/render mentre la UI
restava bloccata in attesa di Outlook — coerente con la stessa causa, non un difetto separato.

**Corretto restringendo la finestra `IsExporting = true` alla sola chiamata a `ExportToPdf`**:
`OpenDraftEmail` parte ora **dopo** che `IsExporting` è già tornato a `false`, fuori dal blocco
`try`/`finally` che lo protegge. La cattura `RenderTargetBitmap` in sé non coinvolge COM né pompaggio
di messaggi, quindi confinare la modalità "esportazione" a quel solo passo elimina la finestra di
tempo in cui poteva diventare visibile.

**Lezione per letture future:** l'ipotesi del giro precedente (`RelativeSource AncestorType`
inaffidabile su righe aggiunte a runtime) resta un miglioramento legittimo e a rischio nullo — non è
stata ritirata — ma **non era la causa di questo sintomo**. La diagnosi corretta è arrivata solo
confrontando **due** screenshot in sequenza (prima: checkbox visibile senza testo; dopo il primo fix:
testo visibile senza checkbox) — un singolo screenshot non l'avrebbe resa distinguibile dall'ipotesi
sbagliata. Se una correzione basata su un meccanismo "noto ma non osservato" non risolve un sintomo
segnalato, il passo successivo è cercare cosa **cambia** fra i due tentativi, non solo se il sintomo
persiste.

**Build/test dopo la correzione:** `dotnet build` → 0 errori, 0 warning. `dotnet test` → 204/204
superati. Eseguibile avviato manualmente, nessuna eccezione.

> ⚠️ **Ancora da confermare sul campo.** Anche questa correzione non è stata verificabile a schermo in
> questo ambiente (stesso limite dichiarato sopra). La spiegazione è però più solida della precedente:
> non si basa su un meccanismo WPF "noto in generale", ma su una lettura diretta e specifica del
> codice che collega esattamente la sequenza osservata (checkbox nascosta + solo testo, a schermo, per
> un tempo percepibile) a un'operazione COM realmente presente nello stesso blocco sincrono.

#### Quarto giro, stessa sessione: causa reale trovata, era strutturale — non di timing

Il committente ha allegato **due** screenshot in sequenza (schermo e PDF generato dallo stesso stato)
dopo il terzo fix: il sintomo era identico a prima, sulla stessa riga, **in entrambe le modalità**.
Questo è il dato decisivo che ha smontato **entrambe** le ipotesi precedenti: se il problema fosse
stato di *timing* (checkbox/testo che si scambiano nel momento sbagliato, come nei tentativi 2 e 3),
i due screenshot — schermo normale e PDF — avrebbero dovuto mostrare esiti **diversi** fra loro. Li
mostravano invece **identici** sulla stessa riga: l'etichetta "Sì"/"No" mancava lì a prescindere da
quale elemento (`CheckBox.Content` o `TextBlock.Text`) fosse quello visibile in quel momento. Il
problema non era MAI stato "quale elemento si vede", ma "cosa mostra l'elemento", in entrambi i casi.

**Causa reale.** Ogni cella booleana aveva due binding **diversi** sulla stessa riga: `IsChecked` legge
`CompilazioneOdlBool` (il campo bool) **direttamente**; `Content`/`Text` leggevano `CompilazioneOdl`
(una proprietà **stringa derivata**, il cui `PropertyChanged` viene sollevato **a mano** dentro il
setter del bool: `OnPropertyChanged(nameof(CompilazioneOdl))`). In tutti gli screenshot, lo stato
spuntato/despuntato della checkbox (`IsChecked`) era **sempre** corretto; solo l'etichetta derivata
falliva, sulla riga che cambiava di prova in prova. L'unica differenza strutturale fra un binding che
funzionava sempre e uno che falliva a intermittenza sulla stessa riga era esattamente quel salto in
più — la notifica propagata manualmente su una proprietà derivata, invece di un binding diretto sulla
sorgente. Non è stato necessario isolare il meccanismo WPF esatto per cui quel salto falliva talvolta
(virtualizzazione/rigenerazione dei container di una riga, con ordine di applicazione dei binding
diverso da quello di `IsChecked` — la spiegazione più plausibile, ma qui non decisiva): bastava
eliminare il salto.

**Corretto eliminando le proprietà stringa derivate dal percorso di visualizzazione.**
`BoolToSiNoConverter` (nuovo, in `PassaggioConsegneConverters.cs`): converter stateless
`bool → "Sì"/"No"`. `Content` e `Text` delle 5 celle ora leggono lo **stesso** campo bool di
`IsChecked` (es. `Content="{Binding CompilazioneOdlBool, Converter={StaticResource BoolToSiNoConverter}}"`),
non più `CompilazioneOdl`. Se `IsChecked` è corretto — e lo era sempre, in ogni screenshot — ora lo è
anche il testo, perché condividono **esattamente lo stesso binding**, non due binding paralleli su
proprietà diverse che potevano disallinearsi. Le proprietà stringa derivate (`CompilazioneOdl`,
`ChiusuraTicket`, `CompReport`, `EmailIngegneria`, `AggiornareVerifiche`) restano nel modello,
corrette, semplicemente non più usate da questa vista.

**8 test** in `BoolToSiNoConverterTests.cs`: mappatura `true`→"Sì"/`false`→"No", valori non booleani
(inclusi `null`) trattati come "No" invece di lanciare, `ConvertBack` che riconosce solo la stringa
esatta "Sì" come vero.

**Lezione, la più concreta delle quattro di questa sessione:** le prime due correzioni erano basate su
meccanismi WPF "noti in generale" applicati per analogia, non su una lettura che spiegasse **perché
proprio quella riga**, ogni volta diversa. La correzione risolutiva è arrivata confrontando cosa
**cambiava** e cosa **restava costante** fra un binding funzionante (`IsChecked`) e uno che falliva
(`Content`/`Text`) sulla stessa identica istanza di riga, nello stesso identico momento — non
cercando un meccanismo WPF plausibile, ma cercando la differenza strutturale fra i due binding.

**Build/test dopo la correzione:** `dotnet build` → 0 errori, 0 warning. `dotnet test` → **212/212
superati** (204 preesistenti + 8 nuovi), confermati su 3 esecuzioni consecutive. Eseguibile avviato
manualmente, nessuna eccezione.

> ⚠️ **Ancora da confermare sul campo**, per lo stesso limite d'ambiente dichiarato sopra — ma qui la
> certezza è più alta delle tre correzioni precedenti: non elimina "un rischio teorico", elimina
> l'unica differenza strutturale osservata fra un binding-controllo positivo (`IsChecked`, sempre
> corretto in ogni screenshot) e il binding difettoso (`Content`/`Text`).

### 6.1-duodecies Sprint 10 — rimozione completa del modulo PASSAGGIO DI CONSEGNE in vista della riscrittura da zero

> ⚠️ **Nota di lettura per chi arriva qui in futuro.** Questa voce documenta una **rimozione**, non
> un'evoluzione: il codice descritto nelle sezioni §4.13, §6.1-bis (scoperta #3), §6.1-sexies
> (criticità E/F), §6.1-nonies, §6.1-decies e §6.1-undecies **non esiste più** nel repository a partire
> da questa sessione. Quelle sezioni **non sono state riscritte al passato** e restano come registro
> storico di cosa fu fatto e perché, utile soprattutto come lezione tecnica per la riscrittura (vedi
> "Cosa resta utile per la riscrittura" più sotto) — ma qualunque riferimento a un file, un metodo o un
> comportamento **attuale** del modulo PASSAGGIO DI CONSEGNE in quelle sezioni è da considerare
> obsoleto. Lo stato corrente è descritto in §1, §2.1, §2.2, §2.5, §2.6, §2.7.

**Richiesta del committente (23/08/2026).** Riprogettare completamente da zero il modulo "Passaggio di
Consegne", a partire da una codebase ripulita da ogni residuo della vecchia implementazione, mantenendo
la soluzione compilabile. Le nuove specifiche dettagliate arriveranno in una sessione successiva: questa
voce copre **solo** la rimozione, non ancora la riscrittura.

**Rimozione fisica dei file dedicati** (`PersonalAutomationTool/modules/passaggio_consegne/`, intera
cartella eliminata):
- `PassaggioConsegneView.xaml` + `PassaggioConsegneView.xaml.cs`
- `PassaggioConsegneViewModel.cs`
- `PassaggioConsegneModels.cs` (`RapportinoTurnoModel`, `MovimentoTrenoRow`, `DettaglioInterventoRow`,
  `InterventoNonSvoltoRow`, `RapportiniDataContainer`)
- `PassaggioConsegneConverters.cs` (`RowFilledEmptyToNoConverter`, `BoolToSiNoConverter`)
- `PassaggioConsegnePdfExporter.cs`
- `PassaggioConsegneEmailService.cs`

**Test dedicati rimossi** (`PersonalAutomationTool.Tests/Modules/PassaggioConsegne/`, intera cartella
eliminata): `PassaggioConsegneViewModelTests.cs`, `PassaggioConsegneModelsTests.cs`,
`RowFilledEmptyToNoConverterTests.cs`, `BoolToSiNoConverterTests.cs` — 31 test in tutto (23 + 8, vedi
§6.1-undecies per la loro origine).

**Disaccoppiamento dal resto dell'app:**
- `MainWindow.xaml` — rimosso il pulsante `BtnPassaggioConsegne` dalla navbar.
- `MainWindow.xaml.cs` — rimossi lo `using PersonalAutomationTool.Modules.PassaggioConsegne;` e il
  metodo `Nav_PassaggioConsegne`.
- `DestinatariManager.cs` (`modules/destinatari_mail/`) — rimosso `EnsurePassaggioConsegneActions`
  (il metodo che, a ogni `LoadConfig()`, inseriva una voce "Passaggio di consegne" mancante in
  `destinatari.json`) insieme alla sua chiamata da `LoadConfig()`, e rimosse le 5 voci
  `ActionName = "Passaggio di consegne"` dalla configurazione di default generata per E404P, ETR700,
  ETR1000, ETR1000IF, ETR1000FH. **`DestinatariManager.GetRecipients(trainType, actionName)` è stato
  mantenuto**: è un'API generica (qualunque coppia treno/azione), non esclusiva del modulo rimosso, e
  resta utilizzabile dalla riscrittura per recuperare i destinatari se la nuova implementazione
  riprenderà l'invio email.
- `HomeView.xaml` — aggiornato un commento che confrontava la virtualizzazione di `HomeView` con
  `PassaggioConsegneView` (la vista non esiste più, il confronto non aveva più senso).
- Nessun'altra istanziazione, `using` o riferimento residuo trovato (verificato con una ricerca
  case-insensitive di "PassaggioConsegne" sull'intero repository, fuori da questo file).

**Dato non toccato.** `PersonalAutomationTool/bin/Debug/net10.0-windows/data/passaggio_consegne.json`
(output di build, contiene gli ultimi rapportini salvati da esecuzioni precedenti) **non è stato
cancellato**: è dato generato a runtime, non codice, e non impedisce la build. Nessun codice lo legge o
scrive più. Vedi §2.6.

**Verifica.** `dotnet clean` sull'intera `.sln`, poi `dotnet build` → **0 errori, 0 warning** su
`PersonalAutomationTool` e `PersonalAutomationTool.Tests` (i 2 warning NU1510 residui sono preesistenti
su `TestClosedXML`, fuori scope, vedi §6.5). `dotnet test` → **181/181 superati** (erano 212 prima
della rimozione dei 31 test dedicati).

**Cosa resta utile per la riscrittura** (lezioni dal codice rimosso, da rileggere quando arriveranno le
nuove specifiche, non da riapplicare automaticamente):
- **Cattura a bitmap per l'export PDF.** `PassaggioConsegnePdfExporter` catturava l'intera vista con
  `RenderTargetBitmap` e imponeva un tetto di 8 milioni di pixel (riducendo i DPI, non le dimensioni
  logiche) per non finire nella Large Object Heap su hardware con poca RAM — vedi §4.13 e §6.1-sexies
  (criticità E). Se la riscrittura userà ancora un export "a schermata", questo vincolo va riproposto.
- **Rilascio COM Outlook.** `PassaggioConsegneEmailService.OpenDraftEmail` seguiva lo stesso pattern di
  `EmailService`: riferimenti COM dichiarati fuori dal `try`, rilasciati in `finally` con una funzione
  che assorbe gli errori del singolo rilascio — vedi §4.4.
- **Autocompilazione da VERIFICHE.** Il vecchio ViewModel si agganciava a
  `VerificheViewModel.OnVerificheDataUpdated` (evento statico, ancora presente e generico, §2.5) per
  popolare la tabella Movimenti; la lettura iniziale era stata spostata su thread pool per non bloccare
  l'apertura del modulo — vedi §6.1-sexies (criticità F).
- **Sottoscrizione statica mai rilasciata.** Era la criticità **D** aperta in §6.4: la lambda su
  `OnVerificheDataUpdated` non aveva mai un `-=` corrispondente. Innocuo solo perché `MainWindow` tiene
  una sola istanza per vista; da non ripetere ciecamente se la riscrittura cambia quel presupposto.
- **Formato dati storico.** `RapportiniDataContainer` (Etr700/Etr1000/Etr500, ciascuno un
  `RapportinoTurnoModel`) serializzato in `data\passaggio_consegne.json`. Se la riscrittura deve
  recuperare i rapportini già salvati dai tecnici, questo è lo schema da leggere per un'eventuale
  migrazione — il file fisico non è stato toccato (vedi sopra).
- **Le tre correzioni di prodotto dello Sprint 9** (§6.1-undecies): data odierna forzata dopo il
  caricamento, checkbox nascoste a favore del testo "Sì"/"No" nell'export, fallback "No" limitato alle
  righe già compilate — tutti requisiti comportamentali confermati dal committente sul vecchio modulo,
  probabilmente da riproporre nella riscrittura salvo indicazione contraria nelle nuove specifiche.

**In attesa delle nuove specifiche del committente.** Nessuna decisione di design per la riscrittura è
stata presa in questa sessione: questa voce si ferma alla rimozione pulita.

### 6.1-terdecies Sprint 11 — igiene del repository: eliminazione dei residui scratch e untracking dei build artifact

**Richiesta del committente (23/08/2026, subito dopo lo Sprint 10).** Ripulire la cartella di lavoro da
file orfani, temporanei e residui di vecchie prove, mantenendo la soluzione funzionante al 100%, con un
audit preventivo da approvare prima di ogni cancellazione.

**Scoperta che ha guidato tutto lo sprint.** Il `.gitignore` era **già corretto e completo** (ignorava
`bin/`, `obj/`, `scratch/`, `build_*.txt`, `.DS_Store` da §6.1-bis). Il problema non era una regola
mancante: quei file erano stati committati **prima** che il `.gitignore` esistesse, e Git non applica le
regole di ignore retroattivamente ai file già tracciati. La correzione non era quindi in `.gitignore` ma
in `git rm --cached`. **Chi in futuro trovasse file ignorati ma ancora tracciati non cerchi il bug nel
`.gitignore`.**

**Audit preventivo (Fase 1).** 805 file tracciati, di cui **669 artefatti di build (83%)**. Verificati
**17 tipi candidati a "classe orfana"** (`InverseBooleanToVisibilityConverter`, `RenamePreviewDialog`,
`ProgressOverlay`, `TrainCardModel`, `FileOperationRetry`, `MouseWheelScrollBehavior`,
`PendingMaintenanceModel`, `ExcelFieldViewModel`, `FlotteCache`, `RenamerLog`, `LogDumpFolderName`,
`ExcelFolderParser`, `PdfRenamePlanner`, `VerificheExcelReader`, `ShortcutsManager`, `TrainViewHelper`,
`ReportInterventiWriter`): **nessuna classe orfana**, ognuna ha un consumatore reale.
`ReportInterventiWriter` è l'unica con 0 riferimenti nell'app, ma è **dead code deliberato** (§5.4,
§6.1-septies) coperto da 30 test: **tenuto**.

**Eliminati:**

| Elemento | Peso | Perché |
|---|---|---|
| `TestClosedXML/` (152 file tracciati) | 104 MB | Harness console **manuale** (129 righe, 3 test): non gira con `dotnet test`, va lanciato a mano. Superato da `PersonalAutomationTool.Tests`. Rimosso prima dalla `.sln` con `dotnet sln remove`, poi da disco |
| `scratch/` (92 file tracciati) | 64 MB | Già in `.gitignore` ma tracciata: `test.zip`, un pacchetto `.xlsx` estratto, `debug_ticket.txt`, un progetto `ExcelTest` mai nella `.sln` |
| `ep_test.cs`, `test.cs` (root) | 2,4 KB | **Fuori da ogni `.csproj` → mai compilati.** UTF-16 su riga singola, path hardcoded a un profilo utente non più esistente. `test.cs` fa `XLWorkbook.Save()`, cioè **l'operazione vietata dall'invariante §5.4**: tenerlo era un rischio di copia-incolla |
| `build_last.txt`, `build_out.txt` | 30 KB | Log di build committati per errore, già in `.gitignore` |
| `.DS_Store` × 3 | 24 KB | Metadati macOS, inutili su Windows, già in `.gitignore` |

**Untracked ma NON cancellati da disco:** i 669 file sotto `bin/` e `obj/`, con
`git rm -r --cached`. Scelta esplicita del committente: l'eseguibile compilato resta utilizzabile e i
file di configurazione già personalizzati nella cartella di output (`destinatari.json`,
`shortcuts.json`) non vengono persi. Verificato dopo `dotnet clean` che `destinatari.json` sopravvive —
`clean` rimuove solo gli output tracciati da MSBuild, non i file generati a runtime.

**La copertura di test NON è stata sacrificata alla pulizia.** `TestClosedXML/Program.cs` conteneva 3
verifiche, e il controllo ha rivelato che **nessuna delle tre aveva un equivalente in xUnit**:
`ExcelViewModel.MatchesTrain`, il parsing di `ChiusuraTicketDialog` e il round-trip di
`DestinatariManager`. Cancellare il progetto senza altro avrebbe quindi *ridotto* la copertura, non solo
la dimensione del repository. Prima della cancellazione:
- `ExcelViewModel.MatchesTrain` è passata da `private static` a **`internal static`** — stesso
  trattamento già usato per `EmailService.BuildHtmlBody` e `HomeViewModel.NormalizeTicketPrefix`,
  sfruttando l'`InternalsVisibleTo` già presente in `AssemblyInfo.cs`. **Nessuna riflessione**: il vecchio
  harness la invocava via `BindingFlags.NonPublic`, il test nuovo la chiama direttamente.
- Creato `ExcelViewModelMatchesTrainTests.cs` (**21 test Tier 1**): i 3 casi ereditati dall'harness più
  l'estensione a tutte le grafie con cui la variante I-F compare sui nomi reali (`1000IF`, `Italia`,
  `Francia`, `ITA-FRA`, `I-F`), verificata in **entrambe le direzioni** come richiede §5.3-bis, più
  case-insensitivity e il caso in cui il *percorso* contiene un token di flotta diverso dal *nome file*.

> ⚠️ **Restano scoperte** le altre 2 verifiche dell'harness: il parsing di `ChiusuraTicketDialog`
> (istanzia un dialog WPF, richiede STA) e il round-trip di `DestinatariManager` (scrive
> `destinatari.json` nella cartella di output). Non sono state portate perché richiedono WPF e I/O reale
> sulla cartella di build, fuori dal perimetro **per costruzione** di `PersonalAutomationTool.Tests`
> (§2.1: zero dipendenza da WPF). Sono ora **debito di test dichiarato**, non copertura persa in
> silenzio: chi vorrà colmarlo dovrà prima decidere se ammettere test WPF nel progetto.

> ⚠️ **Nota su `MatchesTrain`, da non confondere.** Opera sui **nomi dei file "Report Interventi"**, non
> sui nomi di sottocartella LOG/DUMP: **non** delega a `ExcelFolderParser` e i 44 test di
> `ExcelFolderParserTests` **non la coprivano**. Sono due percorsi indipendenti che implementano la
> stessa distinzione di flotta: una modifica all'uno non è coperta dai test dell'altro. Se un giorno si
> unificassero, questa duplicazione sparirebbe — ma sarebbe un intervento di §6.2, non di pulizia.

**Verifica.** `dotnet clean` + `dotnet build` sull'intera `.sln` → **0 errori e 0 warning assoluti**.
È un miglioramento reale rispetto a tutti gli sprint precedenti, che chiudevano con "0 warning *sui
progetti principali*, più 2 preesistenti in `TestClosedXML`": quei 2 `NU1510` venivano da
`System.Drawing.Common` in `TestClosedXML.csproj` — pacchetto che, verificato, **`Program.cs` non usava
nemmeno**, così come non usava `ClosedXML` né `EPPlus` (i 3 `PackageReference` erano tutti orfani).
Eliminato il progetto, il rumore di build è sparito con lui. `dotnet test` → **202/202 superati**.

**Risultato: da 805 a 97 file tracciati** (-88%), ~168 MB liberati, due soli progetti nella `.sln`,
entrambi reali.

**Lezione per le prossime sessioni.** Un progetto "usa e getta" aggiunto alla `.sln` per una verifica
rapida è sopravvissuto per mesi, accumulando 104 MB, 3 dipendenze mai usate e i 2 unici warning della
build — e per giunta era diventato l'unico custode di una verifica che nessun altro test copriva, il che
ha reso la sua rimozione più delicata di quanto sembrasse. Per una verifica rapida, un test in
`PersonalAutomationTool.Tests` costa meno e non lascia sedimenti.

### 6.1-quaterdecies Sprint 12 — riscrittura da zero del modulo PASSAGGIO CONSEGNE

**Contesto.** Lo Sprint 10 (§6.1-duodecies) aveva rimosso il vecchio modulo su richiesta del
committente. Qui viene ricostruito da zero sulla base del **template Excel reale**
("rapportino di turno.xlsx"), fornito in questa sessione e prima mai visto: è la fonte di verità della
struttura, e averlo ha cambiato diverse scelte rispetto alla vecchia implementazione.

#### Struttura letta dal template (fonte di verità)

Il workbook ha 3 fogli operativi — `ETR500`, `ETR700`, `ETR1000` — **identici fra loro tranne il
sottotitolo di riga 4**. Area di stampa `A1:I34`, `fitToPage` al **63%**, A4 **orizzontale**, centrato.

| Blocco | Righe Excel | Struttura colonne (merge) | Righe dati |
|---|---|---|---|
| Intestazione | 1-2 | logo in A; `B1:G1` titolo, `H1` DATA, `I1` valore; riga 2: NOME `B2:C2`, COGNOME `E2:F2`, ORA-INIZIO/FINE `H2`/`I2` | — |
| Attività richieste da ingegneria | 3-15 | `A` \| `B:C` \| `D:E` \| `F` \| `G` \| `H` \| `I` | **10** |
| Dettaglio interventi | 16-22 | `A` \| `B:D` \| `E` \| `F` \| `G` \| `H` \| `I` | **5** |
| Interventi non svolti | 23-34 | `A` \| `B` \| `C:E` \| `F` \| `G` \| `H` \| `I` | **10** |

> ⚠️ **Le etichette sono riprodotte alla lettera dal foglio**, refusi inclusi: `CORRETIVA` (una sola
> "T"), `CHIUSURA TICKET MAXIMO+ EMAIL` (senza spazio prima del "+"), `COMP.REPORT INTERVENTI` (senza
> spazio dopo il punto). Il committente le aveva riscritte in forma "corretta" nella richiesta, ma la
> consegna era *replicare fedelmente* il template: il tecnico deve riconoscere il proprio documento.
> Se un giorno si volessero correggere, vanno corrette **anche nel foglio Excel**, non solo qui.

#### La decisione strutturale: PDF vettoriale al posto della cattura schermo

La vecchia versione fotografava la vista WPF con `RenderTargetBitmap`. Il nuovo esportatore
(`PassaggioConsegnePdfExporter`) **disegna** il rapportino con primitive PdfSharp a partire da un
`RapportinoSnapshot` immutabile. Non è un dettaglio realizzativo: è la scelta da cui discende quasi
tutto il resto.

| Problema della prima versione | Come sparisce |
|---|---|
| **E** (§6.4) — bitmap Pbgra32 da decine di MB nella Large Object Heap | Non esiste alcuna bitmap. Il PDF campione pesa ~110 KB |
| **§6.1-bis scoperta #3** — griglie non virtualizzabili, o il PDF avrebbe troncato le righe fuori viewport | Il PDF non guarda le griglie: la virtualizzazione torna una libera scelta di UI |
| **§6.1-undecies** — flag `IsExporting` che nascondeva le checkbox mutando la UI, con lo sfarfallio inseguito per quattro correzioni | Nessuna proprietà viene alterata per "preparare" la stampa. La regola Si/No è applicata nello snapshot, non a schermo |
| **F** (§6.4) — I/O VERIFICHE sul thread UI | Lo snapshot è catturato sul dispatcher, il disegno gira su thread pool senza corse con l'utente che digita |
| Modulo non testabile (richiedeva una finestra WPF) | L'esportatore non tocca WPF: **PDF generato e riaperto dentro xUnit** |

**Impaginazione.** Contenuto disegnato in coordinate "naturali" (larghezza 900) con le proporzioni
reali delle 9 colonne Excel, poi **una sola trasformazione di scala** lo fa entrare in una pagina,
centrata — cioè quello che fa Excel con `fitToPage`.

> ⚠️ **Trappola nei test, trovata scrivendoli.** Il primo test asseriva `PageCount == 1`: è **vacuo**.
> PDFsharp non impagina da solo, quindi un contenuto troppo alto non produce una seconda pagina, viene
> semplicemente **tagliato al bordo** — il test sarebbe rimasto verde proprio nel caso da intercettare.
> L'invariante vera è che *larghezza e altezza in scala stiano dentro la pagina*: da qui
> `CalcolaScala`/`CalcolaIngombro` esposti come `internal` e verificati da 0 a 60 righe per tabella.

**Font.** PDFsharp 6 non presume più una piattaforma: senza
`GlobalFontSettings.UseWindowsFontsUnderWindows = true` **nessun `XFont` si risolve** e il disegno del
testo fallisce a runtime. È il tipo di guasto che una build pulita non rivela; è coperto dal test che
genera davvero il PDF.

#### Le altre scelte, con il loro perché

- **Stato volatile** (richiesta esplicita): nessuna persistenza su disco. Il difetto della data
  "congelata" all'ultimo salvataggio (§6.1-undecies) non è più possibile *per costruzione*. Entro la
  sessione lo stato sopravvive alla navigazione, perché `MainWindow` tiene una sola istanza per vista.
- **Nessuna sottoscrizione a `OnVerificheDataUpdated`.** La prima versione si agganciava all'evento
  statico e riscriveva la tabella movimenti a ogni cambiamento sui file di flotta: **a metà turno
  questo cancella senza preavviso le date e gli orari di ingresso/uscita appena annotati a mano**.
  Ora la lettura avviene una volta all'apertura e poi solo dal pulsante "Aggiorna da VERIFICHE", con
  conferma esplicita che avverte della sovrascrittura. Chiude anche la criticità **D** di §6.4 (la
  lambda mai rilasciata), che semplicemente non esiste più.
- **Le 4 colonne di ingresso/uscita nascono a `"No"`** sulle sole righe popolate da VERIFICHE; le
  righe inutilizzate restano **completamente vuote**. Nella vecchia versione era un converter di sola
  visualizzazione; ora è un valore reale nel modello, quindi più semplice e testabile.
- **Interfacce iniettate** (`IRapportinoPdfExporter`, `IRapportinoMailService`, `INotificaUtente`) più
  una funzione per le VERIFICHE. È l'unico modulo dell'app costruito così, ed è la ragione per cui il
  flusso "Genera Mail" è verificabile per intero senza aprire Outlook, scrivere su disco o far
  comparire finestre modali. Risponde anche alla richiesta di un `IMailService` e realizza in piccolo
  l'intervento **1.7** di §6.2, finora sempre rimandato.
- **`EmailService.ComponiCorpoConFirma` estratta come funzione pura e condivisa.** La vecchia
  `PassaggioConsegneEmailService` aveva una propria copia della logica e **violava §5.5**: faceva
  `HTMLBody = corpo + firma`, cioè esattamente l'anti-pattern che manda la firma in testa all'email.
  Ora esiste una sola implementazione, usata da entrambi i moduli e coperta da 7 test: l'invariante
  §5.5 è verificabile per la prima volta senza aprire Outlook.
- **Chiavi destinatari**: la scheda "ETR 500" usa la chiave **`E404P`** in `destinatari.json` (§5.3).
  L'azione da cercare è **`"Passaggio di consegne"`** — vedi il riquadro qui sotto.

> ⚠️ **Errore commesso e corretto in questa sessione: il nome dell'azione dei destinatari.**
> La prima stesura del modulo aveva usato `"Passaggio Consegne"` e, non trovandola, aveva aggiunto a
> `DestinatariManager` un innesto (`EnsureAzioniRichieste`) che la creava. Ma la voce **esisteva già**
> in tutti i `destinatari.json` installati, sotto il nome storico `"Passaggio di consegne"`, con gli
> indirizzi reali personalizzati a mano dal tecnico. Risultato osservato dal committente su
> screenshot: **due righe quasi identiche** nella schermata DESTINATARI MAIL, e il modulo che usava
> quella sbagliata.
>
> **Correzione:** costante riportata a `"Passaggio di consegne"`, innesto rimosso del tutto,
> voci ripristinate con il nome storico in `GenerateDefaultConfig` per tutti e 5 i treni.
> Nessun dato perso: l'innesto agiva solo in memoria, quindi il file su disco non era mai stato
> riscritto — verificato dopo la correzione.
>
> **Lezione, valida oltre questo caso:** una configurazione utente già installata è un'interfaccia
> con un contratto, non uno spazio vuoto da popolare. Prima di introdurre una chiave nuova va
> verificato cosa contiene davvero il file sulla macchina di destinazione — qui sarebbe bastato
> guardarlo. Due nomi che differiscono per una sola parola sono inoltre indistinguibili a colpo
> d'occhio nella UI, ed è per questo che il difetto è sopravvissuto fino allo screenshot.
> Protetto ora da `AzioneDestinatariTests` (6 test), che verifica il nome esatto, la risoluzione dei
> destinatari per tutte e 3 le flotte, e **l'assenza di voci quasi-duplicate**.
- **Logo.** `Assets/logo-isman.png`, estratto dal template ed **incorporato nell'assembly** con
  `LogicalName` esplicito (un nome derivato dal percorso si romperebbe in silenzio rinominando la
  cartella). È decorativo: se manca, il rapportino resta valido.

#### Deviazione dichiarata dalla richiesta: destinatari da SQLite

> La richiesta diceva di leggere i destinatari "dal database SQLite (tabella rubrica/destinatari)
> filtrata per la specifica flotta". **Non è realizzabile come scritto, e la verifica lo dimostra:**
> `emails.db` contiene `indirizzi_email(id, nome, email, categoria)` dove `categoria` è
> l'**organizzazione** ("Hitachi Rail", "Iscot", "ADV Service", "Sovel Rail Traction"), non la flotta.
> Non esiste alcuna colonna su cui filtrare per ETR 500/700/1000.
>
> La mappa **flotta × azione → destinatari To/Cc** vive in `destinatari.json`, gestita da
> `DestinatariManager` ed editabile dal tecnico nella schermata DESTINATARI MAIL. È quella che il
> modulo usa. `emails.db` resta la rubrica generica usata da `RubricaDialog`. Se in futuro si volesse
> davvero spostare i destinatari su SQLite, servirebbe prima aggiungere una dimensione "flotta" allo
> schema — è una modifica di dati, non di codice.

#### Copertura di test: da 0 a 78

| Suite | Test | Cosa copre |
|---|---|---|
| `PassaggioConsegneModelsTests` | 26 | orari dei 4 turni, regola Si/No/vuoto, nozione di "riga compilata", struttura iniziale conforme al template |
| `PassaggioConsegneViewModelTests` | 24 | tre schede e loro chiavi, raggruppamento VERIFICHE per treno, flusso "Genera Mail" completo, fallimenti di PDF e Outlook, reset |
| `PassaggioConsegnePdfExporterTests` | 12 | PDF vero su disco, risoluzione dei font, ingombro entro la pagina, celle con testo sproporzionato |
| `ComponiCorpoConFirmaTests` | 7 | invariante §5.5 (corpo dentro la firma) |
| `AzioneDestinatariTests` | 6 | nome esatto dell'azione in `destinatari.json`, risoluzione per le 3 flotte, assenza di voci quasi-duplicate (vedi il riquadro sopra) |
| `PassaggioConsegneSnapshot` (dentro le suite sopra) | 9 | applicazione della regola Si/No al momento della cattura |

**Verifica della vista.** Il XAML è compilato in BAML dalla build, quindi errori di tipo o di sintassi
farebbero fallire la compilazione; ma **istanziazione, `StaticResource` e binding sono errori di
runtime**. Sono stati verificati con un harness WPF usa-e-getta creato **fuori dal repository** (nella
cartella temporanea di sessione, poi cancellato — la lezione di §6.1-terdecies sui progetti scratch che
sedimentano): carica la vista, la rende, cambia tutte e tre le schede e **intercetta il trace del
motore di binding**. Esito: nessuna eccezione, **nessun errore di binding**.

**Non verificato in questo ambiente, resta al committente** (punto 29 di §7.1): l'aspetto del PDF —
manca un rasterizzatore, `convert` su questa macchina è l'utility Windows, non ImageMagick — e la
bozza Outlook, perché Office non è installato qui.

### 6.1-quindecies Sprint 13 — "Verifica Eseguita": archiviazione delle verifiche nei file Hitachi

**È la prima funzionalità dell'applicazione che *scrive* nei file Excel di Hitachi.** Fino a qui
VERIFICHE era di sola lettura ed EXCEL scriveva solo nel Report Interventi via Interop. Qui si
modifica un workbook condiviso su OneDrive con dieci anni di storico dentro: il rischio non è il
crash, è il danno silenzioso al lavoro del reparto.

#### Cosa fa

Un pulsante "Verifica Eseguita" su ogni riga delle tre tabelle di flotta (non nel riepilogo). Al
click: dialog "Cognome?" → copia di sicurezza del file nella cartella OLD → riga copiata nel foglio
storico dell'anno corrente con la data di chiusura odierna → riga rimossa dal foglio principale con
shift verso l'alto → file rinominato `{prefisso} {ddMMyy} {HH_mm} {Cognome}.xlsx` → ricarica delle
tabelle. Annullare, o confermare con il campo vuoto, interrompe **prima** di qualsiasi accesso al
file: non viene creato nemmeno il backup.

#### Le quattro assunzioni della specifica smentite dai file reali

Il committente ha fornito i tre workbook veri. Erano indispensabili: **quattro punti della richiesta
si sono rivelati diversi dalla realtà**, e ciascuno avrebbe prodotto un danno silenzioso.

| Specifica | Realtà nei file | Conseguenza se non verificato |
|---|---|---|
| Struttura uniforme fra flotte | ETR500 ha 5 colonne e uno storico **senza intestazioni**; ETR700 e ETR1000 ne hanno 8 | Colonne scritte a caso sullo storico ETR500 |
| Foglio storico "dell'anno corrente" | Tre convenzioni: `STORICO 2026`, `STORICO 22-24-25-26`, `STORICO '22-'23-'24-'25-'26` | Nessun foglio trovato su 2 file su 3 |
| Righe storiche su sfondo grigio `#A6A6A6` | ETR1000 archivia in **giallo**; ETR500/700 usano colori di **tema**, non un RGB | Righe archiviate di un colore estraneo al foglio |
| Data `AAMMGG` | I nomi reali (`…240826 14_31 Marino.xlsx`, del 24 agosto 2026) sono **`ddMMyy`**, come l'invariante §5.1 | File datati `260824`, letti dai tecnici come 26 agosto 2024 |

**Come sono state risolte, senza sostituire un'assunzione con un'altra:**
- **Foglio storico**: `VerificheArchivioNaming.EstraiAnni` estrae *tutti* gli anni citati nel nome
  (4 cifre → anno pieno, 2 cifre → `2000+n`) e si sceglie il foglio che copre l'anno corrente; a pari
  copertura vince il più specifico. Funzione pura, 12 test sui nomi reali di tutti e tre i file.
- **Stile**: **non** si scrive alcun colore. La riga archiviata eredita lo stile dalle righe già
  presenti nel foglio di destinazione. Riproduce l'aspetto corretto in tutti e tre i casi e continuerà
  a farlo se un domani cambierà.
- **Colonne**: A-D copiate **per posizione** — verificato che TRENO, LOCO, descrizione e data
  comunicazione occupano A-D in tutti e sei i fogli, nonostante le intestazioni non coincidano (nello
  storico ETR700 la C si chiama "note da tenere presente", nel principale "Avaria segnalata da
  ING/SVI"). Un abbinamento per testo dell'intestazione fallirebbe proprio lì.
- **Colonna della data di chiusura**: cercata per intestazione, perché il nome cambia ("Data verifica"
  su ETR700, "Data chiusura Verifica" su ETR1000); sullo storico ETR500, che non ha intestazioni, si
  ricade sulla colonna successiva a quella della data comunicazione — la E, che è quella realmente usata.

#### Decisioni chieste al committente, non dedotte

- **Dove appendere nello storico.** Nel file ETR700 le righe 3-14 sono **vuote ma già formattate** e i
  record veri partono dalla 15: "prima riga libera" era ambiguo. Deciso: **dopo l'ultima riga con
  dati**, così lo storico resta in ordine cronologico.
- **Colonna Tecnico: non va compilata in nessun file.** Lo storico ETR500 non ce l'ha affatto; sugli
  altri due esiste ma resta vuota per scelta esplicita. Il cognome vive **solo** nel nome del file.

#### Sicurezza dell'operazione

- **Modifica chirurgica in OpenXML, non riscrittura.** Verificato che i fogli principali non hanno
  formule, formattazione condizionale, convalide dati né tabelle, e che merge e autofiltro coprono
  solo le righe 1-2: cancellare una riga dati e rinumerare le successive non invalida alcun
  intervallo. ClosedXML in scrittura riscriverebbe l'intero pacchetto (§6.1-septies) su file che
  contengono fogli nascosti e dieci anni di storico.
- **Validazione in sola lettura, poi scrittura.** Aprire un `SpreadsheetDocument` con
  `isEditable: true` tocca il file **anche senza scrivere nulla** — scoperto da un test che
  confrontava la data di ultima modifica dopo un rifiuto, e che falliva. Le due fasi sono ora separate:
  quando un messaggio dice "nessuna modifica è stata apportata", è vero.
- **Guardia di identità della riga.** `VerificheModel` porta ora `SourceFilePath` e `SourceRowNumber`
  (aggiunti a `VerificheExcelReader`): Treno e Loco **non** identificano una riga — nei file reali
  ETR1000 31/831 compare due volte con richieste diverse. Prima di scrivere si rilegge la riga nel file
  e la si confronta con quella selezionata: se un collega ha modificato il workbook nel frattempo,
  l'operazione si ferma. Il pulsante è disabilitato sulle righe prive di origine tracciata.
- **Backup prima di tutto**, con suffisso progressivo invece di sovrascrivere un backup esistente.
- I/O e OpenXML sempre fuori dal dispatcher, con overlay; `IOException` gestita con messaggio che
  distingue Excel aperto da sincronizzazione OneDrive in corso.

#### Difetto trovato provando sui file reali, non dalle fixture

Sul workbook ETR1000 la data di chiusura compariva come **`46258`** invece di `24/08/2026`: la riga
vuota pre-formattata aveva su quella colonna un formato "generale", e conservarne lo stile perdeva il
formato data. Corretto prendendo lo stile della cella data dall'**ultima riga con dati**, non da quella
vuota. È il tipo di difetto che una fixture sintetica non riproduce, e la ragione per cui la prova sui
file veri valeva più di qualunque altro test.


> ⚠️ **Difetto corretto subito dopo il rilascio, segnalato dal committente: falso "la riga non
> corrisponde più" su tutta la flotta 1000.**
> La guardia di identità confrontava i valori **mostrati a video** con quelli letti dalla cella. Ma per
> la flotta 1000 `BuildModel` sostituisce il generico `"ETR1000"` scritto nel foglio con il numero di
> treno reale risolto da `FlotteCache` tramite la loco: a video compare `31`, nella cella c'è
> `ETR1000`. Non potevano che risultare diversi, quindi **ogni** archiviazione ETR1000 veniva
> rifiutata.
>
> **Correzione:** `VerificheModel` conserva anche i valori **grezzi** del foglio (`SourceTreno`,
> `SourceLoco`), popolati alla lettura, e la guardia confronta grezzo con grezzo. Contestualmente il
> confronto è stato **irrigidito**: accettava una corrispondenza per suffisso — tolleranza nata proprio
> per compensare la normalizzazione — che ora sarebbe solo un pericolo, perché farebbe combaciare il
> treno `1` con `31` lasciando archiviare la riga sbagliata.
>
> **Lezione:** un valore mostrato nella UI non è il dato. In questo modulo `Treno` è una *proiezione*
> (risolta dal database), non ciò che sta nel file: qualunque controllo che debba dire "questa è ancora
> la stessa riga" deve confrontare la sorgente con sé stessa. Coperto ora da due test
> (`Archivia_Etr1000_TrenoNormalizzatoAVideo_NonBloccaLArchiviazione` e
> `Archivia_LaGuardiaNonAccettaUnaCorrispondenzaParziale`).
>
> La lettura dei file reali ha inoltre **confermato il rischio che aveva motivato il numero di riga**:
> nel file ETR1000 le righe 3 e 4 sono `31`/`831` entrambe, con richieste diverse. Sono
> indistinguibili per treno e loco: senza `SourceRowNumber` l'archiviazione avrebbe potuto colpire
> l'una al posto dell'altra.

> ⚠️ **Secondo difetto corretto dopo il rilascio: la riga archiviata non ereditava l'aspetto del
> foglio.** Segnalato con uno screenshot dello storico ETR1000 — riga nuova **bianca e senza bordi**
> sotto una riga grigia e bordata, con la data comunicazione mostrata come seriale grezzo.
>
> Erano due cause sovrapposte:
> 1. lo stile veniva preso dalla riga **preesistente vuota** all'indice di destinazione, che nei file
>    reali può essere priva di formattazione, invece che dall'**ultima riga archiviata**;
> 2. soprattutto, lo stile veniva applicato alle sole colonne che il servizio *scrive* (A-D più la
>    data): le colonne intermedie — "Data richiesta", "Tecnico", "NOTE" — non venivano nemmeno
>    create, quindi da E in poi la riga restava senza sfondo né bordi.
>
> **Correzione:** prima si veste l'**intera** riga sul modello di quella precedente — scorrendo
> *tutte* le sue celle, comprese quelle vuote, e riportandone anche altezza e stile di riga — poi si
> scrivono i valori. Verificato sui tre file reali confrontando cella per cella sfondo, bordi e font
> fra la riga nuova e quella sopra: **identici su tutte e 8 le colonne**, in tutte e tre le flotte.
>
> **Lezione:** "ereditare lo stile" non significa copiarlo dove si scrive. In una tabella l'aspetto è
> una proprietà della **riga intera**: le celle vuote fanno parte del disegno tanto quanto quelle
> piene, e sono proprio quelle che si notano quando mancano. Coperto da
> `Archivia_LaRigaArchiviataHaLoStessoAspettoDiQuellaSopra_SuTutteLeColonne`.
#### Verifica

`dotnet build` → **0 errori, 0 warning**. `dotnet test` → **336/336** (+56: 21
`VerificheArchivioNamingTests` sui nomi reali dei fogli e sul pattern del file, 32
`VerificheArchivioServiceTests` che generano workbook con la struttura reale ed eseguono
l'archiviazione end-to-end). Vista provata a runtime con harness WPF usa-e-getta fuori dal repository:
resa senza eccezioni e **senza errori di binding**.

**Provato sui tre file reali** (su copie in cartella temporanea, poi cancellate — gli originali in
`Hitachi Group\` non sono mai stati toccati): tutte e tre le flotte archiviano correttamente —
ETR500 riga 3330 dopo la 3329, ETR700 riga 18 dopo la 17, ETR1000 riga 961 dopo la 960; foglio
principale che scala di una riga; colonna Tecnico vuota; data di chiusura formattata.

> ⚠️ **Non verificato in questo ambiente**: l'aspetto dei file aggiornati aperti in Excel (colori,
> bordi, filtri) — vedi il punto 30 di §7.1. La prova è stata fatta rileggendo i workbook da codice,
> non aprendoli in Excel.

### 6.1-sedecies Sprint 14 — pop-up di stato turno e corpo email dinamico nel modulo PASSAGGIO CONSEGNE

**Contesto.** Richiesta del committente su tre punti del flusso "Genera Mail" del modulo PASSAGGIO
CONSEGNE (riscritto nello Sprint 12, §6.1-quaterdecies): nome fisso del PDF allegato, un pop-up di
scelta dello stato del turno prima di aprire la bozza, e un corpo HTML del tutto nuovo — colorato e
condizionato dallo stato scelto — al posto del breve riepilogo testuale precedente.

#### Cosa cambia

| Prima (§6.1-quaterdecies) | Ora |
|---|---|
| PDF allegato: `Passaggio Consegne IMC AV Milano {flotta} {data}.pdf` | **Nome fisso**: `Rapportino di Turno.pdf`, sempre uguale — `PassaggioConsegnePdfExporter.NomeFilePdf` |
| "Genera Mail" apriva subito la bozza | Prima si apre un **pop-up modale** (`StatoTurnoDialog`, 3 pulsanti); chiuderlo o annullarlo **interrompe tutto**, PDF compreso — nessuna scrittura su disco |
| Corpo: saluto + "in allegato il rapportino… Operatore/Turno" (dettaglio nel corpo, oltre che nel PDF) | Corpo a **4 blocchi fissi**: saluto per fascia oraria, etichetta di flotta **colorata dallo stato**, testo centrale condizionato, chiusura "Saluti" — il dettaglio del turno resta **solo** nel PDF |

**I tre stati e i colori** (`OutlookRapportinoMailService.ColoreStato`):

| Pulsante nel pop-up | `StatoTurno` | Colore etichetta flotta | Testo centrale |
|---|---|---|---|
| "Non ci sono attività da svolgere" | `NessunaAttivita` | verde `#28A745` | "Nessuna attività in sospeso." |
| "Ci sono attività previste" | `AttivitaPreviste` | ambra scuro `#D39E00` | `<br/><br/>` — due righe vuote da compilare a mano in Outlook |
| "Ci sono attività imminenti o in corso" | `AttivitaImminentiOInCorso` | rosso `#C00000` | idem |

L'etichetta di flotta usa il nome **senza spazio** (`ETR700`, non `ETR 700`): ricavata da
`RapportinoSnapshot.TipoTreno.Replace(" ", string.Empty)` dentro `ApriBozza`, non un nuovo campo dello
snapshot — la scheda in UI resta "ETR 700" com'è sempre stata (§5.3), cambia solo cosa finisce nel
corpo dell'email.

> ⚠️ **Il saluto per fascia oraria (`DetermineSaluto`) NON è condiviso con `EmailService.DetermineSaluto`
> del modulo EMAIL**, pur avendo lo stesso principio (ora corrente → frase fissa). Qui servono **quattro**
> fasce (Buongiorno/Buon pomeriggio/**Buonasera**/Buonanotte); `EmailService.DetermineSaluto` ne ha
> **tre** (manca "Buonasera,": l'intervallo 18-4 è tutto "Buonanotte,") ed è **congelata** dal golden-file
> test `EmailServiceHtmlGoldenTests` sulle email di chiusura ticket. Estendere quella funzione a quattro
> fasce avrebbe cambiato il testo di email già in uso senza che fosse stato richiesto, e avrebbe reso
> quel golden test instabile (fallisce se eseguito fra le 18 e le 22, perché il suo regex normalizzatore
> non conosce "Buonasera,"). Per questo `OutlookRapportinoMailService.DetermineSaluto` è una copia
> **deliberatamente separata**, con le sue fasce (4-14 / 14-18 / 18-22 / 22-4 — le prime due invariate
> rispetto a `EmailService`, l'intervallo serale semplicemente diviso in due). Parametrizzata su
> `DateTime adesso` (non legge `DateTime.Now` internamente) apposta per essere testabile in modo
> deterministico.

#### File nuovi/modificati

- **`StatoTurnoDialog.xaml` / `.xaml.cs`** (nuovi) — `Window` modale con tre pulsanti colorati (stesso
  stile dei tre stati) più "Annulla"; `StatoSelezionato` resta `null` se non confermato.
- **`PassaggioConsegneServices.cs`** — aggiunti l'enum `StatoTurno`, l'interfaccia
  `IStatoTurnoDialogService` (`ChiediStato() : StatoTurno?`) e l'implementazione di produzione
  `WpfStatoTurnoDialogService`; `IRapportinoMailService.ApriBozza` ha un nuovo parametro `StatoTurno stato`.
- **`PassaggioConsegneEmailService.cs`** — `ComponiCorpo` sostituito da `BuildHtmlBody(flotta, stato,
  adesso)` + `DetermineSaluto(adesso)` + `ColoreStato(stato)`, tutti `internal static` (testabili via
  `InternalsVisibleTo`, come già `EmailService.BuildHtmlBody`).
- **`PassaggioConsegnePdfExporter.cs`** — `ComponiNomeFile` rimosso, sostituito dalla costante
  `NomeFilePdf = "Rapportino di Turno.pdf"`.
- **`PassaggioConsegneViewModel.cs`** — nuova dipendenza `IStatoTurnoDialogService` (quarto parametro
  del costruttore `internal`, fra `notifica` e `leggiVerifiche`); `GeneraMailAsync` chiede lo stato
  **prima** di catturare lo snapshot e ritorna subito se `null`.

#### Verifica

`dotnet build` sull'intera `.sln` → **0 errori, 0 warning**. `dotnet test` → **364/364** (336 → 364,
+28: **26** `PassaggioConsegneEmailServiceTests` nuovi — le quattro fasce orarie di `DetermineSaluto`,
il colore per ciascuno dei 3 stati, la dicitura fissa contro le due righe vuote, l'ordine
saluto→flotta→centro→chiusura — più **2** nuovi in `PassaggioConsegneViewModelTests` sul pop-up
("chiede lo stato e lo passa alla mail", "annullare il pop-up non genera né PDF né email"); il test sul
nome del file PDF in `PassaggioConsegnePdfExporterTests` è stato **riscritto**, non aggiunto, per
verificare il nome fisso invece del pattern con flotta e data).

> ⚠️ **Non verificato in questo ambiente** (manca Office, come già annotato per lo Sprint 12): l'aspetto
> reale del pop-up e della bozza Outlook aperta con i colori a schermo. Vedi il punto aggiunto in §7.1.

#### Correzione dopo screenshot del committente: testo dei pulsanti del pop-up tagliato ⭐

**Problema.** Nello screenshot il testo dei tre pulsanti (es. "Non ci sono attività da svolgere")
compariva **tagliato a metà altezza**, illeggibile. Causa: i `Button` di `StatoTurnoDialog` non avevano
uno `Style` esplicito, quindi ereditavano **implicitamente** lo stile globale `TargetType="Button"` di
MaterialDesignThemes caricato in `App.xaml` (§2.8) — il suo chrome (pensato per etichette brevi in
maiuscolo, con ripple e area di contenuto ritagliata) tronca un testo su più righe più lungo del
previsto.

**Correzione.** `Style="{x:Null}"` su tutti e quattro i pulsanti del dialog: torna al `Button` di
sistema, che rispetta `Background`/`Foreground`/`Padding` locali senza ritagliare nulla — lo stesso
principio per cui `PulsanteAzione`/`PulsantePrimario` in `PassaggioConsegneView.xaml` usano uno `Style`
con nome invece di lasciare applicare quello implicito.

> ⚠️ **Trappola generale per l'app, non solo per questo dialog.** In `App.xaml` è caricato
> `MaterialDesignTheme.Defaults.xaml`, che applica il suo stile a **ogni** `Button` privo di uno `Style`
> esplicito, ovunque nell'applicazione. Un `Button` "semplice" con solo `Background`/`Foreground`/
> `Padding` locali **eredita comunque quel chrome** e rischia lo stesso ritaglio se il testo è più lungo
> di un'etichetta breve. Qualunque nuovo `Button` fuori da uno `Style` con nome va verificato con testo
> realisticamente lungo, non solo con etichette brevi come "OK"/"Annulla". **`CognomeDialog.xaml`
> (VERIFICHE, §6.1-quindecies) aveva lo stesso difetto latente** — "Annulla"/"Conferma" sono corti
> abbastanza da non mostrarlo visibilmente, ma la causa era identica — ed è stato corretto con lo stesso
> `Style="{x:Null}"` non appena individuato qui.

**Dimensioni dei caratteri nel corpo email** (due richieste successive del committente, dopo
screenshot): prima etichetta di flotta 20px→28px e corpo 15px→14px, poi **+50% su entrambe** — corpo
**21px**, etichetta di flotta **42px** — `OutlookRapportinoMailService.BuildHtmlBody`.

### 6.1-septendecies Sprint 15 — esclusione LOG/DUMP nel modulo CARTELLE

**Contesto.** Richiesta del committente: poter creare **solo** la cartella LOG o **solo** la cartella
DUMP invece della coppia standard, per i turni in cui serve una sola delle due. `CartelleView` resta
**code-behind puro** (§2.2: nessun ViewModel, accesso ai controlli per nome), quindi l'intervento è
tutto dentro `CartelleView.xaml` / `.xaml.cs`, senza introdurre pattern nuovi nel modulo.

#### Cosa cambia

- **Due nuove `CheckBox`** nella riga di "Software Treno" / "Auto da Database": **"Non creare LOG"**
  (`ChkNoLog`) e **"Non creare DUMP"** (`ChkNoDump`), fra "Auto da Database" e i pulsanti "Pulisci
  spazi"/"Crea" (la `Grid` di quella riga è passata da 4 a 6 colonne).
- **Mutuamente esclusive**: `ChkNoLog_Checked` deseleziona `ChkNoDump` se già spuntata (e viceversa),
  così non è mai possibile escluderle entrambe — "Crea" non può ridursi a "non creare nulla".
- **`BtnCrea_Click`** legge lo stato delle due checkbox in `creaLog`/`creaDump` e li usa per condizionare
  ciascuna delle **quattro** `Directory.CreateDirectory` di cartella LOG/DUMP (Ticket 1 **e**, se
  presente, Ticket 2 — l'esclusione vale per l'intera operazione, non solo per il primo ticket).
- **Anteprime aggiornate dal vivo**: `UpdatePreviews()` (già richiamata a ogni digitazione, con debounce
  300 ms preesistente) svuota la casella di anteprima della cartella esclusa e attenua l'intera colonna
  (`Opacity 0.4` su `PanelPreviewLogColumn`/`PanelPreviewDumpColumn`, nuovi `x:Name` sulle `StackPanel`
  già esistenti) — riscontro visivo immediato, prima ancora di premere "Crea".
- **Reset automatico** di entrambe le checkbox in un blocco `finally` di `BtnCrea_Click`: si azzerano
  **sempre**, sia che la creazione riesca sia che sollevi un'eccezione, così un'esclusione non resta
  "dimenticata" spuntata per la prossima creazione. `BtnPulisci_Click` (Pulisci spazi) resta **invariato**
  — non azzera le due checkbox, comportamento non richiesto e non aggiunto.

#### Verifica

`dotnet build` sull'intera `.sln` → **0 errori, 0 warning**. `dotnet test` → **364/364, invariato**:
`CartelleView` è code-behind puro senza `ViewModel` iniettabile (§2.2), come gli altri moduli nella
stessa categoria (PDF, Database, DestinatariMail) — nessun test xUnit esisteva né è stato aggiunto per
questo modulo, coerente con quanto già vale per il resto del suo codice.

> ⚠️ **Non verificato in questo ambiente** (manca un rasterizzatore WPF): l'aspetto a schermo delle due
> nuove checkbox e dell'attenuazione delle anteprime. Verifica manuale: spuntare "Non creare LOG",
> generare con Ticket 1 (e con Ticket 1+2), controllare che **solo** le cartelle DUMP compaiano in
> `LOG & DUMP` e che le checkbox risultino entrambe deselezionate a operazione conclusa; ripetere con
> "Non creare DUMP"; verificare che spuntare l'una deselezioni l'altra se già spuntata.

### 6.1-duodevicies Sprint 16 — distribuzione stand-alone: icona, single-file e stato in `%APPDATA%` ⭐

**Contesto.** Preparazione della release aziendale: un eseguibile copiabile sulle macchine d'officina,
che non hanno il runtime .NET e non possono riceverlo. Tre interventi, di cui il terzo **non era nel
piano** ed è emerso provando davvero il pacchetto pubblicato.

#### 1. Icona applicativa

`Resources\app_icon.ico` multi-risoluzione (256 PNG + 48/32/16 DIB), dichiarata due volte nel `.csproj`
perché servono entrambe le cose:

| Dichiarazione | A cosa serve |
|---|---|
| `<ApplicationIcon>` | risorsa Win32 nell'eseguibile: l'icona che si vede in Explorer, taskbar, menu Start |
| `<Resource Include="…">` + `Icon="pack://application:,,,/Resources/app_icon.ico"` in `MainWindow.xaml` | la finestra a runtime: barra del titolo e anteprima Alt-Tab |

> L'icona è stata **ricostruita vettorialmente** (script usa-e-getta con System.Drawing, tenuto **fuori
> dal repository** come impone §2.1) a partire da un'immagine di riferimento fornita in chat, che non
> era disponibile come file. Se in futuro arriva il file originale, basta sostituire
> `Resources\app_icon.ico`: percorso e dichiarazioni restano validi, non serve toccare il `.csproj`.

#### 2. Profilo di distribuzione nel `.csproj`

Tutto dentro `<PropertyGroup Condition="'$(RuntimeIdentifier)' != ''">`, quindi **inerte** per
`dotnet build` / `run` / `test`, che non passano mai un RID: lo sviluppo quotidiano resta
framework-dependent e veloce. Comando di release:

```bash
dotnet publish PersonalAutomationTool/PersonalAutomationTool.csproj -c Release -r win-x64
```

`SelfContained` + `PublishSingleFile` + `IncludeAllContentForSelfExtract` +
`IncludeNativeLibrariesForSelfExtract` + `PublishReadyToRun` + `EnableCompressionInSingleFile`.
**Risultato misurato: un unico `.exe` da 81 MB** (più il `.pdb`, che non va distribuito).
`PublishTrimmed` resta **false**: XAML e le chiamate `dynamic` verso Excel/Outlook usano riflessione, e
il trimmer romperebbe cose in modo difficile da diagnosticare.

#### 3. `Core.AppPaths` — lo stato scrivibile in `%APPDATA%` ⭐ *il difetto che il piano non prevedeva*

**Come è emerso.** Il pacchetto single-file è stato **eseguito**, non solo compilato. Nessun file di
stato compariva accanto all'eseguibile; i due database erano finiti in
`%LOCALAPPDATA%\Temp\.net\PersonalAutomationTool\<hash>\modules\database\`, con `train_software.db`
modificato *dopo* l'estrazione — cioè l'applicazione lo stava scrivendo lì.

**Perché.** Otto punti indipendenti componevano il percorso con
`Path.Combine(AppDomain.CurrentDomain.BaseDirectory, …)`. Da `dotnet run` o da una cartella di output
`BaseDirectory` è la cartella dell'eseguibile e tutto torna; **in single-file è la cartella temporanea
di estrazione del bundle, il cui nome dipende dall'hash dell'eseguibile.**

**Cosa sarebbe successo in officina.** L'applicazione funziona, ma perde lo stato in silenzio: Windows
può ripulire `%TEMP%`, e soprattutto **a ogni aggiornamento dell'eseguibile l'hash cambia**, quindi
cambia la cartella. I tecnici avrebbero ritrovato l'applicazione azzerata a ogni release —
`destinatari.json` compreso, il file con gli indirizzi reali compilati a mano su cui §6.1-quaterdecies
mette già in guardia. È il tipo di guasto che una build pulita e una suite verde non rivelano.

**Correzione.** Nuovo `core/AppPaths.cs`: `DataFolder` = `%APPDATA%\PersonalAutomationTool`,
`DatabaseFolder` = `{DataFolder}\modules\database` (sottocartella tenuta **speculare** a quella di
installazione, così la migrazione è una copia diretta). `AppConfig.Initialize()` lo inizializza per
primo. Gli 8 chiamanti migrati: `HitachiPathsManager`, `VerifichePathsManager`, `FlotteCache`,
`RenamerLog`, `DestinatariManager`, `ShortcutsManager`, `DatabaseView`, `RubricaDialog`.

`TrasferisciFileMancanti` copia **solo i file che nella destinazione mancano**, ed è questa regola a
rendere l'operazione sicura da rieseguire a ogni avvio. Con essa una sola logica copre due casi che
sembrano diversi e non lo sono:

| Caso | Cosa succede |
|---|---|
| Aggiornamento da una versione a cartella | le personalizzazioni già accanto all'eseguibile vengono **migrate** in `%APPDATA%` |
| Primo avvio del pacchetto single-file | i `.db` distribuiti nel bundle vengono **seedati** in `%APPDATA%` |

> ⚠️ **Conseguenza accettata, da conoscere prima di preparare una release.** Un `train_software.db`
> aggiornato in una nuova versione **non** rimpiazza quello già in uso: il file contiene anche dati
> dell'utente (`renamer_log`, modifiche fatte da DatabaseView) e non è distinguibile dal seed
> distribuito. Sovrascriverlo cancellerebbe lavoro reale. Un aggiornamento dell'anagrafica flotte va
> quindi fatto **dalla schermata DATABASE**, non sostituendo il file.

#### Verifica

`dotnet build` sull'intera `.sln` → **0 errori, 0 warning**. `dotnet test` → **379/379** (364 → 379,
+15 `AppPathsTests`: copia dei soli file mancanti, non sovrascrittura di un `destinatari.json` curato a
mano, idempotenza su avvii ripetuti, creazione delle sottocartelle, tolleranza al fallimento del
singolo file, e la cartella dati sotto `%APPDATA%`).

**Verificato sul pacchetto reale, non solo compilato:** con `%APPDATA%\PersonalAutomationTool` azzerata,
l'eseguibile single-file pubblicato la ricrea e vi seeda `train_software.db` (45 KB) ed `emails.db`
(12 KB). L'icona è stata riestratta dall'`.exe` compilato per confermare che è davvero incorporata.

> ⚠️ **Non verificato in questo ambiente:** l'aspetto della bozza Outlook (manca Office) e il
> comportamento su una macchina d'officina reale senza runtime .NET installato — che è poi il caso
> d'uso per cui esiste tutto questo. Vedi il punto 32 di §7.1.

### 6.1-undevicies Sprint 17 — Health-check percorsi in HOME (Interventi 1.6 / 4.4)

**Contesto.** Chiude finalmente 1.6/4.4, rimandati fin dallo Sprint 1 (§6.2, §6.3) perché la superficie
UI non era specificata (vedi tabella "Rimandato" più sopra). Il committente l'ha specificata in questa
sessione: **un pulsante on-demand in HOME**, non un controllo automatico all'avvio. È una scelta di
scope diversa dalla formulazione originaria del roadmap ("all'avvio") — annotata qui perché chi rilegge
1.6/4.4 nel roadmap non trovi un'aspettativa disallineata da quanto realmente costruito.

#### Vincolo non negoziabile: sola lettura

Richiesto esplicitamente e rispettato alla lettera: **nessuna riga di `PathHealthCheckService` chiama
`Directory.CreateDirectory`, `File.Create` o equivalenti.** Un percorso mancante viene segnalato, mai
corretto. Non è lo stesso principio già scritto per `HomeViewModel.OnLogDumpRete` (§5.6, "non deve mai
creare cartelle sul percorso di rete condiviso") esteso anche a EXCEL e VERIFICHE — l'unica eccezione
resta `AppConfig.Initialize()`, che crea `LOG & DUMP` perché quella è una cartella di lavoro **locale**
dell'app, non un percorso SharePoint su cui non ha alcuna autorità.

#### Cosa viene controllato, e perché proprio quello

`PathHealthCheckService.EseguiControllo()` **legge le configurazioni reali**, non una copia:
`HitachiPathsManager.LoadConfig()` (le stesse cartelle base che EXCEL usa per Sposta/Riporta Report) e
`VerifichePathsManager.LoadConfig()` (le stesse cartelle principale/OLD che VERIFICHE usa per "Verifica
Eseguita"). Se un percorso viene corretto in una di quelle schermate, l'health-check lo vede
immediatamente senza bisogno di sincronizzare un secondo elenco.

| Riga | Fonte | Quante |
|---|---|---|
| `Report Interventi {Treno}` | `HitachiPathsManager.LoadConfig()` | una per treno configurato (4 di default: ETR700, E404P, ETR1000 / 1000FH, ETR1000 I-F) |
| `{FilePrefix flotta}` (es. "Verifiche ETR500") | `VerifichePathsManager.LoadConfig()`, cartella principale | una per flotta (3 di default) |
| `{FilePrefix flotta} (OLD)` | idem, cartella di archivio | una per flotta con `OldFolder` configurata |
| `LOG & DUMP Radice` | `AppConfig.LogAndDumpFolder` | 1 |
| `LOG & DUMP in rete` | `HomeViewModel.GetLogDumpReteBasePath()`, resa `internal` apposta per essere riusata qui invece di duplicare la risoluzione multi-radice (variabili d'ambiente OneDrive, cartelle `OneDrive*`) | 1 |

#### I tre stati, e come sono classificati

`CheckDirectory`/`CheckFile` fanno esistenza (`Directory.Exists`/`File.Exists`) più una **sonda di
leggibilità passiva**: per le cartelle, `Directory.EnumerateFileSystemEntries(...).FirstOrDefault()`
(al più una voce enumerata, mai l'intero contenuto); per i file, un'apertura in sola lettura con
`FileShare.ReadWrite | FileShare.Delete` (nessun lock, non disturba un altro processo che lo stesse
scrivendo). Le eccezioni sono mappate da `MappaEccezione` — estratta come **funzione pura separata**
apposta per essere testabile senza dover negare davvero un permesso NTFS su disco (fragile e
dipendente dall'ambiente, stesso motivo per cui `FileOperationRetryTests` classifica eccezioni
costruite invece di provocarle):

| Stato | Badge | Quando |
|---|---|---|
| `Ok` | verde | percorso esistente, enumerazione/apertura riuscita |
| `Errore` | rosso | non trovato, `PathTooLongException`, `IOException`, o qualunque eccezione non prevista |
| `AccessoNegato` | arancione | `UnauthorizedAccessException` — cartella/file esistente ma senza permessi di lettura |

#### UI

`HealthCheckPathsDialog` (code-behind diretto, stessa categoria di `RenamePreviewDialog` — un guscio
senza logica di decisione, §2.2) avvia la scansione da solo al `Loaded`, così il tecnico non deve
premere un secondo pulsante dopo aver già premuto "Verifica Percorsi Hitachi" in HOME. Il `ProgressOverlay`
copre l'**intera finestra**, pulsanti compresi (`Grid.RowSpan="3"`), apposta per impedire che
"Ricontrolla" venga premuto a metà di una scansione già avviata. La colorazione del badge vive
**interamente in XAML** (`DataTrigger` su `StatoTesto`, una stringa): `PathHealthCheckItem` resta un
`record` puro senza alcuna dipendenza da WPF, verificabile da xUnit senza caricare `PresentationCore`.

> ⚠️ **Stesso avvertimento di §6.1-sedecies, applicato di nuovo qui.** I due pulsanti del dialog
> dichiarano `Style="{x:Null}"`: senza, erediterebbero implicitamente il chrome ritagliante di
> MaterialDesignThemes, come già accaduto a `StatoTurnoDialog` e `CognomeDialog`.

#### Verifica

`dotnet build` sull'intera `.sln` → **0 errori, 0 warning**. `dotnet test` → **401/401** (379 → 401,
+22 `PathHealthCheckServiceTests`: le quattro classificazioni di `MappaEccezione`, `CheckDirectory` e
`CheckFile` su cartella/file reali esistenti, inesistenti, vuoti, non configurati e già aperti da un
altro handle, la conferma esplicita che un percorso inesistente **non viene creato dalla sola
verifica**, e le tre diciture di `StatoTesto`). `EseguiControllo()` stesso **non** è testato
direttamente: legge `%APPDATA%\PersonalAutomationTool` apposta (è il punto di forza del servizio), ma
questo lo rende dipendente dalla macchina su cui gira la suite — motivo spiegato nella suite stessa.

> ⚠️ **Non verificato in questo ambiente** (manca un rasterizzatore WPF): l'aspetto a schermo del
> pulsante in HOME e del dialog, e soprattutto il comportamento **su un vero percorso SharePoint/OneDrive
> non sincronizzato** — il caso reale per cui questa funzionalità esiste. Verifica manuale: rinominare
> temporaneamente (poi ripristinare) una delle cartelle Hitachi configurate e controllare che la riga
> corrispondente passi a rosso con il messaggio "Percorso non trovato…", senza che l'app tenti di
> ricrearla.

#### Correzione dopo screenshot del committente: mancavano le cartelle "Report Interventi OLD" ⭐

**Problema.** L'elenco copriva la cartella Hitachi *corrente* per treno ma non la sottocartella dove
"Sposta Report" (`ExcelViewModel.ExecuteSpostaReport`) archivia il report **sostituito** prima di
caricarne uno nuovo — una cartella tanto reale e tanto dipendente dalla sincronizzazione SharePoint
quanto le altre, ma invisibile all'health-check.

**Perché non era già una funzione condivisa.** La struttura di quella sottocartella non è uniforme fra
treni (con/senza anno nel nome, profondità diversa, maiuscole diverse: "OLD REPORT" per ETR1000/1000FH
contro "OLD Report" per ETR1000 I-F) ed era per questo rimasta **inline** dentro
`ExecuteSpostaReport` fin dalle origini di `HitachiPathsManager` — deliberatamente, con la
motivazione esplicita "non uniforme abbastanza da meritare l'estrazione". Quella motivazione valeva
finché un solo chiamante la usava. Da quando l'health-check ne ha bisogno anche lui, tenerla duplicata
avrebbe significato due copie della stessa logica libere di divergere in silenzio — esattamente il
rischio per cui `HitachiPathsManager` esiste. Estratta in
**`HitachiPathsManager.GetReportOldFolder(userProfile, train, anno)`**, con l'anno passato come
parametro esplicito (non letto da `DateTime.Now` internamente) per restare una funzione pura e
testabile in modo deterministico. `ExecuteSpostaReport` ora la richiama invece di ripetere lo switch a
quattro rami.

**In `PathHealthCheckService.EseguiControllo()`**: una riga `Report Interventi {Treno} (OLD)` per
ciascun treno configurato, subito dopo la riga della cartella corrente. Per ETR700 ed E404P — i due il
cui nome include l'anno — questa cartella **può legittimamente non esistere ancora** nei primi giorni
di un anno nuovo, prima del primo "Sposta Report" dell'anno: non è di per sé un sintomo di
desincronizzazione, annotato nel commento del codice perché chi legge il badge rosso lo sappia.

#### Scoperta collaterale, non richiesta ma trovata per strada: due suite di test rischiavano di toccare la configurazione reale del tecnico ⭐

Aggiungendo i test per `GetReportOldFolder` è emerso che **`HitachiPathsManagerTests` e
`AzioneDestinatariTests`** — scritti prima dello Sprint 16 — calcolavano ancora il percorso del file da
testare con `AppDomain.CurrentDomain.BaseDirectory`, l'indirizzo giusto **prima** che quello Sprint
spostasse `hitachi_paths.json`/`destinatari.json` sotto `%APPDATA%\PersonalAutomationTool` (§2.6,
§6.1-duodevicies). Da quel momento in poi quei due test non toccavano più un file isolato nella
cartella di output dei test, ma — **se `AppPaths.DataFolder` fosse già stato inizializzato da un altro
test eseguito prima nello stesso processo** (xUnit parallelizza classi di collection diverse, quindi
l'ordine non è garantito) — avrebbero potuto leggere/sovrascrivere silenziosamente il
`destinatari.json`/`hitachi_paths.json` **reale** di chiunque eseguisse la suite: esattamente il file
con gli indirizzi compilati a mano che §6.1-quaterdecies esiste apposta per non perdere.

Verificato che il rischio non si fosse ancora materializzato su questa macchina — hash SHA-256 dei
quattro file sotto `%APPDATA%\PersonalAutomationTool` invariati prima e dopo l'esecuzione della suite
completa — ma la finestra di rischio era reale e dipendente dall'ordine casuale di esecuzione, la
stessa classe di instabilità "fastidiosa da diagnosticare" che il commento originale di
`HitachiPathsManagerTests` metteva già in guardia, qui riapparsa per un motivo diverso. **Corretto**:
entrambe le classi ora chiamano `AppPaths.Initialize()` nel costruttore (idempotente, rende il percorso
deterministico indipendentemente dall'ordine) e usano `AppPaths.DataFile(...)`; `AzioneDestinatariTests`
ha guadagnato lo stesso backup/restore che `HitachiPathsManagerTests` aveva già. Le due classi
condividono ora la collection `SharedAppDataState` (rinominata da `SharedBaseDirectoryState`, unico
riferimento nel repository).

> ⚠️ **Superato da §6.1-septuagies-semel.** Il backup/restore riscriveva comunque i file veri a ogni esecuzione.
> Oggi tutta la suite lavora in una cartella dati temporanea e nessun test mette da parte o ripristina file.

#### Verifica

`dotnet build` → **0 errori, 0 warning**. `dotnet test` → **407/407** (401 → 407, +6
`HitachiPathsManagerTests` su `GetReportOldFolder`: i quattro treni, il caso non configurato, e la
coerenza con `GetHitachiDir`).

### 6.1-vicies Sprint 18 — bug segnalato dal committente: software duplicato nell'oggetto di CHIUSURA TICKET con due ticket ⭐

**Problema.** Con due ticket nella stessa cartella madre (es. due locomotive dello stesso E404P),
l'oggetto della bozza Outlook ripeteva il software una volta per locomotiva invece di una sola volta
in fondo: `SR1234567 - SR1234568 E404P 650 04.02HR - 651 04.02HR IMC AV Milano 300826 Rossetti` invece
di `SR1234567 - SR1234568 E404P 650 - 651 04.02HR IMC AV Milano 300826 Rossetti`. Segnalato dal
committente con uno screenshot.

**Causa.** `EmailService.BuildSubject` itera le sottocartelle di `LOG & DUMP` (una per ticket) e per
ciascuna estrae i campi dal nome secondo la grammatica di §5.1
(`SR{ticket} {LOG|DUMP} {tipo} {loco} {sw} {ddMMyy} {utente}`). Il codice prendeva **l'intero
intervallo fra tipo e data** come un unico "campo loco" (`parts.Skip(locoStartIndex).Take(dateIndex -
locoStartIndex)`, cioè `loco` **e** `sw` uniti in una stringa come `"650 04.02HR"`), poi tentava di
separare eventuali locomotive multiple con uno `.Split('-')` che — non trovando alcun trattino in
quella stringa unita da spazi — restituiva l'intera coppia loco+software come **una sola voce**. Con
un ticket solo il difetto era invisibile (una coppia loco+software unita è comunque quello che compare
in coda all'oggetto); con due ticket, ogni cartella aggiungeva la propria copia del software alla
lista, e `string.Join(" - ", locos)` le metteva tutte in fila.

**Correzione.** Loco e software sono ora due estrazioni distinte: `parts[locoStartIndex]` (il loco,
ancora diviso su `'-'` per il caso raro di un singolo token già composito) e
`parts[locoStartIndex + 1]` (il software, preso **una sola volta** — `string.IsNullOrEmpty(extractedSw)`
come guardia — perché è lo stesso intervento indipendentemente da quante locomotive coinvolge).
L'oggetto si compone ora come `{ticket…} {tipo} {loco…} {software} IMC AV Milano {data} {utente}`,
software incluso una volta sola in coda alla lista di loco. Corretto in **entrambi** i rami che
costruiscono `locosStr`: quello standard (`CHIUSURA TICKET …`) e quello di "Log Dump" su E404P
(`… LOG E DUMP in rete …`), che condividono la stessa lista `locos`.

**Debito di test colmato per l'occasione.** `BuildSubject` non aveva alcuna copertura xUnit — era
elencata come debito residuo fin dallo Sprint 1 (§6.3, §6.5) proprio perché tocca il disco
(`Directory.GetDirectories`) e nessuno l'aveva ancora resa `internal` per testarla. Diagnosticare
questo bug è stata l'occasione naturale per farlo, con lo stesso trattamento già riservato a
`BuildHtmlBody`/`ComponiCorpoConFirma`/`DetermineSaluto`.

#### Verifica

`dotnet build` → **0 errori, 0 warning**. `dotnet test` → **413/413** (407 → 413, +6
`EmailServiceBuildSubjectTests`, Tier 2 su cartelle vere: il caso esatto dello screenshot del
committente con due ticket, il caso a un ticket solo — comportamento confermato invariato — la flotta
I-F/FH con il token aggiuntivo che sposta `locoStartIndex`, il ramo "Log Dump" E404P, il prefisso "ND"
e il ripiego sul nome della cartella madre quando non ci sono sottocartelle valide).

> ⚠️ **Non verificato in questo ambiente** (manca Office): l'aspetto reale della bozza Outlook con
> l'oggetto corretto. Verifica manuale: chiudere un ticket con **due** cartelle SR nella stessa
> cartella madre e controllare che l'oggetto della bozza mostri il software una sola volta, in coda
> all'elenco delle locomotive.

### 6.1-vicies-semel Sprint 19 — pulsanti "-4"/"+4" su ORA INIZIO/FINE nel rapportino

**Richiesta.** Nell'intestazione del rapportino (modulo PASSAGGIO CONSEGNE), due pulsanti sopra i campi
`ORA INIZIO`/`ORA FINE`: "-4" toglie 4 ore all'inizio, "+4" ne aggiunge 4 alla fine — scorciatoia per i
turni a cavallo di mezzanotte, dove i due orari vanno corretti spesso a mano.

**Implementazione.** Logica in `RapportinoTurno` (`PassaggioConsegneModels.cs`), non nella vista:
- `internal static string SpostaOra(string? orario, int deltaOre)` — funzione pura, avvolge oltre la
  mezzanotte in entrambe le direzioni (`"02:00" - 4 → "22:00"`, `"22:00" + 4 → "02:00"`) perché sono
  orari di turno senza data associata, solo il quadrante delle 24 ore. Un orario vuoto o non valido
  (turno ancora in compilazione) viene restituito **invariato**, non azzerato né un'eccezione.
- `SottraiQuattroOreInizioCommand` / `AggiungiQuattroOreFineCommand`, due `RelayCommand` che applicano
  `SpostaOra` rispettivamente a `OraInizio` e `OraFine` — ciascuno tocca **solo** il proprio campo.

In XAML (`PassaggioConsegneView.xaml`): ciascun `TextBox` è avvolto in uno `StackPanel` verticale con
il pulsante sopra, nuovo `Style` **con nome** `PulsanteDeltaOra` — non implicito, per lo stesso motivo
di §6.1-sedecies (altrimenti il `Button` erediterebbe il chrome ritagliante di MaterialDesignThemes).

#### Verifica

`dotnet build` → **0 errori, 0 warning**. `dotnet test` → **429/429** (413 → 429, +16
`PassaggioConsegneModelsTests` su `SpostaOra`: casi semplici, avvolgimento in entrambe le direzioni,
minuti conservati, input non validi, ed entrambi i comandi verificati isolati sul proprio campo).

> ⚠️ **Non verificato in questo ambiente** (manca un rasterizzatore WPF): l'aspetto a schermo dei due
> pulsanti sopra i campi.

### 6.1-vicies-bis Sprint 20 — pattern istanza singola ⭐

> ⚠️ **Superato in parte dallo Sprint 43 (§6.1-quadragies-octies).** Il mutex descritto qui è
> invariato; l'**attivazione** della finestra esistente invece non passa più dalla ricerca del
> processo gemello per `MainWindowHandle` (che vale zero quando la finestra è nascosta nell'area di
> notifica), ma da un evento con nome ascoltato dalla prima istanza. `ShowWindowAsync` e
> `BringWindowToTop` non esistono più in `NativeMethods`.

**Richiesta.** Se l'utente riavvia l'eseguibile mentre l'app è già aperta, non deve comparire una
seconda finestra: la seconda istanza deve riportare in primo piano quella già in esecuzione
(ripristinandola se ridotta a icona) e chiudersi da sola, in silenzio.

#### Architettura: tre pezzi, ciascuno con un solo compito

| File | Compito |
|---|---|
| `core/NativeMethods.cs` | **Solo dichiarazioni P/Invoke pure** verso `user32.dll` (`ShowWindowAsync`, `SetForegroundWindow`, `BringWindowToTop`, `FlashWindowEx` + `FLASHWINFO`). Nome della classe per convenzione .NET (CA1060): un P/Invoke va isolato in una classe `NativeMethods`/`SafeNativeMethods`/`UnsafeNativeMethods`, non sparso nei chiamanti. Nessuna logica qui dentro. |
| `core/SingleInstanceGuard.cs` | Il `Mutex` con nome, la ricerca del processo gemello, l'orchestrazione della sequenza di attivazione. L'unico chiamante di `NativeMethods`. |
| `main/App.xaml.cs` | Due righe di orchestrazione: crea la guardia, se non è l'istanza primaria attiva quella esistente e chiude. |

#### La scelta cruciale: il controllo del mutex viene **prima** di `base.OnStartup`

`App.xaml` ha `StartupUri="MainWindow.xaml"`: è **dentro** `Application.OnStartup` (la base
implementation, non un evento successivo) che WPF crea e mostra la finestra indicata da `StartupUri`.
Il controllo del mutex doveva quindi girare **prima** della chiamata a `base.OnStartup(e)`, non dopo:

```csharp
_singleInstanceGuard = new Core.SingleInstanceGuard();
if (!_singleInstanceGuard.IsPrimaryInstance)
{
    Core.SingleInstanceGuard.ActivateExistingInstance();
    Shutdown();
    return;                    // base.OnStartup non viene MAI chiamato
}
base.OnStartup(e);              // qui, e solo qui, nasce MainWindow
```

Con l'ordine invertito (base prima, poi il controllo) la seconda istanza creerebbe comunque
`MainWindow`, la mostrerebbe per una frazione di secondo e poi la chiuderebbe: uno sfarfallio visibile
esattamente della categoria che §6.1-undecies aveva già inseguito per il modulo PASSAGGIO CONSEGNE.
Con l'ordine scelto, per la seconda istanza `MainWindow` non viene **mai** istanziata.

#### Il mutex: `Local\`, nome fisso, con gestione dell'abbandono

- **Nome fisso, generato una volta sola** (`Local\PersonalAutomationTool_SingleInstance_435588cb-…`),
  non un `Guid.NewGuid()` a runtime — che darebbe un nome diverso a ogni avvio, rendendo impossibile
  per una seconda istanza trovare la prima. Il GUID è scritto come costante in
  `SingleInstanceGuard.MutexName`.
- **`Local\`, non `Global\`.** `Global\` serve solo su un server Terminal Services con più sessioni
  utente contemporanee, e in ambienti con criteri di sicurezza più stretti può sollevare
  `UnauthorizedAccessException` se un'istanza gira elevata e l'altra no. Le workstation d'officina di
  questa applicazione hanno un tecnico per macchina, una sessione desktop alla volta (§3): `Local\`
  copre esattamente il caso reale, `Global\` avrebbe introdotto un rischio senza alcun beneficio.
- **`AbandonedMutexException` gestita esplicitamente**: se l'istanza precedente deteneva il mutex ed è
  terminata senza rilasciarlo (crash, Task Manager, mancanza di corrente), il costruttore di `Mutex`
  solleva questa eccezione invece di restituire `createdNew=false`. Trattata come "sono comunque
  l'unica istanza viva" (`IsPrimaryInstance = true`) — l'alternativa, propagarla, avrebbe reso
  l'applicazione **permanentemente inavviabile** dopo un qualunque crash della sessione precedente,
  fino al riavvio di Windows. **Verificato**, non solo scritto: uccisa a forza (`Stop-Process -Force`)
  un'istanza che deteneva il mutex, una nuova istanza si è aperta normalmente in ~250 ms senza alcun
  blocco.

#### Attivazione della finestra esistente

`ShowWindowAsync(hWnd, SW_RESTORE)` (sicuro anche su una finestra già normale, non serve interrogare
prima `IsIconic`) seguito da `BringWindowToTop` e `SetForegroundWindow`. Se `SetForegroundWindow`
viene rifiutata dalle regole anti-furto-focus di Windows (il chiamante non ha ricevuto input recente),
ripiego su `FlashWindowEx` con `FLASHW_TIMERNOFG` — lampeggia la barra delle applicazioni finché la
finestra non ottiene il focus, un segnale che Windows non nega mai.

L'handle della finestra gemella si ottiene da `Process.GetProcessesByName(nomeProcesso)`, filtrando su
`MainWindowHandle != IntPtr.Zero`. Il filtro non è ridondante: in sviluppo (`dotnet run`, `Avvia.bat`)
il nome di processo è "dotnet" per **qualunque** eseguibile .NET in corso sulla macchina — un
`dotnet build`/`dotnet test` in background comparirebbe nell'elenco ma non ha mai una finestra, quindi
il filtro lo esclude senza bisogno di distinguere esplicitamente sviluppo da produzione.

#### Compatibilità con la distribuzione stand-alone (§6.1-duodevicies)

Nessuna interazione fra questo pattern e `PublishSingleFile`/`PublishReadyToRun`/`SelfContained`: il
`Mutex` è un primitivo del CLR/OS senza alcun legame con come l'assembly è impacchettato, e tutte le
funzioni P/Invoke sono in `user32.dll`, componente di sistema presente su ogni Windows — non viene
estratta dal bundle né richiede alcuna dipendenza aggiuntiva da distribuire. **Verificato sul
pacchetto pubblicato reale** (non solo sul codice sorgente), tre scenari in sequenza:

1. Prima istanza avviata, poi una seconda: il processo della seconda è uscito da solo con **exit code
   0** entro pochi secondi; un solo processo `PersonalAutomationTool.exe` è restato vivo.
2. Finestra della prima istanza minimizzata (`IsIconic` confermato `True`), poi una seconda istanza
   avviata: la finestra è tornata `IsIconic=False` e `GetForegroundWindow()` ha restituito esattamente
   il suo handle — ripristino e focus confermati, non solo assunti dal codice.
3. Istanza terminata a forza mentre deteneva il mutex (scenario di crash), poi una nuova istanza: avvio
   normale, nessun blocco, nessuna eccezione visibile.

Costo sul percorso comune (avvio normale, prima istanza): una singola chiamata di sistema per
creare/aprire il mutex — nessuna enumerazione di processi, che avviene **solo** nel ramo raro
dell'istanza duplicata. L'avvio a freddo non ne risente per costruzione.

#### Verifica

`dotnet build` → **0 errori, 0 warning**. `dotnet test` → **435/435** (429 → 435, +6
`SingleInstanceGuardTests`: prima istanza primaria, seconda istanza non primaria sullo stesso nome di
mutex, una nuova istanza torna primaria dopo il `Dispose` della prima, nomi di mutex diversi restano
indipendenti, `Dispose` idempotente e sicuro anche sull'istanza secondaria). Nomi di mutex **generati
per test** (mai quello reale di produzione): riusarlo avrebbe fatto collidere la suite con un'istanza
reale dell'applicazione eventualmente in esecuzione sulla stessa macchina — stesso principio già
applicato a `RenamerLog`, tramite un costruttore `internal` che accetta il nome.

> ⚠️ **Non testato da xUnit, per scelta**: `ActivateExistingInstance` e la ricerca del processo
> gemello parlano con Win32 e con l'elenco processi reale del sistema operativo — stessa categoria
> della COM Excel/Outlook, Tier 3 "non affrontato" in questo progetto (§6.2). Verificato invece
> manualmente sul pacchetto pubblicato, come sopra.

### 6.1-vicies-ter Sprint 21 — rename dell'etichetta visibile "ETR1000FH" → "ETR1001FH" ⭐

**Richiesta del committente**, formulata come "estendere il supporto alla flotta ETR1001FH, clone al
100% di ETR1000". **Non era un'estensione da zero**: la flotta esisteva già, per intero, sotto il
nome interno `"ETR1000FH"` (vista email dedicata, destinatari, shortcuts, cartelle Hitachi, ramo
ROTABILE in EXCEL — vedi §5.3-bis). Il punto di partenza corretto era quindi capire *cosa* del già
esistente andava rinominato, non ricostruire la flotta da capo — ricostruirla avrebbe duplicato
destinatari/viste/shortcuts già in uso, con conflitti silenziosi.

**Cosa già funzionava senza toccare nulla.** `CartelleView` (combo tipo treno) e
`LogDumpFolderName.TryParse` sono entrambi **data/parametro-driven**: il primo legge
`SELECT DISTINCT tipo FROM flotte` (nessun token hardcoded), il secondo accetta `knownTypes` dal
chiamante. Il valore reale della colonna `tipo`, verificato sul `.db` reale, è già `"ETR1001FH"` (mai
`"ETR1000FH"`, §5.3-bis) — quindi cartelle e parser già producevano/riconoscevano `"ETR1001FH"`
prima di questo sprint. `LogDumpFolderNameTests.TryParse_ParsesEtr1001FH` lo dimostrava già.

**Cosa invece mostrava ancora "ETR1000FH" all'utente/al destinatario** (oggetto mail, titolo vista,
pulsante di navigazione, chiavi in `destinatari.json`/`shortcuts.json`): tutto ciò che riceveva il
`trainType` iniettato da `ETR1000FHView.xaml.cs`, letteralmente la stringa `"ETR1000FH"`.

#### Scoperta laterale: la combo cartelle della vista email era probabilmente rotta in produzione

`ETR1000FHView` filtrava le cartelle madre di LOG & DUMP con
`TrainViewHelper.LoadCartelle(CmbCartelle, "ETR1000FH", "ETR1000 FH")` — prefissi che **non**
combaciano con `"ETR1001FH ..."`, il nome reale scritto da `CartelleView` (tipo preso direttamente
dal DB). Con lo `StartsWith` ordinale usato da `LoadCartelle`, quella combo doveva restare
sistematicamente vuota per qualunque cartella creata dal flusso DB-driven. Non verificato sul
campo in questa sessione (nessun accesso alla macchina reale), ma è la spiegazione più probabile del
perché la richiesta sia arrivata ora.

#### Cosa è stato rinominato (identificatore "trainType", non solo testo)

| File | Cambiamento |
|---|---|
| `modules/email/EmailView.xaml` | `Content="ETR1000FH"` → `"ETR1001FH"` sul pulsante di navigazione (colore invariato, `Click="Nav_ETR1000FH"` invariato: nome di metodo interno, mai visibile) |
| `modules/email/trains/ETR1000FHView.xaml` | Titolo `"Generazione Email ETR1000FH"` → `"...ETR1001FH"` |
| `modules/email/trains/ETR1000FHView.xaml.cs` | `LoadCartelle(..., "ETR1001FH", "ETR1000 FH")` (fix della combo, sopra) e `OpenChiusuraTicketDialog(cartella, "ETR1001FH", ...)` — qui nasce la stringa che si propaga a tutto il resto |
| `modules/email/EmailService.cs` | `targetTrains` (testo "Confermo l'inserimento in rete...") aggiornato a `"ETR1001FH"`; il ramo `dbTrainType.Equals("ETR1000FH")` → `"ETR1001FH"` **lasciato invariato** (retrocompatibilità economica per eventuali chiamanti legacy, oggi innocuo perché mai più raggiunto dal codice vivo) |
| `modules/email/dialogs/ChiusuraTicketDialog.xaml.cs` | `_standardTrainTypes` (testo macro Chiusura Ticket) aggiornato a `"ETR1001FH"` |
| `modules/destinatari_mail/DestinatariManager.cs` | Seed di default aggiornato + nuovo `MigrateLegacyTrainName` (vedi sotto) |
| `modules/email/dialogs/ShortcutsManager.cs` | Seed di default aggiornato + stesso `MigrateLegacyTrainName` |

**Deliberatamente NON toccato**: i percorsi Hitachi in `VerificheViewModel`/`VerifichePathsManager`
(`"SSB_SST - Interventi ETR1000FH"`, `"ETR1000 FH"`) restano `"ETR1000FH"` **perché sono nomi reali
di cartelle su una share di rete esterna**, non un'etichetta dell'app — rinominarli romperebbe la
risoluzione di cartelle che esistono già con quel nome. Stesso discorso per il commento in
`VerificheModel.cs`. Il modulo PASSAGGIO CONSEGNE non necessitava alcuna modifica: raggruppa già la
flotta 1000 sotto `fleetId "1000"`/`destinatariKey "ETR1000"`, indipendente da questa etichetta.

#### Migrazione di `destinatari.json`/`shortcuts.json` già in uso

Questi due file vivono sotto `%APPDATA%\PersonalAutomationTool` (§6.1-duodevicies) e su una macchina
reale contengono quasi certamente indirizzi/scorciatoie personalizzati a mano sotto la vecchia chiave
`"ETR1000FH"`. Cambiare solo il seed di default **non** li avrebbe aggiornati: `GetRecipients`
confronta per uguaglianza esatta (ripulita da spazi), quindi dopo il rename una entry legacy
`"ETR1000FH"` sarebbe rimasta orfana e `GetRecipients("ETR1001FH", ...)` avrebbe restituito `null` —
campi "A:"/"CC:" vuoti in una mail reale a Hitachi. `ShortcutsManager.GetShortcutsForTrain` ha un
fallback silenzioso (ripiega sui default generici), quindi lì il rischio era una regressione di
UX, non una mail vuota — ma la stessa migrazione copre entrambi con lo stesso meccanismo.

Soluzione: `MigrateLegacyTrainName(config, "ETR1000FH", "ETR1001FH")` in entrambe le classi,
chiamata da `LoadConfig()` dopo la deserializzazione. Rinomina in-place l'entry legacy **solo se**
esiste ed **solo se** non esiste già una entry con il nome nuovo (nessun doppione, nessuna
sovrascrittura silenziosa di una entry già migrata/personalizzata); se rinomina, ripersiste subito
il file. Idempotente: al secondo avvio la entry legacy non c'è più, quindi non fa nulla.

#### Verifica

`dotnet build` → 0 errori, 0 warning. `dotnet test` → **448/448** (+10 in questa sessione: golden-file
HTML e subject per `"ETR1001FH"`, round-trip `Format`/`TryParse` per il tipo a token singolo, 4 test
di migrazione/default per `DestinatariManager`, 3 per `ShortcutsManager`). Non verificato sul campo
(nessuna macchina reale disponibile in questa sessione): da controllare al prossimo turno in officina
che il pulsante "ETR1001FH" in EMAIL apra la vista, che la combo "Cartella selezionata" non sia più
vuota, e che una `destinatari.json`/`shortcuts.json` reale con la vecchia chiave venga effettivamente
migrata al primo avvio della build aggiornata.

### 6.1-vicies-quater Sprint 22 — "Scrivi report": da decine di secondi a centinaia di millisecondi ⭐

**Segnalazione.** "Scrivi report" estremamente lento, *nonostante le ottimizzazioni recenti*. Il
committente ha fornito il file vero: `Report Interventi ETR1000 130926 04_10 Rossi A.xlsx`.

#### La diagnosi: il file, prima ancora del codice

L'ispezione del pacchetto OpenXML ha trovato una patologia dimensionale che nessuna ottimizzazione
del codice avrebbe potuto aggirare:

| | |
|---|---|
| `xl/worksheets/sheet1.xml` | **59 MB** (6,3 MB compressi) |
| Elementi `<row>` totali | **1.048.575** — una per *ogni* riga del foglio |
| Di cui **vuoti**, `<row r="…" spans="1:27" x14ac:dyDescent="0.25"/>` | **1.028.205** (≈ 40 MB di soli segnaposto) |
| Righe con celle | 20.370 (di cui con dati reali fino alla **17442**) |
| `<dimension>` | `A1:XFD1048575` |

Le celle vere sono 550.916 su 27 colonne: le righe dati esistono preformattate (celle con stile e
senza valore) fino alla 20369, e **la numerazione progressiva in colonna A è già precompilata** con
formula condivisa e valore in cache anche nelle righe ancora vuote. Il foglio non ha
`tableParts` (nessun ListObject: l'area dati usa un `autoFilter` di foglio,
`_xlnm._FilterDatabase` su `$A$1:$AA$1`), non ha formattazione condizionale e **non ha
`vbaProject.bin`** — questo report è `.xlsx`, senza macro. Ha invece 33 `dataValidation`,
254 `mergeCell` e 37 `<col>`, che vanno preservati.

#### Il collo di bottiglia nel codice: il file veniva caricato per intero **due volte**

`ExecuteScriviReport` faceva, in sequenza:

1. **ClosedXML** (`new XLWorkbook(fs)`) per ricavare un solo numero, la riga di destinazione:
   **5.694 ms e 1.436 MB allocati**, misurati. In più `RangeUsed().LastRow()` restituiva
   **1.048.575** invece di 17442, proprio a causa dei segnaposto.
2. **Excel Interop**: avvio di `EXCEL.EXE`, `Workbooks.Open` dei 59 MB, scrittura cella per cella
   via COM (una chiamata cross-process per cella, con retry), `Save()` — che riscrive tutti i 59 MB
   e ricostruisce la catena di calcolo di ~20.000 formule — `Close()`, `Quit()` e fino a 3 s di
   attesa nella pulizia del processo.

E il `ReportInterventiWriter` già presente, nato come percorso "chirurgico", **non era veloce su
questo file**: leggeva `worksheetPart.Worksheet`, cioè il DOM completo del foglio →
**4.680 ms e 925 MB** per scrivere una riga. Chirurgico rispetto alle *altre parti* del pacchetto,
ma pur sempre DOM dentro il foglio.

#### L'intervento: streaming vero, e nient'altro caricato in memoria

`ReportInterventiWriter` è stato riscritto attorno a `XmlReader`/`XmlWriter`: attraversa la parte
copiando ogni nodo così com'è (`CopyShallow`) e materializza **una sola riga**, quella di
destinazione, per fondervi i valori conservando celle, stili e formule già presenti. Tre metodi:

- `WriteRow` — invariato come contratto pubblico, quindi le **30 prove di integrità preesistenti
  continuano a valere come rete di regressione** e sono passate senza modifiche;
- `FindLastFilledRow` — sostituisce la scansione ClosedXML: **952 ms** invece di 5.694, senza DOM.
  Scansiona l'intero foglio invece di fermarsi dopo 20 righe vuote come la vecchia euristica: è
  anche più corretto, perché un buco più lungo di 20 righe non fa più ripartire la scrittura da un
  punto sbagliato;
- `CompactEmptyRows` — rimuove i segnaposto (vedi sotto).

Due dettagli che sembrano inezie e non lo sono:

- `WorksheetParts.First()` **non è il primo foglio**: restituisce le parti nell'ordine delle
  relazioni. Su questo report il primo elemento è `sheet2.xml` ("istruzioni", 12 KB). Una misura
  fatta così sembrava dare 70 ms — stava riscrivendo il foglio sbagliato. Il foglio giusto si
  risolve dal `r:id` del primo `<sheet>` in `workbook.xml`, letto come XML grezzo per non farne
  toccare il DOM all'SDK (§6.1 precedente).
- `XmlWriter.WriteNode` copia l'intero sottoalbero **avanzando il reader**: comodo per una copia
  pura, inutilizzabile se serve intervenire sulle singole righe. Da lì `CopyShallow`, che copia il
  solo nodo corrente. E `WriteFullEndElement` e non `WriteEndElement`, perché un `<a></a>` non
  diventi `<a/>` in punti che non abbiamo motivo di toccare.

#### `CompactEmptyRows`: perché tocca anche `zeroHeight`, e perché **non** è automatica

Rimuovere i 1.028.205 segnaposto porta la parte da 59 a 19 MB e la scrittura successiva a
**288-580 ms**. Ma il foglio dichiara `<sheetFormatPr … zeroHeight="1">`: con quell'attributo le
righe **prive** di un proprio `<row>` sono nascoste. Oggi non si nota perché un elemento esiste per
ogni riga; rimuovendoli senza altro, tutto ciò che sta sotto l'ultima riga superstite diventerebbe
invisibile in Excel. La compattazione porta quindi `zeroHeight` a `"0"`, così le righe non elencate
usano `defaultRowHeight` e restano visibili e alte come adesso: la trasformazione è neutra a video.

Sono considerate rimovibili **solo** le righe self-closing i cui attributi siano esclusivamente
`r`/`spans`/`dyDescent`. Una riga vuota che dichiari `ht`, `hidden`, `customHeight`, `s`,
`customFormat`, `outlineLevel` o `collapsed` porta informazione e resta. Restano anche le righe
"preformattate", che hanno celle (con stile, senza valori) e non sono segnaposto.

**Non è cablata nel percorso di scrittura, ed è una scelta.** Il ragionamento su `zeroHeight` viene
dalla specifica ECMA-376 ed è verificato dai test sul pacchetto prodotto, ma **in questo ambiente
non c'è Excel** e "come lo disegna Excel" è esattamente ciò che non si può verificare qui. Far
restructurare in silenzio il report aziendale ufficiale al primo salvataggio è il tipo di rischio
che §6.1-octies ha già fatto pagare una volta. La compattazione resta quindi un'operazione
esplicita, da eseguire una volta su una copia e da controllare a occhio in Excel prima di adottarla.
`<dimension>` non viene riallineato: è un suggerimento che Excel ricalcola all'apertura, e
correggerlo richiederebbe una seconda passata sul foglio per conoscerne l'estensione finale.

#### Misure (report ETR1000 reale, stessa macchina)

| operazione | prima | dopo |
|---|---|---|
| ricerca riga di destinazione | 5.694 ms · 1.436 MB (ClosedXML) | **952 ms** · streaming |
| scrittura riga | 4.680 ms · 925 MB (DOM) **+ tutto il giro Excel Interop** | **1.822 ms** · 303 MB |
| scrittura su file compattato | — | **548 ms** |
| `CompactEmptyRows` (una tantum) | — | 717 ms, 1.028.205 righe, parte 59 → 19 MB, file 6,3 → 5,1 MB |

Verificato sul file vero, non solo sulla fixture: formula condivisa della colonna A intatta
(`t="shared" si="281"`, valore in cache 17215), `dataValidations` 33 = 33, `mergeCells` 254 = 254,
`cols` 37 = 37, `autoFilter` `A1:AA1` identico, e la riga dati preesistente 17442 **byte-identica**
(`XNode.DeepEquals`) dopo la scrittura.

#### Conseguenze da conoscere

- **Excel non serve più** per salvare il report: sparisce l'errore "Excel non risulta installato",
  e con l'Interop spariscono anche `ExecuteComWithRetry`/`TryComCleanup` e tutto il PID-tracking di
  `EXCEL.EXE` dell'intervento 1.4 — non c'è più alcun processo da sorvegliare.
- **Nessuna formula viene più ricalcolata al salvataggio** e `workbook.xml` non viene toccato
  (niente `fullCalcOnLoad`, che romperebbe l'invariante "l'unica parte modificata è il foglio").
  Sostenibile perché l'applicazione scrive valori in celle prive di formule, e l'unica colonna
  calcolata del report — la numerazione progressiva in A — dipende dalla propria colonna e ha già
  il valore in cache anche nelle righe vuote. **Se in futuro il report acquisisse formule che
  dipendono dalle colonne scritte, questa scelta va rivista.**
- `ConfigureAwait(false)` **non** è stato usato sull'`await` di `ExecuteScriviReport`: la
  continuazione tocca `IsLoading` e apre una `MessageBox`, quindi deve tornare sul thread della UI.
  Ciò che serve alla reattività — tenere l'I/O fuori dal dispatcher — lo dà già il `Task.Run`.
- Su un file **non** compattato il salvataggio lascia un pacchetto più grande dell'originale
  (6,3 → 9,5 MB): l'SDK ricomprime la parte con un livello diverso da quello di Excel. Dopo la
  compattazione il file è invece **più piccolo** dell'originale (5,1 MB). È una ragione in più per
  eseguirla.
- **Resta lento l'altro verso**: `LoadExcelFieldsAsync` apre ancora il report con ClosedXML (stessi
  5,7 s e 1,4 GB) solo per leggere le intestazioni di riga 1 e le convalide. Non toccato in questo
  sprint perché fuori dalla segnalazione, ma è lo stesso difetto e lo stesso rimedio.

#### Verifica

`dotnet build` → 0 errori, 0 warning. `dotnet test` → **458/458** (448 → 458): le 30 prove di
integrità preesistenti invariate e verdi sul motore riscritto, più 10 nuove in
`ReportInterventiWriterPerformanceTests` su una fixture che riproduce il rapporto reale fra righe
piene e segnaposto (`BloatedReportBuilder`, 2.000 righe dati + 300.000 segnaposto, scritta come XML
grezzo perché l'SDK emetterebbe `<row></row>` dove Excel scrive `<row/>`). La difesa contro il
ritorno del DOM non è il cronometro — instabile fra macchine — ma la **memoria allocata**: il
percorso DOM allocava ~16 volte la dimensione della parte, lo streaming ne alloca ~6, il test
fallisce oltre 10.

### 6.1-vicies-quinquies Sprint 23 — opzioni vincolate delle ComboBox del Report ETR1000/ETR1001FH ⭐

**Segnalazione.** Nelle ComboBox di compilazione del report 1000 comparivano "opzioni generiche o non
pertinenti"; il committente ha fornito l'elenco esatto delle voci ammesse per otto campi.

#### Cosa era già corretto, e cosa no

Cinque delle otto liste erano **già esatte**, tramite gli override per flotta già presenti in
`ExcelViewModel` (`SelectedTrain == "ETR1000 / 1000FH"`): Cliente, Tipologia Intervento, Categoria
Avaria e Versione SW Presente. Il Rotabile era corretto per un'altra via: la sua unica convalida
punta all'intervallo `$AD$3:$AD$5`, che contiene una cella vuota più `ETR1000` ed `ETR1001FH`.

Sbagliate erano **tre**:

| Campo | Cosa compariva | Perché |
|---|---|---|
| **Sito** | 8 voci: le 6 giuste **+ `OMC ETR Vicenza` + `IMC AV Mestre`** | lista fissa nel codice, applicata a **tutte** le flotte senza distinzione |
| **Scarico Dati Locale** | 4 voci: `Si`, `No`, `SI`, `NO` | unione della convalida storica `"Si,No"` con quella attuale `"SI, NO"`: il confronto fra stringhe distingue le maiuscole, quindi restavano entrambe |
| **Materiale Fornito** | ~8 voci: `ASTS`, `ANSALDOBREDA`, `HITACHI`, `HITACHIRail`, `HR-STS` + le 3 giuste | unione di **cinque** convalide storiche diverse sulla stessa colonna |

#### La causa comune: convalide stratificate negli anni, unite tutte insieme

`LoadExcelFieldsAsync` raccoglieva **tutte** le convalide dati che toccano una colonna e ne univa le
voci in un `HashSet`. Su un report reale quelle convalide sono decine, applicate negli anni a
intervalli di righe diversi man mano che il foglio cambiava: la colonna "Materiale Fornito" del
report ETR1000 ne ha cinque, il Sito due, "Scarico Dati Locale" due. L'unione mescolava il passato
con il presente. La convalida **effettivamente valida** è quella che copre le righe in uso oggi:

| Campo | Col. | Convalida che copre le righe in uso | Voci |
|---|---|---|---|
| Sito | C | `…C17128:C20369` | `Pistoia,Napoli Gianturco,Milano Martesana,Roma S.Lorenzo,Piacenza,Firenze,` |
| Cliente | F | `…F10904:F65442` | `Hitachi,Trenitalia` |
| Rotabile | J | `J1:J1048576` → `$AD$3:$AD$5` | (vuota), `ETR1000`, `ETR1001FH` |
| Tipologia Intervento | L | `…L7335:L65442` | le 9 voci da `Mis` a `Correttiva senza sostit` |
| Categoria Avaria | N | `N15795:N1048576` | le 11 voci, con **`JRU DIS`** (la storica su `N8831:N8834` ha `JRU`) |
| Scarico Dati Locale | O | `…O16988:O20369` | `SI, NO` |
| Materiale Fornito | P | `…P16981:P20369` | `HR, STS, TI` |
| Versione SW Presente | AA | `AA16677:AA1048576` → `$AD$6:$AD$10` | `04.01 HR`, `04.03 HR`, `01.01.0000 Elo BL3`, `02.02.0006 Elo BL3 `, `02.02.0007 Elo BL3` |

Le liste chieste dal committente **coincidono esattamente** con questa colonna: sono state
verificate una per una sul file reale, comprese due insidie — la virgola finale del Sito, che
produce una voce vuota da scartare, e lo spazio in coda in `AD9` (`"02.02.0006 Elo BL3 "`), che
l'applicazione rimuove come per qualunque voce presa da un intervallo.

#### L'intervento: `modules/excel/ReportOptionsCatalog.cs`

Le liste del report 1000/1001FH sono state raccolte in una classe di lookup unica, consultata in
fondo alla costruzione di ogni campo e **autorevole** per quella flotta. Gli override per flotta
preesistenti restano, ma non citano più `"ETR1000 / 1000FH"`: c'è una sola definizione per ciascuna
lista, e le altre flotte (ETR700, E404P, ETR1000 I-F) mantengono **esattamente** il comportamento di
prima — compresa la lista Sito con `OMC ETR Vicenza` e `IMC AV Mestre`, che per loro non risulta
sbagliata e non è stata toccata.

`"TECNICO Cliente"` è escluso prima di ogni altro confronto: contiene "Cliente" e senza quel
controllo erediterebbe la lista dei clienti.

#### Due cose che il committente ha chiesto e che **non** servivano

- **Un filtro reattivo al cambio di rotabile non ha senso qui, e sarebbe stato codice morto.**
  ETR1000 ed ETR1001FH condividono lo stesso Report Interventi e la stessa voce di ComboBox (§5.3-bis)
  e le otto liste sono **identiche** per i due: il rotabile è una *voce* della lista "Rotabile", non un
  contesto che cambia le altre liste. Cambiare report (`SelectedTrain`) ricostruisce comunque
  `FormFields` da zero, quindi nemmeno una selezione non più valida può sopravvivere.
- **Nessuna modifica a `ExcelView.xaml`.** La vista lega già `ItemsSource="{Binding Options}"` con un
  `DataTrigger` su `IsComboBox`: mostra quello che il ViewModel le passa, e il difetto non era lì.

#### Cosa resta deliberatamente non risolto

L'unione delle convalide storiche **non** è stata corretta alla radice: continua a valere per tutti
gli altri campi e per tutte le altre flotte. La correzione pulita sarebbe selezionare le sole
convalide che coprono la **riga di destinazione** della scrittura (oggi ricavabile a basso costo con
`ReportInterventiWriter.FindLastFilledRow`, §6.1-vicies-quater), con ricaduta sull'unione come
riserva quando nessuna convalida copre quella riga. È un intervento che tocca il comportamento di
tutte le flotte e va deciso avendo sottomano anche i report ETR700/E404P/I-F, che in questo ambiente
non ci sono: annotato qui perché è la vera radice, non il sintomo.

#### Verifica

`dotnet build` → 0 errori, 0 warning. `dotnet test` → **485/485** (458 → 485, +27 in
`ReportOptionsCatalogTests`). Le prove non confrontano il catalogo con sé stesso: interpretano le
stringhe `formula1` **reali** del report (riportate letteralmente nel file di test, con l'intervallo
di righe di ciascuna) con lo stesso criterio usato da `ExcelViewModel`, e verificano che il catalogo
coincida. Coperti anche i confini: `TECNICO Cliente` e `AVARIA SEGNALATA` non ricevono liste, le
altre flotte non sono toccate, e l'etichetta di flotta è confrontata in modo esatto — `"ETR1000"` da
solo **non** è il report, che si chiama `"ETR1000 / 1000FH"`.

### 6.1-vicies-sexies Sprint 24 — "Descrizione LRU" da TextBox a ComboBox digitabile, 103 componenti ⭐

**Richiesta.** Le colonne "Descrizione LRU" (R e U) del report ETR1000/ETR1001FH erano `TextBox`
libere; il committente ha chiesto di trasformarle in `ComboBox` vincolate al catalogo componenti del
file Excel, ma digitabili con ricerca testuale — a differenza delle otto liste chiuse appena
introdotte nello Sprint 23.

#### Perché erano TextBox, e perché quel motivo non si applicava più

`ExcelViewModel` forzava già ogni campo il cui nome contiene "LRU" a restare `TextBox`, con un
commento esplicito: *"per permettere l'autocompilazione libera"*. Sotto quella regola c'era però un
secondo blocco, per il solo campo "Descrizione LRU", che tentava di **tagliare** la lista delle sue
opzioni a partire da una voce contenente "ELO"+"Logic Onboard" — codice reso **permanentemente
inerte** dal blocco sopra, che azzerava `Options` prima che potesse eseguire (`FindIndex` su una
lista vuota restituisce sempre -1). Confermato con una ricerca nell'intero repository: nessun test
lo esercitava. Rimosso in questo sprint insieme al resto, non lasciato accanto al nuovo codice
funzionante per lo stesso campo.

#### Il catalogo: `$AE$4:$AE$106`, non una lista CSV in linea

Le colonne R e U condividono un'unica convalida, `sqref="U1:U1048576 R1:R1048576"`, che punta
all'intervallo `$AE$4:$AE$106` — 103 componenti (BTM, antenne, RIML, schede ELO, alimentatori…),
nella stessa forma già gestita da `ReportOptionsCatalog` per "Rotabile" e "Versione SW Presente"
(§6.1-vicies-quinquies). La lista è stata **generata da uno script che legge l'intervallo dal file
reale ed emette il letterale C#**, non trascritta a mano: 103 voci, ciascuna delle quali deve
corrispondere byte per byte alla convalida per essere accettata da Excel, non erano un rischio di
trascrizione da correre.

**Sette voci hanno uno spazio iniziale significativo** (es. `" CPUE ALM N B61C.0100003"`,
`" Edor 109A.0101709"`), marcato esplicitamente `xml:space="preserve"` in `sharedStrings.xml` — la
prova che è Excel stesso a considerarlo necessario, non un refuso. Altre hanno spazi doppi interni
(`"SUONERIA CAB.A  B64A.000002"`). Nessuna di queste è stata "ripulita": a differenza di Rotabile e
Versione SW, che l'app tronca con `.Trim()` quando legge un intervallo, il catalogo LRU conserva le
stringhe esatte, perché qui il `.Trim()` avrebbe rotto la corrispondenza con la convalida.

#### Il difetto che il catalogo avrebbe silenziosamente riprodotto: `xml:space` mancante sulle stringhe inline

`ReportInterventiWriter.SetCellValue` scrive le stringhe come `inlineStr` senza mai marcare
`xml:space="preserve"`. Finché nessun valore aveva spazi ai bordi (le otto liste dello Sprint 23 ne
sono prive) il problema non poteva manifestarsi. Con "Descrizione LRU" sì: scrivere
`" CPUE ALM N B61C.0100003"` senza quell'attributo produce un `<t>` il cui spazio iniziale un
processore XML conforme alla specifica può legittimamente normalizzare — la stessa classe di rischio
già gestita da Excel per la propria tabella di stringhe condivise. Corretto aggiungendo l'attributo
quando (e solo quando) il valore ha uno spazio iniziale o finale, esattamente come fa Excel: la
stragrande maggioranza dei valori, che non ne ha bisogno, non riceve l'attributo. **Verificato sul
report reale**: scritto `" CPUE ALM N B61C.0100003"` in colonna R, il file risultante ha
`xml:space="preserve"` sulla cella e il pacchetto si riapre come OpenXML valido.

#### UI: una terza variante di controllo, non una modifica a quella esistente

Le nove ComboBox del report condividono un solo `DataTemplate` in `ExcelView.xaml` (una `ItemsControl`
sui `FormFields`). Rendere `IsEditable="True"` **quella stessa** ComboBox avrebbe reso digitabili
anche le otto liste appena chiuse nello Sprint 23 — vanificandole: un tecnico avrebbe potuto scrivere
in "Sito" un valore fuori catalogo. Aggiunta quindi una **terza** ComboBox nello stesso
`DataTemplate` (`FieldEditableComboBox`), visibile solo quando il nuovo
`ExcelFieldViewModel.IsEditableComboBox` è vero — impostato da `ExcelViewModel` solo per il campo
"Descrizione LRU", tramite `ReportOptionsCatalog.IsSearchableComponentField`. La ComboBox chiusa
preesistente resta l'unica per tutti gli altri campi, invariata (nuova proprietà `IsClosedComboBox`,
usata al posto di `IsComboBox` nel trigger che la mostra, per escludere il campo LRU).

**Il binding cambia con `IsEditable`.** La ComboBox chiusa lega `SelectedItem`, corretto per una
selezione obbligata dalla lista. Con `IsEditable="True"` è invece `Text` a riflettere sia la
selezione dalla lista sia il testo digitato liberamente: `SelectedItem` resterebbe `null` non appena
l'utente digita un carattere che non corrisponde esattamente a una voce, perdendo il valore. La nuova
ComboBox lega quindi `Text="{Binding FieldValue, UpdateSourceTrigger=PropertyChanged}"`, non
`SelectedItem`.

`IsTextSearchEnabled="True"` è stato impostato solo sulla nuova ComboBox (è comunque il default WPF
su qualunque ComboBox, quindi non cambia nulla per le altre): abilita il salto/completamento per
prefisso, non un filtro visivo della lista — non richiesto, non aggiunto.

#### Cosa continua a funzionare senza modifiche

- **"Pulisci"** (`ExecutePulisciCampi`) già azzera `FieldValue` per ogni campo indistintamente:
  funziona invariato anche per la nuova ComboBox, che lo riflette tramite lo stesso binding `Text`.
- **La scrittura su Excel** (`ReportInterventiWriter.WriteRow`) tratta `FieldValue` come una stringa
  qualunque, a prescindere dal controllo che l'ha prodotta: nessuna modifica al percorso di
  scrittura oltre alla correzione di `xml:space` sopra, che vale per ogni campo, non solo per LRU.
- **"LRU Rimossa" e "LRU Installata"** (colonne S e V) restano `TextBox`: **non hanno alcuna
  convalida dati** nel file reale (verificato: nessun `dataValidation` le tocca), quindi la regola
  "solo il campo esplicitamente chiesto" le esclude correttamente. Il confronto usa la stringa
  esatta `"Descrizione LRU"`, non il generico `"LRU"` del vecchio blocco, proprio per non
  ricomprenderle.

#### Verifica

`dotnet build` → 0 errori, 0 warning. `dotnet test` → **509/509** (485 → 509, +24 in
`ReportOptionsCatalogTests` e `ReportInterventiWriterTests`): conteggio e assenza di duplicati sui
103 componenti, preservazione esatta degli spazi iniziali e doppi interni, `IsSearchableComponentField`
vero solo per "Descrizione LRU" e falso per le altre otto liste **e** per "LRU Rimossa"/"LRU
Installata", scrittura di un valore con spazio iniziale con `xml:space="preserve"` prodotto
correttamente e assente sui valori che non ne hanno bisogno. Verificato anche sul report reale: un
valore con spazio iniziale scritto in colonna R e un valore con backslash scritto in colonna U
risultano corretti nel pacchetto e il file si riapre come OpenXML valido.

**Non verificato in questa sessione, perché richiede l'app in esecuzione**: l'aspetto e il
comportamento a schermo della nuova ComboBox digitabile (stile MaterialDesign coerente con le altre,
autocompletamento per prefisso funzionante, apertura/chiusura del menu). Nessun'altra ComboBox
digitabile esisteva prima in questa applicazione: è il primo caso, quindi merita una verifica visiva
al prossimo turno, non solo i test automatici.

### 6.1-vicies-septies Sprint 25 — Auto-update zero-click all'avvio ⭐

**Richiesta del committente.** Nessun intervento manuale per distribuire una nuova release alle
workstation d'officina (§6.1-duodevicies): all'avvio, l'app deve controllare da sola se
`github.com/baz-baz-baz/iscot-autotool` ha una release più recente, scaricarla, sostituire
l'eseguibile e riavviarsi già aggiornata — senza alcun popup di conferma, e senza mai bloccare
l'avvio se la rete manca o GitHub è irraggiungibile.

#### Architettura: tre pezzi, stessa separazione di responsabilità di §6.1-vicies-bis

| File | Compito |
|---|---|
| `core/AutoUpdateService.cs` | Confronto versioni, chiamata alla GitHub Releases API, download dell'asset `.exe`, scrittura e avvio dello script di hot-swap. Non conosce `SingleInstanceGuard`: non tocca il `Mutex`. |
| `main/UpdateSplashWindow.xaml(.cs)` | Guscio senza logica di decisione (stessa categoria di `RenamePreviewDialog`, §2.2): una `ProgressBar` indeterminata e una riga di testo aggiornata da `AutoUpdateService` tramite `IProgress<string>`. |
| `main/App.xaml.cs` | Orchestrazione: mostra lo splash, attende il controllo, decide se aprire `MainWindow` o terminare per lasciare spazio all'aggiornamento. |

#### Perché il controllo gira `async void` dentro `OnStartup`, e cosa cambia con `ShutdownMode`

Il requisito "prima o contestualmente all'apertura della finestra principale" impone che il controllo
sia **atteso** prima che `MainWindow` esista, non lanciato fire-and-forget in parallelo: se lo splash
sparisse e MainWindow apparisse mentre in background si scopre che serve un aggiornamento, il
tecnico si troverebbe a lavorare su una finestra che sta per essere chiusa a forza. `OnStartup`
diventa quindi `async void` (pattern comune in WPF per un avvio con un'attesa prima della finestra
principale: l'alternativa, un `OnStartup` sincrono con `.Result`/`.Wait()`, bloccherebbe il thread UI
e romperebbe l'animazione della `ProgressBar` dello splash) e chiama `base.OnStartup(e)` — che, per
via di `StartupUri="MainWindow.xaml"` in `App.xaml`, è il punto in cui WPF crea davvero `MainWindow`
— solo **dopo** l'`await`.

**Il dettaglio non ovvio: `ShutdownMode`.** Il default di WPF è `OnLastWindowClose`. Mostrando lo
splash come prima (e per un momento unica) finestra, chiuderlo prima di aprire `MainWindow` avrebbe
fatto terminare l'intera applicazione da sola — "ultima finestra chiusa" essendo vero in quell'istante
per definizione. Corretto impostando `ShutdownMode = ShutdownMode.OnExplicitShutdown` **prima** di
mostrare lo splash e ripristinando `OnLastWindowClose` subito dopo averlo chiuso, appena prima di
`base.OnStartup(e)`.

#### Confronto versioni: `AutoUpdateService.TryParseVersion` / `IsRemoteVersionNewer`

Estratte come funzioni pure `internal` (stesso trattamento di `MappaEccezione`, `SpostaOra`,
`GetReportOldFolder` nelle sessioni precedenti) proprio per essere testabili senza rete. Due
attenzioni non ovvie:

- **Normalizzazione a quattro componenti prima del confronto.** `Version` tratta i componenti non
  specificati come `-1`, non come `0`: senza normalizzare, un tag GitHub a tre componenti
  (`"v1.2.0"`) risulterebbe sempre "più vecchio" della versione a quattro componenti che un assembly
  .NET riporta di default (`1.2.0.0`), anche a parità di versione — un aggiornamento fantasma
  riproposto a ogni avvio. Corretto normalizzando entrambi i lati a `(Major, Minor, Build, Revision)`
  con `Math.Max(_, 0)` prima di confrontarli.
- **Nessun tag interpretabile → nessun aggiornamento, mai un'eccezione.** Un tag malformato,
  `null`/vuoto, o un prefisso `"v"` mancante/doppio sono tutti trattati come "non è una versione":
  `IsRemoteVersionNewer` ritorna `false` invece di propagare, coerente con il requisito di resilienza
  del punto 3.

#### `Core.AppPaths.NomeCartellaApplicazione` non serve qui: perché l'auto-update usa `%LocalAppData%`, non `%APPDATA%`

I file scaricati durante l'aggiornamento (`update_PersonalAutomationTool.exe`, lo script
`apply_update.cmd`) sono **scratch temporaneo**, non stato applicativo persistente: non c'entrano con
`AppPaths.DataFolder` (§6.1-duodevicies), che esiste per i dati scrivibili dell'utente
(`destinatari.json`, i database). Vivono in
`%LocalAppData%\PersonalAutomationTool\updates\`, ripuliti a ogni tentativo (i residui di un
download precedente interrotto vengono cancellati **prima** di scaricare il nuovo file, best-effort:
un file ancora bloccato non impedisce il tentativo corrente).

#### Il file `.exe` non può sostituire se stesso: lo script di hot-swap

Windows mappa in memoria l'eseguibile in esecuzione — non si può sovrascrivere, solo sostituire da un
**altro** processo dopo che questo è terminato. Un file `apply_update.cmd` (batch, non PowerShell:
vedi il commento in testa a `AutoUpdateService.ScriptHotSwap` sul perché — i criteri di esecuzione
PowerShell più restrittivi possibili su una macchina aziendale non si applicano a un file batch)
scritto su disco al momento del download e lanciato **prima** di uscire:

1. Attende (fino a 30s) che il PID di questo processo non compaia più in `tasklist`.
2. Copia il nuovo eseguibile sopra quello vecchio, ritentando (fino a 15s) se il file risulta ancora
   occupato per una frazione di secondo dopo l'uscita (antivirus, handle in chiusura).
3. Riavvia l'eseguibile ormai aggiornato con `start`.
4. Si autocancella con l'idioma batch `(goto) 2>nul & del "%~f0"` — `cmd.exe` carica l'intero file
   prima di eseguirlo, quindi può cancellare se stesso mentre il `goto` fallisce silenziosamente sul
   file ormai rimosso.

Lanciato con `UseShellExecute = true` e `WindowStyle = Hidden`: nessuna finestra `cmd.exe` visibile,
nessuna quotatura complicata del tipo `cmd /c ""..." "..." "..."` (necessaria solo passando per
`cmd.exe` esplicitamente) perché `Process.Start` esegue direttamente il file `.cmd`.

#### Nessun conflitto con il pattern istanza singola (§6.1-vicies-bis)

`App.xaml.cs` rilascia esplicitamente `_singleInstanceGuard` (il `Mutex` con nome fisso) **prima** di
chiamare `Shutdown()`, quando `VerificaEAggiornaAsync` ritorna `true`. Quando lo script di hot-swap
riavvia il binario aggiornato — solo dopo aver confermato che questo processo è già terminato — il
nome del mutex è già libero: il nuovo processo lo trova e diventa lui l'istanza primaria, invece di
attivare (e poi dover richiudere) una finestra che sta per sparire. La prova che il rilascio esplicito
del mutex renda immediatamente possibile una nuova istanza primaria con lo stesso nome è già in
`SingleInstanceGuardTests.DopoIlDisposeDellaPrima_UnaNuovaIstanzaPuoDiventarePrimaria` — nessun nuovo
test necessario per questa parte, la garanzia esiste già.

#### ⚠️ Prerequisito operativo per ogni release, da non dimenticare

`Assembly.GetExecutingAssembly().GetName().Version` legge la proprietà MSBuild `<Version>`, aggiunta
in questo sprint al `.csproj` (default `1.0.0`, prima assente: senza di essa l'SDK userebbe il fisso
`1.0.0.0` per ogni build, e l'auto-update non vedrebbe mai una versione locale "vecchia"). **Prima di
ogni `dotnet publish` di release, `<Version>` va allineata al tag Git della release** (tag `v1.0.5` →
`<Version>1.0.5</Version>`): un mancato allineamento non causa un errore visibile, ma un binario
pubblicato che non riconosce se stesso come già aggiornato e riproporrebbe l'update all'infinito, o
— peggio — uno che si crede più recente di quanto sia realmente e non si aggiorna mai.

#### Verifica

`dotnet build` sull'intera `.sln` → **0 errori, 0 warning**. `dotnet test` → **538/538** (509 → 538,
+29 `AutoUpdateServiceTests`: `TryParseVersion` su tag validi con prefisso `"v"`/maiuscolo, suffissi
di pre-release e build metadata, spazi iniziali/finali; su tag malformati (`null`, vuoto, `"v"` da
solo, un solo componente, testo non numerico); `IsRemoteVersionNewer` sulle terne remoto/locale/esito
atteso richieste dalla specifica (`v1.2.0` vs `1.2.1`, versioni uguali, formati errati), più il caso
di regressione mirato sulla normalizzazione a quattro componenti (`"v1.2.0"` vs `"1.2.0.0"` devono
risultare equivalenti, non "aggiornabili"). Pubblicato per intero il pacchetto reale con
`dotnet publish -r win-x64 -c Release`: **85 MB**, `FileVersionInfo` conferma `1.0.0.0` dalla nuova
proprietà `<Version>`, nessuna differenza nel profilo di distribuzione di §6.1-duodevicies.

> ⚠️ **Non verificato in questo ambiente** (servirebbe una release reale pubblicata su GitHub e due
> macchine, o due copie dello stesso eseguibile a versioni diverse): il flusso end-to-end completo —
> l'app che scarica davvero un asset da GitHub, lo script `.cmd` che sostituisce l'eseguibile e
> riavvia, il comportamento offline reale (Wi-Fi disattivato, non solo un timeout simulato). Verifica
> manuale consigliata al prossimo turno con accesso a Internet: pubblicare due tag di test
> (`<Version>` diverse) come release GitHub, copiare il primo `.exe` su una macchina, avviarlo con il
> secondo tag già pubblicato come "latest" e osservare lo splash, il download, la sostituzione e il
> riavvio automatico.

### 6.1-vicies-octies Sprint 26 — bug segnalato dal committente: "Nuova Riga" in DATABASE perdeva le modifiche non salvate ⭐

**Come è emerso.** Il committente ha aggiunto una ventina di rotabili ETR1001FH dalla schermata
DATABASE, li ha visti a schermo con tutti i dati compilati, ma **non li ha ritrovati** nel file
`train_software.db` dopo aver chiuso l'app — né nella copia del repository, né in quella
`%APPDATA%` che l'app usa davvero (§6.1-duodevicies). Prima di correggere qualunque cosa, la sessione
ha dovuto stabilire *se* i dati fossero davvero spariti (non era ovvio: sono state escluse in
sequenza l'ipotesi di un file sbagliato — un confronto byte-per-byte fra `train_software.db` del
repository e quello in `%APPDATA%` non ha trovato differenze — e l'ipotesi di virtualizzazione di
Windows per app pacchettizzate, che in questo ambiente di sviluppo crea davvero una copia ombra di
`%APPDATA%` sotto `AppData\Local\Packages\...\LocalCache\Roaming\`: anche quella copia risultava
identica, stesso secondo di ultima modifica). **La prova decisiva è stata forense, non un confronto
di contenuto**: la tabella `flotte` aveva 228 righe con id fino a 234, ma il contatore
`sqlite_sequence` per `flotte` era fermo a **480** — segno che circa 246 `INSERT` erano stati eseguiti
e non erano più nella tabella. I dati del committente erano quindi stati scritti e poi persi, non
mai salvati fin dall'inizio.

**Causa.** `DatabaseView.BtnAddRow_Click` esegue subito un `INSERT` di una riga segnaposto
(`tipo='Nuovo', treno=0, loco=0, software='Da definire'`) e ricarica la griglia da disco
(`LoadDataForTable`, una `SELECT *` che sostituisce l'intera `DataTable` legata a
`MainDataGrid.ItemsSource`). I valori digitati **dopo** nelle celle (per trasformare "Nuovo" in
"ETR1001FH" ecc.) restano solo nella `DataTable` in memoria, come righe `DataRowState.Modified`, finché
non si preme esplicitamente "Salva Modifiche" (`BtnSaveChanges_Click`, l'unico punto che eseguiva le
`UPDATE`). Cliccare di nuovo "Nuova Riga" prima di quel salvataggio — lo scenario naturale quando si
aggiungono più rotabili di seguito — richiama `LoadDataForTable`, che sostituisce la `DataTable` con
una copia fresca da disco: le modifiche pendenti sulla riga precedente spariscono **senza alcun
avviso**. La stessa identica esposizione esisteva su "Elimina Riga", sul cambio tabella
(`CmbTables_SelectionChanged`) e sul cambio database (`CmbDatabases_SelectionChanged`) — ogni punto
che richiama `LoadDataForTable`/`LoadTables` dopo la propria azione.

**Correzione.** Estratta la logica di `BtnSaveChanges_Click` in un metodo privato
`SalvaModifichePendenti()`, richiamato **prima** di ogni azione che sostituisce la griglia: inizio di
`BtnAddRow_Click`, `BtnDeleteRow_Click`, `CmbTables_SelectionChanged`, `CmbDatabases_SelectionChanged`.
Un dettaglio non ovvio: `CmbTables_SelectionChanged` scatta **dopo** che `CmbTables.SelectedItem` ha
già assunto il nuovo valore, quindi non si può più risalire da lì a "quale tabella era caricata
prima". Nuovo campo `_tabellaCorrenteInGriglia`, aggiornato solo da `LoadDataForTable` — a differenza
di `CmbTables.SelectedItem`, resta sulla tabella vecchia fino a quando la griglia non viene
effettivamente ricaricata, ed è quello che `SalvaModifichePendenti()` usa per sapere su quale tabella
scrivere le `UPDATE`. `BtnReload_Click` ("Ricarica Dati") è stato lasciato **invariato**
deliberatamente: è l'unico pulsante il cui scopo può legittimamente essere "scarta le mie modifiche e
ricarica da disco", diverso dagli altri quattro punti dove la perdita era un effetto collaterale non
voluto di un'azione che aveva un obiettivo diverso.

**Verifica.** `dotnet build` sull'intera `.sln` → **0 errori, 0 warning**. `dotnet test` → **538/538**
(nessun nuovo test xUnit: `DatabaseView` è un `UserControl` WPF di solo code-behind, stessa categoria
di `RenamePreviewDialog`/`ProgressOverlay`/`CartelleView` già esclusa dai test per lo stesso motivo,
§2.2). Verificata invece la sequenza esatta del bug con un harness usa-e-getta (fuori dal repository,
riferimento diretto a `DatabaseManager`, la stessa classe di produzione): `INSERT` segnaposto →
`SELECT` in una `DataTable` → modifica delle celle in memoria → `SalvaModifichePendenti()` → nuovo
`INSERT` (simula un secondo "Nuova Riga") → nuova `SELECT` → **la prima riga mantiene i valori
digitati** (`ETR1001FH`/`27`/`127`/`01.01CR2`), non i segnaposto. Sette asserzioni, tutte verdi.

> ⚠️ **Non verificato in questo ambiente** (manca un rasterizzatore WPF): il comportamento a schermo
> reale del `DataGrid` — che l'edit di cella generi davvero un `DataRowState.Modified` nello stesso
> modo simulato dall'harness, e che nessun messaggio di errore compaia cliccando "Nuova Riga" in
> rapida successione. Verifica manuale consigliata: riaprire l'app, aggiungere 3-4 rotabili ETR1001FH
> in sequenza SENZA premere "Salva Modifiche" fra uno e l'altro, chiudere e riaprire l'app, e
> controllare che tutti compaiano con i valori corretti (non segnaposto) nella tabella `flotte`.
>
> ⚠️ **I ~246 inserimenti perduti in questa sessione non sono recuperabili**: non esiste un log delle
> righe cancellate/mai salvate in `flotte` (a differenza di `renamer_log`, che copre solo le
> rinomine PDF). Il committente dovrà reinserire i rotabili ETR1001FH mancanti — questa volta il fix
> impedisce che accada di nuovo, ma i dati già persi restano persi.

### 6.1-vicies-novies Sprint 27 — aggiornamento del seed `flotte`/`renamer_log` + trappola scoperta: `%APPDATA%` può essere virtualizzata per chi gira dentro Claude Desktop ⭐⭐

**Richiesta.** Il committente aveva aggiunto una cinquantina di rotabili ETR1001FH dalla schermata
DATABASE sulla sua macchina di sviluppo e voleva che quei dati diventassero il seed distribuito
(`PersonalAutomationTool/modules/database/train_software.db`, già tracciato in Git dallo Sprint 16,
§6.1-duodevicies) — così che ogni nuova installazione, incluse quelle da GitHub Actions, parta con
l'anagrafica flotte aggiornata.

#### ⚠️⚠️ La trappola, da leggere PRIMA di diagnosticare qualunque problema su `%APPDATA%\PersonalAutomationTool` da dentro una sessione Claude Code

**Il fatto.** L'app Claude Desktop è installata come pacchetto Windows (MSIX/AppX — confermato con
`Get-AppxPackage -Name "*Claude*"`). Windows virtualizza `%APPDATA%` (e altre cartelle "note") per i
processi che condividono l'identità di un pacchetto, per compatibilità legacy: quando un processo
lanciato **da dentro** questa sessione (Bash, PowerShell, `dotnet run`, qualunque cosa) accede a
`C:\Users\<utente>\AppData\Roaming\...`, Windows può silenziosamente reindirizzarlo a una copia
privata sotto `C:\Users\<utente>\AppData\Local\Packages\Claude_<hash>\LocalCache\Roaming\...` —
**senza che il percorso stampato a video cambi.** `$env:APPDATA` continua a mostrare il percorso
normale; è l'I/O sottostante a essere deviato.

**Come si è manifestata in questa sessione.** Un confronto byte-per-byte fra il seed nel repository e
la copia in `%APPDATA%` risultava sempre identico — nessuna traccia dei rotabili appena aggiunti dal
committente. Persino confrontare esplicitamente il percorso "normale" con quello sotto
`AppData\Local\Packages\Claude_...\LocalCache\Roaming\` non ha aiutato: **erano identici fra loro**,
perché entrambe le letture passavano dallo stesso ambiente virtualizzato — un confronto che sembrava
un controesempio ma era in realtà circolare. La prova che ha smascherato il problema è stata far
eseguire **allo stesso committente**, dalla **sua** PowerShell (fuori da questa sessione), lo stesso
identico comando `Get-Item ... | Select-Object Length, LastWriteTime`: dimensione e data diverse da
quelle viste da Claude. Il file vero (53 248 byte, 278 righe in `flotte`) non aveva mai smesso di
esistere; era invisibile solo a chi operava da dentro questa sessione.

**Conseguenza pratica, da applicare sempre d'ora in poi.** Nessun controllo su
`%APPDATA%\PersonalAutomationTool\...` (o su qualunque percorso sotto una cartella "nota" di Windows:
`Documents`, `Desktop`, ecc. **possono** essere soggette allo stesso meccanismo, anche se in questa
sessione il repository sotto `Documents\GitHub\...` si è dimostrato **non** virtualizzato — verificato
ripetutamente con build/test/git coerenti per l'intera sessione) fatto dal terminale di Claude va
considerato affidabile da solo. **Se un'ipotesi di lavoro dipende dallo stato reale di un file sotto
una cartella utente "nota", va fatta confermare da un comando eseguito dal committente nella propria
sessione**, non dedotta da un controllo di Claude, per quanto ripetuto o incrociato con altri controlli
fatti allo stesso modo. Il tempo perso in questa sessione — un'ipotesi di bug reale (vedi sotto)
scambiata per la causa di una perdita dati mai avvenuta — è interamente costato a questo singolo
presupposto non verificato all'inizio.

#### Il bug reale trovato per strada (indipendente dalla trappola sopra)

Durante l'indagine è comunque emerso un difetto vero in `DatabaseView.xaml.cs`, corretto in questo
stesso sprint: "Nuova Riga"/"Elimina Riga"/cambio tabella/cambio database ricaricavano la griglia da
disco senza prima salvare le modifiche di cella non ancora confermate con "Salva Modifiche",
perdendole in silenzio. Vedi §6.1-vicies-octies per i dettagli — quella correzione resta valida e
utile **indipendentemente** dal fatto che, in questo caso specifico, i dati del committente non fossero
in realtà mai stati persi. Aggiunta anche una riga diagnostica permanente nella UI (`TxtPercorsoFile`)
che mostra il percorso assoluto del file `.db` aperto: è stata proprio questa riga, letta dal
committente sulla propria macchina, a fornire la prova finale che il file corretto era quello atteso e
che il problema stava altrove.

#### Cosa è cambiato nel seed

`git diff --stat` di questo sprint: `train_software.db` passa da 45 056 a 53 248 byte.

| Tabella | Prima | Dopo |
|---|---|---|
| `flotte` | 228 righe, 2 `ETR1001FH` | **278 righe, 54 `ETR1001FH`** (+52, nessuna riga segnaposto `'Nuovo'/'Da definire'` residua) |
| `renamer_log` | (dati reali di questa macchina: rinomine PDF vere, non di test) | **svuotata** (schema intatto, contatore autoincrement azzerato) — su richiesta esplicita: la cronologia delle rinomine di un tecnico non ha senso come stato iniziale di un'altra installazione, a differenza delle anagrafiche |
| `renamer_config`, `renamer_queue`, `indirizzi_email` (`emails.db`) | invariate | invariate — confermato che il committente non le aveva toccate, verificato anche qui con un controllo fatto dalla sua PowerShell, non dedotto da Claude |

Nessuna modifica a `.gitignore` o al `.csproj`: entrambi già coprivano questo caso dallo Sprint 16
(commento esplicito in `.gitignore` contro una regola `*.db` globale; `<None Update="modules\database\*.db">`
già presente nel `.csproj`).

#### Verifica

`dotnet build` sull'intera `.sln` → **0 errori, 0 warning**. `dotnet test` → **538/538** (nessun nuovo
test: la modifica è ai dati del seed e a un'etichetta diagnostica in una view WPF di solo
code-behind). Verificato con uno strumento usa-e-getta (fuori dal repository) che lo schema di
`renamer_log` resta identico dopo lo svuotamento e che `flotte`/`renamer_config`/`indirizzi_email` non
hanno subito alcuna modifica involontaria.

> ⚠️ **Non verificato in questo ambiente**: l'aspetto a schermo della nuova riga `TxtPercorsoFile`
> (manca un rasterizzatore WPF) — confermato però dal committente con uno screenshot reale durante
> questa stessa sessione, quindi la verifica manuale è già stata fatta, solo non da questo ambiente.

### 6.1-tricies Sprint 28 — Release di produzione 2.0.0: procedura di consegna verificata sul pacchetto reale ⭐

**Obiettivo.** Consegnare ai colleghi **un unico `.exe`** avviabile su qualunque PC Windows anche datato,
senza runtime .NET, senza installazione e senza diritti di amministratore.

#### Il `.csproj` non è stato toccato: era già completo

Tutte le proprietà richieste erano già in place dallo Sprint 16 (§6.1-duodevicies), nel
`PropertyGroup` condizionato a `'$(RuntimeIdentifier)' != ''`: `SelfContained`, `PublishSingleFile`,
`PublishReadyToRun`, `IncludeNativeLibrariesForSelfExtract`, `IncludeAllContentForSelfExtract`,
`EnableCompressionInSingleFile`, `PublishTrimmed=false`, più `<ApplicationIcon>Resources\app_icon.ico`.
**Verificato, non assunto**: l'icona è stata riestratta dal binario pubblicato
(`[System.Drawing.Icon]::ExtractAssociatedIcon`) e i metadati letti da `VersionInfo`.

#### ⚠️ Il vincolo che lega `<Version>` al tag Git — l'unico passo manuale che può rompere l'auto-update

`<Version>` nel `.csproj` è ciò che `AutoUpdateService` (§6.1-vicies-septies) confronta con il
`tag_name` dell'ultima release GitHub. Per questa consegna vale **2.0.0**, quindi la release su
`github.com/baz-baz-baz/iscot-autotool` va taggata **`v2.0.0`** e deve avere l'`.exe` allegato come
asset. Se i due numeri divergono l'errore non è visibile in fase di build:
- tag **maggiore** di `<Version>` → ogni avvio riscarica e reinstalla lo stesso aggiornamento, all'infinito;
- tag **minore o uguale** → i client non vedranno mai la nuova versione.

#### Comando di pubblicazione e forma della consegna

```bash
dotnet clean
dotnet test
dotnet publish PersonalAutomationTool/PersonalAutomationTool.csproj -c Release -r win-x64 \
  --self-contained true -p:PublishSingleFile=true -p:PublishReadyToRun=true \
  -p:IncludeAllContentForSelfExtract=true -o ./Release_Dist
```

`dotnet publish` deposita in `Release_Dist` **anche il `.pdb`** (i simboli di debug): va **rimosso
prima della consegna**, così che la cartella contenga esattamente un file. Aggiunta la regola
`Release_Dist/` al `.gitignore`: `[Rr]elease/` **non** la copriva — quel pattern vale solo per una
cartella di nome esattamente "Release", quindi senza la nuova riga gli 85 MB dell'eseguibile
sarebbero comparsi come file non tracciati nel repository.

**Risultato misurato:** `PersonalAutomationTool.exe`, **85 121 205 byte (81,2 MB)**, `FileVersion`
`2.0.0.0`, `ProductVersion` `2.0.0+<commit>`.

> Nota: `[Reflection.AssemblyName]::GetAssemblyName()` sull'eseguibile pubblicato solleva
> `BadImageFormatException`. **Non è un difetto della build**: un bundle single-file è un apphost
> nativo, non un assembly gestito, e non espone un manifesto di assembly. Usare `VersionInfo` (come
> sopra) per leggerne i metadati.

#### Smoke test sul pacchetto pubblicato, non solo compilato

Stessa disciplina dello Sprint 16, che proprio così scoprì il difetto dei percorsi scrivibili.
L'eseguibile è stato **copiato con un altro nome** prima di essere lanciato: `AutoUpdateService`
procede solo se `Path.GetFileName(Environment.ProcessPath)` è esattamente
`"PersonalAutomationTool.exe"`, quindi rinominarlo **disattiva l'auto-update** e rende il test
ripetibile senza chiamate di rete né rischio di hot-swap. È il modo pulito per provare un pacchetto di
release in locale.

Con la cartella dati spostata da parte (primo avvio da zero), risultato:

| Verifica | Esito |
|---|---|
| Avvio senza crash | processo vivo dopo 20 s, finestra `Personal Automation Tool`, 181 MB di working set |
| Seed del database dal bundle | `modules\database\train_software.db` creato in `%APPDATA%`, **278 righe in `flotte`, 54 `ETR1001FH`** — cioè il seed aggiornato di §6.1-vicies-novies viaggia davvero dentro l'`.exe` |
| `emails.db` | seedato, 12 288 byte |
| Configurazioni scrivibili | `verifiche_paths.json` creato al primo avvio; `hitachi_paths.json`, `destinatari.json`, `shortcuts.json` nascono al primo salvataggio — tutti sotto `AppPaths.DataFile(...)`, quindi in una cartella scrivibile dall'utente |

#### Percorso dello stato scrivibile: `%APPDATA%\PersonalAutomationTool`, **non** `%LocalAppData%\iscot-autotool`

La richiesta di release citava `%LocalAppData%\iscot-autotool` come esempio. **Non è stato cambiato
nulla**, deliberatamente: `AppPaths` usa `%APPDATA%` (Roaming) dallo Sprint 16 e spostare la cartella
oggi orfanerebbe lo stato di ogni installazione esistente — `destinatari.json` con gli indirizzi reali
compilati a mano in testa (§6.1-quaterdecies), più i due database con le modifiche fatte dai tecnici
da DatabaseView. Il requisito sostanziale ("scrivibile dall'utente, niente errori di sola lettura,
niente diritti di amministratore") è già soddisfatto: è **solo** la cartella a essere diversa
dall'esempio.

#### La release è stata pubblicata: `v2.0.0`, e cosa serve sapere per rifarlo

Pubblicata il **13 settembre 2026** su `github.com/baz-baz-baz/iscot-autotool` — è la **prima** release
del repository, quindi la prima che attiva davvero l'auto-update sui client. Verificata dall'API
pubblica (nessuna autenticazione necessaria in lettura): `tag_name` `v2.0.0`, non draft e non
prerelease (altrimenti non comparirebbe in `/releases/latest`, che è l'endpoint interrogato da
`AutoUpdateService`), tag su `2b04342ea8a410147bfe7e35d1130535e141c2c4` — esattamente il commit
riportato nel `ProductVersion` del binario — e un solo asset `.exe` da **85 121 205 byte**, identico
al file locale. L'asset risponde **HTTP 200 a una richiesta non autenticata**: è la condizione da cui
dipende l'intera catena, e vale perché il repository è **pubblico** (su un repository privato
l'API risponderebbe 404 a un client non autenticato e l'auto-update non funzionerebbe mai — da
ricontrollare se la visibilità del repository dovesse cambiare).

**Quattro inciampi incontrati nel farlo, tutti destinati a ripresentarsi:**

1. **Il token di `gh` vive in `%APPDATA%\GitHub CLI\hosts.yml`**, cioè nel ramo di percorso
   virtualizzato per le sessioni Claude (§6.1-vicies-novies): dopo un `gh auth login` eseguito dal
   committente, `gh` lanciato dal terminale di Claude continua a rispondere *"not logged into any
   GitHub hosts"*, perché legge la copia ombra. **Il comando `gh release create` va quindi eseguito
   dal committente**; Claude può preparare tutto (build, note, comando) e verificare l'esito a
   posteriori dall'API pubblica, ma non pubblicare. Non è un limite da aggirare: significa che le
   credenziali non sono raggiungibili, che è il comportamento corretto.
2. **PowerShell richiede l'operatore di chiamata `&`** per eseguire un percorso quotato:
   `& "C:\Program Files\GitHub CLI\gh.exe" auth login`. Senza `&`, la stringa viene interpretata come
   espressione e l'errore è fuorviante (*"Token 'auth' imprevisto"*).
3. **`--target` vuole lo SHA completo a 40 caratteri** (o un nome di branch): con uno SHA abbreviato
   l'API risponde `HTTP 422 - Release.target_commitish is invalid`.
4. Una finestra di terminale aperta **prima** dell'installazione di `gh` non ne ha il PATH: o se ne
   apre una nuova, o si usa il percorso completo con `&`.

#### Verifica

`dotnet clean` → `dotnet test` → **538/538 superati**, 0 errori e 0 warning. Pubblicazione completata,
pacchetto eseguito e verificato come sopra, release pubblicata e ricontrollata dall'API.

> ⚠️ **Non verificabile da questo ambiente:** l'avvio su una macchina d'officina reale **senza runtime
> .NET** — il caso d'uso per cui esiste l'intero profilo self-contained. Lo smoke test qui è girato su
> una macchina che il runtime ce l'ha, quindi prova il bundle ma non l'assenza di prerequisiti. Resta
> la verifica manuale del punto 32 di §7.1. Inoltre, per la lezione di §6.1-vicies-novies, lo smoke
> test ha scritto nella vista **virtualizzata** di `%APPDATA%` propria della sessione Claude: il seed è
> stato verificato per davvero, ma la cartella dati reale del committente non è stata toccata.

### 6.1-tricies-semel Sprint 29 — EMERGENZA post-distribuzione 2.0.0: avvio fuori ordine, auto-refresh spento, nessun log degli errori ⭐⭐⭐

**Segnalazione.** Dopo la distribuzione dell'eseguibile stand-alone 2.0.0: l'app si avvia (splash
visibile), ma "qualsiasi azione successiva" provoca la chiusura forzata, senza alcun messaggio; e
l'aggiornamento in tempo reale non funziona.

#### ⚠️ La causa radice — da leggere prima di toccare `App.xaml` / `App.xaml.cs`

`App.xaml` aveva `StartupUri="MainWindow.xaml"` e dallo Sprint 25 `OnStartup` era `async void`. **WPF apre
la finestra di `StartupUri` quando `OnStartup` *ritorna*** — non dentro `base.OnStartup`, come assumeva il
commento dello Sprint 20. Un `async void` ritorna al primo `await` che non si completa in modo sincrono:
con l'eseguibile che si chiama davvero `PersonalAutomationTool.exe`, `AutoUpdateService` esegue la
chiamata HTTP a GitHub, l'`await` cede il controllo e WPF costruisce `MainWindow` **durante** il controllo
aggiornamenti, **prima** di `AppConfig.Initialize()`.

Dimostrato con un harness WPF usa-e-getta (fuori dal repository) che riproduce la sequenza esatta:

| Modalità | `MainWindow` costruita… | `Application.MainWindow` a regime |
|---|---|---|
| ASYNC — exe col nome reale, chiamata di rete | **prima** di `AppConfig.Initialize()` | **`null`** |
| SYNC — exe rinominato, `VerificaEAggiornaAsync` ritorna subito | dopo | `MainWindow` |

**Perché nessuno lo aveva visto.** Lo smoke test dello Sprint 28 rinominava l'eseguibile proprio per
disattivare l'auto-update: in quel caso `VerificaEAggiornaAsync` restituisce un `Task` già completato,
l'`await` prosegue in modo sincrono e l'ordine risulta giusto **per caso**. Build e test non toccano
`App`. **Lezione: uno smoke test che disattiva un pezzo del flusso di avvio non verifica l'avvio.**

Conseguenze, **tutte riprodotte sul binario 2.0.0 reale** pilotando la UI con UI Automation (script
PowerShell usa-e-getta, fuori dal repository):

1. **Auto-refresh spento per l'intera sessione.** Il costruttore di `MainWindow` chiamava
   `AppWatcher.Initialize()` con `LogAndDumpFolder == ""` → `Directory.CreateDirectory("")` lanciava →
   `catch` con il solo `Debug.WriteLine` → nessun watcher. Misurato: cartella creata in LOG & DUMP, riga
   mai comparsa in HOME.
2. **HOME vuota.** `HomeViewModel` caricava l'elenco con la cartella vuota: 0 righe su 3 cartelle treno
   reali, e senza watcher non si aggiornava più.
3. **EMAIL inerte.** Chiudere lo splash azzera `Application.MainWindow` (lo splash era la prima finestra
   creata); `MainWindow`, già costruita, non viene più riassegnata. Ogni
   `Application.Current.MainWindow is MainWindow` (`EmailView.NavigateTo`, `TrainViewHelper.NavigateBack`,
   `ETR421View`) falliva: il clic su un treno non faceva nulla.
4. **Percorsi relativi.** Con GitHub irraggiungibile (proxy verso un indirizzo non instradabile → timeout
   di 4 s: lo scenario d'officina) le viste aperte in quei secondi lavoravano con
   `AppPaths.DataFolder == ""`: la schermata DATABASE apriva `modules\database\emails.db` **creato accanto
   all'eseguibile**, e lo teneva per tutta la sessione (le viste sono in cache). Su una cartella non
   scrivibile — condivisione di rete, `Program Files` — diventa `UnauthorizedAccessException`.

**Il crash di processo non si è riprodotto su questa macchina** con la sola navigazione. Le cause
plausibili sul campo sono quelle sopra (viste aperte durante la finestra di avvio, cartelle non
scrivibili) più gli `async void` senza `try` corretti sotto; nessuna lasciava traccia. Da qui la priorità
del log degli errori: **se il committente segnala ancora un crash, la prima cosa da chiedere è
`%LOCALAPPDATA%\iscot-autotool\crash.log`** (con il vincolo di §6.1-vicies-novies: letto da lui, non da una
sessione Claude).

#### Correzioni

| # | Dove | Cosa |
|---|---|---|
| 1 | `main/App.xaml` | **`StartupUri` rimosso**, con un commento che vieta di reintrodurlo |
| 2 | `main/App.xaml.cs` | `CrashReporter.Attiva(this)` nel costruttore di `App`, prima di `InitializeComponent`. `OnStartup` → `AvviaAsync()` dentro un try/catch fatale: istanza singola → splash → `AppConfig.Initialize()` (**prima di qualunque `await`**) → `SQLitePCL.Batteries_V2.Init()` + `raw.sqlite3_libversion_number()` (errore visibile, non fatale) → auto-update → `AppWatcher.Initialize()` → `new MainWindow()`, `MainWindow = …`, `Show()`. `OnExit` chiama `AppWatcher.Stop()` |
| 3 | `core/CrashReporter.cs` (nuovo) | `DispatcherUnhandledException`: gestita, avviso a video e app aperta — fatale con `Shutdown(1)` solo se non esiste alcuna finestra. `AppDomain.UnhandledException`: avviso `DefaultDesktopOnly` prima della terminazione. `TaskScheduler.UnobservedTaskException`: `SetObserved`, avviso consegnato al dispatcher (il thread del finalizzatore non va bloccato). Log con versione, eseguibile, OS, runtime, percorsi in uso e `Exception.ToString()` completo; rotazione a 1 MB in `crash.old.log`; ripiego su `%TEMP%`; il logger non lancia mai. Un solo avviso non fatale alla volta. `RegistraAnomalia` per i problemi gestiti che prima finivano solo su `Debug` |
| 4 | `core/Debouncer.cs` (nuovo) | Un solo `Timer` riarmato con `Change` (prima: un `Timer` creato e distrutto **per ogni evento** del file system); eccezioni dell'azione intercettate — su un thread del pool chiuderebbero il processo |
| 5 | `core/AppWatcher.cs` | Cartella vuota → `InvalidOperationException`, mai più spento in silenzio. `NotifyFilter = FileName \| DirectoryName`: LastWrite/CreationTime producevano solo record "Changed", mai sottoscritti, che riempivano il buffer. `InternalBufferSize` 64 KB. Debounce **500 ms** (erano 300: margine per Excel e SharePoint, che scrivono via file temporaneo + rinomina). Ogni sottoscrittore isolato nel proprio try/catch. `Error` → log, ricaricamento e ricreazione del watcher dopo 2 s. `Stop()` |
| 6 | `core/AppPaths.cs` | Cartella dati **`%LOCALAPPDATA%\iscot-autotool`** (era `%APPDATA%\PersonalAutomationTool`, vedi sotto). `SpecialFolderOption.DoNotVerify`; un percorso non assoluto → eccezione |
| 7 | `core/AppConfig.cs` | `RisolviDesktop()`: `GetFolderPath(Desktop)` restituisce `""` se la cartella non esiste fisicamente (Desktop su OneDrive non ancora sincronizzato), e LOG & DUMP sarebbe diventata un percorso relativo |
| 8 | `.csproj` | Seed `.db` anche come `EmbeddedResource` (`Seed.train_software.db`, `Seed.emails.db`, allineati ad `AppPaths.SeedIncorporati`); **`<Version>2.0.1`** |
| 9 | Moduli | try/catch con avviso a video dove un'eccezione arrivava al dispatcher da un `async void` o dal costruttore di una vista: `HomeViewModel.OnAnnullaRinomina`; `PdfView.LoadFolders` (avviso se aperta dal tecnico, solo log se chiamata dall'auto-refresh) e `BtnAnnullaRinomina_Click`; comando "Verifica Eseguita" di `VerificheViewModel`; `TrainViewHelper.LoadCartelle`. `MainWindow` non avvia più il watcher |

#### Cartella dati: perché questa volta è stata spostata (lo Sprint 28 l'aveva escluso)

Richiesta esplicita del committente (dati e `crash.log` sotto `%LOCALAPPDATA%\iscot-autotool`), più un
motivo tecnico: `%APPDATA%` è il profilo *roaming*, nei domini aziendali spesso reindirizzato su una
condivisione di rete — il posto sbagliato per un database SQLite. Il timore dello Sprint 28, orfanare lo
stato dei tecnici, è neutralizzato da `AppPaths.Prepara`, che completa la cartella nuova da **tre origini
in ordine di precedenza, copiando solo ciò che manca**: (1) `%APPDATA%\PersonalAutomationTool` della 2.0.0,
**letta e mai modificata né cancellata**; (2) cartella di installazione / estrazione del bundle; (3) seed
incorporati nell'assembly, scritti via file temporaneo + rinomina (mai un `.db` troncato).

> ⚠️ **Conseguenza da conoscere.** Un tecnico che rilanci una **2.0.0** dopo aver usato la 2.0.1 lavora
> sulla vecchia cartella, che non riceve le modifiche successive. L'auto-update rende il caso transitorio.

**Verificato a runtime, non solo nei test:** al primo avvio della 2.0.1 la cartella nuova conteneva
`destinatari.json`, `hitachi_paths.json`, `shortcuts.json` — che la 2.0.1 non aveva ancora generato — e un
`train_software.db` da **45 056 B**, la dimensione del DB nella cartella 2.0.0 di questo ambiente e **non**
quella del seed attuale (53 248 B): è arrivato dalla migrazione, non dal seed.

#### Ipotesi del prompt valutate e trovate già a posto (nessuna modifica)

- **Database aperto dentro il bundle o in `Program Files`**: no, dallo Sprint 16 vive in una cartella dell'utente.
- **Template "rapportino di turno.xlsx" e `paths_config.json`**: a runtime non esistono. Il rapportino è
  disegnato in PDF vettoriale con il logo come risorsa incorporata (§6.1-quaterdecies); le configurazioni
  sono `hitachi_paths.json` / `verifiche_paths.json`, e passano già da `AppPaths`.
- **`ObservableCollection` modificate da thread secondari**: auditate tutte. HOME, PDF, VERIFICHE, EXCEL e
  PASSAGGIO CONSEGNE le modificano dopo un `await` sul contesto UI o via `Dispatcher.InvokeAsync`. L'unico
  lavoro in background su oggetti legati alla UI è `ExcelViewModel.AutoFillReportFieldsAsync`, che assegna
  solo proprietà **scalari** (`ExcelFieldViewModel.FieldValue`; `Options` è una `List<string>`), che WPF
  marshalla da sé: debito di §6.5, non causa di crash. `BindingOperations.EnableCollectionSynchronization`
  **non** introdotto: avrebbe mascherato un problema inesistente.
- **Excel/Outlook via COM**: `ExecuteScriviReport`, `ExecuteSpostaReport`, `ExecuteRiportaReport` e
  `CartelleView.BtnCrea_Click` avevano già `catch` specifici (`IOException`, violazione di condivisione)
  con avviso a video.

#### Verifica

`dotnet clean` + `dotnet build` sull'intera `.sln` → **0 errori, 0 warning**. `dotnet test` → **573/573**
(538 → 573, +35): 12 `CrashReporterTests`; 5 `DebouncerTests`; 8 `AppWatcherTests` con un
`FileSystemWatcher` reale (raffica di 52 eventi → al massimo 2 notifiche, sottoscrittore che lancia che non
blocca gli altri e finisce nel log, cartella vuota → eccezione); +10 `AppPathsTests` (precedenza della
migrazione, cartella 2.0.0 intatta, seed incorporati, Desktop sempre assoluto). `dotnet publish` con lo
stesso comando di §6.1-tricies → **0 warning**, `PersonalAutomationTool.exe` da **85 149 610 B**,
`ProductVersion 2.0.1+9866665…`, `.pdb` rimosso.

**Smoke test UI sul pacchetto pubblicato, con il nome file reale** — quindi sul percorso asincrono
dell'auto-update, proprio quello rotto:

| Controllo | 2.0.0 | 2.0.1, rete normale | 2.0.1, GitHub irraggiungibile |
|---|---|---|---|
| Finestra principale compare dopo | 1,1 s (durante il controllo) | 1,5 s | 5,0 s (dopo il timeout di 4 s) |
| Cartelle treno in HOME all'avvio | **0** | 3 | 3 |
| Cartella creata in LOG & DUMP → riga in HOME | **mai** (atteso 8 s) | 0,7 s | 0,7 s |
| Cartella rimossa → riga sparita | — | 0,7 s | 0,7 s |
| EMAIL → ETR700 apre la vista | **no** | sì | sì |
| DATABASE apre | `…\Roaming\PersonalAutomationTool\…`; offline con clic immediati: `modules\database\emails.db` **relativo** | `…\Local\iscot-autotool\modules\database\emails.db` | idem |
| Tutti i 9 moduli + vista ETR700 visitati, processo vivo | sì | sì | sì |
| File creati accanto all'exe / `crash.log` | — | nessuno / assente | nessuno / assente |

> ⚠️ **Non verificato in questo ambiente:** (1) il crash di processo segnalato dal committente, che qui non
> si è riprodotto con la sola navigazione — il `crash.log` della macchina interessata resta la prova
> decisiva; (2) gli avvisi a video del `CrashReporter` durante un crash reale (verificate da xUnit la
> formattazione e la scrittura del log, non la finestra); (3) Excel e Outlook reali; (4) la migrazione sulla
> cartella `%APPDATA%` **reale** del committente: per §6.1-vicies-novies lo smoke test ha girato nella vista
> virtualizzata della sessione Claude.
>
> ⚠️ **Release non ancora pubblicata.** Serve il tag `v2.0.1` con l'`.exe` come asset perché l'auto-update
> porti la correzione alle macchine già installate. Le 2.0.0 la scaricheranno (il loro percorso di
> aggiornamento non dipende dal difetto), **ma durante il download mostrano già la finestra principale**,
> che si chiude da sola a download finito: avvisare i tecnici di attendere il riavvio.
> `Release_Dist/PersonalAutomationTool.zip` e `RELEASE_NOTES.md` sono ancora quelli della 2.0.0.

### 6.1-tricies-bis Sprint 30 — sincronizzazione forzata del seed dati (`flotte`, `indirizzi_email`) all'aggiornamento ⭐⭐

**Richiesta.** Hotfix architetturale, **codice preparato e testato ma release NON pubblicata**: restano
altri bugfix da consolidare prima del prossimo tag Git (vincolo esplicito del committente per questo
sprint).

#### Il difetto: `EstraiSeedMancanti` protegge lo storico, ma congela anche l'anagrafica

`AppPaths.EstraiSeedMancanti` (§6.1-duodevicies) scrive un `.db` seed **solo se il file non esiste
ancora** nella cartella dati — la regola giusta per non perdere `renamer_log`/`renamer_queue`, ma
sbagliata per `flotte` e `indirizzi_email`: un tecnico che aggiorna l'app tramite l'Auto-Updater
continua a lavorare sul `train_software.db`/`emails.db` già presenti sul suo PC, senza mai ricevere gli
aggiornamenti di catalogo o di rubrica fatti sulla macchina di sviluppo. Il commento in `AppPaths.cs`
(righe 168-181) lo dichiarava già come "rovescio consapevole della medaglia" dello Sprint 16 — questo
sprint lo risolve senza toccare quella regola per lo storico.

**Non era teorico.** Verificato su questa stessa macchina, prima del fix: `%LOCALAPPDATA%\iscot-autotool\modules\database\train_software.db`
aveva `flotte` fermo a **228 righe**, mentre il seed nel repository (aggiornato allo Sprint 27,
§6.1-vicies-novies) ne conta già **278** — la stessa identica discrepanza descritta nella richiesta,
mai emersa perché questa macchina non aveva ancora ricevuto una release con il nuovo Auto-Updater dopo
l'ultimo aggiornamento del seed.

#### Il meccanismo di versione: `PRAGMA user_version`, non una tabella nuova

Ogni `.db` porta la propria versione in `PRAGMA user_version` (nativo SQLite, nessuno schema
aggiuntivo da mantenere/migrare). I due seed nel repository (`PersonalAutomationTool/modules/database/train_software.db`
ed `emails.db`, `EmbeddedResource` dal `.csproj`, `LogicalName` `Seed.train_software.db`/`Seed.emails.db`)
sono stati stampati a **`user_version = 1`** — un'operazione che tocca solo l'header SQLite, verificata
byte-identica nel resto del file (`git diff --stat` → `0 insertions, 0 deletions`, dimensione invariata:
53 248 B e 12 288 B) e con tutte le righe delle tabelle intatte (`flotte`: 278, `indirizzi_email`: 22).
Un database mai versionato risulta a 0: è il caso di ogni installazione precedente a questo fix, quindi
la sincronizzazione scatta da sola al primo avvio dopo l'aggiornamento, senza bisogno di alcuna
migrazione esplicita.

#### `DatabaseSeedSyncService.cs` — nuovo servizio, `DatabaseManager` non toccato

Classe a parte in `modules/database/`, non un innesto in `DatabaseManager` (che resta il wrapper CRUD
puro usato ovunque nell'app): stessa filosofia di `AppPaths`/`FlotteCache`/`RenamerLog`, un servizio
per responsabilità. Punto d'ingresso pubblico `SincronizzaAllAvvio()`, chiamato da `App.xaml.cs`
(`AvviaAsync`) subito dopo `InizializzaSqliteNativo()` e prima di qualunque modulo (FlotteCache,
RubricaDialog, DatabaseView) che legga questi database; un fallimento non blocca l'avvio
(`CrashReporter.Segnala(..., fatale: false)`, stessa politica del resto della sequenza di avvio).

Per ogni file registrato in `AppPaths.SeedIncorporatiGestiti` con tabelle master note
(`TabelleMasterPerFile`: `train_software.db` → `flotte`; `emails.db` → `indirizzi_email`):
1. estrae la risorsa seed incorporata in un file temporaneo (necessario perché `ATTACH DATABASE`
   richiede un percorso su disco, non uno stream — stesso motivo per cui i seed sono incorporati come
   risorsa invece che letti da una cartella "loose", §6.1-duodevicies) e lo ripulisce sempre, anche in
   caso di errore;
2. confronta `PRAGMA user_version` locale vs seed: se il locale non è indietro, non fa nulla
   (`EsitoSincronizzazioneSeed.NonNecessaria`);
3. se indietro, esegue un backup preventivo best-effort (`<nome>_backup_v<versionePrecedente>_<timestamp>.db`,
   un `IOException`/`UnauthorizedAccessException` sul backup non blocca il resto — stessa filosofia di
   `AppPaths.TrasferisciFileMancanti`);
4. `ATTACH DATABASE @seed AS seed_master` (percorso legato come parametro, non concatenato) dentro una
   singola transazione (`BEGIN IMMEDIATE` … `COMMIT`/`ROLLBACK`): per ogni tabella master,
   `DELETE FROM <tabella>` seguito da `INSERT INTO <tabella> SELECT * FROM seed_master.<tabella>`,
   poi `PRAGMA user_version = <versioneSeed>`. Un errore in qualunque punto fa `ROLLBACK`: o tutte le
   righe della tabella arrivano dal seed, o il database resta come prima. `DETACH DATABASE` gira sempre
   nel `finally`, sia dopo commit sia dopo rollback — un attach lasciato aperto farebbe fallire il
   prossimo avvio.
5. il `DatabaseManager` è dentro un `using`: la connessione (e il pool, `SqliteConnection.ClearPool`)
   viene rilasciata subito dopo, stessa garanzia verificata da `DatabaseManagerLockTests`.

**Cosa viene toccato, cosa no.** Solo `flotte` e `indirizzi_email`. `renamer_log`, `renamer_queue` e
`renamer_config` non vengono mai referenziati da questa classe: restano intatti indipendentemente da
quante volte la sincronizzazione gira. Verificato esplicitamente da un test dedicato
(`TabelleDiStoricoLocale_RestanoInalterateDopoLaSincronizzazione`).

#### Verifica

`dotnet build` sull'intera `.sln` → **0 errori, 0 warning**. `dotnet test` → **582/582** (573 → 582,
+9 `DatabaseSeedSyncServiceTests`): il caso del bug report (vecchio `emails.db` con destinatari
obsoleti/mancanti → dopo la sincronizzazione la tabella riflette fedelmente il seed), non-necessità
quando la versione è già allineata, non-regressione se il locale è **più avanti** del seed, isolamento
delle tabelle di storico locale, produzione del backup preventivo, rilascio della connessione (file
spostabile subito dopo), nessun file temporaneo residuo, ed estrazione dalla risorsa incorporata reale
dell'assembly (non un file preparato a mano).

**Riproduzione end-to-end sui dati reali di questa macchina** (fuori dalla suite xUnit, su una
**copia** del `train_software.db` reale, non l'originale): `flotte` passa da **228 a 278 righe** dopo
la sincronizzazione, `VersioneLocale`/`VersioneSeed` letti correttamente come 0/1, `renamer_config`
(1 riga, il template del tecnico) resta invariato. È la controprova diretta che il fix risolve lo
stesso identico sintomo descritto nella richiesta, non solo lo scenario sintetico dei test.

> **Aggiornamento (§6.1-tricies-quater): pubblicata nella 2.0.2**, insieme al fix di
> §6.1-tricies-ter. La sincronizzazione scatterà da sola al primo avvio dopo l'aggiornamento su ogni
> installazione esistente (ogni `.db` locale preesistente è a `user_version` 0). Promemoria per un
> futuro aggiornamento di `flotte`/`indirizzi_email`: va **incrementato `PRAGMA user_version`** nei
> due seed (oggi `1`) insieme ai dati — senza l'incremento la sincronizzazione non scatta, anche con
> un seed diverso.

### 6.1-tricies-ter Sprint 31 — bug segnalato dal committente: "Aggiorna ticket" ignorava il secondo ticket sui treni a doppia motrice (E404P/ETR500) ⭐⭐

**Richiesta.** In HOME, "Aggiorna ticket" su un E404P (due motrici, quattro sottocartelle LOG+DUMP)
con entrambi i campi "Cambio ticket" compilati rinominava **tutte e quattro** le cartelle con il
primo ticket, ignorando il secondo.

#### Causa radice: non è un bug di binding XAML

Verificati per primi i due `TextBox` di "Cambio ticket" (`HomeView.xaml`, riga 54-55): sono legati a
**due proprietà distinte** (`OldTicket` e `NewTicket`, usate internamente come "Ticket 1"/"Ticket 2" —
commento già presente in `HomeViewModel.OnAggiornaTicket`), `Text` è `TwoWay` per default WPF
(`FrameworkPropertyMetadataOptions.BindsTwoWayByDefault` sulla proprietà `TextBox.Text`, nessun
`Mode="TwoWay"` esplicito necessario), `UpdateSourceTrigger=PropertyChanged` su entrambi, nessuna
duplicazione di `DataContext`. **Il binding era corretto**, nessuna modifica a `HomeView.xaml`.

Il difetto era nella logica di assegnazione, dentro `OnAggiornaTicket`: le sottocartelle venivano
raggruppate per il **ticket attualmente scritto nel nome** (`Name.Split(' ').FirstOrDefault()`,
poi le prime due voci distinte diventavano "gruppo 1"/"gruppo 2"). Nel caso reale — quattro cartelle
tutte con lo stesso ticket segnaposto, es. `SRX DUMP E404P 634 …`, `SRX DUMP E404P 635 …`, `SRX LOG
E404P 634 …`, `SRX LOG E404P 635 …` — quel raggruppamento produce **un solo gruppo** ("SRX"), quindi
solo il ramo "primo ticket trovato" scattava mai: `ticket2` restava un ramo morto. Il campo giusto per
distinguere le due motrici non è il ticket corrente (identico per costruzione finché nessuno ha ancora
assegnato ticket separati), ma la **loco**, già estratta con la grammatica ufficiale da
`LogDumpFolderName.TryParse` (`core/Naming/LogDumpFolderName.cs`) — usata altrove (`PdfRenamePlanner`)
ma non ancora qui, esattamente uno dei "sette punti da migrare uno alla volta" annotati nel commento di
classe di `LogDumpFolderName`.

#### `HomeTicketRenamePlanner.cs` — nuova classe, stesso principio di `PdfRenamePlanner`

Estratta la logica di decisione da `OnAggiornaTicket` in `modules/home/HomeTicketRenamePlanner.cs`,
funzione pura senza dipendenze WPF (intervento 2.1 della roadmap, "separare decidere da eseguire" —
già applicato a `PdfRenamePlanner`, non ancora a questo comando). `CreatePlan(parentFolderPath,
ticket1, ticket2, knownTypes)`:
1. Analizza ogni sottocartella con `LogDumpFolderName.TryParse`; quelle che non rispettano la
   grammatica vengono escluse dal piano (mai rinominate "alla cieca" come poteva capitare con lo split
   ingenuo precedente).
2. Calcola le loco **distinte**, ordinate numericamente quando entrambe lo sono (es. `99` prima di
   `150`, non l'ordine alfabetico che le invertirebbe), altrimenti alfabeticamente.
3. Se **entrambi** i ticket sono compilati **e** ci sono almeno due loco distinte: la prima loco
   (in ordine) riceve `ticket1`, tutte le altre `ticket2`. Altrimenti (cassa singola, o un solo campo
   compilato) il ticket compilato si applica a tutte le cartelle — la richiesta esplicita del
   committente per ETR700/ETR1000.
4. Sostituisce **solo il primo token** (il ticket) del nome esistente, lasciando LOG/DUMP, tipo, loco,
   software, data e utente byte-identici — nessuna ricostruzione via `LogDumpFolderName.Format()`, che
   normalizzerebbe anche la spaziatura dove non serve e rischierebbe di produrre un nome diverso da
   quello scritto da `CartelleView`.

`ticket1`/`ticket2` arrivano già normalizzati con il prefisso "SR" da `NormalizeTicketPrefix`
(invariato, bug precedente già chiuso — nessuna regressione: la sostituzione è totale sul primo token,
mai una concatenazione, quindi "SRSR..." resta impossibile per costruzione, verificato anche da un
test dedicato).

`OnAggiornaTicket` ora si limita a chiamare `HomeTicketRenamePlanner.CreatePlan` dentro lo stesso
`Task.Run` che prima conteneva la logica inline: l'anteprima (`RenamePreviewDialog.Confirm`) e
l'esecuzione (`Directory.Move` in loop) restano sulla stessa variabile `plan`, quindi coincidono per
costruzione — non c'è un secondo percorso di codice che possa disallinearsi. `RenamerLog.RecordBatch`
riceve lo stesso `plan` invariato: l'"Annulla ultima rinomina" copre già entrambi i ticket, perché
non distingue in base a quale ticket ha generato una coppia (vecchio, nuovo) — nessuna modifica
necessaria lì.

#### Verifica

`dotnet build` sull'intera `.sln` → **0 errori, 0 warning**. `dotnet test` → **591/591** (582 → 591,
+9 `HomeTicketRenamePlannerTests`, Tier 2 su cartelle reali come `PdfRenamePlannerTests`): lo scenario
esatto del bug report (E404P a due motrici, entrambi i ticket compilati → le cartelle della prima loco
ricevono Ticket 1, quelle della seconda Ticket 2); cassa singola (ETR700) con entrambi i ticket
compilati → tutte le cartelle ricevono Ticket 1; solo il primo ticket compilato → applicato a tutte;
nessun ticket compilato → piano vuoto; idempotenza (rilanciare con lo stesso ticket non genera
un'operazione "vecchio == nuovo"); ordinamento numerico delle loco (non alfabetico); una cartella con
nome non conforme viene esclusa senza bloccare le altre; cartella madre inesistente → piano vuoto;
chiamate ripetute con lo stesso input producono lo stesso piano (proxy della garanzia
anteprima/esecuzione). Nessuna modifica a `HomeView.xaml`: il binding era già corretto.

### 6.1-tricies-quater Sprint 32 — Release di produzione 2.0.2: pubblicati il fix di sync database e il fix doppio ticket HOME ⭐

**Richiesta.** Il committente, dopo aver verificato i due fix di §6.1-tricies-bis e §6.1-tricies-ter,
ha chiesto di pubblicarli subito ("rilascia questa versione a tutti"): niente altri bugfix in
sospeso da consolidare, il gate di §6.1-tricies-bis è quindi sciolto.

#### Procedura seguita (identica a §6.1-tricies)

`<Version>` allineata a **2.0.2** nel `.csproj`. `dotnet clean` + `dotnet test` → **591/591**, 0
errori, 0 warning. Pubblicazione:

```bash
dotnet publish PersonalAutomationTool/PersonalAutomationTool.csproj -c Release -r win-x64 \
  --self-contained true -p:PublishSingleFile=true -p:PublishReadyToRun=true \
  -p:IncludeAllContentForSelfExtract=true -o ./Release_Dist
```

`.pdb` rimosso prima della consegna. Risultato: `PersonalAutomationTool.exe`, **85 166 079 byte
(81,2 MB)**, `FileVersion 2.0.2.0`, `ProductVersion 2.0.2+04145fc…` (il commit del bump di
versione).

#### Smoke test sul pacchetto pubblicato — questa volta sulla cartella dati REALE, non virtualizzata

A differenza di §6.1-tricies (dove lo smoke test aveva scritto solo nella vista virtualizzata di
Claude Desktop, §6.1-vicies-novies), **questa sessione gira sulla cartella dati reale di
`%LOCALAPPDATA%`**, la stessa già usata come prova empirica in §6.1-tricies-bis (`flotte` ferma a 228
righe). Copia dell'eseguibile rinominata (`PAT_SmokeTest.exe`, disattiva l'auto-update per lo stesso
motivo di §6.1-tricies: `AutoUpdateService` procede solo se il nome file è esattamente
`PersonalAutomationTool.exe`) e avviata per davvero:

| Verifica | Prima dell'avvio | Dopo l'avvio |
|---|---|---|
| `train_software.db` | 45 056 B, `flotte` 228 righe, `user_version` 0 | **53 248 B, `flotte` 278 righe, `user_version` 1** |
| `renamer_config` (config locale dell'operatore) | 1 riga | **1 riga, invariata** |
| Backup preventivo | — | `train_software_backup_v0_20260914145305.db` ed `emails_backup_v0_20260914145305.db` creati |
| `crash.log` | assente | **assente** (nessun errore in avvio) |
| Processo | — | vivo dopo 10 s, working set 191 MB |

**È la controprova diretta, sulla macchina vera, che l'intera catena — seed incorporato nell'exe
pubblicato → `DatabaseSeedSyncService.SincronizzaAllAvvio` → database locale — funziona esattamente
come i test unitari di §6.1-tricies-bis prevedevano**, non solo in un ambiente sintetico.

#### Pubblicazione e verifica dall'API pubblica

A differenza di §6.1-tricies (dove `gh` leggeva la copia ombra virtualizzata del token e il comando
andava eseguito dal committente, §6.1-tricies punto 1 dei "quattro inciampi"), **in questa sessione
`gh auth status` risultava già autenticato** (account `AlessioBassetto`, scope `repo` presente): il
comando è stato eseguito direttamente da qui. Non è chiaro se la differenza sia dovuta a un ambiente
diverso da quello di allora o a una correzione a monte — da verificare di nuovo se il problema si
ripresentasse in una sessione futura, prima di assumere che sia definitivamente risolto.

```
git tag -a v2.0.2 -m "Personal Automation Tool 2.0.2"
git push origin main
git push origin v2.0.2
gh release create v2.0.2 Release_Dist/PersonalAutomationTool.exe --target main --notes-file ...
```

Verificato dall'API pubblica **non autenticata** (la condizione da cui dipende l'intera catena
dell'auto-update, §6.1-tricies): `tag_name` `v2.0.2`, `target_commitish` `main`, `draft: false`,
`prerelease: false` — compare quindi in `/releases/latest`, l'endpoint interrogato da
`AutoUpdateService`. Un solo asset `.exe`, **85 166 079 byte**, identico al file locale. Richiesta
HTTP diretta (senza token) all'URL di download → **redirect 302 poi 200**, `Content-Length` identico.
Chi ha già installato una versione precedente riceve l'aggiornamento in automatico al prossimo avvio,
come da nota di §6.1-tricies-bis sul comportamento durante il download (finestra principale visibile
per qualche secondo, poi si chiude da sola per riavviarsi già aggiornata).

#### Verifica

`dotnet clean` → `dotnet test` → **591/591**, 0 errori, 0 warning. Pubblicazione completata, pacchetto
eseguito **sulla cartella dati reale** e verificato come sopra, release pubblicata e ricontrollata
dall'API pubblica non autenticata (tag, target, asset, dimensione, download HTTP 200).

> ⚠️ **Non verificabile da questo ambiente:** l'avvio su una macchina d'officina reale senza runtime
> .NET (il caso d'uso del profilo self-contained, stessa riserva di §6.1-tricies) e l'aspetto a
> schermo durante il download automatico su una macchina già in campo — lo smoke test qui ha
> verificato il file system e il processo, non l'interfaccia grafica.

### 6.1-tricies-quinquies Sprint 33 — bug critico bloccante: "Scrivi report" su ETR500 scriveva nel foglio "istruzioni" ⭐⭐⭐

**Richiesta.** Il committente ha segnalato che "Scrivi report" sulla flotta ETR500 inserisce i dati
nel foglio "istruzioni" invece che nel foglio operativo, ipotizzando un accesso posizionale
(`WorksheetParts.First()` o foglio attivo di default) in `ReportInterventiWriter`, e ha chiesto
un'analisi completa su tutte e quattro le flotte, non solo un patch mirato su ETR500.

#### Causa radice: non è l'ipotesi del committente, ma un caso che quella stessa protezione non copriva

`GetFirstWorksheetPart` (introdotta allo Sprint 22, §6.1-vicies-quater) **non era** un accesso
posizionale ingenuo: risolveva già il primo `<sheet>` per **ordine di scheda** (leggendo
`workbook.xml` come XML grezzo, non `WorksheetParts.First()` — quello era il bug che quella stessa
funzione aveva corretto, vedi §6.1-vicies-quater) e solo se il `r:id` non risolveva a un
`WorksheetPart` ripiegava su `WorksheetParts.FirstOrDefault()`. Il difetto era nel presupposto
implicito: che la prima scheda di **ogni** report fosse sempre il foglio Interventi.

Verificato sui quattro file aziendali reali di questa macchina (`%USERPROFILE%\Hitachi Group\SSB_SST
- Interventi …`, non un'ipotesi — `xl/workbook.xml` e `xl/_rels/workbook.xml.rels` letti dai file
correnti):

| Flotta (`SelectedTrain`) | Ordine schede reale | Foglio Interventi | Bug presente? |
|---|---|---|---|
| E404P (ETR500) | **"Grafico1" (chartsheet)**, "Interventi ETR500", "istruzioni" | "Interventi ETR500" | **Sì** |
| ETR1000 I-F | **"Grafico1" (chartsheet)**, "Interventi ETR1000 FR", "Foglio1", "istruzioni" | "Interventi ETR1000 FR" | **Sì** (stesso schema, non ancora segnalato) |
| ETR700 | "Interventi ETR700", "Foglio1", "istruzioni" | "Interventi ETR700" | No (già prima scheda) |
| ETR1000 / 1000FH | "Interventi ETR1000", "istruzioni" | "Interventi ETR1000" | No (già prima scheda) |

Su ETR500 ed ETR1000 I-F la prima scheda è un **foglio grafico** (`ChartsheetPart`, non
`WorksheetPart`): `workbookPart.GetPartById(rId1) is WorksheetPart part` fallisce, e il codice
ripiegava su `WorksheetParts.FirstOrDefault()` — l'ordine delle **relazioni** nel pacchetto, non
quello delle schede — che sui file reali restituiva il foglio "istruzioni" (`worksheets/sheet2.xml`
elencato prima di `sheet1.xml` in `xl/_rels/workbook.xml.rels`). Su ETR700 ed ETR1000/1000FH il
foglio Interventi è la prima scheda **e** un `WorksheetPart` vero, quindi la risoluzione riusciva già
prima di questo sprint: non è un caso che il committente abbia segnalato solo ETR500, ma non è
nemmeno vero — come l'audit chiedeva di verificare — che le altre flotte fossero al sicuro per
costruzione: ETR1000 I-F ha lo stesso schema e sarebbe stato il prossimo a manifestarsi.

Il percorso di **lettura** delle intestazioni (`ExcelViewModel.LoadExcelFieldsAsync`, ClosedXML
`workbook.Worksheets.FirstOrDefault()`) non è invece mai stato affetto: `IXLWorkbook.Worksheets`
espone solo i fogli di lavoro reali, saltando i fogli grafico — per questo i campi del form
comparivano corretti anche quando la scrittura andava nel foglio sbagliato, e il sintomo si vedeva
solo dopo "Scrivi report", aprendo il file.

#### `ReportInterventiWriter.GetWorksheetPartByName` — risoluzione per nome, nessun ripiego posizionale

`GetFirstWorksheetPart` è stata **rimossa**, non corretta: qualunque forma di "primo foglio" —
ordine di scheda o ordine di relazione — resta un'ipotesi sulla struttura del file, ed è esattamente
il tipo di ipotesi che ha causato questo bug. Al suo posto, `GetWorksheetPartByName(workbookPart,
sheetName)`:
1. Cerca in `workbook.xml` (letto come XML grezzo, per lo stesso motivo di sempre — vedi
   §6.1-vicies-quater — non toccare il DOM dell'SDK) l'elemento `<sheet>` il cui attributo `name`
   corrisponde a `sheetName` **case-insensitive e con trim**.
2. Risolve il `r:id` trovato con `workbookPart.GetPartById`.
3. Se nessuna scheda corrisponde, o se la parte risolta non è un `WorksheetPart` (es. il nome
   punta a un foglio grafico), solleva `InvalidOperationException` con il nome cercato —
   esplicita e controllata, mai un ripiego silenzioso su un foglio diverso.

`WriteRow`, `FindLastFilledRow` e `CompactEmptyRows` ora richiedono tutte un parametro `sheetName`
esplicito (breaking change interno, tre chiamanti in produzione, tutti in `ExcelViewModel`).

#### `ReportSheetNames.cs` — nome del foglio per flotta, verificato sui file reali

Nuova classe `Modules.Excel.ReportSheetNames.GetInterventiSheetName(selectedTrain)`, uno `switch`
che mappa i quattro valori di `SelectedTrain` ai nomi di foglio della tabella sopra — **non
indovinati**: estratti dai quattro file `Report Interventi *.xlsx` correnti su questa macchina
(15/09/2026, gli stessi usati per la tabella). Un valore di `SelectedTrain` non riconosciuto solleva
`InvalidOperationException` invece di scrivere su un foglio indovinato. `ExecuteScriviReport` in
`ExcelViewModel` risolve il nome prima del `Task.Run` e lo passa a entrambe le chiamate
(`FindLastFilledRow`, `WriteRow`); un'eccezione qui rientra nel `catch (Exception ex)` già presente
attorno al metodo, che la mostra in una `MessageBox` invece di lasciare l'app in uno stato
inconsistente.

> ⚠️ **Se in futuro cambia il nome di una scheda** (es. il committente rinomina "Interventi ETR500"
> nel file aziendale), `ReportSheetNames` va aggiornata di conseguenza: è l'unico punto che conosce
> quei nomi, per costruzione — non serve toccare `ReportInterventiWriter`.

#### Verifica

Nuovo `PersonalAutomationTool.Tests\Modules\Excel\ReportTemplateBuilder.CreateMultiSheet`: workbook
a due fogli con "istruzioni" **prima**, in ordine di scheda, del foglio Interventi — la forma esatta
del file ETR500 reale (foglio grafico escluso, irrilevante per il test: basta che il foglio
Interventi non sia il primo). Quattro test nuovi in `ReportInterventiWriterTests.cs`:
`ScritturaRiga_ScriveSoloNelFoglioInterventi_NonInIstruzioni` (scrittura sul foglio giusto, foglio
istruzioni byte-per-byte immutato), `ScritturaRiga_FoglioNonTrovato_SollevaEccezioneENonModificaIlFile`
(nome inesistente → eccezione, file bit-per-bit invariato — nessuna scrittura parziale prima
dell'eccezione), `FindLastFilledRow_FoglioNonTrovato_SollevaEccezione`, e
`ScritturaRiga_NomeFoglioConSpaziESpazioNonSensibileAMaiuscole_TrovaComunqueIlFoglio` (robustezza del
confronto nome). `dotnet build` sull'intera `.sln` → **0 errori, 0 warning**. `dotnet test` →
**595/595** (591 → 595, +4), incluse tutte le suite di integrità strutturale di §6.1-vicies-quater
(nessuna riscritta, solo esteso il parametro `sheetName` ai loro `WriteRow`/`FindLastFilledRow`/
`CompactEmptyRows` tramite le costanti `SheetName` già esposte da `ReportTemplateBuilder` e
`BloatedReportBuilder`).

> ⚠️ **Non verificabile da questo ambiente:** l'apertura in Excel del file ETR500 reale dopo "Scrivi
> report" (stessa riserva di §6.1-vicies-quater(a)-(b), qui più urgente perché è il bug segnalato) —
> da fare al prossimo turno in officina prima di chiudere lo sprint.

#### La seconda richiesta del committente — aggiornamento database Destinatari Mail — chiarita dopo un giro di domande, un referente Hitachi Rail aggiunto al seed

Prima verifica: `emails.db` locale (`%LOCALAPPDATA%\iscot-autotool\modules\database\emails.db`) e
quello del progetto erano **byte per byte identici** (22 righe, `user_version` 1 su entrambi, stesso
per i due backup preventivi già presenti sulla macchina — vedi §6.1-tricies-quater); stesso esito per
`destinatari.json`, identico alla configurazione di default hardcoded in
`DestinatariManager.GenerateDefaultConfig`. Nessuna "nuova sezione" trovata da nessuna parte: **non è
stata inventata** una sezione plausibile per non lasciare la richiesta senza risposta — il committente
è stato ricontattato per i valori esatti.

Risposta ottenuta: l'indirizzo aggiunto è quello di un referente Hitachi Rail, un contatto che **esisteva
già** nelle liste CC hardcoded di `destinatari.json` (ETR700, ETR1000, ETR1000IF, ETR1001FH — tutte
tranne E404P) ma **non** come scheda propria nella Rubrica (`indirizzi_email`): comparire in un CC
automatico e comparire nel dialog di selezione manuale (`RubricaDialog`, ricerca per nome/email) sono
due cose diverse, ed era la seconda a mancare. Inserito nel seed del progetto
(`PersonalAutomationTool\modules\database\emails.db`) con `categoria = "Hitachi Rail"` — la stessa dei
colleghi con cui condivide le liste CC —
e `PRAGMA user_version` portato da 1 a 2, così
`DatabaseSeedSyncService.SincronizzaAllAvvio` lo distribuisce a ogni macchina al primo avvio della
prossima release (stesso meccanismo di §6.1-tricies-bis, nessun codice nuovo necessario: la modifica è
**solo dati**). Nessuna modifica a `RubricaDialog`/`DatabaseView`: la query su `indirizzi_email` non ha
filtri fissi sulla colonna `categoria`, quindi la nuova riga compare già oggi in entrambe le schermate
non appena il database viene sincronizzato — coerente con quanto già annotato qui sopra prima della
risposta del committente.

La seconda parte della richiesta ("i passaggi di consegne ho modificato totalmente i destinatari") è
stata chiarita in un secondo giro: il committente ha fornito i nuovi destinatari "Passaggio di
consegne" per **tre** delle cinque flotte gestite da `destinatari.json` — E404P (ETR500), ETR700 ed
ETR1000 (l'etichetta `TrainName`, non "ETR1000 / 1000FH"). ETR1000IF ed ETR1001FH **non sono state
menzionate** e restano ai valori precedenti — nessuna estensione non richiesta.

| Flotta | `ToRecipients` nuovo | `CcRecipients` nuovo |
|---|---|---|
| E404P | casella di servizio ISCOT IMC AV Milano | due referenti Hitachi Rail e un referente ISCOT |
| ETR700 | casella di servizio ISCOT IMC AV Milano | gli stessi tre, più il referente Hitachi Rail aggiunto in Rubrica |
| ETR1000 | come ETR700 | come ETR700 |

A differenza di `indirizzi_email` (SQLite, sincronizzata a forza da `DatabaseSeedSyncService` per
versione — vedi sopra), `destinatari.json` **non ha alcun meccanismo di sync forzato**: `AppPaths`
copia il file solo se manca del tutto sulla macchina di destinazione, mai lo sovrascrive. Aggiornare
`DestinatariManager.GenerateDefaultConfig` da solo avrebbe quindi corretto solo le installazioni
nuove, lasciando invariate tutte le macchine già provisionate — compresa questa. Applicato invece lo
stesso schema già usato per il rename "ETR1000FH"→"ETR1001FH" (`MigrateLegacyTrainName`): nuovo
`ApplyKnownRecipientUpdates`, chiamato da `LoadConfig` insieme alla migrazione esistente, che
aggiorna un'azione **solo se il suo valore corrente coincide esattamente con il vecchio default noto**
— una personalizzazione fatta a mano dal tecnico su "Passaggio di consegne" (valore diverso sia dal
vecchio sia dal nuovo default) resta intatta per costruzione, stessa filosofia di
`MigrateLegacyTrainName`. `GenerateDefaultConfig` aggiornata in parallelo per le installazioni nuove.
Applicato anche a mano al `destinatari.json` di questa macchina (era ancora al vecchio default,
verificato prima di modificarlo), così il cambiamento è visibile subito senza attendere un riavvio.

Nota anche per chi riprende: i nomi di classe citati nella richiesta originale (`DestinatarioModel.cs`,
`DestinatariViewModel.cs`) **non esistono** in questo codebase — il lettore reale di `indirizzi_email`
è `RubricaContact`, classe interna a `modules/destinatari_mail/RubricaDialog.xaml.cs`; i destinatari
"Passaggio di consegne" vivono invece in `destinatari.json`/`DestinatariManager`, un sistema JSON
completamente separato dal database SQLite.

Nuovi test in `PersonalAutomationTool.Tests\Modules\DestinatariMail\DestinatariManagerRecipientUpdateTests.cs`
(stesso schema backup/restore di `DestinatariManagerEtr1001FhTests`): i tre nuovi default sono quelli
attesi; un `destinatari.json` ancora al vecchio valore viene aggiornato **e persistito su disco**; una
personalizzazione del tecnico (valore diverso da vecchio e nuovo) non viene toccata; ETR1000IF ed
ETR1001FH restano invariate anche quando sono ancora al vecchio valore condiviso con ETR1000. `dotnet
build` → 0 errori, 0 warning. `dotnet test` → **601/601** (595 → 601, +6).

### 6.1-tricies-sexies Sprint 34 — Release di produzione 2.0.3: pubblicati il fix ETR500 e l'aggiornamento destinatari ⭐

**Richiesta.** Il committente, dopo aver ricevuto i fix di §6.1-tricies-quinquies (bug critico
"Scrivi report" su ETR500, nuovo indirizzo in Rubrica, nuovi destinatari
"Passaggio di consegne" per E404P/ETR700/ETR1000), ha chiesto di pubblicarli ("rilascia questi
aggiornamenti") — stessa scelta già fatta in §6.1-tricies-quater per 2.0.2.

#### Stato del repository all'ingresso in questo sprint

A differenza delle release precedenti, questa sessione ha trovato il lavoro di §6.1-tricies-quinquies
**già committato e già pushato** su `origin/main` (commit `77b35ce`, messaggio "Update", autore
`AlessioBassetto` — presumibilmente da un client Git esterno a questa sessione, non da qui): `git
status` risultava pulito all'apertura di questo sprint. Nessuna azione necessaria oltre a verificarlo.

#### Procedura seguita (identica a §6.1-tricies e §6.1-tricies-quater)

`<Version>` allineata a **2.0.3** nel `.csproj`. `dotnet clean` + `dotnet test` → **601/601**, 0
errori, 0 warning. Pubblicazione:

```bash
dotnet publish PersonalAutomationTool/PersonalAutomationTool.csproj -c Release -r win-x64 \
  --self-contained true -p:PublishSingleFile=true -p:PublishReadyToRun=true \
  -p:IncludeAllContentForSelfExtract=true -o ./Release_Dist
```

`.pdb` rimosso prima della consegna. Risultato: `PersonalAutomationTool.exe`, **85 165 179 byte
(81,2 MB)**, `FileVersion 2.0.3.0`, `ProductVersion 2.0.3+f19aa9f…` (il commit del bump di versione).
`RELEASE_NOTES.md` di `Release_Dist` (non versionato, rigenerato a ogni release) riscritto per
elencare le tre novità utente di questo sprint invece di quelle di 2.0.2, che vi erano rimaste da
`§6.1-tricies-quater`.

Bump di versione committato (`git commit -m "Update 2.0.3"`, un solo file: il `.csproj`), poi:

```
git tag -a v2.0.3 -m "Personal Automation Tool 2.0.3"
git push origin main
git push origin v2.0.3
gh release create v2.0.3 Release_Dist/PersonalAutomationTool.exe --target main \
  --title "Personal Automation Tool 2.0.3" --notes-file Release_Dist/RELEASE_NOTES.md
```

`gh auth status` era già autenticato (account `AlessioBassetto`, scope `repo` presente) come nella
sessione di §6.1-tricies-quater, non come nella prima release (§6.1-tricies) — coerente con
l'osservazione già annotata lì, che la differenza non fosse più riproducibile.

#### Verifica dall'API pubblica non autenticata

Stesso controllo di §6.1-tricies-quater, l'unico che conta perché è l'endpoint interrogato da
`AutoUpdateService`: `tag_name` `v2.0.3`, `target_commitish` `main`, `draft: false`, `prerelease:
false` → compare in `/releases/latest`. Un solo asset `.exe`, **85 165 179 byte**, identico al file
locale pubblicato. Richiesta HTTP diretta (senza token) all'URL di download → **redirect 302 poi
200**, `Content-Disposition` con il nome file atteso. Chi ha già installato una versione precedente
riceve l'aggiornamento in automatico al prossimo avvio.

#### Verifica

`dotnet clean` → `dotnet test` → **601/601**, 0 errori, 0 warning. Pubblicazione completata, release
pubblicata e ricontrollata dall'API pubblica non autenticata (tag, target, asset, dimensione, download
HTTP 200).

> ⚠️ **Non verificabile da questo ambiente:** lo smoke test sulla cartella dati reale (§6.1-tricies-quater)
> non è stato ripetuto qui — questa release non tocca `DatabaseSeedSyncService` né la struttura dei
> database, solo dati (`indirizzi_email`) e una migrazione JSON (`destinatari.json`) già coperte dai
> rispettivi test unitari in §6.1-tricies-quinquies — e l'apertura in Excel del file ETR500 reale dopo
> "Scrivi report" (stessa riserva già annotata lì): entrambe da fare al prossimo turno in officina.

### 6.1-tricies-septies Sprint 34 — due anomalie critiche sul Report Interventi: riga di inserimento (ETR1000 I-F) e file che sparisce da SharePoint (ETR500) ⭐⭐⭐

**Richiesta.** Segnalate come emergenza: **(1)** su ETR1000 I-F "Scrivi report" non individua la prima
riga vuota — sovrascrive righe compilate, oppure annuncia di aver scritto a una riga dove poi non c'è
nulla; **(2)** su ETR500 il file Excel sparisce dalla cartella attiva durante salvataggio/riporto e non
risulta più su SharePoint. Ipotesi del committente: conteggio ingenuo dei nodi `<row>` per la prima, e
un pattern di salvataggio non sicuro (`File.Delete`/`File.Move` prima del completamento) per la seconda.

#### Anomalia 1 — causa radice: non era il conteggio delle righe, era il foglio sbagliato

Misurato sui file aziendali reali, non ipotizzato. Il file ETR1000 I-F corrente ha quattro schede e la
**prima è un foglio grafico**:

| Flotta | 1ª scheda in `<sheets>` | `WorksheetParts.First()` (il ripiego del codice ≤ 2.0.2) | Tabelle |
|---|---|---|---|
| ETR1000 I-F | `Grafico1` → **ChartsheetPart** | **`Foglio1`** (`sheet2.xml`) | 0 |
| ETR500 | `Grafico1` → **ChartsheetPart** | `istruzioni` | 0 |
| ETR700 | `Interventi ETR700` ✓ | (`istruzioni`) | 0 |

`Foglio1` è un foglio di servizio quasi vuoto: `FindLastFilledRow` vi restituiva **0**, quindi la riga
di destinazione era **sempre la 2**. Da cui, esattamente, i due sintomi riferiti: l'applicazione
annunciava "salvato alla riga 2" mentre in `Interventi ETR1000 FR` non compariva nulla, e ogni
salvataggio successivo riscriveva la stessa riga 2 — "sovrascrive righe già compilate". **La causa è la
stessa di §6.1-tricies-quinquies** (risoluzione del foglio per posizione invece che per nome), già
corretta nella 2.0.3 rilasciata poche ore prima: su una macchina ancora alla 2.0.2 il difetto si
presenta esattamente così. Verificato end-to-end sul file reale dopo il fix: ultima riga compilata
**2910**, scrittura alla **2911**, nel foglio giusto, con **una sola parte modificata**
(`xl/worksheets/sheet1.xml`) e `Foglio1`/`istruzioni`/`Grafico1` byte per byte identici.

#### Anomalia 1 — l'ipotesi del committente era comunque un difetto reale, latente

Il controllo precedente qualificava una riga come compilata se la cella **esisteva e non era
self-closing**. Sui quattro report di oggi regge (le celle preformattate sono tutte `<c r="B12" s="3"/>`,
e infatti scansione strutturale e scansione rigorosa danno lo stesso risultato su ETR500, ETR700 ed
ETR1000 I-F), ma è una proprietà del *file*, non una garanzia: la stessa cella vuota può arrivare in
almeno cinque forme, e quattro di esse ingannavano il controllo.

`FindLastFilledRow` ora **guarda il valore**, non la struttura: `<c/>`, `<c></c>`, `<v></v>`, una
stringa inline di soli spazi e una stringa condivisa che punta a una voce vuota contano tutte come
cella vuota. Le stringhe condivise sono il caso non ovvio: il `<v>` di una cella `t="s"` è un *indice*,
e l'indice di una stringa vuota è un numero come gli altri. Si caricano in streaming i soli **indici
vuoti** (una manciata su migliaia di voci), così il controllo rigoroso non costa la frugalità di memoria
che è l'invariante di questa classe (§6.1-vicies-quater).

#### Anomalia 2 — causa radice: il pacchetto veniva riscritto **sul posto**, dentro la cartella sincronizzata

Due punti distinti, entrambi corretti.

**(a) La scrittura della riga.** `TransformSheet` apriva il file attivo con
`SpreadsheetDocument.Open(filePath, isEditable: true)` e lo riscriveva con `FeedData`. Un `.xlsx` è un
archivio ZIP: riscriverlo sul posto significa troncarlo e ricostruirlo, e qualunque interruzione in
quella finestra — `ERROR_SHARING_VIOLATION` del demone di sincronizzazione, un'eccezione, la chiusura
dell'app — lascia su SharePoint un archivio incompleto. Ora la sequenza è **transazionale**: copia in
`%LOCALAPPDATA%\iscot-autotool\temp` → trasformazione **sulla copia** → validazione (esiste, non è
vuota, si riapre come pacchetto OpenXML, contiene ancora il foglio di destinazione) → solo allora
`File.Copy(overwrite: true)` sull'originale, con 5 tentativi a backoff esponenziale da 500 ms → il
temporaneo si cancella **solo** a sostituzione confermata. Se fallisce, il file di lavoro **resta**, con
il nome del report nel nome del file: contiene la scrittura appena eseguita ed è la via di recupero.

**(b) Gli spostamenti fra LOG & DUMP e SharePoint.** "Sposta report" e "Riporta report" usavano
`File.Move(source, destination, overwrite: true)`, che rimuove l'origine *come parte* dell'operazione:
se la scrittura sulla cartella sincronizzata fallisce a metà, il file non è più nell'origine e non è
ancora nella destinazione. Sostituito con `FileOperationRetry.MoveSafely` — copia, **verifica** (la
destinazione esiste ed è grande quanto l'originale), e solo allora elimina l'origine. Nel caso peggiore
il file resta in **entrambi** i posti: uno stato ridondante, non una perdita. L'archivio in `OLD` era
già una `File.Copy` e resta tale.

#### "Salvato" ora significa "verificato", e lascia una traccia

`WriteRow` restituisce un `ReportRowWriteResult` e **rilegge la riga dal file attivo dopo la
sostituzione**, confrontandola con la forma realmente attesa in cella (seriale OADate per le date,
forma canonica per i numeri): se non corrisponde **solleva un'eccezione** invece di lasciar comparire
un falso successo. È la contromisura diretta al sintomo "dice di aver scritto ma non c'è". Il risultato
— foglio, riga, se la riga era già occupata, valori prima e dopo — finisce in `crash.log` tramite il
nuovo `CrashReporter.RegistraDiagnostica`: prima, dal campo, un "ha scritto nel posto sbagliato" non era
ricostruibile, perché l'unica traccia era una MessageBox con un numero di riga e nessun nome di foglio.
Il messaggio a video ora dice **foglio e riga**, non solo la riga.

#### Tabelle strutturate (ListObject)

`ExpandTablesToRow` estende `ref` della tabella e `ref` del suo `<autoFilter>` quando la riga scritta
cade sotto l'ultima riga della tabella. **Non** viene toccato `<tableColumns count>`: quel contatore
conta le *colonne*, non le righe — incrementarlo a ogni riga (come chiedeva letteralmente la richiesta)
lo farebbe divergere dal numero di `<tableColumn>` effettivi, ed è proprio ciò che fa dichiarare il file
danneggiato a Excel. Nessuno dei quattro report aziendali usa oggi una tabella strutturata (zero
`TableDefinitionPart` su tutti e tre i file ispezionati): il percorso è difensivo, coperto da test
sintetici.

> **Difetto intercettato dalla suite, non dall'ispezione.** La prima versione di `ExpandTablesToRow`
> leggeva `tablePart.Table`: il solo accesso a quella proprietà carica il DOM e l'SDK **riscrive la
> parte alla chiusura**, anche senza modifiche — lo stesso effetto collaterale già scoperto su
> `workbook.xml` in §6.1-vicies-quater, e di nuovo intercettato da
> `ScritturaRiga_TabellaERelazioni_RestanoIdentiche`. Corretto leggendo la tabella come XML grezzo e
> riscrivendola solo quando serve davvero.

#### Verifica

`dotnet build` → **0 errori, 0 warning**. `dotnet test` → **618/618** (601 → 618, +17), suite eseguita
tre volte per escludere interferenze fra classi che girano in parallelo sulla stessa cartella
temporanea. I test nuovi (`ReportInterventiWriterSafetyTests`, `GhostRowsReportBuilder`):

- dieci righe compilate seguite da **cinque righe formattate ma vuote, una forma diversa per riga** → la
  riga di inserimento è la **11**, non la 16 e non la 1; un test per forma dice *quale* sfuggirebbe;
- due scritture consecutive non si sovrappongono (la seconda va sotto la prima);
- **errore di I/O durante il salvataggio** (il file di destinazione tenuto aperto, come farebbe il client
  OneDrive) → eccezione, e il report originale resta **byte per byte identico**, presente e leggibile;
- il file di lavoro viene rimosso a salvataggio riuscito e **conservato** quando fallisce, con dentro la
  riga scritta;
- `MoveSafely` con destinazione bloccata → l'origine resta al suo posto;
- riga di destinazione già occupata → segnalata nell'esito e nel log;
- tabella strutturata estesa solo quando la riga le cade sotto, con `tableColumns count` invariato.

Prova **end-to-end sui file aziendali reali** (su copia): ETR1000 I-F → riga 2910 → scrive alla 2911;
ETR500 (13,7 MB, 1.048.576 righe) → riga 64657 → scrive alla 64658. In entrambi i casi l'unica parte
modificata è `xl/worksheets/sheet1.xml`, nessuna parte aggiunta o rimossa, valori riletti dal file
salvato, e la scrittura successiva andrebbe alla riga dopo.

> ⚠️ **Non verificabile da questo ambiente:** il comportamento reale del client OneDrive/SharePoint
> durante la sostituzione (qui il blocco è simulato tenendo il file aperto, che riproduce
> `ERROR_SHARING_VIOLATION` ma non la sincronizzazione vera), e l'apertura in Excel dei file scritti.
> Da fare al prossimo turno in officina.

> **Osservazione laterale, da portare al committente.** Nella cartella ETR1000 I-F reale risultavano
> **due** "Report Interventi" attivi contemporaneamente (tecnici diversi, orari diversi), mentre
> `ExecuteSpostaReport` e `CheckAndLoadExistingReportAsync` ne prendono **uno solo**, il più recente per
> data di modifica. Non è la causa delle due anomalie di questo sprint e non è stato toccato, ma è un
> comportamento che con due turni sovrapposti può far lavorare due persone su copie diverse dello stesso
> report. Vale una decisione esplicita (§6.4).

### 6.1-tricies-octies Sprint 35 — Release di produzione 2.0.4: pubblicate le due correzioni critiche del Report Interventi ⭐

**Richiesta.** Il committente ha chiesto di rilasciare subito le correzioni di §6.1-tricies-septies
("rilascia questa versione corretta"), senza attendere la verifica in officina: le due anomalie sono
bloccanti e la 2.0.3 in campo contiene ancora il percorso di salvataggio che può far sparire il file.

#### Procedura seguita (identica a §6.1-tricies-quater e §6.1-tricies-sexies)

Correzioni committate per prime (`4d3a92d`, otto file: i due moduli `core` toccati, `ExcelViewModel`,
`ReportInterventiWriter`, le due classi di test nuove e questo documento), poi `<Version>` allineata a
**2.0.4** nel `.csproj` con un commit separato (`5af40df`, "Update 2.0.4") — così il
`ProductVersion` dell'eseguibile punta al commit delle correzioni e non al bump.

`dotnet clean` + `dotnet test` → **618/618**, 0 errori, 0 warning. Pubblicazione:

```bash
dotnet publish PersonalAutomationTool/PersonalAutomationTool.csproj -c Release -r win-x64 \
  --self-contained true -p:PublishSingleFile=true -p:PublishReadyToRun=true \
  -p:IncludeAllContentForSelfExtract=true -o ./Release_Dist
```

`.pdb` rimosso prima della consegna. Risultato: `PersonalAutomationTool.exe`, **85 194 047 byte
(81,2 MB)**, `FileVersion 2.0.4.0`, `ProductVersion 2.0.4+4d3a92d…`. `RELEASE_NOTES.md` riscritto sulle
quattro novità utente di questo sprint.

```
git tag -a v2.0.4 -m "Personal Automation Tool 2.0.4"
git push origin main && git push origin v2.0.4
gh release create v2.0.4 Release_Dist/PersonalAutomationTool.exe --target main \
  --title "Personal Automation Tool 2.0.4" --notes-file Release_Dist/RELEASE_NOTES.md
```

#### Inciampo da ricordare: `dotnet clean` e il progetto temporaneo WPF

Il primo `dotnet test` dopo il `clean` è fallito con una cinquantina di `CS0103`
(`InitializeComponent`, `LoadingOverlay`, `ItemsControlCards` "non esistono nel contesto corrente") su
un progetto `PersonalAutomationTool_<hash>_wpftmp.csproj`. **Non è una regressione del codice**: è il
progetto temporaneo che l'SDK WPF genera per compilare lo XAML, che dopo un `clean` può partire prima
che i `.g.cs` siano rigenerati. Un `dotnet build` successivo, senza toccare nulla, è andato a buon fine
con 0 errori e 0 warning, e i test sono passati. Se ricapita in una release futura: **ricompilare, non
indagare** — a meno che l'errore non si ripresenti anche al secondo tentativo.

#### Verifica dall'API pubblica non autenticata

`tag_name` `v2.0.4`, `target_commitish` `main`, `draft: false`, `prerelease: false` → compare in
`/releases/latest`, l'endpoint interrogato da `AutoUpdateService`. Un solo asset `.exe`,
**85 194 047 byte**, identico al file locale. Richiesta HTTP diretta senza token all'URL di download →
**302 poi 200**. Chi ha già installato una versione precedente riceve l'aggiornamento al prossimo avvio.

> ⚠️ **Non verificabile da questo ambiente, e questa volta pesa più del solito:** le due correzioni
> riguardano il comportamento reale del client OneDrive/SharePoint e l'apertura dei file in Excel, che
> qui non esistono. Il rilascio è stato fatto **prima** della verifica in officina, su richiesta
> esplicita: la checklist 40 (§7) va eseguita al primo turno utile, in particolare il punto (c) —
> "Scrivi report" mentre OneDrive sincronizza — che è l'unica prova sul campo del difetto ETR500.

### 6.1-tricies-nonies Sprint 36 — "Reset a fabbrica" in HOME: la via d'uscita quando l'allineamento incrementale non basta ⭐⭐

**Richiesta.** Due segnalazioni, arrivate insieme: **(1)** l'avviso di sicurezza MAPI di Outlook alla
generazione dell'email, **(2)** su **un** PC la 2.0.4 non ha aggiornato la pagina Destinatari Mail,
mentre su tutti gli altri sì. La richiesta iniziale prescriveva un intervento preciso su
`EmailService.cs` (togliere `Recipients.Add`/`ResolveAll`) e la costruzione di un meccanismo di
sincronizzazione forzata del database per versione.

#### Entrambe le correzioni richieste erano già in produzione: verificato prima di scrivere codice

Ricerca su tutto il repository di `Recipients.Add`, `Recipients.Resolve`, `ResolveAll`, `AddressEntry`,
`Session.CurrentUser`, `Session.AddressLists`, `mailItem.Send()`: **zero occorrenze**.
`EmailService.SetRecipients` assegna già le stringhe dirette (`mailItem.To` / `mailItem.CC`) e usa solo
`Display(false)` — esattamente lo standard chiesto — e lo stesso vale per
`PassaggioConsegneEmailService`. Il punto (2) era già stato diagnosticato e risolto nello Sprint 34
(§6.1-tricies-quinquies): `DatabaseSeedSyncService` per le tabelle SQLite master e
`DestinatariManager.ApplyKnownRecipientUpdates` per `destinatari.json`. **Nessuna riscrittura**: il
ticket descriveva un codebase che non è questo.

> **Sull'avviso di Outlook**, confermato ancora riproducibile sulla 2.0.4: non è eliminabile da
> `EmailService.cs`, perché non c'è più nulla da togliere. L'Object Model Guard scatta su qualunque
> client di automazione COM quando il Trust Center non riconosce un antivirus "Outlook-compliant"
> attivo, indipendentemente dalle proprietà toccate. Le vie reali sono tre — chiavi
> `PromptOOMAddressBookAccess`/`PromptOOMSend` sotto `HKCU\…\Outlook\Security` (scritte dall'app o
> distribuite via GPO), la libreria Redemption, o la migrazione a Microsoft Graph. **Decisione
> rimandata dal committente**, nessuna delle tre implementata.

#### Il difetto strutturale che resta, ed è ciò che questo sprint affronta

I due meccanismi di allineamento incrementale funzionano **solo nei casi previsti**, e falliscono in
silenzio fuori da quelli:

| Meccanismo | Aggiorna se… | Non aggiorna mai se… |
|---|---|---|
| `DatabaseSeedSyncService` | `PRAGMA user_version` locale < seed | il seed non è stato ribumpato al cambio dati |
| `ApplyKnownRecipientUpdates` | il valore coincide **esattamente** col vecchio default noto | il valore diverge anche di un carattere |

Il secondo caso spiega il PC segnalato: un `destinatari.json` divergente — una personalizzazione
dimenticata, un default mai censito, un aggiornamento saltato — viene scambiato per una scelta
consapevole del tecnico e **non verrà più toccato**, per sempre, senza alcun segnale. Serviva una via
d'uscita che non richieda di collegarsi alla macchina.

#### `FactoryResetService.cs` — sposta, non cancella; e non dimentica la cartella legacy

Nuovo `core/FactoryResetService.cs`, più il pulsante **"Reset a fabbrica"** in HOME accanto a "Verifica
Percorsi Hitachi" (`ResetFabbricaCommand` in `HomeViewModel`, conferma esplicita con `MessageBoxResult.No`
come default). Tre decisioni che vale la pena ricordare:

1. **Helper `.cmd` esterno**, stesso schema di `AutoUpdateService.ScriptHotSwap` e per la stessa
   ragione: finché il processo vive tiene aperti gli handle SQLite e il log di `CrashReporter`. Lo
   script attende la fine del PID, poi agisce. Lo script vive in `Path.GetTempPath()` e **non** in
   `AppPaths.TempFile`, che sta dentro la cartella dati: si sposterebbe via da solo mentre gira.
2. **`move`, mai `rmdir /s /q`.** La cartella viene rinominata in `iscot-autotool-backup-<timestamp>`:
   per l'utente l'effetto è identico (all'avvio dopo, la cartella dati non esiste e viene ricreata dai
   seed), ma è istantaneo e recuperabile. Se lo spostamento non riesce nemmeno dopo i tentativi
   previsti, l'app riparte con i dati intatti — il fallimento peggiore è "il reset non è avvenuto",
   mai "i dati sono spariti a metà". Un test dedicato verifica che nello script non compaia `rmdir`.
3. **Va spostata anche `%APPDATA%\PersonalAutomationTool`** (la cartella dati della 2.0.0,
   `AppPaths.LegacyDataFolder`). Senza questo passo il reset sarebbe **inefficace proprio sulle
   macchine che lo richiedono**: `AppPaths.Prepara` tratta quella cartella come prima origine di
   migrazione a *ogni* avvio, quindi ricopierebbe il vecchio `destinatari.json` e i vecchi `.db` nella
   cartella dati appena azzerata, al posto dei seed di questa release. Fatto in-process (è solo
   un'origine di lettura, nessun handle aperto), best-effort.

La guardia `CartellaResettabile` accetta il percorso solo se assoluto e con ultimo segmento uguale a
quello di `AppPaths.CartellaDatiPredefinita`: è ciò che impedisce, in qualunque scenario di percorso non
risolto (la stringa vuota di `GetFolderPath`, il difetto dello Sprint 29), di passare all'helper una
cartella qualsiasi o una radice di volume.

#### Verifica

14 test nuovi in `PersonalAutomationTool.Tests\Core\FactoryResetServiceTests.cs`: guardia sul percorso
(vuoto, relativo, nome diverso, radice), backup fuori dalla cartella di partenza — `move` di una
cartella dentro sé stessa fallirebbe — timestamp che non collide fra due reset, e ordine delle tre
righe portanti dello script (attesa del processo → spostamento → riavvio). `dotnet build` → **0 errori,
0 warning**; `dotnet test` → **632/632**.

In più, **una prova end-to-end reale dell'helper** (file temporaneo, rimosso dopo l'esecuzione e non
lasciato in suite perché avvia processi e dipende dai tempi del sistema operativo): cartella
`iscot-autotool` finta con dentro un `destinatari.json`, script lanciato con un PID inesistente → la
cartella risulta spostata, il backup contiene il file con il contenuto originale, e lo script si è
auto-cancellato. È la parte che i test unitari non potevano coprire.

> ⚠️ **Non verificabile da questo ambiente:** il giro completo dal pulsante — conferma, chiusura,
> riavvio automatico, applicazione che riparte con i dati predefiniti — perché premerlo qui
> cancellerebbe la cartella dati reale di questa macchina. Checklist 41 (§7), da eseguire su un PC di
> prova prima di distribuire la release.

### 6.1-quadragies Sprint 37 — risoluzione dinamica della radice "Hitachi Group": non più fissa sotto `%USERPROFILE%` ⭐⭐

**Richiesta e caso reale.** Segnalato con due screenshot: "Verifica Percorsi Hitachi" segnalava
**ERRORE** su ogni riga per l'utente Windows di un collega, mentre la cartella `Hitachi Group` esisteva
davvero e conteneva le quattro sottocartelle attese (`SSB_SST - Interventi ETR500/ETR1000`,
`SSB_SST - INTERVENTI ETR700 ELO BL3`, `SSB_SST - LOG_DUMP_per_Reale`) — ma sotto
`C:\Users\<utente>\Desktop\Hitachi Group`, non sotto `C:\Users\<utente>\Hitachi Group` come
tre punti del codice assumevano in modo fisso: `HitachiPathsManager.GetHitachiDir` (letto da EXCEL per
Sposta/Riporta Report), `VerifichePathsManager.Combina` (letto da VERIFICHE), ed
`HomeViewModel.GetLogDumpReteBasePath` (letto da "Log Dump in rete" — quest'ultima con una propria
scansione multi-radice già esistente, ma limitata a `%USERPROFILE%` e alle varianti OneDrive, senza
Desktop).

#### `HitachiPathResolver.cs` — una sola scansione condivisa, non tre copie

Nuovo `core/HitachiPathResolver.cs`. Cerca la cartella `"Hitachi Group"` in ordine di priorità:

1. **Override manuale** in `paths_config.json` (`HitachiGroupRootOverride`), se il percorso indicato
   esiste ancora — file letto, non gestito da alcun dialog: pensato per un intervento mirato di
   supporto su una macchina eccezionale, senza aspettare una nuova release.
2. **Desktop** dell'utente (`AppConfig.RisolviDesktop()`, riusata invece di duplicare la protezione già
   presente lì contro il Desktop reindirizzato non risolvibile) — priorità più alta perché è il caso
   reale che ha motivato l'intervento.
3. **`%USERPROFILE%`**, poi **`%USERPROFILE%\Desktop`** esplicito (distinto dal Desktop speciale: utile
   se un criterio aziendale reindirizza il secondo dopo che la sincronizzazione era già avvenuto nel
   primo).
4. Variabili d'ambiente **`OneDriveCommercial`**, **`OneDrive`**, **`OneDriveConsumer`**.
5. Qualunque cartella **`OneDrive*`** sotto `%USERPROFILE%` (copre `"OneDrive - NomeAzienda"`, il cui
   suffisso non è prevedibile).

**Vincolo rispettato per costruzione**: ogni metodo tocca il disco solo con `Directory.Exists`/
`Directory.GetDirectories` in lettura — mai `Directory.CreateDirectory`. Un candidato assente viene
scartato, mai creato; se nessuna posizione esiste, `ResolveRoot()` restituisce `null` e il chiamante
mostra "percorso non trovato" esattamente come prima, non una cartella nuova.

**`hitachi_paths.json`/`verifiche_paths.json` non cambiano schema**: continuano a iniziare con il
segmento letterale `"Hitachi Group"`. `HitachiPathResolver.CombinaSottoPercorso` riconosce quel primo
segmento e lo sostituisce con la radice risolta, tenendo i segmenti successivi invariati; se la radice
non è stata trovata da nessuna parte, o il primo segmento non è quello atteso, il fallback è
**identico** al comportamento precedente (`Path.Combine(userProfile, tutti i segmenti)`) — nessuna
configurazione già scritta sui PC dei tecnici va toccata o reinterpretata in modo incompatibile.

`HomeViewModel.GetLogDumpReteBasePath` ora chiama `HitachiPathResolver.CandidateBaseRoots()` per le
radici, invece di riscansionare da sé le stesse variabili OneDrive: uniche righe rimaste proprie sono
le due varianti di sotto-percorso (con/senza `"Hitachi Group"` in mezzo), perché `ResolveRoot()`
conosce solo la prima forma. Effetto collaterale positivo, non richiesto ma coerente: anche "Log Dump
in rete" ora cerca su Desktop, cosa che prima non faceva.

`PathHealthCheckService.cs` **non è stato toccato**: legge già `HitachiPathsManager`/
`VerifichePathsManager`/`GetLogDumpReteBasePath`, quindi eredita la risoluzione dinamica senza alcuna
modifica — unica fonte di verità, come da nota originale di quella classe sul non duplicare l'elenco
dei percorsi.

#### Verifica

18 test nuovi in `PersonalAutomationTool.Tests\Core\HitachiPathResolverTests.cs`, sui tre livelli già
in uso nel resto della suite: `ComponiRadiciCandidate` pura (ordine, dedup, scarto dei percorsi non
qualificati — il caso `GetFolderPath` vuoto dello Sprint 29); `TrovaRadiceFraCandidate` e
`CombinaSottoPercorso` su cartelle temporanee vere (Tier 2, stesso schema di `AppPathsTests`), incluso
un test dedicato che verifica che un candidato assente **non venga mai creato**; `LeggiOverrideManuale`
sul file reale sotto `AppPaths.DataFolder` (stessa collection `SharedAppDataState` di
`HitachiPathsManagerTests`, per lo stesso motivo di serializzazione). `ResolveRoot()` stesso resta non
testato direttamente — legge il Desktop e il profilo reali della macchina che esegue i test, non
deterministici in CI, stesso trattamento già riservato a `GetLogDumpReteBasePath` prima di
questo intervento.

**Verificato anche a mano, sull'ambiente reale di questa sessione** (test temporaneo, rimosso dopo
l'esecuzione): `CandidateBaseRoots()` produce, in ordine, Desktop → profilo → le due cartelle
`OneDrive*` presenti su questa macchina, e `ResolveRoot()` risolve correttamente
`C:\Users\<utente>\Hitachi Group`, che su questa macchina esiste realmente in quella posizione — prova
che la scansione multi-radice funziona sull'ambiente vero, non solo su cartelle sintetiche.

`dotnet build` → **0 errori, 0 warning**. `dotnet test` → **650/650** (632 → 650, +18).

> ⚠️ **Non verificabile da questo ambiente:** il caso che ha motivato l'intervento — Desktop come
> effettiva radice sincronizzata — su questa macchina la cartella sta invece sotto `%USERPROFILE%`
> direttamente. Da confermare al prossimo turno in officina, o chiedendo conferma al tecnico
> che l'ha segnalato: dopo l'aggiornamento, "Verifica Percorsi Hitachi" deve mostrare tutte le righe **OK**
> con il percorso `C:\Users\<utente>\Desktop\Hitachi Group\...`.

### 6.1-quadragies-semel Sprint 37 (seguito) — Release di produzione 2.0.5: "Reset a fabbrica" e risoluzione dinamica Hitachi Group

**Richiesta.** "Distribuisci una nuova versione" — pubblicare i due interventi di questo sprint
(§6.1-tricies-nonies, §6.1-quadragies): nessuna correzione aggiuntiva richiesta rispetto a quanto già
implementato e testato.

#### Stato del repository all'ingresso

`git status` puliito, `git log origin/main..HEAD` vuoto: il lavoro di entrambi gli interventi risultava
**già committato e pushato** su `origin/main` (commit `ad3cebe`, messaggio "Update", autore
`AlessioBassetto" — stesso schema già annotato per la 2.0.3, presumibilmente da un client Git esterno a
questa sessione). Nessuna azione di allineamento necessaria oltre a verificarlo con `git fetch`.

#### Procedura (identica a §6.1-tricies-quater/-sexies)

`<Version>` allineata a **2.0.5** nel `.csproj`. `dotnet clean` + `dotnet test` → **650/650**, 0 errori,
0 warning. Pubblicazione:

```bash
dotnet publish PersonalAutomationTool/PersonalAutomationTool.csproj -c Release -r win-x64 \
  --self-contained true -p:PublishSingleFile=true -p:PublishReadyToRun=true \
  -p:IncludeAllContentForSelfExtract=true -o ./Release_Dist
```

`.pdb` rimosso prima della consegna. Risultato: `PersonalAutomationTool.exe`, **85 199 555 byte
(81,2 MB)**, `FileVersion 2.0.5.0`. `RELEASE_NOTES.md` riscritto per le due novità di questo sprint
(Reset a fabbrica, individuazione dinamica di Hitachi Group).

Bump di versione committato (`git commit -m "Update 2.0.5"`, un solo file: il `.csproj`), poi:

```
git push origin main
git tag -a v2.0.5 -m "Personal Automation Tool 2.0.5"
git push origin v2.0.5
gh release create v2.0.5 Release_Dist/PersonalAutomationTool.exe --target main \
  --title "Personal Automation Tool 2.0.5" --notes-file Release_Dist/RELEASE_NOTES.md
```

`gh auth status` già autenticato (account `AlessioBassetto`, scope `repo` presente).

#### Verifica dall'API pubblica non autenticata

`tag_name` `v2.0.5`, `target_commitish` `main`, `draft: false`, `prerelease: false` → compare in
`/releases/latest`. Un solo asset `.exe`, **85 199 555 byte**, identico al file locale pubblicato.
Richiesta HTTP diretta (senza token) all'URL di download → **redirect 302 poi** URL firmato di
`release-assets.githubusercontent.com` con `Content-Disposition: attachment; filename=PersonalAutomationTool.exe`.
Chi ha già installato una versione precedente riceve l'aggiornamento in automatico al prossimo avvio.

> ⚠️ **Non verificabile da questo ambiente**, e riguarda entrambi gli interventi di questo sprint:
> checklist 41 (Reset a fabbrica, il giro completo pulsante → riavvio) e checklist 42 (radice Hitachi
> Group su Desktop, verificabile solo sulla macchina del tecnico che l'ha segnalato) restano da eseguire al primo
> turno utile in officina — il rilascio è stato fatto prima di quella verifica, su richiesta esplicita,
> stesso schema già seguito per la 2.0.3 (§6.1-tricies-sexies).

### 6.1-quadragies-ter Sprint 38 — EMERGENZA segnalata dal committente: "Passaggio Consegne" reinviato ore dopo, con i dati del tecnico smontante ⭐⭐⭐

**Richiesta.** Segnalazione critica: la mail di PASSAGGIO CONSEGNE risultava "inviata più volte a
intervalli regolari, anche a distanza di ore, senza alcun comando dell'utente" — sospettati un
`DispatcherTimer`/`Timer` legato al cambio turno, un `FileSystemWatcher` sui PDF/report, o una
sottoscrizione a evento mai rilasciata (schema già noto e chiuso, criticità **D** di §6.4).

#### Il sospetto iniziale era infondato

Audit esaustivo (`grep` su tutto il repository) di ogni possibile innesco automatico:
- **Nessun `Timer`/`DispatcherTimer`/`FileSystemWatcher`** è collegato in alcun modo a
  `GeneraMailCommand` o `ApriBozza`. Gli unici presenti nell'app (orologio di `HomeViewModel`,
  polling di `VerificheViewModel`, `AppWatcher` su LOG & DUMP) non toccano il modulo.
- `PassaggioConsegneViewModel` **non si sottoscrive** a `VerificheViewModel.OnVerificheDataUpdated` —
  la criticità D era già stata chiusa per costruzione nella riscrittura del Sprint 12
  (§6.1-quaterdecies) e resta chiusa: nessuna regressione.
- `GeneraMailCommand` è raggiungibile da un **unico punto** in tutto il codice:
  `PassaggioConsegneView.xaml`, il pulsante "Genera Mail". Nessun altro chiamante.
- **L'app non chiama mai `.Send()`** — né qui né nel modulo EMAIL generico — solo `Display(false)`
  (`PassaggioConsegneEmailService.cs`, `EmailService.cs`): l'invio resta sempre un click manuale
  dentro Outlook, invariante §5.5 mai violata.

571+ test verdi confermavano il flusso "Genera Mail" manuale e one-shot. **Nessuna di queste piste
spiegava il fenomeno**, ed è stato necessario un confronto diretto con le email reali coinvolte
invece di fermarsi all'assenza di un colpevole ovvio nel codice.

#### Causa radice reale, trovata dal confronto di due email "gemelle"

Il committente ha fornito due coppie di email realmente inviate (stesso ETR, ore di distanza,
mittenti diversi da caso a caso). Il dettaglio decisivo: **il saluto cambia in modo coerente con
l'ora reale di invio** (`DetermineSaluto(DateTime.Now)`, calcolato dentro `ApriBozza` al momento
della generazione, non salvato in una bozza già scritta). Questo esclude sia un mail-loop lato
Exchange sia una bozza rimasta aperta e poi inviata più tardi: **il codice C# ha davvero eseguito
`GeneraMailAsync` una seconda volta**, ore dopo la prima.

Il secondo dettaglio, altrettanto decisivo: **il PDF allegato alla seconda mail era identico
byte-per-byte al primo** (stesso nome del tecnico, stessi dati). Il modulo non ha alcuna
persistenza su disco (dichiarato esplicitamente nel commento di classe di
`PassaggioConsegneViewModel`: "il modulo riparte vuoto a ogni avvio") — quindi un PDF identico non
può derivare dalla rilettura di dati salvati. L'unica spiegazione compatibile è che i dati del
rapportino **in memoria non fossero cambiati** tra le due generazioni: la stessa istanza del
ViewModel, mai chiusa né azzerata, con lo stesso `Nome`/`Cognome`/tabelle ancora compilati dal
turno precedente.

Messo insieme al fatto — confermato dal committente — che il tecnico intestatario della mail era
**fisicamente a casa** al momento del secondo invio, il quadro è completo: **l'app non ha mai
inviato nulla in autonomia.** È stato un secondo click reale, umano, sulla stessa sessione
Windows/Outlook lasciata aperta e non bloccata a fine turno (nessuna policy uniforme di blocco
schermo confermata) — verosimilmente un collega del turno successivo che ha premuto "Genera Mail"
senza prima aggiornare i campi, magari pensando "tanto non è cambiato niente". Il risultato: una
mail del tutto legittima nella meccanica, ma con il nome del tecnico smontante anziché di chi era
davvero in servizio.

**Nessun timer, watcher o sottoscrizione andava quindi rimosso — non ce n'erano.** Il difetto reale
non era "invio ricorrente automatico" ma l'**assenza di un azzeramento del form dopo un invio
riuscito**, che permetteva a un secondo "Genera Mail" eseguito su dati non aggiornati di riprodurre
silenziosamente lo stesso identico rapportino.

#### Correzione: azzeramento automatico e silenzioso a invio riuscito

`PassaggioConsegneViewModel.cs`: estratta da `Reset()` la logica di svuotamento campi in
`SvuotaRapportino(RapportinoTurno)` (privato, statico), condivisa fra:
- `Reset()` — invariato: dietro conferma esplicita dell'operatore (`ResetCommand`), come prima.
- `GeneraMailAsync()` — **nuovo**: chiamato in automatico, senza alcuna conferma, subito dopo che
  `ApriBozza` ha aperto la bozza con successo. Se l'esportazione del PDF **o** l'apertura della
  bozza falliscono, i dati **non** vengono toccati (`return` prima dello svuotamento nel ramo
  `catch` di Outlook): l'operatore deve poter riprovare "Genera Mail" senza aver perso quanto già
  compilato.

Un secondo "Genera Mail" premuto su una sessione lasciata aperta trova ora il modulo vuoto, non il
rapportino del collega smontante: l'errore diventa visibile subito sullo schermo (form vuoto da
compilare), non nella casella di posta del destinatario ore dopo.

#### Verifica

`dotnet build` sull'intera `.sln` → **0 errori, 0 warning**. `dotnet test` → **651/651**, di cui
122 sul modulo PASSAGGIO CONSEGNE (121 → 122): sostituito `GeneraMail_NonModificaLoStatoDelRapportino`
(asseriva l'esatto comportamento ora superato) con `GeneraMail_DopoInvioRiuscito_SvuotaIlRapportino`
(nome, cognome, turno e tabelle azzerati dopo un `ApriBozza` riuscito) e aggiunto
`GeneraMail_SeOutlookFallisce_IlRapportinoNonVieneSvuotato` (i dati restano intatti se la bozza non
si apre). Non toccati i test sullo snapshot (`GeneraMail_LoSnapshotRiflettteIDatiCompilati` e
affini): lo snapshot è catturato **prima** dello svuotamento e ne resta indipendente per
costruzione.

> ⚠️ **Non risolve la causa di infrastruttura.** Lo svuotamento rende l'errore visibile invece che
> silenzioso, ma non impedisce l'uso della sessione altrui. Resta da valutare, fuori dal codice di
> questa applicazione, una policy di blocco schermo automatico a fine turno sulle postazioni dei
> tecnici (Group Policy Windows) — segnalato al committente come azione organizzativa separata.

### 6.1-quadragies-quater Sprint 39 — bug segnalato dal committente: tabelle VERIFICHE vuote con "Hitachi Group" sincronizzato sotto Desktop ⭐⭐

**Richiesta.** Con la cartella sincronizzata su `Desktop\Hitachi Group\` invece che direttamente sotto
il profilo utente, "Verifica Percorsi Hitachi" segnala tutto **verde** e Report Interventi funziona
regolarmente, ma il modulo **VERIFICHE** carica tabelle **completamente vuote**.

#### Causa radice: due risoluzioni dei percorsi indipendenti nello stesso modulo

Lo Sprint 37 (§6.1-quadragies) aveva introdotto `HitachiPathResolver` per risolvere dinamicamente la
radice "Hitachi Group" (Desktop, profilo utente o una variante OneDrive), collegandolo a **tre**
consumatori: `HitachiPathsManager` (Report Interventi), `VerifichePathsManager` (usato da "Verifica
Eseguita" e — tramite `PathHealthCheckService.EseguiControllo()` — da "Verifica Percorsi Hitachi") e
`HomeViewModel.GetLogDumpReteBasePath`. **Il caricamento reale delle tabelle di VERIFICHE non era fra
questi tre.** `VerificheViewModel.cs` ha una propria pipeline di lettura, separata e mai toccata da
quell'intervento: `GetVerificheForFleetStatic`, `ReloadAllDataAsync`, `LoadDataForFleet`,
`SetupWatchers` e `ScanForFileUpdates` costruivano tutte i percorsi con
`Path.Combine(Environment.GetFolderPath(SpecialFolder.UserProfile), "Hitachi Group\...")` — la stessa
assunzione fissa che lo Sprint 37 aveva eliminato altrove.

Risultato: l'health-check (che passa da `VerifichePathsManager.Risolvi`, già dinamico) trova
correttamente `Desktop\Hitachi Group\...` e segnala verde; il caricamento delle tabelle (che non ci
passa) continua a cercare in `%USERPROFILE%\Hitachi Group\...`, che su questa macchina non esiste —
`Directory.Exists` restituisce falso, la cartella viene scartata senza errore, la tabella resta vuota.
Nessuna eccezione, nessun log: il sintomo è indistinguibile da "nessuna verifica da fare".

Il pattern di ricerca file (`*Verifiche*.xlsx`, esclusione `~$*`/OLD/VECCH/ARCHIV, selezione del più
recente per `LastWriteTime`) era invece già corretto — **non richiedeva alcuna modifica**: verificato
leggendo `LoadDataForFleet` e confermato dai 21 `VerificheExcelReaderTests` esistenti (equivalenza SAX
↔ ClosedXML) e dai 9 test di `RemoveNestedRoots` (§6.1-quindecies-adiacente), tutti tuttora verdi.

#### Correzione

`VerificheViewModel.cs`: aggiunto `RisolviPercorso(userProfile, relativePath)`, che passa sempre da
`HitachiPathResolver.ResolveRoot()` + `HitachiPathResolver.CombinaSottoPercorso` — la stessa funzione
condivisa già usata da `VerifichePathsManager` e `HitachiPathsManager`, non una quarta reimplementazione.
Sostituiti tutti i `Path.Combine(userProfile, rel)` diretti in `LoadDataForFleet` (percorso principale e
i tre/due fallback per flotta), `SetupWatchers` e `ScanForFileUpdates`. La parte pura — combinare una
radice già risolta con un percorso relativo — è stata estratta in `CombinaConRadice(userProfile,
radiceRisolta, relativePath)`, `internal` e testabile con una radice sintetica: `ResolveRoot()` stesso
resta non testabile direttamente (legge il Desktop e il profilo *reali* della macchina, come già
annotato per `HitachiPathResolverTests` — nessuna novità di questo intervento).

Rimossi anche i due `catch { }` silenziosi rimasti nella scansione file di `ScanForFileUpdates` e
`LoadDataForFleet` (un problema di enumerazione su una cartella OneDrive temporaneamente irraggiungibile
spariva senza traccia) e il `Debug.WriteLine` di `LoadDataForFleet` — invisibile fuori da un debugger
in produzione — sostituiti da `CrashReporter.RegistraAnomalia`, stesso pattern già in uso in
`AppWatcher` e in `HitachiPathResolver.TrovaCartelleOneDriveWildcard`. Non aggiunto un banner UI per
"cartella trovata ma senza file validi": andrebbe deciso col committente dove e come mostrarlo, e non
è la causa di questo bug (qui la cartella non veniva proprio trovata).

#### Verifica

`dotnet build` sull'intera `.sln` → **0 errori, 0 warning**. `dotnet test` → **658/658** (651 → 658,
+7 in `VerificheViewModelTests`): `CombinaConRadice` con radice sintetica sotto Desktop produce
esattamente `Desktop\Hitachi Group\SSB_SST - Interventi ETR500\Censimento ETR500\Verifiche ETR500` (e
gli equivalenti per ETR700/ETR1000), mai il percorso `%USERPROFILE%\Hitachi Group\...` che causava le
tabelle vuote; con radice non risolta (nessuna posizione candidata sulla macchina) il comportamento
resta quello storico, `%USERPROFILE%\Hitachi Group\...`, non un percorso nullo o vuoto — l'health-check
deve poter continuare a mostrare un percorso plausibile invece di "non configurato". Nessuna modifica a
`VerificheExcelReader.cs`: il pattern di ricerca e lettura file era già corretto.

### 6.1-quadragies-quinquies Sprint 40 — richiesta del committente: eliminare i falsi positivi di "Verifica Percorsi Hitachi" ⭐⭐

**Richiesta.** Il badge VERDE indicava solo che la cartella **genitore** esisteva
(`Directory.Exists`): non garantiva che dentro ci fosse un file Excel attivo, né che quel file fosse
davvero leggibile (segnaposto cloud OneDrive mai scaricato, file corrotto, cartella vuota). Regola
inviolabile confermata dal committente: **sola lettura assoluta**, nessuna `Directory.CreateDirectory`
né file fittizi, né in produzione né nei test di questo intervento.

#### Perché non basta più `CheckDirectory`

`CheckDirectory` (invariato, resta in uso per LOG & DUMP e per le cartelle OLD/archivio — vedi sotto)
verificava l'esistenza più una sonda di leggibilità passiva
(`Directory.EnumerateFileSystemEntries().FirstOrDefault()`), che non guarda **cosa** c'è dentro. Una
cartella VERIFICHE o Report Interventi vuota, o con solo un lucchetto Excel (`~$*.xlsx`), risultava
comunque "OK": esattamente il falso positivo segnalato.

#### Pipeline a tre livelli — `PathHealthCheckService.cs`

Nuovo `CheckExcelFolder(funzione, percorso, searchPattern, recursive)`, usato **solo** per le cartelle
che ospitano un foglio attivo (VERIFICHE principale per flotta, Report Interventi per treno — non le
loro controparti OLD, dove restare vuote è normale, come già annotato per "Report Interventi OLD"):

1. **Cartella**: invariato, `Directory.Exists` — se manca, ERRORE, come prima.
2. **File target**: `TrovaFilePiuRecente` enumera con lo **stesso pattern e la stessa modalità
   (ricorsiva o no) già usati dal codice reale che consuma quella cartella** — non un pattern
   indovinato per l'occasione: `"*Verifiche*.xlsx"` ricorsivo per VERIFICHE
   (`VerificheViewModel.LoadDataForFleet`), `"Report Interventi*.xls*"` non ricorsivo per Report
   Interventi (`ExcelViewModel.ExecuteSpostaReport`/`RiportaReport`) — sempre scartando `~$*.xlsx`.
   Cartella raggiungibile ma nessun file trovato → **AVVISO** (nuovo stato), non più OK.
3. **Lettura reale del file** (`CheckExcelFile`): attributi cloud **prima** di aprire lo stream (mai
   forzare un download solo per un health-check) — `FileAttributes.Offline` più i due flag Win32 non
   esposti come membri nominati in .NET, `FILE_ATTRIBUTE_RECALL_ON_OPEN` (0x00040000) e
   `FILE_ATTRIBUTE_RECALL_ON_DATA_ACCESS` (0x00400000), dichiarati come costanti `(FileAttributes)`
   con il valore grezzo → segnaposto non scaricato, **AVVISO**, non ERRORE (è recuperabile aspettando
   la sincronizzazione, non un guasto). Altrimenti apertura reale (`FileShare.ReadWrite |
   FileShare.Delete`, stessa condivisione di `CheckFile`/`VerificheExcelReader`, per non far fallire
   una sostituzione OneDrive in corso) e lettura dei primi 4 byte: firma ZIP `0x50 0x4B 0x03 0x04`
   assente o file da 0 byte → **ERRORE** (bloccante: è un guasto reale, non "aspetta la sync"). Un
   file bloccato in esclusiva da un altro processo, o senza permessi, arriva come eccezione al
   `catch` di `CheckExcelFolder`, classificata da `MappaEccezione` come sempre.
4. Successo: **OK**, con `Dettaglio` che riporta nome file, dimensione (KB/MB) e data/ora
   dell'ultima modifica, come richiesto.

#### Nuovo stato `PathHealthStatus.Avviso` — e riclassificazione di `AccessoNegato`

Aggiunto `Avviso` (badge "AVVISO", colore ambra `#E69500` in `HealthCheckPathsDialog.xaml`): copre sia
"cartella raggiungibile ma senza file attivo" sia "file presente ma solo su OneDrive" — entrambi non
bloccanti, il percorso di per sé è corretto. **`AccessoNegato` passa da ambra a rosso** in XAML (resta
un'eccezione di stato per il messaggio, ma condivide ora il colore di default con `Errore`): la
specifica di questo intervento lo classifica esplicitamente come "ROSSO — bloccante", non più un
avviso intermedio. Nessuna modifica al testo del badge ("ACCESSO NEGATO" resta invariato) né ai test
già esistenti su quella dicitura.

#### Cosa non è cambiato

`CheckDirectory`/`CheckFile` restano usati, invariati, per LOG & DUMP e per le cartelle OLD/archivio —
non ospitano un "file attivo" nel senso di questa verifica, e pretendere un file lì reintrodurrebbe un
falso *negativo* simmetrico (cartella vuota legittima segnalata come problema). Non aggiunto un
"master file pattern" per Report Interventi indovinato ad hoc: riletto da `ExcelViewModel` per
riusare quello vero.

#### Verifica

`dotnet build` sull'intera `.sln` → **0 errori, 0 warning**. `dotnet test` → **670/670** (658 → 670,
+12 in `PathHealthCheckServiceTests`): cartella vuota → AVVISO; cartella con solo `~$Verifiche
ETR500.xlsx` → AVVISO (lucchetto non contato); file valido → OK con nome/dimensione/data nel
dettaglio; due file, vince il più recente per `LastWriteTime`; cartella inesistente → ERRORE **senza
mai crearla** (vincolo verificato esplicitamente, come già per `CheckDirectory`); file da 0 byte e
file con intestazione non-ZIP → ERRORE; file con attributo `Offline` impostato davvero su disco (non
simulato) → AVVISO con "OneDrive"/"non scaricato" nel messaggio, senza aprire lo stream;
`TrovaFilePiuRecente` esclude sempre i lucchetti e restituisce `null` senza candidati. Le quattro
diciture del badge (`OK`/`AVVISO`/`ERRORE`/`ACCESSO NEGATO`) verificate in `StatoTesto`.

### 6.1-quadragies-sexies Sprint 41 — Release di produzione 2.0.6: pubblicati i tre fix di questa sessione

**Richiesta.** "Pubblica l'aggiornamento" — distribuire i tre interventi già implementati e testati in
questa sessione: lo svuotamento automatico del rapportino di PASSAGGIO CONSEGNE a invio riuscito
(§6.1-quadragies-ter), la risoluzione dinamica dei percorsi nel caricamento tabelle di VERIFICHE
(§6.1-quadragies-quater) e la pipeline profonda anti-falsi-positivi di "Verifica Percorsi Hitachi"
(§6.1-quadragies-quinquies).

#### Stato del repository all'ingresso

`git status` puliito ma **1 commit locale non ancora pushato** (`fe946bc`, messaggio "Update", autore
`AlessioBassetto") contenente esattamente le modifiche degli otto file dei tre interventi — stesso
schema già annotato per le release precedenti: un commit arrivato da un client Git esterno a questa
sessione, non da qui.

#### Procedura (identica a §6.1-tricies-quater/-sexies/§6.1-quadragies-semel)

`<Version>` allineata a **2.0.6** nel `.csproj`. `dotnet clean` + `dotnet test` → **670/670**, 0 errori,
0 warning. Pubblicazione:

```bash
dotnet publish PersonalAutomationTool/PersonalAutomationTool.csproj -c Release -r win-x64 \
  --self-contained true -p:PublishSingleFile=true -p:PublishReadyToRun=true \
  -p:IncludeAllContentForSelfExtract=true -o ./Release_Dist
```

`.pdb` rimosso prima della consegna. Risultato: `PersonalAutomationTool.exe`, **85 205 708 byte
(81,3 MB)**, `FileVersion 2.0.6.0`. `RELEASE_NOTES.md` riscritto per i tre fix di questa sessione.

Bump di versione committato (`git commit -m "Update 2.0.6"`, un solo file: il `.csproj`), poi:

```
git push origin main
git tag -a v2.0.6 -m "Personal Automation Tool 2.0.6"
git push origin v2.0.6
gh release create v2.0.6 Release_Dist/PersonalAutomationTool.exe --target main \
  --title "Personal Automation Tool 2.0.6" --notes-file Release_Dist/RELEASE_NOTES.md
```

`gh auth status` già autenticato (account `AlessioBassetto`, scope `repo` presente).

> ⚠️ **Primo tentativo di `gh release create` fallito**: `HTTP 500: Error saving asset` durante
> l'upload dell'eseguibile (85 MB) — errore transitorio lato GitHub, non di questa procedura. Il
> comando ripulisce la release parzialmente creata in caso di fallimento dell'asset (`gh release view
> v2.0.6` → "release not found" subito dopo, pur con il **tag già pushato con successo** in un passo
> separato precedente). Il secondo tentativo dello stesso comando, senza ripetere push o tag, è
> andato a buon fine. Da tenere presente per le prossime release: un fallimento di
> `gh release create` sull'upload dell'asset non richiede di rifare tag/push, solo di ripetere la
> creazione della release.

#### Verifica dall'API pubblica non autenticata

`tag_name` `v2.0.6`, `target_commitish` `main`, `draft: false`, `prerelease: false` → compare in
`/releases/latest`. Un solo asset `.exe`, **85 205 708 byte**, identico al file locale pubblicato.
Chi ha già installato una versione precedente riceve l'aggiornamento in automatico al prossimo avvio.

### 6.1-quadragies-septies Sprint 42 — bug segnalato dal committente: dettaglio diagnostico tagliato in "Verifica Percorsi Hitachi", e Release di produzione 2.0.7

**Richiesta.** Nella build 2.0.6 appena distribuita, la colonna "Dettaglio / Diagnostica" del dialog
mostrava i nuovi messaggi (nome file, dimensione, data, avviso OneDrive di
§6.1-quadragies-quinquies) tagliati a metà — confermato da uno screenshot del committente.

#### Causa: altezza riga fissa, non il contenuto del messaggio

`HealthCheckPathsDialog.xaml` impostava `DataGrid.RowHeight="42"` — un vincolo **fisso**, non un
minimo. La colonna Dettaglio ha sempre avuto `TextWrapping="Wrap"`, ma finché i messaggi erano corti
("Cartella raggiungibile.") una riga a 42px bastava; i messaggi più lunghi introdotti in
§6.1-quadragies-quinquies vanno quasi sempre su due righe, e con l'altezza bloccata la seconda riga
veniva ritagliata invece di essere mostrata.

#### Correzione

`RowHeight="42"` → `MinRowHeight="42"`: le righe crescono quanto serve al contenuto, invece di
restare fisse. Di conseguenza il badge di stato (un `Border` colorato) avrebbe potuto stirarsi in
verticale insieme alla riga più alta — aggiunto `VerticalAlignment="Center"` per tenerlo compatto.
Colonna "Dettaglio / Diagnostica" allargata (`2*` → `2.8*`) e "Percorso Configurato" ridotta (`2.2*`
→ `1.8*`, ha comunque il tooltip col percorso integrale) perché i nuovi messaggi diagnostici sono
strutturalmente più lunghi di quelli originali. Nessuna modifica a `PathHealthCheckService.cs`: il
contenuto dei messaggi era già corretto, il problema era solo di presentazione.

Verifica visiva fatta direttamente dal committente (impossibile da qui: nessuna finestra WPF nativa
apribile da questa sessione) — confermato funzionante prima della pubblicazione.

#### Release 2.0.7

Stessa procedura delle precedenti. `<Version>` a **2.0.7**, `dotnet clean` + `dotnet test` →
**670/670**, 0 errori, 0 warning (nessun test nuovo: modifica solo di layout XAML, nessuna logica
C# toccata). Pubblicato `PersonalAutomationTool.exe`, **85 205 729 byte**, `.pdb` rimosso. Push,
tag `v2.0.7`, `gh release create` — riuscito al primo tentativo, diversamente dalla 2.0.6
(§6.1-quadragies-sexies). Verificato dall'API pubblica: asset identico al file locale,
`draft: false`, `prerelease: false`.

### 6.1-quadragies-octies Sprint 43 — esecuzione in background nell'area di notifica e istanza singola con canale IPC ⭐⭐

**Richiesta.** (1) La X della finestra principale (e Alt+F4) non deve più terminare l'applicazione:
la finestra sparisce dalla barra delle applicazioni e tutto continua a girare. (2) Icona persistente
nell'area di notifica di Windows, con il nome del programma come tooltip; clic o doppio clic la
riaprono in primo piano; menu del tasto destro con "Apri" e "Esci definitivamente" — l'unica uscita
vera, con spegnimento ordinato delle risorse e rimozione dell'icona. (3) Istanza singola anche con la
finestra nascosta: rilanciare l'eseguibile (Desktop, Start, doppio clic sull'`.exe`) deve far riapparire
la finestra dell'istanza in background, e la nuova istanza deve chiudersi in silenzio.

#### Perché il pattern dello Sprint 20 non bastava più

§6.1-vicies-bis cercava la finestra della prima istanza con `Process.MainWindowHandle`. Windows
considera "finestra principale" solo una finestra **visibile**: con la finestra nascosta nell'area di
notifica quel valore è `0` — **verificato** sull'app in esecuzione, subito dopo la X — e la seconda
istanza non avrebbe trovato nulla da riattivare proprio nel caso diventato più comune. Il mutex resta
il giudice di "chi è la prima"; la riattivazione passa ora da un canale che la prima istanza ascolta
per tutta la sua vita, qualunque sia lo stato della finestra.

#### File

| File | Cosa cambia |
|---|---|
| `core/TrayIcon.cs` *(nuovo)* | Icona nell'area di notifica via `Shell_NotifyIcon` (`NOTIFYICON_VERSION_4`), menu contestuale Win32, ripristino dopo un riavvio di Explorer, notifica a fumetto. Solo meccanica: segnala `AperturaRichiesta`/`UscitaRichiesta`, decide `App`. |
| `core/SingleInstanceGuard.cs` | Mutex invariato + `EventWaitHandle` con nome (`<nome del mutex>_Attivazione`). `ActivateExistingInstance` diventa d'istanza (cede il primo piano e segnala); nuovo `ListenForActivationRequests`. Rimossa la ricerca del processo gemello. |
| `core/NativeMethods.cs` | Aggiunte le dichiarazioni di `shell32`/`user32` per area di notifica, menu, icone, `AllowSetForegroundWindow`, `IsWindowEnabled`, `ShowWindow`. Rimosse `ShowWindowAsync` e `BringWindowToTop`, non più usate. |
| `main/MainWindow.xaml.cs` | Hook su `WM_SYSCOMMAND`/`SC_CLOSE` → `Hide()`; `MostraInPrimoPiano()`; alla chiusura vera rilascia le viste in cache che sono `IDisposable`. |
| `main/App.xaml.cs` | `ShutdownMode.OnMainWindowClose`, creazione dell'icona, ascolto delle richieste di attivazione, avviso "ancora attivo" (una volta per sessione), `OnExit` ordinato. |
| `modules/database/DatabaseView.xaml.cs` | `IDisposable`: chiude la connessione SQLite che la vista tiene aperta per tutta la sessione. |

#### Le scelte, con il loro perché

- **`SC_CLOSE`, non `Closing` + `e.Cancel = true`.** `Closing` scatta per *qualunque* chiusura,
  comprese quelle che devono davvero terminare il processo: l'auto-update (§6.1-vicies-septies) e il
  reset a fabbrica (§6.1-tricies-nonies) chiamano `Application.Shutdown()` e affidano il riavvio a uno
  script che **aspetta l'uscita di questo PID** — una chiusura annullata lì li avrebbe rotti entrambi
  in silenzio, così come la chiusura della sessione di Windows e "Termina attività". `SC_CLOSE` arriva
  solo dai gesti dell'utente (X, Alt+F4, "Chiudi" del menu di sistema e della barra delle
  applicazioni): tutti gli altri percorsi restano identici a prima senza saperne nulla, e senza flag da
  ricordarsi di impostare in ogni punto che chiude l'app.
- **`ShutdownMode.OnMainWindowClose`** (era `OnLastWindowClose`). L'app termina quando, e solo quando,
  `MainWindow` viene chiusa davvero. Con il vecchio valore una qualunque altra finestra rimasta aperta
  avrebbe tenuto in vita un processo senza finestra principale, con un'icona che non sa cosa riaprire.
- **Un evento con nome, non una named pipe.** Il messaggio è uno solo e senza contenuto ("fatti
  vedere"): un evento auto-reset è esattamente questo, senza protocollo, thread server o timeout. In più
  un segnale arrivato **prima** che la prima istanza inizi ad ascoltare (doppio clic ripetuto durante lo
  splash dell'auto-update) resta memorizzato e viene consegnato appena l'ascolto parte. L'evento è
  creato **prima** del mutex da entrambe le istanze: chi trova il mutex occupato ha la garanzia che
  l'evento esista già. Ascolto con `ThreadPool.RegisterWaitForSingleObject` (nessun thread dedicato),
  avviato dopo `MainWindow.Show()`, richiesta riportata sul dispatcher.
- **Il primo piano si cede, non si forza.** Windows impedisce a un processo in background di portare
  una propria finestra sopra quella in uso. La seconda istanza, appena avviata dall'utente, quel
  diritto lo ha: lo passa con `AllowSetForegroundWindow(ASFW_ANY)` **prima** di segnalare — il
  meccanismo documentato, niente `AttachThreadInput` o simulazioni di tasti. Per il clic sull'icona lo
  cede la shell. `MostraInPrimoPiano` fa poi `Show` → `SW_RESTORE` (torna **massimizzata** se lo era,
  a differenza di `WindowState = Normal`) → `Activate` → `Topmost` acceso/spento → `SetForegroundWindow`;
  se Windows rifiutasse comunque, `FlashWindowEx` come nello Sprint 20.
- **Niente `System.Windows.Forms.NotifyIcon`.** Abilitare WinForms accanto a WPF aggiungerebbe al
  pacchetto single-file un secondo framework UI per quattro chiamate di sistema, sulle macchine dove
  conta l'avvio a freddo (§3). Tutto è in `user32`/`shell32`, come il resto di `NativeMethods`.
- **Finestra di notifica nascosta ma di primo livello, non `HWND_MESSAGE`.** Le finestre
  "message-only" non ricevono i messaggi inviati a tutte le finestre, e "TaskbarCreated" — con cui
  Explorer annuncia di essere ripartito — è uno di questi: senza, dopo un crash di Explorer l'icona
  sparirebbe per sempre. Gestito anche il filtro UIPI (`ChangeWindowMessageFilterEx`) per il caso di
  esecuzione con privilegi elevati.
- **Icona dalla risorsa WPF incorporata**, alla dimensione esatta di `SM_CXSMICON` per i DPI correnti
  (16/24/32 px), scegliendo l'immagine migliore del `.ico` (`TrayIcon.TrovaImmagineMigliore`, testata).
  Se qualcosa va storto, icona generica di sistema: un'icona sbagliata è estetica, nessuna icona
  renderebbe l'app irraggiungibile.
- **Ripieghi che non bloccano mai l'avvio.** Se l'icona non si crea, `NascondiAllaChiusura` resta
  falso e la X chiude come prima (con voce in `crash.log`). Se l'evento di attivazione non si crea, il
  mutex continua a impedire le istanze multiple. Un errore nel gestore dell'attivazione (thread del
  pool) finisce nel log invece di terminare il processo.
- **Dialog modale aperto → `SC_CLOSE` ignorato** (`IsWindowEnabled` falso): nascondere la finestra
  lascerebbe a video un dialog orfano.
- **Avviso "Personal Automation Tool è ancora attivo"** solo alla prima X della sessione, con
  `NIIF_RESPECT_QUIET_TIME` (rispetta "Non disturbare").
- **`OnExit` ordinato e a passi isolati:** icona (subito, niente icone fantasma) → `AppWatcher` →
  `SqliteConnection.ClearAllPools()` → mutex per ultimo. Le viste di `MainWindow` hanno già rilasciato
  le proprie risorse in `MainWindow.OnClosed`.

#### Non cambiato, deliberatamente

- Il pulsante "riduci a icona" (−) continua a ridurre in barra delle applicazioni: la richiesta
  riguarda solo la X.
- DATABASE: le modifiche di cella non salvate restano non salvate all'uscita, come lo erano già
  chiudendo con la X. Salvare in silenzio sarebbe un cambio di comportamento non richiesto. Nota a
  margine: ora la X non le perde più, perché non chiude nulla.
- `<Version>` non toccata: resta **2.0.7** finché non si fa la release (procedura di §6.1-tricies).

#### Verifica

`dotnet build` della soluzione → **0 errori, 0 warning**. `dotnet test` → **692/692** (670 → 692,
+22), stabile su tre esecuzioni consecutive:
- `SingleInstanceGuardTests` +10: la seconda istanza sveglia la prima; una richiesta arrivata prima
  dell'ascolto non va persa; richieste successive arrivano tutte; dopo il `Dispose` nessuna richiesta
  arriva più; un'eccezione nel gestore non interrompe l'ascolto (e finisce nel log); uso scorretto
  (primaria/secondaria, doppio ascolto, dopo `Dispose`) segnalato o innocuo.
- `TrayIconTests` +12: scelta dell'immagine del `.ico` (taglia esatta, la più piccola sufficiente, la
  più grande se nessuna basta, lato "0" = 256, profondità di colore a parità, voci corrotte ignorate,
  5 file non validi) e l'icona **reale** letta dalle risorse WPF dell'assembly.

**Verificato sull'app reale in esecuzione**, build Debug con l'eseguibile rinominato
(`PAT-Verifica.exe`: auto-update spento, §6.1-tricies), pilotata con messaggi Win32 e UI Automation:

1. Avvio: finestra massimizzata in primo piano; finestra dell'icona creata.
2. X (`SC_CLOSE`): processo vivo, finestra non visibile, `MainWindowHandle` = 0.
3. Seconda istanza con la finestra nascosta: uscita con **codice 0 in ~350–450 ms**; la prima torna
   visibile, **massimizzata e in primo piano**; un solo processo vivo.
4. Seconda istanza con la finestra ridotta a icona: ripristinata **massimizzata** e in primo piano.
5. Ridotta a icona + X, poi clic sull'icona: visibile, massimizzata, in primo piano.
6. Alt+F4 (`WM_SYSKEYDOWN` F4 con Alt): finestra nascosta, processo vivo e reattivo; clic sull'icona
   la riporta in primo piano.
7. Icona presente nell'area di notifica con il nome "Personal Automation Tool" (su Windows 11 compare
   fra le **icone nascoste** del pulsante ^, come ogni icona nuova finché l'utente non la fissa).
8. Menu: `Apri` (predefinita, in grassetto) / separatore / `Esci definitivamente`. "Esci
   definitivamente" → processo terminato con **codice 0 in ~400 ms**, **nessuna icona rimasta**
   nell'area di notifica, nessuna voce in `crash.log`.

> ⚠️ **Non verificato da qui:** il clic fisico del mouse sulla X (simulato con lo stesso `SC_CLOSE` che
> la X produce); l'aspetto della notifica a fumetto; il ripristino dell'icona dopo un riavvio di
> Explorer (non provocato per non disturbare la sessione del committente); il pacchetto pubblicato
> single-file. Da rifare sullo smoke test della prossima release, **con il nome file reale**.

#### Due trappole incontrate, utili in futuro

- **Un test ha scritto nel `crash.log` reale.** Il gestore di prova segnalava l'arrivo *prima* di
  lanciare l'eccezione, e il test ripristinava `CrashReporter.PercorsoLogSostitutivo` mentre l'anomalia
  veniva ancora scritta su un altro thread. Corretto facendo attendere al test la voce nel file
  temporaneo; il file reale (che conteneva solo quella voce) è stato rimosso. Regola generale: con
  `PercorsoLogSostitutivo`, attendere la scrittura prima di ripristinarlo.
- **Script di verifica PowerShell:** `$null` passato a un metodo .NET con parametro `string` arriva come
  stringa **vuota**, non nulla. Una ricerca di finestre con "classe = `$null`" non trovava nulla e i
  messaggi finivano su un handle nullo, dando risultati falsamente negativi.

### 6.1-quadragies-novies Sprint 44 — VERIFICHE in tempo reale: lettura senza lock, confronto, notifiche ed evidenziazioni ⭐⭐

**Richiesta.** (1) Leggere e sincronizzare in tempo reale i file Excel sorgente di VERIFICHE senza mai
bloccarli per i colleghi che li hanno aperti o li salvano. (2) Confrontare ogni nuova lettura con lo stato
precedente, distinguendo aggiunte e rimozioni, e segnalare **solo** variazioni reali (non un file aperto
e risalvato). (3) Notifica desktop cliccabile con il file aggiornato e il riepilogo (`+2 verifiche
aggiunte` / `-1 verifica rimossa`), lampeggio in barra delle applicazioni finché l'app non torna in
primo piano; il clic sulla notifica riapre l'app (anche dall'area di notifica), apre VERIFICHE e scorre
fino alle modifiche. (4) Righe aggiunte in **verde** per qualche secondo con dissolvenza, righe rimosse
come **barra rossa** temporanea nel punto in cui stavano.

#### Lo stato di partenza, e perché non bastava ritoccarlo

- Il ViewModel era creato dallo XAML della vista: **nessun monitoraggio finché l'utente non apriva la
  scheda**, e quindi nessuna notifica possibile con l'app nell'area di notifica.
- Ogni ricarica faceva `Clear()` + riempimento delle tre collezioni: tabella che lampeggia vuota,
  scorrimento che torna in cima, nessuna nozione di "cosa è cambiato".
- Un errore di lettura (file a metà salvataggio, ripiego ClosedXML che falliva in silenzio) produceva
  una tabella **vuota**. Con un confronto ingenuo sarebbe diventato "tutte le verifiche rimosse" — un
  falso allarme a ogni salvataggio sfortunato.
- I watcher coprivano 3 cartelle su 7 effettivamente lette (ETR1000FH, "ETR1000 FH", ETR1000IF e
  "Interventi ETR700" arrivavano solo con il controllo ogni 60 s), e il controllo periodico non
  considerava "variazione" un file nuovo.
- `VerificheExcelReader` apriva già con `FileShare.ReadWrite | FileShare.Delete`, ma teneva il file
  aperto per tutto il parsing; il ripiego ClosedXML gli passava il **percorso**.

#### File

| File | Cosa cambia |
|---|---|
| `core/LetturaFileCondivisa.cs` *(nuovo)* | Copia del file in un `MemoryStream` con condivisione totale e handle chiuso **prima** del parsing; `LeggiEInterpreta` con riprova a backoff 250 → 500 → 1000 ms sugli errori transitori. |
| `modules/verifiche/VerificheDiff.cs` *(nuovo)* | Motore di confronto (chiave di contenuto, multiinsieme), allineamento della collezione senza `Clear()`, decisione sull'attendibilità di una lettura. Nessuna dipendenza da WPF o dal disco. |
| `modules/verifiche/VerificheVariazioni.cs` *(nuovo)* | Riepilogo di un aggiornamento: testo della notifica e contesto del clic. |
| `modules/verifiche/VerificheViewModel.cs` | Istanza unica dall'avvio, tabella unica delle cartelle per flotta, watcher su tutte, `Debouncer` 500 ms, ricariche serializzate, applicazione del confronto sul thread UI, eventi `VariazioniRilevate` ed `EvidenziazioniDisponibili`, `FermaMonitoraggio()`. |
| `modules/verifiche/VerificheModel.cs` | `INotifyPropertyChanged` (la stessa istanza resta a video fra un aggiornamento e l'altro), `StatoVisivo` (Normale/Aggiunta/Rimossa), generazione dell'evidenziazione. |
| `modules/verifiche/VerificheExcelReader.cs` | `Read(Stream)`; `Read(string)` passa dalla copia in memoria. |
| `modules/verifiche/VerificheView.xaml(.cs)` | Niente DataContext nello XAML; stili verde/barra rossa/"RIMOSSA"; animazioni e scorrimento nel code-behind. |
| `core/TrayIcon.cs`, `core/NativeMethods.cs` | Notifica con contesto, evento `NotificaCliccata` (`NIN_BALLOONUSERCLICK`), `FLASHW_TRAY`. |
| `main/MainWindow.xaml.cs`, `main/App.xaml.cs` | `SegnalaInBarra()`, `ApriVerifiche()`; avvio del monitoraggio, notifica + lampeggio, gestione del clic, arresto in `OnExit`. |

#### Le scelte, con il loro perché

- **Zero lock = mai il file in mano alla libreria.** Apertura in sola lettura con
  `FileShare.ReadWrite | FileShare.Delete`, copia in memoria, chiusura; SAX e ripiego ClosedXML lavorano
  sulla stessa copia. L'aggancio al file dura millisecondi e nessuna libreria può aprirlo con una
  condivisione più stretta. Riprova solo per ciò che passa da solo: violazione di condivisione, file
  momentaneamente assente (l'istante fra le due rinomine del salvataggio di Excel), zip troncato o
  pacchetto non interpretabile (file ancora in scrittura). Cartella sparita o accesso negato falliscono
  subito.
- **Chiave di contenuto, non di posizione né di file.** Flotta + treno e loco **grezzi** del foglio +
  avaria, normalizzati (spazi e maiuscole). Il numero di riga cambia per tutte le righe successive a una
  cancellazione; il nome del file cambia a ogni "Verifica Eseguita" (`VerificheArchivioNaming`); il treno
  a video per la flotta 1000 viene dal database. Multiinsieme: due righe identiche contano per due.
  Un'avaria modificata è "rimossa + aggiunta": è comunque una variazione da vedere.
- **Le righe rimaste sono le stesse istanze**, aggiornate in provenienza (file, numero di riga) e testo:
  nessuna riga ricostruita, nessuno sfarfallio, e il numero di riga usato da "Verifica Eseguita" è sempre
  quello dell'ultima lettura. `Applica` usa solo `Insert`/`Move`/`RemoveAt` mirati.
- **Una lettura non attendibile non si applica mai.** Cartella non enumerabile o file non interpretabile
  dopo le riprove → la tabella resta quella dell'ultima lettura riuscita (voce in `crash.log`). Se tutti i
  file di una flotta spariscono, la prima volta si attende una conferma (nuova lettura dopo 3 s): può
  essere solo l'istante della rinomina di Excel.
- **Prima lettura = stato di partenza**: nessuna evidenziazione, nessuna notifica all'avvio.
- **Watcher**: tutte le cartelle effettivamente lette (meno quelle annidate), `*.xlsx`, rinomine
  valutate su nome vecchio **e** nuovo (il salvataggio di Excel passa da lì), file di lock `~$…`,
  temporanei e cartelle OLD/VECCH/ARCHIV scartati con la **stessa** funzione della lettura
  (`EFileSorgente`). Debounce 500 ms con `Core.Debouncer`. Watcher in errore (buffer esaurito) → ricarica
  e riarmo. Il controllo ogni 60 s restava come rete di sicurezza — ⚠️ **eliminato nello Sprint 45**
  (§6.1-quinquagies), sostituito da segnali specifici per ciascun caso che copriva.
- **Barra rossa nel punto della riga**: la riga rimossa resta nella collezione con `StatoVisivo =
  Rimossa` (sfondo rosato, bordo rosso nella cella TRENO, testo barrato, "RIMOSSA" al posto del
  pulsante, non archiviabile), si dissolve nell'ultimo secondo ed esce. Il bordo sta nella **cella**, non
  nella riga: sulla riga allargava la tabella e faceva comparire la barra di scorrimento orizzontale
  (visto nella prima prova dal vivo). Gli altri moduli non vedono queste righe:
  `GetVerificheForFleetStatic` legge un'istantanea separata, sostituita per intero a ogni aggiornamento e
  quindi leggibile da qualunque thread.
- **Le evidenziazioni partono quando l'utente le può vedere** (scheda visibile, finestra attiva e non
  ridotta a icona): con l'app nell'area di notifica restano in attesa e si animano al clic sulla notifica.
  Una riga comparsa e sparita mentre nessuno guardava non lascia una barra rossa. Durata 6 s: verde pieno
  1,5 s poi sfumatura verso il colore normale della riga (bianco o grigio alternato). Aggiornamenti
  ravvicinati: ogni evidenziazione si conclude solo se la riga ha ancora la generazione con cui era
  partita, tutto sul thread UI.
- **Notifica = fumetto dell'icona di notifica** (su Windows 10/11 diventa una notifica di sistema),
  cliccabile tramite `NIN_BALLOONUSERCLICK`. Niente notifiche "toast" WinRT: per un'app non pacchettizzata
  richiedono un AppUserModelID registrato con un collegamento nel menu Start, cioè un installatore che
  questa applicazione distribuita per copia non ha. Windows non dice **quale** notifica è stata cliccata:
  vale il contesto dell'ultima mostrata.
- **Lampeggio** con `FLASHW_TRAY | FLASHW_TIMERNOFG` solo se la finestra è visibile e non attiva: con
  l'app nascosta nell'area di notifica non esiste un pulsante in barra da far lampeggiare, e il segnale è
  la notifica.
- **"Verifica Eseguita" fatta da qui non notifica**: per tutta l'archiviazione e i 5 s successivi
  (la ricarica del watcher sulla nostra stessa scrittura arriva con il debounce). La riga archiviata
  diventa comunque barra rossa a video.
- **Avvio**: il ViewModel nasce alla fine di `App.AvviaAsync`; costruttore senza accessi al disco sul
  thread UI (lettura e watcher in background). Finché la prima lettura non è completa,
  `GetVerificheForFleetStatic` legge dal disco come prima (PASSAGGIO CONSEGNE all'avvio non riceve
  elenchi vuoti).

#### Verifica

`dotnet build` della soluzione → **0 errori, 0 warning**. `dotnet test` → **757/757** (692 → 757, +65):
`LetturaFileCondivisaTests` (16, con lock reali: file aperto in modifica da "Excel", handle già chiuso
dopo la copia, riprova su file bloccato/assente/troncato, nessuna riprova sugli errori definitivi,
backoff 250/500/1000), `VerificheDiffTests` (26: aggiunte, rimozioni, righe spostate, file rinominato,
spazi e maiuscole, duplicati, flotta 1000, nessun `Reset`, barre rosse al loro posto anche con
aggiornamenti ravvicinati, decisioni sulle letture non attendibili), `VerificheMonitoraggioTests` (23:
file sorgente vs lock/temporanei/archivio, foglio aperto in Excel, testo della notifica, modello).

**Verificato sull'app reale in esecuzione** (build Debug rinominata, auto-update spento), con una radice
"Hitachi Group" **sintetica** nella cartella temporanea, indicata tramite l'override `paths_config.json`
(scritto per la prova e poi rimosso — i file reali sincronizzati non sono mai stati toccati), file
modificati con un salvataggio "alla Excel" (temporaneo → rinomina dell'originale → rinomina al suo posto),
interfaccia letta con UI Automation e catture della finestra:

1. Prima lettura: tabelle complete, nessuna evidenziazione.
2. Riga aggiunta in ETR700 **mentre ETR500 era tenuto aperto in modifica da un "collega"**: comparsa in
   verde (tabella e riassunto), lettura di ETR500 riuscita, nessuna voce in `crash.log`.
3. Riga tolta da ETR500: barra rossa barrata con "RIMOSSA" esattamente al suo posto; dopo 7 s sparita.
4. File risalvato identico: nessuna variazione.
5. **15 salvataggi "alla Excel" ravvicinati mentre l'app rileggeva: 0 falliti.**
6. App nascosta nell'area di notifica, riga aggiunta in ETR1000, clic sulla notifica: finestra visibile
   e in primo piano, scheda VERIFICHE, riga nuova in verde; con una pagina lunga, scorrimento fino alla
   tabella ETR1000. La riga già presente è rimasta la stessa (non "rimossa e riaggiunta").

> ⚠️ **Non verificato da qui:** l'aspetto della notifica di sistema e il clic **fisico** su di essa
> (simulato con lo stesso messaggio `NIN_BALLOONUSERCLICK` che la shell invia), il lampeggio in barra
> (nessun modo di osservarlo da script), file reali su OneDrive/SharePoint, il pacchetto single-file.

> 🧪 **Trappola dello script di prova:** in PowerShell `@(@('a','b','c'))` con **una sola** riga viene
> appiattito in tre righe da un valore: serve `@(,@('a','b','c'))`. Ha prodotto un file ETR1000 sbagliato
> nella prima prova, che l'app ha mostrato fedelmente — sembrava un difetto del lettore, non lo era.

### 6.1-quinquagies Sprint 45 — flusso dati reattivo: bus di eventi, sorgenti senza polling, CPU a riposo ≈ 0 ⭐⭐⭐

**Richiesta.** Ogni modulo, vista e servizio in background sincronizzato in tempo reale con qualunque
variazione interna o esterna (database, file Excel/JSON, azioni dell'utente, worker), con CPU prossima a
zero a riposo: niente polling, raffiche accorpate, aggiornamenti incrementali, lavoro visivo sospeso con
l'app nascosta, thread separati con annullamento, nessuna perdita di sottoscrizioni nelle sessioni lunghe.

#### Lo stato di partenza (rilevato, non presunto)

| Problema | Dove |
|---|---|
| Polling | Orologio della HOME a 1 s anche con l'app nascosta nell'area di notifica; controllo ogni 60 s di VERIFICHE con scansione ricorsiva di 4 alberi OneDrive |
| Modifiche esterne non rilevate | Database SQLite (DATABASE, rubrica, elenco dei tipi in CARTELLE); JSON di configurazione (DESTINATARI MAIL); `paths_config.json` (radice di VERIFICHE fissata all'avvio) |
| Stato vecchio | Tipi treno di CARTELLE letti una volta sola, alla costruzione della vista |
| Ricostruzione totale | HOME e PDF: `Clear()` + riempimento a ogni evento di LOG & DUMP (lista che lampeggia, scorrimento in cima, espansione ricostruita a mano) |
| Ricariche sovrapposte | Due eventi ravvicinati → due scansioni in parallelo, la più vecchia poteva vincere |
| Sottoscrizioni mai rilasciate | Eventi statici `OnLogDumpFolderChanged`/`OnVerificheDataUpdated`; `ExcelViewModel.Dispose` mai chiamato |

#### Architettura

- **`Core/Eventi/EventBus`** — eventi tipizzati (`record` in `EventiApplicazione.cs`), sottoscrizione =
  `IDisposable`, consegna sul thread UI (un solo passaggio dal dispatcher per evento) o immediata (servizi
  senza UI), gestori isolati, liste copiate in scrittura (pubblicare non prende lock), una consegna già in
  coda non raggiunge una sottoscrizione rilasciata nel frattempo. Nessun timer, nessun costo a riposo.
- **`Core/Eventi/UltimoVince`** — la ricarica più recente annulla quella in corso (`CancellationToken`);
  il lavoro annullato non applica il risultato. Usato da HOME e PDF.
- **`Core/Eventi/SincronizzazioneCollezione`** — aggiornamento incrementale per chiave di una
  `ObservableCollection`: istanze conservate (selezione, espansione), sostituito solo ciò che cambia, nessuna
  notifica se nulla cambia. Usato da HOME (per tipo treno), PDF (per cartella, confronto del contenuto
  delle schede), rubrica (per contatto).
- **`Core/Sorgenti/SorveglianzaConFirma`** — watcher non ricorsivo su una cartella, debounce per file,
  firma calcolata solo dopo un evento, notifica solo se la firma cambia. Base di:
  - **`MonitorDatabase`**: firma = SHA-256 del contenuto del `.db` (lettura condivisa, nessun lock), più
    dimensione e data del `-wal`. Riconduce `-journal`/`-wal`/`-shm` al database.
  - **`MonitorConfigurazione`**: firma = SHA-256 del contenuto del `.json` (via `LetturaFileCondivisa`).
- **`FlotteCache`** diventa la fonte unica della tabella `flotte`: rilegge in background al
  `DatabaseModificato` e pubblica `FlotteAggiornate` **solo** se il contenuto cambia — lo stesso file ospita
  lo storico delle rinomine, e una rinomina non deve far ricaricare mezza applicazione.
- **VERIFICHE senza polling**: tolti timer e scansione ricorsiva; per ogni caso che coprivano c'è un
  segnale: watcher in errore (riarmo + rilettura), watcher sulla radice "Hitachi Group" (cartella nuova),
  ripresa dallo standby (`SystemEvents.PowerModeChanged`, sottoscrizione rilasciata all'arresto), ritorno
  dell'utente all'app (`AssicuraWatchers`, solo `Directory.Exists`), modifica di `paths_config.json`
  (watcher chiusi e ricreati sulla nuova radice). `FlotteAggiornate` rilegge i treni ETR1000.
- **Sospensione visiva**: `MainWindow` pubblica `VisibilitaApplicazioneCambiata`; l'orologio della HOME si
  ferma e, al ritorno, si aggiorna subito. I dati invece restano vivi (watcher e store aggiornati anche
  con l'app nascosta): alla riapertura è già tutto allineato, senza ricariche. WPF non disegna una finestra
  nascosta; le animazioni di VERIFICHE partono già solo a finestra attiva (§6.1-quadragies-novies).

#### Modulo per modulo

- **HOME**: `LogDumpModificato` + `FlotteAggiornate` → ricarica annullabile e incrementale; orologio sospeso.
- **CARTELLE**: `FlotteAggiornate` → elenco tipi riletto, invariato se uguale, selezione conservata;
  LOG & DUMP solo a scheda aperta.
- **PDF**: ricarica annullabile, schede sostituite solo se la cartella è cambiata; solo a scheda aperta.
- **EXCEL**: `LogDumpModificato` dal bus; sottoscrizione rilasciata in `Dispose` (ora chiamato).
- **DATABASE**: `DatabaseModificato` del database a video → griglia riletta e sostituita **solo** se il
  contenuto è diverso (un salvataggio fatto da qui torna come evento e non deve far saltare nulla),
  selezione e scorrimento conservati. **Mai sopra modifiche non salvate** (lezione di §6.1-vicies-octies):
  avviso nel riquadro del percorso, scelta all'utente. Elenco dei database aggiornato se un file compare o sparisce.
- **DESTINATARI MAIL**: `ConfigurazioneModificata("destinatari.json")` → ricarica se non ci sono modifiche
  in sospeso; altrimenti avviso con "ricarica quelle del file". L'eco del proprio salvataggio non fa nulla.
- **Rubrica**: si aggiorna mentre è aperta, spunte conservate; sottoscrizione rilasciata alla chiusura.
- **PASSAGGIO CONSEGNE**: avviso "Ci sono variazioni nei file VERIFICHE" accanto al pulsante; le tabelle
  restano manuali (vedi §2.5). L'avviso si spegne dopo "Aggiorna da VERIFICHE" confermato.
- **`App`**: notifica di VERIFICHE dal bus; in `OnExit` rilascio di sottoscrizioni, sorveglianza
  VERIFICHE, monitor database e configurazione, `AppWatcher`, in quest'ordine.

#### Non fatto, deliberatamente

- **Nessuno "store" unico di tutti i dati di tutte le viste.** Lo stato condiviso fra moduli ha ora una
  fonte sola (flotte → `FlotteCache`, verifiche → `VerificheViewModel`, configurazione → file + monitor,
  LOG & DUMP → disco + `AppWatcher`), e ogni consumatore la ascolta dal bus. Lo stato privato di una
  schermata (i campi di EXCEL, il rapportino di PASSAGGIO CONSEGNE) non è duplicato altrove e resta dov'è:
  spostarlo in un contenitore centrale sarebbe stato un rifacimento di tutti i moduli, con rischio alto e
  nessun disallineamento da correggere.
- **EXCEL non ricarica i campi da `info_ticket.json`** quando EMAIL lo riscrive: sovrascriverebbe valori
  già corretti a mano nel modulo. Si rileggono, come prima, alla selezione della cartella.
- **Watcher di LOG & DUMP**: `LastWrite` resta escluso (§6.1-tricies-semel, esaurimento del buffer).

#### Verifica

`dotnet build` → **0 errori, 0 warning**. `dotnet test` → **796/796** (757 → 796, +39), stabile su più
esecuzioni: `EventBusTests` 15 (consegna per tipo, un passaggio dal dispatcher, rilascio anche con consegne
in coda, gestore che lancia, 4 × 1000 pubblicazioni concorrenti con sottoscrizioni/rilasci, ultima vince,
aggiornamento incrementale), `MonitorTests` 21 (SQLite e watcher reali: una raffica = un evento, file solo
toccato = nessun evento, **modalità WAL**, database nuovo, arresto; JSON cambiato/identico/cancellato/non
JSON), `PassaggioConsegneViewModelTests` +3 (avviso acceso, tabelle intatte, spento dopo l'aggiornamento,
rilascio).

**Verificato sull'app reale** (build Debug rinominata), con modifiche esterne reversibili sulla cartella
dati vera — backup prima, ripristino e confronto dopo (contenuti identici, nessun residuo, nessuna voce in
`crash.log`):

| Prova | Risultato |
|---|---|
| CPU a riposo, finestra visibile (orologio attivo), 20 s | 266 ms (≈ 1,3 % di un core) |
| CPU a riposo, **nascosta nell'area di notifica**, 20 s | **0 ms** |
| Cartella creata/rimossa in LOG & DUMP → HOME | ~540 ms / ~540 ms |
| Riga in `flotte` (database **WAL**) da un altro programma → CARTELLE | ~300 ms / ~350 ms |
| Contatto in `emails.db` da un altro programma → griglia DATABASE | ~450 ms / ~465 ms |
| `destinatari.json` modificato fuori → DESTINATARI MAIL; ripristinato | ~525 ms / ~320 ms |
| Verifica aggiunta → VERIFICHE (senza controllo periodico) | ~570 ms |
| Avviso in PASSAGGIO CONSEGNE dopo la variazione | visibile (cattura) |
| `paths_config.json` rimosso ad app aperta → VERIFICHE torna alla radice reale | ~1,2 s |

> ⚠️ **Difetto trovato solo dalla prova sull'app reale, corretto:** la prima firma dei database usava il
> "file change counter" dell'intestazione SQLite. `train_software.db` è in **WAL**: lì il contatore non si
> muove e il `-wal` viene riversato e cancellato alla chiusura della connessione — nessun evento. I test
> usavano solo la modalità journal. Firma passata all'impronta del contenuto, test WAL aggiunti.

> 🧪 **Trappole degli script di prova (falsi negativi, non difetti):** un elemento UI Automation letto prima
> che la vista ricaricasse resta legato al controllo vecchio — va ricercato a ogni controllo; PowerShell
> 5.1 legge un `.ps1` senza BOM come ANSI, quindi un testo con "●" cercato per nome non combacia mai.

> ⚠️ **Non verificato da qui:** standby/ripresa reali, cartelle di rete con eventi persi, il pacchetto
> single-file, giorni di esecuzione continua (memoria stabile attesa per costruzione, non misurata).

### 6.1-quinquagies-semel Release di produzione 2.0.8: area di notifica, VERIFICHE in tempo reale, flusso reattivo

**Richiesta.** "Committa e pubblica la release": distribuire gli Sprint 43, 44 e 45
(§6.1-quadragies-octies, §6.1-quadragies-novies, §6.1-quinquagies), in un unico commit `Update 2.0.8`
(`b6952df`).

#### Procedura (come §6.1-quadragies-sexies), con lo smoke test sul pacchetto **prima** di pubblicare

`<Version>` a **2.0.8**, `dotnet clean` + `dotnet test` → **796/796**. Commit, **poi** `dotnet publish`
(così il `ProductVersion` del binario, `2.0.8+b6952df0…`, coincide con il commit taggato), `.pdb` rimosso.
`PersonalAutomationTool.exe`, **85 319 662 byte**, sha256
`4fef3f75ea7181fa4e31cca4cf3e47c417deced505221cb57dac96695488e888`.

Provato il single-file (prima volta per gli Sprint 43-45):
- **Nome diverso** (auto-update spento): X, Alt+F4, icona, menu, "Esci definitivamente" senza icone
  rimaste, istanza singola; `flotte` e `destinatari.json` modificati da fuori; VERIFICHE con file aperto
  da un "collega", barra rossa, 15 salvataggi ravvicinati (0 falliti), clic sulla notifica (simulato).
- **Nome reale** (controllo aggiornamenti attivo, il percorso che aveva rotto la 2.0.0): finestra in
  ~3,4 s, eseguibile non sostituito, LOG & DUMP → HOME, 16 ms di CPU in 20 s con l'app nascosta, seconda
  istanza che riapre la finestra. Queste prove sul nome reale sono state fatte sul binario precedente al
  commit (stesso codice); sul binario finale si è ripetuta la prova di area di notifica e istanza singola.

Nessuna voce in `crash.log`; dati reali ripristinati e confrontati.

Poi `git push origin main`, tag `v2.0.8`, `gh release create` (riuscito al primo tentativo). Verificato
dall'API pubblica: `draft: false`, `prerelease: false`, restituita da `/releases/latest`, asset con
dimensione e digest identici al file locale, download anonimo funzionante.

#### ⚠️ Conseguenza dell'esecuzione in background sugli aggiornamenti

L'auto-update controlla **solo all'avvio** (§6.1-vicies-septies). Dalla 2.0.8 la X non chiude più e un
secondo doppio clic riattiva l'istanza esistente senza avviare nulla: un PC lasciato acceso **non vede le
release successive** finché l'app non viene chiusa con "Esci definitivamente" o il PC riavviato. Scritto
nelle note di rilascio. Un controllo in background (o all'uscita) richiederebbe una scelta di prodotto,
perché oggi l'aggiornamento riavvia l'app senza chiedere.

⚠️ Non verificati: clic fisico sulla notifica e suo aspetto, lampeggio in barra, ripresa dallo standby,
riavvio di Explorer, file reali su OneDrive, PC senza runtime .NET, l'aggiornamento effettivo 2.0.7 → 2.0.8.

> Avviso NuGet NU1902/NU1903 su `System.Security.Cryptography.Pkcs` 8.0.1, comparso al restore dopo
> `dotnet clean`: riguarda solo il progetto di **test**. `dotnet list package --vulnerable
> --include-transitive` sull'applicazione non segnala pacchetti vulnerabili. Non corretto in questa release.

### 6.1-quinquagies-bis Sprint 46 — modulo SVILUPPO: DESTINATARI MAIL e DATABASE dietro password, in una finestra propria

> Superato da §6.1-septuagies-quater: SVILUPPO è ora una pagina della finestra principale. `SviluppoWindow`,
> `PasswordSviluppoDialog` e `ModuloSviluppo` non esistono più; restano `AccessoSviluppo` e la regola della password a
> ogni ingresso.

**Richiesta.** Togliere DESTINATARI MAIL e DATABASE dalla navbar principale e raggrupparli in un modulo
**SVILUPPO**, all'estrema destra, protetto da password, in una finestra dedicata con lo stesso
aspetto della principale.

| File | Ruolo |
|---|---|
| `core/Stili/FinestraApplicazione.xaml` | Stili di finestra, navbar, separatore e pulsanti, prima dentro `MainWindow.xaml`. Caricato da `App.xaml`, usato da **entrambe** le finestre: non vanno duplicati |
| `core/CacheViste.cs` | La cache delle viste, prima un `Dictionary` dentro `MainWindow`. Due istanze: navbar principale e SVILUPPO |
| `modules/sviluppo/AccessoSviluppo.cs` | La password e il suo confronto, unico punto |
| `modules/sviluppo/PasswordSviluppoDialog` | Dialog modale (impianto di `CognomeDialog`); `ShowDialog()` vero solo con la password giusta |
| `modules/sviluppo/ModuloSviluppo.cs` | Regole di apertura/chiusura, senza WPF e quindi testate: password a ogni clic, istanza singola, chiusura con l'applicazione |
| `modules/sviluppo/SviluppoWindow` | La finestra: solo i due sottomoduli, si apre su DESTINATARI MAIL |

#### Scelte da non rompere

- **La finestra va e viene, le viste no.** `DestinatariMailView` e `DatabaseView` stanno in
  `MainWindow._visteSviluppo` e vivono quanto l'applicazione, come prima. Legarle alla finestra avrebbe fatto
  perdere in silenzio le modifiche non salvate alla X (la lezione di §6.1-vicies-octies). `SviluppoWindow.OnClosed`
  stacca la vista a video: un elemento WPF può stare in una finestra sola.
- **Nessun `Owner`** su `SviluppoWindow` (resterebbe sempre sopra la principale e si ridurrebbe a icona con
  lei). La chiusura insieme all'applicazione è in `MainWindow.OnClosed`: prima la finestra, poi le viste.
- **Nascondere la principale nell'area di notifica non chiude SVILUPPO**, e chiudere SVILUPPO con la principale
  nascosta non chiude l'applicazione (`ShutdownMode.OnMainWindowClose`, invariato).
- **Nessuna modifica alla sincronizzazione**: stesso processo, stesso thread UI, stesso `EventBus`.
- ⚠️ **La password non è una misura di sicurezza**: è in chiaro nel repository e nell'eseguibile, e i file che
  quelle schermate modificano restano modificabili dalla cartella dati. Evita l'accesso accidentale.

I riferimenti a "aprire DESTINATARI MAIL" / "schermata DATABASE" nelle sezioni e nelle verifiche manuali
precedenti vanno letti come **SVILUPPO → password → DESTINATARI MAIL / DATABASE**.

#### Verifica

`dotnet test` → **820/820** (796 → 820, +24). Prova sull'app reale, con una copia isolata (mutex, cartella dati e
LOG & DUMP propri) pilotata via UI Automation: campo mascherato e con il focus, password errata con Invio (dialog
aperto, errore, campo svuotato), Annulla, Esc, Conferma, Invio; finestra unica, ripristinata da icona; X che chiude
solo lei; modifica non salvata ritrovata alla riapertura; `destinatari.json` salvato e modificato da fuori (~430 ms);
riga aggiunta in `flotte` subito visibile in CARTELLE; "Esci definitivamente" con SVILUPPO aperta e con il dialog
della password aperto → processo terminato con codice 0, nessun `-wal`/`-shm` rimasto, nessuna voce in `crash.log`.

⚠️ Non verificati: più monitor, scala DPI diversa dal 125%. (Il pacchetto single-file: §6.1-quinquagies-ter.)

### 6.1-quinquagies-ter Release di produzione 2.0.9: modulo SVILUPPO e ETR500 nel nome dei report

**Richiesta.** "Fai quello che devi fare e pubblica la versione": distribuire lo Sprint 46 (§6.1-quinquagies-bis) e
la modifica di "Riporta report" (EXCEL), che per la flotta E404P scrive **ETR500** nel nome del file
(`ExcelViewModel.ExecuteRiportaReport`; `MatchesTrain` riconosceva già entrambi i nomi). Commit `039bb36` (codice) e
`8157087` (`Update 2.0.9`).

**Procedura** come §6.1-quinquagies-semel: `<Version>` a **2.0.9**, `dotnet clean` + `dotnet test` → **820/820**,
commit, **poi** `dotnet publish` (`ProductVersion` `2.0.9+81570873…` = commit taggato), `.pdb` rimosso.
`PersonalAutomationTool.exe`, **85 324 507 byte**, sha256
`3522903cdc5a298ebf8118db7afeb59976ef42b702ad4f56a6621f959ffecda6`.

Provato il single-file **definitivo** (non un binario precedente), con nome diverso e con il **nome reale**: avvio,
tutti i moduli della barra, password errata e corretta, i due sottomoduli, X in background con SVILUPPO aperta,
"Esci definitivamente" con codice 0, eseguibile non sostituito. `crash.log` senza nuove voci, cartella dati identica
prima e dopo (impronte dei file).

> ⚠️ Per chi pilota la UI: lo splash di avvio (`UpdateSplashWindow`) ha **lo stesso titolo** di `MainWindow`, e con il
> nome reale resta a video durante il controllo aggiornamenti. Attendere la finestra che contiene `BtnHome`, non
> solo il titolo: il primo giro della prova è fallito per questo.

Poi `git push origin main`, tag `v2.0.9`, `gh release create` (riuscito al primo tentativo). Verificato dall'API
pubblica senza credenziali: `draft: false`, `prerelease: false`, restituita da `/releases/latest`, download anonimo
con impronta identica al file locale.

⚠️ Non verificati: PC senza runtime .NET, l'aggiornamento effettivo 2.0.8 → 2.0.9, "Riporta report" su un report
ETR500 reale. Vale ancora l'avvertenza di §6.1-quinquagies-semel: un PC con l'app sempre in background riceve la
2.0.9 solo dopo "Esci definitivamente" (o un riavvio) e una nuova apertura.

### 6.1-quinquagies-quater Sprint 47 — HOME: ZIP mirato, "LOG e DUMP in rete", cartella LOG & DUMP configurabile, barra che va a capo

> ⚠️⚠️ **Il repository `baz-baz-baz/iscot-autotool` è PUBBLICO.** Nessun host, IP, porta, utente o password va
> scritto nel codice, nei commenti, negli esempi, nei test o in questo file. Un primo prompt di questo sprint
> conteneva le credenziali reali di un server di produzione: è stato **abortito** dal committente, quei valori non
> sono stati scritti né usati e il server non è stato contattato. Prima del commit si è verificato, con uno script
> che stampa solo conteggi, che nessuno di quei valori compare in alcun file del repository.

#### 1. ZIP: solo le cartelle `SR<numero> LOG|DUMP …`

Il pulsante comprimeva **ogni** sottocartella della cartella madre, comprese cartelle estranee (nell'esempio del
committente `ETR1000-117` ed `ETR1000-817`). `modules/home/LogDumpZipArchiver.cs`:
- filtro sul **pattern** `^SR\d+\s+(LOG|DUMP)\b`, senza distinzione maiuscole/minuscole (non su nomi specifici);
- file letti con `FileShare.ReadWrite | Delete` (un log aperto da un altro programma non blocca l'archivio);
- stesso nome e percorso degli zip di prima; archivio scritto su `.tmp` e poi rinominato senza sovrascrivere;
- nessuna cartella valida → avviso "Nessuna cartella LOG o DUMP da archiviare…" e **nessun** archivio vuoto.

#### 2. "LOG e DUMP in rete" (cartella `modules/home/rete/`)

Invia gli `.zip` della cartella madre a un server configurato **solo in locale**, da una finestra stile FileZilla
(pulsante ⚙ accanto). Protocolli SFTP (predefinito), FTP, FTPS esplicito; tutti i campi nascono **vuoti**; porta
vuota = standard (22 / 21).

| File | Ruolo |
|---|---|
| `ConfigurazioneRete.cs` | Il record della configurazione, `Valida()`; `ToString()` non espone i segreti |
| `ConfigurazioneReteStore.cs` | `network_config.dat` in `AppPaths.DataFolder`, cifrato **per intero** con DPAPI (`CurrentUser` + entropia non segreta), scrittura atomica; "Cancella dati salvati" |
| `IClientCaricamento.cs` | L'interfaccia verso il server: **solo** connetti, elenca la directory iniziale, esiste, carica-se-nuovo, disconnetti |
| `SftpClientCaricamento.cs` | SSH.NET: `UploadFile(…, canOverride: false)` (flag `CREATE_NEW`), impronta SHA-256 della chiave dell'host |
| `FtpClientCaricamento.cs` | FluentFTP: **sempre** `FtpRemoteExists.Skip` — il default di `UploadStream` è Overwrite, che cancella il file remoto |
| `CaricamentoReteService.cs` | Sceglie i file (solo `.zip` del **primo livello** della cartella madre), controlla i nomi, invia, chiude sempre la sessione; `Ripulisci` toglie host/utente/password dai messaggi |
| `CaricamentoReteLog.cs` | `network_upload.log`, ruotato oltre 1 MB |
| `ApprovazioneIdentitaServer.cs` | Primo collegamento: l'utente approva l'impronta del server (chiave SSH o certificato FTPS), che viene salvata; se cambia, un avviso mostra le due impronte e si prosegue solo con un Sì esplicito |
| `ImpostazioniReteDialog` | La finestra, con "Testa connessione" |

**Invarianti.**
- Solo la **directory iniziale** del server: niente cambio di directory, eliminazione, rinomina o sovrascrittura.
  Un file già presente viene **saltato** e segnalato nel riepilogo. `SoloAggiuntaSorgentiTests` fallisce se nei
  sorgenti di `rete/` compare una chiamata distruttiva.
- Nessuno zip → avviso **senza** aprire alcuna connessione. Configurazione mancante → si apre la finestra.
- L'invio gira in background; la HOME mostra l'overlay di caricamento e poi un riepilogo.

Verificato: FTP reale (FluentFTP) contro un server FTP finto in memoria (`ServerFtpFinto`), che registra i comandi
ricevuti (`USER, PASS, FEAT, OPTS, SYST, PWD, SIZE, TYPE, EPSV, STOR, QUIT`: nessun `DELE`, `RNFR`, `CWD`). ⚠️ **SFTP
e FTPS solo con il client finto**: mai provati contro un server reale.

#### 3. Cartella LOG & DUMP configurabile

Riquadro in alto a sinistra della HOME (`CartellaLogDumpViewModel`): percorso base, "Sfoglia…", "Applica / Sposta"
(attivo solo con un percorso diverso da quello attuale), "Apri". La cartella si chiama **sempre** `LOG & DUMP`: si
sceglie solo dove sta.

| File | Ruolo |
|---|---|
| `core/LogDumpPathManager.cs` | **Unica fonte** del percorso. `GetLogDumpDirectory()` ricrea la cartella se manca; `CartellaLogDump` restituisce il percorso **senza** toccare il disco; `log_dump_path.json` in `AppPaths.DataFolder` (assente = Desktop, con il fallback di `AppConfig.RisolviDesktop`) |
| `core/MigrazioneCartellaLogDump.cs` | Lo spostamento: validazione, copia verificata, eliminazione protetta |
| `core/Eventi/EventiApplicazione.cs` | Nuovo evento `CartellaLogDumpCambiata(Vecchia, Nuova)` |
| `core/RenamerLog.cs` | `RimappaRadice`: lo storico delle rinomine segue la cartella, così "Annulla ultima rinomina" funziona dopo lo spostamento |

`AppConfig.LogAndDumpFolder` ora delega a `GetLogDumpDirectory()`. `CrashReporter` e `PathHealthCheckService` usano
invece `CartellaLogDump`: non devono **creare** cartelle.

**Ordine dello spostamento** (`MigrazioneCartellaLogDump.Esegui`): valida → ferma `AppWatcher` → copia → salva il nuovo
percorso (se fallisce, la copia viene annullata) → rimappa lo storico → elimina la vecchia cartella → riavvia il
watcher sulla nuova → pubblica `CartellaLogDumpCambiata` e `LogDumpModificato`. HOME, EXCEL (riallinea **solo** il
percorso del file aperto, senza perdere i campi) e il riquadro si aggiornano senza riavvio. Durante lo spostamento la
finestra principale è disattivata.

**Scelte da non rompere.**
- **Copia verificata**: ogni file va su `.iscot-copia-<guid>.tmp`, si confronta lo SHA-256, poi `File.Move` senza
  sovrascrittura. Dopo un'interruzione la ripresa accetta i file già presenti **e identici**, rimuove i temporanei
  rimasti e segnala come conflitto solo i file diversi.
- **File aperti**: un file aperto in scrittura (Excel) **ferma** lo spostamento prima di copiare; un file aperto in
  sola lettura (un visualizzatore) viene copiato e segnalato.
- ⚠️ **I collegamenti si riconoscono con `FileSystemInfo.LinkTarget`, non con l'attributo `ReparsePoint`.** I
  segnaposto cloud di OneDrive sono reparse point: in PowerShell 296 voci su 300 del Desktop aziendale hanno
  l'attributo, in un processo .NET 10 nessuna. Usare l'attributo bloccherebbe lo spostamento di ogni cartella su
  OneDrive. Una giunzione reale (`mklink /J`) è rifiutata e coperta da un test.
- **Eliminazione della vecchia cartella** solo se si chiama **esattamente** `LOG & DUMP`, non è una radice di
  disco e non si sovrappone alla nuova; solo i file copiati e non modificati nel frattempo, con nuovi tentativi.
  Ciò che resta viene elencato all'utente.
- `GetLogDumpDirectory()` tiene in cache l'esito per 2 s **anche se fallito**: un percorso di rete irraggiungibile
  non deve bloccare ogni lettura. I controlli del riquadro girano in background.

⚠️ La migrazione **non** è mai stata eseguita sui dati reali del committente: `Desktop\LOG & DUMP` intatta,
`log_dump_path.json` reale assente.

#### 4. Barra dei pulsanti della HOME che si tagliava

Sotto "Manutenzioni in sospeso" la barra era una riga rigida: già a 900 px l'ultimo pulsante usciva di 16 px. Ora è
un `WrapPanel` con quattro gruppi che non si spezzano (Cambio ticket + caselle; Aggiorna ticket/Data; Zip, LOG e DUMP
in rete, ⚙; Elimina, Annulla ultima rinomina). Con spazio sufficiente resta su una riga, identica a prima. Il
riquadro LOG & DUMP (480 px) si restringe sulle finestre strette grazie a `core/Converters/LarghezzaDisponibileConverter`
(in WPF `MaxWidth` prevale su `Width`).

#### Test

**986** (erano 820). Novità utili per chi scrive test:
- `AmbienteWpfTest.Esegui(...)`: thread STA condiviso con una `Application` e i dizionari MaterialDesign. WPF ammette
  **una sola** `Application` per processo: i test che caricano viste devono passare da qui.
- La collezione `"Stato globale LOG & DUMP"` (`DisableParallelization = true`) raccoglie i test che toccano
  `LogDumpPathManager.Corrente`, `AppWatcher` ed `EventBus.Predefinito`.
- `SpostamentoLogDumpIntegrazioneTests`: integrazione reale (watcher, bus, `HomeViewModel`) dello spostamento.
- `HomeViewLayoutTests`: la HOME misurata a 1300, 900, 700, 560 e 440 px; nessun pulsante o riquadro oltre il bordo.
- Test per mutazione: senza il riavvio del watcher il test d'integrazione fallisce; con la vecchia barra rigida
  fallisce il test di layout.

⚠️ Non verificati: invio verso un server SFTP/FTPS reale, spostamento verso un percorso di rete reale. La HOME è stata
poi provata anche nel programma vero, sul pacchetto della 2.0.10 (§6.1-quinquagies-quinquies).

### 6.1-quinquagies-quinquies Release di produzione 2.0.10: HOME (ZIP, invio in rete, cartella LOG & DUMP, barra)

**Richiesta.** "Fai il commit di tutte le modifiche e pubblica la nuova versione": distribuire lo Sprint 47
(§6.1-quinquagies-quater). Commit `4447978` (codice e questo file) e `a064641` (`Update 2.0.10`).

**Prima del commit**, visto che il repository è pubblico: uno script ha estratto dal prompt abortito i valori di IP,
utente e password e li ha cercati in tutti i file tracciati e non ignorati, stampando solo conteggi e mai i valori:
**nessuna corrispondenza**. Nessun indirizzo IP nelle modifiche.

**Procedura** come §6.1-quinquagies-semel: `<Version>` a **2.0.10** (`Version.TryParse` confronta per numero: 2.0.10 >
2.0.9), `dotnet clean` + `dotnet test` → **986/986**, commit, **poi** `dotnet publish` (`ProductVersion`
`2.0.10+a064641b…` = commit taggato), `.pdb` rimosso. `PersonalAutomationTool.exe`, **94 507 036 byte** (+9 MB per
SSH.NET e FluentFTP), sha256 `990ce7bee10d52136329d02cf96765acb961022933019c12c43da8e9ce31bb6e`.

Provato il single-file **definitivo**, pilotato con UI Automation e messaggi Win32:
- **Nome diverso** e **nome reale** (controllo aggiornamenti attivo): finestra principale in 1,6–3,8 s; nella HOME ci
  sono tutti i pulsanti nuovi; "Applica / Sposta" è disattivato senza un percorso nuovo.
- **Barra**: a finestra massimizzata (2578 px fisici) su una riga, con la tabella sotto ben visibile; a 1000 px su due
  righe; a 760 px su due, a 700 px su tre. In nessun caso un pulsante esce dal bordo destro.
- **Uscita** con "Esci definitivamente" (menu dell'icona aperto con `WM_APP+1`/`WM_CONTEXTMENU`, poi `WM_CHAR 'e'`):
  codice 0, nessun processo rimasto, eseguibile non sostituito.
- Cartella dati e `Desktop\LOG & DUMP` **identiche** prima e dopo (impronte di tutti i file), nessun `crash.log`.

> ⚠️ Per chi scrive script di prova in PowerShell: passare `$null` a un parametro `string` di un metodo .NET lo
> trasforma in `""`. Per un `null` vero serve `[NullString]::Value`. Il primo giro non trovava la finestra
> dell'icona per questo.

> ⚠️ Con una finestra piccola in entrambe le direzioni (760 px fisici di altezza e 760 o meno di larghezza) la HOME non
> sta tutta in altezza: anche i riquadri in alto vanno a capo, e le ultime righe della barra finiscono sotto il bordo
> inferiore. A 1000 × 760 e a finestra massimizzata tutto è visibile. Non corretto in questa release.

Poi `git push origin main`, tag annotato `v2.0.10` su `a064641`, `gh release create --verify-tag` (riuscito al primo
tentativo). Verificato dall'API pubblica senza credenziali: `draft: false`, `prerelease: false`, restituita da
`/releases/latest`, asset con dimensione e digest identici al file locale, download anonimo con la stessa impronta.

⚠️ Non verificati: PC senza runtime .NET, l'aggiornamento effettivo 2.0.9 → 2.0.10, invio verso un server reale,
spostamento della cartella sui dati reali. Vale ancora l'avvertenza di §6.1-quinquagies-semel: un PC con l'app sempre
in background riceve la 2.0.10 solo dopo "Esci definitivamente" (o un riavvio) e una nuova apertura.

### 6.1-quinquagies-sexies Sprint 48 — Tabulato REALTIME IMC: sorveglianza e lettura (passi 1 e 2)

**Richiesta.** Primi due passi della lettura automatica dei tabulati treni: trovare `REALTIME IMC AV Milano.pdf`
nella cartella LOG & DUMP **dinamica** (§6.1-quinquagies-quater, punto 3) e leggerlo in tempo reale, con CPU a
riposo ~0%, mettendo i treni nello stato centrale e su un evento tipizzato. Il confronto con le VERIFICHE è il passo
successivo: qui resta solo l'aggancio (fatto poi nello Sprint 49, §6.1-quinquagies-octies).

> ⚠️ Il PDF reale è un documento aziendale e il repository è pubblico: **non** va nel repository, e nemmeno i suoi
> valori (numeri di servizio, materiali, note). I test usano PDF generati con la stessa impaginazione e valori
> inventati. Prima di chiudere, uno script ha confrontato tutti i codici del file reale con i file nuovi e
> modificati: le poche coincidenze (esempi nei commenti, dati di teoria) sono state sostituite.

#### Struttura del PDF (esportazione di un foglio Excel)

Una pagina orizzontale (841,68 × 595,2 pt). A sinistra lo **schema dei binari** (codici di treno senza la flotta,
etichette ruotate): **non** viene letto. Al centro **due tabelle affiancate**, con intestazioni su una o due righe
alla stessa altezza e una griglia di linee verticali:

| Tabella | Colonne | Stato |
|---|---|---|
| Ingressi | SERV, ETR, IN PREV, IN REAL, VIS, BIN, NOTE | `IN REAL` scritto → `Arrivato`, altrimenti `InArrivo` |
| Uscite | SERV, ETR, PDM, OUT, OUT REAL, C.LE, BIN, PER, NOTE | `OUT REAL` scritto → `Uscito`, altrimenti `InUscita` |

Dentro le tabelle: fasce a tutta larghezza (`TAGLI DA SERVIZIO` negli ingressi, `ULTERIORI USCITE` nelle uscite)
che aprono una sezione; righe segnaposto di soli trattini (saltate); righe informative a celle unite, che diventano
**annotazioni** (testo letto sull'intera riga, parti separate da " · "). Orari come `08:42`, `08.58`, `4:10`;
materiali come `700-0NN`, normalizzati in `MaterialeRotabile("700", NN)` con `Nome` = `ETR700 NN`: `Flotta` è la stessa
chiave del modulo VERIFICHE, `Nome` è come le cartelle madri di LOG & DUMP chiamano il treno.

**I colori dicono ciò che il testo non dice.** Ogni riga ha uno sfondo (rettangolo pieno disegnato prima del testo),
riportato tale e quale in `RigaTabulatoRealtimeImc.Sfondo`; il testo non nero di una cella in `TestoColorato` (alcuni
orari PDM sono in **rosso**).

**La flotta dal colore — convenzione confermata dall'utente** (`FlottaTabulato`, `RigaTabulatoRealtimeImc.FlottaIndicata`):

| Sfondo | Flotta | `Chiave()` (VERIFICHE) | `Nome()` (`flotte.tipo`) |
|---|---|---|---|
| bianco / nessuno | `Etr500` | "500" | ETR500 |
| verde `#CCFF99` | `Etr700` | "700" | ETR700 |
| blu `#9BC2E6` | `Etr1000` | "1000" | ETR1000 |
| rosso `#FF9999` | `Etr1000IF` | "1000" | ETR1000 I-F |

Serve a due cose che il testo non dà: distinguere l'**ETR1000 I-F** (il codice `1000-NNN` è lo stesso) e dare la
flotta prevista alle righe **senza materiale**. Regole:
- **Colori esatti**, nessuna somiglianza: un verde diverso, il grigio, l'arancio → `null`. Meglio nessuna flotta che
  una sbagliata.
- **Vale il testo**: se il colore contraddice il materiale scritto (riga lasciata bianca con un `700-…`) → `null`.
  Quindi `FlottaIndicata` non contraddice mai `Materiale`; la chiave per VERIFICHE resta
  `Materiale?.Flotta ?? FlottaIndicata?.Chiave()`.
- **Il bianco vale ETR500 solo se nella pagina c'è almeno un riempimento** (le intestazioni sono grigie): un PDF
  stampato senza sfondi renderebbe "bianche" tutte le righe.

**Il grigio `#D9D9D9` è la riga conclusa — confermato dall'utente** (`RigaTabulatoRealtimeImc.Conclusa`): il treno è
entrato in cantiere, **ha girato il servizio** o è già uscito; il foglio non dice quale dei tre. Testo non in
grassetto; il grigio **copre** il colore della flotta (resta quella del materiale). Per questo `Stato` (solo dagli
orari) e `Conclusa` sono due cose diverse: una riga grigia può avere l'orario reale vuoto (servizio girato, orario non
scritto, `↔` nel binario) e restare `InArrivo`/`InUscita`. `Conclusa` = grigia **oppure** con l'orario reale scritto
(una riga non ancora ingrigita); `false` per le altre; `null` solo se dal PDF gli sfondi non si leggono e manca
l'orario reale. **Per il confronto con le VERIFICHE, "ancora atteso" è `Conclusa == false`, non lo `Stato`.**

Sul secondo file reale: ogni riga non grigia ha la flotta che il suo materiale conferma, nessuna contraddizione, la
riga rossa è un ETR1000 I-F; ogni riga con l'orario reale è grigia, e alcune righe grigie senza orario reale
risultano concluse. **Ancora senza significato**: l'arancio `#F8CBAD` (una sola riga, senza materiale). Attenzione
anche agli orari dopo la mezzanotte (`00:30` in fondo agli ingressi): `TimeOnly` non ha la data.

#### File (`core/RealtimeImc/`)

| File | Ruolo |
|---|---|
| `TabulatoRealtimeImc.cs` | Modello: `TabulatoRealtimeImc` (nome file, impronta, data del file, `LettoAlle`, righe, annotazioni; `Ingressi`, `Uscite`, `Materiali`, `RighePer`), `RigaTabulatoRealtimeImc` (campi tipizzati + `Celle` grezze, `Sfondo`, `FlottaIndicata`, `Conclusa`, `TestoColorato`), `MaterialeRotabile`, `FlottaTabulato` (+ `Chiave()`, `Nome()`), `SezioneTabulato`, `StatoMovimento` |
| `ParserTabulatoRealtimeImc.cs` | PdfPig: lettere con la linea di base, linee verticali della griglia, ricostruzione per coordinate. `TabulatoNonRiconosciutoException` se mancano le intestazioni |
| `MonitorRealtimeImc.cs` | Il watcher, il debounce, la lettura con riprove, l'impronta, lo stato e l'evento |
| `StatoRealtimeImc.cs` | Lo stato centrale: `StatoRealtimeImc.Predefinito.Ultimo` |
| `RegistroLettureRealtimeImc.cs` | Una riga per lettura in `LOG & DUMP\REALTIME IMC AV Milano - letture.log` (ruotato oltre 256 KB in `… - letture.old.log`) |

Più: evento `TabulatoRealtimeImcAggiornato(Tabulato)` in `EventiApplicazione.cs`; avvio in `App` (in background, dopo
i monitor di database e configurazione) e arresto in `OnExit`; sospensione e ripresa nelle operazioni predefinite di
`MigrazioneCartellaLogDump`. Nuovo pacchetto **PdfPig 0.1.16** (PDFsharp scrive PDF ma non ne estrae il testo).

#### Aggancio alla cartella LOG & DUMP dinamica

- La cartella **non** è mai scritta nel codice: a ogni avvio o ripresa il monitor chiede
  `LogDumpPathManager.Corrente.GetLogDumpDirectory()`. Il nome del file è fisso e confrontato senza distinzione
  maiuscole/minuscole.
- `CartellaLogDumpCambiata` → `Riprendi()`: chiude il watcher sulla vecchia cartella, lo apre sulla nuova e controlla
  **subito** se il file c'è già (senza aspettare eventi). Sulla stessa cartella non riapre nulla.
- Durante lo spostamento, `FermaSorveglianza` sospende il monitor insieme ad `AppWatcher` (un watcher aperto
  impedirebbe di eliminare la vecchia cartella) e `AvviaSorveglianza` lo riprende. L'impronta resta in memoria:
  il tabulato copiato nella nuova cartella **non** viene ripubblicato.

#### Lettura

- **Zero polling**: un `FileSystemWatcher` filtrato sul nome (Created, Changed, Renamed; il nome nuovo delle rinomine
  è ricontrollato). Nessun ciclo né timer periodico: l'unico timer è il debounce (600 ms), armato solo da un evento.
  `Error` del watcher (buffer esaurito, cartella sparita) → si riapre e si rilegge.
- Copia in memoria con `FileShare.ReadWrite | Delete` (`LetturaFileCondivisa`), fino a 5 tentativi a 300 ms con
  `Task.Delay` (nessun thread bloccato): file agganciato da chi lo scrive, assente fra due rinomine, PDF troncato.
- **SHA-256** dei byte: uguale all'ultimo letto → `Invariato`, nessun evento. Un PDF valido ma senza tabelle si
  rilegge una volta (potrebbe essere a metà scrittura); se i byte non cambiano, è segnalato **una volta** per contenuto
  (anomalia + riga nel registro) e resta valido l'ultimo tabulato buono.
- **Copia lenta ≠ errore** (esito `InScrittura`): se il file è cambiato fra un tentativo e l'altro (impronta, oppure
  dimensione e data quando è bloccato), allo scadere dei tentativi non si scrive nulla, né nel registro né nel log
  degli errori. Ogni modifica ha già riarmato il debounce, quindi la lettura riparte da sola a file fermo. Solo un file
  **fermo** e illeggibile diventa `Fallito`. Trovato collaudando il PDF reale: una copia a pezzi con pause di 1 s
  lasciava un "NON LETTO: PDF danneggiato" e un'anomalia, anche se il file poi arrivava intero.
- Il monitor **non** sposta né cancella mai il PDF. Le letture sono serializzate (semaforo). Fino allo Sprint 55 lo eliminava solo
  "Cancella Realtime" in VERIFICHE (Sprint 50, §6.1-sexagies), rimosso nello Sprint 56 (§6.1-sexagies-octies).
- Il registro sta nella radice di LOG & DUMP e si scrive **solo in coda**: `AppWatcher` guarda nomi di file e cartelle,
  quindi HOME, CARTELLE ed EXCEL si ricaricano solo alla creazione e alla rotazione del registro, non a ogni lettura.
  HOME, PDF e CARTELLE elencano solo le cartelle della radice, EXCEL solo i "Report Interventi": né il PDF né il
  registro compaiono nelle viste; e quando il tabulato viene sostituito per rinomina, la HOME si ricarica
  mantenendo selezione ed espansioni.
- **Il registro è scritto per chi lo apre**, in UTF-8 con BOM (il Blocco note dei Windows meno recenti mostrerebbe
  "Â·" al posto di "·"). Lettura: `… · REALTIME IMC AV Milano.pdf del 02/12 08:15:00 · 12 ingressi (5 arrivati),
  10 uscite (4 usciti) · 18 treni · impronta 3F2A9C01B7D4` (valori inventati). Errore: `… · NON LETTO: <motivo in
  parole semplici>. Resta valido il tabulato letto il 02/12 alle 08:15:02.` I motivi (`RegistroLettureRealtimeImc.Motivo`):
  file bloccato da un altro programma, accesso negato, PDF danneggiato o incompleto, file sparito, altro documento o
  impaginazione cambiata. Mai il messaggio tecnico (quello di PdfPig è in inglese): va nel log degli errori.

#### Aggancio per le VERIFICHE (passo successivo)

`EventBus.Predefinito.Sottoscrivi<TabulatoRealtimeImcAggiornato>(…, Consegna.ThreadUi)` per reagire a ogni nuova
versione, `StatoRealtimeImc.Predefinito.Ultimo` per leggere l'ultima all'apertura di una vista; per treno,
`tabulato.RighePer(new MaterialeRotabile("700", NN))`. La flotta di una riga: `Materiale?.Flotta ??
FlottaIndicata?.Chiave()`; un ETR1000 I-F ha `FlottaIndicata == FlottaTabulato.Etr1000IF` (per VERIFICHE resta "1000").
Un treno ancora atteso: `Conclusa == false` (non `Stato`: un servizio girato resta `InArrivo` ma è grigio).

#### Scelte da non rompere

- **Una tabella finisce al SERV successivo sulla stessa riga delle intestazioni**, non al SERV successivo della
  pagina: un "serv." in una nota ha la stessa chiave e taglierebbe via la colonna NOTE (test per mutazione).
- **Le parole delle intestazioni si spezzano anche sui bordi della griglia**: con un corpo appena più grande
  "PREV" e "REAL" si toccano, diventano una parola sola e l'intera tabella degli ingressi sparisce. Solo per le
  intestazioni: il testo delle celle unite attraversa i bordi di proposito.
- Confini delle colonne dalle **linee della griglia** (le note sono allineate a sinistra: il punto medio fra le
  intestazioni ne taglierebbe le prime lettere); senza griglia, punti medi.
- Il monitor non scrive nulla nella cartella mentre è sospeso; una lettura interrotta dalla sospensione non memorizza
  l'impronta, così alla ripresa il file si rilegge da capo.

#### Test

**1066** (erano 986). `TabulatoPdfFinto` genera con PDFsharp un tabulato con le coordinate, la griglia e i corpi del
file reale (intestazioni 4,8 pt, dati 4,5 pt), sfondi e testo colorato, e valori inventati. Parser: campi, stati,
fasce, annotazioni a celle unite, testo fuori dalle tabelle, note a sinistra, fallback senza griglia, intestazioni a
contatto, "SERV" nei dati, colori, flotta dal colore (i quattro colori, riga senza materiale, grigio/arancio/verde
simile → nessuna flotta, colore che contraddice il materiale, PDF senza sfondi), riga grigia conclusa anche senza
orario reale, PDF di altro formato, PDF troncato,
teorie su materiali e orari. Monitor, con watcher
reali su cartelle temporanee: file presente all'avvio, creato dopo, riscritto identico, raffica di scritture (un solo
evento), maiuscole diverse, file estranei e sottocartelle ignorati, sostituzione per rinomina, file agganciato in
esclusiva (riprovato, oppure `Fallito` con il motivo nel registro), aperto in un visualizzatore, PDF a metà scrittura,
copia lenta oltre i tentativi (nessun errore), PDF troncato e fermo (segnalato), formato sbagliato, cambio di cartella,
sospensione, cartella non disponibile, `Dispose`. Registro: formato, singolari, motivi (anche con un vero errore di
condivisione di Windows), BOM solo alla creazione, rotazione, scrittura con il file aperto in un editor. Integrazione
con lo spostamento reale di LOG & DUMP (`MonitorRealtimeImcMigrazioneTests`, collezione "Stato globale LOG & DUMP").

**Collaudo sul PDF reale** (un secondo tabulato, con un test temporaneo poi cancellato e una cartella di prova, mai la
LOG & DUMP reale): tutte le righe, l'annotazione e i colori confrontati con il rendering della pagina; lettura in
55–60 ms (27 ms nel pacchetto single-file con ReadyToRun, provato con una console pubblicata con le stesse opzioni);
monitor con i tempi di produzione: avvio con il file presente → letto in ~0,5 s; riscritto identico → nulla;
sostituito per rinomina → letto in ~0,7 s; copia a pezzi con pause di 1 s → un solo evento a file completo, registro
pulito; aperto in un visualizzatore → letto. **CPU a riposo misurata**: 16 ms di CPU in 10 s su 12 core (0,01%, il
rumore dell'host dei test), contro lo 0,4% del riferimento senza monitor.

> ⚠️ PDFsharp nei test: `GlobalFontSettings.UseWindowsFontsUnderWindows = true` va **assegnato** sempre. Leggerlo e
> assegnarlo solo se `false` lascia la risoluzione dei font spenta ("No appropriate font found for family name
> 'Arial'").

✅ Verificato dopo la release: il programma vero **con il tabulato nella cartella LOG & DUMP reale**. La 2.0.11 avviata
dall'utente l'ha letto all'avvio e ha scritto la sua riga in `REALTIME IMC AV Milano - letture.log`, con i conteggi
uguali a quelli del parser sullo stesso file (§6.1-quinquagies-octies).

⚠️ Non verificati: da dove arriva il file in produzione (salvataggio da Outlook, copia, sincronizzazione). Un file salvato con un altro nome (es.
`REALTIME IMC AV Milano (1).pdf`, come fanno i browser quando il nome esiste già) **non** viene letto, per specifica:
nome fisso.

### 6.1-quinquagies-septies Release di produzione 2.0.11: tabulato REALTIME IMC

**Richiesta.** "commit e pubblica": distribuire lo Sprint 48 (§6.1-quinquagies-sexies). Commit `25b415b` (codice, test
e questo file) e `8cfe911` (`Update 2.0.11`, solo `<Version>`).

**Prima del commit**, repository pubblico: nei file del commit nessun indirizzo IP, credenziale, percorso locale;
nessuno degli 85 numeri di servizio e codici materiale del tabulato reale (cercati anche nella forma senza zeri, es.
`1000-NN`), né la sua impronta, né il PDF. Esclusi dal commit, come sempre, l'eseguibile della 2.0.10 nella radice e
`train_software.db-shm`/`-wal`.

**Procedura** come §6.1-quinquagies-quinquies: `<Version>` a **2.0.11**, `dotnet clean` + `dotnet test` →
**1066/1066**, commit, **poi** `dotnet publish` (`ProductVersion` `2.0.11+8cfe911…` = commit taggato), `.pdb` rimosso.
`PersonalAutomationTool.exe`, **98 699 130 byte** (+4,2 MB per PdfPig), sha256
`128f2ad1c13ae899254f014baeabb6b7f9effff58c4036d3e015e26b192e79e1`.

**Prova del pacchetto definitivo** (copia con un altro nome, quindi senza controllo aggiornamenti; chiusa con
`Stop-Process` dopo la misura), con il confronto con la 2.0.10 rilasciata nelle stesse condizioni:

| | 2.0.10 | 2.0.11 |
|---|---|---|
| Finestra principale | 3,9 s | 1,4–4,1 s |
| CPU in 20 s, finestra aperta, 30 s dopo l'avvio | 422 ms | 266 ms |
| Memoria | 191 MB | 186–202 MB |

Nessuna regressione: i 16 ms di §6.1-quinquagies-semel erano con l'app **nascosta**, qui la finestra è visibile.
`crash.log` invariato; `Desktop\LOG & DUMP` (senza il tabulato) e la cartella dati **identiche** prima e dopo
(impronte di tutti i file). Nessun processo rimasto.

> La prima prova dell'eseguibile è stata bloccata dal controllo dei permessi (avvio e chiusura forzata di un programma
> sul PC dell'utente): fermata la release prima del push, eseguita dopo il consenso esplicito dell'utente.

Poi `git push origin main`, tag annotato `v2.0.11` su `8cfe911`, `gh release create --verify-tag` (riuscito al primo
tentativo). Verificato dall'API pubblica senza credenziali: `draft: false`, `prerelease: false`, restituita da
`/releases/latest`, asset con dimensione e digest identici al file locale, download anonimo con la stessa impronta.

✅ Verificati dopo, sul PC dell'utente (senza toccare nulla, solo date e impronte):

- **L'aggiornamento effettivo 2.0.10 → 2.0.11.** L'eseguibile 2.0.10 nella radice del repository, aperto dall'utente, si
  è aggiornato da solo. In ordine:
  - è stata creata la cartella `%LOCALAPPDATA%\PersonalAutomationTool\updates`;
  - due secondi dopo, il file è stato sovrascritto sul posto (la data di creazione è ancora quella della 2.0.10);
  - un secondo dopo è partita la nuova istanza, e lo script ha cancellato i file temporanei.

  Il file ora ha `ProductVersion` `2.0.11+8cfe911…` e la stessa sha256 dell'asset pubblicato.
- **Il tabulato letto da quella istanza nella LOG & DUMP reale** (§6.1-quinquagies-sexies).

⚠️ Non verificati: PC senza runtime .NET. Vale ancora l'avvertenza di §6.1-quinquagies-semel: un PC con l'app sempre
in background riceve la 2.0.11 solo dopo "Esci definitivamente" (o un riavvio) e una nuova apertura.

### 6.1-quinquagies-octies Sprint 49 — Confronto tabulato REALTIME IMC ↔ VERIFICHE: colonna TABULATO e notifica all'ingresso ⭐⭐

**Richiesta.** "Passiamo al confronto con le VERIFICHE", cioè il passo 3 del tabulato (§6.1-quinquagies-sexies).
L'utente ha scelto fra le opzioni proposte:

- **una colonna in VERIFICHE**: per ogni verifica, dove si trova oggi il suo treno secondo il tabulato; nel riassunto
  in evidenza i treni in cantiere o in arrivo;
- **una notifica di Windows all'ingresso** di un treno con verifiche aperte (orario reale scritto o riga diventata
  grigia), una volta per ingresso.

#### File

| File | Ruolo |
|---|---|
| `core/RealtimeImc/PresenzaTreno.cs` (nuovo) | `StatoPresenza` e `PresenzaTreno`: lo stato di un treno dalle sue righe, con titolo, dettaglio e descrizione pronti da mostrare. Senza WPF. |
| `core/RealtimeImc/TabulatoRealtimeImc.cs` | `MaterialeRotabile.DaVerifica`; per le righe `NomeTreno`, `OrarioPrevisto`, `OrarioReale`. |
| `modules/verifiche/ConfrontoTabulatoVerifiche.cs` (nuovo) | Il confronto, senza stato: presenza di ogni verifica, ingressi da segnalare, riga del tabulato. Gli eventi `TreniConVerificheEntrati` e `IngressoTrenoConVerifiche`. |
| `modules/verifiche/VerificheModel.cs` | `PresenzaTabulato`. |
| `modules/verifiche/VerificheViewModel.cs` | Riceve i tabulati, aggiorna la colonna, pubblica gli ingressi; `TrenoDaLoco`. |
| `modules/verifiche/VerificheView.xaml` | Colonna TABULATO nelle tre tabelle, etichetta nel riassunto, riga del tabulato. |
| `main/App.xaml.cs` | Notifica di sistema per `TreniConVerificheEntrati`: il clic apre VERIFICHE. |

#### Quale treno è quello della verifica

`MaterialeRotabile.DaVerifica(flotta, treno)` prende la flotta dalla tabella della verifica ("500", "700", "1000") e il
treno dalla colonna TRENO.

- **Accettati:**
  - il numero da solo ("13", " 013 ");
  - con la serie ("ETR700 13", "ETR 700 13");
  - come nel tabulato ("700-013", "ETR1000-84").
- **`null`, cioè cella "treno non riconosciuto":**
  - testi che non sono un numero (treni speciali con lettere, "ETR1000" non risolto, testo vuoto);
  - lo zero;
  - una serie diversa dalla flotta della tabella.

  Mai un confronto indovinato.
- **ETR1000 e ETR1000 I-F** hanno la stessa chiave "1000", perché il tabulato li distingue solo per colore. Il nome
  "ETR1000 I-F" compare quando il colore della riga lo dice.

**Loco doppie.** Per la flotta 1000 il numero del treno viene da `flotte` tramite la loco (`BuildModel`).
- **Problema:** nei fogli reali la colonna LOCO può nominare le due motrici dello stesso treno ("1NN/8NN", "1NN-8NN"),
  che nel database sono due righe. Così la ricerca della loco intera falliva e la verifica restava "ETR1000", non
  confrontabile.
- **Fix:** `TrenoDaLoco` prova prima la loco intera, poi le parti (separatori `/`, `-`, `,`, spazio). Il risultato vale
  solo se **tutte** le parti portano allo **stesso** treno.
- **Effetto visibile anche fuori dal confronto:** nella colonna TRENO compare il numero invece di "ETR1000".

#### Gli stati

Le righe del treno (ingressi, tagli da servizio, uscite, ulteriori uscite) si ordinano per orario **nella giornata del
tabulato**. In fondo al foglio ci sono gli ingressi dopo la mezzanotte, quindi gli orari prima delle 03:00
(`OraInizioGiornata`) vengono dopo quelli della sera.

| Stato | Quando | Dettaglio |
|---|---|---|
| IN ARRIVO (blu) | la prima riga aperta è un ingresso | previsto HH:mm · BIN · uscito HH:mm (se è uscito prima) |
| IN CANTIERE (verde) | la prima riga aperta è un'uscita; oppure nessuna aperta e l'ultima chiusa con orario è un ingresso | entrato HH:mm · esce HH:mm · BIN |
| USCITO (grigio) | nessuna riga aperta e l'ultima chiusa con orario è un'uscita | alle HH:mm · per DEST |
| RIGA CHIUSA (marrone chiaro) | righe tutte grigie senza orario, o una grigia senza orario di tipo diverso dall'ultima con orario | senza orario |
| — | il treno non è nel tabulato | "non nel tabulato", testo grigio senza etichetta |
| — | `DaVerifica` restituisce `null` | "treno non riconosciuto", testo grigio senza etichetta |

- **Aperta** vuol dire `Conclusa != true`: il grigio chiude una riga anche senza orario reale (§6.1-quinquagies-sexies).
- **Perché esiste RIGA CHIUSA:** il grigio dice soltanto "fatto", non se il treno è entrato, ha girato il servizio o è
  uscito. Meglio dirlo che indovinare.
- **Il suggerimento della cella** (60 s) elenca tutte le righe del treno: tipo, servizio, previsto, entrato o uscito (o
  "chiusa senza orario"), PDM, BIN, VIS, destinazione, note.

#### La notifica all'ingresso

`IngressiDaSegnalare(precedente, nuovo, verifiche)` restituisce le righe di ingresso **aperte nel tabulato precedente e
chiuse nel nuovo** (orario reale scritto o riga ingrigita), solo per treni con almeno una verifica non rimossa.

- **Solo passaggi visti.**
  - Il primo tabulato della sessione fa da riferimento e non notifica nulla. Così all'avvio, o con un tabulato di un
    altro giorno, non arriva una raffica per treni entrati ore prima.
  - Una riga già chiusa quando compare per la prima volta non conta.
- **Come si riconosce una riga fra due tabulati (`ChiaveIngresso`):** sezione, servizio e ingresso previsto, che non
  cambiano quando il treno entra; il materiale invece può essere scritto solo all'arrivo. Se manca il servizio si usa il
  materiale.
- **Una volta per ingresso.**
  - Ogni ingresso segnalato entra in un insieme della sessione, con la chiave `data del file|ChiaveIngresso`.
  - La data serve con l'app sempre aperta: il servizio si ripete ogni giorno con lo stesso numero e lo stesso orario,
    e l'ingresso di domani va segnalato di nuovo.
  - Prima ancora, lo stesso tabulato ricevuto due volte (stessa impronta) è ignorato.
- **Più treni nello stesso tabulato** danno una notifica sola: "N treni con verifiche entrati in cantiere", con una riga
  per treno.
- **Con un treno solo:**
  - titolo "ETR700 31 con verifiche è entrato in cantiere";
  - testo "ETR700 31 · entrato alle 10:41 · BIN FAP 2 · 2 verifiche aperte";
  - se la riga è stata ingrigita senza orario, "ingresso chiuso senza orario (entrato o servizio girato)".

  Titolo e testo sono troncati ai limiti di Windows (63/255).
- **Clic sulla notifica:** apre VERIFICHE, come le notifiche delle variazioni (§6.1-quadragies-novies); in più lampeggia
  il pulsante nella barra.

#### Interfaccia

- **Colonna TABULATO**, prima di AZIONE nelle tre tabelle.
  - È vuota finché il tabulato non è letto, e per le righe rimosse.
  - Usa etichette piene, mai lo sfondo della riga, che resta alle evidenziazioni verde e rossa delle variazioni.
- **Riassunto dei treni:** accanto al numero, un'etichetta solo per IN CANTIERE e IN ARRIVO (gli stati su cui si può
  agire oggi), con il dettaglio come suggerimento.
- **Riga sopra il riassunto:** "Tabulato REALTIME IMC del dd/MM alle HH:mm (letto alle HH:mm)".
  - In arancio se il tabulato non è di oggi: "…: non è di oggi, gli stati potrebbero non essere aggiornati.".
  - Prima del primo tabulato spiega dove metterlo.
  - Si ricalcola a ogni tabulato e a ogni ritorno alla finestra: nessun timer.

#### Scelte da non rompere

- **Nel costruttore, prima la sottoscrizione e poi `StatoRealtimeImc.Ultimo`.** Così un tabulato pubblicato nel mezzo
  non va perso; lo stesso ricevuto due volte viene scartato per impronta.
- **La colonna si ricalcola nello stesso passaggio sul thread UI** in cui `ApplicaLetture` applica le righe nuove (anche
  un ETR1000 appena risolto dal database). Così una riga nuova non compare mai senza stato.
- **Il modulo fermato (`_fermato`)** ignora i tabulati.
- **VERIFICHE non legge il PDF:** usa il tabulato già analizzato dal monitor.
- **Il confronto non scrive nulla**, né nei file VERIFICHE né nella cartella LOG & DUMP.

#### Test

**1125** (erano 1066).

- **`PresenzaTrenoTests`:**
  - ogni stato;
  - l'ordine dopo la mezzanotte;
  - righe grigie senza orario, anche di tipo diverso dall'ultima con orario;
  - sfondi non leggibili;
  - nome I-F, descrizione, `NomeTreno`;
  - `DaVerifica`: forme accettate e rifiutate.
- **`ConfrontoTabulatoVerificheTests`:**
  - presenza per flotta (lo stesso numero in tre flotte), treno non riconosciuto, nessun tabulato;
  - ingressi: aperto→chiuso con orario e grigio; materiale scritto solo all'arrivo; già chiuso prima; riga già chiusa
    alla prima comparsa; uscita; treno senza verifiche;
  - stessa chiave per orario e grigio;
  - stesso servizio il giorno dopo, di nuovo segnalato;
  - I-F, limiti della notifica, riga del tabulato oggi e non di oggi.
- **`VerificheViewModelTests`:** `TrenoDaLoco` con un database finto (loco singola, coppia con `/` e `-`, spazi, treni
  diversi, parte sconosciuta).

Tutti i valori sono inventati e confrontati con quelli reali, sia del tabulato sia delle VERIFICHE.

**Mutazioni:**
- `OraInizioGiornata = 0` → 1 test rosso;
- senza il controllo "aperta prima" → 2 rossi;
- senza la data nella chiave → 1 rosso.

**Prova con i dati reali, solo in locale.** Un programma di prova fuori dal repository, con una **copia** della cartella
dati in una cartella temporanea e il tabulato del giorno letto in sola lettura; mai la cartella dati reale né la
LOG & DUMP. Ha disegnato `VerificheView` in un'immagine con il tabulato reale. Risultati:
- stati coerenti con il PDF;
- i treni ETR1000 risolti, compresa la riga con la loco doppia (prima restava "ETR1000");
- le verifiche con treno a lettere o vuoto mostrano "treno non riconosciuto".

Poi un ingresso simulato (tabulato modificato in memoria, pubblicato tre volte):
- **una** notifica;
- la colonna passata a IN CANTIERE;
- nessun `crash.log`.

⚠️ Non verificati:
- il clic fisico sulla nuova notifica nell'app vera;
- un ingresso vero, da un tabulato aggiornato in produzione;
- il cambio di giorno con l'app sempre aperta su tabulati veri (coperto solo con tabulati sintetici).

Le verifiche con TRENO a lettere (treni speciali) o vuoto non si confrontano. Se vanno associate in altro modo (es. dalla
loco), serve una regola dall'utente.

### 6.1-quinquagies-novies Release di produzione 2.0.12: confronto tabulato ↔ VERIFICHE

**Richiesta.** "Sì, pubblica": distribuire lo Sprint 49 (§6.1-quinquagies-octies). Due commit:
- `aaf5cb8`: codice, test e questo file;
- `09e4d6e` (`Update 2.0.12`): solo `<Version>`.

**Prima del commit**, repository pubblico. Controllo sulle righe aggiunte del commit, con un controllo positivo per
essere sicuri che la ricerca trovi davvero (un valore reale messo apposta in un file di prova viene trovato). Nessuna
corrispondenza per:
- i valori del tabulato reale, anche nella forma senza zeri;
- la sua impronta;
- i treni, le loco e i testi delle avarie delle VERIFICHE reali (le avarie confrontate in un programma di prova fuori dal
  repository, che stampava solo conteggi);
- indirizzi IP, credenziali, percorsi locali.

Il controllo ha trovato anche valori presi dalle VERIFICHE reali nei test e nei commenti, sostituiti prima del commit.
Esclusi dal commit, come sempre, l'eseguibile nella radice e `train_software.db-shm`/`-wal`.

**Procedura** come §6.1-quinquagies-quinquies:
- `<Version>` a **2.0.12**, poi `dotnet clean` + `dotnet test` → **1125/1125**;
- commit, **poi** `dotnet publish` (`ProductVersion` `2.0.12+09e4d6e…` = commit taggato), `.pdb` rimosso;
- `PersonalAutomationTool.exe`: **98 733 164 byte** (+34 KB), sha256
  `06fd035f9ec91c48af5146358c8dfc2d8fbbbb57e88b22385ea60153c136bdc7`.

**Prova del pacchetto definitivo**: copia con un altro nome (quindi senza controllo aggiornamenti), chiusa con
`Stop-Process` dopo la misura.

- **Due differenze rispetto alla 2.0.11:**
  - **L'app dell'utente non deve essere aperta.** Il mutex dell'istanza singola ha un nome fisso: con l'app aperta, la
    copia di prova porterebbe in primo piano la finestra dell'utente e si chiuderebbe, senza provare nulla. Controllato
    prima con `Get-Process`.
  - **Il tabulato ora è nella LOG & DUMP reale**, quindi la copia lo legge all'avvio e scrive una riga nel registro delle
    letture, come l'app a ogni avvio. Per questo è stato chiesto il consenso all'utente prima della prova.

| | 2.0.11 (senza il PDF) | 2.0.12 (con il PDF) |
|---|---|---|
| Finestra principale | 1,4–4,1 s | 4,1 s |
| CPU in 20 s, finestra aperta | 266 ms | 406 ms |
| Memoria | 186–202 MB | 216 MB |

**Lettura dei numeri:**
- La CPU è nella variabilità delle misure: la 2.0.10 nelle stesse condizioni faceva 422 ms, e il codice nuovo non ha
  timer, lavora solo su eventi.
- La memoria in più è il tabulato letto, che nella prova della 2.0.11 non c'era.

**Esito della prova:**
- `crash.log` invariato;
- LOG & DUMP identica a parte il registro, che ha **una** riga nuova: lettura riuscita, uguale alla precedente a parte
  l'ora; le righe precedenti sono invariate;
- cartella dati identica (impronte di tutti i file);
- nessun processo rimasto.

Poi `git push origin main`, tag annotato `v2.0.12` su `09e4d6e`, `gh release create --verify-tag`. Verificato dall'API
pubblica senza credenziali:
- `draft: false`, `prerelease: false`, restituita da `/releases/latest`;
- asset con dimensione e digest identici al file locale;
- download anonimo con la stessa impronta.

✅ Verificato dopo, sul PC dell'utente (solo date, impronte e finestre del processo): **l'aggiornamento effettivo
2.0.11 → 2.0.12**. L'utente ha riaperto l'app:
- l'eseguibile nella radice del repository è stato sostituito sul posto, e mezzo secondo dopo è partita la nuova istanza;
- la nuova istanza ha `ProductVersion` `2.0.12+09e4d6e…` e la stessa sha256 dell'asset;
- la cartella `updates` è vuota;
- il tabulato è stato letto: una riga nuova nel registro, lettura riuscita uguale alla precedente a parte l'ora;
- nessun `crash.log`, e il processo risponde.

⚠️ Non verificati:
- il clic fisico sulla nuova notifica;
- un ingresso vero da un tabulato aggiornato in produzione.

### 6.1-sexagies Sprint 50 — VERIFICHE: pulsante "Cancella Realtime"

> ⚠️ Pulsante rimosso nello Sprint 56 (§6.1-sexagies-octies): il Realtime non si cancella più dal programma.

**Richiesta.** Un pulsante "Cancella Realtime" in alto a sinistra in VERIFICHE che, dopo una conferma, elimini il PDF del
Realtime e "il relativo file .txt", azzeri lo stato del tabulato (impronta compresa, così lo stesso file rimesso nella
cartella viene riletto), aggiorni subito la vista e mostri un avviso di conferma.

**Il ".txt".** Il programma non crea nessun `.txt`: l'unico file di testo del Realtime è il registro delle letture
(§6.1-quinquagies-sexies). Quindi vengono eliminati, nella cartella LOG & DUMP attuale (da `LogDumpPathManager`, mai
scritta nel codice), confrontando i nomi senza maiuscole/minuscole:
1. `REALTIME IMC AV Milano.pdf`;
2. `REALTIME IMC AV Milano - letture.log` e la sua rotazione `… - letture.old.log`;
3. `REALTIME IMC AV Milano.txt`, se qualcuno ne ha salvato uno (il nome citato nella richiesta).

Nessun altro file: una copia come `REALTIME IMC AV Milano (1).pdf` resta. L'eliminazione è definitiva (non nel Cestino),
e la conferma lo dice.

#### File

| File | Ruolo |
|---|---|
| `core/RealtimeImc/CancellazioneRealtimeImc.cs` (nuovo) | Elimina i file, decide se togliere il tabulato, compone il messaggio. `EsitoCancellazioneRealtimeImc`, `FileRealtimeCancellato`, `EsitoFileCancellato`. |
| `core/RealtimeImc/MonitorRealtimeImc.cs` | `CancellaTabulatoAsync` (statico, per la vista) e `CancellaAsync` (sul monitor, con il semaforo delle letture). |
| `core/RealtimeImc/StatoRealtimeImc.cs` | `Svuota`. |
| `core/Eventi/EventiApplicazione.cs` | Evento `TabulatoRealtimeImcCancellato`. |
| `modules/verifiche/VerificheViewModel.cs` | `CancellaRealtimeCommand`, conferma, `TogliTabulato`, avviso `Avviso` che sparisce da solo. |
| `modules/verifiche/VerificheView.xaml` | Pulsante nella riga in cima (a sinistra della descrizione del tabulato, che resta centrata), avviso in fondo alla vista. |

#### Come funziona

- **Conferma:** `MessageBox` Sì/No con "No" predefinito, che elenca i file.
- **Mai sul thread UI:** `CancellaTabulatoAsync` gira su un thread del pool. Con il monitor attivo passa da lui:
  - attende il semaforo delle letture, quindi nessuno stream del parser è aperto sul PDF e il registro non viene scritto
    mentre lo si elimina;
  - durante lo spostamento di LOG & DUMP (monitor sospeso) rifiuta senza toccare nulla.
- **File bloccati:** `FileOperationRetry` riprova le violazioni di condivisione (3 tentativi, attese 200 e 400 ms), poi
  l'esito dice quale file e perché; nessuna eccezione. Un file in sola lettura viene reso scrivibile prima di eliminarlo.
  Un file già assente non è un errore.
- **Il PDF va per primo.** Se non si può eliminare (aperto in esclusiva da un visualizzatore), non si tocca nient'altro
  e il tabulato resta: corrisponde ancora al file. Se il PDF non c'è più (eliminato o già assente):
  - il monitor dimentica le impronte (`_ultimaImpronta`, `_ultimaImprontaNonRiconosciuta`);
  - `StatoRealtimeImc.Svuota()`;
  - evento `TabulatoRealtimeImcCancellato` → VERIFICHE svuota la colonna TABULATO e le etichette del riassunto, e la riga
    in cima torna a spiegare dove mettere il tabulato.
- **Esito:** se è andata bene, un avviso scuro in fondo alla vista per 4 s ("Realtime cancellato: PDF e registro delle
  letture eliminati."), con un solo `Task.Delay` mentre è visibile. Altrimenti una finestra con file e motivi.
- **Il tabulato successivo** riparte da riferimento, come il primo della sessione: nessun avviso di ingresso calcolato
  contro quello cancellato. Gli ingressi già segnalati restano ricordati.
- **CPU a riposo** invariata: nessun timer, nessun watcher in più.

#### Test

**1141** (erano 1125).
- **`CancellazioneRealtimeImcTests`** (cartelle temporanee, contenuti finti):
  - tutti i file eliminati, gli altri intatti;
  - maiuscole diverse;
  - file già assenti e cartella inesistente → nessun errore, tabulato tolto;
  - cartella non risolta → niente toccato;
  - PDF aperto in esclusiva → niente eliminato, tabulato resta, messaggio;
  - PDF aperto con condivisione della cancellazione → eliminato;
  - registro bloccato → esito parziale, tabulato tolto;
  - blocco rilasciato durante le riprove;
  - sola lettura.
- **`MonitorRealtimeImcTests`**: dopo la cancellazione lo **stesso** PDF rimesso nella cartella viene riletto; con il
  monitor sospeso nulla viene toccato.

**Mutazioni:**
- senza dimenticare le impronte → 2 rossi;
- senza fermarsi quando il PDF resta → 2 rossi;
- senza togliere la sola lettura → 1 rosso.

⚠️ Non verificati: l'aspetto del pulsante e dell'avviso nell'app vera, e la cancellazione sulla LOG & DUMP reale (mai
toccata durante lo sviluppo).

### 6.1-sexagies-semel Release di produzione 2.0.13: "Cancella Realtime"

**Richiesta.** "Pubblica la versione": distribuire lo Sprint 50 (§6.1-sexagies). Due commit:
- `49e77b0`: codice, test e §6.1-sexagies (già su `origin/main` prima della release);
- `05e73c6` (`Update 2.0.13`): solo `<Version>`.

**Prima del commit della funzione**, repository pubblico: nelle righe aggiunte nessuna corrispondenza con i valori del
tabulato reale (anche senza zeri), nessun indirizzo IP né percorso locale. I numeri rimasti sono date dei test e misure
dell'interfaccia. Esclusi come sempre l'eseguibile nella radice e `train_software.db-shm`/`-wal`.

**Procedura** come §6.1-quinquagies-quinquies:
- `<Version>` a **2.0.13**, poi `dotnet clean` + `dotnet test` → **1141/1141**;
- commit, **poi** `dotnet publish` (`ProductVersion` `2.0.13+05e73c6…` = commit taggato), `.pdb` rimosso;
- `PersonalAutomationTool.exe`: **98 759 221 byte** (+26 KB), sha256
  `aad1814a79a52d98281419f251347860701e8fe4c48224ffe65d5b3015e30b11`.

**Prova del pacchetto definitivo**, con il consenso dell'utente e l'app dell'utente chiusa (controllato prima con
`Get-Process`): copia con un altro nome, quindi senza controllo degli aggiornamenti, chiusa con `Stop-Process` dopo la misura.

| | 2.0.12 (con il PDF) | 2.0.13 (senza il PDF) |
|---|---|---|
| Finestra principale | 4,1 s | 3,9 s |
| CPU in 20 s, finestra aperta | 406 ms | 438 ms |
| Memoria | 216 MB | 187 MB |

- La CPU è nella variabilità già vista (2.0.10: 422 ms). Il codice nuovo lavora solo al clic del pulsante.
- La memoria più bassa è il tabulato che non c'era: nella radice di LOG & DUMP reale non c'erano più né il PDF né il
  registro (presenti la sera prima). La copia quindi non ha letto tabulati e non ha scritto il registro.
- **Esito:**
  - `crash.log` invariato;
  - LOG & DUMP identica (impronte);
  - nessun file della cartella dati modificato durante la prova (controllo per data di modifica: lo script si è fermato
    prima del confronto delle impronte, perché cercava il registro che non c'era);
  - nessun processo rimasto.

Poi `git push origin main`, tag annotato `v2.0.13` su `05e73c6`, `gh release create --verify-tag`. Verificato dall'API
pubblica senza credenziali:
- `draft: false`, `prerelease: false`, restituita da `/releases/latest`;
- asset con dimensione e digest identici al file locale;
- download anonimo con la stessa impronta.

⚠️ Non verificati:
- l'aggiornamento effettivo 2.0.12 → 2.0.13 sul PC dell'utente (avviene alla prossima apertura dell'app);
- il pulsante nell'app vera: aspetto, conferma, avviso, cancellazione sulla LOG & DUMP reale.

### 6.1-sexagies-bis Sprint 51 — Redesign dell'interfaccia (fase 1) e profilo utente ⭐⭐

**Richiesta.** Integrare nel programma il redesign del mockup `UI_Redesign_Preview.html` (radice del repository: solo
dimostrazione grafica autonoma, nessun legame con il codice). In più, in basso a sinistra, un profilo con "Nome" e
"Cognome" che precompili tutti i campi in cui si inserisce l'utente, ciascuno modificabile a mano (chi chiude gli
interventi di un collega).

**Fase 1 di più fasi.** Ogni fase lascia il programma compilabile e funzionante. Questa contiene:
- cornice nuova (barra laterale, intestazione, barra di stato);
- tema;
- profilo utente;
- IMPOSTAZIONI;
- HOME ridotta a "Interventi in corso".

Le viste interne dei moduli sono quelle di prima, ospitate nella cornice nuova.

Restano per le fasi successive:
- Panoramica (fatta in §6.1-sexagies-septies);
- Interventi master-detail (PDF, Email ed Excel uniti) — fatto in §6.1-septuagies-quater;
- anteprima dal vivo del Nuovo intervento — fatta in §6.1-septuagies-quater;
- restyle delle viste interne (fatto in §6.1-septuagies-ter, solo grafica);
- centro notifiche, palette Ctrl+K e tema scuro — fatti in §6.1-septuagies-quater;
- SVILUPPO dentro la finestra — fatto in §6.1-septuagies-quater.

#### File

| File | Ruolo |
|---|---|
| `core/Profilo/ProfiloUtente.cs` (nuovo) | `ProfiloUtente(Nome, Cognome)` con `NomeCompleto`, `Iniziali` e `Normalizzato()`, più la regola `Precompilazione.NuovoValore`. |
| `core/Profilo/ProfiloUtenteStore.cs` (nuovo) | `profilo_utente.json` nella cartella dati, scrittura atomica (`.tmp` + `File.Move`). |
| `core/Profilo/ProfiloUtenteCorrente.cs` (nuovo) | Profilo della sessione: `Imposta` salva e annuncia `ProfiloUtenteCambiato(Precedente, Nuovo)` sul bus. |
| `core/Stili/Tema.xaml` (nuovo) | Colori, caratteri e stili `Tema*`. |
| `core/Converters/LivelloStatoBrushConverter.cs` (nuovo) | `LivelloStato` → colore del pallino. |
| `main/ShellViewModel.cs` (nuovo) | Cornice: titolo e percorso, profilo e popup, badge della barra laterale, voci della barra di stato. |
| `main/MainWindow.xaml(.cs)` | Riscritti: barra laterale, intestazione, barra di stato, `Mostra<T>`, Ctrl+N. |
| `main/App.xaml` | Carica `Tema.xaml`. |
| `modules/impostazioni/ImpostazioniView.xaml(.cs)` (nuovi) | Pagina IMPOSTAZIONI. |
| `modules/home/HomeView.xaml`, `HomeViewModel.cs` | "Interventi in corso" e orologio `HH:mm`. |
| `modules/cartelle/CartelleView.xaml.cs` | Utente precompilato con il cognome. |
| `modules/verifiche/CognomeDialog.xaml.cs`, `VerificheViewModel.cs` | Cognome proposto in "Verifica eseguita". |
| `modules/passaggio_consegne/PassaggioConsegneViewModel.cs`, `PassaggioConsegneView.xaml` | NOME e COGNOME precompilati, pulsante "Usa il mio profilo". |

#### Profilo utente

- **File:** `profilo_utente.json` in `AppPaths.DataFolder`, chiavi `nome`, `cognome` e `cid`. Il CID è facoltativo ed è un testo (gli zeri iniziali contano). A
  Fiorenza compila il manutentore del foglio di lavoro (§6.1-octogies-quater), e il cognome va nelle cartelle di «Nuovo intervento» (§6.1-octogies-quinquies). A Milano non precompila nulla. I file scritti prima che ci fosse si leggono con il CID vuoto. Vale per tutti e due i siti, ognuno nel suo file.
  - Assente, rotto o con chiavi sbagliate → profilo vuoto. Il motivo va solo in `Debug.WriteLine`: non in `crash.log`,
    che i test scriverebbero.
  - Il reset a fabbrica lo toglie insieme al resto della cartella dati.
- **Resta "loggato" (richiesta esplicita):** il profilo si salva su disco al clic su Salva e si rilegge a ogni avvio.
  Chiudere il programma, spegnere il PC o installare un aggiornamento non lo toccano: `AutoUpdateService` ripulisce
  solo la propria cartella. Si perde solo cambiandolo dal riquadro, o con il reset a fabbrica.
- ⚠️ **"Utente" è SEMPRE il cognome (richiesta esplicita).** Ogni campo "Utente" legge `ProfiloUtente.Utente`, che
  restituisce `Cognome` e mai il nome completo. È lo stesso "Utente" del nome delle cartelle (§5.1). Il nome serve solo
  dove c'è un campo NOME (Passaggio consegne) e nel riquadro.
- **Il cognome è obbligatorio:** `ProfiloUtente.ErroreSalvataggio` rifiuta un profilo con il nome e senza il cognome
  ("Manca il cognome: è quello che il programma usa come «Utente»."). Tutto vuoto si può: vuol dire nessun profilo.
- **Dove precompila:**

  | Campo | Quando |
  |---|---|
  | NUOVO INTERVENTO › Utente (il **cognome**, §5.1) | creazione della vista, "Pulisci", cambio di profilo |
  | VERIFICHE › "Verifica eseguita" (`CognomeDialog`) | proposto a ogni apertura, già selezionato |
  | PASSAGGIO CONSEGNE › NOME e COGNOME di ogni rapportino | avvio, "Reset scheda" confermato, cambio di profilo, pulsante "Usa il mio profilo" |

- **Cambio di profilo** (`Precompilazione.NuovoValore`). Un campo si aggiorna solo se è vuoto o se contiene ancora il
  profilo precedente:
  - confronto ordinale;
  - spazi esterni ignorati.

  Quanto scritto a mano non viene mai sovrascritto.
- ⚠️ **Nessuna precompilazione dopo l'invio riuscito del Passaggio consegne.**
  - Perché: lo Sprint 38 (§6.1-quadragies-ter) svuota il rapportino apposta, dopo che un collega lo aveva reinviato con
    il nome del tecnico smontante. Precompilarlo lì riaprirebbe quel rischio.
  - Al suo posto: il pulsante "Usa il mio profilo: Nome Cognome" accanto a COGNOME, che compila il rapportino visibile.
    È nascosto se il profilo è vuoto.
- **Non toccato:** TECNICO del Report Excel. Resta abbinato in automatico dal nome della cartella.

#### Cornice (`MainWindow` + `ShellViewModel`)

- **Barra laterale (236).**
  - "Nuovo intervento" (Ctrl+N) apre il vecchio modulo CARTELLE. Non è una voce del gruppo: nessuna voce resta evidenziata.
  - Interventi (badge = cartelle in sospeso), con le sottovoci File e PDF, Email e Report Excel.
  - Verifiche: pallino verde e badge "N nuove". Il badge somma `TotaleAggiunte` delle variazioni da notificare arrivate
    mentre la pagina non è aperta, e si azzera entrando.
  - Passaggio consegne: pallino quando arrivano variazioni delle verifiche.
  - In fondo:
    - Impostazioni: pallino rosso se LOG & DUMP non è raggiungibile;
    - Sviluppo: password e finestra separata, come prima;
    - riquadro del profilo, con il popup di modifica (Invio salva, Esc annulla).
- **Intestazione:** percorso › titolo, poi orologio e data della HOME. `CurrentTime` ora è `HH:mm`, quindi cambia una
  volta al minuto.
- **Barra di stato:**
  - LOG & DUMP, Verifiche, Tabulato REALTIME e Rete, cliccabili, ciascuno col suo pallino;
  - "In background con la X";
  - versione.

  Nessun timer nuovo. Si aggiornano su:
  - eventi del bus;
  - cambio di minuto dell'orologio della HOME (turno, mezzanotte del tabulato);
  - `Activated` della finestra (rete).
- **Navigazione:** `Mostra<T>` usa `CacheViste` come prima e non fa nulla se la vista è già quella mostrata. Le voci
  ascoltano due eventi:
  - `Click`: cliccare la voce già attiva riporta a EMAIL da una sotto-vista aperta da `TrainViewHelper`, e lì `Checked`
    non arriva;
  - `Checked`: UI Automation seleziona senza `Click`. Senza questo evento la voce restava evidenziata sopra la pagina di
    prima.

  Col mouse arrivano entrambi, e il secondo non fa nulla.
- ⚠️ `MainContentControl` ha `DataContext="{x:Null}"`: le viste con code-behind non devono ereditare `ShellViewModel`.
  IMPOSTAZIONI lo riceve esplicitamente. Resta `x:FieldModifier="public"`, perché lo usa `TrainViewHelper`.

#### IMPOSTAZIONI (`modules/impostazioni/`)

Raccoglie ciò che stava nella HOME accanto al lavoro di tutti i giorni. Nessuna logica nuova.
- **Profilo.**
- **Cartella LOG & DUMP:** stessi comandi di `CartellaLogDumpViewModel`, raggiunti tramite `Shell.Home`.
- **Connessione «LOG e DUMP in rete»:** `Home.ImpostazioniReteCommand`. Il ⚙ resta anche nella barra degli interventi.
- **Verifica percorsi Hitachi.**
- **Applicazione:** versione, più "Esci definitivamente" (con conferma; `Application.Shutdown` come il menu dell'icona).
- **Zona pericolosa:** reset a fabbrica.
- **Overlay di attesa:** lo stesso della HOME (`Home.IsLoading`), per lo spostamento di LOG & DUMP.

#### Tema (`core/Stili/Tema.xaml`)

- **Ordine in `App.xaml`:** dopo i dizionari MaterialDesign, di cui sostituisce il viola con il blu `#2F5CC8` tramite
  `PrimaryHue*`; prima di `FinestraApplicazione.xaml`.
- **Chiavi:**
  - `Brush*`: sfondo, superfici, bordi, testi, primario, successo/attenzione/pericolo con `Tenue` e `Bordo`, pallini,
    barra laterale;
  - `Carattere*`: Segoe UI Variable Text, Cascadia Mono (ripiego Consolas), Segoe Fluent Icons (ripiego Segoe MDL2
    Assets);
  - stili `Tema*`.
- ⚠️ **Ogni `Button` ha uno `Style` esplicito (§5.9).** Il riquadro profilo e Sviluppo, con template proprio, hanno
  `Style="{x:Null}"`. Senza, lo stile MaterialDesign imponeva un'altezza fissa e il riquadro profilo usciva tagliato:
  difetto visto solo a schermo.
- **Hardware:** nessuna ombra, nessuna animazione continua.
- **Nei test:** `AmbienteWpfTest` carica il tema con
  `pack://application:,,,/PersonalAutomationTool;component/core/Stili/Tema.xaml`.

#### Test

**1196** (1141 dopo lo Sprint 50).
- **`ProfiloUtenteTests`** (cartelle temporanee, nessun bus reale):
  - modello, iniziali, normalizzazione;
  - regola di precompilazione;
  - file assente, rotto o con chiavi sbagliate;
  - salvataggio e annuncio; nessuna scrittura se il profilo non cambia.
  - il profilo sopravvive alla chiusura del programma (oggetti nuovi sullo stesso file);
  - `Utente` = cognome; senza cognome non si salva.
- **`PassaggioConsegneViewModelTests`** (+7):
  - precompilazione all'avvio e con profilo vuoto;
  - campi modificabili;
  - rapportino vuoto dopo l'invio, e "Usa il mio profilo";
  - reset confermato;
  - cambio di profilo che rispetta i campi scritti a mano.
- **`ShellViewModelTests`:**
  - testo del tabulato: assente, di oggi, di ieri, dopo mezzanotte. Indipendente dalle impostazioni internazionali:
    `dd/MM` e `HH:mm` con `CultureInfo.InvariantCulture`;
  - turno ai confini delle 6, 14 e 22;
  - versione;
  - dal riquadro: senza cognome errore e nessun file; con il cognome salvataggio, errore azzerato, e una sessione
    nuova lo ritrova.
- **`HomeViewLayoutTests`**, riscritto:
  - titolo;
  - nessun comando passato in IMPOSTAZIONI, tutte le azioni sulla riga;
  - barra su **una riga a 1300**, cioè 1920×1080 al 125% con la finestra massimizzata (1536 − 236). Per starci le
    caselle ticket sono passate da 110 a 100 e lo spazio fra i gruppi da 18 a 14;
  - nessun pulsante oltre il bordo a 1300, 1000, 764 e 560. 764 è la larghezza minima della vista: finestra 1000 meno
    la barra laterale.
- **`ImpostazioniViewLayoutTests`:**
  - riquadro LOG & DUMP con i suoi tre pulsanti; "Applica e sposta…" disattivato, e visibilmente;
  - comandi identici a quelli di HOME e cornice.

**Verifica a schermo.** Copia rinominata dell'eseguibile (quindi niente auto-update), pilotata con UI Automation:
- tutte le voci della barra laterale;
- popup del profilo → salvataggio → Utente "Rossi" in Nuovo intervento, NOME "Mario" e COGNOME "Rossi" nel Passaggio
  consegne;
- barra di stato e IMPOSTAZIONI.

Poi, dopo la richiesta "resta loggato, Utente sempre il cognome":
- solo il nome → messaggio, nessun salvataggio;
- con il cognome → salvato;
- processo chiuso di forza (come allo spegnimento) e riaperto → riquadro "Mario Rossi" e Utente "Rossi" in Nuovo
  intervento.

Il `profilo_utente.json` di prova è stato rimosso dopo la verifica.

⚠️ Non verificati:
- Ctrl+N: la scorciatoia non si può inviare senza prendere il controllo dello schermo;
- il clic vero del mouse sulla voce EMAIL già attiva da una sotto-vista (stesso codice di prima);
- la notifica delle verifiche che apre la pagina;
- l'aspetto al 100% di ridimensionamento e alla larghezza minima della finestra.

### 6.1-sexagies-ter Sprint 52 — Realtime scaricato da Outlook ogni 30 minuti ⭐⭐

> ⚠️ Superato in parte dallo Sprint 56 (§6.1-sexagies-octies): ricerca in tutta la casella e nei gruppi, niente più
> "Aggiorna Realtime" né sottocartella.

**Richiesta.** Un servizio in background, a consumo quasi nullo, che si collega all'Outlook locale e trova la mail più
recente con l'allegato `REALTIME IMC AV Milano.pdf`. Se è una versione nuova, o se il file manca in LOG & DUMP (anche
dopo "Cancella Realtime"), la salva lì. Il servizio deve:
- verificare ogni 30 minuti, mai due scansioni insieme;
- fare la prima verifica qualche secondo dopo l'avvio;
- offrire un pulsante manuale;
- seguire la cartella LOG & DUMP se viene spostata;
- mostrare una notifica discreta.

Vincoli: nessuna password e nessun indirizzo o percorso personale nel codice pubblico; i metadati fuori dal repository.

**Architettura** (`core/RealtimeImc/`). Il servizio **scrive soltanto il PDF** in LOG & DUMP. Lettura, stato ed
eventi restano a `MonitorRealtimeImc` (§6.1-quinquagies-sexies), che lo vede come un file salvato a mano: nessuna
modifica al parser né al monitor.

| File | Ruolo |
|---|---|
| `ScaricamentoRealtimeImc.cs` | Record ed enumerazioni; `DeduplicaRealtimeOutlook.Decidi` (funzione pura) |
| `ArchivioRealtimeOutlook.cs` | `realtime_outlook.json` e `realtime_outlook.log` nella cartella dati |
| `SorgenteOutlookRealtimeImc.cs` | Ricerca COM in Outlook dietro `ISorgenteRealtimeOutlook` |
| `ScaricatoreRealtimeImc.cs` | Pianificazione, thread STA, deduplica con SHA-256, scrittura atomica |

**Outlook.**
- COM in late binding (`dynamic`), come `EmailService`.
- **Mai avviato:** `NativeMethods.CLSIDFromProgID` + `GetActiveObject` (oleaut32) si agganciano solo a un Outlook
  classico già aperto. `Marshal.GetActiveObject` non esiste più in .NET.
- Outlook chiuso, occupato (finestra modale aperta, `RPC_E_CALL_REJECTED`), chiuso a metà ricerca: ogni
  `COMException` diventa "non disponibile" e si riprova alla verifica dopo.
- ⚠️ **Il nuovo Outlook (`olk.exe`) non ha COM.** Se è aperto solo lui, il messaggio lo dice: serve Outlook classico
  aperto. Trovato sul PC di sviluppo: c'era solo `olk.exe` in esecuzione, con il classico installato ma chiuso.
- Posta in arrivo (`GetDefaultFolder(6)`), oppure una sua sottocartella scritta a mano in `realtime_outlook.json`
  (`sottocartellaPostaInArrivo`, livelli separati da `\`, maiuscole indifferenti).
- `Items.Sort("[ReceivedTime]", true)`, poi `GetFirst`/`GetNext`. Ci si ferma:
  - alla prima mail con l'allegato (nome confrontato senza maiuscole);
  - oppure alla prima più vecchia di 72 ore;
  - oppure dopo 100 elementi.

  Niente `Items.Restrict`: la stringa della data dipende dalle impostazioni internazionali.
- Si leggono solo `Class`, `ReceivedTime`, `EntryID`, `Attachments` (`FileName`, `Size`, `SaveAsFile`). Mai
  mittente, destinatari, oggetto o corpo: sono dati personali e farebbero scattare l'avviso di sicurezza di Outlook.
- Ogni oggetto COM è rilasciato (`Marshal.ReleaseComObject`):
  - l'elemento scartato subito;
  - il resto in ordine inverso, in `finally`.

**Thread.** Ogni ricerca gira su un thread STA creato apposta (in background, priorità bassa), che finisce subito dopo.
- Il servizio attende al massimo 2 minuti. Se Outlook è bloccato, il thread resta in attesa da solo e, finché non
  finisce, non se ne apre un altro.
- Un allegato salvato in ritardo da quel thread finisce nella cartella temporanea, che viene ripulita alla verifica
  dopo. Non arriva mai in LOG & DUMP.

**Deduplica in due passi.**
1. **Solo metadati, senza scaricare nulla.** Stessi EntryID, ricezione e dimensione dell'ultima versione, con il PDF
   presente → nulla da fare. Lo stesso vale per una mail più vecchia dell'ultima scaricata (la più recente è stata
   cancellata): non si torna indietro. PDF assente → si scarica sempre.
2. **SHA-256 dopo lo scaricamento.** Se l'allegato è uguale al PDF già presente (mail nuova con lo stesso file, o
   file messo a mano), il file non viene riscritto: si ricorda solo la mail.

Il caso comune (nessuna mail nuova) non legge né scrive alcun file.

**Scrittura atomica.**
1. Outlook salva l'allegato in `%TEMP%\iscot-autotool-realtime\realtime-<guid>.pdf`, mai direttamente in LOG & DUMP.
2. Controlli: firma `%PDF-` nel primo KB, poi impronta.
3. Copia in `LOG & DUMP\~REALTIME IMC AV Milano.pdf.scaricamento`. Il watcher del monitor, filtrato sul nome esatto,
   lo ignora.
4. `File.Move(..., overwrite: true)` nella **stessa cartella**: una rinomina atomica, quindi nessuno legge mai un PDF a
   metà. Il monitor vede un'unica rinomina sul nome del tabulato. Non ha il problema del bug ETR500 (§6.1-tricies-septies),
   che riguardava spostamenti fra cartelle diverse.

⚠️ Un PDF aperto da un programma che non concede la cancellazione (lettore PDF) fa rispondere a Windows **"accesso
negato"**, non "violazione di condivisione". `FileOperationRetry` non lo riprova, perciò `SostituisciConRiprove`
riprova entrambi i casi: 5 tentativi da 250 ms in su, circa 4 s. Se non basta: messaggio "è aperto in un altro
programma", temporaneo eliminato, si riprova alla verifica dopo.

**Pianificazione.**
- Prima verifica 20 s dopo l'avvio, da `App.AvviaAsync` (stesso `Task.Run` dei monitor).
- Poi un `PeriodicTimer` ogni 30 minuti: nessun thread occupato fra una verifica e l'altra. ⚠️ **È l'unica eccezione
  al "nessun polling" di §2.5**, chiesta esplicitamente: Outlook non offre un evento che si possa ascoltare da un
  altro processo senza un componente aggiuntivo installato in Outlook stesso.
- Una verifica in più 5 s dopo `CartellaLogDumpCambiata`.
- "Aggiorna Realtime" a richiesta.
- `isScanning` = `Interlocked` su `_inCorso`: una verifica chiesta mentre un'altra è in corso non parte (`InCorso`).
- La cartella LOG & DUMP si chiede a ogni verifica, e di nuovo sotto il semaforo di scrittura: dopo uno spostamento si
  scrive subito nella nuova. Nella nuova manca il PDF, quindi lo si rimette.
- Durante `MigrazioneCartellaLogDump`, `OperazioniMigrazioneLogDump.Predefinite` chiama `SospendiIstanza` e
  `RiprendiIstanza` accanto a quelle del monitor. `Sospendi` attende la fine di una scrittura già iniziata.
- `Ferma` è in `App.OnExit`, prima del monitor.

**Dati locali** (`%LOCALAPPDATA%\iscot-autotool`, fuori dal repository, spariscono con il reset a fabbrica):
- `realtime_outlook.json`: sottocartella e ultima versione (EntryID, ricezione, dimensione, SHA-256, data dello
  scaricamento). Scritto atomicamente, conservando la sottocartella scritta a mano. File rovinato → dati vuoti: al
  peggio un riscaricamento, che poi lo SHA-256 riconosce.
- `realtime_outlook.log`: una riga per verifica (`[automatica]`/`[manuale]`, stato, messaggio, dettaglio tecnico),
  ruotato oltre 256 KB in `realtime_outlook.old.log`. Non usa `crash.log`, riservato agli errori imprevisti.
- `.gitignore`: aggiunti `realtime_outlook*.json`, `profilo_utente*.json`, `REALTIME IMC AV Milano*.pdf` e il
  temporaneo, come rete di sicurezza.

**Interfaccia.**
- VERIFICHE: "Aggiorna Realtime" accanto a "Cancella Realtime" (`BtnAggiornaRealtime`, `Style="{StaticResource
  TemaPulsante}"`, tavolozza tenue in blu, alto 32 come l'altro).
  - Esito riuscito (anche "nulla di nuovo") → avviso in fondo alla vista.
  - Outlook non disponibile, sottocartella assente, scrittura fallita → `MessageBox` di avviso.
  - Mentre uno dei due è in corso, entrambi i pulsanti sono spenti.
- Evento `VerificaRealtimeOutlookConclusa` a ogni verifica. `App` mostra la notifica "Realtime aggiornato" con
  "Nuovo REALTIME IMC AV Milano.pdf scaricato da Outlook (mail del gg/MM HH:mm)." Solo per le verifiche
  automatiche, senza lampeggio in barra: con il pulsante, l'esito è già a video. Il clic sulla notifica apre VERIFICHE.
- ⚠️ Come chiesto, dopo "Cancella Realtime" la verifica successiva (entro 30 minuti, o subito con "Aggiorna Realtime")
  rimette il PDF della mail più recente, se è delle ultime 72 ore.

**Test** (`ScaricatoreRealtimeImcTests`, 41). Outlook finto, cartelle temporanee vere:
- thread STA e parametri della ricerca;
- nuova versione: un solo file in LOG & DUMP, nessun temporaneo, versione ricordata, evento e registro;
- stessa mail con file presente → niente scaricamento né scrittura;
- file cancellato → riscaricato;
- mail nuova con lo stesso PDF, o PDF messo a mano uguale → non riscritto;
- PDF diverso → sostituito;
- mail più vecchia → ignorata;
- `Decidi` in 7 casi;
- Outlook chiuso, solo il nuovo Outlook, sottocartella assente, nessuna mail: nessuna eccezione, niente in
  `crash.log`;
- allegato non PDF → file presente intatto;
- PDF bloccato → errore, nessun temporaneo, poi riesce;
- Outlook che non risponde → timeout, nessun secondo thread, allegato tardivo ripulito;
- due verifiche insieme → la seconda `InCorso`;
- sospensione durante lo spostamento;
- cartella cambiata → scrive nella nuova;
- ciclo periodico fermato da `Dispose`;
- `CartellaLogDumpCambiata` → verifica;
- con il **monitor vero**: un solo `TabulatoRealtimeImcAggiornato`;
- archivio (andata e ritorno, file rovinati), rotazione del registro, firma PDF;
- `OutlookVero_MaiEccezioni_MaiAvviato`: la ricerca vera su questo PC, senza salvare nulla, con la verifica che
  Outlook classico non venga avviato.

Suite: **1237/1237**. Build: 0 errori, i soli 4 avvisi NU1902/NU1903.

**Verifica sul PC.** Copia rinominata dell'eseguibile, lasciata aperta per ore. Il registro reale ha mostrato:
- prima verifica 21 s dopo l'avvio, che ha riconosciuto "aperto solo il nuovo Outlook";
- una verifica manuale da "Aggiorna Realtime";
- poi una verifica ogni 30 minuti esatti (21:20:47, 21:50:47, … 23:50).

CPU a riposo misurata: 31 ms in 20 s, cioè 0,013% della macchina. Il registro di prova è stato rimosso.

⚠️ Non verificati: il percorso COM completo con Outlook classico aperto (ordinamento, allegato, `SaveAsFile`) e la
notifica a schermo di una versione nuova. Sul PC di sviluppo era aperto solo il nuovo Outlook.

### 6.1-sexagies-quater Sprint 53 — Dati personali fuori dal repository pubblico ⭐⭐

**Richiesta.** Dopo il controllo anti-leak dello Sprint 52: togliere dai file tracciati gli indirizzi email reali e i
percorsi personali, spostando i destinatari predefiniti in un file locale.

**Cosa c'era nei file tracciati.**
- `DestinatariManager`: le 24 azioni predefinite e i 3 aggiornamenti noti (§6.1-tricies-quinquies), con indirizzi reali
  scritti nel codice.
- `modules/database/emails.db`: il seed della Rubrica (23 indirizzi), tracciato e incorporato.
- `train_software.db`: nelle pagine libere del file restavano frammenti di righe cancellate (nomi di cartelle LOG & DUMP
  con percorso `C:\Users\…` e cognomi). Invisibili da SQL, leggibili nei byte.
- Test: indirizzi reali (destinatari), il dominio reale con nomi finti (seed), cognomi veri di tecnici come dati d'esempio.
- Questo file: indirizzi, nomi dei referenti, il nome utente Windows di un collega, percorsi `C:\Users\…`.

**Cosa è cambiato.**
- `DestinatariPredefiniti.cs` (nuovo): `DatiDestinatariPredefiniti` legge `destinatari_predefiniti.json`, incorporato
  come risorsa `Dati.destinatari_predefiniti.json`. Formato: `destinatari[] {flotta, azione, a, cc}` e
  `aggiornamenti[] {flotta, azione, vecchioA, vecchioCc, nuovoA, nuovoCc}`. Risorsa assente o JSON rovinato →
  `Vuoti` (destinatari vuoti, nessun aggiornamento), mai un'eccezione.
- `DestinatariManager`: la struttura (flotte × azioni, ordine di sempre) resta nel codice, in `StrutturaPredefinita`; i
  destinatari vengono da `Predefiniti` (proprietà `internal`, sostituita nei test), e `ApplyKnownRecipientUpdates` usa
  `Predefiniti.Aggiornamenti`. Il default generato su questo PC è **identico** a prima: stesso SHA-256 del JSON
  serializzato prima e dopo il cambio.
- `destinatari_predefiniti.esempio.json` (tracciato): il formato, con indirizzi `@example.com`.
- `.csproj`: `emails.db` e `destinatari_predefiniti.json` incorporati con `Condition="Exists(...)"`; il target
  `AvvisaDatiPrivatiMancanti` dà un warning in **Release** se ne manca uno.
- `emails.db`: tolto dall'indice (`git rm --cached`, il file resta sul disco) e ignorato. `AppPaths.SeedFacoltativo()`
  dichiara quali seed possono mancare: `EstraiSeedMancanti` li salta e `DatabaseSeedSyncService` dà `NonNecessaria`
  (comportamenti già esistenti, ora voluti). Rubrica e DATABASE reggono il file assente (lista vuota / file creato).
- `.gitignore`: anche `*.db-shm`, `*.db-wal` e `/PersonalAutomationTool.exe`, l'eseguibile di release nella radice, che
  contiene i dati incorporati.
- `train_software.db`: `VACUUM`. Stesse 278 righe di `flotte` (SHA-256 del contenuto identico), `user_version` 1,
  nessun frammento residuo.
- Test e commenti: indirizzi `@example.com`; cognomi inventati, `Verdi` e `Rossetti`, al posto di quelli veri (golden
  test aggiornati insieme al loro input).
- Questo file: descrizioni al posto di indirizzi e nomi ("casella di servizio ISCOT IMC AV Milano", "referente Hitachi
  Rail"), `C:\Users\<utente>`. Resta l'account GitHub `AlessioBassetto`: è già pubblico come autore dei commit e delle release.

| Situazione | Risultato |
|---|---|
| PC con i due file privati (sviluppo, release) | identico a prima |
| Clone senza i file, installazione nuova | build senza errori (warning in Release); Rubrica vuota, azioni senza destinatari da compilare in DESTINATARI MAIL |
| Installazione esistente aggiornata con una build senza i file | nulla cambia: `destinatari.json` ed `emails.db` locali restano, nessuna sincronizzazione |

⚠️ **Limiti — da sapere:**
- *(Superato il 23/12/2026: §6.1-octogies-octies.)* La **storia Git** conteneva ancora tutto: `emails.db`, il vecchio
  `DestinatariManager.cs`, il vecchio `train_software.db` e questo file com'era.
- *(Superato da §6.1-sexagies-quinquies per le release nuove.)* Gli **eseguibili delle release GitHub** contengono rubrica e destinatari incorporati: serve ai tecnici, ma chi scarica
  la release può estrarli.
- *(Superato da §6.1-sexagies-quinquies: i due file non servono più alla build.)* Su un altro clone, il `git pull` del commit che toglie `emails.db` dall'indice **cancella** quel file dal disco: va
  ricopiato lì a mano, insieme a `destinatari_predefiniti.json`, prima di compilare una release.
- Nuovi indirizzi reali vanno nei due file della cartella SharePoint condivisa (§6.1-sexagies-quinquies; `emails.db` con
  `user_version` + 1), mai nel codice o nei test (§5.9).

**Test.** `DestinatariManagerRecipientUpdateTests` usa indirizzi finti iniettati con `Predefiniti`, più nuovi casi:
- struttura di sempre, voci vuote dove non previste;
- senza dati, tutto vuoto e nessun aggiornamento;
- `Analizza`: voci incomplete ignorate, JSON non valido;
- il file di esempio è nel formato giusto e contiene solo `@example.com`;
- la risorsa incorporata, se presente, è leggibile.

`AppPathsTests`: un seed facoltativo può mancare solo se manca il suo file sorgente; `SoloIlSeedDellaRubricaEFacoltativo`.
`AzioneDestinatariTests` e `DestinatariManagerEtr1001FhTests` usano destinatari finti.

Suite **1246/1246** sia con i file privati sia senza (spostati temporaneamente: il caso del clone pulito). Build: 0
errori, i soli 4 avvisi NU1902/NU1903. Controllo finale su tutti i 250 file che finirebbero in un commit, binari
compresi: nessun indirizzo reale, nessun cognome di colleghi, solo percorsi `C:\Users\tecnico`/`utente`/`X` di esempio.

### 6.1-sexagies-quinquies Sprint 54 — Rubrica e destinatari dalla cartella SharePoint condivisa ⭐⭐

**Richiesta.** Dopo §6.1-sexagies-quater gli indirizzi erano fuori da Git, ma ancora dentro l'eseguibile pubblico: dalla
2.0.12 si estraevano in pochi secondi la rubrica (23 indirizzi) e i destinatari scritti nel codice. Il committente ha
scelto di spostare "i DB" in `Hitachi Group\SSB_SST - Interventi ETR500\OLD MAGAZZINO ETR500 MILANO`, cartella SharePoint
che ogni tecnico sincronizza già con OneDrive. Interpretato come rubrica e destinatari predefiniti: `train_software.db`
non contiene dati personali e resta un seed incorporato.

| File | Cartella condivisa | Sul PC del tecnico |
|---|---|---|
| `emails.db` | l'originale: si modifica solo qui | copia in `%LOCALAPPDATA%\iscot-autotool\modules\database\` |
| `destinatari_predefiniti.json` | l'originale | solo in memoria; `destinatari.json` resta la configurazione del tecnico |

Copiati il 14/12/2026 da questo PC: la rubrica del progetto e quella della cartella dati erano identiche (`user_version` 2,
23 righe).

**Come arrivano: `Modules.Database.DatiCondivisiSharePoint`** *(sostituito da `Core.Condivisi`, §6.1-octogies-bis)***.**
- `App`, passo 2-ter: `AvviaAggiornamento()` una sola volta, su un thread del pool, dopo la sincronizzazione del seed
  flotte. Mai bloccante.
- Cartella: `HitachiPathResolver.ResolveRoot()` più i due segmenti.
- Prima i destinatari (pochi KB): letti con un tempo massimo di 30 s, poi `Analizza` e `DestinatariManager.Predefiniti`.
- Poi la rubrica, copiata in `%TEMP%\iscot-autotool-condivisi\*.tmp`. Non viene mai aperta su SharePoint, così nella
  cartella condivisa non compaiono file `-journal`. Dopo il controllo dell'intestazione SQLite:
  - rubrica locale assente → la copia prende il suo posto;
  - altrimenti `DatabaseSeedSyncService.SincronizzaSeNecessario(..., ["indirizzi_email"])`, con le stesse regole del
    vecchio seed: solo se lo `user_version` condiviso è più alto, backup preventivo, tabella sostituita in una transazione.
- I file OneDrive sono "solo online": la lettura li scarica. Oltre il tempo massimo l'esito è `NonRaggiungibile`. La copia
  abbandonata viene comunque osservata, altrimenti `UnobservedTaskException` produrrebbe un crash report; il temporaneo
  si pulisce al prossimo avvio.
- Esiti in `StatoDatoCondiviso`. `NonValido` ed `Errore` vanno in `CrashReporter.RegistraAnomalia`; cartella o rete
  assenti solo nel log di debug, perché non sono anomalie.

**`destinatari.json` su un PC nuovo.** `Predefiniti` vale `null` finché SharePoint non è stato letto. In quel caso
`LoadConfig` restituisce la struttura con destinatari vuoti ma **non salva** il file: salvato vuoto, resterebbe vuoto per
sempre. Lo crea la prima chiamata dopo l'arrivo dei predefiniti. Un `destinatari.json` già esistente non cambia, salvo gli
`aggiornamenti` noti come prima.

**Fuori dall'eseguibile.**
- `.csproj`: nessun `EmbeddedResource` per rubrica e destinatari. `None Update` solo su `train_software.db`: con `*.db`,
  una copia locale di `emails.db` finiva nell'output e, con `IncludeAllContentForSelfExtract`, nel pacchetto. Tolto il
  target `AvvisaDatiPrivatiMancanti`.
- `AppPaths.SeedIncorporati` contiene solo `train_software.db`; tolti `SeedFacoltativi`/`SeedFacoltativo()` di
  §6.1-sexagies-quater. `DatabaseSeedSyncService.TabelleMasterPerFile` contiene solo `flotte`. Rimosso
  `DatiDestinatariPredefiniti.DallaRisorsa`.
- Verificato con una pubblicazione vera (`dotnet publish -c Release -r win-x64`, con le copie locali dei due file presenti
  nel progetto), aprendo poi il pacchetto single-file:
  - 277 file, nessun `emails.db` né `destinatari*`;
  - 0 indirizzi non d'esempio in `PersonalAutomationTool.dll`;
  - negli altri file solo falsi positivi (nomi di algoritmi SSH `…@openssh.com`, byte casuali).

**"Verifica Percorsi Hitachi".** Due righe nuove, "Rubrica condivisa" e "Destinatari predefiniti condivisi" (`CheckFile`,
in sola lettura): spiegano una rubrica vuota su un PC nuovo.

**Per cambiare gli indirizzi.**
- Rubrica: modificare `emails.db` nella cartella condivisa (per esempio con DB Browser for SQLite) e **aumentare
  `PRAGMA user_version`** (oggi vale 2). Senza, i PC che hanno già la rubrica non la riprendono. Sovrascrive la tabella
  `indirizzi_email` dei tecnici, con un backup preventivo accanto.
- Destinatari: modificare `destinatari_predefiniti.json` (formato in `destinatari_predefiniti.esempio.json`). Vale per i
  PC nuovi; per i PC esistenti serve una voce in `aggiornamenti` (vecchio → nuovo), applicata solo dove c'è ancora il
  valore vecchio.
- Nessuna release necessaria. Il programma non scrive mai nella cartella condivisa.

⚠️ **Limiti.**
- Le release già pubblicate (dalla 2.0.0 alla 2.0.13) contengono rubrica e destinatari finché restano scaricabili da
  GitHub. Lo stesso vale per la storia Git (§6.1-sexagies-quater).
- Un tecnico che non sincronizza "SSB_SST - Interventi ETR500" non riceve né la rubrica né i predefiniti. Lavora con i dati
  già sul PC; su un PC nuovo ha la rubrica vuota e i destinatari da compilare a mano.
- Non provato con l'app vera su un PC nuovo, perché qui non si può isolare `%LOCALAPPDATA%`. È coperto dai test, compreso
  quello sulla cartella vera di questo PC.
- Le copie locali `modules/database/emails.db` e `modules/destinatari_mail/destinatari_predefiniti.json`, ignorate da
  Git, non servono più alla build: gli originali sono su SharePoint.

**Test.** `DatiCondivisiSharePointTests` (16 casi):
- percorsi;
- cartella o file mancanti;
- rubrica copiata, sincronizzata, lasciata com'è (stessa versione: le modifiche del tecnico restano), vuota creata da
  DATABASE e poi riempita, non SQLite;
- errori di lettura; OneDrive lento, con resa entro il tempo massimo; temporanei rimossi;
- destinatari letti, destinatari rovinati;
- la cartella vera di questo PC, in sola lettura;
- `IlProgrammaCompilatoNonContieneIndirizziReali`, che scandisce la DLL.

`DestinatariManagerRecipientUpdateTests`: predefiniti non arrivati → nessun file; arrivati dopo → file completo; file già
esistente intatto. `AppPathsTests.LaRubricaNonEUnSeedIncorporato`. `DatabaseSeedSyncServiceTests`: percorso reale con
`train_software.db`.

Suite **1264/1264**. Build: 0 errori, i soli 4 avvisi NU1902/NU1903. I file condivisi sono rimasti identici dopo i test.

### 6.1-sexagies-sexies Release di produzione 2.0.14: nuova interfaccia, profilo, Realtime da Outlook, indirizzi su SharePoint

**Richiesta.** "Sì, pubblica": distribuire gli Sprint 51–54 (§6.1-sexagies-bis … §6.1-sexagies-quinquies). Due commit:
- `de76248`: codice, test e documentazione dei quattro sprint;
- `57ef370` (`Update 2.0.14`): solo `<Version>`.

**Prima del commit**, repository pubblico, sulle 8168 righe aggiunte (stampati solo conteggi):
- nessun indirizzo diverso da `@example.*`/`@esempio.*`;
- nessun percorso utente reale (solo `C:\Users\tecnico` dei test);
- nessun cognome della rubrica né dominio aziendale. L'unica corrispondenza è l'account GitHub `AlessioBassetto` in
  §6.1-sexagies-quater, già pubblico come autore.
- Binari nel commit: `emails.db` tolto e `train_software.db` ricompattato (§6.1-sexagies-quater).

**Procedura** come §6.1-sexagies-semel:
- `<Version>` a **2.0.14**, poi `dotnet clean` + `dotnet test` → **1264/1264**;
- commit, **poi** `dotnet publish` (`ProductVersion` `2.0.14+57ef3705…` = commit taggato), `.pdb` rimosso;
- `PersonalAutomationTool.exe`: **98 918 292 byte** (+159 KB), sha256
  `dbb6351d281b6ae934debf6341f2c1845811a48cd23ad541eb4099c052d3bb45`.

**Contenuto del pacchetto**, aperto con un lettore del formato single-file come potrebbe fare chiunque lo scarichi:
- 277 file, nessun `emails.db` né `destinatari*`;
- 0 indirizzi non d'esempio in `PersonalAutomationTool.dll`;
- negli altri file solo falsi positivi (nomi di algoritmi SSH `…@openssh.com`, byte casuali).

**Prova del pacchetto definitivo**, con l'app dell'utente chiusa (controllato prima con `Get-Process`): copia con un
altro nome, quindi senza controllo degli aggiornamenti, chiusa con `Stop-Process` sul suo PID dopo ~20 s.
- Finestra principale in **3,1 s**; CPU 5,5 s in tutto (avvio compreso); memoria 192 MB.
- Cornice nuova completa (barra laterale, riquadro del profilo, barra di stato con `v2.0.14`), HOME "Interventi in
  corso" con le 3 cartelle madri reali.
- ⚠️ Per catturare la finestra con `PrintWindow` da PowerShell serve `SetProcessDPIAware()` prima di `GetWindowRect`:
  senza, a 125% di scala il rettangolo è in pixel logici (2062×1118 invece di 2578×1398) e l'immagine è tagliata a
  destra e in basso.
- **Esito:**
  - `crash.log` invariato;
  - LOG & DUMP e cartella SharePoint identiche (nome, dimensione, data di modifica);
  - cartella dati: un solo file nuovo, `realtime_outlook.log`, con `OutlookNonDisponibile` (Outlook classico chiuso);
  - rubrica locale invariata: stessa `user_version` (2) di quella condivisa, quindi nessuna sincronizzazione;
  - nessun temporaneo in `%TEMP%\iscot-autotool-condivisi`, nessun processo rimasto.

Poi `git push origin main`, tag annotato `v2.0.14` su `57ef370`, `gh release create --verify-tag` (il token di `gh` era
raggiungibile da questa sessione). Note di rilascio: sezione ⚠️ su rubrica e destinatari da SharePoint (cosa serve su un
PC nuovo, dove controllare), poi interfaccia, profilo e Realtime. Verificato dall'API pubblica senza credenziali:
- `draft: false`, `prerelease: false`, restituita da `/releases/latest`;
- asset con dimensione e digest identici al file locale;
- download anonimo (HTTP 200) con la stessa impronta.

⚠️ Non verificati:
- l'aggiornamento effettivo 2.0.13 → 2.0.14 sui PC dei tecnici (avviene alla prossima apertura dell'app);
- un PC nuovo che riceve rubrica e destinatari da SharePoint (coperto solo dai test, §6.1-sexagies-quinquies);
- lo scaricamento del Realtime con Outlook classico aperto, nel pacchetto definitivo.

### 6.1-sexagies-septies Sprint 55 — Panoramica, la pagina d'apertura ⭐⭐

**Richiesta.** "Nel programma, rispetto al mockup che abbiamo fatto, manca tutta la parte della panoramica": la dashboard
di `UI_Redesign_Preview.html` (`vDashboard`) non era stata portata nell'app con §6.1-sexagies-bis. Ora c'è, con dati veri:
voce **Panoramica** in cima alla barra laterale (sotto "Nuovo intervento") ed è la pagina che si apre all'avvio.

**Regola: nessuna sorgente nuova, nessuna scrittura.** La Panoramica legge ciò che cornice, HOME, VERIFICHE e tabulato
sanno già. Le uniche letture proprie sono i **nomi** dei file nelle cartelle madri e il registro degli invii in rete, per
l'avanzamento degli interventi. Ogni pulsante porta alla pagina dove si interviene; la Panoramica non fa nulla da sé.

**Cosa mostra.**
- Intestazione: data, saluto con il nome del profilo, turno in corso; pulsanti "Passaggio consegne" e "Nuovo intervento".
- Quattro indicatori cliccabili:

  | Indicatore | Numero | Riga sotto |
  |---|---|---|
  | Interventi in sospeso | cartelle madri di HOME | quante da oltre 7 giorni |
  | Verifiche aperte | righe non rimosse di ETR500/700/1000 | nuove dall'ultimo controllo (`ShellViewModel.VerificheNuove`) |
  | Treni con verifiche in cantiere | dal tabulato REALTIME (`PresenzaTreno`) | quanti in arrivo; "non di oggi" se il tabulato è vecchio |
  | ZIP da inviare in rete | `.zip` nelle cartelle madri non ancora sul server | connessione configurata o no |

- **Da fare adesso**, in quest'ordine (`CalcoloPanoramica.DaFare`): LOG & DUMP non raggiungibile → interventi fermi da
  oltre 14 giorni (con tutti i passi mancanti) → treni con verifiche IN CANTIERE → tabulato non di oggi → passaggio
  consegne da aggiornare → interventi fermi da 8–14 giorni (prossimo passo) → ZIP da inviare senza connessione → profilo
  mancante.
- **Interventi in sospeso**, dal più vecchio: ticket, età (gialla oltre 7 giorni, rossa oltre 14), tacche
  dell'avanzamento, prossimo passo. Clic: apre "Interventi" con quella cartella già selezionata (e portata in vista:
  `HomeView.Griglia_SelectionChanged` → `ScrollIntoView`).
- **Treni in cantiere oggi**: IN CANTIERE e IN ARRIVO sempre, USCITO/RIGA CHIUSA solo con verifiche aperte; prima quelli
  con verifiche; massimo 10, poi "… e altri N". Stessi titoli e stesso nome I-F della colonna TABULATO di VERIFICHE.
- **Attività recenti**: le ultime 8 operazioni riuscite di questa sessione.

**Avanzamento di un intervento (`Modules.Panoramica.AvanzamentoIntervento`).** Cinque passi, solo da ciò che il disco dice:

| Passo | Fatto quando |
|---|---|
| Cartelle | c'è almeno una sottocartella `SR… LOG/DUMP` (`LogDumpZipArchiver.TrovaCartelleDaArchiviare`) |
| PDF rinominati | ogni PDF del primo livello ha il nome di "File e PDF": `^(ND FL\|FL\|NdL\|NC\|Checklist) .* IMC AV Milano ` |
| Email | c'è `info_ticket.json` (lo scrive `EmailService.SaveCacheJson`, anche per le scadenze) |
| Archivio ZIP | ogni cartella SR ha il suo `{nome}.zip` accanto (parziale: "x di n") |
| Inviato in rete | ogni ZIP atteso compare nel registro degli invii come `INVIATO` o `GIÀ PRESENTE, SALTATO` |

- ⚠️ Il **Report Interventi** (EXCEL) non lascia traccia nella cartella madre: non è un passo, e la pagina lo dice.
- Il registro degli invii è `network_upload.log` (+ `.1`): `CaricamentoReteLog.NomiSulServer`/`LeggiNomiSulServer`. È per
  PC: un invio fatto da un altro PC qui risulta "da inviare".

**Attività recenti (`Core.Attivita.RegistroAttivita`).** Solo in memoria, massimo 8, nessun dato personale; evento del bus
`AttivitaRegistrata`. I moduli registrano **dopo** il successo, mai prima:
- CARTELLE (cartelle create), PDF (n rinominati), EMAIL e PASSAGGIO CONSEGNE (bozza aperta in Outlook), EXCEL (report
  scritto e verificato), VERIFICHE ("Verifica eseguita");
- HOME: ticket e data aggiornati, rinomina annullata, ZIP, invio in rete (solo se almeno un file inviato), eliminazione;
- dal bus, registrati dalla Panoramica: tabulato letto, Realtime scaricato da Outlook, verifiche aggiornate (±n per
  flotta), treni con verifiche entrati in cantiere.

**Prestazioni (§3).** Nessun timer, nessuna animazione, nessuna ombra.
- Lavora **solo a video**: `PanoramicaView` imposta `InVista` da `IsVisibleChanged`. Gli eventi che arrivano a pagina
  nascosta segnano solo "da ricalcolare"; il conto si fa una volta al ritorno.
- Più avvisi insieme → un ricalcolo solo, rimandato con il dispatcher a priorità Background.
- Le cartelle si rileggono (su `Task.Run`) solo dopo `LogDumpModificato`, un cambio dell'elenco di HOME o un invio in rete
  (che non tocca LOG & DUMP). Gli altri eventi ricalcolano solo testi ed elenchi.
- Elenchi sostituiti solo se cambiati; l'orologio della HOME (una volta al minuto) aggiorna saluto e controlli del giorno.

**Struttura.**
- `CalcoloPanoramica`: funzioni pure (saluto, data, età, indicatori, Da fare, Treni).
- `PanoramicaViewModel`: legge tramite `SorgentePanoramica` (delegati: nei test, valori finti); `Crea(shell)` collega
  cornice, HOME, `VerificheViewModel.Corrente`, `StatoRealtimeImc`. I pulsanti sollevano `Richiesta`
  (`AzionePanoramica` + argomento) e `MainWindow.Panoramica_Richiesta` naviga.
- `PanoramicaView`: due colonne da 1100 px di vista in su, una sotto; indicatori 2×2 sotto 960; sotto 760 i pulsanti
  dell'intestazione vanno sotto il saluto e la colonna Ticket sparisce (risorse dinamiche `LarghezzaColonnaTicket`,
  `VisibilitaColonnaTicket`). Con la finestra di default (1366) la vista è 1130: due colonne.
- `MainWindow`: `RbPanoramica`, `SezioniShell.Panoramica`, `ApriPanoramica()` all'avvio (prima `ApriInterventi()`), VM
  rilasciato in `OnClosed`. `EventiApplicazione` aggiornato.

**Test: 1326/1326** (+62).
- `AvanzamentoInterventoTests`: passi, nomi PDF accettati, ZIP parziali, ticket, `Leggi`, registro invii anche ruotato.
- `CalcoloPanoramicaTests`: saluto per ora, data, età, indicatori, ordine completo di Da fare, treni.
- `RegistroAttivitaTests`, `PanoramicaViewModelTests` (solo a video, accorpamento, riletture, comandi, Dispose).
- `PanoramicaViewLayoutTests`: a 1300/1100/1000/764/560 px nessun pulsante oltre il bordo e, in ogni riga della tabella,
  la freccia finale dentro la riga; disposizione attesa.

**Prova nell'app vera** (14/12/2026), con l'app dell'utente chiusa (controllato con `Get-Process`): copia della build
Debug con l'eseguibile rinominato `ProvaPanoramica.exe` (niente controllo degli aggiornamenti, §6.1-sexagies-sexies),
chiusa con `Stop-Process` sul suo PID. Pulsanti premuti con UI Automation da PowerShell (senza mouse): `x:Name` è
l'`AutomationId` (`RbPanoramica`), i pulsanti con contenuto non testuale si trovano dal `ToolTip` (`HelpText`), e cercando
per nome un pulsante con testo semplice il primo risultato può essere il suo `TextBlock`: risalire al genitore che ha
`InvokePattern`.
- Finestra in 1,6 s, aperta sulla Panoramica con i dati reali: 3 cartelle madri (2 a 11 giorni in "Da fare", gialle),
  16 verifiche, "1° Turno · 06:00–14:00", tabulato assente, rete non configurata.
- Navigazione: "Apri intervento" e riga della tabella → Interventi con la cartella giusta selezionata (letta dalla
  `SelectionPattern` della griglia); indicatore Verifiche → Verifiche; "Passaggio consegne" e "Nuovo intervento" → le
  loro pagine; voce della barra laterale → di nuovo Panoramica, ridisegnata uguale.
- A riposo: 0,00 s di CPU in 10 s; 237 MB.
- Effetti: LOG & DUMP e cartella SharePoint identiche; `crash.log` invariato; in `realtime_outlook.log` una riga
  `NessunAllegato` (Outlook aperto, nessuna mail del Realtime nelle 72 ore); nessun processo né temporaneo rimasto.
- Trovato e corretto: "Prossimo passo" a larghezza fissa (140) andava a capo anche a schermo largo. Ora è una colonna a
  stella (`MinWidth` 130), come TRENO (`MinWidth` 90); riprovato nell'app: una riga sola.

⚠️ Non provati nell'app vera: tabulato presente (treni, indicatore, avviso "non di oggi") e "Attività recenti" con
operazioni vere, perché avrebbero richiesto di scrivere in LOG & DUMP o di eseguire operazioni reali. Coperti dai test.

**Rimasti fuori dal mockup, di proposito:** la campanella delle notifiche, la ricerca Ctrl+K, il tema scuro, gli avvisi
"Percorsi Hitachi" (richiedono la verifica su richiesta di IMPOSTAZIONI, che tocca la rete).

### 6.1-sexagies-octies Sprint 56 — Realtime trovato in tutta la casella e nei gruppi; via "Aggiorna" e "Cancella Realtime" ⭐⭐

**Richiesta.** "Il programma non trova le mail con il pdf realtime in allegato nuovo dice che non ci sono stati
aggiornamenti nelle precedenti 72 ore, ma […] è in continuo aggiornamento. Poi voglio togliere il pulsante aggiorna e
rimuovi real time, voglio che il ciclo sia in automatico, chiaramente se il programma non trova un nuovo real time, non
deve eliminare quello vecchio". Le mail "[EXT]REALTIME IMC AV Milano" arrivano ogni ~30 minuti nel gruppo Microsoft 365 del
servizio.

**Causa (sondata con COM in sola lettura sull'Outlook classico dell'utente, 16.0, Exchange in cache).** §6.1-sexagies-ter
cercava solo in **Posta in arrivo** (più una sottocartella facoltativa sotto di essa). Lì non ce n'è nessuna:
- l'utente ha una cartella personale **"Real Time" nella radice della casella** (accanto a Posta in arrivo) dove arriva
  ogni Realtime;
- il **gruppo M365** non è in `Namespace.Stores` (che ha un solo archivio). `GetSharedDefaultFolder` fallisce
  ("La voce della Rubrica non rappresenta un utente", `AddressEntryUserType` 1), `GetStoreFromID` pure. Aperto il gruppo
  in Outlook, però, `Explorer.CurrentFolder` è la sua cartella (`\\…\Conversations\Service_…`, `Store` nullo, leggibile,
  con gli allegati) e `Namespace.GetFolderFromID(entryId, storeId)` la riapre anche dopo averla lasciata.
  L'archivio dei gruppi sta nel profilo (`…\Profiles\<profilo>\<uid>\GroupsStore`), ma senza aprirlo una volta non si
  ottiene nessun EntryID di cartella: di qui la scelta di **imparare dalle finestre di Outlook**.

**Ricerca nuova (`SorgenteOutlookRealtimeImc.Cerca`).** Vince la mail più recente fra tre fonti:
1. **tutte le cartelle di posta della casella** (ricorsivo; profondità ≤ 12, ≤ 500 cartelle), escluse le predefinite
   che non c'entrano: Posta eliminata, In uscita, Inviata, Bozze, Calendario/Contatti/…, Posta indesiderata (3, 4, 5, 16,
   19–23, 25). Sono solo cartelle con `DefaultItemType` 0. Sull'Outlook dell'utente: 14 cartelle in **~0,8 s**;
2. **le cartelle ricordate** (`CartellaOutlook`: StoreId + EntryId + nome) riaperte con `GetFolderFromID`. Se Outlook
   risponde "non trovata" (MAPI_E_NOT_FOUND 0x8004010F) o rifiuta l'identificativo, la cartella va in `Sparite` e viene
   dimenticata;
3. **le cartelle aperte nelle finestre** (`Explorers[i].CurrentFolder`) fuori dalla casella. Se contengono il Realtime
   vanno in `Scoperte` e vengono ricordate.

Il salvataggio riapre la mail vincitrice con `GetItemFromID(entryId, storeId)`. Un errore che riguarda una sola cartella o
elemento (COMException non "Outlook andato", `ArgumentException`, `UnauthorizedAccessException`, `InvalidCastException`)
fa saltare quello e basta (`SoloQuesta`). Se Outlook è chiuso o non risponde
(0x80010001, 0x8001010A, 0x80010108, 0x800706BA, 0x80010007) la verifica si ferma. Il dettaglio del registro dice dove:
"trovato in «Real Time», 14 cartelle esaminate".

**Cartelle ricordate.** Stanno in `realtime_outlook.json` (`%LocalAppData%`, mai nel repository): chiave `cartelleGruppi`
`[{nome, storeId, entryId}]`. La vecchia `sottocartellaPostaInArrivo` viene ignorata, la versione scaricata resta.
Gli ID codificano la casella dell'utente: restano su questo PC. `AggiornaCartelle(nuove, sparite)` scrive solo se cambia
qualcosa.

**Ciclo solo automatico (`ScaricatoreRealtimeImc`).**
- Prima verifica qualche secondo dopo l'avvio, poi ogni 30 minuti, e poco dopo uno spostamento di LOG & DUMP.
- Se una verifica finisce con `NessunAllegato`, fino alla successiva ogni `IntervalloCartelleAperte` (**2 minuti**) c'è
  un'occhiata leggera alle finestre di Outlook (`CercaCartelleAperte`, pochi ms). Appena compare una cartella nuova con il
  Realtime, la si ricorda e la verifica parte subito.
- Una cartella già guardata senza risultato non si riguarda fino alla verifica completa dopo (`_cartelleGuardate`). Quelle
  già ricordate le guarda ogni verifica, non l'occhiata.
- Messaggio di `NessunAllegato`: "Nessuna mail delle ultime 72 ore con … in Outlook. Se arriva in un gruppo, basta aprire
  il gruppo in Outlook: il programma lo ricorda e da lì in poi lo controlla da solo."
- Le chiamate a Outlook passano da `SuThreadStaAsync<T>` (`EsitoThreadSta`: Concluso, Occupato, Scaduto).
- Tolto il flag `Manuale` da `EsitoVerificaRealtimeOutlook`: la notifica nell'area di notifica (`App`) compare per ogni
  nuova versione.

**Rimossi "Aggiorna Realtime" e "Cancella Realtime".** Tolti:
- i due pulsanti e l'avviso in fondo a VERIFICHE (la riga in cima ora è solo la descrizione del tabulato, centrata);
- `CancellaRealtimeCommand`, `AggiornaRealtimeCommand`, `ScaricatoreRealtimeImc.AggiornaOraAsync`;
- `MonitorRealtimeImc.CancellaTabulatoAsync`/`CancellaAsync`, `CancellazioneRealtimeImc` (con i suoi test),
  `StatoRealtimeImc.Svuota`;
- l'evento `TabulatoRealtimeImcCancellato` (Shell, Panoramica, VERIFICHE);
- la `Sottocartella` di Outlook e lo stato `CartellaNonTrovata`.

**Il vecchio Realtime non si perde mai.** Il programma non cancella più il PDF in nessun caso. Se Outlook non ha niente di
nuovo, è chiuso o non risponde, il file in LOG & DUMP e il tabulato letto restano. Lo sostituisce solo una versione nuova
e valida (PDF controllato, scrittura atomica). Se il file sparisce a mano resta l'ultimo tabulato letto.

**Test: 1319/1319.** Tolti `CancellazioneRealtimeImcTests`, i 2 test di cancellazione del monitor e quello della
sottocartella. Nuovi in `ScaricatoreRealtimeImcTests`:
- cartella scoperta ricordata e ripassata alla ricerca dopo; cartella sparita dimenticata;
- occhiate solo alle cartelle nuove, una volta fino alla verifica dopo; cartella aperta con il Realtime ricordata;
- ciclo: senza Realtime, un gruppo aperto fa partire subito la verifica e lo scaricamento, poi niente più occhiate; con il
  Realtime trovato nessuna occhiata;
- niente di nuovo o Outlook chiuso: il PDF presente non viene toccato (byte e data);
- allegato che non si lascia salvare → `Errore`;
- archivio: versione e cartelle si conservano a vicenda, formato precedente letto, JSON rovinato → dati vuoti.
L'`OutlookVero` resta: ricerca e occhiata senza eccezioni, anche con un identificativo inesistente.

**Prova con l'Outlook vero** (14/12/2026), con un test temporaneo poi cancellato, salvando solo in una cartella temporanea
(mai in LOG & DUMP):
- casella: **Trovato** "in «Real Time», 14 cartelle esaminate", 826 ms, mail delle 12:07, PDF valido salvato;
- con il gruppo ricordato (ID presi con il gruppo aperto in Outlook): 15 cartelle esaminate, 713 ms, gruppo riaperto con
  `GetFolderFromID` senza errori;
- `CercaCartelleAperte` con Outlook su Posta in arrivo: 0 cartelle in 5 ms.
⚠️ Non provato nell'app vera: lo scaricamento in LOG & DUMP e la nuova VERIFICHE senza pulsanti. Sono coperti da build
(XAML compilato) e test.

### 6.1-sexagies-novies Release di produzione 2.0.15: Realtime da tutta la casella, solo automatico; Panoramica

**Richiesta.** "Pubblica la release 2.0.15": distribuire gli Sprint 55 e 56 (§6.1-sexagies-septies,
§6.1-sexagies-octies). Commit:
- `808a003` (Panoramica) e `a85420e` (Realtime): già su `origin/main` prima della release;
- `cd06a4f` (`Update 2.0.15`): solo `<Version>`.

**Procedura** come §6.1-sexagies-sexies:
- `<Version>` a **2.0.15**;
- `dotnet clean`, build senza avvisi oltre NU1902/NU1903, `dotnet test` → **1319/1319**;
- commit, **poi** `dotnet publish` (`ProductVersion` `2.0.15+cd06a4fd…` = commit taggato), `.pdb` rimosso;
- `PersonalAutomationTool.exe`: **99 006 363 byte** (+88 KB), sha256
  `bf1a1f01656198a9f2aeac37758a254f3f879b922f13d68a3308d679cf3b8b90`.

**Contenuto del pacchetto**, aperto con un lettore del formato single-file:
- 277 file;
- 0 indirizzi non d'esempio in `PersonalAutomationTool.dll`;
- negli altri file solo falsi positivi (`…@openssh.com`, byte casuali).

**Prova del pacchetto definitivo.** L'app dell'utente era chiusa (controllato con `Get-Process`) e Outlook classico
aperto. Ho avviato una copia `ProvaRelease.exe` (senza controllo degli aggiornamenti) e l'ho chiusa con `Stop-Process`
sul suo PID.
- Finestra principale in **3,3 s**.
- Realtime in LOG & DUMP dopo **24,1 s** (la prima verifica parte a 20 s). Riga del registro: "Scaricato — … (mail del
  14/12 15:48). (trovato in «Real Time», 14 cartelle esaminate; 270720 byte, …)".
- Letto subito dal monitor: 33 treni, 25 ingressi, 25 uscite.
- VERIFICHE (letta con UI Automation): "Tabulato REALTIME IMC del 14/12 alle 16:18", nessun pulsante Aggiorna/Cancella.
- A riposo 0,02 s di CPU in 10 s; CPU totale 10,6 s; 236 MB.
- **Effetti:**
  - in LOG & DUMP solo il PDF e il suo registro delle letture (la radice prima era vuota); cartelle invariate;
  - cartella dati: `realtime_outlook.json` (versione scaricata, 0 cartelle di gruppi) e `realtime_outlook.log`;
  - `crash.log` invariato; nessun processo né temporaneo rimasto.
- ⚠️ **Osservato, da indagare.** Durante `dotnet test` (16:15:26–29) sono cambiati, nella cartella dati **reale**
  `%LocalAppData%\iscot-autotool`, `destinatari.json`, `hitachi_paths.json` e `shortcuts.json`. Le dimensioni sono
  quelle di prima. I test non dovrebbero toccare quella cartella. → **Risolto** in §6.1-septuagies-semel.

**Pubblicazione.**
- `git push origin main`, tag annotato `v2.0.15` su `cd06a4f`, `gh release create --verify-tag`.
- Note di rilascio: correzione della ricerca del Realtime (tutte le cartelle, gruppi aperti una volta), Realtime solo
  automatico senza pulsanti e mai cancellato, Panoramica.
- Verificato dall'API pubblica senza credenziali:
  - `draft: false`, `prerelease: false`, restituita da `/releases/latest`;
  - asset con dimensione e digest identici al file locale;
  - download anonimo (HTTP 200) con la stessa impronta.

⚠️ Non verificati:
- l'aggiornamento effettivo 2.0.14 → 2.0.15 sui PC dei tecnici (avviene alla prossima apertura dell'app);
- un gruppo M365 imparato dalle finestre di Outlook nel pacchetto definitivo: su questo PC le mail arrivano già in
  «Real Time».

### 6.1-septuagies Sprint 57 — Passaggio consegne dal Realtime: orari reali e attività previste ⭐⭐

**Richiesta.** "Con i dati estrapolati dal realtime, incrocia i dati e aggiornali seguendo le indicazioni delle colonne,
e se ci sono treni in prospettiva di entrata di verifica, metti automaticamente nel passaggio di consegna il flag Ci sono
attività previste e inserisci tutte le verifiche in previsione con i treni nel realtime". Scelte dell'utente:
- pop-up dello stato del turno **con il flag già scelto**, non saltato: resta possibile scegliere un altro stato;
- verifiche previste **nel corpo della mail**, non nel PDF.

**1. Tabella "Attività richieste da ingegneria HR STS": colonne dagli orari reali.** `RealtimePassaggioConsegne.AggiornaMovimenti`:
per ogni treno della tabella (dalle VERIFICHE, riconosciuto con `MaterialeRotabile.DaVerifica`):
- DATA INGRESSO e ORA INGRESSO vengono dall'ultimo ingresso con IN REAL;
- DATA USCITA e ORA USCITA vengono dall'ultima uscita con OUT REAL.

Regole:
- data `dd/MM/yyyy` della giornata del tabulato (da `PresenzaTreno.OraInizioGiornata`, le 03:00): un orario dopo la
  mezzanotte vale il giorno dopo;
- senza orario reale (anche una riga grigia senza orario) la cella resta com'è, cioè "No";
- **mai sovrascritto il lavoro a mano.** `MovimentoTrenoRow` ricorda l'ultimo valore scritto dal Realtime per ogni cella. Una
  cella si aggiorna solo se è "No", è vuota o contiene ancora quel valore: un orario corretto dal Realtime si aggiorna,
  uno scritto dal tecnico resta. `PopolaDaVerifiche` e `Svuota` azzerano la memoria.
- **Quando:** dopo ogni caricamento da VERIFICHE e a ogni `TabulatoRealtimeImcAggiornato` (bus, thread UI), su tutti e
  tre i rapportini. È automatico, a differenza di "Aggiorna da VERIFICHE", proprio perché non sovrascrive nulla.

**2. "Genera Mail": attività previste.** `RealtimePassaggioConsegne.VerifichePreviste(flotta, verifiche, tabulato, adesso)`
trova i treni delle verifiche aperte della flotta che il tabulato dà `StatoPresenza.InArrivo`, ognuno con tutte le sue verifiche
(loco + avaria).
- Il treno ha IN PREV, BIN e VIS del prossimo ingresso aperto; il nome è "ETR1000 I-F" se lo dice il colore.
- I treni sono in ordine di orario previsto, dopo la mezzanotte in fondo.
- Si usa solo un tabulato **della giornata in corso** (`DiOggi`, con la stessa soglia delle 03:00). Senza tabulato di oggi le
  verifiche non vengono nemmeno lette.
- Le verifiche si rileggono al momento (`Task.Run`, overlay "Confronto delle verifiche con il Realtime…"). Un errore
  diventa un'anomalia in `crash.log`: la mail si genera comunque, come prima.
- `StatoTurnoDialog(suggerimento)`: riquadro ambra con titolo ("Realtime del 14/12 alle 16:18: 2 treni con verifiche in
  arrivo") e una riga per treno. "Ci sono attività previste ✓ suggerito dal Realtime" è predefinito (`IsDefault`), ha il
  fuoco e un bordo da 2 px: basta Invio. Niente ombre né animazioni.
- `OutlookRapportinoMailService.BuildHtmlBody(…, previste)`: con stato diverso da "Nessuna attività" scrive l'elenco
  (titolo, poi per treno una riga in grassetto e le verifiche rientrate con "•") prima delle due righe vuote per la
  scrittura a mano. Sono paragrafi, non elenchi HTML, che Outlook disegna in modo diverso da versione a versione; il
  testo è neutralizzato. Con "Nessuna attività" niente elenco.
- Interfacce: `IStatoTurnoDialogService.ChiediStato(AttivitaPrevisteRealtime?)` e `IRapportinoMailService.ApriBozza(…,
  AttivitaPrevisteRealtime?)`. Nuovi record: `VerificaPrevista`, `TrenoConVerificheInArrivo`, `AttivitaPrevisteRealtime`.

**Test: 1348/1348** (+29).
- `RealtimePassaggioConsegneTests`:
  - colonne giuste per ingresso e uscita; dopo la mezzanotte; più ingressi;
  - riga grigia senza orario; cella a mano mai toccata; correzione del Realtime; tabulato senza il treno;
  - ricarica da VERIFICHE;
  - solo treni in arrivo con tutte le verifiche; uscito la mattina e atteso la sera; ordine; I-F;
  - treno non riconosciuto o riga rimossa; tabulato di ieri; dopo la mezzanotte; testi.
- `PassaggioConsegneEmailServiceTests`: elenco nel corpo (anche con stato rosso), neutralizzazione, niente elenco con
  "Nessuna attività", corpo identico a prima senza treni.
- `PassaggioConsegneViewModelTests`:
  - suggerimento al dialog e alla mail; "Nessuna attività" scelto; altra flotta;
  - tabulato di ieri o assente senza leggere le verifiche; lettura fallita;
  - movimenti aggiornati al caricamento e a ogni nuovo tabulato; Dispose.

**Prova con i dati veri** (14/12/2026), in sola lettura con un test temporaneo poi cancellato: il tabulato delle 16:18 in
LOG & DUMP (50 righe) e le verifiche vere.
- ETR 500: 2 treni con verifiche in arrivo (19:21 BIN FAP 1; 23:31), una verifica ciascuno. Uscita delle 07:39 nelle
  colonne di un altro treno.
- ETR 700: un ingresso alle 11:05 e un'uscita alle 06:42 nelle colonne; nessun treno in arrivo.
- ETR 1000: nessun movimento.
- Corpo della mail generato e letto; pop-up disegnato in un'immagine: riquadro, righe e pulsante suggerito come previsto.

⚠️ Non provato nell'app vera: "Genera Mail" fino alla bozza in Outlook, per non aprire bozze nell'Outlook dell'utente.
Coperto dai test con i servizi finti.

### 6.1-septuagies-semel Correzione — `dotnet test` non scrive più nella cartella dati reale ⭐

**Problema.** Osservato durante la release 2.0.15 (§6.1-sexagies-novies): durante `dotnet test` (14/12, 16:15:26–29)
sono cambiati `destinatari.json`, `hitachi_paths.json` e `shortcuts.json` nella cartella dati **reale**
`%LocalAppData%\iscot-autotool`, con le stesse dimensioni. Di nuovo alle 16:56 (contenuto identico, date nuove), quasi
certamente per un `dotnet test` sul `main` di allora, ancora senza la correzione.

**Causa.** Lo schema backup/ripristino sul file vero (riquadro in §6.1-undevicies), esteso negli sprint successivi.
Sei classi chiamavano `AppPaths.Initialize()`, cioè la cartella vera; nel costruttore mettevano da parte il file e lo
cancellavano, in `Dispose` lo riscrivevano:
- `ShortcutsManagerEtr1001FhTests` → `shortcuts.json`;
- `DestinatariManagerEtr1001FhTests`, `DestinatariManagerRecipientUpdateTests`, `AzioneDestinatariTests` →
  `destinatari.json`;
- `HitachiPathsManagerTests` → `hitachi_paths.json`;
- `HitachiPathResolverOverrideTests` → `paths_config.json` (assente su questo PC: creato e poi cancellato).

Il contenuto tornava quello di prima, per questo le dimensioni non cambiavano; la data sì. Un'interruzione fra
costruttore e `Dispose` avrebbe lasciato il file cancellato o con i dati di prova. Inoltre:
- `AppPaths.DataFolder` è statico: dopo il primo `Initialize()` della suite, ogni `AppPaths.DataFile` raggiunto da
  qualunque test puntava alla cartella vera;
- `AppPaths.TempFolder`, con `DataFolder` ancora vuoto, ripiega sulla cartella vera: le copie di lavoro dei test di
  `ReportInterventiWriter` passavano da `iscot-autotool\temp`;
- `Initialize()` leggeva anche la vera cartella della 2.0.0 (`%APPDATA%\PersonalAutomationTool`, presente su questo PC).

**Correzione** (commit `48d1cf1`).
- `core/AppPaths.cs`:
  - `RadiceSostitutiva` (`internal`, solo per i test) prende il posto di `%LOCALAPPDATA%` e `%APPDATA%`:
    `CartellaDatiPredefinita` diventa `<radice>\iscot-autotool`, `LegacyDataFolder` `<radice>\PersonalAutomationTool`.
    Temporanei e `crash.log` seguono, perché ne derivano.
  - `CartellaDatiDiSistema` e `CartellaLegacyDiSistema`: i percorsi veri, solo calcolati, per i test che li verificano.
  - Fuori dai test non cambia nulla: `RadiceSostitutiva` resta `null`.
- `PersonalAutomationTool.Tests/CartelleDiProva.cs`: un `[ModuleInitializer]` imposta la radice
  `%TEMP%\PatTests_CartellaDati_<guid>` prima di qualunque codice dell'assembly di test, quindi prima di ogni test,
  in qualunque ordine. All'uscita del processo la rimuove, dopo `SqliteConnection.ClearAllPools()`.
- Le sei suite non mettono più da parte né ripristinano il file: lo cancellano all'inizio e alla fine. Restano nella
  collection `SharedAppDataState`, perché la cartella temporanea è una sola per tutto il processo.
- `AppPathsTests`, `CrashReporterTests` e `FactoryResetServiceTests` verificano il percorso vero solo come stringa
  calcolata. Nuovo `NeiTestNessunaCartellaDiAppPathsEQuellaVeraDellUtente`: fallisce se una cartella di `AppPaths`
  esce dalla radice temporanea.

**Regola per i test nuovi** (sostituisce il backup/ripristino di §6.1-undevicies):
- per un file della cartella dati: `AppPaths.Initialize()` + `AppPaths.DataFile(...)`, che nei test puntano alla
  cartella temporanea;
- mai mettere da parte o ripristinare un file: nella cartella dei test non c'è nulla di vero da proteggere;
- mai comporre un percorso da scrivere con `Environment.GetFolderPath(…)` delle cartelle dell'applicazione.

**Test: 1321/1321** (+2) sul commit della correzione, **1350/1350** dopo averlo portato sopra §6.1-septuagies. Build
senza avvisi oltre NU1902/NU1903.

**Verifica sulla cartella reale.** Prima di tutto, copia di riserva dei tre file e di `crash.log`. Poi, attorno a due
`dotnet test` completi, fotografia di `%LocalAppData%\iscot-autotool`: nome, dimensione, data e SHA-256 di ogni file,
data di ogni cartella.
- Nessun file cambiato in nessuna delle due esecuzioni; i tre file identici alla riserva.
- Nessuna cartella `PatTests_CartellaDati_*` rimasta in `%TEMP%`.
- Per chi ripete la verifica: la data di una cartella letta da `Get-ChildItem` sulla cartella superiore può restare
  indietro di qualche decimo di secondo rispetto a `Get-Item` sulla cartella stessa, perché Windows aggiorna in
  ritardo la copia nell'indice. È la stessa modifica letta due volte, non una nuova: qui erano le 16:55–16:56, prima
  della seconda esecuzione.

⚠️ Non provata l'app vera: il percorso di produzione non cambia per costruzione (`RadiceSostitutiva` è impostata solo
dal progetto di test).

### 6.1-septuagies-bis Sprint 58 — Modulo Mail: Chiusura Ticket diretta e scadenze come macro di "Avaria Segnalata" ⭐⭐

> Il nome chiesto era «§6.1-septuagies-semel». Lo ha preso, pochi minuti prima, la correzione dei test qui sopra, quindi
> questa sezione usa il successivo libero. Tutti i riferimenti nel codice e nei test puntano a «§6.1-septuagies-bis».

**Richiesta, in tre fasi.**
1. Ispezione prima di modificare: pulsanti per flotta, tutti i testi automatici delle scadenze, come sono fatte le macro
   di "Descrizione Intervento".
2. Per tutte le flotte tranne la 1000 IF via i pulsanti d'azione e di scadenza: scegliere la flotta apre direttamente la
   "Chiusura Ticket". Alla 1000 IF restano solo "Chiusura Ticket" e "Scadenze Francesi", con la logica interna delle
   Scadenze Francesi intatta.
3. Nella Chiusura Ticket, macro per "Avaria Segnalata" con lo stesso stile, la stessa posizione e lo stesso inserimento
   di quelle di "Descrizione Intervento". Contenuto: i testi automatici delle scadenze di tutte le flotte tranne la 1000 IF.

**Fase 1 — com'era (commit 2a2d6d2).** Griglia di 8 flotte; ognuna apriva una sotto-vista in `trains/` con la scelta della
cartella (la più recente preselezionata), l'interruttore "Prefisso ND" (ETR700, ETR1000, ETR1001FH, 1000 IF) e i pulsanti:

| Flotta | Pulsanti |
|---|---|
| E404P (ETR500) | Chiusura Ticket · Scadenza 6 Mesi · Scadenza 12 Mesi · Scadenza V.I · Scadenza V.T · R2 (gestore vuoto) |
| ETR700 | Chiusura Ticket |
| ETR1000 | Chiusura Ticket · Scadenza 6 mesi · Scadenza 12 mesi · 3R1 (vuoto) |
| ETR1001FH | Chiusura Ticket · Scadenza 6/12 mesi (vuoti) |
| 1000 IF | Chiusura Ticket · Scadenza 6/12 mesi (vuoti) · Scadenze Francesi |
| ETR421 / ETR521 / ETR522 | nessuno ("Work in progress") |

Le sei scadenze con testo (E404P 6 mesi, 12 mesi, V.I, V.T; ETR1000 6 e 12 mesi) scrivevano in automatico **due** testi,
uno in "Avaria Segnalata" e uno in "Descrizione Intervento": ora sono, alla lettera, in `CatalogoMacroAvaria.Scadenze`.
Le macro di "Descrizione Intervento": nomi per treno da `shortcuts.json` (`ShortcutsManager`), testo da `GetMacroText`,
pulsante "Inserisci" non focalizzabile; il testo entra al cursore della casella attiva, riconosciuta dal `Tag`, e senza
casella attiva compare un avviso. **Segnaposto dinamici: nessuno.** L'unico è «XXX» di "Sost. Componente", da completare
a mano: le nuove macro entrano quindi anch'esse alla lettera.

**Fase 2 — la flotta apre la Chiusura Ticket.**
- `modules/email/FlotteEmail.cs` (nuovo): `FlottaEmail` (etichetta, `TrainType`, prefissi di cartella ed esclusioni,
  `HaPrefissoNd`, `Azioni`) e il catalogo `FlotteEmail`, con chiavi e prefissi **identici** a quelli che le sotto-viste
  passavano a `TrainViewHelper.LoadCartelle`. `ApreDirettamenteChiusuraTicket` = nessuna azione: vero per tutte tranne
  `Etr1000If`, che ha `["Chiusura Ticket", "Scadenze Francesi"]`.
- `EmailView.ApriFlotta`: Chiusura Ticket diretta (`TrainViewHelper.ApriChiusuraTicket`), oppure `ETR1000IFView`. Le due
  azioni sono proprietà sostituibili (`ApriChiusuraTicket`, `MostraVista`) per i test, dove un dialog modale non si apre.
  Lo XAML della griglia non è cambiato.
- `ChiusuraTicketDialog`, nuova intestazione: "Chiusura Ticket {flotta}", "Cartella selezionata" con la più recente della
  flotta (stessa ricerca di prima, ora `TrainViewHelper.TrovaCartelle`) e "Prefisso ND" solo dove c'era. Cambiare cartella
  ricostruisce i riquadri dalle locomotive della nuova cartella. Se c'è già qualcosa di scritto chiede conferma, e con «No»
  torna la cartella di prima. Aperta dalla sotto-vista I-F, cartella e ND scelti lì restano selezionati. Per un tipo di
  treno che non è una flotta l'intestazione è nascosta e il dialog funziona come prima.
- `ETR1000IFView`: tolti i due pulsanti vuoti "Scadenza 6/12 mesi"; "Scadenze Francesi" non è stata toccata.
- **Tolte sette sotto-viste**: `E404PView`, `ETR700View`, `ETR1000View`, `ETR1000FHView`, `ETR421View`, `ETR521View`,
  `ETR522View`. Tolto anche `TrainViewHelper.GenerateScadenzaEmailWithDialog`, che non aveva più chiamanti.
- ETR421, ETR521 ed ETR522, prima "Work in progress" senza pulsanti, ora aprono anch'esse la Chiusura Ticket, come
  richiesto per tutte le flotte tranne la I-F.

**Fase 3 — macro di "Avaria Segnalata".**
- Colonna di destra della Chiusura Ticket: "Avaria Segnalata" **sopra** "Descrizione Intervento", stessa riga
  (`InterventoRowStyle`), stesso pulsante (`InserisciBtnStyle`, non focalizzabile). Le due liste stanno in uno
  `ScrollViewer`, e i pulsanti finali in una riga propria: su schermi bassi le macro scorrono invece di finire sotto
  "Conferma e Apri Outlook".
- `dialogs/CatalogoMacroAvaria.cs` raccoglie le macro.
  - Scadenze con testi identici (avaria **e** intervento) diventano una macro sola.
  - La flotta compare nell'etichetta solo se lo stesso tipo di scadenza ha testi diversi fra flotte.
  - Risultato, 6 macro: «Scadenza 6 mesi · ETR500», «Scadenza 6 mesi · ETR1000», «Scadenza 12 mesi · ETR500»,
    «Scadenza 12 mesi · ETR1000», «Scadenza V.I», «Scadenza V.T».
  - Il suggerimento di ogni macro mostra entrambi i testi e le flotte.
  - Dalla §6.1-septuagies-quater ogni Chiusura Ticket mostra **solo le macro della sua flotta**, senza la flotta
    nell'etichetta (`CatalogoMacroAvaria.PerFlotta`).
- Meccanismo comune: `dialogs/InserimentoMacro.Inserisci`, estratto **senza cambiamenti** dal gestore di "Descrizione
  Intervento" e ora usato da entrambe le colonne. Comprende la regola dello spazio, che guarda la fine del testo e non il
  carattere prima del cursore. La casella si riconosce dal `Tag` ("Descrizione avaria…" / "Dettagli intervento…"); senza
  casella attiva l'avviso è «Seleziona prima la casella di testo 'Avaria Segnalata'…».
- ⚠️ **Scelta da conoscere:** i vecchi pulsanti scrivevano anche la "Descrizione Intervento". Per non perdere quei testi,
  una macro di avaria completa la "Descrizione Intervento" **dello stesso riquadro solo se è vuota**
  (`CatalogoMacroAvaria.CompletaIntervento`); un testo già scritto, anche a mano, non viene mai toccato. Se non si vuole,
  basta togliere quella chiamata in `BtnInserisciAvaria_Click`.

**Cosa non è cambiato.**
- `EmailService` non è stato toccato: oggetto, destinatari, allegati PDF, corpo con firma (§5.5), `info_ticket.json`
  (ponte verso EXCEL/Report Interventi e "Panoramica") e registro attività.
- Non sono stati toccati `DestinatariManager` né `shortcuts.json`. Le voci "Scadenza …", "R2" e "3R1" dei destinatari
  restano nella configurazione, irraggiungibili, come "Log Dump" in §5.10. Lo stesso vale per i rami "Scadenza 6/12 Mesi"
  di `BuildSubject`.
- ⚠️ **Conseguenza:** una scadenza fatta con le macro parte come Chiusura Ticket, con oggetto «CHIUSURA TICKET …» e i
  destinatari della voce "Chiusura Ticket". Non parte più come «Revisione semestrale/annuale …» con i destinatari della voce
  "Scadenza …". Le Scadenze Francesi della I-F sono invariate.

**Test: 1423/1423** (+73 rispetto ai 1350 di §6.1-septuagies-semel). Build della `.sln` senza avvisi oltre NU1902/NU1903.
- `FlotteEmailTests`: le otto flotte; tutte dirette tranne la I-F, che ha solo le due azioni; nessun pulsante di scadenza;
  chiavi, prefissi e ND come le vecchie sotto-viste; `DaTrainType`, compresa la vecchia chiave "ETR1000FH".
- `EmailViewFlotteTests` (WPF): otto pulsanti con `Style` esplicito; il clic su ogni flotta apre la Chiusura Ticket senza
  navigare; la I-F mostra `ETR1000IFView`, che ha solo "Chiusura Ticket" e "Scadenze Francesi".
- `ChiusuraTicketDialogTests` (WPF, LOG & DUMP temporanea, collezione dello stato globale, scorciatoie finte per non
  toccare `shortcuts.json`):
  - cartella più recente, locomotive, ND per flotta;
  - cartella e ND passati dalla I-F;
  - tipo sconosciuto; cambio cartella;
  - macro di avaria generate con lo **stesso oggetto `Style`** dei pulsanti di intervento, e sopra di esse.
- `CatalogoMacroAvariaTests`:
  - i sei testi copiati una seconda volta, come guardia;
  - nessun testo perso, nessun doppione, I-F esclusa;
  - etichette con e senza flotta;
  - completamento dell'intervento solo se vuoto.
- `InserimentoMacroTests`: spazio, a capo, cursore all'inizio, in mezzo e oltre la fine; testo alla lettera.
- `TrovaCartelleTests`: esclusioni ETR1000 contro I-F/FH, prefissi I-F, maiuscole, cartella più recente, nessuna cartella.

Finestra disegnata in un'immagine (1600×900 ETR700, 1366×700 E404P) con un test temporaneo poi cancellato: intestazione,
colonne e scorrimento come previsto. ⚠️ Non provato nell'app vera: il clic su "Inserisci" con il fuoco in una casella reale
(il fuoco da tastiera non si simula su una finestra non mostrata; il meccanismo è coperto da `InserimentoMacroTests`) e la
bozza in Outlook.

**Note per dopo, non fatte perché fuori richiesta.**
- Per ETR421, ETR521 ed ETR522, `GetMacroText` non ha testi: le macro di "Descrizione Intervento" inseriscono il **nome**
  della macro. Era già così, ma ora queste flotte arrivano alla Chiusura Ticket.
- In `BuildHtmlBody`, `targetTrains` contiene "ETR1000I-F" mentre la chiave della I-F è "ETR1000IF". La Chiusura Ticket
  della I-F quindi non mostra l'elenco LOG/DUMP: va verificato se è voluto.

### 6.1-septuagies-ter Sprint 59 — Nuova interfaccia in tutte le viste e i dialoghi rimasti (solo grafica) ⭐⭐

**Richiesta.** «Ora voglio che la nuova UI venga implementata in tutti i campi mancanti del programma». Ambito scelto
dall'utente: **solo grafica**. Ogni vista e dialog non ancora rifatto prende il tema del redesign (`core/Stili/Tema.xaml`):
card, colori, caratteri, pulsanti, intestazioni di pagina. Pagine, navigazione e funzioni restano come prima.

Restano fuori, come in §6.1-sexagies-bis (poi fatti tutti in §6.1-septuagies-quater):
- Interventi master-detail;
- anteprima dal vivo del Nuovo intervento;
- centro notifiche, palette Ctrl+K e tema scuro;
- SVILUPPO dentro la finestra principale.

**Regole seguite in ogni file.**
- Restano invariati: `x:Name`, gestori, binding, comandi e ordine dei pulsanti.
- Codice C# toccato in due soli punti, entrambi per i colori:
  - `CartelleView.ChkModificaSoftware_Changed` non imposta più il fondo di "Software Treno": lo fa un trigger su
    `IsReadOnly`;
  - `TrainViewHelper.SetNdCheckboxState` colora "ON/OFF" con `BrushPrimario`/`BrushTesto3`, con colori di riserva.
- Ogni `Button` ha uno `Style` esplicito: `Tema*`, oppure `BasedOn` uno `Tema*`. Spariti i `Style="{x:Null}"` di
  §6.1-sedecies: gli stili `Tema*` hanno un template proprio e non ritagliano le etichette.
- Tolti tutti gli effetti grafici pesanti:
  - i `DropShadowEffect` di EMAIL, DESTINATARI MAIL e DATABASE;
  - la `materialDesign:Card` di EXCEL, che disegnava un'ombra;
  - lo `ScaleTransform` 0.9 della Chiusura Ticket;
  - il `RenderTransform` delle tessere EMAIL.

  Nessuna animazione nuova.
- Emoji sostituite da glifi Segoe MDL2 (`TemaIcona`).
- Etichette cambiate:
  - «Conferma e Apri Outlook» → «Conferma e apri Outlook»;
  - «Copia dalla 1ª Locomotiva» → «Copia dalla 1ª locomotiva»;
  - «+ Aggiungi riga» e «- Rimuovi ultima» → icona più testo;
  - «+» e «✕» della Chiusura Ticket → glifi;
  - la casella «ND» di FILE E PDF → «Prefisso ND»;
  - «DESTINATARI MAIL» e «DATABASE» nella barra di SVILUPPO → «Destinatari mail» e «Database».

  Tutte le altre diciture sono identiche.

**Stili nuovi in `Tema.xaml`.**

| Chiave | Tipo | Uso |
|---|---|---|
| `BrushFlottaE404P` … `BrushFlottaEtr522` (8) | `SolidColorBrush` | Colori delle flotte del mockup, nei quadratini di EMAIL, I-F e VERIFICHE |
| `TemaTessera` | `Button` | Card cliccabile: quadratino col colore di `Background`, titolo (`Content`), sottotitolo (`Tag`, nascosto se nullo), freccia |
| `TemaInterruttore` | `CheckBox` | Interruttore 36×20 senza ombra ("Prefisso ND") |
| `TemaCampoPassword` | `PasswordBox` | Come `TemaCampo` |
| `TemaCampoMultiriga`, `TemaCampoSolaLettura` | `TextBox` | Varianti di `TemaCampo` |
| `TemaCombo`, `TemaData`, `TemaCasella` | `ComboBox`, `DatePicker`, `CheckBox` | `BasedOn` gli stili MaterialDesign (`MaterialDesignOutlinedComboBox`, `…OutlinedDatePicker`, `MaterialDesignCheckBox`) con misure e colori del tema |
| `TemaRiquadro` | `Border` | Riquadro grigio chiaro (anteprime del Nuovo intervento) |
| `TemaGriglia`, `TemaIntestazioneGriglia`, `TemaCellaGriglia` | `DataGrid` e parti | `BasedOn` MaterialDesign: righe alterne, solo linee orizzontali, intestazioni grigie |
| `TemaSchede`, `TemaLinguetta` | `TabControl`, `TabItem` | Linguette sottolineate in blu (PASSAGGIO CONSEGNE) |

I `BasedOn` verso le chiavi MaterialDesign si risolvono perché `Tema.xaml` è caricato dopo i dizionari MaterialDesign,
sia in `App.xaml` sia in `AmbienteWpfTest`.

**File rifatti.**

| File | Cosa cambia |
|---|---|
| `modules/cartelle/CartelleView.xaml(.cs)` | "Nuovo intervento": card "Dati dell'intervento" e "Anteprima"; "Software Treno" grigio quando è in sola lettura. |
| `modules/pdf/PdfView.xaml` | "File e PDF": una card con `Expander` per cartella madre; Prefisso ND, Apri e Rinomina nell'intestazione; NC in rosso. |
| `modules/email/EmailView.xaml` | Griglia 4×2 di `TemaTessera` col colore della flotta e le azioni come sottotitolo: stessi 8 pulsanti, stesso ordine e gestori. |
| `modules/email/trains/ETR1000IFView.xaml`, `TrainViewHelper.cs` | "Indietro", titolo col colore della flotta, card cartella/ND, card "Azioni" (`GrigliaAzioni`) con due tessere. |
| `modules/email/dialogs/ChiusuraTicketDialog.xaml` | Intestazione in una card; una card per locomotiva; riquadri avviso col bordo blu quando hanno il fuoco; macro in una card a destra. |
| `modules/excel/ExcelView.xaml` | Intestazione con i quattro pulsanti; card delle sezioni a sinistra e card dei dati a destra; campi importanti in arancio tenue. |
| `modules/verifiche/VerificheView.xaml` | Riassunto e tabelle per flotta in card col colore della flotta; badge a pillola; colori delle variazioni nei toni del tema. |
| `modules/passaggio_consegne/PassaggioConsegneView.xaml` | Linguette `TemaSchede`; quattro card numerate (dati del turno, attività richieste, dettaglio interventi, non svolti); -4/+4 accanto alle ore. |
| `modules/passaggio_consegne/StatoTurnoDialog.xaml` | Le tre scelte nei toni di stato: verde, arancio, rosso. |
| `modules/verifiche/CognomeDialog.xaml`, `modules/sviluppo/PasswordSviluppoDialog.xaml` | Campo e pulsanti del tema; lucchetto nel dialog della password. |
| `core/Dialogs/RenamePreviewDialog.xaml` | `TemaGriglia` in una card, nomi a spaziatura fissa. |
| `modules/home/HealthCheckPathsDialog.xaml` | `TemaGriglia`, badge di stato a pillola; colonna "Stato" da 140 a 170, altrimenti «ACCESSO NEGATO» veniva tagliato. |
| `modules/home/rete/ImpostazioniReteDialog.xaml` | Campi, avvisi e pulsanti del tema. |
| `modules/destinatari_mail/DestinatariMailView.xaml`, `RubricaDialog.xaml` | Una card per treno, pulsante "Rubrica" con icona, ricerca con lente. `AvvisoModificaEsterna` ora è un `Border` (il codice ne cambia solo la `Visibility`). |
| `modules/database/DatabaseView.xaml` | Barra degli strumenti in una card, tabella `TemaGriglia`; "Elimina Riga" rosso, "Salva Modifiche" primario. |
| `core/Stili/FinestraApplicazione.xaml`, `modules/sviluppo/SviluppoWindow.xaml` | Barra in alto bianca nei colori del tema, marchio "Sviluppo" a sinistra, pulsanti con icona. `FinestraApplicazioneStyle` prende sfondo e carattere del tema; gli stili della barra servono ormai solo a SVILUPPO. |
| `core/Controls/ProgressOverlay.xaml` | Messaggio in una card bianca al centro, rotella blu, fondo grigio semitrasparente. |
| `main/UpdateSplashWindow.xaml` | Colori e carattere del tema. |

**Verifica.**
- Build della `.sln`: 0 errori, avvisi solo NU1902/NU1903.
- **Test: 1423/1423**, nessun test nuovo: il cambiamento è solo grafico. Passano con lo XAML nuovo i test esistenti su:
  - pulsanti delle flotte;
  - Chiusura Ticket;
  - `ImpostazioniReteDialog`;
  - pulsanti di SVILUPPO.
- Controllo a vista: 20 schermate disegnate in PNG da un test temporaneo, poi cancellato insieme alle immagini.
  - Il test lavora sulla cartella dati temporanea, quindi le viste sono senza dati.
  - SVILUPPO, password e splash sono caricati dallo XAML senza icona. Nei test `pack://application:,,,/Resources/app_icon.ico`
    non si risolve, perché l'"application" è l'host dei test.
- ⚠️ Non provato nell'app vera:
  - hover e fuoco;
  - la rotella animata, che in un'immagine ferma non si vede;
  - le viste piene di dati reali;
  - la finestra SVILUPPO aperta davvero.

**Note per dopo, non fatte perché fuori richiesta.**
- EXCEL: il pulsante "Indietro" della card dei dati non ha né gestore né comando. Era già così.
- Le due note di §6.1-septuagies-bis restano aperte: `GetMacroText` senza testi per ETR421/521/522, e "ETR1000I-F" in
  `BuildHtmlBody`.

### 6.1-septuagies-quater Sprint 60 — Il resto del mockup: Interventi a pannello unico, Sviluppo nella finestra, Ctrl+K, notifiche, tema scuro ⭐⭐⭐

**Richiesta.** «Ok ora implementa il resto del mockup» (`UI_Redesign_Preview.html`), dopo la sola grafica di
§6.1-septuagies-ter. Chiude l'elenco "Restano per le fasi successive" di §6.1-sexagies-bis. I pezzi sono sette:
1. SVILUPPO dentro la finestra;
2. anteprima dal vivo del Nuovo intervento;
3. Interventi a pannello unico con schede (PDF, Email, Excel e rete riuniti);
4. ricerca rapida Ctrl+K;
5. centro notifiche;
6. pallino dei percorsi Hitachi su Impostazioni;
7. tema scuro.

#### 1. SVILUPPO è una pagina della finestra principale

- Sostituisce la finestra separata di §6.1-quinquagies-bis.
- La voce "Sviluppo" della barra laterale (lucchetto) apre `SviluppoView`. Senza password la pagina mostra un campo; la
  password giusta (`AccessoSviluppo`) sblocca DESTINATARI MAIL e DATABASE in due linguette.
- `SbloccoSviluppo` (nuovo) tiene lo stato. `ShellViewModel.ImpostaSezione` lo **ri-blocca appena si lascia la
  pagina**: la password si chiede a ogni ingresso, come quando era una finestra.
- Tolti `SviluppoWindow`, `PasswordSviluppoDialog`, `ModuloSviluppo` e i loro test.

#### 2. Nuovo intervento: anteprima dal vivo

- `PianoNuovoIntervento` (nuovo, funzioni pure) calcola i nomi che "Crea cartelle" userà: cartella madre, sottocartelle
  SR… LOG/DUMP, file della scadenza Francia. Li usano **sia l'anteprima sia la creazione**, quindi l'anteprima mostra
  esattamente ciò che verrà creato.
- `CartelleView` è riscritta come nel mockup:
  - flotte a pillola col colore della flotta (`ColoreFlottaConverter`, nuovo);
  - sezioni numerate;
  - interruttori LOG/DUMP con etichetta (`TemaInterruttore`);
  - card "Anteprima" a destra, che si aggiorna mentre si scrive, con i controlli (spunta verde, avviso giallo).

#### 3. Interventi: un pannello unico con quattro schede

La pagina Interventi (`HomeView`) riunisce le vecchie pagine FILE E PDF, EMAIL ed EXCEL e le azioni di rete della HOME.

**Lista a sinistra:**
- ricerca per treno, ticket, loco, software o tecnico;
- filtri a pillola per flotta;
- per ogni intervento: età, riassunto, tacche dell'avanzamento e prossimo passo;
- ordine: prima il più vecchio.

**Dettaglio a destra:**
- intestazione con i dati letti dai nomi delle cartelle (`DatiIntervento`, nuovo);
- percorso copiabile;
- pipeline dei 5 passi di `AvanzamentoIntervento` (un clic apre la scheda del passo);
- menu "Modifica": Cambia numero ticket, Porta la data a oggi, Annulla ultima rinomina, Elimina intervento.

| Scheda | Contenuto |
|---|---|
| File e PDF | Sottocartelle con lo stato ZIP; i PDF con il nuovo nome già calcolato da `PdfRenamePlanner`, NC per riga, Prefisso ND, "Rinomina PDF". |
| Email | Chiusura Ticket della flotta (stesso `TrainViewHelper.OpenChiusuraTicketDialog`), scadenze francesi per la 1000 I-F, Prefisso ND. |
| Report Excel | `SchedaReportView` (nuova): la sezione del report giusta per l'intervento, scelta da `ExcelViewModel.SezionePerCartella`. |
| Archivio e rete | "Crea N ZIP" e "Invia N ZIP" con lo stato di ogni zip (da creare, creato, sul server); "Elimina intervento". |

**Comportamento:**
- La barra laterale tiene File e PDF, Email e Report Excel come **sottovoci di Interventi**: aprono la scheda e restano
  accese insieme alla voce madre (`MainWindow.SincronizzaSottovoci`).
- `DettaglioIntervento` (nuovo) legge la cartella **fuori dal thread UI**. Un contatore di versione scarta le letture
  superate; le pagine dei PDF stanno in una cache per (percorso, ultima modifica).
- Dopo "Invia in rete" la lista si rilegge (`ReloadAndPreserveStateAsync`): il registro degli invii non è in LOG & DUMP e
  nessun watcher lo vede.
- "Annulla ultima rinomina" annulla anche le rinomine dei PDF (`RenamerLog.UndoLastBatch` con `PdfRename`).
- Sotto i 1000 px di larghezza (`HomeView.LarghezzaStretta`) la pagina si stringe: lista più sottile, pulsanti sotto il
  testo, linguette senza icona su una riga sola, pipeline coi soli numeri, card di "Archivio e rete" una sotto l'altra.
- `ExcelViewModel` non apre più un report all'avvio: aspetta che una scheda lo chieda (`MostraIntervento`).

Tolti `PdfView`, `EmailView`, `ETR1000IFView`, `ExcelView` e `EmailViewFlotteTests`, più gli helper di `TrainViewHelper`
che li servivano (`LoadCartelle`, `NavigateBack`, `ApriChiusuraTicket`). Le scadenze francesi stanno in
`TrainViewHelper.ApriScadenzeFrancesi`, la rinomina in `RinominaPdf` (nuovo). Spariscono le sezioni `FilePdf`, `Email` e
`ReportExcel` di `SezioniShell`.

#### 4. Ricerca rapida (Ctrl+K)

La barra "Cerca" al centro dell'intestazione, o Ctrl+K da qualunque pagina, apre un riquadro con quattro gruppi:

| Gruppo | Voci |
|---|---|
| VAI A | Le pagine. |
| AZIONI | Nuovo intervento, Verifica percorsi Hitachi, Impostazioni connessione di rete, Annulla ultima rinomina. |
| INTERVENTI | Quelli aperti, con ticket e loco. |
| AZIONI RAPIDE | Chiusura Ticket di un intervento; i PDF da rinominare, che aprono la scheda File: la rinomina resta un clic dell'utente dopo aver visto i nomi. |

- Tutte le parole scritte devono comparire, in qualunque ordine, fra etichetta, dettaglio e gruppo
  (`RicercaRapida.Filtra`); al massimo 30 risultati.
- Frecce, Invio ed Esc funzionano; il mouse evidenzia e apre.
- Le voci si rileggono a ogni apertura (`MainWindow.VociRicerca`).
- `HomeViewModel.ApriIntervento` azzera ricerca e filtro della lista se nascondono l'intervento scelto. Lo usano anche la
  Panoramica e le notifiche.

#### 5. Centro notifiche (campanella)

- `core/Notifiche/CentroNotifiche` (nuovo, `Predefinito`) tiene le ultime 50 notifiche della sessione, lette e non lette.
  Non salva nulla: riparte vuoto a ogni avvio.
- Pallino rosso sulla campanella col numero delle non lette ("9+" oltre nove). Il pannello si apre a destra.
- Le notifiche sono **le stesse degli avvisi di Windows**: `App.Notifica` le manda a entrambi. Sorgenti:
  - variazioni delle Verifiche;
  - treni con verifiche entrati in cantiere;
  - Realtime scaricato da Outlook;
  - ZIP inviati in rete (solo nel centro);
  - problemi nuovi nei percorsi Hitachi (solo nel centro).
- Un clic apre il punto giusto, dal centro come dall'avviso di Windows: un solo `MainWindow.ApriDaNotifica`, che
  sostituisce il vecchio `App.OnNotificaCliccata`. Il clic sull'avviso di Windows segna letta anche la voce del centro.
- Per le notifiche senza un evento del bus, la destinazione è un `DestinazioneNotifica(sezione, percorso)`.
- "Programma aggiornato" del mockup non c'è: il programma oggi non sa di essere appena stato aggiornato.

#### 6. Percorsi Hitachi: il pallino su Impostazioni

- `StatoPercorsiHitachi` (nuovo) ricorda l'ultima verifica di `PathHealthCheckService`.
- La verifica gira **da sola una volta, 20 s dopo l'avvio**, fuori dal thread UI (`App.ControllaPercorsiHitachiAsync`).
  Gira di nuovo a ogni "Verifica percorsi" dell'utente.
- ⚠️ **Quasi in sola lettura.** Se `verifiche_paths.json` manca, `VerifichePathsManager.LoadConfig` lo crea con i valori
  predefiniti, come ha sempre fatto alla prima "Verifica Eseguita" o "Verifica percorsi". Con la verifica dell'avvio il
  file nasce 20 s dopo il primo avvio (visto nella prova della 2.0.16). Nient'altro viene scritto.
- Il pallino sulla voce Impostazioni è giallo con soli avvisi, rosso con errori o accesso negato.
- La card "Percorsi Hitachi" ha una riga di stato, ad esempio «1 avviso · controllati alle 08:12».
- Problemi **nuovi** finiscono anche nel centro notifiche, non negli avvisi di Windows.

#### 7. Tema scuro

- Pulsante luna/sole nell'intestazione, accanto alla campanella. La scelta si salva in `tema.json` nella cartella dati
  ed è applicata all'avvio prima della finestra (`GestoreTema.ApplicaPreferenza`).
- `core/Stili/TemaScuro.xaml` (nuovo) ridefinisce i colori di `Tema.xaml` con i valori `[data-theme=dark]` del mockup.
  Restano uguali i colori delle flotte, i pallini di stato e la barra laterale. `GestoreTema` lo aggiunge in coda ai
  dizionari dell'applicazione o lo toglie, e passa MaterialDesign al tema base scuro con `PaletteHelper` (tendine di
  ComboBox e DatePicker).
- ⚠️ **Perché funziona: tutti i colori `Brush*` nello XAML sono `DynamicResource`** (559 riferimenti in 22 file, prima
  `StaticResource`). **Ogni colore nuovo va scritto `{DynamicResource Brush…}`**: uno `StaticResource` resta chiaro nel
  tema scuro. Gli stili (`Tema*`) restano `StaticResource`.
- Colori che prima erano fissi e ora sono del tema: `BrushVelo` (velo di `ProgressOverlay`) e `BrushEvidenzaAggiunta`,
  `…AggiuntaPiena`, `…Rimossa` (variazioni di VERIFICHE, anche nell'animazione del code-behind).
- I convertitori che leggono un colore dal codice (`ColoreFlottaConverter`, `LivelloStatoBrushConverter`) usano solo
  colori uguali nei due temi.

#### 8. Macro di "Avaria Segnalata" divise per flotta

Richiesta successiva: «questi dividimeli per flotte, non li far comparire tutti insieme». La Chiusura Ticket mostra solo
le scadenze della flotta aperta (`CatalogoMacroAvaria.PerFlotta`, usato da `ChiusuraTicketDialog.PopulateAvariaShortcuts`):

| Flotta | Macro di "Avaria Segnalata" |
|---|---|
| E404P (i testi dell'ETR500) | Scadenza 6 mesi, Scadenza 12 mesi, Scadenza V.I, Scadenza V.T |
| ETR1000, ETR1001FH, ETR1000 I-F | Scadenza 6 mesi, Scadenza 12 mesi (i testi dell'ETR1000) |
| Tutte le altre | Nessuna: la sezione sparisce (`SezioneMacroAvaria`), restano le macro di "Descrizione Intervento" |

- Le etichette non ripetono più la flotta. Il suggerimento del pulsante mostra ancora i due testi e la flotta.
- Il legame flotta di EMAIL → flotta del catalogo è in `CatalogoMacroAvaria.NomiFlotta`: l'E404P è l'ETR500. Una flotta
  che riceve scadenze nuove va aggiunta lì.
- Solo con una flotta sconosciuta, cioè mai dall'applicazione, compaiono tutte, con la flotta nell'etichetta.
- ETR1001FH ed ETR1000 I-F usano le macro dell'ETR1000, per scelta dell'utente («Usa la stessa macro dei 1000»): i
  loro vecchi pulsanti 6/12 mesi non scrivevano nulla (§6.1-septuagies-bis). Le "Scadenze Francesi" della I-F restano a
  parte, nella scheda Email.

#### Altro

- Stili nuovi in `Tema.xaml`:
  - `TemaPulsanteIcona` (pulsante quadrato con glifo);
  - `TemaTasto` (un tasto scritto nel testo, "Ctrl K");
  - `TemaPulsanteRicerca` (la barra "Cerca").
- La barra di stato ritaglia le sue voci (`ClipToBounds`): a 1000 px finivano sotto "In background con la X".

#### File

| File | Ruolo |
|---|---|
| `modules/sviluppo/SbloccoSviluppo.cs`, `SviluppoView.xaml(.cs)` (nuovi) | Pagina SVILUPPO con sblocco. |
| `modules/cartelle/PianoNuovoIntervento.cs` (nuovo), `CartelleView.xaml(.cs)` | Nomi del Nuovo intervento e anteprima dal vivo. |
| `core/Converters/ColoreFlottaConverter.cs` (nuovo) | Colore della flotta da tipo o nome di cartella. |
| `modules/home/DatiIntervento.cs`, `PassoVista.cs`, `DettaglioIntervento.cs` (nuovi) | Dati dai nomi, passi della pipeline, contenuto delle quattro schede. |
| `modules/home/HomeView.xaml(.cs)`, `HomeViewModel.cs`, `PendingMaintenanceModel.cs` | Pagina Interventi a pannello unico. |
| `modules/excel/SchedaReportView.xaml(.cs)` (nuovi), `ExcelViewModel.cs` | Scheda Report Excel. |
| `modules/pdf/RinominaPdf.cs` (nuovo) | Rinomina dei PDF fuori dalla UI. |
| `modules/email/FlotteEmail.cs`, `trains/TrainViewHelper.cs` | `FlotteEmail.DaCartella`, `ApriScadenzeFrancesi`. |
| `main/RicercaRapida.cs` (nuovo) | Ricerca Ctrl+K. |
| `core/Notifiche/CentroNotifiche.cs` (nuovo) | Centro notifiche, `IconeNotifica`, `DestinazioneNotifica`. |
| `modules/home/StatoPercorsiHitachi.cs` (nuovo), `HealthCheckPathsDialog.xaml.cs` | Ultima verifica dei percorsi. |
| `core/GestoreTema.cs`, `core/Stili/TemaScuro.xaml` (nuovi) | Tema scuro. |
| `main/MainWindow.xaml(.cs)`, `ShellViewModel.cs`, `App.xaml.cs` | Intestazione nuova, sottovoci di Interventi, ricerca, pannello notifiche, tema all'avvio, verifica Hitachi all'avvio. |
| `modules/impostazioni/ImpostazioniView.xaml` | Riga di stato dei percorsi Hitachi. |
| 22 file `.xaml` | `StaticResource Brush…` → `DynamicResource Brush…`. |

**Test nuovi:**
- `SbloccoSviluppoTests`, `PianoNuovoInterventoTests`, `ColoreFlottaConverterTests`;
- `InterventiTests` (`FlottaEmail.DaCartella`, `SezionePerCartella`, `DatiIntervento.DaNomi`, ricerca e filtro della
  lista, `DettaglioIntervento` su una cartella temporanea);
- `HomeViewLayoutTests` riscritto (titolo, schede, menu Modifica, nessun pulsante fuori dal bordo a 1300/1000/764 px);
- `CentroNotificheTests`, `RicercaRapidaTests`, `StatoPercorsiHitachiTests`;
- `CatalogoMacroAvariaTests` e `ChiusuraTicketDialogTests`: macro per flotta, ETR1001FH e I-F con quelle dell'ETR1000,
  sezione nascosta per l'ETR700;
- `GestoreTemaTests`: preferenza, dizionario aggiunto una volta e tolto, ogni chiave scura esiste nel chiaro;
- `ShellViewModelTests`: Sviluppo che si ri-blocca, campanella.

**Verifica.**
- Build della `.sln`: 0 errori, avvisi solo NU1902/NU1903.
- **Test: 1530/1530** (+107 rispetto ai 1423 di §6.1-septuagies-ter, 7 per le macro divise per flotta). Tre test che
  cercano `iscot-autotool.sln` risalendo dalla cartella di build (`SoloAggiuntaSorgentiTests`,
  `DestinatariManagerRecipientUpdateTests.FileDiEsempio…`) falliscono con una build fuori dal repository
  (`--artifacts-path` altrove): passano con la build dentro il repository.
  `DebouncerTests.UnaRafficaDiSegnaliProduceUnaSolaEsecuzione` dipende dai tempi: è fallito una volta con la macchina
  carica e passa rilanciato.
- Controllo a vista su PNG disegnati da un test temporaneo, poi cancellato insieme alle immagini:
  - Interventi a 1240 e 764 px, schede File, Email e Archivio;
  - la cornice con notifiche, ricerca, ricerca senza risultati e a 1000 px;
  - Panoramica, Interventi, Impostazioni, Nuovo intervento, ricerca e Verifiche nel tema scuro.

  Il test usa una cartella LOG & DUMP temporanea con interventi inventati.
- ⚠️ Non provato nell'app vera:
  - rinomina, Chiusura Ticket, ZIP e invio dal pannello nuovo;
  - Ctrl+K e Esc con il fuoco dentro le viste;
  - il clic sugli avvisi di Windows;
  - la verifica Hitachi dell'avvio sui percorsi veri;
  - il cambio di tema con dialoghi aperti.

**Note per dopo, non fatte perché fuori richiesta.** Restano aperte le due note di §6.1-septuagies-bis: `GetMacroText`
senza testi per ETR421/521/522, e "ETR1000I-F" in `BuildHtmlBody`.

### 6.1-septuagies-quinquies Release di produzione 2.0.16: redesign completo, Interventi a pannello unico, Mail diretta, Passaggio consegne dal Realtime

**Richiesta.** «rilascia la nuova versione»: distribuire §6.1-septuagies, §6.1-septuagies-bis, §6.1-septuagies-ter e
§6.1-septuagies-quater. Commit:
- `2a2d6d2` (Passaggio consegne dal Realtime), `48d1cf1` e `57c2bb0` (test fuori dalla cartella dati reale): già su
  `origin/main` prima della release;
- `2fa0f0b` (Modulo Mail): fatto prima, mai spinto;
- `552a8d5`: grafica nuova, resto del mockup, macro per flotta, con test e documentazione;
- `c00235f` (`Update 2.0.16`): solo `<Version>`.

**Prima del commit**, repository pubblico, sulle righe aggiunte (stampati solo conteggi):
- nessun indirizzo diverso da `@example.*`/`@esempio.*`;
- nessun percorso utente reale, nessun dominio aziendale;
- nessuno dei 7 cognomi dei destinatari né dei 15 della rubrica condivisa.

**Procedura** come §6.1-sexagies-novies:
- `<Version>` a **2.0.16**;
- `dotnet clean`, build della `.sln` senza avvisi oltre NU1902/NU1903;
- `dotnet test` dentro il repository → **1530/1530**, cartella dati reale non toccata;
- commit, **poi** `dotnet publish` (`ProductVersion` `2.0.16+c00235fc…` = commit taggato), `.pdb` rimosso;
- `PersonalAutomationTool.exe`: **99 159 180 byte** (+153 KB), sha256
  `0c708e9cd43890f992350baf4738891174bf2c070cf0884b46c8084a9ea1e57a`.

**Contenuto del pacchetto.** ⚠️ Il pacchetto è **compresso** (`EnableCompressionInSingleFile`): una ricerca sui byte
grezzi dell'`.exe` non trova nulla, nemmeno i testi dell'app, e non prova niente. Va letto il formato single-file e
decompresso ogni file (Deflate), cercando sia testo ASCII sia UTF-16 (le stringhe delle DLL). Fatto con un piccolo script
PowerShell (firma del bundle, intestazione v6, manifest; script tenuto fuori dal repository):
- 277 file, come la 2.0.15; `train_software.db` c'è come sempre, nessun `emails.db` né `destinatari*`;
- un solo indirizzo `@example`, nessun indirizzo vero;
- solo falsi positivi: algoritmi SSH (`…@openssh.com`, `…@libssh.org`) e byte casuali.

**Prova del pacchetto definitivo.** L'app dell'utente era chiusa (controllato con `Get-Process`) e Outlook chiuso. Ho
avviato una copia `ProvaRelease.exe` (nome diverso, quindi senza controllo degli aggiornamenti) e l'ho chiusa con
`Stop-Process` sul suo PID dopo ~40 s.
- Finestra principale in **4,1 s**; risponde; CPU 0,03 s in 10 s a riposo, 7,1 s in tutto; 214 MB.
- Catturata con `PrintWindow` (dopo `SetProcessDPIAware()`): Panoramica con la grafica nuova, ricerca "Ctrl K",
  campanella con 1 notifica e pallino arancione su Impostazioni (la verifica Hitachi dell'avvio ha trovato avvisi),
  Interventi con le sottovoci, `v2.0.16` nella barra di stato. L'immagine, con dati veri, è stata cancellata.
- **Effetti:**
  - `crash.log` invariato; nessun processo rimasto;
  - `realtime_outlook.log`: una riga `OutlookNonDisponibile`;
  - `verifiche_paths.json` creato con i valori predefiniti dalla verifica Hitachi dell'avvio (non esisteva): vedi la
    nota ⚠️ in §6.1-septuagies-quater.

**Pubblicazione.**
- `git push origin main`, tag annotato `v2.0.16` su `c00235f`, `gh release create --verify-tag` (token di `gh`
  raggiungibile da questa sessione).
- Note di rilascio: Interventi in un'unica pagina, Chiusura Ticket diretta con i testi delle scadenze per flotta,
  Passaggio consegne dal Realtime, interfaccia (anteprima, Ctrl+K, notifiche, percorsi Hitachi, tema scuro, Sviluppo).
- Verificato dall'API pubblica senza credenziali:
  - `draft: false`, `prerelease: false`, restituita da `/releases/latest`;
  - asset con dimensione e digest identici al file locale;
  - download anonimo (HTTP 200) con la stessa impronta.

**Fuori dal repository, sullo stesso PC.** I destinatari della Chiusura Ticket E404P sono stati cambiati nel solo
`destinatari.json` locale, su richiesta dell'utente. Il `destinatari_predefiniti.json` condiviso su SharePoint ha ancora
quelli vecchi: gli altri PC li tengono finché non si aggiunge una voce in «aggiornamenti» (§6.1-sexagies-quinquies).

⚠️ Non verificati:
- l'aggiornamento effettivo 2.0.15 → 2.0.16 sui PC dei tecnici (avviene alla prossima apertura dell'app);
- nel pacchetto definitivo: rinomina, Chiusura Ticket, ZIP e invio dal pannello Interventi; Ctrl+K e tema scuro a mano;
  il Realtime con Outlook aperto.

### 6.1-septuagies-sexies Cantieri: `IMC AV Milano` e `IMC Fiorenza` separati (ramo `feature/cantieri`) ⭐⭐⭐

**Richiesta.** Un secondo cantiere, `IMC Fiorenza`, accanto a `IMC AV Milano`, scelto da una ComboBox sempre in vista e
ricordato in `app_prefs.json` (primo avvio: Milano). Vincolo: i due cantieri non condividono nulla salvo i database
(§5.11). Fiorenza parte vuota e si costruirà un pezzo alla volta. Turni di Fiorenza: 1° 09:00–18:00, 2° 22:00–06:00.
Il progetto completo, con l'audit e le decisioni, è in **`DESIGN_CANTIERI.md`**; qui solo il riassunto.

**Blocchi** (commit separati sul ramo, non ancora su `main` né rilasciati):
- **2** (`9546cde`): `core/Cantieri/`:
  - `SiteId`, `DefinizioneCantiere`/`CatalogoCantieri`, `TurnoCantiere` (anche a cavallo della mezzanotte);
  - `PercorsiCantiere`, `AppPrefsStore`, `ContestoCantiere`, `CantiereManager`;
  - `MigrazioneCantieri`: i 12 file di Milano copiati con verifica SHA-256 in `sites\imc_av_milano\`, mai sovrascritti,
    nessuna cancellazione, marcatore `.migrazione.json`.
- **3** (`5e9fc92`): servizi di Milano accesi e spenti dal cantiere attivo (`main/ServiziCantieri.cs`), cioè
  sorveglianza della configurazione e di LOG & DUMP, tabulato REALTIME, Realtime da Outlook, VERIFICHE (ora
  sospendibile) e percorsi Hitachi. Inoltre: eventi con `SiteId` e barriera nel bus, operazioni che bloccano il cambio.
- **4** (questo commit):
  - ComboBox al posto della scritta fissa sotto il nome dell'app (`main/SelettoreCantiere.cs`);
  - titolo, tooltip dell'icona di sistema, sezioni della barra laterale, barra di stato, Ctrl+N/Ctrl+K e turno in corso
    (orologio della cornice, `core/OrologioCornice.cs`) del cantiere attivo;
  - prime pagine di Fiorenza (`modules/fiorenza/`): Panoramica "in allestimento"; Impostazioni senza le schede di Milano;
    Sviluppo con Database condiviso e destinatari vuoti;
  - notifiche con prefisso `[IMC AV Milano]`/`[IMC Fiorenza]` e clic che cambia prima cantiere;
  - viste di Milano in memoria che non rileggono LOG & DUMP con Fiorenza attiva.

**Cambio a caldo** (DESIGN_CANTIERI.md §7.5):
1. rifiutato se nel cantiere lasciato è in corso un'operazione (ZIP, invio in rete, Scrivi report, rinomine,
   spostamento LOG & DUMP…), con un messaggio che la nomina e la ComboBox che torna indietro;
2. altrimenti si fermano i servizi del vecchio cantiere e si pubblica `CantiereCambiato`;
3. partono i servizi del nuovo e la scelta si salva in modo atomico;
4. se la pagina aperta non esiste nel nuovo cantiere si apre la sua pagina iniziale.

**Test.** Suite da 1530 a 1666, tutti verdi, build a 0 warning di codice. I test non toccano la cartella dati vera.
Alcuni casi:
- cambio a caldo con la sorveglianza vera;
- avvio su Fiorenza senza servizi di Milano;
- la finestra principale vera, mai mostrata: avvio su Fiorenza, clic su una notifica di Milano, ritorno dalla ComboBox.
Per costruire `MainWindow` nei test, `AmbienteWpfTest` registra uno stile vuoto con la chiave `FinestraApplicazioneStyle`:
lo stile vero imposta un'icona con un URI che nei test punta all'host dei test.

**Provato a schermo** (build Debug, cartella dati vera del PC di sviluppo):
- migrazione al primo avvio: 7 file copiati in `sites\imc_av_milano\` con il marcatore, originali alla radice intatti;
- cambio dalla ComboBox e dalla barra di stato, andata e ritorno, con titolo, sezioni, turno e voci di stato;
- clic, con Fiorenza attiva, su una notifica `[IMC AV Milano]` della campanella: torna su Milano e apre Impostazioni;
- scelta ricordata in `app_prefs.json`, nessun file creato per Fiorenza, `crash.log` senza errori.

La prova ha trovato due difetti, che i test non vedevano:
- **ComboBox ridotta a "I…"**: il ToggleButton del suo modello prendeva lo stile implicito di MaterialDesign, che lo
  fissa a 34 px (§5.9: ogni pulsante nuovo vuole `Style="{x:Null}"` o uno stile `Tema*`, anche dentro un
  `ControlTemplate`). Ora c'è un test che misura il testo con la finestra vera;
- **turni di Milano tagliati nell'elenco**: ora vanno a capo.

⚠️ Non verificati:
- il clic sull'avviso di Windows (non sulla campanella) con l'altro cantiere attivo;
- la migrazione sul PC di un tecnico (avviene al primo avvio della versione che la contiene).

### 6.1-septuagies-septies Siti a «zero condivisione»: Blocchi 1–2 (ramo `feature/cantieri`) ⭐⭐⭐

**Richiesta.** `IMC AV Milano` e `IMC Fiorenza` non devono condividere nulla (§5.11): una shell neutra e un sito per
cartella, con database, profilo, configurazioni, Event Bus e servizi propri. Supera la «separazione salvo i database» della
voce precedente. Audit, albero dei progetti, decisioni e piano dei blocchi sono in **`AUDIT_SITI.md`**; qui solo il
riassunto.

**Blocco 1 (audit).** Decisioni del committente:
- database di Fiorenza nuovo e minimo (`flotte`, `treni`, `indirizzi_email`);
- un profilo per sito, copiato una volta alla migrazione.

**Blocco 2 (shell e contratto, `AUDIT_SITI.md` §10).**
- Nuovo progetto `PersonalAutomationTool.Shell`:
  - `ISiteModule`, `ISiteHost`, `GestoreSiti`, `ContestoServizi`;
  - `global_prefs.json`, finestra, ComboBox, notifiche, tema, helper tecnici.
- Nell'host:
  - `Composizione/SiteRegistry.cs`;
  - `siti/imc_av_milano/`: il modulo di Milano, con i 7 servizi in background tolti da `App`;
  - `siti/imc_fiorenza/`.
- Eliminati `CantiereManager`, `AppPrefsStore`, la barriera degli eventi e `main/ServiziCantieri.cs`.

**Test.** Da 1666 a 1662, tutti verdi, build a 0 warning di codice. Due test resi stabili sotto carico:
- `MainWindowSitiTests.CambioRifiutato_TuttoComEra` falliva 2 volte su 3 con la suite intera e mai da solo. Ora, come
  nell'app vera, la scelta nella ComboBox arriva dopo che la coda WPF lasciata dall'avvio si è svuotata. In caso di errore
  il messaggio descrive ComboBox, selettore e diario del sito;
- `DebouncerTests.UnaRafficaDiSegnaliProduceUnaSolaEsecuzione` ora misura le pause vere fra i segnali.

**Provato a schermo** (build Debug, cartella dati vera del PC di sviluppo):
- avvio su Milano con tutte le sue pagine;
- passaggio a Fiorenza dalla ricerca rapida: sola Panoramica con i due turni, profilo vuoto e suo, nessun servizio in
  background, Impostazioni senza le sezioni di Milano, Sviluppo con titolo «Sviluppo — IMC Fiorenza» e password propria;
- ritorno su Milano dalla ComboBox: pagine riaperte dai file, servizi riaccesi, Sviluppo chiuso dal cambio;
- notifica `[IMC AV Milano] Percorsi Hitachi da controllare` nella campanella;
- «Esci definitivamente»: uscita pulita;
- `global_prefs.json` con i soli `SchemaVersion`/`ActiveSiteId`, cartella `sites\imc_fiorenza\` vuota, `crash.log` intatto.

**Prossimi blocchi.**
- **3**: progetto di Milano, i suoi database in `sites\imc_av_milano\` con migrazione verificata, seed e rubrica
  SharePoint solo con Milano, statici azzerati.
- **4**: database di Fiorenza.
- **5**: Sviluppo per sito, test di architettura, `.gitignore`, `ARCHITECTURE_SITES.md`.

### 6.1-septuagies-octies Siti a «zero condivisione»: Blocco 3, Milano in un progetto suo (ramo `feature/cantieri`) ⭐⭐⭐

Dettagli e differenze dal progetto in **`AUDIT_SITI.md` §11**; qui il riassunto.

**Che cosa cambia.**
- Nuovo progetto `PersonalAutomationTool.Sites.ImcAvMilano`: tutto il codice di Milano (`modules/`, dominio di `core/`,
  modulo del sito), namespace `PersonalAutomationTool.Sites.ImcAvMilano.*`. L'host lo nomina solo in `SiteRegistry` e
  `MigrazioneSiti`.
- `AppPaths` eliminato. Radice della shell: `CartellaDati`. File di Milano: `PercorsiMilano` (`sites\imc_av_milano\`,
  database in `database\`, temporanei in `temp\`). La tabella di §2.6 è aggiornata.
- Seed dei database, cartella LOG & DUMP e rubrica SharePoint partono nell'`AttivaAsync` di Milano, non più in `App`.
- `StatoMilano.Azzera()` alla fine di `DisattivaAsync`: bus e registro attività nuovi, singleton e cache azzerati.
- Migrazione all'avvio (`Composizione/MigrazioneSiti`):
  - copie verificate: SHA-256 per i file; per i database API di backup di SQLite, `integrity_check` e righe per
    tabella;
  - originali in `archivio_pre_siti\<data>\` solo a copia riuscita, mai cancellati;
  - se una copia fallisce, Milano usa l'originale per quella sessione, avvisa e riprova al prossimo avvio.

**Verifica.**
- Suite 1663/1663 due volte, build a 0 warning di codice.
- Migrazione provata su copie della cartella dati del PC di sviluppo: nessuna riga persa (`train_software.db` 279,
  `emails.db` 23, backup identici byte per byte).
- Provati a schermo l'avvio di Milano dalle cartelle nuove e il cambio Milano → Fiorenza → Milano dalla ComboBox, con
  `crash.log` pulito.

**Da sapere per le prove a schermo.**
- Un programma avviato dall'app desktop di Claude vede `%LOCALAPPDATA%` virtualizzato: legge la cartella vera ma scrive
  in una copia privata del pacchetto.
- Quindi la migrazione provata così non tocca la cartella vera, che migra al primo avvio normale.
- Spostando un file della copia privata, ricompare quello vero sottostante, con le date vecchie. Non è un difetto
  dell'app.

**Prossimi blocchi.**
- **4**: progetto `Sites.ImcFiorenza` e il suo database.
- **5**: Sviluppo per sito, test di architettura e del cambio a caldo, `.gitignore`, `ARCHITECTURE_SITES.md`.

### 6.1-septuagies-novies Siti a «zero condivisione»: Blocco 4, Fiorenza in un progetto suo con il suo database (ramo `feature/cantieri`) ⭐⭐

Dettagli in **`AUDIT_SITI.md` §12**; qui il riassunto.

**Che cosa cambia.**
- Nuovo progetto `PersonalAutomationTool.Sites.ImcFiorenza`: modulo, profilo, migrazione del profilo, `Dati/`, `Pagine/`,
  `Turni/`. L'host non ha più la cartella `siti/`. Adesso i due siti sono due assembly che referenziano solo la shell.
- Database `sites\imc_fiorenza\database\imc_fiorenza.db`:
  - schema minimo del §7.8 (`flotte`, `treni`, `indirizzi_email`), creato vuoto alla prima attivazione;
  - versione in `PRAGMA user_version`, passi numerati applicati in transazione;
  - connessioni senza pool e con le chiavi esterne attive.
  Le regole per cambiarlo sono in §5.11.
- Impostazioni di Fiorenza: la sezione «Database di IMC Fiorenza». Se il database non è disponibile, Fiorenza parte lo
  stesso e lo dice lì.
- `SQLitePCLRaw.bundle_e_sqlite3` 3.0.3 fissato anche nei progetti dei siti: toglie il NU1903 della 2.1.11 transitiva
  (anche per Milano).
- Due test resi stabili sotto carico: `DatabaseSeedSyncServiceTests` nella collezione del log;
  `DebouncerTests.UnaRafficaDiSegnaliProduceUnaSolaEsecuzione` aspetta la prima esecuzione invece di un tempo fisso.

**Verifica.**
- Suite 1686/1686 più volte di fila, build a 0 warning di codice.
- A schermo, con Fiorenza attiva:
  - database pronto, alla versione 1 e vuoto;
  - CPU a 0 ms in 20 s;
  - nessun handle sul file;
  - Sviluppo e ritorno su Milano senza errori.

**Prossimo blocco.**
- **5**: Sviluppo per sito, test di architettura e del cambio a caldo, `.gitignore` (anche `.claude/settings.local.json` e
  `.claude/worktrees/`), `ARCHITECTURE_SITES.md`; da decidere i `logs\` per sito (Z4).

### 6.1-octogies Siti a «zero condivisione»: Blocco 5, log per sito, guardie e guida (ramo `feature/cantieri`) ⭐⭐

Ultimo blocco del programma. Dettagli in **`AUDIT_SITI.md` §13**; la guida stabile è **`ARCHITECTURE_SITES.md`**.

**Che cosa cambia.**
- **Log per sito** (Z4): `RegistroAnomalie` nella shell, un file `sites\<id>\logs\anomalie.log` per sito (§2.6, §5.11).
  Le 38 chiamate di Milano passano da `AnomalieMilano`; i servizi di un sito registrano nel suo log
  (`ContestoServizi`, parametro `anomalie`). Il testo d'errore del database di Fiorenza indica il file vero.
- **Sviluppo per sito**: titolo della finestra `… — Sviluppo — <sito>` mentre è aperto; la shell lo blocca prima di
  disattivare il sito, anche se il sito se ne dimentica.
- **Shell senza dominio**: i colori delle flotte vanno in `ColoriFlotte` di Milano; dai commenti della shell spariscono
  gli esempi di Milano.
- **Guardie**: `Tests/Architettura/ArchitetturaSitiTests.cs` (progetti, assembly, termini vietati, statici, watcher).
  Nuovi test del cambio a caldo con una bozza e Sviluppo sbloccato, del registro e dei log dei siti.
- **`.gitignore`**: `*.db` con l'eccezione del seed, `global_prefs.json`, le configurazioni di Milano con percorsi o
  indirizzi, `/sites/`, `archivio_pre_siti/`, `.claude/settings.local.json`, `.claude/worktrees/`.

**Verifica.** Suite verde più volte di fila, build a 0 warning di codice; prova a schermo in `AUDIT_SITI.md` §13.

### 6.1-octogies-semel IMC Fiorenza: il database dei treni e del loro software (ramo `feature/cantieri`) ⭐⭐

**Richiesta.** Per Fiorenza un database della flotta come quello di Milano, già compilato con i treni e i software ricavati
dal report interventi in Excel. Una prima versione (commit `3a4993d`) importava l'Excel dall'app, con una pagina sua: non era
ciò che serviva, il file era solo la fonte dei dati. Import e pagina sono stati tolti; chi volesse rileggere un report
nuovo con le stesse regole li ritrova in quel commit.

**Regole di dominio, decise con il committente (21/12/2026).**
- Vince la versione più recente, non la più frequente. Una riga con una versione vecchia dopo quella nuova non la
  scalza: sono 38 treni dubbi, che il committente verifica a bordo.
- `ELO`: 00.00.0005 → 00.00.0008 → 00.00.0009 → 02.02, su ETR421 ed ETR521-S1. `STB REGIONAL`: 08.00.0013 →
  08.00.0015, solo su ETR521. Il software di un'altra flotta è una riga sbagliata.
- `02.02 CR3`, `CR4`… sono trascinamenti di Excel: valgono 02.02 (CR2 è il rilascio vero).
- I codici `ELO 00.00.0010` e `02.01.x` non esistono: mai scelti.
- Treni fantasma, non creati: flotta non di Fiorenza (ETR621, ETR521-S2); un ETR521 senza nemmeno una riga STB; una o
  due righe quando lo stesso numero, in un'altra flotta, ne ha almeno il quadruplo.
- Conta l'ordine delle righe e non la data, che nel report è a volte sbagliata; nei dubbi il treno si verifica a bordo.
- Il software si scrive per intero, com'è nella colonna SW del report (`ELO_ERTMS_BL3_02.02.B06 CR2`, `ELO 00.00.0009`,
  `STB 08.00.0015`), in una colonna sola come a Milano. Le note sono dell'utente: il programma non ci scrive.

**Che cosa cambia** (tutto in `PersonalAutomationTool.Sites.ImcFiorenza`).
- `flotte` ha una riga per treno (`tipo`, `treno`, `software`, `note`), unica per tipo e numero. Niente `loco` come a Milano:
  il report distingue solo cabina 1 e 2, senza numeri. Il passo 3 dello schema toglie le tabelle dell'import; il passo 4
  unisce le due colonne software del 3 in una, toglie le note scritte dal programma e tiene ciò che ha cambiato l'utente.
- `Dati/flotte_iniziali.sql`: 130 treni (54 ETR421, 71 ETR521-S1, 5 ETR521), scritti solo in un database senza treni. Per
  ogni treno la riga del report e il motivo dei 38 dubbi sono nelle note della versione di quel file nel commit `ad436d3`.
- Sviluppo ha due schede, «Database» e «Destinatari mail». «Database» ha i comandi della pagina di Milano (Tabella, Ricarica
  Dati, Nuova Riga, Elimina Riga, Salva Modifiche) su una griglia modificabile; è una copia di Fiorenza
  (`DatabaseFiorenzaView`, `EditorTabelle`). Se un salvataggio non riesce lo spiega e non perde ciò che è stato scritto.
- Le modifiche non salvate chiedono conferma prima di un cambio di cantiere, come a Milano.
- Rubrica (`indirizzi_email`): su richiesta del committente i contatti di Milano sono stati copiati una volta, a mano, nel
  database di Fiorenza del suo PC (21/12/2026). Nessun codice la copia e nessun indirizzo sta nel repository, che è
  pubblico: su un altro PC la rubrica di Fiorenza nasce vuota. Da lì in poi le due rubriche sono indipendenti.

**Verifica.** Suite 1730/1730. Pagina disegnata con i dati veri: elenco, cella modificata e salvata, valore non valido, riga
nuova ed eliminata, rubrica. Aggiornamento dalla versione 3 provato su una copia del database in uso: 130 treni su 130 come nell'Excel.

### 6.1-octogies-bis SharePoint prima, copia locale di riserva, in tutti e due i siti (ramo `feature/cantieri`) ⭐⭐⭐

**Richiesta.** Treni e indirizzi mail si leggono da SharePoint e si aggiornano da soli; senza rete si lavora con la copia sul
PC, senza popup né blocchi. Per ora i due siti usano la **stessa cartella** (`OLD MAGAZZINO ETR500 MILANO`): il committente
creerà più avanti una soluzione dedicata.

**Com'è fatto.** Il giro, i file, le regole e dove si cambia la cartella sono in `ARCHITECTURE_SITES.md` §8-bis. Il codice è una
copia per sito: `core/Condivisi/` di Milano, che sostituisce `DatiCondivisiSharePoint`, e `Condivisi/` di Fiorenza.

**Scelte da non rifare.**
- **Una modifica a mano vince su SharePoint**, e la pagina la elenca. Sovrascriverla sarebbe una perdita silenziosa. Il
  confronto è a tre vie: senza l'ultima copia condivisa (`condivisi\`) non si distingue una modifica locale da una vecchia.
- **Un file non valido si rifiuta per intero**, anche per una sola riga: mezza flotta è peggio della versione di ieri.
- **Il seed dei treni di Milano** aggiorna `flotte` solo finché non è arrivata una versione da SharePoint; poi comanda quella.
- **`destinatari.json` che esiste ma non si legge** non si riscrive più con i predefiniti: prima un blocco momentaneo poteva
  cancellare le personalizzazioni.
- **`emails.db` e `destinatari_predefiniti.json` non cambiano nome né formato**: li legge anche la 2.0.16 già installata.

**File esportati su SharePoint (22/12/2026)**, una volta, a mano; i due già presenti non sono stati toccati:
- `train_software.db`: 278 righe di `flotte` di Milano, uguali al seed;
- `treni_fiorenza.db`: 130 treni, uguali a `flotte_iniziali.sql`;
- `emails_fiorenza.db`: 25 contatti. Vengono dal database di Fiorenza salvato dal «Reset a fabbrica» del 21/12, l'ultimo
  esistente.

Per aggiornarli si sostituisce il file intero; il programma non ci scrive. Nessuna copia va nel repository.

**Verifica.** Suite 1794/1794, compresi i file veri letti in sola lettura. Con l'eseguibile: tutti e due i siti da SharePoint,
cambio Milano → Fiorenza → Milano, CPU a riposo 0–16 ms ogni 5 s. Con la finestra vera su dati di prova: cartella tolta e
rimessa in entrambi i siti, passaggio ad ambra e ritorno al verde in circa mezzo secondo.

### 6.1-octogies-ter La cartella «work» di IMC Fiorenza (ramo `feature/cantieri`) ⭐⭐

**Richiesta.** L'equivalente di `LOG & DUMP` a Fiorenza si chiama `work`: il programma la crea sul Desktop, e come a Milano si
può cambiarne la posizione, con tutto il suo contenuto. Dentro **deve esserci sempre** `Blueprints`.

**Com'è fatta.** `ARCHITECTURE_SITES.md` §6. `CartellaWork` dà il percorso, `SpostamentoWork` sposta, `CartellaWorkView` è il
riquadro in Impostazioni. Nasce con `Blueprints` all'attivazione di Fiorenza, fuori dal thread UI. Finché il cantiere è aperto,
anche con la finestra nascosta, `SorveglianzaWork` le fa tornare se qualcuno le elimina o le rinomina. Una `work` già presente
si usa così com'è, con in più `Blueprints` se manca.

**Scelte da non rifare.**
- **Copia del codice di Milano, non codice in comune**: le due cartelle prenderanno strade diverse.
- **Una cartella che non si crea non ferma Fiorenza**: pallino rosso accanto a Impostazioni, «Non raggiungibile» nel riquadro,
  una riga nel log del sito. Nessun popup all'avvio.
- **Durante lo spostamento** il sito non si può cambiare (`OperazioneInCorso`) e la finestra è bloccata.
- **Lo spostamento si trova anche dalla Panoramica** («Cambia posizione…») e dalla ricerca. Solo in Impostazioni, come a Milano, il
  committente non l'aveva trovato: a Fiorenza la prima pagina non nominava `work`.
- **Da sola `work` contiene solo `Blueprints`.** Le cartelle dei treni nascono da «Nuovo intervento» (§6.1-octogies-quinquies), quando
  lo chiede l'utente.
- **Un file chiamato `Blueprints`** al posto della cartella non si tocca: il bollino diventa «Manca Blueprints» e il riquadro
  spiega come rimediare.

**Correzione nella shell.** `SorveglianzaCartellaSincronizzata`: se la cartella veniva rinominata e subito ricreata, il watcher
restava su quella rinominata. Ora un evento del livello sopra la fa riarmare. Vale anche per le cartelle SharePoint dei due siti.

### 6.1-octogies-quater Foglio di lavoro, dichiarazione di conformità e NC manuale di IMC Fiorenza (ramo `feature/cantieri`) ⭐⭐⭐

**Richiesta.** Compilare dal programma il foglio di lavoro (Excel, Rev. 23), la dichiarazione di conformità (PDF, Rev. 00) e la
NC manuale (Excel, rapporto di non conformità) e ricavarne il PDF. I documenti hanno **valore legale**: devono essere uguali al modello al 100%.

**Il principio.** Non si ridisegna nulla: si parte sempre dal file vero in `work\Blueprints` e si aggiungono solo i valori.

| | Foglio di lavoro e NC manuale | Dichiarazione di conformità |
|---|---|---|
| Classe | `FoglioLavoro` e `NcManuale`, su `ModuloExcel` | `DichiarazioneConformita` |
| Compilazione | `CartellaExcel`: nello zip cambiano solo le celle dei campi e le voci dei menu | `AggiuntaPdf`: i byte originali restano intatti, i valori si aggiungono in coda |
| PDF | Lo esporta Excel, nascosto e a parte (`ExcelNascosto`) | È il file stesso |
| Riconosciuto da | Etichette e menu al loro posto | Impronta SHA-256: solo quel file |
| Uscite | PDF e copia Excel, con ciò che c'è nel modello (menu, macro) | PDF |

**Il controllo, a ogni generazione.** Il documento si ridisegna a 1800 pixel di larghezza e si confronta con il modello: fuori
dai campi compilati **nessun pixel** può essere diverso. Ogni testo deve leggersi tutto nel suo riquadro. Se una delle due cose
non è vera il file non si salva, e i campi da correggere diventano rossi.

**Verificato sui modelli veri.** Foglio non compilato contro l'esportazione dell'originale da Excel: 0 pixel diversi, file Excel
identico byte per byte. Documenti compilati: fuori dai campi stesse lettere, stessi tracciati, stessi colori, stesse immagini.
Nel file Excel compilato cambiano 5 parti su 39: il foglio e i tre menu.

**Scelte da non rifare.**
- **Niente librerie che riscrivono il file Excel** (ClosedXML e simili): perdono i menu a tendina o ne cambiano l'aspetto.
- **Serve Excel sul PC** per il foglio di lavoro e la NC manuale: solo Excel lo stampa come lo stampa Excel. La dichiarazione non ne ha bisogno.
- **L'Excel del programma è un processo suo**: non tocca quello dell'utente, ha le macro disattivate e viene chiuso sempre.
- **La dichiarazione accetta solo la Rev. 00**: i campi sono misurati su quel file. Una revisione nuova va misurata e aggiunta.
  Il foglio accetta anche una revisione successiva, se la disposizione è la stessa.
- **«N.A.» in OdL Padre, il segno su P096 e le aree delle firme** sono nel modello e restano fissi.
- **Il manutentore si compila dal profilo** (`CampoDocumento.DalProfilo`, cella D13): «Rossi Mario - 12345», cioè cognome, nome e CID.
  Segue il profilo finché nessuno lo tocca; ciò che si scrive a mano, o che è già nel modello, vince. Da solo non conta come
  «dati non salvati». Il referente della dichiarazione di conformità resta da scrivere: può essere un'altra persona.
- **La rotella non cambia i menu chiusi**: un valore cambiato per sbaglio in un documento legale non si nota.
- **Lingua dei disegni**: `ImmaginePdf` chiama `Windows.Data.Pdf` con COM diretto. La proiezione dell'SDK aggiungerebbe 25 MB a
  un eseguibile che ne pesa 99, e GitHub ne accetta 100.

**NC manuale** (`NcManuale`, pagina «NC manuale», modello `.xlsx` nel foglio «Piastra Pneu.»).
- **Tutto ciò che è comune ai moduli Excel sta in `ModuloExcel`.** Un modulo nuovo è solo uno `SchemaModulo`: celle, etichette per
  riconoscerlo, menu, area di stampa, estensione. Non si copia il codice di un altro modulo.
- **Il modello è un rapporto già compilato.** Restano «N.», luogo, ente tecnico e posizione, uguali per ogni intervento; il resto
  parte vuoto (`CellaModulo.Esempio`): un vecchio numero di serie dimenticato in un documento legale è peggio di un vuoto.
- **Data e tempo sono numeri veri di Excel**, non testo (`DataOra`): li scrive il formato della cella («mercoledì 23 dicembre 2026»,
  «1:30»), e la copia Excel resta usabile. Si scrive `23/12/2026`, `23/12/26` o `231226`, e `1:30`, `1.30` o `1`; uscendo dal campo si
  legge già come nel PDF (`IDocumento.Riscrivi`). Ciò che non si capisce diventa rosso e ferma la generazione prima di avviare
  Excel. Nel PDF si cerca il testo che Excel mostra davvero, e si controlla che dica ancora quel giorno e quell'ora.
- **Unica differenza voluta dal modello: il Part Number è centrato** (richiesta del 23/12/2026). Nel modello la cella C11 ha il testo in
  basso, a differenza del resto della riga: prende lo stile di F11, uguale in tutto il resto (`CellaModulo.StileDi`). Il file in
  Blueprints non si tocca.
- **«N.» divide la cella con il numero del rapporto**: la scritta si rimette da sola (`CellaModulo.Prefisso`).
- **Il tecnico viene dal profilo, con il CID davanti**: «12345 - Rossi Mario» (`ProfiloFiorenza.Tecnico`), al contrario del foglio di lavoro.
- **Verificata sul modello vero**: ricompilata con gli stessi dati dell'esempio, contro l'esportazione dell'originale fatta da Excel,
  0 pixel diversi a 3000 di larghezza e ogni lettera nello stesso punto (il Part Number poi centrato è l'unica cosa che cambia). Nella descrizione stanno sei righe.
- **Il carattere a video** segue quello misurato nelle etichette del PDF, non le proporzioni delle celle: prima, nel foglio di
  lavoro, era più piccolo di circa il 6%. I PDF non cambiano.
- Suite 2006/2006, più la prova nella finestra vera su cartelle di prova: campi, data sbagliata, PDF, copia Excel, tema scuro.

**Limite del modello.** La voce «ELO ERTMS SCMT SCC» è più larga del suo menu: stampata, si legge solo in parte, anche da Excel.
La pagina avvisa quando la si sceglie.

**Test sul SharePoint vero.** I due `SharePointVero_SeRaggiungibile_LettoInSolaLettura` ora considerano non raggiungibile un file
«solo online» con OneDrive spento: il file c'è, ma Windows non può scaricarlo. Ogni altro motivo li fa ancora fallire.

**Verifica.** Suite 1868/1868. Finestra vera con cartelle di prova: creazione all'avvio, spostamento di 400 file con conferma,
attesa ed esito, cartella non raggiungibile. Con l'eseguibile e i dati veri: `Blueprints` creata in `work` sul Desktop, «Cambia
posizione…» che apre il riquadro, CPU a riposo 16 ms ogni 5 s, con un picco isolato di 109.

### 6.1-octogies-quinquies «Nuovo intervento» di IMC Fiorenza (ramo `feature/cantieri`) ⭐⭐

**Richiesta.** La creazione delle cartelle come a Milano, con le stesse modalità, riadattata al database di Fiorenza.

```
work\ETR421_015FNM\SR{ticket} LOG ETR421CAB1_015FNM {software} {ddMMyy} {cognome}
work\ETR521_037\SR{ticket} DUMP ETR521CAB1_037 {software} {ddMMyy} {cognome}
```

**La sigla del treno** (`PianoIntervento.Sigla`), decisa dal committente il 22/12/2026: tipo, cabina e numero sono un pezzo solo, il numero
con almeno tre cifre.

| Tipo nel database | Nel nome | Che cos'è |
|---|---|---|
| `ETR421` | `ETR421CAB1_015FNM` | |
| `ETR521-S1` | `ETR521CAB2_031FNM` | l'ETR522 |
| `ETR521` | `ETR521CAB1_037` | l'ETR521, senza FNM |

La cartella madre è del treno, senza cabina: raccoglie i lavori di tutte e due (confermato dal committente il 22/12/2026). «FNM» si ricava dal tipo, non da una colonna: nell'archivio dei tecnici su SharePoint i 32 ETR421 e i 34
ETR521 di FNM sono tutti, nel database, ETR421 ed ETR521-S1.

**Dove sta.** `Interventi/PianoIntervento` decide i nomi, per l'anteprima e per la creazione. `Interventi/CreazioneCartelle` li scrive su
disco. `Pagine/NuovoInterventoView` e il suo view model sono la pagina: azione principale della barra laterale, Ctrl+N, ricerca e Panoramica.

**Uguale a Milano.** Quattro sezioni e anteprima dal vivo; secondo ticket a richiesta; software automatico dal database o scritto a mano;
LOG e DUMP mai spenti entrambi; cognome dal profilo finché nessuno lo cambia.

**Diverso, e perché.**
- **La cabina al posto della locomotiva**: la tabella `flotte` di Fiorenza non ha locomotive. CAB 1 o CAB 2 si sceglie per ogni ticket e
  non è mai preselezionata: una cabina sbagliata nel nome non si nota. «18» e «018» sono lo stesso treno.
- **DUMP spento di base**: quasi sempre si scaricano solo i LOG. Acceso, vale per una creazione, poi torna spento.
- **Niente «Scadenza Francia»**: riguarda i treni di Milano.
- **Ogni treno ha il suo software**: se il secondo ticket è di un altro treno, le sue cartelle portano il software di quello. A Milano
  vale per tutte quello della Loco 1.
- **«Non trovato» non entra mai in un nome**: si legge nel campo, e la cartella nasce senza quel pezzo. Fra i pezzi c'è sempre uno spazio solo.
- **Servono ticket, tipo, treno e cabina.** A Milano basta il Ticket 1, e senza il resto le cartelle finirebbero sciolte nella radice.
- **I caratteri vietati** (`\ / : * ? " < > |`) si rifiutano: una barra creerebbe cartelle altrove.
- **L'esito si legge nella pagina**, con «Apri cartella». Le cartelle che ci sono già non si toccano: rifarlo completa ciò che manca.

**Scelta da non rifare.** Nessun watcher nuovo: `SorveglianzaWork` segue ora tutte le cartelle al primo livello di `work`, non solo
`Blueprints`, e `CartellaWorkViewModel.Verificata` aggiorna l'anteprima. I treni si rileggono quando la pagina va a video e a ogni
`DatiFiorenzaModificati`.

**Verifica.** Suite 1968/1968. Finestra vera con cartelle di prova e i 130 treni: i tre esempi del committente, due cabine, secondo treno,
LOG con DUMP, cartella eliminata a mano, giro con il tasto Tab, tema chiaro e scuro, finestra stretta e larga.

### 6.1-octogies-sexies Il giro completo di IMC Fiorenza: intervento, documenti, ZIP, rete, mail (ramo `feature/cantieri`) ⭐⭐⭐

**Richiesta.** Un flusso di lavoro di Fiorenza che nasca dalle sue mail «DDC & Report», non da Milano, il più automatico possibile.

**Il principio.** I dati si scrivono una volta sola, nell'intervento. Da lì escono cartelle, Report, DDC, NC, ZIP, invio in rete e mail.
I documenti si compilano da soli lasciando i «Dati» e la mail li aggiorna prima di partire (§6.1-nonagies-sexdecies); il pulsante unico «Completa intervento» non c'è più.

| Passo | Classe | Regola |
|---|---|---|
| Si comincia | `NuovoInterventoViewModel`, `OrdineDiLavoro` | Trascinando l'OdL si compilano tipo, treno e cabina, e l'avviso entra con lui (§6.1-nonagies-decies). Restano da scrivere i ticket |
| I dati | `Intervento`, `ArchivioInterventi` | Immutabile; ogni modifica si salva da sé in `interventi.json` e si annuncia sul bus di Fiorenza |
| I testi | `TestiRicorrenti` | L'avaria porta tipo e descrizione abituali; i componenti solo con la spunta (§6.1-nonagies-undecies) |
| I documenti | `Precompilazione`, `DocumentiIntervento` | Gli stessi `IDocumento` delle pagine, con gli stessi controlli (§6.1-octogies-quater) |
| Gli archivi | `ArchiviatoreLogDump` | Solo cartelle `SR… LOG` e `SR… DUMP`, lettura con `FileShare.ReadWrite`; l'originale resta |
| La rete | `InvioInRete`, `ClientSoloAggiunta` | Vedi sotto |
| Le mail | `ComposizioneMail`, `Outlook` | Una per cabina, aperte come **bozza**. Il programma non invia mai |
| L'ordine | `CatenaIntervento` | Con la DDC ancora da firmare si ferma prima delle mail: chiede se prepararle lo stesso, altrimenti la apre |

**Come si chiamano le cose** (`NomiFiorenza`, un punto solo). Dalle mail del cantiere:
- L'ETR521-S1 in mail, Report e DDC è un **ETR522**; nelle cartelle e nella NC resta ETR521…FNM.
- Oggetto: `DDC & Report ETR522 - Cab2 064 IMC Fiorenza 211226 Rossi M`. La data è quella dell'intervento.
- **Camnago e Novate sono impianti di Fiorenza**, non altri cantieri: si scelgono nell'intervento e cambiano oggetto, Report, NC e nomi dei
  file. La DDC dice sempre «IMC Fiorenza»: è prestampato, e nelle mail vere resta così.
- Due cabine dello stesso treno: un Report e una DDC soli, con i due ticket, salvati con due nomi; una mail per cabina.
- **Più apparati nella stessa cabina** (capita in quasi un terzo delle sostituzioni): una NC per apparato, ognuna con il suo ticket. Due ticket sulla
  stessa cabina sono un lavoro solo, con una mail sola. Il Report ha tre righe: dal quarto apparato in poi lo si dice.
- Nel Report l'apparato si scrive «Piastra Pneumatica N», nella NC tutto maiuscolo: nel Report il maiuscolo non entra nel riquadro.
- Passata la mezzanotte i giorni effettivi sono 2.

**Firme e correzioni.**
- Un documento **firmato non si sovrascrive mai**. Lo si riconosce dall'impronta: non è più il file uscito dal programma. Se poi
  l'intervento cambia, il programma lo dice e decide il tecnico.
- Un documento nato da dati poi cambiati, e non ancora firmato, si rifà da solo.
- Firmata una delle due copie della DDC, l'altra ne diventa una copia.
- «Correggi…» apre la pagina del documento già compilata. Ciò che si cambia resta nell'intervento e vale anche rigenerando.
- **Telefono e manutentore** corretti una volta tornano nel prossimo intervento dello stesso tecnico (`Intervento.Abituali`). Gli strumenti si
  scelgono dal database Strumentazioni (§6.1-octogies-novies).

**Destinatari.** `destinatari_fiorenza.json` su SharePoint, `{ "a": ["…"], "cc": ["…"] }`, con la copia locale di riserva. La rubrica non dice chi
va in A e chi in CC, per questo serve un file suo. Finché su SharePoint non c'è, valgono quelli salvati sul PC, presi la prima volta
dall'ultima «DDC & Report» inviata. Il file lo mette su SharePoint una persona: il programma lo esporta soltanto. **C'è dal 24/12/2026**, uguale ai
destinatari delle ultime 25 mail inviate.

**LOG e DUMP in rete.** Server di Fiorenza, diverso da quello di Milano; configurazione in `sites\imc_fiorenza\network_config.dat`, cifrata con DPAPI.
- Il contratto `ClientSoloAggiunta` ha solo «c'è già?» e «aggiungi»: cancellare, rinominare, spostare e cambiare cartella **non esistono**,
  né per SFTP né per FTP. Non aggiungerli.
- Solo gli `.zip` del primo livello della cartella scelta, nella cartella iniziale del server, con nomi di file senza percorso.
- Un file che c'è già si salta e finisce nel riepilogo e in `network_upload.log`, che non contiene host, utente o password.
- La prima volta che si vede un server si chiede conferma della sua impronta; se poi cambia si chiede di nuovo, con un avviso. Senza un sì non parte nulla.
- «Completa intervento» invia solo gli ZIP di quell'intervento.

**Scelte da non rifare.**
- **Aprire un modello avvia Excel**: in un giro si apre una volta sola per tipo di documento. Con tre NC: da 66 secondi a meno di 35.
- **Il modello della NC cambia etichette da una versione all'altra** («Ticket», «TICKET:»): si confrontano senza maiuscole e due punti.
- **Nessuna statistica o Verifica**: Fiorenza non ha una sorgente per quei dati. Non si mostrano sezioni vuote.

**Verifica.** Suite 2144/2144; eseguibile di 95,8 MiB (GitHub ne accetta 100). Giro completo nella finestra vera con i modelli veri e cartelle di prova: OdL, cartelle, Report, DDC, tre NC, ZIP, firma, due mail. Il client
FTP contro un server locale. **Non provati**: un server SFTP vero e la bozza dentro Outlook.

### 6.1-octogies-septies L'avvio leggero: 56 KB da distribuire al posto di 99 MB (ramo `feature/cantieri`) ⭐⭐

**Richiesta (23/12/2026).** Un eseguibile minimo, facile da distribuire, che all'apertura scarica il resto.

**`PersonalAutomationTool.Avvio`** produce `AvviaPersonalAutomationTool.exe`, un file solo:
1. Il programma è già in `%LOCALAPPDATA%\PersonalAutomationTool\app\`? Lo apre e si chiude, in un quarto di secondo.
2. Non c'è, o è rovinato? Scarica l'ultima release da GitHub, controlla grandezza e SHA-256 dichiarati da GitHub, lo mette lì e lo apre.

Gli aggiornamenti successivi restano di `AutoUpdateService`, che sostituisce quel file: l'avvio non confronta versioni, o ci sarebbero due
aggiornamenti in gara.

```
dotnet build PersonalAutomationTool.Avvio -c Release
```

**Regole.**
- ⚠️ **Mai allegare `AvviaPersonalAutomationTool.exe` alla release del programma.** Le versioni fino alla 2.0.16 si aggiornano con il *primo*
  `.exe` che trovano: potrebbero sostituirsi con l'avvio. Va distribuito a mano, o in una release a parte non segnata come «latest».
- Ogni release del programma deve continuare ad avere `PersonalAutomationTool.exe`, con quel nome: è ciò che l'avvio cerca.
- È per .NET Framework 4.6.2, che è già dentro Windows: per questo pesa poco. Niente pacchetti e niente riferimenti ad altri progetti (c'è
  una guardia), o accanto servirebbero delle DLL. I test ne collegano il sorgente senza interfaccia.
- Per un programma rovinato Windows dà codici diversi secondo il contenuto (193, 216, 1392): `Installazione.Rovinato` li raccoglie.
- Serve Internet solo la prima volta. Su un PC senza accesso a GitHub si copia il programma completo.
- Lo spazio si risparmia nella distribuzione: sul PC di chi lo usa il programma occupa quanto prima.
- Nessuno dei due eseguibili è firmato. Un file piccolo che ne scarica un altro può insospettire un antivirus più di quello completo.

**Spazio.** Tolti `PersonalAutomationTool.exe` (2.0.15) dalla radice e da `Release_Dist` (2.0.16), identici a quelli delle release.

**Verifica.** Suite 2163/2163. Download vero della 2.0.16 dalla finestra, con impronta uguale a quella pubblicata; rete assente; programma già
presente; programma rovinato. **Non provato**: un PC d'officina con proxy o antivirus aziendale.

### 6.1-octogies-octies Storia Git riscritta e vecchie release cancellate (23/12/2026) ⭐⭐⭐

**Perché.** Il repository è pubblico e nella sua storia si leggevano ancora la rubrica, un report Excel vero e i nomi dei colleghi.

**Che cosa è stato fatto**, con la conferma esplicita del committente:
- Riscritti tutti i commit, i 4 rami e i 17 tag. Tolti da ogni versione: `bin/`, `obj/`, `scratch/`, `emails.db`, `build_*.txt`, i file
  `.db-shm` e `.db-wal`. Nei vecchi testi gli indirizzi sono diventati `rimosso@example.com` e i nomi «Cognome».
- Il contenuto di `main`, `feature/cantieri` e della 2.0.16 è rimasto identico, come autori, date e titoli. Il repository è sceso da 119 a 3 MB.
- Cancellate le release dalla 2.0.0 alla 2.0.15. **La 2.0.16 resta**: serve agli aggiornamenti e all'avvio leggero, e non contiene indirizzi.
- I codici dei commit in questo file sono quelli nuovi. L'eseguibile 2.0.16 porta ancora dentro di sé quello vecchio.

**Da sapere.**
- ⚠️ **Mai pubblicare da una copia del repository precedente al 23/12/2026**: riporterebbe online tutto. Va riscaricata da GitHub.
- I vecchi commit restano raggiungibili da chi ne conosce il codice, finché l'assistenza di GitHub non li elimina. Deve chiederlo il
  proprietario del repository.
- Prima di ogni commit: nessun file di lavoro vero nel repository, neanche in una cartella di prova. È così che ci era finito il report.
- **Seconda riscrittura, 24/12/2026**, su richiesta del committente: tolto un cognome rimasto nelle vecchie versioni di questo file. Riscritti 66 commit,
  `main`, `feature/cantieri` e i 17 tag; contenuto, autori, date e titoli identici. ⚠️ Vale di nuovo: **mai pubblicare da una copia precedente al
  24/12/2026**.

### 6.1-octogies-novies Strumentazioni nei due siti; Report Interventi, Passaggio consegne e nuova pagina Interventi a Fiorenza (ramo `feature/cantieri`) ⭐⭐⭐

**Richiesta.** L'ergonomia di Milano a Fiorenza, solo con ciò che le serve; il Report Interventi gestito come a Milano ma con `work` come
appoggio; un database degli strumenti per ciascun sito. Il 24/12/2026 il committente ha precisato: gli strumenti usati vanno nel report che si manda
per mail (il **Foglio di lavoro**), mai nel Report Interventi, che a Fiorenza deve funzionare esattamente come a Milano.

**Strumentazioni** (tabella `strumenti`: nome, seriale, scadenza, note). Due database, due file SharePoint, due copie del codice.

| Sito | File su SharePoint | Codice | Contenuto |
|---|---|---|---|
| Milano | `strumenti_milano.db` | `modules/strumentazioni/`, `core/Condivisi/FonteStrumenti` | **Vuoto**: nessun dato di Fiorenza |
| Fiorenza | `strumenti_fiorenza.db` | `Strumenti/`, `Pagine/Strumentazioni*` | Estratto dai Report allegati alle sue mail |

- La chiave è il seriale normalizzato: `ABC123`, `ABC 123` e `abc-123` sono lo stesso strumento.
- Lo stato (valida, in scadenza entro 30 giorni, scaduta) si calcola ogni volta, non si salva.
- **Estrazione ripetibile**: Sviluppo › Strumentazioni › «Cerca nei Report…» legge i Report di una cartella (`LettoreStrumenti`) e `ConsolidaStrumenti`
  propone. Vince la scadenza più recente fra quelle confermate da più Report; quelle isolate si scartano e si elencano, perché di solito sono
  errori di battitura. Nulla si salva senza conferma.
- Gli strumenti del cliente che compaiono in alcuni Report non si registrano: non sono del cantiere.
- A Fiorenza si scelgono con un clic nei **Dati** dell'intervento e finiscono nel Foglio di lavoro, con seriale e scadenza. Il modello
  ha due righe: i primi due vanno lì, gli altri nelle «Note aggiuntive» (dalla 2.0.23, §6.1-nonagies-vicies-bis).
- **Gli scaduti non si propongono** (27/12/2026, `SceltaStrumentiViewModel`): né nell'elenco, né cercandoli, né con «Come l'ultima volta». Conta il giorno dell'intervento, non oggi.
  Senza scadenza nota si propongono, col punto grigio. Uno già scelto che risulta scaduto perché è cambiato il giorno resta, con l'avviso rosso: toglierlo di nascosto cambierebbe il Report.
- A Milano c'è solo il database, in Sviluppo › Strumentazioni: il suo report non è cambiato.

**Report Interventi di Fiorenza** (`ReportInterventi/`). È un file Excel che passa di mano: finché è in `work` i colleghi non lo vedono.

| Passo | Classe | Regola |
|---|---|---|
| Sposta | `GestioneReport` | Da SharePoint a `work`; una copia va fra i vecchi |
| Compila | `RigaReport`, `ReportInterventiViewModel` | Un campo per colonna, con i menu del file, già riempito con i dati dell'intervento |
| Scrivi | `FileReport` | Una riga nuova sotto l'ultima, una per clic. Il resto del foglio resta identico, byte per byte |
| Riporta | `GestioneReport` | Nome aggiornato con data, ora e tecnico. Mai sopra a un altro file; se intanto ne è comparso un altro, lo si dice |

- È il giro di Milano, con gli stessi pulsanti e messaggi e codice proprio. Come a Milano, premere due volte «Scrivi nel report» scrive due righe.
- Con più ticket si sceglie il ticket nel suo campo e si scrive di nuovo. Un campo toccato dal tecnico non segue più i dati dell'intervento.
- Un valore proposto che nel menu non c'è si aggiunge alle voci; il tecnico si riconosce dal nome, preferendo «Iscot».
- Nel report la flotta resta `ETR521-S1`, anche se mail e documenti dicono ETR522.
- «Completa intervento» non tocca il Report Interventi, e un intervento è «Completato» con le mail preparate. Che il report manchi lo ricordano la
  sua scheda e il Passaggio consegne.
- La cartella è `Hitachi Group\SSB_SST - Interventi Caravaggio Ferrovie Nord Milano`; altrove si indica con `CartellaReportInterventi` in
  `sharepoint_config.json`. ⚠️ **Contiene lavorazioni vere: chi prova il programma usa sempre una copia.** Nei test il modulo cerca il report
  dentro la cartella di prova.

**Passaggio consegne** (`Consegne/`). La mail «Passaggio Consegne IMC Fiorenza», come il cantiere la scrive da sempre: le novità del turno in cima,
sotto l'elenco delle attività in sospeso, ripreso ogni volta dalla mail di prima.
- Le novità sono già scritte dagli interventi del turno; ciò che il tecnico cambia non si riscrive da solo.
- Il resto è l'ultima mail ricevuta o inviata, senza la firma di chi l'ha mandata. Una firma che non si riconosce resta: meglio che perdere una riga.
- I destinatari sono quelli dell'ultima mail **nuova**: una risposta va solo a chi ha scritto.
- Outlook si legge solo premendo «Prepara mail», e la mail si apre come bozza.

**Pagine.** Il menu ha Nuovo intervento, Panoramica, Interventi e Passaggio consegne. Foglio di lavoro, DDC e NC si aprono dall'intervento o dalla ricerca.
La pagina Interventi ha quattro schede nell'ordine del lavoro: Dati (con strumenti e documenti, §6.1-nonagies-duodecies), Report Interventi, Email, LOG e DUMP (§6.1-nonagies-terdecies).

**Verifica.** Suite 2260/2260. Report vero letto in sola lettura: 26 campi e i loro menu, mezzo secondo; la riga nuova provata solo in memoria.
Excel ha aperto senza riparazioni una copia compilata.
Mail composta da 24 passaggi consegne veri: manca solo la firma. Lettura dell'ultima da Outlook in meno di mezzo secondo.
**Non provati**: Sposta e Riporta sulla cartella SharePoint vera, la bozza del passaggio consegne dentro Outlook.

### 6.1-nonagies Le tredici anomalie della verifica di IMC Fiorenza, corrette (24/12/2026, ramo `feature/cantieri`) ⭐⭐⭐

**Richiesta.** Una verifica completa in sola lettura ha trovato tredici anomalie, nessuna critica. Il committente ha chiesto di correggerle tutte.

| # | Anomalia | Adesso |
|---|---|---|
| 1 | Un file rimasto a metà sul server risultava «in rete» | `InvioInRete` confronta anche la **grandezza**. Se è diversa l'intervento non è «in rete» e lo si dice; il programma non tocca il file sul server |
| 2 | Dal menu dell'icona si usciva senza avvisi; un report poteva restare copiato a metà | `DomandaUscita` (Shell) dice che cosa si perde, per ogni «Esci definitivamente». Con un lavoro in corso la chiusura attende fino a 20 s. `FileOperationRetry.MoveSafely` e `CopySafely` danno il nome vero solo alla copia intera |
| 3 | Modifiche agli interventi perse se il file era bloccato | `ArchivioInterventi` riprova, avvisa, e intanto le salva in `interventi_da_recuperare.json`, che si riprende all'avvio dopo |
| 4 | «Completa intervento» non parlava delle tarature scadute | `CatenaIntervento.TaratureScadute`: un avviso negli esiti. I documenti si fanno lo stesso |
| 5 | Un cognome vero in questo file | Tolto, anche dalla storia Git (§6.1-octogies-octies) |
| 6 | Password di Sviluppo in chiaro nel codice | Solo l'impronta (`ImprontaPassword`, PBKDF2 con sale), anche a Milano. Nei test non c'è più |
| 7 | Controlli incompleti sui treni | `RegoleTreni`, le stesse per SharePoint e per Sviluppo › Database. «015» è il treno 15 |
| 8 | Origine dei dati poco chiara | Ora dell'ultima lettura anche dopo un riavvio, con il giorno se non è oggi; gli strumenti nella barra di stato |
| 9 | ZIP fatto a mano sostituito; messaggi in inglese | Se contiene altro resta accanto come `….zip.<data>.precedente`; `ErroreDiFile` spiega in italiano |
| 10 | `work` si poteva mettere dentro SharePoint | `SpostamentoWork.Valida` rifiuta `Hitachi Group` e `C:\SP_Sync` |
| 11 | «Scade oggi» riferito al giorno dell'intervento | `Strumento.DescriviPerIntervento`: solo date |
| 12 | Errori solo in `Debug.WriteLine` | Nel log del sito, o in `crash.log` per la shell. Una cartella irraggiungibile si scrive una volta, non a ogni tentativo |
| 13 | `System.Security.Cryptography.Pkcs` 8.0.1 nei test | Riferimento diretto alla 10.0.16 nel progetto dei test |

**Scelte da ricordare.**
- Un software mancante, o «CR3» su un treno solo quando gli altri hanno «CR2», **si segnala e non si rifiuta** («· 1 da controllare»): può essere un
  trascinamento di Excel, ma anche il primo treno aggiornato davvero.
- Per cambiare la password di un sito si scrive il risultato di `ImprontaPassword.Crea("…")` nella costante `Impronta` di quel sito. Una password
  corta si indovina anche dall'impronta: resta un blocco contro gli errori, non una sicurezza.
- La data dei file in `condivisi\` è l'ora dell'ultima lettura riuscita: non va cambiata per altri scopi.

**Anche a Milano**, con codice suo: `CaricamentoReteService` confronta la grandezza. Un file diverso va fra quelli da controllare e nel registro diventa
`DA CONTROLLARE SUL SERVER`: da lì in poi la Panoramica non lo dà più per consegnato, neanche se una versione precedente l'aveva scritto. Se il server non
dice la grandezza, ciò che il registro diceva prima resta com'era.

**Verifica.** Suite 2288/2288. **Non provati**: server vero, Outlook, cartella SharePoint vera in scrittura, uscita dal menu dell'icona nel programma vero.

### 6.1-nonagies-semel Release 2.0.17: i due cantieri (24/12/2026) ⭐⭐⭐

**Contenuto.** Tutto il ramo `feature/cantieri`, unito a `main` senza commit di unione: `main`, il tag e l'eseguibile sono lo stesso commit
provato, `0342af8` (`Update 2.0.17`).

**Procedura**, come §6.1-septuagies-quinquies, con tre cose in più da tenere:
- **Bozza prima, pubblica dopo**: `gh release create --draft`, confronto di grandezza e impronta, poi `gh release edit --draft=false --latest`. Così nessun
  PC può vedere una versione senza il suo file.
- **`Directory.Build.props`**: nelle build Release il percorso del progetto diventa `/_/`. Fino alla 2.0.16 le DLL pubblicate contenevano il nome
  utente di Windows di chi le compilava.
- **Aggiornamento provato davvero**: la 2.0.16 scaricata da GitHub, con il suo nome vero, si è chiusa dopo 11 s e riaperta come 2.0.17 dopo 15.

**Pacchetto.** `PersonalAutomationTool.exe`, **100 923 642 byte**, sha256 `f33b5d0a09c35597f27b2fb11e606cdd628696628bb2c40208147d6092da23da`. 279 file; il seed
`train_software.db` ora è dentro la DLL di Milano. Nessun indirizzo, cognome, seriale o percorso personale.

**Prova.** Suite 2288/2288. Finestra in 4,1 s; Milano → Fiorenza → Milano, dati letti da SharePoint, nessun errore nei log. Avviando Milano si aggiunge
una riga a `LOG & DUMP\REALTIME IMC AV Milano - letture.log`: è normale.

⚠️ **Non verificati**: la migrazione sul PC di un tecnico; server vero; bozze dentro Outlook; Sposta e Riporta a Fiorenza sulla cartella vera; uscita
dal menu dell'icona con un lavoro in corso.

### 6.1-nonagies-bis I nomi degli allegati delle mail «DDC & Report», scansione dell'OdL compresa (24/12/2026) ⭐⭐⭐

**Da dove vengono.** 1010 mail «DDC & Report» lette in sola lettura. Ogni collega ha le sue varianti: vale la forma di chi usa il programma, che nelle sue mail
è sempre la stessa. Tutto sta in `NomiFiorenza`.

| File | Nome |
|---|---|
| Report | `Report ETR522-017 Cab2 IMC Fiorenza 211226 Verdi M.pdf` |
| DDC | `DDC ETR522-017 Cab2 IMC Fiorenza 211226 Verdi M.pdf` |
| NC | `NC ETR522 Cab2 SR1250031  IMC Fiorenza 211226 Verdi M.pdf`: **senza treno e con due spazi** prima dell'impianto |
| OdL | `OdL N°=100001234567 ETR 522 (521-S1)-817 CAB2.pdf`: l'8 davanti al treno è la cabina 2; `ETR 521 (ALA RV)`; `ETR 421-018 CAB1`; `…-017 Cab1 & Cab2` |

Gli altri allegati (collaudi, checklist, test report) non hanno una forma comune: tengono il loro nome.

**L'OdL** (`OrdineDiLavoro` legge i nomi, `OrdiniInCartella` li corregge, `FileIntervento.MettiOrdine` copia):
- **Il nome segue l'avviso dell'intervento**: nelle mail i due numeri coincidono sempre. Scritto o corretto l'avviso, il file si rinomina da solo; si ricontrolla prima
  di ogni mail. Un avviso ha 12 cifre e comincia per 1000: finché non è intero non si rinomina nulla.
- **Una scansione con il nome dello scanner** si può lasciare sulla pagina: se non è chiaro di quale cabina è, si chiede. Anche da «Nuovo intervento».
- **Se l'OdL dice un altro avviso** decide il tecnico: intervento e nome non si contraddicono mai. L'OdL di un altro treno, trascinato, si rifiuta; scelto con
  il pulsante, si chiede (§6.1-nonagies-quindecies).
- **Una scansione rifatta** prende il posto di quella di prima, che resta accanto come `… - precedente.pdf` e non si allega.
- **Non si aggiungono** copie di Report, DDC e NC (partirebbero due DDC) né un OdL che non è un PDF.

**Verifica.** Nomi ricostruiti e confrontati con quelli veri: Report, DDC e OdL identici in 330 mail su 333 (nelle altre 3 il file spedito non corrisponde all'oggetto),
NC in 63 su 68 (4 sono senza ticket, 1 ha uno spazio solo). Letti 895 OdL su 895, di tutti i colleghi; nessuno degli altri 2215 PDF scambiato per una scansione. Suite 2323/2323.
**Non provato** nel programma aperto con uno scanner e Outlook veri.

### 6.1-nonagies-ter Release 2.0.18: i nomi degli allegati di Fiorenza (24/12/2026) ⭐⭐

Contenuto: §6.1-nonagies-bis; a Milano non cambia nulla. Procedura di §6.1-nonagies-semel. Commit `ebc090f` (`Update 2.0.18`).

**Pacchetto.** `PersonalAutomationTool.exe`, **100 982 288 byte**, sha256 `dd311cba280795c4ea4cad1eb589505c202bb935a08ab46a142e950f9ad1e1f2`, 279 file, nessun dato vero.

**Prova.** Suite 2323/2323. Finestra in 3,5 s, passaggio fra i due cantieri, dati da SharePoint, nessun errore nei log. La 2.0.17 scaricata da GitHub si è riaperta come
2.0.18 dopo 7 s. ⚠️ **Non verificati**: la scansione dell'OdL da uno scanner vero, le bozze dentro Outlook, e ciò che restava aperto dalla 2.0.17.

### 6.1-nonagies-quater «Nuovo intervento» più ampio nei due cantieri, senza il riquadro dell'OdL a Fiorenza (24/12/2026) ⭐

**Richiesta.** A Fiorenza togliere il riquadro dell'OdL in cima alla pagina e dare più spazio: i pulsanti di scelta erano tagliati in fondo. Poi le stesse
misure a Milano (`CartelleView`), dove si tagliavano i treni.

- **Riquadro e «Compila da OdL…» tolti**, solo a Fiorenza. Trascinare un OdL sulla pagina funziona ancora: i file presi si leggono in verde sotto i ticket, perché entrano nell'intervento.
- **Il taglio**: le pillole hanno 8 px sotto, compensati da un margine negativo della lista. L'ultima riga toccava così il fondo della sezione, e al 125%
  l'arrotondamento di 18 + 20 px di margini la tagliava di un pixel. Ora gli 8 px restano dentro la sezione. **Un elenco di pillole in fondo a un riquadro
  non deve avere il margine negativo.**
- **Misure**: pagina fino a 1560 px (era 1280), anteprima da 390 a 480 secondo lo spazio, campi e pillole alti 40. Uguali nei due cantieri ma scritte in
  ognuno, e solo in questa pagina.
- **Pillole di Milano**: con `CornerRadius="99"` WPF disegnava ellissi. Il raggio è la metà dell'altezza, 20.

**Verifica.** Suite 2323/2323. Le due pagine disegnate al 125% a 764, 1130, 1300 e 1812 px, prima e dopo, con dati di prova.

### 6.1-nonagies-quinquies Sostituzione dei componenti a Fiorenza: due cataloghi, un campo di ricerca (24/12/2026) ⭐⭐⭐

**Richiesta.** Nome e part number degli apparati sostituiti si scelgono da un elenco, non si scrivono: lo stesso elenco nella mail «DDC & Report», nel foglio
di lavoro e nella NC, e sempre quello del treno su cui si lavora. Mai un elenco unico fra 421/522 e 521.

**I due file.** «421 - 522.xls» e «521.xls» sono rapporti esportati dal sistema delle non conformità: `.xls` BIFF8, protetti con la password predefinita di Excel
(RC4). Il foglio «Non Conformità» ha un menù che pesca i nomi dalla colonna «Descrizione Prodotto» del foglio «Rapporto1_1»; il PN è «Part Number Prodotto» della
stessa riga.
- ⚠️ **Un apparato ha un PN solo, quello del menù** (corretto dall'utente il 24/12/2026). Il foglio `ATTREZZAGGIO_HW` ne elenca altri per la stessa posizione, ma con `FL_VALIDO` = «N»: non sono
  alternative ammesse, come si era creduto all'inizio, e non si leggono. `FL_VALIDO` non serve da filtro: è «N» anche per apparati che il menù propone (le antenne GSMR del 421).
- 421/522: 43 apparati; 521: 49. Nessun apparato senza PN.
- «NULLA RISCONTRATO» e «CABLAGGIO» sono voci del menù e non pezzi: il foglio scrive `###` in PN, seriali e revisione, e così fanno NC e foglio di lavoro.
  Le righe del software non hanno un PN e restano fuori. Nel foglio non c'è nessuna voce «Altro»: non c'è nemmeno qui.
- Il file 421/522 è l'esportazione di un solo ETR522, ma vale anche per i 421: confrontato con l'esportazione di un ETR421, ha gli stessi 43 apparati con gli stessi PN. Cambia solo l'ordine
  delle parole nel nome delle due BLTX («ASSEMBLY BOARD» sul 522, «BOARD ASSEMBLY» sul 421); si usa quello del 522. Nessun sotto-filtro.
- I rapporti contengono seriali veri: dai file si ricavano solo nome e PN, e nel repository non entra né un file né un catalogo (`.gitignore`).

**Cataloghi** (`Componenti/`).
- `CartellaXls` + `ContenitoreXls` + `CifraturaXls` leggono il `.xls` da una copia in memoria (`FileShare.ReadWrite | Delete`), senza Excel e senza pacchetti nuovi.
- `EstrattoreCatalogo` legge nel file **di quale treno è**: il nome del file non conta.
- `CatalogoComponenti` è immutabile e di una famiglia sola: il costruttore rifiuta voci di due. `FamigliaTreni` decide: ETR521-S1, ETR522 e «…FNM» sono 421/522.
- Dal 25/12/2026 il programma non cerca più gli Excel, né in Download né altrove: i cataloghi arrivano da `componenti_fiorenza.db` su SharePoint (§6.1-nonagies-octies).

**Campo di ricerca** (`ComponentSearchPicker` + `SceltaComponenteViewModel`), uno solo per tutte le pagine. Si cerca per parole, nel nome e nel PN; prima vengono le voci in
cui ogni parola ne inizia una («piastra r» propone subito la R). Un testo fuori elenco non diventa mai una scelta: si scarta, torna quella di prima e un avviso lo dice.

**Dove si usa.**
- *Interventi, «Dati»*: ogni apparato ha il suo riquadro, nome e PN su una riga tutta loro. Stretto, il nome si tagliava proprio sulla N o sulla R finale.
- *Mail*: una riga per apparato dentro DESCRIZIONE INTERVENTO («Componente sostituito: NOME - P/N … - S/N rimosso … - S/N installato … - Rev. …»). **Senza sostituzioni la mail
  è identica a prima.** «Email» mostra l'anteprima, dalla stessa funzione che compone la mail (`ComposizioneMail.Tabella`).
- *NC e foglio di lavoro*: «Sostituzione componenti» sopra la pagina; le celle di nome e PN si scrivono solo da lì. Nel foglio di un intervento non c'è più (§6.1-nonagies-quaterdecies).
- **La fonte è una sola, l'intervento.** Una correzione degli apparati fatta sulla NC o sul foglio torna lì (`ApparatiIntervento.Riporta`), e da lì nella mail e negli altri
  documenti. Prima di documenti e mail `CatenaIntervento.Ferma` controlla che ogni apparato sia nel catalogo del treno e che i documenti corretti a mano dicano lo stesso.
- *Cambio di treno* nella pagina di un documento: gli apparati che il catalogo nuovo non ha si tolgono solo dopo una conferma; con «No» torna il treno di prima.

**Il nome nel foglio di lavoro si accorcia, se non entra.** La casella tiene 12,1 volte l'altezza del suo Tahoma grassetto, e sette o otto nomi per catalogo sono più larghi: il documento non
si generava, e un nome scelto da un elenco non si può accorciare a mano. `NomiFiorenza.ApparatoNelFoglio` toglie le ultime parole, mai la N o la R in fondo. Il formato della
cella non si tocca, perché il documento deve restare uguale al modello. PN accanto, NC e mail restano interi. `CatalogoComponenti.Trova` riconosce il nome breve solo se,
con quel PN, può essere una voce sola. **I test con documenti finti non lo vedevano**: è uscito solo generando con i modelli veri.

**Verifica.** Suite 2419/2419 (96 test nuovi). Con copie dei due file e dei modelli, ed Excel vero: DDC, NC, foglio e mail per ETR421, ETR521-S1 ed ETR521, con gli stessi nome e PN; Blueprints e file originali
con lo stesso SHA-256 di prima. Lettore confrontato riga per riga con ciò che estrae Excel. Pagine disegnate al 125%, larghe e strette. ⚠️ **Non verificati**: la mail dentro
Outlook, il programma avviato e usato a mano, i file letti da SharePoint (là non ci sono ancora).

### 6.1-nonagies-sexies CID e firma PNG nel riquadro di ISCOT: Report e DDC di Fiorenza (24/12/2026) ⭐⭐⭐

**Richiesta.** CID in stampatello maiuscolo e firma del tecnico, da un PNG, messi da soli in «Timbro e Firma» del foglio di lavoro (il Report della mail) e della DDC. **Solo nel riquadro di
ISCOT**: mai in quelli di HR-STS, di Hitachi o del cliente. Niente di personale su GitHub.

**Dov'è il riquadro.**

| Documento | ISCOT: si scrive qui | Non si tocca mai |
|---|---|---|
| Foglio di lavoro, foglio «Modulo» | `H54:L54` «Timbro e Firma:», accanto a `B54:G54` «ISCOT» | riga 53: `B53:G53` «Per il Cliente… HR-STS» e `H53:L53` «Per il Cliente»; `H7` «CT HitachiRail» |
| DDC | sopra la riga di «Timbro e firma / Referente ISCOT», ultima colonna in basso | «Cliente: Hitachi», in alto |

Nel corpo della mail e nella NC un riquadro così non c'è: la firma sta solo negli allegati. Il CID nel testo («Nome Manutentore», «Tecnico») esce maiuscolo dal profilo.

**Impostazioni › «Timbro e Firma (ISCOT)»** (`TimbroFirma/TimbroFirmaView`). Il CID è quello del profilo utente, uno solo: `ProfiloFiorenza` lo rende maiuscolo leggendo e salvando, quindi vale
anche per un file cambiato a mano. La firma si copia in `sites\imc_fiorenza\signature\user_signature.png`, e il file scelto si può poi eliminare.
- `ImmagineFirma` accetta solo un PNG vero e intero: firma del formato, somma di controllo di ogni blocco, fine del file. ⚠️ **Windows un PNG tagliato a metà lo disegna lo stesso**, senza errori:
  senza questo controllo in un documento uscirebbe mezza firma.
- Toglie i margini trasparenti o bianchi, porta il lato lungo a 1600 punti al massimo e riscrive il file senza autore, data o altre note. Le proporzioni non cambiano mai.
- `profilo_utente.json` ha la voce `firma` con il percorso relativo, mai quello del file scelto. Una copia illeggibile non ferma nulla: lo si dice, e si ricarica o si toglie.

**`FirmaIscot`, un servizio solo per i due documenti.**
- *Prima*, `Verifica`: il riquadro si riconosce dalle parole. Servono «ISCOT» e «Timbro e Firma» affiancati; HR-STS, Hitachi o cliente in uno dei due fanno rifiutare. Nel foglio la coppia si
  cerca per testo (`SchemaModulo.CelleTimbro`) e dev'essere una sola.
- *Durante*, `Disponi`: CID con il carattere del modulo e firma di fianco, grande quanto permette il posto.
- *Dopo*, `Controlla`: il CID si rilegge dal PDF, la firma si vede e non lo copre. Il confronto con il modello esclude solo i due riquadri di CID e firma, e un punto diverso altrove ferma tutto.
- Se il riquadro non si riconosce il documento esce **senza** firma e un avviso lo dice; dalla pagina del documento prima si chiede.
- Nel foglio l'immagine si aggiunge al disegno che ha già il logo (`CartellaExcel.Compila`, un `oneCellAnchor`); nel PDF è un oggetto con la sua trasparenza (`AggiuntaPdf.Immagine`). Si parte
  sempre dal modello, quindi due firme non si sovrappongono mai.

**Nell'intervento.**
- CID e firma vanno **solo negli interventi a nome di chi usa il programma**; su quello di un altro tecnico no, e lo si dice.
- Con la firma caricata la DDC nasce firmata: `CatenaIntervento` non si ferma più ad aspettarla e apre subito le mail. Senza firma tutto va come prima.
- `DocumentoFatto` ricorda l'impronta di CID e firma. Se cambiano, i documenti non ancora firmati a mano diventano «da rifare» (`StatoDocumento.AltroTimbro`); un intervento concluso non si
  riapre, e un documento firmato a mano non si tocca. I vecchi `interventi.json` si leggono come prima.
- Ciò che manca si legge prima di generare, in «Strumenti e documenti» dei «Dati» e nella pagina del documento, che mostra CID e firma già al loro posto.

⚠️ **Una funzione passata a Excel non si chiama con un argomento `dynamic`.** `ExcelNascosto.Lavora` chiamava `lavoro(aperta, …)`: la chiamata si risolveva a run time e, appena il risultato
conteneva un tipo privato, falliva con «inaccessible due to its protection level». Compilazione e test, che non avviano Excel, non lo vedevano: è uscito solo con il modello vero.

**Verifica.** Suite 2470/2470 (51 test nuovi), architettura 20/20. Con copie dei modelli veri, Excel vero, il CID `  ab1234  ` e firme inventate (trasparente, su fondo bianco, alta, larghissima; solo CID,
solo firma, niente): **0 punti diversi** fuori da CID e firma, proporzioni uguali al file, modelli con lo stesso SHA-256, firma ancora valida dopo aver eliminato il PNG di partenza. Con «HITACHI» o
«HR-STS» al posto di «ISCOT» il foglio non si firma. ⚠️ **Non verificati**: una firma vera, la stampa su carta, il programma avviato e usato a mano, la mail dentro Outlook.

### 6.1-nonagies-septies Release 2.0.19: componenti dai cataloghi, CID e firma, «Nuovo intervento» più ampio (25/12/2026) ⭐⭐

Contenuto: §6.1-nonagies-quater, -quinquies e -sexies (commit `5d9db46`). A Milano cambia solo «Nuovo intervento». Procedura di §6.1-nonagies-semel. Commit `d3e8d15` (`Update 2.0.19`).

**Pacchetto.** `PersonalAutomationTool.exe`, **101 278 104 byte**, sha256 `d13451632266cf72456aa0aaa490747bb1e3e340e3060dfb828edf1266a6c76c`, 279 file. Nessun indirizzo, cognome, seriale, CID o percorso personale.

**Prova.** Suite 2470/2470. Finestra in 3,7 s; a Fiorenza Panoramica, «Nuovo intervento» e Impostazioni con la scheda «Timbro e Firma (ISCOT)» e i due cataloghi letti; dati da SharePoint, nessun errore nei log. La 2.0.18
scaricata da GitHub si è riaperta come 2.0.19 dopo 11 s. Provata solo a Fiorenza: con Outlook aperto, Milano avrebbe letto la posta vera.

⚠️ **La 2.0.19 cerca i due file dei cataloghi su SharePoint e in Download** (poi non più: §6.1-nonagies-octies). Su un PC che non li trova non si può scegliere un apparato, e un intervento con una sostituzione si ferma prima di documenti e mail finché non si sceglie il file in
Impostazioni. ⚠️ **Non verificati**: Milano nel pacchetto definitivo, e ciò che è elencato nelle tre sezioni.

### 6.1-nonagies-octies I cataloghi dei componenti in un database su SharePoint (25/12/2026) ⭐⭐⭐

**Richiesta.** I cataloghi non devono dipendere dalla cartella Download: un database con tutto il necessario, nella cartella SharePoint. Sostituisce la ricerca dei `.xls` della 2.0.19.

**`componenti_fiorenza.db`**, nella stessa cartella di `treni_fiorenza.db` e `strumenti_fiorenza.db` (`CartellaCondivisa.Risolvi`). Una tabella, `componenti`: `id` (l'ordine dell'elenco), `famiglia`
(`ETR_421_522` / `ETR_521`), `nome`, `part_number` (`###` per «NULLA RISCONTRATO» e «CABLAGGIO»), unici `famiglia` + `nome`. Nessun seriale. Un file solo, ma i cataloghi restano due:
chi cerca un apparato dice sempre di quale famiglia.
- Caricato su SharePoint il 25/12/2026, su richiesta dell'utente: 43 apparati per i 421/522 e 49 per il 521, riletti uguali agli Excel. Non va mai nel repository (`*.db` è ignorato).
- `DatabaseComponenti` lo legge e lo crea. Un file a cui manca una famiglia, o con una riga sbagliata, si rifiuta per intero e dice quale riga.
- `CataloghiComponenti` lo legge soltanto, da una copia in memoria e se è cambiato (data e dimensione, poi SHA-256): all'avvio, tornando sulla finestra e aprendo le pagine che lo usano. Se manca o non è valido
  resta l'ultima versione buona, anche in `sites\imc_fiorenza\cataloghi\componenti_fiorenza.db`.
- `DatabaseCondiviso` è il lettore di database che `FonteTabella` (treni, rubrica) teneva per sé: ora lo usano anche i componenti, e per creare i file gli strumenti.

**Quando un catalogo cambia.** Impostazioni di Fiorenza → «Cataloghi dei componenti» → «Crea da Excel…»: si scelgono uno o entrambi i rapporti (un treno di cui non si sceglie il file resta com'è), si salva il
database e lo si mette nella cartella condivisa con lo stesso nome. Il programma non scrive mai su SharePoint da sé. «Rileggi da SharePoint» lo rilegge subito.

Tolti: `ArchivioCataloghi` (copie JSON), la scelta a mano di un `.xls`, la ricerca in SharePoint e in Download per nome di file. I JSON che la 2.0.19 può aver lasciato in `cataloghi\` non si leggono più.

⚠️ **La 2.0.19 non conosce il database**: continua a cercare i `.xls`. Serve la 2.0.20 (§6.1-nonagies-novies).

### 6.1-nonagies-novies Release 2.0.20: i cataloghi dei componenti da SharePoint (25/12/2026) ⭐⭐

Contenuto: §6.1-nonagies-octies (commit `8beaf93`). A Milano non cambia nulla. Procedura di §6.1-nonagies-semel. Commit `d059e13` (`Update 2.0.20`).

**Pacchetto.** `PersonalAutomationTool.exe`, **101 275 945 byte**, sha256 `d08602bd06bda0807d09b7e8d7356aefc3c7c4678973703990dfa87d276b0b22`, 279 file. Nessun indirizzo, CID, seriale o percorso personale; i part number
presenti sono quelli dell'elenco LRU di Milano, già pubblici.

**Prova.** Suite 2466/2466. Finestra in 3,6 s; a Fiorenza Impostazioni mostra i due cataloghi (43 e 49 apparati) letti da `componenti_fiorenza.db` su SharePoint, nessun errore nei log, cartella condivisa invariata. La 2.0.19
scaricata da GitHub si è riaperta come 2.0.20 dopo 7 s. ⚠️ **Non verificati**: Milano nel pacchetto definitivo (Outlook aperto, avrebbe letto la posta vera) e la prima lettura su un PC dove il database è ancora «solo online».

### 6.1-nonagies-decies «Nuovo intervento» di Fiorenza non chiede più avviso e impianto (27/12/2026) ⭐

**Richiesta.** Avviso e impianto non vanno nella creazione della cartella: nei nomi delle cartelle non entrano. Si scrivono tutti e due nell'intervento.

- **Avviso**: tolti «Avviso 1» e «Avviso 2». Trascinando un OdL entra ancora da solo: lo dice il nome del file, che si legge in verde sotto i ticket. Ogni cabina prende solo quello
  dei suoi OdL (`NuovoInterventoViewModel.Comincia`). Senza OdL resta vuota: prima prendeva quello dell'altra («vuoto se è lo stesso»), ma ora non lo si vedrebbe. «Completa
  intervento» dice già quando manca.
- **Impianto**: ogni intervento comincia a IMC Fiorenza; Camnago e Novate si scelgono in cima all'intervento.
- ⚠️ **Ricreando le cartelle di un intervento che c'è già** (es. il DUMP dopo) l'impianto resta quello scelto. Prima `ArchivioInterventi.Aggiungi` lo sostituiva con quello della pagina:
  senza la scelta, un intervento di Camnago sarebbe tornato a Fiorenza in silenzio, documenti compresi.

**Verifica.** Suite 2468/2468. Pagina disegnata a 1300 e 764 px. **Non provato** nel programma aperto.

### 6.1-nonagies-undecies Il punto 1 dell'intervento di Fiorenza: ordine dei campi, orologi, macro, spunta dei componenti (27/12/2026) ⭐⭐⭐

**Richiesta.** Un ordine preciso dei dati, le sole macro che servono, orari che non si possono sbagliare, componenti solo se richiesti.

**L'ordine** (`InterventiView.xaml`, lo controlla `Dati_NellOrdineGiusto`): cantiere → avviso e OdL (per cabina, o uno per il treno se è una scadenza: §6.1-nonagies-quindecies) → avaria (con il tipo di intervento sotto) → descrizione →
data e ora dell'avaria, giorno dell'intervento e tecnico, inizio, fine, tempo effettivo → strumenti e documenti (§6.1-nonagies-duodecies) → «Sostituzione componente».

**Le macro** (`TestiRicorrenti`). Tutte quelle dell'avaria scrivono avaria, descrizione e **Programmata**, piastre comprese (prima erano correttive).

| Pulsante | Avaria | Descrizione |
|---|---|---|
| Scadenza 6 / 12 / 24 mesi | Scadenza N mesi | Eseguiti controlli N mesi come da Check-list con esito positivo |
| Piastra N Scadenza (idem R) | Piastra pneumatica N in scadenza di revisione | Eseguita sostituzione piastra pneumatica N per prossima scadenza con esito positivo. |
| Piastre in Scadenza | Piastre pneumatiche N e R in scadenza di revisione | Eseguita sostituzione piastra pneumatica N e R per prossima scadenza con esito positivo. |
| ND Scarico dati | | Dai controlli statici effettuati non si riscontrano anomalie al SSB. Eseguito scarico dati diagnostici per analisi. |
| ADR | | Eseguita ADR con esito positivo. (lo stesso se «ADR» si scrive a mano nell'avaria) |

- «ND Scarico dati» e «ADR» li ha dettati l'utente. I testi delle piastre sono **bozze da confermare**, adattate da quelli che c'erano.
- Se la descrizione l'ha scritta il tecnico, prima di sostituirla si chiede. Scrivendo l'avaria a mano non la si tocca mai.
- In Report Interventi una riga con un componente resta «CORRETTIVA CON SOSTITUZIONE» anche se l'intervento è Programmata: è la regola di prima (`RigaReport.Tipologia`).

**Data e ora dell'avaria**: due campi, ma nell'archivio e nei documenti resta la casella sola «18/12/2026 - 08:27» (`MomentoAvaria`). Un testo di prima che non si capisce resta com'è finché
non si sceglie una data. **`CampoOra`** è lo stesso controllo per tutti gli orari; le regole sono in `MascheraOra`, senza WPF. Ai dati passa solo un orario intero o vuoto, e un «1:15» di prima
si vede «01:15» senza riscriverlo: altrimenti aprire un intervento chiuso ne farebbe risultare cambiati i documenti.

**Tempo effettivo**: `Intervento.TempoManuale`, null = dagli orari. Report e NC leggono `Precompilazione.Durata`; i giorni effettivi vengono sempre dagli orari.

**Sostituzione componente**: la spunta è una sola per tutto l'intervento e non si salva: è accesa se c'è almeno un componente. Accendendola compaiono le piastre che l'avaria nomina, altrimenti
una riga vuota (con due cabine nessuna: si aggiunge dove serve). Le macro non aggiungono più componenti da sole. Spegnendola si chiede conferma se c'è scritto qualcosa, poi
`Intervento.SenzaSostituzioni` toglie anche le correzioni a mano di NC e righe dei componenti nel Report: nessun residuo.

**OdL**: la finestra si apre in `work`; se manca, nella cartella più vicina che c'è (`CartellaWork.PiuVicina`), e lo si dice nel resoconto. Toglierlo dall'intervento non cancella il file.

**Verifica.** 2533 test (65 nuovi). ⚠️ Compilando con `--artifacts-path` fuori dal repository (serve quando il programma è aperto) i 16 test che leggono i sorgenti falliscono con «Cartella del
repository non trovata»: provati in Release. Pagina disegnata a 1300 e 900 px. Sui modelli veri, in copia e con Excel vero: sei Report (uno per macro), una NC, una DDC, nessun testo tagliato.
**Non provato** nel programma aperto, compresa la finestra vera per scegliere il PDF.

### 6.1-nonagies-duodecies I documenti dell'intervento di Fiorenza si compilano dai «Dati»: quattro schede, un pulsante per documento (27/12/2026) ⭐⭐⭐

**Richiesta.** Via il punto 4 «Documenti»: strumenti, stato e compilazione nel punto 1, con «Compila Report», «Compila DDC» e «Compila NC» separati. Le schede sono quattro (l'ordine di adesso è in §6.1-nonagies-terdecies): Dati, LOG e DUMP,
Report Interventi, Email. Non ci sono pulsanti Avanti/Indietro, si va cliccando sulle schede; quella aperta non si salva su disco, quindi niente da convertire negli interventi di prima.

**Dove.** Il riquadro «Strumenti e documenti» (`PannelloDocumenti` in `InterventiView.xaml`) sta dopo data e orari e subito prima della spunta «Sostituzione componente»: gli orari vanno nel
Report, e si scrivono prima di compilarlo. `Dati_NellOrdineGiusto` controlla l'ordine. «Compila NC» si vede solo con la spunta.

**Un documento alla volta** (`CatenaIntervento.DocumentiAsync(id, pagina, …)`; senza pagina li fa tutti, come lasciando i «Dati»). Ogni pulsante fa il suo documento per **tutte le cabine**
e non tocca gli altri, nemmeno per togliere un file col nome di prima (`NomiFiorenza.Pagina` dice di chi è un file). Si riparte sempre dal modello, quindi CID e firma non si raddoppiano.

| Pulsante | Si ferma se |
|---|---|
| Compila Report | manca avaria o descrizione; un componente è scritto a metà o fuori catalogo. Con la sola spunta, e nessun componente scritto, si compila e lo si dice |
| Compila DDC | mai per dati mancanti: non parla di avaria né di componenti. Un avviso vuoto si segnala |
| Compila NC | manca l'avaria; un componente manca, è incompleto o è fuori catalogo |

La mail e i documenti che si compilano da soli controllano tutto. Aggiunto un componente dopo il Report, il Report risulta «da rifare»: ha una riga in più.

**Lo stato.** «Dati» è fatto solo quando i documenti sono pronti e la DDC è firmata (`StatoDati`). Nell'elenco «Mail da preparare» compare quando ci sono **tutti** i file attesi
(`NomiFiorenza.FileDeiDocumenti`): prima bastava il primo, e con un pulsante per documento sarebbe stato sbagliato. La mail cerca gli allegati per nome nella cartella del treno: non sa da dove
sono stati compilati.

**Verifica.** 5 test nuovi (4 in `CatenaInterventoTests`, 1 in `InterventiViewModelTests`), Fiorenza 782/782. Con copie dei modelli veri ed Excel vero: DDC da sola, Report da solo, NC, Report rifatto
con il componente; CID e firma una volta sola e solo nel riquadro di ISCOT, modelli identici a prima.

### 6.1-nonagies-terdecies LOG e DUMP per ultimi e facoltativi negli interventi di Fiorenza (27/12/2026) ⭐⭐

**Richiesta.** LOG e DUMP dopo la mail, ultimi della lista, e mai d'impedimento alla chiusura: non sono sempre richiesti. Le schede sono Dati, Report Interventi, Email, LOG e DUMP.

- **Chiuso** (`Intervento.Concluso`) vuol dire, come prima, che le mail sono state preparate. LOG e DUMP non contano.
- **ZIP e invio in rete** hanno solo i loro pulsanti, nella loro scheda: prima li faceva anche «Completa intervento», tolto (§6.1-nonagies-sexdecies).
- **Senza file scaricati** (`StatoIntervento.DaMandare`) si saltano, senza avvisi e senza collegarsi. La scheda dice «solo se richiesti» e non è mai «il prossimo passo»; con dei file nelle cartelle
  lo diventa, dopo la mail. Una cartella LOG piena e una DUMP vuota vanno bene: basta lo ZIP di quella piena (`Compressi`).
- **Passaggio consegne**: «LOG e DUMP in rete» resta da fare solo se c'è qualcosa di scaricato e non inviato, ed è l'ultima voce.

⚠️ «Scarico dati» nel Report Interventi è «Si» se nelle cartelle c'è già un file quando si scrive la riga. Il Report ora viene prima: se i file si copiano dopo, il campo va messo a mano.

### 6.1-nonagies-quaterdecies Il Report di Fiorenza: apparati solo dai «Dati», Sottosistema SSB dal software (27/12/2026) ⭐⭐

**Apparati.** Aperto da un intervento, il foglio di lavoro non ha più il riquadro «Sostituzione componenti» sopra la pagina: si scelgono nei «Dati», e lì era un doppione
(`ComponentiDocumento.DaiDati`, `DocumentoViewModel.HaApparati`). Nome e PN si leggono soltanto, seriali e revisione si correggono ancora. Il riquadro resta nella NC, che la richiesta non
nominava, e nel foglio aperto da solo dalla ricerca del menu: lì è l'unico modo di riempire quelle celle.
Una vecchia correzione su nome e PN fatta da quella pagina non conta più quando si riapre: senza riquadro non si potrebbe togliere.

**Sottosistema SSB** (`Precompilazione.Sottosistema`), regola del committente:

| Software | Voce |
|---|---|
| `ELO 00.00.0009` | ELO SCMT |
| BL3 (`ELO_ERTMS_BL3_…`) | ELO ERTMS SCMT |
| STB Regional, solo ETR521 | SCMT (prima `SCMT\STB`) |
| altro, o mancante | vuoto, e «Compila Report» lo dice: il modello parte da «ELO SCMT», che lì sarebbe inventato |

- Una voce scelta a mano vince sempre. Doc. di riferimento e revisione dell'STB non cambiano.
- `ModelliVeri_SePresenti…` controlla che le voci siano nel menu vero: una scritta diversamente verrebbe scartata in silenzio e resterebbe quella del modello.
- ⚠️ Il PDF ha **sotto** il menu il testo della cella B18 del modello, sempre «ELO SCMT»: non si vede, ma si trova cercando o copiando. È così anche compilando da Excel. Per controllare la voce
  si guarda la pagina, non il testo estratto.
- I Report BL3 e STB già compilati risultano «da rifare», anche negli interventi chiusi: i loro dati sono cambiati. Nessuno si tocca finché non lo si ricompila.

**Verifica.** Suite 2551/2551. Con una copia del modello vero ed Excel vero: le tre voci e il caso sconosciuto, guardati nel PDF; originali identici a prima.

### 6.1-nonagies-quindecies L'OdL di Fiorenza: uno solo per le scadenze, e il file con il nome di un altro treno (27/12/2026) ⭐⭐

**Una scadenza ha un avviso e un OdL per tutto il treno**, una correttiva uno per cabina: lo decide «Tipo di intervento» (`Intervento.PerOrdine`, `OrdineViewModel`, una riga per gruppo).
- Passando a «Programmata», ciò che ha una cabina vale anche per l'altra che non ce l'ha (`Intervento.ConOrdineUnico`). Se avvisi o file sono già diversi le righe restano due: quale tenere
  lo decide il tecnico, svuotando l'avviso e togliendo l'OdL di una. Tornando a «Correttiva» ognuna tiene quello che aveva.
- L'OdL vale per il treno anche se il suo nome dice una cabina sola: diventa `… Cab1 & Cab2.pdf` e si allega a tutte e due le mail. **Due** file lasciati insieme invece sono uno per cabina:
  il secondo prenderebbe il posto del primo. Due treni hanno sempre ognuno il suo.
- Si allinea solo cambiando avaria o tipo, o aggiungendo e togliendo un file, mai a ogni tasto: chi riscrive un numero non se lo vede cambiare sotto le mani.

**«Non mi fa caricare l'OdL».** Il PDF scelto aveva il nome dell'OdL di un altro treno (glielo aveva dato il programma in un altro intervento) e si rifiutava con una riga sola nel resoconto,
facile da non vedere. Ora, se è scelto con il pulsante, si chiede dicendo i due treni, con «No» già pronto: può essere il file giusto con il nome sbagliato. Con «Sì» prende il nome di questo
treno, ma **non il numero d'avviso** che ha nel nome. Trascinato si rifiuta ancora, e il messaggio dice come fare. Un errore imprevisto nella scelta di un file ora si vede: prima si perdeva.

**Verifica.** Suite 2555/2555 (4 nuovi); pagina disegnata nei due casi.

### 6.1-nonagies-sexdecies I documenti di Fiorenza si compilano da soli, via «Completa intervento» (27/12/2026) ⭐⭐⭐

**Richiesta.** Report e DDC generati passando alla pagina dopo, aggiornati se cambiano i dati, ancora correggibili a mano; tolto il pulsante in alto, che confondeva.

- **Lasciando i «Dati»** (`ApriSchedaCommand` → `InterventiViewModel.AggiornaDocumentiAsync`) si compila ciò che manca o non dice più ciò che dicono i dati (`CatenaIntervento.DaCompilare`), **NC comprese**:
  le faceva il pulsante tolto, e la mail senza partirebbe con un avviso soltanto. Se è tutto a posto non si vede nulla. Non a ogni tasto: ogni documento avvia Excel. Cambiati i dati mentre si
  compila, si riguarda appena finito. Con dati a metà non si compila niente e si dice che cosa manca.
- **«Prepara mail»** (`DocumentiEMailAsync`) aggiorna prima i documenti: gli allegati sono sempre quelli di adesso, anche se i dati sono cambiati da un'altra scheda (un OdL porta l'avviso).
  DDC senza firma: si chiede se preparare lo stesso la mail; con «No», la risposta già pronta, si apre la DDC.
- **Non si toccano mai** i file firmati o cambiati a mano. Un intervento **chiuso** si rifà da sé solo se i dati sono cambiati da quando è a video (`DocumentiCambiati`): guardarlo dopo una
  versione nuova non deve cambiare documenti già spediti. Se si rifà, si avvisa di preparare di nuovo le mail. «Prepara mail» invece aggiorna sempre: lo chiede il tecnico.
- **«Correggi…» vale più dei «Dati»**, come prima: se poi cambia il dato, quel campo non lo segue e il documento non risulta nemmeno da rifare. Ora la riga del documento lo dice (`SopraIDati`).
- Restano «Compila Report», «Compila DDC» e «Compila NC», per averli subito. ZIP e invio in rete si fanno solo dalla scheda «LOG e DUMP».

**Verifica.** Suite 2556/2556; pagina disegnata prima e dopo. I documenti nascono da `DocumentiAsync`, come con i pulsanti: con Excel vero questo giro automatico non è stato provato.

### 6.1-nonagies-septendecies «Interventi» di Fiorenza senza testata: più spazio alla pagina (27/12/2026) ⭐⭐

**Richiesta.** Via tutto ciò che stava in alto (titolo della pagina, «Nuovo intervento», riquadro con treno e prossimo passo); cartella e cestino sulla riga dell'elenco.

- **In alto ci sono subito le quattro schede.** «Nuovo intervento» resta nel menu a sinistra, nella Panoramica e con Ctrl+N; `InterventiViewModel.NuovoCommand` non c'è più.
- **Cartella e cestino** sono sulla riga scelta e su quella sotto il mouse, e valgono per **la loro riga** (`CommandParameter` = `VoceIntervento`), anche se a video c'è un altro intervento, che resta aperto.
- **Quale intervento è a video lo dice solo la riga accesa**, quindi deve vedersi sempre, o si compila il treno sbagliato: la ricerca non la nasconde più (il filtro di `Visibili` la tiene, e
  `NessunoTrovato` conta solo chi corrisponde), e scelto da un'altra pagina l'elenco scorre fin lì. Il prossimo passo (`ProssimoPasso`) è il suggerimento di quella riga.
- **Avanzamento e resoconto** (`RiquadroLavoro`) compaiono solo quando servono, sotto le schede, che così non si spostano da sotto il mouse; il resoconto si chiude con la «×» (`ChiudiEsitiCommand`).

**Verifica.** Suite 2558/2558; pagina disegnata su «Dati» e «Report Interventi».

### 6.1-nonagies-octodecies «Consegna materiale» di Fiorenza: la mail per il materiale guasto o da reintegrare (27/12/2026) ⭐⭐⭐

**Richiesta.** Preparare in pochi secondi le mail di consegna del materiale, con il testo ricavato da quelle vere, e i loro destinatari in un elenco a parte. Poi: i destinatari mai sulla
pagina, uno o più materiali compilati da soli dagli interventi da cui vengono le NC, e niente modo di rifare una consegna già fatta.

**Da dove vengono i testi.** 69 consegne vere (marzo–dicembre 2026), lette da Outlook in sola lettura: 46 guasti da treno, 8 da reintegrare, 8 miste, 3 guasti da magazzino, 3 piastre
pneumatiche; una sola per Camnago, nessuna per Novate. L'oggetto comincia sempre con «Consegna», il DDT non c'è mai. Nel repository ci sono solo le frasi, mai un indirizzo, un nome o un S/N.

- **La mail** (`Consegne/`): `ConsegnaMateriale` (tipo, impianto, giorno, pezzi, testi), `ComposizioneConsegna` (oggetto, corpo a elenco o a tabella, HTML, testo semplice, avvisi). In una
  mista i pezzi stanno in sezioni per stato. La quantità si scrive solo se è più di 1; oggi è «in data odierna», gli altri giorni «in data GG/MM/AAAA».
- **La pagina** (`ConsegnaMaterialeView`, chiave `materiale`): modulo a sinistra, anteprima a destra che segue lo scorrimento (sotto, se la finestra è stretta). I pezzi si spuntano
  fra quelli delle NC, si prendono dal catalogo dei treni scelti (mai i due insieme) o si scrivono a mano. `Vista_NienteTagliatoAOgniScala` la disegna dal 100% al 200%: al 125%
  un margine di 10 tagliava il bordo in fondo ai campi. `Display()`, mai `Send()`; se Outlook non risponde restano «Copia oggetto» e «Copia testo» (testo e HTML negli appunti).
- **I pezzi delle NC** (`PezziDaNc`): ogni componente sostituito in un intervento è una NC, e il pezzo tolto è materiale da consegnare. Si spuntano uno o più pezzi e la mail ha nome, P/N, S/N
  tolto, treno, ticket e guasto, con le correzioni fatte a mano sulla NC; l'impianto è quello del primo, e le piastre da sole hanno la loro mail. Tipo e impianto seguono sempre
  i pezzi che ci sono (`SeguiIPezzi`), togliendone uno come riprendendo la consegna, finché non si scelgono a mano (`TipoScelto`, `ImpiantoScelto`). Si propongono solo quelli con nome, P/N e S/N («###» non è un
  pezzo), i 5 più recenti e gli altri a richiesta. Se l'intervento cambia dopo, un avviso dice cosa c'è adesso. Il PDF della NC si allega solo con «Allega le NC»: nelle mail vere quasi mai c'è.
- **Una consegna si fa una volta.** È fatta quando la bozza si apre in Outlook, come per le «DDC & Report»: i suoi pezzi non si propongono più, la pagina si svuota e in «Riprendi» non c'è.
  `Sostituzione.Consegna` (il quando) e `Sostituzione.Id` (chi è, anche se poi lo si corregge o se ne toglie un altro) stanno in `interventi.json` e non toccano i documenti. Un pezzo scritto
  a mano con lo stesso P/N e S/N vale come quello della NC, e se si corregge una riga coi codici di un altro pezzo conta quell'altro. Un componente consegnato e poi tolto dall'intervento resta in
  `Intervento.GiaConsegnate`: riscritto uguale, magari nell'altra cabina, non si ripropone. Una consegna fatta fuori dall'app si dichiara con «Già consegnato»: la posta inviata non si legge.
- **Si torna indietro** con «Non l'ho inviata», finché non si comincia un'altra consegna o si chiude il programma: la rimette tutta sulla pagina, e i suoi pezzi fra quelli da consegnare. Dopo
  «Già consegnato» c'è «Annulla», un pezzo alla volta dall'ultimo, finché non si apre una bozza.
- **Il giorno non cambia da solo.** Finché non si scrive nulla è oggi; poi resta quello in cui si è cominciato, anche dopo mezzanotte o riaprendo il giorno dopo, e un avviso lo dice: la mail
  porta sempre la data che si vede. Nel file si salvano il giorno a video e se è stato scelto a mano (`Data`, `DataScelta`), così l'avviso torna anche riaprendo.
- **Gli stati di una mista** seguono il tipo scelto prima finché non se ne sceglie uno a mano: un pezzo buono non deve finire fra i guasti.
- **Testi personali**: oggetto, apertura e chiusura, per tipo e impianto, in `consegna_materiale.json` con la consegna in corso e le ultime. Il posto no: si sceglie ogni
  volta. Se il disco non risponde la consegna resta in memoria, e uscendo o cambiando cantiere lo si chiede (`NonSalvata`).
- **Mentre Outlook si avvia il modulo è fermo** (`Modificabile`): la bozza è sempre ciò che si vede, e se non si apre è ancora tutto lì. Prima si poteva già scrivere altro, e tenere insieme la bozza in
  arrivo, la correzione e i pezzi segnati voleva stati in più e perdeva dei pezzi: non rimetterlo.
- **«Riprendi»** è un menu con le ultime 5 azzerate o lasciate a metà, mai quelle aperte in Outlook. Ogni consegna ha un `Id`, lo stesso finché la si scrive, la si corregge o la si riprende: corretta
  prende il posto di com'era, svuotata a mano diventa un'altra. Riprenderla non la toglie dal menu, e lasciandola per un'altra ci torna. Prima era un pulsante che le faceva ruotare: con l'elenco
  pieno perdeva proprio quella a metà. La prova `Riprendi_SequenzeACaso` lo controlla con azioni a caso.
- **I destinatari** (`DestinatariConsegna`): un elenco per impianto, in `destinatari_fiorenza_consegna_materiale.json`, prima da SharePoint e poi dalla copia locale:
  `{ "fiorenza": { "a": ["…"], "cc": ["…"] }, "camnago": { … }, "novate": { … } }`. Un impianto può mancare. **Novate senza un elenco suo usa quello di Fiorenza**, con un avviso;
  Camnago no. Sulla pagina gli indirizzi non si vedono e non si cambiano: la bozza li ha già. In Sviluppo › Destinatari mail ha una scheda sua, separata dalle «DDC & Report». L'app non scrive mai su SharePoint.
- **In comune con le «DDC & Report»**: `FonteFile<T>` (copia locale, SharePoint) e `ElencoDestinatariViewModel` con `SchedaDestinatariView`; i dati restano divisi. `DestinatariMail.Elenco` ora
  capisce anche gli indirizzi copiati da Outlook («Cognome, Nome <indirizzo>»).

**Verifica.** Suite 2663/2663 con Outlook, appunti e finestre finti; `Nc_SequenzeACaso` e `Riprendi_SequenzeACaso` anche con 700 semi l'una; sette giri di revisione indipendente. Con l'Outlook vero si è provata solo la ricerca dell'ultima consegna, in lettura: la bozza
passa dalla stessa strada di «Passaggio consegne», ma questa pagina non l'ha ancora aperta davvero.

### 6.1-nonagies-novodecies Release 2.0.21: «Consegna materiale» e l'intervento di Fiorenza in quattro schede (28/12/2026) ⭐⭐

Contenuto: da §6.1-nonagies-decies a §6.1-nonagies-sexdecies e §6.1-nonagies-octodecies. A Milano non cambia nulla. Procedura di §6.1-nonagies-semel. Commit `04fe115`: `Update 2.0.21` è quello prima,
perché avviando il pacchetto si è visto e corretto un bordo tagliato. «Interventi» senza testata non c'è: non era ancora nel repository, e il pacchetto si è compilato da un `git worktree` del solo commit.

**Pacchetto.** `PersonalAutomationTool.exe`, **101 591 267 byte**, sha256 `4389707df9533a7ef3195a01475e314c17adfa346893aa0e0a8acee82c575bcf`, 279 file. Nessun indirizzo, dominio o percorso personale.

**Prova.** Suite 2663/2663. Finestra in 3,4 s, Fiorenza con i dati da SharePoint e la pagina nuova aperta. La 2.0.20 scaricata da GitHub si è riaperta come 2.0.21 dopo 13 s. ⚠️ **Non verificati**: Milano nel
pacchetto definitivo (Outlook aperto, avrebbe letto la posta vera), una bozza vera di «Consegna materiale», e la compilazione automatica dei documenti con Excel vero.

- ⚠️ **I destinatari di «Consegna materiale» non sono ancora su SharePoint**: finché `destinatari_fiorenza_consegna_materiale.json` non c'è, ogni PC ha solo i suoi, e chi non li ha scritti riceve un avviso.
- **Non creare il pacchetto mentre girano le prove**: i `*_wpftmp.csproj` provvisori fanno fallire `Codice_NessunPercorsoPersonale`.
- **Le pagine si guardano anche al 125%**, la scala dei PC in uso: al 100% quel taglio non si vedeva.

### 6.1-nonagies-vicies La prova di tutta Fiorenza: di chi è un documento, e ciò che non era scorrevole (28/12/2026) ⭐⭐⭐

**Richiesta.** Cinque agenti provano tutto il cantiere come lo userebbe un tecnico, senza toccare i file ufficiali. 37 difetti, 4 gravi: 35 corretti qui. Poi cinque giri di revisione ostile sulle
correzioni, con decine di migliaia di sequenze a caso.

**Di chi è un file** (`Interventi/FileDocumento.cs`, l'unico posto che lo decide). Il nome di Report, DDC e NC dice treno, cabina, giorno e tecnico ma **non il ticket**: due lavori dello stesso giorno
sulla stessa cabina hanno file con lo stesso nome, e la mail dell'uno partiva con i documenti dell'altro. Ogni intervento annota in `Generati` i suoi file con l'impronta; guardandone uno:

- **È di chi ha quell'impronta**, com'è uscito dal programma o firmato (`DocumentoFatto.Firma`), nella versione di adesso o in una di prima (`Prima`, fino a 60): una versione di prima rimessa, magari senza
  firma o con altri dati, si riconosce, e chi poi la firma firma quella (`ConQuello`). Se nessuno la riconosce, qualcuno ci ha lavorato: è di chi ce l'ha adesso. Ogni file è di uno solo: scrivendolo, agli
  altri resta il ricordo (`Passato`); anche a chi ha cambiato giorno, e a un intervento tolto dall'elenco (`ConTolti`).
- **Un dubbio resta un dubbio** (`GiaDi`): un contenuto passato da due interventi, o una firma diversa da quella di prima, si allega com'è ma si dice **a ogni preparazione**, si annota come visto (`Vista`)
  e non come firma, e non si copia sull'altra cabina. ⚠️ Detto una volta sola andrebbe perso: annullando a metà gli avvisi non si vedono.
- **Quello di un altro non si riscrive, non si allega e non si copia**: il messaggio dice di chi è e che cosa fare (`Parentela`, `Rimedio`).
- **Lo stesso lavoro rifatto più grande**, o quello di prima tolto dall'elenco, passa al nuovo; mai il contrario, e mai se le mail sono già partite con una cabina in più. Con le stesse cabine sono due
  giorni dello stesso ticket: ognuno ha i suoi.
- **Uno che non ha scritto il programma** (`AMano`, di solito la scansione firmata) si allega com'è, lo si dice finché la mail non è pronta, e da lì è di quell'intervento. ⚠️ Il messaggio dice «non risulta
  compilato per nessun intervento», non «non l'ha scritto il programma»: la 2.0.21 non ricordava gli interventi tolti, e può averlo scritto lei.
- **Due cabine, due file**: si rifà solo quello che manca o è ancora com'era; firmatone uno, l'altro ne prende la copia solo se è nato dagli stessi dati. Se è aperto altrove si dice di chiuderlo, non di
  firmarlo.
- ⚠️ Un archivio di prima può avere lo stesso file firmato in due interventi con ticket diversi: di chi sia non si può sapere, e non parte con nessuno finché non lo si sposta.

**Ciò che cambia mentre si lavora.** Compilare dura qualche secondo. `Salva` non scrive se intanto sono cambiati i «Dati»; `MailAsync` riguarda ogni documento un attimo prima di allegarlo (`Riguarda`): uno
nato da altri dati ferma la mail, uno firmato con i dati di prima parte ma lo si dice. «Correggi…» (`Correggi`) scrive tutti i file o nessuno, e non sostituisce uno firmato mentre generava. La pagina di un
documento rimasta aperta segue l'intervento (`CollegamentoDocumento.DiAdesso`): prende i dati nuovi tenendo ciò che si è scritto, e se l'intervento non c'è più torna per conto suo. Dal modulo per conto suo
non si salva sopra il documento di un intervento.

**La bozza in Outlook ha una copia di quel momento** (`AllegatiMail.BozzaIndietro`). Se dopo cambiano oggetto, tabella o allegati, l'elenco dice «Mail da ricontrollare» e il passo dice quale. Di un
documento uscito dal programma si confrontano i **dati** e non i byte: Excel lo stesso PDF non lo rifà mai uguale. Se un file non c'è più, o al suo posto c'è quello di un altro, non si può sapere: resta
com'era. «Prepara mail» riapre solo quelle rimaste indietro; se non lo è nessuna, tutte.

**OdL.** Senza avviso il nome provvisorio dice il ticket, «OdL SR1250031 ETR 522 (521-S1)-017 CAB1»: prima due interventi avevano lo stesso, e uno prendeva il posto dell'altro. Un file che è anche di un
altro intervento si copia, non si sposta. Di un nome provvisorio rimasto a due interventi (`Contesi`) decide il tecnico scegliendolo con il pulsante: all'altro manca, e si dice. Quello messo da parte («… -
precedente») resta di chi era (`OrdineMessoDaParte`).

**Il resto.**

- **Mail**: togliendo la firma dal passaggio consegne sparivano righe di attività; le bozze si aprono tutte o nessuna; «6 mesi» nel guasto non è più una scadenza; `mailto:` negli indirizzi; «Esporta per
  SharePoint…» si ferma se c'è da salvare.
- **Documenti**: l'a capo manuale di Word e i caratteri invisibili (`TestoIncollato`, anche per il Report Interventi); un'emoji che il modello non sa scrivere si dice qual è.
- **Database e strumentazioni**: si scrivono solo le celle cambiate, così salvando una nota non torna il valore di prima di SharePoint; se la riga non c'è più lo si dice.
- **Consegna materiale**: prima di aprire la bozza si riguarda ogni NC allegata; se al suo posto c'è quella di un altro intervento, o è occupata, ci si ferma.
- **Rete**: un permesso negato non è una linea caduta (`HaRisposto`); «Annulla» ferma anche un server che non risponde; i messaggi sono in italiano (`ErroreDiRete`, `ErroreDiFile`).
- **Pagine**: la rotella non cambia più le voci dei menu, il Tab non si ferma sul vuoto, OdL e strumenti si leggono anche con la finestra stretta.

**Lasciati così**: un Excel nascosto se il programma è chiuso di forza mentre compila; «Reset a fabbrica» non nomina i dati di Fiorenza (sta nella Shell); sotto gli 857 px le etichette dei componenti si
tagliano; una DDC senza firma già spedita si riscrive se il lavoro è rifatto con una cabina in più; la prima domanda sull'identità di un server SFTP scade dopo 20 s; una scansione che il programma non ha
mai visto, messa al posto di un documento appena compilato, passa per la sua firma.

**Verifica.** Suite 2952/2952, Milano compreso. Con Excel e le copie dei modelli veri 33 prove su 35: un'emoji nella NC si rifiuta apposta, e con 11 righe di descrizione la pagina non avvisa ma il
documento viene rifiutato e non si salva.

- ⚠️ **La suite non avvia mai Excel**: cambiando i documenti va provato a parte, sulle copie dei modelli. Le prove sui modelli e su SharePoint (`…SePresente`, `…SeRaggiungibile`) passano anche se non
  trovano niente.
- ⚠️ Nelle prove con una pagina aperta, prima si creano interventi e file e poi la pagina: appena aperta guarda la cartella in sottofondo e può dare i nomi giusti agli OdL a metà della preparazione.
- **Non verificati**: Outlook vero, il server vero, l'uso a mano sullo schermo.

### 6.1-nonagies-vicies-semel Release 2.0.22: ogni documento resta del suo intervento (28/12/2026) ⭐⭐

Contenuto: §6.1-nonagies-septendecies e §6.1-nonagies-vicies. A Milano non cambia nulla. Procedura di §6.1-nonagies-semel. Commit `0e5958d` (`Update 2.0.22`).

**Pacchetto.** `PersonalAutomationTool.exe`, **101 829 925 byte**, sha256 `10acd6323d932878b7f96d89108ccedb6a81925f962c76452f64d47281811e6c`, 279 file. Nessun indirizzo, dominio o percorso personale.

**Prova.** Suite 2952/2952. Dal pacchetto: finestra in 3,1 s, Fiorenza con i dati da SharePoint, Report e DDC compilati da Excel vero in 19 s lasciando i «Dati»; una copia dell'archivio interventi scritto
dalla 2.0.21 si legge senza perdere nulla. La 2.0.21 scaricata da GitHub si è riaperta come 2.0.22 dopo 11 s. ⚠️ **Non verificati**: Milano nel pacchetto definitivo, una bozza vera in Outlook, l'invio al
server vero.

- ⚠️ **Aprire «Interventi» può rinominare gli OdL in `work`** (`AggiornaStatoAsync` → `RinominaOrdini`): il pacchetto non si prova mai sulla cartella vera. Per la prova si mettono nella cartella dati
  `work_path.json` (`CartellaBase`) e `interventi.json` provvisori, poi si tolgono, e si confrontano le impronte dei file di `work` prima e dopo.

### 6.1-nonagies-vicies-bis «Il testo non entra tutto nel riquadro»: il testo si adatta, senza troncarlo (30/12/2026) ⭐⭐⭐

**Richiesta.** Compilando il Report di una scadenza, o con OdL e strumenti, il documento veniva rifiutato e non si creava nulla.

**Causa.** `ModuloExcel.Controlla` rilegge le lettere dal PDF vero e rifiuta se in un riquadro ne manca una: giusto, perché il testo usciva davvero tagliato. Mancava il passo prima: il modulo si scriveva
sempre con il carattere del modello. Riprodotto con: il nome di uno strumento più lungo di due righe (C45 e C46, 96 × 19 pt, circa 21 maiuscole per riga); testo libero in un campo che nel modello non va a
capo («21/12/2026 - Scadenza 12 mesi» in «Data avaria»), dove si accusava anche il campo accanto; avaria o descrizione lunghe. ⚠️ Le sole macro di scadenza e gli strumenti del database condiviso ci stavano
già: l'intervento preciso del tecnico non si è visto. Stessa causa nella NC, che usa lo stesso codice; la DDC si rimpiccioliva già da sola.

**Come si adatta** (`AdattamentoTesto`, `ModuloExcel.Adatta`). Il primo tentativo è sempre come nel modello: ciò che ci sta esce com'è sempre uscito. Solo i campi tagliati si riprovano, nello stesso
Excel, finché il PDF li mostra interi: via gli spazi superflui, a capo fra le parole, carattere più piccolo di mezzo punto alla volta fino a 5 pt, e per ultimo una parola spezzata.

- **La riga non si alza mai**: il foglio sta su una pagina sola e ha valore legale; sposterebbe tutto il resto, `Timbro e Firma` compreso.
- **Nel file Excel** la cella prende una copia del suo stile in coda a `styles.xml` (`CartellaExcel.StileAdattato`); gli stili del modello restano tutti.
- **Le stime servono solo a partire dal punto giusto** e a mostrare il testo a video; decide il PDF. Excel lascia circa 1 pt fra le righe oltre all'altezza del carattere.
- **Il controllo è più severo**: prima bastava che la riga di base fosse dentro, e con 6 righe di avaria uscivano tagliate le code di «p» e «g». Ora ogni lettera sta 0,5 pt sopra il bordo
  (`ConfrontoPagine.Intere`); una che copre una linea sottile del modulo si rimpicciolisce (`Sconfinano`) invece di far rifiutare il documento.
- **Se non ci sta nemmeno così** il documento non si salva e si dice quale campo, quante righe occupa e quante ne ha il riquadro, e quanti caratteri togliere.
- **Strumenti dal terzo in poi**: prima non finivano da nessuna parte. Ora nelle «Note aggiuntive», uno per riga. Se il tecnico le ha riscritte a mano vincono le sue, e se non li nominano lo si dice.

**Verifica.** Con Excel e copie dei modelli veri, dalla catena vera (archivio, `work` finta, CID e firma inventati): sei scadenze, una e due cabine; OdL con uno strumento, anche con un nome di 71 caratteri;
tre e quattro strumenti; tutto insieme con 14 righe di descrizione e seriali su due righe; NC con 12 righe. Tutti interi, una pagina, identici al modello fuori dai campi. Due testi enormi: rifiutati, nessun
file. Suite 2976/2976.

- ⚠️ Le misure valgono per la scala 125% dello schermo; a ogni PC le conferma comunque il suo PDF.
- ⚠️ Se la stampante predefinita cambia fra l'apertura del modello e la compilazione, la pagina si sposta di circa 4 pt e il documento viene rifiutato. Raro, non corretto.
- **Non verificato**: l'apertura in LibreOffice (al tecnico arriva il PDF).

### 6.1-nonagies-vicies-ter Release 2.0.23: il testo che non entrava nel riquadro (30/12/2026) ⭐⭐

Contenuto: §6.1-nonagies-vicies-bis. A Milano non cambia nulla. Procedura di §6.1-nonagies-semel. Commit `56d7902` (`Update 2.0.23`).

**Pacchetto.** `PersonalAutomationTool.exe`, **101 874 961 byte**, sha256 `8bcc2584b448480e8970bce88a9561ffb0f62c7018a54316a689438d1ec2692d`, 279 file. Nessun indirizzo, dominio o percorso personale.

**Prova.** Suite 2976/2976. Dal pacchetto: finestra in 3,6 s su Fiorenza, con una `work` provvisoria, e nessun errore nel log. I documenti sono stati provati con lo stesso codice ma fuori dal pacchetto.
⚠️ **Non verificati**: il passaggio automatico dalla 2.0.22, la compilazione dal pacchetto, Milano nel pacchetto.

### 6.2 Le 4 macro-aree della roadmap strategica

Elaborata come risposta alla domanda "se fossi il Lead Architect, cosa faresti dopo l'audit
prestazionale". Ogni intervento è marcato **Impatto** (Alto/Medio/Basso) · **Sforzo**
(Rapido/Medio/Ristrutturazione) · **Rischio di regressione** (Basso/Medio/Alto). ✅ = completato
(Sprint 1, §6.1, o Sprint 2, §6.1-bis); 🟡 = completato **parzialmente**, con il resto rimandato
per un motivo esplicito (vedi la tabella "Rimandato" in §6.1-bis); senza segno = non applicato.

#### 2.1-A Stabilità & Resilienza Operativa

| # | Intervento | Impatto | Sforzo | Rischio |
|---|---|---|---|---|
| 1.1 | 🟡 **Parser/formatter unico** per i nomi `LOG & DUMP` (2/8 chiamanti migrati: `PdfView` Sprint 1, `ExcelViewModel` Sprint 3 via `ExcelFolderParser`; restano 5, caso per caso) | **Alto** | Medio | Basso |
| 1.2 | **Validazione preventiva alla creazione** (in CARTELLE) | **Alto** | Rapido | Basso |
| 1.3 | **Confidenza di parsing + avviso visibile** invece di `catch {}` | **Alto** | Medio | Basso |
| 1.4 | ✅ **PID-tracking Excel con terminazione forzata di sicurezza** (Sprint 2 — versione più stretta di "isolamento in processo figlio", vedi §6.1-bis) | **Alto** | Medio | Medio |
| 1.5 | Sostituzione interop Excel con OpenXML diretto | Alto | Ristrutturazione | **Alto** |
| 1.6 | ✅ **Health-check dei percorsi** (Sprint 17, §6.1-undevicies — on-demand da HOME, non all'avvio) | Medio | Rapido | Basso |
| 1.7 | Wrapper tipizzato sopra Outlook (`dynamic` → interfaccia) | Basso | Medio | Basso |

Il **keystone è 1.1**: oggi l'app scrive quei nomi in un punto (`CartelleView.BtnCrea_Click`) e li
rilegge in almeno otto altri, con logiche indipendenti; scrittura e lettura possono divergere senza
che nessuno se ne accorga. Un tipo unico con `TryParse`/`Format` rende la divergenza
strutturalmente impossibile — **ma** lo Sprint 2 ha scoperto che completarlo non è la semplice
ripetizione del pilota: vedi le "Scoperte" in §6.1-bis. **1.2 vale più di 1.1**: validare al momento
della creazione costa una frazione del tollerare in lettura — CARTELLE ha già il pattern giusto
(anteprima live del nome), basta estenderlo con controlli su formato ticket, cartella già esistente,
loco presente in `flotte`. **1.4** è stato applicato in versione più stretta di quanto originariamente
proposto (PID-tracking con kill forzato, non un vero processo separato): più semplice, stesso
beneficio pratico (nessun EXCEL.EXE orfano), senza il costo di una vera architettura a due processi.

#### 2.1-B Architettura & Debito Tecnico

| # | Intervento | Impatto | Sforzo | Rischio |
|---|---|---|---|---|
| 2.1 | ✅ **Separare "decidere" da "eseguire"** (Sprint 2 — `PdfRenamePlanner`, vedi §6.1-bis) | **Alto** | Medio | Basso |
| 2.2 | ✅ **Progetto di test + Tier 1** (Sprint 1) | **Alto** | Rapido | **Nullo** |
| 2.3 | ✅ **Percorsi Hitachi hardcoded → config** (Sprint 1, `hitachiDir` di `ExcelViewModel`) | **Alto** | Rapido | Basso |
| 2.4 | ✅ **Test Tier 2 su workspace temporaneo reale** (Sprint 2 — 11 test su `PdfRenamePlanner`) | Alto | Medio | Nullo |
| 2.5 | ✅ **Golden-file test sul corpo HTML delle email** (Sprint 2) | **Alto** | Rapido | Nullo |
| 2.6 | Completamento MVVM sui moduli code-behind | Basso | Ristrutturazione | **Alto** |
| 2.7 | ✅🟡 `DatabaseManager`: lock per istanza (Sprint 2) + `Query<T>` tipizzato (Sprint 3); `DatabaseView` esclusa con motivo tecnico (browser a schema arbitrario) | Medio | Medio | Medio |

**2.6 è deliberatamente scartato come obiettivo in sé:** convertire Cartelle, PDF, Database e i
dialog a MVVM è un big-bang senza beneficio visibile all'utente, su codice che oggi funziona. Al suo
posto, **2.1**: estrarre la *logica* lasciando il code-behind come guscio sottile — fatto nello
Sprint 2 per `PdfView.BtnRinomina_Click` (un algoritmo non banale: due fasi con nomi temporanei GUID,
rilevamento collisioni, incremento ticket per gli NC, ora in `PdfRenamePlanner`, testabile senza WPF
e coperto da 11 test Tier 2). **2.5**, fatto nello stesso sprint, aveva il miglior rapporto
valore/sforzo dei test non ancora scritti: `EmailService.BuildHtmlBody` produce ciò che arriva al
cliente, e il golden-file test ora congela quell'output.

**Strategia di test a 3 livelli** (Tier 1 e Tier 2 avviati, Tier 3 ancora da affrontare):
- **Tier 1 — funzioni pure su stringhe** (`LogDumpFolderName` fatto; restano `BuildSubject`,
  `MatchesTrain`, `AreTrainTypesCompatible`, `ExtractLocosFromFolder`): nessuna astrazione, basta
  spostarle fuori dalle classi WPF. È dove vivono i bug ed è dove i test costano meno.
- **Tier 2 — file system**: `PdfRenamePlanner` fatto (Sprint 2, alberi di cartelle reali via
  `Directory.CreateTempSubdirectory`). Lo stesso approccio si applica al resto della logica di
  parsing/scansione di `LOG & DUMP` non ancora estratta.
- **Tier 3 — COM**: non si testa, si isola dietro `IReportWriter`/`IMailComposer` e si verifica
  tutto fino al confine. Non affrontato: dipende da 1.7 (wrapper Outlook), rimandato.

#### 2.1-C Performance & Efficienza Legacy

| # | Intervento | Impatto | Sforzo | Rischio |
|---|---|---|---|---|
| 3.1 | ✅ **Polling Verifiche: 5s → 60s** (Sprint 1) | **Alto** | Rapido | Basso |
| 3.2 | ✅ **`flotte` in dizionario in memoria** all'avvio (Sprint 2 — `FlotteCache`) | Medio | Rapido | Basso |
| 3.3 | ✅ **Indici SQLite** su `(tipo, loco)` e `loco` (Sprint 2) | Medio | Rapido | Basso |
| 3.4 | ✅ **Lettura Verifiche con `OpenXmlReader`** (SAX) invece di ClosedXML (Sprint 4 — 4,2× tempo, 6,1× memoria, misurati; §6.1-sexies) | **Alto** | Medio | Medio |
| 3.5 | ✅🟡 **Configurazione ReadyToRun** (Sprint 2 — solo la config nel `.csproj`, nessuna pubblicazione reale ancora eseguita) | Medio | Rapido | Basso |
| 3.6 | 🟡 Virtualizzazione griglie residue — **fatta solo HomeView**, PassaggioConsegneView esclusa con motivo tecnico (Sprint 2, vedi §6.1-bis) | Basso | Rapido | Basso |
| 3.7 | 🟡 `DropShadowEffect` navbar rimosso (Sprint 2); `BitmapScalingMode` valutato e scartato (nessun `<Image>` nell'app) | Basso | Rapido | Basso |

**3.4** resta il residuo più grosso non affrontato sul percorso Verifiche: ClosedXML carica l'intero
workbook in un object model per estrarre tre colonne da un foglio; una lettura SAX con
`OpenXmlReader` taglierebbe la memoria di un ordine di grandezza. Non affrontato in Sprint 2 per
assenza di un file "Verifiche" reale su cui validare la riscrittura (vedi §6.1-bis). **3.5**: la
config c'è, ma valutare il deployment self-contained (elimina la dipendenza dal runtime installato
su macchine d'ufficio con permessi ristretti) resta una decisione operativa aperta, da prendere
prima del primo rollout reale — non aggiungere il trimming, XAML e `dynamic` usano riflessione.

#### 2.1-D UX & Nuove Feature

| # | Intervento | Impatto | Sforzo | Rischio |
|---|---|---|---|---|
| 4.1 | ✅ **Anteprima "cosa cambierà"** prima delle rinomine massive (Sprint 3 — PDF e HOME) | **Alto** | Medio | Basso |
| 4.2 | ✅ **Feedback di avanzamento** su zip / sposta in rete / elimina (Sprint 3) | **Alto** | Rapido | Basso |
| 4.3 | ✅ **Annulla rinomina** (Sprint 3 — `renamer_log`, prima presente e inutilizzata, vedi §6.6) | Medio | Medio | Basso |
| 4.4 | ✅ Pannello health-check percorsi (vedi 1.6, Sprint 17) | Medio | Rapido | Basso |
| 4.5 | Flusso da tastiera: acceleratori, tab order, Invio per confermare | Medio | Rapido | Basso |
| 4.6 | Ricerca globale su `LOG & DUMP` | Medio | Medio | Basso |

**4.1, 4.2 e 4.3 sono stati implementati nello Sprint 3** (§6.1-ter), con le decisioni di prodotto
(layout del dialog, uso di `renamer_log`) fornite direttamente dal committente in apertura di sprint —
il paragrafo seguente descrive il ragionamento originale che ha guidato l'implementazione. **4.1** era
la difesa più efficace contro il rischio descritto nella premessa di §6, e non ha richiesto di rendere
i parser perfetti: "Rinomina" in PDF e "Aggiorna ticket"/"Aggiorna Data" in HOME rinominavano in blocco
senza mostrare nulla prima; il dialog "vecchio → nuovo" ora intercetta un parsing sbagliato prima che
diventi un'email o un file mal nominato. **4.2**: `ExcelView` aveva già l'overlay giusto (`IsLoading` +
`ProgressBar`, legata correttamente in §4.15), è stato estratto in componente riutilizzabile e
generalizzato con un conteggio ("3 di 12") sulle altre operazioni pesanti di HOME.

### 6.3 Da dove ripartire nel prossimo sprint

Priorità aggiornata dopo lo Sprint 3 (vedi §6.1-ter per il perché di questo ordine):

1. ~~**Bug latente `ExcelViewModel` (scoperta #1, §6.1-bis)**~~ — **RISOLTO nello Sprint 3**
   (§6.1-quater), sbloccato dai nomi di cartella reali forniti dal committente. Verificato che il
   difetto riguardava **due** etichette e non una sola. Resta da eseguire la sola verifica sul campo
   (punto 19 di §7.1): aprire EXCEL su una cartella reale delle due flotte ETR1000 e confrontare
   TICKET/LOCO/SN autocompilati con quelli attesi.
2. **1.1, i restanti 5 chiamanti di `LogDumpFolderName`** (erano 6: `ExcelViewModel` è stato migrato
   nello Sprint 3 via `ExcelFolderParser`) — ma non "uno qualsiasi al prossimo turno": vanno valutati
   **caso per caso**, non in blocco. `EmailService.BuildSubject` è il candidato più pulito (nessuna
   etichetta UI composita coinvolta, solo parsing posizionale con lo stesso schema I-F/FH di
   `LogDumpFolderName`). `TrainViewHelper` invece **non è un miglioramento ovvio**: la sua logica
   bespoke (`ExtractLocosAdvanced`) già gestisce I-F/FH correttamente senza bisogno del DB; migrarla a
   `LogDumpFolderName.TryParse` richiederebbe aggiungere una dipendenza dal DB (per `knownTypes`) a un
   helper oggi puramente file-system, per un beneficio di manutenibilità non di correttezza — vale la
   pena, ma è una scelta deliberata, non un drop-in.
   **Lezione dallo Sprint 3, da riusare:** la migrazione di `ExcelViewModel` è riuscita perché i nomi
   reali erano disponibili come casi di test. Prima di migrare i prossimi chiamanti, procurarsi i nomi
   reali che *quel* chiamante incontra.
3. **3.4 (SAX Verifiche)** — stesso principio: portare un file "Verifiche" reale (anche anonimizzato)
   sblocca la riscrittura in sicurezza.
4. **Verifica manuale del Blocco 3 dello Sprint 3** (§6.1-ter, punti 16-18 di §7.1): dialog di
   anteprima, overlay con conteggio e annulla rinomina sono stati verificati solo per compilazione,
   test automatici e avvio senza eccezioni — non a schermo, per assenza di un tool di automazione UI
   in questo ambiente. Prima di considerare la Fase 3 davvero chiusa, eseguire a mano i tre scenari.
5. **4.5 (flusso da tastiera) e 4.6 (ricerca globale)** — uniche voci rimaste della Fase 3 UX, non
   ancora richieste: 4.1/4.2/4.3 sono state completate nello Sprint 3.

### 6.4 Criticità note **non** risolte (richiedono una scelta esplicita, perché cambierebbero il comportamento visibile)

> Le ex-voci **A** (scorrimento moltiplicato) e **B** (virtualizzazione `VerificheView`) sono state
> approvate e applicate: vedi §4.16 e §4.17 (quest'ultima poi **rovesciata** nello Sprint 3 su
> richiesta esplicita, §6.1-quinquies). **C** e **H** sono state affrontate nello Sprint 2
> (§6.1-bis); **I** è stata valutata e scartata (non applicabile, non "da fare").
> **E, F e G sono state risolte nello Sprint 4** (§6.1-sexies): `RenderTargetBitmap` con tetto di
> pixel, caricamento verifiche fuori dal costruttore di `PassaggioConsegneViewModel`, risoluzione
> percorsi di rete su thread pool.
> **C, D, E ed F riguardavano tutte il modulo PASSAGGIO CONSEGNE**, rimosso nello Sprint 10 e
> **riscritto da zero nello Sprint 12** (§6.1-quaterdecies) con un'architettura che le rende impossibili
> per costruzione: PDF vettoriale generato da uno snapshot immutabile invece della cattura della vista,
> e nessuna sottoscrizione a eventi statici. **Sono chiuse tutte e quattro** — il testo sotto resta come
> registro di cosa furono e di perché la nuova architettura le elimina.
> **Non resta aperta alcuna criticità di questo elenco.**

**C. `ScrollViewer.CanContentScroll="False"`** su HomeView e sui 3 DataGrid di PassaggioConsegne —
**risolta per HomeView, esclusa per PassaggioConsegneView con motivo tecnico concreto (Sprint 2)**.
HomeView virtualizzata con lo stesso pattern di `VerificheView` (`ScrollUnit` a `Item`, non `Pixel`,
proprio per la ragione di maniglia-scrollbar-instabile ipotizzata qui). PassaggioConsegneView
**non** virtualizzata: la sua griglia veniva catturata per intero via `RenderTargetBitmap` per
l'export PDF del rapportino — virtualizzarla avrebbe rischiato di troncare silenziosamente righe fuori
viewport dal PDF esportato. Vedi §6.1-bis, scoperta #3, per il dettaglio. **Voce sul modulo rimosso
(§6.1-duodecies): la scelta tecnica va rivalutata da capo se la riscrittura userà ancora un export a
bitmap.**

**D. `PassaggioConsegneViewModel` — sottoscrizione statica mai rilasciata — ✅ CHIUSA (§6.1-quaterdecies): il modulo riscritto non si sottoscrive affatto**
```csharp
VerificheViewModel.OnVerificheDataUpdated += () => { … };   // lambda anonima, nessun -=
```
Innocuo **solo** finché `MainWindow` teneva una sola istanza della vista. Non era mai stata corretta
prima della rimozione del modulo: se la riscrittura si aggancia di nuovo a `OnVerificheDataUpdated`, va
prevista una `-=` corrispondente fin dall'inizio. Stesso schema tuttora presente in `HomeViewModel`
(`AppWatcher.OnLogDumpFolderChanged`, mai rimosso; `DispatcherTimer` mai fermato).
`ExcelViewModel` implementa `IDisposable` ma **nessuno chiama `Dispose()`**: è codice morto.
> ✅ **Superato nello Sprint 45 (§6.1-quinquagies):** gli eventi statici non esistono più; ogni
> sottoscrizione al bus è un `IDisposable`. `HomeViewModel` e `ExcelViewModel` le rilasciano in `Dispose`,
> che ora viene chiamato: `MainWindow.OnClosed` rilascia le viste `IDisposable`, e `HomeView`,
> `ExcelView`, `PassaggioConsegneView` lo inoltrano al proprio ViewModel.

**E. `PassaggioConsegnePdfExporter` — `RenderTargetBitmap` — ✅ CHIUSA definitivamente (§6.1-quaterdecies): il PDF è vettoriale, nessuna bitmap viene più allocata.**
Era: `RenderTargetBitmap` Pbgra32 della dimensione piena del rapportino, 4 byte per pixel in un blocco
contiguo (quindi Large Object Heap) — ~48 MB per un rapportino 3000×4000, con rischio di fallimento su
macchine a poca RAM. Ora un tetto di 8 milioni di pixel riduce i DPI di render in modo proporzionale
**solo oltre la soglia**: per i rapportini ordinari l'immagine è identica a prima. Vedi §6.1-sexies.

**F. `VerificheViewModel.GetVerificheForFleetStatic` — fallback sincrono — risolta (Sprint 4), modulo poi rimosso (§6.1-duodecies).**
Era: aprendo "Passaggio di Consegne" prima di "Verifiche", il costruttore di
`PassaggioConsegneViewModel` eseguiva sul thread UI il caricamento completo di 3 flotte (enumerazione
ricorsiva OneDrive + parsing Excel), con freeze di secondi. Diventata sincrona su `Task.Run`, con solo
l'applicazione dei risultati sul dispatcher (`AutoCompilaTreniDaVerificheAsync`) — vedi §6.1-sexies.
`GetVerificheForFleetStatic` (in `VerificheViewModel`, non rimosso) resta comunque disponibile per
qualunque futuro chiamante che debba leggere le verifiche di una flotta senza I/O sul thread UI.

**G. `HomeViewModel.OnLogDumpRete` — risoluzione percorsi di rete sul thread UI — risolta (Sprint 4).**
`GetLogDumpReteBasePath()` e `ResolveTrainTypePath()` sono ora eseguite su thread pool insieme
all'enumerazione degli ZIP, con overlay di attesa. Vedi §6.1-sexies.

**H. `MainWindow.xaml` — `DropShadowEffect` sulla navbar — risolta (Sprint 2).**
Era un effetto a pixel shader su un `Border` a tutta larghezza (`Opacity="0.05"`, appena percettibile).
Rimosso; il bordo inferiore del `Border` (`BorderThickness="0,0,0,1"`) resta a marcare la navbar.
Non toccati gli altri usi di `DropShadowEffect` nell'app (era presente anche in `PassaggioConsegneView`
— sulla stessa `RapportinoSheetBorder` catturata per il PDF, quindi parte dello stile del documento
esportato, non solo chrome UI, ma la vista è stata rimossa nello Sprint 10, §6.1-duodecies — e nelle
viste email/dialog): non auditati in questa sessione, lasciati come sono.

**I. `RenderOptions.BitmapScalingMode="HighQuality"` — valutata e scartata, non "da fare" (Sprint 2).**
Verificato (ricerca su tutti gli `.xaml`): l'app **non ha alcun elemento `<Image>`**. MaterialDesign
usa icone vettoriali (`PackIcon`, non bitmap), `PdfView` usa emoji come testo. Questa proprietà
influenza solo lo scaling di contenuto bitmap: senza `<Image>` da scalare, cambiarla non avrebbe
alcun effetto visivo né prestazionale misurabile. Se in futuro venissero aggiunte immagini reali
all'interfaccia, rivalutare a quel punto.

### 6.5 Debito tecnico / igiene del repository

- [x] **`.gitignore` creato** (regole .NET/WPF + VS/Rider/VS Code + NuGet + OS). Attenzione: **non**
      aggiungere una regola `*.db` globale — i database sotto `modules/database/` sono dati sorgente
      e devono restare versionati.
- [x] **`EPPlus 4.5.3.3` rimosso** dal `.csproj`. Verificato: zero `using OfficeOpenXml` / `ExcelPackage`
      nel codice, zero occorrenze residue in `project.assets.json`, `EPPlus.dll` assente dall'output.
- [x] **`bin/` e `obj/` non più tracciati (Sprint 11, §6.1-terdecies).** Erano 669 file su 805 (83% del
      repository). Tolti dall'indice con `git rm -r --cached`, **senza cancellarli da disco**: la build
      compilata e i file di configurazione già personalizzati nella cartella di output
      (`destinatari.json`, `shortcuts.json`) sono rimasti intatti.
- [x] **`TestClosedXML/`, `scratch/`, `ep_test.cs`, `test.cs` eliminati (Sprint 11, §6.1-terdecies).**
      `TestClosedXML` rimossa prima dalla `.sln` (`dotnet sln remove`), poi da disco. ~168 MB liberati.
      La copertura di `MatchesTrain` che solo quel progetto forniva è stata **portata in xUnit prima**
      della cancellazione — vedi §6.1-terdecies.
- [x] **`build_last.txt` / `build_out.txt` rimossi (Sprint 11, §6.1-terdecies)**, insieme ai 3 `.DS_Store`.
- [x] **`DatabaseManager._dbLock` da statico a per istanza (Sprint 2).** Prima serializzava ogni
      accesso al database dell'intero processo, anche fra file `.db` diversi, senza motivo.
- [x] **`DatabaseManager.Query<T>` tipizzato, senza `DataTable` intermedio (Sprint 3).** Vedi §6.1-ter
      e §2.6. `DatabaseView` resta su `ExecuteQuery`/`DataTable`, con motivo tecnico esplicito
      (browser a schema arbitrario), non per pigrizia.
- [ ] **`DatabaseView`** compone SQL per interpolazione su nome tabella e colonne
      (`$"SELECT * FROM {tableName}"`, `UPDATE {tableName} SET {col} = @p`). I valori provengono dallo
      schema SQLite locale, quindi il rischio pratico è nullo, ma usare identificatori quotati è più corretto.
- [ ] **`ExcelViewModel.AutoFillReportFieldsAsync` muta i ViewModel da un thread di background.**
      Funziona perché WPF marshalla automaticamente i `PropertyChanged` scalari sul dispatcher, ma è
      fragile: basta introdurre una mutazione di `ObservableCollection` per far esplodere tutto.
      Da consolidare portando le assegnazioni sul dispatcher. *(Sprint 29: riverificato che oggi le
      mutazioni in background sono solo scalari — nessuna `ObservableCollection` — quindi non è una causa
      di crash; resta debito.)*
- [ ] **`TrainViewHelper.NavigateBack()`** crea `new EmailView()` invece di riusare la cache di
      `MainWindow`: la cache resta popolata con un'istanza ormai orfana.
- [x] **`AppWatcher`** non esponeva alcun modo per fermarsi o rilasciare il `FileSystemWatcher`, né un
      `InternalBufferSize` adeguato. **Chiuso nello Sprint 29** (§6.1-tricies-semel): `Stop()` chiamato da
      `App.OnExit`, buffer a 64 KB, `NotifyFilter` ridotto a `FileName | DirectoryName`, ricreazione
      automatica sull'evento `Error`.
- [~] **Test automatici — avviati su tre livelli, non completi.** `PersonalAutomationTool.Tests`
      (§6.1/§6.1-bis/§6.1-ter/§6.1-quater): 19 test Tier 1 (`LogDumpFolderName`), 11 Tier 2
      (`PdfRenamePlanner`, alberi di cartelle reali), 2 golden-file (`EmailService.BuildHtmlBody`),
      5 Tier 2 (`DatabaseManagerTests`, SQLite temporaneo reale), 7 Tier 2 (`RenamerLogTests`, idem),
      44 Tier 1 (`ExcelFolderParserTests`, sui **nomi di cartella e opzioni di report reali**),
      9 Tier 1 (`VerificheViewModelTests`, deduplicazione radici), 21 Tier 2
      (`VerificheExcelReaderTests`, **equivalenza SAX ↔ ClosedXML** su file .xlsx reali), 30 Tier 2
      (`ReportInterventiWriterTests`, **integrità strutturale** del pacchetto OpenXML su un .xlsm con
      VBA, convalide, filtri e tabelle), 10 Tier 2 (`HitachiPathsManagerTests`: 4 sulla regressione del
      percorso ETR1000 I-F, 6 su `GetReportOldFolder` aggiunti nello Sprint 17, §6.1-undevicies — vedi
      anche il riquadro sulla collection `SharedAppDataState` condivisa con `AzioneDestinatariTests`),
      12 Tier 2 (`FileOperationRetryTests`, **lock reali del file system** e
      riprova su violazione di condivisione), 5 Tier 2 (`DatabaseManagerLockTests`, rilascio
      deterministico dell'handle SQLite), 11 Tier 1 (`HomeViewModelTests`, prefisso "SR" in Aggiorna
      Ticket), 21 Tier 1 (`ExcelViewModelMatchesTrainTests`, §6.1-terdecies: match dei **nomi di file
      report** per flotta, con la separazione ETR1000 ↔ ETR1000 I-F di §5.3-bis in entrambe le
      direzioni), **128 per il modulo PASSAGGIO CONSEGNE riscritto** (§6.1-quaterdecies + §6.1-sedecies + §6.1-vicies-semel: 42
      `PassaggioConsegneModelsTests` (16 aggiunti nello Sprint 19 su `RapportinoTurno.SpostaOra`, i
      pulsanti "-4"/"+4" di ORA INIZIO/FINE), 26 `PassaggioConsegneViewModelTests` — incluso il flusso
      "Genera Mail" completo con Outlook e disco finti, e da §6.1-sedecies il pop-up di stato che lo
      precede —, 12 `PassaggioConsegnePdfExporterTests` che generano e riaprono un PDF vero (incluso il
      nome fisso `Rapportino di Turno.pdf`, §6.1-sedecies), 7 `ComponiCorpoConFirmaTests`
      sull'invariante §5.5, **26 `PassaggioConsegneEmailServiceTests`** nuovi (§6.1-sedecies: le quattro
      fasce orarie del saluto, il colore per ciascuno dei 3 stati, la struttura del corpo HTML), più le
      asserzioni sullo snapshot, 6 `AzioneDestinatariTests`), **56 per l'archiviazione VERIFICHE** (§6.1-quindecies: 21 `VerificheArchivioNamingTests` sui nomi reali dei fogli storici e sul pattern del file, 35 `VerificheArchivioServiceTests` end-to-end su workbook con la struttura reale), **15 `AppPathsTests`** (§6.1-duodevicies: migrazione dello stato scrivibile verso `%APPDATA%`, copia dei soli file mancanti senza mai sovrascrivere), **22 `PathHealthCheckServiceTests`** (§6.1-undevicies: le tre classificazioni di stato, `CheckDirectory`/`CheckFile` su percorsi reali, la garanzia che un percorso mancante non venga mai creato dalla sola verifica), **6 `EmailServiceBuildSubjectTests`** (§6.1-vicies: il bug del software duplicato con due ticket, Tier 2 su cartelle vere), **6 `SingleInstanceGuardTests`** (§6.1-vicies-bis: mutex con nome iniettabile, mai quello reale di produzione — stesso principio di `RenamerLog`), **29 `AutoUpdateServiceTests`** (§6.1-vicies-septies: `TryParseVersion`/`IsRemoteVersionNewer` su tag validi, malformati e sul caso di regressione a quattro componenti) — **573 in tutto** (212 → 181 dopo la rimozione del vecchio modulo,
      → 202 con la copertura di `MatchesTrain`, → 286 con il modulo riscritto, → 364 con il pop-up di
      stato e il corpo email dinamico di §6.1-sedecies, → 379 con `Core.AppPaths` e la distribuzione
      stand-alone di §6.1-duodevicies, → 407 con l'health-check percorsi di §6.1-undevicies e le
      cartelle "Report Interventi OLD" aggiunte in coda allo stesso sprint, → 413 con la correzione del
      software duplicato di §6.1-vicies, → 429 con i pulsanti "-4"/"+4" di §6.1-vicies-semel, → 435 con
      il pattern istanza singola di §6.1-vicies-bis, → 509 con le combo digitabili e le correzioni
      `xml:space` di §6.1-vicies-quinquies/§6.1-vicies-sexies, → 538 con l'auto-update zero-click di
      §6.1-vicies-septies, → 573 con `CrashReporter`, `Debouncer`, `AppWatcher` e la migrazione della
      cartella dati di §6.1-tricies-semel).
      Restano
      da coprire: `ExtractLocosFromFolder`, `AreTrainTypesCompatible` (Tier 1, non
      dipendono da `LogDumpFolderName`, possono procedere in parallelo a §6.3) — **`MatchesTrain` è
      stata coperta nello Sprint 11** (§6.1-terdecies), **`BuildSubject` nello Sprint 18**
      (§6.1-vicies, 6 `EmailServiceBuildSubjectTests`, Tier 2 su cartelle vere); Tier 3
      (COM) non affrontato, dipende da 1.7 (wrapper Outlook), rimandato. **Non testata da xUnit** (per costruzione, sono WPF): `RenamePreviewDialog` e
      `ProgressOverlay` — gusci sottili senza logica di decisione, stessa categoria di `PdfView` prima
      dell'estrazione di `PdfRenamePlanner`; verificarli richiede la checklist manuale (§7.1, punti
      16-18).

### 6.6 Idee funzionali emerse dal codice (non richieste, solo annotate)
- ~~Le tabelle `renamer_config` / `renamer_queue` / `renamer_log` esistono in `train_software.db` ma
  nessun modulo dell'app le usa~~ — **`renamer_log` è ora scritta e letta da `core/RenamerLog.cs`**
  (Sprint 3, §6.1-ter, intervento 4.3). `renamer_config` (1 riga preesistente, mai letta da nessun
  modulo) e `renamer_queue` (vuota) restano residui non usati: la loro funzione originale resta
  sconosciuta, non riutilizzata per non essere speculativa.
- `ExcelViewModel.Trains` è una lista hard-coded di 4 flotte, mentre gli altri moduli ne gestiscono 8:
  ETR421/521/522 non hanno modulo Excel.

---

## 7. Come riprendere il lavoro

### 7.1 Build, test ed esecuzione

```bash
dotnet build PersonalAutomationTool/PersonalAutomationTool.csproj
```
```bash
dotnet test PersonalAutomationTool.Tests/PersonalAutomationTool.Tests.csproj
```
```bash
dotnet run --project PersonalAutomationTool/PersonalAutomationTool.csproj
```

Il progetto di test (§6.1) non richiede Windows in senso stretto per compilare, ma
`TargetFramework=net10.0-windows` (per la `ProjectReference` verso l'app WPF) sì: va eseguito nello
stesso ambiente della build principale.

`dotnet test` non tocca `%LocalAppData%\iscot-autotool` né `%APPDATA%\PersonalAutomationTool`: la suite lavora in
`%TEMP%\PatTests_CartellaDati_<guid>`, rimossa a fine esecuzione (§6.1-septuagies-semel).

### 7.2 Pulizia del tracking Git — ✅ **ESEGUITA nello Sprint 11 (§6.1-terdecies)**

> Questa sezione descriveva un'operazione **da fare**. È stata eseguita il 23/08/2026: il repository è
> passato da **805 a 97 file tracciati**. Resta qui per documentare *cosa* è stato fatto e perché, e
> come riconoscere il problema se dovesse ripresentarsi.

Il `.gitignore` era già presente e corretto, ma Git **continua a tracciare i file già indicizzati**: le
regole di ignore valgono solo per i file non ancora tracciati. `git rm --cached` rimuove **solo
dall'indice**, i file restano sul disco.

Comandi effettivamente usati (mirati per percorso, invece dell'azzeramento totale dell'indice, così da
non toccare per sbaglio i sorgenti):

```bash
git rm -r --cached --quiet PersonalAutomationTool/bin PersonalAutomationTool/obj
```

Verificato dopo l'operazione che: **0** file restano tracciati sotto `bin/`/`obj/`; **0** file tracciati
risultano assenti dal disco; i `modules/database/*.db` sono ancora tracciati (sono dati sorgente, copiati
in output da `CopyToOutputDirectory` — se comparissero come eliminati, il `.gitignore` conterrebbe una
regola `*.db` di troppo); l'eseguibile compilato e `destinatari.json`/`shortcuts.json` nella cartella di
output sono rimasti intatti.

I file restano comunque nella **storia** del repository (il clone non si alleggerisce
retroattivamente). Per riscrivere anche la storia servirebbe `git filter-repo`, operazione distruttiva
che invalida tutti i cloni esistenti: **non eseguita**, da valutare solo se la dimensione del repository
diventasse un problema concreto.

**Prima di toccare qualsiasi cosa:** leggere §5 (Invarianti). La maggior parte della logica di questa
applicazione non è nei tipi, ma nelle **convenzioni sui nomi di file e cartella** — e il compilatore
non può proteggerle. Ogni modifica al parsing va verificata su casi reali presi da `LOG & DUMP`.

**Verifica manuale minima consigliata dopo modifiche strutturali:**
1. CARTELLE → creare una coppia LOG/DUMP con 2 ticket e verificare i nomi generati; ripetere con "Non
   creare LOG" e con "Non creare DUMP" spuntate (§6.1-septendecies) verificando che venga creata solo
   la cartella attesa e che le due checkbox si deselezionino da sole a operazione conclusa.
2. HOME → la riga compare, l'espansione mostra le sottocartelle, "Aggiorna Data" riscrive le 6 cifre.
3. PDF → rinomina con 1 e con 2 PDF non spuntati, più almeno un NC.
4. EMAIL → chiusura ticket su una flotta I-F: verificare oggetto, destinatari, firma **sotto** il corpo.
5. EXCEL → Sposta Report, verifica autocompilazione, Scrivi report, e **controllare in Gestione
   attività che non resti un processo EXCEL.EXE** (regressione §4.6).
6. PASSAGGIO CONSEGNE → premere "Genera Mail" e verificare che il PDF venga prodotto e che la bozza
   Outlook si apra con l'allegato e i destinatari giusti (modulo riscritto, §6.1-quaterdecies:
   dettagli al punto 29).
7. **Rotellina** (regressione §4.16) → verificare che: lo scorrimento abbia la stessa velocità in
   HOME, in EXCEL e dentro il dialog Chiusura Ticket (prima dipendeva dalla profondità della UI);
   arrivati a fondo di un elenco interno, il contenitore esterno riprenda a scorrere; nel dialog
   Chiusura Ticket lo scorrimento **orizzontale** fra gli avvisi continui a funzionare.
8. **VERIFICHE** (regressione §4.17) → verificare che le tre griglie mostrino tutti i dati, che
   ognuna scorra per conto proprio e che il riquadro di riepilogo in alto resti leggibile
   (compare una barra di scorrimento solo se le liste superano i 260 px).
9. **PDF** (migrazione pilota §6.1) → rinominare una cartella con tipo a due parole reale
   (`ETR1000 I-F`) e verificare che il nome generato sia identico a quello che produceva la
   versione precedente (tipo, loco, data, utente nella posizione corretta).
10. **EXCEL** (quick win §6.1) → "Sposta Report" su ognuna delle 4 flotte con pulsante attivo
    (ETR700, E404P, ETR1000/1000FH, ETR1000 I-F): verificare che la cartella Hitachi individuata
    sia quella corretta per ciascuna, e che al primo avvio compaia `hitachi_paths.json` accanto
    all'eseguibile con i 4 percorsi attesi.
11. **PDF** (estrazione `PdfRenamePlanner`, §6.1-bis) → ripetere il punto 3 e in più: un caso a 2 PDF
    non spuntati con un file `.txt` presente (verificare il nome "Checklist ..."), un caso con più
    file NC (verificare l'incremento del ticket), un caso senza alcuna cartella LOG (messaggio di
    attenzione, non di errore).
12. **CARTELLE / EXCEL / EMAIL / VERIFICHE** (`FlotteCache`, §6.1-bis) → verificare che
    treno/software si autocompilino ancora correttamente in tutti i punti che li usavano; poi,
    da `DATABASE`, modificare una riga di `flotte` e verificare che la modifica si rifletta (il
    file `.db` cambia mtime, la cache si invalida automaticamente al prossimo utilizzo).
13. **EXCEL** (PID-tracking, §6.1-bis) → alcuni salvataggi consecutivi con "Scrivi report", poi
    controllare in Gestione attività che non resti né un processo EXCEL.EXE visibile né uno
    "fantasma" (verificabile forzando un errore, es. chiudendo manualmente la finestra Excel
    invisibile da Gestione attività a metà operazione, e controllando che comunque non resti nulla
    dopo il margine di 3 secondi).
14. **HOME** (virtualizzazione, §6.1-bis) → con un numero cospicuo di manutenzioni in sospeso,
    verificare che lo scorrimento della tabella resti fluido e che l'espansione delle sottocartelle
    (`RowDetailsTemplate`) continui a funzionare correttamente riga per riga.
15. **PASSAGGIO DI CONSEGNE** → **non dovrebbe essere cambiato nulla** (deliberatamente esclusa
    dalla virtualizzazione, §6.1-bis): verificare comunque che il PDF esportato contenga ancora
    tutte le righe delle tre tabelle, incluse quelle aggiunte manualmente in "Interventi".
16. **PDF / HOME** (dialog di anteprima, §6.1-ter) → in PDF, premere "Rinomina" su una cartella madre
    e verificare che compaia il dialog "Nome Attuale"/"Nuovo Nome" **prima** di qualunque modifica su
    disco; premere "Annulla" e controllare che nessun file sia stato toccato; ripetere e premere
    "Conferma", verificando che l'esito sia identico a prima dell'intervento. Stessa verifica in HOME
    su "Aggiorna ticket" e "Aggiorna Data".
17. **HOME** (overlay con conteggio, §6.1-ter) → su "Zip" e "Log Dump in rete" con più sottocartelle/
    file ZIP, verificare che l'overlay mostri "Elaborazione N di M..."/"Spostamento N di M..." con il
    conteggio che avanza; su "Elimina", verificare che compaia comunque l'overlay (senza conteggio).
    Verificare anche in EXCEL che l'overlay (ora componente condiviso) abbia lo stesso aspetto di prima.
18. **PDF / HOME** (annulla rinomina, §6.1-ter) → dopo una rinomina PDF, premere "Annulla ultima
    rinomina" e verificare che i file tornino al nome precedente; ripetere in HOME dopo un "Aggiorna
    ticket" o "Aggiorna Data". Verificare che il pulsante di PDF non annulli una rinomina fatta da
    HOME (e viceversa) se quest'ultima è più recente — devono restare due storici indipendenti.
19. **EXCEL** (fix parsing, §6.1-quater) ⭐ *la verifica sul campo più importante rimasta* → selezionare
    `ETR1000 / 1000FH` e aprire una cartella reale di quella flotta: i campi **TICKET**, **LOCO** e
    **SN** devono ora autocompilarsi con i valori corretti (prima venivano da un fallback che poteva
    prendere un numero qualsiasi, es. `02` da `02.02CR3`). Ripetere selezionando `ETR1000 I-F` su una
    cartella `ETR1000IF`: anche questa etichetta era rotta e ora deve funzionare. Controllare infine
    che una cartella I-F **non** compaia nell'elenco sotto l'etichetta non-I-F e viceversa (le due
    flotte scrivono su report con numero di colonne diverso, §5.4). Verificare che `ETR700` ed `E404P`,
    che già funzionavano, diano esattamente gli stessi valori di prima.
20. **EXCEL / ROTABILE** (§5.3-bis, §6.1-quater) ⭐ *modifica a comportamento visibile, con effetto
    reale sul report* → il menu ROTABILE ha due voci, `ETR1000` e `ETR1001FH`. Selezionare
    `ETR1000 / 1000FH` e aprire **una cartella FH**: il campo deve ora proporre **`ETR1001FH`** —
    prima proponeva sempre `ETR1000`, cioè il rotabile sbagliato scritto nel report ufficiale. Poi
    aprire una cartella **ETR1000 pura** sotto la stessa voce e verificare che proponga `ETR1000` e
    non la variante FH. È la verifica che dimostra il valore concreto dell'intero intervento.
21. **VERIFICHE** (§6.1-quinquies) ⭐ *corregge un bug di dati segnalato dal committente* → aprire il
    modulo e controllare che ogni riga di `VERIFICHE ETR500` compaia **una sola volta** (prima ogni
    riga era duplicata: stesso ticket/loco/avaria ripetuti due volte in sequenza). Controllare che le
    tre tabelle di flotta e il riepilogo in alto mostrino **tutte** le righe senza barra di
    scorrimento interna — la pagina nel suo complesso scorre se il contenuto supera lo schermo, le
    singole tabelle no. Ripetere il controllo "nessuna duplicazione" anche su ETR700 ed ETR1000 (il
    fix è generale, non specifico a ETR500: se lì si presentasse la stessa duplicazione sarebbe un
    caso nuovo, non coperto da questo intervento).
22. **PRESTAZIONI** (§6.1-sexies) ⭐ *l'obiettivo dello Sprint 4* → sulla macchina d'officina reale,
    verificare: (a) **VERIFICHE** si aggiorna sensibilmente più in fretta e senza pause del garbage
    collector (la lettura Excel usa ora il percorso SAX: 4,2× più veloce e 6,1× meno memoria in
    laboratorio); (b) **PASSAGGIO DI CONSEGNE** si apre **subito** anche quando è il primo modulo
    aperto dopo l'avvio, senza il freeze di secondi di prima; (c) **HOME → "Log Dump in rete"** non
    blocca più la finestra al clic, mostrando "Ricerca cartelle di rete..."; (d) **EXCEL → "Scrivi
    report"** mostra l'overlay immediatamente, senza il blocco iniziale dovuto all'avvio di
    EXCEL.EXE. Se una verifica dovesse ancora risultare lenta, annotare **quale** e con quali volumi
    di dati: è l'informazione che serve per il prossimo giro di misure.
23. **EXCEL / integrità del report** (§6.1-septies) ⭐ *l'unica verifica che richiede il file
    aziendale reale* → dopo uno "Scrivi report" su una copia del Report Interventi vero, aprirlo in
    Excel e controllare che **la riga appena inserita** abbia: il menu a tendina delle convalide
    (es. Tipologia), la formattazione condizionale, e che risulti inclusa nel filtro automatico e
    nell'eventuale tabella. Se una di queste manca **solo sulla riga nuova**, non è un file
    corrotto: è un intervallo (`C2:C100`, il range della tabella, ecc.) che non arriva fino a quella
    riga e va esteso una volta sola nel template aziendale. Verificare inoltre che le macro
    funzionino ancora e che il file resti `.xlsm`.
24. **EXCEL / percorso ETR1000 I-F** (§6.1-octies) ⭐ *richiede un'azione sulla macchina reale, non
    solo la nuova build* → sulla macchina del tecnico, individuare `hitachi_paths.json` accanto
    all'eseguibile: se esiste già, cancellarlo (si rigenera da solo al prossimo avvio) oppure aprirlo
    e cambiare a mano `"ETR1000 ITA-FRA"` in `"ETR1000 ITA-FR"` nella voce `"ETR1000 I-F"` — la nuova
    build da sola **non corregge** un file già generato in precedenza. Poi selezionare `ETR1000 I-F`
    ed eseguire "Sposta Report" e "Riporta Report": entrambi devono risolvere la cartella corretta
    senza più l'errore "Cartella Hitachi non trovata".
25. **EXCEL / "file in uso" su Riporta report** (§6.1-nonies) → ripetere il flusso completo più volte
    di seguito (Sposta → compila → Scrivi → Riporta), possibilmente mentre OneDrive sta
    sincronizzando: l'errore intermittente non deve più comparire. Se ricomparisse, il messaggio ora
    indica **quale file** è bloccato e le cause probabili: annotarlo così com'è, perché dice se il
    blocco viene da Excel, dalla sincronizzazione o da altro — informazione che il messaggio
    precedente non dava. Verificare inoltre che, se il file è davvero aperto in Excel, dopo circa 3
    secondi di tentativi compaia il messaggio diagnostico e non un errore generico.
26. **HOME / prefisso "SR"** (§6.1-decies) → in "Cambio ticket", digitare un ticket **senza** "SR"
    (es. `1234567`) e premere "Aggiorna ticket": i nomi di sottocartella risultanti devono iniziare
    con `SR1234567`, non con `1234567` nudo. Ripetere digitando il ticket **con** "SR" già presente
    (es. `SR1234567`): il risultato deve essere identico, senza `SRSR1234567`.
27. **PDF / rinomina immediata** (§6.1-decies) ⭐ *modifica a comportamento visibile, voluta* →
    premendo "Rinomina" su una cartella madre, l'operazione deve partire **subito**, senza alcun
    dialog di conferma intermedio. Verificare che l'overlay di avanzamento compaia comunque durante
    lo spostamento dei file, e che "Annulla ultima rinomina" continui a funzionare subito dopo — è
    l'unica rete di sicurezza rimasta contro un parsing sbagliato, ora che la conferma preventiva non
    c'è più.
28. ~~**PASSAGGIO DI CONSEGNE** (§6.1-undecies)~~ — **obsoleto: il modulo è stato rimosso nello
    Sprint 10 (§6.1-duodecies)** in vista di una riscrittura da zero: non esiste più alcuna UI su cui
    eseguire queste tre verifiche. Lasciato qui solo perché, se la riscrittura riproporrà gli stessi tre
    comportamenti (data odierna forzata, checkbox nascoste nell'export PDF, fallback "No" limitato alle
    righe compilate — vedi "Cosa resta utile per la riscrittura" in §6.1-duodecies), la checklist
    originale è un buon punto di partenza:
    (a) impostare `Data` a una data passata, chiudere e riaprire l'app: alla riapertura
    "Data" deve mostrare il giorno corrente, non quello lasciato prima della chiusura; (b) in
    "Dettaglio interventi", spuntare qualche checkbox e generare il PDF ("Passaggio di consegne"):
    aprire il PDF e verificare che compaia **solo** il testo "Sì"/"No", senza alcun quadratino di
    checkbox visibile, e che a schermo (prima e dopo l'export) la UI resti quella di sempre, senza
    sfarfallii percepibili durante la generazione; (c) nella tabella Movimenti, verificare che le
    righe con Treno/Loco compilati (es. dall'autocompilazione da VERIFICHE) mostrino "No" nelle
    colonne Data/Ora Ingresso e Data/Ora Uscita finché non vengono compilate a mano, mentre le righe
    ancora del tutto vuote restino vuote anche in quelle colonne.
29. **PASSAGGIO CONSEGNE — modulo riscritto** (§6.1-quaterdecies) ⭐ *le due verifiche che questo
    ambiente non ha potuto fare*. Coperto invece da test automatici, e quindi **da non ri-verificare a
    mano**: struttura delle tre schede, orari dei turni, regola Si/No/vuoto, raggruppamento da
    VERIFICHE, ingombro del PDF nella pagina, oggetto ed destinatari passati a Outlook.
    **(a) Aspetto del PDF** → premere "Genera Mail" su una scheda con qualche riga compilata e aprire
    il PDF: deve stare su **una sola pagina A4 orizzontale**, riprodurre le tre tabelle del template
    Excel con le stesse etichette, mostrare il logo in alto a sinistra, e nella tabella "Dettaglio
    interventi" **non deve comparire alcun quadratino di checkbox** — solo "Si"/"No" sulle righe
    compilate e **celle del tutto vuote** su quelle non compilate. Stessa regola nella tabella
    "Interventi non svolti".
    **(b) Bozza Outlook** → verificare che la bozza si apra **senza inviarsi**, con oggetto
    "Passaggio Consegne IMC AV Milano {flotta}", il PDF allegato (dal §6.1-sedecies con nome fisso
    **"Rapportino di Turno.pdf"**, punto 31), e **la firma in fondo al messaggio, non in testa**. I
    destinatari devono essere quelli della voce **"Passaggio di consegne"** già presente in DESTINATARI
    MAIL: verificare che siano esattamente quelli, e che in quella schermata **non sia comparsa una
    seconda voce** con nome simile.
    **(c) Nota su ETR 500** → i destinatari di quella scheda si leggono sotto la voce **`E404P`**, non
    "ETR500" (§5.3).
30. **VERIFICHE / "Verifica Eseguita"** (§6.1-quindecies) ⭐ *la funzionalità che scrive nei file
    Hitachi: da provare la prima volta con calma, non a fine turno*.
    Già coperto da test automatici e **provato sui tre file reali**: scelta del foglio storico,
    posizione della riga archiviata, data di chiusura, colonna Tecnico lasciata vuota, riga rimossa
    dal principale, nome del file. **Da verificare a mano è solo ciò che si vede aprendo Excel.**
    **(a)** Su una flotta qualsiasi, premere "Verifica Eseguita" su una riga, inserire il cognome e
    confermare. Aprire poi il file **in Excel** e controllare: la riga è in fondo allo storico
    dell'anno con lo stesso aspetto delle altre (sfondo, bordi, allineamento), la data di chiusura si
    legge come data e non come numero, la colonna Tecnico è vuota, e nel foglio principale la riga è
    sparita senza lasciare un buco. Verificare che filtri e larghezze di colonna siano intatti.
    **(b)** Controllare che nella cartella OLD della flotta sia comparsa la copia di sicurezza con il
    nome **precedente** del file.
    **(c)** Ripetere su tutte e tre le flotte: hanno strutture diverse (§6.1-quindecies) ed è l'unico
    modo per confermarle tutte sul campo.
    **(d)** Provare l'annullamento: premere il pulsante e chiudere il dialog con "Annulla". Il file
    non deve essere né rinominato né modificato, e nella cartella OLD non deve comparire nulla.
    **(e)** Provare con il file aperto in Excel su un'altra finestra: deve comparire il messaggio che
    indica il file bloccato, non un errore generico.
32. **DISTRIBUZIONE STAND-ALONE** (§6.1-duodevicies) ⭐ *la verifica che questo ambiente non può fare:
    serve una macchina d'officina reale, senza runtime .NET installato*.
    Già verificato qui: publish riuscito (un solo `.exe` da 81 MB), icona incorporata nell'eseguibile,
    creazione e seed di `%APPDATA%\PersonalAutomationTool` all'avvio del pacchetto pubblicato.
    **(a)** Copiare il solo `.exe` (non il `.pdb`) su un PC **senza** .NET installato e avviarlo: deve
    partire senza chiedere alcun runtime. Sui dischi lenti il primo avvio è più lento dei successivi
    (estrazione del bundle), poi si stabilizza.
    **(b)** Verificare che l'icona compaia correttamente in Explorer, sulla taskbar e nella barra del
    titolo della finestra.
    **(c) La verifica che conta di più:** aprire DESTINATARI MAIL, modificare un destinatario, chiudere
    l'app, **sostituire l'`.exe` con una versione ricompilata** e riaprire. Il destinatario modificato
    deve essere ancora lì. Se sparisse, lo stato è tornato a finire nella cartella temporanea del
    bundle e §6.1-duodevicies va riletto per intero.
    **(d)** Controllare che in `%APPDATA%\PersonalAutomationTool\` compaiano i `.json` man mano che si
    aprono i moduli, e i due `.db` sotto `modules\database\`.
    **(e)** Su una macchina che usava già la versione a cartella: verificare che al primo avvio le
    personalizzazioni esistenti (`destinatari.json`, `shortcuts.json`, i `.db`) risultino **migrate** in
    `%APPDATA%` e non azzerate.
33. **HOME / Health-check Percorsi** (§6.1-undevicies) ⭐ *la verifica che conta di più: sola lettura
    davvero rispettata*. Classificazione dei tre stati già coperta da test automatici — **da non
    ri-verificare a mano**.
    **(a)** Premere "Verifica Percorsi Hitachi": il dialog deve aprirsi e popolarsi da solo, senza un
    secondo clic. Con tutte le cartelle Hitachi sincronizzate, ogni riga deve mostrare il badge verde
    "OK".
    **(b)** Rinominare **temporaneamente** una cartella Hitachi configurata (es. quella di
    `ETR700`), premere "Ricontrolla": la riga corrispondente deve passare al badge rosso "ERRORE" con
    il messaggio "Percorso non trovato…". **Subito dopo, ripristinare il nome originale** — non deve
    comparire alcuna nuova cartella al posto di quella rinominata: è la prova che la verifica non ha
    ricreato nulla.
    **(c)** Verificare che chiudere il dialog e riaprirlo (nuovo clic su "Verifica Percorsi Hitachi")
    riesegua la scansione da capo, senza mostrare risultati della sessione precedente.
34. **Pattern istanza singola** (§6.1-vicies-bis) ⭐ *già verificato in questa sessione sul pacchetto
    pubblicato — qui solo perché lo rifaccia chi prepara una release, non perché il comportamento sia
    in dubbio*.
    **(a)** Avviare l'eseguibile, poi avviarlo una seconda volta: non deve comparire una seconda
    finestra, e il processo della seconda istanza deve terminare da solo entro pochi secondi.
    **(b)** Ridurre a icona la finestra aperta, poi avviare di nuovo l'eseguibile: la finestra deve
    tornare visibile e ottenere il focus, senza bisogno di cliccarla in barra.
    **(c)** Terminare l'applicazione da Task Manager (non dal pulsante di chiusura, per simulare un
    crash) e riavviarla subito dopo: deve aprirsi normalmente, senza attese né messaggi d'errore.
31. **PASSAGGIO CONSEGNE / pop-up di stato e corpo email dinamico** (§6.1-sedecies) ⭐ *le due
    verifiche che questo ambiente non ha potuto fare, manca Office*. Colori, testo condizionale e
    fasce orarie sono coperti da `PassaggioConsegneEmailServiceTests` — **da non ri-verificare a
    mano** — qui si controlla solo l'aspetto a schermo.
    **(a) Pop-up di stato** → premere "Genera Mail": deve comparire subito il dialog con i tre
    pulsanti ("Non ci sono attività da svolgere" / "Ci sono attività previste" / "Ci sono attività
    imminenti o in corso") più "Annulla". Chiudere il dialog con la X **e**, separatamente, con
    "Annulla": in **entrambi** i casi non deve aprirsi alcuna bozza né comparire alcun PDF nella
    cartella temporanea. Ripetere scegliendo ciascuno dei tre pulsanti: la bozza deve aprirsi ogni
    volta.
    **(b) Corpo dell'email** → per ciascuno dei tre stati, verificare a schermo in Outlook: il saluto
    coerente con l'ora del computer, l'etichetta di flotta **senza spazio** (`ETR700`, non `ETR 700`)
    nel colore atteso (verde/ambra/rosso, leggibili su sfondo bianco), il testo centrale — la dicitura
    fissa "Nessuna attività in sospeso." solo per il primo stato, due righe vuote su cui digitare per
    gli altri due — e la chiusura "Saluti". Controllare che la firma di Outlook resti **in fondo**,
    dopo "Saluti" (invariante §5.5, non toccata da questo intervento).
    **(c) Nome dell'allegato** → il PDF allegato deve chiamarsi **esattamente** "Rapportino di
    Turno.pdf" per tutte e tre le flotte: generarne uno per ciascuna scheda e controllare che il nome
    non cambi (cambia solo il contenuto).
35. **EMAIL / rename "ETR1000FH" → "ETR1001FH"** (§6.1-vicies-ter) ⭐ *nessuna macchina reale
    disponibile in questa sessione: da fare al prossimo turno in officina, prima di considerare
    chiuso lo sprint*.
    **(a)** In EMAIL, il pulsante che prima si chiamava "ETR1000FH" deve ora leggersi "ETR1001FH"
    (stesso colore arancione, stessa posizione). Aprirlo: il titolo della vista deve leggere
    "Generazione Email ETR1001FH".
    **(b)** Nella combo "Cartella selezionata" di quella vista, verificare che compaiano le cartelle
    madre reali della flotta FH (prima di questo sprint erano probabilmente assenti, vedi la
    "Scoperta laterale" in §6.1-vicies-ter — è il punto che più merita attenzione sul campo).
    **(c)** Generare una Chiusura Ticket da quella vista: l'oggetto e il corpo devono riportare
    "ETR1001FH" (non più "ETR1000FH"), e i campi "A:"/"CC:" **non devono essere vuoti**.
    **(d)** Su una macchina con un `destinatari.json`/`shortcuts.json` **già esistenti** da prima di
    questo aggiornamento (quindi con la vecchia chiave "ETR1000FH" e indirizzi/scorciatoie
    personalizzati): dopo il primo avvio della build aggiornata, aprire DESTINATARI MAIL e verificare
    che la riga sia diventata "ETR1001FH" **con gli stessi indirizzi di prima**, non i default
    generici, e che non sia comparsa una riga duplicata.
36. **EXCEL / "Scrivi report" riscritto senza Excel Interop** (§6.1-vicies-quater) ⭐ *la verifica
    che conta di più di tutte: da qui in poi il report aziendale lo scrive l'applicazione, non più
    Excel. Struttura e dati sono coperti da test automatici sul file vero — **da non ri-verificare a
    mano** — qui si controlla ciò che si vede solo aprendo il file in Excel.*
    **(a)** Su una **copia** di un Report Interventi reale, fare "Scrivi report" e aprirla in Excel.
    Controllare che la riga nuova sia in fondo ai dati, con lo stesso aspetto delle altre (bordi,
    sfondo, altezza), che la **data si legga come data** e non come numero, e che il numero
    progressivo in colonna A sia quello giusto.
    **(b)** Sulla stessa copia: menu a tendina delle convalide ancora presenti sulla riga nuova,
    filtro automatico intatto, celle unite al loro posto, e il foglio "istruzioni" invariato.
    **(c)** Il salvataggio non deve più avviare `EXCEL.EXE`: aprire Gestione attività **durante**
    l'operazione e verificare che non compaia alcun processo Excel. Di conseguenza deve funzionare
    anche su una macchina **senza Office installato**, dove prima compariva "Excel non risulta
    installato".
    **(d) Solo se si decide di adottare la compattazione** (`CompactEmptyRows`, oggi non collegata a
    nessun pulsante): eseguirla su una **copia**, aprirla in Excel e verificare che sotto l'ultima
    riga di dati il foglio **non appaia troncato** — le righe vuote devono restare visibili e alte
    come prima. È l'unico effetto che questo ambiente non ha potuto verificare, ed è il motivo per
    cui l'operazione non è automatica.
37. **EXCEL / opzioni vincolate del report 1000** (§6.1-vicies-quinquies) → selezionare la flotta
    `ETR1000 / 1000FH` e aprire un report: nelle otto ComboBox devono comparire **solo** le voci
    concordate. I tre controlli che contano, perché sono i campi che prima erano sbagliati:
    **Sito** deve avere 6 voci, senza `OMC ETR Vicenza` né `IMC AV Mestre`; **Scarico Dati Locale**
    deve averne 2 (`SI`, `NO`) e non 4; **Materiale Fornito** deve averne 3 (`HR`, `STS`, `TI`) e non
    otto con `ASTS`/`ANSALDOBREDA`/`HITACHIRail`.
    **(b)** Ripetere su **ETR700, E404P ed ETR1000 I-F**: le loro liste **non** devono essere
    cambiate rispetto a prima — in particolare il Sito di quelle flotte contiene ancora
    `OMC ETR Vicenza` e `IMC AV Mestre`, ed è corretto così.
    **(c)** Dopo uno "Scrivi report" con questi valori, aprire il file in Excel e verificare che
    nessuna delle celle scritte risulti segnalata come **non valida** dalla convalida dati: è la
    prova che le voci del menu coincidono con quelle che il foglio accetta.
38. **EXCEL / "Descrizione LRU" digitabile** (§6.1-vicies-sexies) ⭐ *la prima ComboBox digitabile
    dell'applicazione: qui non bastano i test automatici, va vista a schermo*.
    **(a)** Sulla flotta `ETR1000 / 1000FH`, i **due** campi intitolati "Descrizione LRU" (colonne R
    e U del report) devono comparire come ComboBox **con freccia a discesa e cursore di testo**, non
    come TextBox semplice. Digitare le prime lettere di un componente (es. "BTM"): il menu deve
    saltare/completare sulla voce corrispondente.
    **(b)** Digitare un testo che non corrisponde a nessun componente del catalogo e uscire dal
    campo: il testo digitato deve restare visibile (non deve svuotarsi), a differenza delle altre
    ComboBox del report, dove un valore non in lista non è raggiungibile perché non digitabili.
    **(c)** Verificare che lo stile sia coerente con le altre ComboBox del form (stesso bordo
    MaterialDesign, stesso evidenziamento giallo se il campo è "importante").
    **(d)** "LRU Rimossa" e "LRU Installata" (le colonne accanto, con le sole locazioni N/R della
    scheda) devono restare **TextBox semplici** come prima: non hanno convalida nel file reale e non
    devono essere state toccate da questo intervento.
    **(e)** Premere "Pulisci": anche il testo digitato nella nuova ComboBox deve svuotarsi, come gli
    altri campi.
39. **EXCEL / "Scrivi report" scrive nel foglio giusto** (§6.1-tricies-quinquies) ⭐⭐⭐ *il bug critico
    bloccante segnalato dal committente: la verifica che conta più di tutte in questo sprint, va fatta
    su un file reale, non sul template di test.*
    **(a)** Su una **copia** di un Report Interventi ETR500 reale, selezionare la flotta E404P, "Scrivi
    report" e aprire la copia in Excel: la riga nuova deve comparire nel foglio "Interventi ETR500",
    **non** in "istruzioni" — controllare entrambe le schede. Ripetere su ETR1000 I-F (stesso schema:
    foglio grafico prima del foglio Interventi): la riga deve finire in "Interventi ETR1000 FR".
    **(b)** Ripetere su ETR700 ed ETR1000/1000FH (dove il bug non si manifestava): la riga deve
    continuare a comparire nel foglio Interventi come prima, nessuna regressione.
    **(c)** Rinominare temporaneamente, su una copia, il foglio Interventi (es. "Interventi ETR500" →
    "Interventi ETR500 OLD") e premere "Scrivi report": deve comparire un messaggio d'errore leggibile
    ("Foglio interventi non trovato…"), **non** un crash né una scrittura silenziosa in un foglio
    diverso. Ripristinare il nome dopo la prova.
40. **EXCEL / riga di inserimento e salvataggio transazionale** (§6.1-tricies-septies) ⭐⭐⭐ *le due
    anomalie critiche dello Sprint 34. Il calcolo della riga e l'integrità del pacchetto sono coperti da
    test automatici e da una prova end-to-end sui file reali — **da non ri-verificare a mano**; qui si
    controlla ciò che dipende da Excel e dal client di sincronizzazione, che questo ambiente non ha.*
    **(a)** Su una **copia** del report ETR1000 I-F reale, "Scrivi report" due volte di seguito: le due
    righe devono comparire in "Interventi ETR1000 FR" **una sotto l'altra**, subito dopo l'ultimo
    intervento, senza sovrascritture. Aprire poi le schede "Foglio1" e "istruzioni": devono essere
    **invariate**. Il messaggio a video ora riporta il nome del foglio: controllare che sia quello giusto.
    **(b)** Ripetere su ETR500, ETR700 ed ETR1000/1000FH (nessuna regressione attesa).
    **(c) La prova che conta per il file sparito**: su una copia in cartella SharePoint, lanciare
    "Scrivi report" **mentre OneDrive sta sincronizzando** quel file (icona di sync in movimento). Esiti
    ammessi: il salvataggio riesce dopo qualche secondo di riprove, **oppure** compare un errore — ma in
    ogni caso il report deve **restare nella cartella**, apribile in Excel. Non deve mai sparire.
    **(d)** Se un salvataggio fallisce, verificare che in `%LOCALAPPDATA%\iscot-autotool\sites\imc_av_milano\temp` resti un
    file `report_temp_<nome del report>_*.xlsx` apribile in Excel e contenente la riga appena inserita:
    è la copia di recupero. A salvataggio riuscito, invece, quella cartella non deve accumulare nulla.
    **(e)** Dopo qualche "Scrivi report", aprire `%LOCALAPPDATA%\iscot-autotool\sites\imc_av_milano\logs\anomalie.log` (prima del
    Blocco 5 dei siti: `crash.log`) e controllare
    che per ogni salvataggio ci sia una voce `DIAGNOSTICA` con foglio, riga, "riga già occupata" e i
    valori prima/dopo: è la traccia che permette di diagnosticare dal campo senza forensics sul file.
    **(f) "Riporta report"** su ETR500: al termine il file deve trovarsi nella cartella Hitachi **e non
    più** in LOG & DUMP. Se compare il messaggio "copiato correttamente ma non è stato possibile
    rimuovere la copia di partenza", il report è comunque salvo: va solo eliminata a mano la copia locale.
41. **HOME / "Reset a fabbrica"** (§6.1-tricies-nonies) ⭐⭐ *da fare su un PC di prova — o su una
    macchina di cui si accetta l'azzeramento — **prima** di distribuire la release: il giro completo qui
    non è verificabile perché premere il pulsante cancella la cartella dati della macchina di sviluppo.*
    **(a)** Premere "Reset a fabbrica" in HOME e poi **No** alla richiesta di conferma: non deve
    succedere assolutamente nulla, l'applicazione resta aperta e i dati intatti.
    **(b)** Premere di nuovo e confermare con **Sì**: l'applicazione deve chiudersi da sola e
    **riaprirsi** entro qualche secondo. Alla riapertura, la pagina Destinatari Mail deve mostrare i
    valori predefiniti di questa versione, e la Rubrica/DATABASE i dati del seed incorporato.
    **(c)** In `%LOCALAPPDATA%` devono esserci **due** cartelle: `iscot-autotool` nuova, e
    `iscot-autotool-backup-<data e ora>` con dentro i dati di prima — nulla deve essere stato cancellato.
    **(d)** Se sulla macchina esisteva ancora `%APPDATA%\PersonalAutomationTool` (installazioni che
    vengono dalla 2.0.0), verificare che sia stata spostata anch'essa in
    `PersonalAutomationTool-backup-<data e ora>`: **è il punto che conta di più**, perché se resta al suo
    posto l'avvio successivo ne ricopia i vecchi dati e il reset risulta senza effetto.
    **(e)** Ripetere il reset una seconda volta di seguito: i due backup devono convivere (timestamp
    diversi), senza errori né sovrascritture.
    **(f)** Con l'eseguibile pubblicato (non `dotnet run`): verificare che il riavvio automatico riapra
    **lo stesso** `.exe` da cui si è partiti, e che l'istanza singola non blocchi la riapertura
    ("l'applicazione è già in esecuzione" non deve comparire).
42. **HOME / risoluzione dinamica di "Hitachi Group"** (§6.1-quadragies) ⭐⭐ *da fare sulla macchina del
    tecnico che l'ha segnalato (o su un PC con SharePoint sincronizzato sul Desktop): è il caso reale che ha
    motivato l'intervento e questo ambiente non lo riproduce.*
    **(a)** "Verifica Percorsi Hitachi" deve mostrare **OK** su tutte le righe Report/Verifiche/Log Dump,
    col percorso effettivo sotto `Desktop\Hitachi Group\...` nel dettaglio.
    **(b)** Su una macchina dove `Hitachi Group` sta invece sotto `%USERPROFILE%` direttamente (il caso
    di tutti gli altri PC), ripetere lo stesso controllo: nessuna regressione, stesso esito di prima.
    **(c)** "Sposta Report"/"Riporta Report" (EXCEL) e "Verifica Eseguita" (VERIFICHE) sulla macchina con
    `Hitachi Group` su Desktop: i file devono finire nella cartella giusta, non in un percorso mai
    creato per errore (il resolver non crea mai nulla: un errore di risoluzione deve dare "cartella non
    trovata", mai una scrittura nel posto sbagliato).
    **(d)** "Log Dump in rete" sulla stessa macchina: deve trovare `SSB_SST - LOG_DUMP_per_Reale` sotto
    Desktop\Hitachi Group senza bisogno di alcuna configurazione manuale.
