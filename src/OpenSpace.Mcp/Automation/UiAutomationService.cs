using System.Text;
using System.Windows.Automation;
using OpenSpace.Mcp.Models;
using OpenSpace.Safety;

namespace OpenSpace.Mcp.Automation;

/// <summary>
/// Inspects Windows UI Automation trees and password fields.
/// All returned text is sanitized and wrapped by <see cref="UntrustedContentGuard"/>.
/// </summary>
public sealed class WindowsUiAutomationService : IUiAutomationService
{
    public bool IsFocusedElementPasswordField()
    {
        try
        {
            var focused = AutomationElement.FocusedElement;
            if (focused is null)
                return false;

            if (focused.Current.IsPassword)
                return true;

            var name = focused.Current.Name ?? string.Empty;
            var autoId = focused.Current.AutomationId ?? string.Empty;
            if (focused.Current.ControlType == ControlType.Edit &&
                (name.Contains("password", StringComparison.OrdinalIgnoreCase) ||
                 autoId.Contains("password", StringComparison.OrdinalIgnoreCase) ||
                 name.Contains("pin", StringComparison.OrdinalIgnoreCase) ||
                 name.Contains("cvv", StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }

            return false;
        }
        catch
        {
            return false;
        }
    }

    public GuardedContent GetUiTree(nint? hwnd = null, int maxNodes = 80)
    {
        var sb = new StringBuilder();
        var limit = Math.Clamp(maxNodes, 10, 250);
        var count = 0;

        try
        {
            var root = hwnd.HasValue && hwnd.Value != 0
                ? AutomationElement.FromHandle(hwnd.Value)
                : AutomationElement.FocusedElement is { } fe
                    ? GetTopLevelParent(fe)
                    : AutomationElement.RootElement;

            if (root is not null)
                Walk(root, 0, ref count, limit, sb);
            else
                sb.AppendLine("(no accessible window)");
        }
        catch (Exception ex)
        {
            sb.AppendLine($"(ui automation error: {ex.Message})");
        }

        return UntrustedContentGuard.SanitizeAndWrap(sb.ToString(), "windows_ui_automation");
    }

    private static AutomationElement GetTopLevelParent(AutomationElement el)
    {
        try
        {
            var walker = TreeWalker.ControlViewWalker;
            var current = el;
            for (int i = 0; i < 16; i++)
            {
                var parent = walker.GetParent(current);
                if (parent is null || parent == AutomationElement.RootElement)
                    break;
                current = parent;
            }
            return current;
        }
        catch
        {
            return el;
        }
    }

    private static void Walk(AutomationElement el, int depth, ref int count, int maxNodes, StringBuilder sb)
    {
        if (count >= maxNodes || depth > 8)
            return;

        try
        {
            var c = el.Current;
            var rect = c.BoundingRectangle;
            var name = c.IsPassword ? "[PASSWORD_REDACTED]" : Truncate(c.Name, 80);
            var type = c.ControlType?.ProgrammaticName.Replace("ControlType.", "", StringComparison.Ordinal) ?? "Unknown";
            var center = rect.IsEmpty || double.IsInfinity(rect.Left)
                ? string.Empty
                : $" center=({(int)(rect.Left + rect.Width / 2)},{(int)(rect.Top + rect.Height / 2)})";

            if (!string.IsNullOrWhiteSpace(name) || type is "Button" or "Edit" or "MenuItem" or "TabItem" or "ListItem" or "Hyperlink" or "Window")
            {
                sb.Append(' ', depth * 2);
                sb.Append($"[{type}] \"{name}\"");
                if (!string.IsNullOrWhiteSpace(c.AutomationId))
                    sb.Append($" id=\"{Truncate(c.AutomationId, 40)}\"");
                sb.AppendLine(center);
                count++;
            }

            var child = TreeWalker.ControlViewWalker.GetFirstChild(el);
            while (child is not null && count < maxNodes)
            {
                Walk(child, depth + 1, ref count, maxNodes, sb);
                child = TreeWalker.ControlViewWalker.GetNextSibling(child);
            }
        }
        catch
        {
            // Ignore transient UI elements that disappear mid-walk
        }
    }

    private static string Truncate(string? value, int max)
    {
        if (string.IsNullOrEmpty(value))
            return string.Empty;
        var clean = value.Replace('\r', ' ').Replace('\n', ' ').Trim();
        return clean.Length <= max ? clean : clean[..max] + "…";
    }
}
