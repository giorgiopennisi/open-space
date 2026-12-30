using System.Diagnostics;
using System.Text.Json.Nodes;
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
    public void ClaudeStream_OmitsTheSnapshotOfTextAlreadyStreamed()
    {
        var streamedText = false;
        const string delta = """{"type":"stream_event","event":{"delta":{"type":"text_delta","text":"Hello"}}}""";
        const string snapshot = """{"type":"assistant","message":{"content":[{"type":"text","text":"Hello"}]}}""";

        Assert.Equal("Hello", ProtocolParsers.ParseClaudeStreamJsonLine(delta, ref streamedText).TextDelta);
        Assert.Null(ProtocolParsers.ParseClaudeStreamJsonLine(snapshot, ref streamedText).TextDelta);
        Assert.Equal("Hello", ProtocolParsers.ParseClaudeStreamJsonLine(snapshot, ref streamedText).TextDelta);
    }

    [Theory]
    [InlineData(true, false, "single", "selected")]
    [InlineData(false, false, "deny", "selected")]
    [InlineData(true, true, null, "cancelled")]
    public void AcpPermission_UsesTheOneTimeOption(bool approved, bool cancel, string? optionId, string expectedOutcome)
    {
        var options = JsonNode.Parse("""
            [{"optionId":"remember","kind":"allow_always","name":"Sempre"},
             {"optionId":"deny","kind":"reject_once","name":"Rifiuta"},
             {"optionId":"single","kind":"allow_once","name":"Una volta"}]
            """)!.AsArray();

        var response = ProtocolParsers.BuildAcpPermissionResponse(options, new AgentApprovalResponse("1", approved, CancelTurn: cancel));

        Assert.Equal(expectedOutcome, response["outcome"]!["outcome"]!.GetValue<string>());
        Assert.Equal(optionId, response["outcome"]!["optionId"]?.GetValue<string>());
    }

    [Fact]
    public async Task JsonRpcClient_ContinuesAfterAnInvalidNotification()
    {
        var executable = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            "System32", "WindowsPowerShell", "v1.0", "powershell.exe");
        var startInfo = new ProcessStartInfo { FileName = executable };
        foreach (var argument in new[] { "-NoProfile", "-NonInteractive", "-Command" })
            startInfo.ArgumentList.Add(argument);
        startInfo.ArgumentList.Add("""
            $request = [Console]::ReadLine() | ConvertFrom-Json
            [Console]::WriteLine('{"jsonrpc":"2.0","method":false}')
            [Console]::WriteLine((@{jsonrpc='2.0';id=$request.id;result=@{ok=$true}} | ConvertTo-Json -Compress))
            """);

        await using var transport = new JsonRpcStdioTransport(startInfo);
        transport.StartReading();
        var result = await transport.SendRequestAsync("test", null, TimeSpan.FromSeconds(10));

        Assert.True(result["ok"]!.GetValue<bool>());
    }

    [Theory]
    [InlineData("{\"loggedIn\":true}", true)]
    [InlineData("{\"loggedIn\":false}", false)]
    [InlineData("{\"loggedIn\":\"true\"}", false)]
    [InlineData("not signed in", false)]
    public void Claude_UsesActualCliLoginState(string json, bool expected) =>
        Assert.Equal(expected, ProtocolParsers.IsClaudeSignedIn(json));

    [Fact]
    public void GoogleModelPicker_DisplaysFriendlyTextButSendsTheId()
    {
        var model = Assert.Single(ProtocolParsers.ParseAgyModelsOutput("gemini-helium-low\tGemini Helium (Low)"));
        Assert.Equal("gemini-helium-low", model.Id);
        Assert.Equal("Gemini Helium (Low)", model.DisplayName);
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
