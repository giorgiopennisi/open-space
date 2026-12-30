# Roadmap a fasi (0–7), rischi e verifica nome

## Novità della 2.0

Il desktop parte con **Accesso completo** e lettura dello schermo su richiesta. I limiti MCP non governano i comandi nativi dei provider. Vedi la [guida aggiornata](USER_GUIDE.md) prima di inviare attività.

## Storico delle fasi fino alla versione 1.0

- [x] **Fase 0 — Fattibilità**: server MCP minimo (`capture_screen`, `click`, immagine PNG restituita), integrazione documentata per T3 Code e architettura modulare completata. *(Prova manuale finale: eseguire in VM con account Google gratuito / Helium).*
- [x] **Fase 1 — Accesso Google (v0.1)**: finestra chat WinUI 3, rilevamento/installazione guidata `agy`, flusso `agy acp --login` con codice incollato e inviato su `stdin`, conversazione ACP JSON-RPC e selezione modello (default **Helium**, dinamico per **Hydrogen**).
- [x] **Fase 2 — Vedere lo schermo (v0.2)**: cattura schermo intero o finestra specifica con `Windows.Graphics.Capture` (+ fallback GDI), permesso esplicito spento di default, indicatore sempre visibile durante la cattura (`CaptureIndicatorWindow` TopMost).
- [x] **Fase 3 — Agire (v0.3)**: `click`, `double_click`, `right_click`, `move_mouse`, `drag`, `type_text`, `press_hotkey`, `scroll`, `open_app`, `get_ui_tree`; nuova schermata automatica dopo ogni azione; stop immediato + scorciatoia globale `Ctrl+Alt+S`; limite di passi; conferme supervisionate e approvazioni native degli agenti.
- [x] **Fase 4 — ChatGPT e Claude (v0.4)**: client `codex app-server` completo (basato su schema JSON reale), provider `claude` CLI con gate di conformità Anthropic (nessun login Claude.ai custom), selettore account nella chat.
- [x] **Fase 5 — Voce (v0.5)**: dettatura vocale Windows (`SpeechRecognition`), correzioni vocali mentre l'agente lavora (`turn/steer` / coda), arresto immediato tramite comando vocale («stop», «ferma», «fermati», «cancel»).
- [x] **Fase 6 — Sicurezza e rifinitura (beta v0.9)**: elenco esteso di app vietate (password manager, app bancarie, terminali, strumenti admin), registro azioni leggibile ed esportabile, localizzazione completa Italiano/Inglese, suite automatica di test contro prompt injection e bypass delle conferme.
- [x] **Fase 7 — Versione 1.0**: script installer Inno Setup (`installer/OpenSpace.iss`), workflow release firmato (`.github/workflows/release.yml`), manifest `winget/`, guida utente e informativa privacy. *(Firma digitale e pubblicazione release/winget richiedono certificato EV/OV e account GitHub del maintainer).*

## Tabella rischi e mitigazioni

| Rischio | Mitigazione implementata |
|---|---|
| Clic imprecisi o immagini non lette | `get_ui_tree` + cattura su richiesta o dopo ogni azione + risoluzione fisica/logica DPI documentata + test Fase 0 in `docs/T3_CODE_INTEGRATION.md`. |
| La quota gratuita finisce presto | Limite di passi configurabile (default 20), contatori nella barra laterale estesa. |
| Regole dei fornitori che cambiano | Programmi ufficiali installati separatamente e verifica dei termini applicabili. |
| Finestre amministratore o avvisi UAC | Rilevamento `TokenElevation` + processo `consent.exe` + verifica integrità di Open Space; arresto immediato e passaggio controllo all'utente. |
| Nome "Open Space" già usato | **Verifica effettuata il 28/12/2026** (vedi sotto). |

## Verifica nome e marchi ("Open Space")

Dalla ricerca preliminare effettuata sul web:
- **`OpenSpace®`** è un marchio registrato di *Open Space Labs, Inc.* (`openspace.ai`) per software e servizi di acquisizione visiva/costruzioni.
- Esiste **`OpenSpace Project`** (`openspaceproject.com`), software open source di astrovisualizzazione supportato da NASA con build Windows.
- Esiste il repository GitHub **`HKUDS/OpenSpace`** per un framework di agenti AI.

**Raccomandazione prima della pubblicazione pubblica v1.0 / winget**: verificare formalmente la disponibilità del nome nel registro marchi (EUIPO/USPTO) per la classe 9/42 e valutare un suffisso/nome distintivo (es. `OpenSpaceDesktop` o un nuovo brand) prima di registrare il pacchetto `winget` e il dominio.
