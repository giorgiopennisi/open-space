# Firma del codice, Release GitHub e pacchetto winget

## 1. Compilazione locale della release

```powershell
pwsh -File installer/build-release.ps1 -Configuration Release -SelfContained
```

(In alternativa su Windows PowerShell 5.1, eseguire i comandi `dotnet publish` elencati nello script.)

## 2. Firma del codice (Authenticode)

In GitHub Secrets del repository configurare:
- `WINDOWS_SIGN_PFX_BASE64`: certificato `.pfx` (OV/EV o Azure Trusted Signing) codificato in base64.
- `WINDOWS_SIGN_PFX_PASSWORD`: password del certificato.

Quando è configurato un certificato, il workflow `.github/workflows/release.yml` firma i seguenti file.
1. `OpenSpace.App.exe`
2. `OpenSpace.Mcp.exe`
3. L'installer `OpenSpace-Setup-<version>-x64.exe` generato da Inno Setup (`installer/OpenSpace.iss`).

Timestamp server RFC 3161: `http://timestamp.digicert.com`.

## 3. Pubblicazione su GitHub e winget

1. Verificare che CI sia riuscita su `main`, poi creare e caricare il tag della nuova versione. Il comando manuale del workflow serve a verificare i pacchetti sul runner.
2. Il workflow compila e testa, firma i binari se è presente il certificato, calcola i checksum e verifica l'archivio portatile e il server MCP installato prima di pubblicare gli asset.
3. Aggiornare nei file `winget/OpenSpace.OpenSpace.*.yaml`:
   - `InstallerUrl` con l'URL della release GitHub pubblicata
   - `InstallerSha256` con l'hash reale generato dal workflow
   - `PackageIdentifier` definitivo (dopo la verifica marchi)
4. Validare e inviare a `microsoft/winget-pkgs`:

```powershell
winget validate --manifest winget/
winget install --manifest winget/
```

## 4. Controlli pre-release obbligatori

- [ ] Ricontrollare i termini di servizio di **Google Antigravity**, **OpenAI Codex** e **Anthropic Claude Code**.
- [ ] Verificare che gli archivi contengano l’app, l’icona e MCP, senza CLI dei provider o motori web incorporati. Le note della versione si trovano in `docs/releases/v<version>.md`.
- [ ] Verificare su una **macchina virtuale Windows pulita** che installazione, primo avvio, login Google, cattura schermo, Stop globale e disinstallazione riescano.
- [ ] Verificare che secret scanning e push protection siano attivi sul repository GitHub.
