# Open Space 2.0

Open Space è un’app Windows x64 per lavorare sul PC con Google Antigravity, OpenAI Codex e Claude Code. L’interfaccia è scritta in XAML e C# con WinUI 3 e .NET 10. Gli agenti usano le CLI ufficiali e un server MCP locale con 14 strumenti.

[Scarica per Windows](https://github.com/giorgiopennisi/open-space/releases/latest) · [Novità della 2.0](docs/releases/v2.0.0.md) · [Guida in italiano e inglese](docs/USER_GUIDE.md)

> [!WARNING]
> **Accesso completo è attivo al primo avvio, anche dopo l’aggiornamento dalla 1.x.** Quando invii un’attività, l’agente può modificare file ed eseguire comandi senza conferma con i diritti del tuo utente Windows. Può anche richiedere immagini della vista selezionata. Per usare le conferme scegli **Accesso e limiti → Supervisionata** prima di inviare la prima richiesta. Per escludere le catture MCP disattiva la lettura su richiesta in **Schermo**.

## Funzioni

- **Chat nativa** con tema di sistema, chiaro o scuro, barra laterale adattiva, bozze rapide, copia dei messaggi e modello preferito per provider.
- **Controllo del PC** con mouse, tastiera, apertura di programmi e lettura dell’interfaccia. La cattura su richiesta evita di inviare automaticamente un’immagine dopo ogni azione.
- **Voce e tastiera** con dettatura, correzioni durante il compito, Invio per inviare, Maiusc+Invio per andare a capo e Ctrl+N per avviare una nuova sessione.
- **Controlli** con STOP, Ctrl+Alt+S, registro ricercabile, esportazione Markdown ed esclusioni per gli strumenti MCP. I comandi nativi dei provider possono agire fuori dai limiti MCP. Vedi [sicurezza](SECURITY.md) e [privacy](docs/PRIVACY.md).

## Account

| Provider | Programma ufficiale | Accesso |
|---|---|---|
| Google | Antigravity, `agy acp` | Usa l’account già collegato oppure scegli **Accedi con Google**. |
| OpenAI | `codex app-server` | Usa l’accesso esistente oppure **Accedi con ChatGPT**. |
| Anthropic | Claude Code, `claude` | Accedi nel programma ufficiale con `claude auth login`, poi verifica lo stato in **Account**. |

L’app è gratuita e indipendente da Google, OpenAI e Anthropic. Ogni fornitore gestisce autenticazione, piani, quote e restrizioni. Open Space non incorpora browser e non legge gli archivi delle credenziali.

## Architettura

```text
open-space/
├── src/
│   ├── OpenSpace.App/        # Interfaccia WinUI 3 (.NET 10): chat, login, schermo, conferme, voce, it/en
│   ├── OpenSpace.Providers/  # Google (agy acp), ChatGPT (codex app-server), Claude (claude CLI)
│   ├── OpenSpace.Mcp/        # Server MCP stdio: schermo, UI Automation, mouse, tastiera (anche per T3 Code)
│   └── OpenSpace.Safety/     # Accesso, conferme, blocklist app, anti-UAC, anti-injection, log
├── tests/
│   └── OpenSpace.Tests/      # Test automatici xUnit (safety, MCP, provider, injection, localizzazione)
├── docs/                     # Guida utente, privacy, conformità, integrazione T3 Code, roadmap, release
├── installer/                # Script Inno Setup e build/firma release
├── winget/                   # Manifest winget della release pubblicata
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

Per le prime prove usa una macchina virtuale isolata. Esegui Open Space come utente standard e tieni dati sensibili e segreti fuori dal progetto.
