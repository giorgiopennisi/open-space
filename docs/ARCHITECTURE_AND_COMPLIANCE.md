# Architettura e conformità fornitori

## Flusso architetturale

```text
┌─────────────────────────┐
│    OpenSpace.App        │  WinUI 3 (.NET 10): chat, login, schermo,
│    Interfaccia utente   │  indicatore cattura, conferme, voce, Stop
└───────────┬─────────────┘
            │
            ▼
┌─────────────────────────┐       ┌─────────────────────────┐
│   OpenSpace.Providers   │◄─────►│  Cloud del fornitore    │
│  agy / codex / claude   │       │  (account dell'utente)  │
└───────────┬─────────────┘       └─────────────────────────┘
            │ MCP (stdio JSON-RPC 2.0)
            ▼
┌─────────────────────────┐
│     OpenSpace.Mcp       │◄──────┐
│  Schermo, mouse, testo  │       │ Policy, blocklist, conferme,
└───────────┬─────────────┘       │ anti-UAC, anti-injection, log
            │                     │
            ▼                     │
┌─────────────────────────┐       │
│        Windows          │  ┌────┴──────────────────┐
│ WGC, SendInput, UIA     │  │   OpenSpace.Safety    │
└─────────────────────────┘  └───────────────────────┘
```

Open Space **non chiama mai direttamente le API dei modelli**: parla con il programma ufficiale del fornitore e gli espone un server MCP locale (`OpenSpace.Mcp`) per osservare lo schermo e interagire con Windows.

Dopo ogni azione eseguita con successo, `OpenSpace.Mcp` restituisce automaticamente una nuova schermata PNG (contenuto `image` base64 MCP) insieme al riepilogo dell'azione e agli elementi UI rilevanti (incapsulati come contenuto non fidato).

## Progetti della soluzione

| Progetto | Responsabilità |
|---|---|
| `OpenSpace.Safety` | Modalità `Supervised` obbligatoria all'avvio, blocklist app vietate, rilevamento elevazione/UAC, verifica che Open Space non sia eseguito come amministratore, limitatore di passi, stop di emergenza, wrapping anti-prompt-injection, canale di conferma Named Pipe (`fail-closed`), registro azioni redatto, localizzazione IT/EN condivisa. |
| `OpenSpace.Mcp` | Server MCP stdio (`2024-11-05` / `2025-03-26`) usabile sia da `OpenSpace.App` sia in modo autonomo (es. dentro T3 Code). Strumenti: `list_targets`, `capture_screen`, `capture_window`, `list_windows`, `get_ui_tree`, `click`, `double_click`, `right_click`, `move_mouse`, `drag`, `type_text`, `press_hotkey`, `scroll`, `open_app`. Usa `Windows.Graphics.Capture`, `SendInput` e `UI Automation`. Il fallback GDI si applica alla cattura di un monitor intero. |
| `OpenSpace.Providers` | Client per i programmi ufficiali non modificati: `GoogleAntigravityProvider` (`agy acp` + `--login`), `CodexAppServerProvider` (`codex app-server` v1/v2 JSON-RPC), `ClaudeCodeProvider` (`claude --print --input-format stream-json --output-format stream-json --mcp-config`), detector/installer guidato e modelli. |
| `OpenSpace.App` | App desktop WinUI 3 unpackaged (.NET 10, `WindowsPackageType=None`), chat streaming, pannello account, selettore schermo/finestra, finestra indicatore sempre visibile (`TopMost`) durante la cattura, dialog di conferma per azioni MCP **e** richieste di approvazione native degli agenti (file/comandi), dettatura vocale + correzioni live + stop vocale, scorciatoia globale (`RegisterHotKey`), registro azioni, impostazioni privacy/lingua/limiti. |

## Conformità per fornitore

Ricontrollare i termini di ciascun fornitore **prima di ogni release**:

1. **Google (Antigravity / `agy acp`)**
   - Consentito un client di terzi sopra il programma ufficiale non modificato via ACP con server MCP aggiuntivi.
   - Vietato estrarre o riutilizzare i token fuori da `agy` e vietato condividere account.
   - Flusso login: avvia `agy acp --login`, apre il browser Google, l'utente incolla il codice in Open Space che lo scrive su `stdin` di `agy`.
   - Modello predefinito per account gratuiti: `Helium`; mostra dinamicamente anche gli altri modelli offerti (es. `Hydrogen`).
   - Impostazione telemetria: passa `--disable-telemetry` quando l'utente disattiva l'uso delle interazioni per migliorare i prodotti.
   - Le conferme native ACP usano le opzioni valide per una singola azione. [Agent Client Protocol](https://agentclientprotocol.com/)

2. **ChatGPT (Codex / `codex app-server`)**
   - Usa `codex app-server --stdio`, interfaccia ufficiale progettata per client di terzi.
   - Gestisce `initialize`, `account/read`, `account/login/start`, `model/list`, `thread/start`, `turn/start`, `turn/steer` (per correzioni vocali o scritte live!), `turn/interrupt` e richieste di approvazione `item/commandExecution/requestApproval` e `item/fileChange/requestApproval`.
   - Nota: sul piano gratuito le fonti non concordano sulla disponibilità continua; l'app mostra chiaramente eventuali errori di piano/quota restituiti da Codex.

3. **Claude (Claude Code / `claude`)**
   - Un'app di terzi **non può** offrire un proprio login `Claude.ai`.
   - L'integrazione usa esclusivamente `claude` ufficiale non modificato, già autenticato dall'utente, ed è **disabilitata di default** finché l'utente non conferma esplicitamente il gate di conformità Anthropic (e il maintainer ha verificato il via libera di Anthropic prima della pubblicazione pubblica).
   - Non usa mai `--dangerously-skip-permissions`.
   - Le risposte parziali e i messaggi completi di Claude Code sono elaborati come parti della stessa risposta. [Riferimento ufficiale della CLI](https://code.claude.com/docs/en/cli-reference)
