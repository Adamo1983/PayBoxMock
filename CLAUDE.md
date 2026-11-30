# PayBoxMock — istruzioni per Claude

Simulatore desktop (C#, .NET 8, WinForms) della cassa automatica **VNE «Pay Box»**: Giano le parla in REST su
`http://<IP>/selfcashapi/` e PayBoxMock risponde come la VNE, mentre l'operatore fa il cliente dalla finestra.
Serve a provare Giano senza la macchina vera, che è dal cliente tedesco.

## Da leggere a inizio sessione

- [README.md](README.md) — avvio, porta 80 e comando urlacl, configurazione di Giano, i casi, il collaudo.
- [doc/protocollo-vne.md](doc/protocollo-vne.md) — il protocollo ricavato dal codice di Giano, con **cosa è certo e
  cosa è dedotto**. Leggerlo prima di toccare `src/PayBoxMock.Core/Protocollo/` e `src/PayBoxMock.Core/Motore/`.

## Regole

- **Il contratto è il codice di Giano** (`GianoITA/Neo/AutomatedPaymentMachines/VneAutomaticCash/` e
  `Neo/Pages/Sales/ExpressTakeaway/AutomatedPaymentWindowVM.cs`). Giano non si tocca da qui: se serve cambiarlo, lo
  si scrive alla sessione che lavora su GianoITA.
- Dopo ogni modifica al motore o al server: `dotnet build PayBoxMock.slnx` (0 errori) e
  `dotnet run --project test/PayBoxMock.Prova` (tutte le verifiche passano). Il collaudo usa ClienteGiano, compilato
  con i file veri del protocollo di Giano: se una risposta non va bene per Giano, fallisce.
- Una scelta nuova dove Giano non vincola la risposta va scritta nel capitolo «Cosa è certo e cosa è dedotto» del
  protocollo.
- L'icona si rigenera con `tools/genera-icona.ps1` da `src/PayBoxMock/Icona/PayBoxVne.png` (l'immagine di Adamo),
  non si ritocca il file `.ico`.
- Il comando `netsh http add urlacl` lo lancia Adamo, da amministratore.

## Convenzioni

- Rispondi in **italiano**; commenti nel codice e messaggi di commit in italiano, come negli altri progetti di Adamo.
- Commit nello stile di GianoITA: `gg/mm/aaaa: PayBoxMock, ...`. Remoti: `github` (spinge su GitHub e sul disco
  `E:`), `HardDiskEsterno` (`E:/git-repos/PayBoxMock.git`). Niente commit né push senza il via di Adamo.
