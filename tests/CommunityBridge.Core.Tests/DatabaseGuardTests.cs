using Microsoft.Data.Sqlite;

namespace CommunityBridge.Core.Tests;

/// <summary>AC-14: the database refuses bad writes even when the service is bypassed.</summary>
public sealed class DatabaseGuardTests : IDisposable
{
    private const string Approve = "status = 'Approved', decided_by = 'bridge-manager', decided_at = 't'";
    private const string Pay = "status = 'Paid', paid_by = 'bridge-finance', paid_at = 't'";
    private readonly TestDatabase _db = new();

    public DatabaseGuardTests()
    {
        Insert("r1", cents: 30000);
        Insert("r2", cents: 30000);
    }

    public void Dispose() => _db.Dispose();

    private void Insert(string id, long cents = 100, string participant = "bridge-participant-1", string fund = "bridge-utilities",
        string staff = "bridge-caseworker", string status = "Pending", string verb = "INSERT") =>
        _db.Execute($"""
            {verb} INTO requests (id, nonprofit_id, participant_id, fund_id, amount_cents, purpose, status, idempotency_key, created_by, created_at)
            VALUES ('{id}', 'bridge', '{participant}', '{fund}', {cents}, 'Rent', '{status}', 'key-{id}', '{staff}', 't')
            """);

    private static void Rejected(string message, Action action) =>
        Assert.Contains(message, Assert.Throws<SqliteException>(action).Message);

    [Fact] // R-06: r1 and r2 are $300 each on a $500 fund.
    public void Overspending_is_rejected()
    {
        _db.Execute($"UPDATE requests SET {Approve} WHERE id = 'r1'");
        Rejected("overspent", () => _db.Execute($"UPDATE requests SET {Approve} WHERE id = 'r2'"));

        _db.Execute($"UPDATE requests SET {Pay} WHERE id = 'r1'"); // Paid money still counts.
        Rejected("overspent", () => _db.Execute($"UPDATE requests SET {Approve} WHERE id = 'r2'"));
    }

    [Fact] // R-13
    public void Skipped_or_repeated_transitions_are_rejected()
    {
        Rejected("transition", () => _db.Execute(
            """
            UPDATE requests SET status = 'Paid', decided_by = 'bridge-manager', decided_at = 't', paid_by = 'bridge-finance', paid_at = 't'
            WHERE id = 'r1'
            """));
        _db.Execute($"UPDATE requests SET {Approve} WHERE id = 'r1'");
        Rejected("transition", () => _db.Execute($"UPDATE requests SET {Approve} WHERE id = 'r1'"));
        Rejected("transition", () => _db.Execute("UPDATE requests SET status = 'Rejected' WHERE id = 'r1'"));
        Rejected("Pending", () => Insert("r3", status: "Approved"));
    }

    [Theory] // R-13
    [InlineData("amount_cents = 1")]
    [InlineData("purpose = 'Other'")]
    [InlineData("fund_id = 'bridge-general'")]
    [InlineData("created_by = 'bridge-manager'")]
    public void Editing_submitted_fields_is_rejected(string change) =>
        Rejected("cannot change", () => _db.Execute($"UPDATE requests SET {change}, {Approve} WHERE id = 'r1'"));

    [Fact] // R-13
    public void Deleting_or_replacing_is_rejected()
    {
        Rejected("deleted", () => _db.Execute("DELETE FROM requests WHERE id = 'r1'"));
        Rejected("already exists", () => Insert("r1", verb: "INSERT OR REPLACE"));
        Assert.Equal(30000L, _db.Scalar("SELECT amount_cents FROM requests WHERE id = 'r1'"));
    }

    [Theory] // R-09
    [InlineData("harbor-participant-1", "bridge-general", "bridge-caseworker")]
    [InlineData("bridge-participant-1", "harbor-housing", "bridge-caseworker")]
    [InlineData("bridge-participant-1", "bridge-general", "harbor-caseworker")]
    public void Crossing_nonprofits_is_rejected(string participant, string fund, string staff) =>
        Rejected("FOREIGN KEY", () => Insert("r3", participant: participant, fund: fund, staff: staff));
}
