using System.Diagnostics;
using System.Text.Json;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace CommunityBridge.E2E.Tests;

/// <summary>Starts the real server executable and talks to it over stdio.</summary>
public static class ServerProcess
{
    private static readonly string Dll = FindServerDll();

    public static Task<McpClient> ConnectAsync(string database, string staffId) =>
        McpClient.CreateAsync(new StdioClientTransport(new StdioClientTransportOptions
        {
            Name = staffId,
            Command = "dotnet",
            Arguments = [Dll],
            EnvironmentVariables = new Dictionary<string, string?>
            {
                ["COMMUNITY_BRIDGE_DB"] = database,
                ["COMMUNITY_BRIDGE_STAFF_ID"] = staffId,
            },
        }), cancellationToken: TestContext.Current.CancellationToken);

    /// <summary>Runs the server without an MCP client, so raw stdout and stderr can be inspected.</summary>
    public static async Task<(int ExitCode, string Stdout, string Stderr)> RunRawAsync(string database, string? staffId, params string[] input)
    {
        var start = new ProcessStartInfo("dotnet", [Dll])
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        start.Environment["COMMUNITY_BRIDGE_DB"] = database;
        start.Environment.Remove("COMMUNITY_BRIDGE_STAFF_ID");
        if (staffId is not null)
            start.Environment["COMMUNITY_BRIDGE_STAFF_ID"] = staffId;

        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        if (input.Length > 0)
        {
            foreach (var line in input)
                await process.StandardInput.WriteLineAsync(line);
            await process.StandardInput.FlushAsync();
            await Task.Delay(2000); // Let every reply arrive before stdin closes.
        }
        try { process.StandardInput.Close(); }
        catch (IOException) { } // The server has already exited.
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        await process.WaitForExitAsync(timeout.Token);
        return (process.ExitCode, await stdout, await stderr);
    }

    /// <summary>Calls a tool that must succeed and returns its structured content.</summary>
    public static async Task<JsonElement> OkAsync(this McpClient client, string tool, object? args = null)
    {
        var result = await client.CallAsync(tool, args);
        Assert.False(result.IsError ?? false, Text(result));
        Assert.Equal(result.StructuredContent!.Value.GetRawText(), Text(result)); // Same JSON as text, per the contract.
        return result.StructuredContent.Value;
    }

    /// <summary>Calls a tool that must fail in the contract's error format and returns the error.</summary>
    public static async Task<JsonElement> FailAsync(this McpClient client, string code, string tool, object? args = null)
    {
        var result = await client.CallAsync(tool, args);
        Assert.True(result.IsError);
        Assert.Null(result.StructuredContent);
        var error = JsonDocument.Parse(Text(result)).RootElement.GetProperty("error");
        Assert.Equal(code, error.GetProperty("code").GetString());
        return error;
    }

    public static async Task<CallToolResult> CallAsync(this McpClient client, string tool, object? args = null) =>
        await client.CallToolAsync(tool,
            JsonSerializer.SerializeToElement(args ?? new { }).EnumerateObject().ToDictionary(p => p.Name, p => (object?)p.Value),
            cancellationToken: TestContext.Current.CancellationToken);

    public static string Text(CallToolResult result) => Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text;

    // This assembly runs from tests/<project>/bin/<configuration>/<framework>.
    private static string FindServerDll()
    {
        var output = new DirectoryInfo(AppContext.BaseDirectory);
        var root = output.Parent!.Parent!.Parent!.Parent!.Parent!.FullName;
        return Path.Combine(root, "src", "CommunityBridge.Server", "bin", output.Parent.Name, output.Name, "CommunityBridge.Server.dll");
    }
}
