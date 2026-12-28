// Runs the brief's example through MCP: discover, create, approve, pay, final summary.
// Each identity gets its own server process, as separate staff members would.
using System.Text.Json;
using CommunityBridge.Core;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

var output = new DirectoryInfo(AppContext.BaseDirectory); // demo/<project>/bin/<configuration>/<framework>
var root = output.Parent!.Parent!.Parent!.Parent!.Parent!.FullName;
var serverDll = Path.Combine(root, "src", "CommunityBridge.Server", "bin", output.Parent.Name, output.Name, "CommunityBridge.Server.dll");

// The demo has its own database, so it gives the same result on every run.
var database = Path.Combine(root, "data", "demo.db");
Database.Reset(database);

await using var caseWorker = await ConnectAsync("bridge-caseworker");
await using var manager = await ConnectAsync("bridge-manager");
await using var finance = await ConnectAsync("bridge-finance");

Console.WriteLine("1. Discover tools");
foreach (var tool in await caseWorker.ListToolsAsync())
    Console.WriteLine($"   {tool.Name}: {tool.Description}");

Console.WriteLine("\n2. Case worker looks up a participant and a fund, then submits $300");
var participantId = Id((await CallAsync(caseWorker, "list_participants")).GetProperty("participants")[0]);
var fundId = Id((await CallAsync(caseWorker, "list_funds")).GetProperty("funds")[0]);
var created = await CallAsync(caseWorker, "create_assistance_request", new()
{
    ["participantId"] = participantId, ["fundId"] = fundId, ["amount"] = "300.00",
    ["purpose"] = "January rent", ["idempotencyKey"] = Guid.NewGuid().ToString(),
});
var request = new Dictionary<string, object?> { ["requestId"] = Id(created.GetProperty("request")) };
PrintStatus(created);

Console.WriteLine("\n3. Program manager approves");
PrintStatus(await CallAsync(manager, "approve_request", request));

Console.WriteLine("\n4. Finance records the simulated payment");
PrintStatus(await CallAsync(finance, "record_payment", request));

Console.WriteLine("\n5. Final funding summary");
var fund = (await CallAsync(finance, "get_funding_summary", new() { ["fundId"] = fundId })).GetProperty("funds")[0];
Console.WriteLine($"   {fund}");

var actual = $"committed {fund.GetProperty("committed")}, paid {fund.GetProperty("paid")}, available {fund.GetProperty("available")}";
const string expected = "committed 0.00, paid 300.00, available 9700.00";
Console.WriteLine(actual == expected ? $"\nPASS: {actual}" : $"\nFAIL: expected {expected}; got {actual}");
return actual == expected ? 0 : 1;

Task<McpClient> ConnectAsync(string staffId) => McpClient.CreateAsync(new StdioClientTransport(new StdioClientTransportOptions
{
    Name = staffId,
    Command = "dotnet",
    Arguments = [serverDll],
    EnvironmentVariables = new Dictionary<string, string?>
    {
        [Database.PathVariable] = database,
        ["COMMUNITY_BRIDGE_STAFF_ID"] = staffId,
    },
}));

static async Task<JsonElement> CallAsync(McpClient client, string tool, Dictionary<string, object?>? arguments = null)
{
    var result = await client.CallToolAsync(tool, arguments);
    return result.IsError is true
        ? throw new InvalidOperationException($"{tool} failed: {((TextContentBlock)result.Content[0]).Text}")
        : result.StructuredContent!.Value;
}

static string Id(JsonElement item) => item.GetProperty("id").GetString()!;

static void PrintStatus(JsonElement result) =>
    Console.WriteLine($"   {Id(result.GetProperty("request"))}: {result.GetProperty("request").GetProperty("status")}");
