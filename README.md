# PayBoxMock

Simulatore desktop della cassa automatica **VNE «Pay Box»**, per provare Giano senza la macchina vera.
Giano le parla in REST (POST con JSON su `http://<IP>/selfcashapi/`); PayBoxMock risponde come la VNE, e il cliente
che infila i contanti sei tu, dalla finestra. C#, .NET 8, WinForms.

Il protocollo, ricavato dal codice di Giano, con cosa è certo e cosa è dedotto: [doc/protocollo-vne.md](doc/protocollo-vne.md).

| Progetto | Contenuto |
|---|---|
| `src/PayBoxMock` | la finestra: il cliente, le giacenze, l'erogatore, i guasti, lo storico, il traffico |
| `src/PayBoxMock.Core` | il motore della VNE (pagamenti, resto, giacenze), il server HTTP su http.sys, il registro del traffico |
| `test/ClienteGiano` | client di prova su .NET Framework 4.7 compilato con i file **veri** del protocollo di Giano |
| `test/PayBoxMock.Prova` | collaudo automatico: tutti i casi, con ClienteGiano |
| `tools/genera-icona.ps1` | rigenera l'icona da `src/PayBoxMock/Icona/PayBoxVne.png` |

## Avvio

Serve il runtime desktop di .NET 8 (c'è). Da Visual Studio: `PayBoxMock.slnx`, progetto `PayBoxMock`, F5.
Da riga di comando:

```powershell
dotnet build PayBoxMock.slnx
```

```powershell
dotnet run --project src/PayBoxMock
```

L'eseguibile è `src/PayBoxMock/bin/Debug/net8.0-windows/PayBoxMock.exe` (con PayBoxMock aperto la compilazione
Debug non riesce a sovrascriverlo: prima si chiude). Argomenti facoltativi:
`--prefisso <prefisso>` (per una volta, senza salvarlo) e `--non-avviare` (il server parte col pulsante «Avvia»).

## La porta 80 e la prenotazione dell'indirizzo

Giano chiama la VNE **sempre** su `http://<IP>/selfcashapi/`, porta 80 (443 con https): la porta non si configura.
Sul PC dell'ufficio la 80 è di IIS (`DefaultAppPool`, registrato su `http://*:80/`), e un socket normale lì prende
WinError 10013. PayBoxMock quindi non apre un socket: ascolta con **http.sys** (`HttpListener`) sul prefisso
`http://+:80/selfcashapi/`. Il `+` vince sull'`*` di IIS solo per quel percorso: il resto della porta 80 resta a
IIS. Provato il 30/11/2026: `http://127.0.0.1/` risponde IIS, `http://127.0.0.1/selfcashapi/` risponde PayBoxMock.

Windows però lascia ascoltare su un prefisso solo chi ha la **prenotazione** dell'indirizzo, oppure un programma
avviato come amministratore. La prenotazione si fa **una volta sola** e resta anche dopo il riavvio del PC; da lì
PayBoxMock si apre da utente normale. Due strade.

**1. Dal pulsante.** Senza prenotazione, all'avvio compare l'avviso giallo «Accesso negato» con il pulsante
**«Registra l'indirizzo (una volta sola)»**; c'è anche nella barra in alto, «Prenotazione ▾» → «Registra
l'indirizzo». Windows chiede i permessi di amministratore (Controllo dell'account utente), PayBoxMock lancia
`netsh http add urlacl` per l'utente di Windows con cui è aperto e riavvia subito il server. Se la richiesta dei
permessi viene annullata, o netsh non riesce, l'avviso mostra il comando da lanciare a mano. Se l'indirizzo è già
prenotato per un altro utente, PayBoxMock chiede prima se sostituire la prenotazione.

**2. A mano**, da un PowerShell aperto **come amministratore**, con lo stesso utente che userà PayBoxMock (il
comando con il nome già scritto lo copia anche «Prenotazione ▾» → «Copia il comando da lanciare a mano»):

```powershell
netsh http add urlacl url=http://+:80/selfcashapi/ user="$env:USERDOMAIN\$env:USERNAME"
```

Per toglierla: «Prenotazione ▾» → «Togli la prenotazione» (di nuovo con i permessi di amministratore), oppure a mano:

```powershell
netsh http delete urlacl url=http://+:80/selfcashapi/
```

«Prenotazione ▾» → «Mostra chi ha la prenotazione» dice per quale utente è prenotato l'indirizzo, senza chiedere
permessi; tutte le prenotazioni del PC:

```powershell
netsh http show urlacl
```

«Riavvia come amministratore» (nella barra, se PayBoxMock non è già da amministratore) resta per una prova al volo:
non serve la prenotazione, ma i permessi li chiede a ogni avvio. Se un altro programma ascolta già sullo stesso
prefisso (per esempio un altro PayBoxMock aperto), l'avviso dice «già in uso» e la prenotazione non c'entra.

Il prefisso si cambia nella barra in alto. **`http://+:80/Temporary_Listen_Addresses/selfcashapi/`** («Prefisso di
prova») non chiede prenotazioni, perché Windows lo riserva a tutti: va bene per il collaudo e per ClienteGiano, non
per Giano, che il percorso non lo cambia.

Https: Giano con https chiama la porta 443 e accetta qualunque certificato. Per simularlo servirebbe un certificato
legato alla 443 con `netsh http add sslcert` e il prefisso `https://+:443/selfcashapi/`: non è previsto, in Giano
si lascia https spento.

## Configurare Giano

1. Amministratore: fra l'hardware registrato una «VNE Automatic Cash» **in uso**.
2. Hardware → Pay Box: IP `127.0.0.1` (o l'IP di questo PC, se Giano gira su un altro), **https spento**.
   Riavviare Giano se lo chiede.
3. Prova: Hardware → Pay Box → «Test VNE Automatic Cash», richiesta della versione: risponde `PayBoxMock 1.0`. Nel
   traffico di PayBoxMock compare la richiesta `{ "tipo": 82 }`.
4. Da un altro PC: serve la porta 80 aperta nel firewall di Windows di questo PC (con IIS di solito lo è già).

Finché la VNE è in uso, i conti in contanti dell'asporto e, dalla 2.3.1, la vendita e la ricarica dei buoni in
contanti dall'Asporto aprono la finestra «Pagamento con Pay Box» e aspettano PayBoxMock.

## La finestra

- **A sinistra, il cliente davanti alla VNE**: il pagamento chiesto da Giano (da pagare, inserito, mancante,
  resto), una fascia con lo stato come lo legge Giano, le banconote e le monete, l'importo libero, «Importo giusto»,
  «Il cliente annulla», «Chiudi come partial». I contanti si accettano solo con un pagamento in attesa (o in refill).
- **Giacenze**: hopper delle monete, quattro cassetti del riciclatore, stacker. Il resto esce solo dall'hopper
  (monete «Riciclate») e dai cassetti; lo stacker raccoglie il resto e non dà resto. Le quantità si cambiano a mano;
  «Piena», «Vuota (niente resto)», «Poche monete (3,89 €)», «Svuota gli stacker».
- **Erogatore e risposte**: quanto ci mette la VNE a dare il resto o a restituire (1,5 s), il limite dell'erogatore,
  la versione, l'id del prossimo pagamento.
- **Guasti**: nessuna risposta, ritardo, `req_status` 2 con il `mess` scelto, HTTP 500, connessione chiusa, JSON
  malformato; a tutte le richieste o a un tipo solo, per una volta o finché non lo si toglie; anche «la VNE esegue
  comunque la richiesta, si perde solo la risposta». Scorciatoie per i casi soliti, fra cui la **caduta della VNE**.
- **Storico**: i pagamenti della sessione e come si sono chiusi.
- **In basso, il traffico**: richiesta di Giano (RX, blu) e risposta (TX, nero) in JSON con l'ora, le azioni del
  cliente, gli errori. «Finestra log» apre il traffico in grande, con filtri e ricerca; «nascondi stato (2) e
  versione (82)» toglie le richieste di routine (Giano chiede lo stato ogni mezzo secondo). Il file è in
  `%LOCALAPPDATA%\PayBoxMock\logs`, uno al giorno.

Passando col mouse su un pulsante compare cosa succede se lo premi e cosa fa Giano; sui pulsanti spenti anche perché
sono spenti. I testi sono tutti in `src/PayBoxMock/MainForm.Suggerimenti.cs`.

Impostazioni, giacenze e prossimo id si salvano alla chiusura in `%LOCALAPPDATA%\PayBoxMock\impostazioni.json`.

## I casi

| caso | come si ottiene | cosa vede Giano |
|---|---|---|
| pagato giusto | «Importo giusto», o i pezzi che fanno l'importo | «Pagamento completato», chiude da solo |
| pagato con resto | un pezzo più grande del dovuto | «Ritirare il resto...» per 1,5 s, poi «Pagamento completato» |
| resto non disponibile | giacenze «Vuota» o «Poche monete», o l'erogatore limitato; poi più del dovuto | «Resto non disponibile» e la cifra che manca, solo OK (`notCompleted`) |
| «Restituisci» con monete sufficienti | meno del dovuto, poi «Restituisci» in Giano | «Pagamento annullato» (`returned`, `rest` = inserito) |
| «Restituisci» con monete insufficienti | come sopra, con l'erogatore limitato (anche a 0) o con i pezzi finiti nello stacker: con le giacenze «Vuota» una banconota da 100 € va nello stacker | «Cifra non disponibile» e la differenza, solo OK (`returned`, `rest` < inserito) |
| «Annulla» prima di inserire soldi | «Annulla» in Giano | «Pagamento annullato» (`deleted`) |
| il cliente annulla dalla macchina | «Il cliente annulla» | `deleted`; con soldi inseriti `returned` e la finestra di Giano resta senza pulsanti accesi (difetto di Giano, vedi il protocollo) |
| un secondo pagamento con uno aperto | un pagamento aperto qui, un secondo da Giano (o da un'altra cassa) | «In coda...» (`mess` 105) finché il primo non si chiude |
| nessuna risposta (timeout) | Guasti → «nessuna risposta» | dopo 3 s «Errore» sul pagamento; sullo stato ritenta 5 volte, «Errore» dopo circa 20 s |
| `req_status` 2 con un `mess` | Guasti → «Rifiuta il prossimo pagamento (mess 102)» o su misura | sul pagamento «Errore» dopo circa 5 s |
| HTTP 500 | Guasti → «HTTP 500 al prossimo stato» o su misura | un errore isolato sullo stato non si vede (Giano ritenta) |
| caduta a metà pagamento | Guasti → «Caduta della VNE», poi «La VNE torna su» | «Errore» dopo circa 20 s; «Annulla» lascia i soldi nella VNE (`partial`) |
| pagamento creato ma risposta persa | Guasti → «Prossimo pagamento creato ma senza risposta» | «Errore»; al pagamento dopo Giano annulla quello rimasto in sospeso |

La scheda «Erogatore e risposte» ripete questa tabella; la scheda «Guasti» dice cosa fa Giano a ogni guasto.
Le prove della vendita dei buoni sono nel capitolo 8 di `BUGFIX-VNE-VENDITA-BUONI-CONTANTI.md` (GianoITA, branch
`bugfix/vne-vendita-buoni`): con PayBoxMock si possono fare in ufficio anche quelle del capitolo 8.2.

## Il collaudo automatico

```powershell
dotnet run --project test/PayBoxMock.Prova
```

Il motore e il server girano dentro il collaudo, sul prefisso di prova (non serve la prenotazione); il cliente lo
fa il collaudo, le richieste le manda **ClienteGiano**, un client su .NET Framework 4.7 compilato con
`AutomaticCashProtocol.cs`, `RestClient.cs` e `Common/*.cs` presi così come sono dal checkout di GianoITA, con il
Newtonsoft.Json 6.0 di Giano. Stesse richieste, stesso `HttpWebRequest`, stessa lettura delle risposte: se una
risposta non va bene per Giano, il collaudo lo vede. L'unica differenza è il percorso, cambiato per riflessione in
`/Temporary_Listen_Addresses/selfcashapi/`.

Il 30/11/2026: **135 verifiche su 135**, in meno di un minuto (la caduta a metà pagamento ne prende 20, come in
Giano).
Il traffico completo finisce in `test/PayBoxMock.Prova/bin/Debug/net8.0/collaudo-*.log`.

ClienteGiano cerca GianoITA in `..\Programmi_x_Claude\GianoITA` rispetto alla cartella di PayBoxMock; altrove
si indica con `-p:GianoDir=<cartella>`. Senza GianoITA la soluzione compila lo stesso, con un avviso, e il collaudo
non parte.

ClienteGiano si usa anche a mano, contro PayBoxMock o contro una VNE vera:

```powershell
test\ClienteGiano\bin\Debug\net47\ClienteGiano.exe --url http://127.0.0.1/selfcashapi/ "versione; sospesi; cassa"
```

```powershell
test\ClienteGiano\bin\Debug\net47\ClienteGiano.exe --help
```

## L'icona

È l'immagine della VNE di Adamo (`src/PayBoxMock/Icona/PayBoxVne.png`). Il file `.ico`, con le misure da 16 a 256,
lo genera `tools/genera-icona.ps1`: se cambia l'immagine si rilancia lo script.

```powershell
powershell -ExecutionPolicy Bypass -File tools\genera-icona.ps1
```

## Limiti

- Un pagamento alla volta, come la VNE (il secondo riceve `mess` 105).
- Le richieste che Giano non usa (prelievi, svuotamenti, chiusure, configurazione...) ricevono `req_status` 2,
  `mess` 101.
- Https non simulato.
- Le risposte che Giano non vincola sono scelte di PayBoxMock: l'elenco è nel capitolo «Cosa è certo e cosa è
  dedotto» del protocollo, con il modo di confermarle dai log di Giano dal cliente.
