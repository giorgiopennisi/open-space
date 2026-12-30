# Open Space 2.0 · Guida utente / User guide

## Italiano

### Prima di inviare un’attività

Avvia l’app come utente Windows standard. In **Account** controlla che la CLI ufficiale sia installata e che l’accesso sia attivo. Google usa `agy acp --login` con un codice temporaneo. ChatGPT usa il flusso di accesso del server Codex. Per Claude esegui `claude auth login` nel programma ufficiale e scegli **Verifica Claude Code**. Gli eventuali passaggi nel browser si svolgono nel browser di sistema.

Nella barra superiore scegli fornitore e modello. L’app ricorda l’ultima selezione manuale per ciascun provider. Si può cambiare fornitore a compito concluso. Il cambio chiude la sessione precedente. La trascrizione visibile non viene trasferita al nuovo fornitore.

### Accesso e limiti

| Modalità | Operazioni MCP | Provider |
|---|---|---|
| **Accesso completo** | Controllo automatico dell’attività in corso. Nessun dialogo di conferma. | Le CLI ricevono le opzioni di accesso completo per la sessione. Possono eseguire comandi, modificare file e usare la rete. |
| **Guidata** | Spostamento e scorrimento automatici. Conferme per le azioni sensibili. | Open Space mostra le richieste interattive supportate da Google e Codex. Claude usa la sua modalità predefinita. |
| **Supervisionata** | Ogni azione che modifica il PC richiede conferma. | Come in modalità guidata. |

**La 2.0 parte con Accesso completo anche dopo l’aggiornamento dalla 1.x.** La modalità scelta successivamente rimane memorizzata. L’avviso nella chat mostra la modalità corrente prima dell’invio. Le impostazioni della sessione non sostituiscono le restrizioni di Windows, del servizio o dell’organizzazione. Le esclusioni e il limite di passi valgono per MCP. Un agente può usare i propri strumenti nativi al di fuori di tali limiti. Per lavorare su materiale non fidato usa un ambiente isolato.

### Schermo

Con accesso completo è attivo **Schermo su richiesta**. All’avvio è selezionato il primo monitor disponibile. Prima di inviare il compito puoi scegliere una singola finestra o disattivare la lettura in **Schermo**. Alla prima richiesta di immagine o albero dei controlli compare l’indicatore, che rimane visibile fino alla fine del compito. La vista può essere inviata al provider. Una finestra scomparsa non viene sostituita con l’intero monitor durante un aggiornamento dell’elenco.

L’opzione **Cattura dopo ogni azione** allega automaticamente un’immagine alla risposta degli strumenti MCP che modificano il PC, quando disponibile. Disattivandola si torna alla precedente impostazione di lettura. In modalità guidata e supervisionata lo schermo è inizialmente disattivato. La selezione della vista riguarda la cattura, non il raggio d’azione del mouse o dei comandi nativi.

### Chat e attività

- Le tre azioni rapide compilano la bozza. Puoi modificarla prima di inviarla. Usa **Invio** per inviare e **Maiusc+Invio** per aggiungere una riga.
- **Detta** attiva il microfono Windows. Una frase riconosciuta può avviare un compito. Durante l’esecuzione, parla o usa il campo di correzione. Claude accoda le correzioni al termine del turno.
- **STOP**, **Ctrl+Alt+S** o il comando vocale “ferma” interrompono sessione e dettatura. Le operazioni già effettuate restano valide. Verifica nelle impostazioni che la scorciatoia sia disponibile.
- **Ctrl+N** avvia una nuova chat a compito concluso, azzera i contatori e libera la cronologia visualizzata. Il registro delle attività rimane disponibile.
- Il registro mostra gli ultimi 500 eventi con orari locali. Cerca per azione, app o provider, oppure seleziona **Solo problemi**. L’esportazione Markdown salva gli ultimi 500 eventi, anche quelli nascosti dai filtri, nella cartella Documenti, con orari UTC.

## English

Open Space 2.0 starts with **Full access**, including upgrades from 1.x. Google Antigravity, OpenAI Codex and Claude Code can run commands and modify files with your Windows account’s rights without an Open Space prompt. Before sending your first task, select **Access & limits → Supervised** for per-action MCP prompts or **Guided** for automatic movement and scrolling. Your choice persists. MCP step limits and exclusions do not govern native provider tools. Use an isolated environment for untrusted tasks.

Open **Accounts** to verify the official CLIs. Google and ChatGPT use the provider’s login flow. Sign in to Claude Code using `claude auth login`. The app uses the system browser when needed. Select a provider and model at the top. Each provider remembers its last manually selected model.

**Screen on demand** starts enabled in Full access. It allows the agent to request the selected display or window during a task, initially the first display. An indicator appears on the first read and remains until the task ends. Choose a window or disable on-demand reads in **Screen** before sending a task. Automatic capture after each action is a separate option. Screen selection does not restrict keyboard or mouse input.

Edit a quick draft before sending it. Press **Enter** to send, **Shift+Enter** for a new line and **Ctrl+N** for a new chat. Use the correction field or dictate while the agent is working. **STOP**, **Ctrl+Alt+S** or saying “stop” while listening ends the session and dictation. Completed actions are not undone. **Activity log** can filter the last 500 entries. Markdown export includes all 500 recent events in UTC regardless of the filter.
