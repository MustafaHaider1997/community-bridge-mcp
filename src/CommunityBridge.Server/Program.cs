using System.ComponentModel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

var builder = Host.CreateApplicationBuilder();
builder.Logging.ClearProviders();
builder.Logging.AddConsole(o => o.LogToStandardErrorThreshold = LogLevel.Trace);
builder.Services.AddMcpServer()
    .WithStdioServerTransport()
    .WithTools<ProbeTools>()
    .WithRequestFilters(f => f.AddCallToolFilter(next => async (request, ct) =>
    {
        try { return await next(request, ct); }
        catch (Exception e)
        {
            return new CallToolResult { IsError = true, Content = [new TextContentBlock { Text = $"{e.GetType().Name}: {e.Message}" }] };
        }
    }));
await builder.Build().RunAsync();

/// <summary>T1 scaffold only; replaced by the real tools in T4.</summary>
[McpServerToolType]
public sealed class ProbeTools
{
    public sealed record Echo(string Text, string? Note);

    [McpServerTool(Name = "probe", ReadOnly = true, UseStructuredContent = true), Description("Echo text.")]
    public Echo Probe(string text, int limit = 50) =>
        text == "fail" ? throw new InvalidOperationException("boom") : new Echo(text, null);
}
