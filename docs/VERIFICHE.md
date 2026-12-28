# Verifiche di Open Space

Verifiche ripetute su Windows x64 il 28 dicembre 2026 con .NET SDK `10.0.405`. Il [PDF di progetto](Open%20Space%20progetto%20a%20fasi.pdf) descrive le fasi 0–7 e i rispettivi criteri di collaudo.

## Compilazione e test automatici

| Comando eseguito dalla radice della repository | Risultato |
| --- | --- |
| `dotnet build OpenSpace.sln -c Release` | 0 errori, 0 avvisi |
| `dotnet build src/OpenSpace.Mcp/OpenSpace.Mcp.csproj -c Release -r win-x64` | 0 errori, 0 avvisi. `OpenSpace.Mcp.exe` da 162.304 byte |
| `dotnet build src/OpenSpace.App/OpenSpace.App.csproj -c Release -r win-x64` | 0 errori, 0 avvisi. `OpenSpace.App.exe` da 303.104 byte |
| `dotnet test tests/OpenSpace.Tests/OpenSpace.Tests.csproj -c Release --no-build` | 60 test superati su 60, 0 falliti, 0 ignorati (614 ms) |

Il [workflow CI](../.github/workflows/ci.yml) esegue build e test su un runner Windows di GitHub Actions e salva il report TRX fra gli artifact della run.

## Smoke test del server MCP

Il test usa l'eseguibile `win-x64` compilato con scambio JSON-RPC su stdio. Il server parte in modalità `Supervised`, con cattura disabilitata e senza canale di approvazione.

| Verifica | Risultato osservato |
| --- | --- |
| `initialize` con BOM UTF-8 | Inizializzazione riuscita |
| `tools/list` | 14 strumenti restituiti |
| `capture_screen` | Richiesta rifiutata con cattura disabilitata |
| `open_app` con `powershell.exe` | Avvio bloccato dalla policy |
| `open_app` con `setup.ps1` | Avvio bloccato dalla policy |
| `click` senza canale di approvazione | Azione negata (`no_approval_channel_configured`) |

## Collaudi e pubblicazione ancora da completare

- Provare i flussi con account reali dei provider, incluso Google con T3 Code e Claude Code dopo il via libera di conformità.
- Usare una VM Windows pulita per collaudare l'app, la cattura con indicatore, le azioni su Blocco note, la voce, lo stop e le richieste di conferma in presenza di contenuto ingannevole.
- Prima della release pubblica, completare i controlli su termini e marchi, firmare i pacchetti e verificare l'installazione in VM. Aggiornare URL e SHA-256 dei manifest prima dell'invio a `winget`.

I passaggi sono descritti in [Roadmap e rischi](ROADMAP_AND_RISKS.md) e [Firma e release](RELEASE_AND_SIGNING.md).
