# Security Policy

## Modello di sicurezza

Open Space permette a un agente AI di osservare lo schermo e interagire con Windows tramite mouse e tastiera. Poiché un agente può sbagliare o essere ingannato da testo malevolo sullo schermo (prompt injection), la sicurezza è integrata in `OpenSpace.Safety` e applicata sia nell'interfaccia sia nel server MCP (`OpenSpace.Mcp`):

- **Modalità supervisionata obbligatoria all'avvio** (`Supervised`): ogni azione sul PC richiede conferma esplicita dell'utente.
- **Fail-closed**: se il server MCP viene avviato in modalità supervisionata senza un canale di conferma attivo e raggiungibile, tutte le azioni invasive sono rifiutate automaticamente.
- **Elenco di app vietate**: password manager, app bancarie/wallet, terminali e strumenti di amministrazione sono bloccati per nome processo, percorso eseguibile, classe finestra e titolo.
- **Rilevamento UAC ed elevazione**: se la finestra attiva è elevata (amministratore / `consent.exe`) o se Open Space stesso viene avviato come amministratore, l'automazione si ferma e passa il controllo all'utente.
- **Stop immediato e limite di passi**: pulsante Stop sempre visibile, scorciatoia globale (`Ctrl+Alt+S` e supporto arresto rapido) e limite di passi configurabile.
- **Contenuto dello schermo non fidato**: il testo letto tramite UI Automation o restituito dagli strumenti è incapsulato e trattato come dato non fidato.
- **Gestione credenziali**: Open Space non legge, non copia e non salva token dei fornitori. Ogni login è gestito direttamente dal programma ufficiale del fornitore (`agy`, `codex`, `claude`).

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
