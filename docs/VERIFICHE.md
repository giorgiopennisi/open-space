# Verifiche di Open Space

## Versione 2.0.0

- Su Windows x64, compilazione Release della soluzione, build mirate di App e MCP con .NET 10.0.405 e **85 test xUnit superati**. Verificata anche la pubblicazione self-contained dell’app, con icona e senza binari WebView2 o Chromium.
- Prova con la CLI Google Antigravity già autenticata e Gemini Helium (High) su una build di collaudo. Un solo `open_app` ha aperto Calcolatrice senza dialoghi. Il registro ha indicato `automatic` e `ok`, il contatore ha raggiunto 1/20 e il processo di Windows è partito allo stesso secondo. Nessuna cattura MCP nel test.
- Con Codex CLI 0.180.0, un thread temporaneo senza prompt ha restituito `approvalPolicy=never` e `sandbox.type=dangerFullAccess`. Claude Code 2.1.358 ha mostrato le opzioni previste e ha segnalato di non avere un account connesso. Nessuna operazione reale è stata inviata ai due modelli.
- Controlli WinUI in italiano e inglese, temi chiaro e scuro, layout esteso e compatto, stato degli account, bozze, Ctrl+N, filtro del registro e scorciatoia STOP a riposo. Per la prova compatta è stata usata una build con dimensione iniziale e preferenze di test isolate.
- I test MCP con periferiche simulate controllano che il server sia inattivo senza un turno desktop, che la lettura su richiesta non alleghi immagini ai clic e che un’acquisizione esplicita riceva il PNG. La modalità supervisionata del server standalone resta coperta.

La [CI Windows](https://github.com/giorgiopennisi/open-space/actions/runs/52778202758) e il [workflow di pubblicazione](https://github.com/giorgiopennisi/open-space/actions/runs/52778668235) sono passati sul commit `c5666ca`. Il workflow ha verificato l’archivio portatile, installato il pacchetto, controllato i 14 strumenti del server MCP installato e disinstallato l’app. Nella [release 2.0.0](https://github.com/giorgiopennisi/open-space/releases/tag/v2.0.0) le impronte SHA-256 dei pacchetti riportate da GitHub corrispondono a `SHA256SUMS.txt`. Installer senza firma Authenticode. I quattro manifest in `winget/` hanno superato la validazione locale.

## Versione 1.0.2

Il 30 dicembre 2026 è stata provata la `v1.0.1` installata con l'account Google Antigravity già collegato (`agy 1.6.6`). L'agente ha richiesto il consenso per `open_app` su `notepad.exe`. Dopo le conferme, il registro MCP ha riportato `approved` e `ok`, il contatore è passato da 0 a 1 e Blocco note si è aperto. La cattura è rimasta spenta durante la prova.

Il collaudo ha rilevato che i selettori Sicurezza e Provider potevano apparire vuoti all'avvio, anche con una modalità e un provider attivi. La `v1.0.2` rende visibili entrambe le selezioni e aggiorna le etichette delle modalità al cambio di lingua.

Le due selezioni sono state verificate visivamente sulla build di collaudo. Sono passati 72 test xUnit, la verifica dell'archivio portatile e il test di installazione, avvio di MCP e disinstallazione. I checksum corrispondono agli asset pubblicati. [CI](https://github.com/giorgiopennisi/open-space/actions/runs/52720941989) · [Workflow Release](https://github.com/giorgiopennisi/open-space/actions/runs/52721315261) · [Release v1.0.2](https://github.com/giorgiopennisi/open-space/releases/tag/v1.0.2)

## Versione 1.0.1

Collaudo del 30 dicembre 2026 su Windows x64 con .NET SDK `10.0.405`.

- Build Release della soluzione, dell'app `win-x64` e del server MCP `win-x64` riuscite con zero errori e avvisi. Suite xUnit con 72 test superati su 72.
- Archivio portatile autonomo estratto e verificato. L'app si è avviata con cattura spenta, e il pulsante STOP ha aggiornato lo stato dell'interfaccia.
- Il server MCP dell'archivio ha risposto all'inizializzazione con BOM UTF-8 e ha esposto 14 strumenti. Windows Graphics Capture ha prodotto un PNG decodificabile della sola finestra di collaudo.
- Sei azioni MCP con conferma tramite named pipe sono riuscite su una finestra di prova. Il test ha verificato la messa a fuoco con un clic, la digitazione Unicode, la selezione con `Ctrl+A`, il clic sulla lista, lo scorrimento e il salvataggio del testo in un file temporaneo. Il segnale STOP ha rifiutato il clic successivo e il contatore condiviso è rimasto a sei.

Il collaudo operativo ha usato una finestra locale e un gestore di approvazione dedicato al test. L'accesso e i turni con account reali dei provider restano da collaudare.

Su GitHub Actions sono passati la build e i test CI, il controllo dell'archivio portatile e il test di installazione, avvio del server MCP e disinstallazione. I checksum corrispondono agli asset pubblicati. L'installer è senza firma Authenticode. [CI](https://github.com/giorgiopennisi/open-space/actions/runs/52716948249) · [Workflow Release](https://github.com/giorgiopennisi/open-space/actions/runs/52717317783) · [Release v1.0.1](https://github.com/giorgiopennisi/open-space/releases/tag/v1.0.1)

## Verifiche iniziali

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
