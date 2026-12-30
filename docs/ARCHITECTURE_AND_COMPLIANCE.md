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

In accesso completo, prima di ogni chiamata MCP il processo verifica la presenza di un turno attivo tramite la pipe dell’utente. Il primo accesso a `capture_screen`, `capture_window` o `get_ui_tree` attiva l’indicatore. La modalità `on-demand` omette il PNG dopo le azioni. La modalità `enabled` include il PNG quando disponibile.

## Progetti della soluzione

| Progetto | Responsabilità |
|---|---|
| `OpenSpace.Safety` | Modalità desktop FullAccess, Supervised e Guided, MCP standalone supervisionato, blocklist app vietate, rilevamento elevazione/UAC, verifica che Open Space non sia eseguito come amministratore, limitatore di passi, stop di emergenza, wrapping anti-prompt-injection, canale di conferma Named Pipe (`fail-closed`), registro azioni redatto, localizzazione IT/EN condivisa. |
| `OpenSpace.Mcp` | Server MCP stdio (`2024-11-05` / `2025-03-26`) usabile sia da `OpenSpace.App` sia in modo autonomo (es. dentro T3 Code). Strumenti: `list_targets`, `capture_screen`, `capture_window`, `list_windows`, `get_ui_tree`, `click`, `double_click`, `right_click`, `move_mouse`, `drag`, `type_text`, `press_hotkey`, `scroll`, `open_app`. Usa `Windows.Graphics.Capture`, `SendInput` e `UI Automation`. Il fallback GDI si applica alla cattura di un monitor intero. |
| `OpenSpace.Providers` | Client per i programmi ufficiali non modificati: `GoogleAntigravityProvider` (`agy acp` + `--login`), `CodexAppServerProvider` (`codex app-server` v1/v2 JSON-RPC), `ClaudeCodeProvider` (`claude --print --input-format stream-json --output-format stream-json --mcp-config`), detector/installer guidato e modelli. |
| `OpenSpace.App` | App desktop WinUI 3 unpackaged (.NET 10, `WindowsPackageType=None`), chat streaming, pannello account, selettore schermo/finestra, finestra indicatore sempre visibile (`TopMost`) durante la cattura, conferme opzionali per azioni MCP e richieste native supportate, dettatura vocale + correzioni live + stop vocale, scorciatoia globale (`RegisterHotKey`), registro azioni, impostazioni privacy/lingua/limiti. |

## Sessioni dei provider

| CLI ufficiale | Accesso completo | Altre modalità |
|---|---|---|
| Google Antigravity | `agy acp --stdio --dangerously-skip-permissions` | `agy acp --stdio` con richieste ACP interattive |
| OpenAI Codex | `approvalPolicy=never` per thread e turni, `sandbox=danger-full-access` per il thread | `on-request` e `workspace-write` |
| Claude Code | `--permission-mode bypassPermissions` con `stream-json` | `--permission-mode default` |

La modalità è configurata per la sessione del processo avviato da Open Space. Un cambio di modalità chiude la sessione. L’app non modifica le impostazioni globali delle CLI e non accetta termini a nome dell’utente. I provider possono imporre ulteriori restrizioni. Il limite di passi e l’elenco delle app escluse riguardano il server MCP.

- **Google** avvia `agy acp --login` e inoltra il codice temporaneo su stdin. La lista dei modelli arriva da `agy models`. L’opzione di telemetria è indipendente dalla modalità di accesso. [Agent Client Protocol](https://agentclientprotocol.com/)
- **OpenAI** usa `codex app-server --stdio` per accesso, modelli, thread, turni, interruzione e correzioni. [Codex App Server](https://developers.openai.com/codex/app-server/)
- **Claude** usa il programma ufficiale installato e autenticato separatamente. La verifica locale legge solo il campo `loggedIn` di `claude auth status --json`. Non esiste un login Claude.ai personalizzato. [Claude Code CLI](https://code.claude.com/docs/en/cli-reference)

## Distribuzione

I pacchetti distribuiscono Open Space e il suo server MCP. Le CLI dei provider restano installazioni separate. Verificare i termini applicabili al proprio account e alla propria organizzazione. Il supporto tecnico di una CLI non implica un’affiliazione con il fornitore.
