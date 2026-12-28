using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using OpenSpace.Mcp.Models;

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

            if (msg is null)
                continue;

            var idNode = msg["id"]?.DeepClone();
            var method = msg["method"]?.GetValue<string>();
            var @params = msg["params"] as JsonObject;

            if (string.IsNullOrWhiteSpace(method))
                continue;

            // Notifications have no id and require no response.
            if (idNode is null)
                continue;

            try
            {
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
            catch (Exception ex)
            {
                await WriteErrorAsync(output, idNode, -32603, ex.Message).ConfigureAwait(false);
            }
        }
    }

    private async Task<JsonObject> DispatchToolCallAsync(JsonObject? @params, CancellationToken ct)
    {
        var toolName = @params?["name"]?.GetValue<string>()
            ?? throw new ArgumentException("tools/call requires 'name'.");
        var arguments = @params?["arguments"] as JsonObject;

        var callResult = await _dispatcher.CallToolAsync(toolName, arguments, ct).ConfigureAwait(false);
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
