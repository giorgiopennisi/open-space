# Contributing to Open Space

Grazie per il tuo interesse nel contribuire a **Open Space**!

## Principi fondamentali

1. **Solo programmi ufficiali dei fornitori**: Open Space avvia esclusivamente gli eseguibili ufficiali non modificati (`agy acp`, `codex app-server`, `claude`). Non aggiungere codice che estrae, copia, salva o riutilizza token OAuth o file di credenziali.
2. **Sicurezza per impostazione predefinita**: tutte le nuove azioni di automazione del PC devono passare attraverso `OpenSpace.Safety` e richiedere conferma in modalità supervisionata (`Supervised`).
3. **Nessuna elevazione**: non richiedere `requireAdministrator` nel manifest e non aggirare i blocchi UAC o delle finestre elevate.
4. Usa esclusivamente il login di Claude Code ufficiale e limita le opzioni di accesso alla sessione avviata dall’app. Mantieni aggiornata la [matrice dei provider](docs/ARCHITECTURE_AND_COMPLIANCE.md).
5. **Segreti**: non committare mai token, credenziali, file `.env`, schermate reali con dati personali o log `.jsonl`.

## Requisiti locali

- Windows 10/11 (x64)
- .NET 10 SDK (`global.json` richiede `10.0.100+`)

## Comandi di verifica

```powershell
dotnet build OpenSpace.sln -c Release
dotnet build src/OpenSpace.App/OpenSpace.App.csproj -c Release -r win-x64
dotnet test tests/OpenSpace.Tests/OpenSpace.Tests.csproj -c Release
```

## Checklist per le Pull Request

- [ ] Tutte le azioni MCP rispettano `ISafetyGate` e l'elenco delle app vietate.
- [ ] I testi visibili all'utente sono presenti sia in **Italiano** (`it`) che in **Inglese** (`en`).
- [ ] I test automatici includono nuovi casi per le regole di sicurezza o i parser aggiunti.
- [ ] Nessun token, credenziale o percorso personale committato.
