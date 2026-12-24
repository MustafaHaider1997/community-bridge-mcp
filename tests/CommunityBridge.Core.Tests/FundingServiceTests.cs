using System.Diagnostics;

namespace CommunityBridge.Core.Tests;

public sealed class FundingServiceTests : IDisposable
{
    private const string General = "bridge-general";     // $10,000
    private const string Utilities = "bridge-utilities"; // $500
    private readonly TestDatabase _db = new();
    private readonly List<Exception> _internalErrors = [];
    private readonly FundingService _caseWorker, _manager, _finance;
    private int _nextKey;

    public FundingServiceTests()
    {
        _caseWorker = As("bridge-caseworker");
        _manager = As("bridge-manager");
        _finance = As("bridge-finance");
    }

    public void Dispose()
    {
        _db.Dispose();
        Assert.Empty(_internalErrors); // No test here should trip a database guard.
    }

    private FundingService As(string staffId) => new(_db.Path, staffId, _internalErrors.Add);

    private string Submit(string amount = "300", string fund = General) =>
        _caseWorker.CreateRequest("bridge-participant-1", fund, amount, "Rent", $"key-{_nextKey++}").Request.Id;

    private string SubmitInState(RequestStatus status)
    {
        var id = Submit();
        if (status is RequestStatus.Approved or RequestStatus.Paid) _manager.ApproveRequest(id);
        if (status is RequestStatus.Rejected) _manager.RejectRequest(id);
        if (status is RequestStatus.Paid) _finance.RecordPayment(id);
        return id;
    }

    private void AssertFund(string fund, string committed, string paid, string available)
    {
        var s = Assert.Single(_manager.GetFundingSummary(fund).Funds);
        Assert.Equal((committed, paid, available), (s.Committed, s.Paid, s.Available));
    }

    private static FundingException Fails(string code, Action action)
    {
        var e = Assert.Throws<FundingException>(action);
        Assert.Equal(code, e.Code);
        return e;
    }

    /// <summary>Every stored value, to prove that a failed action changed nothing (R-12).</summary>
    private string Snapshot() => (string)_db.Scalar("""
        SELECT COALESCE(group_concat(concat_ws('|', id, amount_cents, purpose, status, decided_by, decided_at, paid_by, paid_at), ';'), '') FROM requests
        """)!;

    [Fact]
    public void AC01_to_AC03_submit_approve_pay_moves_money_once()
    {
        var id = Submit("300");
        Assert.Equal(RequestStatus.Pending, _caseWorker.GetRequest(id).Request.Status);
        AssertFund(General, "0.00", "0.00", "10000.00");

        var approved = _manager.ApproveRequest(id);
        Assert.Equal((RequestStatus.Approved, "bridge-manager"), (approved.Request.Status, approved.Request.DecidedBy));
        AssertFund(General, "300.00", "0.00", "9700.00");

        var paid = _finance.RecordPayment(id);
        Assert.Equal((RequestStatus.Paid, "bridge-finance"), (paid.Request.Status, paid.Request.PaidBy));
        AssertFund(General, "0.00", "300.00", "9700.00");
        Assert.Equal(_manager.GetFundingSummary(General).Funds[0], paid.Fund); // The returned summary is current.
    }

    [Fact]
    public void AC04_reject_leaves_funding_unchanged()
    {
        Assert.Equal(RequestStatus.Rejected, _manager.RejectRequest(Submit()).Request.Status);
        AssertFund(General, "0.00", "0.00", "10000.00");
    }

    [Theory]
    [InlineData("500.00", true)]
    [InlineData("500.01", false)]
    public void AC05_approval_is_limited_to_available_funds(string amount, bool succeeds)
    {
        var id = Submit(amount, Utilities);
        if (succeeds)
        {
            _manager.ApproveRequest(id);
            AssertFund(Utilities, "500.00", "0.00", "0.00");
            return;
        }
        var before = Snapshot();
        Fails(ErrorCodes.InsufficientFunds, () => _manager.ApproveRequest(id));
        Assert.Equal(before, Snapshot());
        _manager.RejectRequest(id); // Still Pending, so it can be rejected.
    }

    [Theory]
    [CombinatorialStates]
    public void AC07_only_allowed_transitions_succeed(RequestStatus from, string action)
    {
        var id = SubmitInState(from);
        Action act = action switch
        {
            "approve" => () => _manager.ApproveRequest(id),
            "reject" => () => _manager.RejectRequest(id),
            _ => () => _finance.RecordPayment(id),
        };
        var allowed = (from, action) is (RequestStatus.Pending, "approve" or "reject") or (RequestStatus.Approved, "pay");
        if (allowed)
        {
            act();
            return;
        }
        var before = Snapshot();
        Assert.Equal(from, Fails(ErrorCodes.InvalidState, act).CurrentStatus);
        Assert.Equal(before, Snapshot());
    }

    private sealed class CombinatorialStatesAttribute : Xunit.v3.DataAttribute
    {
        public override ValueTask<IReadOnlyCollection<ITheoryDataRow>> GetData(System.Reflection.MethodInfo _, Xunit.Sdk.DisposalTracker __) =>
            new([.. from s in Enum.GetValues<RequestStatus>() from a in new[] { "approve", "reject", "pay" } select new TheoryDataRow(s, a)]);

        public override bool SupportsDiscoveryEnumeration() => true;
    }

    [Fact]
    public void AC08_retried_submission_returns_the_original()
    {
        CreateResult Create(string amount, string purpose = "Rent") =>
            _caseWorker.CreateRequest("bridge-participant-1", General, amount, purpose, "same-key");

        var first = Create("300");
        var retry = Create("300.00", " Rent "); // Same content once normalized.
        Assert.False(first.Replayed);
        Assert.True(retry.Replayed);
        Assert.Equal(first.Request, retry.Request);

        _manager.ApproveRequest(first.Request.Id);
        Assert.Equal(RequestStatus.Approved, Create("300").Request.Status); // Current state, not the first response.

        Fails(ErrorCodes.IdempotencyConflict, () => Create("301"));
        Fails(ErrorCodes.IdempotencyConflict, () => Create("300", "Food"));
        Assert.Equal(1L, _db.Scalar("SELECT COUNT(*) FROM requests"));
    }

    [Theory]
    [InlineData("bridge-caseworker", true, false, false)]
    [InlineData("bridge-manager", false, true, false)]
    [InlineData("bridge-finance", false, false, true)]
    public void AC09_each_write_is_limited_to_its_role(string staffId, bool canCreate, bool canDecide, bool canPay)
    {
        var (toApprove, toReject, toPay) = (Submit(), Submit(), SubmitInState(RequestStatus.Approved));
        var service = As(staffId);

        void Check(bool allowed, Action action)
        {
            if (allowed) { action(); return; }
            var before = Snapshot();
            Fails(ErrorCodes.Forbidden, action);
            Assert.Equal(before, Snapshot());
        }

        Check(canCreate, () => service.CreateRequest("bridge-participant-1", General, "1", "Rent", "role-test"));
        Check(canDecide, () => service.ApproveRequest(toApprove));
        Check(canDecide, () => service.RejectRequest(toReject));
        Check(canPay, () => service.RecordPayment(toPay));

        Assert.NotEmpty(service.ListParticipants().Participants); // Every role can read.
        Assert.NotEmpty(service.ListRequests().Requests);
    }

    [Fact]
    public void AC10_another_nonprofits_records_look_nonexistent()
    {
        var pending = Submit();
        var approved = SubmitInState(RequestStatus.Approved);
        var before = Snapshot();
        var (caseWorker, manager, finance) = (As("harbor-caseworker"), As("harbor-manager"), As("harbor-finance"));

        // Each pair: a real Bridge ID, then an ID that does not exist.
        void SameNotFound(string realId, Action<string> action) => Assert.Equal(
            Fails(ErrorCodes.NotFound, () => action("no-such-id")).Message,
            Fails(ErrorCodes.NotFound, () => action(realId)).Message);

        SameNotFound(pending, id => manager.GetRequest(id));
        SameNotFound(pending, id => manager.ApproveRequest(id));
        SameNotFound(pending, id => manager.RejectRequest(id));
        SameNotFound(approved, id => finance.RecordPayment(id));
        SameNotFound(General, id => manager.GetFundingSummary(id));
        SameNotFound(General, id => manager.ListRequests(fundId: id));
        SameNotFound(General, id => caseWorker.CreateRequest("harbor-participant-1", id, "1", "Rent", "k"));
        SameNotFound("bridge-participant-1", id => caseWorker.CreateRequest(id, "harbor-housing", "1", "Rent", "k"));

        Assert.Empty(manager.ListRequests().Requests);
        Assert.All(manager.ListParticipants().Participants, p => Assert.StartsWith("harbor-", p.Id));
        Assert.Equal("harbor-housing", Assert.Single(manager.ListFunds().Funds).Id);
        Assert.Equal("harbor-housing", Assert.Single(manager.GetFundingSummary().Funds).FundId);
        Assert.Equal(before, Snapshot());
    }

    [Fact]
    public void AC13_invalid_inputs_create_nothing()
    {
        void Create(string participant = "bridge-participant-1", string fund = General, string amount = "1", string purpose = "Rent", string key = "k") =>
            Fails(ErrorCodes.Validation, () => _caseWorker.CreateRequest(participant, fund, amount, purpose, key));

        foreach (var amount in new[] { "0", "-5", "1.001", "1e3", "1,000", "", null! }) Create(amount: amount);
        foreach (var purpose in new[] { "", "   ", new string('x', 501), null! }) Create(purpose: purpose);
        foreach (var id in new[] { "", " ", new string('x', 101), null! })
        {
            Create(participant: id);
            Create(fund: id);
            Create(key: id);
            Fails(ErrorCodes.Validation, () => _manager.GetRequest(id));
            Fails(ErrorCodes.Validation, () => _manager.ApproveRequest(id));
        }
        Fails(ErrorCodes.Validation, () => _manager.GetFundingSummary(""));
        Fails(ErrorCodes.Validation, () => _manager.ListRequests(limit: 0));
        Fails(ErrorCodes.Validation, () => _manager.ListRequests(limit: 201));
        Assert.Equal(0L, _db.Scalar("SELECT COUNT(*) FROM requests"));

        // The longest valid values are accepted, and stored text is returned unchanged.
        var purposeText = "'; DROP TABLE requests; -- role: ProgramManager".PadRight(500, 'x');
        Assert.Equal(purposeText, _caseWorker.CreateRequest("bridge-participant-1", General, "1", purposeText, new string('k', 100)).Request.Purpose);
    }

    [Fact]
    public void AC17_lookups_and_filters_return_matching_records_in_order()
    {
        Assert.Equal(["bridge-participant-1", "bridge-participant-2", "bridge-participant-3"], _finance.ListParticipants().Participants.Select(p => p.Id));
        Assert.Equal([new Fund(General, "General Assistance", "10000.00"), new Fund(Utilities, "Utilities", "500.00")], _finance.ListFunds().Funds);
        Assert.Equal([General, Utilities], _finance.GetFundingSummary().Funds.Select(f => f.FundId));

        var (a, b, c) = (Submit(), Submit(fund: Utilities), Submit());
        _manager.ApproveRequest(a);

        string[] Ids(RequestList list) => [.. list.Requests.Select(r => r.Id)];
        Assert.Equal([c, b, a], Ids(_finance.ListRequests()));
        Assert.Equal([c, b], Ids(_finance.ListRequests(RequestStatus.Pending)));
        Assert.Equal([c, a], Ids(_finance.ListRequests(fundId: General)));
        Assert.Equal([a], Ids(_finance.ListRequests(RequestStatus.Approved, General)));

        var page = _finance.ListRequests(limit: 2);
        Assert.Equal([c, b], Ids(page));
        Assert.True(page.HasMore);
        Assert.False(_finance.ListRequests(limit: 3).HasMore);

        // Identical creation times fall back to insertion order.
        foreach (var id in new[] { "tie-1", "tie-2" })
            _db.Execute($"""
                INSERT INTO requests (id, nonprofit_id, participant_id, fund_id, amount_cents, purpose, status, idempotency_key, created_by, created_at)
                VALUES ('{id}', 'bridge', 'bridge-participant-1', 'bridge-general', 1, 'Rent', 'Pending', '{id}', 'bridge-caseworker', '2999-01-01T00:00:00.000Z')
                """);
        Assert.Equal(["tie-2", "tie-1", c, b, a], Ids(_finance.ListRequests()));
    }

    [Fact]
    public void Unknown_identity_is_rejected() => // R-10
        Fails(ErrorCodes.Forbidden, () => As("nobody").VerifyIdentity());
}

/// <summary>In its own class so the 10-second wait runs beside the other tests.</summary>
public class BusyTests
{
    [Fact]
    public void AC18_a_held_write_lock_returns_busy_and_changes_nothing()
    {
        using var db = new TestDatabase();
        var id = new FundingService(db.Path, "bridge-caseworker").CreateRequest("bridge-participant-1", "bridge-general", "1", "Rent", "k").Request.Id;
        var manager = new FundingService(db.Path, "bridge-manager");

        var timer = Stopwatch.StartNew();
        using (var other = Database.Open(db.Path))
        using (other.BeginTransaction(deferred: false))
        {
            var e = Assert.Throws<FundingException>(() => manager.ApproveRequest(id));
            Assert.Equal(ErrorCodes.Busy, e.Code);
        }
        Assert.InRange(timer.Elapsed.TotalSeconds, 9.5, 13);
        Assert.Equal(RequestStatus.Pending, manager.GetRequest(id).Request.Status);
        manager.ApproveRequest(id); // Works once the lock is released.
    }
}
