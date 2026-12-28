using System.Globalization;
using Microsoft.Data.Sqlite;

namespace CommunityBridge.Core;

/// <summary>
/// Every business rule for one staff member. Role and nonprofit are read from the
/// database on each call and are never taken from arguments (R-08, R-09, R-10).
/// </summary>
public sealed class FundingService(string databasePath, string staffId, Action<Exception>? logFailure = null)
{
    private enum Role { CaseWorker, ProgramManager, Finance }

    private sealed record Caller(string StaffId, string NonprofitId, Role Role);

    private sealed record Totals(string FundId, string FundName, long Allocation, long Committed, long Paid)
    {
        public long Available => Allocation - Committed - Paid;

        public FundSummary ToSummary() => new(FundId, FundName, Money.Format(Allocation),
            Money.Format(Committed), Money.Format(Paid), Money.Format(Available));
    }

    // ---- Reads: any role ----

    /// <summary>Confirms the identity exists. Called once at startup.</summary>
    public void VerifyIdentity() => Read((_, _) => true);

    public ParticipantList ListParticipants() => Read((db, caller) => new ParticipantList(
        Query(db, "SELECT id, name FROM participants WHERE nonprofit_id = $nonprofit ORDER BY name, id",
            row => new Participant(row.GetString(0), row.GetString(1)),
            ("$nonprofit", caller.NonprofitId))));

    public FundList ListFunds() => Read((db, caller) => new FundList(
        Query(db, "SELECT id, name, allocation_cents FROM funds WHERE nonprofit_id = $nonprofit ORDER BY name, id",
            row => new Fund(row.GetString(0), row.GetString(1), Money.Format(row.GetInt64(2))),
            ("$nonprofit", caller.NonprofitId))));

    public FundSummaryList GetFundingSummary(string? fundId = null) => Read((db, caller) =>
    {
        if (fundId is not null)
            return new FundSummaryList([FindTotals(db, caller, ValidId(fundId, "fundId")).ToSummary()]);
        return new FundSummaryList([.. QueryTotals(db, caller, null).Select(t => t.ToSummary())]);
    });

    public RequestResult GetRequest(string requestId) => Read((db, caller) =>
        new RequestResult(FindRequest(db, caller, ValidId(requestId, "requestId"))));

    public RequestList ListRequests(RequestStatus? status = null, string? fundId = null, int limit = 50) => Read((db, caller) =>
    {
        if (limit is < 1 or > 200)
            throw Invalid("limit must be between 1 and 200.");
        if (fundId is not null)
            FindTotals(db, caller, ValidId(fundId, "fundId"));

        // One extra row shows whether more exist.
        var rows = QueryRequests(db, caller,
            "AND ($status IS NULL OR r.status = $status) AND ($fund IS NULL OR r.fund_id = $fund) ORDER BY r.created_at DESC, r.seq DESC LIMIT $limit",
            ("$status", status?.ToString()), ("$fund", fundId), ("$limit", limit + 1));
        return new RequestList([.. rows.Take(limit)], rows.Count > limit);
    });

    // ---- Writes: one role each ----

    public CreateResult CreateRequest(string participantId, string fundId, string amount, string purpose, string idempotencyKey) =>
        Write(Role.CaseWorker, (db, caller) =>
        {
            ValidId(participantId, "participantId");
            ValidId(fundId, "fundId");
            ValidId(idempotencyKey, "idempotencyKey");
            if (!Money.TryParseCents(amount, out var cents))
                throw Invalid("amount must be a positive decimal string with up to 9 digits and 2 decimals, such as \"300.00\".");
            purpose = purpose?.Trim() ?? "";
            if (purpose.Length is 0 or > 500)
                throw Invalid("purpose must be 1 to 500 characters.");

            if (Query(db, "SELECT 1 FROM participants WHERE nonprofit_id = $nonprofit AND id = $id", _ => 1,
                    ("$nonprofit", caller.NonprofitId), ("$id", participantId)).Count == 0)
                throw NotFound("Participant");
            FindTotals(db, caller, fundId);

            // R-07: the same key and content returns the original; different content is a conflict.
            var original = QueryRequests(db, caller, "AND r.created_by = $me AND r.idempotency_key = $key",
                ("$me", caller.StaffId), ("$key", idempotencyKey)).SingleOrDefault();
            if (original is not null)
            {
                var same = original.ParticipantId == participantId && original.FundId == fundId
                    && original.Amount == Money.Format(cents) && original.Purpose == purpose;
                return same
                    ? new CreateResult(original, Replayed: true)
                    : throw new FundingException(ErrorCodes.IdempotencyConflict, "This idempotencyKey was already used for a different request.");
            }

            var id = $"req-{Guid.NewGuid():N}";
            Execute(db, """
                INSERT INTO requests (id, nonprofit_id, participant_id, fund_id, amount_cents, purpose, status, idempotency_key, created_by, created_at)
                VALUES ($id, $nonprofit, $participant, $fund, $cents, $purpose, 'Pending', $key, $me, $now)
                """,
                ("$id", id), ("$nonprofit", caller.NonprofitId), ("$participant", participantId), ("$fund", fundId),
                ("$cents", cents), ("$purpose", purpose), ("$key", idempotencyKey), ("$me", caller.StaffId), ("$now", UtcNow()));
            return new CreateResult(FindRequest(db, caller, id), Replayed: false);
        });

    public DecisionResult ApproveRequest(string requestId) => Write(Role.ProgramManager, (db, caller) =>
    {
        var request = FindInState(db, caller, requestId, RequestStatus.Pending);

        // R-06: safe because the transaction already holds the write lock,
        // so no other process can approve between this check and the update.
        var fund = FindTotals(db, caller, request.FundId);
        if (!Money.TryParseCents(request.Amount, out var cents) || cents > fund.Available)
            throw new FundingException(ErrorCodes.InsufficientFunds,
                $"The fund has {Money.Format(fund.Available)} available; this request needs {request.Amount}.");

        return Decide(db, caller, request, RequestStatus.Approved);
    });

    public DecisionResult RejectRequest(string requestId) => Write(Role.ProgramManager, (db, caller) =>
        Decide(db, caller, FindInState(db, caller, requestId, RequestStatus.Pending), RequestStatus.Rejected));

    public DecisionResult RecordPayment(string requestId) => Write(Role.Finance, (db, caller) =>
    {
        var request = FindInState(db, caller, requestId, RequestStatus.Approved);
        Execute(db, "UPDATE requests SET status = 'Paid', paid_by = $me, paid_at = $now WHERE nonprofit_id = $nonprofit AND id = $id",
            ("$me", caller.StaffId), ("$now", UtcNow()), ("$nonprofit", caller.NonprofitId), ("$id", request.Id));
        return Result(db, caller, request);
    });

    private static DecisionResult Decide(SqliteConnection db, Caller caller, AssistanceRequest request, RequestStatus decision)
    {
        Execute(db, "UPDATE requests SET status = $status, decided_by = $me, decided_at = $now WHERE nonprofit_id = $nonprofit AND id = $id",
            ("$status", decision.ToString()), ("$me", caller.StaffId), ("$now", UtcNow()),
            ("$nonprofit", caller.NonprofitId), ("$id", request.Id));
        return Result(db, caller, request);
    }

    private static DecisionResult Result(SqliteConnection db, Caller caller, AssistanceRequest request) =>
        new(FindRequest(db, caller, request.Id), FindTotals(db, caller, request.FundId).ToSummary());

    // ---- Transactions and identity ----

    private T Read<T>(Func<SqliteConnection, Caller, T> work) => Run(null, work);

    private T Write<T>(Role role, Func<SqliteConnection, Caller, T> work) => Run(role, work);

    private T Run<T>(Role? requiredRole, Func<SqliteConnection, Caller, T> work)
    {
        try
        {
            using var db = Database.Open(databasePath);
            // Writes use BEGIN IMMEDIATE, which takes SQLite's single write lock before
            // anything is read. An exception disposes the transaction, which rolls back (R-12).
            using var transaction = db.BeginTransaction(deferred: requiredRole is null);
            var caller = FindCaller(db);
            if (requiredRole is not null && caller.Role != requiredRole)
                throw new FundingException(ErrorCodes.Forbidden, $"This action requires the {requiredRole} role.");
            var result = work(db, caller);
            transaction.Commit();
            return result;
        }
        catch (FundingException)
        {
            throw;
        }
        catch (SqliteException e) when (e.SqliteErrorCode is 5 or 6) // SQLITE_BUSY, SQLITE_LOCKED
        {
            throw new FundingException(ErrorCodes.Busy, "The database is busy. Nothing was changed; try again.");
        }
        catch (Exception e)
        {
            logFailure?.Invoke(e);
            throw new FundingException(ErrorCodes.Internal, "An internal error occurred. Nothing was changed.");
        }
    }

    private Caller FindCaller(SqliteConnection db) =>
        Query(db, "SELECT id, nonprofit_id, role FROM staff WHERE id = $id",
            row => new Caller(row.GetString(0), row.GetString(1), Enum.Parse<Role>(row.GetString(2))),
            ("$id", staffId)).SingleOrDefault()
        ?? throw new FundingException(ErrorCodes.Forbidden, "Unknown staff identity.");

    // ---- Lookups: always filtered by the caller's nonprofit ----

    private static AssistanceRequest FindRequest(SqliteConnection db, Caller caller, string id) =>
        QueryRequests(db, caller, "AND r.id = $id", ("$id", id)).SingleOrDefault() ?? throw NotFound("Request");

    private static AssistanceRequest FindInState(SqliteConnection db, Caller caller, string id, RequestStatus required)
    {
        var request = FindRequest(db, caller, ValidId(id, "requestId"));
        return request.Status == required
            ? request
            : throw new FundingException(ErrorCodes.InvalidState,
                $"The request must be {required}, but it is {request.Status}.", request.Status);
    }

    private static Totals FindTotals(SqliteConnection db, Caller caller, string fundId) =>
        QueryTotals(db, caller, fundId).SingleOrDefault() ?? throw NotFound("Fund");

    // Balances are always calculated from request status; there is no stored total.
    private static List<Totals> QueryTotals(SqliteConnection db, Caller caller, string? fundId) =>
        Query(db, """
            SELECT f.id, f.name, f.allocation_cents,
                   COALESCE(SUM(CASE WHEN r.status = 'Approved' THEN r.amount_cents END), 0),
                   COALESCE(SUM(CASE WHEN r.status = 'Paid' THEN r.amount_cents END), 0)
            FROM funds f LEFT JOIN requests r ON r.fund_id = f.id
            WHERE f.nonprofit_id = $nonprofit AND ($fund IS NULL OR f.id = $fund)
            GROUP BY f.id ORDER BY f.name, f.id
            """,
            row => new Totals(row.GetString(0), row.GetString(1), row.GetInt64(2), row.GetInt64(3), row.GetInt64(4)),
            ("$nonprofit", caller.NonprofitId), ("$fund", fundId));

    /// <param name="filter">Fixed SQL added after the nonprofit filter. Never caller input.</param>
    private static List<AssistanceRequest> QueryRequests(
        SqliteConnection db, Caller caller, string filter, params (string, object?)[] parameters) =>
        Query(db, $"""
            SELECT r.id, r.participant_id, p.name, r.fund_id, f.name, r.amount_cents, r.purpose, r.status,
                   r.created_by, r.created_at, r.decided_by, r.decided_at, r.paid_by, r.paid_at
            FROM requests r JOIN participants p ON p.id = r.participant_id JOIN funds f ON f.id = r.fund_id
            WHERE r.nonprofit_id = $nonprofit {filter}
            """,
            row => new AssistanceRequest(
                row.GetString(0), row.GetString(1), row.GetString(2), row.GetString(3), row.GetString(4),
                Money.Format(row.GetInt64(5)), row.GetString(6), Enum.Parse<RequestStatus>(row.GetString(7)),
                row.GetString(8), row.GetString(9), Text(row, 10), Text(row, 11), Text(row, 12), Text(row, 13)),
            [("$nonprofit", caller.NonprofitId), .. parameters]);

    // ---- Small helpers ----

    private static string ValidId(string? value, string name) =>
        string.IsNullOrWhiteSpace(value) || value.Length > 100
            ? throw Invalid($"{name} must be 1 to 100 characters and not blank.")
            : value;

    private static FundingException Invalid(string message) => new(ErrorCodes.Validation, message);

    // Same message for "does not exist" and "belongs to another nonprofit" (R-09).
    private static FundingException NotFound(string what) => new(ErrorCodes.NotFound, $"{what} not found.");

    private static string UtcNow() =>
        DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);

    private static string? Text(SqliteDataReader row, int column) => row.IsDBNull(column) ? null : row.GetString(column);

    private static List<T> Query<T>(SqliteConnection db, string sql, Func<SqliteDataReader, T> map, params (string, object?)[] parameters)
    {
        using var command = Command(db, sql, parameters);
        using var reader = command.ExecuteReader();
        var rows = new List<T>();
        while (reader.Read())
            rows.Add(map(reader));
        return rows;
    }

    private static void Execute(SqliteConnection db, string sql, params (string, object?)[] parameters)
    {
        using var command = Command(db, sql, parameters);
        if (command.ExecuteNonQuery() != 1)
            throw new InvalidOperationException("Expected exactly one row to change.");
    }

    private static SqliteCommand Command(SqliteConnection db, string sql, (string Name, object? Value)[] parameters)
    {
        var command = db.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
            command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        return command;
    }
}
