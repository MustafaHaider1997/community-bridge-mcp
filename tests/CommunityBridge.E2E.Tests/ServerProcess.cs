using ModelContextProtocol.Client;

namespace CommunityBridge.E2E.Tests;

/// <summary>Starts the real server executable and talks to it over stdio.</summary>
public static class ServerProcess
{
    public static readonly string Dll = FindServerDll();

    public static Task<McpClient> StartAsync(string db, string? staffId) =>
        McpClient.CreateAsync(new StdioClientTransport(new StdioClientTransportOptions
        {
            Name = staffId ?? "anonymous",
            Command = "dotnet",
            Arguments = [Dll],
            EnvironmentVariables = new Dictionary<string, string?>
            {
                ["COMMUNITY_BRIDGE_DB"] = db,
                ["COMMUNITY_BRIDGE_STAFF_ID"] = staffId,
            },
        }));

    // This assembly runs from tests/<project>/bin/<configuration>/net10.0.
    private static string FindServerDll()
    {
        var output = new DirectoryInfo(AppContext.BaseDirectory);
        var configuration = output.Parent!.Name;
        var root = output.Parent!.Parent!.Parent!.Parent!.Parent!.FullName;
        return Path.Combine(root, "src", "CommunityBridge.Server", "bin", configuration, output.Name, "CommunityBridge.Server.dll");
    }
}
