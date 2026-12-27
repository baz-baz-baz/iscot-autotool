# Architettura dei siti

Guida stabile per chi aggiunge codice a Personal Automation Tool. La storia delle scelte e la migrazione sono in
`AUDIT_SITI.md`; lo stato del progetto in `PROJECT_MEMORY.md`.

## 1. La regola

I siti (cantieri) **non condividono nulla**. Né database o tabelle, né logica di business, né stati in memoria, né bus
degli eventi. Nemmeno configurazioni, cartelle locali, thread o watcher.

Ogni sito vive in un assembly suo e la shell li ospita uno alla volta. Fra copiare dieci righe e condividerle, si
copiano: **l'isolamento batte il DRY**. Si condivide solo il codice neutro della shell (finestra, infrastruttura,
stili). Lo stato non si condivide mai.

Oggi i siti sono due:

| Sito | Id | Progetto |
|---|---|---|
| IMC AV Milano | `imc_av_milano` | `PersonalAutomationTool.Sites.ImcAvMilano` |
| IMC Fiorenza | `imc_fiorenza` | `PersonalAutomationTool.Sites.ImcFiorenza` |

## 2. Progetti e dipendenze

```
PersonalAutomationTool (eseguibile)
├─► PersonalAutomationTool.Shell
├─► PersonalAutomationTool.Sites.ImcAvMilano ─► Shell
└─► PersonalAutomationTool.Sites.ImcFiorenza ─► Shell

PersonalAutomationTool.Avvio (eseguibile da distribuire, 56 KB: nessuna dipendenza)
```

- **Shell**: libreria WPF neutra. Finestra principale, selettore del sito, impostazioni generali, notifiche, tema e
  infrastruttura (`CrashReporter`, `RegistroAnomalie`, `CacheViste`, `EventBus`, `CartellaDati`…). Non conosce nessun
  sito e nessun dominio: niente flotte, treni, cartelle di lavoro o SQL.
- **Un sito**: referenzia solo la shell. Non vede l'altro sito, e il compilatore lo impedisce.
- **Eseguibile**: compone. Nomina i siti in tre punti soltanto:
  - `Composizione/SiteRegistry.cs`, l'elenco dei siti;
  - `Composizione/MigrazioneSiti.cs`, la migrazione dei file all'avvio;
  - il suo `.csproj`.
- **Avvio**: scarica l'eseguibile la prima volta e lo apre. Non conosce né shell né siti (`PROJECT_MEMORY.md`, §6.1-octogies-septies).

## 3. Dove va un file nuovo

| Che cosa | Dove |
|---|---|
| Una pagina, un servizio o un dato di un sito | Nel progetto di quel sito |
| La stessa cosa per tutti e due i siti | Una copia per sito. In comune solo se è neutra e senza stato: allora nella shell |
| Un controllo, un convertitore o uno stile senza dominio | `Shell/Controlli`, `Shell/Convertitori`, `Shell/Stili` |
| Un colore o uno stile che parla di flotte, treni o sezioni di lavoro | Nel sito (es. `ColoriFlotte` di Milano) |
| Infrastruttura senza stato (file, log, retry, comandi) | `Shell/Infrastruttura` |
| Un tipo del contratto fra shell e siti | `Shell/Siti` |
| Un nuovo sito | Un progetto nuovo (§9) |
| Test | `PersonalAutomationTool.Tests`, nella cartella del sito (`Siti/ImcAvMilano`, `Siti/ImcFiorenza`) o della shell (`Shell`) |

Dentro i siti:
- **Milano**: `core/` per dominio e servizi, `modules/<sezione>/` per le pagine.
- **Fiorenza**: `Dati/` per il database, `Condivisi/` per SharePoint, `Lavoro/` per la cartella `work`, `Interventi/` per gli interventi e
  le cartelle LOG e DUMP, `Documenti/` per i tre moduli, `ReportInterventi/` per il report Excel, `Strumenti/`, `Posta/` e `Consegne/` per
  le mail, `Rete/` per l'invio al server, `Turni/`; tutte le pagine in `Pagine/`.

## 4. Il contratto

Un sito è un `ISiteModule` (`Shell/Siti/ISiteModule.cs`). La shell ne crea uno **nuovo a ogni attivazione** e lo usa
solo fra `AttivaAsync` e `DisattivaAsync`.

| Il sito dà alla shell | Membri |
|---|---|
| Identità e turni | `Descrittore` |
| Navigazione | `VociNavigazione`, `VoceIniziale`, `ApriPagina`, `PaginaMostrata`, `VociRicerca`, `SegnapostoRicerca` |
| Cornice | `VociBarraStato`, `ContatoreBadge`, `AvvisiImpostazioni`, `Profilo` |
| Impostazioni e Sviluppo | `CreaSezioneImpostazioni`, `CreaPaginaSviluppo`, `Sviluppo` |
| Cambio e uscita | `OperazioneInCorso`, `ModificheNonSalvate`, `LavoroInBackground`, `AvvisoUscita` |
| Eventi della finestra | `GestisciClicNotifica`, `VisibilitaCambiata` |

La shell dà al sito un `ISiteHost`:
- `CartellaSito`: l'unico posto in cui il sito scrive;
- `Dispatcher` e `FinestraInVista`;
- `Notifica`, con il prefisso del sito aggiunto dalla shell;
- `Naviga`, `StatoCambiato`, `SegnalaInBarra`.

Dopo `DisattivaAsync` l'host ignora ogni chiamata, così un lavoro del sito finito in ritardo non tocca il sito
successivo.

**Servizi in background** (watcher, timer, Outlook): ogni servizio è un `IServizioSito` registrato in un
`ContestoServizi` dell'attivazione. Partono fuori dal thread UI e si fermano in ordine inverso, ciascuno con un tempo
massimo. Un sito senza servizi non ha thread, watcher né timer, e la CPU resta a riposo. I dati condivisi (§8-bis) sono
un servizio di ciascun sito.

## 5. Il cambio a caldo

`GestoreSiti.CambiaAsync`, uno alla volta:

1. rifiuto se il sito ha un'`OperazioneInCorso`;
2. conferma se ci sono `ModificheNonSalvate`. Con «No» non cambia nulla, bozza e Sviluppo compresi;
3. Sviluppo si blocca, poi `DisattivaAsync` e `DisposeAsync` del sito lasciato;
4. `global_prefs.json` ricorda il sito scelto;
5. un modulo nuovo del sito scelto e la sua `AttivaAsync`;
6. la finestra si ricostruisce: barra laterale, titolo, scorciatoie, pagina iniziale. Nessuna pagina del sito lasciato
   sopravvive.

Mentre Sviluppo è a video, il titolo della finestra dice di quale sito è: `Personal Automation Tool — Sviluppo — <sito>`.
Ogni sito ha la sua password di Sviluppo, che è un blocco contro le modifiche accidentali, non una misura di sicurezza. Nel codice c'è solo
l'impronta (`ImprontaPassword`, nella shell).

**Uscita.** Ogni «Esci definitivamente» usa `DomandaUscita`: gli stessi `OperazioneInCorso` e `ModificheNonSalvate` del cambio di sito. Dal menu
dell'icona si chiede solo se c'è qualcosa da perdere. La chiusura attende il sito 3 secondi, 20 se sta lavorando.

## 6. Disco

```
%LOCALAPPDATA%\iscot-autotool\
├─ global_prefs.json            SchemaVersion, ActiveSiteId, Tema: nient'altro
├─ crash.log                    crash del processo, anomalie della shell, migrazione all'avvio
├─ archivio_pre_siti\<data>\    originali della vecchia struttura, mai cancellati in automatico
└─ sites\
   ├─ imc_av_milano\            database\, condivisi\, configurazioni, logs\anomalie.log, temp\
   └─ imc_fiorenza\             database\imc_fiorenza.db, condivisi\, interventi.json, profilo_utente.json, signature\, work_path.json,
                              network_config.dat, network_upload.log, logs\anomalie.log
```

- Un sito conosce solo la propria cartella (`ISiteHost.CartellaSito`), mai quella dell'altro.
- **Log**: le anomalie gestite e le tracce diagnostiche di un sito attivo vanno in `sites\<id>\logs\anomalie.log`, con
  un `RegistroAnomalie` creato dal sito sulla propria cartella. In `crash.log` restano:
  - i crash del processo;
  - ciò che succede prima che un sito sia attivo;
  - le anomalie della shell.

  Se il log del sito non è scrivibile, la voce va in `crash.log`.
- `condivisi\` contiene l'ultima copia valida di ogni file SharePoint del sito (§8-bis). Non è una cache da svuotare: è
  la base con cui si riconoscono le modifiche locali.
- Il «reset a fabbrica» è della shell e sposta l'intera cartella dati, tutti i siti.

**Le cartelle di lavoro** stanno fuori dalla cartella dati, una per sito, sul Desktop finché l'utente non le sposta dalle
Impostazioni:

| Sito | Cartella | Percorso | Spostamento | Posizione scelta |
|---|---|---|---|---|
| Milano | `LOG & DUMP` | `LogDumpPathManager` | `MigrazioneCartellaLogDump` | `log_dump_path.json` |
| Fiorenza | `work` | `Lavoro/CartellaWork` | `Lavoro/SpostamentoWork` | `work_path.json` |

- Il codice è una copia per sito. Il percorso si chiede ogni volta alla classe, non si conserva: può cambiare mentre il
  programma è aperto.
- Lo spostamento copia, verifica ogni file (SHA-256), salva la nuova posizione e solo allora elimina la vecchia cartella.
- `work` non può finire dentro `LOG & DUMP`: spostando quella, Milano porterebbe via anche i file di Fiorenza.
- Dentro `work` c'è **sempre** `Blueprints`. `CartellaWork.Assicura` le crea insieme; `SorveglianzaWork` si accorge se una delle
  due viene eliminata o rinominata, e dopo meno di un secondo tornano. Segue solo i nomi delle cartelle al primo livello di `work`,
  quelle dei treni comprese, non i file di lavoro.
- Le cartelle dei treni le crea «Nuovo intervento» (`Interventi/`). I nomi si decidono solo in `PianoIntervento`: chi domani li
  leggerà deve partire da lì, non dalla grammatica di Milano.
- Uno spostamento ferma la sorveglianza prima di cominciare e la riaccende sulla cartella nuova.
- Nei test il Desktop è sempre una cartella temporanea, passata al costruttore interno di `ImcFiorenzaSiteModule`.

**I documenti di Fiorenza** (`Documenti/`) si compilano sui modelli che stanno in `work\Blueprints`:
- I modelli **non sono nel repository**: contengono nomi e numeri di telefono. I test usano modelli finti.
- Il programma li legge soltanto. In `Blueprints` non salva nulla.
- Un documento si consegna solo se fuori dai campi compilati è identico al modello (`ConfrontoPagine`). Altrimenti non si salva.
- Un documento nuovo è una classe `IDocumento` e una riga in `ImcFiorenzaSiteModule`: la pagina, `DocumentoView`, è la stessa.

## 7. Stato statico

Uno statico modificabile vive solo nell'assembly del suo sito. Nella disattivazione torna com'era prima della prima
attivazione.
- **Milano**: `StatoMilano.Azzera()`, ultimo passo di `DisattivaAsync`. Uno statico nuovo di Milano va aggiunto lì e a
  `StatoMilanoTests`.
- **Fiorenza**: non ha statici modificabili. Un test di architettura lo verifica.

La shell non tiene stato di un sito: niente cache, bus o istanze uniche condivise.

## 8. Database

Ogni sito ha i suoi file in `sites\<id>\database\`. Nessuna tabella è in comune e i treni di un sito non entrano mai
nelle tabelle dell'altro.

- **Milano**: `train_software.db` (allineato al seed incorporato nell'eseguibile) ed `emails.db`.
- **Fiorenza**: `imc_fiorenza.db`, con `flotte` (una riga per treno: tipo, numero, software, note)
  e `indirizzi_email`. Nasce con i 130 treni di `Dati/flotte_iniziali.sql`, incorporato nell'assembly; da lì in poi si
  modifica in Sviluppo › Database.
  - Lo schema è in `DatabaseFiorenza.Schema`: passi numerati, versione in `PRAGMA user_version`.
  - Per una tabella o una colonna nuova si aggiunge un passo in fondo; un passo già distribuito non si modifica.
  - Ogni passo gira in transazione con l'aggiornamento della versione.
  - Le connessioni sono senza pool e con le chiavi esterne attive.
  - Un file a una versione più recente, o che non è un database, non si tocca.
  - I dati iniziali si scrivono una volta sola, con il passo 4 dello schema: ciò che l'utente cambia o elimina non torna.
    Per portare dati nuovi sulle macchine già in uso serve un passo in più, non una modifica a `flotte_iniziali.sql`.

**Il giro di un intervento di Fiorenza** (dettagli in `PROJECT_MEMORY.md`, §6.1-octogies-sexies):
- Un intervento vive in `ArchivioInterventi`. Pagine, documenti, archivi e mail leggono da lì: nessuno tiene una copia dei dati. Se il file non si
  scrive si riprova, e intanto le modifiche stanno in `interventi_da_recuperare.json`.
- «In rete» vuol dire che sul server c'è un file con lo stesso nome **e la stessa grandezza**.
- Nomi di file, oggetto e treni si decidono solo in `NomiFiorenza`.
- Un documento firmato non si sovrascrive; una mail si apre come bozza e la invia l'utente.
- Il Report Interventi si tocca solo con `ReportInterventi/GestioneReport`: nessun file si sovrascrive e di ogni versione presa resta una copia.
  Ci si scrive solo con «Scrivi nel report». Gli strumenti usati non ci vanno: sono del Foglio di lavoro, che si allega alla mail.
- `Rete/ClientSoloAggiunta` sa solo aggiungere un file. Non si aggiungono comandi che cancellano, rinominano o cambiano cartella.
- Nessun servizio, evento o file di rete è in comune con Milano, anche dove il codice si somiglia.

## 8-bis. Dati condivisi su SharePoint

SharePoint è la fonte principale di treni e indirizzi mail; il database in `sites\<id>\database\` è la copia con cui il
sito lavora sempre, anche senza rete. Ogni sito ha la sua sincronizzazione, copiata e non condivisa: Milano in
`core/Condivisi/`, Fiorenza in `Condivisi/`.

**I file.** Per ora i due siti leggono dalla **stessa cartella**, `Hitachi Group\SSB_SST - Interventi ETR500\OLD MAGAZZINO
ETR500 MILANO`. A tenerli separati sono i nomi, che non devono mai coincidere (lo verifica un test):

| Sito | Treni | Mail | Strumenti |
|---|---|---|---|
| Milano | `train_software.db` (`flotte`) | `emails.db` (rubrica), `destinatari_predefiniti.json` | `strumenti_milano.db` |
| Fiorenza | `treni_fiorenza.db` (`flotte`) | `emails_fiorenza.db` (rubrica), `destinatari_fiorenza.json` («DDC & Report»), `destinatari_fiorenza_consegna_materiale.json` («Consegna materiale», per impianto) | `strumenti_fiorenza.db`, `componenti_fiorenza.db` |

**Dove si cerca la cartella.** Desktop, profilo dell'utente, OneDrive e la giunzione `C:\SP_Sync`. Su un PC che la tiene
altrove si indica nella cartella del sito: `CartellaDatiCondivisi` in `paths_config.json` (Milano) o in
`sharepoint_config.json` (Fiorenza). Per dare a un sito una cartella sua si cambia solo la sua `CartellaCondivisa`.

**Il giro**, per ogni file, indipendente dagli altri:
1. `LettoreFileSincronizzato`: apre in sola lettura con `FileShare.ReadWrite | Delete`, copia i byte, chiude, calcola
   SHA-256. Riprova tre volte sui blocchi brevi, con un tempo massimo di 30 s. SQLite non apre mai il file di SharePoint.
2. Impronta uguale all'ultima: fine.
3. Convalida su una copia locale: struttura, righe, regole del sito. Un file non valido si rifiuta **per intero**. A Fiorenza le righe valide ma
   strane (un treno senza software, una versione che ha lui solo) si usano e si segnalano come «da controllare».
4. Fusione (`FusioneATreVie`) fra l'ultima copia condivisa, il database locale e il file nuovo. Arriva tutto, tranne le voci
   modificate a mano su questo PC: restano, elencate nella pagina, finché l'utente non sceglie «Usa la versione di SharePoint».
5. Scrittura in una transazione, poi la copia in `condivisi\` con `ScritturaAtomica`, poi l'evento sul bus del sito.

**Regole.**
- Il programma non scrive mai sui file condivisi. Le modifiche di Sviluppo restano sul PC. Solo il Report Interventi si sposta e si riporta, in
  un'altra cartella e soltanto quando lo chiede l'utente.
- Una lettura fallita non svuota e non sostituisce nulla: si resta sui dati locali e lo dicono la barra di stato, Sviluppo e
  Impostazioni, a Fiorenza con l'ora dell'ultima lettura riuscita anche dopo un riavvio. Nessun popup. Ogni passaggio SharePoint ↔ copia locale va in `logs\anomalie.log` con il motivo.
- `SorveglianzaCartellaSincronizzata` segue la cartella e, se manca, l'antenato più vicino che esiste: il ritorno è
  automatico. Solo durante il ripiego c'è anche un tentativo ogni 10 minuti; altrimenti nessun controllo periodico.
- I quattro strumenti nominati qui stanno nella shell perché sono neutri e senza stato: file, byte e chiavi, mai treni.

## 9. Aggiungere un sito

1. Un progetto `PersonalAutomationTool.Sites.<Nome>`: libreria WPF che referenzia solo la shell, con
   `InternalsVisibleTo` verso i test.
2. Un descrittore (`SiteDescriptor`: `SiteId.Da("<id>")`, nome, ruolo, turni, dati locali) e un `ISiteModule`.
3. La registrazione in `Composizione/SiteRegistry.cs` e il riferimento nel `.csproj` dell'eseguibile e dei test.
4. I test di architettura per il sito nuovo, sul modello di quelli di Fiorenza: progetti, assembly e termini vietati.
5. Una riga nella tabella del §1.

## 10. Le guardie

| Guardia | Dove |
|---|---|
| Riferimenti fra progetti | Il compilatore |
| Progetti, assembly, termini vietati nel codice, statici di Fiorenza, watcher e timer di Fiorenza solo nella sincronizzazione e in `SorveglianzaWork`, nomi dei file SharePoint distinti fra i siti, nessun percorso personale | `Tests/Architettura/ArchitetturaSitiTests.cs` |
| Statici di Milano azzerati | `Tests/Siti/ImcAvMilano/StatoMilanoTests.cs` |
| Servizi di Milano fermi dopo la sospensione | `Tests/Siti/ImcAvMilano/ServiziMilanoTests.cs` |
| Documenti di Fiorenza: cambiano solo i campi, l'originale resta intatto, niente si salva se il confronto fallisce | `Tests/Siti/ImcFiorenza/Documenti/` |
| Interventi di Fiorenza: nomi, firme rispettate, archivi, invio che non cancella e non sovrascrive, mail | `Tests/Siti/ImcFiorenza/Interventi/`, `Rete/`, `Posta/`, `Consegne/` |
| Nomi degli allegati delle mail, OdL e scansioni compresi: la forma del cantiere, e si rileggono uguali | `Tests/Siti/ImcFiorenza/Interventi/NomiFiorenzaTests.cs` |
| Report Interventi di Fiorenza: cambiano solo le righe scritte, nessuna sovrascrittura | `Tests/Siti/ImcFiorenza/ReportInterventi/` |
| Strumenti: seriali normalizzati, doppioni, scadenze; Milano nasce vuoto | `Tests/Siti/ImcFiorenza/Strumenti/`, `Tests/Siti/ImcAvMilano/Strumentazioni/` |
| Dati condivisi: ripiego, ritorno, file non validi, modifiche locali, arresto | `Tests/Siti/<sito>/Condivisi/` |
| Cambio a caldo con Sviluppo sbloccato e una bozza | `Tests/Shell/MainWindowSitiTests.cs` |

I termini vietati:
- **Milano** non nomina Fiorenza, in nessuna forma.
- **Fiorenza** non usa namespace, tipi, cartella o file di Milano. Il nome a video «IMC AV Milano» è ammesso nei testi
  che spiegano all'utente che cosa è separato.
- **Shell**: nessun nome o id di sito, nessuna flotta, treno, sezione o cartella di lavoro, niente SQL.
- **Eseguibile**: nomina i siti solo nei tre punti del §2.

Se una guardia fallisce, si sposta il codice nel progetto giusto (§3) invece di aggiungere un'eccezione.

## 11. Repository pubblico

Il repository è pubblico. Nei file tracciati:
- nessun indirizzo IP;
- nessuna credenziale;
- nessun percorso personale (negli esempi `C:\Users\tecnico`);
- nessun indirizzo email reale (negli esempi `@example.com`);
- nessun database operativo;
- nessun modello di documento e nessun documento compilato.

L'unico database tracciato è il seed di Milano, dati di prodotto senza dati personali; quelli di Fiorenza sono un file SQL
di testo. Il `.gitignore` fa da rete di
sicurezza per la cartella dati, i database, le configurazioni dei siti, i log e le impostazioni locali di Claude Code.
