# Informativa sulla privacy / Privacy Notice

## Italiano

### Principi
- **Open Space non ha server cloud propri**, non raccoglie telemetria propria e non rivende dati.
- **Nessuna chiave API e nessun token gestito da Open Space**: l'accesso avviene esclusivamente tramite i programmi ufficiali dei fornitori (`agy`, `codex`, `claude`), che conservano localmente i propri token secondo le regole di ciascun fornitore.

### Dove vanno le schermate e il testo
Quando consenti la cattura dello schermo:
1. Le immagini dello schermo o della finestra scelta e il testo estratto via UI Automation vengono restituiti dal server MCP locale all'agente ufficiale selezionato (**Google Antigravity**, **OpenAI Codex** o **Anthropic Claude Code**).
2. L'agente ufficiale invia tali schermate e messaggi al **cloud del fornitore scelto**, secondo l'informativa privacy e i termini del tuo account.
3. **Avviso Google Antigravity**: Antigravity può utilizzare le interazioni per migliorare i prodotti; puoi **disattivare questa opzione nelle impostazioni** del tuo account/CLI (`--disable-telemetry` ove supportato da `agy` e nelle impostazioni Google/Antigravity). Open Space espone un interruttore dedicato per passare `--disable-telemetry` ad `agy acp`.
4. **Dati sensibili**: l'elenco delle app vietate blocca password manager, app bancarie/wallet e terminali, ma resta responsabilità dell'utente non condividere finestre con dati sensibili (es. email private, documenti sanitari, codici 2FA).

### Dati salvati localmente
- Preferenze UI (lingua, limite di passi, modalità cattura, flag conformità Claude, stato telemetria `agy`).
- **Registro delle azioni** (`%LOCALAPPDATA%\OpenSpace\logs\actions.jsonl`): data/ora, nome azione, app/titolo sintetico, decisione di sicurezza e risultato. **Non salva password, token, codici di login o screenshot grezzi.**

### Conservazione e cancellazione
Puoi svuotare il registro azioni direttamente dall'app oppure eliminare la cartella `%LOCALAPPDATA%\OpenSpace\`.

---

## English

### Principles
- **Open Space operates no cloud servers of its own**, collects no first-party telemetry, and never sells data.
- **No API keys or copied tokens**: authentication is performed solely inside each provider's unmodified official executable (`agy`, `codex`, `claude`).

### Where Screenshots and Text Go
When you enable screen sharing:
1. Captured PNG images and UI Automation snippets are returned by the local MCP server to your selected official agent (**Google Antigravity**, **OpenAI Codex**, or **Anthropic Claude Code**).
2. That official agent transmits them to the **selected provider's cloud** under your account's terms and privacy policy.
3. **Google Antigravity notice**: Antigravity may use interactions to improve Google products; you can disable this in your account/CLI settings. Open Space includes a toggle to pass `--disable-telemetry` when launching `agy acp`.
4. Open Space blocks password managers, banking apps, and terminals, and saves only redacted local action logs (no passwords, tokens, login codes, or raw screenshots) under `%LOCALAPPDATA%\OpenSpace\`.
