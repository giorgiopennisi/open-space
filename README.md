# Open Space

> Open Space è un’app open source per Windows che fa usare il PC agli agenti dei tuoi account. L’app è gratuita; piani e limiti sono quelli di ogni fornitore. Progetto indipendente, non affiliato a OpenAI, Anthropic o Google.

Open Space collega i programmi ufficiali non modificati di **Google (Antigravity / `agy acp`)**, **ChatGPT (`codex app-server`)** e **Claude (Claude Code / `claude`, con gate di conformità Anthropic)** e fornisce loro un server MCP sicuro per vedere lo schermo (solo quando l'utente lo permette) e usare mouse, tastiera e finestre Windows.

## Cosa fa la versione 1.0

1. **Collegare un account senza chiavi API** — avvia il programma ufficiale del fornitore e non copia né riutilizza mai token.
2. **Accettare richieste scritte o a voce** — dettatura, correzioni mentre l'agente lavora e stop vocale.
3. **Vedere lo schermo solo con permesso esplicito** — cattura di schermo o finestra con `Windows.Graphics.Capture` e indicatore sempre visibile durante la cattura.
4. **Aprire app, cliccare, scrivere e scorrere** — tramite `SendInput` e `UI Automation`, restituendo una nuova schermata dopo ogni azione.
5. **Chiedere conferma e fermarsi subito** — modalità supervisionata di default, elenco di app vietate (password manager, app bancarie, terminali), blocco UAC/finestre amministratore, limite di passi, pulsante Stop e scorciatoia globale (`Ctrl+Alt+S`).

## Account supportati

| Account | Programma ufficiale | Note |
|---|---|---|
| **Google** | Antigravity (`agy acp`) | Piano gratuito disponibile con quota settimanale. Modello predefinito: **Helium** (mostra anche i modelli offerti da `agy`, es. Hydrogen). Login via `agy acp --login` con codice incollato in app. |
| **ChatGPT** | Codex (`codex app-server`) | Interfaccia JSON-RPC stdio per client di terzi. Verifica lo stato del piano gratuito direttamente sul tuo account. |
| **Claude** | Claude Code (`claude`) | Richiede almeno Claude Pro e usa esclusivamente il programma ufficiale non modificato. **Nessun login Claude.ai proprio**: abilitabile solo dopo verifica di conformità con Anthropic. |

## Architettura

```text
open-space/
├── src/
│   ├── OpenSpace.App/        # Interfaccia WinUI 3 (.NET 10): chat, login, schermo, conferme, voce, it/en
│   ├── OpenSpace.Providers/  # Google (agy acp), ChatGPT (codex app-server), Claude (claude CLI)
│   ├── OpenSpace.Mcp/        # Server MCP stdio: schermo, UI Automation, mouse, tastiera (anche per T3 Code)
│   └── OpenSpace.Safety/     # Policy supervisionata, conferme, blocklist app, anti-UAC, anti-injection, log
├── tests/
│   └── OpenSpace.Tests/      # Test automatici xUnit (safety, MCP, provider, injection, localizzazione)
├── docs/                     # Guida utente, privacy, conformità, integrazione T3 Code, roadmap, release
├── installer/                # Script Inno Setup e build/firma release
├── winget/                   # Manifest winget da completare con URL e hash della release
├── .github/workflows/        # CI e release automation
├── LICENSE                   # Apache 2.0
├── CONTRIBUTING.md
├── SECURITY.md
└── CODE_OF_CONDUCT.md
```

## Avvio rapido

L'installer e lo ZIP portatile per Windows x64 sono disponibili nella [release più recente](https://github.com/giorgiopennisi/open-space/releases/latest).

```powershell
# Compila l'intera soluzione (richiede .NET 10 SDK su Windows 10/11 x64)
dotnet build OpenSpace.sln -c Release
dotnet build src/OpenSpace.Mcp/OpenSpace.Mcp.csproj -c Release -r win-x64
dotnet build src/OpenSpace.App/OpenSpace.App.csproj -c Release -r win-x64

# Esegue i test
dotnet test tests/OpenSpace.Tests/OpenSpace.Tests.csproj -c Release

# Avvia l'app WinUI 3
dotnet run --project src/OpenSpace.App/OpenSpace.App.csproj -c Release -r win-x64
```

### Uso standalone del server MCP (anche con T3 Code)

`OpenSpace.Mcp` può essere eseguito come server MCP autonomo. Consulta [docs/T3_CODE_INTEGRATION.md](docs/T3_CODE_INTEGRATION.md) per la configurazione e il test di fattibilità (Fase 0).

## Documentazione

- [PDF di progetto, fasi 0–7](docs/Open%20Space%20progetto%20a%20fasi.pdf)
- [Risultati di compilazione, test xUnit e smoke test MCP](docs/VERIFICHE.md)
- [Guida utente (IT/EN)](docs/USER_GUIDE.md)
- [Informativa sulla privacy (IT/EN)](docs/PRIVACY.md)
- [Architettura e conformità fornitori](docs/ARCHITECTURE_AND_COMPLIANCE.md)
- [Integrazione con T3 Code (server MCP)](docs/T3_CODE_INTEGRATION.md)
- [Fasi 0–7, rischi e verifica nome/marchi](docs/ROADMAP_AND_RISKS.md)
- [Firma codice, release GitHub e winget](docs/RELEASE_AND_SIGNING.md)

## Licenza

Distribuito con licenza **Apache 2.0** (vedi [LICENSE](LICENSE)). In caso di fork di T3 Code va invece conservata la licenza **MIT** di T3 Code.

> **Nota sulla sicurezza**: non committare mai token o file di accesso. Attiva il **secret scanning** e la **push protection** su GitHub. Non eseguire Open Space come amministratore; per le prime prove usa una macchina virtuale.
