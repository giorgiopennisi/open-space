# Guida utente / User Guide

## Italiano

### 1. Requisiti
- Windows 10 (build 19041+) o Windows 11 (64 bit).
- **Non eseguire Open Space come amministratore.** Per le prime prove si consiglia una macchina virtuale Windows.
- Nessuna chiave API richiesta: si utilizza l'account del fornitore tramite il programma ufficiale.

### 2. Collegare un account

#### Google (Antigravity / `agy acp`)
1. Apri **Account** nella barra laterale e scegli **Google (Antigravity)**.
2. Se `agy` non è presente, clicca **Installa / Trova agy**.
3. Clicca **Accedi con Google**: Open Space avvia `agy acp --login`.
4. Si apre la pagina di accesso Google nel browser.
5. Copia il codice mostrato e incollalo nel campo **Codice di accesso** in Open Space, poi clicca **Invia codice**.
6. Open Space passa il codice direttamente allo standard input di `agy`, che conserva la sessione nel proprio archivio ufficiale.
7. Modello predefinito per account gratuiti: **Helium**. Puoi cambiare modello scegliendo tra quelli restituiti da `agy` (incluso **Hydrogen** se disponibile sul tuo account).

#### ChatGPT (Codex / `codex app-server`)
1. Scegli **ChatGPT (Codex)**.
2. Clicca **Trova codex** o installa Codex CLI tramite il canale ufficiale.
3. Usa il pulsante di accesso per eseguire il flusso ufficiale di Codex (`codex app-server` / `account/login/start`).
4. Verifica nella UI lo stato del piano e i limiti del tuo account (sul piano gratuito la disponibilità può variare in base al fornitore).

#### Claude (Claude Code / `claude`)
> **Nota di conformità**: Open Space **non** offre un proprio login Claude.ai. Usa esclusivamente Claude Code ufficiale non modificato. Prima della distribuzione pubblica di questa integrazione è opportuno ottenere conferma scritta da Anthropic.
1. Attiva la casella di consenso conformità Anthropic nelle impostazioni solo se hai verificato i termini correnti.
2. Accedi autonomamente nel programma ufficiale `claude` dal tuo terminale.
3. Open Space rileverà `claude` e comunicherà in modalità `stream-json` con `--mcp-config`.

### 3. Condividere lo schermo
- La cattura dello schermo è **spenta all'avvio**.
- Scegli **Schermo intero** oppure una **Finestra specifica** e attiva il permesso di visione.
- Per cambiare destinazione, disattiva la cattura, seleziona il nuovo bersaglio e riattivala.
- Quando la cattura è attiva appare un **indicatore rosso sempre visibile** in alto nell'app e un banner compatto sempre in primo piano (`Condivisione schermo attiva — Stop`).
- Dopo ogni azione approvata, l'agente riceve automaticamente una nuova schermata.

### 4. Usare la voce
- Clicca il pulsante **Microfono** (dettatura Windows) per avviare un compito a voce.
- Mentre l'agente lavora puoi dettare o scrivere:
  - una **correzione** (inviata come guida / `turn/steer` su Codex o accodata/reindirizzata sugli altri provider),
  - la parola **«stop» / «ferma» / «fermati» / «cancel»** per arrestare immediatamente l'esecuzione.

### 5. Sicurezza e controllo
- **Modalità supervisionata obbligatoria all'avvio**: ogni clic, digitazione, scorciatoia, scorrimento o apertura app chiede conferma esplicita.
- **App vietate**: password manager, app bancarie/wallet e terminali sono bloccati automaticamente.
- **Finestre amministratore e UAC**: Open Space si ferma subito e ti restituisce il controllo.
- **Stop immediato**: usa il pulsante **STOP** rosso o la scorciatoia globale **`Ctrl+Alt+S`**.
- Dopo STOP puoi inviare una nuova richiesta. Per condividere lo schermo di nuovo, riattiva il permesso nella scheda **Schermo**.
- **Limite di passi**: impostazione predefinita 20 passi per compito (configurabile) per proteggere la quota gratuita.
- **Registro azioni**: esportabile e leggibile nella scheda **Registro**.

---

## English

### 1. Requirements
- Windows 10 (build 19041+) or Windows 11 (x64).
- **Do not run Open Space as Administrator.** Use a Windows VM for initial testing.
- No API keys required: Open Space launches each provider's unmodified official CLI.

### 2. Connecting an Account
- **Google (`agy acp`)**: Find or install `agy`, click **Sign in with Google** (`agy acp --login`), paste the browser verification code into Open Space, and select **Helium** (default for free accounts) or any model returned by `agy` (including **Hydrogen**).
- **ChatGPT (`codex app-server`)**: Connect via Codex's official `app-server` stdio JSON-RPC interface.
- **Claude (`claude`)**: No custom Claude.ai login is offered. Gated behind explicit Anthropic compliance confirmation; sign in directly inside unmodified Claude Code.

### 3. Screen Sharing, Voice, and Safety
- Screen capture is **off by default** and shows a **persistent visible indicator** whenever active.
- Dictation lets you start tasks, send live corrections while the agent runs, and say **"stop"** to halt immediately.
- Open Space always starts in **Supervised** mode, enforces a blocked-apps list (password managers, banking apps, terminals), halts on elevated/UAC windows, enforces a step limit, and provides a global emergency hotkey (`Ctrl+Alt+S`).
