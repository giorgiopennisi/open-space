using System.Text.Json;
using System.Text.Json.Nodes;

namespace OpenSpace.Mcp.Server;

/// <summary>
/// Runs the newline-delimited JSON-RPC 2.0 MCP loop over stdio.
/// Diagnostics go exclusively to stderr so stdout stays clean JSON-RPC.
/// </summary>
public sealed class McpStdioServer
{
    private readonly McpToolDispatcher _dispatcher;

    public McpStdioServer(McpToolDispatcher dispatcher)
    {
        _dispatcher = dispatcher;
    }

    public async Task RunAsync(TextReader input, TextWriter output, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            var line = await input.ReadLineAsync(ct).ConfigureAwait(false);
            if (line is null)
                break;
            line = line.TrimStart('\uFEFF');
            if (string.IsNullOrWhiteSpace(line))
                continue;

            JsonObject? msg;
            try
            {
                msg = JsonNode.Parse(line) as JsonObject;
            }
            catch (JsonException ex)
            {
                await WriteErrorAsync(output, null, -32700, $"Parse error: {ex.Message}").ConfigureAwait(false);
                continue;
            }

            var idNode = msg?["id"];
            var validId = idNode is JsonValue id &&
                (id.TryGetValue<string>(out _) || id.TryGetValue<long>(out _));
            if (msg is null ||
                msg["jsonrpc"] is not JsonValue version || !version.TryGetValue<string>(out var protocol) || protocol != "2.0" ||
                msg["method"] is not JsonValue methodValue || !methodValue.TryGetValue<string>(out var method) || string.IsNullOrWhiteSpace(method) ||
                (msg.ContainsKey("id") && !validId))
            {
                await WriteErrorAsync(output, validId ? idNode!.DeepClone() : null, -32600, "Invalid Request.").ConfigureAwait(false);
                continue;
            }

            // Notifications have no id and require no response.
            if (idNode is null)
                continue;

            idNode = idNode.DeepClone();
            try
            {
                var @params = msg["params"] as JsonObject;
                if (msg["params"] is not null && @params is null)
                    throw new ArgumentException("Expected params to be an object.");

                JsonNode result = method switch
                {
                    "initialize" => _dispatcher.HandleInitialize(@params),
                    "ping" => new JsonObject(),
                    "tools/list" => _dispatcher.HandleToolsList(),
                    "tools/call" => await DispatchToolCallAsync(@params, ct).ConfigureAwait(false),
                    _ => throw new NotSupportedException($"Unknown method '{method}'.")
                };

                await WriteResultAsync(output, idNode, result).ConfigureAwait(false);
            }
            catch (NotSupportedException ex)
            {
                await WriteErrorAsync(output, idNode, -32601, ex.Message).ConfigureAwait(false);
            }
            catch (ArgumentException ex)
            {
                await WriteErrorAsync(output, idNode, -32602, ex.Message).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                await WriteErrorAsync(output, idNode, -32603, ex.Message).ConfigureAwait(false);
            }
        }
    }

    private async Task<JsonObject> DispatchToolCallAsync(JsonObject? @params, CancellationToken ct)
    {
        if (@params?["name"] is not JsonValue name || !name.TryGetValue<string>(out var toolName) || string.IsNullOrWhiteSpace(toolName))
            throw new ArgumentException("tools/call requires a non-empty tool name.");
        if (@params["arguments"] is not null && @params["arguments"] is not JsonObject)
            throw new ArgumentException("tools/call requires arguments to be an object.");

        var callResult = await _dispatcher.CallToolAsync(toolName, @params["arguments"] as JsonObject, ct).ConfigureAwait(false);
        var contentArray = new JsonArray();
        foreach (var item in callResult.Content)
        {
            var obj = new JsonObject { ["type"] = item.Type };
            if (item.Text is not null) obj["text"] = item.Text;
            if (item.Data is not null) obj["data"] = item.Data;
            if (item.MimeType is not null) obj["mimeType"] = item.MimeType;
            contentArray.Add(obj);
        }

        return new JsonObject
        {
            ["content"] = contentArray,
            ["isError"] = callResult.IsError
        };
    }

    private static async Task WriteResultAsync(TextWriter output, JsonNode id, JsonNode result)
    {
        var envelope = new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = id,
            ["result"] = result
        };
        await output.WriteLineAsync(envelope.ToJsonString()).ConfigureAwait(false);
        await output.FlushAsync().ConfigureAwait(false);
    }

    private static async Task WriteErrorAsync(TextWriter output, JsonNode? id, int code, string message)
    {
        var envelope = new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = id,
            ["error"] = new JsonObject
            {
                ["code"] = code,
                ["message"] = message
            }
        };
        await output.WriteLineAsync(envelope.ToJsonString()).ConfigureAwait(false);
        await output.FlushAsync().ConfigureAwait(false);
    }
}
