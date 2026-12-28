using System.Text.Json;
using CommunityBridge.Core;
using CommunityBridge.Server;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ModelContextProtocol;

// Trusted launcher configuration. Nothing a client sends can change these values (R-10).
var databasePath = Database.ConfiguredPath();
var staffId = Environment.GetEnvironmentVariable("COMMUNITY_BRIDGE_STAFF_ID");

if (string.IsNullOrWhiteSpace(staffId))
    return Refuse("COMMUNITY_BRIDGE_STAFF_ID is not set.");
if (!File.Exists(databasePath) || !Database.IsCommunityBridgeDatabase(databasePath))
    return Refuse($"No Community Bridge database at {Path.GetFullPath(databasePath)}. Create one with the reset command (see README.md).");
try
{
    new FundingService(databasePath, staffId).VerifyIdentity();
}
catch (FundingException e)
{
    return Refuse($"Cannot start as '{staffId}': {e.Message}");
}

var builder = Host.CreateApplicationBuilder();
builder.Logging.ClearProviders();
builder.Logging.SetMinimumLevel(LogLevel.Warning);
builder.Logging.AddConsole(o => o.LogToStandardErrorThreshold = LogLevel.Trace); // stdout is for MCP only (R-16).
builder.Services.AddSingleton(services =>
{
    var logger = services.GetRequiredService<ILogger<FundingService>>();
    return new FundingService(databasePath, staffId, e => logger.LogError(e, "Unexpected failure; transaction rolled back"));
});

// The SDK's own enum converter would win over the one on RequestStatus and accept
// numbers, so an unknown status such as 99 would silently match nothing.
var toolJson = new JsonSerializerOptions(McpJsonUtilities.DefaultOptions);
toolJson.Converters.Insert(0, new StatusNameConverter());

builder.Services.AddMcpServer()
    .WithStdioServerTransport()
    .WithTools<FundingTools>(toolJson)
    .WithRequestFilters(filters => filters.AddCallToolFilter(ToolErrors.Filter));
await builder.Build().RunAsync();
return 0;

static int Refuse(string message)
{
    Console.Error.WriteLine(message);
    return 1;
}
