# Firma del codice, Release GitHub e pacchetto winget

## 1. Compilazione locale della release

```powershell
pwsh -File installer/build-release.ps1 -Version 1.0.0 -Configuration Release
```

(In alternativa su Windows PowerShell 5.1, eseguire i comandi `dotnet publish` elencati nello script.)

## 2. Firma del codice (Authenticode)

In GitHub Secrets del repository configurare:
- `WINDOWS_SIGN_PFX_BASE64`: certificato `.pfx` (OV/EV o Azure Trusted Signing) codificato in base64.
- `WINDOWS_SIGN_PFX_PASSWORD`: password del certificato.

Lo script di release e `.github/workflows/release.yml` firmano:
1. `OpenSpace.App.exe`
2. `OpenSpace.Mcp.exe`
3. L'installer `OpenSpace-Setup-<version>-x64.exe` generato da Inno Setup (`installer/OpenSpace.iss`).

Timestamp server RFC 3161: `http://timestamp.digicert.com`.

## 3. Pubblicazione su GitHub e winget

1. Creare un tag Git `v1.0.0` e fare push.
2. Il workflow `.github/workflows/release.yml` compila, testa, pubblica, firma (se i segreti sono presenti), calcola SHA-256 e carica gli artifact nella GitHub Release.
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
- [ ] Verificare di avere consenso esplicito prima di attivare la distribuzione pubblica di Claude Code.
- [ ] Verificare su una **macchina virtuale Windows pulita** che installazione, primo avvio, login Google, cattura schermo, Stop globale e disinstallazione riescano.
- [ ] Verificare che secret scanning e push protection siano attivi sul repository GitHub.
