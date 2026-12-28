using System.Text.Json.Nodes;
using OpenSpace.Providers.Anthropic;
using OpenSpace.Providers.Common;
using OpenSpace.Providers.Models;
using OpenSpace.Safety;
using Xunit;

namespace OpenSpace.Tests;

public sealed class ProvidersAndLocalizationTests
{
    [Fact]
    public void ExtractFirstHttpsUrl_ParsesGoogleLoginUrl()
    {
        var line = "Please open https://accounts.google.com/o/oauth2/auth?client_id=123 to continue.";
        Assert.Equal("https://accounts.google.com/o/oauth2/auth?client_id=123", ProtocolParsers.ExtractFirstHttpsUrl(line));
    }

    [Fact]
    public void ParseAgyModelsOutput_DefaultsToHelium()
    {
        var fallback = ProtocolParsers.ParseAgyModelsOutput("Error: Please sign in to view available models.");
        Assert.Contains(fallback, m => m.Id == "helium" && m.IsDefault);
        Assert.Contains(fallback, m => m.Id == "hydrogen");

        var real = ProtocolParsers.ParseAgyModelsOutput("Fetching available models...\n- hydrogen\n- helium (default)");
        Assert.Contains(real, m => m.Id == "helium" && m.IsDefault);
        Assert.Contains(real, m => m.Id == "hydrogen");
    }

    [Fact]
    public void ParseAcpSessionUpdate_ExtractsTextThoughtAndToolCall()
    {
        var msg = JsonNode.Parse("""{"update":{"sessionUpdate":"agent_message_chunk","content":{"type":"text","text":"Ciao"}}}""")!.AsObject();
        var (text, isThought, _, _) = ProtocolParsers.ParseAcpSessionUpdate(msg);
        Assert.Equal("Ciao", text);
        Assert.False(isThought);

        var tool = JsonNode.Parse("""{"update":{"sessionUpdate":"tool_call","title":"capture_screen","status":"completed"}}""")!.AsObject();
        var (_, _, toolName, toolStatus) = ProtocolParsers.ParseAcpSessionUpdate(tool);
        Assert.Equal("capture_screen", toolName);
        Assert.Equal("completed", toolStatus);
    }

    [Fact]
    public void ParseClaudeStreamJsonLine_ParsesDeltaAndResultUsage()
    {
        var deltaLine = """{"type":"stream_event","event":{"delta":{"type":"text_delta","text":"OK"}}}""";
        var (text, done, err, _) = ProtocolParsers.ParseClaudeStreamJsonLine(deltaLine);
        Assert.Equal("OK", text);
        Assert.False(done);
        Assert.Null(err);

        var resultLine = """{"type":"result","is_error":false,"usage":{"input_tokens":120,"output_tokens":30}}""";
        var (_, rDone, rErr, tokens) = ProtocolParsers.ParseClaudeStreamJsonLine(resultLine);
        Assert.True(rDone);
        Assert.Null(rErr);
        Assert.Equal(150, tokens);
    }

    [Fact]
    public async Task ClaudeCodeProvider_RefusesSessionWithoutAnthropicComplianceGate()
    {
        await using var provider = new ClaudeCodeProvider();
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            provider.StartSessionAsync(new ProviderSessionOptions
            {
                WorkingDirectory = Path.GetTempPath(),
                AnthropicComplianceAcknowledged = false
            }));
    }

    [Fact]
    public void Localization_ItalianAndEnglishHaveIdenticalNonEmptyKeys()
    {
        var itKeys = AppLocalizer.Italian.Keys.OrderBy(k => k).ToList();
        var enKeys = AppLocalizer.English.Keys.OrderBy(k => k).ToList();

        Assert.Equal(itKeys, enKeys);
        Assert.All(AppLocalizer.Italian.Values, v => Assert.False(string.IsNullOrWhiteSpace(v)));
        Assert.All(AppLocalizer.English.Values, v => Assert.False(string.IsNullOrWhiteSpace(v)));
    }
}
