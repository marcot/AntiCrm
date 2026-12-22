# AntiCRM — guida utente

> Versione italiana. La stessa guida è pubblicata dentro l'app, in **Aiuto › Guida alle funzioni**, nella lingua scelta dall'utente (versione inglese: [user-guide.md](user-guide.md)). Per installazione e panoramica vedi il [README](../README.md).

## Guida alle funzioni

Manuale d'uso dell'interfaccia. I termini (Azienda, Contatto, Qualifica, Proposta, Vista…) sono quelli del glossario in [`CONTEXT.md`](../CONTEXT.md).

La stessa guida è pubblicata dentro l'app, in **Aiuto › Guida alle funzioni** (con indice e ricerca del browser).

**Indice** — [A cosa serve](#a-cosa-serve-e-dove-eccelle) · [Assistente AI](#assistente-ai) · [Accesso](#accesso-e-password) · [Lead e Opportunità](#lead-e-opportunità) · [Consensi GDPR](#consensi-gdpr) · [Lista di esclusione](#lista-di-esclusione) · [Lingua](#lingua) · [Utenti](#utenti) · [Home](#home) · [Dashboard](#dashboard) · [Report](#report) · [Ultime pagine](#ultime-pagine-visitate) · [Liste](#liste-aziende-e-contatti) · [Viste](#viste-salvate) · [Esportazione](#esportazione) · [Aggiornamento massivo](#aggiornamento-massivo) · [Scheda record](#scheda-di-un-record) · [Email Outlook](#email-in-outlook-bozze-e-invio-diretto) · [Template email](#template-email-personali-e-tipo-azienda) · [Import](#import) · [Qualifiche, campi e chiavi](#qualifiche-campi-custom-campi-calcolati-e-chiavi-esterne) · [Arricchimenti](#arricchimenti) · [Soglie](#soglie-di-applicazione-automatica) · [Proposte](#proposte) · [Attività](#attività) · [Arricchimenti lato Admin](#amministrazione--arricchimenti) · [Log di sistema](#log-di-sistema) · [Impostazioni](#impostazioni) · [Ruoli](#ruoli-e-permessi)

### A cosa serve e dove eccelle

anticrm è un **CRM operativo per il prospecting commerciale**: gestisce Aziende e Contatti che arrivano da estrazioni (reportaziende.it) e da file Excel o CSV, e li completa con **arricchimenti automatici** (sito, pagina LinkedIn, referenti, email, profilo aziendale, Tipo azienda). L'obiettivo è che chi lavora sulle liste trovi, capisca, aggiorni e contatti i record in fretta, **senza perdere tracciabilità né controllo** sulle modifiche automatiche: i dati si completano da soli, ma ogni cambiamento resta verificabile.

| Dove | In cosa eccelle |
|---|---|
| **Aziende e Contatti** | Liste dense con ricerca full-text, filtri e viste salvate (proprie, condivise, recenti); aggiornamento massivo da filtro con anteprima, applicazione e annullo; esportazione CSV/XLSX; colonne calcolate (per esempio «Email contatto principale generica») che rendono visibili i buchi nei dati. |
| **Scheda di un record** | Tutto su un record: campi, contatti collegati, storico di ogni modifica campo per campo, proposte in attesa, consensi ed email escluse. |
| **Arricchimenti, Job e Proposte** | Il punto di forza: job asincroni e pianificabili che producono **proposte con un livello di confidenza**. Sopra la soglia si applicano da soli, sotto aspettano la tua decisione; un valore rifiutato non viene riproposto. |
| **Report** | Designer su più oggetti con raggruppamenti, misure e filtri descritti a parole; esportazione, duplicazione e conversione in vista dell'oggetto principale. |
| **Dashboard e Home** | Componenti che aggregano campi (somme, medie, conteggi) con grafici e griglie; la Home è configurabile. |
| **Feed** | Tiene traccia dei cambi di impiego su LinkedIn e del turnover nelle aziende seguite. |
| **Lista di esclusione e Consensi** | Esclusioni e consensi GDPR granulari, versionati e revocabili: un contatto bloccato non viene arricchito né contattato. |
| **Import** | Corrispondenza su una chiave a scelta, gestione dei conflitti e degli avvisi. |
| **Setup (Admin)** | Oggetti, campi e formule custom, regole di validazione, ruoli e permessi per record, chiavi API per le integrazioni, backup e ripristino, traduzioni, collegamenti con Outlook, SharePoint e Odoo. |

Rispetto a un CRM generico, anticrm è più forte su tre cose: la **fiducia nei dati automatici** (proposte, soglie, storico), la **flessibilità senza codice** (oggetti, campi, formule, report e viste) e l'**uso quotidiano** (griglie dense, accessibilità WCAG 2.2 AA, italiano e inglese, tema chiaro e scuro, navigazione da tastiera).

### Assistente AI

L'**assistente** (icona in alto, *Assistente AntiCRM*) risponde in italiano e lavora solo su dati e funzioni di AntiCRM, con i permessi e la visibilità dell'utente che lo usa. Cosa sa fare:

- **Interrogare i dati**: cercare aziende e contatti, contare i record che soddisfano dei filtri, oppure elencare, classificare e aggregare (somme, medie, conteggi raggruppati) con la stessa potenza di un report, senza salvare nulla. Le tabelle le vede solo l'utente.
- **Elencare i metadati**: i campi di Aziende, Contatti e oggetti custom con tipo e operatori, i **valori di una lista** (per esempio Qualifica o Tipo azienda) e gli oggetti custom con le loro relazioni. L'assistente li usa anche per scrivere filtri corretti.
- **Consultare i job**: dato l'ID, mostra stato e avanzamento di un job; senza ID elenca i job, anche filtrati per stato (attivi, conclusi, falliti…) o tipo, dal più recente. Al modello arrivano solo ID, tipo, stato, conteggi e date, non la descrizione. L'Admin può consultarli tutti; gli altri utenti vedono i propri e i job di tracking LinkedIn.
- **Proporre**: un **report**, una **vista** (privata) di Aziende, Contatti o di un oggetto custom, una dashboard, una bozza email, un campo calcolato (solo Admin), un aggiornamento massivo o la **modifica di un singolo record** (per esempio «aggiungi Ciao alle note di Mario Rossi»: imposta, aggiungi o svuota un campo di un'azienda o di un contatto, fino a 5 campi). L'assistente cerca il record dal nome tra quelli che puoi vedere; se ne trova più d'uno ti chiede di precisare, e l'anteprima, i permessi di modifica e l'annullo sono quelli dell'aggiornamento massivo. Nulla cambia finché non premi *Conferma*; le proposte scadono dopo 15 minuti e report, viste e dashboard nascono sempre private.
- **Consigliare**: spiegare, passo per passo nell'interfaccia (menu e pagine di Setup), come ottenere un risultato con gli strumenti di AntiCRM. Non scrive codice, SQL o script e non promette funzioni che AntiCRM non ha.

Limiti: 200 richieste al giorno per utente, storia ridotta alle ultime richieste, una richiesta può consultare i dati di supporto al massimo tre volte. Il testo della richiesta, i metadati e il riepilogo dei job consultati vanno al provider del modello configurato in *Setup › Modello AI*.

#### Assistente su WhatsApp

Se l'amministratore ha attivato il numero WhatsApp del servizio, apri **Impostazioni utente › WhatsApp**, genera un codice e invialo dal tuo numero personale al numero del servizio. Il codice vale per un solo collegamento e scade; puoi revocare il numero dalla stessa pagina. Ogni messaggio inviato da quel numero usa i tuoi permessi AntiCrm. Un numero non collegato non può consultare dati CRM.

Per confermare una proposta in chat, imposta un PIN nella pagina WhatsApp e segui le istruzioni nella risposta dell'assistente. Il PIN scritto su WhatsApp può restare nella cronologia del telefono; non condividerlo. Le proposte scadono dopo 15 minuti e i permessi vengono ricontrollati quando confermi. Se perdi il telefono o non vuoi più usare il canale, revoca subito il collegamento in AntiCrm.

**Amministratori:** il QR di **Setup › WhatsApp** collega il numero dedicato del servizio; il numero è uno solo per tutta l'installazione e si gestisce solo da lì. Sul telefono di quel numero, apri **WhatsApp › Impostazioni › Dispositivi collegati › Collega un dispositivo** e scansiona il QR. Questo usa Baileys, un'integrazione non ufficiale che può disconnettersi o essere limitata da WhatsApp. Il numero del servizio è distinto dai numeri personali che gli utenti autorizzano in seguito.

### Lead e Opportunità

- I Lead possono essere creati dall’API autenticata o da un modulo web pubblico configurato dall’Admin. I moduli hanno slug, mapping verso Lead/Contatto, campi obbligatori, finalità e template HTML/CSS senza JavaScript arbitrario.
- Nel form HTML di un modulo i campi hanno il nome della chiave del campo; ogni consenso è una checkbox con nome `consenso.<codice finalità>`. Le finalità in `finalitaObbligatorie` devono essere spuntate. Dopo l’invio il visitatore vede la pagina `/moduli-web/<slug>/inviato`.
- Un Lead può essere qualificato, valutato con regole di scoring pesate e confrontato con Aziende/Contatti esistenti. Il matching produce suggerimenti: la conversione richiede conferma.
- La conversione crea o riusa un’Azienda, crea o riusa un Contatto e crea un’Opportunità in una pipeline configurabile. L’operazione è atomica e idempotente.

### Aggiornamento massivo

- Dalle liste di Aziende, Contatti, oggetti custom, Lead e Opportunità si selezionano le righe e si apre **Aggiornamento massivo**. Negli oggetti custom si può selezionare anche tutti i risultati della query.
- Per ogni campo si sceglie un valore: un testo fisso, la copia di un altro campo del record, oppure una formula, per esempio `UPPER([ragioneSociale])`. I campi tra parentesi quadre sono quelli del record.
- Prima di applicare si vede l'**anteprima**: per ogni record l'esito (da modificare, invariato, saltato, conflitto, errore) e il cambiamento campo per campo. Nessun dato cambia finché non si applica.
- Un record modificato da altri dopo l'anteprima non viene sovrascritto: compare come conflitto. Un record che non si può modificare resta saltato. Un valore non valido blocca solo quel record.
- L'applicazione scrive a blocchi di 200 record, lasciando passare gli altri utenti e il worker. Se si interrompe (per esempio per un riavvio del server) i record non ancora scritti risultano in errore e quelli scritti si possono ripristinare.
- Dopo l'applicazione il lotto si può **ripristinare**: ogni campo torna al valore precedente, salvo quelli cambiati nel frattempo. Le modifiche restano nello storico con origine «Massivo».
- Nel dialogo compaiono i lotti recenti. Ciascun utente vede i propri; l'Admin vede tutti.
- Su Lead e Opportunità non si cambiano in massa la fase dell'Opportunità né lo stato del Lead.

### Consensi GDPR

- Le finalità sono indipendenti e configurabili con base giuridica, obbligatorietà, giorni di conservazione e double opt-in. Ogni consenso conserva finalità, versione dell’informativa, timestamp, fonte, modulo e prova tecnica.
- Il double opt-in invia un link email valido 48 ore; il consenso resta pendente fino alla conferma. La retention schedulata (o avviabile da *Amministrazione › Conservazione*) anonimizza Lead e prove scadute, mantenendo il minimo audit tecnico necessario.
- La revoca è possibile tramite token personale o dall’area amministrativa. I token sono salvati solo come hash e hanno scadenza.
- L’Admin può gestire richieste di accesso, rettifica, cancellazione, limitazione, opposizione e portabilità. Testi e basi giuridiche devono essere validati dal titolare del trattamento o dal DPO/consulente.

- I link delle email di conferma e revoca aprono una pagina con un bottone: il clic conferma o revoca, il solo aprire il link no.
- La revoca di un consenso (dal link o dall'Admin) mette il contatto nella Lista di esclusione come opt-out. Si toglie solo se la persona conferma un nuovo consenso dal link di opt-in, o se un Admin rimuove la voce.
- Dal sito, l'interessato può inviare una richiesta (accesso, rettifica, cancellazione, opposizione…) dal modulo linkato nell'informativa. Le richieste di opposizione e cancellazione, una volta evase, mettono il contatto nella Lista di esclusione.
- Una cancellazione su richiesta, dalla scheda del Contatto, toglie email e telefono e lascia il record con la data della cancellazione. Il record resta nel CRM come traccia di «non ricontattare»; il banner della scheda lo ricorda.
- Nei moduli web il blocco consensi viene generato dalle finalità del modulo: le caselle non sono pre-spuntate e riportano il link all'informativa. Se il modulo non ha un'informativa o non ha finalità, la lista e l'editor mostrano un avviso; la pubblicazione chiede conferma ma non è bloccata.

### Lista di esclusione

- Elenco dei soggetti da non contattare, a due livelli: **Contatto** (chiave email) e **Azienda** (chiave Partita IVA, vale per tutti i suoi Contatti).
- Dalla scheda di un Contatto o di un'Azienda si aggiunge una voce con motivo (cliente, partner, concorrente, altro) e note. Dalla scheda compare un banner con i motivi che impediscono di contattare, che sia la Lista di esclusione o un consenso.
- Gli utenti autenticati vedono le voci nel proprio perimetro; l'Admin vede anche le chiavi complete, importa da CSV e può rimuovere un opt-out. Ogni rimozione richiede un motivo e lascia la voce nello storico.
- Il pulsante **Esporta Excel** scarica un vero file `.xlsx` con le righe attualmente caricate, mantenendo chiavi e Partite IVA come testo.
- Dalla Lista di esclusione l'Admin può importare anche un CSV di sole email, una per riga: le email presenti nei Contatti vengono svuotate e registrate come escluse, così non sono riproposte dagli arricchimenti email; quelle senza corrispondenza restano nel riepilogo dell'import.
- Nella tab **Email escluse**, visibile solo agli Admin, è disponibile l'elenco globale paginato di tutte le email escluse manualmente, con ricerca rapida, Contatto, Azienda, data e utente che ha deciso l'esclusione. Da ogni riga l'Admin può rimuovere l'esclusione; l'email non viene ripristinata automaticamente nel Contatto.
- Le voci di opt-out non conservano l'email in chiaro, solo un hash con segreto (`ANTICRM_BLACKLIST_KEY`).
- La contattabilità si vede anche nelle liste di Contatti e Aziende, nella colonna «Contattabilità»: mostra `OK` oppure `NO` con il motivo. Non si filtra né si ordina su quella colonna.
- Nell'elenco, il **nome del record collegato** e la **chiave** di ogni voce sono link alla scheda del Contatto o dell'Azienda (restano testo se la voce non ha un record collegato o l'utente non lo può vedere).
- **Un'Azienda esclusa blocca i suoi Contatti**: bozze Outlook, email commerciali e assistente non partono verso un contatto di un'azienda esclusa, anche se la sua email non è elencata da sola. La scheda dell'**Azienda** mostra il banner dei suoi motivi e, se è esclusa solo qualche persona, un avviso «N contatti su M non contattabili» con nome, motivo e link a ciascuno.
- **Gli arricchimenti usano la stessa logica** per Contatti e Aziende: un'Azienda o un Contatto escluso esce come *saltato* («Azienda bloccata», «Contatto bloccato») e non viene cercato né arricchito.
- Bloccano anche gli arricchimenti (il Contatto esce come saltato), l'import (un'Azienda nella Lista di esclusione non viene importata), le email commerciali e il foglio SharePoint, dove il Contatto principale bloccato esce senza email e telefono.

#### Stato marketing

Campo calcolato **in sola lettura** che dice se un record può ricevere comunicazioni commerciali. Non ha un valore memorizzato: viene calcolato a ogni lettura dalle esclusioni e dai consensi attuali, quindi cambia subito quando cambia un consenso o un'esclusione. È visibile solo all'Admin, come gli altri campi di privacy. L'Admin può disporlo nel layout della scheda, dove compare come valore calcolato.

**Contatto.** Tre valori, valutati in quest'ordine:

| Valore | Quando |
|---|---|
| `escluso` | c'è un'esclusione attiva: business sul Contatto (per id o per email) o sulla sua Azienda (per id o Partita IVA), oppure un'esclusione GDPR attiva e non scaduta sul Contatto o sull'Azienda. |
| `senza consenso` | il Contatto non ha email, oppure per la sua email non c'è un consenso marketing valido. |
| `consenso valido` | tutti gli altri casi. |

Un consenso marketing è valido se l'ultima scelta registrata per quella email è concessa, non revocata, non anonimizzata e, quando il double opt-in è richiesto, verificata. Tra due scelte con lo stesso istante vale quella con id più alto.

**Azienda.** Due valori:

| Valore | Quando |
|---|---|
| `da non contattare` | l'Azienda ha un'esclusione business o GDPR attiva (per id o Partita IVA), oppure almeno un suo Contatto è `senza consenso` o `escluso`. |
| `contattabile` | tutti gli altri casi. |

Conseguenza da tenere presente: basta un solo Contatto senza email o senza consenso perché l'intera Azienda diventi `da non contattare`. È la regola attuale; se non corrisponde a ciò che serve, va rivista nella definizione del campo.

Campi correlati, con la stessa visibilità: `marketingConsenso` (sì/no), `marketingEsclusione` (sì/no), `marketingUltimaScelta` (`concesso`, `revocato`, `in attesa verifica`, `negato`) e `marketingUltimaSceltaIl` (data dell'ultima scelta). `marketingStatoCompleto` (`Stato Marketing Completo`) riassume la causa, includendo i Contatti coinvolti quando il blocco nasce dall'Azienda.

#### Report marketing privacy

All'avvio l'Admin trova in **Report** tre report personali già pronti:

- **Privacy · Marketing · Contatti senza consenso**: l'ultima scelta marketing non è un consenso positivo verificato;
- **Privacy · Marketing · Contatti esclusi**: esclusione business o GDPR attiva, con tipo, motivo, origine, data e scadenza;
- **Privacy · Marketing · Aziende da non contattare**: esclusione dell'azienda oppure almeno un contatto senza consenso o escluso.

I campi di dettaglio privacy sono disponibili solo all'Admin e si possono usare anche per anteprima ed export CSV/XLSX/PDF. Una proiezione GDPR che non è collegata a un record resta volutamente fuori dal report: conserva solo un HMAC e non è riconducibile a un Contatto o a un'Azienda.

Il percorso tecnico resta `/black-list` per compatibilità con i client esistenti; il nome mostrato nell'interfaccia è **Lista di esclusione** (inglese: **Suppression list**).

### Accesso e password

- Accesso con email e password; selezionare **Ricordami su questo dispositivo** per mantenere la sessione anche dopo aver chiuso il browser, con scadenza scorrevole di **14 giorni**. L'opzione è disattivata per default: senza, il cookie è di sessione e scade comunque dopo 8 ore di inattività. Dopo **5 tentativi falliti** l'account si blocca per 15 minuti (l'Admin vede "Bloccato fino alle …" in *Amministrazione › Utenti*).
- **Password dimenticata**: si inserisce l'email e arriva un link valido **un'ora**; la pagina di reimpostazione chiede la nuova password (almeno 12 caratteri). La risposta mostrata è identica che l'indirizzo esista o no, così non si scopre quali email sono registrate.
- Senza `RESEND_API_KEY` le email non partono: finiscono nel log dell'applicazione (utile in sviluppo).
- Il **primo amministratore** è creato all'avvio da `ADMIN_EMAIL`/`ADMIN_PASSWORD`, solo se non esiste già nessun Admin.
- **Cambio password personale**: *Impostazioni › Cambio password*, richiede la password attuale.
- Gli accessi riusciti, negati o bloccati, le richieste di reset e i cambi password vengono registrati con utente, data/ora e provenienza IP nel **Log di sistema**.

### Lingua

L'interfaccia parte in **Automatico**: usa la lingua del browser, con italiano e inglese disponibili. Ogni utente può fissare la propria scelta da *Setup › Impostazioni › Aspetto › Lingua*; la preferenza viene salvata nel profilo e vale su tutti i dispositivi. **Automatico** torna a seguire il browser.

L'Admin può modificare le etichette da *Setup › Amministrazione › Traduzioni*: cerca una chiave, seleziona la locale, salva l'override e usa **Ripristina predefinita** per rimuoverlo. Per aggiungere una lingua inserisci il suo codice (per esempio `fr`) e salva almeno una chiave; la locale apparirà poi nel selettore. Le rotte (`/companies`, `/contacts`, `/objects/...`), i nomi tecnici e i dati di Aziende/Contatti non vengono tradotti.

### Utenti

Solo per l'Admin (*Amministrazione › Utenti*).

- **Nuovo utente**: email, nome e ruolo (Amministratore o Utente). Riceve un'email con il link per impostare la password.
- **Modifica**: nome, ruolo, account attivo. Disattivare un utente invalida subito le sue sessioni aperte. Deve restare **almeno un amministratore attivo**: l'ultimo non si può declassare né disattivare.
- **Reinvia invito / Invia reset password**: rimanda l'email di impostazione password.
- Stati visibili in elenco: Attivo, Invito in attesa, Disattivato, Bloccato fino a…

### Log di sistema

Solo per l'Admin (*Amministrazione › Log di sistema*). Il registro raccoglie:

- eventi di sicurezza: accessi riusciti, negati o bloccati, richieste di reset password, reset e cambi password, logout e rifiuti per limite di frequenza;
- errori applicativi di livello `Error`/`Fatal` prodotti tramite `ILogger`/Serilog, comprese le eccezioni non gestite, gli errori di invio email, del worker e del pianificatore.

Gli eventi di autenticazione e password hanno codici cercabili come `auth.login.riuscito`, `auth.login.fallito`, `auth.login.bloccato`, `auth.password.reset-riuscito` e `auth.password.cambio-fallito`. Ogni riga include, quando disponibile, data/ora, categoria, messaggio, utente/email, indirizzo IP e catena di provenienza, metodo HTTP, percorso e trace ID.

L'elenco è ricercabile per testo, filtrabile per intervallo di data e ora e livello, ordinabile per data, livello, evento, utente o indirizzo IP. I dettagli tecnici sono chiusi per default. Il log non è un audit di ogni navigazione o di ogni risposta `4xx`: i warning e le informazioni normali restano nel log tecnico dell'applicazione. Password, token di reset, corpi delle richieste e contenuto delle email non vengono salvati.

### Home

La pagina iniziale (voce **Home** del menu a sinistra) riassume la situazione: Aziende, Contatti (con la quota che ha un'email), Email verificate, Proposte da rivedere (con le attività in corso). Sotto:

- **Aziende per qualifica**: cliccare una qualifica apre la lista Aziende già filtrata.
- **Attività**: modifiche degli ultimi 7 giorni, contatti agganciati a LinkedIn e — se ce ne sono — i contatti che non lavorano più in azienda, con link alla lista filtrata.
- **Ultimi import**, con novità/aggiornamenti e link al lotto.

### Dashboard

Le **Dashboard** mostrano dati **aggregati** — somme, medie, conteggi — in griglie e grafici. Sono diverse dai Report (che estraggono righe di dettaglio) e dalle Viste (che salvano una lista filtrata): qui si calcolano totali, eventualmente raggruppati. Si trovano nel menu a sinistra, nella sezione **Report** (dopo «Oggetti»), alla voce **Dashboard** (subito dopo «Report»). La **Home originale** che vedi in home è essa stessa una Dashboard, di sistema e in sola lettura: per personalizzarla si duplica (vedi «Cambiare la home page»).

#### Creare una dashboard

1. Apri **Dashboard** nel menu e premi **Nuova dashboard**.
2. Scrivi il **Nome**. Se vuoi che gli altri utenti la vedano (in sola lettura) attiva **Condivisa con gli altri utenti**.
3. Premi **Aggiungi componente**: si apre la finestra «Nuovo componente» (vedi sotto). Compilala e premi **Aggiungi**.
4. Per affiancare altri componenti: **Aggiungi alla riga 1** (fino a 3 per riga) oppure **Nuova riga** (fino a 12 righe).
5. Premi **Salva** in alto a destra. La dashboard si apre e la trovi nell'elenco di **Dashboard**.

Finché non premi **Salva** non cambia nulla; **Annulla** scarta le modifiche.

#### Il componente

Nella finestra del componente scegli, dall'alto in basso:

- **Titolo**: il nome mostrato sul componente (es. «Aziende per qualifica»).
- **Dati da aggregare**: Aziende, Contatti o uno dei tuoi oggetti custom.
- **Filtro** (facoltativo): premi **Filtra** e scegli campo, condizione e valore, come nelle liste. Più filtri si combinano in AND; sui campi Data e DataOra puoi usare anche i **date literal relativi** (`TODAY`, `LAST_MONTH`, `NEXT_N_DAYS:30` e gli altri periodi disponibili).
- **Raggruppa per** (facoltativo): **fino a 3 campi** (es. Qualifica, poi Provincia; **Aggiungi raggruppamento**, la **X** ne toglie uno). Ottieni una riga per ogni combinazione di valori, con una colonna per campo; senza raggruppamenti ottieni un solo risultato, come un totale. Nei grafici le combinazioni diventano etichette tipo «Contattato · TO».
- Il numero associato alla Qualifica è disponibile come dimensione **Ordine qualifica** (oppure **Ordine qualifica (azienda)** per i Contatti) e come campo numerico per le misure.
- **Misure**, da 1 a 3 (**Aggiungi misura**): per ciascuna una **Funzione** — Conteggio, Somma, Media, Minimo, Massimo — e il **Campo**. Somma, Media, Minimo e Massimo funzionano solo su campi numerici (es. Fatturato, Dipendenti); il Conteggio conta tutte le righe o i valori compilati di un campo.
- **Ordine dei risultati**: quando usi raggruppamenti o misure, sposta su o giù i campi raggruppati e le misure per scegliere l’ordine delle colonne nella visualizzazione e negli export. L’ordine si salva con il report.
- **Visualizzazione**: *Griglia* sempre; *Barre*, *Linee* o *Torta* con almeno un raggruppamento (la torta usa la prima misura, che deve essere Conteggio o Somma). *Barre stacked* richiede esattamente due raggruppamenti e misure di Conteggio o Somma: il primo crea le colonne, il secondo impila le serie.
- **Anteprima**: in fondo alla finestra, si aggiorna da sola mentre configuri. Se non compare, manca qualcosa (es. il campo di una misura).

**Esempi**
- *Quante aziende per qualifica*: Dati = Aziende, Raggruppa per = Qualifica, Misura = Conteggio, Visualizzazione = Barre o Torta.
- *Aziende per qualifica e provincia*: Raggruppa per = Qualifica + Provincia, Misura = Conteggio, Visualizzazione = Barre stacked. Ogni colonna rappresenta una qualifica e i segmenti mostrano le province.
- *Fatturato totale e medio*: Dati = Aziende, nessun raggruppamento, due misure: Somma di Fatturato e Media di Fatturato.
- *Dipendenti per provincia e qualifica, solo aziende contattate*: filtro su Qualifica, Raggruppa per = Provincia + Qualifica, Misura = Somma di Dipendenti, Visualizzazione = Griglia.

Con più misure ogni misura ha il **suo grafico**: valori di scala diversa (es. un conteggio e un fatturato in milioni) non condividono lo stesso asse. Il pulsante **Tabella** su ogni grafico mostra i valori esatti; **Grafico** torna al disegno. I grafici mostrano i primi 12 gruppi principali. Le barre stacked impilano le serie del secondo raggruppamento; per leggibilità mostrano le tre serie più grandi e raccolgono le altre in «Altri».

#### Modificare una dashboard

Apri la dashboard dall'elenco e premi **Modifica** (solo se è tua). In ogni componente trovi una riga di pulsanti:

- le **frecce** spostano il componente a sinistra, a destra, nella riga sopra o in quella sotto (una riga contiene al massimo 3 componenti; una freccia grigia significa che in quella direzione non si può);
- la **matita** riapre la finestra del componente;
- il **cestino** lo rimuove.

Puoi anche cambiare **Nome** e **Condivisa**. Premi **Salva** per confermare. Il cestino accanto a **Modifica** (fuori dalla modalità di modifica) elimina l'intera dashboard.

Le dashboard condivise da altri le vedi nell'elenco («Condivisa da altri») e le apri in sola lettura; non puoi modificarle né eliminarle.

#### La Home originale e la tua home

La home è la pagina che si apre all'accesso e con il logo. Per impostazione predefinita mostra la **Home originale**, una Dashboard **di sistema in sola lettura** (nell'elenco si chiama «Home» e ha il badge «Di sistema · sola lettura»; non si modifica né si elimina). Le sue sezioni — *Numeri chiave*, *Aziende per qualifica*, *Attività*, *Ultimi import* — sono **componenti predefiniti**.

**Personalizzare la home**: si duplica, si modifica la copia e la si sostituisce alla Home originale.

1. In home premi **Personalizza** (oppure, in **Dashboard**, **Duplica** sulla riga «Home»). Si crea una **copia privata** («Home (copia)») e si apre.
2. Premi **Modifica**: riordina o rimuovi i componenti, aggiungi nuovi componenti con i dati aggregati e, con **Oppure un componente predefinito**, riporta quelli della Home originale che avevi tolto. **Salva**.
3. Premi **Usa come home**. Da ora, alla tua home vedi la copia, con i pulsanti **Apri la dashboard** e **Ripristina la Home originale**.

Puoi usare come home anche una dashboard **condivisa da altri**, oppure **un solo componente**: nella dashboard premi la **puntina** in alto a destra del componente («Mostra solo questo componente in home»).

**Tornare alla Home originale**, in qualunque momento (anche se l'hai sostituita): **Ripristina la Home originale** nella home, oppure nell'elenco **Dashboard** il riquadro «In home: …» → **Ripristina la Home originale**, oppure apri la «Home» e premi **Usa come home**. La tua copia resta nell'elenco.

Qualunque dashboard (tua o condivisa) si può **duplicare**: la copia è tua e privata.

La scelta è **personale**: cambiare la tua home non cambia quella degli altri. Se la dashboard scelta viene eliminata, non è più condivisa o il componente non esiste più, la tua home torna da sola alla Home originale.

### Report

I **Report** estraggono righe di dettaglio (o raggruppate) da Aziende, Contatti e oggetti custom, e si salvano per riaprirli. Si trovano nel menu **Report**.

**Elenco** — mostra i report che puoi vedere: i tuoi e quelli condivisi da altri in sola lettura. Il **box di ricerca** filtra per nome; l'ordine è per **ultimo report aperto** (la cronologia è salvata nel browser, per utente) e poi per ultimo aggiornamento. Per ogni report: *Apri*, **Duplica report** (crea una copia **privata** tua, «<nome> (copia)», anche da un report condiviso o di altri), *Progetta* e, per l'Admin, l'esportazione della definizione; *Nuovo report* e l'importazione di una definizione sono in alto.

**Visualizzazione** — il riepilogo in alto dice origine, **numero di record**, colonne, filtri e relazioni. Sotto compare **Filtri applicati**: i filtri del report spiegati a parole («Fatturato è maggiore di «1000000»; Città è vuota»), così si capisce cosa include senza aprire il designer. La tabella è paginata e **si ordina cliccando le intestazioni** (primo clic crescente, secondo decrescente, terzo torna all'ordine salvato; vale anche nei report con raggruppamento o misure, dove si ordina per campo raggruppato o per misura). Nei report la **ragione sociale** apre l'Azienda, il **nome del contatto** e il **contatto principale** di un'azienda aprono la scheda del Contatto. Si esporta in CSV, XLSX o PDF (il PDF fino a 8 colonne e 300 righe).

**Progetta** — origine (Azienda, Contatto o un oggetto custom), relazioni fino a **tre oggetti** (una relazione 1:N ripete la riga per ogni record collegato), colonne scelte e riordinabili, filtri con operatore, ordinamento, e per i report aggregati **raggruppamenti, misure** (conteggio, somma, media, minimo, massimo, contatti totali dell'azienda) e **condizioni sulle misure** (per esempio «Conteggio > 1»). Per Aziende e Contatti è disponibile anche il numero associato alla Qualifica (**Ordine qualifica**, o **Ordine qualifica (azienda)** sui Contatti), come colonna, filtro e raggruppamento. Per i campi Data e DataOra puoi scegliere una data specifica oppure un **date literal relativo**.

Nell'**Ordinamento** puoi aggiungere più criteri, scegliere per ciascuno la direzione **Ascendente** o **Discendente** e stabilirne la priorità con le frecce. L'ordine e le direzioni vengono salvati con il report e applicati alla visualizzazione e agli export.

Nel riquadro **Colonne da mostrare**, seleziona i campi e usa le frecce **Sposta su** e **Sposta giù** per definire l'ordine: viene mantenuto nella visualizzazione e negli export. In **Raggruppa per**, cerca un campo per nome e seleziona fino a **quattro campi**; la ricerca filtra l'elenco senza rimuovere i raggruppamenti già selezionati.

Nei report aggregati, il riquadro **Ordine dei risultati** permette di riordinare insieme i campi di raggruppamento e le misure; anche questo ordine viene mantenuto nella visualizzazione e negli export.

#### Filtri relativi sulle date

Nei filtri delle liste, delle viste salvate, dei report e dei componenti dashboard puoi scegliere, al posto della data specifica, un periodo relativo alla data corrente in ora italiana (`Europe/Rome`). I campi che registrano un istante, come **Inserito il**, includono l'intero giorno locale anche quando il suo inizio cade nel giorno UTC precedente. Sono disponibili `TODAY`, `YESTERDAY`, `TOMORROW`, `LAST_WEEK` / `THIS_WEEK` / `NEXT_WEEK`, le stesse varianti per mese, trimestre e anno, oltre a `LAST_90_DAYS` e `NEXT_90_DAYS`.

Per intervalli personalizzati sono supportati `LAST_N_DAYS:n`, `NEXT_N_DAYS:n` e `N_DAYS_AGO:n`, con equivalenti per `WEEKS`, `MONTHS`, `QUARTERS` e `YEARS` (per esempio `LAST_N_DAYS:30` o `N_MONTHS_AGO:2`). I filtri con date ISO già salvati continuano a funzionare; i literal fiscali non sono disponibili perché l'applicazione non configura calendari fiscali.

**Converti in vista** — dalla visualizzazione, crea una **vista** dell'oggetto principale con le stesse colonne, filtri e ordinamento, e apre l'elenco con quella vista. Una vista conosce solo i campi del proprio oggetto: colonne, filtri e ordinamenti sui record collegati non vengono portati e la finestra elenca quelli esclusi; fa eccezione l'**Azienda di un report sui Contatti**, i cui campi passano come `azienda.<campo>`. I report con raggruppamenti o misure non si convertono (producono righe che non sono record).

### Ultime pagine visitate

Nell'intestazione, accanto al pulsante della barra laterale, compaiono le **due pagine visitate subito prima** di quella corrente (con l'icona dell'orologio): un clic ti riporta lì, con gli stessi filtri e la stessa vista. Il nome è quello della pagina (per esempio il nome del report o dell'azienda) oppure la voce di menu. La cronologia è salvata nel browser, per utente, e non è condivisa tra dispositivi; sotto i 1024 px di larghezza è nascosta.

### Liste Aziende e Contatti

Entrambe le liste (`/companies`, `/contacts`) hanno la stessa struttura:

- **Ricerca libera**: ogni parola è cercata come prefisso (non serve scriverla intera), senza distinguere accenti e maiuscole. Sui Contatti cerca anche l'azienda (ragione sociale, P.IVA, chiave CRM); sulle Aziende cerca anche nomi, email e ruoli dei Contatti. Sono compresi i campi custom di testo.
- **Lista Contatti**: la colonna **Azienda** mostra per default la ragione sociale e apre la scheda dell'Azienda; puoi aggiungere anche gli altri campi aziendali alle colonne e ai filtri.
- **Lista Aziende**: il gruppo «Contatti» espone i dati del **Contatto principale** (nome, ruolo, email) oltre a N. contatti e se c'è un contatto con email.
- **Filtri**: più filtri si combinano in AND. Per ogni campo valgono tipi e operatori adatti (contiene, uguale, maggiore/minore, fra due valori, in elenco, è vuoto…). Sui campi Data e DataOra puoi scegliere una data specifica o un **date literal relativo** come `TODAY`, `YESTERDAY`, `THIS_MONTH` o `LAST_N_DAYS:30`; l'operatore iniziale «uguale a» include solo il periodo scelto. I filtri si modificano cliccando il chip e, quando si esce dalla vista Recenti, cercano in tutti i record. Nella lista **Contatti** si filtrano anche i campi dell'**azienda collegata** (gruppo «Azienda», etichette che finiscono in «(azienda)»), comprese le sue chiavi esterne e i campi custom.
- **Ordinamento**: clic sull'intestazione di colonna (crescente → decrescente → nessuno).
- **Colonne**: *Colonne* sceglie quali mostrare e in quale ordine. La scelta viene ricordata nel browser per utente, lista e Vista, sopravvive al cambio pagina e al ricaricamento; quando salvi una Vista, colonne e ordine entrano anche nella definizione condivisibile e nell'esportazione. I campi nuovi predefiniti vengono aggiunti automaticamente, mentre quelli rimossi dal catalogo vengono ignorati.
- **Paginazione**: 25/50/100/200 righe per pagina.
- **Selezione**: spunta le righe, "seleziona tutte le righe della pagina" oppure **Seleziona tutti i N risultati** (l'intera query, non solo la pagina). Con una selezione attiva compaiono le azioni di massa: *Cambia qualifica* (solo Aziende) e *Arricchisci*. Nella tab **Contatti** della scheda Azienda è disponibile anche *Elimina selezionati*: richiede conferma, aggiorna l'elenco e conserva lo storico della cancellazione.
- **Nuova azienda / Nuovo contatto**: dalla lista Contatti, *Nuovo contatto* permette di cercare e selezionare l'Azienda associata; dalla scheda Azienda il contesto è già selezionato. Il form a sezioni include i campi custom e i valori predefiniti. Il primo contatto di un'Azienda diventa principale.
- **Esporta**: CSV o XLSX con **tutte** le righe della query corrente (non solo la pagina) e solo le colonne visibili.

### Viste salvate

*Salva vista…* memorizza ricerca, filtri, ordinamento e colonne.

- Le viste sono **personali**; si possono **condividere** in sola lettura con gli altri utenti.
- Il selettore in alto ha *Tutti i record*, *Le mie viste* e *Condivise da altri*; un pallino indica che la vista aperta è stata modificata.
- *Salva vista* aggiorna la vista corrente; *Rinomina o condividi…* vale solo per le proprie.
- **Eliminare una vista**: dal menù delle viste ogni propria vista ha l'azione **Elimina** (icona del cestino a fine riga), anche se non è quella aperta; l'eliminazione chiede conferma, non tocca i dati e, se stavi usando quella vista, si torna a *Tutti i record*.
- Una vista si può creare anche **da un report** (*Converti in vista*, vedi [Report](#report)) o proporre all'[assistente](#assistente-ai).
- Le viste si usano anche per la **pianificazione delle attività** (vedi [Amministrazione › Arricchimenti](#amministrazione--arricchimenti)).

Le liste registrano le **visualizzazioni recenti**. Il selettore propone i record aperti di recente e quelli
modificati di recente; le viste di sistema si possono usare come punto di partenza senza creare una vista personale.
La registrazione riguarda solo la navigazione dell'utente e non modifica lo storico del record.

### Esportazione

Dal menu **Esporta** di una lista: CSV o XLSX. Vengono esportate tutte le righe della query (ricerca + filtri attuali) e solo le colonne visibili, nell'ordine mostrato.

### Scheda di un record

Azienda e Contatto hanno la stessa impostazione: intestazione con chiave CRM, dati principali e azioni; poi il pannello **Arricchimenti in corso** (una riga di chip con i job appena lanciati, fino a 30 minuti dopo la fine, con dettaglio a comparsa) e il riquadro **Proposte da rivedere** con Applica/Rifiuta. La **bottoniera** delle azioni (Arricchisci, ricerche su Google e LinkedIn, sito, condividi, lista di esclusione, elimina) sta sempre **in alto a destra**, sulla stessa riga del titolo, e occupa poco spazio; sotto i 768 px di larghezza va sotto il titolo. Lo stesso vale per la scheda di un record di un oggetto personalizzato.

I tab dei **dati correlati** (per esempio Attività, Opportunità) mostrano una tabella con ricerca e il pulsante **Colonne**: si scelgono e si riordinano le colonne, e la scelta si ricorda nel browser, per utente e per tipo di record. Nel tab **Attività** di Aziende e Contatti ogni riga ha un cestino che **cancella l'attività subito, senza conferma**. Nella scheda di un'attività email il **corpo HTML** si vede formattato come nella modalità Visuale dell'editor dei template, in sola lettura. Dove compaiono le informazioni correlate (tab dedicato o lista nella scheda principale) lo decide l'Admin nel layout dell'oggetto (*Object Manager › Layout*). Le notifiche in alto si chiudono con un clic.

**Azienda** — qualifica cambiabile al volo dal menù in alto (ogni cambio va nello storico), pulsante per aprire il sito, **Cerca su Google** (apre una ricerca col nome dell'Azienda in una nuova scheda), *Arricchisci* per il singolo record, il campo **Tipo azienda** (che sceglie il template email), eliminazione (solo Admin: elimina anche i suoi Contatti e tutti i dati collegati, vedi sotto; l'eliminazione resta nello storico). Schede:

- *Dati*: campi core, campi custom e chiavi esterne; *Riepilogo* elenca tutti i campi della sezione, con «—» quando non sono valorizzati. In modifica il form ha **Salva e Annulla anche in cima**, perché è lungo. Sotto, il riquadro *Record* a tutta larghezza: chiave CRM e campi di audit (inserito/aggiornato, da chi e quando).
- *Contatti*: elenco dei Contatti con ruolo, email, telefono, esiti delle verifiche, badge *Principale* e *Non più in azienda*; da qui si aggiunge un Contatto, si rende principale un altro oppure si elimina un contatto singolo o una selezione di contatti. Ogni cancellazione richiede conferma e rispetta i permessi e i vincoli sulle relazioni. La tabella mostra **tutte le righe della pagina** (fino a 50, regolabili), senza scorrimento interno; l'avviso «N contatti su M non contattabili» è in cima alla scheda.
- *Storico*.

**Contatto** — dal pulsante *Modifica* nella sezione Dati si possono aggiornare i campi e le relazioni; il salvataggio verifica la versione del record. Sono mostrati dati anagrafici, contatto (email, telefono, LinkedIn), impiego (ruolo, stato dell'impiego, azienda dichiarata, date di verifica), esperienze LinkedIn importate, Azienda di appartenenza e storico. La **penna** crea una bozza Outlook; se l'Admin ha abilitato l'invio diretto, accanto c'è l'**aereo di carta** (*Invia email da Outlook*), che la invia subito dopo una conferma (vedi *Email in Outlook: bozze e invio diretto*). Accanto all'email, il pulsante icon-only **Escludi email** la toglie dal campo attivo e la conserva sotto in un elenco separato: gli arricchimenti email non ripropongono gli indirizzi esclusi. Per contarli in un Report o in una Vista dei Contatti ci sono le colonne **N. email escluse** ed **Email escluse** (gruppo Verifiche), visibili a chi può leggere l'Email. La **Qualifica azienda** compare fra i campi della scheda, come colonna predefinita della lista e come campo del Contatto nei Report, senza bisogno della relazione Azienda. Nell'**aggiornamento massivo** dell'elenco Contatti si può assegnare: il valore va sulla Qualifica dell'Azienda di ogni contatto selezionato.

I **campi relazione** mostrano nella scheda il record collegato e l'elenco inverso. Gli elenchi inversi sono paginati;
da una scheda si possono aggiungere, modificare o scollegare i collegamenti consentiti dal tipo di relazione.

**Eliminazione a cascata**: cancellando un'Azienda o un Contatto spariscono anche i dati collegati — Contatti dell'Azienda, chiavi esterne, esperienze e snapshot LinkedIn, eventi del Feed, elementi di job, Proposte, condivisioni del record, righe di import e di aggiornamento massivo; le Relazioni vengono scollegate (e l'eliminazione è bloccata se qualcun altro punta al record). **Restano** lo Storico modifiche (con la riga di eliminazione) e la Black list / Esclusioni GDPR, perché un'opposizione non deve perdersi.

**Storico**: una riga per ogni campo cambiato (vecchio → nuovo), con data, utente, operazione (Inserito/Modificato/Eliminato/Evento) e **Origine**: `Utente`, `Import #N`, `Job #N` (arricchimento) o `Sistema`. Filtrabile per campo e per utente, 100 righe per pagina. Le righe di tipo *Evento* raccontano gli esiti degli arricchimenti (comprese anomalie e avvisi) e sono evidenziate in giallo/rosso.

### Email in Outlook: bozze e invio diretto

Crea **bozze** nella cartella Bozze di Outlook dell'utente (Microsoft Graph): l'utente rivede e invia da Outlook. Se l'Admin lo abilita, le stesse email si possono anche **inviare direttamente**, sempre dopo una conferma.

**Configurazione (Admin)** — *Setup › Outlook / Office 365*: Tenant ID, Client ID, segreto client (cifrato, separato da quello di SharePoint) e interruttore; un secondo interruttore, *Consenti l'invio diretto delle email*, abilita l'invio (vedi *Invio diretto* qui sotto). L'app Entra ID deve avere i permessi delegati `Mail.ReadWrite`, `User.Read` e `offline_access`, più `Mail.Send` se si abilita l'invio diretto; l'URI di reindirizzamento da registrare è mostrato nella pagina (`/api/integrazioni/email/callback`).

**Collegamento (ogni utente)** — *Impostazioni utente › Office 365*: «Accedi con Microsoft». Se il tenant richiede l'approvazione dell'amministratore, la pagina lo spiega («Consenso non concesso o in attesa di approvazione») e mostra l'errore grezzo di Microsoft. Qui si modifica anche la **firma**: editor *Visuale* o *HTML*, fino a 10.000 caratteri, aggiunta in fondo a ogni bozza, subito sotto il corpo (senza separatore).

**Bozza singola** — dalla scheda Contatto, la **penna** accanto all'email. Non è mai disabilitata: se la bozza non è disponibile (integrazione spenta, account non collegato, segreto illeggibile, contatto non contattabile) il dialog elenca i **motivi con il dettaglio tecnico**. Il dialog ha il template, l'oggetto, il **Corpo con editor visuale** a sinistra e l'**anteprima con la firma** a destra (50% ciascuno se lo spazio lo consente) e i pulsanti sempre visibili. Quando Graph conferma la bozza si apre in Outlook, la finestra si chiude e l'**Azienda passa da «Da valutare» a «Creata la bozza email»**, solo se è ancora «Da valutare»; con qualsiasi altra qualifica non cambia nulla. La barriera della lista di esclusione si applica alla creazione. Sotto il titolo il dialog mostra il **Tipo azienda** del contatto (quello che sceglie il template). La **firma** si accoda direttamente sotto il corpo, a capo semplice, senza trattino separatore.

Prima di creare una bozza o inviare, AntiCRM verifica il formato sintattico dell'indirizzo. Se quello salvato sul Contatto è malformato, lo rimuove dal campo Email, lo registra tra gli indirizzi esclusi e accoda **Indovina email** (senza duplicare un job già attivo); l'operazione Outlook viene rifiutata e non parte. La verifica controlla la struttura e i limiti di lunghezza, non l'esistenza della casella.

**Bozze massive** — nell'elenco Aziende, seleziona le righe e usa la **busta** (*Crea bozze Outlook*). Il dialog mostra una tabella **per Tipo azienda**: numero di aziende, template che verrà usato (modificabile) e un'icona di **warning** se manca il template specifico del tipo (viene proposto il generico predefinito, o il primo disponibile). Le aziende senza tipo formano la riga «Non classificato». Il riepilogo indica quante aziende non hanno un contatto con email (saltate) e quante non sono in «Da valutare» (bozza creata, qualifica invariata). Alla conferma parte un **job in background**: una bozza per azienda, al **contatto principale** (o al primo altro contatto con email), una alla volta (circa 3 secondi ciascuna), senza altra interazione; si segue da *Attività*. Non è disponibile dal menu *Arricchisci* né dalla scheda Azienda.

**Registro delle email** — ogni bozza creata (singola o massiva, dalla scheda, dall'assistente o dal job), ogni email inviata direttamente da Outlook e ogni email commerciale partita dal CRM viene registrata come **Attività** di tipo *Email*, **collegata al Contatto e all'Azienda** destinatari (anche se la richiesta indica solo l'indirizzo). Lo *Stato* dice com'è andata: *Bozza in Outlook*, *Inviata* (email partita dal CRM o inviata direttamente da Outlook), *Errore* o *Mancata consegna*, con oggetto, corpo e, per le bozze, il link a Outlook. Dopo un invio diretto parte il job *Controlla consegna Outlook*: controlla Posta in arrivo e tutte le cartelle chiamate *Errori* del mittente per i rapporti di mancata consegna e, se li trova, aggiorna le Attività e marca come letto il rapporto riconosciuto. Gli altri messaggi non vengono modificati. Gli invii singoli hanno un job dedicato; un invio massivo crea un solo job con un elemento per ciascun destinatario, che inizia a controllare dopo la conclusione dell'invio. Un Admin può anche pianificare *Controlla consegna Outlook* su una vista salvata di Attività: ogni esecuzione considera le email *Inviata* partite da Outlook, collegate a un Contatto e non ancora controllate, usando la casella Outlook del proprietario dell'Attività. Al termine il campo *Consegna controllata* evita di ripetere il controllo nelle esecuzioni successive. Un'email a un indirizzo che non è un Contatto non si registra né viene monitorata; una richiesta bloccata dalla lista di esclusione non lascia attività perché non è stata creata alcuna email.

Quando una bozza viene inviata manualmente da Outlook, AntiCRM non lo rileva da solo. Dalla lista **Attività** puoi filtrare per *Tipo = Email* e *Inserito il ≥ TODAY*, selezionare tutti i risultati e avviare *Controlla email della vista*; la stessa azione è disponibile sulla selezione corrente. Sono controllabili le email collegate a un Contatto nello stato *Inviata* o *Mancata consegna*; per le bozze in Outlook serve confermare che siano già state inviate. Il job cerca nella Posta in arrivo e nelle cartelle *Errori* i rapporti che corrispondono a destinatario e oggetto, senza esaminare le altre email della casella. Se trova un rapporto, aggiorna l'attività e riporta l'azienda a *Da valutare* quando era ancora *Contattato via email*. Le caselle riconosciute come inesistenti vengono escluse automaticamente; per gli altri errori resta disponibile una proposta per escludere l'indirizzo. Le attività già segnate *Mancata consegna* possono così essere ricontrollate dalla selezione senza reinviare l'email.

Se il rapporto segnala che la casella non esiste, AntiCRM esclude l'indirizzo dal Contatto, riporta l'azienda da *Contattato via email* a *Da valutare* e avvia *Indovina email*. Gli altri errori di consegna producono una proposta da revisionare: applicandola confermi la mancata consegna, con gli stessi effetti; rifiutandola l'indirizzo resta.

**Bozze dell'assistente** — il modello non conosce il destinatario: nel testo usa i segnaposto `{{nome}}`, `{{cognome}}`, `{{azienda}}`, che AntiCRM compila con il contatto che ha quell'indirizzo prima di chiedere conferma (il riepilogo mostra nome, cognome e azienda veri). Se il saluto cita un nome diverso da quello del destinatario, o compare un segnaposto inesistente, la proposta viene **rifiutata** e non si prepara nessuna bozza.

**Invio diretto** — con *Consenti l'invio diretto delle email* attivo in *Setup › Outlook / Office 365* (serve il permesso delegato `Mail.Send` nell'app Entra), la scheda Contatto mostra accanto alla penna un secondo pulsante, l'**aereo di carta** (*Invia email da Outlook*): apre lo stesso dialog (template, oggetto, corpo, anteprima) intitolato «Invia email da Outlook», con il pulsante **Invia email** al posto di *Crea bozza Outlook*. Il dialog massivo sulle Aziende ha **Invia email** accanto a *Crea bozze*. Entrambi chiedono conferma. Il percorso è quello delle bozze (template, firma, lista di esclusione, attività), ma il messaggio parte subito dalla casella dell'utente e resta in *Posta inviata*; l'attività è *Inviata* e, dopo l'invio confermato da Outlook, la qualifica dell'Azienda diventa sempre «Contattato via email». Chi ha collegato l'account prima dell'abilitazione deve ricollegarlo: finché non lo fa l'invio chiede di ricollegare, le bozze continuano a funzionare. L'assistente AI prepara solo bozze.

**Se l'invio diretto non compare**:

- *Non vedo l'interruttore in Setup*: compare solo con **«Attiva le bozze email Outlook»** acceso, sotto l'URI di reindirizzamento. Dopo averlo attivato premi **Salva**.
- *Sul Contatto c'è solo la penna*: l'aereo di carta compare accanto alla penna solo con l'invio diretto attivo e salvato. Ricarica la pagina, perché lo stato di Outlook si legge una volta e resta in memoria fino al ricaricamento.
- *Invia email è grigio*: l'oggetto è vuoto, il contatto è nella lista di esclusione, oppure l'account Microsoft non è collegato o non è utilizzabile (il dialog elenca i motivi).
- *L'invio chiede di ricollegare l'account*: rifai «Accedi con Microsoft» in *Impostazioni utente › Office 365* per concedere `Mail.Send`; se Microsoft rifiuta, manca il permesso nell'app Entra o il consenso dell'amministratore.

**Diagnostica** — ogni evento dell'integrazione è nel **Log di sistema** (categoria `Office365`): configurazione salvata o rifiutata, avvio e callback dell'accesso (con codice Entra e request-id), bozza creata o fallita (con codice Graph e request-id), invio riuscito o fallito (`office365.invio.*`), job creato, bozza o email creata/saltata/fallita per azienda. Cerca «office365» in *Setup › Log di sistema*.

### Template email personali e Tipo azienda

*Impostazioni utente › Template email*. Ogni utente ha i **propri** template (nome, oggetto, corpo HTML, tipo azienda opzionale, predefinito, attivo); gli altri non li vedono. Segnaposto: `{{nome}}`, `{{cognome}}`, `{{azienda}}`, `{{email}}` (e `{{contact.firstName}}`, `{{contact.lastName}}`, `{{company.name}}`); i valori sono sempre HTML-escaped. Nella bozza Outlook nome e cognome del contatto escono con l'iniziale maiuscola («MARIO rossi» → «Mario Rossi»).

- **HTML 1:1**: il corpo è salvato e usato **così com'è**, senza contenitori o attributi aggiunti (anche documenti completi con `<head>` e `<style>`). Il server toglie solo il markup attivo (script, iframe, gestori `on*`, `javascript:`). L'editor *Visuale* modifica solo il contenuto del `<body>`; per markup delicato (tabelle, condizionali Outlook) usa la modalità *HTML*, perché il browser può riscrivere il markup quando si edita in visuale.
- **Quale template si usa**: tra i template attivi, prima quello del **Tipo azienda** (il predefinito, poi il più recente), poi il **generico predefinito**. Lo stesso criterio vale per la bozza singola e per l'elenco delle bozze massive.
- **Anteprima con firma**: l'anteprima dell'editor accoda la tua firma sotto il corpo, come nella bozza Outlook, e lo dichiara nel titolo («con firma»); la firma non viene salvata nel template.
- **Duplica**: ogni scheda di template ha il pulsante *Duplica*, che crea «<nome> (copia)» con lo stesso oggetto, corpo, tipo azienda e stato attivo; la copia **non è mai predefinita**, così non cambia il template usato finché non lo decidi tu.
- **Tipo azienda** (`Azienda.TipoAzienda`: System Integrator, Software House, Consulenza, Agenzia, Rivenditore, Cliente, Altro): vuoto per le aziende non classificate. Si imposta a mano, da import, oppure con l'arricchimento **Classifica tipo azienda** (vedi *Arricchimenti*).

### Import

*Amministrazione › Import* (riservato all'Admin: la voce di menu e le API di import sono chiuse agli altri utenti). Il wizard ha cinque passi e **non salva nulla finché non confermi l'anteprima**.

1. **File**: `.xlsx`, `.xlsm`, `.csv`, `.txt` (limite `ANTICRM_IMPORT_MAX_MB`, 25 MB di default). Se il file ha più fogli si sceglie quello da usare; le formule sono lette con il valore calcolato.
2. **Colonne**: a ogni colonna del file si associa un campo del CRM (o più di uno); accanto al nome c'è la lettera del foglio Excel, per ritrovarla nel file di partenza. Le associazioni sono proposte in base al nome della colonna e vanno controllate. *Sostituisci valori…* applica trasformazioni a una colonna (es. `NO` → `Non contattabile`, oppure "gli altri valori diventano vuoti"; il confronto ignora maiuscole e spazi). *Salva come modello* memorizza mapping e trasformazioni, riutilizzabili con *Applica un modello salvato* su file dello stesso formato. Una colonna fatta di formule può diventare un **campo calcolato**: la formula si traduce sui campi associati e resta modificabile a mano — *Campi utilizzabili* elenca i campi citabili con `[chiave]` (i clic li scrivono nel punto del cursore) e *Verifica* mostra il valore su un record reale. Finché una bozza non ha formula, «Continua» resta disattivo e l'avviso indica cosa completare o rimuovere.
3. **Opzioni**:
   - **Chiave di corrispondenza**: il campo con cui si riconosce un'Azienda già presente — Partita IVA, Chiave CRM o una chiave esterna (es. scheda reportaziende.it). Si può scegliere solo fra quelle presenti nel mapping; senza una chiave mappata l'import non parte.
   - **Modalità**: *Solo inserimento* (crea i nuovi, salta chi esiste), *Solo aggiornamento* (aggiorna chi esiste, salta gli altri), *Upsert* (aggiorna se c'è corrispondenza, altrimenti crea).
   - Per ogni colonna mappata, **Valore presente** decide se *sovrascrivere* sempre il valore già presente nel CRM (impostazione predefinita) oppure *lasciarlo invariato* e compilare solo i campi vuoti.
   - Per ogni colonna mappata, **Celle vuote** decide se seguire l'opzione generale, lasciare invariato il valore o svuotarlo. Questa scelta è indipendente dalla sovrascrittura dei valori non vuoti.
   - **Le celle vuote svuotano il valore esistente**: se non spunti, una cella vuota lascia il dato com'era.
   - **Crea le qualifiche che non esistono** (solo Admin): altrimenti una qualifica non presente in elenco è un errore della riga.
   - *Vai all'anteprima*: analizza il file e mostra un'**anteprima** senza toccare i dati. Le azioni sono in cima e in fondo alla scheda, perché la tabella del mapping può essere lunga.
4. **Anteprima del risultato**: conteggi per esito (righe, nuove, aggiornate, invariate, saltate, errori e conflitti, con avvisi), elenco delle righe con le differenze campo per campo, filtro per esito e *Scarica report CSV*. Da qui *Applica N modifiche* oppure *Annulla import* (che vale solo per l'anteprima: dopo l'applicazione non c'è un "annulla").
5. **Fatto**: riepilogo, scorciatoia per lanciare subito gli arricchimenti sui record importati e link al dettaglio del lotto.

Regole di abbinamento che vale la pena conoscere:

- Una riga **senza chiave** può creare una nuova Azienda, ma se esiste già un'Azienda con la stessa ragione sociale diventa un **conflitto** (per non creare doppioni).
- Il Contatto della riga si cerca **dentro l'Azienda trovata**, nell'ordine: chiave CRM del Contatto, email, nome e cognome normalizzati. Il Contatto nuovo di un'Azienda senza altri contatti diventa *Principale*; senza nome ma con email, prende l'email come nome (es. `info@…`).
- Un problema del Contatto **non blocca l'Azienda**: diventa un avviso e la riga viene importata.
- Bloccano la riga solo i campi essenziali: ragione sociale, partita IVA, qualifica; per gli altri campi un valore non valido viene segnalato come **avviso** e il valore resta quello che c'era.
- Avvisi tipici: cifra di controllo della P.IVA non valida, chiave esterna già usata da un'altra Azienda (resta a chi l'ha già), campi non essenziali non applicati.

Sotto il wizard, due riquadri aggiornano lo stato commerciale partendo da un CSV di email esportato dallo strumento di invio. Si carica il file, si sceglie la colonna con le email (proposta in automatico quando possibile) e si importa; il riepilogo dice quante email sono state lette, quanti Contatti trovati e quali email non corrispondono a nessuno.

- **Errori di invio email** (rimbalzi): l'email del Contatto viene **esclusa** e non sarà più riproposta dagli arricchimenti, l'Azienda torna a *Da valutare* (tranne se è *Non contattabile*) e si accoda un job **Indovina email** per cercare un indirizzo alternativo.
- **Invii email**: l'Azienda del Contatto passa a *Contattato via email* se era *Da valutare* o *Creata la bozza email*; le altre qualifiche non cambiano. Le email inviate direttamente da Outlook aggiornano la qualifica da sole, senza bisogno di importarle.

In fondo alla pagina **Import recenti** elenca i lotti (fino a 200) con file, chiave e modalità, esito e utente; il dettaglio del lotto mostra le stesse righe dell'anteprima, anche dopo l'applicazione.

#### Import delle cache di arricchimento

`tools/import_enrichment.py` legge le cartelle `cache*` del progetto
`lead-list-enrichment`, aggrega le versioni della stessa
Partita IVA e usa l'API autenticata di AntiCrm. Non scrive mai direttamente il
file SQLite: mantiene validazioni, permessi, chiavi esterne e storico. Per
sicurezza il comando predefinito è una preview e crea un Excel con i fogli
`Differenze`, `Aziende`, `Contatti`, `Conflitti fonte` ed `Errori`:

```bash
python3 -m pip install requests openpyxl
python3 tools/import_enrichment.py \
  --source-dir /path/to/lead-list-enrichment \
  --report /tmp/anticrm-enrichment.xlsx
```

Impostare `ANTICRM_URL`, `ANTICRM_EMAIL` e `ANTICRM_PASSWORD` (sono accettati
anche `ADMIN_EMAIL` e `ADMIN_PASSWORD`), oppure usare il prompt per la
password. Solo dopo aver controllato il foglio si può aggiungere `--apply`.
L'import aggiunge esclusivamente i campi vuoti; i valori già presenti vengono
riportati nell'Excel ma non sovrascritti. `--existing-only` limita il piano alle
Aziende già presenti e ignora le nuove; `--new-only` fa l'opposto e considera
solo le Aziende senza corrispondenza per Partita IVA. I due flag sono alternativi.
Per una prova limitata sono disponibili `--piva`, `--max-companies`,
`--max-contacts`, `--contact-offset` e `--target-only`.

### Qualifiche, campi custom, campi calcolati e chiavi esterne

Tutte in *Amministrazione*, riservate all'Admin.

- **Qualifiche**: gli stati commerciali dell'Azienda (nome, colore, ordine, attiva). Una qualifica in uso si **disattiva**, non si elimina; non compare più nelle tendine ma resta sui record che la usano.
- **Object Manager**: in *Setup › Amministrazione › Object Manager* si vedono tutti gli oggetti, standard (Azienda, Contatto) e custom, con i loro campi, relazioni, campi calcolati, regole di validazione e azioni. Nel tab *Layout* si configurano anche le informazioni correlate: per ogni gruppo si sceglie il tab dedicato oppure la lista nella scheda principale. Si creano oggetti e campi custom, si cambiano etichette e visibilità dei campi standard, e si eliminano oggetti e campi con anteprima dell'impatto; un oggetto usato da report o dashboard non si elimina finché non lo sono più.
- **Validazione delle azioni**: i campi obbligatori e le regole associate al tipo di record vengono controllati dal server prima della creazione o dell'applicazione di un'azione; l'interfaccia mostra l'errore sul campo interessato.
- **Query rapide**: editor SQL in sola lettura sul database, per una `SELECT` alla volta, con schema delle tabelle e risultati; per le analisi che i report non coprono.
- **Danger Zone**: backup, ripristino, export reimportabile e azzeramento del database. **Export dati**: scarica un `.xlsx` nel formato del wizard di import (`Tutte le aziende`), con una riga per Azienda e i dati del Contatto principale. **Backup**: copia consistente del file SQLite, salvata in `data/backup` e scaricabile (un backup è un file solo). **Ripristino**: si sceglie uno dei `.db` presenti in `data` o `data/backup` — l'elenco dice se è un database di AntiCRM, l'ultima migrazione e quante aziende contiene — e il database in uso viene sostituito, dopo aver salvato un `pre-ripristino`. **Azzeramento**: cancella aziende, contatti, lead, opportunità, record degli oggetti custom e loro collegamenti, eventi del feed, snapshot degli impieghi, aggiornamenti massivi, storico, proposte, attività e import, lasciando utenti, qualifiche, campi, definizioni degli oggetti custom, viste, report, dashboard, pianificazioni, impostazioni e prove GDPR (consensi, esclusioni, richieste). Le operazioni distruttive richiedono una conferma scritta e ripristino/azzeramento sono bloccati se ci sono attività in corso.
- **Chiavi esterne**: categorie di identificativi di altri sistemi (es. `reportaziende_url`, `dominio_sito`), con una **normalizzazione** — Testo (minuscolo, senza spazi ai lati), URL (senza `https://`, `www.` e slash finale), Dominio (solo host). Il codice non si cambia dopo la creazione. Una chiave dello stesso tipo può essere usata da una sola Azienda.

### Arricchimenti

Sono le operazioni automatiche su Contatti e Aziende. Girano **in background**, non bloccano la navigazione e se ne possono lanciare più di uno insieme.

> **Un aiuto, non una garanzia di precisione.** Gli arricchimenti raccolgono e confrontano informazioni da fonti esterne, ma non hanno la pretesa di restituire dati sempre precisi o completi. Molte aziende curano poco la propria presenza online o non la aggiornano per pigrizia o incuria; per questo anche la ricerca può produrre risultati imprecisi. Controlla sempre le fonti e le evidenze prima di applicare una proposta o usare il dato.

**Come si lanciano**

- Dalla **scheda** di un record: *Arricchisci* (operazione singola o "Tutti gli arricchimenti disponibili").
- Dalla **lista**: seleziona i record e usa *Arricchisci*; la selezione può essere l'intera query ("Seleziona tutti i N risultati", fino a 20.000 record per comando).
- Sui record appena importati, dall'ultimo passo del wizard.
- Automaticamente, dalle **attività pianificate**.
- Automaticamente **a ogni salvataggio**: un'Azienda creata o modificata che resta senza Tipo azienda accoda «Classifica tipo azienda» (un job di sistema, senza duplicare gli elementi già in coda); un Contatto che diventa principale senza email accoda «Indovina email». Entrambi si disattivano da *Amministrazione › Arricchimenti*.

**Cosa fa ciascun arricchimento**

| Arricchimento | Entità | Prerequisiti | Cosa produce |
|---|---|---|---|
| **Cerca su LinkedIn** | Contatto | cookie LinkedIn | Propone l'**aggancio** al profilo trovato per nome + azienda (fra i dipendenti attuali se la pagina aziendale è nota). Se il record ha già un URL LinkedIn, lo conferma senza cercare. |
| **Importa da LinkedIn** | Contatto | aggancio LinkedIn | Aggiorna headline, località e id profilo; propone **esperienze** e **ruolo** (dall'esperienza attuale o dall'headline). |
| **Verifica impiego** | Contatto | aggancio LinkedIn | Scrive esito (Confermato, Cambiato, Incerto), azienda dichiarata e data. Se il contatto risulta altrove, avvisa e propone di disattivarlo. |
| **Indovina email** | Contatto | nome e cognome + dominio aziendale | Prova le varianti nome.cognome sul dominio (chiave `dominio_sito` o host del sito) e propone quella accettata dal server di posta. Salta le email che l'utente ha escluso a mano («Escludi email dalle proposte future»): la migliore è la prima non esclusa. |
| **Verifica email** | Contatto | email presente | Sonda SMTP fino a `RCPT TO` (non invia nulla) e scrive esito, confidenza e data. Se l'indirizzo è rifiutato, prova le varianti e propone quella accettata. |
| **Trova e verifica sito aziendale** | Azienda | Ragione sociale (la Partita IVA conferma con confidenza 100) | Se il sito manca, lo cerca prima **costruendo i domini dal nome** (indovini: `nome.it`, `nome.com`, con e senza trattini, con la sigla) e poi sul web con Ragione sociale e città, senza usare la P.IVA nella ricerca. I domini trovati si verificano solo se **pertinenti** al nome: i portali camerali e i contenuti di ripiego dei motori (quando una query non ha risultati veri) vengono annotati come *scartati* senza scaricarli. Controlla la P.IVA sulla homepage e sulle pagine informative; se non è pubblicata, la seconda prova è **nome nel testo + città** sulla pagina. Se la pagina aziendale LinkedIn è già presente oppure viene trovata tra i risultati, legge anche il sito dichiarato nel tab *About*. Con la P.IVA esatta propone il sito con confidenza 100; se LinkedIn indica il dominio o la P.IVA ha un **refuso di una cifra**, la proposta vale 80; con la sola seconda prova (nome e città) vale 70; se nome e città coincidono ma il sito pubblica **un'altra P.IVA** (riorganizzazione, capogruppo) vale 60, e se solo il **dominio coincide con il nome**, il nome è nel titolo e la pagina è in italiano vale 50: queste proposte si rivedono sempre a mano. I domini parcheggiati o in vendita e quelli indovinati che non esistono nel DNS non si leggono. Funziona anche **senza P.IVA**: se nome e città (o telefono) compaiono sul sito propone con confidenza al massimo 70, sempre da rivedere. I candidati includono anche la chiave «dominio_sito» e il dominio delle email dei Contatti. Scrive lo stato in `Stato verifica sito`. |
| **Trova pagina LinkedIn** | Azienda | cookie LinkedIn | Trova la pagina aziendale (link sul sito → ricerca web X-ray per ragione sociale e dominio → slug ricavati dal nome → ricerca interna LinkedIn) e propone l'URL nel campo **Pagina LinkedIn aziendale**. Se l'URL di un annuncio contiene un ID aziendale esplicito (`companyId`, `f_C` o URN), prova la pagina `linkedin.com/company/<id>` senza aprire l'annuncio; il suo ID numerico non viene confuso con quello dell'azienda. Per ogni candidata legge dalla pagina aziendale LinkedIn la **sede** (Paese e città): le omonime con sede in un altro Paese vengono **scartate** (`paese_diverso`), perché un'anagrafica italiana non può essere un'azienda estera. Tenta anche la conferma col sito dichiarato nel tab «Informazioni»; se il sito in anagrafica non è confermato dalla verifica P.IVA (o manca), la confidenza è limitata sotto la soglia e la pagina resta da rivedere a mano. La ricerca X-ray passa attraverso i motori web configurati nell'app, senza ricerche di profili personali. Una pagina si propone solo se qualcosa oltre al nome la lega all'azienda: P.IVA sul sito che la pagina dichiara, dominio già usato dall'azienda (email dei contatti), stessa città; forma giuridica estera (`LLC`, `Ltd`…), sede o sito diversi e nomi solo vagamente simili la scartano, e una parola comune da sola («Icon», «R4») non basta. |
| **Trova sito da LinkedIn** | Azienda | cookie LinkedIn + pagina aziendale nota | Legge il sito dichiarato nel tab «Informazioni» della pagina LinkedIn aziendale e lo propone come **Sito** con confidenza 90. Prima confronta il Paese della sede della pagina con quello della scheda: se sono diversi la pagina quasi certamente non è dell'azienda, il sito non viene letto e si propone di **scollegare la pagina LinkedIn** (proposta da confermare a mano, mai applicata in automatico) con la valutazione nelle evidenze. Lo stesso vale, con confidenza più bassa (70), se il Paese coincide ma la città della pagina è diversa e nemmeno la provincia combacia (la stessa provincia conta come stessa zona). Non propone nulla se il tab non pubblica un sito o se il dominio è già quello in anagrafica. Senza pagina LinkedIn si salta: va lanciato dopo *Trova pagina LinkedIn*, che in *Tutti gli arricchimenti* lo precede. |
| **Trova Contatto Principale** | Azienda | Contatti già presenti; almeno un Ruolo cercato riconosciuto | Se manca il principale, assegna il contatto con la priorità migliore secondo l'ordine attuale dei **Ruoli cercati**, usando la stessa regola di *Trova referenti*. Non cerca né crea nuovi contatti. Per lanciarlo in massa, filtra le Aziende per **Id contatto principale → è vuoto**, seleziona i risultati e usa *Arricchisci*. |
| **Rivaluta Contatto Principale** | Azienda | almeno 2 Contatti attivi; almeno uno nei Ruoli cercati | Riassegna il principale secondo l'ordine **attuale** dei **Ruoli cercati**, anche se l'Azienda ne ha già uno (non crea proposte: il cambio è diretto). Valgono solo i Contatti **attivi**: non disattivati, non usciti dall'azienda secondo la verifica d'impiego e senza cancellazione GDPR. Il principale cambia se manca o se un Contatto attivo ha una priorità migliore (a parità resta l'attuale; un principale disattivato o uscito è superato da chiunque sia nei Ruoli). Se cambia, la **Qualifica** passa a **«Da rivalutare»**, ma solo se era «Da valutare», «Contattato via email» o «Contattato via LinkedIn»; le altre restano. Si lancia con *Arricchisci* su una vista di Aziende oppure come Pianificazione su una vista. |
| **Sito e Contatto Principale con Reportaziende** | Azienda | chiave esterna `reportaziende_url` (scheda reportaziende.it); credenziali `REPORTAZIENDE_USERNAME`/`REPORTAZIENDE_PASSWORD`; «Usa proxy pubblici SOCKS5» attivo in *Impostazioni › Arricchimenti* | Apre la scheda reportaziende.it dell'Azienda tramite proxy. Il **sito** dichiarato, fonte affidabile, va **direttamente** nel campo Sito (senza proposta); se la scheda ne dichiara più d'uno scrive il primo e segnala gli altri come anomalia. Fra le **cariche legali** sceglie il referente — prima chi è nei **Ruoli cercati** secondo il loro ordine, di solito il CEO o l'Amministratore — e lo aggiunge come **Contatto** con la carica come Ruolo, se non c'è già un Contatto con lo stesso nome. Se è l'unico Contatto diventa il **principale**; altrimenti vale la regola di *Trova referenti* (principale se manca, proposta di sostituzione se ha una priorità migliore). Se l'abbonamento non mostra sito e cariche, l'Azienda viene saltata come *Non trovato*. |
| **Trova referenti** | Azienda | cookie LinkedIn + pagina aziendale nota | Legge le persone della pagina aziendale (prima una ricerca mirata ai ruoli di vertice — CEO, Founder, Titolare, Presidente, Amministratore… — così il vertice rientra nel limite anche in un'azienda grande, poi la ricerca generica per pertinenza; con ripieghi sulla scheda persone e sui blocchi dipendenti; al massimo *Referenti importati per azienda*, 50 di default) e le **importa tutte come Contatti**, saltando chi è già un Contatto dell'azienda. Chi ha un ruolo dei **Ruoli cercati** riceve la sua categoria: nella scheda Azienda ha un badge con la priorità e sta in cima, dopo il principale. Se l'azienda non ha un **Contatto principale**, lo diventa il primo in classifica. Se ce l'ha e il primo in classifica ha una priorità migliore (o il principale non è nei Ruoli cercati), crea una **proposta di sostituzione** da accettare o rifiutare: il principale non cambia da solo. Scegliere un principale a mano chiude le proposte aperte. Per i referenti già presenti legge anche il profilo: se nell'ultimo mese hanno iniziato una nuova posizione nella stessa azienda, il cambio di ruolo va nel **Feed** come evento da confermare. |
| **Trova referenti Light** | Azienda | cookie LinkedIn + pagina aziendale nota | Come *Trova referenti*, ma cerca solo **fino a 3 persone nei Ruoli cercati** con pochissime richieste a LinkedIn: prima la ricerca web, poi al massimo una ricerca LinkedIn mirata ai Ruoli cercati e una pagina della ricerca generica. Legge il profilo solo dei candidati da importare che l'headline non conferma (al massimo 3); chi è trovato sul web si importa solo se il profilo conferma l'impiego. Non controlla i cambi di posizione dei referenti già presenti. Il riepilogo dice quante ricerche e letture ha fatto. Si può **pianificare** e rispetta il tetto orario LinkedIn: si ferma e riprende da solo. |
| **Profilo aziendale (AI)** | Azienda | chiave del modello (`ANTHROPIC_API_KEY` o `OPENAI_API_KEY`) | Legge sito e ricerca web e propone, **ciascuna come proposta a sé**, la descrizione dei servizi, le competenze data/database e le partnership (il gruppo solo se non trova altro). Se il sito ha una **pagina dedicata ai partner** (`/partners`, «Diventa partner», rivenditori…) la legge per prima e le partnership iniziano con «Processo strutturato per i partner» e l'URL della pagina. Le fonti restano nelle evidenze di ogni proposta. |
| **Classifica tipo azienda** | Azienda | nessuno (campi dell'azienda) | Ricava il **Tipo azienda** da descrizione servizi, competenze, partnership, ragione sociale, settore e note con **parole chiave pesate**, in locale e in millisecondi. Vince il tipo col punteggio più alto se supera una soglia minima e distacca il secondo; **scrive direttamente** (nessuna proposta). Senza segnali chiari non scrive nulla e il Tipo resta vuoto. «Altro» non si assegna mai; un Tipo già presente non si sovrascrive. Il riepilogo riporta le parole trovate e il campo. |
| **Email personale del referente** | Azienda | contatto principale (se manca lo identifica) con email generica, nome e cognome, dominio dell'azienda | Se l'email del contatto principale è **generica** (`info@`, `contatti@`…), prova le varianti nome.cognome sul dominio via SMTP e propone quella **accettata dal server** al posto della generica (soglia 90, in *Setup › Arricchimenti*; su dominio catch-all resta da approvare). Quando la proposta si applica, la vecchia email generica viene **marcata come esclusa** e non è più riproposta. Se nessuna variante è confermata la generica resta. Si lancia dall'elenco Aziende filtrando «Email contatto principale generica = sì». |
| **Crea bozze Outlook** | Azienda | account Outlook collegato e integrazione attiva | Crea una bozza per azienda al contatto principale, col template scelto per il suo Tipo azienda. Si lancia dalla **busta** nell'elenco Aziende, non dal menu *Arricchisci* (vedi *Email in Outlook: bozze e invio diretto*). |
| **Invia email da Outlook** | Azienda | come sopra, più invio diretto abilitato dall'Admin e account collegato con `Mail.Send` | Come *Crea bozze Outlook*, ma l'email parte subito dalla casella dell'utente. Si lancia con **Invia email** nello stesso dialog della busta, dopo una conferma. L'Azienda passa a *Contattato via email* se era *Da valutare* o *Creata la bozza email*. Se l'esito è incerto (timeout o errore del server) non si ritenta da solo: controlla *Posta inviata* prima di riprovare. |

Ogni arricchimento può essere **saltato** (manca un prerequisito) o produrre un'**anomalia**: non è un errore, ma un esito da guardare (email rifiutata, nessun profilo abbastanza simile, catch-all, sito irraggiungibile…). Anomalie ed esiti si vedono nel pannello del record, nel dettaglio del job e nello storico come righe *Evento*. Ogni record elaborato riceve anche un **esito esplicito** con un codice stabile (Elaborato, Nessuna modifica, Prerequisito mancante, Non trovato, Da confermare, Dato diverso, Fonte non raggiungibile, Ricerca non disponibile, Risorsa bloccata, Errore…), così le difficoltà si possono contare e confrontare tra job.

L'elenco dei ruoli che *Trova referenti* cerca — con la loro priorità — è nella pagina **Amministrazione › Ruoli**: si possono **riordinare le categorie** con il trascinamento (o con le frecce, per la tastiera) e l'ordine si salva dalla pagina; cambiarlo cambia subito la priorità dei Contatti (colonne *Ruolo cercato* e *Priorità di ruolo* nella lista Contatti, ordine nella scheda Azienda) senza riscriverli. Dal Ruolo di ogni Contatto, anche inserito a mano o importato, si calcolano il *Ruolo cercato* e la *Categoria di ruolo* generale (CEO, CFO, Vendite, IT…, in sola lettura, con «Altro» per i ruoli non riconosciuti). L'ordine è unico per tutta l'installazione e lo modifica solo chi amministra: gli altri utenti vedono l'elenco in sola lettura.

Il modello di **Profilo aziendale (AI)** si sceglie da *Impostazioni › Modello linguistico* (oppure dalle variabili d'ambiente `ANTHROPIC_API_KEY`/`OPENAI_API_KEY`, con `OPENAI_BASE_URL` e i relativi modelli, e `LLM_PROVIDER` per forzare il provider). La modifica ha effetto subito, senza riavviare; il modello in uso compare nelle evidenze delle proposte e in *Impostazioni › Diagnostica*.

**Tutti gli arricchimenti disponibili**

Un solo comando che crea un job per tipo e li concatena dove uno dipende dall'altro, così l'ordine è sempre sensato:

- **Contatti**: Cerca su LinkedIn → Importa da LinkedIn e Verifica impiego; Indovina email → Verifica email.
- **Aziende**: Trova e verifica sito aziendale → Trova pagina LinkedIn → Trova sito da LinkedIn e Trova referenti → Email personale del referente; Trova e verifica sito aziendale → Profilo aziendale (AI) → Classifica tipo azienda; *Sito e Contatto Principale con Reportaziende* parte subito, senza attendere gli altri. *Trova Contatto Principale* resta un'azione separata da lanciare sulle Aziende filtrate senza principale; *Rivaluta Contatto Principale* è un'azione separata da lanciare (o pianificare) su una vista di Aziende, ad esempio dopo aver cambiato l'ordine dei Ruoli cercati.

Il passo che non è disponibile (es. manca il cookie LinkedIn) viene elencato come tale e saltato; se il passo da cui dipendeva è saltato, il successivo parte comunque appena è possibile.

**Dove si segue l'avanzamento**

- **Attività** (vedi sotto) e il pannello *Arricchimenti in corso* nella scheda del record.
- L'**anomalia** produce un avviso a schermo e una riga nello storico; i **job in pausa** (es. LinkedIn bloccato) si riprendono da *Attività*.

### Soglie di applicazione automatica

*Amministrazione › Arricchimenti* (solo Admin). Ogni arricchimento ha una **soglia** da 0 a 100 che decide se il risultato si applica da solo o passa da te.

Come funziona, in breve:

1. L'arricchimento calcola una **confidenza** (0–100) per ogni valore che propone. È un indicatore del confronto eseguito, non una garanzia di correttezza.
2. Se la confidenza è **maggiore o uguale alla soglia**, il valore viene **applicato subito** e resta tracciato nello storico (`Origine = Job #N`, l'utente che ha lanciato il job).
3. Sotto soglia la modifica resta una **Proposta in attesa**: la trovi in *Proposte* o nel riquadro della scheda del record, con Applica/Rifiuta.
4. **Soglia vuota = mai automatica**: quella modifica richiede sempre una conferma. Un valore `0` applica invece tutto.

Cosa misura la confidenza, tipo per tipo, e i valori predefiniti:

| Arricchimento | Significato della confidenza | Predefinita |
|---|---|---|
| Indovina email | confidenza della variante accettata dal server di posta | 90 |
| Cerca su LinkedIn | punteggio di somiglianza del profilo (nome, azienda, ruolo, posizione) | 85 |
| Importa da LinkedIn | 85 ruolo dall'esperienza attuale, 70 ruolo dall'headline, 95 esperienze | 80 |
| Verifica impiego | confidenza che il contatto non lavori più in azienda | mai (vuota) |
| Trova e verifica sito aziendale | 96 se il sito pubblica la P.IVA attesa, 80 se lo indica LinkedIn o se la P.IVA ha un refuso di una cifra, 70 se valgono nome e città (seconda prova) | 95 |
| Trova pagina LinkedIn | confidenza del confronto nome/sito/città (0–1, riportata a 0–100) | 85 |
| Profilo aziendale (AI) | 70 per ogni sintesi AI; si applica da sola solo se il campo è vuoto, altrimenti resta da confermare | 70 |
| Verifica email | confidenza dell'indirizzo accettato al posto di quello rifiutato | mai (vuota: la pagina delle soglie non la mostra) |

Da sapere:

- La soglia vale per **tipo di arricchimento**, non per singolo campo: nel caso di *Importa da LinkedIn* significa che a 80 le esperienze e il ruolo dall'esperienza attuale passano da soli, mentre il ruolo dedotto dall'headline (70) resta in Proposte.
- Non passano dalle Proposte gli aggiornamenti che **non cambiano** un campo: date di verifica, esito impiego, azienda dichiarata, headline e località. Si aggiornano comunque, anche sotto soglia.
- Una nuova proposta sullo stesso campo fa diventare **Superata** quella precedente ancora aperta; una proposta uguale al valore già presente non viene creata.
- Se l'applicazione automatica di una proposta fallisce la validazione (es. valore non accettato da un campo), la proposta **resta in attesa** e la ritrovi in *Proposte*.

### Proposte

*Arricchimento › Proposte* raccoglie le modifiche suggerite che non sono passate dalla soglia.

- Colonne: record (Azienda o Contatto e nome dell’arricchimento, con **città e provincia dell’Azienda**), valore proposto (con quello attuale barrato), confidenza ed evidenze. **Gli indirizzi sono link** (pagina LinkedIn, sito, fonti): si aprono in una nuova finestra, così si può controllare il link prima di applicare. Lo stesso vale per i valori e le evidenze nel riquadro delle Proposte nella scheda di un record e per gli esiti dei job in *Attività*.
- Filtri: per arricchimento e per **confidenza minima**; dal dettaglio di un job il collegamento "Proposte di questo job" mostra solo le sue. L’elenco è paginato a **50 proposte per pagina**. **Aggiorna proposte** ricarica l’elenco senza perdere i filtri o la selezione e segnala caricamento ed eventuali errori.
- Ogni riga espone le azioni icon-only **Applica** e **Rifiuta** (con tooltip e nome accessibile); si applicano o si rifiutano anche **in blocco** (massimo 5.000 alla volta). Durante l'applicazione compare «Attendere prego…» con il progresso delle correzioni elaborate; se una proposta non riesce, le altre proseguono e gli errori vengono elencati.
- Le proposte applicate finiscono nello storico come modifiche con origine *Arricchimento*; quelle rifiutate escono dall'elenco delle attese.
- Gli arricchimenti consultano le Proposte rifiutate del record: lo **stesso campo e valore** riceve una penalità del **60% relativo sulla confidenza** (90 → 36), spiegata nelle evidenze. La penalità si applica una sola volta al nuovo punteggio, anche se il valore è stato rifiutato più volte, proviene da un altro arricchimento o il job precedente è stato eliminato. Un valore già rifiutato **non si applica automaticamente**, neppure con una soglia bassa: l'utente può comunque accettarlo a mano. Altri record, campi e valori non sono penalizzati. Per i profili LinkedIn conta l'identità del profilo, non eventuali variazioni di headline o località.

### Attività

*Attività › Job di arricchimento* è la coda dei job in background.

- **Elenco**: tipo e descrizione (es. "Verifica email su 240 record"), **il record** per i job singoli (nome cliccabile), stato ed **esito**. Per i job massivi mostra il conteggio degli esiti espliciti; per quelli singoli il riepilogo, l'eventuale errore o motivo del fallimento e i link cliccabili. La colonna **Avanzamento** riunisce barra di progresso, chi ha lanciato il job e data; gli esiti lunghi vanno a capo. L'elenco si aggiorna da solo.
- **Stati**: In coda, In corso, In pausa (es. LinkedIn bloccato, con il motivo), Completato, Fallito, Annullato.
- **Azioni**: Pausa, Riprendi, **Riavvia** (per un job Annullato: gli elementi non ancora elaborati tornano in coda), **Rifai attività** (per rilanciare tutti i record di un job completato creando una nuova attività), Riprova i falliti (per i job conclusi con errori), Annulla. L'Admin può eliminare subito i job conclusi singolarmente, con **Elimina completati** o con **Cancella tutto**, senza una conferma aggiuntiva. In cima alla pagina **Ferma tutti** annulla in un colpo i job attivi (in coda, in corso o in pausa), dopo una conferma. Si possono gestire i propri job; l'Admin può gestire tutti.
- **Dettaglio del job**: **riepilogo degli esiti** in una tabella con il numero per ogni esito (le difficoltà in rosso o giallo); un clic su una riga filtra i record su quell'esito. Se l'esito ha proposte in attesa, la stessa riga offre le azioni icon-only **Applica** e **Rifiuta**. Sotto, esito record per record (100 per pagina) con l'etichetta dell'esito, i tentativi, il messaggio e l’**output completo** restituito dall’arricchimento; il riferimento alle proposte apre direttamente quelle generate dal job.
- Gli errori transitori vengono ritentati con attese crescenti; "non trovato" non viene ritentato. Un blocco di LinkedIn mette **in pausa tutti** i job LinkedIn e l'avviso compare nella pagina *Setup › LinkedIn* dell'utente che li ha lanciati, finché il cookie non viene aggiornato.

### Cestino

Il **Cestino** (voce *Cestino* nel menu *Generale*, indirizzo `/cestino`) è disponibile a **tutti gli utenti** e tiene gli elementi eliminati per **15 giorni**.

**Record** (per tutti): Aziende, Contatti e record di oggetti custom eliminati.
- Ogni utente vede **solo i record che ha eliminato lui o di cui è proprietario**; l'Admin vede tutto. Le Aziende le vede e le ripristina solo l'Admin, perché solo l'Admin le elimina. Una voce che non puoi vedere risponde «non presente», come un record non visibile.
- L'elenco mostra titolo, tipo, quando e da chi è stato eliminato, quando scade: **mai i valori dei campi**, quindi i campi nascosti per ruolo restano nascosti.
- **Ripristina** ricrea il record con gli stessi Id, i dati, i Contatti di un'Azienda, i record correlati di un Contatto, le condivisioni e i collegamenti in uscita. Un Contatto torna solo se la sua Azienda c'è: altrimenti ripristina prima l'Azienda. Se nel frattempo esiste un altro record con la stessa chiave (codice CRM, partita IVA, email) il ripristino risponde con un conflitto e non cambia nulla. Il ripristino compare nello Storico.
- **Elimina definitivamente** (e **Svuota il cestino**) cancellano subito le voci che vedi.
- Non tornano i dati derivati: eventi del Feed, Proposte, attività di arricchimento, righe di import e di aggiornamento massivo, snapshot degli impieghi, cache LinkedIn. Lo Storico, la Black list e le Esclusioni GDPR non cambiano.
- La **cancellazione GDPR** di un Contatto e l'azzeramento dei dati della Danger Zone non passano dal Cestino e non ne lasciano tracce. Un'istantanea contiene dati personali fino alla scadenza o all'eliminazione definitiva.

**Configurazione** (solo Admin, nella stessa pagina): oggetti custom, campi (standard e di oggetto), campi calcolati, regole di validazione, Action, viste degli oggetti e relazioni.
- **Eliminare** un oggetto o un campo non cancella i dati: i record restano in tabella e i valori di un campo eliminato escono dai record fino al ripristino.
- **Ripristina** riporta l'elemento com'era, con i valori. Gli elementi di un oggetto eliminato seguono l'oggetto: si ripristinano insieme a lui e non compaiono da soli.
- Se il **Developer Name** (o il nome della regola) è stato riusato, il ripristino chiede un **nuovo nome** e riprova con quello.
- Non passano dal Cestino le viste di Aziende e Contatti.

Dopo 15 giorni un lavoro giornaliero cancella tutto in modo definitivo. Il purge gira nel worker (`ANTICRM_WORKER_ENABLED`).

### Amministrazione › Arricchimenti

Solo Admin. In questa pagina si salvano insieme **soglie e limiti**. La **pianificazione delle attività** si apre dal menu principale, sotto *Attività*.

- **Sessione LinkedIn**: non si imposta qui. Ogni utente mette il **proprio** cookie `li_at` nella pagina *Setup › LinkedIn* (cifrato nel database). Il cookie non viene condiviso con altri utenti, amministratore compreso. L'accesso automatizzato è contrario alle condizioni d'uso di LinkedIn e può portare alla restrizione dell'account. Se LinkedIn rinnova il cookie durante i job, il valore nuovo viene salvato in automatico (cifrato) e la pagina mostra la data di aggiornamento e, se nota, la scadenza.
- **Limiti**: **Workers totali** (da 1 a 64) per elaborare più aziende o processi in parallelo; i limiti aggiuntivi per risorsa — verifiche SMTP, siti e ricerche web, richieste AI — evitano di saturare i servizi esterni. Per LinkedIn c'è un **budget giornaliero per account**: elementi al giorno (`LINKEDIN_DAILY_LIMIT`, 100 di default), ricerche al giorno (100) e profili letti al giorno (250), con i consumi di oggi per utente. C'è anche un **tetto orario per account**: ricerche all'ora (10) e profili all'ora (20), 0 = nessun tetto, con i consumi dell'ora corrente. A tetto raggiunto il job va in pausa e riprende da solo all'ora successiva; «Trova referenti Light» parte solo se il suo costo massimo entra nel residuo dell'ora. Ogni account elabora un solo item alla volta, con 5–10 secondi tra le richieste e un cooldown aggiuntivo di 3–6 secondi; account diversi lavorano in parallelo. Le risposte LinkedIn restano in cache (da 2 giorni per un profilo a 90 per l'identità di un'azienda) e i profili si cercano prima con i motori web, senza usare il cookie. Dopo un blocco di LinkedIn i job dell'account vanno in pausa per un tempo crescente e riprendono da soli; cancellando un contatto il suo profilo esce subito dalla cache.
- **Verifica email**: l'opzione **Usa proxy pubblici SOCKS5** scarica e valida periodicamente proxy gratuiti e li ruota quando l'IP dell'applicazione viene bloccato. SMTP può usare solo SOCKS5; se il pool è vuoto la verifica torna alla connessione diretta. L'opzione è disattivata per impostazione predefinita.
- **Consegna Outlook**: imposta per quanti minuti dopo ogni invio diretto controllare i rapporti di mancata consegna in Posta in arrivo e nelle cartelle chiamate *Errori* del mittente. Il default è **60 minuti**, il valore ammesso va da 1 a 1.440 minuti; il monitoraggio legge la casella ogni 5 minuti e un'ultima volta alla scadenza. Richiede il permesso delegato `Mail.ReadWrite`, già usato dall'integrazione Outlook.
- **Soglie di applicazione automatica**: vedi la sezione dedicata qui sopra. «Classifica tipo azienda», «Crea bozze Outlook» e «Invia email da Outlook» non hanno soglia: scrivono direttamente.
- **Contatto principale** e **Tipo azienda**: due interruttori (predefiniti attivi) per l'accodamento automatico di «Indovina email» e di «Classifica tipo azienda». Per classificare lo storico crea una **pianificazione** su una Vista «Tipo azienda vuoto».
- **Pianificazione attività**: nome, arricchimento, Vista di riferimento, ogni quanti giorni (1–365), attiva/sospesa; l'elenco mostra l'ultima esecuzione. *Controlla consegna Outlook* usa una vista salvata di Attività; gli altri arricchimenti usano viste di Aziende o Contatti. Il worker controlla ogni 10 minuti e, quando è ora, crea un job sui record della Vista (descrizione "… (pianificata)"), visibile in *Attività* come tutti gli altri. Se l'arricchimento non è disponibile (es. cookie mancante), l'attività viene rimandata.

### Impostazioni

- **Cambio password**: cambio della propria password (almeno 12 caratteri).
- **Diagnostica**: i dati di connessione in uso e cinque prove su richiesta. *Verifica email* (sonda SMTP fino a `RCPT TO` senza inviare nulla, mostra ogni sessione con il proxy usato e l'utilizzo di Spamhaus, e registra il dettaglio nel Log di sistema); *Prova la connessione LinkedIn* (legge una pagina di controllo: dice se il cookie è valido adesso); *Prova la connessione al modello* (una richiesta minima al provider, con il tempo di risposta); *Prova la ricerca web* (esegue davvero una ricerca e dice **quale motore** ha risposto, con i risultati); *Cerca la pagina LinkedIn* (stessa sequenza dell'arricchimento su una ragione sociale scritta lì: stato, pagina trovata con sede e confidenza, alternative scartate e formulazioni di ricerca provate).
- **Engine dei job**: stato di avvio/arresto, coda, ultimo battito e anomalie rilevate dalla sorveglianza. Un Admin può fermare o riavviare l'engine; i job in coda restano visibili e il Log di sistema registra la transizione.
- **Modello linguistico**, **Ricerca web**, **Email** (solo Admin): tre pagine, una impostazione per riga. Modello (provider, chiavi e modelli Claude/OpenAI, endpoint compatibile), ricerca (indirizzo dell'istanza SearXNG), email (chiave Resend e mittente). I valori stanno nel database (segreti cifrati) e le variabili d'ambiente restano il punto di partenza; svuotare un campo riporta al valore d'ambiente.
- **Office 365** (ogni utente) e **Template email**: collegamento dell'account Microsoft, firma e template personali; vedi *Email in Outlook: bozze e invio diretto* e *Template email personali*. L'Admin configura l'app Outlook in *Setup › Outlook / Office 365*.
- **LinkedIn**: il cookie `li_at` del **proprio** account LinkedIn (da Chrome: strumenti per sviluppatori › Applicazione › Cookie › `linkedin.com`), salvato cifrato e usato dagli arricchimenti LinkedIn che lanci: ricerca del profilo, importazione, verifica impiego, pagina aziendale e referenti. Ogni utente, amministratore compreso, deve impostare il proprio cookie: senza di esso gli arricchimenti non partono. Qui compare anche l'ultimo problema della tua sessione (es. cookie scaduto): aggiorni il cookie e riprendi i job in pausa da *Attività*. Se invece LinkedIn ha limitato le richieste (blocco temporaneo), i job restano in pausa per un tempo crescente (30 minuti, 2 ore, 8 ore, 24 ore) e riprendono da soli: il motivo della pausa dice quando.
- **SharePoint** (solo Admin): pubblica ogni volta che i dati cambiano un foglio Excel nel formato del file di import («Tutte le aziende», una riga per Azienda con alcuni campi del Contatto principale) in una libreria SharePoint, in **sola lettura**: AntiCRM è la fonte e le modifiche fatte nel foglio vengono sovrascritte. Un wizard guida a inserire i dati dell'app registrata in Microsoft Entra ID (li fornisce l'IT), accedere con l'account Microsoft, scegliere sito, libreria e cartella e usare un foglio esistente (accettato solo se ha il formato previsto) oppure crearne uno nuovo. Le anomalie finiscono nel **Log di sistema** (categoria SharePoint), in un banner per gli Admin con email, e in un avviso per tutti gli utenti quando il foglio non è aggiornato. Serve Microsoft 365 con SharePoint Online; SharePoint Server on-premises non è supportato. Riga di stato e «Prova ora» in Diagnostica.
- **Aspetto**: tema (chiaro/scuro) e carattere, salvati su questo dispositivo. Caratteri disponibili: Inter, Manrope, DM Sans, Plus Jakarta Sans, Work Sans, IBM Plex Sans, Source Sans 3, Nunito Sans, Figtree e il carattere di sistema.

### Ruoli e permessi

| | Utente | Amministratore |
|---|---|---|
| Aziende e Contatti: vedi record propri, condivisi e «Tutti gli utenti» | sì (solo quelli visibili) | tutti |
| Condivisione dei record (*Condividi*) | solo sui propri record | sì, su tutti |
| Assegnazione del proprietario | no | sì |
| Chiavi API (*Setup › Chiavi API*) | no | sì |
| Qualifica, export, storico | sì (solo record visibili) | sì |
| Import (*Amministrazione › Import*: menu **e** API riservati) | no | sì |
| Viste salvate | proprie (+ condivise in lettura) | proprie (+ condivise in lettura) |
| Arricchimenti e Proposte | lancia job, accetta o rifiuta | lancia job, accetta o rifiuta |
| Utenti, Log di sistema, Qualifiche, Object Manager, Chiavi esterne | no | sì |
| Danger Zone (backup, ripristino, azzeramento) | no | sì |
| Soglie, Limiti, Proxy pubblici per Verifica email, Pianificazione attività | no | sì |
| Impostazioni › Modello linguistico, Ricerca web, Email | no | sì |
| Account, LinkedIn e Diagnostica | proprie | proprie |
| Il menu *Impostazioni* | voci sempre visibili (Account, LinkedIn, Diagnostica, Aspetto; le tre di configurazione solo Admin) | idem |
| Ruoli (*Amministrazione*: pagina e API riservate) | no | sì |
| Eliminazione di Aziende | no | sì |
| Eliminazione di Contatti | sì, se puoi modificare l'Azienda | sì |
| Cestino: record eliminati | solo i propri, senza Aziende | tutti |
| Cestino: configurazione eliminata (Object Manager) | no | sì |
| Elenco Attività: job avviati da altri utenti | no | sì (tutti) |
