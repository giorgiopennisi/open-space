# Integrazione con T3 Code (Fase 0: fattibilità)

Come indicato nel progetto a fasi, la **strada più breve** per validare il controllo del PC è collegare `OpenSpace.Mcp` come server MCP dentro **T3 Code** (open source, licenza MIT) con un account Google gratuito prima di usare o distribuire l'interfaccia autonoma.

## Build del server MCP

```powershell
dotnet publish src/OpenSpace.Mcp/OpenSpace.Mcp.csproj -c Release -r win-x64 --self-contained false -o artifacts/mcp
```

## Configurazione MCP in T3 Code

Esempio di voce JSON per la configurazione MCP di T3 Code:

```json
{
  "mcpServers": {
    "open-space": {
      "command": "C:\\percorso\\a\\artifacts\\mcp\\OpenSpace.Mcp.exe",
      "args": [
        "--mode", "supervised",
        "--approval-pipe", "OpenSpace.Approval.T3Code",
        "--max-steps", "20",
        "--capture-mode", "enabled"
      ]
    }
  }
}
```

> **Sicurezza fail-closed**: se `--approval-pipe` punta a una pipe non attiva (ad esempio quando T3 Code non è collegato a `OpenSpace.App`), le azioni di **cattura** funzionano solo se consentite, mentre **tutte le azioni di input** (`click`, `type_text`, `press_hotkey`, `scroll`, `drag`, `open_app`) vengono **negate**. Per i test controllati di Fase 0 dentro una macchina virtuale isolata è disponibile il flag esplicito `--interactive-console-approval` che chiede conferma `y/N` sul terminale locale, **mai** una modalità di auto-approvazione silenziosa.

## Prova finale Fase 0

1. Collegare un account Google gratuito in T3 Code (modello **Helium**).
2. Aggiungere il server MCP `open-space` qui sopra.
3. Chiedere all'agente di chiamare `capture_screen`, descrivere ciò che vede (verifica supporto immagini PNG MCP) e poi eseguire un singolo `click` su una finestra sicura (es. Blocco note in VM).
4. **Fase 0 superata quando**: Helium riceve correttamente l'immagine restituita dal server e clicca nel punto giusto con un account gratuito.

## Decisione architetturale adottata

Questo repository implementa l'**app autonoma WinUI 3 (`OpenSpace.App`) con licenza Apache 2.0**, mantenendo **`OpenSpace.Mcp` completamente riusabile come estensione MCP standalone per T3 Code**. In caso di futuro fork di T3 Code, andrà conservata la licenza **MIT** originale di T3 Code.
