using System.Text.Json.Serialization;

namespace CommunityBridge.Core;

// Results returned to clients. Amounts are decimal strings; times are UTC ISO 8601.

[JsonConverter(typeof(StatusNameConverter))]
public enum RequestStatus { Pending, Approved, Rejected, Paid }

/// <summary>Status names only; numbers are rejected.</summary>
public sealed class StatusNameConverter() : JsonStringEnumConverter<RequestStatus>(namingPolicy: null, allowIntegerValues: false);

public sealed record Participant(string Id, string Name);

public sealed record Fund(string Id, string Name, string Allocation);

public sealed record FundSummary(
    string FundId, string FundName, string Allocation, string Committed, string Paid, string Available);

public sealed record AssistanceRequest(
    string Id, string ParticipantId, string ParticipantName, string FundId, string FundName,
    string Amount, string Purpose, RequestStatus Status,
    string CreatedBy, string CreatedAt,
    string? DecidedBy, string? DecidedAt,
    string? PaidBy, string? PaidAt);

public sealed record ParticipantList(IReadOnlyList<Participant> Participants);
public sealed record FundList(IReadOnlyList<Fund> Funds);
public sealed record FundSummaryList(IReadOnlyList<FundSummary> Funds);
public sealed record RequestResult(AssistanceRequest Request);
public sealed record RequestList(IReadOnlyList<AssistanceRequest> Requests, bool HasMore);
public sealed record CreateResult(AssistanceRequest Request, bool Replayed);
public sealed record DecisionResult(AssistanceRequest Request, FundSummary Fund);

/// <summary>A failure the caller is told about. Codes are listed in docs/tool-contracts.md.</summary>
public sealed class FundingException(string code, string message, RequestStatus? currentStatus = null) : Exception(message)
{
    public string Code { get; } = code;
    public RequestStatus? CurrentStatus { get; } = currentStatus;
}

public static class ErrorCodes
{
    public const string Forbidden = "FORBIDDEN";
    public const string Validation = "VALIDATION_ERROR";
    public const string NotFound = "NOT_FOUND";
    public const string InvalidState = "INVALID_STATE";
    public const string InsufficientFunds = "INSUFFICIENT_FUNDS";
    public const string IdempotencyConflict = "IDEMPOTENCY_CONFLICT";
    public const string Busy = "BUSY";
    public const string Internal = "INTERNAL_ERROR";
}
