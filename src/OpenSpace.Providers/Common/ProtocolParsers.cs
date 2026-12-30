using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using OpenSpace.Providers.Models;

namespace OpenSpace.Providers.Common;

/// <summary>
/// Pure protocol/output parsers shared by the official providers and covered by unit tests.
/// </summary>
public static partial class ProtocolParsers
{
    public static bool IsClaudeSignedIn(string output)
    {
        try
        {
            return JsonNode.Parse(output) is JsonObject status &&
                status["loggedIn"] is JsonValue flag && flag.TryGetValue<bool>(out var signedIn) && signedIn;
        }
        catch (System.Text.Json.JsonException) { return false; }
    }

    public static string? ExtractFirstHttpsUrl(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;
        var match = HttpsUrlRegex().Match(text);
        return match.Success ? match.Value.TrimEnd(')', ']', '.', ',', ';') : null;
    }

    public static IReadOnlyList<AgentModelInfo> ParseAgyModelsOutput(string? rawOutput)
    {
        var results = new List<AgentModelInfo>();
        if (!string.IsNullOrWhiteSpace(rawOutput))
        {
            foreach (var rawLine in rawOutput.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
            {
                var line = rawLine.Trim();
                if (line.Length < 2 ||
                    line.StartsWith("Fetching", StringComparison.OrdinalIgnoreCase) ||
                    line.StartsWith("Error:", StringComparison.OrdinalIgnoreCase) ||
                    line.StartsWith("Available", StringComparison.OrdinalIgnoreCase) ||
                    line.StartsWith("---", StringComparison.Ordinal))
                    continue;

                var cleaned = line.TrimStart('*', '-', '•', ' ').Trim();
                if (string.IsNullOrWhiteSpace(cleaned))
                    continue;

                var id = cleaned.Split([' ', '\t', ':'], 2, StringSplitOptions.RemoveEmptyEntries)[0];
                if (string.IsNullOrWhiteSpace(id))
                    continue;

                var isDefault = id.Contains("helium", StringComparison.OrdinalIgnoreCase);
                var name = cleaned.Split('\t', 2, StringSplitOptions.TrimEntries).Last();
                results.Add(new AgentModelInfo(id, name.Length == 0 ? id : name, isDefault));
            }
        }

        if (results.Count == 0)
        {
            // Default free-tier recommendation per project spec; dynamically replaced when signed in.
            results.Add(new AgentModelInfo("helium", "Helium (default account gratuito)", IsDefault: true));
            results.Add(new AgentModelInfo("hydrogen", "Hydrogen (se disponibile sull'account)", IsDefault: false));
        }
        else if (!results.Any(m => m.IsDefault))
        {
            results[0] = results[0] with { IsDefault = true };
        }

        return results;
    }

    public static (string? TextDelta, bool IsThought, string? ToolName, string? ToolStatus) ParseAcpSessionUpdate(JsonObject? @params)
    {
        var update = @params?["update"] as JsonObject ?? @params;
        if (update is null)
            return (null, false, null, null);

        var sessionUpdate = update["sessionUpdate"]?.GetValue<string>()
            ?? update["type"]?.GetValue<string>()
            ?? string.Empty;

        switch (sessionUpdate)
        {
            case "agent_message_chunk":
            case "message":
                var contentText = ExtractContentText(update["content"]) ?? update["text"]?.GetValue<string>();
                return (contentText, false, null, null);
            case "agent_thought_chunk":
            case "thought":
                var thoughtText = ExtractContentText(update["content"]) ?? update["text"]?.GetValue<string>();
                return (thoughtText, true, null, null);
            case "tool_call":
            case "tool_call_update":
                var title = update["title"]?.GetValue<string>() ?? update["name"]?.GetValue<string>() ?? "tool";
                var status = update["status"]?.GetValue<string>() ?? "in_progress";
                return (null, false, title, status);
            default:
                var fallback = ExtractContentText(update["content"]);
                return (fallback, false, null, null);
        }
    }

    public static JsonObject BuildAcpPermissionResponse(JsonArray? options, AgentApprovalResponse decision)
    {
        var kind = decision.Approved ? "allow_once" : "reject_once";
        var optionId = decision.CancelTurn ? null : options?.OfType<JsonObject>()
            .FirstOrDefault(option => option["kind"] is JsonValue value &&
                value.TryGetValue<string>(out var optionKind) && optionKind == kind)?["optionId"] as JsonValue;
        var outcome = optionId is not null && optionId.TryGetValue<string>(out var id) && !string.IsNullOrWhiteSpace(id)
            ? new JsonObject { ["outcome"] = "selected", ["optionId"] = id }
            : new JsonObject { ["outcome"] = "cancelled" };
        return new JsonObject { ["outcome"] = outcome };
    }

    public static (string? TextDelta, bool IsTurnCompleted, string? ErrorMessage, long Tokens) ParseClaudeStreamJsonLine(string line)
    {
        var streamedText = false;
        return ParseClaudeStreamJsonLine(line, ref streamedText);
    }

    public static (string? TextDelta, bool IsTurnCompleted, string? ErrorMessage, long Tokens) ParseClaudeStreamJsonLine(string line, ref bool streamedText)
    {
        JsonObject? obj;
        try
        {
            obj = JsonNode.Parse(line) as JsonObject;
        }
        catch
        {
            return (null, false, null, 0);
        }

        if (obj is null)
            return (null, false, null, 0);

        var type = obj["type"] is JsonValue typeValue && typeValue.TryGetValue<string>(out var value) ? value : null;
        switch (type)
        {
            case "stream_event":
                var evt = obj["event"] as JsonObject;
                var delta = evt?["delta"] as JsonObject;
                if (delta?["type"]?.GetValue<string>() == "text_delta" &&
                    delta["text"]?.GetValue<string>() is { Length: > 0 } chunk)
                {
                    streamedText = true;
                    return (chunk, false, null, 0);
                }
                return (null, false, null, 0);

            case "assistant":
                if (streamedText)
                {
                    streamedText = false;
                    return (null, false, null, 0);
                }
                var contentArr = obj["message"]?["content"] as JsonArray;
                if (contentArr is not null)
                {
                    var parts = contentArr
                        .OfType<JsonObject>()
                        .Where(c => c["type"]?.GetValue<string>() == "text")
                        .Select(c => c["text"]?.GetValue<string>())
                        .Where(t => !string.IsNullOrEmpty(t));
                    var combined = string.Join("", parts);
                    return (string.IsNullOrEmpty(combined) ? null : combined, false, null, 0);
                }
                return (null, false, null, 0);

            case "result":
                streamedText = false;
                var isErr = obj["is_error"]?.GetValue<bool>() == true;
                var resultText = obj["result"]?.GetValue<string>();
                long tokens = 0;
                if (obj["usage"] is JsonObject usage)
                {
                    tokens += usage["input_tokens"]?.GetValue<long>() ?? 0;
                    tokens += usage["output_tokens"]?.GetValue<long>() ?? 0;
                }
                return (null, true, isErr ? (resultText ?? "Claude Code error") : null, tokens);

            case "error":
                streamedText = false;
                return (null, true, obj["message"]?.GetValue<string>() ?? obj["error"]?.ToJsonString(), 0);

            default:
                return (null, false, null, 0);
        }
    }

    private static string? ExtractContentText(JsonNode? contentNode)
    {
        if (contentNode is null)
            return null;
        if (contentNode is JsonValue val && val.TryGetValue<string>(out var s))
            return s;
        if (contentNode is JsonObject obj && obj["text"] is JsonValue tv && tv.TryGetValue<string>(out var ts))
            return ts;
        if (contentNode is JsonArray arr)
        {
            var texts = arr
                .OfType<JsonObject>()
                .Select(item => item["text"]?.GetValue<string>())
                .Where(t => !string.IsNullOrEmpty(t));
            var joined = string.Join("", texts);
            return string.IsNullOrEmpty(joined) ? null : joined;
        }
        return null;
    }

    [GeneratedRegex(@"https://[^\s""'<>]+", RegexOptions.IgnoreCase)]
    private static partial Regex HttpsUrlRegex();
}
