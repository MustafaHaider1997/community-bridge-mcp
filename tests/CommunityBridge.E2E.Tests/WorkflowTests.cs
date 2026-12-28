using System.Text.Json;
using CommunityBridge.Core.Tests;

namespace CommunityBridge.E2E.Tests;

public class WorkflowTests
{
    [Fact] // AC-01 to AC-03, AC-07, AC-08 through MCP, with one server process per identity
    public async Task Submit_approve_and_pay_through_mcp()
    {
        using var db = new TestDatabase();
        await using var caseWorker = await ServerProcess.ConnectAsync(db.Path, "bridge-caseworker");
        await using var manager = await ServerProcess.ConnectAsync(db.Path, "bridge-manager");
        await using var finance = await ServerProcess.ConnectAsync(db.Path, "bridge-finance");

        var submission = new { participantId = "bridge-participant-1", fundId = "bridge-general", amount = "300", purpose = "Rent", idempotencyKey = "k1" };
        var created = await caseWorker.OkAsync("create_assistance_request", submission);
        Assert.False(created.GetProperty("replayed").GetBoolean());
        Assert.True((await caseWorker.OkAsync("create_assistance_request", submission)).GetProperty("replayed").GetBoolean());
        var requestId = created.GetProperty("request").GetProperty("id").GetString();
        await AssertFund("0.00", "0.00", "10000.00");

        await manager.OkAsync("approve_request", new { requestId });
        await AssertFund("300.00", "0.00", "9700.00");

        await finance.OkAsync("record_payment", new { requestId });
        var error = await finance.FailAsync("INVALID_STATE", "record_payment", new { requestId });
        Assert.Equal("Paid", error.GetProperty("currentStatus").GetString());
        await AssertFund("0.00", "300.00", "9700.00");

        async Task AssertFund(string committed, string paid, string available)
        {
            var fund = (await finance.OkAsync("get_funding_summary", new { fundId = "bridge-general" })).GetProperty("funds")[0];
            string? Value(string name) => fund.GetProperty(name).GetString();
            Assert.Equal((committed, paid, available), (Value("committed"), Value("paid"), Value("available")));
        }
    }
}
