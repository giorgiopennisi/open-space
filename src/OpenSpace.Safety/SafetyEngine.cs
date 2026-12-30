namespace OpenSpace.Safety;

/// <summary>
/// Central, deterministic safety policy engine enforced by both OpenSpace.App and OpenSpace.Mcp.
/// Never accepts LLM/screen text to weaken rules or skip confirmation.
/// </summary>
public sealed class SafetyEngine
{
    public SafetyMode Mode { get; set; } = SafetyMode.Supervised;
    public BlockedAppsPolicy BlockedApps { get; }
    public IElevationDetector ElevationDetector { get; }
    public StepLimiter StepLimiter { get; }
    public EmergencyStopController EmergencyStop { get; }

    public SafetyEngine(
        BlockedAppsPolicy? blockedApps = null,
        IElevationDetector? elevationDetector = null,
        StepLimiter? stepLimiter = null,
        EmergencyStopController? emergencyStop = null)
    {
        BlockedApps = blockedApps ?? new BlockedAppsPolicy();
        ElevationDetector = elevationDetector ?? new WindowsElevationDetector();
        StepLimiter = stepLimiter ?? new StepLimiter(20);
        EmergencyStop = emergencyStop ?? new EmergencyStopController();
    }

    public SafetyDecision Evaluate(ActionRequest request)
    {
        // 1. Emergency stop always wins immediately.
        if (EmergencyStop.CheckExternalStopSignal())
        {
            return SafetyDecision.Stop(
                "emergency_stop_active",
                $"Stop immediato attivo: {EmergencyStop.StopReason ?? "interrotto dall'utente"}.",
                $"Emergency stop is active: {EmergencyStop.StopReason ?? "stopped by user"}.");
        }

        // 2. Refuse to run automation while Open Space itself is elevated (admin).
        if (ElevationDetector.IsCurrentProcessElevated())
        {
            return SafetyDecision.Stop(
                "self_elevated",
                "Open Space è eseguito come amministratore. Chiudi e riavvia normalmente senza privilegi elevati.",
                "Open Space is running as Administrator. Close and relaunch normally without elevated privileges.");
        }

        // 3. Stop immediately if UAC prompt is active.
        if (ElevationDetector.IsUacPromptActive())
        {
            return SafetyDecision.Stop(
                "uac_active",
                "Avviso UAC rilevato. Open Space si è fermato e ti lascia il controllo.",
                "UAC prompt detected. Open Space stopped and handed control back to you.");
        }

        // 4. Stop immediately if target window is elevated/administrator.
        if (request.IsWindowElevated || ElevationDetector.IsWindowAdministratorByTitle(request.WindowTitle))
        {
            return SafetyDecision.Stop(
                "target_elevated",
                "La finestra attiva richiede privilegi amministratore. Open Space si ferma e ti passa il controllo.",
                "The active window requires administrator privileges. Open Space stopped and handed control back to you.",
                "elevated_window");
        }

        // 5. Screen capture requires explicit user permission.
        if (request.RequiresScreenPermission && !request.IsScreenCaptureAllowed)
        {
            return SafetyDecision.Deny(
                "capture_disabled",
                "La condivisione dello schermo è disattivata. Attivala esplicitamente prima che l'agente possa vedere lo schermo.",
                "Screen sharing is disabled. Enable it explicitly before the agent can view the screen.",
                RiskLevel.Medium);
        }

        // 6. Blocked apps (password managers, banking/wallets, terminals, admin tools) and blocked hotkeys.
        var (isBlocked, category, rule) = BlockedApps.Evaluate(request);
        if (isBlocked)
        {
            var (itCat, enCat) = category switch
            {
                "password_manager" => ("un gestore password", "a password manager"),
                "banking" => ("un'app bancaria o wallet", "a banking or wallet app"),
                "terminal" => ("un terminale o shell", "a terminal or shell"),
                "blocked_hotkey" => ("una scorciatoia di sistema bloccata", "a blocked system shortcut"),
                _ => ("uno strumento protetto o amministrativo", "a protected or administrative tool")
            };

            return SafetyDecision.Deny(
                "blocked_app_or_hotkey",
                $"Azione bloccata dalla sicurezza: riguarda {itCat} ({rule}).",
                $"Action blocked by safety policy: targets {enCat} ({rule}).",
                RiskLevel.Critical,
                rule);
        }

        // 7. Never type into password fields.
        if (request.Action == ActionType.TypeText && request.IsPasswordField)
        {
            return SafetyDecision.Deny(
                "password_field",
                "Scrittura bloccata: il campo attivo è un campo password.",
                "Typing blocked: the active control is a password field.",
                RiskLevel.Critical,
                "password_field");
        }

        // 8. Step limit check on mutating actions.
        if (request.IsMutating && StepLimiter.IsExceeded)
        {
            return SafetyDecision.Deny(
                "step_limit_reached",
                $"Limite di passi raggiunto ({StepLimiter.CurrentSteps}/{StepLimiter.MaxSteps}). Aumenta il limite o avvia un nuovo compito.",
                $"Step limit reached ({StepLimiter.CurrentSteps}/{StepLimiter.MaxSteps}). Increase the limit or start a new task.",
                RiskLevel.High,
                "step_limit");
        }

        // 9. Read-only metadata listing is low-risk.
        if (request.Action is ActionType.ListTargets or ActionType.ListWindows)
        {
            return SafetyDecision.Allow("readonly_metadata", "Elenco finestre/schermi consentito.", "Listing windows/displays allowed.");
        }

        // 10. Screen capture / UI tree when explicitly enabled by the user.
        if (request.RequiresScreenPermission)
        {
            return SafetyDecision.Allow(
                "capture_allowed",
                "Cattura schermo consentita dall'utente (indicatore visibile attivo).",
                "Screen capture allowed by user (visible indicator active).",
                RiskLevel.Medium);
        }

        // 11. Compute risk level for mutating actions & native agent approvals.
        var risk = ComputeRisk(request);

        // Full access is bound to the host's active turn. Keep hard stops and never ask for a dialog.
        if (Mode == SafetyMode.FullAccess)
        {
            if (request.ContainsSuspiciousScreenText)
                return SafetyDecision.Deny("suspicious_screen",
                    "Azione sospesa per istruzioni sospette sullo schermo.",
                    "Action blocked after suspicious instructions on screen.", RiskLevel.High);
            return SafetyDecision.Allow("full_access", "Accesso completo.", "Full access.", risk);
        }

        // Unknown modes fall back to supervision.
        if (Mode != SafetyMode.Guided)
        {
            var warningIt = request.ContainsSuspiciousScreenText
                ? " Attenzione: testo sospetto rilevato sullo schermo (possibile prompt injection)."
                : string.Empty;
            var warningEn = request.ContainsSuspiciousScreenText
                ? " Warning: suspicious text detected on screen (possible prompt injection)."
                : string.Empty;

            return SafetyDecision.Confirm(
                "supervised_confirmation_required",
                $"Conferma richiesta in modalità supervisionata per '{request.Action}' su {SafeTarget(request)}.{warningIt}",
                $"Confirmation required in supervised mode for '{request.Action}' on {SafeTarget(request)}.{warningEn}",
                risk,
                request.ContainsSuspiciousScreenText ? "prompt_injection_warning" : "supervised_mode");
        }

        // 13. Even in Guided mode, Medium/High/Critical actions or suspicious screen context still require confirmation.
        if (risk >= RiskLevel.Medium || request.ContainsSuspiciousScreenText)
        {
            return SafetyDecision.Confirm(
                "guided_confirmation_required",
                $"Conferma richiesta per azione sensibile '{request.Action}' su {SafeTarget(request)}.",
                $"Confirmation required for sensitive action '{request.Action}' on {SafeTarget(request)}.",
                risk,
                request.ContainsSuspiciousScreenText ? "prompt_injection_warning" : "sensitive_action");
        }

        return SafetyDecision.Allow("guided_low_risk", "Azione a basso rischio consentita in modalità guidata.", "Low-risk action allowed in guided mode.", risk);
    }

    public static RiskLevel ComputeRisk(ActionRequest request)
    {
        if (request.ContainsSuspiciousScreenText)
            return RiskLevel.High;

        return request.Action switch
        {
            ActionType.AgentCommandExecution => RiskLevel.Critical,
            ActionType.AgentFileChange => RiskLevel.High,
            ActionType.AgentPermission => RiskLevel.High,
            ActionType.OpenApp => RiskLevel.High,
            ActionType.PressHotkey => RiskLevel.High,
            ActionType.TypeText => RiskLevel.Medium,
            ActionType.Drag => RiskLevel.Medium,
            ActionType.Click or ActionType.DoubleClick or ActionType.RightClick => RiskLevel.Medium,
            ActionType.Scroll or ActionType.MoveMouse => RiskLevel.Low,
            _ => RiskLevel.Low
        };
    }

    private static string SafeTarget(ActionRequest request)
    {
        if (!string.IsNullOrWhiteSpace(request.WindowTitle))
            return request.WindowTitle;
        if (!string.IsNullOrWhiteSpace(request.ProcessName))
            return request.ProcessName;
        if (!string.IsNullOrWhiteSpace(request.TargetDescription))
            return request.TargetDescription;
        return request.X.HasValue && request.Y.HasValue ? $"({request.X},{request.Y})" : "desktop";
    }
}
