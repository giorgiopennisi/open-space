# Dati e privacy / Data and privacy

## Italiano

Open Space 2.0 usa i programmi ufficiali installati sul PC. Google Antigravity, OpenAI Codex e Claude Code gestiscono le rispettive sessioni. Open Space non gestisce un servizio cloud proprio. La CLI scelta può inviare al fornitore messaggi, file, risultati degli strumenti e contenuti dello schermo, secondo le impostazioni del servizio e dell’account.

**Accesso completo è attivo al primo avvio, anche dopo l’aggiornamento dalla 1.x.** Durante un compito il provider può utilizzare comandi e file con i diritti dell’utente Windows senza conferme in Open Space. Anche il testo di pagine e documenti può influenzare il modello. Valuta l’uso di una macchina virtuale isolata.

### Schermo e voce

- **Schermo su richiesta** consente all’agente di richiedere la vista selezionata durante il compito. All’avvio è selezionato il primo monitor disponibile. L’indicatore compare prima della lettura e rimane fino al termine del compito. Disattiva questa opzione in **Schermo** per impedire l’acquisizione su richiesta tramite MCP.
- **Cattura dopo ogni azione** è indipendente e inizialmente disattivata. Quando è attiva, gli strumenti MCP possono allegare anche un’immagine dopo un’azione. Per escludere tutte le catture MCP disattiva entrambe le funzioni.
- L’elenco delle finestre può rivelare i titoli anche a cattura disattivata. Un’immagine del monitor può includere contenuti di altre app. Usa una singola finestra e chiudi documenti, notifiche o altri contenuti riservati. Le limitazioni MCP non coprono gli strumenti nativi dei provider.
- La dettatura usa il riconoscimento vocale di Windows. Le frasi riconosciute possono avviare operazioni o correggerle durante l’esecuzione.

### Dati locali

Le preferenze in `%LOCALAPPDATA%\OpenSpace\settings.json` includono tema, lingua, modello per provider, accesso, lettura su richiesta, directory di lavoro, app escluse, limite di passi e opzione di telemetria di Antigravity. L’interruttore passa `--disable-telemetry` ad `agy acp`.

Il registro `%LOCALAPPDATA%\OpenSpace\logs\actions.jsonl` può contenere nomi e titoli di finestre, orari, azioni, esiti ed errori. Open Space filtra alcuni formati di segreti, registra la lunghezza del testo digitato e non salva immagini nel registro. Rivedi il report prima di condividerlo. **Svuota registro** riguarda il registro locale. Le esportazioni Markdown, i dati conservati dalle CLI e la cronologia dei servizi restano separati.

## English

Open Space 2.0 uses the official local CLIs. The selected provider can receive prompts, file contents, tool results and screenshots under your account settings. Open Space operates no cloud service of its own.

**Full access** is enabled initially, including upgrades from 1.x. When you send a task, the CLI can run commands and modify files under your Windows account without Open Space confirmation. Use an isolated environment for untrusted content.

**Screen on demand** lets the agent request images or UI text from the selected view during a task, initially the first display. An indicator appears before the first read and remains until the task ends. Automatic capture after each action is a separate option, initially off. Disable both in **Screen** to prevent MCP captures. Window lists can still reveal titles. A display can include other apps. MCP limits do not govern native provider tools. Windows dictation may send recognized speech as a task or correction.

Preferences and a filtered activity log are stored under `%LOCALAPPDATA%\OpenSpace\`. The log may contain window titles, action metadata and errors. It records text lengths and omits screenshots. Check exported reports before sharing. Clearing the app log leaves exports, CLI files and provider history untouched.
