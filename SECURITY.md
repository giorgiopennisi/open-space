# Security Policy

## Modello di sicurezza

**Il desktop 2.0 usa Accesso completo per impostazione predefinita, anche dopo un aggiornamento dalla 1.x.** I programmi ufficiali possono eseguire comandi e modificare file con i diritti dell’utente senza conferma. La modalità scelta successivamente in **Accesso e limiti** resta memorizzata. Comandi, strumenti esterni e connessioni di rete dei provider non passano necessariamente da MCP.

- Il server MCP standalone parte in modalità supervisionata. Se la conferma è richiesta e il canale non risponde, l’azione viene negata. In accesso completo il server verifica tramite Named Pipe che il desktop abbia un compito attivo prima di ogni chiamata. Senza risposta la chiamata fallisce.
- Per gli strumenti MCP restano attivi il limite di passi, le esclusioni di applicazioni e scorciatoie, il blocco dei campi password e l’arresto in caso di elevazione o UAC. Questi controlli non creano un ambiente isolato.
- La vista selezionata è accessibile su richiesta dell’agente in accesso completo. L’indicatore compare prima della prima lettura. Per i dettagli vedi [privacy](docs/PRIVACY.md).
- Il testo letto con UI Automation viene delimitato come dato non fidato. Alcuni schemi sospetti bloccano le azioni automatiche. Un filtro non può riconoscere tutte le istruzioni ostili. Per contenuti non fidati usa una macchina virtuale isolata.
- **STOP** e **Ctrl+Alt+S** interrompono la sessione e la dettatura. Le azioni già compiute non vengono annullate.
- Le CLI gestiscono le credenziali. Il registro può contenere informazioni riservate, anche dopo il filtraggio. Controlla il contenuto prima di condividerlo.

## Segnalazione di vulnerabilità

Se scopri una vulnerabilità (es. bypass delle conferme, bypass della blocklist, elevazione di privilegi, esecuzione di comandi non approvati, leak di segreti):

1. **Non aprire una issue pubblica.**
2. Usa **GitHub Security Advisories** ("Report a vulnerability") sul repository ufficiale.
3. Includi i passaggi per riprodurre il problema, la versione di Windows, la versione di Open Space e l'eventuale provider coinvolto.

## Secret scanning

Su GitHub attivare obbligatoriamente:
- Secret scanning + Push protection
- Dependabot alerts e security updates
- Branch protection su `main` con CI obbligatoria
