using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace OpenSpace.Safety;

public sealed record ActionLogEntry(
    DateTimeOffset TimestampUtc,
    string Action,
    string Target,
    string Decision,
    string Risk,
    string Outcome,
    string Provider,
    string? Details = null);

public interface IActionLog
{
    void Record(ActionLogEntry entry);
    IReadOnlyList<ActionLogEntry> GetRecent(int maxCount = 200);
    string ExportReadableReport(string language = "it");
    void Clear();
}

/// <summary>
/// Redacts secrets, tokens, auth codes, and typed payloads before anything hits disk or UI logs.
/// </summary>
public static partial class LogRedactor
{
    public static string Redact(string? input)
    {
        if (string.IsNullOrEmpty(input))
            return string.Empty;

        var result = input;
        result = BearerRegex().Replace(result, "Bearer [REDACTED]");
        result = ApiKeyRegex().Replace(result, "[REDACTED_KEY]");
        result = GoogleAuthCodeRegex().Replace(result, "[REDACTED_AUTH_CODE]");
        result = PasswordAssignmentRegex().Replace(result, "$1=[REDACTED]");
        return result;
    }

    public static string SummarizeTypedText(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return "(empty)";
        return $"[text length={text.Length}]";
    }

    [GeneratedRegex(@"Bearer\s+[A-Za-z0-9\-._~+/]+=*", RegexOptions.IgnoreCase)]
    private static partial Regex BearerRegex();

    [GeneratedRegex(@"\b(sk-[A-Za-z0-9_-]{16,}|AIza[0-9A-Za-z\-_]{20,}|ghp_[A-Za-z0-9]{20,}|ya29\.[A-Za-z0-9\-_]{16,})\b")]
    private static partial Regex ApiKeyRegex();

    [GeneratedRegex(@"\b4/[0-9A-Za-z\-_]{20,}\b")]
    private static partial Regex GoogleAuthCodeRegex();

    [GeneratedRegex(@"\b(password|passwd|pwd|secret|token|api[_-]?key)\s*[:=]\s*\S+", RegexOptions.IgnoreCase)]
    private static partial Regex PasswordAssignmentRegex();
}

public sealed class JsonlActionLog : IActionLog
{
    private readonly object _lock = new();
    private readonly List<ActionLogEntry> _memory = [];
    private readonly string _filePath;
    private long _lastFileLength = -1;
    private DateTime _lastFileWriteUtc = DateTime.MinValue;
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = false };

    public string FilePath => _filePath;

    public JsonlActionLog(string? filePath = null)
    {
        _filePath = filePath ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "OpenSpace",
            "logs",
            "actions.jsonl");
    }

    public void Record(ActionLogEntry entry)
    {
        var sanitized = entry with
        {
            Target = LogRedactor.Redact(entry.Target),
            Details = entry.Details is null ? null : LogRedactor.Redact(entry.Details)
        };

        lock (_lock)
        {
            _memory.Add(sanitized);
            if (_memory.Count > 1000)
                _memory.RemoveAt(0);

            try
            {
                var dir = Path.GetDirectoryName(_filePath);
                if (!string.IsNullOrEmpty(dir))
                    Directory.CreateDirectory(dir);
                File.AppendAllText(_filePath, JsonSerializer.Serialize(sanitized, JsonOpts) + Environment.NewLine, Encoding.UTF8);
            }
            catch
            {
                // Logging must never crash safety enforcement.
            }
        }
    }

    public IReadOnlyList<ActionLogEntry> GetRecent(int maxCount = 200)
    {
        lock (_lock)
        {
            if (File.Exists(_filePath))
            {
                try
                {
                    var info = new FileInfo(_filePath);
                    if (_memory.Count == 0 || info.Length != _lastFileLength || info.LastWriteTimeUtc != _lastFileWriteUtc)
                    {
                        var loaded = new List<ActionLogEntry>();
                        foreach (var line in File.ReadLines(_filePath).TakeLast(1000))
                        {
                            if (string.IsNullOrWhiteSpace(line))
                                continue;
                            try
                            {
                                var parsed = JsonSerializer.Deserialize<ActionLogEntry>(line, JsonOpts);
                                if (parsed is not null)
                                    loaded.Add(parsed);
                            }
                            catch (JsonException)
                            {
                                // Keep valid records on either side of an incomplete line.
                            }
                        }
                        _memory.Clear();
                        _memory.AddRange(loaded);
                        _lastFileLength = info.Length;
                        _lastFileWriteUtc = info.LastWriteTimeUtc;
                    }
                }
                catch
                {
                    // Retry on the next read after a transient sharing failure.
                }
            }

            var skip = Math.Max(0, _memory.Count - maxCount);
            return _memory.Skip(skip).ToList();
        }
    }

    public string ExportReadableReport(string language = "it")
    {
        var isEn = string.Equals(language, "en", StringComparison.OrdinalIgnoreCase);
        var entries = GetRecent(500);
        var sb = new StringBuilder();
        sb.AppendLine(isEn ? "# Open Space — Action Log" : "# Open Space — Registro azioni");
        sb.AppendLine();
        sb.AppendLine(isEn
            ? "| Timestamp (UTC) | Provider | Action | Target | Risk | Decision | Outcome | Details |"
            : "| Data/Ora (UTC) | Fornitore | Azione | Bersaglio | Rischio | Decisione | Esito | Dettagli |");
        sb.AppendLine("|---|---|---|---|---|---|---|---|");

        foreach (var e in entries)
        {
            sb.AppendLine($"| {e.TimestampUtc:yyyy-MM-dd HH:mm:ss} | {MarkdownCell(e.Provider)} | {MarkdownCell(e.Action)} | {MarkdownCell(e.Target)} | {MarkdownCell(e.Risk)} | {MarkdownCell(e.Decision)} | {MarkdownCell(e.Outcome)} | {MarkdownCell(e.Details)} |");
        }

        return sb.ToString();
    }

    private static string MarkdownCell(string? value) =>
        (value ?? string.Empty).Replace("|", "\\|").Replace("\r", " ").Replace("\n", " ");

    public void Clear()
    {
        lock (_lock)
        {
            _memory.Clear();
            _lastFileLength = -1;
            _lastFileWriteUtc = DateTime.MinValue;
            try
            {
                if (File.Exists(_filePath))
                    File.Delete(_filePath);
            }
            catch
            {
                // Ignore IO lock
            }
        }
    }
}
