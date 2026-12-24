using System.Text.Json;
using ModelContextProtocol.Protocol;

namespace CommunityBridge.E2E.Tests;

public class ProbeTests(ITestOutputHelper output)
{
    [Fact]
    public async Task One_call_succeeds_over_stdio()
    {
        await using var client = await ServerProcess.StartAsync("unused", "x");
        foreach (var t in await client.ListToolsAsync(cancellationToken: TestContext.Current.CancellationToken))
            output.WriteLine(JsonSerializer.Serialize(t.ProtocolTool));
        async Task<CallToolResult> Call(string label, Dictionary<string, object?> args)
        {
            var r = await client.CallToolAsync("probe", args, cancellationToken: TestContext.Current.CancellationToken);
            output.WriteLine($"{label}: isError={r.IsError} structured={r.StructuredContent} text={(r.Content[0] as TextContentBlock)?.Text}");
            return r;
        }
        var ok = await Call("ok", new() { ["text"] = "hi" });
        await Call("throws", new() { ["text"] = "fail" });
        await Call("missing", new());
        await Call("number for string", new() { ["text"] = 300 });
        await Call("text for int", new() { ["text"] = "hi", ["limit"] = "abc" });
        await Call("null for string", new() { ["text"] = null });
        await Call("extra", new() { ["text"] = "hi", ["role"] = "ProgramManager" });
        Assert.NotEqual(true, ok.IsError);
        Assert.Equal("hi", ok.StructuredContent!.Value.GetProperty("text").GetString());
    }
}
