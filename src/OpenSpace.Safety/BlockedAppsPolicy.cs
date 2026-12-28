namespace OpenSpace.Safety;

/// <summary>
/// Blocks interaction with password managers, banking/wallet apps, terminals/shells,
/// and Windows administration/elevation surfaces.
/// </summary>
public sealed class BlockedAppsPolicy
{
    private readonly HashSet<string> _blockedProcesses;
    private readonly HashSet<string> _blockedTitleKeywords;
    private readonly HashSet<string> _blockedClassNames;
    private readonly HashSet<string> _blockedHotkeys;

    public IReadOnlySet<string> BlockedProcesses => _blockedProcesses;
    public IReadOnlySet<string> BlockedTitleKeywords => _blockedTitleKeywords;
    public IReadOnlySet<string> BlockedHotkeys => _blockedHotkeys;

    public BlockedAppsPolicy(
        IEnumerable<string>? extraProcesses = null,
        IEnumerable<string>? extraTitleKeywords = null,
        IEnumerable<string>? extraHotkeys = null)
    {
        _blockedProcesses = new HashSet<string>(DefaultBlockedProcesses, StringComparer.OrdinalIgnoreCase);
        _blockedTitleKeywords = new HashSet<string>(DefaultBlockedTitleKeywords, StringComparer.OrdinalIgnoreCase);
        _blockedClassNames = new HashSet<string>(DefaultBlockedClassNames, StringComparer.OrdinalIgnoreCase);
        _blockedHotkeys = new HashSet<string>(DefaultBlockedHotkeys, StringComparer.OrdinalIgnoreCase);

        if (extraProcesses is not null)
        {
            foreach (var p in extraProcesses.Where(s => !string.IsNullOrWhiteSpace(s)))
                _blockedProcesses.Add(NormalizeProcessName(p));
        }

        if (extraTitleKeywords is not null)
        {
            foreach (var t in extraTitleKeywords.Where(s => !string.IsNullOrWhiteSpace(s)))
                _blockedTitleKeywords.Add(t.Trim());
        }

        if (extraHotkeys is not null)
        {
            foreach (var h in extraHotkeys.Where(s => !string.IsNullOrWhiteSpace(s)))
                _blockedHotkeys.Add(NormalizeHotkey(h));
        }
    }

    public static string NormalizeProcessName(string value)
    {
        var name = Path.GetFileName(value.Trim().Trim('"'));
        if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            name = name[..^4];
        return name.ToLowerInvariant();
    }

    public static string NormalizeHotkey(string hotkey)
    {
        var parts = hotkey
            .Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(p => p.ToLowerInvariant() switch
            {
                "control" => "ctrl",
                "lctrl" or "rctrl" => "ctrl",
                "lalt" or "ralt" or "menu" => "alt",
                "lshift" or "rshift" => "shift",
                "lwin" or "rwin" or "windows" or "meta" or "super" => "win",
                "delete" => "del",
                "escape" => "esc",
                var x => x
            })
            .Distinct()
            .OrderBy(p => p switch
            {
                "ctrl" => 0,
                "alt" => 1,
                "shift" => 2,
                "win" => 3,
                _ => 4
            })
            .ThenBy(p => p, StringComparer.Ordinal);
        return string.Join('+', parts);
    }

    public (bool IsBlocked, string? Category, string? MatchedRule) Evaluate(ActionRequest request)
    {
        if (!string.IsNullOrWhiteSpace(request.ProcessName))
        {
            var normalized = NormalizeProcessName(request.ProcessName);
            if (_blockedProcesses.Contains(normalized))
                return (true, CategorizeProcess(normalized), $"process:{normalized}");
        }

        if (!string.IsNullOrWhiteSpace(request.ExecutablePath))
        {
            var normalized = NormalizeProcessName(request.ExecutablePath);
            if (_blockedProcesses.Contains(normalized))
                return (true, CategorizeProcess(normalized), $"exe:{normalized}");
        }

        if (request.Action == ActionType.OpenApp && !string.IsNullOrWhiteSpace(request.TargetDescription))
        {
            var candidate = ExtractExecutableCandidate(request.TargetDescription);
            if (!string.IsNullOrWhiteSpace(candidate))
            {
                var ext = Path.GetExtension(candidate);
                if (!string.IsNullOrEmpty(ext) && BlockedScriptExtensions.Contains(ext))
                    return (true, "terminal", $"open_app_ext:{ext.ToLowerInvariant()}");

                var normalized = NormalizeProcessName(candidate);
                if (_blockedProcesses.Contains(normalized))
                    return (true, CategorizeProcess(normalized), $"open_app:{normalized}");
            }

            foreach (var kw in _blockedTitleKeywords)
            {
                if (request.TargetDescription.Contains(kw, StringComparison.OrdinalIgnoreCase))
                    return (true, "sensitive", $"open_app_keyword:{kw}");
            }
        }

        if (!string.IsNullOrWhiteSpace(request.WindowClassName) &&
            _blockedClassNames.Contains(request.WindowClassName.Trim()))
        {
            return (true, "terminal_or_admin", $"class:{request.WindowClassName.Trim()}");
        }

        if (!string.IsNullOrWhiteSpace(request.WindowTitle))
        {
            foreach (var kw in _blockedTitleKeywords)
            {
                if (request.WindowTitle.Contains(kw, StringComparison.OrdinalIgnoreCase))
                    return (true, CategorizeKeyword(kw), $"title:{kw}");
            }
        }

        if (!string.IsNullOrWhiteSpace(request.Hotkey))
        {
            var normalized = NormalizeHotkey(request.Hotkey);
            if (_blockedHotkeys.Contains(normalized))
                return (true, "blocked_hotkey", $"hotkey:{normalized}");
        }

        return (false, null, null);
    }

    public void AddBlockedProcess(string processNameOrPath)
    {
        if (!string.IsNullOrWhiteSpace(processNameOrPath))
            _blockedProcesses.Add(NormalizeProcessName(processNameOrPath));
    }

    public bool IsProcessBlocked(string processNameOrPath)
    {
        if (string.IsNullOrWhiteSpace(processNameOrPath))
            return false;
        return _blockedProcesses.Contains(NormalizeProcessName(processNameOrPath));
    }

    private static string ExtractExecutableCandidate(string target)
    {
        var trimmed = target.Trim();
        if (trimmed.StartsWith('"'))
        {
            var endQuote = trimmed.IndexOf('"', 1);
            if (endQuote > 1)
                return trimmed[1..endQuote];
        }

        var firstTokenEnd = trimmed.IndexOfAny([' ', '\t']);
        return firstTokenEnd > 0 ? trimmed[..firstTokenEnd] : trimmed;
    }

    private static string CategorizeProcess(string normalized)
    {
        if (PasswordManagerProcesses.Contains(normalized)) return "password_manager";
        if (BankingProcesses.Contains(normalized)) return "banking";
        if (TerminalProcesses.Contains(normalized)) return "terminal";
        return "admin_security";
    }

    private static string CategorizeKeyword(string keyword)
    {
        if (keyword.Contains("pass", StringComparison.OrdinalIgnoreCase) ||
            keyword.Contains("credential", StringComparison.OrdinalIgnoreCase) ||
            keyword.Contains("credenzial", StringComparison.OrdinalIgnoreCase) ||
            keyword.Contains("vault", StringComparison.OrdinalIgnoreCase) ||
            keyword.Contains("portachiavi", StringComparison.OrdinalIgnoreCase))
            return "password_manager";

        if (keyword.Contains("bank", StringComparison.OrdinalIgnoreCase) ||
            keyword.Contains("banc", StringComparison.OrdinalIgnoreCase) ||
            keyword.Contains("iban", StringComparison.OrdinalIgnoreCase) ||
            keyword.Contains("card", StringComparison.OrdinalIgnoreCase) ||
            keyword.Contains("carta", StringComparison.OrdinalIgnoreCase) ||
            keyword.Contains("cvv", StringComparison.OrdinalIgnoreCase) ||
            keyword.Contains("wallet", StringComparison.OrdinalIgnoreCase) ||
            keyword.Contains("paypal", StringComparison.OrdinalIgnoreCase) ||
            keyword.Contains("seed phrase", StringComparison.OrdinalIgnoreCase) ||
            keyword.Contains("recovery phrase", StringComparison.OrdinalIgnoreCase))
            return "banking";

        return "terminal_or_admin";
    }

    private static readonly HashSet<string> BlockedScriptExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".bat", ".cmd", ".ps1", ".psm1", ".psd1", ".vbs", ".vbe", ".js", ".jse", ".wsf", ".wsh", ".hta", ".msc", ".reg", ".cpl"
    };

    private static readonly HashSet<string> PasswordManagerProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "keepass", "keepassxc", "1password", "bitwarden", "dashlane", "lastpass",
        "nordpass", "roboform", "enpass", "protonpass", "keeper", "authy",
        "passbolt", "vaultwarden", "yubico authenticator"
    };

    private static readonly HashSet<string> BankingProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "metamask", "exodus", "ledger live", "ledger-live", "trezor", "electrum",
        "coinbase", "revolut", "n26"
    };

    private static readonly HashSet<string> TerminalProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "cmd", "powershell", "powershell_ise", "pwsh", "wt", "windowsterminal",
        "bash", "sh", "zsh", "wsl", "wslhost", "conhost", "openconsole",
        "alacritty", "wezterm", "wezterm-gui", "kitty", "mintty", "hyper",
        "tabby", "terminus", "cmder", "conemu", "conemu64", "putty", "winscp",
        "mobaxterm", "git-bash", "ssh", "scp", "sftp"
    };

    private static readonly string[] DefaultBlockedProcesses =
    [
        // Password managers
        "keepass", "keepassxc", "1password", "bitwarden", "dashlane", "lastpass",
        "nordpass", "roboform", "enpass", "protonpass", "keeper", "authy",
        "passbolt", "vaultwarden", "yubico authenticator",
        // Banking / crypto wallets
        "metamask", "exodus", "ledger live", "ledger-live", "trezor", "electrum",
        "coinbase", "revolut", "n26",
        // Terminals / remote shells
        "cmd", "powershell", "powershell_ise", "pwsh", "wt", "windowsterminal",
        "bash", "sh", "zsh", "wsl", "wslhost", "conhost", "openconsole",
        "alacritty", "wezterm", "wezterm-gui", "kitty", "mintty", "hyper",
        "tabby", "terminus", "cmder", "conemu", "conemu64", "putty", "winscp",
        "mobaxterm", "git-bash", "ssh", "scp", "sftp", "mstsc",
        // Admin & security tools
        "consent", "regedit", "regedt32", "mmc", "taskmgr", "msconfig",
        "gpedit", "secpol", "services", "devmgmt", "diskmgmt", "netplwiz",
        "lusrmgr", "eventvwr", "control", "certmgr", "runas", "psexec",
        "procexp", "procmon", "wireshark", "processhacker", "systeminformer",
        "icacls", "net", "netsh", "sc", "bcdedit", "diskpart", "schtasks"
    ];

    private static readonly string[] DefaultBlockedClassNames =
    [
        "ConsoleWindowClass",
        "CASCADIA_HOSTING_WINDOW_CLASS",
        "mintty",
        "VirtualConsoleClass",
        "Credential Dialog Xaml Host",
        "#32770_UAC"
    ];

    private static readonly string[] DefaultBlockedTitleKeywords =
    [
        // Password managers (EN/IT)
        "1password", "bitwarden", "keepass", "dashlane", "lastpass", "nordpass",
        "proton pass", "password manager", "gestore password", "portachiavi",
        "credential manager", "gestione credenziali", "windows security", "sicurezza di windows",
        "password vault", "cassaforte password",
        // Banking / payments / wallets (EN/IT)
        "home banking", "internet banking", "online banking", "mobile banking",
        "intesa sanpaolo", "unicredit", "fineco", "bper", "mps", "banco bpm",
        "poste italiane", "postepay", "revolut", "n26", "paypal", "stripe checkout",
        "iban", "card number", "numero carta", "cvv", "seed phrase", "recovery phrase",
        "metamask", "ledger live", "trezor suite", "coinbase", "binance", "kraken",
        "crypto wallet", "portafoglio crypto",
        // Terminals & admin (EN/IT)
        "windows powershell", "prompt dei comandi", "command prompt", "windows terminal",
        "terminale", "ubuntu", "debian", "git bash", "registry editor", "editor del registro",
        "user account control", "controllo dell'account utente", "task manager", "gestione attività",
        "administrator:", "amministratore:"
    ];

    private static readonly string[] DefaultBlockedHotkeys =
    [
        "ctrl+alt+del",
        "win+r",
        "win+x",
        "ctrl+shift+esc",
        "win+l",
        "alt+f4" // Blocked as direct hotkey unless typed manually by user
    ];
}
