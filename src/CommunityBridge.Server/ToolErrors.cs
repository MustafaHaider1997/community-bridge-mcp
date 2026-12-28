using System.Text.Json;
using System.Text.Json.Serialization;
using CommunityBridge.Core;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace CommunityBridge.Server;

/// <summary>Turns failures into the error format in docs/tool-contracts.md.</summary>
public static class ToolErrors
{
    private static readonly JsonSerializerOptions Json = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    public static McpRequestHandler<CallToolRequestParams, CallToolResult> Filter(
        McpRequestHandler<CallToolRequestParams, CallToolResult> next) => async (request, cancellationToken) =>
    {
        try
        {
            return await next(request, cancellationToken);
        }
        catch (FundingException e)
        {
            return Error(e.Code, e.Message, e.CurrentStatus);
        }
        // FundingService only throws FundingException, so these come from the SDK reading the arguments.
        catch (Exception e) when (e is ArgumentException or JsonException)
        {
            return Error(ErrorCodes.Validation, "The arguments do not match this tool's input schema.", null);
        }
    };

    private static CallToolResult Error(string code, string message, RequestStatus? currentStatus) => new()
    {
        IsError = true,
        Content = [new TextContentBlock { Text = JsonSerializer.Serialize(new { error = new { code, message, currentStatus } }, Json) }],
    };
}
