using System.ComponentModel;
using CommunityBridge.Core;
using ModelContextProtocol.Server;

namespace CommunityBridge.Server;

/// <summary>The MCP interface. It only maps calls to FundingService; every rule lives there.</summary>
[McpServerToolType]
public sealed class FundingTools(FundingService service)
{
    private const string RequestId = "Request ID.";
    private const string FundId = "Fund ID from list_funds.";

    [McpServerTool(Name = "list_participants", UseStructuredContent = true, ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("List participants in your nonprofit.")]
    public ParticipantList ListParticipants() => service.ListParticipants();

    [McpServerTool(Name = "list_funds", UseStructuredContent = true, ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("List funds in your nonprofit.")]
    public FundList ListFunds() => service.ListFunds();

    [McpServerTool(Name = "create_assistance_request", UseStructuredContent = true, ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Submit an assistance request for an existing participant. It starts Pending and reserves no money. Reuse the same idempotencyKey when retrying. Case workers only.")]
    public CreateResult CreateAssistanceRequest(
        [Description("Participant ID from list_participants.")] string participantId,
        [Description(FundId)] string fundId,
        [Description("Positive USD amount as a string with up to two decimals, such as \"300.00\".")] string amount,
        [Description("What the money is for, 1 to 500 characters.")] string purpose,
        [Description("Unique value for this submission, 1 to 100 characters. Reuse it only to retry.")] string idempotencyKey) =>
        service.CreateRequest(participantId, fundId, amount, purpose, idempotencyKey);

    [McpServerTool(Name = "approve_request", UseStructuredContent = true, ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false)]
    [Description("Approve a Pending request and reserve its full amount against the fund. Program managers only.")]
    public DecisionResult ApproveRequest([Description(RequestId)] string requestId) => service.ApproveRequest(requestId);

    [McpServerTool(Name = "reject_request", UseStructuredContent = true, ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false)]
    [Description("Reject a Pending request. Funding is unchanged. Program managers only.")]
    public DecisionResult RejectRequest([Description(RequestId)] string requestId) => service.RejectRequest(requestId);

    [McpServerTool(Name = "record_payment", UseStructuredContent = true, ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false)]
    [Description("Record one simulated payment for the full amount of an Approved request. No real money moves. Finance only.")]
    public DecisionResult RecordPayment([Description(RequestId)] string requestId) => service.RecordPayment(requestId);

    [McpServerTool(Name = "get_request", UseStructuredContent = true, ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Get one request by ID.")]
    public RequestResult GetRequest([Description(RequestId)] string requestId) => service.GetRequest(requestId);

    [McpServerTool(Name = "list_requests", UseStructuredContent = true, ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("List requests in your nonprofit, newest first.")]
    public RequestList ListRequests(
        [Description("Only requests with this status.")] RequestStatus? status = null,
        [Description(FundId)] string? fundId = null,
        [Description("Most requests to return, 1 to 200.")] int limit = 50) =>
        service.ListRequests(status, fundId, limit);

    [McpServerTool(Name = "get_funding_summary", UseStructuredContent = true, ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Show allocation, committed, paid and available for one fund, or for all funds.")]
    public FundSummaryList GetFundingSummary([Description(FundId)] string? fundId = null) => service.GetFundingSummary(fundId);
}
