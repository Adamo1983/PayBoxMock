# Il protocollo della VNE «Pay Box», come lo usa Giano

> Da leggere prima di toccare `src/PayBoxMock.Core/Protocollo/` e `src/PayBoxMock.Core/Motore/`.
> Scritto il 30/11/2026 dal codice di GianoITA (`main` e `bugfix/vne-vendita-buoni`, dove il codice della VNE è
> uguale, commit `d500cc16`).

## Da dove viene questa conoscenza

Della VNE non abbiamo la specifica. **L'unica fonte è il codice di Giano**, che con la VNE vera funziona dal
cliente tedesco:

| file in `Neo/` | cosa dice |
|---|---|
| `AutomatedPaymentMachines/VneAutomaticCash/AutomaticCashProtocol.cs` | le richieste, scritte a mano, e come si leggono le risposte |
| `AutomatedPaymentMachines/VneAutomaticCash/Common/*.cs` | i codici: `RequestStatusCode`, `ErrorStatusCode`, `OperationStatusCode`, `PaymentCancellationMode`, gli allarmi |
| `AutomatedPaymentMachines/VneAutomaticCash/RestClient.cs` | il trasporto: `HttpWebRequest`, POST, timeout |
| `AutomatedPaymentMachines/VneAutomaticCash/VneAutomaticCashDevice.cs` | timeout di 3 s, versione all'avvio, 5 tentativi sullo stato |
| `Pages/Sales/ExpressTakeaway/AutomatedPaymentWindowVM.cs` | la finestra «Pagamento con Pay Box»: cosa chiede e come interpreta le risposte |
| `Pages/Hardware/AutomatedPaymentMachines/VneAutomaticCashDevices/TestVneAutomaticCashWindowVM.cs` | la finestra «Test VNE Automatic Cash»: login, logout, versione, stato della cassa |
| `Docs/Documenti/bugfix/in-corso/BUGFIX-VNE-VENDITA-BUONI-CONTANTI.md` (branch) | capitolo 2.1, i casi della finestra |

Da qui si sa con certezza **cosa manda Giano, quali campi legge, di che tipo li vuole e cosa succede se mancano**.
Non si sa **cosa risponde davvero la VNE** quando Giano non lo vincola: quelle sono scelte di PayBoxMock, segnate
come *dedotte* nel capitolo «Cosa è certo e cosa è dedotto».

Il collaudo (`test/PayBoxMock.Prova`) compila proprio questi file di Giano (`test/ClienteGiano`): verifica che
Giano legga le risposte di PayBoxMock come previsto, non che la VNE vera risponda così.

## Trasporto (certo)

- **URL**: `http(s)://<IP>/selfcashapi/`. L'IP viene da Hardware → Pay Box; la porta non si configura
  (`new RestClient(ipAddress, null, useHttps, 3000)`): 80, o 443 con https. Il percorso è il campo privato
  `restEndPoint = "selfcashapi/"`.
- **Richiesta**: sempre `POST`, `ContentType` vuoto, `ContentLength` impostato, corpo JSON scritto con
  l'interpolazione delle stringhe e codificato **ASCII** (le lettere accentate di `opName` diventano `?`).
- **Timeout**: 3000 ms (`HttpWebRequest.Timeout`), per la richiesta intera.
- **Risposta**: con uno stato HTTP diverso da 200 `HttpWebRequest` lancia una `WebException` (500, 404...). Il corpo
  si legge con uno `StreamReader` (UTF-8), si ricodifica in UTF-8 e si rilegge in **ASCII**: fuori dall'ASCII si
  perde tutto. Poi `JObject.Parse` di Newtonsoft.Json 6.0 e lettura con `dynamic`.
- **https**: `RestClient` accetta qualunque certificato, per tutto il processo (callback globale).
- **.NET Framework**: `HttpWebRequest` manda `Expect: 100-continue` e tiene la connessione aperta (keep-alive), con
  al massimo 2 connessioni per server (10 se Giano ha creato il client di Fiskaly). **Provato il 30/11/2026** con
  http.sys: 80 richieste su 80 con `Expect: 100-continue`, http.sys risponde «100 Continue» da solo (mediana 1 ms,
  nessuna attesa di 350 ms); 70 richieste su 80 sulla connessione della precedente. Dopo due HTTP 500 di fila la
  richiesta dopo va (circa 0,4 s), anche se `RestClient` non chiude mai la risposta d'errore.

## Regole comuni (certo)

Ogni risposta si legge così (`AutomaticCashProtocol`, uguale in tutti i metodi):

- **`tipo`**: se c'è deve essere quello della richiesta, se no eccezione `Unexpected answer type`.
- **`req_status`** → `RequestStatusCode?`: 1 `Success`, 2 `Error`. Se manca è null.
- **`mess`** → `ErrorStatusCode?`. Se manca è null. Deve essere un numero (o null): una stringa, anche vuota, fa
  fallire la conversione all'enum.
- Gli altri campi si leggono con `dynamic`: un campo **non nullable** che manca (per esempio `payment_status`, un
  `int`) lancia `RuntimeBinderException`, e per Giano è un errore di comunicazione come un timeout.

| codice | nome in Giano | quando |
|---|---|---|
| `req_status` 1 / 2 | `Success` / `Error` | |
| `mess` 100 | `RequestFormatError` | |
| `mess` 101 | `RequestTypeError` | |
| `mess` 102 | `GenericRequestError` | |
| `mess` 103 | `RequestHandlingError` | |
| `mess` 104 | `IdError` | |
| `mess` 105 | `PendingPaymentPresent` | c'è già un pagamento in corso: Giano mostra «In coda...» e riprova |
| `mess` 106 | `NotEnoughCashAvailableError` | solo prelievi |
| `mess` 107 | `PendingPaymentError` | |
| `mess` 108 | `LoginError` | |
| `mess` 165 | `RefundNotAllowedForSpecifiedPayment` | solo rimborsi |
| `payment_status` 1 / 2 / 3 | `OperationSuccess` / `OperationInProgress` / `OperationError` | |
| `tipo_annullamento` 1 / 2 | `AcceptPartialPayment` / `ReturnPartialPayment` | |

Stati del pagamento (`payment_details.status`, stringhe esatte):

| stringa | `PaymentStatusCode` di Giano | significato |
|---|---|---|
| `pending` | `PaymentStillInProgress` | in corso |
| `completed` | `PaymentCompletedSuccessfully` | pagato |
| `notCompleted` | `PaymentNotCompletedForRestError` | pagato, ma il resto non c'era tutto |
| `returned` | `PaymentCancelledWithPartialPaymentReturned` | annullato, soldi resi |
| `partial` | `PaymentCancelledWithPartialPaymentNotReturned` | annullato, soldi trattenuti |
| `deleted` | `PaymentCancelledWithoutPartialPayment` | annullato senza soldi |

Una stringa diversa diventa `(PaymentStatusCode)(-1)`: Giano continua a interrogare.

## Le richieste che Giano usa

Gli esempi di risposta sono quelli di PayBoxMock. Gli importi sono interi in centesimi.

### 82, versione

```json
{ "tipo": 82 }
{"tipo":82,"req_status":1,"version":"PayBoxMock 1.0"}
```

All'avvio della VNE (`StartHardwareNow`), a ogni controllo dello stato dell'hardware (`GetOperationalStatus`) e
dalla finestra di test. Per l'avvio conta solo che non ci siano eccezioni: con una risposta qualunque la VNE è
«pronta». Le righe di log di questa richiesta in Giano sono commentate.

### 1, pagamento

```json
{ "tipo": 1, "importo": 2000, "opName": "Asporto", "refundable" : 0 }
{"tipo":1,"req_status":1,"importo":2000,"id":17}
{"tipo":1,"req_status":2,"mess":105}
```

- `importo` = `Math.Round(euro × 100)`; `opName` manca se il nome è vuoto (all'asporto è l'account dell'asporto);
  `refundable` è sempre 0 (`VneAutomaticCashDevice.RequestNewPayment`).
- Giano legge `id` come stringa. Se nella risposta c'è `importo`, deve essere quello mandato.
- Con `mess` 105 Giano riprova ogni secondo («In coda...»). Con un altro errore va avanti con l'id null: lo stato
  fallisce 5 volte senza andare in rete e dopo circa 5 s la finestra mostra «Errore».

### 2, stato del pagamento

```json
{ "tipo": 2, "id": 17, "opName": "Asporto" }
{"tipo":2,"req_status":1,"id":17,"payment_status":2,"payment_details":{"amount":2000,"inserted":5000,"rest":0,"status":"pending"}}
```

- **L'id va senza virgolette** (`"id": {paymentId}`): perché il JSON sia valido deve essere un numero.
- Giano controlla che `id`, letto come stringa, sia quello mandato; legge `payment_status` (non nullable),
  `payment_details.amount`, `inserted`, `rest` (int, non nullable) e `status`.
- `rest` è quanto la macchina ha dato al cliente: il resto, o quanto ha reso dopo un annullo. Con `notCompleted`
  Giano calcola il resto mancante come `inserted - amount - rest`.
- Durante un pagamento Giano chiede lo stato ogni 500 ms circa. Ogni eccezione fa ritentare, fino a 5 volte di fila
  con 1 s di pausa (`VneAutomaticCashDevice.PollPendingPayment`); al quinto errore «Errore». Con la VNE che non
  risponde fa circa 20 s (5 × 3 s di timeout + 5 × 1 s).
- Con `pending` e `inserted` maggiore di `amount` Giano mostra «Ritirare il resto...»: la VNE sta dando il resto.

### 3, annullo

```json
{ "tipo": 3, "id": "17", "opName": "Asporto", "tipo_annullamento": 1 }
{"tipo":3,"req_status":1,"id":"17","payment_status":1}
```

- **L'id va tra virgolette**, al contrario della richiesta 2.
- Giano legge `payment_status` (non nullable): riuscito solo se vale 1. Se no interroga lo stato:
  - dopo «Annulla» (e prima di ogni pagamento, per quelli in sospeso) fino a 3 volte, cercando uno stato chiuso;
  - dopo «Restituisci» (`tipo_annullamento` 2) **finché lo stato non è `returned`**, senza limite: se `rest` è
    minore di `inserted` mostra «Cifra non disponibile» con la differenza e accende solo OK.
- «Annulla» manda sempre `tipo_annullamento` 1 (accetta il parziale); «Restituisci» manda 2.

### 5, pagamenti in sospeso

```json
{ "tipo": 5, "opName": "Asporto" }
{"tipo":5,"req_status":1,"pending_list":{"0":17}}
{"tipo":5,"req_status":1,"pending_list":{}}
```

`pending_list` **deve essere un oggetto**: Giano lo converte in `JObject` e ne prende i valori. Un array, anche
vuoto, fa fallire la richiesta. Se `pending_list` manca, la lista è vuota.

Con `ApmPreservePendingPayments` spento (impostazione di Amministratore, di solito spenta), prima di ogni
pagamento e a ogni «Annulla» Giano chiede i pagamenti in sospeso e li annulla tutti con `tipo_annullamento` 1.
Acceso, annulla solo il pagamento della sua finestra.

### 20, stato della cassa

```json
{ "tipo": 20 }
{"tipo":20,"req_status":1,
 "recycler":{"error":0,"mess":"OK",
   "banconota_1":{"valore":500,"quantita":30,"alert":0,"min_level":5,"max_level":60},
   "banconota_2":{...},"banconota_3":{...},"banconota_4":{...},
   "stacker":0,
   "detailNotesStacker":{"500":0,"1000":0,"2000":0,"5000":0,"10000":0,"20000":0,"50000":0}},
 "hopper":{"error":0,"mess":"OK",
   "moneta_1":100,"moneta_1_alert":0,"moneta_1_min_level":20,"moneta_1_max_level":400,"moneta_1_accept":1,"moneta_1_recycle":1,
   ... uguale per moneta_2, moneta_5, moneta_10, moneta_20, moneta_50, moneta_100, moneta_200 ...
   "stacker":0}}
```

- `banconota_1` ... `banconota_4` sono facoltativi (quelli che mancano si saltano); gli altri campi sono tutti
  obbligatori. `detailNotesStacker` deve essere un oggetto con chiavi numeriche (`int.Parse`): se manca, eccezione.
- `alert` delle banconote: 0 `Ok`, 1 `Low`, 2 `Empty`. Delle monete: 0 `Ok`, 1 `Low`, 2 `NotEnough`,
  3 `NotRecyclable`.
- Per il resto Giano conta monete dell'hopper e banconote dei cassetti (`GetCashStatusForRest`); nel totale anche
  le banconote dello stacker (`GetCashStatusAll`).

### 30 e 31, refill

```json
{ "tipo": 30, "opName": "Asporto", "acceptAll": 1 }
{ "tipo": 31, "opName": "Asporto" }
{"tipo":30,"req_status":1}
```

Nel codice di oggi il pulsante del refill della finestra di pagamento non si accende mai (`IsRefillEnabled` resta
falso): Giano non le manda.

### 40 e 41, login e logout

```json
{ "tipo": 40, "opName": "Mario" }
{ "tipo": 41, "opName": "Asporto" }
{"tipo":41,"req_status":1}
```

Il login solo dalla finestra di test. Il logout anche dopo ogni pagamento chiuso: completato, «Annulla»,
«Restituisci».

## Un pagamento visto da Giano

Con `ApmPreservePendingPayments` spento:

```
5  pagamenti in sospeso        → per ciascuno 3 con tipo_annullamento 1
1  pagamento                    → id (con mess 105: «In coda...», di nuovo dopo 1 s)
2  stato, ogni 500 ms circa     → pending ... pending ... completed
41 logout                       → la finestra si chiude dopo 2 s
```

| caso | cosa risponde la VNE | cosa fa Giano |
|---|---|---|
| pagato | `completed` | «Pagamento completato», chiude da solo dopo 2 s; logout |
| pagato con resto | `pending` con `inserted` > `amount`, poi `completed` | «Ritirare il resto...», poi come sopra |
| resto non disponibile | `notCompleted`, `rest` < `inserted - amount` | «Resto non disponibile» con la cifra che manca; smette di interrogare; solo OK |
| «Annulla» prima dei soldi | 3 con `payment_status` 1; poi `deleted` | «Pagamento annullato», chiude; logout |
| «Restituisci», resa completa | 3 con `payment_status` 2; poi `returned`, `rest` = `inserted` | «Pagamento annullato», chiude; logout |
| «Restituisci», resa incompleta | 3 con `payment_status` 2; poi `returned`, `rest` < `inserted` | «Cifra non disponibile» con la differenza; solo OK |
| il cliente annulla sulla VNE | `deleted`, o `returned` se aveva messo soldi | continua a interrogare; con soldi inseriti nessun pulsante acceso (vedi sotto) |
| la VNE non risponde al pagamento | timeout | «Errore», solo «Annulla» |
| la VNE rifiuta il pagamento | `req_status` 2, `mess` diverso da 105 | «Errore» dopo circa 5 s |
| la VNE cade a metà pagamento | timeout sullo stato | «Errore» dopo circa 20 s; «Annulla» accetta il parziale: i soldi restano nella VNE |

«Annulla» è acceso solo finché il cliente non ha messo soldi, o dopo un errore. «Restituisci» solo con
`inserted` fra 0 e `amount` e lo stato `pending` o `notCompleted`.

## Le richieste che Giano non usa

`AutomaticCashProtocol` sa mandare anche 10, 11, 12 (prelievo), 32 (quantità caricate), 50, 51, 52, 53
(svuotamento), 55 (pannello), 60 (chiusura), 65 (rimborso), 70, 71, 72, 73 (elenchi), 80 (menu), 81 (arresto),
90, 91 (configurazione). Nessuno le chiama, nemmeno la finestra di test. PayBoxMock risponde
`{"tipo":N,"req_status":2,"mess":101}`. Le 32, 90 e 91 Giano le scrive con la virgola prima della graffa finale
(`"refill": {"cassette_refill_1" : 5, }`): non è JSON stretto, PayBoxMock le legge lo stesso.

## Cosa è certo e cosa è dedotto

**Certo**, perché è nel codice di Giano: l'URL, il trasporto, ogni richiesta che Giano manda (byte per byte), i
campi che legge, i loro tipi, cosa succede se mancano, le stringhe degli stati, i codici, i tempi (3 s, 500 ms, 5
tentativi), e come la finestra reagisce a ogni risposta.

**Dedotto**, cioè scelto da PayBoxMock dove Giano non vincola (da confermare sulla VNE vera):

1. L'**id** è un numero intero progressivo e nelle risposte è un numero. Che sia un numero è quasi certo (Giano lo
   manda senza virgolette nella richiesta 2), che la VNE lo scriva come numero e non come stringa no: a Giano vanno
   bene tutti e due.
2. **`mess` manca** nelle risposte riuscite. La VNE potrebbe mandare 0 o null: per Giano è uguale.
3. **`payment_status` nello stato**: 2 se `pending`, 3 per `notCompleted` e per `returned` incompleto, 1 per gli
   altri stati chiusi. Giano lo legge ma non lo usa.
4. **«Restituisci» con soldi da rendere** risponde `payment_status` 2 e il pagamento diventa `returned` quando la
   macchina ha finito. Se la VNE vera rispondesse subito 1, Giano non vedrebbe mai una resa incompleta («Cifra non
   disponibile»), che però il documento del bugfix elenca: quindi è probabile che risponda 2.
5. Mentre **dà il resto**, il pagamento resta `pending` con `inserted` maggiore di `amount` (1,5 s per default):
   Giano prevede questo stato («Ritirare il resto...»).
6. **`notCompleted` chiude il pagamento**: non è più in sospeso e se ne può chiedere un altro.
7. **Il cliente che annulla sulla VNE**: `deleted`, o `returned` se aveva messo soldi.
8. **`pending_list`**: chiavi `"0"`, `"1"`, ...; valori gli id.
9. **Le risposte d'errore**: `tipo`, `req_status` 2 e `mess`; per la 3 anche `payment_status` 3; per la 2 nient'altro,
   quindi Giano la tratta come un errore di comunicazione. Id sconosciuto: 104. Annullo di un pagamento già chiuso o
   che sta dando il resto: 107. Pagamento durante il refill: 103. Le richieste errate tornano sempre con HTTP 200.
10. **Allarmi** calcolati sulle quantità: cassetto vuoto 2, sotto il minimo 1; moneta non riciclata 3, a zero 2,
    sotto il minimo 1.
11. **`stacker`** (riciclatore e hopper) è il totale in centesimi; `detailNotesStacker` ha tutti i tagli da 5 a
    500 €, anche a zero.
12. La **versione** è un testo libero (`PayBoxMock 1.0`, cambiabile nella finestra).

## Come confermare le parti dedotte

Il log di Giano scrive le risposte vere della VNE: `ACP, Answer: "..."` per le richieste 1, 2, 3, 5, 20, 30, 31,
40, 41 (non per la 82, che ha le righe di log commentate). Dal cliente tedesco basta un giorno di log per vedere
il tipo dell'id, `mess` nelle risposte riuscite, lo stato mentre la VNE dà il resto, la risposta alla 3 con
`tipo_annullamento` 2 e la `pending_list` vuota. Se qualcosa non torna, si corregge PayBoxMock e questo capitolo.

## Cose di Giano viste leggendo il codice (non corrette: Giano non si tocca da qui)

- **Il cliente annulla sulla VNE dopo aver messo soldi**: lo stato diventa `returned`, Giano continua a
  interrogare, «Annulla» è spento (ci sono soldi), «Restituisci» pure (lo stato non è `pending`) e OK non si
  accende: la finestra resta senza pulsanti. È già scritto nel capitolo 6 del documento del bugfix («da vedere sulla
  VNE vera»); con PayBoxMock lo si vede col pulsante «Il cliente annulla». Si esce facendo fallire 5 volte lo stato
  («Caduta della VNE», circa 20 s): Giano mostra «Errore» e riaccende «Annulla»; poi «La VNE torna su» e «Annulla».
- **«Restituisci» con un errore di comunicazione blocca la finestra** (visto il 30/11/2026, ancora così in
  `4d3ee8a1`): se la richiesta 5 o la 3 di `HandlePartialPaymentReturn` lancia un'eccezione (VNE che non risponde,
  connessione chiusa), il `catch` mostra «Errore» e riaccende «Annulla», ma esce con `return` senza rimettere
  `isBusy = false`. «Annulla» (`HandleOperationCancelled`) aspetta allora `while (isBusy)` per sempre, e così il
  thread dello stato: la finestra si chiude solo chiudendo Giano. C'è dal primo commit (anche nella 2.2.0); basta
  `isBusy = false;` prima del `return`. Con PayBoxMock: Guasti → «Chiude al prossimo annullo (3)», 10 € su 20,
  «Restituisci» in Giano. Segnalato alla sessione di GianoITA.
- **Dopo «Restituisci» Giano aspetta solo `returned`**: se la VNE chiudesse il pagamento in un altro modo
  (`deleted`, `partial`, `completed`), il ciclo non finirebbe mai.
- **Un pagamento rifiutato** (`mess` diverso da 105) fa interrogare a Giano lo stato di un id null, 5 volte.
