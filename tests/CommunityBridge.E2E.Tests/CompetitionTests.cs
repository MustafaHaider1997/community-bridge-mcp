using System.Text.Json;
using CommunityBridge.Core.Tests;
using ModelContextProtocol.Client;

namespace CommunityBridge.E2E.Tests;

/// <summary>
/// AC-06: two server processes share one database and act at the same moment, for many rounds.
/// VERIFICATION.md records the control run in which it fails without the guards.
/// </summary>
public sealed class CompetingRequestsTests(ITestOutputHelper output) : Competition(output)
{
    [Fact] // R-06
    public async Task AC06_competing_approvals_cannot_overspend_a_fund()
    {
        // Each round has its own $500 fund and two $300 requests.
        _db.Execute($"""
            WITH RECURSIVE n(i) AS (SELECT 1 UNION ALL SELECT i + 1 FROM n WHERE i < {Rounds})
            INSERT INTO funds SELECT 'fund-' || i, 'bridge', 'Round ' || i, 50000 FROM n;
            """);
        foreach (var side in new[] { "a", "b" })
            InsertRequests(side, "'fund-' || i");

        var outcomes = await RaceAsync("bridge-manager", "approve_request",
            i => new { requestId = $"a-{i}" }, i => new { requestId = $"b-{i}" });

        var overspent = _db.Scalar("""
            SELECT COUNT(*) FROM funds f WHERE allocation_cents <
                (SELECT SUM(amount_cents) FROM requests WHERE fund_id = f.id AND status IN ('Approved', 'Paid'))
            """);
        Output.WriteLine($"Overspent funds: {overspent} of {Rounds}");
        Assert.Equal(0L, overspent);
        Assert.All(outcomes, o => Assert.Equal("INSUFFICIENT_FUNDS + OK", o));
        Assert.Equal((long)Rounds, _db.Scalar("SELECT COUNT(*) FROM requests WHERE status = 'Approved'")); // $200 left in each.
    }
}

/// <summary>AC-06 for one request approved twice. A separate class, so both races run in parallel.</summary>
public sealed class CompetingDuplicatesTests(ITestOutputHelper output) : Competition(output)
{
    [Fact] // R-07
    public async Task AC06_competing_approvals_of_one_request_succeed_once()
    {
        InsertRequests("a", "'bridge-general'", cents: 100);
        var outcomes = await RaceAsync("bridge-manager", "approve_request",
            i => new { requestId = $"a-{i}" }, i => new { requestId = $"a-{i}" });
        Assert.All(outcomes, o => Assert.Equal("INVALID_STATE + OK", o));
    }
}

public abstract class Competition(ITestOutputHelper output) : IDisposable
{
    protected const int Rounds = 100;
    protected ITestOutputHelper Output { get; } = output;
    private protected readonly TestDatabase _db = new();

    public void Dispose() => _db.Dispose();

    protected void InsertRequests(string prefix, string fund, int cents = 30000) => _db.Execute($"""
        WITH RECURSIVE n(i) AS (SELECT 1 UNION ALL SELECT i + 1 FROM n WHERE i < {Rounds})
        INSERT INTO requests (id, nonprofit_id, participant_id, fund_id, amount_cents, purpose, status, idempotency_key, created_by, created_at)
        SELECT '{prefix}-' || i, 'bridge', 'bridge-participant-1', {fund}, {cents}, 'Rent', 'Pending', '{prefix}-' || i, 'bridge-caseworker', 't' FROM n;
        """);

    protected async Task<List<string>> RaceAsync(string staffId, string tool, Func<int, object> first, Func<int, object> second)
    {
        await using var one = await ServerProcess.ConnectAsync(_db.Path, staffId);
        await using var two = await ServerProcess.ConnectAsync(_db.Path, staffId);
        var outcomes = new List<string>();
        for (var i = 1; i <= Rounds; i++)
        {
            var results = await Task.WhenAll(OutcomeAsync(one, tool, first(i)), OutcomeAsync(two, tool, second(i)));
            outcomes.Add(string.Join(" + ", results.Order(StringComparer.Ordinal)));
        }
        foreach (var group in outcomes.CountBy(o => o))
            Output.WriteLine($"{group.Value} rounds: {group.Key}");
        return outcomes;
    }

    private static async Task<string> OutcomeAsync(McpClient client, string tool, object args)
    {
        var result = await client.CallAsync(tool, args);
        return result.IsError is true
            ? JsonDocument.Parse(ServerProcess.Text(result)).RootElement.GetProperty("error").GetProperty("code").GetString()!
            : "OK";
    }
}
